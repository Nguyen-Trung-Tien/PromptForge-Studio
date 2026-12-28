using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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

    public CommandPaletteDialog(
        ILocalizationService loc,
        IKnowledgeRepository repo,
        AppStateService appState,
        ThemeService themeService)
    {
        _loc = loc;
        _repo = repo;
        _appState = appState;
        _themeService = themeService;
    }

    public async Task ShowAsync(XamlRoot xamlRoot, Func<Task>? exportDiagnosticsAction = null)
    {
        var allItems = new List<CommandPaletteItem>
        {
            new("Nav", _loc.GetString("Nav_PromptStudio"), "Studio", () => _appState.RequestNavigate("studio")),
            new("Nav", _loc.GetString("Nav_KnowledgeHub"), "3-Tier Sync / Radar / AI", () => _appState.RequestNavigate("hub")),
            new("Nav", _loc.GetString("Nav_BlockRuleCms"), "FTS5 Blocks & DAG Rules", () => _appState.RequestNavigate("cms")),
            new("Nav", _loc.GetString("Nav_Projects"), "Projects & DoD Tracker", () => _appState.RequestNavigate("projects")),
            new("Nav", _loc.GetString("Nav_Settings"), "Vault & Diagnostics", () => _appState.RequestNavigate("settings")),
            new("Action", _loc.GetString("CmdPalette_Action_ToggleTheme"), _themeService.CurrentThemeMode, () =>
                _themeService.ApplyTheme(_themeService.CurrentThemeMode == "Dark" ? "Light" : "Dark")),
            new("Action", _loc.GetString("CmdPalette_Action_ToggleLanguage"), _loc.CurrentLanguage, () =>
                _loc.SetLanguage(_loc.CurrentLanguage == "vi-VN" ? "en-US" : "vi-VN"))
        };

        if (exportDiagnosticsAction is not null)
        {
            allItems.Add(new CommandPaletteItem(
                "Action",
                _loc.GetString("CmdPalette_Action_ExportDiagnostics"),
                "Diagnostics",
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
                    "Project",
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

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("CmdPalette_Title"),
            Content = root,
            CloseButtonText = _loc.GetString("Action_Close"),
            DefaultButton = ContentDialogButton.None
        };

        void ExecuteSelected()
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < currentMatches.Count)
            {
                var cmd = currentMatches[list.SelectedIndex];
                dialog.Hide();
                cmd.Execute();
            }
        }

        searchBox.TextChanged += async (_, _) =>
        {
            var q = searchBox.Text.Trim();
            var filtered = allItems
                .Where(i => string.IsNullOrEmpty(q) ||
                            i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            i.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                            i.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (!string.IsNullOrWhiteSpace(q))
            {
                var packRes = await _repo.GetActivePackAsync();
                if (packRes.IsSuccess && packRes.Value is not null)
                {
                    var ftsRes = await _repo.SearchBlocksFtsAsync(packRes.Value.Id, q);
                    if (ftsRes.IsSuccess && ftsRes.Value is not null)
                    {
                        foreach (var hit in ftsRes.Value.Take(8))
                        {
                            filtered.Add(new CommandPaletteItem(
                                "Block",
                                hit.Block.Title,
                                $"{hit.Block.Slug} • {hit.Block.PhaseKey}",
                                () => _appState.RequestNavigate("cms")));
                        }
                    }
                }
            }

            BindItems(filtered);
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

        await dialog.ShowAsync();
    }
}
