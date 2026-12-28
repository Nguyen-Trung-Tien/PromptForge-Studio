namespace PromptForge.Domain.Entities;

public sealed record KnowledgePack(
    string Id,
    string Name,
    string SourceUrl,
    string PackVersion,
    string ManifestVersion,
    string MinAppVersion,
    string ManifestHash,
    string ManifestJson,
    bool IsActive,
    string SyncedAt);

public sealed record PromptBlock(
    string Id,
    string PackId,
    string Slug,
    string PhaseKey,
    string PlatformKey,
    string Category,
    string Title,
    string ContentMd,
    string ContentHash,
    int Version,
    bool IsActive,
    string UpdatedAt);

public sealed record UserBlockOverride(
    string BlockId,
    int BaseVersion,
    string BaseHash,
    string OverrideContentMd,
    string UpdatedAt);

public sealed record LogicRule(
    string Id,
    string PackId,
    int Priority,
    string IfExprJson,
    string ActionType,
    string TargetBlockId,
    string? DependsOnBlockId,
    string? ErrorCode,
    bool IsActive);

public sealed record TechRadarItem(
    string StackKey,
    string CurrentLts,
    string? EolDate,
    string CveSeverity,
    string RecommendedVersion,
    string SourceUrl,
    string CheckedAt);

public sealed record ProjectRecord(
    string Id,
    string Name,
    string? LocalRepoPath,
    int ConfigSchemaVersion,
    string ConfigJson,
    int Version,
    string CreatedAt,
    string UpdatedAt);

public sealed record WindowBounds(
    int X,
    int Y,
    int Width,
    int Height,
    bool IsMaximized);

public sealed record AppConfig
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string ThemeMode { get; init; } = "Dark";
    public string Language { get; init; } = "vi-VN";
    public WindowBounds WindowBounds { get; init; } = new(100, 100, 1360, 840, false);
    public string ActivePackId { get; init; } = "pack_core_v1";
    public string ActivePackRegistryUrl { get; init; } = "https://registry.promptforge.local/core/manifest.json";
    public string LlmProvider { get; init; } = "ollama-compatible";
    public string LlmEndpoint { get; init; } = "http://localhost:11434/v1";
    public string LlmModel { get; init; } = "qwen2.5-coder:7b";
    public int TechRadarIntervalHours { get; init; } = 24;
    public const string DefaultUpdateManifestUrl = "https://github.com/Nguyen-Trung-Tien/PromptForge-Studio/releases/latest/download/latest.json";

    public string UpdateMode { get; init; } = "AutoDownloadAndNotify";
    public string UpdateManifestUrl { get; init; } = DefaultUpdateManifestUrl;
    public string? UpdateManifestEtag { get; init; }

    public static AppConfig CreateDefault() => new();
}

public sealed record BackupRecord(
    string FileName,
    string FullPath,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc);

public sealed record MigrationResult(
    int AppliedCount,
    int TotalMigrations,
    string LatestVersion);

public sealed record SeedSummary(
    string PackId,
    int PromptBlocksCount,
    int LogicRulesCount,
    int TechRadarItemsCount,
    int ProjectsCount);
