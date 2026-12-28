using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.App.Services;

/// <summary>
/// Manages a single pooled WebView2 instance mapped to https://appassets.local
/// so navigating across Pages and Dialogs never leaks WebView2 processes or handles.
/// </summary>
public sealed class WebView2HostService : IDisposable
{
    private const string VirtualHostName = "appassets.local";
    private readonly AppPaths _paths;
    private readonly ILogger<WebView2HostService> _logger;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    private WebView2? _webView;
    private Panel? _currentHost;
    private bool _isCoreReady;
    private bool _isViewerReady;
    private string _currentTheme = "dark";
    private readonly Queue<string> _pendingMessages = new();
    private bool _disposed;

    public int CreatedInstanceCount { get; private set; }

    public WebView2HostService(AppPaths paths, ILogger<WebView2HostService> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task<bool> AttachAsync(Panel hostContainer)
    {
        if (_disposed)
        {
            return false;
        }

        if (_webView is null)
        {
            _webView = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                DefaultBackgroundColor = ResolveBackgroundColor(_currentTheme)
            };
            CreatedInstanceCount++;
        }

        if (_currentHost is not null && !ReferenceEquals(_currentHost, hostContainer))
        {
            _currentHost.Children.Remove(_webView);
        }

        if (!hostContainer.Children.Contains(_webView))
        {
            hostContainer.Children.Clear();
            hostContainer.Children.Add(_webView);
        }

        _currentHost = hostContainer;

        return await EnsureInitializedAsync();
    }

    public void Detach(Panel hostContainer)
    {
        if (_webView is null)
        {
            return;
        }

        if (ReferenceEquals(_currentHost, hostContainer))
        {
            hostContainer.Children.Remove(_webView);
            _currentHost = null;
        }
    }

    public async Task SetThemeAsync(string theme)
    {
        _currentTheme = theme.ToLowerInvariant() switch
        {
            "light" => "light",
            "high-contrast" => "high-contrast",
            _ => "dark"
        };

        if (_webView is not null)
        {
            _webView.DefaultBackgroundColor = ResolveBackgroundColor(_currentTheme);
        }

        await PostMessageAsync(new { type = "SET_THEME", theme = _currentTheme });
    }

    private static Windows.UI.Color ResolveBackgroundColor(string theme) => theme switch
    {
        "light" => Windows.UI.Color.FromArgb(255, 246, 248, 250),
        "high-contrast" => Windows.UI.Color.FromArgb(255, 0, 0, 0),
        _ => Windows.UI.Color.FromArgb(255, 13, 17, 23)
    };

    public async Task RenderMarkdownAsync(string markdown)
    {
        await PostMessageAsync(new { type = "RENDER_MARKDOWN", markdown });
    }

    public async Task RenderDiffAsync(string title, string oldText, string newText)
    {
        await PostMessageAsync(new { type = "RENDER_DIFF", title, oldText, newText });
    }

    public async Task RenderThreeWayAsync(
        string baseTitle,
        string baseText,
        string incomingTitle,
        string incomingText,
        string overrideTitle,
        string overrideText)
    {
        await PostMessageAsync(new
        {
            type = "RENDER_THREE_WAY",
            baseTitle,
            baseText,
            incomingTitle,
            incomingText,
            overrideTitle,
            overrideText
        });
    }

    public async Task JumpToLineAsync(int lineNumber)
    {
        await PostMessageAsync(new { type = "JUMP_TO_LINE", lineNumber });
    }

    private async Task<bool> EnsureInitializedAsync()
    {
        if (_isCoreReady)
        {
            return true;
        }

        await _initGate.WaitAsync();
        try
        {
            if (_isCoreReady)
            {
                return true;
            }

            if (_webView is null)
            {
                return false;
            }

            var userDataFolder = Path.Combine(_paths.BaseDirectory, "webview2");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateWithOptionsAsync(null, userDataFolder, null);
            await _webView.EnsureCoreWebView2Async(env);

            var core = _webView.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
#if DEBUG
            core.Settings.AreDevToolsEnabled = true;
#else
            core.Settings.AreDevToolsEnabled = false;
#endif

            var assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "WebView");
            Directory.CreateDirectory(assetsDir);
            core.SetVirtualHostNameToFolderMapping(
                VirtualHostName,
                assetsDir,
                CoreWebView2HostResourceAccessKind.Allow);

            core.NavigationStarting += (_, args) =>
            {
                if (!args.Uri.StartsWith($"https://{VirtualHostName}/", StringComparison.OrdinalIgnoreCase))
                {
                    args.Cancel = true;
                }
            };

            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.WebMessageReceived += (_, args) =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                    if (doc.RootElement.TryGetProperty("type", out var t) && t.GetString() == "VIEWER_READY")
                    {
                        _isViewerReady = true;
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "SET_THEME", theme = _currentTheme }));
                        while (_pendingMessages.Count > 0)
                        {
                            var queued = _pendingMessages.Dequeue();
                            core.PostWebMessageAsJson(queued);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Ignored malformed WebView2 message.");
                }
            };

            core.Navigate($"https://{VirtualHostName}/index.html");
            _isCoreReady = true;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Pooled WebView2 initialization failed; falling back to native text preview.");
            return false;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private Task PostMessageAsync(object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        if (_webView?.CoreWebView2 is null || !_isViewerReady)
        {
            if (_pendingMessages.Count >= 16)
            {
                _pendingMessages.Dequeue();
            }

            _pendingMessages.Enqueue(json);
            return Task.CompletedTask;
        }

        try
        {
            _webView.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed posting message to Pooled WebView2.");
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_currentHost is not null && _webView is not null)
        {
            _currentHost.Children.Remove(_webView);
            _currentHost = null;
        }

        _webView?.Close();
        _webView = null;
        _initGate.Dispose();
    }
}
