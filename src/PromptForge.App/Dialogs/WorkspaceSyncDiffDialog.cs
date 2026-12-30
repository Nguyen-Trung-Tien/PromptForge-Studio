using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Services;
using PromptForge.Domain.Models;

namespace PromptForge.App.Dialogs;

public sealed class WorkspaceSyncDiffDialog
{
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;

    public WorkspaceSyncDiffDialog(ILocalizationService loc, DialogService dialogs)
    {
        _loc = loc;
        _dialogs = dialogs;
    }

    public async Task<bool> ShowAsync(XamlRoot xamlRoot, WorkspaceSyncDiffPreview preview)
    {
        var summaryText = new TextBlock
        {
            Text = string.Format(
                _loc.GetString("SyncDiff_SummaryFormat"),
                preview.WorkspaceName,
                preview.TargetRootPath,
                preview.AddedCount,
                preview.ModifiedCount,
                preview.DeletedCount,
                preview.UnchangedCount),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5
        };

        var fileList = new ListView
        {
            MaxHeight = 220,
            SelectionMode = ListViewSelectionMode.Single
        };

        var diffContentBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 210,
            FontFamily = new FontFamily("Cascadia Code, Consolas"),
            FontSize = 12
        };
        ScrollViewer.SetVerticalScrollBarVisibility(diffContentBox, ScrollBarVisibility.Auto);

        foreach (var file in preview.Files)
        {
            var badge = file.Action switch
            {
                SyncFileAction.Add => "[ADD]",
                SyncFileAction.Modify => "[MOD]",
                SyncFileAction.Delete => "[DEL]",
                _ => "[OK]"
            };

            fileList.Items.Add(new ListViewItem
            {
                Tag = file,
                Content = $"{badge} {file.RelativePath} ({file.SourceKind})"
            });
        }

        fileList.SelectionChanged += (_, _) =>
        {
            if (fileList.SelectedItem is ListViewItem { Tag: WorkspaceSyncFileDiff f })
            {
                diffContentBox.Text = FormatFileDiffPreview(f);
            }
        };

        if (fileList.Items.Count > 0)
        {
            fileList.SelectedIndex = 0;
        }
        else
        {
            diffContentBox.Text = _loc.GetString("SyncDiff_NoFiles");
        }

        var confirmCheck = new CheckBox
        {
            Content = _loc.GetString("Export_ConfirmDiffCheck"),
            IsChecked = false
        };

        var content = new StackPanel
        {
            Spacing = 10,
            MinWidth = 640
        };
        content.Children.Add(summaryText);
        content.Children.Add(fileList);
        content.Children.Add(diffContentBox);
        content.Children.Add(confirmCheck);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("SyncDiff_Title"),
            Content = content,
            PrimaryButtonText = _loc.GetString("SyncDiff_ConfirmSync"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Close,
            IsPrimaryButtonEnabled = false
        };

        confirmCheck.Checked += (_, _) => dialog.IsPrimaryButtonEnabled = preview.HasChanges;
        confirmCheck.Unchecked += (_, _) => dialog.IsPrimaryButtonEnabled = false;

        var res = await _dialogs.ShowTrackedDialogAsync(dialog);
        return res == ContentDialogResult.Primary && preview.HasChanges;
    }

    private static string FormatFileDiffPreview(WorkspaceSyncFileDiff diff)
    {
        return diff.Action switch
        {
            SyncFileAction.Add => $"+++ {diff.RelativePath}\n\n{diff.ProposedContent ?? string.Empty}",
            SyncFileAction.Delete => $"--- {diff.RelativePath}\n\n{diff.ExistingContent ?? string.Empty}",
            SyncFileAction.Modify => $"--- EXISTING ({diff.RelativePath})\n{diff.ExistingContent ?? string.Empty}\n\n+++ PROPOSED ({diff.RelativePath})\n{diff.ProposedContent ?? string.Empty}",
            _ => $"=== UNCHANGED ({diff.RelativePath})\n\n{diff.ProposedContent ?? diff.ExistingContent ?? string.Empty}"
        };
    }
}
