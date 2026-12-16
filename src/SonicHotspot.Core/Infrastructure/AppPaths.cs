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

    public AppPaths(string root) => Root = Path.GetFullPath(root);

    public static AppPaths Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SonicHotspot", "PersianManager"));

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
