using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Domain.Entities;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Pages;

public sealed partial class RulesPage : Page, IShortcutCapablePage
{
    private readonly RulesViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly ToastService _toast;
    private readonly AppStateService _appState;
    private readonly WebView2HostService _webViewHost;
    private bool _suppressUiEvents;

    public RulesPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<RulesViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _toast = sp.GetRequiredService<ToastService>();
        _appState = sp.GetRequiredService<AppStateService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.RulesChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncAllUi);
        _loc.LanguageChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyLocalization);
        RulesErrorPanel.RetryRequested += (_, _) => _ = _vm.RefreshAsync();

        ApplyLocalization();
    }

    public INavigationGuard? NavigationGuard => _vm;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await _vm.ActivateAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        RulePreviewWebViewHost.Detach();
        _vm.Deactivate();
    }

    public Task HandleSaveShortcutAsync() => _vm.SaveSelectedRuleAsync();
    public Task HandleCopyPrimaryShortcutAsync()
    {
        CopyRuleContent();
        return Task.CompletedTask;
    }

    public Task HandleExportShortcutAsync() => Task.CompletedTask;
    public Task HandleRefreshShortcutAsync() => _vm.RefreshAsync();
    public Task HandleDeleteShortcutAsync() => _vm.DeleteSelectedRuleAsync();

    private void ApplyLocalization()
    {
        PageTitleText.Text = _loc.GetString("Rules_Title");
        NewRuleButton.Content = _loc.GetString("Rules_NewButton");
        EmptyNewButton.Content = _loc.GetString("Rules_NewButton");
        ImportRuleButton.Content = _loc.GetString("Rules_ImportButton");
        EmptyImportButton.Content = _loc.GetString("Rules_ImportButton");
        SearchBox.PlaceholderText = _loc.GetString("Rules_SearchPlaceholder");
        EmptyTitleText.Text = _loc.GetString("Rules_EmptyTitle");
        EmptyDescText.Text = _loc.GetString("Rules_EmptyDesc");
        FilteredEmptyText.Text = _loc.GetString("Rules_FilteredEmpty");
        ResetFilterButton.Content = _loc.GetString("Action_ResetFilters");

        TitleBox.PlaceholderText = _loc.GetString("Rules_FieldTitle");
        FileNameBox.PlaceholderText = "00-my-rule.md";
        DescriptionBox.PlaceholderText = _loc.GetString("Rules_FieldDesc");
        PriorityBox.PlaceholderText = "100";
        SaveButton.Content = _loc.GetString("Action_Save");
        PreviewToggleBtn.Content = _loc.GetString("Studio_PreviewRendered");
        CopyButton.Content = _loc.GetString("Rules_CopyBtn");
        DeleteButton.Content = _loc.GetString("Action_Delete");

        RebuildCombos();
        UpdateStatusBar();
    }

    private void RebuildCombos()
    {
        _suppressUiEvents = true;
        try
        {
            KindFilterCombo.Items.Clear();
            KindFilterCombo.Items.Add(new ComboBoxItem { Tag = "ALL", Content = _loc.GetString("Hub_RadarFilterAll") });
            KindFilterCombo.Items.Add(new ComboBoxItem { Tag = AgentRuleKinds.RuleFile, Content = _loc.GetString("Rules_KindRuleFile") });
            KindFilterCombo.Items.Add(new ComboBoxItem { Tag = AgentRuleKinds.AgentsMd, Content = "AGENTS.md" });
            KindFilterCombo.SelectedIndex = _vm.SelectedKindFilter switch
            {
                AgentRuleKinds.RuleFile => 1,
                AgentRuleKinds.AgentsMd => 2,
                _ => 0
            };

            ScopeFilterCombo.Items.Clear();
            ScopeFilterCombo.Items.Add(new ComboBoxItem { Tag = "ALL", Content = _loc.GetString("Hub_RadarFilterAll") });
            ScopeFilterCombo.Items.Add(new ComboBoxItem { Tag = AssetScopes.Global, Content = _loc.GetString("Scope_Global") });
            ScopeFilterCombo.Items.Add(new ComboBoxItem { Tag = AssetScopes.Project, Content = _loc.GetString("Scope_Project") });
            ScopeFilterCombo.SelectedIndex = _vm.SelectedScopeFilter switch
            {
                AssetScopes.Global => 1,
                AssetScopes.Project => 2,
                _ => 0
            };

            RuleKindCombo.Items.Clear();
            RuleKindCombo.Items.Add(new ComboBoxItem { Tag = AgentRuleKinds.RuleFile, Content = _loc.GetString("Rules_KindRuleFile") });
            RuleKindCombo.Items.Add(new ComboBoxItem { Tag = AgentRuleKinds.AgentsMd, Content = "AGENTS.md" });
            RuleKindCombo.SelectedIndex = _vm.EditorRuleKind == AgentRuleKinds.AgentsMd ? 1 : 0;

            RuleScopeCombo.Items.Clear();
            RuleScopeCombo.Items.Add(new ComboBoxItem { Tag = AssetScopes.Project, Content = _loc.GetString("Scope_Project") });
            RuleScopeCombo.Items.Add(new ComboBoxItem { Tag = AssetScopes.Global, Content = _loc.GetString("Scope_Global") });
            RuleScopeCombo.SelectedIndex = _vm.EditorScope == AssetScopes.Global ? 1 : 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName is nameof(RulesViewModel.IsLoading) or nameof(RulesViewModel.IsEmpty) or nameof(RulesViewModel.IsFilteredEmpty) or nameof(RulesViewModel.Error))
            {
                UpdateVisualState();
            }
            else if (e.PropertyName == nameof(RulesViewModel.TokenCount))
            {
                UpdateStatusBar();
            }
        });
    }

    private void SyncAllUi()
    {
        UpdateVisualState();
        RebuildRulesList();
        SyncEditor();
        UpdateStatusBar();
    }

    private void UpdateVisualState()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = !_vm.IsLoading && _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        PopulatedGrid.Visibility = !_vm.IsLoading && !_vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        FilteredEmptyPanel.Visibility = _vm.IsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        RulesListView.Visibility = _vm.IsFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;

        if (_vm.Error is not null) RulesErrorPanel.ShowError(_vm.Error, _loc);
        else RulesErrorPanel.Clear();
    }

    private void RebuildRulesList()
    {
        _suppressUiEvents = true;
        try
        {
            RulesListView.Items.Clear();
            var selectedIdx = -1;
            for (var i = 0; i < _vm.Rules.Count; i++)
            {
                var r = _vm.Rules[i];
                if (_vm.SelectedRule?.Id == r.Id) selectedIdx = i;

                var stack = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
                stack.Children.Add(new TextBlock
                {
                    Text = r.Title,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                stack.Children.Add(new TextBlock
                {
                    Text = $"{r.FileName} | {r.Scope} | P{r.Priority}",
                    FontSize = 11.5,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AppTextMutedBrush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var ruleFlyout = new MenuFlyout();
                var delRuleItem = new MenuFlyoutItem { Text = _loc.GetString("Action_Delete"), Icon = new FontIcon { Glyph = "\uE74D" } };
                delRuleItem.Click += async (_, _) => { _vm.SelectRule(r); await _vm.DeleteSelectedRuleAsync(); };
                ruleFlyout.Items.Add(delRuleItem);

                RulesListView.Items.Add(new ListViewItem { Tag = r, Content = stack, ContextFlyout = ruleFlyout });
            }

            RulesListView.SelectedIndex = selectedIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncEditor()
    {
        _suppressUiEvents = true;
        try
        {
            var hasRule = _vm.SelectedRule is not null;
            TitleBox.IsEnabled = hasRule;
            FileNameBox.IsEnabled = hasRule && _vm.EditorRuleKind != AgentRuleKinds.AgentsMd;
            DescriptionBox.IsEnabled = hasRule;
            RuleKindCombo.IsEnabled = hasRule;
            RuleScopeCombo.IsEnabled = hasRule;
            PriorityBox.IsEnabled = hasRule;
            ContentEditorBox.IsEnabled = hasRule;
            SaveButton.IsEnabled = hasRule;
            CopyButton.IsEnabled = hasRule;
            DeleteButton.IsEnabled = hasRule;

            TitleBox.Text = _vm.EditorTitle;
            FileNameBox.Text = _vm.EditorFileName;
            DescriptionBox.Text = _vm.EditorDescription;
            PriorityBox.Text = _vm.EditorPriority.ToString();
            ContentEditorBox.Text = _vm.EditorContent;
            if (RulePreviewPanel.Visibility == Visibility.Visible)
            {
                _ = _webViewHost.RenderMarkdownAsync(_vm.EditorContent);
            }
            RuleKindCombo.SelectedIndex = _vm.EditorRuleKind == AgentRuleKinds.AgentsMd ? 1 : 0;
            RuleScopeCombo.SelectedIndex = _vm.EditorScope == AssetScopes.Global ? 1 : 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void UpdateStatusBar()
    {
        var target = _vm.EditorRuleKind == AgentRuleKinds.AgentsMd
            ? "AGENTS.md"
            : $".agents/rules/{_vm.EditorFileName}";
        TargetPathHintText.Text = $"Target: {target}";
        TokenCountText.Text = $"{_vm.TokenCount} tokens (o200k)";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _vm.SearchQuery = SearchBox.Text;
        _vm.ScheduleSearch();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (KindFilterCombo.SelectedItem is ComboBoxItem { Tag: string k }) _vm.SelectedKindFilter = k;
        if (ScopeFilterCombo.SelectedItem is ComboBoxItem { Tag: string s }) _vm.SelectedScopeFilter = s;
        _ = _vm.LoadRulesAsync();
    }

    private void OnResetFiltersClicked(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        SearchBox.Text = string.Empty;
        _suppressUiEvents = false;
        _vm.ResetFilters();
    }

    private void OnRuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (RulesListView.SelectedItem is ListViewItem { Tag: AgentRuleItem rule })
        {
            _vm.SelectRule(rule);
            SyncEditor();
            UpdateStatusBar();
        }
    }

    private void OnEditorChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        PushEditorToVm();
    }

    private void OnEditorComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        PushEditorToVm();
        FileNameBox.IsEnabled = _vm.SelectedRule is not null && _vm.EditorRuleKind != AgentRuleKinds.AgentsMd;
        if (_vm.EditorRuleKind == AgentRuleKinds.AgentsMd)
        {
            _suppressUiEvents = true;
            FileNameBox.Text = "AGENTS.md";
            _suppressUiEvents = false;
        }

        UpdateStatusBar();
    }

    private void PushEditorToVm()
    {
        var kind = RuleKindCombo.SelectedItem is ComboBoxItem { Tag: string k } ? k : AgentRuleKinds.RuleFile;
        var scope = RuleScopeCombo.SelectedItem is ComboBoxItem { Tag: string s } ? s : AssetScopes.Project;
        var priority = int.TryParse(PriorityBox.Text, out var p) ? p : 100;
        _vm.UpdateEditorFields(TitleBox.Text, FileNameBox.Text, DescriptionBox.Text, kind, scope, priority, ContentEditorBox.Text);
        UpdateStatusBar();
    }

    private async void OnPreviewToggled(object sender, RoutedEventArgs e)
    {
        var showPreview = PreviewToggleBtn.IsChecked == true;
        ContentEditorBox.Visibility = showPreview ? Visibility.Collapsed : Visibility.Visible;
        RulePreviewPanel.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;

        if (showPreview)
        {
            await RulePreviewWebViewHost.AttachAsync(_webViewHost);
            await _webViewHost.RenderMarkdownAsync(_vm.EditorContent);
        }
        else
        {
            RulePreviewWebViewHost.Detach();
        }
    }

    private async void OnNewRuleClicked(object sender, RoutedEventArgs e) => await _vm.CreateNewRuleAsync();

    private async void OnImportRuleClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".md");
        picker.FileTypeFilter.Add(".txt");
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        var items = new List<(string Title, string FileName, string Content)>(files.Count);
        foreach (var file in files)
        {
            var content = await File.ReadAllTextAsync(file.Path);
            items.Add((Path.GetFileNameWithoutExtension(file.Name), file.Name, content));
        }

        await _vm.ImportRulesBatchAsync(items);
    }

    private async void OnSaveClicked(object sender, RoutedEventArgs e) => await _vm.SaveSelectedRuleAsync();

    private void OnCopyClicked(object sender, RoutedEventArgs e) => CopyRuleContent();

    private void CopyRuleContent()
    {
        var pkg = new DataPackage();
        pkg.SetText(_vm.EditorContent);
        Clipboard.SetContent(pkg);
        _toast.Show(_loc.GetString("Nav_Rules"), _loc.GetString("Rules_CopiedToast"), ToastSeverity.Success);
    }

    private async void OnDeleteClicked(object sender, RoutedEventArgs e) => await _vm.DeleteSelectedRuleAsync();
}
