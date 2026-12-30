using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.App.ViewModels;

public sealed record WorkspaceRuleToggleItem(
    AgentRuleItem Rule,
    bool IsEnabled);

public sealed record WorkspaceSkillToggleItem(
    SkillItem Skill,
    bool IsEnabled);

public sealed partial class WorkspacesViewModel : ObservableObject, IActivatableViewModel
{
    private readonly ILibraryRepository _repo;
    private readonly IAntigravityWorkspaceSyncService _syncService;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastService _toastService;

    private CancellationTokenSource? _pageCts;
    private bool _hasLoadedOnce;

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string BusyMessage { get; set; } = string.Empty;
    [ObservableProperty] public partial AppError? Error { get; set; }

    [ObservableProperty] public partial WorkspaceItem? SelectedWorkspace { get; set; }
    [ObservableProperty] public partial int EnabledRulesCount { get; set; }
    [ObservableProperty] public partial int EnabledSkillsCount { get; set; }

    public ObservableCollection<WorkspaceItem> Workspaces { get; } = [];
    public ObservableCollection<WorkspaceRuleToggleItem> RuleToggles { get; } = [];
    public ObservableCollection<WorkspaceSkillToggleItem> SkillToggles { get; } = [];

    public event EventHandler? WorkspacesChanged;
    public event EventHandler? AssignmentsChanged;

    public WorkspacesViewModel(
        ILibraryRepository repo,
        IAntigravityWorkspaceSyncService syncService,
        ILocalizationService loc,
        DialogService dialogService,
        ToastService toastService)
    {
        _repo = repo;
        _syncService = syncService;
        _loc = loc;
        _dialogService = dialogService;
        _toastService = toastService;
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadWorkspacesAsync(ct: _pageCts.Token);
    }

    public void Deactivate()
    {
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadWorkspacesAsync(ct: ct);

    public async Task LoadWorkspacesAsync(string? preferredWorkspaceId = null, CancellationToken ct = default)
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }

