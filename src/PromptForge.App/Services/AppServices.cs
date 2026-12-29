using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace PromptForge.App.Services;

public enum ToastSeverity
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

public sealed record ToastNotification(
    string Id,
    string Title,
    string Message,
    ToastSeverity Severity,
    string? ActionLabel = null,
    Action? ActionCallback = null);

public sealed class ToastService
{
    public event EventHandler<ToastNotification>? ToastPublished;

    public void Show(
        string title,
        string message,
        ToastSeverity severity = ToastSeverity.Info,
        string? actionLabel = null,
        Action? actionCallback = null)
    {
        var toast = new ToastNotification(
            Guid.NewGuid().ToString("N"),
            title,
            message,
            severity,
            actionLabel,
            actionCallback);
        ToastPublished?.Invoke(this, toast);
    }
}

/// <summary>
/// Resolves SemanticTokens brushes for the active ElementTheme / HighContrast state
/// rather than always reading Application.Current's default theme.
/// </summary>
public static class ThemeBrushResolver
{
    public static bool IsHighContrast()
    {
        try
        {
            return new AccessibilitySettings().HighContrast;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryGetBrush(FrameworkElement? element, string key, out Brush? brush)
    {
        var themeKey = IsHighContrast()
            ? "HighContrast"
            : (element?.ActualTheme == ElementTheme.Light ? "Light" : "Dark");

        if (TryGetBrushForTheme(themeKey, key, out brush))
        {
            return true;
        }

        if (element is not null && element.Resources.TryGetValue(key, out var local) && local is Brush lb)
        {
            brush = lb;
            return true;
        }

        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var appRes) && appRes is Brush ab)
        {
            brush = ab;
            return true;
        }

        brush = null;
        return false;
    }

    public static bool TryGetBrushForTheme(string themeKey, string key, out Brush? brush)
    {
        foreach (var dict in Microsoft.UI.Xaml.Application.Current.Resources.MergedDictionaries)
        {
            if (dict.ThemeDictionaries.TryGetValue(themeKey, out var tdObj) &&
                tdObj is ResourceDictionary td &&
                td.TryGetValue(key, out var val) &&
                val is Brush b)
            {
                brush = b;
                return true;
            }
        }

        brush = null;
        return false;
    }
}

public sealed class ThemeService
{
    private readonly WebView2HostService _webViewHost;
    private FrameworkElement? _rootElement;
    private AppWindowTitleBar? _titleBar;

    public string CurrentThemeMode { get; private set; } = "Dark";

    public ElementTheme CurrentElementTheme => CurrentThemeMode switch
    {
        "Light" => ElementTheme.Light,
        "System" => _rootElement?.ActualTheme ?? ElementTheme.Default,
        _ => ElementTheme.Dark
    };

    public event EventHandler<string>? ThemeChanged;

    public ThemeService(WebView2HostService webViewHost)
    {
        _webViewHost = webViewHost;
    }

    public void AttachRoot(FrameworkElement rootElement, AppWindowTitleBar? titleBar = null)
    {
        if (_rootElement is not null)
        {
            _rootElement.ActualThemeChanged -= OnRootActualThemeChanged;
        }

        _rootElement = rootElement;
        _titleBar = titleBar;
        _rootElement.ActualThemeChanged += OnRootActualThemeChanged;
        ApplyTheme(CurrentThemeMode);
    }

    public void ApplyTheme(string themeMode)
    {
        CurrentThemeMode = themeMode switch
        {
            "Light" => "Light",
            "System" => "System",
            _ => "Dark"
        };

        var requested = CurrentThemeMode switch
        {
            "Light" => ElementTheme.Light,
            "System" => ElementTheme.Default,
            _ => ElementTheme.Dark
        };

        if (_rootElement is not null)
        {
            _rootElement.RequestedTheme = requested;
        }

        SyncEffectiveTheme();
        ThemeChanged?.Invoke(this, CurrentThemeMode);
    }

    private void OnRootActualThemeChanged(FrameworkElement sender, object args)
    {
        SyncEffectiveTheme();
        ThemeChanged?.Invoke(this, CurrentThemeMode);
    }

