using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using PromptForge.Application.AI;
using PromptForge.Application.Compilation;
using PromptForge.Application.Config;
using PromptForge.Application.Ports;
using PromptForge.Application.Rules;
using PromptForge.Application.Sync;
using PromptForge.Domain.Rules;
using PromptForge.Infrastructure.AI;
using PromptForge.Infrastructure.Concurrency;
using PromptForge.Infrastructure.Config;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Diagnostics;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Storage;
using PromptForge.Infrastructure.Sync;
using PromptForge.Infrastructure.Tokenization;
using PromptForge.Infrastructure.Updates;
using PromptForge.Infrastructure.Workspace;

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
        services.AddSingleton<IAppPaths>(paths);
        services.AddSingleton<IConfigUpcaster, ConfigUpcasterPipeline>();
        services.AddSingleton<IConfigService, ConfigService>();

        // SQLite WAL + FTS5 + Single-Writer Queue
        services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
        services.AddSingleton<ISqliteWriteQueue, SqliteWriteQueue>();
        services.AddSingleton<IBackupRetentionManager, BackupRetentionManager>();
        services.AddSingleton<IMigrationSource, EmbeddedMigrationSource>();
        services.AddSingleton<IMigrationRunner, MigrationRunner>();
        services.AddSingleton<IDatabaseSeeder, DatabaseSeeder>();
        services.AddSingleton<IDatabaseStatusReader, DatabaseStatusReader>();
        services.AddSingleton<IKnowledgeRepository, SqliteKnowledgeRepository>();
        services.AddSingleton<ILibraryRepository, SqliteLibraryRepository>();
        services.AddSingleton<IAntigravityWorkspaceSyncService, AntigravityWorkspaceSyncService>();

        // Pure Domain & Application Core Services
        services.AddSingleton<IGraphValidator, GraphValidator>();
        services.AddSingleton<IRuleEngineService, RuleEngineService>();
        services.AddSingleton<IDryRunSimulator, RuleEngineService>();
        services.AddSingleton<ITemplateValidator, TemplateValidator>();
        services.AddSingleton<ITokenCounterService, TiktokenCounterService>();
        services.AddSingleton<IPromptCompilerService, PromptCompilerService>();
        services.AddSingleton<ICrossPhaseContractLinter, CrossPhaseContractLinter>();

        // HTTP Clients & 3-Tier Knowledge Sync
        services.AddHttpClient(HttpPackFetcher.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(TechRadarService.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(OpenAiCompatibleLlmAdapter.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60));
        services.AddHttpClient(AppUpdateService.ManifestHttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddHttpClient(AppUpdateService.DownloadHttpClientName, client => client.Timeout = TimeSpan.FromMinutes(15));

        services.AddSingleton<IPackFetcherPort, HttpPackFetcher>();
        services.AddSingleton<IKnowledgeSyncService, KnowledgeSyncService>();
        services.AddSingleton<ITechRadarService, TechRadarService>();

        // Hexagonal LLM Adapters & AI Ingestion
        services.AddSingleton<ILlmProviderPort>(sp => new OpenAiCompatibleLlmAdapter(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<ISecretStorePort>(),
            providerKey: "openai",
            defaultBaseUrl: OpenAiCompatibleLlmAdapter.DefaultOpenAiBaseUrl,
            requireApiKey: true));
        services.AddSingleton<ILlmProviderPort>(sp => new OpenAiCompatibleLlmAdapter(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetRequiredService<ISecretStorePort>(),
            providerKey: "ollama-compatible",
            defaultBaseUrl: "http://localhost:11434/v1",
            requireApiKey: false));
        services.AddSingleton<ILlmProviderPort, GeminiLlmAdapter>();
        services.AddSingleton<ILlmProviderPort, ClaudeLlmAdapter>();
        services.AddSingleton<IAiKnowledgeIngestionService, AiKnowledgeIngestionService>();

        // Security, Workspace, Diagnostics & Async Worker Engine
        services.AddSingleton<ISecretStorePort, WindowsDpapiSecretStore>();
        services.AddSingleton<IFileSystemGuard, FileSystemGuard>();
        services.AddSingleton<ILocalRepoScanner, LocalRepoScanner>();
        services.AddSingleton<IExportBridgeService, ExportBridgeService>();
        services.AddSingleton<IDiagnosticBundleService, DiagnosticBundleService>();
        services.AddSingleton<IBackgroundTaskRunner, BackgroundTaskRunner>();
        services.AddSingleton<IAppUpdateService, AppUpdateService>();
        services.AddSingleton<IUpdateCleanupService, UpdateCleanupService>();

        return services;
    }
}
