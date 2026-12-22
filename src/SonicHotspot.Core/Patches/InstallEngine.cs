using System.Security.Cryptography;

namespace SonicHotspot.Core;

/// <summary>Test-only: simulates the process dying mid-operation (no rollback, state left as-is).</summary>
internal sealed class SimulatedCrashException : Exception { }

public sealed class RelayProgress(Action<OperationProgress> a) : IProgress<OperationProgress>
{
    public void Report(OperationProgress value) => a(value);
}

/// <summary>
/// Transactional installer: preflight → verify payload → backup originals → write journal → apply files atomically
/// → verify → record. Any failure or cancellation rolls everything back; a crash is repaired by <see cref="RecoveryService"/>.
/// </summary>
public sealed class InstallEngine
{
    readonly AppPaths _paths;
    readonly InstallStore _store;
    readonly OperationLog _log;
    readonly IProcessChecker _proc;
    readonly GameValidator _validator;
    internal Func<string, Task>? TestHookAfterFileApplied;

    public InstallEngine(AppPaths paths, InstallStore store, OperationLog log, IProcessChecker? proc = null, IGameVersionReader? versions = null)
    {
        _paths = paths; _store = store; _log = log;
        _proc = proc ?? new ProcessChecker();
        _validator = new GameValidator(versions);
    }

