namespace SonicHotspot.Core;

public enum InstallAction { Replace, Add }

/// <summary>A game the app knows about. Data-driven (Data/games.json + user games.d/*.json) so new games need no code.</summary>
public sealed record GameDefinition
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? NameFa { get; init; }
    /// <summary>Relative paths (any-of) of the game executable inside the game folder.</summary>
    public List<string> ExecutableNames { get; init; } = new();
    public List<string> SteamNames { get; init; } = new();
    public List<string> EpicNames { get; init; } = new();
    public long? SteamAppId { get; init; }
    public string? AccentColor { get; init; }
    public string? Description { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(NameFa) ? Name : NameFa!;
}

public sealed record PatchManifest
{
    public int SchemaVersion { get; init; } = 1;
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string GameId { get; init; } = "";
    public List<string> CompatibleGameVersions { get; init; } = new();
    public List<string> RequiredGameFiles { get; init; } = new();
    public DateOnly? ReleaseDate { get; init; }
    public string? Description { get; init; }
    public string? Author { get; init; }
    public List<ManifestFile> Files { get; init; } = new();
}

public sealed record ManifestFile
{
    /// <summary>Path of the payload inside the package zip.</summary>
    public string Source { get; init; } = "";
    /// <summary>Path relative to the game folder.</summary>
    public string Target { get; init; } = "";
    public InstallAction Action { get; init; } = InstallAction.Replace;
    public string Sha256 { get; init; } = "";
    /// <summary>Optional: accepted SHA-256 values of the ORIGINAL game file (strict compatibility check).</summary>
    public List<string> OriginalSha256 { get; init; } = new();
}

public sealed record InstalledFile
{
    public string Target { get; init; } = "";
    public InstallAction Action { get; init; }
    public string InstalledSha256 { get; init; } = "";
    public string? OriginalSha256 { get; init; }
    /// <summary>Backup file path relative to the install's backup folder.</summary>
    public string? BackupFile { get; init; }
    public long Size { get; init; }
}

public sealed record InstallRecord
{
    public string InstallId { get; init; } = "";
    public string PatchId { get; init; } = "";
    public string PatchName { get; init; } = "";
    public string PatchVersion { get; init; } = "";
    public string GameId { get; init; } = "";
    public string GamePath { get; init; } = "";
    public string? GameVersionAtInstall { get; init; }
    public DateTimeOffset InstalledAt { get; init; }
    public string? PackageSha256 { get; init; }
    public string? Source { get; init; }
    /// <summary>Backup folder relative to AppPaths.BackupsDir.</summary>
    public string BackupDir { get; init; } = "";
    public List<InstalledFile> Files { get; init; } = new();
    public List<string> CreatedDirectories { get; init; } = new();
}

public sealed record OperationProgress(double Percent, string Message);

public enum IssueSeverity { Info, Warning, Error }

public sealed record PreflightIssue(IssueSeverity Severity, ErrorCode Code, string Message);

public sealed class PreflightReport
{
    public List<PreflightIssue> Issues { get; } = new();
    public string? GameVersion { get; set; }
    public bool HasExecutableContent { get; set; }
    public bool IsUnverified { get; set; }
    public bool CanInstall => Issues.All(i => i.Severity != IssueSeverity.Error);
    public PreflightIssue? FirstError => Issues.FirstOrDefault(i => i.Severity == IssueSeverity.Error);

    internal void Error(ErrorCode c, string m) => Issues.Add(new(IssueSeverity.Error, c, m));
    internal void Warn(ErrorCode c, string m) => Issues.Add(new(IssueSeverity.Warning, c, m));
    internal void Info(string m) => Issues.Add(new(IssueSeverity.Info, ErrorCode.Unknown, m));
}

public sealed class InstallOptions
{
    /// <summary>User explicitly accepted that the package contains executable code (dll/exe/...).</summary>
    public bool AllowExecutableContent { get; set; }
    /// <summary>User explicitly accepted installing although compatibility could not be proven.</summary>
    public bool AllowUnverifiedCompatibility { get; set; }
    public bool VerifyAfterInstall { get; set; } = true;
    public string? Source { get; set; }
}

public sealed class UninstallOptions
{
    /// <summary>Must be true; the UI sets it only after the user confirmed the plan.</summary>
    public bool Confirmed { get; set; }
    /// <summary>Also overwrite replaced files that changed after the install (e.g. game update). Off by default.</summary>
    public bool RestoreModifiedFiles { get; set; }
}
