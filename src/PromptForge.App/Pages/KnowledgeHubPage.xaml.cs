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
using PromptForge.Domain.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Pages;

public sealed partial class KnowledgeHubPage : Page
{
    private readonly KnowledgeHubViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly WebView2HostService _webViewHost;
    private readonly ThreeWayMergeDialog _mergeDialog;

    private int _activeTab;
    private bool _webViewAttached;

    public KnowledgeHubViewModel ViewModel => _vm;

    public KnowledgeHubPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<KnowledgeHubViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();
        _mergeDialog = sp.GetRequiredService<ThreeWayMergeDialog>();

        AiProviderCombo.Items.Add("ollama-compatible");
        AiProviderCombo.Items.Add("openai");
        AiProviderCombo.Items.Add("gemini");
        AiProviderCombo.SelectedIndex = 0;

        StagingStatusCombo.Items.Add("PENDING");
        StagingStatusCombo.Items.Add("MERGED");
        StagingStatusCombo.Items.Add("REJECTED");
        StagingStatusCombo.Items.Add("ALL");
        StagingStatusCombo.SelectedIndex = 0;

        HubProgressBanner.CancelRequested += (_, _) => _vm.CancelActiveTask();
        HubErrorPanel.RetryRequested += async (_, _) => await _vm.RefreshAsync();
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

        StagingDiffWebViewHost.Detach();
        _webViewAttached = false;
        PackHistoryEmptyText.Visibility = _vm.IsPackHistoryEmpty ? Visibility.Visible : Visibility.Collapsed;
        PackHistoryListView.Visibility = _vm.IsPackHistoryEmpty ? Visibility.Collapsed : Visibility.Visible;
        PackHistoryListView.Items.Clear();
        RadarListView.Items.Clear();
        StagingListView.Items.Clear();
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
        HubTitleText.Text = _loc.GetString("Hub_Title");
        TabSyncButton.Content = _loc.GetString("Hub_TabSync");
        TabRadarButton.Content = _loc.GetString("Hub_TabRadar");
        TabStagingButton.Content = _loc.GetString("Hub_TabStaging");
        CheckUpdatesButton.Label = _loc.GetString("Hub_CheckUpdates");
        SyncSourceBox.PlaceholderText = _loc.GetString("Hub_SyncSourcePlaceholder");
        ImportZipButton.Content = _loc.GetString("Hub_ImportLocalZip");
        PackHistoryHeaderText.Text = _loc.GetString("Hub_RollbackBtn");
        PackHistoryEmptyText.Text = _loc.GetString("Hub_EmptyHistory");
        RadarRefreshButton.Label = _loc.GetString("Hub_RadarForceRefresh");
        RadarTtlBadge.Text = "TTL 24h";
        RadarEmptyText.Text = _loc.GetString("Hub_EmptyRadar");
        RadarResetFilterBtn.Content = _loc.GetString("Action_ResetFilters");
        RadarFilteredEmptyText.Text = _loc.GetString("Projects_FilteredEmptyTitle");
        AiDropHintText.Text = _loc.GetString("Hub_AiDropHint");
        AiPickFileButton.Content = _loc.GetString("Hub_AiPickFile");
        ApproveMergeButton.Content = _loc.GetString("Hub_ApproveMerge");
        OpenThreeWayButton.Content = _loc.GetString("Hub_OpenThreeWay");
        RejectButton.Content = _loc.GetString("Hub_Reject");
        StagingEmptyTitleText.Text = _loc.GetString("Hub_EmptyStagingTitle");
        StagingEmptyDescText.Text = _loc.GetString("Hub_EmptyStagingDesc");
        OfflineModeBadge.Text = _loc.GetString("Hub_OfflineModeBadge");

