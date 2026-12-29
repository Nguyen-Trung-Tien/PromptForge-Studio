using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PromptForge.App.Controls;
using PromptForge.App.Dialogs;
using PromptForge.App.Pages;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Application.Ports;
using PromptForge.Domain.Entities;
using Windows.Graphics;
using WinRT.Interop;

namespace PromptForge.App;

public sealed partial class MainWindow : Window
{
    private const int SwRestore = 9;

    private readonly ILocalizationService _loc;
    private readonly ThemeService _themeService;
    private readonly DialogService _dialogService;
    private readonly ToastService _toastService;
    private readonly AppStateService _appState;
    private readonly CommandPaletteDialog _commandPalette;
    private readonly IConfigService _configService;
    private readonly IKnowledgeRepository _repo;
    private readonly WebView2HostService _webViewHost;
    private readonly IDiagnosticBundleService _diagnosticBundle;
    private readonly IBackgroundTaskRunner _taskRunner;
    private readonly IAppUpdateService _updateService;
    private readonly IUpdateCleanupService _updateCleanupService;
    private readonly System.Diagnostics.Stopwatch _coldStartStopwatch = System.Diagnostics.Stopwatch.StartNew();

    private string _currentTag = "studio";
    private bool _suppressSelectionChanged;
    private bool _allowCloseWithoutGuard;
    private bool _isCheckingForUpdates;

    public MainViewModel ViewModel { get; }

    public MainWindow(
        MainViewModel viewModel,
        ILocalizationService loc,
        ThemeService themeService,
        DialogService dialogService,
        ToastService toastService,
        AppStateService appState,
        CommandPaletteDialog commandPalette,
        IConfigService configService,
        IKnowledgeRepository repo,
        WebView2HostService webViewHost,
        IDiagnosticBundleService diagnosticBundle,
        IBackgroundTaskRunner taskRunner,
        IAppUpdateService updateService,
        IUpdateCleanupService updateCleanupService)
    {
        ViewModel = viewModel;
        _loc = loc;
        _themeService = themeService;
        _dialogService = dialogService;
        _toastService = toastService;
        _appState = appState;
        _commandPalette = commandPalette;
        _configService = configService;
        _repo = repo;
        _webViewHost = webViewHost;
        _diagnosticBundle = diagnosticBundle;
        _taskRunner = taskRunner;
        _updateService = updateService;
        _updateCleanupService = updateCleanupService;

        InitializeComponent();
        _appState.MainWindowHandle = WindowNative.GetWindowHandle(this);

        // Set crisp multi-frame app.ico on Taskbar, Alt+Tab, and system titlebar
        var icoPath = Path.Combine(AppContext.BaseDirectory, "app.ico");
        if (File.Exists(icoPath))
        {
            AppWindow.SetIcon(icoPath);
        }

        // Register Ctrl+, (Open Settings) programmatically since OEM_COMMA = 188
        var settingsAccel = new KeyboardAccelerator
        {
            Key = (Windows.System.VirtualKey)188,
            Modifiers = Windows.System.VirtualKeyModifiers.Control
        };
        settingsAccel.Invoked += OnShortcutOpenSettings;
        RootShellGrid.KeyboardAccelerators.Add(settingsAccel);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        ConfigureWindowSizing();
        ApplyLocalizedShellText();

        AppToastHost.Bind(_toastService);
        _loc.LanguageChanged += OnLanguageChanged;
        _appState.ActiveProjectChanged += OnActiveProjectChanged;
        _appState.PendingStagingCountChanged += OnPendingStagingCountChanged;
        _appState.NavigationRequested += OnNavigationRequested;
        _appState.ReadyUpdateChanged += OnReadyUpdateChanged;
        _appState.ApplyUpdateRequested += ApplyUpdateAndRestartAsync;
        _taskRunner.ActiveTasksChanged += OnActiveTasksChanged;

        RootShellGrid.Loaded += OnRootLoaded;
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarPassthroughRegions();
        Activated += OnWindowActivated;
        AppWindow.Closing += OnAppWindowClosing;
    }

