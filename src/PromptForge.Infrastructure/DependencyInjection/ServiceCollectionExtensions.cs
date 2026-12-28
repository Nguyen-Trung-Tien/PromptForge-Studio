using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using PromptForge.Application.Config;
using PromptForge.Application.Ports;
using PromptForge.Infrastructure.Config;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.DependencyInjection;

public static class ServiceCollectionExtensions
{
    [SupportedOSPlatform("windows")]
    public static IServiceCollection AddPromptForgeInfrastructure(
        this IServiceCollection services,
        string? customBaseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var paths = new AppPaths(customBaseDirectory);
        paths.EnsureDirectoriesExist();

        services.AddSingleton(paths);
        services.AddSingleton<IConfigUpcaster, ConfigUpcasterPipeline>();
        services.AddSingleton<IConfigService, ConfigService>();

        services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
        services.AddSingleton<ISqliteWriteQueue, SqliteWriteQueue>();
        services.AddSingleton<IBackupRetentionManager, BackupRetentionManager>();
        services.AddSingleton<IMigrationSource, EmbeddedMigrationSource>();
        services.AddSingleton<IMigrationRunner, MigrationRunner>();
        services.AddSingleton<IDatabaseSeeder, DatabaseSeeder>();
        services.AddSingleton<IDatabaseStatusReader, DatabaseStatusReader>();

        services.AddSingleton<ISecretStorePort, WindowsDpapiSecretStore>();
        services.AddSingleton<IFileSystemGuard, FileSystemGuard>();

        return services;
    }
}