        Error = null;
        try
        {
            var res = await _repo.GetWorkspacesAsync(ct);
            if (res.IsFailure || res.Value is null)
            {
                Error = res.Error;
                IsLoading = false;
                return;
            }

            var targetId = preferredWorkspaceId ?? SelectedWorkspace?.Id;
            Workspaces.Clear();
            foreach (var ws in res.Value)
            {
                Workspaces.Add(ws);
            }

            var next = Workspaces.FirstOrDefault(w => w.Id == targetId) ?? Workspaces.FirstOrDefault();
            await SelectWorkspaceAsync(next, ct);
            _hasLoadedOnce = true;
            IsLoading = false;
            WorkspacesChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SelectWorkspaceAsync(WorkspaceItem? workspace, CancellationToken ct = default)
    {
        SelectedWorkspace = workspace;
        RuleToggles.Clear();
        SkillToggles.Clear();

        if (workspace is null)
        {
            EnabledRulesCount = 0;
            EnabledSkillsCount = 0;
            AssignmentsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var rulesRes = await _repo.SearchRulesAsync(ct: ct);
        var skillsRes = await _repo.SearchSkillsAsync(ct: ct);
        var ruleAssignRes = await _repo.GetWorkspaceRuleAssignmentsAsync(workspace.Id, ct);
        var skillAssignRes = await _repo.GetWorkspaceSkillAssignmentsAsync(workspace.Id, ct);

        if (rulesRes.IsFailure || skillsRes.IsFailure || ruleAssignRes.IsFailure || skillAssignRes.IsFailure)
        {
            Error = rulesRes.Error ?? skillsRes.Error ?? ruleAssignRes.Error ?? skillAssignRes.Error;
            return;
        }

        var enabledRuleIds = ruleAssignRes.Value!
            .Where(a => a.IsEnabled)
            .Select(a => a.RuleId)
            .ToHashSet(StringComparer.Ordinal);

        var enabledSkillIds = skillAssignRes.Value!
            .Where(a => a.IsEnabled)
            .Select(a => a.SkillId)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var r in rulesRes.Value!)
        {
            RuleToggles.Add(new WorkspaceRuleToggleItem(r, enabledRuleIds.Contains(r.Id)));
        }

        foreach (var s in skillsRes.Value!)
        {
            SkillToggles.Add(new WorkspaceSkillToggleItem(s, enabledSkillIds.Contains(s.Id)));
        }

        EnabledRulesCount = RuleToggles.Count(x => x.IsEnabled);
        EnabledSkillsCount = SkillToggles.Count(x => x.IsEnabled);
        AssignmentsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task AddProjectWorkspaceAsync(string folderPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        var folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(folderName))
        {
            folderName = folderPath;
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var ws = new WorkspaceItem(
            Id: $"ws_{Guid.NewGuid():N}",
            Name: folderName,
            RootPath: folderPath,
            IsGlobal: false,
            LastSyncedAt: null,
            CreatedAt: now,
            UpdatedAt: now);

        var res = await _repo.UpsertWorkspaceAsync(ws, ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return;
        }

        await LoadWorkspacesAsync(res.Value.Id, ct);
        _toastService.Show(_loc.GetString("Nav_Workspaces"), string.Format(_loc.GetString("Workspaces_AddedToast"), folderName), ToastSeverity.Success);
    }

    public async Task DeleteSelectedWorkspaceAsync(CancellationToken ct = default)
    {
        if (SelectedWorkspace is null || SelectedWorkspace.IsGlobal)
        {
            return;
        }

        var confirmed = await _dialogService.ShowConfirmAsync(
            _loc.GetString("Workspaces_DeleteConfirmTitle"),
            string.Format(_loc.GetString("Workspaces_DeleteConfirmMsg"), SelectedWorkspace.Name),
            _loc.GetString("Action_Delete"));
        if (!confirmed)
        {
            return;
        }

        var res = await _repo.DeleteWorkspaceAsync(SelectedWorkspace.Id, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        SelectedWorkspace = null;
        await LoadWorkspacesAsync(ct: ct);
    }

    public async Task ToggleRuleAsync(string ruleId, bool isEnabled, CancellationToken ct = default)
    {
        if (SelectedWorkspace is null)
        {
            return;
        }

        var res = await _repo.SetWorkspaceRuleEnabledAsync(SelectedWorkspace.Id, ruleId, isEnabled, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        for (var i = 0; i < RuleToggles.Count; i++)
        {
            if (RuleToggles[i].Rule.Id == ruleId)
            {
                RuleToggles[i] = RuleToggles[i] with { IsEnabled = isEnabled };
                break;
            }
        }

        EnabledRulesCount = RuleToggles.Count(x => x.IsEnabled);
    }

    public async Task ToggleSkillAsync(string skillId, bool isEnabled, CancellationToken ct = default)
    {
        if (SelectedWorkspace is null)
        {
            return;
        }

        var res = await _repo.SetWorkspaceSkillEnabledAsync(SelectedWorkspace.Id, skillId, isEnabled, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        for (var i = 0; i < SkillToggles.Count; i++)
        {
            if (SkillToggles[i].Skill.Id == skillId)
            {
                SkillToggles[i] = SkillToggles[i] with { IsEnabled = isEnabled };
                break;
            }
        }

        EnabledSkillsCount = SkillToggles.Count(x => x.IsEnabled);
    }

    public async Task ScanAndImportSelectedWorkspaceAsync(CancellationToken ct = default)
    {
        if (SelectedWorkspace is null)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = _loc.GetString("Workspaces_ScanningProgress");
        Error = null;
        try
        {
            var scanRes = await _syncService.ScanWorkspaceAsync(SelectedWorkspace.RootPath, SelectedWorkspace.IsGlobal, ct);
            if (scanRes.IsFailure || scanRes.Value is null)
            {
                Error = scanRes.Error;
                return;
            }

            if (scanRes.Value.Rules.Count == 0 && scanRes.Value.Skills.Count == 0)
            {
                _toastService.Show(_loc.GetString("Nav_Workspaces"), _loc.GetString("Workspaces_ScanEmptyToast"), ToastSeverity.Info);
                return;
            }

            var importRes = await _syncService.ImportScannedWorkspaceAsync(SelectedWorkspace.Id, scanRes.Value, ct);
            if (importRes.IsFailure || importRes.Value is null)
            {
                Error = importRes.Error;
                return;
            }

            await SelectWorkspaceAsync(SelectedWorkspace, ct);
            _toastService.Show(
                _loc.GetString("Nav_Workspaces"),
                string.Format(_loc.GetString("Workspaces_ScanImportedToast"), importRes.Value.RulesImported, importRes.Value.SkillsImported),
                ToastSeverity.Success);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    public async Task<Result<WorkspaceSyncDiffPreview, AppError>> PreviewSyncSelectedWorkspaceAsync(CancellationToken ct = default)
    {
        if (SelectedWorkspace is null)
        {
            return Result<WorkspaceSyncDiffPreview, AppError>.Fail(AppError.Create(ErrorCodes.ValidationRequiredField));
        }

        return await _syncService.PreviewSyncAsync(SelectedWorkspace.Id, ct);
    }

    public async Task<bool> ApplySyncSelectedWorkspaceAsync(CancellationToken ct = default)
    {
        if (SelectedWorkspace is null)
        {
            return false;
        }

        IsBusy = true;
        BusyMessage = _loc.GetString("Workspaces_SyncingProgress");
        Error = null;
        try
        {
            var res = await _syncService.ApplySyncAsync(SelectedWorkspace.Id, removeDisabledManagedFiles: true, ct);
            if (res.IsFailure || res.Value is null)
            {
                Error = res.Error;
                return false;
            }

            await LoadWorkspacesAsync(SelectedWorkspace.Id, ct);
            _toastService.Show(
                _loc.GetString("Nav_Workspaces"),
                string.Format(_loc.GetString("Workspaces_SyncSuccessToast"), res.Value.WrittenCount, res.Value.DeletedCount),
                ToastSeverity.Success);
            return true;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }
}
