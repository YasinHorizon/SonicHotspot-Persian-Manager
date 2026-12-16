namespace SonicHotspot.Core;

public enum UninstallStep
{
    /// <summary>Put the backed-up original back.</summary>
    Restore,
    /// <summary>Delete a file the patch added.</summary>
    Delete,
    /// <summary>Already in the desired state (e.g. interrupted earlier run).</summary>
    AlreadyDone,
    /// <summary>Changed after install (game update / user edit) – kept untouched.</summary>
    PreserveModified,
    /// <summary>Changed after install but the user asked to restore the original anyway.</summary>
    RestoreModified,
}

public sealed record UninstallItem(string Target, InstallAction Action, UninstallStep Step, string Note);

public sealed class UninstallPlan
{
    public required InstallRecord Record { get; init; }
    public List<UninstallItem> Items { get; } = new();
    public List<PreflightIssue> Blocking { get; } = new();
    public bool CanProceed => Blocking.Count == 0;
    public int ModifiedCount => Items.Count(i => i.Step is UninstallStep.PreserveModified or UninstallStep.RestoreModified);
}

public sealed record UninstallResult(List<string> Restored, List<string> Deleted, List<string> Preserved);

public sealed class UninstallEngine
{
    readonly AppPaths _paths;
    readonly InstallStore _store;
    readonly OperationLog _log;
    readonly IProcessChecker _proc;

    public UninstallEngine(AppPaths paths, InstallStore store, OperationLog log, IProcessChecker? proc = null)
    {
        _paths = paths; _store = store; _log = log; _proc = proc ?? new ProcessChecker();
    }

    /// <summary>Read-only analysis of what an uninstall would do. Changes nothing.</summary>
    public async Task<UninstallPlan> PlanAsync(InstallRecord rec, bool restoreModifiedFiles = false, CancellationToken ct = default)
    {
        var plan = new UninstallPlan { Record = rec };
        if (!Directory.Exists(rec.GamePath))
        {
            plan.Blocking.Add(new(IssueSeverity.Error, ErrorCode.InvalidGameFolder, "پوشه بازی دیگر وجود ندارد. اگر بازی حذف شده، فقط ثبت این نصب را پاک کنید."));
            return plan;
        }
        var backupRoot = Path.Combine(_paths.BackupsDir, rec.BackupDir);

        foreach (var f in rec.Files)
        {
            ct.ThrowIfCancellationRequested();
            string full;
            try { full = PathGuard.ResolveInside(rec.GamePath, f.Target); }
            catch (SonicException ex) { plan.Blocking.Add(new(IssueSeverity.Error, ex.Code, ex.Message)); continue; }

            var current = File.Exists(full) ? await HashUtil.Sha256FileAsync(full, ct) : null;

            if (f.Action == InstallAction.Add)
            {
                if (current is null) plan.Items.Add(new(f.Target, f.Action, UninstallStep.AlreadyDone, "قبلاً حذف شده است."));
                else if (HashUtil.Eq(current, f.InstalledSha256)) plan.Items.Add(new(f.Target, f.Action, UninstallStep.Delete, "فایل افزوده‌شده توسط فارسی‌ساز حذف می‌شود."));
                else plan.Items.Add(new(f.Target, f.Action, UninstallStep.PreserveModified, "بعد از نصب تغییر کرده؛ دست‌نخورده می‌ماند."));
                continue;
            }

            UninstallStep step;
            string note;
            if (HashUtil.Eq(current, f.OriginalSha256)) { step = UninstallStep.AlreadyDone; note = "فایل هم‌اکنون نسخه اصلی است."; }
            else if (current is null) { step = UninstallStep.Restore; note = "فایل وجود ندارد؛ نسخه اصلی بازگردانده می‌شود."; }
            else if (HashUtil.Eq(current, f.InstalledSha256)) { step = UninstallStep.Restore; note = "نسخه اصلی بازگردانده می‌شود."; }
            else if (restoreModifiedFiles) { step = UninstallStep.RestoreModified; note = "فایل بعد از نصب تغییر کرده بود؛ طبق درخواست شما با نسخه اصلی (قدیمی) جایگزین می‌شود."; }
            else { step = UninstallStep.PreserveModified; note = "فایل بعد از نصب تغییر کرده (مثلاً به‌روزرسانی بازی)؛ دست‌نخورده می‌ماند."; }
            plan.Items.Add(new(f.Target, f.Action, step, note));

            if (step is UninstallStep.Restore or UninstallStep.RestoreModified)
            {
                var bak = f.BackupFile is null ? null : Path.Combine(backupRoot, PathGuard.ToNative(f.BackupFile));
                if (bak is null || !File.Exists(bak))
                    plan.Blocking.Add(new(IssueSeverity.Error, ErrorCode.BackupMissing, $"نسخه پشتیبان فایل «{f.Target}» پیدا نشد؛ بازگردانی ممکن نیست."));
                else if (!HashUtil.Eq(await HashUtil.Sha256FileAsync(bak, ct), f.OriginalSha256))
                    plan.Blocking.Add(new(IssueSeverity.Error, ErrorCode.BackupMissing, $"نسخه پشتیبان فایل «{f.Target}» خراب است؛ بازگردانی متوقف شد تا فایل بازی خراب نشود."));
            }
        }
        return plan;
    }

