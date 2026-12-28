using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PromptForge.App.Controls;
using PromptForge.App.Dialogs;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Models;
using PromptForge.App.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace PromptForge.App.Pages;

public sealed partial class PromptStudioPage : Page
{
    private readonly PromptStudioViewModel _vm;
    private readonly ILocalizationService _loc;
    private readonly WebView2HostService _webViewHost;
    private readonly ToastService _toast;
    private readonly DialogService _dialogs;
    private readonly ThemeAdvisorDialog _themeAdvisor;
    private readonly ExportDiffConfirmDialog _exportDialog;
    private readonly AppStateService _appState;

    private bool _webViewAttached;

    public PromptStudioViewModel ViewModel => _vm;

    public PromptStudioPage()
    {
        InitializeComponent();
        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        _vm = sp.GetRequiredService<PromptStudioViewModel>();
        _loc = sp.GetRequiredService<ILocalizationService>();
        _webViewHost = sp.GetRequiredService<WebView2HostService>();
        _toast = sp.GetRequiredService<ToastService>();
        _dialogs = sp.GetRequiredService<DialogService>();
        _themeAdvisor = sp.GetRequiredService<ThemeAdvisorDialog>();
        _exportDialog = sp.GetRequiredService<ExportDiffConfirmDialog>();
        _appState = sp.GetRequiredService<AppStateService>();

        _vm.SetUiDispatcher(action => DispatcherQueue.TryEnqueue(() => action()));

        TokenizerComboBox.Items.Add("o200k_base");
        TokenizerComboBox.Items.Add("cl100k_base");
        TokenizerComboBox.SelectedIndex = 0;

        StudioErrorPanel.RetryRequested += async (_, _) => await _vm.RefreshAsync();
        ActualThemeChanged += (_, _) => RebuildPhaseTabsAndStatus();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _loc.LanguageChanged += OnLanguageChanged;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.WizardSchemaLoaded += OnWizardSchemaLoaded;
        _vm.PreviewContentUpdated += OnPreviewContentUpdated;

        ApplyLocalizedLabels();
        _webViewAttached = await MarkdownWebViewHost.AttachAsync(_webViewHost);
        await _vm.ActivateAsync();
        SyncUiStates();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _loc.LanguageChanged -= OnLanguageChanged;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.WizardSchemaLoaded -= OnWizardSchemaLoaded;
        _vm.PreviewContentUpdated -= OnPreviewContentUpdated;

        MarkdownWebViewHost.Detach();
        _webViewAttached = false;
        _vm.Deactivate();
    }

    public async Task CopyActivePhaseAsync()
    {
        if (string.IsNullOrEmpty(_vm.ActivePhaseMarkdown))
        {
            return;
        }

        var pkg = new DataPackage();
        pkg.SetText(_vm.ActivePhaseMarkdown);
        Clipboard.SetContent(pkg);
        _toast.Show(_loc.GetString("Studio_Title"), _loc.GetString("Studio_CopiedToast"), ToastSeverity.Success);
        await Task.CompletedTask;
    }

    public Task SaveSnapshotAsync() => _vm.SaveSnapshotAsync();

    public async Task OpenExportBridgeAsync()
    {
        if (_vm.IsExportLocked || _vm.LatestBundle is null || XamlRoot is null)
        {
            return;
        }

        await _exportDialog.ShowAsync(XamlRoot, _vm.LatestBundle, _vm.CurrentProject?.LocalRepoPath);
        // Re-attach WebView2 after ExportDiffConfirmDialog releases it
        if (!_vm.IsRawMarkdownMode)
        {
            _webViewAttached = await MarkdownWebViewHost.AttachAsync(_webViewHost);
            await _webViewHost.RenderMarkdownAsync(_vm.ActivePhaseMarkdown);
        }
    }

