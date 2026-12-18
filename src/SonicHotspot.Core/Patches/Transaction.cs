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
                DeleteFile(tmp);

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
                    DeleteFile(target);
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
            TryDeleteDir(backupRoot, log);
            TryDeleteParentsUpTo(backupRoot, paths.BackupsDir);
        }
        return new RollbackResult(problems.Count == 0, problems);
    }

    public static async Task RestoreFileAsync(string backup, string target, string expectedSha)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var tmp = target + TempSuffix;
        DeleteFile(tmp); // a leftover (possibly read-only) temp file from an interrupted run must not block the copy
        File.Copy(backup, tmp, overwrite: true); // keeps the original file's attributes (e.g. read-only)
        if (!HashUtil.Eq(await HashUtil.Sha256FileAsync(tmp), expectedSha))
        {
            DeleteFile(tmp);
            throw new SonicException(ErrorCode.BackupFailed, "فایل بازگردانی‌شده با نسخه اصلی مطابقت ندارد.");
        }
        if (File.Exists(target)) ClearReadOnly(target);
        File.Move(tmp, target, overwrite: true);
    }

    /// <summary>
    /// Clears the read-only attribute of a file or folder. File.Copy copies attributes, so a backup of a read-only game
    /// file is read-only too – and Windows refuses to delete or overwrite read-only files.
    /// </summary>
    public static void ClearReadOnly(string path)
    {
        try
        {
            var a = File.GetAttributes(path);
            if ((a & FileAttributes.ReadOnly) == 0) return;
            var n = a & ~FileAttributes.ReadOnly;
            File.SetAttributes(path, n == 0 ? FileAttributes.Normal : n);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
    }

    /// <summary>Deletes a file (if it exists), clearing the read-only attribute first.</summary>
    public static void DeleteFile(string path)
    {
        if (!File.Exists(path)) return;
        ClearReadOnly(path);
        File.Delete(path);
    }

    public static void ClearReadOnlyTree(string dir)
    {
        foreach (var e in Directory.EnumerateFileSystemEntries(dir, "*", SearchOption.AllDirectories)) ClearReadOnly(e);
        ClearReadOnly(dir);
    }

    /// <summary>Deletes a folder tree we own (backups). Returns false – and logs – instead of leaving the failure unnoticed.</summary>
    public static bool TryDeleteDir(string dir, OperationLog? log = null)
    {
        try
        {
            if (!Directory.Exists(dir)) return true;
            ClearReadOnlyTree(dir);
            Directory.Delete(dir, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Warn($"پوشه پشتیبان کامل پاک نشد (باید دستی پاک شود): {dir} — {ex.Message}");
            return false;
        }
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