    public async Task<UninstallResult> UninstallAsync(
        InstallRecord rec, GameDefinition? game, UninstallOptions options,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (!options.Confirmed)
            throw new SonicException(ErrorCode.NotConfirmed, "حذف فارسی‌ساز بدون تأیید کاربر انجام نمی‌شود.");
        if (game is not null && _proc.IsRunning(game, rec.GamePath))
            throw new SonicException(ErrorCode.GameRunning, "بازی در حال اجراست. ابتدا آن را کامل ببندید.");

        using var gameLock = OperationLock.Acquire(_paths.LockFor(rec.GameId));
        var plan = await PlanAsync(rec, options.RestoreModifiedFiles, ct);
        if (plan.Blocking.FirstOrDefault() is { } b) throw new SonicException(b.Code, b.Message);

        _log.Info($"شروع حذف «{rec.PatchName}» از {rec.GameId}");
        var backupRoot = Path.Combine(_paths.BackupsDir, rec.BackupDir);
        var restored = new List<string>(); var deleted = new List<string>(); var preserved = new List<string>();

        for (int i = 0; i < plan.Items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = plan.Items[i];
            var f = rec.Files.First(x => x.Target == item.Target);
            var full = PathGuard.ResolveInside(rec.GamePath, f.Target);
            switch (item.Step)
            {
                case UninstallStep.Restore:
                case UninstallStep.RestoreModified:
                    await RollbackRunner.RestoreFileAsync(Path.Combine(backupRoot, PathGuard.ToNative(f.BackupFile!)), full, f.OriginalSha256!);
                    restored.Add(f.Target);
                    break;
                case UninstallStep.Delete:
                    RollbackRunner.ClearReadOnly(full);
                    File.Delete(full);
                    deleted.Add(f.Target);
                    break;
                case UninstallStep.PreserveModified:
                    preserved.Add(f.Target);
                    _log.Warn($"فایل «{f.Target}» تغییر کرده بود و حفظ شد.");
                    break;
            }
            progress?.Report(new(90.0 * (i + 1) / Math.Max(1, plan.Items.Count), $"حذف: {f.Target}"));
        }

        foreach (var d in rec.CreatedDirectories.OrderByDescending(x => x.Length))
        {
            try
            {
                var dir = PathGuard.ResolveInside(rec.GamePath, d);
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SonicException) { }
        }

        _store.Delete(rec.GameId, rec.PatchId);
        RollbackRunner.TryDeleteDir(backupRoot);
        RollbackRunner.TryDeleteParentsUpTo(backupRoot, _paths.BackupsDir);
        progress?.Report(new(100, "حذف کامل شد."));
        _log.Info($"حذف «{rec.PatchName}» کامل شد؛ {restored.Count} فایل بازگردانده، {deleted.Count} فایل حذف، {preserved.Count} فایل حفظ شد.");
        return new UninstallResult(restored, deleted, preserved);
    }

    /// <summary>Only forget the install record + backups (for when the game itself was removed). Touches no game files.</summary>
    public void ForgetInstall(InstallRecord rec, bool confirmed)
    {
        if (!confirmed) throw new SonicException(ErrorCode.NotConfirmed, "این کار بدون تأیید کاربر انجام نمی‌شود.");
        _store.Delete(rec.GameId, rec.PatchId);
        var backupRoot = Path.Combine(_paths.BackupsDir, rec.BackupDir);
        RollbackRunner.TryDeleteDir(backupRoot);
        RollbackRunner.TryDeleteParentsUpTo(backupRoot, _paths.BackupsDir);
        _log.Info($"ثبت نصب «{rec.PatchName}» پاک شد (بدون تغییر فایل‌های بازی).");
    }
}
