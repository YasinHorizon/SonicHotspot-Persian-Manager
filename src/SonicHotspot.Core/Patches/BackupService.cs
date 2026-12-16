namespace SonicHotspot.Core;

public sealed record BackupInfo(InstallRecord Record, string Path, long SizeBytes, int FileCount);

/// <summary>Read-only view of the backups that belong to installed patches, plus integrity checks.</summary>
public sealed class BackupService
{
    readonly AppPaths _paths;
    readonly InstallStore _store;

    public BackupService(AppPaths paths, InstallStore store) { _paths = paths; _store = store; }

    public IReadOnlyList<BackupInfo> List()
    {
        var res = new List<BackupInfo>();
        foreach (var r in _store.ListAll())
        {
            var dir = System.IO.Path.Combine(_paths.BackupsDir, r.BackupDir);
            long size = 0; int count = 0;
            if (Directory.Exists(dir))
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) { size += new FileInfo(f).Length; count++; }
            res.Add(new BackupInfo(r, dir, size, count));
        }
        return res;
    }

    /// <summary>Re-hashes every backup file; returns human-readable problems (empty = healthy).</summary>
    public async Task<List<string>> VerifyAsync(InstallRecord r, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var dir = System.IO.Path.Combine(_paths.BackupsDir, r.BackupDir);
        foreach (var f in r.Files.Where(x => x.Action == InstallAction.Replace))
        {
            var bak = f.BackupFile is null ? null : System.IO.Path.Combine(dir, PathGuard.ToNative(f.BackupFile));
            if (bak is null || !File.Exists(bak)) problems.Add($"نسخه پشتیبان «{f.Target}» وجود ندارد.");
            else if (!HashUtil.Eq(await HashUtil.Sha256FileAsync(bak, ct), f.OriginalSha256)) problems.Add($"نسخه پشتیبان «{f.Target}» خراب است.");
        }
        return problems;
    }
}
