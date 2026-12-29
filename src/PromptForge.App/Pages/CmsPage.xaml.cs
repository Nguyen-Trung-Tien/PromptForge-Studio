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
    private readonly AppStateService _appState;

    private int _activeTab;
    private bool _suppressEditorChanged;
    private bool _suppressBlockSelection;
    private bool _suppressRuleSelection;
    private string _lastBlocksSignature = string.Empty;
    private string _lastRulesSignature = string.Empty;

    public CmsViewModel ViewModel => _vm;

    public CmsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<CmsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _appState = sp.GetRequiredService<AppStateService>();
        _vm.SetUiDispatcher(a => DispatcherQueue.TryEnqueue(() => a()));

        foreach (var act in new[] { "REQUIRE", "EXCLUDE", "WARN" }) RuleActionCombo.Items.Add(act);
        RuleActionCombo.SelectedIndex = 0;

        SimStackCombo.Items.Add("DOTNET_10_WINUI3");
        SimStackCombo.Items.Add("TAURI_RUST_REACT");
        SimStackCombo.Items.Add("NEXTJS_NESTJS_DRIZZLE");
        SimStackCombo.SelectedIndex = 0;

        foreach (var f in new[] { "platform", "stack", "infraMode", "desktopTopology" }) VisualFieldCombo.Items.Add(f);
        VisualFieldCombo.SelectedIndex = 0;
        foreach (var op in new[] { "eq", "neq", "contains" }) VisualOpCombo.Items.Add(op);
        VisualOpCombo.SelectedIndex = 0;

        CmsErrorPanel.RetryRequested += async (_, _) => await _vm.RefreshAsync();
    }

    private static string GetSelectedTag(ComboBox combo, string fallback) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? combo.SelectedItem as string ?? fallback;

    private static void PopulateTaggedCombo(ComboBox combo, (string Tag, string Label)[] items, string? currentTag)
    {
        combo.Items.Clear();
        var selIdx = 0;
        for (var i = 0; i < items.Length; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = items[i].Label, Tag = items[i].Tag });
            if (!string.IsNullOrEmpty(currentTag) && items[i].Tag.Equals(currentTag, StringComparison.OrdinalIgnoreCase))
            {
                selIdx = i;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = selIdx;
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _loc.LanguageChanged += OnLanguageChanged;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        ApplyLocalizedLabels();
        await _vm.ActivateAsync();

        var deepBlockId = _appState.ConsumePendingCmsBlockId();
        if (!string.IsNullOrWhiteSpace(deepBlockId))
        {
            _activeTab = 0;
            CmsTabSelector.SelectedItem = TabBlocksItem;
            var hit = _vm.BlockHits.FirstOrDefault(h => h.Block.Id == deepBlockId);
            if (hit is not null)
            {
                _vm.SelectBlock(hit);
            }
        }

        RenderAll();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _loc.LanguageChanged -= OnLanguageChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _lastBlocksSignature = string.Empty;
        _lastRulesSignature = string.Empty;
        BlocksListView.Items.Clear();
        RulesListView.Items.Clear();
        SimTraceHost.Children.Clear();
        _vm.Deactivate();
    }

    public Task SaveCurrentOverrideAsync() => _vm.SaveSelectedBlockOverrideAsync();

    public async Task SaveActiveTabAsync()
    {
        if (_activeTab == 1)
        {
            await SaveCurrentRuleFromFormAsync();
        }
        else
        {
            await _vm.SaveSelectedBlockOverrideAsync();
        }
    }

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
        TabBlocksItem.Text = _loc.GetString("Cms_TabBlocks");
        TabRulesItem.Text = _loc.GetString("Cms_TabRules");
        FtsSearchBox.PlaceholderText = _loc.GetString("Cms_SearchPlaceholder");
        NewBlockButton.Content = _loc.GetString("Cms_NewBlockBtn");
        SaveOverrideButton.Content = _loc.GetString("Cms_SaveOverride");
        ResetBaseButton.Content = _loc.GetString("Cms_ResetToBase");
        DeleteBlockButton.Content = _loc.GetString("Cms_DeleteBlockBtn");
        VisualApplyBtn.Content = _loc.GetString("Action_Save");
        DetectedVarsLabel.Text = _loc.GetString("Cms_VariablesDetected");
        NewRuleButton.Content = _loc.GetString("Cms_NewRuleBtn");
        SaveRuleButton.Content = _loc.GetString("Cms_SaveRule");
        DeleteRuleButton.Content = _loc.GetString("Cms_DeleteRule");
        RuleIdBox.Header = _loc.GetString("Cms_RuleIdHeader");
        RuleIdBox.PlaceholderText = _loc.GetString("Cms_RuleIdPlaceholder");
        RulePriorityBox.Header = _loc.GetString("Cms_RulePriorityHeader");
        RulePriorityBox.PlaceholderText = _loc.GetString("Cms_RulePriorityPlaceholder");
        RuleActionCombo.Header = _loc.GetString("Cms_RuleActionHeader");
        RuleTargetBlockCombo.Header = _loc.GetString("Cms_RuleTargetHeader");
        RuleTargetBlockCombo.PlaceholderText = _loc.GetString("Cms_RuleTargetPlaceholder");
        RuleDependsOnCombo.Header = _loc.GetString("Cms_RuleDependsHeader");
        RuleDependsOnCombo.PlaceholderText = _loc.GetString("Cms_RuleDependsPlaceholder");
        RuleErrorCodeBox.Header = _loc.GetString("Cms_RuleErrorCodeHeader");
        RuleExprBox.Header = _loc.GetString("Cms_RuleExprHeader");
        RuleExprBox.PlaceholderText = _loc.GetString("Cms_RuleExprPlaceholder");
        VisualAddAndBtn.Content = _loc.GetString("Cms_VisualAddAnd");
        VisualAddOrBtn.Content = _loc.GetString("Cms_VisualAddOr");
        RunSimButton.Content = _loc.GetString("Cms_RunSimulation");
        BlocksFilteredEmptyText.Text = _loc.GetString("Cms_EmptyFilteredTitle");
        BlocksResetFilterBtn.Content = _loc.GetString("Action_ResetFilters");
        RulesEmptyText.Text = _loc.GetString("Cms_EmptyRules");

        PopulateTaggedCombo(BlockPlatformCombo, [
            ("ALL", _loc.GetString("Common_All")),
            ("DESKTOP_NATIVE", _loc.GetString("Option_Platform_Desktop")),
            ("WEB_FULLSTACK", _loc.GetString("Option_Platform_Web"))
        ], _vm.PlatformFilter);

        PopulateTaggedCombo(BlockPhaseCombo, [
            ("ALL", _loc.GetString("Common_All")),
            ("phase_0", "Phase 0"),
            ("phase_1", "Phase 1"),
            ("phase_2", "Phase 2"),
            ("phase_3", "Phase 3"),
            ("phase_4", "Phase 4")
        ], _vm.PhaseFilter);

        PopulateTaggedCombo(SimPlatformCombo, [
            ("DESKTOP_NATIVE", _loc.GetString("Option_Platform_Desktop")),
            ("WEB_FULLSTACK", _loc.GetString("Option_Platform_Web"))
        ], GetSelectedTag(SimPlatformCombo, "DESKTOP_NATIVE"));

        PopulateTaggedCombo(SimInfraCombo, [
            ("LOCAL_EMBEDDED", _loc.GetString("Option_Infra_LocalEmbedded")),
            ("DOCKER_COMPOSE", _loc.GetString("Option_Infra_DockerCompose"))
        ], GetSelectedTag(SimInfraCombo, "LOCAL_EMBEDDED"));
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

        if (_vm.FatalError is not null) CmsErrorPanel.ShowError(_vm.FatalError, _loc);
        else CmsErrorPanel.Clear();

        // Blocks list (preserve selection highlight & scroll)
        BlocksFilteredEmptyPanel.Visibility = _vm.IsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        BlocksListView.Visibility = _vm.IsFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;
        var blocksSig = string.Join("|", _vm.BlockHits.Select(h => $"{h.Block.Id}:{h.IsOverridden}:{h.Block.Version}"));
        if (!string.Equals(blocksSig, _lastBlocksSignature, StringComparison.Ordinal))
        {
            _lastBlocksSignature = blocksSig;
            _suppressBlockSelection = true;
            try
            {
                BlocksListView.Items.Clear();
                var selIdx = -1;
                for (var i = 0; i < _vm.BlockHits.Count; i++)
                {
                    var hit = _vm.BlockHits[i];
                    if (_vm.SelectedHit?.Block.Id == hit.Block.Id) selIdx = i;

                    var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(4) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var info = new StackPanel { Spacing = 2 };
                    info.Children.Add(new TextBlock { Text = hit.Block.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                    var sub = new TextBlock { Text = $"{hit.Block.Slug} • {hit.Block.PhaseKey} • {hit.Block.PlatformKey}", FontSize = 11 };
                    if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) sub.Foreground = mb;
                    info.Children.Add(sub);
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

                if (selIdx >= 0)
                {
                    BlocksListView.SelectedIndex = selIdx;
                }

                // Populate editable Block pickers on Rules Tab
                var prevTarget = RuleTargetBlockCombo.Text;
                var prevDep = RuleDependsOnCombo.Text;
                RuleTargetBlockCombo.Items.Clear();
                RuleDependsOnCombo.Items.Clear();
                foreach (var hit in _vm.BlockHits)
                {
                    RuleTargetBlockCombo.Items.Add(hit.Block.Id);
                    RuleDependsOnCombo.Items.Add(hit.Block.Id);
                }

                RuleTargetBlockCombo.Text = prevTarget;
                RuleDependsOnCombo.Text = prevDep;
            }
            finally
            {
                _suppressBlockSelection = false;
            }
        }

        if (_vm.SelectedHit is not null)
        {
            var b = _vm.SelectedHit.Block;
            BlockMetaTitleText.Text = $"{b.Title} ({b.Slug})";
            BlockMetaHashText.Text = $"v{b.Version} | SHA-256: {b.ContentHash[..Math.Min(16, b.ContentHash.Length)]}...";
            BlockEditorBox.IsEnabled = true;
            if (!string.Equals(NormalizeLineEndings(BlockEditorBox.Text), NormalizeLineEndings(_vm.EditorMarkdown), StringComparison.Ordinal))
            {
                _suppressEditorChanged = true;
                BlockEditorBox.Text = _vm.EditorMarkdown;
                _suppressEditorChanged = false;
            }

            DetectedVarsValue.Text = _vm.DetectedVariablesText;
            SaveOverrideButton.IsEnabled = _vm.TemplateValidationError is null;
            ResetBaseButton.IsEnabled = _vm.SelectedHit.IsOverridden;
            DeleteBlockButton.IsEnabled = true;
        }
        else
        {
            BlockMetaTitleText.Text = _loc.GetString("Cms_EmptyFilteredTitle");
            BlockMetaHashText.Text = string.Empty;
            _suppressEditorChanged = true;
            BlockEditorBox.Text = string.Empty;
            _suppressEditorChanged = false;
            BlockEditorBox.IsEnabled = false;
            DetectedVarsValue.Text = string.Empty;
            SaveOverrideButton.IsEnabled = false;
            ResetBaseButton.IsEnabled = false;
            DeleteBlockButton.IsEnabled = false;
        }

        TemplateValidationBar.IsOpen = _vm.TemplateValidationError is not null;
        if (_vm.TemplateValidationError is not null)
        {
            TemplateValidationBar.Title = _vm.TemplateValidationError.Code;
            TemplateValidationBar.Message = _loc.GetErrorMessage(_vm.TemplateValidationError);
        }

        // Rules list (preserve selection highlight & scroll)
        RulesEmptyText.Visibility = _vm.IsRulesEmpty ? Visibility.Visible : Visibility.Collapsed;
        RulesListView.Visibility = _vm.IsRulesEmpty ? Visibility.Collapsed : Visibility.Visible;
        var rulesSig = string.Join("|", _vm.Rules.Select(r => $"{r.Id}:{r.Priority}:{r.ActionType}:{r.TargetBlockId}"));
        if (!string.Equals(rulesSig, _lastRulesSignature, StringComparison.Ordinal))
        {
            _lastRulesSignature = rulesSig;
            _suppressRuleSelection = true;
            try
            {
                RulesListView.Items.Clear();
                var selRuleIdx = -1;
                for (var i = 0; i < _vm.Rules.Count; i++)
                {
                    var r = _vm.Rules[i];
                    if (_vm.SelectedRule?.Id == r.Id) selRuleIdx = i;
                    var panel = new StackPanel { Spacing = 2, Padding = new Thickness(4) };
                    panel.Children.Add(new TextBlock { Text = $"{r.Id} [P{r.Priority} • {r.ActionType}]", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                    var sub = new TextBlock { Text = $"Target: {r.TargetBlockId} | Dep: {r.DependsOnBlockId ?? "-"}", FontSize = 11 };
                    if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) sub.Foreground = mb;
                    panel.Children.Add(sub);
                    RulesListView.Items.Add(new ListViewItem { Content = panel, Tag = r });
                }

                if (selRuleIdx >= 0)
                {
                    RulesListView.SelectedIndex = selRuleIdx;
                }
            }
            finally
            {
                _suppressRuleSelection = false;
            }
        }

        DeleteRuleButton.IsEnabled = _vm.SelectedRule is not null;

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

    private async void OnCmsTabSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var targetTab = sender.SelectedItem == TabRulesItem ? 1 : 0;
        if (targetTab == _activeTab) return;
        if (_activeTab == 0 && !await _vm.CanLeaveAsync())
        {
            CmsTabSelector.SelectedItem = TabBlocksItem;
            return;
        }

        _activeTab = targetTab;
        RenderAll();
    }
    private void OnFtsSearchChanged(object sender, TextChangedEventArgs e) => _vm.ScheduleFtsSearch(FtsSearchBox.Text);

    private async void OnBlockFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        var plat = GetSelectedTag(BlockPlatformCombo, "ALL");
        var ph = GetSelectedTag(BlockPhaseCombo, "ALL");
        if (_vm.PlatformFilter == plat && _vm.PhaseFilter == ph) return;
        _vm.PlatformFilter = plat;
        _vm.PhaseFilter = ph;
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
    private async void OnDeleteBlockClicked(object sender, RoutedEventArgs e) => await _vm.DeleteSelectedBlockAsync();

    private async void OnNewBlockClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var titleBox = new TextBox { Header = "Title", PlaceholderText = "Custom Prompt Block" };
        var slugBox = new TextBox { Header = "Slug", PlaceholderText = "custom-phase0-block" };
        var phaseCombo = new ComboBox { Header = "Phase", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var ph in new[] { "phase_0", "phase_1", "phase_2", "phase_3", "phase_4" }) phaseCombo.Items.Add(ph);
        phaseCombo.SelectedIndex = 0;

        var platCombo = new ComboBox { Header = "Platform", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var pl in new[] { "DESKTOP_NATIVE", "WEB_FULLSTACK" }) platCombo.Items.Add(pl);
        platCombo.SelectedIndex = 0;

        var panel = new StackPanel { Spacing = 10, MinWidth = 360 };
        panel.Children.Add(titleBox);
        panel.Children.Add(slugBox);
        panel.Children.Add(phaseCombo);
        panel.Children.Add(platCombo);

        var dlg = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _loc.GetString("Cms_NewBlockBtn"),
            Content = panel,
            PrimaryButtonText = _loc.GetString("Action_Save"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dlg.ShowAsync() == ContentDialogResult.Primary)
        {
            var title = string.IsNullOrWhiteSpace(titleBox.Text) ? "Custom Block" : titleBox.Text.Trim();
            var slug = string.IsNullOrWhiteSpace(slugBox.Text)
                ? $"custom-{Guid.NewGuid():N}"[..16]
                : slugBox.Text.Trim().ToLowerInvariant().Replace(' ', '-');
            var phase = phaseCombo.SelectedItem as string ?? "phase_0";
            var plat = platCombo.SelectedItem as string ?? "DESKTOP_NATIVE";
            await _vm.CreateCustomBlockAsync(title, slug, phase, plat, $"# {title}\n\nProject: {{{{project_name}}}}");
        }
    }

    private void OnApplyVisualConditionClicked(object sender, RoutedEventArgs e) => ApplyVisualCondition(combinator: null);
    private void OnAddAndVisualConditionClicked(object sender, RoutedEventArgs e) => ApplyVisualCondition(combinator: "all");
    private void OnAddOrVisualConditionClicked(object sender, RoutedEventArgs e) => ApplyVisualCondition(combinator: "any");

    private void ApplyVisualCondition(string? combinator)
    {
        var field = VisualFieldCombo.SelectedItem as string ?? "platform";
        var op = VisualOpCombo.SelectedItem as string ?? "eq";
        var val = VisualValueBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(val)) return;

        var leafObj = new Dictionary<string, object> { ["op"] = op, ["field"] = field, ["value"] = val };
        if (string.IsNullOrWhiteSpace(combinator) || string.IsNullOrWhiteSpace(RuleExprBox.Text) || RuleExprBox.Text.Trim() == "{}")
        {
            RuleExprBox.Text = System.Text.Json.JsonSerializer.Serialize(leafObj);
            return;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(RuleExprBox.Text);
            var root = doc.RootElement;
            var conditions = new List<System.Text.Json.JsonElement>();
            if (root.TryGetProperty("op", out var existingOp) &&
                existingOp.ValueKind == System.Text.Json.JsonValueKind.String &&
                string.Equals(existingOp.GetString(), combinator, StringComparison.OrdinalIgnoreCase) &&
                root.TryGetProperty("conditions", out var existingConds) &&
                existingConds.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var c in existingConds.EnumerateArray())
                {
                    conditions.Add(c.Clone());
                }
            }
            else
            {
                conditions.Add(root.Clone());
            }

            using var leafDoc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(leafObj));
            conditions.Add(leafDoc.RootElement.Clone());
            RuleExprBox.Text = System.Text.Json.JsonSerializer.Serialize(new { op = combinator, conditions });
        }
        catch
        {
            RuleExprBox.Text = System.Text.Json.JsonSerializer.Serialize(leafObj);
        }
    }

    private void OnRuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressRuleSelection) return;
        if (RulesListView.SelectedItem is ListViewItem lvi && lvi.Tag is LogicRule rule)
        {
            _vm.SelectedRule = rule;
            RuleIdBox.Text = rule.Id;
            RulePriorityBox.Text = rule.Priority.ToString();
            RuleActionCombo.SelectedItem = rule.ActionType;
            RuleTargetBlockCombo.Text = rule.TargetBlockId;
            RuleDependsOnCombo.Text = rule.DependsOnBlockId ?? string.Empty;
            RuleErrorCodeBox.Text = rule.ErrorCode ?? string.Empty;
            RuleExprBox.Text = rule.IfExprJson;
            DeleteRuleButton.IsEnabled = true;

            // Sync simple leaf AST back into Visual Condition Builder
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(rule.IfExprJson);
                var r = doc.RootElement;
                if (r.TryGetProperty("field", out var fEl) && r.TryGetProperty("op", out var opEl) && r.TryGetProperty("value", out var vEl))
                {
                    var fStr = fEl.GetString();
                    var opStr = opEl.GetString();
                    if (!string.IsNullOrEmpty(fStr) && VisualFieldCombo.Items.Contains(fStr)) VisualFieldCombo.SelectedItem = fStr;
                    if (!string.IsNullOrEmpty(opStr) && VisualOpCombo.Items.Contains(opStr)) VisualOpCombo.SelectedItem = opStr;
                    VisualValueBox.Text = vEl.ValueKind == System.Text.Json.JsonValueKind.String ? vEl.GetString() ?? string.Empty : vEl.ToString();
                }
            }
            catch
            {
                // Ignore complex or custom AST
            }
        }
    }

    private void OnNewRuleClicked(object sender, RoutedEventArgs e)
    {
        _suppressRuleSelection = true;
        try
        {
            RulesListView.SelectedIndex = -1;
            _vm.SelectedRule = null;
        }
        finally
        {
            _suppressRuleSelection = false;
        }

        RuleIdBox.Text = $"rule_custom_{Guid.NewGuid():N}"[..18];
        RulePriorityBox.Text = "100";
        RuleActionCombo.SelectedItem = "REQUIRE";
        RuleTargetBlockCombo.Text = string.Empty;
        RuleDependsOnCombo.Text = string.Empty;
        RuleErrorCodeBox.Text = string.Empty;
        RuleExprBox.Text = """{"op":"eq","field":"platform","value":"DESKTOP_NATIVE"}""";
        DeleteRuleButton.IsEnabled = false;
        RuleIdBox.Focus(FocusState.Programmatic);
    }

    private async void OnSaveRuleClicked(object sender, RoutedEventArgs e) => await SaveCurrentRuleFromFormAsync();

    private async Task SaveCurrentRuleFromFormAsync()
    {
        var id = string.IsNullOrWhiteSpace(RuleIdBox.Text) ? $"rule_{Guid.NewGuid():N}"[..14] : RuleIdBox.Text.Trim();
        var priority = int.TryParse(RulePriorityBox.Text, out var p) ? p : 100;
        var action = RuleActionCombo.SelectedItem as string ?? "REQUIRE";
        var target = RuleTargetBlockCombo.Text.Trim();
        var dep = string.IsNullOrWhiteSpace(RuleDependsOnCombo.Text) ? null : RuleDependsOnCombo.Text.Trim();
        var errCode = string.IsNullOrWhiteSpace(RuleErrorCodeBox.Text) ? null : RuleErrorCodeBox.Text.Trim();
        var expr = string.IsNullOrWhiteSpace(RuleExprBox.Text) ? "{}" : RuleExprBox.Text.Trim();

        var rule = new LogicRule(id, _vm.SelectedRule?.PackId ?? _vm.ActivePackId, priority, expr, action, target, dep, errCode, true);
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
        var plat = GetSelectedTag(SimPlatformCombo, "DESKTOP_NATIVE");
        var infra = GetSelectedTag(SimInfraCombo, "LOCAL_EMBEDDED");
        var stack = SimStackCombo.SelectedItem as string
            ?? (plat == "WEB_FULLSTACK" ? "NEXTJS_NESTJS_DRIZZLE" : "DOTNET_10_WINUI3");
        await _vm.RunDryRunSimulationAsync(plat, infra, stack);
    }
}
