using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Services;
using PromptForge.Domain.Common;
using Windows.ApplicationModel.DataTransfer;

namespace PromptForge.App.Controls;

/// <summary>
/// Inline background task progress banner with mandatory Cancel button.
/// </summary>
public sealed class ProgressBanner : UserControl
{
    private readonly Border _border;
    private readonly TextBlock _titleBlock;
    private readonly TextBlock _percentBlock;
    private readonly ProgressBar _bar;
    private readonly Button _cancelButton;

    public event EventHandler? CancelRequested;

    public ProgressBanner()
    {
        Visibility = Visibility.Collapsed;

        var root = new Grid { ColumnSpacing = 12 };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 4 };
        _titleBlock = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        _bar = new ProgressBar { Minimum = 0, Maximum = 100, IsIndeterminate = true, Height = 4 };
        left.Children.Add(_titleBlock);
        left.Children.Add(_bar);

        _percentBlock = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_percentBlock, 1);

        _cancelButton = new Button { VerticalAlignment = VerticalAlignment.Center };
        _cancelButton.Click += (_, _) => CancelRequested?.Invoke(this, EventArgs.Empty);
        Grid.SetColumn(_cancelButton, 2);

        root.Children.Add(left);
        root.Children.Add(_percentBlock);
        root.Children.Add(_cancelButton);

        _border = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Child = root
        };
        Content = _border;

        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
    }

    public void Show(string message, int? percent, string cancelLabel)
    {
        Visibility = Visibility.Visible;
        _titleBlock.Text = message;
        _cancelButton.Content = cancelLabel;
        if (percent.HasValue)
        {
            _bar.IsIndeterminate = false;
            _bar.Value = Math.Clamp(percent.Value, 0, 100);
            _percentBlock.Text = $"{percent.Value}%";
        }
        else
        {
            _bar.IsIndeterminate = true;
            _percentBlock.Text = string.Empty;
        }
    }

    public void Hide()
    {
        Visibility = Visibility.Collapsed;
    }

    private void ApplyTheme()
    {
        if (ThemeBrushResolver.TryGetBrush(this, "AppSurface1Brush", out var bg) && bg is not null)
            _border.Background = bg;
        if (ThemeBrushResolver.TryGetBrush(this, "AppInfoBrush", out var brd) && brd is not null)
            _border.BorderBrush = brd;
    }
}

/// <summary>
/// Standardized Error State Panel: localized error.code + Copy correlationId + Retry CTA.
/// </summary>
public sealed class ErrorStatePanel : UserControl
{
    private readonly Border _border;
    private readonly TextBlock _codeBlock;
    private readonly TextBlock _messageBlock;
    private readonly TextBlock _correlationBlock;
    private readonly Button _copyButton;
    private readonly Button _retryButton;
    private string _correlationId = string.Empty;

    public event EventHandler? RetryRequested;

    public ErrorStatePanel()
    {
        Visibility = Visibility.Collapsed;

        var stack = new StackPanel { Spacing = 8 };
        _codeBlock = new TextBlock { FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        _messageBlock = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap };
        _correlationBlock = new TextBlock { FontSize = 11, IsTextSelectionEnabled = true };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        _copyButton = new Button();
        _copyButton.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_correlationId))
            {
                var pkg = new DataPackage();
                pkg.SetText(_correlationId);
                Clipboard.SetContent(pkg);
            }
        };
        _retryButton = new Button();
        _retryButton.Click += (_, _) => RetryRequested?.Invoke(this, EventArgs.Empty);

        actions.Children.Add(_retryButton);
        actions.Children.Add(_copyButton);

        stack.Children.Add(_codeBlock);
        stack.Children.Add(_messageBlock);
        stack.Children.Add(_correlationBlock);
        stack.Children.Add(actions);

        _border = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            Child = stack
        };
        Content = _border;

        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
    }

    public void ShowError(AppError error, ILocalizationService loc)
    {
        _correlationId = error.CorrelationId;
        _codeBlock.Text = error.Code;
        _messageBlock.Text = loc.GetErrorMessage(error);
        _correlationBlock.Text = $"CorrelationId: {error.CorrelationId}";
        _copyButton.Content = loc.GetString("Action_CopyCorrelationId");
        _retryButton.Content = loc.GetString("Action_Retry");
        Visibility = Visibility.Visible;
        ApplyTheme();
    }

    public void Clear()
    {
        Visibility = Visibility.Collapsed;
    }

    private void ApplyTheme()
    {
        if (ThemeBrushResolver.TryGetBrush(this, "AppDangerSubtleBrush", out var bg) && bg is not null)
            _border.Background = bg;
        if (ThemeBrushResolver.TryGetBrush(this, "AppDangerBrush", out var brd) && brd is not null)
        {
            _border.BorderBrush = brd;
            _codeBlock.Foreground = brd;
        }
    }
}