    private void SyncEffectiveTheme()
    {
        var isHighContrast = ThemeBrushResolver.IsHighContrast();
        var isLight = !isHighContrast &&
                      (CurrentThemeMode == "Light" ||
                       (CurrentThemeMode == "System" && _rootElement?.ActualTheme == ElementTheme.Light));

        var webTheme = isHighContrast ? "high-contrast" : (isLight ? "light" : "dark");
        _ = _webViewHost.SetThemeAsync(webTheme);

        if (_titleBar is not null && AppWindowTitleBar.IsCustomizationSupported())
        {
            if (isHighContrast)
            {
                // Let Windows system High-Contrast colors drive titlebar caption buttons
                _titleBar.ButtonForegroundColor = null;
                _titleBar.ButtonHoverForegroundColor = null;
                _titleBar.ButtonHoverBackgroundColor = null;
                _titleBar.ButtonPressedBackgroundColor = null;
                _titleBar.ButtonInactiveForegroundColor = null;
            }
            else
            {
                var themeKey = isLight ? "Light" : "Dark";
                var primary = ThemeBrushResolver.TryGetBrushForTheme(themeKey, "AppTextPrimaryBrush", out var pb) && pb is SolidColorBrush psb
                    ? psb.Color
                    : (isLight ? Color.FromArgb(255, 31, 35, 40) : Color.FromArgb(255, 230, 237, 243));
                var muted = ThemeBrushResolver.TryGetBrushForTheme(themeKey, "AppTextMutedBrush", out var mb) && mb is SolidColorBrush msb
                    ? msb.Color
                    : (isLight ? Color.FromArgb(255, 89, 99, 110) : Color.FromArgb(255, 139, 148, 158));

                _titleBar.ButtonForegroundColor = primary;
                _titleBar.ButtonHoverForegroundColor = primary;
                _titleBar.ButtonHoverBackgroundColor = Color.FromArgb(isLight ? (byte)24 : (byte)28, primary.R, primary.G, primary.B);
                _titleBar.ButtonPressedBackgroundColor = Color.FromArgb(isLight ? (byte)40 : (byte)48, primary.R, primary.G, primary.B);
                _titleBar.ButtonInactiveForegroundColor = muted;
            }
        }
    }
}

public sealed class AppStateService
{
    public nint MainWindowHandle { get; set; }
    public string? ActiveProjectId { get; set; }
    public string ActiveProjectName { get; set; } = string.Empty;
    public int PendingStagingCount { get; private set; }
    public CompiledRunRecord? PendingRestoreRun { get; private set; }
    public UpdateDownloadResult? ReadyUpdate { get; private set; }

    // Deep-link payloads consumed by target pages
    public int? PendingHubTabIndex { get; private set; }
    public string? PendingRadarStackKey { get; private set; }
    public string? PendingCmsBlockId { get; private set; }

    public event EventHandler<string>? NavigationRequested;
    public event EventHandler? ActiveProjectChanged;
    public event EventHandler<int>? PendingStagingCountChanged;
    public event EventHandler<UpdateDownloadResult?>? ReadyUpdateChanged;
    public event Func<UpdateDownloadResult, Task>? ApplyUpdateRequested;

    public void SetActiveProject(string? projectId, string projectName)
    {
        ActiveProjectId = projectId;
        ActiveProjectName = projectName;
        ActiveProjectChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RequestNavigateToHubTab(int tabIndex, string? radarStackKey = null)
    {
        PendingHubTabIndex = tabIndex;
        PendingRadarStackKey = radarStackKey;
        RequestNavigate("hub");
    }

    public (int? TabIndex, string? RadarStackKey) ConsumePendingHubDeepLink()
    {
        var result = (PendingHubTabIndex, PendingRadarStackKey);
        PendingHubTabIndex = null;
        PendingRadarStackKey = null;
        return result;
    }

    public void RequestNavigateToCmsBlock(string blockId)
    {
        PendingCmsBlockId = blockId;
        RequestNavigate("cms");
    }

    public string? ConsumePendingCmsBlockId()
    {
        var id = PendingCmsBlockId;
        PendingCmsBlockId = null;
        return id;
    }

    public void SetReadyUpdate(UpdateDownloadResult? update)
    {
        ReadyUpdate = update;
        ReadyUpdateChanged?.Invoke(this, update);
    }

    public Task RequestApplyUpdateAsync(UpdateDownloadResult update) =>
        ApplyUpdateRequested?.Invoke(update) ?? Task.CompletedTask;

    public void QueueSnapshotRestore(CompiledRunRecord run)
    {
        PendingRestoreRun = run;
    }

    public CompiledRunRecord? ConsumePendingSnapshotRestore()
    {
        var run = PendingRestoreRun;
        PendingRestoreRun = null;
        return run;
    }

    public void UpdatePendingStagingCount(int count)
    {
        PendingStagingCount = Math.Max(0, count);
        PendingStagingCountChanged?.Invoke(this, PendingStagingCount);
    }

    public void RequestNavigate(string pageTag)
    {
        NavigationRequested?.Invoke(this, pageTag);
    }
}
