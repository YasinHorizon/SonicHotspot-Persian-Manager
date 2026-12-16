namespace SonicHotspot.Core;

/// <summary>Persistent list of installed patches: installs/&lt;gameId&gt;/&lt;patchId&gt;.json</summary>
public sealed class InstallStore
{
    readonly string _dir;
    public InstallStore(string installsDir) => _dir = installsDir;

    string FileFor(string gameId, string patchId) =>
        Path.Combine(_dir, AppPaths.SafeName(gameId), AppPaths.SafeName(patchId) + ".json");

    public InstallRecord? Get(string gameId, string patchId) => JsonStore.Load<InstallRecord>(FileFor(gameId, patchId));

    public void Save(InstallRecord r) => JsonStore.Save(FileFor(r.GameId, r.PatchId), r);

    public void Delete(string gameId, string patchId)
    {
        var f = FileFor(gameId, patchId);
        if (File.Exists(f)) File.Delete(f);
    }

    public IReadOnlyList<InstallRecord> ListAll()
    {
        var list = new List<InstallRecord>();
        if (!Directory.Exists(_dir)) return list;
        foreach (var f in Directory.EnumerateFiles(_dir, "*.json", SearchOption.AllDirectories))
        {
            try { if (JsonStore.Load<InstallRecord>(f) is { } r) list.Add(r); }
            catch (SonicException) { /* a corrupt record must not hide the others */ }
        }
        return list.OrderBy(r => r.InstalledAt).ToList();
    }

    public IReadOnlyList<InstallRecord> ListForGame(string gameId) =>
        ListAll().Where(r => string.Equals(r.GameId, gameId, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Which installed patch (if any) owns this game-relative target path?</summary>
    public InstallRecord? FindOwner(string gameId, string normalizedTarget) =>
        ListForGame(gameId).FirstOrDefault(r => r.Files.Any(f =>
            string.Equals(PathGuard.NormalizeRelative(f.Target), normalizedTarget, StringComparison.OrdinalIgnoreCase)));
}
