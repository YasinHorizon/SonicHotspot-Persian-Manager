namespace SonicHotspot.PatchBuilder;

/// <summary>Human-editable configuration used to create one validated Sonic Hotspot patch package.</summary>
public sealed class PatchBuildConfig
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "1.0.0";
    public string GameId { get; set; } = "";
    public string? Author { get; set; }
    public string? Description { get; set; }
    public DateOnly? ReleaseDate { get; set; }
    public List<string> CompatibleGameVersions { get; set; } = new();
    public List<string> RequiredGameFiles { get; set; } = new();
    public string SourceDirectory { get; set; } = "payload";
    public string? OriginalGameDirectory { get; set; }
    public bool CaptureOriginalHashes { get; set; }
    public List<PatchBuildFile> Files { get; set; } = new();
}

public sealed class PatchBuildFile
{
    /// <summary>Path relative to SourceDirectory.</summary>
    public string Source { get; set; } = "";
    /// <summary>Path relative to the game's installation directory.</summary>
    public string Target { get; set; } = "";
    /// <summary>replace or add.</summary>
    public string Action { get; set; } = "replace";
    /// <summary>Optional known SHA-256 hashes of the clean original game file.</summary>
    public List<string> OriginalSha256 { get; set; } = new();
}
