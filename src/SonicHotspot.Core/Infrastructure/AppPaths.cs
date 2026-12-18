namespace SonicHotspot.Core;

/// <summary>All on-disk locations used by the app. A custom root makes everything testable.</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string GameRegistryFile => Path.Combine(Root, "game-paths.json");
    public string UserGamesDir => Path.Combine(Root, "games.d");
    public string InstallsDir => Path.Combine(Root, "installs");
    public string BackupsDir => Path.Combine(Root, "backups");
    public string JournalDir => Path.Combine(Root, "journal");
    public string LogsDir => Path.Combine(Root, "logs");
    public string LocksDir => Path.Combine(Root, "locks");
    public string LibraryDir => Path.Combine(Root, "library");
    public string DownloadsDir => Path.Combine(Root, "downloads");

    /// <summary>True when all data lives next to the program (portable zip).</summary>
    public bool IsPortable { get; }

    public const string PortableFlagFile = "portable.flag";

    public AppPaths(string root, bool isPortable = false)
    {
        Root = Path.GetFullPath(root);
        IsPortable = isPortable;
    }

    public static AppPaths Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SonicHotspot", "PersianManager"));

    /// <summary>
    /// Portable mode: if a "portable.flag" file sits next to the program and its "Data" folder is writable,
    /// everything (settings, backups, logs) is stored there. Otherwise the normal per-user folder is used.
    /// </summary>
    public static AppPaths Resolve(string? programDirectory)
    {
        if (!string.IsNullOrEmpty(programDirectory) && File.Exists(Path.Combine(programDirectory, PortableFlagFile)))
        {
            var data = Path.Combine(programDirectory, "Data");
            if (IsWritable(data)) return new AppPaths(data, isPortable: true);
        }
        return Default();
    }

    static bool IsWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void EnsureCreated()
    {
        foreach (var d in new[] { Root, UserGamesDir, InstallsDir, BackupsDir, JournalDir, LogsDir, LocksDir, LibraryDir, DownloadsDir })
            Directory.CreateDirectory(d);
    }

    public string LockFor(string gameId) => Path.Combine(LocksDir, SafeName(gameId) + ".lock");

    internal static string SafeName(string s)
    {
        var chars = s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return new string(chars);
    }
}
