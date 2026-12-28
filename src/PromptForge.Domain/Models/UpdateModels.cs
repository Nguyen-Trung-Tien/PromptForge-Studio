namespace PromptForge.Domain.Models;

public sealed record UpdateChangelog(
    IReadOnlyList<string> Vi,
    IReadOnlyList<string> En);

public sealed record UpdateManifest(
    int SchemaVersion,
    string Version,
    string ReleaseDateUtc,
    int MinOsBuild,
    string DownloadUrl,
    string FileName,
    long FileSizeBytes,
    string Sha256,
    bool Mandatory,
    UpdateChangelog? Changelog);

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    bool IsNotModified,
    string CurrentVersion,
    UpdateManifest? Manifest,
    string? Etag);

public sealed record UpdateDownloadProgress(
    long BytesReceived,
    long TotalBytes,
    int Percent,
    double SpeedMbPerSecond);

public sealed record UpdateDownloadResult(
    string InstallerPath,
    string TargetVersion,
    string VerifiedSha256,
    long FileSizeBytes,
    bool ReusedExistingFile);

public sealed record PendingUpdateCleanup(
    string InstallerPath,
    string TargetVersion,
    string AppliedAtUtc);

public sealed record UpdateCleanupSummary(
    bool WasPostUpdate,
    string? InstalledVersion,
    int DeletedFilesCount,
    IReadOnlyList<string> DeletedPaths);
