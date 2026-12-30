using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using PromptForge.Domain.Models;
using Windows.ApplicationModel.DataTransfer;

namespace PromptForge.App.Pages;

public sealed partial class TaskWorkflowPage : Page, IShortcutCapablePage
{
    private readonly TaskWorkflowViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly ToastService _toast;
    private readonly WebView2HostService _webViewHost;
    private bool _suppressUiEvents;

    public TaskWorkflowPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<TaskWorkflowViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _toast = sp.GetRequiredService<ToastService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();

        _vm.AssetsLoaded += (_, _) => DispatcherQueue.TryEnqueue(SyncAllUi);
        _vm.StepsChanged += (_, _) => DispatcherQueue.TryEnqueue(RebuildStepsUi);
        _vm.CompiledUpdated += (_, _) => DispatcherQueue.TryEnqueue(UpdatePreviewAndStats);
        _loc.LanguageChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyLocalization);
        WorkflowErrorPanel.RetryRequested += (_, _) => _ = _vm.RefreshAsync();

        ApplyLocalization();
    }

    public INavigationGuard? NavigationGuard => null;

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await _vm.ActivateAsync();
        if (RawModeToggle.IsChecked != true)
        {
            await WorkflowPreviewWebViewHost.AttachAsync(_webViewHost);
            await _webViewHost.RenderMarkdownAsync(_vm.CompiledMarkdown);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        WorkflowPreviewWebViewHost.Detach();
        _vm.Deactivate();
    }

    public Task HandleSaveShortcutAsync() => _vm.SaveAsPromptAsync();

    public Task HandleCopyPrimaryShortcutAsync()
    {
        CopyText(_vm.CompiledMarkdown, _loc.GetString("Workflow_CopiedFullToast"));
        return Task.CompletedTask;
    }

    public Task HandleExportShortcutAsync() => Task.CompletedTask;
    public Task HandleRefreshShortcutAsync() => _vm.RefreshAsync();

    private void ApplyLocalization()
    {
        PageTitleText.Text = _loc.GetString("Workflow_Title");
        BriefSectionTitle.Text = _loc.GetString("Workflow_BriefSection");
        TaskTitleBox.PlaceholderText = _loc.GetString("Workflow_TaskTitlePlaceholder");
        TargetScopeBox.PlaceholderText = _loc.GetString("Workflow_TargetScopePlaceholder");
        ConstraintsBox.PlaceholderText = _loc.GetString("Workflow_ConstraintsPlaceholder");
        AcceptanceBox.PlaceholderText = _loc.GetString("Workflow_AcceptancePlaceholder");

        AttachAssetsExpander.Header = _loc.GetString("Workflow_AttachSection");
        AttachRulesHeader.Text = _loc.GetString("Nav_Rules");
        AttachSkillsHeader.Text = _loc.GetString("Nav_Skills");
        StepsSectionTitle.Text = _loc.GetString("Workflow_StepsSection");
        AddStepButton.Content = _loc.GetString("Workflow_AddStepBtn");

        PreviewHeaderText.Text = _loc.GetString("Workflow_PreviewHeader");
        RawModeToggle.Content = _loc.GetString("Studio_PreviewRaw");
        SaveToPromptsButton.Content = _loc.GetString("Workflow_SaveToPromptsBtn");
        CopyFullButton.Content = _loc.GetString("Workflow_CopyFullBtn");

        RebuildPresetsCombo();
        UpdateStatsText();
    }

    private void RebuildPresetsCombo()
    {
        _suppressUiEvents = true;
        try
        {
            PresetComboBox.Items.Clear();
            PresetComboBox.Items.Add(new ComboBoxItem { Tag = TaskWorkflowTypes.Feature, Content = _loc.GetString("Workflow_PresetFeature") });
            PresetComboBox.Items.Add(new ComboBoxItem { Tag = TaskWorkflowTypes.Bugfix, Content = _loc.GetString("Workflow_PresetBugfix") });
            PresetComboBox.Items.Add(new ComboBoxItem { Tag = TaskWorkflowTypes.Refactor, Content = _loc.GetString("Workflow_PresetRefactor") });
            PresetComboBox.Items.Add(new ComboBoxItem { Tag = TaskWorkflowTypes.Audit, Content = _loc.GetString("Workflow_PresetAudit") });
            PresetComboBox.SelectedIndex = _vm.TaskType switch
            {
                TaskWorkflowTypes.Bugfix => 1,
                TaskWorkflowTypes.Refactor => 2,
                TaskWorkflowTypes.Audit => 3,
                _ => 0
            };
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void SyncAllUi()
    {
        if (_vm.Error is not null) WorkflowErrorPanel.ShowError(_vm.Error, _loc);
        else WorkflowErrorPanel.Clear();

        _suppressUiEvents = true;
        try
        {
            TaskTitleBox.Text = _vm.TaskTitle;
            TargetScopeBox.Text = _vm.TargetScope;
            ConstraintsBox.Text = _vm.Constraints;
            AcceptanceBox.Text = _vm.AcceptanceCriteria;
        }
        finally
        {
            _suppressUiEvents = false;
        }

        RebuildAssetsCheckboxes();
        RebuildStepsUi();
        UpdatePreviewAndStats();
    }

    private void RebuildAssetsCheckboxes()
    {
        RulesCheckHost.Children.Clear();
        foreach (var item in _vm.AvailableRules)
        {
            var r = item.Rule;
            var cb = new CheckBox
            {
                Content = $"{r.FileName} — {r.Title}",
                IsChecked = item.IsSelected,
                FontSize = 12
            };
            cb.Checked += (_, _) => _vm.SetRuleSelected(r.Id, true);
            cb.Unchecked += (_, _) => _vm.SetRuleSelected(r.Id, false);
            RulesCheckHost.Children.Add(cb);
        }

        SkillsCheckHost.Children.Clear();
        foreach (var item in _vm.AvailableSkills)
        {
            var s = item.Skill;
            var cb = new CheckBox
            {
                Content = $"{s.Slug} — {s.Name}",
                IsChecked = item.IsSelected,
                FontSize = 12
            };
            cb.Checked += (_, _) => _vm.SetSkillSelected(s.Id, true);
            cb.Unchecked += (_, _) => _vm.SetSkillSelected(s.Id, false);
            SkillsCheckHost.Children.Add(cb);
        }
    }

    private void RebuildStepsUi()
    {
        StepsListHost.Children.Clear();
        var cardBg = Microsoft.UI.Xaml.Application.Current.Resources["AppSurface2Brush"] as Brush;
        var borderBrush = Microsoft.UI.Xaml.Application.Current.Resources["AppBorderBrush"] as Brush;

        for (var i = 0; i < _vm.Steps.Count; i++)
        {
            var step = _vm.Steps[i];
            var stepId = step.Id;

            var card = new Border
            {
                Background = cardBg,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12)
            };

            var stack = new StackPanel { Spacing = 8 };

            // Header row: CheckBox + Title + Up/Down/Copy/Delete
            var header = new Grid { ColumnSpacing = 6 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var enabledCheck = new CheckBox { IsChecked = step.IsEnabled, MinWidth = 28 };
            var titleBox = new TextBox { Text = step.Title, FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
            var instrBox = new TextBox
            {
                Text = step.Instruction,
                PlaceholderText = _loc.GetString("Workflow_StepInstructionPlaceholder"),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            };
            var outputBox = new TextBox
            {
                Text = step.ExpectedOutput,
                PlaceholderText = _loc.GetString("Workflow_StepOutputPlaceholder"),
                FontSize = 12
            };

            void PushStepUpdate() =>
                _vm.UpdateStep(stepId, titleBox.Text, instrBox.Text, outputBox.Text, enabledCheck.IsChecked == true);

            enabledCheck.Checked += (_, _) => PushStepUpdate();
            enabledCheck.Unchecked += (_, _) => PushStepUpdate();
            titleBox.TextChanged += (_, _) => PushStepUpdate();
            instrBox.TextChanged += (_, _) => PushStepUpdate();
            outputBox.TextChanged += (_, _) => PushStepUpdate();

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var upBtn = new Button { Content = new FontIcon { Glyph = "\uE70E", FontSize = 11 }, Padding = new Thickness(6, 4, 6, 4), IsEnabled = i > 0 };
            upBtn.Click += (_, _) => _vm.MoveStep(stepId, -1);

            var downBtn = new Button { Content = new FontIcon { Glyph = "\uE70D", FontSize = 11 }, Padding = new Thickness(6, 4, 6, 4), IsEnabled = i < _vm.Steps.Count - 1 };
            downBtn.Click += (_, _) => _vm.MoveStep(stepId, +1);

            var copyStepBtn = new Button { Content = new FontIcon { Glyph = "\uE8C8", FontSize = 11 }, Padding = new Thickness(6, 4, 6, 4) };
            copyStepBtn.Click += (_, _) =>
            {
                var current = _vm.Steps.FirstOrDefault(s => s.Id == stepId);
                if (current is not null)
                {
                    CopyText(_vm.CompileSingleStep(current), string.Format(_loc.GetString("Workflow_CopiedStepToast"), current.Order));
                }
            };

            var delBtn = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 11 }, Padding = new Thickness(6, 4, 6, 4) };
            delBtn.Click += (_, _) => _vm.RemoveStep(stepId);

            actions.Children.Add(upBtn);
            actions.Children.Add(downBtn);
            actions.Children.Add(copyStepBtn);
            actions.Children.Add(delBtn);

            Grid.SetColumn(enabledCheck, 0);
            Grid.SetColumn(titleBox, 1);
            Grid.SetColumn(actions, 2);
            header.Children.Add(enabledCheck);
            header.Children.Add(titleBox);
            header.Children.Add(actions);

            stack.Children.Add(header);
            stack.Children.Add(instrBox);
            stack.Children.Add(outputBox);
            card.Child = stack;
            StepsListHost.Children.Add(card);
        }
    }

    private void UpdatePreviewAndStats()
    {
        RawPreviewText.Text = _vm.CompiledMarkdown;
        if (RawModeToggle.IsChecked != true)
        {
            _ = _webViewHost.RenderMarkdownAsync(_vm.CompiledMarkdown);
        }

        UpdateStatsText();
    }

    private void UpdateStatsText()
    {
        WorkflowStatsText.Text = string.Format(
            _loc.GetString("Workflow_StatsFormat"),
            _vm.ActiveStepsCount,
            _vm.SelectedRulesCount,
            _vm.SelectedSkillsCount);
        TokenCountText.Text = $"{_vm.TokenCount} tokens (o200k)";
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (PresetComboBox.SelectedItem is ComboBoxItem { Tag: string taskType })
        {
            _vm.LoadPreset(taskType);
        }
    }

    private void OnBriefChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _vm.UpdateBrief(TaskTitleBox.Text, TargetScopeBox.Text, ConstraintsBox.Text, AcceptanceBox.Text);
    }

    private void OnAddStepClicked(object sender, RoutedEventArgs e) => _vm.AddStep();

    private async void OnRawModeToggled(object sender, RoutedEventArgs e)
    {
        var isRaw = RawModeToggle.IsChecked == true;
        RawPreviewScroll.Visibility = isRaw ? Visibility.Visible : Visibility.Collapsed;
        WorkflowPreviewWebViewHost.Visibility = isRaw ? Visibility.Collapsed : Visibility.Visible;

        if (isRaw)
        {
            WorkflowPreviewWebViewHost.Detach();
        }
        else
        {
            await WorkflowPreviewWebViewHost.AttachAsync(_webViewHost);
            await _webViewHost.RenderMarkdownAsync(_vm.CompiledMarkdown);
        }
    }

    private async void OnSaveToPromptsClicked(object sender, RoutedEventArgs e) =>
        await _vm.SaveAsPromptAsync();

    private void OnCopyFullClicked(object sender, RoutedEventArgs e) =>
        CopyText(_vm.CompiledMarkdown, _loc.GetString("Workflow_CopiedFullToast"));

    private void CopyText(string text, string toastMsg)
    {
        var pkg = new DataPackage();
        pkg.SetText(text);
        Clipboard.SetContent(pkg);
        _toast.Show(_loc.GetString("Nav_TaskWorkflow"), toastMsg, ToastSeverity.Success);
    }
}
