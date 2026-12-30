using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.App.ViewModels;

public sealed partial class PromptsViewModel : ObservableObject, INavigationGuard, IActivatableViewModel
{
    private readonly ILibraryRepository _repo;
    private readonly ITokenCounterService _tokenizer;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogService;
    private readonly ToastService _toastService;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _searchCts;
    private readonly Dictionary<string, string> _variableValues = new(StringComparer.Ordinal);
    private PromptItem? _savedBaseline;
    private bool _hasLoadedOnce;

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial bool IsFilteredEmpty { get; set; }
    [ObservableProperty] public partial AppError? Error { get; set; }
    [ObservableProperty] public partial bool HasUnsavedChanges { get; set; }
    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string SelectedCategory { get; set; } = "ALL";
    [ObservableProperty] public partial bool FavoritesOnly { get; set; }

    [ObservableProperty] public partial PromptItem? SelectedPrompt { get; set; }
    [ObservableProperty] public partial string EditorTitle { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorCategory { get; set; } = "General";
    [ObservableProperty] public partial string EditorTagsCsv { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorDescription { get; set; } = string.Empty;
    [ObservableProperty] public partial string EditorContent { get; set; } = string.Empty;
    [ObservableProperty] public partial bool EditorIsFavorite { get; set; }
    [ObservableProperty] public partial int TokenCount { get; set; }
    [ObservableProperty] public partial string RenderedPreview { get; set; } = string.Empty;
    [ObservableProperty] public partial int UnresolvedVarCount { get; set; }

    public ObservableCollection<PromptItem> Prompts { get; } = [];
    public ObservableCollection<string> Categories { get; } = ["ALL"];
    public ObservableCollection<string> DetectedVariables { get; } = [];
    public ObservableCollection<PromptVersionRecord> Versions { get; } = [];

    public event EventHandler? PromptListChanged;
    public event EventHandler? PreviewUpdated;

    public PromptsViewModel(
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
        await LoadPromptsAsync(ct: _pageCts.Token);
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

    public Task RefreshAsync(CancellationToken ct = default) => LoadPromptsAsync(ct: ct);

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
            return await SaveSelectedPromptAsync();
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
            await LoadPromptsAsync(ct: token);
        }
        catch (OperationCanceledException)
        {
            // Debounced
        }
    }

    public async Task LoadPromptsAsync(string? preferredPromptId = null, CancellationToken ct = default)
    {
        if (!_hasLoadedOnce)
        {
            IsLoading = true;
        }

        Error = null;

        try
        {
            var allRes = await _repo.SearchPromptsAsync(ct: ct);
            if (allRes.IsFailure || allRes.Value is null)
            {
                Error = allRes.Error;
                IsLoading = false;
                return;
            }

            var totalCount = allRes.Value.Count;
            var cats = allRes.Value
                .Select(p => p.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var nextCategories = new List<string>(cats.Count + 1) { "ALL" };
            nextCategories.AddRange(cats);
            if (!Categories.SequenceEqual(nextCategories, StringComparer.OrdinalIgnoreCase))
            {
                Categories.Clear();
                foreach (var c in nextCategories)
                {
                    Categories.Add(c);
                }
            }

            var hasFilter = !string.IsNullOrWhiteSpace(SearchQuery) ||
                            !SelectedCategory.Equals("ALL", StringComparison.OrdinalIgnoreCase) ||
                            FavoritesOnly;

            IReadOnlyList<PromptItem> filtered = allRes.Value;
            if (hasFilter)
            {
                var searchRes = await _repo.SearchPromptsAsync(SearchQuery, SelectedCategory, FavoritesOnly, ct);
                if (searchRes.IsFailure || searchRes.Value is null)
                {
                    Error = searchRes.Error;
                    IsLoading = false;
                    return;
                }

                filtered = searchRes.Value;
            }

            var targetId = preferredPromptId ?? SelectedPrompt?.Id;
            Prompts.Clear();
            foreach (var item in filtered)
            {
                Prompts.Add(item);
            }

            IsEmpty = totalCount == 0;
            IsFilteredEmpty = totalCount > 0 && Prompts.Count == 0;

            var nextSelection = Prompts.FirstOrDefault(p => p.Id == targetId) ?? Prompts.FirstOrDefault();
            await SelectPromptAsync(nextSelection, ct);
            _hasLoadedOnce = true;
            IsLoading = false;
            PromptListChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SelectPromptAsync(PromptItem? item, CancellationToken ct = default)
    {
        _savedBaseline = item;
        _variableValues.Clear();

        if (item is null)
        {
            EditorTitle = string.Empty;
            EditorCategory = "General";
            EditorTagsCsv = string.Empty;
            EditorDescription = string.Empty;
            EditorContent = string.Empty;
            EditorIsFavorite = false;
            Versions.Clear();
            HasUnsavedChanges = false;
            SelectedPrompt = null;
            RecomputeRenderAndTokens();
            return;
        }

        EditorTitle = item.Title;
        EditorCategory = item.Category;
        EditorTagsCsv = string.Join(", ", item.Tags);
        EditorDescription = item.Description;
        EditorContent = item.ContentMd;
        EditorIsFavorite = item.IsFavorite;
        HasUnsavedChanges = false;

        var verRes = await _repo.GetPromptVersionsAsync(item.Id, ct);
        Versions.Clear();
        if (verRes.IsSuccess && verRes.Value is not null)
        {
            foreach (var v in verRes.Value)
            {
                Versions.Add(v);
            }
        }

        SelectedPrompt = item;
        RecomputeRenderAndTokens();
    }

    public void UpdateEditorFields(string title, string category, string tagsCsv, string description, string content, bool isFavorite)
    {
        EditorTitle = title;
        EditorCategory = category;
        EditorTagsCsv = tagsCsv;
        EditorDescription = description;
        EditorContent = content;
        EditorIsFavorite = isFavorite;

        HasUnsavedChanges = _savedBaseline is null ||
                            !string.Equals(_savedBaseline.Title, title, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.Category, category, StringComparison.Ordinal) ||
                            !string.Equals(string.Join(", ", _savedBaseline.Tags), tagsCsv, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.Description, description, StringComparison.Ordinal) ||
                            !string.Equals(_savedBaseline.ContentMd, MarkdownNormalizer.NormalizeToLf(content), StringComparison.Ordinal) ||
                            _savedBaseline.IsFavorite != isFavorite;

        RecomputeRenderAndTokens();
    }

    public string GetVariableValue(string key) =>
        _variableValues.TryGetValue(key, out var val) ? val : string.Empty;

    public void SetVariableValue(string key, string value)
    {
        _variableValues[key] = value;
        RecomputeRenderAndTokens();
    }

    public void RecomputeRenderAndTokens()
    {
        var render = PromptVariableParser.Render(EditorContent, _variableValues);
        RenderedPreview = render.RenderedMarkdown;
        UnresolvedVarCount = render.UnresolvedVariables.Count;

        if (!DetectedVariables.SequenceEqual(render.Variables))
        {
            DetectedVariables.Clear();
            foreach (var v in render.Variables)
            {
                DetectedVariables.Add(v);
            }
        }

        TokenCount = _tokenizer.CountTokens(render.RenderedMarkdown, TokenizerEncoding.O200kBase).TokenCount;
        PreviewUpdated?.Invoke(this, EventArgs.Empty);
    }

    public async Task CreateNewPromptAsync(string? title = null, string? content = null, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var promptTitle = string.IsNullOrWhiteSpace(title) ? _loc.GetString("Prompts_DefaultNewTitle") : title.Trim();
        var body = content ?? "# {{topic}}\n\nHãy thực hiện yêu cầu sau cho **{{target}}**:\n- ";
        var item = new PromptItem(
            Id: $"prm_{Guid.NewGuid():N}",
            Slug: PromptVariableParser.Slugify(promptTitle, "prompt"),
            Title: promptTitle,
            Category: "General",
            Tags: new[] { "custom" },
            Description: string.Empty,
            ContentMd: body,
            IsFavorite: false,
            Version: 1,
            CreatedAt: now,
            UpdatedAt: now);

        var res = await _repo.UpsertPromptAsync(item, "Created", ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return;
        }

        SearchQuery = string.Empty;
        SelectedCategory = "ALL";
        FavoritesOnly = false;
        await LoadPromptsAsync(res.Value.Id, ct);
        _toastService.Show(_loc.GetString("Nav_Prompts"), _loc.GetString("Prompts_CreatedToast"), ToastSeverity.Success);
    }

    public async Task ImportPromptsBatchAsync(
        IReadOnlyList<(string Title, string Content)> files,
        CancellationToken ct = default)
    {
        if (files.Count == 0)
        {
            return;
        }

        string? lastId = null;
        var imported = 0;
        var now = DateTimeOffset.UtcNow.ToString("O");

        foreach (var (title, content) in files)
        {
            ct.ThrowIfCancellationRequested();
            var promptTitle = string.IsNullOrWhiteSpace(title) ? _loc.GetString("Prompts_DefaultNewTitle") : title.Trim();
            var item = new PromptItem(
                Id: $"prm_{Guid.NewGuid():N}",
                Slug: PromptVariableParser.Slugify(promptTitle, "prompt"),
                Title: promptTitle,
                Category: "Imported",
                Tags: new[] { "imported" },
                Description: string.Empty,
                ContentMd: content ?? string.Empty,
                IsFavorite: false,
                Version: 1,
                CreatedAt: now,
                UpdatedAt: now);

            var res = await _repo.UpsertPromptAsync(item, "Imported from Markdown", ct);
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
            SelectedCategory = "ALL";
            FavoritesOnly = false;
            await LoadPromptsAsync(lastId, ct);
            _toastService.Show(
                _loc.GetString("Nav_Prompts"),
                string.Format(_loc.GetString("Prompts_BatchImportedToast"), imported),
                ToastSeverity.Success);
        }
    }

    public async Task<bool> SaveSelectedPromptAsync(string? changeNote = null, CancellationToken ct = default)
    {
        if (SelectedPrompt is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(EditorTitle))
        {
            _toastService.Show(_loc.GetString("Nav_Prompts"), _loc.GetString("ERR_VALIDATION_REQUIRED_FIELD"), ToastSeverity.Warning);
            return false;
        }

        var tags = EditorTagsCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var updated = SelectedPrompt with
        {
            Title = EditorTitle.Trim(),
            Category = string.IsNullOrWhiteSpace(EditorCategory) ? "General" : EditorCategory.Trim(),
            Tags = tags,
            Description = EditorDescription.Trim(),
            ContentMd = EditorContent,
            IsFavorite = EditorIsFavorite
        };

        var res = await _repo.UpsertPromptAsync(updated, changeNote ?? "Updated", ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return false;
        }

        HasUnsavedChanges = false;
        await LoadPromptsAsync(res.Value.Id, ct);
        _toastService.Show(_loc.GetString("Nav_Prompts"), _loc.GetString("Prompts_SavedToast"), ToastSeverity.Success);
        return true;
    }

    public async Task DuplicateSelectedPromptAsync(CancellationToken ct = default)
    {
        if (SelectedPrompt is null)
        {
            return;
        }

        await CreateNewPromptAsync($"{SelectedPrompt.Title} (Copy)", SelectedPrompt.ContentMd, ct);
    }

    public async Task DeleteSelectedPromptAsync(CancellationToken ct = default)
    {
        if (SelectedPrompt is null)
        {
            return;
        }

        var confirmed = await _dialogService.ShowConfirmAsync(
            _loc.GetString("Prompts_DeleteConfirmTitle"),
            string.Format(_loc.GetString("Prompts_DeleteConfirmMsg"), SelectedPrompt.Title),
            _loc.GetString("Action_Delete"));
        if (!confirmed)
        {
            return;
        }

        var res = await _repo.DeletePromptAsync(SelectedPrompt.Id, ct);
        if (res.IsFailure)
        {
            Error = res.Error;
            return;
        }

        HasUnsavedChanges = false;
        SelectedPrompt = null;
        await LoadPromptsAsync(ct: ct);
        _toastService.Show(_loc.GetString("Nav_Prompts"), _loc.GetString("Prompts_DeletedToast"), ToastSeverity.Info);
    }

    public async Task RestoreVersionAsync(PromptVersionRecord version, CancellationToken ct = default)
    {
        if (SelectedPrompt is null)
        {
            return;
        }

        var res = await _repo.RestorePromptVersionAsync(SelectedPrompt.Id, version.Id, ct);
        if (res.IsFailure || res.Value is null)
        {
            Error = res.Error;
            return;
        }

        HasUnsavedChanges = false;
        await LoadPromptsAsync(res.Value.Id, ct);
        _toastService.Show(_loc.GetString("Nav_Prompts"), string.Format(_loc.GetString("Prompts_RestoredToast"), version.Version), ToastSeverity.Success);
    }

    public void ResetFilters()
    {
        SearchQuery = string.Empty;
        SelectedCategory = "ALL";
        FavoritesOnly = false;
        _ = LoadPromptsAsync();
    }
}