    public async Task InitializeShellAsync()
    {
        await ViewModel.InitializeAsync(CancellationToken.None);
        var cfgRes = await _configService.LoadAsync();
        AppConfig? loadedCfg = null;
        if (cfgRes.IsSuccess && cfgRes.Value is not null)
        {
            loadedCfg = cfgRes.Value.Config;
            _loc.SetLanguage(loadedCfg.Language);
            _themeService.ApplyTheme(loadedCfg.ThemeMode);
            RestoreWindowBoundsSafely(loadedCfg.WindowBounds);
        }

        await RefreshPendingStagingBadgeAsync();
        await NavigateToTagAsync("studio", bypassGuard: true);

        var args = Environment.GetCommandLineArgs();
        var isSoak = args.Any(a => a.Equals("--qa-soak", StringComparison.OrdinalIgnoreCase));
        if (!isSoak)
        {
            var isPostUpdate = args.Any(a => a.Equals("--post-update-cleanup", StringComparison.OrdinalIgnoreCase));
            _ = RunPostUpdateCleanupBackgroundAsync(isPostUpdate);
            if (loadedCfg is not null)
            {
                _ = ScheduleBackgroundUpdateCheckAsync(loadedCfg);
            }
        }
    }

    private async Task RunPostUpdateCleanupBackgroundAsync(bool isPostUpdate)
    {
        try
        {
            var res = await _updateCleanupService.RunPostUpdateCleanupAsync(isPostUpdate);
            if (res.IsSuccess && res.Value is { WasPostUpdate: true } summary)
            {
                var ver = summary.InstalledVersion ?? KnowledgeHubViewModel.CurrentAppVersion;
                DispatcherQueue.TryEnqueue(() =>
                    _toastService.Show(
                        _loc.GetString("Settings_UpdatesSection"),
                        string.Format(_loc.GetString("Update_PostCleanupSuccessToast"), ver),
                        ToastSeverity.Success));
            }
        }
        catch
        {
            // Non-fatal background cleanup
        }
    }

