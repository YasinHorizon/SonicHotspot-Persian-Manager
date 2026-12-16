namespace SonicHotspot.Core;

public enum ErrorCode
{
    Unknown = 0,
    InvalidPackage,
    UnsafePath,
    InvalidGameFolder,
    GameMismatch,
    Incompatible,
    Unverifiable,
    MissingFile,
    Conflict,
    AlreadyInstalled,
    GameRunning,
    HashMismatch,
    BackupFailed,
    BackupMissing,
    NotConfirmed,
    Busy,
    ExecutableContent,
    InstallFailed,
    Network,
    DownloadRejected,
    NotConfigured,
    StateCorrupt,
    RollbackIncomplete,
}

/// <summary>Domain error with a machine-readable code and a Persian user-facing message.</summary>
public sealed class SonicException : Exception
{
    public ErrorCode Code { get; }

    public SonicException(ErrorCode code, string message, Exception? inner = null)
        : base(message, inner) => Code = code;
}
