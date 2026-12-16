using System.Text.Json;

namespace SonicHotspot.Core;

public sealed record DetectedGame(GameDefinition Game, string Folder, string Store, string? Version);

public sealed class LocatorSources
{
    public List<string> SteamRoots { get; init; } = new();
    public string? EpicManifestsDir { get; init; }

    /// <summary>Real Windows locations (registry + default folders). Returns empty lists on other OSes.</summary>
    public static LocatorSources FromSystem()
    {
        var steam = new List<string>();
        string? epic = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var k1 = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                if (k1?.GetValue("SteamPath") is string p1) steam.Add(p1.Replace('/', '\\'));
                using var k2 = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
                if (k2?.GetValue("InstallPath") is string p2) steam.Add(p2);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf86)) steam.Add(Path.Combine(pf86, "Steam"));
            var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrEmpty(pd)) epic = Path.Combine(pd, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        }
        return new LocatorSources { SteamRoots = steam.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), EpicManifestsDir = epic };
    }
}

/// <summary>Finds installed Sonic games in Steam libraries and the Epic Games launcher. Manual selection always remains available.</summary>
public sealed class GameLocator
{
    readonly LocatorSources _src;
    readonly GameValidator _validator;
    readonly OperationLog? _log;

    public GameLocator(LocatorSources sources, GameValidator? validator = null, OperationLog? log = null)
    {
        _src = sources;
        _validator = validator ?? new GameValidator();
        _log = log;
    }

    static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public IReadOnlyList<DetectedGame> Detect(IEnumerable<GameDefinition> games)
    {
        var defs = games.ToList();
        var found = new List<DetectedGame>();
        foreach (var (name, folder, appId, store) in EnumerateSteam().Concat(EnumerateEpic()))
        {
            foreach (var def in defs)
            {
                var names = (store == "Steam" ? def.SteamNames : def.EpicNames).Append(def.Name).Select(Norm);
                var match = (appId is not null && def.SteamAppId is not null && def.SteamAppId.ToString() == appId)
                            || names.Contains(Norm(name));
                if (!match) continue;
                var v = _validator.Validate(def, folder);
                if (v.IsValid && found.All(f => !(f.Game.Id == def.Id && string.Equals(f.Folder, folder, PathGuard.PathComparison))))
                    found.Add(new DetectedGame(def, Path.GetFullPath(folder), store, v.Version));
            }
        }
        return found;
    }

    IEnumerable<(string name, string folder, string? appId, string store)> EnumerateSteam()
    {
        var libraries = new List<string>();
        foreach (var root in _src.SteamRoots.Where(Directory.Exists))
        {
            libraries.Add(root);
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                var lf = VdfParser.Parse(File.ReadAllText(vdf)).Node("libraryfolders");
                if (lf is null) continue;
                foreach (var entry in lf.Items.Values.OfType<VdfNode>())
                    if (entry.Str("path") is { Length: > 0 } p) libraries.Add(p);
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
            {
                _log?.Warn($"libraryfolders.vdf خوانده نشد: {ex.Message}");
            }
        }

        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                (string, string, string?, string)? item = null;
                try
                {
                    var st = VdfParser.Parse(File.ReadAllText(acf)).Node("AppState");
                    var name = st?.Str("name");
                    var dir = st?.Str("installdir");
                    if (name is not null && dir is not null)
                    {
                        var folder = Path.Combine(apps, "common", dir);
                        if (Directory.Exists(folder)) item = (name, folder, st!.Str("appid"), "Steam");
                    }
                }
                catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
                {
                    _log?.Warn($"فایل {Path.GetFileName(acf)} خوانده نشد.");
                }
                if (item is { } v) yield return v;
            }
        }
    }

    IEnumerable<(string name, string folder, string? appId, string store)> EnumerateEpic()
    {
        var dir = _src.EpicManifestsDir;
        if (dir is null || !Directory.Exists(dir)) yield break;
        foreach (var file in Directory.EnumerateFiles(dir, "*.item"))
        {
            (string, string, string?, string)? item = null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var name = doc.RootElement.TryGetProperty("DisplayName", out var n) ? n.GetString() : null;
                var loc = doc.RootElement.TryGetProperty("InstallLocation", out var l) ? l.GetString() : null;
                if (name is not null && loc is not null && Directory.Exists(loc)) item = (name, loc, null, "Epic");
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _log?.Warn($"فایل Epic خوانده نشد: {Path.GetFileName(file)}");
            }
            if (item is { } v) yield return v;
        }
    }
}
