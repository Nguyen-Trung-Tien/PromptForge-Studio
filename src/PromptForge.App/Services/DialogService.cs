using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PromptForge.App.Services;

public sealed class DialogService
{
    private readonly ILocalizationService _loc;
    private readonly ThemeService _themeService;
    private XamlRoot? _xamlRoot;
    private int _openDialogCount;

    public DialogService(ILocalizationService loc, ThemeService themeService)
    {
        _loc = loc;
        _themeService = themeService;
    }

    public void AttachXamlRoot(XamlRoot xamlRoot)
    {
        _xamlRoot = xamlRoot;
    }

    public XamlRoot? CurrentXamlRoot => _xamlRoot;

    public bool IsDialogOpen => Volatile.Read(ref _openDialogCount) > 0;

    public ElementTheme ActiveTheme => _themeService.CurrentElementTheme;

    public async Task<ContentDialogResult> ShowTrackedDialogAsync(ContentDialog dialog)
    {
        dialog.RequestedTheme = _themeService.CurrentElementTheme;
        Interlocked.Increment(ref _openDialogCount);
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            Interlocked.Decrement(ref _openDialogCount);
        }
    }

    public async Task<bool> ShowConfirmAsync(
        string title,
        string message,
        string primaryLabel,
        bool isDanger = false)
    {
        if (_xamlRoot is null)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot,
            RequestedTheme = _themeService.CurrentElementTheme,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420
            },
            PrimaryButtonText = primaryLabel,
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = isDanger ? ContentDialogButton.Close : ContentDialogButton.Primary
        };

        if (isDanger)
        {
            var themeKey = ThemeBrushResolver.IsHighContrast()
                ? "HighContrast"
                : (_themeService.CurrentElementTheme == ElementTheme.Light ? "Light" : "Dark");
            if (ThemeBrushResolver.TryGetBrushForTheme(themeKey, "AppDangerBrush", out var dangerBrush) &&
                dangerBrush is not null)
            {
                dialog.Resources["ContentDialogPrimaryButtonBackground"] = dangerBrush;
                dialog.Resources["AccentButtonBackground"] = dangerBrush;
                dialog.Resources["AccentButtonBackgroundPointerOver"] = dangerBrush;
            }
        }

        var result = await ShowTrackedDialogAsync(dialog);
        return result == ContentDialogResult.Primary;
    }

    public async Task ShowAlertAsync(string title, string message, string? closeLabel = null)
    {
        if (_xamlRoot is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot,
            RequestedTheme = _themeService.CurrentElementTheme,
            Title = title,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            CloseButtonText = closeLabel ?? _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Close
        };

        await ShowTrackedDialogAsync(dialog);
    }

    public async Task<DirtyLeaveChoice> ShowDirtyGuardAsync()
    {
        if (_xamlRoot is null)
        {
            return DirtyLeaveChoice.DiscardAndLeave;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot,
            RequestedTheme = _themeService.CurrentElementTheme,
            Title = _loc.GetString("DirtyGuard_Title"),
            Content = new TextBlock
            {
                Text = _loc.GetString("DirtyGuard_Message"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 440
            },
            PrimaryButtonText = _loc.GetString("DirtyGuard_SaveAndContinue"),
            SecondaryButtonText = _loc.GetString("DirtyGuard_Discard"),
            CloseButtonText = _loc.GetString("DirtyGuard_Stay"),
            DefaultButton = ContentDialogButton.Primary
        };

        var res = await ShowTrackedDialogAsync(dialog);
        return res switch
        {
            ContentDialogResult.Primary => DirtyLeaveChoice.SaveAndLeave,
            ContentDialogResult.Secondary => DirtyLeaveChoice.DiscardAndLeave,
            _ => DirtyLeaveChoice.Stay
        };
    }

    public async Task<T?> ShowExecutionModalAsync<T>(
        string title,
        string initialStatus,
        Func<Action<string, int?>, CancellationToken, Task<T>> work)
    {
        if (_xamlRoot is null)
        {
            using var fallbackCts = new CancellationTokenSource();
            return await work((_, _) => { }, fallbackCts.Token);
        }

        using var cts = new CancellationTokenSource();
        var statusText = new TextBlock { Text = initialStatus, TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { IsIndeterminate = true, Minimum = 0, Maximum = 100 };
        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(statusText);
        panel.Children.Add(bar);

        var dialog = new ContentDialog
        {
            XamlRoot = _xamlRoot,
            RequestedTheme = _themeService.CurrentElementTheme,
            Title = title,
            Content = panel,
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Close
        };

        dialog.CloseButtonClick += (_, _) => cts.Cancel();

        T? result = default;
        Interlocked.Increment(ref _openDialogCount);
        var showTask = dialog.ShowAsync().AsTask();

        try
        {
            result = await work((msg, pct) =>
            {
                statusText.DispatcherQueue.TryEnqueue(() =>
                {
                    statusText.Text = msg;
                    if (pct.HasValue)
                    {
                        bar.IsIndeterminate = false;
                        bar.Value = Math.Clamp(pct.Value, 0, 100);
                    }
                    else
                    {
                        bar.IsIndeterminate = true;
                    }
                });
            }, cts.Token);
        }
        finally
        {
            dialog.Hide();
            await showTask;
            Interlocked.Decrement(ref _openDialogCount);
        }

        return result;
    }
}
