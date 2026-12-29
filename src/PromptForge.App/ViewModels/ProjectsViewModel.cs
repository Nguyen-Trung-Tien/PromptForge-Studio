using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.App.ViewModels;

public sealed partial class ProjectsViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IKnowledgeRepository _repo;
    private readonly ILocalRepoScanner _scanner;
    private readonly IConfigUpcaster _upcaster;
    private readonly IPromptCompilerService _compiler;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;
    private readonly ToastService _toast;
    private readonly AppStateService _appState;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _scanCts;
    private List<ProjectRecord> _allProjects = [];

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsFilteredEmpty { get; set; }
    [ObservableProperty] public partial AppError? FatalError { get; set; }
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string PlatformFilter { get; set; } = "ALL";
    [ObservableProperty] public partial string SortOrder { get; set; } = "NEWEST";
    [ObservableProperty] public partial bool LockNextPhaseReminder { get; set; } = true;
    [ObservableProperty] public partial ProjectRecord? SelectedProject { get; set; }
    [ObservableProperty] public partial CompiledRunRecord? SelectedRun { get; set; }
    [ObservableProperty] public partial RepoScanSummary? LatestScanSummary { get; set; }
    [ObservableProperty] public partial bool IsScanningRepo { get; set; }
    [ObservableProperty] public partial double PhaseCompletionPercent { get; set; }

    public ObservableCollection<ProjectRecord> FilteredProjects { get; } = [];
    public ObservableCollection<CompiledRunRecord> CompiledRuns { get; } = [];
    public ObservableCollection<PhaseChecklistItem> ChecklistItems { get; } = [];

    public ProjectsViewModel(
        IKnowledgeRepository repo,
        ILocalRepoScanner scanner,
        IConfigUpcaster upcaster,
        IPromptCompilerService compiler,
        ILocalizationService loc,
        DialogService dialogs,
        ToastService toast,
        AppStateService appState)
    {
        _repo = repo;
        _scanner = scanner;
        _upcaster = upcaster;
        _compiler = compiler;
        _loc = loc;
        _dialogs = dialogs;
        _toast = toast;
        _appState = appState;
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadProjectsAsync(_pageCts.Token);
    }

    public void Deactivate()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;

        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadProjectsAsync(ct);

    public void CancelScan()
    {
        _scanCts?.Cancel();
    }

    public void ResetFilters()
    {
        SearchQuery = string.Empty;
        PlatformFilter = "ALL";
        SortOrder = "NEWEST";
        ApplyFilter();
    }

    public void ApplyFilter()
    {
        FilteredProjects.Clear();
        var q = SearchQuery.Trim();
        var matches = _allProjects.Where(p =>
        {
            var matchesQuery = string.IsNullOrEmpty(q) ||
                               p.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                               (p.LocalRepoPath?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
            var matchesPlatform = PlatformFilter == "ALL" ||
                                  GetProjectPlatform(p).Equals(PlatformFilter, StringComparison.OrdinalIgnoreCase);
            return matchesQuery && matchesPlatform;
        });

        var sorted = SortOrder switch
        {
            "NAME_ASC" => matches.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "NAME_DESC" => matches.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase),
            _ => matches.OrderByDescending(p => p.UpdatedAt, StringComparer.Ordinal)
        };

        foreach (var item in sorted)
        {
            FilteredProjects.Add(item);
        }

        IsEmpty = _allProjects.Count == 0;
        IsFilteredEmpty = _allProjects.Count > 0 && FilteredProjects.Count == 0;
    }

    public void RestoreSnapshotToStudio(CompiledRunRecord run)
    {
        if (SelectedProject is null) return;
        SelectRun(run);
        _appState.QueueSnapshotRestore(run);
        _toast.Show(_loc.GetString("Projects_SnapshotsHeader"), $"{_loc.GetString("Projects_RestoreSnapshot")}: {run.Id}", ToastSeverity.Success);
        OpenInStudio(SelectedProject);
    }

    public async Task SelectProjectAsync(ProjectRecord? project)
    {
        SelectedProject = project;
        CompiledRuns.Clear();
        ChecklistItems.Clear();
        SelectedRun = null;
        PhaseCompletionPercent = 0;

        if (project is null)
        {
            return;
        }

        // Verify ConfigUpcaster if legacy schema version
        if (project.ConfigSchemaVersion < 1)
        {
            var upcast = _upcaster.Upcast(project.ConfigJson, project.ConfigSchemaVersion, 1);
            if (!upcast.IsSuccess)
            {
                FatalError = upcast.Error;
                return;
            }
        }

        var runsRes = await _repo.GetCompiledRunsAsync(project.Id, _pageCts?.Token ?? CancellationToken.None);
        if (runsRes.IsSuccess && runsRes.Value is not null)
        {
            foreach (var r in runsRes.Value)
            {
                CompiledRuns.Add(r);
            }

            if (CompiledRuns.Count > 0)
            {
                SelectRun(CompiledRuns[0]);
            }
        }
    }

    public void SelectRun(CompiledRunRecord? run)
    {
        SelectedRun = run;
        ChecklistItems.Clear();
        if (run is null)
        {
            PhaseCompletionPercent = 0;
            return;
        }

        try
        {
            var items = JsonSerializer.Deserialize<List<PhaseChecklistItem>>(run.PhaseChecklistJson) ?? [];
            foreach (var item in items)
            {
                ChecklistItems.Add(item);
            }
        }
        catch
        {
            // Ignore malformed checklist json gracefully
        }

        RecalculateCompletion();
    }

    public async Task ToggleChecklistItemAsync(string itemId, bool isCompleted)
    {
        if (SelectedRun is null) return;

        for (var i = 0; i < ChecklistItems.Count; i++)
        {
            if (ChecklistItems[i].Id == itemId)
            {
                ChecklistItems[i] = ChecklistItems[i] with { IsCompleted = isCompleted };
                break;
            }
        }

        RecalculateCompletion();
        var json = JsonSerializer.Serialize(ChecklistItems);
        var res = await _repo.UpdateCompiledRunChecklistAsync(SelectedRun.Id, json);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
        }
        else
        {
            var updatedRun = SelectedRun with { PhaseChecklistJson = json };
            SelectedRun = updatedRun;
            for (var i = 0; i < CompiledRuns.Count; i++)
            {
                if (CompiledRuns[i].Id == updatedRun.Id)
                {
                    CompiledRuns[i] = updatedRun;
                    break;
                }
            }
        }
    }

    public async Task CreateProjectAsync(string? name = null, string? localRepoPath = null, ProjectConfig? config = null)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var cfg = config ?? new ProjectConfig
        {
            ProjectName = string.IsNullOrWhiteSpace(name) ? $"Project {_allProjects.Count + 1}" : name,
            Platform = "DESKTOP_NATIVE",
            Stack = "DOTNET_10_WINUI3",
            InfraMode = "LOCAL_EMBEDDED"
        };

        var json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        var record = new ProjectRecord(
            Id: $"proj_{Guid.NewGuid():N}"[..16],
            Name: string.IsNullOrWhiteSpace(cfg.ProjectName) ? "New Project" : cfg.ProjectName,
            LocalRepoPath: localRepoPath,
            ConfigSchemaVersion: 1,
            ConfigJson: json,
            Version: 1,
            CreatedAt: now,
            UpdatedAt: now);

        var res = await _repo.UpsertProjectAsync(record);
        if (!res.IsSuccess || res.Value is null)
        {
            FatalError = res.Error;
            return;
        }

        await LoadProjectsAsync(_pageCts?.Token ?? CancellationToken.None);
        await SelectProjectAsync(res.Value);
    }

    public async Task RenameProjectAsync(ProjectRecord target, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;

        var cfg = ProjectConfig.FromJson(target.ConfigJson) with { ProjectName = newName.Trim() };
        var updatedJson = JsonSerializer.Serialize(cfg, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        var updated = target with { Name = newName.Trim(), ConfigJson = updatedJson };
        var res = await _repo.UpsertProjectAsync(updated, expectedVersion: target.Version);
        if (!res.IsSuccess || res.Value is null)
        {
            FatalError = res.Error;
            return;
        }

        if (string.Equals(_appState.ActiveProjectId, target.Id, StringComparison.Ordinal))
        {
            _appState.SetActiveProject(res.Value.Id, res.Value.Name);
        }

        await LoadProjectsAsync(_pageCts?.Token ?? CancellationToken.None);
        await SelectProjectAsync(res.Value);
    }

    public async Task DuplicateProjectAsync(ProjectRecord source)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var copy = source with
        {
            Id = $"proj_{Guid.NewGuid():N}"[..16],
            Name = $"{source.Name} (Copy)",
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now
        };
        var res = await _repo.UpsertProjectAsync(copy);
        if (res.IsSuccess)
        {
            await LoadProjectsAsync(_pageCts?.Token ?? CancellationToken.None);
        }
        else
        {
            FatalError = res.Error;
        }
    }

    public async Task DeleteProjectAsync(ProjectRecord target)
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Projects_DeleteConfirmTitle"),
            _loc.GetString("Projects_DeleteConfirmMsg"),
            _loc.GetString("Action_Delete"),
            isDanger: true);

        if (!confirmed)
        {
            return;
        }

        var res = await _repo.DeleteProjectAsync(target.Id);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        if (string.Equals(_appState.ActiveProjectId, target.Id, StringComparison.Ordinal))
        {
            _appState.SetActiveProject(null, string.Empty);
        }

        await LoadProjectsAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public void OpenInStudio(ProjectRecord project)
    {
        _appState.SetActiveProject(project.Id, project.Name);
        _appState.RequestNavigate("studio");
    }

    public async Task ScanLocalRepoAsync(string folderPath)
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        IsScanningRepo = true;
        FatalError = null;

        try
        {
            var res = await _scanner.ScanAsync(folderPath, _scanCts.Token);
            if (!res.IsSuccess || res.Value is null)
            {
                FatalError = res.Error;
                LatestScanSummary = null;
                return;
            }

            LatestScanSummary = res.Value;
        }
        finally
        {
            IsScanningRepo = false;
        }
    }

    public async Task ApplyLatestScanAsync()
    {
        if (LatestScanSummary is null) return;

        var summary = LatestScanSummary;
        if (SelectedProject is not null)
        {
            // Merge detected fields into existing ProjectConfig to preserve user-configured variables
            var existing = ProjectConfig.FromJson(SelectedProject.ConfigJson);
            var mergedVars = new Dictionary<string, string>(existing.Variables, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in StackPresetDefaults.GetDefaults(summary.ProposedConfig.Stack))
            {
                if (!mergedVars.ContainsKey(kv.Key))
                {
                    mergedVars[kv.Key] = kv.Value;
                }
            }

            foreach (var kv in summary.ProposedConfig.Variables)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value))
                {
                    mergedVars[kv.Key] = kv.Value;
                }
            }

            var mergedConfig = existing with
            {
                Platform = summary.ProposedConfig.Platform,
                Stack = summary.ProposedConfig.Stack,
                InfraMode = summary.ProposedConfig.InfraMode,
                DesktopTopology = summary.ProposedConfig.DesktopTopology,
                DesktopStack = summary.ProposedConfig.DesktopStack,
                WebStack = summary.ProposedConfig.WebStack,
                Variables = mergedVars
            };

            var json = JsonSerializer.Serialize(mergedConfig, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            var updated = SelectedProject with
            {
                LocalRepoPath = summary.RepoRootPath,
                ConfigJson = json
            };
            var res = await _repo.UpsertProjectAsync(updated, expectedVersion: SelectedProject.Version);
            if (res.IsSuccess && res.Value is not null)
            {
                LatestScanSummary = null;
                await LoadProjectsAsync(_pageCts?.Token ?? CancellationToken.None);
                await SelectProjectAsync(res.Value);
                _toast.Show(_loc.GetString("Projects_Title"), summary.RepoRootPath, ToastSeverity.Success);
            }
            else
            {
                FatalError = res.Error;
            }
        }
        else
        {
            await CreateProjectAsync(summary.ProposedConfig.ProjectName, summary.RepoRootPath, summary.ProposedConfig);
            LatestScanSummary = null;
        }
    }

    public async Task<CompiledPromptBundle?> CompileSelectedProjectForExportAsync()
    {
        if (SelectedProject is null) return null;
        var packRes = await _repo.GetActivePackAsync();
        if (!packRes.IsSuccess || packRes.Value is null) return null;

        var cfg = ProjectConfig.FromJson(SelectedProject.ConfigJson);
        var bundleRes = await _compiler.CompileAsync(cfg, packRes.Value.Id);
        if (!bundleRes.IsSuccess)
        {
            FatalError = bundleRes.Error;
            if (bundleRes.Error is not null)
            {
                _toast.Show(_loc.GetString("Projects_Title"), _loc.GetErrorMessage(bundleRes.Error), ToastSeverity.Error);
            }

            return null;
        }

        return bundleRes.Value;
    }

    private static string GetProjectPlatform(ProjectRecord project)
    {
        try
        {
            return ProjectConfig.FromJson(project.ConfigJson).Platform;
        }
        catch
        {
            return string.Empty;
        }
    }

    private async Task LoadProjectsAsync(CancellationToken ct)
    {
        IsLoading = true;
        FatalError = null;
        try
        {
            var res = await _repo.GetProjectsAsync(ct);
            if (!res.IsSuccess || res.Value is null)
            {
                FatalError = res.Error;
                return;
            }

            _allProjects = res.Value.ToList();
            ApplyFilter();

            if (FilteredProjects.Count > 0)
            {
                var next = SelectedProject is not null
                    ? FilteredProjects.FirstOrDefault(p => p.Id == SelectedProject.Id) ?? FilteredProjects[0]
                    : FilteredProjects[0];
                await SelectProjectAsync(next);
            }
            else
            {
                await SelectProjectAsync(null);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void RecalculateCompletion()
    {
        if (ChecklistItems.Count == 0)
        {
            PhaseCompletionPercent = 0;
            return;
        }

        var done = ChecklistItems.Count(c => c.IsCompleted);
        PhaseCompletionPercent = Math.Round(done * 100.0 / ChecklistItems.Count, 0);
    }
}
