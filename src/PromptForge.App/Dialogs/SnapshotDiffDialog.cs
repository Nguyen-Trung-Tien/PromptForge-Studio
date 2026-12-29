using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PromptForge.App.Controls;
using PromptForge.App.Services;
using PromptForge.Domain.Models;

namespace PromptForge.App.Dialogs;

public sealed class SnapshotDiffDialog
{
    private readonly ILocalizationService _loc;
    private readonly WebView2HostService _webViewHost;
    private readonly DialogService _dialogs;

    public SnapshotDiffDialog(
        ILocalizationService loc,
        WebView2HostService webViewHost,
        DialogService dialogs)
    {
        _loc = loc;
        _webViewHost = webViewHost;
        _dialogs = dialogs;
    }

    public async Task ShowAsync(XamlRoot xamlRoot, IReadOnlyList<CompiledRunRecord> runs)
    {
        if (runs.Count < 2)
        {
            return;
        }

        var leftCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var rightCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var r in runs)
        {
            var label = $"{r.Id} • v{r.PackVersion} • {r.CreatedAt}";
            leftCombo.Items.Add(new ComboBoxItem { Content = label, Tag = r });
            rightCombo.Items.Add(new ComboBoxItem { Content = label, Tag = r });
        }

        leftCombo.SelectedIndex = 1;
        rightCombo.SelectedIndex = 0;

        var selectors = new Grid { ColumnSpacing = 10 };
        selectors.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        selectors.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(leftCombo, 0);
        Grid.SetColumn(rightCombo, 1);
        selectors.Children.Add(leftCombo);
        selectors.Children.Add(rightCombo);

        var diffHost = new PooledWebViewHost { Height = 420 };
        var diffBorder = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Child = diffHost
        };
        var themeKey = ThemeBrushResolver.IsHighContrast()
            ? "HighContrast"
            : (_dialogs.ActiveTheme == ElementTheme.Light ? "Light" : "Dark");
        if (ThemeBrushResolver.TryGetBrushForTheme(themeKey, "AppBorderBrush", out var bBrush) && bBrush is not null)
        {
            diffBorder.BorderBrush = bBrush;
        }

        var root = new StackPanel { Spacing = 10, MinWidth = 480, MaxWidth = 760 };
        root.Children.Add(selectors);
        root.Children.Add(diffBorder);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("Projects_CompareSnapshots"),
            Content = root,
            CloseButtonText = _loc.GetString("Action_Close"),
            DefaultButton = ContentDialogButton.Close
        };

        async Task RenderSelectedDiffAsync()
        {
            if (leftCombo.SelectedItem is not ComboBoxItem lItem || lItem.Tag is not CompiledRunRecord leftRun) return;
            if (rightCombo.SelectedItem is not ComboBoxItem rItem || rItem.Tag is not CompiledRunRecord rightRun) return;

            var leftText = FlattenPhases(leftRun.PhasesSnapshotJson);
            var rightText = FlattenPhases(rightRun.PhasesSnapshotJson);
            await _webViewHost.RenderDiffAsync($"{leftRun.Id} -> {rightRun.Id}", leftText, rightText);
        }

        dialog.Opened += async (_, _) =>
        {
            await diffHost.AttachAsync(_webViewHost);
            await RenderSelectedDiffAsync();
        };

        leftCombo.SelectionChanged += async (_, _) => await RenderSelectedDiffAsync();
        rightCombo.SelectionChanged += async (_, _) => await RenderSelectedDiffAsync();

        try
        {
            await _dialogs.ShowTrackedDialogAsync(dialog);
        }
        finally
        {
            diffHost.Detach();
        }
    }

    private static string FlattenPhases(string phasesJson)
    {
        try
        {
            var phases = JsonSerializer.Deserialize<List<CompiledPhaseOutput>>(phasesJson) ?? [];
            return string.Join("\n\n---\n\n", phases.Select(p => $"## [{p.PhaseKey}]\n{p.MarkdownContent}"));
        }
        catch
        {
            return phasesJson;
        }
    }
}
