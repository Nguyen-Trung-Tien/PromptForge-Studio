using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using PromptForge.App.Dialogs;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.DependencyInjection;
using PromptForge.Infrastructure.Logging;
using PromptForge.Infrastructure.Storage;
using Serilog;
using Serilog.Context;

namespace PromptForge.App;

public partial class App : Microsoft.UI.Xaml.Application
{
    private ServiceProvider? _serviceProvider;
    private MainWindow? _mainWindow;

    public IServiceProvider Services => _serviceProvider
        ?? throw new InvalidOperationException("DI container has not been initialized.");

    public App()
    {
        InitializeComponent();
        ConfigureLoggingAndServices();
        RegisterGlobalExceptionHandlers();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            Log.Information("PromptForge Studio launching (SingleInstanceKey={Key}).", Program.SingleInstanceKey);
        }

        _mainWindow = Services.GetRequiredService<MainWindow>();
        _mainWindow.Closed += OnMainWindowClosed;
        _mainWindow.Activate();

        _ = InitializeFoundationAsync(correlationId);
    }

    public void BringMainWindowToForeground()
    {
        _mainWindow?.BringToForeground();
    }

    private void ConfigureLoggingAndServices()
    {
        var appPaths = new AppPaths();
        appPaths.EnsureDirectoriesExist();

        Log.Logger = SerilogConfiguration.CreateLogger(appPaths);

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(Log.Logger, dispose: false);
        });

        services.AddPromptForgeInfrastructure();

        // App Shell & UI Services
        services.AddSingleton<ILocalizationService, ReswLocalizationService>();
        services.AddSingleton<WebView2HostService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<ToastService>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<AppStateService>();

        // Dialogs
        services.AddSingleton<ThemeAdvisorDialog>();
        services.AddSingleton<CommandPaletteDialog>();
        services.AddSingleton<ExportDiffConfirmDialog>();
        services.AddSingleton<ThreeWayMergeDialog>();
        services.AddSingleton<CreateOrRenameProjectDialog>();
        services.AddSingleton<SnapshotDiffDialog>();
        services.AddSingleton<ImportOrCreatePromptDialog>();
        services.AddSingleton<WorkspaceSyncDiffDialog>();

        // ViewModels
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<PromptsViewModel>();
        services.AddSingleton<SkillsViewModel>();
        services.AddSingleton<RulesViewModel>();
        services.AddSingleton<TaskWorkflowViewModel>();
        services.AddSingleton<WorkspacesViewModel>();
        services.AddSingleton<PromptStudioViewModel>();
        services.AddSingleton<ProjectsViewModel>();
        services.AddSingleton<KnowledgeHubViewModel>();
        services.AddSingleton<CmsViewModel>();
        services.AddSingleton<SettingsDiagnosticsViewModel>();
        services.AddSingleton<MainWindow>();

        _serviceProvider = services.BuildServiceProvider();
    }

    private void RegisterGlobalExceptionHandlers()
    {
        // Layer 1: WinUI 3 UI Thread Unhandled Exception
        UnhandledException += (_, e) =>
        {
            var cid = Guid.NewGuid().ToString("N");
            using (LogContext.PushProperty("CorrelationId", cid))
            {
                Log.Fatal(e.Exception, "Unhandled UI thread exception occurred. Message={Message}", e.Message);
            }

            Log.CloseAndFlush();
        };

        // Layer 2: AppDomain Unhandled Exception
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var cid = Guid.NewGuid().ToString("N");
            using (LogContext.PushProperty("CorrelationId", cid))
            {
                if (e.ExceptionObject is Exception ex)
                {
                    Log.Fatal(ex, "Unhandled AppDomain exception (IsTerminating={IsTerminating}).", e.IsTerminating);
                }
                else
                {
                    Log.Fatal("Unhandled non-Exception AppDomain error: {ErrorObj}", e.ExceptionObject);
                }
            }

            Log.CloseAndFlush();
        };

        // Layer 3: Unobserved Task Exception
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            var cid = Guid.NewGuid().ToString("N");
            using (LogContext.PushProperty("CorrelationId", cid))
            {
                Log.Error(e.Exception, "Unobserved task exception captured and marked observed.");
            }

            e.SetObserved();
        };
    }

    private async Task InitializeFoundationAsync(string correlationId)
    {
        using (LogContext.PushProperty("CorrelationId", correlationId))
        {
            if (_mainWindow is not null)
            {
                await _mainWindow.InitializeShellAsync();

                var cmdArgs = Environment.GetCommandLineArgs();
                if (cmdArgs.Any(a => a.Equals("--qa-soak", StringComparison.OrdinalIgnoreCase)))
                {
                    var reportIdx = Array.FindIndex(cmdArgs, a => a.Equals("--qa-report", StringComparison.OrdinalIgnoreCase));
                    var reportPath = reportIdx >= 0 && reportIdx + 1 < cmdArgs.Length
                        ? cmdArgs[reportIdx + 1]
                        : Path.Combine(Path.GetTempPath(), "promptforge_qa_soak.json");
                    await _mainWindow.RunQaSoakAsync(reportPath);
                }
            }
        }
    }

    private async void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        try
        {
            if (_serviceProvider is not null)
            {
                var writeQueue = _serviceProvider.GetService<ISqliteWriteQueue>();
                if (writeQueue is not null)
                {
                    await writeQueue.DrainAndCheckpointAsync(CancellationToken.None);
                }

                await _serviceProvider.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error during application shutdown cleanup.");
        }
        finally
        {
            Log.Information("PromptForge Studio exited cleanly.");
            Log.CloseAndFlush();
        }
    }
}
