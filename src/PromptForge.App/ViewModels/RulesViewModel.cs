using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.App.ViewModels;

public sealed partial class RulesViewModel : ObservableObject, INavigationGuard, IActivatableViewModel
{
    private readonly ILibraryRepository _repo;
    private readonly ITokenCounterService _tokenizer;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastService _toastService;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _searchCts;
    private AgentRuleItem? _savedBaseline;
    private bool _hasLoadedOnce;

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsFilteredEmpty { get; set; }
    [ObservableProperty] public partial AppError? Error { get; set; }
    [ObservableProperty] public partial bool HasUnsavedChanges { get; set; }

    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedKindFilter { get; set; } = "ALL";
    [ObservableProperty] public partial string SelectedScopeFilter { get; set; } = "ALL";

    [ObservableProperty] public partial AgentRuleItem? SelectedRule { get; set; }
    [ObservableProperty] public partial string EditorTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorFileName { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorDescription { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorRuleKind { get; set; } = AgentRuleKinds.RuleFile;
    [ObservableProperty] public partial string EditorScope { get; set; } = AssetScopes.Project;
    [ObservableProperty] public partial int EditorPriority { get; set; } = 100;
    [ObservableProperty] public partial string EditorContent { get; set; } = string.Empty;
    [ObservableProperty] public partial int TokenCount { get; set; }

    public ObservableCollection<AgentRuleItem> Rules { get; } = [];

    public event EventHandler? RulesChanged;

    public RulesViewModel(
        ILibraryRepository repo,
        ITokenCounterService tokenizer,
        ILocalizationService loc,
        DialogService dialogService,
        ToastService toastService)
    {
        _repo = repo;
        _tokenizer = tokenizer;
        _loc = loc;
        _dialogService = dialogService;
        _toastService = toastService;
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadRulesAsync(ct: _pageCts.Token);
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

    public Task RefreshAsync(CancellationToken ct = default) => LoadRulesAsync(ct: ct);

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
            return await SaveSelectedRuleAsync();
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
            await LoadRulesAsync(ct: token);
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
    }

    public async Task LoadRulesAsync(string? preferredRuleId = null, CancellationToken ct = default)
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }

        Error = null;
        try
        {
            var allRes = await _repo.SearchRulesAsync(ct: ct);
            if (allRes.IsFailure || allRes.Value is null)
            {
                Error = allRes.Error;
                IsLoading = false;
                return;
            }

            var totalCount = allRes.Value.Count;
            var hasFilter = !string.IsNullOrWhiteSpace(SearchQuery) ||
                            !SelectedKindFilter.Equals("ALL", StringComparison.OrdinalIgnoreCase) ||
                            !SelectedScopeFilter.Equals("ALL", StringComparison.OrdinalIgnoreCase);

            IReadOnlyList<AgentRuleItem> items = allRes.Value;
            if (hasFilter)
            {
                var res = await _repo.SearchRulesAsync(SearchQuery, SelectedKindFilter, SelectedScopeFilter, ct);
                if (res.IsFailure || res.Value is null)
                {
                    Error = res.Error;
                    IsLoading = false;
                    return;
                }

                items = res.Value;
            }

            var targetId = preferredRuleId ?? SelectedRule?.Id;
            Rules.Clear();
            foreach (var r in items)
            {
                Rules.Add(r);
            }

            IsEmpty = totalCount == 0;
            IsFilteredEmpty = totalCount > 0 && Rules.Count == 0;

            SelectRule(Rules.FirstOrDefault(r => r.Id == targetId) ?? Rules.FirstOrDefault());
            _hasLoadedOnce = true;
            IsLoading = false;
            RulesChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void SelectRule(AgentRuleItem? rule)
    {
        _savedBaseline = rule;

        if (rule is null)
        {
            EditorTitle = string.Empty;
            EditorFileName = string.Empty;
            EditorDescription = string.Empty;
            EditorRuleKind = AgentRuleKinds.RuleFile;
            EditorScope = AssetScopes.Project;
            EditorPriority = 100;
            EditorContent = string.Empty;
            TokenCount = 0;
            HasUnsavedChanges = false;
            SelectedRule = null;
            return;
        }

        EditorTitle = rule.Title;
        EditorFileName = rule.FileName;
        EditorDescription = rule.Description;
        EditorRuleKind = rule.RuleKind;
        EditorScope = rule.Scope;
        EditorPriority = rule.Priority;
        EditorContent = rule.ContentMd;
        TokenCount = _tokenizer.CountTokens(rule.ContentMd, TokenizerEncoding.O200kBase).TokenCount;
        HasUnsavedChanges = false;
        SelectedRule = rule;
    }

    public void UpdateEditorFields(string title, string fileName, string description, string ruleKind, string scope, int priority, string content)
    {
        EditorTitle = title;
        EditorFileName = ruleKind == AgentRuleKinds.AgentsMd ? "AGENTS.md" : fileName;
        EditorDescription = description;
        EditorRuleKind = ruleKind;
        EditorScope = scope;
        EditorPriority = priority;
        EditorContent = content;
        TokenCount = _tokenizer.CountTokens(content, TokenizerEncoding.O200kBase).TokenCount;

        HasUnsavedChanges = _savedBaseline is null ||
                            !string.Equals(_savedBaseline.Title, title, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.FileName, EditorFileName, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.Description, description, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.RuleKind, ruleKind, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.Scope, scope, StringComparison.Ordinal) ||
                            _savedBaseline.Priority != priority ||
                            !string.Equals(_savedBaseline.ContentMd, MarkdownNormalizer.NormalizeToLf(content), StringComparison.Ordinal);
    }

    public async Task CreateNewRuleAsync(string? title = null, string? fileName = null, string? content = null, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var ruleTitle = string.IsNullOrWhiteSpace(title) ? _loc.GetString("Rules_DefaultNewTitle") : title.Trim();
        var ruleFile = string.IsNullOrWhiteSpace(fileName) ? "10-custom-rule.md" : fileName.Trim();
        var ruleKind = ruleFile.Equals("AGENTS.md", StringComparison.OrdinalIgnoreCase)
            ? AgentRuleKinds.AgentsMd
            : AgentRuleKinds.RuleFile;
        var body = content ?? $"# {ruleTitle}\n\n- Quy tắc 1: ...\n- Quy tắc 2: ...\n";

        var rule = new AgentRuleItem(
            Id: $"rul_{Guid.NewGuid():N}",
            Slug: PromptVariableParser.Slugify(Path.GetFileNameWithoutExtension(ruleFile), "rule"),
            FileName: ruleFile,
            Title: ruleTitle,
            Description: string.Empty,
            RuleKind: ruleKind,
            Scope: AssetScopes.Project,
            Priority: 50,
            ContentMd: body,
            ContentHash: MarkdownNormalizer.ComputeSha256Lf(body),
            Version: 1,
            CreatedAt: now,
            UpdatedAt: now);

        var res = await _repo.UpsertRuleAsync(rule, ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return;
        }

        SearchQuery = string.Empty;
        SelectedKindFilter = "ALL";
        SelectedScopeFilter = "ALL";
        await LoadRulesAsync(res.Value.Id, ct);
        _toastService.Show(_loc.GetString("Nav_Rules"), _loc.GetString("Rules_CreatedToast"), ToastSeverity.Success);
    }

    public async Task ImportRulesBatchAsync(
        IReadOnlyList<(string Title, string FileName, string Content)> files,
        CancellationToken ct = default)
    {
        if (files.Count == 0)
        {
            return;
        }

        string? lastId = null;
        var imported = 0;
        var now = DateTimeOffset.UtcNow.ToString("O");

        foreach (var (title, fileName, content) in files)
        {
            ct.ThrowIfCancellationRequested();
            var ruleTitle = string.IsNullOrWhiteSpace(title) ? _loc.GetString("Rules_DefaultNewTitle") : title.Trim();
            var ruleFile = string.IsNullOrWhiteSpace(fileName) ? "10-imported-rule.md" : fileName.Trim();
            var ruleKind = ruleFile.Equals("AGENTS.md", StringComparison.OrdinalIgnoreCase)
                ? AgentRuleKinds.AgentsMd
                : AgentRuleKinds.RuleFile;
            var body = content ?? string.Empty;

            var rule = new AgentRuleItem(
                Id: $"rul_{Guid.NewGuid():N}",
                Slug: PromptVariableParser.Slugify(Path.GetFileNameWithoutExtension(ruleFile), "rule"),
                FileName: ruleFile,
                Title: ruleTitle,
                Description: string.Empty,
                RuleKind: ruleKind,
                Scope: AssetScopes.Project,
                Priority: 50 + (imported * 5),
                ContentMd: body,
                ContentHash: MarkdownNormalizer.ComputeSha256Lf(body),
                Version: 1,
                CreatedAt: now,
                UpdatedAt: now);

            var res = await _repo.UpsertRuleAsync(rule, ct);
            if (res.IsFailure || res.Value is null)
            {
                Error = res.Error;
                break;
            }

            lastId = res.Value.Id;
            imported++;
        }

        if (imported > 0)
        {
            SearchQuery = string.Empty;
            SelectedKindFilter = "ALL";
            SelectedScopeFilter = "ALL";
            await LoadRulesAsync(lastId, ct);
            _toastService.Show(
                _loc.GetString("Nav_Rules"),
                string.Format(_loc.GetString("Rules_BatchImportedToast"), imported),
                ToastSeverity.Success);
        }
    }

    public async Task<bool> SaveSelectedRuleAsync(CancellationToken ct = default)
    {
        if (SelectedRule is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(EditorTitle))
        {
            _toastService.Show(_loc.GetString("Nav_Rules"), _loc.GetString("ERR_VALIDATION_REQUIRED_FIELD"), ToastSeverity.Warning);
            return false;
        }

        var updated = SelectedRule with
        {
            Title = EditorTitle.Trim(),
            FileName = EditorRuleKind == AgentRuleKinds.AgentsMd ? "AGENTS.md" : EditorFileName.Trim(),
            Description = EditorDescription.Trim(),
            RuleKind = EditorRuleKind,
            Scope = EditorScope,
            Priority = EditorPriority,
            ContentMd = EditorContent
        };

        var res = await _repo.UpsertRuleAsync(updated, ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return false;
        }

        HasUnsavedChanges = false;
        await LoadRulesAsync(res.Value.Id, ct);
        _toastService.Show(_loc.GetString("Nav_Rules"), _loc.GetString("Rules_SavedToast"), ToastSeverity.Success);
        return true;
    }

    public async Task DeleteSelectedRuleAsync(CancellationToken ct = default)
    {
        if (SelectedRule is null)
        {
            return;
        }

        var confirmed = await _dialogService.ShowConfirmAsync(
            _loc.GetString("Rules_DeleteConfirmTitle"),
            string.Format(_loc.GetString("Rules_DeleteConfirmMsg"), SelectedRule.Title),
            _loc.GetString("Action_Delete"));
        if (!confirmed)
        {
            return;
        }

        var res = await _repo.DeleteRuleAsync(SelectedRule.Id, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        HasUnsavedChanges = false;
        SelectedRule = null;
        await LoadRulesAsync(ct: ct);
        _toastService.Show(_loc.GetString("Nav_Rules"), _loc.GetString("Rules_DeletedToast"), ToastSeverity.Info);
    }

    public void ResetFilters()
    {
        SearchQuery = string.Empty;
        SelectedKindFilter = "ALL";
        SelectedScopeFilter = "ALL";
        _ = LoadRulesAsync();
    }
}
