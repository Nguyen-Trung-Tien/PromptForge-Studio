using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Controls;
using PromptForge.App.Services;
using PromptForge.App.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace PromptForge.App.Pages;

public sealed partial class SettingsDiagnosticsPage : Page
{
    private readonly SettingsDiagnosticsViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly ToastService _toast;

    private bool _suppressSelection;

    public SettingsDiagnosticsViewModel ViewModel => _vm;

    public SettingsDiagnosticsPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<SettingsDiagnosticsViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _toast = sp.GetRequiredService<ToastService>();

        foreach (var t in new[] { "Dark", "Light", "System" }) ThemeComboBox.Items.Add(t);
        foreach (var l in new[] { "vi-VN", "en-US" }) LanguageComboBox.Items.Add(l);
        foreach (var lvl in new[] { "ALL", "ERROR", "WARNING", "INFO" }) LogLevelCombo.Items.Add(lvl);
        LogLevelCombo.SelectedIndex = 0;

        SettingsErrorPanel.RetryRequested += async (_, _) => await _vm.RefreshAsync();
        UpdateProgressBanner.CancelRequested += (_, _) => _vm.CancelUpdateDownload();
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
        LogsListHost.Children.Clear();
        BackupsListHost.Children.Clear();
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
        SettingsTitleText.Text = _loc.GetString("Settings_Title");
        AboutAppNameText.Text = _loc.GetString("App_Title");
        AboutVersionText.Text = $"v{KnowledgeHubViewModel.CurrentAppVersion} • .NET 10 LTS • WinUI 3 Unpackaged (x64)";
        UpdateVersionBadge.Text = $"v{KnowledgeHubViewModel.CurrentAppVersion}";
        UpdatesSectionTitle.Text = _loc.GetString("Settings_UpdatesSection");
        CustomUpdateUrlExpander.Header = _loc.GetString("Update_CustomUrlHeader");
        UpdateManifestUrlBox.PlaceholderText = _loc.GetString("Update_ManifestUrlPlaceholder");
        CheckUpdateBtn.Label = _loc.GetString("Update_CheckNow");
        DownloadApplyUpdateBtn.Label = _vm.ReadyUpdateDownload is not null
            ? _loc.GetString("Update_RestartToInstall")
            : _loc.GetString("Update_DownloadAndInstall");

        _suppressSelection = true;
        try
        {
            UpdateModeCombo.Items.Clear();
            UpdateModeCombo.Items.Add(_loc.GetString("Update_ModeAutoDownload"));
            UpdateModeCombo.Items.Add(_loc.GetString("Update_ModeAutoCheck"));
            UpdateModeCombo.Items.Add(_loc.GetString("Update_ModeManual"));
            UpdateModeCombo.SelectedIndex = _vm.UpdateMode switch
            {
                "AutoCheckOnly" => 1,
                "ManualOnly" => 2,
                _ => 0
            };
        }
        finally
        {
            _suppressSelection = false;
        }

        VaultSectionTitle.Text = _loc.GetString("Settings_VaultSection");
        OpenAiLabel.Text = _loc.GetString("Settings_LabelOpenAi");
        GeminiLabel.Text = _loc.GetString("Settings_LabelGemini");
        GitHubLabel.Text = _loc.GetString("Settings_LabelGitHub");
        OllamaLabel.Text = _loc.GetString("Settings_LabelOllama");
        OllamaEndpointBox.PlaceholderText = _loc.GetString("Settings_OllamaEndpointPlaceholder");
        OllamaModelBox.PlaceholderText = _loc.GetString("Settings_OllamaModelPlaceholder");
        PackRegistryUrlBox.PlaceholderText = _loc.GetString("Settings_PackRegistryPlaceholder");

        var saveKey = _loc.GetString("Settings_SaveKey");
        var clearKey = _loc.GetString("Settings_ClearKey");
        var testConn = _loc.GetString("Settings_TestConnection");

        SaveOpenAiBtn.Content = saveKey;
        SaveGeminiBtn.Content = saveKey;
        SaveGitHubBtn.Content = saveKey;
        ClearOpenAiBtn.Content = clearKey;
        ClearGeminiBtn.Content = clearKey;
        ClearGitHubBtn.Content = clearKey;
        TestOpenAiBtn.Content = testConn;
        TestGeminiBtn.Content = testConn;
        TestOllamaBtn.Label = testConn;