    public async Task<PreflightReport> PreflightAsync(PatchPackage pkg, GameDefinition game, string? gamePath, CancellationToken ct = default)
    {
        var rep = new PreflightReport { HasExecutableContent = pkg.ContainsExecutableContent };
        var m = pkg.Manifest;

        if (!string.Equals(m.GameId, game.Id, StringComparison.OrdinalIgnoreCase))
        {
            rep.Error(ErrorCode.GameMismatch, $"این فارسی‌ساز برای بازی «{m.GameId}» ساخته شده و با «{game.Name}» سازگار نیست.");
            return rep;
        }
        var v = _validator.Validate(game, gamePath);
        if (!v.IsValid) { rep.Error(ErrorCode.InvalidGameFolder, v.Error!); return rep; }
        rep.GameVersion = v.Version;
        var root = Path.GetFullPath(gamePath!);

        if (_store.Get(game.Id, m.Id) is { } existing)
        {
            rep.Error(ErrorCode.AlreadyInstalled, $"نسخه {existing.PatchVersion} این فارسی‌ساز قبلاً نصب شده است. برای نصب نسخه دیگر ابتدا آن را حذف یا به‌روزرسانی کنید.");
            return rep;
        }
        if (_proc.IsRunning(game, root)) rep.Error(ErrorCode.GameRunning, "بازی در حال اجراست. ابتدا آن را کامل ببندید.");

        var versionUnknownButRequired = false;
        var versionMatchedSpecificPattern = false;
        var universalWildcardMatched = false;
        if (m.CompatibleGameVersions.Count > 0)
        {
            if (v.Version is null)
            {
                versionUnknownButRequired = true;
            }
            else
            {
                var matchingPatterns = m.CompatibleGameVersions
                    .Where(p => VersionUtil.MatchesPattern(v.Version, p))
                    .ToList();
                if (matchingPatterns.Count == 0)
                {
                    rep.Error(ErrorCode.Incompatible, $"نسخه بازی شما ({v.Version}) با این فارسی‌ساز سازگار نیست. نسخه‌های سازگار: {string.Join(" / ", m.CompatibleGameVersions)}");
                }
                else
                {
                    // A plain '*' accepts every version, so it is not evidence that the package
                    // was tested against this game build. A constrained pattern such as '1.*'
                    // is a meaningful compatibility claim.
                    versionMatchedSpecificPattern = matchingPatterns.Any(p => !string.Equals(p.Trim(), "*", StringComparison.Ordinal));
                    universalWildcardMatched = !versionMatchedSpecificPattern && matchingPatterns.Any(p => string.Equals(p.Trim(), "*", StringComparison.Ordinal));
                }
            }
        }

        foreach (var rf in m.RequiredGameFiles)
        {
            try
            {
                if (!File.Exists(PathGuard.ResolveInside(root, rf)))
                    rep.Error(ErrorCode.Incompatible, $"فایل موردنیاز بازی («{rf}») پیدا نشد؛ نسخه یا ساختار بازی با این فارسی‌ساز نمی‌خواند.");
            }
            catch (SonicException ex) { rep.Error(ex.Code, ex.Message); }
        }

        int replaceCount = 0, replaceWithOriginals = 0;
        long needGame = 0, needBackup = 0;
        foreach (var (file, target, source) in pkg.NormalizedFiles())
        {
            ct.ThrowIfCancellationRequested();
            needGame += pkg.EntryLength(source);
            string full;
            try { full = PathGuard.ResolveInside(root, target); }
            catch (SonicException ex) { rep.Error(ex.Code, ex.Message); continue; }

            if (_store.FindOwner(game.Id, target) is { } owner)
            {
                rep.Error(ErrorCode.Conflict, $"فایل «{target}» پیش‌تر توسط فارسی‌ساز «{owner.PatchName}» تغییر کرده است.");
                continue;
            }
            if (file.Action == InstallAction.Replace)
            {
                replaceCount++;
                if (!File.Exists(full))
                {
                    rep.Error(ErrorCode.MissingFile, $"فایل اصلی «{target}» در پوشه بازی پیدا نشد؛ احتمالاً نسخه بازی مناسب نیست.");
                    continue;
                }
                needBackup += new FileInfo(full).Length;
                if (file.OriginalSha256.Count > 0)
                {
                    replaceWithOriginals++;
                    var h = await HashUtil.Sha256FileAsync(full, ct);
                    if (!file.OriginalSha256.Any(o => HashUtil.Eq(o, h)))
                        rep.Error(ErrorCode.Incompatible, $"فایل «{target}» با نسخه موردانتظار فارسی‌ساز یکی نیست (بازی به‌روزرسانی شده یا قبلاً تغییر کرده است).");
                }
            }
            else if (File.Exists(full) || Directory.Exists(full))
            {
                rep.Error(ErrorCode.Conflict, $"فایل «{target}» از قبل در پوشه بازی وجود دارد و فارسی‌ساز نمی‌تواند آن را جایگزین کند.");
            }
        }

        var provenByHash = replaceCount > 0 && replaceWithOriginals == replaceCount;
        var versionNotProven = versionUnknownButRequired || universalWildcardMatched;
        if (versionNotProven && !versionMatchedSpecificPattern && !provenByHash)
        {
            rep.IsUnverified = true;
            var reason = universalWildcardMatched && !versionUnknownButRequired
                ? "بسته از الگوی عمومی «*» استفاده می‌کند"
                : "نسخه بازی قابل شناسایی نیست";
            rep.Warn(ErrorCode.Unverifiable, $"{reason} و هش فایل‌های اصلی در بسته ثبت نشده است؛ سازگاری دقیق با نسخه بازی قابل اثبات نیست.");
        }
        if (rep.HasExecutableContent)
            rep.Warn(ErrorCode.ExecutableContent, "این بسته شامل فایل اجرایی یا کتابخانه (مثل exe یا dll) است. برنامه هیچ‌کدام را اجرا نمی‌کند، ولی بازی ممکن است آن‌ها را بارگذاری کند؛ فقط در صورت اعتماد به منبع ادامه دهید.");

        try
        {
            var margin = 50L << 20;
            var gameDrive = new DriveInfo(Path.GetPathRoot(root)!);
            if (gameDrive.AvailableFreeSpace < needGame + margin)
                rep.Error(ErrorCode.InstallFailed, "فضای خالی درایو بازی برای نصب کافی نیست.");
            var backupDrive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(_paths.BackupsDir))!);
            if (backupDrive.AvailableFreeSpace < needBackup + margin)
                rep.Error(ErrorCode.BackupFailed, "فضای خالی برای تهیه نسخه پشتیبان کافی نیست.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { /* free space unknown: do not block */ }

        return rep;
    }

