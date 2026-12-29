using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Controls;
using PromptForge.App.Services;

namespace PromptForge.App.Dialogs;

/// <summary>
/// Interactive 3-Way Conflict Resolution Dialog (Base Old vs Incoming New vs User Override)
/// sharing the single PooledWebViewHost (RENDER_THREE_WAY) plus an editable merge box.
/// </summary>
public sealed class ThreeWayMergeDialog
{
    private readonly ILocalizationService _loc;
    private readonly WebView2HostService _webViewHost;
    private readonly DialogService _dialogs;

    public ThreeWayMergeDialog(
        ILocalizationService loc,
        WebView2HostService webViewHost,
        DialogService dialogs)
    {
        _loc = loc;
        _webViewHost = webViewHost;
        _dialogs = dialogs;
    }

    public async Task<string?> ShowAsync(
        XamlRoot xamlRoot,
        string blockTitle,
        string baseOld,
        string incomingNew,
        string userOverride)
    {
        var mono = Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AppMonoFont", out var fObj) && fObj is FontFamily ff
            ? ff
            : new FontFamily("Cascadia Code");

        var diffHost = new PooledWebViewHost { Height = 220 };
        var diffBorder = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Child = diffHost
        };
        var themeKey = ThemeBrushResolver.IsHighContrast()
            ? "HighContrast"
            : (_dialogs.ActiveTheme == ElementTheme.Light ? "Light" : "Dark");
        if (ThemeBrushResolver.TryGetBrushForTheme(themeKey, "AppBorderBrush", out var borderBrush) && borderBrush is not null)
        {
            diffBorder.BorderBrush = borderBrush;
        }

        var mergedEditor = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(userOverride) ? incomingNew : userOverride,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = mono,
            FontSize = 12,
            Height = 160
        };

        var keepUserBtn = new Button { Content = _loc.GetString("Merge_KeepUser") };
        keepUserBtn.Click += (_, _) => mergedEditor.Text = userOverride;

        var takeIncomingBtn = new Button { Content = _loc.GetString("Merge_TakeIncoming") };
        takeIncomingBtn.Click += (_, _) => mergedEditor.Text = incomingNew;

        var customBtn = new Button { Content = _loc.GetString("Merge_CustomEdit") };
        customBtn.Click += (_, _) => mergedEditor.Text = $"{userOverride}\n\n{incomingNew}".Trim();

        var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        quickRow.Children.Add(keepUserBtn);
        quickRow.Children.Add(takeIncomingBtn);
        quickRow.Children.Add(customBtn);

        var root = new StackPanel { Spacing = 10, MinWidth = 740, MaxWidth = 860 };
        root.Children.Add(new TextBlock { Text = blockTitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        root.Children.Add(diffBorder);
        root.Children.Add(quickRow);
        root.Children.Add(mergedEditor);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("Merge_Title"),
            Content = root,
            PrimaryButtonText = _loc.GetString("Merge_ConfirmApprove"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        await diffHost.AttachAsync(_webViewHost);
        await _webViewHost.RenderThreeWayAsync(
            _loc.GetString("Diff_BaseOld"),
            baseOld,
            _loc.GetString("Diff_IncomingNew"),
            incomingNew,
            _loc.GetString("Diff_UserOverride"),
            userOverride);

        try
        {
            var res = await _dialogs.ShowTrackedDialogAsync(dialog);
            return res == ContentDialogResult.Primary ? mergedEditor.Text : null;
        }
        finally
        {
            diffHost.Detach();
        }
    }
}
