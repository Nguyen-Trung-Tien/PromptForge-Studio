using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Domain.Entities;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PromptForge.App.Pages;

public sealed partial class SkillsPage : Page, IShortcutCapablePage
{
    private readonly SkillsViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly AppStateService _appState;
    private readonly WebView2HostService _webViewHost;
    private bool _suppressUiEvents;

    public SkillsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<SkillsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _appState = sp.GetRequiredService<AppStateService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.SkillsChanged += (_, _) => DispatcherQueue.TryEnqueue(SyncAllUi);
        _vm.SkillFilesChanged += (_, _) => DispatcherQueue.TryEnqueue(RebuildFilesList);
        _loc.LanguageChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyLocalization);
        SkillsErrorPanel.RetryRequested += (_, _) => _ = _vm.RefreshAsync();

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
        SkillPreviewWebViewHost.Detach();
        _vm.Deactivate();
    }

    public Task HandleSaveShortcutAsync() => _vm.SaveCurrentAsync();
    public Task HandleCopyPrimaryShortcutAsync() => Task.CompletedTask;
    public Task HandleExportShortcutAsync() => Task.CompletedTask;
    public Task HandleRefreshShortcutAsync() => _vm.RefreshAsync();
    public Task HandleDeleteShortcutAsync() => _vm.DeleteSelectedSkillAsync();

    private void ApplyLocalization()
    {
        PageTitleText.Text = _loc.GetString("Skills_Title");
        NewSkillButton.Content = _loc.GetString("Skills_NewButton");
        EmptyNewButton.Content = _loc.GetString("Skills_NewButton");
        ImportFolderButton.Content = _loc.GetString("Skills_ImportFolder");
        EmptyImportFolderButton.Content = _loc.GetString("Skills_ImportFolder");
        SearchBox.PlaceholderText = _loc.GetString("Skills_SearchPlaceholder");
        EmptyTitleText.Text = _loc.GetString("Skills_EmptyTitle");
        EmptyDescText.Text = _loc.GetString("Skills_EmptyDesc");
        FilteredEmptyText.Text = _loc.GetString("Skills_FilteredEmpty");
        ResetFilterButton.Content = _loc.GetString("Action_ResetFilters");

        SkillNameBox.PlaceholderText = _loc.GetString("Skills_FieldName");
        SkillSlugBox.PlaceholderText = _loc.GetString("Skills_FieldSlug");
        SkillDescBox.PlaceholderText = _loc.GetString("Skills_FieldDesc");
        SaveSkillButton.Content = _loc.GetString("Action_Save");
        PreviewToggleBtn.Content = _loc.GetString("Studio_PreviewRendered");
        ExportFolderButton.Content = _loc.GetString("Skills_ExportFolder");
        DeleteSkillButton.Content = _loc.GetString("Action_Delete");

        FilesHeaderText.Text = _loc.GetString("Skills_FilesHeader");
        NewFilePathBox.PlaceholderText = "references/guide.md";
        AddFileButton.Content = "+";
        DeleteFileButton.Content = _loc.GetString("Skills_DeleteFile");

        RebuildScopeCombos();
    }

    private void RebuildScopeCombos()
    {
        _suppressUiEvents = true;
        try
        {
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

            SkillScopeCombo.Items.Clear();
            SkillScopeCombo.Items.Add(new ComboBoxItem { Tag = AssetScopes.Project, Content = _loc.GetString("Scope_Project") });
            SkillScopeCombo.Items.Add(new ComboBoxItem { Tag = AssetScopes.Global, Content = _loc.GetString("Scope_Global") });
            SkillScopeCombo.SelectedIndex = _vm.EditorScope == AssetScopes.Global ? 1 : 0;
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
            if (e.PropertyName is nameof(SkillsViewModel.IsLoading) or nameof(SkillsViewModel.IsEmpty) or nameof(SkillsViewModel.IsFilteredEmpty) or nameof(SkillsViewModel.Error))
            {
                UpdateVisualState();
            }
            else if (e.PropertyName == nameof(SkillsViewModel.SelectedFile))
            {
                SyncFileEditor();
            }
        });
    }

    private void SyncAllUi()
    {
        UpdateVisualState();
        RebuildSkillsList();
        SyncSkillMeta();
        RebuildFilesList();
        SyncFileEditor();
    }

    private void UpdateVisualState()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = !_vm.IsLoading && _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        PopulatedGrid.Visibility = !_vm.IsLoading && !_vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        FilteredEmptyPanel.Visibility = _vm.IsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        SkillsListView.Visibility = _vm.IsFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;

        if (_vm.Error is not null) SkillsErrorPanel.ShowError(_vm.Error, _loc);
        else SkillsErrorPanel.Clear();
    }

    private void RebuildSkillsList()
    {
        _suppressUiEvents = true;
        try
        {
            SkillsListView.Items.Clear();
            var selectedIdx = -1;
            for (var i = 0; i < _vm.Skills.Count; i++)
            {
                var s = _vm.Skills[i];
                if (_vm.SelectedSkill?.Id == s.Id) selectedIdx = i;

                var stack = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
                stack.Children.Add(new TextBlock
                {
                    Text = s.Name,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                stack.Children.Add(new TextBlock
                {
                    Text = $"{s.Slug} | {s.Scope}",
                    FontSize = 11.5,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AppTextMutedBrush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var skillFlyout = new MenuFlyout();
                var delSkillItem = new MenuFlyoutItem { Text = _loc.GetString("Action_Delete"), Icon = new FontIcon { Glyph = "\uE74D" } };
                delSkillItem.Click += async (_, _) => { await _vm.SelectSkillAsync(s); await _vm.DeleteSelectedSkillAsync(); };
                skillFlyout.Items.Add(delSkillItem);

                SkillsListView.Items.Add(new ListViewItem { Tag = s, Content = stack, ContextFlyout = skillFlyout });
            }

            SkillsListView.SelectedIndex = selectedIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncSkillMeta()
    {
        _suppressUiEvents = true;
        try
        {
            var hasSkill = _vm.SelectedSkill is not null;
            SkillNameBox.IsEnabled = hasSkill;
            SkillSlugBox.IsEnabled = hasSkill;
            SkillDescBox.IsEnabled = hasSkill;
            SkillScopeCombo.IsEnabled = hasSkill;
            SaveSkillButton.IsEnabled = hasSkill;
            ExportFolderButton.IsEnabled = hasSkill;
            DeleteSkillButton.IsEnabled = hasSkill;
            AddFileButton.IsEnabled = hasSkill;

            SkillNameBox.Text = _vm.EditorName;
            SkillSlugBox.Text = _vm.EditorSlug;
            SkillDescBox.Text = _vm.EditorDescription;
            SkillScopeCombo.SelectedIndex = _vm.EditorScope == AssetScopes.Global ? 1 : 0;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RebuildFilesList()
    {
        _suppressUiEvents = true;
        try
        {
            SkillFilesListView.Items.Clear();
            var selectedIdx = -1;
            for (var i = 0; i < _vm.SkillFiles.Count; i++)
            {
                var f = _vm.SkillFiles[i];
                if (_vm.SelectedFile?.RelativePath == f.RelativePath) selectedIdx = i;

                var fileFlyout = new MenuFlyout();
                var delFileItem = new MenuFlyoutItem
                {
                    Text = _loc.GetString("Skills_DeleteFile"),
                    Icon = new FontIcon { Glyph = "\uE74D" },
                    IsEnabled = !string.Equals(f.RelativePath, "SKILL.md", StringComparison.OrdinalIgnoreCase)
                };
                delFileItem.Click += async (_, _) => { _vm.SelectSkillFile(f); await _vm.DeleteSelectedFileAsync(); };
                fileFlyout.Items.Add(delFileItem);

                SkillFilesListView.Items.Add(new ListViewItem
                {
                    Tag = f,
                    ContextFlyout = fileFlyout,
                    Content = new TextBlock
                    {
                        Text = f.RelativePath,
                        FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Microsoft.UI.Xaml.Application.Current.Resources["AppMonoFont"],
                        FontSize = 12
                    }
                });
            }

            SkillFilesListView.SelectedIndex = selectedIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncFileEditor()
    {
        _suppressUiEvents = true;
        try
        {
            var hasFile = _vm.SelectedFile is not null;
            FileEditorBox.IsEnabled = hasFile;
            DeleteFileButton.IsEnabled = hasFile && !string.Equals(_vm.SelectedFile?.RelativePath, "SKILL.md", StringComparison.OrdinalIgnoreCase);
            ActiveFilePathText.Text = _vm.SelectedFile?.RelativePath ?? string.Empty;
            FileEditorBox.Text = _vm.EditorFileContent;
            if (SkillPreviewPanel.Visibility == Visibility.Visible)
            {
                _ = _webViewHost.RenderMarkdownAsync(_vm.EditorFileContent);
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _vm.SearchQuery = SearchBox.Text;
        _vm.ScheduleSearch();
    }

    private void OnScopeFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (ScopeFilterCombo.SelectedItem is ComboBoxItem { Tag: string scope })
        {
            _vm.SelectedScopeFilter = scope;
            _ = _vm.LoadSkillsAsync();
        }
    }

    private void OnResetFiltersClicked(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        SearchBox.Text = string.Empty;
        _suppressUiEvents = false;
        _vm.ResetFilters();
    }

    private async void OnSkillSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (SkillsListView.SelectedItem is ListViewItem { Tag: SkillItem skill })
        {
            await _vm.SelectSkillAsync(skill);
            SyncSkillMeta();
            SyncFileEditor();
        }
    }

    private void OnSkillFileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (SkillFilesListView.SelectedItem is ListViewItem { Tag: SkillFileItem file })
        {
            _vm.SelectSkillFile(file);
        }
    }

    private void OnEditorChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        PushEditorToVm();
    }

    private void OnScopeComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        PushEditorToVm();
    }

    private void PushEditorToVm()
    {
        var scope = SkillScopeCombo.SelectedItem is ComboBoxItem { Tag: string s } ? s : AssetScopes.Project;
        _vm.UpdateMetaAndContent(SkillSlugBox.Text, SkillNameBox.Text, SkillDescBox.Text, scope, FileEditorBox.Text);
    }

    private async void OnPreviewToggled(object sender, RoutedEventArgs e)
    {
        var showPreview = PreviewToggleBtn.IsChecked == true;
        FileEditorBox.Visibility = showPreview ? Visibility.Collapsed : Visibility.Visible;
        SkillPreviewPanel.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;

        if (showPreview)
        {
            await SkillPreviewWebViewHost.AttachAsync(_webViewHost);
            await _webViewHost.RenderMarkdownAsync(_vm.EditorFileContent);
        }
        else
        {
            SkillPreviewWebViewHost.Detach();
        }
    }

    private async void OnNewSkillClicked(object sender, RoutedEventArgs e) => await _vm.CreateNewSkillAsync();

    private async void OnSaveSkillClicked(object sender, RoutedEventArgs e) => await _vm.SaveCurrentAsync();

    private async void OnDeleteSkillClicked(object sender, RoutedEventArgs e) => await _vm.DeleteSelectedSkillAsync();

    private async void OnAddFileClicked(object sender, RoutedEventArgs e)
    {
        var rel = NewFilePathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rel)) return;
        await _vm.AddFileToSelectedSkillAsync(rel);
        NewFilePathBox.Text = string.Empty;
    }

    private async void OnDeleteFileClicked(object sender, RoutedEventArgs e) => await _vm.DeleteSelectedFileAsync();

    private async void OnImportFolderClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;
        await _vm.ImportSkillFolderAsync(folder.Path);
    }

    private async void OnExportFolderClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;
        await _vm.ExportSelectedSkillFolderAsync(folder.Path);
    }
}
