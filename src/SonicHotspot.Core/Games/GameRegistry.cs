namespace SonicHotspot.Core;

/// <summary>Remembers the user's chosen/detected folder for every game.</summary>
public sealed class GameRegistry
{
    sealed class Data { public Dictionary<string, string> Paths { get; set; } = new(StringComparer.OrdinalIgnoreCase); }

    readonly string _file;
    readonly object _gate = new();
    Data _data;

    public GameRegistry(string file)
    {
        _file = file;
        _data = JsonStore.Load<Data>(file) ?? new Data();
        _data.Paths = new Dictionary<string, string>(_data.Paths, StringComparer.OrdinalIgnoreCase);
    }

    public string? Get(string gameId) { lock (_gate) return _data.Paths.GetValueOrDefault(gameId); }

    public void Set(string gameId, string path)
    {
        lock (_gate) { _data.Paths[gameId] = Path.GetFullPath(path); JsonStore.Save(_file, _data); }
    }

    public void Remove(string gameId)
    {
        lock (_gate) { if (_data.Paths.Remove(gameId)) JsonStore.Save(_file, _data); }
    }
}