        var prevRadarIdx = RadarFilterCombo.SelectedIndex;
        RadarFilterCombo.Items.Clear();
        RadarFilterCombo.Items.Add(_loc.GetString("Hub_RadarFilterAll"));
        RadarFilterCombo.Items.Add(_loc.GetString("Hub_RadarFilterSafe"));
        RadarFilterCombo.Items.Add(_loc.GetString("Hub_RadarFilterEol"));
        RadarFilterCombo.Items.Add(_loc.GetString("Hub_RadarFilterCve"));
        RadarFilterCombo.SelectedIndex = prevRadarIdx >= 0 && prevRadarIdx < RadarFilterCombo.Items.Count ? prevRadarIdx : 0;
    }

    private void RenderAll()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        TabSyncPanel.Visibility = !_vm.IsLoading && _activeTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        TabRadarPanel.Visibility = !_vm.IsLoading && _activeTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        TabStagingPanel.Visibility = !_vm.IsLoading && _activeTab == 2 ? Visibility.Visible : Visibility.Collapsed;
        OfflineModeBadge.Visibility = _vm.IsOfflineMode ? Visibility.Visible : Visibility.Collapsed;
        if (_vm.IsLoading)
        {
            return;
        }

        var accent = (Style)Microsoft.UI.Xaml.Application.Current.Resources["AccentButtonStyle"];
        TabSyncButton.Style = _activeTab == 0 ? accent : null;
        TabRadarButton.Style = _activeTab == 1 ? accent : null;
        TabStagingButton.Style = _activeTab == 2 ? accent : null;

        CheckUpdatesButton.IsLoading = _vm.IsBusy && _activeTab == 0;
        RadarRefreshButton.IsLoading = _vm.IsBusy && _activeTab == 1;

        if (_vm.IsBusy)
        {
            HubProgressBanner.Show(_vm.BusyStatusText, _vm.BusyPercent, _loc.GetString("Action_Cancel"));
        }
        else
        {
            HubProgressBanner.Hide();
        }

        if (_vm.FatalError is not null)
        {
            HubErrorPanel.ShowError(_vm.FatalError, _loc);
        }
        else
        {
            HubErrorPanel.Clear();
        }

        // Tab 1: Pack Sync
        if (_vm.ActivePack is not null)
        {
            ActivePackTitleText.Text = $"{_vm.ActivePack.Name} (v{_vm.ActivePack.PackVersion})";
            ActivePackMetaText.Text = $"Manifest v{_vm.ActivePack.ManifestVersion} | MinApp v{_vm.ActivePack.MinAppVersion}\nSynced: {_vm.ActivePack.SyncedAt}";
        }

        if (string.IsNullOrEmpty(SyncSourceBox.Text))
        {
            SyncSourceBox.Text = _vm.SyncSourceUrl;
        }

        LastSyncSummaryLabel.Text = _vm.LastSyncSummaryText;

        PackHistoryEmptyText.Visibility = _vm.IsPackHistoryEmpty ? Visibility.Visible : Visibility.Collapsed;
        PackHistoryListView.Visibility = _vm.IsPackHistoryEmpty ? Visibility.Collapsed : Visibility.Visible;
        PackHistoryListView.Items.Clear();
        foreach (var h in _vm.PackHistory)
        {
            var captured = h;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"v{captured.PackVersion} • {captured.Id}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            info.Children.Add(new TextBlock { Text = captured.ArchivedAt, FontSize = 11, Opacity = 0.72 });
            Grid.SetColumn(info, 0);

            var rbBtn = new Button { Content = _loc.GetString("Hub_RollbackBtn") };
            rbBtn.Click += async (_, _) => await _vm.RollbackPackAsync(captured);
            Grid.SetColumn(rbBtn, 1);

            row.Children.Add(info);
            row.Children.Add(rbBtn);
            PackHistoryListView.Items.Add(row);
        }

        // Tab 2: Tech Radar
        RadarEmptyPanel.Visibility = _vm.IsRadarEmpty ? Visibility.Visible : Visibility.Collapsed;
        RadarFilteredEmptyPanel.Visibility = !_vm.IsRadarEmpty && _vm.IsRadarFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        RadarListView.Visibility = _vm.IsRadarEmpty || _vm.IsRadarFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;
        RadarListView.Items.Clear();
        foreach (var item in _vm.FilteredRadarItems)
        {
            var captured = item;
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(6, 4, 6, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{captured.StackKey} — LTS {captured.CurrentLts} (Rec: {captured.RecommendedVersion})", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            info.Children.Add(new TextBlock { Text = $"EOL: {captured.EolDate ?? "-"} | Checked: {captured.CheckedAt}", FontSize = 11, Opacity = 0.72 });
            Grid.SetColumn(info, 0);

            var badge = new StatusBadge
            {
                Text = captured.CveSeverity != "NONE" ? $"CVE {captured.CveSeverity}" : "SAFE",
                Tone = captured.CveSeverity != "NONE" ? BadgeTone.Danger : BadgeTone.Success
            };
            Grid.SetColumn(badge, 1);

            var stageBtn = new Button { Content = _loc.GetString("Hub_RadarCreateProposal") };
            stageBtn.Click += async (_, _) => await _vm.StageRadarProposalAsync(captured);
            Grid.SetColumn(stageBtn, 2);

            row.Children.Add(info);
            row.Children.Add(badge);
            row.Children.Add(stageBtn);

            var radarFlyout = new MenuFlyout();
            var stageMenuItem = new MenuFlyoutItem { Text = _loc.GetString("Hub_RadarCreateProposal") };
            stageMenuItem.Click += async (_, _) => await _vm.StageRadarProposalAsync(captured);
            radarFlyout.Items.Add(stageMenuItem);

            RadarListView.Items.Add(new ListViewItem { Content = row, Tag = captured, ContextFlyout = radarFlyout });
        }

        // Tab 3: Staging Queue
        StagingEmptyPanel.Visibility = _vm.IsStagingEmpty || _vm.IsStagingFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        StagingListView.Visibility = StagingEmptyPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        StagingListView.Items.Clear();
        foreach (var stg in _vm.FilteredStagingItems)
        {
            var capturedStg = stg;
            var panel = new StackPanel { Spacing = 2, Padding = new Thickness(4) };
            panel.Children.Add(new TextBlock { Text = $"[{capturedStg.SourceType}] {capturedStg.TargetId ?? capturedStg.Id}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = $"{capturedStg.Status} • {capturedStg.CreatedAt}", FontSize = 11, Opacity = 0.72 });

            var stgFlyout = new MenuFlyout();
            if (capturedStg.Status.Equals("PENDING", StringComparison.OrdinalIgnoreCase))
            {
                var appItem = new MenuFlyoutItem { Text = _loc.GetString("Hub_ApproveMerge") };
                appItem.Click += async (_, _) => await _vm.ApproveStagingAsync(capturedStg);
                var rejItem = new MenuFlyoutItem { Text = _loc.GetString("Hub_Reject") };
                rejItem.Click += async (_, _) => await _vm.RejectStagingAsync(capturedStg);
                stgFlyout.Items.Add(appItem);
                stgFlyout.Items.Add(rejItem);
            }

            StagingListView.Items.Add(new ListViewItem { Content = panel, Tag = capturedStg, ContextFlyout = stgFlyout });
        }

        var canResolve = _vm.SelectedStagingItem is not null &&
                         _vm.SelectedStagingItem.Status.Equals("PENDING", StringComparison.OrdinalIgnoreCase);
        ApproveMergeButton.IsEnabled = canResolve;
        OpenThreeWayButton.IsEnabled = canResolve;
        RejectButton.IsEnabled = canResolve;
    }

    private async Task SwitchTabAsync(int tab)
    {
        _activeTab = tab;
        if (_activeTab == 2 && !_webViewAttached)
        {
            _webViewAttached = await StagingDiffWebViewHost.AttachAsync(_webViewHost);
            await RenderSelectedStagingDiffAsync();
        }
        else if (_activeTab != 2 && _webViewAttached)
        {
            StagingDiffWebViewHost.Detach();
            _webViewAttached = false;
        }

        RenderAll();
    }

    private async Task RenderSelectedStagingDiffAsync()
    {
        if (!_webViewAttached || _vm.SelectedStagingItem is null) return;
        var (baseOld, incoming, userOvr) = _vm.ExtractThreeWayTexts(_vm.SelectedStagingItem);
        await _webViewHost.RenderThreeWayAsync(
            _loc.GetString("Diff_BaseOld"),
            baseOld,
            _loc.GetString("Diff_IncomingNew"),
            incoming,
            _loc.GetString("Diff_UserOverride"),
            userOvr);
    }

    private async void OnSelectTabSync(object sender, RoutedEventArgs e) => await SwitchTabAsync(0);
    private async void OnSelectTabRadar(object sender, RoutedEventArgs e) => await SwitchTabAsync(1);
    private async void OnSelectTabStaging(object sender, RoutedEventArgs e) => await SwitchTabAsync(2);

    private async void OnCheckUpdatesClicked(object sender, RoutedEventArgs e)
    {
        _vm.SyncSourceUrl = SyncSourceBox.Text;
        await _vm.CheckPackUpdatesAsync();
    }

    private async void OnImportLocalZipClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, Process.GetCurrentProcess().MainWindowHandle);
        picker.FileTypeFilter.Add(".zip");
        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            await _vm.CheckPackUpdatesAsync(file.Path);
        }
    }

    private void OnRadarFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        _vm.RadarFilter = RadarFilterCombo.SelectedIndex switch
        {
            1 => "SAFE",
            2 => "EOL",
            3 => "CVE",
            _ => "ALL"
        };
        _vm.ApplyRadarFilter();
        RenderAll();
    }

    private void OnRadarResetFilterClicked(object sender, RoutedEventArgs e)
    {
        RadarFilterCombo.SelectedIndex = 0;
    }

    private async void OnForceRefreshRadarClicked(object sender, RoutedEventArgs e)
    {
        await _vm.ForceRefreshRadarAsync();
    }

    private void OnAiProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AiProviderCombo.SelectedItem is string p)
        {
            _vm.SelectedAiProvider = p;
        }
    }

    private void OnAiDropDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
    }

    private async void OnAiDropFile(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.FirstOrDefault() is StorageFile file)
            {
                await _vm.IngestFileAsync(file.Path);
            }
        }
    }

    private async void OnPickAiFileClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, Process.GetCurrentProcess().MainWindowHandle);
        picker.FileTypeFilter.Add(".md");
        picker.FileTypeFilter.Add(".txt");
        picker.FileTypeFilter.Add(".json");
        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            await _vm.IngestFileAsync(file.Path);
        }
    }

    private void OnStagingFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StagingStatusCombo.SelectedItem is string s)
        {
            _vm.StagingStatusFilter = s;
            _vm.ApplyStagingFilter();
            RenderAll();
        }
    }

    private async void OnStagingSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StagingListView.SelectedItem is ListViewItem lvi && lvi.Tag is KnowledgeStagingItem stg)
        {
            _vm.SelectedStagingItem = stg;
            await RenderSelectedStagingDiffAsync();
            RenderAll();
        }
    }

    private async void OnApproveMergeClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedStagingItem is not null)
        {
            await _vm.ApproveStagingAsync(_vm.SelectedStagingItem);
        }
    }

    private async void OnOpenThreeWayClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null || _vm.SelectedStagingItem is null) return;
        var (baseOld, incoming, userOvr) = _vm.ExtractThreeWayTexts(_vm.SelectedStagingItem);
        var merged = await _mergeDialog.ShowAsync(XamlRoot, _vm.SelectedStagingItem.TargetId ?? _vm.SelectedStagingItem.Id, baseOld, incoming, userOvr);
        // Re-attach PooledWebViewHost back to Tab 3 after modal closes
        if (_activeTab == 2)
        {
            _webViewAttached = await StagingDiffWebViewHost.AttachAsync(_webViewHost);
            await RenderSelectedStagingDiffAsync();
        }

        if (merged is not null)
        {
            await _vm.ApproveStagingAsync(_vm.SelectedStagingItem, merged);
        }
    }

    private async void OnRejectClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedStagingItem is not null)
        {
            await _vm.RejectStagingAsync(_vm.SelectedStagingItem);
        }
    }
}
