using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Controls;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.App.Pages;

public sealed partial class CmsPage : Page
{
    private readonly CmsViewModel _vm;
    private readonly ILocalizationService _loc;

    private int _activeTab;
    private bool _suppressEditorChanged;
    private bool _suppressBlockSelection;

    public CmsViewModel ViewModel => _vm;

    public CmsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<CmsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _vm.SetUiDispatcher(a => DispatcherQueue.TryEnqueue(() => a()));

        foreach (var p in new[] { "ALL", "DESKTOP_NATIVE", "WEB_FULLSTACK" }) BlockPlatformCombo.Items.Add(p);
        foreach (var ph in new[] { "ALL", "phase_0", "phase_1", "phase_2", "phase_3", "phase_4" }) BlockPhaseCombo.Items.Add(ph);
        BlockPlatformCombo.SelectedIndex = 0;
        BlockPhaseCombo.SelectedIndex = 0;

        foreach (var act in new[] { "REQUIRE", "EXCLUDE", "WARN" }) RuleActionCombo.Items.Add(act);
        RuleActionCombo.SelectedIndex = 0;

        SimPlatformCombo.Items.Add("DESKTOP_NATIVE");
        SimPlatformCombo.Items.Add("WEB_FULLSTACK");
        SimPlatformCombo.SelectedIndex = 0;

        SimInfraCombo.Items.Add("LOCAL_EMBEDDED");
        SimInfraCombo.Items.Add("DOCKER_COMPOSE");
        SimInfraCombo.SelectedIndex = 0;

