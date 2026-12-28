using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;

namespace PromptForge.App.ViewModels;

/// <summary>
/// Bootstraps SQLite WAL migrations, initial knowledge pack seeding, and config loading at app startup.
/// </summary>
public sealed class MainViewModel
{
    private readonly IConfigService _configService;
    private readonly IMigrationRunner _migrationRunner;
    private readonly IDatabaseSeeder _seeder;
    private readonly IDatabaseStatusReader _statusReader;
    private readonly ILogger<MainViewModel> _logger;

    public MainViewModel(
        IConfigService configService,
        IMigrationRunner migrationRunner,
        IDatabaseSeeder seeder,
        IDatabaseStatusReader statusReader,
        ILogger<MainViewModel> logger)
    {
        _configService = configService;
        _migrationRunner = migrationRunner;
        _seeder = seeder;
        _statusReader = statusReader;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var configResult = await _configService.LoadAsync(ct);
        if (configResult.IsFailure)
        {
            LogInitError(configResult.Error!.Code, configResult.Error.CorrelationId);
            return;
        }

        var migrationResult = await _migrationRunner.RunMigrationsAsync(ct);
        if (migrationResult.IsFailure)
        {
            LogInitError(migrationResult.Error!.Code, migrationResult.Error.CorrelationId);
            return;
        }

        var seedResult = await _seeder.SeedAsync(ct);
        if (seedResult.IsFailure)
        {
            LogInitError(seedResult.Error!.Code, seedResult.Error.CorrelationId);
            return;
        }

        var statusResult = await _statusReader.GetStatusAsync(ct);
        if (statusResult.IsFailure)
        {
            LogInitError(statusResult.Error!.Code, statusResult.Error.CorrelationId);
            return;
        }

        var status = statusResult.Value!;
        _logger.LogInformation(
            "Foundation initialized successfully. Migration={Migration}, Blocks={Blocks}, Rules={Rules}.",
            status.LatestMigrationVersion,
            status.PromptBlockCount,
            status.LogicRuleCount);
    }

    private void LogInitError(string code, string correlationId)
    {
        _logger.LogError("Foundation initialization failed with {Code} (CorrelationId={CorrelationId}).", code, correlationId);
    }
}
