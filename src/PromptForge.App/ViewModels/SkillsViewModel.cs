using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Text;

namespace PromptForge.App.ViewModels;

public sealed partial class SkillsViewModel : ObservableObject, INavigationGuard, IActivatableViewModel
{
    private readonly ILibraryRepository _repo;
    private readonly IAntigravityWorkspaceSyncService _syncService;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastService _toastService;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _searchCts;
    private string _savedFileBaseline = string.Empty;
    private SkillItem? _savedSkillBaseline;
    private bool _hasLoadedOnce;

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsFilteredEmpty { get; set; }
    [ObservableProperty] public partial AppError? Error { get; set; }
    [ObservableProperty] public partial bool HasUnsavedChanges { get; set; }

    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedScopeFilter { get; set; } = "ALL";

    [ObservableProperty] public partial SkillItem? SelectedSkill { get; set; }
    [ObservableProperty] public partial SkillFileItem? SelectedFile { get; set; }

    [ObservableProperty] public partial string EditorSlug { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorName { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorDescription { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorScope { get; set; } = AssetScopes.Project;
    [ObservableProperty] public partial string EditorFileContent { get; set; } = string.Empty;

    public ObservableCollection<SkillItem> Skills { get; } = [];
    public ObservableCollection<SkillFileItem> SkillFiles { get; } = [];

    public event EventHandler? SkillsChanged;
    public event EventHandler? SkillFilesChanged;

    public SkillsViewModel(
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
        await LoadSkillsAsync(ct: _pageCts.Token);
    }

    public void Deactivate()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;

        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadSkillsAsync(ct: ct);

    public async Task<bool> CanLeaveAsync()
    {
        if (!HasUnsavedChanges)
        {
            return true;
        }

        var choice = await _dialogService.ShowDirtyGuardAsync();
        if (choice == DirtyLeaveChoice.Stay)
        {
            return false;
        }

        if (choice == DirtyLeaveChoice.SaveAndLeave)
        {
            return await SaveCurrentAsync();
        }

        HasUnsavedChanges = false;
        return true;
    }

    public void ScheduleSearch()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;
        _ = RunDebouncedSearchAsync(token);
    }

    private async Task RunDebouncedSearchAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(160, token);
            await LoadSkillsAsync(ct: token);
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
    }

    public async Task LoadSkillsAsync(string? preferredSkillId = null, string? preferredFilePath = null, CancellationToken ct = default)
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }

