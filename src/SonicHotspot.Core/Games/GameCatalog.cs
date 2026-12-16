using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SonicHotspot.Core;

/// <summary>Built-in games (embedded games.json) merged with user-supplied games.d/*.json (user entries override by id).</summary>
public sealed partial class GameCatalog
{
    readonly Dictionary<string, GameDefinition> _games;
    public IReadOnlyList<GameDefinition> Games => _games.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();

    GameCatalog(Dictionary<string, GameDefinition> games) => _games = games;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,62}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    public GameDefinition? Find(string? id) => id is not null && _games.TryGetValue(id, out var g) ? g : null;

    public static GameCatalog Load(string? userDir = null, OperationLog? log = null)
    {
        var map = new Dictionary<string, GameDefinition>(StringComparer.OrdinalIgnoreCase);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("SonicHotspot.Core.Data.games.json")
                       ?? throw new InvalidOperationException("games.json resource missing"))
        using (var r = new StreamReader(s))
            foreach (var g in ParseGames(r.ReadToEnd(), "games.json", log)) map[g.Id] = g;

        if (userDir is not null && Directory.Exists(userDir))
            foreach (var file in Directory.EnumerateFiles(userDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    foreach (var g in ParseGames(File.ReadAllText(file), Path.GetFileName(file), log)) map[g.Id] = g;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log?.Warn($"فایل بازی کاربر خوانده نشد: {Path.GetFileName(file)}");
                }
            }
        return new GameCatalog(map);
    }

    static IEnumerable<GameDefinition> ParseGames(string json, string origin, OperationLog? log)
    {
        List<GameDefinition> list;
        try
        {
            var trimmed = json.TrimStart();
            list = trimmed.StartsWith('[')
                ? JsonStore.Deserialize<List<GameDefinition>>(json)
                : new List<GameDefinition> { JsonStore.Deserialize<GameDefinition>(json) };
        }
        catch (JsonException ex)
        {
            log?.Warn($"فایل تعریف بازی نامعتبر است ({origin}): {ex.Message}");
            yield break;
        }
        foreach (var g in list)
        {
            if (!IsValidId(g.Id) || string.IsNullOrWhiteSpace(g.Name) || g.ExecutableNames.Count == 0
                || g.ExecutableNames.Any(e => !IsSafeExe(e)))
            {
                log?.Warn($"تعریف بازی ناقص یا ناامن نادیده گرفته شد ({origin}): {g.Id}");
                continue;
            }
            yield return g;
        }
    }

    static bool IsSafeExe(string e)
    {
        try { PathGuard.NormalizeRelative(e); return true; } catch (SonicException) { return false; }
    }
}
