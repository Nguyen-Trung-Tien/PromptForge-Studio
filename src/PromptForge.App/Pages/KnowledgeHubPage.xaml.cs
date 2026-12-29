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
    private readonly AppStateService _appState;

    private int _activeTab;
    private bool _webViewAttached;
    private bool _syncSourceInitialized;
    private bool _suppressStagingSelection;
    private bool _suppressAiModelSync;
    private string _lastPackHistorySignature = string.Empty;
    private string _lastRadarSignature = string.Empty;
    private string _lastStagingSignature = string.Empty;
    private string? _highlightRadarStackKey;

    public KnowledgeHubViewModel ViewModel => _vm;

    public KnowledgeHubPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<KnowledgeHubViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();
        _mergeDialog = sp.GetRequiredService<ThreeWayMergeDialog>();
        _appState = sp.GetRequiredService<AppStateService>();

        AiProviderCombo.Items.Add("ollama-compatible");
        AiProviderCombo.Items.Add("openai");
        AiProviderCombo.Items.Add("gemini");
        AiProviderCombo.Items.Add("claude");
        AiProviderCombo.SelectedIndex = 0;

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

        var (deepTab, deepStack) = _appState.ConsumePendingHubDeepLink();
        if (deepTab.HasValue)
        {
            _highlightRadarStackKey = deepStack;
            HubTabSelector.SelectedItem = deepTab.Value switch
            {
                1 => TabRadarItem,
                2 => TabStagingItem,
                _ => TabSyncItem
            };
            await SwitchTabAsync(deepTab.Value);
        }
        else
        {
            RenderAll();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _loc.LanguageChanged -= OnLanguageChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;

        StagingDiffWebViewHost.Detach();
        _webViewAttached = false;
        _syncSourceInitialized = false;
        _lastPackHistorySignature = string.Empty;
        _lastRadarSignature = string.Empty;
        _lastStagingSignature = string.Empty;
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
        TabSyncItem.Text = _loc.GetString("Hub_TabSync");
        TabRadarItem.Text = _loc.GetString("Hub_TabRadar");
        TabStagingItem.Text = _loc.GetString("Hub_TabStaging");
        CheckUpdatesButton.Label = _loc.GetString("Hub_CheckUpdates");
        SyncSourceBox.PlaceholderText = _loc.GetString("Hub_SyncSourcePlaceholder");
        ImportZipButton.Content = _loc.GetString("Hub_ImportLocalZip");
        PackHistoryHeaderText.Text = _loc.GetString("Hub_PackHistoryHeader");
        PackHistoryEmptyText.Text = _loc.GetString("Hub_EmptyHistory");
        RadarRefreshButton.Label = _loc.GetString("Hub_RadarForceRefresh");
        RadarTtlBadge.Text = "TTL 24h";
        RadarEmptyText.Text = _loc.GetString("Hub_EmptyRadar");
        RadarResetFilterBtn.Content = _loc.GetString("Action_ResetFilters");
        RadarFilteredEmptyText.Text = _loc.GetString("Hub_RadarFilteredEmpty");
        AiDropHintText.Text = _loc.GetString("Hub_AiDropHint");
        AiModelBox.Header = _loc.GetString("Hub_AiModelLabel");
        AiPickFileButton.Content = _loc.GetString("Hub_AiPickFile");
        ApproveMergeButton.Content = _loc.GetString("Hub_ApproveMerge");
        OpenThreeWayButton.Content = _loc.GetString("Hub_OpenThreeWay");
        RejectButton.Content = _loc.GetString("Hub_Reject");
        StagingEmptyTitleText.Text = _loc.GetString("Hub_EmptyStagingTitle");
        StagingEmptyDescText.Text = _loc.GetString("Hub_EmptyStagingDesc");
        StagingFilteredEmptyText.Text = _loc.GetString("Hub_StagingFilteredEmpty");
        StagingResetFilterBtn.Content = _loc.GetString("Action_ResetFilters");
        StagingSelectHintText.Text = _loc.GetString("Hub_StagingSelectHint");
        OfflineModeBadge.Text = _loc.GetString("Hub_OfflineModeBadge");

        var stgItems = new (string Tag, string Label)[]
        {
            ("PENDING", _loc.GetString("Staging_Pending")),
            ("MERGED", _loc.GetString("Staging_Merged")),
            ("REJECTED", _loc.GetString("Staging_Rejected")),
            ("ALL", _loc.GetString("Common_All"))
        };
        if (StagingStatusCombo.Items.Count == stgItems.Length && StagingStatusCombo.Items.All(x => x is ComboBoxItem))
        {
            for (var i = 0; i < stgItems.Length; i++)
            {
                var cbi = (ComboBoxItem)StagingStatusCombo.Items[i];
                cbi.Content = stgItems[i].Label;
                cbi.Tag = stgItems[i].Tag;
            }
        }
        else
        {
            StagingStatusCombo.Items.Clear();
            foreach (var it in stgItems) StagingStatusCombo.Items.Add(new ComboBoxItem { Content = it.Label, Tag = it.Tag });
            StagingStatusCombo.SelectedIndex = _vm.StagingStatusFilter switch { "MERGED" => 1, "REJECTED" => 2, "ALL" => 3, _ => 0 };
        }

        var radarLabels = new[]
        {
            _loc.GetString("Hub_RadarFilterAll"),
            _loc.GetString("Hub_RadarFilterSafe"),
            _loc.GetString("Hub_RadarFilterEol"),
            _loc.GetString("Hub_RadarFilterCve")
        };
        if (RadarFilterCombo.Items.Count == radarLabels.Length && RadarFilterCombo.Items.All(x => x is ComboBoxItem))
        {
            for (var i = 0; i < radarLabels.Length; i++) ((ComboBoxItem)RadarFilterCombo.Items[i]).Content = radarLabels[i];
        }
        else
        {
            RadarFilterCombo.Items.Clear();
            foreach (var lbl in radarLabels) RadarFilterCombo.Items.Add(new ComboBoxItem { Content = lbl });
            RadarFilterCombo.SelectedIndex = 0;
        }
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

        CheckUpdatesButton.IsLoading = _vm.IsBusy && _activeTab == 0;
        RadarRefreshButton.IsLoading = _vm.IsBusy && _activeTab == 1;

        if (!_suppressAiModelSync && !string.Equals(AiModelBox.Text, _vm.SelectedAiModel, StringComparison.Ordinal))
        {
            _suppressAiModelSync = true;
            AiModelBox.Text = _vm.SelectedAiModel;
            _suppressAiModelSync = false;
        }

        if (AiProviderCombo.SelectedItem as string != _vm.SelectedAiProvider)
        {
            AiProviderCombo.SelectedItem = _vm.SelectedAiProvider;
        }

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

        if (!_syncSourceInitialized)
        {
            SyncSourceBox.Text = _vm.SyncSourceUrl;
            _syncSourceInitialized = true;
        }

        LastSyncSummaryLabel.Text = _vm.LastSyncSummaryText;

        PackHistoryEmptyText.Visibility = _vm.IsPackHistoryEmpty ? Visibility.Visible : Visibility.Collapsed;
        PackHistoryListView.Visibility = _vm.IsPackHistoryEmpty ? Visibility.Collapsed : Visibility.Visible;
        var historySig = string.Join("|", _vm.PackHistory.Select(h => $"{h.Id}:{h.PackVersion}"));
        if (!string.Equals(historySig, _lastPackHistorySignature, StringComparison.Ordinal))
        {
            _lastPackHistorySignature = historySig;
            PackHistoryListView.Items.Clear();
            foreach (var h in _vm.PackHistory)
            {
                var captured = h;
                var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Spacing = 2 };
                info.Children.Add(new TextBlock { Text = $"v{captured.PackVersion} • {captured.Id}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                var sub = new TextBlock { Text = captured.ArchivedAt, FontSize = 11 };
                if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) sub.Foreground = mb;
                info.Children.Add(sub);
                Grid.SetColumn(info, 0);

                var rbBtn = new Button { Content = _loc.GetString("Hub_RollbackBtn") };
                rbBtn.Click += async (_, _) => await _vm.RollbackPackAsync(captured);
                Grid.SetColumn(rbBtn, 1);

                row.Children.Add(info);
                row.Children.Add(rbBtn);
                PackHistoryListView.Items.Add(row);
            }
        }

        // Tab 2: Tech Radar
        RadarEmptyPanel.Visibility = _vm.IsRadarEmpty ? Visibility.Visible : Visibility.Collapsed;
        RadarFilteredEmptyPanel.Visibility = !_vm.IsRadarEmpty && _vm.IsRadarFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        RadarListView.Visibility = _vm.IsRadarEmpty || _vm.IsRadarFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;
        var radarSig = string.Join("|", _vm.FilteredRadarItems.Select(r => $"{r.StackKey}:{r.RecommendedVersion}:{r.CveSeverity}:{r.CheckedAt}"));
        if (!string.Equals(radarSig, _lastRadarSignature, StringComparison.Ordinal))
        {
            _lastRadarSignature = radarSig;
            RadarListView.Items.Clear();
            var deepIdx = -1;
            for (var i = 0; i < _vm.FilteredRadarItems.Count; i++)
            {
                var captured = _vm.FilteredRadarItems[i];
                if (!string.IsNullOrWhiteSpace(_highlightRadarStackKey) &&
                    captured.StackKey.Equals(_highlightRadarStackKey, StringComparison.OrdinalIgnoreCase))
                {
                    deepIdx = i;
                }

                var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(6, 4, 6, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { Spacing = 2 };
                info.Children.Add(new TextBlock { Text = $"{captured.StackKey} — LTS {captured.CurrentLts} (Rec: {captured.RecommendedVersion})", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                var sub = new TextBlock { Text = $"EOL: {captured.EolDate ?? "-"} | Checked: {captured.CheckedAt}", FontSize = 11 };
                if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) sub.Foreground = mb;
                info.Children.Add(sub);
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

            if (deepIdx >= 0)
            {
                RadarListView.SelectedIndex = deepIdx;
                _highlightRadarStackKey = null;
            }
        }

        // Tab 3: Staging Queue (preserve selection highlight & scroll)
        StagingEmptyPanel.Visibility = _vm.IsStagingEmpty ? Visibility.Visible : Visibility.Collapsed;
        StagingFilteredEmptyPanel.Visibility = !_vm.IsStagingEmpty && _vm.IsStagingFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        StagingListView.Visibility = _vm.IsStagingEmpty || _vm.IsStagingFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;

        var stagingSig = string.Join("|", _vm.FilteredStagingItems.Select(s => $"{s.Id}:{s.Status}"));
        if (!string.Equals(stagingSig, _lastStagingSignature, StringComparison.Ordinal))
        {
            _lastStagingSignature = stagingSig;
            _suppressStagingSelection = true;
            try
            {
                StagingListView.Items.Clear();
                var selIdx = -1;
                for (var i = 0; i < _vm.FilteredStagingItems.Count; i++)
                {
                    var capturedStg = _vm.FilteredStagingItems[i];
                    if (_vm.SelectedStagingItem?.Id == capturedStg.Id)
                    {
                        selIdx = i;
                    }

                    var panel = new StackPanel { Spacing = 2, Padding = new Thickness(4) };
                    panel.Children.Add(new TextBlock { Text = $"[{capturedStg.SourceType}] {capturedStg.TargetId ?? capturedStg.Id}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    var sub = new TextBlock { Text = $"{capturedStg.Status} • {capturedStg.CreatedAt}", FontSize = 11 };
                    if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) sub.Foreground = mb;
                    panel.Children.Add(sub);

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

                if (selIdx >= 0)
                {
                    StagingListView.SelectedIndex = selIdx;
                }
            }
            finally
            {
                _suppressStagingSelection = false;
            }
        }

        var hasSelectedStaging = _vm.SelectedStagingItem is not null;
        StagingSelectHintPanel.Visibility = hasSelectedStaging ? Visibility.Collapsed : Visibility.Visible;
        StagingDiffWebViewHost.Visibility = hasSelectedStaging ? Visibility.Visible : Visibility.Collapsed;

        var canResolve = hasSelectedStaging &&
                         _vm.SelectedStagingItem!.Status.Equals("PENDING", StringComparison.OrdinalIgnoreCase);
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

    private async void OnHubTabSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var idx = sender.SelectedItem == TabRadarItem ? 1 : (sender.SelectedItem == TabStagingItem ? 2 : 0);
        if (idx == _activeTab && (idx != 2 || _webViewAttached)) return;
        await SwitchTabAsync(idx);
    }

    private async void OnCheckUpdatesClicked(object sender, RoutedEventArgs e)
    {
        _vm.SyncSourceUrl = SyncSourceBox.Text;
        await _vm.CheckPackUpdatesAsync();
    }

    private async void OnImportLocalZipClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        var hwnd = _appState.MainWindowHandle != 0 ? _appState.MainWindowHandle : Process.GetCurrentProcess().MainWindowHandle;
        InitializeWithWindow.Initialize(picker, hwnd);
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

    private void OnAiModelChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressAiModelSync) return;
        _vm.SelectedAiModel = AiModelBox.Text.Trim();
    }

    private void OnStagingResetFilterClicked(object sender, RoutedEventArgs e)
    {
        StagingStatusCombo.SelectedIndex = 3; // ALL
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
        var hwnd = _appState.MainWindowHandle != 0 ? _appState.MainWindowHandle : Process.GetCurrentProcess().MainWindowHandle;
        InitializeWithWindow.Initialize(picker, hwnd);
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
        var s = (StagingStatusCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        if (!string.IsNullOrEmpty(s) && _vm.StagingStatusFilter != s)
        {
            _vm.StagingStatusFilter = s;
            _vm.ApplyStagingFilter();
            RenderAll();
        }
    }

    private async void OnStagingSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressStagingSelection) return;
        if (StagingListView.SelectedItem is ListViewItem lvi && lvi.Tag is KnowledgeStagingItem stg)
        {
            if (_vm.SelectedStagingItem?.Id == stg.Id) return;
            _vm.SelectedStagingItem = stg;
            await RenderSelectedStagingDiffAsync();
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