    public async Task<InstallRecord> InstallAsync(
        PatchPackage pkg, GameDefinition game, string gamePath,
        InstallOptions? options = null, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var opt = options ?? new InstallOptions();
        var report = await PreflightAsync(pkg, game, gamePath, ct);
        if (report.FirstError is { } err) throw new SonicException(err.Code, err.Message);
        if (report.HasExecutableContent && !opt.AllowExecutableContent)
            throw new SonicException(ErrorCode.ExecutableContent, "برای نصب بسته‌ای که فایل اجرایی/کتابخانه دارد، تأیید صریح کاربر لازم است.");
        if (report.IsUnverified && !opt.AllowUnverifiedCompatibility)
            throw new SonicException(ErrorCode.Unverifiable, "سازگاری این بسته با نسخه بازی شما قابل اثبات نیست؛ برای ادامه تأیید صریح کاربر لازم است.");

        using var gameLock = OperationLock.Acquire(_paths.LockFor(game.Id));
        var m = pkg.Manifest;
        var root = Path.GetFullPath(gamePath);
        _log.Info($"شروع نصب «{m.Name}» نسخه {m.Version} برای {game.Name}");

        progress?.Report(new(0, "بررسی صحت فایل‌های بسته…"));
        await pkg.VerifyPayloadAsync(new RelayProgress(p => progress?.Report(new(p.Percent * 0.2, p.Message))), ct);
        var packageSha = await pkg.ComputeSha256Async(ct);

        var files = pkg.NormalizedFiles();
        var installId = Guid.NewGuid().ToString("N");
        var backupRel = Path.Combine(AppPaths.SafeName(game.Id), AppPaths.SafeName(m.Id), installId);
        var backupDir = Path.Combine(_paths.BackupsDir, backupRel);
        var journal = new TransactionJournal
        {
            TransactionId = installId, GameId = game.Id, PatchId = m.Id, GamePath = root,
            BackupDir = backupRel, Started = DateTimeOffset.Now,
            Entries = files.Select(f => new JournalEntry
            {
                Target = f.NormalizedTarget, Action = f.File.Action, NewSha256 = f.File.Sha256.ToLowerInvariant(),
            }).ToList(),
        };
        var journalFile = Path.Combine(_paths.JournalDir, installId + ".json");
        JsonStore.Save(journalFile, journal);

        InstallRecord record;
        try
        {
            // 1) back up originals
            Directory.CreateDirectory(backupDir);
            for (int i = 0; i < journal.Entries.Count; i++)
            {
                var e = journal.Entries[i];
                if (e.Action != InstallAction.Replace) continue;
                ct.ThrowIfCancellationRequested();
                var full = PathGuard.ResolveInside(root, e.Target);
                var bakRel = $"files/{i}.bak";
                var bak = Path.Combine(backupDir, "files", $"{i}.bak");
                Directory.CreateDirectory(Path.GetDirectoryName(bak)!);
                File.Copy(full, bak, overwrite: true);
                var hOrig = await HashUtil.Sha256FileAsync(full, ct);
                if (!HashUtil.Eq(hOrig, await HashUtil.Sha256FileAsync(bak, ct)))
                    throw new SonicException(ErrorCode.BackupFailed, $"نسخه پشتیبان «{e.Target}» درست ثبت نشد؛ نصب متوقف شد.");
                e.OriginalSha256 = hOrig;
                e.BackupFile = bakRel;
                progress?.Report(new(20 + 20.0 * (i + 1) / journal.Entries.Count, $"تهیه نسخه پشتیبان: {e.Target}"));
            }

            // 2) record directories we are about to create, then create them
            var missing = new List<string>();
            foreach (var e in journal.Entries.Where(x => x.Action == InstallAction.Add))
            {
                var segs = e.Target.Split('/');
                var cur = root; var rel = "";
                for (int s = 0; s < segs.Length - 1; s++)
                {
                    cur = Path.Combine(cur, segs[s]);
                    rel = rel.Length == 0 ? segs[s] : rel + "/" + segs[s];
                    if (!Directory.Exists(cur) && !missing.Contains(rel, StringComparer.OrdinalIgnoreCase)) missing.Add(rel);
                }
            }
            journal.CreatedDirectories = missing;
            JsonStore.Save(journalFile, journal); // write-ahead: originals + dirs are now known
            foreach (var d in missing) Directory.CreateDirectory(PathGuard.ResolveInside(root, d));

            // 3) apply
            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (file, target, source) = files[i];
                await ApplyFileAsync(pkg, root, file, target, source, ct);
                progress?.Report(new(40 + 50.0 * (i + 1) / files.Count, $"نصب فایل: {target}"));
                if (TestHookAfterFileApplied is not null) await TestHookAfterFileApplied(target);
            }

            // 4) verify what is really on disk
            if (opt.VerifyAfterInstall)
                foreach (var e in journal.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var h = await HashUtil.Sha256FileAsync(PathGuard.ResolveInside(root, e.Target), ct);
                    if (!HashUtil.Eq(h, e.NewSha256))
                        throw new SonicException(ErrorCode.HashMismatch, $"پس از نصب، فایل «{e.Target}» با نسخه فارسی‌ساز یکی نیست.");
                }
            progress?.Report(new(95, "ثبت اطلاعات نصب…"));

            record = new InstallRecord
            {
                InstallId = installId, PatchId = m.Id, PatchName = m.Name, PatchVersion = m.Version,
                GameId = game.Id, GamePath = root, GameVersionAtInstall = report.GameVersion,
                InstalledAt = DateTimeOffset.Now, PackageSha256 = packageSha, Source = opt.Source, BackupDir = backupRel,
                CreatedDirectories = journal.CreatedDirectories.ToList(),
                Files = journal.Entries.Select(e => new InstalledFile
                {
                    Target = e.Target, Action = e.Action, InstalledSha256 = e.NewSha256,
                    OriginalSha256 = e.OriginalSha256, BackupFile = e.BackupFile,
                    Size = new FileInfo(PathGuard.ResolveInside(root, e.Target)).Length,
                }).ToList(),
            };
            _store.Save(record);
        }
        catch (Exception ex) when (ex is not SimulatedCrashException)
        {
            _log.Error($"نصب «{m.Name}» ناموفق بود؛ بازگردانی تغییرات…", ex);
            var rb = await RollbackRunner.RunAsync(journal, _paths, _log);
            if (rb.Success) TryDelete(journalFile);
            else
            {
                foreach (var p in rb.Problems) _log.Error("بازگردانی ناقص: " + p);
                throw new SonicException(ErrorCode.RollbackIncomplete,
                    "نصب ناموفق بود و بازگردانی کامل انجام نشد. برنامه را دوباره باز کنید تا بازیابی خودکار تلاش کند. جزئیات: " + string.Join(" | ", rb.Problems), ex);
            }
            if (ex is OperationCanceledException or SonicException) throw;
            if (ex is UnauthorizedAccessException)
                throw new SonicException(ErrorCode.InstallFailed,
                    "برنامه اجازه نوشتن در پوشه بازی را ندارد؛ تغییرات بازگردانی شد. برنامه را با «Run as administrator» اجرا کنید یا مجوز پوشه بازی را اصلاح کنید.", ex);
            throw new SonicException(ErrorCode.InstallFailed, "نصب با خطا مواجه شد و تغییرات بازگردانی شد: " + ex.Message, ex);
        }

