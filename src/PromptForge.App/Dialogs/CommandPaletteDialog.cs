using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using PromptForge.App.Controls.Ui;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using Windows.System;

namespace PromptForge.App.Dialogs;

public sealed record CommandPaletteItem(
    string Category,
    string Title,
    string Subtitle,
    Action Execute);

/// <summary>
/// Global Ctrl+K Command Palette searching Pages, Projects, FTS5 Atomic Blocks, and Quick Actions.
/// </summary>
public sealed class CommandPaletteDialog
{
    private readonly ILocalizationService _loc;
    private readonly IKnowledgeRepository _repo;
    private readonly AppStateService _appState;
    private readonly ThemeService _themeService;
    private readonly DialogService _dialogs;
    private readonly IConfigService _configService;

    private int _isOpen;

    public bool IsOpen => Volatile.Read(ref _isOpen) == 1;

    public CommandPaletteDialog(
        ILocalizationService loc,
        IKnowledgeRepository repo,
        AppStateService appState,
        ThemeService themeService,
        DialogService dialogs,
        IConfigService configService)
    {
        _loc = loc;
        _repo = repo;
        _appState = appState;
        _themeService = themeService;
        _dialogs = dialogs;
        _configService = configService;
    }

    public async Task ShowAsync(XamlRoot xamlRoot, Func<Task>? exportDiagnosticsAction = null)
    {
        if (Interlocked.CompareExchange(ref _isOpen, 1, 0) != 0)
        {
            return;
        }

        try
        {
            await ShowCoreAsync(xamlRoot, exportDiagnosticsAction);
        }
        finally
        {
            Interlocked.Exchange(ref _isOpen, 0);
        }
    }

