using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Dialogs;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Domain.Entities;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Pages;

public sealed partial class WorkspacesPage : Page, IShortcutCapablePage
{
    private readonly WorkspacesViewModel _vm;
    private readonly WorkspaceSyncDiffDialog _syncDiffDialog;
    private readonly ILocalizationService _loc;
    private readonly ToastService _toast;
    private readonly AppStateService _appState;
    private bool _suppressUiEvents;

    public WorkspacesPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<WorkspacesViewModel>();
        _syncDiffDialog = sp.GetRequiredService<WorkspaceSyncDiffDialog>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _toast = sp.GetRequiredService<ToastService>();
        _appState = sp.GetRequiredService<AppStateService>();

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.WorkspacesChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncAllUi);
        _vm.AssignmentsChanged += (_, _) => DispatcherQueue.TryEnqueue(RebuildToggleLists);
        _loc.LanguageChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyLocalization);
        WorkspaceErrorPanel.RetryRequested += (_, _) => _ = _vm.RefreshAsync();

        ApplyLocalization();
    }

    public INavigationGuard? NavigationGuard => null;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await _vm.ActivateAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _vm.Deactivate();
    }

    public Task HandleSaveShortcutAsync() => Task.CompletedTask;
    public Task HandleCopyPrimaryShortcutAsync() => Task.CompletedTask;
    public Task HandleExportShortcutAsync() => RunSyncWithDiffAsync();
    public Task HandleRefreshShortcutAsync() => _vm.RefreshAsync();
    public Task HandleDeleteShortcutAsync() => _vm.DeleteSelectedWorkspaceAsync();

    private void ApplyLocalization()
    {
        PageTitleText.Text = _loc.GetString("Workspaces_Title");
        AddWorkspaceButton.Content = _loc.GetString("Workspaces_AddProjectBtn");
        ScanImportButton.Content = _loc.GetString("Workspaces_ScanImportBtn");
        SyncDiskButton.Content = _loc.GetString("Workspaces_SyncDiskBtn");
        DeleteWorkspaceButton.Content = _loc.GetString("Action_Delete");
        TabRulesItem.Text = _loc.GetString("Nav_Rules");
        TabSkillsItem.Text = _loc.GetString("Nav_Skills");
        UpdateSelectedHeader();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName is nameof(WorkspacesViewModel.IsLoading) or nameof(WorkspacesViewModel.Error))
            {
                UpdateVisualState();
            }
            else if (e.PropertyName is nameof(WorkspacesViewModel.IsBusy) or nameof(WorkspacesViewModel.BusyMessage))
            {
                if (_vm.IsBusy)
                {
                    WorkspaceProgressBanner.Show(_vm.BusyMessage, null, _loc.GetString("Action_Cancel"));
                }
                else
                {
                    WorkspaceProgressBanner.Hide();
                }
            }
            else if (e.PropertyName is nameof(WorkspacesViewModel.EnabledRulesCount) or nameof(WorkspacesViewModel.EnabledSkillsCount) or nameof(WorkspacesViewModel.SelectedWorkspace))
            {
                UpdateSelectedHeader();
            }
        });
    }

    private void SyncAllUi()
    {
        UpdateVisualState();
        RebuildWorkspacesList();
        UpdateSelectedHeader();
        RebuildToggleLists();
    }

    private void UpdateVisualState()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        PopulatedGrid.Visibility = _vm.IsLoading ? Visibility.Collapsed : Visibility.Visible;

        if (_vm.Error is not null) WorkspaceErrorPanel.ShowError(_vm.Error, _loc);
        else WorkspaceErrorPanel.Clear();
    }

    private void RebuildWorkspacesList()
    {
        _suppressUiEvents = true;
        try
        {
            WorkspacesListView.Items.Clear();
            var selectedIdx = -1;
            for (var i = 0; i < _vm.Workspaces.Count; i++)
            {
                var ws = _vm.Workspaces[i];
                if (_vm.SelectedWorkspace?.Id == ws.Id) selectedIdx = i;

                var stack = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
                stack.Children.Add(new TextBlock
                {
                    Text = ws.IsGlobal ? $"[GLOBAL] {ws.Name}" : ws.Name,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                stack.Children.Add(new TextBlock
                {
                    Text = ws.RootPath,
                    FontSize = 11.5,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AppTextMutedBrush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                MenuFlyout? wsFlyout = null;
                if (!ws.IsGlobal)
                {
                    wsFlyout = new MenuFlyout();
                    var delWsItem = new MenuFlyoutItem { Text = _loc.GetString("Action_Delete"), Icon = new FontIcon { Glyph = "\uE74D" } };
                    delWsItem.Click += async (_, _) => { await _vm.SelectWorkspaceAsync(ws); await _vm.DeleteSelectedWorkspaceAsync(); };
                    wsFlyout.Items.Add(delWsItem);
                }

                WorkspacesListView.Items.Add(new ListViewItem { Tag = ws, Content = stack, ContextFlyout = wsFlyout });
            }

            WorkspacesListView.SelectedIndex = selectedIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void UpdateSelectedHeader()
    {
        var ws = _vm.SelectedWorkspace;
        var hasWs = ws is not null;
        ScanImportButton.IsEnabled = hasWs;
        SyncDiskButton.IsEnabled = hasWs;
        DeleteWorkspaceButton.IsEnabled = hasWs && !ws!.IsGlobal;

        if (ws is null)
        {
            SelectedWorkspaceNameText.Text = string.Empty;
            SelectedWorkspacePathText.Text = string.Empty;
            SelectedWorkspaceStatsText.Text = string.Empty;
            return;
        }

        SelectedWorkspaceNameText.Text = ws.IsGlobal ? $"[GLOBAL] {ws.Name}" : ws.Name;
        SelectedWorkspacePathText.Text = ws.RootPath;
        var syncedStr = string.IsNullOrWhiteSpace(ws.LastSyncedAt)
            ? _loc.GetString("Workspaces_NeverSynced")
            : ws.LastSyncedAt;
        SelectedWorkspaceStatsText.Text = string.Format(
            _loc.GetString("Workspaces_StatsFormat"),
            _vm.EnabledRulesCount,
            _vm.RuleToggles.Count,
            _vm.EnabledSkillsCount,
            _vm.SkillToggles.Count,
            syncedStr);
    }

    private void RebuildToggleLists()
    {
        RuleTogglesListView.Items.Clear();
        foreach (var item in _vm.RuleToggles)
        {
            var rule = item.Rule;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(6, 4, 6, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var meta = new StackPanel { Spacing = 2 };
            meta.Children.Add(new TextBlock { Text = rule.Title, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            meta.Children.Add(new TextBlock
            {
                Text = $"{rule.FileName} | {rule.Scope} | P{rule.Priority}",
                FontSize = 11.5,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AppTextMutedBrush"]
            });
            Grid.SetColumn(meta, 0);

            var sw = new ToggleSwitch { IsOn = item.IsEnabled, OnContent = "ON", OffContent = "OFF" };
            sw.Toggled += async (_, _) => await _vm.ToggleRuleAsync(rule.Id, sw.IsOn);
            Grid.SetColumn(sw, 1);

            row.Children.Add(meta);
            row.Children.Add(sw);
            RuleTogglesListView.Items.Add(row);
        }

        SkillTogglesListView.Items.Clear();
        foreach (var item in _vm.SkillToggles)
        {
            var skill = item.Skill;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(6, 4, 6, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var meta = new StackPanel { Spacing = 2 };
            meta.Children.Add(new TextBlock { Text = skill.Name, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            meta.Children.Add(new TextBlock
            {
                Text = $"{skill.Slug} | {skill.Scope}",
                FontSize = 11.5,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AppTextMutedBrush"]
            });
            Grid.SetColumn(meta, 0);

            var sw = new ToggleSwitch { IsOn = item.IsEnabled, OnContent = "ON", OffContent = "OFF" };
            sw.Toggled += async (_, _) => await _vm.ToggleSkillAsync(skill.Id, sw.IsOn);
            Grid.SetColumn(sw, 1);

            row.Children.Add(meta);
            row.Children.Add(sw);
            SkillTogglesListView.Items.Add(row);
        }

        UpdateSelectedHeader();
    }

    private async void OnWorkspaceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (WorkspacesListView.SelectedItem is ListViewItem { Tag: WorkspaceItem ws })
        {
            await _vm.SelectWorkspaceAsync(ws);
        }
    }

    private void OnAssetTabChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var isRules = sender.SelectedItem == TabRulesItem;
        RuleTogglesListView.Visibility = isRules ? Visibility.Visible : Visibility.Collapsed;
        SkillTogglesListView.Visibility = isRules ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnAddWorkspaceClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;
        await _vm.AddProjectWorkspaceAsync(folder.Path);
    }

    private async void OnScanImportClicked(object sender, RoutedEventArgs e) =>
        await _vm.ScanAndImportSelectedWorkspaceAsync();

    private async void OnSyncDiskClicked(object sender, RoutedEventArgs e) =>
        await RunSyncWithDiffAsync();

    private async Task RunSyncWithDiffAsync()
    {
        var previewRes = await _vm.PreviewSyncSelectedWorkspaceAsync();
        if (previewRes.IsFailure || previewRes.Value is null)
        {
            if (previewRes.Error is not null) WorkspaceErrorPanel.ShowError(previewRes.Error, _loc);
            return;
        }

        if (!previewRes.Value.HasChanges)
        {
            _toast.Show(_loc.GetString("Nav_Workspaces"), _loc.GetString("Workspaces_AlreadySyncedToast"), ToastSeverity.Info);
            return;
        }

        var confirmed = await _syncDiffDialog.ShowAsync(XamlRoot, previewRes.Value);
        if (!confirmed)
        {
            return;
        }

        await _vm.ApplySyncSelectedWorkspaceAsync();
    }

    private async void OnDeleteWorkspaceClicked(object sender, RoutedEventArgs e) =>
        await _vm.DeleteSelectedWorkspaceAsync();
}
