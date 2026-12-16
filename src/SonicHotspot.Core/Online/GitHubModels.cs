using System.Text.Json.Serialization;

namespace SonicHotspot.Core;

public sealed record GitHubAsset
{
    public string Name { get; init; } = "";
    public long Size { get; init; }
    [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; init; } = "";
    /// <summary>"sha256:&lt;hex&gt;" when GitHub provides it.</summary>
    public string? Digest { get; init; }
}

public sealed record GitHubRelease
{
    [JsonPropertyName("tag_name")] public string TagName { get; init; } = "";
    public string? Name { get; init; }
    public string? Body { get; init; }
    public bool Draft { get; init; }
    public bool Prerelease { get; init; }
    [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; init; }
    public List<GitHubAsset> Assets { get; init; } = new();
}

/// <summary>Entry of the patches.json index attached to a release of the patch repository.</summary>
public sealed record PatchIndexEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string GameId { get; init; } = "";
    public string Version { get; init; } = "";
    public List<string> CompatibleGameVersions { get; init; } = new();
    public string? Description { get; init; }
    public DateOnly? ReleaseDate { get; init; }
    /// <summary>Name of the .zip asset in the same release.</summary>
    public string Asset { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long Size { get; init; }
}

public sealed class PatchIndex
{
    public int SchemaVersion { get; init; } = 1;
    public List<PatchIndexEntry> Patches { get; init; } = new();
}

public sealed record RemotePatch(PatchIndexEntry Entry, string DownloadUrl, string ReleaseTag, string Repository);

public sealed record AppUpdateInfo(
    string CurrentVersion, string LatestVersion, bool IsNewer, string Notes, string ReleaseUrlTag,
    GitHubAsset? InstallerAsset, GitHubAsset? PortableAsset, string? InstallerSha256, string? PortableSha256);
