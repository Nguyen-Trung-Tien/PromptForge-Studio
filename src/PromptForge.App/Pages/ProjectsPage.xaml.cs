using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Controls;
using PromptForge.App.Dialogs;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Domain.Entities;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Pages;

public sealed partial class ProjectsPage : Page
{
    private readonly ProjectsViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly ExportDiffConfirmDialog _exportDialog;
    private readonly CreateOrRenameProjectDialog _projectDialog;
    private readonly SnapshotDiffDialog _snapshotDiffDialog;
    private readonly AppStateService _appState;

    private bool _suppressProjectSelection;
    private string _lastProjectsSignature = string.Empty;

    public ProjectsViewModel ViewModel => _vm;

    public ProjectsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<ProjectsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _exportDialog = sp.GetRequiredService<ExportDiffConfirmDialog>();
        _projectDialog = sp.GetRequiredService<CreateOrRenameProjectDialog>();
        _snapshotDiffDialog = sp.GetRequiredService<SnapshotDiffDialog>();
        _appState = sp.GetRequiredService<AppStateService>();

        ScanProgressBanner.CancelRequested += (_, _) => _vm.CancelScan();
        ProjectsErrorPanel.RetryRequested += async (_, _) => await _vm.RefreshAsync();
        LockNextPhaseCheck.Checked += (_, _) => _vm.LockNextPhaseReminder = true;
        LockNextPhaseCheck.Unchecked += (_, _) => _vm.LockNextPhaseReminder = false;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _loc.LanguageChanged += OnLanguageChanged;
        _vm.PropertyChanged += OnViewModelPropertyChanged;

