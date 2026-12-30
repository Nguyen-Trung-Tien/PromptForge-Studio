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

public sealed partial class PromptsPage : Page, IShortcutCapablePage
{
    private readonly PromptsViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly ToastService _toast;
    private readonly AppStateService _appState;
    private readonly WebView2HostService _webViewHost;
    private bool _suppressUiEvents;

    public PromptsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<PromptsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _toast = sp.GetRequiredService<ToastService>();
        _appState = sp.GetRequiredService<AppStateService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();

        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.PromptListChanged += OnPromptListChanged;
        _vm.PreviewUpdated += OnPreviewUpdated;
        _loc.LanguageChanged += OnLanguageChanged;
        PromptsErrorPanel.RetryRequested += (_, _) => _ = _vm.RefreshAsync();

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
        PreviewWebViewHost.Detach();
        _vm.Deactivate();
    }

    public Task HandleSaveShortcutAsync() => _vm.SaveSelectedPromptAsync();

    public Task HandleCopyPrimaryShortcutAsync()
    {
        CopyRenderedToClipboard();
        return Task.CompletedTask;
    }

    public Task HandleExportShortcutAsync() => Task.CompletedTask;

    public Task HandleRefreshShortcutAsync() => _vm.RefreshAsync();

    public Task HandleDeleteShortcutAsync() => _vm.DeleteSelectedPromptAsync();

    private void OnLanguageChanged(object? sender, string e) => DispatcherQueue.TryEnqueue(ApplyLocalization);

    private void ApplyLocalization()
    {
        PageTitleText.Text = _loc.GetString("Prompts_Title");
        NewPromptButton.Content = _loc.GetString("Prompts_NewButton");
        EmptyNewButton.Content = _loc.GetString("Prompts_NewButton");
        ImportPromptButton.Content = _loc.GetString("Prompts_ImportButton");
        EmptyImportButton.Content = _loc.GetString("Prompts_ImportButton");
        SearchBox.PlaceholderText = _loc.GetString("Prompts_SearchPlaceholder");
        SharedOnlyToggle.Content = _loc.GetString("Prompts_SharedOnlyFilter");
        FavoritesToggle.Content = _loc.GetString("Prompts_FavoritesFilter");
        EditorSharedToggle.Content = _loc.GetString("Prompts_SharedBadge");
        ExportSharedPackMenuItem.Text = _loc.GetString("Prompts_ExportSharedPack");
        ImportSharedPackMenuItem.Text = _loc.GetString("Prompts_ImportSharedPack");
        RebuildProjectTypeCombos();
        EmptyTitleText.Text = _loc.GetString("Prompts_EmptyTitle");
        EmptyDescText.Text = _loc.GetString("Prompts_EmptyDesc");
        FilteredEmptyText.Text = _loc.GetString("Prompts_FilteredEmpty");
        ResetFilterButton.Content = _loc.GetString("Action_ResetFilters");

        TitleBox.PlaceholderText = _loc.GetString("Prompts_FieldTitle");
        CategoryBox.PlaceholderText = _loc.GetString("Prompts_FieldCategory");
        TagsBox.PlaceholderText = _loc.GetString("Prompts_FieldTags");
        DescriptionBox.PlaceholderText = _loc.GetString("Prompts_FieldDesc");
        FavoriteButton.Content = _loc.GetString("Prompts_FavoriteBtn");
        SaveButton.Content = _loc.GetString("Action_Save");
        CopyRenderedButton.Content = _loc.GetString("Prompts_CopyRendered");
        DuplicateButton.Text = _loc.GetString("Projects_Duplicate");
        DeleteButton.Text = _loc.GetString("Action_Delete");
        DeleteDirectButton.Content = _loc.GetString("Action_Delete");

        TabEditItem.Text = _loc.GetString("Prompts_TabEdit");
        TabPreviewItem.Text = _loc.GetString("Prompts_TabPreview");
        TabVersionsItem.Text = _loc.GetString("Prompts_TabVersions");
        VariablesBarHeader.Text = _loc.GetString("Prompts_VariablesHeader");
        UpdateStatusBar();
    }

    private void RebuildProjectTypeCombos()
    {
        _suppressUiEvents = true;
        try
        {
            var items = new (string Key, string Label)[]
            {
                (PromptProjectTypes.All, _loc.GetString("ProjectType_All")),
                (PromptProjectTypes.Web, _loc.GetString("ProjectType_Web")),
                (PromptProjectTypes.Mobile, _loc.GetString("ProjectType_Mobile")),
                (PromptProjectTypes.Desktop, _loc.GetString("ProjectType_Desktop")),
                (PromptProjectTypes.AppNative, _loc.GetString("ProjectType_AppNative"))
            };

            ProjectTypeFilterCombo.Items.Clear();
            EditorProjectTypeCombo.Items.Clear();
            foreach (var (key, label) in items)
            {
                ProjectTypeFilterCombo.Items.Add(new ComboBoxItem { Tag = key, Content = label });
                EditorProjectTypeCombo.Items.Add(new ComboBoxItem { Tag = key, Content = label });
            }

            ProjectTypeFilterCombo.SelectedIndex = IndexOfProjectType(_vm.SelectedProjectTypeFilter);
            EditorProjectTypeCombo.SelectedIndex = IndexOfProjectType(_vm.EditorProjectType);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private static int IndexOfProjectType(string value) => PromptProjectTypes.Normalize(value) switch
    {
        PromptProjectTypes.Web => 1,
        PromptProjectTypes.Mobile => 2,
        PromptProjectTypes.Desktop => 3,
        PromptProjectTypes.AppNative => 4,
        _ => 0
    };

    private string FormatProjectTypeLabel(string projectType) => PromptProjectTypes.Normalize(projectType) switch
    {
        PromptProjectTypes.Web => _loc.GetString("ProjectType_Web"),
        PromptProjectTypes.Mobile => _loc.GetString("ProjectType_Mobile"),
        PromptProjectTypes.Desktop => _loc.GetString("ProjectType_Desktop"),
        PromptProjectTypes.AppNative => _loc.GetString("ProjectType_AppNative"),
        _ => _loc.GetString("ProjectType_All")
    };

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName is nameof(PromptsViewModel.IsLoading) or nameof(PromptsViewModel.IsEmpty) or nameof(PromptsViewModel.IsFilteredEmpty) or nameof(PromptsViewModel.Error))
            {
                UpdatePageVisualState();
            }
            else if (e.PropertyName == nameof(PromptsViewModel.SelectedPrompt))
            {
                SyncEditorFromVm();
                RebuildVersionsList();
            }
        });
    }

    private void OnPromptListChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(SyncAllUiFromVm);

    private void OnPreviewUpdated(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (PreviewPanel.Visibility == Visibility.Visible)
            {
                await _webViewHost.RenderMarkdownAsync(_vm.RenderedPreview);
            }

            RebuildVariablesInputs();
            UpdateStatusBar();
        });

    private void SyncAllUiFromVm()
    {
        UpdatePageVisualState();
        RebuildCategoryFilter();
        RebuildPromptsList();
        SyncEditorFromVm();
        RebuildVersionsList();
        RebuildVariablesInputs();
        UpdateStatusBar();
    }

    private void UpdatePageVisualState()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = !_vm.IsLoading && _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        PopulatedGrid.Visibility = !_vm.IsLoading && !_vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        FilteredEmptyPanel.Visibility = _vm.IsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        PromptsListView.Visibility = _vm.IsFilteredEmpty ? Visibility.Collapsed : Visibility.Visible;

        if (_vm.Error is not null)
        {
            PromptsErrorPanel.ShowError(_vm.Error, _loc);
        }
        else
        {
            PromptsErrorPanel.Clear();
        }
    }

    private void RebuildCategoryFilter()
    {
        var existing = CategoryFilterCombo.Items
            .OfType<ComboBoxItem>()
            .Select(i => i.Tag as string ?? string.Empty)
            .ToList();

        _suppressUiEvents = true;
        try
        {
            if (!existing.SequenceEqual(_vm.Categories, StringComparer.OrdinalIgnoreCase))
            {
                CategoryFilterCombo.Items.Clear();
                foreach (var cat in _vm.Categories)
                {
                    CategoryFilterCombo.Items.Add(new ComboBoxItem
                    {
                        Tag = cat,
                        Content = cat == "ALL" ? _loc.GetString("Hub_RadarFilterAll") : cat
                    });
                }
            }

            var idx = _vm.Categories.IndexOf(_vm.SelectedCategory);
            var targetIdx = idx >= 0 ? idx : 0;
            if (CategoryFilterCombo.SelectedIndex != targetIdx)
            {
                CategoryFilterCombo.SelectedIndex = targetIdx;
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RebuildPromptsList()
    {
        _suppressUiEvents = true;
        try
        {
            PromptsListView.Items.Clear();
            var selectedIdx = -1;
            for (var i = 0; i < _vm.Prompts.Count; i++)
            {
                var p = _vm.Prompts[i];
                if (_vm.SelectedPrompt?.Id == p.Id)
                {
                    selectedIdx = i;
                }

                var stack = new StackPanel { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
                stack.Children.Add(new TextBlock
                {
                    Text = p.IsFavorite ? $"* {p.Title}" : p.Title,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var sharedTag = p.IsShared ? $" | {_loc.GetString("Prompts_SharedBadge")}" : string.Empty;
                stack.Children.Add(new TextBlock
                {
                    Text = $"[{FormatProjectTypeLabel(p.ProjectType)}] {p.Category}{sharedTag} | v{p.Version}",
                    FontSize = 11.5,
                    Foreground = (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources["AppTextMutedBrush"],
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var itemFlyout = new MenuFlyout();
                var dupItem = new MenuFlyoutItem { Text = _loc.GetString("Projects_Duplicate"), Icon = new FontIcon { Glyph = "\uE8C8" } };
                dupItem.Click += async (_, _) => { await _vm.SelectPromptAsync(p); await _vm.DuplicateSelectedPromptAsync(); };
                var delItem = new MenuFlyoutItem { Text = _loc.GetString("Action_Delete"), Icon = new FontIcon { Glyph = "\uE74D" } };
                delItem.Click += async (_, _) => { await _vm.SelectPromptAsync(p); await _vm.DeleteSelectedPromptAsync(); };
                itemFlyout.Items.Add(dupItem);
                itemFlyout.Items.Add(new MenuFlyoutSeparator());
                itemFlyout.Items.Add(delItem);

                PromptsListView.Items.Add(new ListViewItem { Tag = p, Content = stack, ContextFlyout = itemFlyout });
            }

            PromptsListView.SelectedIndex = selectedIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncEditorFromVm()
    {
        _suppressUiEvents = true;
        try
        {
            var hasItem = _vm.SelectedPrompt is not null;
            TitleBox.IsEnabled = hasItem;
            CategoryBox.IsEnabled = hasItem;
            EditorProjectTypeCombo.IsEnabled = hasItem;
            EditorSharedToggle.IsEnabled = hasItem;
            TagsBox.IsEnabled = hasItem;
            DescriptionBox.IsEnabled = hasItem;
            ContentEditorBox.IsEnabled = hasItem;
            SaveButton.IsEnabled = hasItem;
            CopyRenderedButton.IsEnabled = hasItem;
            DeleteDirectButton.IsEnabled = hasItem;
            MoreActionsButton.IsEnabled = true;
            DuplicateButton.IsEnabled = hasItem;
            DeleteButton.IsEnabled = hasItem;

            TitleBox.Text = _vm.EditorTitle;
            CategoryBox.Text = _vm.EditorCategory;
            EditorProjectTypeCombo.SelectedIndex = IndexOfProjectType(_vm.EditorProjectType);
            EditorSharedToggle.IsChecked = _vm.EditorIsShared;
            TagsBox.Text = _vm.EditorTagsCsv;
            DescriptionBox.Text = _vm.EditorDescription;
            ContentEditorBox.Text = _vm.EditorContent;
            FavoriteButton.IsChecked = _vm.EditorIsFavorite;
            if (PreviewPanel.Visibility == Visibility.Visible)
            {
                _ = _webViewHost.RenderMarkdownAsync(_vm.RenderedPreview);
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RebuildVariablesInputs()
    {
        if (_vm.DetectedVariables.Count == 0)
        {
            VariablesBarBorder.Visibility = Visibility.Collapsed;
            VariablesInputHost.Children.Clear();
            return;
        }

        VariablesBarBorder.Visibility = Visibility.Visible;

        var existingKeys = VariablesInputHost.Children
            .OfType<TextBox>()
            .Select(tb => tb.Tag as string)
            .ToList();

        if (existingKeys.SequenceEqual(_vm.DetectedVariables))
        {
            return;
        }

        VariablesInputHost.Children.Clear();
        foreach (var varKey in _vm.DetectedVariables)
        {
            var key = varKey;
            var tb = new TextBox
            {
                Tag = key,
                Header = $"{{{{{key}}}}}",
                PlaceholderText = key,
                MinWidth = 150,
                Text = _vm.GetVariableValue(key)
            };
            tb.TextChanged += (_, _) => _vm.SetVariableValue(key, tb.Text);
            VariablesInputHost.Children.Add(tb);
        }
    }

    private void RebuildVersionsList()
    {
        VersionsListView.Items.Clear();
        foreach (var v in _vm.Versions)
        {
            var ver = v;
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var meta = new StackPanel { Spacing = 2 };
            meta.Children.Add(new TextBlock
            {
                Text = $"v{ver.Version} — {ver.Title}",
                FontWeight = FontWeights.SemiBold,
                FontSize = 13
            });
            meta.Children.Add(new TextBlock
            {
                Text = $"{ver.CreatedAt} {(string.IsNullOrWhiteSpace(ver.ChangeNote) ? string.Empty : $"| {ver.ChangeNote}")}",
                FontSize = 11.5
            });
            Grid.SetColumn(meta, 0);

            var restoreBtn = new Button { Content = _loc.GetString("Prompts_RestoreVersion") };
            restoreBtn.Click += async (_, _) => await _vm.RestoreVersionAsync(ver);
            Grid.SetColumn(restoreBtn, 1);

            row.Children.Add(meta);
            row.Children.Add(restoreBtn);
            VersionsListView.Items.Add(row);
        }
    }

    private void UpdateStatusBar()
    {
        var ver = _vm.SelectedPrompt?.Version ?? 0;
        StatusSummaryText.Text = string.Format(
            _loc.GetString("Prompts_StatusFormat"),
            ver,
            _vm.DetectedVariables.Count,
            _vm.UnresolvedVarCount);
        TokenCountText.Text = $"{_vm.TokenCount} tokens (o200k)";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _vm.SearchQuery = SearchBox.Text;
        _vm.ScheduleSearch();
    }

    private void OnProjectTypeFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (ProjectTypeFilterCombo.SelectedItem is ComboBoxItem { Tag: string ptype })
        {
            _vm.SelectedProjectTypeFilter = ptype;
            _ = _vm.LoadPromptsAsync();
        }
    }

    private void OnSharedFilterToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _vm.SharedOnly = SharedOnlyToggle.IsChecked == true;
        _ = _vm.LoadPromptsAsync();
    }

    private void OnCategoryFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (CategoryFilterCombo.SelectedItem is ComboBoxItem { Tag: string cat })
        {
            _vm.SelectedCategory = cat;
            _ = _vm.LoadPromptsAsync();
        }
    }

    private void OnFavoritesFilterToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _vm.FavoritesOnly = FavoritesToggle.IsChecked == true;
        _ = _vm.LoadPromptsAsync();
    }

    private void OnResetFiltersClicked(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        SearchBox.Text = string.Empty;
        SharedOnlyToggle.IsChecked = false;
        FavoritesToggle.IsChecked = false;
        ProjectTypeFilterCombo.SelectedIndex = 0;
        _suppressUiEvents = false;
        _vm.ResetFilters();
    }

    private async void OnPromptSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (PromptsListView.SelectedItem is ListViewItem { Tag: PromptItem item })
        {
            await _vm.SelectPromptAsync(item);
        }
    }

    private void OnEditorProjectTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        PushEditorFieldsToVm();
    }

    private void OnEditorFieldChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        PushEditorFieldsToVm();
    }

    private void PushEditorFieldsToVm()
    {
        var ptype = EditorProjectTypeCombo.SelectedItem is ComboBoxItem { Tag: string pt } ? pt : PromptProjectTypes.All;
        _vm.UpdateEditorFields(
            TitleBox.Text,
            CategoryBox.Text,
            ptype,
            EditorSharedToggle.IsChecked == true,
            TagsBox.Text,
            DescriptionBox.Text,
            ContentEditorBox.Text,
            FavoriteButton.IsChecked == true);
    }

    private async void OnModeSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var isEdit = sender.SelectedItem == TabEditItem;
        var isPreview = sender.SelectedItem == TabPreviewItem;
        var isVersions = sender.SelectedItem == TabVersionsItem;

        ContentEditorBox.Visibility = isEdit ? Visibility.Visible : Visibility.Collapsed;
        PreviewPanel.Visibility = isPreview ? Visibility.Visible : Visibility.Collapsed;
        VersionsPanel.Visibility = isVersions ? Visibility.Visible : Visibility.Collapsed;

        if (isPreview)
        {
            await PreviewWebViewHost.AttachAsync(_webViewHost);
            await _webViewHost.RenderMarkdownAsync(_vm.RenderedPreview);
        }
        else
        {
            PreviewWebViewHost.Detach();
        }
    }

    private async void OnNewPromptClicked(object sender, RoutedEventArgs e) => await _vm.CreateNewPromptAsync();

    private async void OnImportPromptClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".md");
        picker.FileTypeFilter.Add(".txt");
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0) return;

        var items = new List<(string Title, string Content)>(files.Count);
        foreach (var file in files)
        {
            var content = await File.ReadAllTextAsync(file.Path);
            items.Add((Path.GetFileNameWithoutExtension(file.Name), content));
        }

        await _vm.ImportPromptsBatchAsync(items);
    }

    private async void OnSaveClicked(object sender, RoutedEventArgs e) => await _vm.SaveSelectedPromptAsync();

    private void OnCopyRenderedClicked(object sender, RoutedEventArgs e) => CopyRenderedToClipboard();

    private void CopyRenderedToClipboard()
    {
        var pkg = new DataPackage();
        pkg.SetText(_vm.RenderedPreview);
        Clipboard.SetContent(pkg);
        _toast.Show(_loc.GetString("Nav_Prompts"), _loc.GetString("Prompts_CopiedToast"), ToastSeverity.Success);
    }

    private async void OnDuplicateClicked(object sender, RoutedEventArgs e) => await _vm.DuplicateSelectedPromptAsync();

    private async void OnDeleteClicked(object sender, RoutedEventArgs e) => await _vm.DeleteSelectedPromptAsync();

    private async void OnExportSharedPackClicked(object sender, RoutedEventArgs e)
    {
        var json = await _vm.BuildSharedPackJsonAsync();
        if (string.IsNullOrWhiteSpace(json)) return;

        var picker = new FileSavePicker
        {
            SuggestedFileName = $"promptforge-shared-prompts-{_vm.SelectedProjectTypeFilter.ToLowerInvariant()}"
        };
        picker.FileTypeChoices.Add("JSON Pack", new[] { ".json" });
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        await File.WriteAllTextAsync(file.Path, json);
        _toast.Show(_loc.GetString("Nav_Prompts"), _loc.GetString("Prompts_SharedPackExportedToast"), ToastSeverity.Success);
    }

    private async void OnImportSharedPackClicked(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        InitializeWithWindow.Initialize(picker, _appState.MainWindowHandle);
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        var json = await File.ReadAllTextAsync(file.Path);
        await _vm.ImportSharedPackJsonAsync(json);
    }
}