        CmsErrorPanel.RetryRequested += async (_, _) => await _vm.RefreshAsync();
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
        BlocksListView.Items.Clear();
        RulesListView.Items.Clear();
        SimTraceHost.Children.Clear();
        _vm.Deactivate();
    }

    public Task SaveCurrentOverrideAsync() => _vm.SaveSelectedBlockOverrideAsync();

    private void OnLanguageChanged(object? sender, string lang) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalizedLabels();
            RenderAll();
        });

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName is nameof(CmsViewModel.EditorMarkdown)
                or nameof(CmsViewModel.DetectedVariablesText)
                or nameof(CmsViewModel.TemplateValidationError)
                or nameof(CmsViewModel.HasUnsavedChanges))
            {
                RenderEditorStatusOnly();
                return;
            }

            RenderAll();
        });

    private void RenderEditorStatusOnly()
    {
        DetectedVarsValue.Text = _vm.DetectedVariablesText;
        SaveOverrideButton.IsEnabled = _vm.TemplateValidationError is null;
        TemplateValidationBar.IsOpen = _vm.TemplateValidationError is not null;
        if (_vm.TemplateValidationError is not null)
        {
            TemplateValidationBar.Title = _vm.TemplateValidationError.Code;
            TemplateValidationBar.Message = _loc.GetErrorMessage(_vm.TemplateValidationError);
        }
    }

    private void ApplyLocalizedLabels()
    {
        CmsTitleText.Text = _loc.GetString("Cms_Title");
        TabBlocksButton.Content = _loc.GetString("Cms_TabBlocks");
        TabRulesButton.Content = _loc.GetString("Cms_TabRules");
        FtsSearchBox.PlaceholderText = _loc.GetString("Cms_SearchPlaceholder");
        SaveOverrideButton.Content = _loc.GetString("Cms_SaveOverride");
        ResetBaseButton.Content = _loc.GetString("Cms_ResetToBase");
        DetectedVarsLabel.Text = _loc.GetString("Cms_VariablesDetected");
        SaveRuleButton.Content = _loc.GetString("Cms_SaveRule");
        DeleteRuleButton.Content = _loc.GetString("Cms_DeleteRule");
        RuleIdBox.PlaceholderText = _loc.GetString("Cms_RuleIdPlaceholder");
        RulePriorityBox.PlaceholderText = _loc.GetString("Cms_RulePriorityPlaceholder");
        RuleTargetBlockBox.PlaceholderText = _loc.GetString("Cms_RuleTargetPlaceholder");
        RuleDependsOnBox.PlaceholderText = _loc.GetString("Cms_RuleDependsPlaceholder");
        RuleExprBox.PlaceholderText = _loc.GetString("Cms_RuleExprPlaceholder");
        RunSimButton.Content = _loc.GetString("Cms_RunSimulation");
        BlocksFilteredEmptyText.Text = _loc.GetString("Cms_EmptyFilteredTitle");
        BlocksResetFilterBtn.Content = _loc.GetString("Action_ResetFilters");
        RulesEmptyText.Text = _loc.GetString("Cms_EmptyRules");
    }

    private void RenderAll()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        TabBlocksPanel.Visibility = !_vm.IsLoading && _activeTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        TabRulesPanel.Visibility = !_vm.IsLoading && _activeTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_vm.IsLoading)
        {
            return;
        }

        var accent = (Style)Microsoft.UI.Xaml.Application.Current.Resources["AccentButtonStyle"];
        TabBlocksButton.Style = _activeTab == 0 ? accent : null;
        TabRulesButton.Style = _activeTab == 1 ? accent : null;

        if (_vm.FatalError is not null) CmsErrorPanel.ShowError(_vm.FatalError, _loc);
        else CmsErrorPanel.Clear();

        // Blocks list
        BlocksFilteredEmptyPanel.Visibility = _vm.IsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        BlocksListView.Visibility = _vm.IsFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;
        BlocksListView.Items.Clear();
        foreach (var hit in _vm.BlockHits)
        {
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = hit.Block.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = $"{hit.Block.Slug} • {hit.Block.PhaseKey} • {hit.Block.PlatformKey}", FontSize = 11, Opacity = 0.72 });
            Grid.SetColumn(info, 0);

            var badge = new StatusBadge
            {
                Text = hit.IsOverridden ? _loc.GetString("Cms_BadgeOverride") : _loc.GetString("Cms_BadgeBase"),
                Tone = hit.IsOverridden ? BadgeTone.Warning : BadgeTone.Neutral
            };
            Grid.SetColumn(badge, 1);

            row.Children.Add(info);
            row.Children.Add(badge);

            var capturedHit = hit;
            var blockFlyout = new MenuFlyout();
            var copySlugItem = new MenuFlyoutItem { Text = _loc.GetString("Cms_CopySlug") };
            copySlugItem.Click += (_, _) =>
            {
                var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
                pkg.SetText(capturedHit.Block.Slug);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
            };
            blockFlyout.Items.Add(copySlugItem);
            if (capturedHit.IsOverridden)
            {
                var resetItem = new MenuFlyoutItem { Text = _loc.GetString("Cms_ResetToBase") };
                resetItem.Click += async (_, _) =>
                {
                    _vm.SelectBlock(capturedHit);
                    await _vm.ResetSelectedBlockToBaseAsync();
                };
                blockFlyout.Items.Add(resetItem);
            }

            BlocksListView.Items.Add(new ListViewItem { Content = row, Tag = hit, ContextFlyout = blockFlyout });
        }

        if (_vm.SelectedHit is not null)
        {
            var b = _vm.SelectedHit.Block;
            BlockMetaTitleText.Text = $"{b.Title} ({b.Slug})";
            BlockMetaHashText.Text = $"v{b.Version} | SHA-256: {b.ContentHash[..Math.Min(16, b.ContentHash.Length)]}...";
            if (!string.Equals(NormalizeLineEndings(BlockEditorBox.Text), NormalizeLineEndings(_vm.EditorMarkdown), StringComparison.Ordinal))
            {
                _suppressEditorChanged = true;
                BlockEditorBox.Text = _vm.EditorMarkdown;
                _suppressEditorChanged = false;
            }

            DetectedVarsValue.Text = _vm.DetectedVariablesText;
            SaveOverrideButton.IsEnabled = _vm.TemplateValidationError is null;
            ResetBaseButton.IsEnabled = _vm.SelectedHit.IsOverridden;
        }

        TemplateValidationBar.IsOpen = _vm.TemplateValidationError is not null;
        if (_vm.TemplateValidationError is not null)
        {
            TemplateValidationBar.Title = _vm.TemplateValidationError.Code;
            TemplateValidationBar.Message = _loc.GetErrorMessage(_vm.TemplateValidationError);
        }

        // Rules list
        RulesEmptyText.Visibility = _vm.IsRulesEmpty ? Visibility.Visible : Visibility.Collapsed;
        RulesListView.Visibility = _vm.IsRulesEmpty ? Visibility.Collapsed : Visibility.Visible;
        RulesListView.Items.Clear();
        foreach (var r in _vm.Rules)
        {
            var panel = new StackPanel { Spacing = 2, Padding = new Thickness(4) };
            panel.Children.Add(new TextBlock { Text = $"{r.Id} [P{r.Priority} • {r.ActionType}]", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            panel.Children.Add(new TextBlock { Text = $"Target: {r.TargetBlockId} | Dep: {r.DependsOnBlockId ?? "-"}", FontSize = 11, Opacity = 0.72 });
            RulesListView.Items.Add(new ListViewItem { Content = panel, Tag = r });
        }

        // Dry-Run Trace
        SimTraceHost.Children.Clear();
        if (_vm.LatestDryRunTrace is not null)
        {
            var t = _vm.LatestDryRunTrace;
            SimSummaryText.Text = $"Matched: {t.MatchedRules.Count} | Skipped: {t.SkippedRules.Count} | Selected Blocks: {t.SelectedBlocks.Count} | Excluded: {t.ExcludedBlocks.Count} | {_vm.LastSimulationMs:F2} ms";
            foreach (var b in t.SelectedBlocks)
            {
                SimTraceHost.Children.Add(new StatusBadge
                {
                    Text = $"[#{b.TopologicalIndex}] INCLUDE {b.Slug} ({b.Reason})",
                    Tone = BadgeTone.Success,
                    HorizontalAlignment = HorizontalAlignment.Left
                });
            }

            foreach (var b in t.ExcludedBlocks)
            {
                SimTraceHost.Children.Add(new StatusBadge
                {
                    Text = $"EXCLUDE {b.Slug} ({b.Reason})",
                    Tone = BadgeTone.Danger,
                    HorizontalAlignment = HorizontalAlignment.Left
                });
            }
        }
    }

    private async void OnSelectTabBlocks(object sender, RoutedEventArgs e)
    {
        if (_activeTab == 0) return;
        _activeTab = 0;
        RenderAll();
    }

    private async void OnSelectTabRules(object sender, RoutedEventArgs e)
    {
        if (_activeTab == 1) return;
        if (!await _vm.CanLeaveAsync()) return;
        _activeTab = 1;
        RenderAll();
    }
    private void OnFtsSearchChanged(object sender, TextChangedEventArgs e) => _vm.ScheduleFtsSearch(FtsSearchBox.Text);

    private async void OnBlockFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BlockPlatformCombo.SelectedItem is string p) _vm.PlatformFilter = p;
        if (BlockPhaseCombo.SelectedItem is string ph) _vm.PhaseFilter = ph;
        await _vm.RunBlockSearchAsync(CancellationToken.None);
    }

    private async void OnResetFiltersClicked(object sender, RoutedEventArgs e)
    {
        FtsSearchBox.Text = string.Empty;
        BlockPlatformCombo.SelectedIndex = 0;
        BlockPhaseCombo.SelectedIndex = 0;
        await _vm.ResetFiltersAsync();
    }

    private async void OnBlockSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressBlockSelection) return;
        if (BlocksListView.SelectedItem is ListViewItem lvi && lvi.Tag is FtsBlockSearchHit hit)
        {
            if (_vm.SelectedHit?.Block.Id == hit.Block.Id) return;
            if (!await _vm.CanLeaveAsync())
            {
                _suppressBlockSelection = true;
                try
                {
                    var prevItem = BlocksListView.Items
                        .OfType<ListViewItem>()
                        .FirstOrDefault(i => i.Tag is FtsBlockSearchHit h && h.Block.Id == _vm.SelectedHit?.Block.Id);
                    BlocksListView.SelectedItem = prevItem;
                }
                finally
                {
                    _suppressBlockSelection = false;
                }

                return;
            }

            _vm.SelectBlock(hit);
            RenderAll();
        }
    }

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);

    private void OnBlockEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditorChanged) return;
        _vm.OnEditorTextChanged(BlockEditorBox.Text);
    }

    private async void OnSaveOverrideClicked(object sender, RoutedEventArgs e) => await _vm.SaveSelectedBlockOverrideAsync();
    private async void OnResetToBaseClicked(object sender, RoutedEventArgs e) => await _vm.ResetSelectedBlockToBaseAsync();

    private void OnRuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RulesListView.SelectedItem is ListViewItem lvi && lvi.Tag is LogicRule rule)
        {
            _vm.SelectedRule = rule;
            RuleIdBox.Text = rule.Id;
            RulePriorityBox.Text = rule.Priority.ToString();
            RuleActionCombo.SelectedItem = rule.ActionType;
            RuleTargetBlockBox.Text = rule.TargetBlockId;
            RuleDependsOnBox.Text = rule.DependsOnBlockId ?? string.Empty;
            RuleExprBox.Text = rule.IfExprJson;
        }
    }

    private async void OnSaveRuleClicked(object sender, RoutedEventArgs e)
    {
        var id = string.IsNullOrWhiteSpace(RuleIdBox.Text) ? $"rule_{Guid.NewGuid():N}"[..14] : RuleIdBox.Text.Trim();
        var priority = int.TryParse(RulePriorityBox.Text, out var p) ? p : 100;
        var action = RuleActionCombo.SelectedItem as string ?? "REQUIRE";
        var target = RuleTargetBlockBox.Text.Trim();
        var dep = string.IsNullOrWhiteSpace(RuleDependsOnBox.Text) ? null : RuleDependsOnBox.Text.Trim();
        var expr = string.IsNullOrWhiteSpace(RuleExprBox.Text) ? "{}" : RuleExprBox.Text.Trim();

        var rule = new LogicRule(id, _vm.SelectedRule?.PackId ?? "pack_core_v1", priority, expr, action, target, dep, null, true);
        await _vm.SaveRuleAsync(rule);
    }

    private async void OnDeleteRuleClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedRule is not null)
        {
            await _vm.DeleteRuleAsync(_vm.SelectedRule);
        }
    }

    private async void OnRunSimulationClicked(object sender, RoutedEventArgs e)
    {
        var plat = SimPlatformCombo.SelectedItem as string ?? "DESKTOP_NATIVE";
        var infra = SimInfraCombo.SelectedItem as string ?? "LOCAL_EMBEDDED";
        var stack = plat == "WEB_FULLSTACK" ? "NEXTJS_NESTJS_DRIZZLE" : "DOTNET_10_WINUI3";
        await _vm.RunDryRunSimulationAsync(plat, infra, stack);
    }
}