    private void OnLanguageChanged(object? sender, string lang)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyLocalizedLabels();
            RebuildWizardForm();
            RebuildPhaseTabsAndStatus();
        });
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            SyncUiStates();
            if (e.PropertyName is nameof(PromptStudioViewModel.TotalTokens) or nameof(PromptStudioViewModel.ActivePhaseTokens) or nameof(PromptStudioViewModel.LastCompileMs))
            {
                RebuildPhaseTabsAndStatus();
            }
        });
    }

    private void OnWizardSchemaLoaded(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(RebuildWizardForm);
    }

    private void OnPreviewContentUpdated(object? sender, string markdown)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            RawMarkdownText.Text = markdown;
            if (!_vm.IsRawMarkdownMode && _webViewAttached)
            {
                await _webViewHost.RenderMarkdownAsync(markdown);
            }

            RebuildPhaseTabsAndStatus();
        });
    }

    private void ApplyLocalizedLabels()
    {
        WizardHeaderText.Text = _loc.GetString("Studio_WizardHeader");
        ThemeAdvisorButton.Content = _loc.GetString("Studio_ThemeAdvisorBtn");
        ScanRepoButton.Content = _loc.GetString("Studio_ScanRepoBtn");
        AlertsHeaderText.Text = _loc.GetString("Studio_AlertsHeader");
        RawModeToggle.Content = _vm.IsRawMarkdownMode
            ? _loc.GetString("Studio_PreviewRendered")
            : _loc.GetString("Studio_PreviewRaw");
        CopyPhaseButton.Content = _loc.GetString("Studio_CopyPhase");
        SaveSnapshotButton.Label = _loc.GetString("Studio_SaveSnapshot");
        ExportBridgeButton.Content = _loc.GetString("Studio_ExportBridge");
        EmptyTitleText.Text = _loc.GetString("Studio_EmptyTitle");
        EmptyDescText.Text = _loc.GetString("Studio_EmptyDesc");
        EmptyCreateButton.Content = _loc.GetString("Studio_CreateProjectCta");
    }

    private void SyncUiStates()
    {
        LoadingSkeletonPanel.Visibility = _vm.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = !_vm.IsLoading && _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        PopulatedGrid.Visibility = !_vm.IsLoading && !_vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;

        SaveSnapshotButton.IsLoading = _vm.IsSavingSnapshot;
        ExportBridgeButton.IsEnabled = !_vm.IsExportLocked && _vm.LatestBundle is not null;

        ExportLockInfoBar.IsOpen = _vm.IsExportLocked;
        ExportLockInfoBar.Title = _loc.GetString("Studio_RuleConflictBlocked");
        ExportLockInfoBar.Message = _vm.ExportLockReason;

        if (_vm.FatalError is not null)
        {
            StudioErrorPanel.ShowError(_vm.FatalError, _loc);
        }
        else
        {
            StudioErrorPanel.Clear();
        }
    }

    private void RebuildWizardForm()
    {
        WizardFormHost.Children.Clear();
        var manifest = _vm.ActiveManifest;
        if (manifest is null)
        {
            return;
        }

        var currentPlatform = _vm.GetWizardValue("platform", "DESKTOP_NATIVE");
        var radarMap = _vm.RadarItems.ToDictionary(r => r.StackKey, StringComparer.OrdinalIgnoreCase);

        foreach (var step in manifest.WizardSteps)
        {
            var stepCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12)
            };
            void ApplyCardTheme(Border card)
            {
                if (ThemeBrushResolver.TryGetBrush(this, "AppSurface2Brush", out var bg) && bg is not null)
                    card.Background = bg;
                if (ThemeBrushResolver.TryGetBrush(this, "AppBorderBrush", out var brd) && brd is not null)
                    card.BorderBrush = brd;
            }
            ApplyCardTheme(stepCard);
            stepCard.ActualThemeChanged += (_, _) => ApplyCardTheme(stepCard);

            var stepStack = new StackPanel { Spacing = 10 };
            stepStack.Children.Add(new TextBlock
            {
                Text = _loc.GetString(step.LabelKey),
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            });

            foreach (var field in step.Fields)
            {
                if (!string.IsNullOrWhiteSpace(field.PlatformScope) &&
                    !field.PlatformScope.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fieldPanel = new StackPanel { Spacing = 4 };
                var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                labelRow.Children.Add(new TextBlock { Text = _loc.GetString(field.LabelKey), FontSize = 12 });

                var currentVal = _vm.GetWizardValue(field.Key, field.DefaultValue ?? string.Empty);

                if (field.FieldType.Equals("select", StringComparison.OrdinalIgnoreCase) && field.Options is not null)
                {
                    var matchingOpt = field.Options.FirstOrDefault(o => o.Value.Equals(currentVal, StringComparison.OrdinalIgnoreCase));
                    if (matchingOpt?.TechRadarStackKey is not null && radarMap.TryGetValue(matchingOpt.TechRadarStackKey, out var radar))
                    {
                        var badge = new StatusBadge
                        {
                            Text = radar.CveSeverity != "NONE" ? $"CVE {radar.CveSeverity}" : $"LTS {radar.CurrentLts}",
                            Tone = radar.CveSeverity != "NONE" ? BadgeTone.Danger : BadgeTone.Success
                        };
                        ToolTipService.SetToolTip(badge, $"{radar.StackKey} | EOL: {radar.EolDate ?? "-"} | Rec: {radar.RecommendedVersion}");
                        labelRow.Children.Add(badge);

                        var detailBtn = new HyperlinkButton
                        {
                            Content = _loc.GetString("Studio_ViewRadarDetails"),
                            FontSize = 11,
                            Padding = new Thickness(4, 0, 4, 0)
                        };
                        detailBtn.Click += (_, _) => _appState.RequestNavigate("hub");
                        labelRow.Children.Add(detailBtn);
                    }

                    var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                    var visibleOpts = field.Options
                        .Where(o => string.IsNullOrWhiteSpace(o.PlatformScope) ||
                                    o.PlatformScope.Equals(currentPlatform, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    var selectedIdx = 0;
                    for (var i = 0; i < visibleOpts.Count; i++)
                    {
                        var opt = visibleOpts[i];
                        var item = new ComboBoxItem
                        {
                            Content = _loc.GetString(opt.LabelKey),
                            Tag = opt.Value
                        };

                        // Disable incompatible combinations clearly via tooltip
                        if (field.Key.Equals("infraMode", StringComparison.OrdinalIgnoreCase) &&
                            currentPlatform.Equals("DESKTOP_NATIVE", StringComparison.OrdinalIgnoreCase) &&
                            opt.Value.Equals("DOCKER_COMPOSE", StringComparison.OrdinalIgnoreCase))
                        {
                            item.IsEnabled = false;
                            ToolTipService.SetToolTip(item, "EXCLUDE: DESKTOP_NATIVE requires LOCAL_EMBEDDED");
                        }

                        combo.Items.Add(item);
                        if (opt.Value.Equals(currentVal, StringComparison.OrdinalIgnoreCase))
                        {
                            selectedIdx = i;
                        }
                    }

                    combo.SelectedIndex = selectedIdx;
                    var capturedKey = field.Key;
                    var lastComboVal = visibleOpts.Count > 0 ? visibleOpts[selectedIdx].Value : string.Empty;
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedItem is ComboBoxItem cbi && cbi.Tag is string val)
                        {
                            if (string.Equals(val, lastComboVal, StringComparison.Ordinal))
                            {
                                return;
                            }

                            lastComboVal = val;
                            _vm.SetWizardValue(capturedKey, val);
                            if (capturedKey.Equals("platform", StringComparison.OrdinalIgnoreCase))
                            {
                                RebuildWizardForm();
                            }
                        }
                    };

                    fieldPanel.Children.Add(labelRow);
                    fieldPanel.Children.Add(combo);
                }
                else
                {
                    var box = new TextBox { Text = currentVal };
                    var capturedKey = field.Key;
                    var lastTextVal = currentVal;
                    box.TextChanged += (_, _) =>
                    {
                        if (string.Equals(box.Text, lastTextVal, StringComparison.Ordinal))
                        {
                            return;
                        }

                        lastTextVal = box.Text;
                        _vm.SetWizardValue(capturedKey, box.Text);
                    };
                    fieldPanel.Children.Add(labelRow);
                    fieldPanel.Children.Add(box);
                }

                stepStack.Children.Add(fieldPanel);
            }

            stepCard.Child = stepStack;
            WizardFormHost.Children.Add(stepCard);
        }
    }

    private static string FormatPhaseLabel(string phaseKey)
    {
        if (phaseKey.StartsWith("phase_", StringComparison.OrdinalIgnoreCase))
        {
            return $"Phase {phaseKey[6..]}";
        }

        return phaseKey.Replace('_', ' ');
    }

    private void RebuildPhaseTabsAndStatus()
    {
        PhaseTabsHost.Children.Clear();
        for (var i = 0; i < _vm.Phases.Count; i++)
        {
            var phase = _vm.Phases[i];
            var idx = i;
            var isActive = i == _vm.ActivePhaseIndex;
            var displayName = FormatPhaseLabel(phase.PhaseKey);

            var labelRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var nameText = new TextBlock
            {
                Text = displayName,
                FontSize = 12.5,
                FontWeight = isActive ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (ThemeBrushResolver.TryGetBrush(this, isActive ? "AppTextPrimaryBrush" : "AppTextMutedBrush", out var textBrush) && textBrush is not null)
            {
                nameText.Foreground = textBrush;
            }

            var tokenText = new TextBlock
            {
                Text = phase.TokenCount.ToString(),
                FontSize = 11,
                FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Microsoft.UI.Xaml.Application.Current.Resources["AppMonoFont"],
                VerticalAlignment = VerticalAlignment.Center
            };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(tokenText, Microsoft.UI.Xaml.FontNumeralAlignment.Tabular);
            if (ThemeBrushResolver.TryGetBrush(this, isActive ? "AppBrandAccentBrush" : "AppTextMutedBrush", out var countBrush) && countBrush is not null)
            {
                tokenText.Foreground = countBrush;
            }

            var tokenPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Child = tokenText
            };
            if (ThemeBrushResolver.TryGetBrush(this, isActive ? "AppInfoSubtleBrush" : "AppSurface2Brush", out var pillBrush) && pillBrush is not null)
            {
                tokenPill.Background = pillBrush;
            }

            labelRow.Children.Add(nameText);
            labelRow.Children.Add(tokenPill);

            var tabBtn = new Button
            {
                Content = labelRow,
                Padding = new Thickness(10, 6, 10, 8),
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                BorderThickness = new Thickness(0),
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent)
            };
            if (isActive && ThemeBrushResolver.TryGetBrush(this, "AppSurface2Brush", out var activeBg) && activeBg is not null)
            {
                tabBtn.Background = activeBg;
            }

            tabBtn.Click += (_, _) => _vm.SelectPhase(idx);

            var indicator = new Border
            {
                Height = 2,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                CornerRadius = new CornerRadius(1),
                Visibility = isActive ? Visibility.Visible : Visibility.Collapsed
            };
            if (ThemeBrushResolver.TryGetBrush(this, "AppBrandAccentBrush", out var accentBrush) && accentBrush is not null)
            {
                indicator.Background = accentBrush;
            }

            var tabContainer = new StackPanel { Spacing = 0 };
            tabContainer.Children.Add(tabBtn);
            tabContainer.Children.Add(indicator);
            PhaseTabsHost.Children.Add(tabContainer);
        }

        var encName = _vm.SelectedEncoding == TokenizerEncoding.O200kBase ? "o200k_base" : "cl100k_base";
        TokenBudgetText.Text = $"{_loc.GetString("Studio_TokenBudget")}: {_vm.ActivePhaseTokens} / {_vm.TotalTokens} ({encName})";
        CompileLatencyText.Text = $"{_loc.GetString("Studio_CompileLatency")}: {_vm.LastCompileMs:F1} ms";

        AlertsListHost.Children.Clear();
        if (_vm.RuleAlerts.Count == 0 && _vm.RadarItems.Count == 0)
        {
            AlertsListHost.Children.Add(new TextBlock { Text = _loc.GetString("Studio_LinterClean"), FontSize = 12, Opacity = 0.75 });
        }
        else
        {
            foreach (var alert in _vm.RuleAlerts)
            {
                AlertsListHost.Children.Add(new StatusBadge { Text = alert, Tone = BadgeTone.Warning });
            }

            foreach (var radar in _vm.RadarItems)
            {
                var tone = radar.CveSeverity != "NONE" ? BadgeTone.Danger : BadgeTone.Success;
                AlertsListHost.Children.Add(new TextBlock
                {
                    Text = $"{radar.StackKey}: {radar.CurrentLts} (EOL {radar.EolDate ?? "-"}, CVE {radar.CveSeverity})",
                    FontSize = 11.5,
                    Opacity = 0.85
                });
            }
        }

        LinterIssuesHost.Children.Clear();
        if (_vm.LintIssues.Count == 0)
        {
            LinterIssuesHost.Children.Add(new StatusBadge
            {
                Text = _loc.GetString("Studio_LinterClean"),
                Tone = BadgeTone.Success,
                HorizontalAlignment = HorizontalAlignment.Left
            });
        }
        else
        {
            foreach (var issue in _vm.LintIssues.Take(6))
            {
                var captured = issue;
                var link = new HyperlinkButton
                {
                    Content = $"[{captured.Code}] {captured.PhaseKey}:L{captured.LineNumber}",
                    Padding = new Thickness(4, 2, 4, 2)
                };
                link.Click += async (_, _) =>
                {
                    for (var i = 0; i < _vm.Phases.Count; i++)
                    {
                        if (_vm.Phases[i].PhaseKey.Equals(captured.PhaseKey, StringComparison.OrdinalIgnoreCase))
                        {
                            _vm.SelectPhase(i);
                            break;
                        }
                    }

                    if (!_vm.IsRawMarkdownMode && _webViewAttached)
                    {
                        await _webViewHost.JumpToLineAsync(captured.LineNumber);
                    }
                };
                LinterIssuesHost.Children.Add(link);
            }
        }
    }

    private async void OnCreateProjectClicked(object sender, RoutedEventArgs e)
    {
        await _vm.CreateDefaultProjectAsync();
    }

    private async void OnOpenThemeAdvisorClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var chosen = await _themeAdvisor.ShowAsync(XamlRoot);
        if (chosen is not null)
        {
            _vm.ApplyThemePalette(chosen);
        }
    }

    private void OnScanRepoClicked(object sender, RoutedEventArgs e)
    {
        _appState.RequestNavigate("projects");
    }

    private async void OnToggleRawModeClicked(object sender, RoutedEventArgs e)
    {
        _vm.IsRawMarkdownMode = RawModeToggle.IsChecked == true;
        RawModeToggle.Content = _vm.IsRawMarkdownMode
            ? _loc.GetString("Studio_PreviewRendered")
            : _loc.GetString("Studio_PreviewRaw");

        MarkdownWebViewHost.Visibility = _vm.IsRawMarkdownMode ? Visibility.Collapsed : Visibility.Visible;
        RawMarkdownScroll.Visibility = _vm.IsRawMarkdownMode ? Visibility.Visible : Visibility.Collapsed;

        if (!_vm.IsRawMarkdownMode && _webViewAttached)
        {
            await _webViewHost.RenderMarkdownAsync(_vm.ActivePhaseMarkdown);
        }
    }

    private async void OnCopyPhaseClicked(object sender, RoutedEventArgs e) => await CopyActivePhaseAsync();
    private async void OnSaveSnapshotClicked(object sender, RoutedEventArgs e) => await SaveSnapshotAsync();
    private async void OnExportBridgeClicked(object sender, RoutedEventArgs e) => await OpenExportBridgeAsync();

    private void OnTokenizerChanged(object sender, SelectionChangedEventArgs e)
    {
        var enc = TokenizerComboBox.SelectedIndex == 1 ? TokenizerEncoding.Cl100kBase : TokenizerEncoding.O200kBase;
        _vm.SetTokenizerEncoding(enc);
    }
}
