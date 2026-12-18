namespace SonicHotspot.Core;

public sealed record LibraryEntry(PatchManifest Manifest, string PackagePath, long SizeBytes, DateTimeOffset ImportedAt, string? Source);

sealed class LibraryMeta
{
    public string? Source { get; set; }
    public string? Sha256 { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
}

/// <summary>Local store of validated patch packages (imported from disk or downloaded from GitHub Releases).</summary>
public sealed class PatchLibrary
{
    readonly string _dir;
    readonly OperationLog _log;

    public PatchLibrary(string libraryDir, OperationLog log) { _dir = libraryDir; _log = log; }

    /// <summary>Validates the package first; only a valid package is copied in.</summary>
    public LibraryEntry Import(string zipPath, string? source = null)
    {
        using var pkg = PatchPackage.Open(zipPath);
        var m = pkg.Manifest;
        var dir = Path.Combine(_dir, AppPaths.SafeName(m.Id), AppPaths.SafeName(m.Version));
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, $"{AppPaths.SafeName(m.Id)}-{AppPaths.SafeName(m.Version)}.zip");
        if (!string.Equals(Path.GetFullPath(zipPath), Path.GetFullPath(dest), PathGuard.PathComparison))
        {
            var tmp = dest + ".tmp";
            RollbackRunner.DeleteFile(tmp);
            File.Copy(zipPath, tmp, overwrite: true);
            RollbackRunner.ClearReadOnly(tmp);   // the copy keeps the source's read-only flag; the library must be able to replace/remove it
            RollbackRunner.ClearReadOnly(dest);  // replacing an older copy
            File.Move(tmp, dest, overwrite: true);
        }
        var meta = new LibraryMeta { Source = source ?? "file", ImportedAt = DateTimeOffset.Now, Sha256 = HashUtil.Sha256FileAsync(dest).GetAwaiter().GetResult() };
        JsonStore.Save(dest + ".meta.json", meta);
        _log.Info($"بسته «{m.Name}» {m.Version} به کتابخانه افزوده شد.");
        return new LibraryEntry(m, dest, new FileInfo(dest).Length, meta.ImportedAt, meta.Source);
    }

    public IReadOnlyList<LibraryEntry> List()
    {
        var res = new List<LibraryEntry>();
        if (!Directory.Exists(_dir)) return res;
        foreach (var zip in Directory.EnumerateFiles(_dir, "*.zip", SearchOption.AllDirectories))
        {
            try
            {
                using var pkg = PatchPackage.Open(zip);
                var meta = JsonStore.Load<LibraryMeta>(zip + ".meta.json");
                res.Add(new LibraryEntry(pkg.Manifest, zip, pkg.FileSize, meta?.ImportedAt ?? File.GetCreationTimeUtc(zip), meta?.Source));
            }
            catch (SonicException ex)
            {
                _log.Warn($"بسته کتابخانه نادیده گرفته شد ({Path.GetFileName(zip)}): {ex.Message}");
            }
        }
        return res;
    }

    public void Remove(LibraryEntry e)
    {
        foreach (var f in new[] { e.PackagePath, e.PackagePath + ".meta.json" })
            RollbackRunner.DeleteFile(f);
    }
}
