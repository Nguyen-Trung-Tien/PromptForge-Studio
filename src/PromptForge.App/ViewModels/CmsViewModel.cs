using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;

namespace PromptForge.App.ViewModels;

public sealed partial class CmsViewModel : ObservableObject, INavigationGuard, IActivatableViewModel
{
    private static readonly Regex VariableRegex = new(@"\{\{([a-zA-Z0-9_]+)\}\}", RegexOptions.Compiled);

    private readonly IKnowledgeRepository _repo;
    private readonly ITemplateValidator _templateValidator;
    private readonly IGraphValidator _graphValidator;
    private readonly IDryRunSimulator _dryRunSimulator;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;
    private readonly ToastService _toast;

    private CancellationTokenSource? _pageCts;
    private CancellationTokenSource? _searchDebounceCts;
    private long _searchSequenceId;
    private Action<Action> _dispatchToUi = static a => a();
    private string _activePackId = "pack_core_v1";
    private string _baselineEditorMarkdown = string.Empty;
    private Dictionary<string, UserBlockOverride> _overrides = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial bool IsFilteredEmpty { get; set; }
    [ObservableProperty] public partial bool IsRulesEmpty { get; set; }
    [ObservableProperty] public partial AppError? FatalError { get; set; }
    [ObservableProperty] public partial bool HasUnsavedChanges { get; set; }

    [ObservableProperty] public partial string SearchQuery { get; set; } = string.Empty;
    [ObservableProperty] public partial string PlatformFilter { get; set; } = "ALL";
    [ObservableProperty] public partial string PhaseFilter { get; set; } = "ALL";
    [ObservableProperty] public partial FtsBlockSearchHit? SelectedHit { get; set; }
    [ObservableProperty] public partial string EditorMarkdown { get; set; } = string.Empty;
    [ObservableProperty] public partial string DetectedVariablesText { get; set; } = string.Empty;
    [ObservableProperty] public partial AppError? TemplateValidationError { get; set; }

    [ObservableProperty] public partial LogicRule? SelectedRule { get; set; }
    [ObservableProperty] public partial DryRunTrace? LatestDryRunTrace { get; set; }
    [ObservableProperty] public partial double LastSimulationMs { get; set; }

    public ObservableCollection<FtsBlockSearchHit> BlockHits { get; } = [];
    public ObservableCollection<LogicRule> Rules { get; } = [];

    public CmsViewModel(
        IKnowledgeRepository repo,
        ITemplateValidator templateValidator,
        IGraphValidator graphValidator,
        IDryRunSimulator dryRunSimulator,
        ILocalizationService loc,
        DialogService dialogs,
        ToastService toast)
    {
        _repo = repo;
        _templateValidator = templateValidator;
        _graphValidator = graphValidator;
        _dryRunSimulator = dryRunSimulator;
        _loc = loc;
        _dialogs = dialogs;
        _toast = toast;
    }