/// <summary>
/// Floating toast notification host bound to ToastService (max 3 visible, deduplicated).
/// </summary>
public sealed class ToastHost : StackPanel
{
    private const int MaxVisibleToasts = 3;
    private ToastService? _service;
    private readonly Dictionary<string, DateTimeOffset> _recentKeys = new(StringComparer.Ordinal);

    public ToastHost()
    {
        Spacing = 8;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 20, 20);
        MaxWidth = 420;
    }

    public void Bind(ToastService service)
    {
        if (_service is not null)
        {
            _service.ToastPublished -= OnToastPublished;
        }

        _service = service;
        _service.ToastPublished += OnToastPublished;
    }

    public void Unbind()
    {
        if (_service is not null)
        {
            _service.ToastPublished -= OnToastPublished;
            _service = null;
        }
    }

    private void OnToastPublished(object? sender, ToastNotification toast)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            var dedupKey = $"{toast.Severity}:{toast.Title}:{toast.Message}";
            var now = DateTimeOffset.UtcNow;
            if (_recentKeys.TryGetValue(dedupKey, out var lastSeen) && (now - lastSeen) < TimeSpan.FromSeconds(2))
            {
                return;
            }

            _recentKeys[dedupKey] = now;
            while (Children.Count >= MaxVisibleToasts)
            {
                Children.RemoveAt(0);
            }

            var bar = new InfoBar
            {
                Title = toast.Title,
                Message = toast.Message,
                IsOpen = true,
                IsClosable = true,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Severity = toast.Severity switch
                {
                    ToastSeverity.Success => InfoBarSeverity.Success,
                    ToastSeverity.Warning => InfoBarSeverity.Warning,
                    ToastSeverity.Error => InfoBarSeverity.Error,
                    _ => InfoBarSeverity.Informational
                }
            };

            if (ThemeBrushResolver.TryGetBrush(this, "AppBorderBrush", out var borderBrush) && borderBrush is not null)
            {
                bar.BorderBrush = borderBrush;
            }

            if (!string.IsNullOrWhiteSpace(toast.ActionLabel) && toast.ActionCallback is not null)
            {
                var btn = new Button { Content = toast.ActionLabel };
                btn.Click += (_, _) => toast.ActionCallback();
                bar.ActionButton = btn;
            }

            bar.Closed += (_, _) => Children.Remove(bar);
            Children.Add(bar);

            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(5);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                bar.IsOpen = false;
                Children.Remove(bar);
            };
            timer.Start();
        });
    }
}

/// <summary>
/// Container that leases the singleton Pooled WebView2 from WebView2HostService.
/// </summary>
public sealed class PooledWebViewHost : Grid
{
    private WebView2HostService? _hostService;

    public PooledWebViewHost()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        Unloaded += (_, _) => Detach();
    }

    public async Task<bool> AttachAsync(WebView2HostService service)
    {
        _hostService = service;
        return await service.AttachAsync(this);
    }

    public void Detach()
    {
        if (_hostService is not null)
        {
            _hostService.Detach(this);
        }
    }
}

/// <summary>
/// Virtualized list container using ListView + ItemsStackPanel (60fps for 500+ rows).
/// </summary>
public sealed class VirtualizedListPane : ListView
{
    public VirtualizedListPane()
    {
        SelectionMode = ListViewSelectionMode.Single;
        IsItemClickEnabled = true;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(this, ScrollBarVisibility.Auto);
    }
}