        TryDelete(journalFile);
        progress?.Report(new(100, "نصب با موفقیت انجام شد."));
        _log.Info($"نصب «{m.Name}» کامل شد.");
        return record;
    }

    static async Task ApplyFileAsync(PatchPackage pkg, string root, ManifestFile file, string target, string source, CancellationToken ct)
    {
        var full = PathGuard.ResolveInside(root, target);
        var tmp = full + RollbackRunner.TempSuffix;
        var declared = pkg.EntryLength(source);
        long written = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var src = pkg.OpenEntry(source))
        await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buf = new byte[81920];
            int n;
            while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                written += n;
                if (written > declared) throw new SonicException(ErrorCode.HashMismatch, $"حجم فایل «{target}» با بسته نمی‌خواند.");
                hash.AppendData(buf, 0, n);
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            }
            await dst.FlushAsync(ct).ConfigureAwait(false);
        }
        if (written != declared || !HashUtil.Eq(Convert.ToHexStringLower(hash.GetHashAndReset()), file.Sha256))
        {
            TryDelete(tmp);
            throw new SonicException(ErrorCode.HashMismatch, $"هش فایل «{target}» هنگام نوشتن درست نبود.");
        }
        if (file.Action == InstallAction.Replace)
        {
            RollbackRunner.ClearReadOnly(full);
            File.Move(tmp, full, overwrite: true);
        }
        else
        {
            if (File.Exists(full)) { TryDelete(tmp); throw new SonicException(ErrorCode.Conflict, $"فایل «{target}» هم‌اکنون وجود دارد."); }
            File.Move(tmp, full, overwrite: false);
        }
    }

    static void TryDelete(string file)
    {
        try { RollbackRunner.DeleteFile(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
