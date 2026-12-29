using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PromptForge.App.Controls;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Models;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Dialogs;

/// <summary>
/// Export Bridge Dialog supporting both .zip archive export and Local Repo direct write
/// with mandatory file diff inspection on Pooled WebView2 before overwriting.
/// </summary>
public sealed class ExportDiffConfirmDialog
{
    private readonly IExportBridgeService _exportBridge;
    private readonly ILocalizationService _loc;
    private readonly WebView2HostService _webViewHost;
    private readonly DialogService _dialogs;
    private readonly ToastService _toast;

    public ExportDiffConfirmDialog(
        IExportBridgeService exportBridge,
        ILocalizationService loc,
        WebView2HostService webViewHost,
        DialogService dialogs,
        ToastService toast)
    {
        _exportBridge = exportBridge;
        _loc = loc;
        _webViewHost = webViewHost;
        _dialogs = dialogs;
        _toast = toast;
    }

    public async Task ShowAsync(XamlRoot xamlRoot, CompiledPromptBundle bundle, string? defaultRepoPath)
    {
        var modeRadio = new RadioButtons
        {
            MaxColumns = 2,
            ItemsSource = new[] { _loc.GetString("Export_ModeZip"), _loc.GetString("Export_ModeLocalRepo") },
            SelectedIndex = string.IsNullOrWhiteSpace(defaultRepoPath) ? 0 : 1
        };

        var targetBox = new TextBox
        {
            Text = defaultRepoPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), $"{bundle.Config.ProjectName}_prompts.zip"),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var browseBtn = new Button { Content = _loc.GetString("Export_ChooseTarget") };
        var pathRow = new Grid { ColumnSpacing = 8 };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(targetBox, 0);
        Grid.SetColumn(browseBtn, 1);
        pathRow.Children.Add(targetBox);
        pathRow.Children.Add(browseBtn);