        ApplyLocalizedLabels();
        await _vm.ActivateAsync();
        RenderAll();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _loc.LanguageChanged -= OnLanguageChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        ProjectsListView.Items.Clear();
        DodChecklistHost.Children.Clear();
        SnapshotsListHost.Children.Clear();
        _vm.Deactivate();
    }

    private void OnLanguageChanged(object? sender, string lang) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalizedLabels();
            RenderAll();
        });

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        DispatcherQueue.TryEnqueue(RenderAll);

    private void ApplyLocalizedLabels()
    {
        PageTitleText.Text = _loc.GetString("Projects_Title");
        NewProjectButton.Content = _loc.GetString("Projects_NewProject");
        ScanRepoButton.Content = _loc.GetString("Projects_ScanBrownfield");
        SearchBox.PlaceholderText = _loc.GetString("Projects_SearchPlaceholder");
        EmptyTitleText.Text = _loc.GetString("Projects_EmptyTitle");
        EmptyDescText.Text = _loc.GetString("Projects_EmptyDesc");
        EmptyNewBtn.Content = _loc.GetString("Projects_NewProject");
        EmptyScanBtn.Content = _loc.GetString("Projects_ScanBrownfield");
        FilteredEmptyText.Text = _loc.GetString("Projects_FilteredEmptyTitle");
        ResetFilterButton.Content = _loc.GetString("Action_ResetFilters");
        OpenStudioButton.Content = _loc.GetString("Projects_OpenInStudio");
        ExportProjectButton.Content = _loc.GetString("Studio_ExportBridge");
        RenameProjectButton.Content = _loc.GetString("Projects_Rename");
        DeleteProjectButton.Content = _loc.GetString("Action_Delete");
        CompareSnapshotsButton.Content = _loc.GetString("Projects_CompareSnapshots");
        DodHeaderText.Text = _loc.GetString("Projects_DodHeader");
        LockNextPhaseCheck.Content = _loc.GetString("Projects_LockNextPhase");
        SnapshotsHeaderText.Text = _loc.GetString("Projects_SnapshotsHeader");
        SnapshotsPaginationBar.ApplyLocalizedLabels(_loc);
        ScanResultHeaderText.Text = _loc.GetString("Projects_ScanResultHeader");
        ApplyScanButton.Content = _loc.GetString("Projects_ApplyScanResult");
        EmptyApplyScanBtn.Content = _loc.GetString("Projects_ApplyScanResult");
        DodEmptyText.Text = _loc.GetString("Projects_NoDodHint");
        SnapshotsEmptyText.Text = _loc.GetString("Projects_NoSnapshotsHint");

        var platItems = new (string Tag, string Label)[]
        {
            ("ALL", _loc.GetString("Common_All")),
            ("DESKTOP_NATIVE", _loc.GetString("Option_Platform_Desktop")),
            ("WEB_FULLSTACK", _loc.GetString("Option_Platform_Web"))
        };
        if (PlatformFilterCombo.Items.Count == platItems.Length && PlatformFilterCombo.Items.All(x => x is ComboBoxItem))
        {
            for (var i = 0; i < platItems.Length; i++)
            {
                var cbi = (ComboBoxItem)PlatformFilterCombo.Items[i];
                cbi.Content = platItems[i].Label;
                cbi.Tag = platItems[i].Tag;
            }
        }
        else
        {
            PlatformFilterCombo.Items.Clear();
            foreach (var it in platItems) PlatformFilterCombo.Items.Add(new ComboBoxItem { Content = it.Label, Tag = it.Tag });
            PlatformFilterCombo.SelectedIndex = _vm.PlatformFilter switch { "DESKTOP_NATIVE" => 1, "WEB_FULLSTACK" => 2, _ => 0 };
        }

        var sortLabels = new[]
        {
            _loc.GetString("Projects_SortNewest"),
            _loc.GetString("Projects_SortNameAsc"),
            _loc.GetString("Projects_SortNameDesc")
        };
        if (SortCombo.Items.Count == sortLabels.Length && SortCombo.Items.All(x => x is ComboBoxItem))
        {
            for (var i = 0; i < sortLabels.Length; i++) ((ComboBoxItem)SortCombo.Items[i]).Content = sortLabels[i];
        }
        else
        {
            SortCombo.Items.Clear();
            foreach (var lbl in sortLabels) SortCombo.Items.Add(new ComboBoxItem { Content = lbl });
            SortCombo.SelectedIndex = 0;
        }
    }

    private void RenderAll()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = !_vm.IsLoading && _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        PopulatedGrid.Visibility = !_vm.IsLoading && !_vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (_vm.IsLoading)
        {
            return;
        }
        FilteredEmptyPanel.Visibility = _vm.IsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        ProjectsListView.Visibility = _vm.IsFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;

        if (_vm.IsScanningRepo)
        {
            ScanProgressBanner.Show(_loc.GetString("Projects_ScanBrownfield"), null, _loc.GetString("Action_Cancel"));
        }
        else
        {
            ScanProgressBanner.Hide();
        }

        if (_vm.FatalError is not null)
        {
            ProjectsErrorPanel.ShowError(_vm.FatalError, _loc);
        }
        else
        {
            ProjectsErrorPanel.Clear();
        }

        RebuildProjectList();
        RebuildSelectedProjectDetails();
    }

    private void RebuildProjectList()
    {
        var projSig = string.Join("|", _vm.FilteredProjects.Select(p => $"{p.Id}:{p.Name}:{p.Version}:{p.LocalRepoPath}"));
        if (string.Equals(projSig, _lastProjectsSignature, StringComparison.Ordinal))
        {
            return;
        }

        _lastProjectsSignature = projSig;
        _suppressProjectSelection = true;
        try
        {
            ProjectsListView.Items.Clear();
            var selectedIdx = -1;
            for (var i = 0; i < _vm.FilteredProjects.Count; i++)
            {
                var proj = _vm.FilteredProjects[i];
                if (_vm.SelectedProject?.Id == proj.Id)
                {
                    selectedIdx = i;
                }

                var itemPanel = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
                itemPanel.Children.Add(new TextBlock { Text = proj.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                var sub = new TextBlock
                {
                    Text = $"{proj.LocalRepoPath ?? _loc.GetString("Projects_NoLocalRepo")} • v{proj.Version} • schema v{proj.ConfigSchemaVersion}",
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) sub.Foreground = mb;
                itemPanel.Children.Add(sub);

                // Context Menu (MenuFlyout) per item
                var flyout = new MenuFlyout();
                var openItem = new MenuFlyoutItem { Text = _loc.GetString("Projects_OpenInStudio") };
                openItem.Click += (_, _) => _vm.OpenInStudio(proj);
                var rescanItem = new MenuFlyoutItem { Text = _loc.GetString("Projects_RescanRepo") };
                rescanItem.Click += async (_, _) =>
                {
                    if (!string.IsNullOrWhiteSpace(proj.LocalRepoPath) && Directory.Exists(proj.LocalRepoPath))
                    {
                        await _vm.SelectProjectAsync(proj);
                        await _vm.ScanLocalRepoAsync(proj.LocalRepoPath);
                    }
                    else
                    {
                        OnScanRepoClicked(this, new RoutedEventArgs());
                    }
                };
                var dupItem = new MenuFlyoutItem { Text = _loc.GetString("Projects_Duplicate") };
                dupItem.Click += async (_, _) => await _vm.DuplicateProjectAsync(proj);
                var delItem = new MenuFlyoutItem { Text = _loc.GetString("Action_Delete") };
                delItem.Click += async (_, _) => await _vm.DeleteProjectAsync(proj);

                flyout.Items.Add(openItem);
                flyout.Items.Add(rescanItem);
                flyout.Items.Add(dupItem);
                flyout.Items.Add(new MenuFlyoutSeparator());
                flyout.Items.Add(delItem);

                var lvi = new ListViewItem
                {
                    Content = itemPanel,
                    Tag = proj,
                    ContextFlyout = flyout
                };
                ProjectsListView.Items.Add(lvi);
            }

            if (selectedIdx >= 0)
            {
                ProjectsListView.SelectedIndex = selectedIdx;
            }
        }
        finally
        {
            _suppressProjectSelection = false;
        }
    }

    private void RebuildSelectedProjectDetails()
    {
        if (_vm.SelectedProject is not null)
        {
            SelectedProjectNameText.Text = _vm.SelectedProject.Name;
            SelectedProjectMetaText.Text = $"ID: {_vm.SelectedProject.Id} | Repo: {_vm.SelectedProject.LocalRepoPath ?? "-"} | Updated: {_vm.SelectedProject.UpdatedAt}";
            OpenStudioButton.IsEnabled = true;
            ExportProjectButton.IsEnabled = true;
            RenameProjectButton.IsEnabled = true;
            DeleteProjectButton.IsEnabled = true;
        }
        else
        {
            SelectedProjectNameText.Text = _loc.GetString("TitleBar_NoActiveProject");
            SelectedProjectMetaText.Text = string.Empty;
            OpenStudioButton.IsEnabled = false;
            ExportProjectButton.IsEnabled = false;
            RenameProjectButton.IsEnabled = false;
            DeleteProjectButton.IsEnabled = false;
        }

        CompareSnapshotsButton.IsEnabled = _vm.CompiledRuns.Count >= 2;

        // Scan review panel (works in both Populated and Empty states)
        if (_vm.LatestScanSummary is not null)
        {
            EmptyScanReviewCard.Visibility = _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            EmptyScanSummaryText.Text = $"{_vm.LatestScanSummary.RepoRootPath} ({_vm.LatestScanSummary.FilesScanned} files • {_vm.LatestScanSummary.ProposedConfig.Platform} / {_vm.LatestScanSummary.ProposedConfig.Stack})";

            ScanReviewCard.Visibility = Visibility.Visible;
            ScanSignalsHost.Children.Clear();
            ScanSignalsHost.Children.Add(new TextBlock
            {
                Text = $"{_vm.LatestScanSummary.RepoRootPath} ({_vm.LatestScanSummary.FilesScanned} files, confidence {_vm.LatestScanSummary.OverallConfidence:P0})",
                FontSize = 12
            });
            foreach (var sig in _vm.LatestScanSummary.Signals)
            {
                ScanSignalsHost.Children.Add(new StatusBadge
                {
                    Text = $"{sig.IndicatorFile} -> {sig.StackKey} ({sig.Confidence:P0})",
                    Tone = BadgeTone.Info,
                    HorizontalAlignment = HorizontalAlignment.Left
                });
            }
        }
        else
        {
            EmptyScanReviewCard.Visibility = Visibility.Collapsed;
            ScanReviewCard.Visibility = Visibility.Collapsed;
        }

        // DoD Checklist
        DodProgressBar.Value = _vm.PhaseCompletionPercent;
        DodPercentText.Text = $"{_vm.PhaseCompletionPercent:F0}%";
        LockNextPhaseCheck.IsChecked = _vm.LockNextPhaseReminder;
        DodEmptyText.Visibility = _vm.ChecklistItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DodChecklistHost.Children.Clear();
        for (var idx = 0; idx < _vm.ChecklistItems.Count; idx++)
        {
            var captured = _vm.ChecklistItems[idx];
            var prevIncomplete = _vm.LockNextPhaseReminder &&
                                 idx > 0 &&
                                 !_vm.ChecklistItems[idx - 1].IsCompleted;
            var cb = new CheckBox
            {
                Content = $"[{captured.PhaseKey.ToUpperInvariant()}] {captured.Title}",
                IsChecked = captured.IsCompleted,
                IsEnabled = !prevIncomplete || captured.IsCompleted
            };
            cb.Checked += async (_, _) => await _vm.ToggleChecklistItemAsync(captured.Id, true);
            cb.Unchecked += async (_, _) => await _vm.ToggleChecklistItemAsync(captured.Id, false);
            DodChecklistHost.Children.Add(cb);
        }

        // Snapshots list
        SnapshotsEmptyText.Visibility = _vm.CompiledRuns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SnapshotsListHost.Children.Clear();
        var accentStyle = Microsoft.UI.Xaml.Application.Current.Resources["AccentButtonStyle"] as Style;
        foreach (var run in SnapshotsPaginationBar.Slice(_vm.CompiledRuns))
        {
            var capturedRun = run;
            var isSelected = _vm.SelectedRun?.Id == capturedRun.Id;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var btn = new Button
            {
                Content = $"{capturedRun.Id} • Pack {capturedRun.PackVersion} • {capturedRun.CreatedAt}",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Style = isSelected ? accentStyle : null
            };
            btn.Click += (_, _) =>
            {
                _vm.SelectRun(capturedRun);
                RebuildSelectedProjectDetails();
            };
            Grid.SetColumn(btn, 0);

            var restoreBtn = new Button { Content = _loc.GetString("Projects_RestoreSnapshot") };
            restoreBtn.Click += (_, _) => _vm.RestoreSnapshotToStudio(capturedRun);
            Grid.SetColumn(restoreBtn, 1);

            row.Children.Add(btn);
            row.Children.Add(restoreBtn);
            SnapshotsListHost.Children.Add(row);
        }
    }

    private void OnSnapshotsPageChanged(object sender, PaginationChangedEventArgs e)
    {
        RebuildSelectedProjectDetails();
    }

    private async void OnNewProjectClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null)
        {
            await _vm.CreateProjectAsync();
            return;
        }

        var result = await _projectDialog.ShowAsync(XamlRoot, isRename: false);
        if (result is null) return;

        var cfg = new PromptForge.Domain.Models.ProjectConfig
        {
            SchemaVersion = 1,
            ProjectName = result.Name,
            Platform = result.Platform,
            Stack = result.Stack,
            InfraMode = PromptForge.Domain.Models.StackPresetDefaults.GetDefaultInfraModeForPlatform(result.Platform),
            DesktopTopology = result.Platform.Equals("DESKTOP_NATIVE", StringComparison.OrdinalIgnoreCase) ? "LOCAL_EMBEDDED" : "CLIENT_SERVER",
            Variables = new Dictionary<string, string>(PromptForge.Domain.Models.StackPresetDefaults.GetDefaults(result.Stack), StringComparer.OrdinalIgnoreCase)
        };

        await _vm.CreateProjectAsync(result.Name, null, cfg);
    }

    private async void OnRenameProjectClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null || _vm.SelectedProject is null) return;
        var res = await _projectDialog.ShowAsync(XamlRoot, isRename: true, initialName: _vm.SelectedProject.Name);
        if (res is not null)
        {
            await _vm.RenameProjectAsync(_vm.SelectedProject, res.Name);
        }
    }

    private async void OnDeleteProjectClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedProject is not null)
        {
            await _vm.DeleteProjectAsync(_vm.SelectedProject);
        }
    }

    private async void OnCompareSnapshotsClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null || _vm.CompiledRuns.Count < 2) return;
        await _snapshotDiffDialog.ShowAsync(XamlRoot, _vm.CompiledRuns);
    }

    private async void OnScanRepoClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        var hwnd = _appState.MainWindowHandle != 0 ? _appState.MainWindowHandle : Process.GetCurrentProcess().MainWindowHandle;
        InitializeWithWindow.Initialize(picker, hwnd);
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            await _vm.ScanLocalRepoAsync(folder.Path);
        }
    }

    private async void OnApplyScanClicked(object sender, RoutedEventArgs e)
    {
        await _vm.ApplyLatestScanAsync();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _vm.SearchQuery = SearchBox.Text;
        _vm.ApplyFilter();
        RenderAll();
    }

    private void OnPlatformFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        var pf = (PlatformFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        if (!string.IsNullOrEmpty(pf) && _vm.PlatformFilter != pf)
        {
            _vm.PlatformFilter = pf;
            _vm.ApplyFilter();
            RenderAll();
        }
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        _vm.SortOrder = SortCombo.SelectedIndex switch
        {
            1 => "NAME_ASC",
            2 => "NAME_DESC",
            _ => "NEWEST"
        };
        _vm.ApplyFilter();
        RenderAll();
    }

    private void OnResetFiltersClicked(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        PlatformFilterCombo.SelectedIndex = 0;
        SortCombo.SelectedIndex = 0;
        _vm.ResetFilters();
        RenderAll();
    }

    private async void OnProjectSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProjectSelection) return;
        if (ProjectsListView.SelectedItem is ListViewItem lvi && lvi.Tag is ProjectRecord proj)
        {
            if (_vm.SelectedProject?.Id != proj.Id)
            {
                await _vm.SelectProjectAsync(proj);
                RebuildSelectedProjectDetails();
            }
        }
    }

    private void OnOpenSelectedInStudioClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedProject is not null)
        {
            _vm.OpenInStudio(_vm.SelectedProject);
        }
    }

    private async void OnExportSelectedClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null || _vm.SelectedProject is null) return;
        var bundle = await _vm.CompileSelectedProjectForExportAsync();
        if (bundle is not null)
        {
            await _exportDialog.ShowAsync(XamlRoot, bundle, _vm.SelectedProject.LocalRepoPath);
        }
    }
}