        RegistryThemeTitle.Text = _loc.GetString("Settings_RegistryThemeSection");
        SavePrefsButton.Content = _loc.GetString("Action_Save");
        BackupsSectionTitle.Text = _loc.GetString("Settings_BackupsSection");
        BackupsEmptyText.Text = _loc.GetString("Settings_EmptyBackups");
        CreateBackupBtn.Content = _loc.GetString("Settings_CreateBackup");
        OpenBackupFolderBtn.Content = _loc.GetString("Settings_OpenBackupFolder");
        DiagnosticsSectionTitle.Text = _loc.GetString("Settings_DiagnosticsSection");
        CopyLogsBtn.Content = _loc.GetString("Settings_CopyLogs");
        ExportBundleBtn.Content = _loc.GetString("Settings_ExportBundle");
        LogsEmptyText.Text = _loc.GetString("Settings_EmptyLogs");
        LogsFilteredEmptyText.Text = _loc.GetString("Projects_FilteredEmptyTitle");
        LogsResetFilterBtn.Content = _loc.GetString("Action_ResetFilters");
        LogsPaginationBar.ApplyLocalizedLabels(_loc);
    }

    private void RenderAll()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        PopulatedPanel.Visibility = _vm.IsLoading ? Visibility.Collapsed : Visibility.Visible;
        if (_vm.IsLoading)
        {
            return;
        }

        if (_vm.FatalError is not null) SettingsErrorPanel.ShowError(_vm.FatalError, _loc);
        else SettingsErrorPanel.Clear();

        var configured = _loc.GetString("Settings_Configured");
        var notSet = _loc.GetString("Settings_NotSet");

        OpenAiStatusBadge.Text = _vm.HasOpenAiKey ? configured : notSet;
        OpenAiStatusBadge.Tone = _vm.HasOpenAiKey ? BadgeTone.Success : BadgeTone.Neutral;
        GeminiStatusBadge.Text = _vm.HasGeminiKey ? configured : notSet;
        GeminiStatusBadge.Tone = _vm.HasGeminiKey ? BadgeTone.Success : BadgeTone.Neutral;
        GitHubStatusBadge.Text = _vm.HasGitHubToken ? configured : notSet;
        GitHubStatusBadge.Tone = _vm.HasGitHubToken ? BadgeTone.Success : BadgeTone.Neutral;

        TestOllamaBtn.IsLoading = _vm.IsTestingConnection;
        CheckUpdateBtn.IsLoading = _vm.IsCheckingUpdate;
        DownloadApplyUpdateBtn.IsLoading = _vm.IsDownloadingUpdate;
        DownloadApplyUpdateBtn.Label = _vm.ReadyUpdateDownload is not null
            ? _loc.GetString("Update_RestartToInstall")
            : _loc.GetString("Update_DownloadAndInstall");
        DownloadApplyUpdateBtn.Visibility = _vm.AvailableUpdateManifest is not null || _vm.ReadyUpdateDownload is not null
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_vm.IsDownloadingUpdate)
        {
            UpdateProgressBanner.Show(_vm.UpdateDownloadStatusText, _vm.UpdateDownloadPercent, _loc.GetString("Action_Cancel"));
        }
        else
        {
            UpdateProgressBanner.Hide();
        }

        UpdateStatusText.Text = _vm.UpdateStatusMessage;
        UpdateChangelogHost.Children.Clear();
        if (_vm.AvailableUpdateManifest?.Changelog is { } cl)
        {
            var items = _loc.CurrentLanguage.StartsWith("vi", StringComparison.OrdinalIgnoreCase)
                ? (cl.Vi.Count > 0 ? cl.Vi : cl.En)
                : (cl.En.Count > 0 ? cl.En : cl.Vi);
            foreach (var line in items)
            {
                UpdateChangelogHost.Children.Add(new TextBlock
                {
                    Text = $"• {line}",
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                });
            }
        }

        _suppressSelection = true;
        try
        {
            if (string.IsNullOrEmpty(OllamaEndpointBox.Text)) OllamaEndpointBox.Text = _vm.OllamaEndpoint;
            if (string.IsNullOrEmpty(OllamaModelBox.Text)) OllamaModelBox.Text = _vm.OllamaModel;
            if (string.IsNullOrEmpty(PackRegistryUrlBox.Text)) PackRegistryUrlBox.Text = _vm.PackRegistryUrl;
            if (string.IsNullOrEmpty(UpdateManifestUrlBox.Text)) UpdateManifestUrlBox.Text = _vm.UpdateManifestUrl;
            ThemeComboBox.SelectedItem = _vm.SelectedTheme;
            LanguageComboBox.SelectedItem = _vm.SelectedLanguage;
            UpdateModeCombo.SelectedIndex = _vm.UpdateMode switch
            {
                "AutoCheckOnly" => 1,
                "ManualOnly" => 2,
                _ => 0
            };
        }
        finally
        {
            _suppressSelection = false;
        }

        BackupsEmptyText.Visibility = _vm.IsBackupsEmpty ? Visibility.Visible : Visibility.Collapsed;
        BackupsListHost.Children.Clear();
        foreach (var b in _vm.Backups)
        {
            var sizeKb = Math.Max(1, b.SizeBytes / 1024);
            BackupsListHost.Children.Add(new TextBlock
            {
                Text = $"{b.FileName} — {sizeKb} KB — {b.CreatedAtUtc:yyyy-MM-dd HH:mm:ss} UTC",
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Code"),
                FontSize = 12
            });
        }

        LogsEmptyText.Visibility = _vm.IsLogsEmpty ? Visibility.Visible : Visibility.Collapsed;
        LogsFilteredEmptyPanel.Visibility = !_vm.IsLogsEmpty && _vm.IsLogsFilteredEmpty ? Visibility.Visible : Visibility.Collapsed;
        CopyLogsBtn.IsEnabled = _vm.FilteredLogs.Count > 0;
        LogsListHost.Children.Clear();
        foreach (var log in LogsPaginationBar.Slice(_vm.FilteredLogs))
        {
            var captured = log;
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = captured.RawLine,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Code"),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var actionsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var copyLineLabel = _loc.GetString("Settings_CopyLogLine");
            var copyLineBtn = new Button
            {
                Content = new FontIcon { Glyph = "\uE8C8", FontSize = 12 },
                Padding = new Thickness(6, 4, 6, 4)
            };
            ToolTipService.SetToolTip(copyLineBtn, copyLineLabel);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(copyLineBtn, copyLineLabel);
            copyLineBtn.Click += (_, _) =>
            {
                var pkg = new DataPackage();
                pkg.SetText(captured.RawLine);
                Clipboard.SetContent(pkg);
                _toast.Show(
                    _loc.GetString("Settings_DiagnosticsSection"),
                    string.Format(_loc.GetString("Settings_LogsCopiedToast"), 1),
                    ToastSeverity.Info);
            };
            actionsPanel.Children.Add(copyLineBtn);

            if (!string.IsNullOrEmpty(captured.CorrelationId))
            {
                var copyBtn = new Button { Content = _loc.GetString("Action_CopyCorrelationId"), FontSize = 11 };
                copyBtn.Click += (_, _) =>
                {
                    var pkg = new DataPackage();
                    pkg.SetText(captured.CorrelationId);
                    Clipboard.SetContent(pkg);
                    _toast.Show("CorrelationId", captured.CorrelationId, ToastSeverity.Info);
                };
                actionsPanel.Children.Add(copyBtn);
            }

            Grid.SetColumn(actionsPanel, 1);
            row.Children.Add(actionsPanel);

            LogsListHost.Children.Add(row);
        }
    }

    private async void OnSaveOpenAiClicked(object sender, RoutedEventArgs e)
    {
        await _vm.SaveSecretAsync("openai_api_key", OpenAiKeyBox.Password);
        OpenAiKeyBox.Password = string.Empty;
    }

    private async void OnSaveGeminiClicked(object sender, RoutedEventArgs e)
    {
        await _vm.SaveSecretAsync("gemini_api_key", GeminiKeyBox.Password);
        GeminiKeyBox.Password = string.Empty;
    }

    private async void OnSaveGitHubClicked(object sender, RoutedEventArgs e)
    {
        await _vm.SaveSecretAsync("github_token", GitHubKeyBox.Password);
        GitHubKeyBox.Password = string.Empty;
    }

    private async void OnClearOpenAiClicked(object sender, RoutedEventArgs e) => await _vm.ClearSecretAsync("openai_api_key");
    private async void OnClearGeminiClicked(object sender, RoutedEventArgs e) => await _vm.ClearSecretAsync("gemini_api_key");
    private async void OnClearGitHubClicked(object sender, RoutedEventArgs e) => await _vm.ClearSecretAsync("github_token");

    private async void OnTestOpenAiClicked(object sender, RoutedEventArgs e) => await _vm.TestLlmConnectionAsync("openai");
    private async void OnTestGeminiClicked(object sender, RoutedEventArgs e) => await _vm.TestLlmConnectionAsync("gemini");

    private async void OnTestOllamaClicked(object sender, RoutedEventArgs e)
    {
        _vm.OllamaEndpoint = OllamaEndpointBox.Text;
        _vm.OllamaModel = OllamaModelBox.Text;
        await _vm.TestLlmConnectionAsync("ollama-compatible");
    }

    private async void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || ThemeComboBox.SelectedItem is not string t) return;
        _vm.SelectedTheme = t;
        await _vm.SavePreferencesAsync();
    }

    private async void OnLanguageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || LanguageComboBox.SelectedItem is not string l) return;
        _vm.SelectedLanguage = l;
        await _vm.SavePreferencesAsync();
    }

    private async void OnSavePreferencesClicked(object sender, RoutedEventArgs e)
    {
        _vm.PackRegistryUrl = PackRegistryUrlBox.Text;
        _vm.OllamaEndpoint = OllamaEndpointBox.Text;
        _vm.OllamaModel = OllamaModelBox.Text;
        _vm.UpdateManifestUrl = UpdateManifestUrlBox.Text;
        await _vm.SavePreferencesAsync();
    }

    private async void OnUpdateModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || UpdateModeCombo.SelectedIndex < 0) return;
        _vm.UpdateMode = UpdateModeCombo.SelectedIndex switch
        {
            1 => "AutoCheckOnly",
            2 => "ManualOnly",
            _ => "AutoDownloadAndNotify"
        };
        _vm.UpdateManifestUrl = UpdateManifestUrlBox.Text;
        await _vm.SavePreferencesAsync();
    }

    private async void OnCheckUpdatesClicked(object sender, RoutedEventArgs e)
    {
        _vm.UpdateManifestUrl = UpdateManifestUrlBox.Text;
        await _vm.CheckForUpdatesAsync();
    }

    private async void OnDownloadApplyUpdateClicked(object sender, RoutedEventArgs e)
    {
        await _vm.DownloadOrApplyUpdateAsync();
    }

    private async void OnCreateBackupClicked(object sender, RoutedEventArgs e) => await _vm.CreateManualBackupAsync();
    private void OnOpenBackupFolderClicked(object sender, RoutedEventArgs e) => _vm.OpenBackupFolder();

    private void OnLogLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LogLevelCombo.SelectedItem is string lvl)
        {
            _vm.ApplyLogFilter(lvl);
            LogsPaginationBar.Reset();
            RenderAll();
        }
    }

    private void OnLogsPageChanged(object sender, PaginationChangedEventArgs e)
    {
        RenderAll();
    }

    private void OnLogsResetFilterClicked(object sender, RoutedEventArgs e)
    {
        LogLevelCombo.SelectedIndex = 0;
    }

    private void OnCopyLogsClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.FilteredLogs.Count == 0)
        {
            return;
        }

        var text = string.Join(Environment.NewLine, _vm.FilteredLogs.Select(l => l.RawLine));
        var pkg = new DataPackage();
        pkg.SetText(text);
        Clipboard.SetContent(pkg);
        _toast.Show(
            _loc.GetString("Settings_DiagnosticsSection"),
            string.Format(_loc.GetString("Settings_LogsCopiedToast"), _vm.FilteredLogs.Count),
            ToastSeverity.Success);
    }

    private async void OnExportBundleClicked(object sender, RoutedEventArgs e)
    {
        var dpi = (int)Math.Round((XamlRoot?.RasterizationScale ?? 1.0) * 100);
        await _vm.ExportDiagnosticBundleAsync(dpi);
    }
}