        Error = null;
        try
        {
            var allRes = await _repo.SearchSkillsAsync(ct: ct);
            if (allRes.IsFailure || allRes.Value is null)
            {
                Error = allRes.Error;
                IsLoading = false;
                return;
            }

            var totalCount = allRes.Value.Count;
            var hasFilter = !string.IsNullOrWhiteSpace(SearchQuery) ||
                            !SelectedScopeFilter.Equals("ALL", StringComparison.OrdinalIgnoreCase);

            IReadOnlyList<SkillItem> items = allRes.Value;
            if (hasFilter)
            {
                var res = await _repo.SearchSkillsAsync(SearchQuery, SelectedScopeFilter, ct);
                if (res.IsFailure || res.Value is null)
                {
                    Error = res.Error;
                    IsLoading = false;
                    return;
                }

                items = res.Value;
            }

            var targetId = preferredSkillId ?? SelectedSkill?.Id;
            Skills.Clear();
            foreach (var s in items)
            {
                Skills.Add(s);
            }

            IsEmpty = totalCount == 0;
            IsFilteredEmpty = totalCount > 0 && Skills.Count == 0;

            var next = Skills.FirstOrDefault(s => s.Id == targetId) ?? Skills.FirstOrDefault();
            await SelectSkillAsync(next, preferredFilePath, ct);
            _hasLoadedOnce = true;
            IsLoading = false;
            SkillsChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SelectSkillAsync(SkillItem? skill, string? preferredFilePath = null, CancellationToken ct = default)
    {
        _savedSkillBaseline = skill;

        if (skill is null)
        {
            EditorSlug = string.Empty;
            EditorName = string.Empty;
            EditorDescription = string.Empty;
            EditorScope = AssetScopes.Project;
            SkillFiles.Clear();
            EditorFileContent = string.Empty;
            _savedFileBaseline = string.Empty;
            SelectedFile = null;
            SelectedSkill = null;
            HasUnsavedChanges = false;
            SkillFilesChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        EditorSlug = skill.Slug;
        EditorName = skill.Name;
        EditorDescription = skill.Description;
        EditorScope = skill.Scope;

        var filesRes = await _repo.GetSkillFilesAsync(skill.Id, ct);
        SkillFiles.Clear();
        if (filesRes.IsSuccess && filesRes.Value is not null)
        {
            foreach (var f in filesRes.Value)
            {
                SkillFiles.Add(f);
            }
        }

        SelectedSkill = skill;
        var nextFile = !string.IsNullOrWhiteSpace(preferredFilePath)
            ? SkillFiles.FirstOrDefault(f => f.RelativePath.Equals(preferredFilePath, StringComparison.OrdinalIgnoreCase)) ?? SkillFiles.FirstOrDefault()
            : SkillFiles.FirstOrDefault();
        SelectSkillFile(nextFile);
        HasUnsavedChanges = false;
        SkillFilesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SelectSkillFile(SkillFileItem? file)
    {
        EditorFileContent = file?.ContentText ?? string.Empty;
        _savedFileBaseline = EditorFileContent;
        SelectedFile = file;
        RecomputeDirty();
    }

    public void UpdateMetaAndContent(string slug, string name, string description, string scope, string fileContent)
    {
        EditorSlug = slug;
        EditorName = name;
        EditorDescription = description;
        EditorScope = scope;
        EditorFileContent = fileContent;
        RecomputeDirty();
    }

    private void RecomputeDirty()
    {
        var metaChanged = _savedSkillBaseline is not null &&
                          (!string.Equals(_savedSkillBaseline.Slug, EditorSlug, StringComparison.Ordinal) ||
                           !string.Equals(_savedSkillBaseline.Name, EditorName, StringComparison.Ordinal) ||
                           !string.Equals(_savedSkillBaseline.Description, EditorDescription, StringComparison.Ordinal) ||
                           !string.Equals(_savedSkillBaseline.Scope, EditorScope, StringComparison.Ordinal));
        var fileChanged = !string.Equals(
            MarkdownNormalizer.NormalizeToLf(_savedFileBaseline),
            MarkdownNormalizer.NormalizeToLf(EditorFileContent),
            StringComparison.Ordinal);
        HasUnsavedChanges = metaChanged || fileChanged;
    }

    public async Task CreateNewSkillAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var defaultName = _loc.GetString("Skills_DefaultNewName");
        var slug = PromptVariableParser.Slugify(defaultName, "new-skill");

        var skill = new SkillItem(
            Id: $"skl_{Guid.NewGuid():N}",
            Slug: slug,
            Name: defaultName,
            Description: _loc.GetString("Skills_DefaultNewDesc"),
            Scope: AssetScopes.Project,
            Tags: Array.Empty<string>(),
            Version: 1,
            CreatedAt: now,
            UpdatedAt: now);

        var saveRes = await _repo.UpsertSkillAsync(skill, ct);
        if (saveRes.IsFailure || saveRes.Value is null)
        {
            Error = saveRes.Error;
            return;
        }

        var skillMd = SkillFrontmatterParser.BuildSkillMarkdown(
            saveRes.Value.Slug,
            saveRes.Value.Description,
            $"# {saveRes.Value.Name}\n\n## Mục tiêu\nMô tả ngắn gọn khi nào AI Agent nên kích hoạt skill này.\n\n## Quy trình thực hiện\n1. Bước 1\n2. Bước 2\n");

        await _repo.UpsertSkillFileAsync(
            new SkillFileItem(string.Empty, saveRes.Value.Id, "SKILL.md", skillMd, MarkdownNormalizer.ComputeSha256Lf(skillMd), now),
            ct);

        SearchQuery = string.Empty;
        SelectedScopeFilter = "ALL";
        await LoadSkillsAsync(saveRes.Value.Id, "SKILL.md", ct);
        _toastService.Show(_loc.GetString("Nav_Skills"), _loc.GetString("Skills_CreatedToast"), ToastSeverity.Success);
    }

    public async Task<bool> SaveCurrentAsync(CancellationToken ct = default)
    {
        if (SelectedSkill is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(EditorName))
        {
            _toastService.Show(_loc.GetString("Nav_Skills"), _loc.GetString("ERR_VALIDATION_REQUIRED_FIELD"), ToastSeverity.Warning);
            return false;
        }

        var updatedSkill = SelectedSkill with
        {
            Slug = string.IsNullOrWhiteSpace(EditorSlug) ? PromptVariableParser.Slugify(EditorName, "skill") : EditorSlug.Trim(),
            Name = EditorName.Trim(),
            Description = EditorDescription.Trim(),
            Scope = EditorScope
        };

        var skillRes = await _repo.UpsertSkillAsync(updatedSkill, ct);
        if (skillRes.IsFailure || skillRes.Value is null)
        {
            Error = skillRes.Error;
            return false;
        }

        var currentFilePath = SelectedFile?.RelativePath;
        if (SelectedFile is not null)
        {
            var fileRes = await _repo.UpsertSkillFileAsync(
                SelectedFile with { ContentText = EditorFileContent },
                ct);
            if (fileRes.IsFailure)
            {
                Error = fileRes.Error;
                return false;
            }
        }

        HasUnsavedChanges = false;
        await LoadSkillsAsync(skillRes.Value.Id, currentFilePath, ct);

        _toastService.Show(_loc.GetString("Nav_Skills"), _loc.GetString("Skills_SavedToast"), ToastSeverity.Success);
        return true;
    }

    public async Task AddFileToSelectedSkillAsync(string relativePath, CancellationToken ct = default)
    {
        if (SelectedSkill is null || string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        var cleanPath = relativePath.Replace('\\', '/').Trim().TrimStart('/');
        if (cleanPath.Contains("..", StringComparison.Ordinal))
        {
            _toastService.Show(_loc.GetString("Nav_Skills"), _loc.GetString("ERR_IO_PATH_DENIED"), ToastSeverity.Error);
            return;
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var defaultContent = cleanPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            ? $"# {Path.GetFileNameWithoutExtension(cleanPath)}\n\n"
            : string.Empty;

        var res = await _repo.UpsertSkillFileAsync(
            new SkillFileItem(string.Empty, SelectedSkill.Id, cleanPath, defaultContent, MarkdownNormalizer.ComputeSha256Lf(defaultContent), now),
            ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        await SelectSkillAsync(SelectedSkill, cleanPath, ct);
    }

    public async Task DeleteSelectedFileAsync(CancellationToken ct = default)
    {
        if (SelectedSkill is null || SelectedFile is null)
        {
            return;
        }

        if (SelectedFile.RelativePath.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase))
        {
            _toastService.Show(_loc.GetString("Nav_Skills"), _loc.GetString("Skills_CannotDeleteSkillMd"), ToastSeverity.Warning);
            return;
        }

        var res = await _repo.DeleteSkillFileAsync(SelectedSkill.Id, SelectedFile.RelativePath, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        await SelectSkillAsync(SelectedSkill, ct: ct);
    }

    public async Task DeleteSelectedSkillAsync(CancellationToken ct = default)
    {
        if (SelectedSkill is null)
        {
            return;
        }

        var confirmed = await _dialogService.ShowConfirmAsync(
            _loc.GetString("Skills_DeleteConfirmTitle"),
            string.Format(_loc.GetString("Skills_DeleteConfirmMsg"), SelectedSkill.Name),
            _loc.GetString("Action_Delete"));
        if (!confirmed)
        {
            return;
        }

        var res = await _repo.DeleteSkillAsync(SelectedSkill.Id, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        HasUnsavedChanges = false;
        SelectedSkill = null;
        await LoadSkillsAsync(ct: ct);
        _toastService.Show(_loc.GetString("Nav_Skills"), _loc.GetString("Skills_DeletedToast"), ToastSeverity.Info);
    }

    public async Task ImportSkillFolderAsync(string folderPath, CancellationToken ct = default)
    {
        var res = await _syncService.ImportSkillFolderAsync(folderPath, AssetScopes.Project, ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return;
        }

        await LoadSkillsAsync(res.Value.Id, "SKILL.md", ct);
        _toastService.Show(_loc.GetString("Nav_Skills"), string.Format(_loc.GetString("Skills_ImportedToast"), res.Value.Name), ToastSeverity.Success);
    }

    public async Task ExportSelectedSkillFolderAsync(string destinationParentFolder, CancellationToken ct = default)
    {
        if (SelectedSkill is null)
        {
            return;
        }

        var res = await _syncService.ExportSkillFolderAsync(SelectedSkill.Id, destinationParentFolder, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        _toastService.Show(_loc.GetString("Nav_Skills"), string.Format(_loc.GetString("Skills_ExportedToast"), res.Value), ToastSeverity.Success);
    }

    public void ResetFilters()
    {
        SearchQuery = string.Empty;
        SelectedScopeFilter = "ALL";
        _ = LoadSkillsAsync();
    }
}
