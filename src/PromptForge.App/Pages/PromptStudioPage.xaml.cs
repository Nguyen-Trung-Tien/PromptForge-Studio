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
    private readonly ImportOrCreatePromptDialog _promptDialog;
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
        _promptDialog = sp.GetRequiredService<ImportOrCreatePromptDialog>();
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
        AddPromptButton.Content = _loc.GetString("Studio_AddPromptBtn");
        ToolTipService.SetToolTip(AddPhaseButton, _loc.GetString("Studio_AddPhaseTooltip"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(AddPhaseButton, _loc.GetString("Studio_AddPhaseTooltip"));
        CustomVarsExpander.Header = _loc.GetString("Studio_CustomVarsHeader");
        NewVarKeyBox.PlaceholderText = "snake_case_key";
        NewVarValueBox.PlaceholderText = "value";
        AddCustomVarBtn.Content = _loc.GetString("Studio_AddVarBtn");
        AlertsHeaderText.Text = _loc.GetString("Studio_AlertsHeader");
        RawModeToggle.Content = _vm.IsRawMarkdownMode
            ? _loc.GetString("Studio_PreviewRendered")
            : _loc.GetString("Studio_PreviewRaw");
        CopyPhaseButton.Content = _loc.GetString("Studio_CopyPhase");
        ToolTipService.SetToolTip(CopyPhaseButton, $"{_loc.GetString("Studio_CopyPhase")} (Ctrl+Shift+C)");
        SaveSnapshotButton.Label = _loc.GetString("Studio_SaveSnapshot");
        ToolTipService.SetToolTip(SaveSnapshotButton, $"{_loc.GetString("Studio_SaveSnapshot")} (Ctrl+S)");
        ExportBridgeButton.Content = _loc.GetString("Studio_ExportBridge");
        ToolTipService.SetToolTip(ExportBridgeButton, $"{_loc.GetString("Studio_ExportBridge")} (Ctrl+E)");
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
                        detailBtn.Click += (_, _) => _appState.RequestNavigateToHubTab(1, radar.StackKey);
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
                            ToolTipService.SetToolTip(item, _loc.GetString("Studio_ExcludeDesktopDocker"));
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
                            else if (capturedKey.Equals("stack", StringComparison.OrdinalIgnoreCase))
                            {
                                RebuildCustomVarsList();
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

        RebuildCustomVarsList();
    }

    private void RebuildCustomVarsList()
    {
        CustomVarsListHost.Children.Clear();
        var wizardKeys = _vm.ActiveManifest?.WizardSteps
            .SelectMany(s => s.Fields)
            .Select(f => f.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];

        foreach (var kv in _vm.GetAllWizardValues()
                     .Where(k => !wizardKeys.Contains(k.Key))
                     .OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            var capturedKey = kv.Key;
            var fieldStack = new StackPanel { Spacing = 3 };

            var keyTb = new TextBlock
            {
                Text = capturedKey,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTipService.SetToolTip(keyTb, $"{{{{{capturedKey}}}}}");
            if (Microsoft.UI.Xaml.Application.Current.Resources["AppMonoFont"] is Microsoft.UI.Xaml.Media.FontFamily mf)
            {
                keyTb.FontFamily = mf;
            }
            if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null)
            {
                keyTb.Foreground = mb;
            }

            var valBox = new TextBox
            {
                Text = kv.Value,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var lastVal = kv.Value;
            valBox.TextChanged += (_, _) =>
            {
                if (string.Equals(valBox.Text, lastVal, StringComparison.Ordinal)) return;
                lastVal = valBox.Text;
                _vm.SetWizardValue(capturedKey, valBox.Text);
            };

            fieldStack.Children.Add(keyTb);
            fieldStack.Children.Add(valBox);
            CustomVarsListHost.Children.Add(fieldStack);
        }
    }

    private void OnAddCustomVarClicked(object sender, RoutedEventArgs e)
    {
        var rawKey = NewVarKeyBox.Text.Trim().Trim('{', '}').ToLowerInvariant().Replace(' ', '_');
        var val = NewVarValueBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawKey) || string.IsNullOrWhiteSpace(val)) return;

        _vm.SetWizardValue(rawKey, val);
        NewVarKeyBox.Text = string.Empty;
        NewVarValueBox.Text = string.Empty;
        RebuildCustomVarsList();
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
            var cleanTb = new TextBlock { Text = _loc.GetString("Studio_LinterClean"), FontSize = 12 };
            if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) cleanTb.Foreground = mb;
            AlertsListHost.Children.Add(cleanTb);
        }
        else
        {
            foreach (var alert in _vm.RuleAlerts)
            {
                AlertsListHost.Children.Add(new StatusBadge { Text = alert, Tone = BadgeTone.Warning });
            }

            foreach (var radar in _vm.RadarItems)
            {
                var radarRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                radarRow.Children.Add(new StatusBadge
                {
                    Text = radar.CveSeverity != "NONE" ? $"CVE {radar.CveSeverity}" : "SAFE",
                    Tone = radar.CveSeverity != "NONE" ? BadgeTone.Danger : BadgeTone.Success
                });
                var radarTb = new TextBlock
                {
                    Text = $"{radar.StackKey}: {radar.CurrentLts} (EOL {radar.EolDate ?? "-"})",
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null) radarTb.Foreground = mb;
                radarRow.Children.Add(radarTb);
                AlertsListHost.Children.Add(radarRow);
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
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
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
                row.Children.Add(link);

                if (captured.Code == PromptForge.Domain.Common.ErrorCodes.LintUnresolvedVar &&
                    captured.Details.TryGetValue("variable", out var varToken) &&
                    varToken.StartsWith("{{", StringComparison.Ordinal) &&
                    varToken.EndsWith("}}", StringComparison.Ordinal))
                {
                    var cleanKey = varToken.Trim('{', '}');
                    var quickFixBtn = new Button
                    {
                        Content = _loc.GetString("Studio_QuickFixVar"),
                        FontSize = 11,
                        Padding = new Thickness(6, 2, 6, 2)
                    };
                    quickFixBtn.Click += (_, _) =>
                    {
                        CustomVarsExpander.IsExpanded = true;
                        NewVarKeyBox.Text = cleanKey;
                        NewVarValueBox.Focus(FocusState.Programmatic);
                    };
                    row.Children.Add(quickFixBtn);
                }

                LinterIssuesHost.Children.Add(row);
            }

            if (_vm.LintIssues.Count > 6)
            {
                var moreTb = new TextBlock
                {
                    Text = string.Format(_loc.GetString("Studio_MoreLintIssues"), _vm.LintIssues.Count - 6),
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (ThemeBrushResolver.TryGetBrush(this, "AppTextMutedBrush", out var mb) && mb is not null)
                {
                    moreTb.Foreground = mb;
                }
                LinterIssuesHost.Children.Add(moreTb);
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
            RebuildCustomVarsList();
        }
    }

    private async void OnAddPhaseClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var suggested = _vm.GetNextSuggestedPhaseKey();
        var keyBox = new TextBox
        {
            Header = _loc.GetString("Studio_AddPhaseKeyHeader"),
            Text = suggested,
            MinWidth = 300
        };
        if (Microsoft.UI.Xaml.Application.Current.Resources["AppMonoFont"] is Microsoft.UI.Xaml.Media.FontFamily mf)
        {
            keyBox.FontFamily = mf;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = _loc.GetString("Studio_AddPhaseDialogTitle"),
            Content = keyBox,
            PrimaryButtonText = _loc.GetString("Action_Save"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        keyBox.TextChanged += (_, _) =>
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(keyBox.Text);

        var res = await _dialogs.ShowTrackedDialogAsync(dialog);
        if (res == ContentDialogResult.Primary)
        {
            await _vm.AddPhaseAsync(keyBox.Text);
        }
    }

    private async void OnAddPromptClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is null) return;
        var activePhaseKey = _vm.ActivePhaseIndex >= 0 && _vm.ActivePhaseIndex < _vm.Phases.Count
            ? _vm.Phases[_vm.ActivePhaseIndex].PhaseKey
            : "phase_0";
        var currentPlatform = _vm.GetWizardValue("platform", "DESKTOP_NATIVE");
        var availablePhases = _vm.Phases.Select(p => p.PhaseKey).ToList();

        var draft = await _promptDialog.ShowAsync(XamlRoot, activePhaseKey, currentPlatform, availablePhases);
        if (draft is not null)
        {
            await _vm.AddCustomPromptBlockAsync(draft.Title, draft.Slug, draft.PhaseKey, draft.PlatformKey, draft.ContentMd);
        }
    }

    private async void OnScanRepoClicked(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        var hwnd = _appState.MainWindowHandle != 0
            ? _appState.MainWindowHandle
            : System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;

        var sp = ((App)Microsoft.UI.Xaml.Application.Current).Services;
        var scanner = sp.GetRequiredService<PromptForge.Application.Ports.ILocalRepoScanner>();
        var scanRes = await scanner.ScanAsync(folder.Path);
        if (!scanRes.IsSuccess || scanRes.Value is null)
        {
            if (scanRes.Error is not null)
            {
                _toast.Show(_loc.GetString("Studio_ScanRepoBtn"), _loc.GetErrorMessage(scanRes.Error), ToastSeverity.Error);
            }
            return;
        }

        var proposed = scanRes.Value.ProposedConfig;
        _vm.SetWizardValue("platform", proposed.Platform);
        _vm.SetWizardValue("stack", proposed.Stack);
        _vm.SetWizardValue("infraMode", proposed.InfraMode);
        foreach (var kv in proposed.Variables)
        {
            if (!string.IsNullOrWhiteSpace(kv.Value))
            {
                _vm.SetWizardValue(kv.Key, kv.Value);
            }
        }

        RebuildWizardForm();
        _toast.Show(
            _loc.GetString("Studio_ScanRepoBtn"),
            $"{proposed.Platform} / {proposed.Stack} ({scanRes.Value.FilesScanned} files)",
            ToastSeverity.Success);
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