    private async Task ShowCoreAsync(XamlRoot xamlRoot, Func<Task>? exportDiagnosticsAction)
    {
        var navCat = _loc.GetString("CmdPalette_Cat_Nav");
        var actionCat = _loc.GetString("CmdPalette_Cat_Action");
        var projectCat = _loc.GetString("CmdPalette_Cat_Project");
        var blockCat = _loc.GetString("CmdPalette_Cat_Block");

        var allItems = new List<CommandPaletteItem>
        {
            new(navCat, _loc.GetString("Nav_Prompts"), _loc.GetString("Prompts_Title"), () => _appState.RequestNavigate("prompts")),
            new(navCat, _loc.GetString("Nav_Skills"), _loc.GetString("Skills_Title"), () => _appState.RequestNavigate("skills")),
            new(navCat, _loc.GetString("Nav_Rules"), _loc.GetString("Rules_Title"), () => _appState.RequestNavigate("rules")),
            new(navCat, _loc.GetString("Nav_TaskWorkflow"), _loc.GetString("Workflow_Title"), () => _appState.RequestNavigate("workflow")),
            new(navCat, _loc.GetString("Nav_Workspaces"), _loc.GetString("Workspaces_Title"), () => _appState.RequestNavigate("workspaces")),
            new(navCat, _loc.GetString("Nav_Settings"), _loc.GetString("Settings_Title"), () => _appState.RequestNavigate("settings")),
            new(actionCat, _loc.GetString("CmdPalette_Action_ToggleTheme"), _themeService.CurrentThemeMode, () =>
            {
                var nextTheme = _themeService.CurrentThemeMode == "Dark" ? "Light" : "Dark";
                _themeService.ApplyTheme(nextTheme);
                _ = PersistPreferenceAsync(theme: nextTheme);
            }),
            new(actionCat, _loc.GetString("CmdPalette_Action_ToggleLanguage"), _loc.CurrentLanguage, () =>
            {
                var nextLang = _loc.CurrentLanguage == "vi-VN" ? "en-US" : "vi-VN";
                _loc.SetLanguage(nextLang);
                _ = PersistPreferenceAsync(language: nextLang);
            })
        };

        if (exportDiagnosticsAction is not null)
        {
            allItems.Add(new CommandPaletteItem(
                actionCat,
                _loc.GetString("CmdPalette_Action_ExportDiagnostics"),
                _loc.GetString("Settings_DiagnosticsSection"),
                () => _ = exportDiagnosticsAction()));
        }

        // Load real projects from SQLite
        var projectsRes = await _repo.GetProjectsAsync();
        if (projectsRes.IsSuccess && projectsRes.Value is not null)
        {
            foreach (var p in projectsRes.Value)
            {
                var proj = p;
                allItems.Add(new CommandPaletteItem(
                    projectCat,
                    proj.Name,
                    proj.LocalRepoPath ?? proj.Id,
                    () =>
                    {
                        _appState.SetActiveProject(proj.Id, proj.Name);
                        _appState.RequestNavigate("studio");
                    }));
            }
        }

        var searchBox = new TextBox
        {
            PlaceholderText = _loc.GetString("CmdPalette_Placeholder")
        };

        var list = new ListView
        {
            Height = 300,
            SelectionMode = ListViewSelectionMode.Single
        };

        var emptyLabel = new TextBlock
        {
            Text = _loc.GetString("CmdPalette_Empty"),
            Visibility = Visibility.Collapsed,
            Opacity = 0.7,
            Margin = new Thickness(8)
        };

        var currentMatches = new List<CommandPaletteItem>(allItems);

        void BindItems(IReadOnlyList<CommandPaletteItem> items)
        {
            currentMatches = items.ToList();
            list.Items.Clear();
            foreach (var item in currentMatches)
            {
                var row = new StackPanel { Spacing = 2, Padding = new Thickness(4) };
                row.Children.Add(new TextBlock { Text = $"[{item.Category}] {item.Title}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                row.Children.Add(new TextBlock { Text = item.Subtitle, FontSize = 11, Opacity = 0.7 });
                list.Items.Add(row);
            }

            emptyLabel.Visibility = currentMatches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (currentMatches.Count > 0)
            {
                list.SelectedIndex = 0;
            }
        }

        BindItems(allItems);

        var root = new StackPanel { Spacing = 10, MinWidth = 520 };
        root.Children.Add(searchBox);
        root.Children.Add(emptyLabel);
        root.Children.Add(list);

        var headerPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        headerPanel.Children.Add(new AppLogoMark { LogoSize = 22 });
        headerPanel.Children.Add(new TextBlock
        {
            Text = _loc.GetString("CmdPalette_Title"),
            VerticalAlignment = VerticalAlignment.Center
        });

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = headerPanel,
            Content = root,
            CloseButtonText = _loc.GetString("Action_Close"),
            DefaultButton = ContentDialogButton.None
        };

        var executed = false;

        void ExecuteSelected()
        {
            if (executed) return;
            if (list.SelectedIndex >= 0 && list.SelectedIndex < currentMatches.Count)
            {
                executed = true;
                var cmd = currentMatches[list.SelectedIndex];
                dialog.Hide();
                cmd.Execute();
            }
        }

        dialog.Opened += (_, _) => searchBox.Focus(FocusState.Programmatic);

        long searchSeq = 0;
        searchBox.TextChanged += async (_, _) =>
        {
            var seq = Interlocked.Increment(ref searchSeq);
            var q = searchBox.Text.Trim();
            var filtered = allItems
                .Where(i => string.IsNullOrEmpty(q) ||
                            i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            i.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            i.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (!string.IsNullOrWhiteSpace(q))
            {
                await Task.Delay(120);
                if (seq != Volatile.Read(ref searchSeq)) return;

                var packRes = await _repo.GetActivePackAsync();
                if (seq != Volatile.Read(ref searchSeq)) return;
                if (packRes.IsSuccess && packRes.Value is not null)
                {
                    var ftsRes = await _repo.SearchBlocksFtsAsync(packRes.Value.Id, q);
                    if (seq != Volatile.Read(ref searchSeq)) return;
                    if (ftsRes.IsSuccess && ftsRes.Value is not null)
                    {
                        foreach (var hit in ftsRes.Value.Take(8))
                        {
                            var capturedBlockId = hit.Block.Id;
                            filtered.Add(new CommandPaletteItem(
                                blockCat,
                                hit.Block.Title,
                                $"{hit.Block.Slug} • {hit.Block.PhaseKey}",
                                () => _appState.RequestNavigateToCmsBlock(capturedBlockId)));
                        }
                    }
                }
            }

            if (seq == Volatile.Read(ref searchSeq))
            {
                BindItems(filtered);
            }
        };

        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Down && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Up && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Enter)
            {
                ExecuteSelected();
                e.Handled = true;
            }
        };

        list.DoubleTapped += (_, _) => ExecuteSelected();
        list.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                ExecuteSelected();
                e.Handled = true;
            }
        };

        await _dialogs.ShowTrackedDialogAsync(dialog);
    }

    private async Task PersistPreferenceAsync(string? theme = null, string? language = null)
    {
        try
        {
            var cfgRes = await _configService.LoadAsync();
            if (cfgRes.IsSuccess && cfgRes.Value is not null)
            {
                var updated = cfgRes.Value.Config with
                {
                    ThemeMode = theme ?? cfgRes.Value.Config.ThemeMode,
                    Language = language ?? cfgRes.Value.Config.Language
                };
                await _configService.SaveAsync(updated);
            }
        }
        catch
        {
            // Non-fatal preference persistence
        }
    }
}
