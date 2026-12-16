namespace SonicHotspot.Core;

public sealed class AppSettings
{
    /// <summary>GitHub "owner/repo" whose Releases publish Persian patches (empty = not configured).</summary>
    public string? PatchRepository { get; set; }
    /// <summary>GitHub "owner/repo" whose Releases publish new versions of this app.</summary>
    public string? AppRepository { get; set; }
    public bool IncludePrereleases { get; set; }
    public bool CheckUpdatesOnStart { get; set; } = true;
    /// <summary>dark | light</summary>
    public string Theme { get; set; } = "dark";
}

public sealed class SettingsStore
{
    readonly string _file;
    public AppSettings Current { get; private set; }

    public SettingsStore(string file)
    {
        _file = file;
        try { Current = JsonStore.Load<AppSettings>(file) ?? new AppSettings(); }
        catch (SonicException) { Current = new AppSettings(); }
    }

    public void Save() => JsonStore.Save(_file, Current);

    public static bool IsValidRepo(string? s) =>
        s is not null && System.Text.RegularExpressions.Regex.IsMatch(s, @"^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$");
}
