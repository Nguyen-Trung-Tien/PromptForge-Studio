using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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

public sealed class ThemeService
{
    private readonly WebView2HostService _webViewHost;
    private FrameworkElement? _rootElement;

    public string CurrentThemeMode { get; private set; } = "Dark";

    public event EventHandler<string>? ThemeChanged;

    public ThemeService(WebView2HostService webViewHost)
    {
        _webViewHost = webViewHost;
    }

    public void AttachRoot(FrameworkElement rootElement)
    {
        _rootElement = rootElement;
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

        var isLight = _rootElement?.ActualTheme == ElementTheme.Light || requested == ElementTheme.Light;
        _ = _webViewHost.SetThemeAsync(isLight ? "light" : "dark");
        ThemeChanged?.Invoke(this, CurrentThemeMode);
    }
}

public sealed class AppStateService
{
    public string? ActiveProjectId { get; set; }
    public string ActiveProjectName { get; set; } = string.Empty;
    public int PendingStagingCount { get; private set; }

    public event EventHandler<string>? NavigationRequested;
    public event EventHandler? ActiveProjectChanged;
    public event EventHandler<int>? PendingStagingCountChanged;

    public void SetActiveProject(string? projectId, string projectName)
    {
        ActiveProjectId = projectId;
        ActiveProjectName = projectName;
        ActiveProjectChanged?.Invoke(this, EventArgs.Empty);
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
