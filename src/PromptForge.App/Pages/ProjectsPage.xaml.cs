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

    public ProjectsViewModel ViewModel => _vm;

    public ProjectsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<ProjectsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _exportDialog = sp.GetRequiredService<ExportDiffConfirmDialog>();

        PlatformFilterCombo.Items.Add("ALL");
        PlatformFilterCombo.Items.Add("DESKTOP_NATIVE");
        PlatformFilterCombo.Items.Add("WEB_FULLSTACK");
        PlatformFilterCombo.SelectedIndex = 0;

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
        DodHeaderText.Text = _loc.GetString("Projects_DodHeader");
        LockNextPhaseCheck.Content = _loc.GetString("Projects_LockNextPhase");
        SnapshotsHeaderText.Text = _loc.GetString("Projects_SnapshotsHeader");
        SnapshotsPaginationBar.ApplyLocalizedLabels(_loc);
        ScanResultHeaderText.Text = _loc.GetString("Projects_ScanResultHeader");
        ApplyScanButton.Content = _loc.GetString("Projects_ApplyScanResult");

        var prevSortIdx = SortCombo.SelectedIndex;
        SortCombo.Items.Clear();
        SortCombo.Items.Add(_loc.GetString("Projects_SortNewest"));
        SortCombo.Items.Add(_loc.GetString("Projects_SortNameAsc"));
        SortCombo.Items.Add(_loc.GetString("Projects_SortNameDesc"));
        SortCombo.SelectedIndex = prevSortIdx >= 0 && prevSortIdx < SortCombo.Items.Count ? prevSortIdx : 0;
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
            itemPanel.Children.Add(new TextBlock
            {
                Text = $"{proj.LocalRepoPath ?? "No local repo"} • v{proj.Version} • schema v{proj.ConfigSchemaVersion}",
                FontSize = 11,
                Opacity = 0.72,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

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

    private void RebuildSelectedProjectDetails()
    {
        if (_vm.SelectedProject is not null)
        {
            SelectedProjectNameText.Text = _vm.SelectedProject.Name;
            SelectedProjectMetaText.Text = $"ID: {_vm.SelectedProject.Id} | Repo: {_vm.SelectedProject.LocalRepoPath ?? "-"} | Updated: {_vm.SelectedProject.UpdatedAt}";
            OpenStudioButton.IsEnabled = true;
            ExportProjectButton.IsEnabled = true;
        }
        else
        {
            SelectedProjectNameText.Text = _loc.GetString("TitleBar_NoActiveProject");
            SelectedProjectMetaText.Text = string.Empty;
            OpenStudioButton.IsEnabled = false;
            ExportProjectButton.IsEnabled = false;
        }

        // Scan review panel
        if (_vm.LatestScanSummary is not null)
        {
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
            ScanReviewCard.Visibility = Visibility.Collapsed;
        }

        // DoD Checklist
        DodProgressBar.Value = _vm.PhaseCompletionPercent;
        DodPercentText.Text = $"{_vm.PhaseCompletionPercent:F0}%";
        LockNextPhaseCheck.IsChecked = _vm.LockNextPhaseReminder;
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
        SnapshotsListHost.Children.Clear();
        foreach (var run in SnapshotsPaginationBar.Slice(_vm.CompiledRuns))
        {
            var capturedRun = run;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var btn = new Button
            {
                Content = $"{capturedRun.Id} • Pack {capturedRun.PackVersion} • {capturedRun.CreatedAt}",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left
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
        await _vm.CreateProjectAsync();
    }

    private async void OnScanRepoClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, Process.GetCurrentProcess().MainWindowHandle);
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
        if (PlatformFilterCombo.SelectedItem is string pf)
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
