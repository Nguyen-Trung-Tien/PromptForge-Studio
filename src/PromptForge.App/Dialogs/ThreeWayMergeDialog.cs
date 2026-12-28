using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Services;

namespace PromptForge.App.Dialogs;

/// <summary>
/// Interactive 3-Way Conflict Resolution Dialog (Base Old vs Incoming New vs User Override)
/// allowing the user to pick per-source or custom-edit the merged result before approving.
/// </summary>
public sealed class ThreeWayMergeDialog
{
    private readonly ILocalizationService _loc;

    public ThreeWayMergeDialog(ILocalizationService loc)
    {
        _loc = loc;
    }

    public async Task<string?> ShowAsync(
        XamlRoot xamlRoot,
        string blockTitle,
        string baseOld,
        string incomingNew,
        string userOverride)
    {
        var mono = new FontFamily("Cascadia Code");

        var columnsGrid = new Grid { ColumnSpacing = 10 };
        columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var baseBox = BuildReadOnlyColumn("Base Old", baseOld, mono);
        var incomingBox = BuildReadOnlyColumn("Incoming New", incomingNew, mono);
        var overrideBox = BuildReadOnlyColumn("User Override", userOverride, mono);
        Grid.SetColumn(baseBox, 0);
        Grid.SetColumn(incomingBox, 1);
        Grid.SetColumn(overrideBox, 2);
        columnsGrid.Children.Add(baseBox);
        columnsGrid.Children.Add(incomingBox);
        columnsGrid.Children.Add(overrideBox);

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
        root.Children.Add(columnsGrid);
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

        var res = await dialog.ShowAsync();
        return res == ContentDialogResult.Primary ? mergedEditor.Text : null;
    }

    private static StackPanel BuildReadOnlyColumn(string header, string content, FontFamily mono)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = header, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBox
        {
            Text = content,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = mono,
            FontSize = 11.5,
            Height = 150
        });
        return panel;
    }
}