    public void SetUiDispatcher(Action<Action> dispatcher) => _dispatchToUi = dispatcher;

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadInitialAsync(_pageCts.Token);
    }

    public void Deactivate()
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        _searchDebounceCts = null;

        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadInitialAsync(ct);

    public async Task<bool> CanLeaveAsync()
    {
        if (!HasUnsavedChanges) return true;
        var choice = await _dialogs.ShowDirtyGuardAsync();
        if (choice == DirtyLeaveChoice.Stay) return false;
        if (choice == DirtyLeaveChoice.SaveAndLeave)
        {
            var saved = await SaveSelectedBlockOverrideAsync();
            if (!saved) return false;
        }

        HasUnsavedChanges = false;
        return true;
    }

    public void ScheduleFtsSearch(string query)
    {
        SearchQuery = query;
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        _searchDebounceCts = _pageCts is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(_pageCts.Token)
            : new CancellationTokenSource();

        var localCt = _searchDebounceCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200, localCt);
                await RunBlockSearchAsync(localCt);
            }
            catch (OperationCanceledException)
            {
            }
        }, localCt);
    }

    public async Task ResetFiltersAsync()
    {
        SearchQuery = string.Empty;
        PlatformFilter = "ALL";
        PhaseFilter = "ALL";
        await RunBlockSearchAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public void SelectBlock(FtsBlockSearchHit? hit)
    {
        SelectedHit = hit;
        HasUnsavedChanges = false;
        TemplateValidationError = null;

        if (hit is null)
        {
            _baselineEditorMarkdown = string.Empty;
            EditorMarkdown = string.Empty;
            DetectedVariablesText = string.Empty;
            return;
        }

        var content = _overrides.TryGetValue(hit.Block.Id, out var ovr)
            ? ovr.OverrideContentMd
            : hit.Block.ContentMd;

        _baselineEditorMarkdown = content;
        EditorMarkdown = content;
        ValidateEditorContent(content, isDirty: false);
    }

    public void OnEditorTextChanged(string text)
    {
        EditorMarkdown = text;
        var isDirty = SelectedHit is not null &&
                      !string.Equals(NormalizeLineEndings(text), NormalizeLineEndings(_baselineEditorMarkdown), StringComparison.Ordinal);
        ValidateEditorContent(text, isDirty);
    }

    private static string NormalizeLineEndings(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);

    private void ValidateEditorContent(string content, bool isDirty)
    {
        if (SelectedHit is null) return;
        HasUnsavedChanges = isDirty;

        var check = _templateValidator.Validate(content, SelectedHit.Block.Slug);
        TemplateValidationError = check.IsSuccess ? null : check.Error;

        var vars = VariableRegex.Matches(content)
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToList();
        DetectedVariablesText = vars.Count == 0 ? "-" : string.Join(", ", vars.Select(v => $"{{{{{v}}}}}"));
    }

    public async Task<bool> SaveSelectedBlockOverrideAsync()
    {
        if (SelectedHit is null) return false;
        var check = _templateValidator.Validate(EditorMarkdown, SelectedHit.Block.Slug);
        if (!check.IsSuccess)
        {
            TemplateValidationError = check.Error;
            FatalError = check.Error;
            return false;
        }

        var block = SelectedHit.Block;
        var ovr = new UserBlockOverride(
            block.Id,
            block.Version,
            block.ContentHash,
            EditorMarkdown,
            DateTimeOffset.UtcNow.ToString("O"));

        var res = await _repo.UpsertUserOverrideAsync(ovr);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return false;
        }

        _overrides[block.Id] = ovr;
        _baselineEditorMarkdown = EditorMarkdown;
        HasUnsavedChanges = false;
        _toast.Show(_loc.GetString("Cms_TabBlocks"), block.Slug, ToastSeverity.Success);
        await RunBlockSearchAsync(_pageCts?.Token ?? CancellationToken.None);
        return true;
    }

    public async Task ResetSelectedBlockToBaseAsync()
    {
        if (SelectedHit is null) return;
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Cms_ResetConfirmTitle"),
            _loc.GetString("Cms_ResetConfirmMsg"),
            _loc.GetString("Cms_ResetToBase"),
            isDanger: true);

        if (!confirmed) return;

        var res = await _repo.DeleteUserOverrideAsync(SelectedHit.Block.Id);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        _overrides.Remove(SelectedHit.Block.Id);
        _baselineEditorMarkdown = SelectedHit.Block.ContentMd;
        HasUnsavedChanges = false;
        EditorMarkdown = SelectedHit.Block.ContentMd;
        ValidateEditorContent(EditorMarkdown, isDirty: false);
        await RunBlockSearchAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public string ActivePackId => _activePackId;

    public async Task SaveRuleAsync(LogicRule rule)
    {
        FatalError = null;
        if (string.IsNullOrWhiteSpace(rule.TargetBlockId))
        {
            FatalError = AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "TargetBlockId is required.");
            return;
        }

        var astCheck = PromptForge.Domain.Rules.JsonAstEvaluator.Evaluate(rule.IfExprJson, new ProjectConfig());
        if (astCheck.IsFailure)
        {
            FatalError = astCheck.Error;
            return;
        }

        var candidateRules = Rules.Where(r => r.Id != rule.Id).Append(rule).ToList();
        var dagCheck = _graphValidator.ValidateAndTopoSort(candidateRules);
        if (!dagCheck.IsSuccess)
        {
            FatalError = dagCheck.Error;
            return;
        }

        var res = await _repo.UpsertLogicRuleAsync(rule);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        _toast.Show(_loc.GetString("Cms_TabRules"), rule.Id, ToastSeverity.Success);
        await LoadRulesAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public async Task DeleteRuleAsync(LogicRule rule)
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Cms_DeleteRuleConfirmTitle"),
            string.Format(_loc.GetString("Cms_DeleteRuleConfirmMsg"), rule.Id),
            _loc.GetString("Action_Delete"),
            isDanger: true);

        if (!confirmed) return;

        var res = await _repo.DeleteLogicRuleAsync(rule.Id);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        SelectedRule = null;
        await LoadRulesAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public async Task CreateCustomBlockAsync(string title, string slug, string phaseKey, string platformKey, string contentMd)
    {
        FatalError = null;
        var validation = _templateValidator.Validate(contentMd, slug);
        if (validation.IsFailure)
        {
            FatalError = validation.Error;
            return;
        }

        var normalized = contentMd.Replace("\r\n", "\n", StringComparison.Ordinal);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
        var block = new PromptBlock(
            Id: $"blk_custom_{Guid.NewGuid():N}"[..18],
            PackId: _activePackId,
            Slug: slug.Trim(),
            PhaseKey: phaseKey,
            PlatformKey: platformKey,
            Category: "custom",
            Title: title.Trim(),
            ContentMd: normalized,
            ContentHash: hash,
            Version: 1,
            IsActive: true,
            UpdatedAt: DateTimeOffset.UtcNow.ToString("O"));

        var res = await _repo.UpsertPromptBlockAsync(block);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        _toast.Show(_loc.GetString("Cms_TabBlocks"), block.Title, ToastSeverity.Success);
        await RunBlockSearchAsync(_pageCts?.Token ?? CancellationToken.None);
        var createdHit = BlockHits.FirstOrDefault(h => h.Block.Id == block.Id);
        if (createdHit is not null)
        {
            SelectBlock(createdHit);
        }
    }

    public async Task DeleteSelectedBlockAsync()
    {
        if (SelectedHit is null) return;
        var target = SelectedHit.Block;
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Cms_DeleteBlockBtn"),
            $"{target.Title} ({target.Slug})",
            _loc.GetString("Action_Delete"),
            isDanger: true);

        if (!confirmed) return;

        var res = await _repo.DeletePromptBlockAsync(target.Id);
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        HasUnsavedChanges = false;
        SelectedHit = null;
        await RunBlockSearchAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public async Task RunDryRunSimulationAsync(string platform, string infraMode, string stack)
    {
        FatalError = null;
        var sw = Stopwatch.StartNew();
        var cfg = new ProjectConfig
        {
            ProjectName = "DryRunSim",
            Platform = platform,
            InfraMode = infraMode,
            DesktopTopology = infraMode,
            Stack = stack
        };

        var res = await _dryRunSimulator.SimulateAsync(cfg, _activePackId, _pageCts?.Token ?? CancellationToken.None);
        sw.Stop();
        LastSimulationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);

        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            LatestDryRunTrace = null;
            return;
        }

        LatestDryRunTrace = res.Value;
    }

    private async Task LoadInitialAsync(CancellationToken ct)
    {
        IsLoading = true;
        FatalError = null;
        try
        {
            var packRes = await _repo.GetActivePackAsync(ct);
            if (packRes.IsSuccess && packRes.Value is not null)
            {
                _activePackId = packRes.Value.Id;
            }

            var ovrRes = await _repo.GetOverridesAsync(_activePackId, ct);
            _overrides = ovrRes.IsSuccess && ovrRes.Value is not null
                ? new Dictionary<string, UserBlockOverride>(ovrRes.Value, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, UserBlockOverride>(StringComparer.OrdinalIgnoreCase);

            await RunBlockSearchAsync(ct);
            await LoadRulesAsync(ct);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RunBlockSearchAsync(CancellationToken ct)
    {
        var seq = Interlocked.Increment(ref _searchSequenceId);
        var query = SearchQuery;
        var platform = PlatformFilter;
        var phase = PhaseFilter;

        var res = await _repo.SearchBlocksFtsAsync(_activePackId, query, platform, phase, null, ct);
        if (seq != Volatile.Read(ref _searchSequenceId) || ct.IsCancellationRequested)
        {
            return;
        }

        if (!res.IsSuccess || res.Value is null)
        {
            _dispatchToUi(() =>
            {
                if (seq != Volatile.Read(ref _searchSequenceId)) return;
                FatalError = res.Error;
            });
            return;
        }

        var hits = res.Value;
        _dispatchToUi(() =>
        {
            if (seq != Volatile.Read(ref _searchSequenceId)) return;
            BlockHits.Clear();
            foreach (var h in hits) BlockHits.Add(h);
            IsFilteredEmpty = BlockHits.Count == 0;
            if (SelectedHit is null || !BlockHits.Any(h => h.Block.Id == SelectedHit.Block.Id))
            {
                SelectBlock(BlockHits.FirstOrDefault());
            }
        });
    }

    private async Task LoadRulesAsync(CancellationToken ct)
    {
        var res = await _repo.GetRulesAsync(_activePackId, ct);
        if (res.IsSuccess && res.Value is not null)
        {
            Rules.Clear();
            foreach (var r in res.Value) Rules.Add(r);
            IsRulesEmpty = Rules.Count == 0;
            SelectedRule = Rules.FirstOrDefault();
        }
    }
}
