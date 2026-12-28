using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly AppPaths _paths;
    private readonly IConfigService _configService;
    private readonly IMigrationRunner _migrationRunner;
    private readonly IDatabaseSeeder _seeder;
    private readonly IDatabaseStatusReader _statusReader;
    private readonly ILogger<MainViewModel> _logger;

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    public partial string SelectedSectionTitle { get; set; } = "Prompt Studio";

    [ObservableProperty]
    public partial string StatusBadgeText { get; set; } = "Initializing";

    [ObservableProperty]
    public partial string DatabasePath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LogsDirectory { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConfigPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string JournalMode { get; set; } = "-";

    [ObservableProperty]
    public partial string LatestMigration { get; set; } = "-";

    [ObservableProperty]
    public partial int PackCount { get; set; }

    [ObservableProperty]
    public partial int PromptBlockCount { get; set; }

    [ObservableProperty]
    public partial int LogicRuleCount { get; set; }

    [ObservableProperty]
    public partial int TechRadarCount { get; set; }

    [ObservableProperty]
    public partial int ProjectCount { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    public MainViewModel(
        AppPaths paths,
        IConfigService configService,
        IMigrationRunner migrationRunner,
        IDatabaseSeeder seeder,
        IDatabaseStatusReader statusReader,
        ILogger<MainViewModel> logger)
    {
        _paths = paths;
        _configService = configService;
        _migrationRunner = migrationRunner;
        _seeder = seeder;
        _statusReader = statusReader;
        _logger = logger;

        DatabasePath = _paths.DatabasePath;
        LogsDirectory = _paths.LogsDirectory;
        ConfigPath = _paths.ConfigPath;
    }

    [RelayCommand]
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        IsLoading = true;
        HasError = false;
        ErrorMessage = string.Empty;
        StatusBadgeText = "Initializing";

        try
        {
            var configResult = await _configService.LoadAsync(ct);
            if (configResult.IsFailure)
            {
                SetError(configResult.Error!.Code, configResult.Error.CorrelationId);
                return;
            }

            var migrationResult = await _migrationRunner.RunMigrationsAsync(ct);
            if (migrationResult.IsFailure)
            {
                SetError(migrationResult.Error!.Code, migrationResult.Error.CorrelationId);
                return;
            }

            var seedResult = await _seeder.SeedAsync(ct);
            if (seedResult.IsFailure)
            {
                SetError(seedResult.Error!.Code, seedResult.Error.CorrelationId);
                return;
            }

            var statusResult = await _statusReader.GetStatusAsync(ct);
            if (statusResult.IsFailure)
            {
                SetError(statusResult.Error!.Code, statusResult.Error.CorrelationId);
                return;
            }

            var status = statusResult.Value!;
            DatabasePath = status.DatabasePath;
            JournalMode = status.JournalMode.ToUpperInvariant();
            LatestMigration = status.LatestMigrationVersion;
            PackCount = status.PackCount;
            PromptBlockCount = status.PromptBlockCount;
            LogicRuleCount = status.LogicRuleCount;
            TechRadarCount = status.TechRadarCount;
            ProjectCount = status.ProjectCount;
            StatusBadgeText = "SQLite WAL Ready";

            _logger.LogInformation(
                "Foundation initialized successfully. Migration={Migration}, Blocks={Blocks}, Rules={Rules}.",
                LatestMigration,
                PromptBlockCount,
                LogicRuleCount);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void SelectSection(string title)
    {
        SelectedSectionTitle = title;
    }

    private void SetError(string code, string correlationId)
    {
        HasError = true;
        StatusBadgeText = "Error";
        ErrorMessage = $"{code} (CorrelationId: {correlationId})";
        _logger.LogError("Foundation initialization failed with {Code} (CorrelationId={CorrelationId}).", code, correlationId);
    }
}