        var diffList = new ListView { Height = 120, SelectionMode = ListViewSelectionMode.Single };
        var diffHost = new PooledWebViewHost { Height = 200 };
        var diffBorder = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Child = diffHost,
            Visibility = Visibility.Collapsed
        };
        var themeKey = ThemeBrushResolver.IsHighContrast()
            ? "HighContrast"
            : (_dialogs.ActiveTheme == ElementTheme.Light ? "Light" : "Dark");
        if (ThemeBrushResolver.TryGetBrushForTheme(themeKey, "AppBorderBrush", out var borderBrush) && borderBrush is not null)
        {
            diffBorder.BorderBrush = borderBrush;
        }

        var confirmCheck = new CheckBox
        {
            Content = _loc.GetString("Export_ConfirmDiffCheck"),
            Visibility = Visibility.Collapsed
        };

        var errorPanel = new ErrorStatePanel();
        var currentEntries = new List<ExportFileDiff>();

        var root = new StackPanel { Spacing = 10, MinWidth = 460, MaxWidth = 720 };
        root.Children.Add(modeRadio);
        root.Children.Add(pathRow);
        root.Children.Add(errorPanel);
        root.Children.Add(diffList);
        root.Children.Add(diffBorder);
        root.Children.Add(confirmCheck);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("Export_Title"),
            Content = root,
            PrimaryButtonText = _loc.GetString("Export_ConfirmWrite"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        var previewSucceeded = false;

        void UpdatePrimaryEnabled()
        {
            var isLocal = modeRadio.SelectedIndex == 1;
            var path = targetBox.Text.Trim();
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(path) &&
                                            (!isLocal || (Directory.Exists(path) && previewSucceeded && confirmCheck.IsChecked == true));
        }

        async Task RefreshDiffPreviewAsync()
        {
            errorPanel.Clear();
            diffList.Items.Clear();
            currentEntries.Clear();
            previewSucceeded = false;
            var isLocal = modeRadio.SelectedIndex == 1;
            diffList.Visibility = isLocal ? Visibility.Visible : Visibility.Collapsed;
            diffBorder.Visibility = isLocal ? Visibility.Visible : Visibility.Collapsed;
            confirmCheck.Visibility = isLocal ? Visibility.Visible : Visibility.Collapsed;

            if (isLocal && Directory.Exists(targetBox.Text.Trim()))
            {
                var prev = await _exportBridge.PreviewLocalRepoExportAsync(bundle, targetBox.Text.Trim());
                if (prev.IsSuccess && prev.Value is not null)
                {
                    previewSucceeded = true;
                    foreach (var entry in prev.Value.Entries)
                    {
                        currentEntries.Add(entry);
                        diffList.Items.Add($"[{entry.Kind.ToString().ToUpperInvariant()}] {entry.RelativePath}");
                    }

                    await diffHost.AttachAsync(_webViewHost);
                    if (currentEntries.Count > 0)
                    {
                        diffList.SelectedIndex = 0;
                    }
                }
                else if (prev.Error is not null)
                {
                    errorPanel.ShowError(prev.Error, _loc);
                }
            }

            UpdatePrimaryEnabled();
        }

        diffList.SelectionChanged += async (_, _) =>
        {
            if (diffList.SelectedIndex < 0 || diffList.SelectedIndex >= currentEntries.Count) return;
            var entry = currentEntries[diffList.SelectedIndex];
            var repoRoot = targetBox.Text.Trim();
            var fullPath = Path.Combine(repoRoot, entry.RelativePath);
            var oldText = File.Exists(fullPath) ? await File.ReadAllTextAsync(fullPath) : string.Empty;
            var phaseMatch = bundle.Phases.FirstOrDefault(p => entry.RelativePath.Contains(p.PhaseKey, StringComparison.OrdinalIgnoreCase));
            var newText = entry.NewContent ?? phaseMatch?.MarkdownContent ?? string.Empty;
            await _webViewHost.RenderDiffAsync(entry.RelativePath, oldText, newText);
        };

        browseBtn.Click += async (_, _) =>
        {
            var hwnd = Process.GetCurrentProcess().MainWindowHandle;
            if (modeRadio.SelectedIndex == 0)
            {
                var picker = new FileSavePicker();
                InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeChoices.Add("ZIP Archive", [".zip"]);
                picker.SuggestedFileName = $"{bundle.Config.ProjectName}_prompts";
                var file = await picker.PickSaveFileAsync();
                if (file is not null)
                {
                    targetBox.Text = file.Path;
                }
            }
            else
            {
                var picker = new FolderPicker();
                InitializeWithWindow.Initialize(picker, hwnd);
                picker.FileTypeFilter.Add("*");
                var folder = await picker.PickSingleFolderAsync();
                if (folder is not null)
                {
                    targetBox.Text = folder.Path;
                }
            }

            await RefreshDiffPreviewAsync();
        };

        modeRadio.SelectionChanged += async (_, _) =>
        {
            var isLocal = modeRadio.SelectedIndex == 1;
            var cur = targetBox.Text.Trim();
            if (!isLocal && !cur.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var safeName = string.IsNullOrWhiteSpace(bundle.Config.ProjectName) ? "prompts" : bundle.Config.ProjectName.Replace(' ', '_');
                targetBox.Text = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"{safeName}_prompts.zip");
            }
            else if (isLocal && cur.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                targetBox.Text = !string.IsNullOrWhiteSpace(defaultRepoPath)
                    ? defaultRepoPath
                    : Path.GetDirectoryName(cur) ?? string.Empty;
            }

            await RefreshDiffPreviewAsync();
        };
        targetBox.TextChanged += (_, _) => UpdatePrimaryEnabled();
        confirmCheck.Checked += (_, _) => UpdatePrimaryEnabled();
        confirmCheck.Unchecked += (_, _) => UpdatePrimaryEnabled();

        await RefreshDiffPreviewAsync();
        ContentDialogResult result;
        try
        {
            result = await _dialogs.ShowTrackedDialogAsync(dialog);
        }
        finally
        {
            diffHost.Detach();
        }

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        var target = targetBox.Text.Trim();
        var isZip = modeRadio.SelectedIndex == 0;

        var writeRes = await _dialogs.ShowExecutionModalAsync(
            _loc.GetString("Export_Title"),
            target,
            async (report, ct) =>
            {
                report(target, 30);
                var r = isZip
                    ? await _exportBridge.ExportZipAsync(bundle, target, null, ct)
                    : await _exportBridge.WriteToLocalRepoAsync(bundle, target, null, ct);
                report(target, 100);
                return r;
            });

        if (writeRes.IsSuccess)
        {
            var explorerTarget = isZip ? Path.GetDirectoryName(target) ?? target : target;
            _toast.Show(
                _loc.GetString("Export_Title"),
                _loc.GetString("Export_SuccessToast"),
                ToastSeverity.Success,
                _loc.GetString("Action_OpenInExplorer"),
                () =>
                {
                    if (Directory.Exists(explorerTarget))
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{explorerTarget}\"") { UseShellExecute = true });
                    }
                });
        }
        else if (writeRes.Error is not null)
        {
            _toast.Show(writeRes.Error.Code, _loc.GetErrorMessage(writeRes.Error), ToastSeverity.Error);
        }
    }
}
