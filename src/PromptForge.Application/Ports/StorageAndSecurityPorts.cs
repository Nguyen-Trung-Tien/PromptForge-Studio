using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;

namespace PromptForge.Application.Ports;

public sealed record UpcastedConfig(
    string UpgradedJson,
    int OriginalVersion,
    int TargetVersion);

public interface IConfigUpcasterStep
{
    int FromVersion { get; }
    int ToVersion { get; }
    Result<string, AppError> Upcast(string rawConfigJson);
}

public interface IConfigUpcaster
{
    Result<UpcastedConfig, AppError> Upcast(string rawConfigJson, int fromVersion, int targetVersion);
}

public sealed record ConfigLoadResult(
    AppConfig Config,
    bool RecoveredFromCorruption,
    string? CorruptBackupPath);

public interface IConfigService
{
    Task<Result<ConfigLoadResult, AppError>> LoadAsync(CancellationToken ct = default);
    Task<Result<Unit, AppError>> SaveAsync(AppConfig config, CancellationToken ct = default);
}

public interface IAppPaths
{
    string BaseDirectory { get; }
    string DataDirectory { get; }
    string DatabasePath { get; }
    string BackupsDirectory { get; }
    string LogsDirectory { get; }
    string VaultDirectory { get; }
    string UpdatesDirectory { get; }
    string PendingCleanupPath { get; }
    string ConfigPath { get; }
    void EnsureDirectoriesExist();
}

public interface IBackupRetentionManager
{
    Task<Result<BackupRecord, AppError>> CreateBackupAsync(string reason, CancellationToken ct = default);
    Task<Result<IReadOnlyList<BackupRecord>, AppError>> ListBackupsAsync(CancellationToken ct = default);
    Task<Result<Unit, AppError>> RestoreBackupAsync(string backupFilePath, CancellationToken ct = default);
}

public interface IMigrationRunner
{
    Task<Result<MigrationResult, AppError>> RunMigrationsAsync(CancellationToken ct = default);
}

public interface IDatabaseSeeder
{
    Task<Result<SeedSummary, AppError>> SeedAsync(CancellationToken ct = default);
}

public interface ISecretStorePort
{
    Task<Result<Unit, AppError>> SetSecretAsync(string keyName, string plaintextValue, CancellationToken ct = default);
    Task<Result<string?, AppError>> GetSecretAsync(string keyName, CancellationToken ct = default);
    Task<Result<Unit, AppError>> DeleteSecretAsync(string keyName, CancellationToken ct = default);
    Task<Result<bool, AppError>> HasSecretAsync(string keyName, CancellationToken ct = default);
}

public interface IFileSystemGuard
{
    Result<string, AppError> ValidatePath(string rootDirectory, string candidatePath);
}

public sealed record DatabaseStatusSnapshot(
    string DatabasePath,
    string JournalMode,
    string LatestMigrationVersion,
    int PackCount,
    int PromptBlockCount,
    int LogicRuleCount,
    int TechRadarCount,
    int ProjectCount,
    int BackupCount);

public interface IDatabaseStatusReader
{
    Task<Result<DatabaseStatusSnapshot, AppError>> GetStatusAsync(CancellationToken ct = default);
}
