namespace SonicHotspot.Core;

public sealed record JournalEntry
{
    public string Target { get; init; } = "";
    public InstallAction Action { get; set; }
    public string NewSha256 { get; init; } = "";
    public string? OriginalSha256 { get; set; }
    public string? BackupFile { get; set; }
}

/// <summary>Write-ahead journal for an install. If the process dies mid-install, the journal is enough to undo everything.</summary>
public sealed record TransactionJournal
{
    public string TransactionId { get; init; } = "";
    public string GameId { get; init; } = "";
    public string PatchId { get; init; } = "";
    public string GamePath { get; init; } = "";
    public string BackupDir { get; init; } = "";
    public DateTimeOffset Started { get; init; }
    public List<JournalEntry> Entries { get; init; } = new();
    public List<string> CreatedDirectories { get; set; } = new();
}

public sealed record RollbackResult(bool Success, List<string> Problems);

/// <summary>Idempotent rollback shared by failed installs and crash recovery.</summary>
public static class RollbackRunner
{
    public const string TempSuffix = ".sfa-tmp";

    public static async Task<RollbackResult> RunAsync(TransactionJournal j, AppPaths paths, OperationLog? log)
    {
        var problems = new List<string>();
        var root = j.GamePath;
        var backupRoot = Path.Combine(paths.BackupsDir, j.BackupDir);

        foreach (var e in Enumerable.Reverse(j.Entries))
        {
            string target;
            try { target = PathGuard.ResolveInside(root, e.Target); }
            catch (SonicException ex) { problems.Add($"{e.Target}: {ex.Message}"); continue; }

            try
            {
                var tmp = target + TempSuffix;
                if (File.Exists(tmp)) File.Delete(tmp);

                if (e.Action == InstallAction.Replace)
                {
                    if (e.OriginalSha256 is null || e.BackupFile is null) continue; // game file never touched
                    var current = File.Exists(target) ? await HashUtil.Sha256FileAsync(target) : null;
                    if (HashUtil.Eq(current, e.OriginalSha256)) continue; // already original
                    var bak = Path.Combine(backupRoot, PathGuard.ToNative(e.BackupFile));
                    if (!File.Exists(bak) || !HashUtil.Eq(await HashUtil.Sha256FileAsync(bak), e.OriginalSha256))
                    {
                        problems.Add($"{e.Target}: نسخه پشتیبان سالم پیدا نشد.");
                        continue;
                    }
                    await RestoreFileAsync(bak, target, e.OriginalSha256);
                    log?.Info($"بازگردانی شد: {e.Target}");
                }
                else if (File.Exists(target) && HashUtil.Eq(await HashUtil.Sha256FileAsync(target), e.NewSha256))
                {
                    ClearReadOnly(target);
                    File.Delete(target);
                    log?.Info($"فایل افزوده‌شده حذف شد: {e.Target}");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SonicException)
            {
                problems.Add($"{e.Target}: {ex.Message}");
            }
        }

        foreach (var d in j.CreatedDirectories.OrderByDescending(x => x.Length))
        {
            try
            {
                var full = PathGuard.ResolveInside(root, d);
                if (Directory.Exists(full) && !Directory.EnumerateFileSystemEntries(full).Any()) Directory.Delete(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SonicException) { }
        }

        if (problems.Count == 0)
        {
            TryDeleteDir(backupRoot);
            TryDeleteParentsUpTo(backupRoot, paths.BackupsDir);
        }
        return new RollbackResult(problems.Count == 0, problems);
    }

    public static async Task RestoreFileAsync(string backup, string target, string expectedSha)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var tmp = target + TempSuffix;
        File.Copy(backup, tmp, overwrite: true);
        if (!HashUtil.Eq(await HashUtil.Sha256FileAsync(tmp), expectedSha))
        {
            File.Delete(tmp);
            throw new SonicException(ErrorCode.BackupFailed, "فایل بازگردانی‌شده با نسخه اصلی مطابقت ندارد.");
        }
        if (File.Exists(target)) ClearReadOnly(target);
        File.Move(tmp, target, overwrite: true);
    }

    public static void ClearReadOnly(string file)
    {
        var a = File.GetAttributes(file);
        if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, a & ~FileAttributes.ReadOnly);
    }

    public static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Remove now-empty backup parent folders (game/patch) but never the backups root.</summary>
    public static void TryDeleteParentsUpTo(string deletedDir, string stopAt)
    {
        var cur = Path.GetDirectoryName(deletedDir);
        var stop = Path.GetFullPath(stopAt);
        while (cur is not null && Path.GetFullPath(cur).Length > stop.Length && PathGuard.IsInside(stop, Path.GetFullPath(cur)))
        {
            try
            {
                if (Directory.Exists(cur) && !Directory.EnumerateFileSystemEntries(cur).Any()) Directory.Delete(cur);
                else break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { break; }
            cur = Path.GetDirectoryName(cur);
        }
    }
}