    private async Task ScheduleBackgroundUpdateCheckAsync(AppConfig cfg)
    {
        if (string.Equals(cfg.UpdateMode, "ManualOnly", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var manifestUrl = string.IsNullOrWhiteSpace(cfg.UpdateManifestUrl)
            ? AppConfig.DefaultUpdateManifestUrl
            : cfg.UpdateManifestUrl.Trim();

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            var checkRes = await _updateService.CheckForUpdateAsync(
                manifestUrl,
                KnowledgeHubViewModel.CurrentAppVersion,
                cfg.UpdateManifestEtag);

            if (!checkRes.IsSuccess || checkRes.Value is null)
            {
                return;
            }

            if (!string.Equals(checkRes.Value.Etag, cfg.UpdateManifestEtag, StringComparison.Ordinal))
            {
                var updatedCfg = cfg with { UpdateManifestEtag = checkRes.Value.Etag };
                await _configService.SaveAsync(updatedCfg);
            }

            if (!checkRes.Value.IsUpdateAvailable || checkRes.Value.Manifest is null)
            {
                return;
            }

            var manifest = checkRes.Value.Manifest;
            if (string.Equals(cfg.UpdateMode, "AutoDownloadAndNotify", StringComparison.OrdinalIgnoreCase))
            {
                var dlRes = await _updateService.DownloadAndVerifyAsync(manifest);
                if (dlRes.IsSuccess && dlRes.Value is not null)
                {
                    _appState.SetReadyUpdate(dlRes.Value);
                }
            }
            else
            {
                DispatcherQueue.TryEnqueue(() =>
                    _toastService.Show(
                        _loc.GetString("Settings_UpdatesSection"),
                        string.Format(_loc.GetString("Update_AvailableToast"), manifest.Version),
                        ToastSeverity.Info,
                        _loc.GetString("Action_OpenSettings"),
                        () => _appState.RequestNavigate("settings")));
            }
        }
        catch
        {
            // Non-fatal background update check
        }
    }

    private void OnReadyUpdateChanged(object? sender, PromptForge.Domain.Models.UpdateDownloadResult? update) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (update is null)
            {
                UpdateReadyButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                UpdateReadyButton.Content = string.Format(_loc.GetString("Update_TitleBarPill"), update.TargetVersion);
                UpdateReadyButton.Visibility = Visibility.Visible;
            }

            UpdateTitleBarPassthroughRegions();
        });

    private async void OnUpdateReadyClicked(object sender, RoutedEventArgs e)
    {
        if (_appState.ReadyUpdate is not null)
        {
            await ApplyUpdateAndRestartAsync(_appState.ReadyUpdate);
        }
    }

    private async void OnCheckForUpdatesClicked(object sender, RoutedEventArgs e)
    {
        if (_isCheckingForUpdates)
        {
            return;
        }

        if (_appState.ReadyUpdate is not null)
        {
            await ApplyUpdateAndRestartAsync(_appState.ReadyUpdate);
            return;
        }

        _isCheckingForUpdates = true;
        CheckForUpdatesButton.IsEnabled = false;
        CheckForUpdatesIcon.Visibility = Visibility.Collapsed;
        CheckForUpdatesRing.Visibility = Visibility.Visible;
        CheckForUpdatesRing.IsActive = true;

        try
        {
            var cfgRes = await _configService.LoadAsync();
            var cfg = (cfgRes.IsSuccess && cfgRes.Value is not null)
                ? cfgRes.Value.Config
                : AppConfig.CreateDefault();
            var manifestUrl = string.IsNullOrWhiteSpace(cfg.UpdateManifestUrl)
                ? AppConfig.DefaultUpdateManifestUrl
                : cfg.UpdateManifestUrl.Trim();

            var checkRes = await _updateService.CheckForUpdateAsync(
                manifestUrl,
                KnowledgeHubViewModel.CurrentAppVersion,
                cachedEtag: null);

            if (!checkRes.IsSuccess || checkRes.Value is null)
            {
                if (checkRes.Error is not null)
                {
                    _toastService.Show(checkRes.Error.Code, _loc.GetErrorMessage(checkRes.Error), ToastSeverity.Error);
                }

                return;
            }

            if (!string.Equals(checkRes.Value.Etag, cfg.UpdateManifestEtag, StringComparison.Ordinal))
            {
                await _configService.SaveAsync(cfg with { UpdateManifestEtag = checkRes.Value.Etag });
            }

            if (checkRes.Value.IsUpdateAvailable && checkRes.Value.Manifest is not null)
            {
                _toastService.Show(
                    _loc.GetString("Settings_UpdatesSection"),
                    string.Format(_loc.GetString("Update_AvailableToast"), checkRes.Value.Manifest.Version),
                    ToastSeverity.Info,
                    _loc.GetString("Action_OpenSettings"),
                    () => _appState.RequestNavigate("settings"));
            }
            else
            {
                _toastService.Show(
                    _loc.GetString("Settings_UpdatesSection"),
                    _loc.GetString("Update_UpToDate"),
                    ToastSeverity.Success);
            }
        }
        catch (Exception ex)
        {
            _toastService.Show(
                _loc.GetString("Settings_UpdatesSection"),
                ex.Message,
                ToastSeverity.Error);
        }
        finally
        {
            _isCheckingForUpdates = false;
            CheckForUpdatesRing.IsActive = false;
            CheckForUpdatesRing.Visibility = Visibility.Collapsed;
            CheckForUpdatesIcon.Visibility = Visibility.Visible;
            CheckForUpdatesButton.IsEnabled = true;
        }
    }

    private async Task ApplyUpdateAndRestartAsync(PromptForge.Domain.Models.UpdateDownloadResult ready)
    {
        if (ContentFrame.Content is Page currentPage && GetPageGuard(currentPage) is { HasUnsavedChanges: true } guard)
        {
            var canLeave = await guard.CanLeaveAsync();
            if (!canLeave)
            {
                return;
            }
        }

        await SaveWindowBoundsAsync();
        var res = await _updateService.PrepareAndLaunchInstallerAsync(ready);
        if (!res.IsSuccess && res.Error is not null)
        {
            _toastService.Show(res.Error.Code, _loc.GetErrorMessage(res.Error), ToastSeverity.Error);
            return;
        }

        _allowCloseWithoutGuard = true;
        Serilog.Log.CloseAndFlush();
        Environment.Exit(0);
    }

    public async Task RefreshPendingStagingBadgeAsync()
    {
        var pending = await _repo.GetStagingItemsAsync("PENDING");
        if (pending.IsSuccess && pending.Value is not null)
        {
            _appState.UpdatePendingStagingCount(pending.Value.Count);
        }
    }

    public void BringToForeground()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, SwRestore);
            }

            AppWindow.Show();
            SetForegroundWindow(hwnd);
            Activate();
        });
    }

    public async Task<bool> NavigateToTagAsync(string tag, bool bypassGuard = false)
    {
        if (!bypassGuard && ContentFrame.Content is Page currentPage && GetPageGuard(currentPage) is { } guard)
        {
            var canLeave = await guard.CanLeaveAsync();
            if (!canLeave)
            {
                SelectNavItemByTag(_currentTag);
                return false;
            }
        }

        var targetType = ResolvePageType(tag);
        if (targetType is null)
        {
            return false;
        }

        _currentTag = tag;
        SelectNavItemByTag(tag);
        ContentFrame.Navigate(targetType);
        ContentFrame.BackStack.Clear();
        return true;
    }

    private Type? ResolvePageType(string tag) => tag switch
    {
        "studio" => typeof(PromptStudioPage),
        "hub" => typeof(KnowledgeHubPage),
        "cms" => typeof(CmsPage),
        "projects" => typeof(ProjectsPage),
        "settings" => typeof(SettingsDiagnosticsPage),
        _ => typeof(PromptStudioPage)
    };

    private static INavigationGuard? GetPageGuard(Page page) => page switch
    {
        PromptStudioPage studio => studio.ViewModel,
        CmsPage cms => cms.ViewModel,
        _ => null
    };

    public async Task RunQaSoakAsync(string reportJsonPath)
    {
        _coldStartStopwatch.Stop();
        var coldStartMs = Math.Round(_coldStartStopwatch.Elapsed.TotalMilliseconds, 1);

        var tags = new[] { "studio", "hub", "cms", "projects", "settings" };
        var samplesMb = new List<double>();
        var handleSamples = new List<int>();
        const int totalCycles = 50;

        // Warmup 5 cycles (1 full pass across all 5 pages) before measuring drift baseline
        double baselineRamMb = 0;
        int initialHandleCount = 0;

        for (var cycle = 0; cycle < totalCycles; cycle++)
        {
            var tag = tags[cycle % tags.Length];
            await NavigateToTagAsync(tag, bypassGuard: true);
            await Task.Delay(70);
            if ((cycle + 1) % 5 == 0)
            {
                TrimProcessMemory();
            }

            var proc = System.Diagnostics.Process.GetCurrentProcess();
            proc.Refresh();
            var ramMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
            samplesMb.Add(ramMb);
            handleSamples.Add(proc.HandleCount);

            if (cycle == 4)
            {
                baselineRamMb = ramMb;
                initialHandleCount = proc.HandleCount;
            }
        }

        TrimProcessMemory();
        var finalProc = System.Diagnostics.Process.GetCurrentProcess();
        finalProc.Refresh();
        var steadyRamMb = Math.Round(finalProc.WorkingSet64 / (1024.0 * 1024.0), 1);
        var peakRamMb = samplesMb.Count > 0 ? samplesMb.Max() : steadyRamMb;
        var ramDriftMb = Math.Round(Math.Max(0, steadyRamMb - baselineRamMb), 1);
        var finalHandleCount = finalProc.HandleCount;
        var handleDelta = finalHandleCount - initialHandleCount;

        var report = System.Text.Json.JsonSerializer.Serialize(new
        {
            appVersion = KnowledgeHubViewModel.CurrentAppVersion,
            coldStartMs,
            cycles = totalCycles,
            baselineRamMb,
            peakRamMb,
            steadyRamMb,
            ramDriftMb,
            initialHandleCount,
            finalHandleCount,
            handleDelta,
            webView2InstanceCount = _webViewHost.CreatedInstanceCount,
            appBaseDirectory = AppContext.BaseDirectory,
            samplesMb
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

        Directory.CreateDirectory(Path.GetDirectoryName(reportJsonPath) ?? Path.GetTempPath());
        await File.WriteAllTextAsync(reportJsonPath, report);

        _allowCloseWithoutGuard = true;
        Close();
    }

    private void SelectNavItemByTag(string tag)
    {
        _suppressSelectionChanged = true;
        try
        {
            NavigationViewItem? target = tag switch
            {
                "studio" => NavStudioItem,
                "hub" => NavHubItem,
                "cms" => NavCmsItem,
                "projects" => NavProjectsItem,
                "settings" => NavSettingsItem,
                _ => NavStudioItem
            };
            RootNavView.SelectedItem = target;
        }
        finally
        {
            _suppressSelectionChanged = false;
        }
    }

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        _themeService.AttachRoot(RootShellGrid, AppWindow.TitleBar);
        if (RootShellGrid.XamlRoot is not null)
        {
            _dialogService.AttachXamlRoot(RootShellGrid.XamlRoot);
        }

        UpdateTitleBarPassthroughRegions();
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        var isInactive = args.WindowActivationState == WindowActivationState.Deactivated;
        if (isInactive && ThemeBrushResolver.TryGetBrush(RootShellGrid, "AppInactiveWindowBrush", out var inactiveBrush) && inactiveBrush is not null)
        {
            AppTitleBar.Background = inactiveBrush;
        }
        else
        {
            AppTitleBar.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        TitleBarAppName.Opacity = isInactive ? 0.6 : 1.0;
        ProjectSwitcherButton.Opacity = isInactive ? 0.72 : 1.0;
        CommandPaletteTrigger.Opacity = isInactive ? 0.72 : 1.0;
        CheckForUpdatesButton.Opacity = isInactive ? 0.72 : 1.0;
        SyncStatusButton.Opacity = isInactive ? 0.72 : 1.0;
    }

    private async void OnProjectSwitcherClicked(object sender, RoutedEventArgs e)
    {
        var projectsRes = await _repo.GetProjectsAsync();
        var flyout = new MenuFlyout();

        if (projectsRes.IsSuccess && projectsRes.Value is not null && projectsRes.Value.Count > 0)
        {
            foreach (var proj in projectsRes.Value.Take(12))
            {
                var captured = proj;
                var isCurrent = string.Equals(captured.Id, _appState.ActiveProjectId, StringComparison.Ordinal);
                var item = new ToggleMenuFlyoutItem
                {
                    Text = captured.Name,
                    IsChecked = isCurrent
                };
                item.Click += async (_, _) =>
                {
                    if (isCurrent) return;
                    if (ContentFrame.Content is Page currentPage && GetPageGuard(currentPage) is { HasUnsavedChanges: true } guard)
                    {
                        var canLeave = await guard.CanLeaveAsync();
                        if (!canLeave) return;
                    }

                    _appState.SetActiveProject(captured.Id, captured.Name);
                    if (ContentFrame.Content is PromptStudioPage studio)
                    {
                        await studio.ViewModel.RefreshAsync();
                    }
                    else
                    {
                        await NavigateToTagAsync("studio");
                    }
                };
                flyout.Items.Add(item);
            }

            flyout.Items.Add(new MenuFlyoutSeparator());
        }

        var manageItem = new MenuFlyoutItem
        {
            Text = _loc.GetString("Nav_Projects"),
            Icon = new FontIcon { Glyph = "\uE8B7" }
        };
        manageItem.Click += async (_, _) => await NavigateToTagAsync("projects");
        flyout.Items.Add(manageItem);

        flyout.ShowAt(ProjectSwitcherButton);
    }

    private void UpdateTitleBarPassthroughRegions()
    {
        if (RootShellGrid.XamlRoot is null) return;
        try
        {
            var scale = RootShellGrid.XamlRoot.RasterizationScale;
            var rects = new List<RectInt32>();

            void AddInteractiveRect(FrameworkElement el)
            {
                if (el.ActualWidth <= 0 || el.ActualHeight <= 0) return;
                var transform = el.TransformToVisual(null);
                var bounds = transform.TransformBounds(new Windows.Foundation.Rect(0, 0, el.ActualWidth, el.ActualHeight));
                rects.Add(new RectInt32(
                    (int)Math.Floor(bounds.X * scale),
                    (int)Math.Floor(bounds.Y * scale),
                    (int)Math.Ceiling(bounds.Width * scale),
                    (int)Math.Ceiling(bounds.Height * scale)));
            }

            AddInteractiveRect(ProjectSwitcherButton);
            AddInteractiveRect(CommandPaletteTrigger);
            AddInteractiveRect(CheckForUpdatesButton);
            AddInteractiveRect(SyncStatusButton);
            if (UpdateReadyButton.Visibility == Visibility.Visible)
            {
                AddInteractiveRect(UpdateReadyButton);
            }

            if (rects.Count > 0)
            {
                var nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
                nonClient.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
            }
        }
        catch
        {
            // Non-fatal on headless/early layout pass
        }
    }

    private void OnActiveTasksChanged(object? sender, IReadOnlyList<BackgroundTaskState> tasks) =>
        DispatcherQueue.TryEnqueue(() => UpdateSyncStatusBadge(tasks));

    private void UpdateSyncStatusBadge(IReadOnlyList<BackgroundTaskState> tasks)
    {
        if (tasks.Count == 0)
        {
            SyncStatusBadge.Text = _loc.GetString("TitleBar_StatusReady");
            SyncStatusBadge.Tone = BadgeTone.Success;
        }
        else
        {
            var primary = tasks[0];
            var suffix = primary.Percent > 0 ? $" {primary.Percent}%" : string.Empty;
            SyncStatusBadge.Text = tasks.Count == 1
                ? $"{_loc.GetString("TitleBar_StatusRunning")}{suffix}"
                : $"{_loc.GetString("TitleBar_StatusRunning")} ({tasks.Count})";
            SyncStatusBadge.Tone = BadgeTone.Info;
        }

        UpdateTitleBarPassthroughRegions();
    }

    private async void OnSyncStatusClicked(object sender, RoutedEventArgs e)
    {
        await NavigateToTagAsync("hub");
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowCloseWithoutGuard)
        {
            return;
        }

        if (ContentFrame.Content is Page currentPage && GetPageGuard(currentPage) is { HasUnsavedChanges: true } guard)
        {
            args.Cancel = true;
            var canLeave = await guard.CanLeaveAsync();
            if (canLeave)
            {
                _allowCloseWithoutGuard = true;
                await SaveWindowBoundsAsync();
                Close();
            }

            return;
        }

        await SaveWindowBoundsAsync();
    }

    private async Task SaveWindowBoundsAsync()
    {
        try
        {
            var cfgRes = await _configService.LoadAsync();
            if (cfgRes.IsSuccess && cfgRes.Value is not null)
            {
                var pos = AppWindow.Position;
                var size = AppWindow.Size;
                var isMax = AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Maximized;
                var updated = cfgRes.Value.Config with
                {
                    WindowBounds = new WindowBounds(pos.X, pos.Y, Math.Max(1024, size.Width), Math.Max(680, size.Height), isMax)
                };
                await _configService.SaveAsync(updated);
            }
        }
        catch
        {
            // Non-fatal on window close
        }
    }

    private void RestoreWindowBoundsSafely(WindowBounds bounds)
    {
        var rect = new RectInt32(bounds.X, bounds.Y, Math.Max(1024, bounds.Width), Math.Max(680, bounds.Height));
        var displayArea = DisplayArea.GetFromRect(rect, DisplayAreaFallback.Primary);
        var work = displayArea.WorkArea;
        var safeW = Math.Min(rect.Width, work.Width);
        var safeH = Math.Min(rect.Height, work.Height);
        var safeX = Math.Clamp(rect.X, work.X, Math.Max(work.X, work.X + work.Width - safeW));
        var safeY = Math.Clamp(rect.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - safeH));
        AppWindow.MoveAndResize(new RectInt32(safeX, safeY, safeW, safeH));
        if (bounds.IsMaximized && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private void ConfigureWindowSizing()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = 1024;
            presenter.PreferredMinimumHeight = 680;
        }

        AppWindow.Resize(new SizeInt32(1320, 820));
    }

    private void ApplyLocalizedShellText()
    {
        Title = _loc.GetString("App_Title");
        TitleBarAppName.Text = _loc.GetString("App_Title");
        NavStudioItem.Content = _loc.GetString("Nav_PromptStudio");
        NavHubItem.Content = _loc.GetString("Nav_KnowledgeHub");
        NavCmsItem.Content = _loc.GetString("Nav_BlockRuleCms");
        NavProjectsItem.Content = _loc.GetString("Nav_Projects");
        NavSettingsItem.Content = _loc.GetString("Nav_Settings");
        CommandPaletteTrigger.Content = _loc.GetString("TitleBar_CommandPalettePlaceholder");
        ToolTipService.SetToolTip(CheckForUpdatesButton, _loc.GetString("TitleBar_CheckUpdates"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CheckForUpdatesButton, _loc.GetString("TitleBar_CheckUpdates"));
        ActiveProjectBadge.Text = string.IsNullOrWhiteSpace(_appState.ActiveProjectName)
            ? _loc.GetString("TitleBar_NoActiveProject")
            : _appState.ActiveProjectName;
        UpdateSyncStatusBadge(_taskRunner.ActiveTasks);
        if (_appState.ReadyUpdate is not null)
        {
            UpdateReadyButton.Content = string.Format(_loc.GetString("Update_TitleBarPill"), _appState.ReadyUpdate.TargetVersion);
        }
    }

    private void OnLanguageChanged(object? sender, string lang) =>
        DispatcherQueue.TryEnqueue(ApplyLocalizedShellText);

    private void OnActiveProjectChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            ActiveProjectBadge.Text = string.IsNullOrWhiteSpace(_appState.ActiveProjectName)
                ? _loc.GetString("TitleBar_NoActiveProject")
                : _appState.ActiveProjectName;
        });

    private void OnPendingStagingCountChanged(object? sender, int count) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            PendingStagingBadge.Value = count;
            PendingStagingBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        });

    private void OnNavigationRequested(object? sender, string tag) =>
        DispatcherQueue.TryEnqueue(async () => await NavigateToTagAsync(tag));

    private async void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressSelectionChanged)
        {
            return;
        }

        if (args.SelectedItemContainer?.Tag is string tag && tag != _currentTag)
        {
            await NavigateToTagAsync(tag);
        }
    }

    private async Task ExportDiagnosticsFromCommandPaletteAsync()
    {
        var outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PromptForgeDiagnostics");
        Directory.CreateDirectory(outDir);
        var dpi = (int)Math.Round((RootShellGrid.XamlRoot?.RasterizationScale ?? 1.0) * 100);
        var res = await _diagnosticBundle.ExportBundleAsync(outDir, KnowledgeHubViewModel.CurrentAppVersion, dpi);
        if (res.IsSuccess && !string.IsNullOrWhiteSpace(res.Value))
        {
            var zipPath = res.Value;
            _toastService.Show(
                _loc.GetString("Settings_DiagnosticsSection"),
                _loc.GetString("Settings_BundleExportedToast"),
                ToastSeverity.Success,
                _loc.GetString("Action_OpenInExplorer"),
                () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{zipPath}\"") { UseShellExecute = true }));
        }
        else if (res.Error is not null)
        {
            _toastService.Show(res.Error.Code, _loc.GetErrorMessage(res.Error), ToastSeverity.Error);
        }
    }

    private async void OnCommandPaletteButtonClicked(object sender, RoutedEventArgs e)
    {
        if (!_commandPalette.IsOpen && !_dialogService.IsDialogOpen && RootShellGrid.XamlRoot is not null)
        {
            await _commandPalette.ShowAsync(RootShellGrid.XamlRoot, ExportDiagnosticsFromCommandPaletteAsync);
        }
    }

    private async void OnShortcutCommandPalette(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_commandPalette.IsOpen || _dialogService.IsDialogOpen || RootShellGrid.XamlRoot is null)
        {
            return;
        }

        await _commandPalette.ShowAsync(RootShellGrid.XamlRoot, ExportDiagnosticsFromCommandPaletteAsync);
    }

    private async void OnShortcutSave(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;
        args.Handled = true;
        if (ContentFrame.Content is PromptStudioPage studio)
        {
            await studio.SaveSnapshotAsync();
        }
        else if (ContentFrame.Content is CmsPage cms)
        {
            await cms.SaveActiveTabAsync();
        }
        else if (ContentFrame.Content is SettingsDiagnosticsPage settings)
        {
            await settings.SavePreferencesAsync();
        }
    }

    private void OnShortcutEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen || _commandPalette.IsOpen) return;
        if (FocusManager.GetFocusedElement(RootShellGrid.XamlRoot) is TextBox tb && !string.IsNullOrEmpty(tb.Text))
        {
            if (ContentFrame.Content is ProjectsPage or CmsPage)
            {
                tb.Text = string.Empty;
                args.Handled = true;
            }
        }
    }

    private async void OnShortcutCopyPhase(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;
        args.Handled = true;
        if (ContentFrame.Content is PromptStudioPage studio)
        {
            await studio.CopyActivePhaseAsync();
        }
    }

    private async void OnShortcutExport(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;
        args.Handled = true;
        if (ContentFrame.Content is PromptStudioPage studio)
        {
            await studio.OpenExportBridgeAsync();
        }
    }

    private async void OnShortcutNewProject(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;
        args.Handled = true;
        if (ContentFrame.Content is PromptStudioPage studio)
        {
            await studio.ViewModel.CreateDefaultProjectAsync();
        }
        else if (ContentFrame.Content is ProjectsPage projects)
        {
            await projects.ViewModel.CreateProjectAsync();
        }
    }

    private async void OnShortcutDelete(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;

        var focused = FocusManager.GetFocusedElement(RootShellGrid.XamlRoot);
        if (focused is TextBox or PasswordBox or RichEditBox or ComboBox or AutoSuggestBox or NumberBox)
        {
            return;
        }

        if (ContentFrame.Content is ProjectsPage projects && projects.ViewModel.SelectedProject is not null)
        {
            args.Handled = true;
            await projects.ViewModel.DeleteProjectAsync(projects.ViewModel.SelectedProject);
        }
        else if (ContentFrame.Content is CmsPage cms && cms.ViewModel.SelectedRule is not null)
        {
            args.Handled = true;
            await cms.ViewModel.DeleteRuleAsync(cms.ViewModel.SelectedRule);
        }
    }

    private async void OnShortcutOpenSettings(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;
        args.Handled = true;
        await NavigateToTagAsync("settings");
    }

    private static void TrimProcessMemory()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
    }

    private async void OnShortcutRefresh(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_dialogService.IsDialogOpen) return;
        args.Handled = true;
        if (ContentFrame.Content is PromptStudioPage studio) await studio.ViewModel.RefreshAsync();
        else if (ContentFrame.Content is ProjectsPage projects) await projects.ViewModel.RefreshAsync();
        else if (ContentFrame.Content is KnowledgeHubPage hub) await hub.ViewModel.RefreshAsync();
        else if (ContentFrame.Content is CmsPage cms) await cms.ViewModel.RefreshAsync();
        else if (ContentFrame.Content is SettingsDiagnosticsPage settings) await settings.ViewModel.RefreshAsync();
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
