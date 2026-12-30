using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using PromptForge.App.Services;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.App.ViewModels;

public sealed partial class KnowledgeHubViewModel : ObservableObject, IActivatableViewModel
{
    public static string CurrentAppVersion { get; } =
        typeof(KnowledgeHubViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion?.Split('+')[0]
        ?? "1.0.1";

    private const long MaxAiFileBytes = 2L * 1024 * 1024;

    private readonly IKnowledgeRepository _repo;
    private readonly IKnowledgeSyncService _syncService;
    private readonly ITechRadarService _radarService;
    private readonly IAiKnowledgeIngestionService _aiService;
    private readonly IConfigService _configService;
    private readonly IBackgroundTaskRunner _taskRunner;
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;
    private readonly ToastService _toast;
    private readonly AppStateService _appState;

    private CancellationTokenSource? _pageCts;
    private readonly ConcurrentDictionary<string, byte> _ownedTaskIds = new(StringComparer.Ordinal);
    private List<TechRadarItem> _allRadarItems = [];
    private List<KnowledgeStagingItem> _allStagingItems = [];

    [ObservableProperty] public partial bool IsLoading { get; set; } = true;
    [ObservableProperty] public partial AppError? FatalError { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string BusyStatusText { get; set; } = string.Empty;
    [ObservableProperty] public partial int? BusyPercent { get; set; }

    [ObservableProperty] public partial KnowledgePack? ActivePack { get; set; }
    [ObservableProperty] public partial bool IsPackHistoryEmpty { get; set; }
    [ObservableProperty] public partial string SyncSourceUrl { get; set; } = string.Empty;
    [ObservableProperty] public partial string LastSyncSummaryText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool IsOfflineMode { get; set; }

    [ObservableProperty] public partial string RadarFilter { get; set; } = "ALL";
    [ObservableProperty] public partial bool IsRadarEmpty { get; set; }
    [ObservableProperty] public partial bool IsRadarFilteredEmpty { get; set; }

    [ObservableProperty] public partial string StagingStatusFilter { get; set; } = "PENDING";
    [ObservableProperty] public partial bool IsStagingEmpty { get; set; }
    [ObservableProperty] public partial bool IsStagingFilteredEmpty { get; set; }
    [ObservableProperty] public partial KnowledgeStagingItem? SelectedStagingItem { get; set; }
    [ObservableProperty] public partial string SelectedAiProvider { get; set; } = "ollama-compatible";
    [ObservableProperty] public partial string SelectedAiModel { get; set; } = "qwen2.5-coder:7b";

    private string _configuredOllamaModel = "qwen2.5-coder:7b";

    partial void OnSelectedAiProviderChanged(string value)
    {
        SelectedAiModel = GetDefaultModelForProvider(value);
    }

    public string GetDefaultModelForProvider(string provider) => provider switch
    {
        "openai" => "gpt-4.1-mini",
        "gemini" => "gemini-2.5-flash",
        "claude" => "claude-3-5-sonnet-latest",
        _ => string.IsNullOrWhiteSpace(_configuredOllamaModel) ? "qwen2.5-coder:7b" : _configuredOllamaModel
    };

    public ObservableCollection<PackHistoryRecord> PackHistory { get; } = [];
    public ObservableCollection<TechRadarItem> FilteredRadarItems { get; } = [];
    public ObservableCollection<KnowledgeStagingItem> FilteredStagingItems { get; } = [];

    public KnowledgeHubViewModel(
        IKnowledgeRepository repo,
        IKnowledgeSyncService syncService,
        ITechRadarService radarService,
        IAiKnowledgeIngestionService aiService,
        IConfigService configService,
        IBackgroundTaskRunner taskRunner,
        ILocalizationService loc,
        DialogService dialogs,
        ToastService toast,
        AppStateService appState)
    {
        _repo = repo;
        _syncService = syncService;
        _radarService = radarService;
        _aiService = aiService;
        _configService = configService;
        _taskRunner = taskRunner;
        _loc = loc;
        _dialogs = dialogs;
        _toast = toast;
        _appState = appState;
    }

    public async Task ActivateAsync(CancellationToken ct = default)
    {
        Deactivate();
        _pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await LoadAllAsync(_pageCts.Token);
    }

    public void Deactivate()
    {
        CancelActiveTask();
        _pageCts?.Cancel();
        _pageCts?.Dispose();
        _pageCts = null;
    }

    public Task RefreshAsync(CancellationToken ct = default) => LoadAllAsync(ct);

    public void CancelActiveTask()
    {
        foreach (var id in _ownedTaskIds.Keys.ToList())
        {
            _taskRunner.CancelTask(id);
        }
    }

    public async Task CheckPackUpdatesAsync(string? overrideSourcePath = null)
    {
        var source = string.IsNullOrWhiteSpace(overrideSourcePath) ? SyncSourceUrl.Trim() : overrideSourcePath.Trim();
        if (string.IsNullOrWhiteSpace(source))
        {
            _toast.Show(
                _loc.GetString("Hub_TabSync"),
                _loc.GetString("Hub_SyncSourcePlaceholder"),
                ToastSeverity.Warning);
            return;
        }

        FatalError = null;
        var taskId = $"pack_sync_{Guid.NewGuid():N}";
        _ownedTaskIds.TryAdd(taskId, 0);
        IsBusy = true;
        BusyStatusText = _loc.GetString("Hub_CheckUpdates");
        BusyPercent = null;

        try
        {
            var res = await _taskRunner.RunAsync(
                taskId,
                BackgroundTaskCategory.Network,
                async (progress, ct) =>
                {
                    progress.Report(new BackgroundTaskProgress(taskId, 25, source, BackgroundTaskStatus.Running));
                    var r = await _syncService.SyncPackAsync(source, CurrentAppVersion, ct);
                    progress.Report(new BackgroundTaskProgress(taskId, 100, source, BackgroundTaskStatus.Completed));
                    return r;
                },
                externalCt: _pageCts?.Token ?? CancellationToken.None);

            if (!res.IsSuccess || res.Value is null)
            {
                FatalError = res.Error;
                IsOfflineMode = res.Error?.Code == ErrorCodes.SyncNetworkError;
                return;
            }

            IsOfflineMode = false;

            var s = res.Value;
            LastSyncSummaryText = $"{s.OldVersion} -> {s.NewVersion} | Blocks: {s.UpdatedBlocks} | AutoMerged: {s.AutoMergedOverrides} | Conflicts: {s.StagedConflicts}";
            _toast.Show(_loc.GetString("Hub_TabSync"), LastSyncSummaryText, ToastSeverity.Success);
            await LoadAllAsync(_pageCts?.Token ?? CancellationToken.None);
        }
        finally
        {
            _ownedTaskIds.TryRemove(taskId, out _);
            IsBusy = !_ownedTaskIds.IsEmpty;
        }
    }

    public async Task RollbackPackAsync(PackHistoryRecord history)
    {
        var confirmed = await _dialogs.ShowConfirmAsync(
            _loc.GetString("Hub_RollbackConfirmTitle"),
            _loc.GetString("Hub_RollbackConfirmMsg"),
            _loc.GetString("Hub_RollbackBtn"),
            isDanger: true);

        if (!confirmed) return;

        FatalError = null;
        var taskId = $"pack_rollback_{Guid.NewGuid():N}";
        _ownedTaskIds.TryAdd(taskId, 0);
        IsBusy = true;
        BusyStatusText = _loc.GetString("Hub_RollbackBtn");
        BusyPercent = null;

        try
        {
            var res = await _taskRunner.RunAsync(
                taskId,
                BackgroundTaskCategory.Io,
                async (progress, ct) =>
                {
                    progress.Report(new BackgroundTaskProgress(taskId, 30, history.PackVersion, BackgroundTaskStatus.Running));
                    var r = await _syncService.RollbackPackAsync(history.Id, ct);
                    progress.Report(new BackgroundTaskProgress(taskId, 100, history.PackVersion, BackgroundTaskStatus.Completed));
                    return r;
                },
                externalCt: _pageCts?.Token ?? CancellationToken.None);

            if (!res.IsSuccess || res.Value is null)
            {
                FatalError = res.Error;
                IsOfflineMode = res.Error?.Code == ErrorCodes.SyncNetworkError;
                return;
            }

            IsOfflineMode = false;

            _toast.Show(_loc.GetString("Hub_TabSync"), $"Restored v{res.Value.RestoredVersion}", ToastSeverity.Success);
            await LoadAllAsync(_pageCts?.Token ?? CancellationToken.None);
        }
        finally
        {
            _ownedTaskIds.TryRemove(taskId, out _);
            IsBusy = !_ownedTaskIds.IsEmpty;
        }
    }

    public async Task ForceRefreshRadarAsync()
    {
        FatalError = null;
        var taskId = $"radar_{Guid.NewGuid():N}";
        _ownedTaskIds.TryAdd(taskId, 0);
        IsBusy = true;
        BusyStatusText = _loc.GetString("Hub_RadarForceRefresh");
        BusyPercent = 0;

        try
        {
            var res = await _taskRunner.RunAsync(
                taskId,
                BackgroundTaskCategory.Network,
                async (progress, ct) =>
                {
                    var radarProgress = new Progress<RadarScanProgress>(p =>
                    {
                        var pct = p.TotalCount > 0 ? p.CompletedCount * 100 / p.TotalCount : 0;
                        BusyPercent = pct;
                        BusyStatusText = $"{p.CurrentStackKey} ({p.CompletedCount}/{p.TotalCount})";
                        progress.Report(new BackgroundTaskProgress(taskId, pct, BusyStatusText, BackgroundTaskStatus.Running));
                    });
                    return await _radarService.RefreshRadarAsync(forceRefresh: true, radarProgress, ct);
                },
                externalCt: _pageCts?.Token ?? CancellationToken.None);

            if (!res.IsSuccess)
            {
                FatalError = res.Error;
            }
            else if (res.Value is not null)
            {
                _allRadarItems = res.Value.ToList();
                ApplyRadarFilter();
                _toast.Show(_loc.GetString("Hub_TabRadar"), $"{_allRadarItems.Count} stacks refreshed", ToastSeverity.Success);
            }
        }
        finally
        {
            _ownedTaskIds.TryRemove(taskId, out _);
            IsBusy = !_ownedTaskIds.IsEmpty;
            if (!IsBusy) BusyPercent = null;
        }
    }

    public async Task StageRadarProposalAsync(TechRadarItem item)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var payload = JsonSerializer.Serialize(new
        {
            stackKey = item.StackKey,
            recommendedVersion = item.RecommendedVersion,
            cveSeverity = item.CveSeverity,
            eolDate = item.EolDate,
            title = $"Upgrade {item.StackKey} to {item.RecommendedVersion}",
            contentMd = $"# Tech Radar Advisory: {item.StackKey}\nRecommended: `{item.RecommendedVersion}` (CVE: `{item.CveSeverity}`, EOL: `{item.EolDate ?? "N/A"}`)."
        });

        var staged = new KnowledgeStagingItem(
            Id: $"stg_radar_{Guid.NewGuid():N}"[..18],
            SourceType: "TECH_RADAR",
            TargetEntity: "TECH_RADAR_ITEM",
            TargetId: item.StackKey,
            DiffPayloadJson: payload,
            Status: "PENDING",
            ReviewNote: null,
            CreatedAt: now,
            ResolvedAt: null);

        var res = await _repo.EnqueueStagingItemsAsync(new[] { staged });
        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await LoadStagingAsync(_pageCts?.Token ?? CancellationToken.None);
        _toast.Show(_loc.GetString("Hub_TabStaging"), item.StackKey, ToastSeverity.Info);
    }

    public async Task IngestFileAsync(string filePath)
    {
        FatalError = null;
        if (!File.Exists(filePath)) return;

        var info = new FileInfo(filePath);
        if (info.Length > MaxAiFileBytes)
        {
            FatalError = AppError.Create(ErrorCodes.AiFileTooLarge, technicalDetail: $"{info.Length} bytes > 2MB.");
            return;
        }

        var taskId = $"ai_ingest_{Guid.NewGuid():N}";
        _ownedTaskIds.TryAdd(taskId, 0);
        IsBusy = true;
        BusyStatusText = Path.GetFileName(filePath);
        BusyPercent = null;

        try
        {
            var cfgRes = await _configService.LoadAsync();
            var baseUrl = cfgRes.IsSuccess && cfgRes.Value is not null ? cfgRes.Value.Config.LlmEndpoint : "http://localhost:11434/v1";
            var opts = new LlmRequestOptions(
                Model: SelectedAiModel,
                BaseUrl: SelectedAiProvider == "ollama-compatible" ? baseUrl : null,
                SecretKeyName: SelectedAiProvider switch
                {
                    "openai" => "openai_api_key",
                    "gemini" => "gemini_api_key",
                    "claude" => "claude_api_key",
                    _ => null
                });

            var res = await _taskRunner.RunAsync(
                taskId,
                BackgroundTaskCategory.Network,
                (_, ct) => _aiService.IngestDocumentAsync(filePath, SelectedAiProvider, opts, ct),
                externalCt: _pageCts?.Token ?? CancellationToken.None);

            if (!res.IsSuccess || res.Value is null)
            {
                // Avoid showing simultaneous Toast + ErrorPanel for the same AiKeyMissing error
                if (res.Error?.Code == ErrorCodes.AiKeyMissing)
                {
                    _toast.Show(
                        ErrorCodes.AiKeyMissing,
                        _loc.GetErrorMessage(res.Error),
                        ToastSeverity.Warning,
                        _loc.GetString("Action_OpenSettings"),
                        () => _appState.RequestNavigate("settings"));
                }
                else
                {
                    FatalError = res.Error;
                }

                return;
            }

            await LoadStagingAsync(_pageCts?.Token ?? CancellationToken.None);
            _toast.Show(_loc.GetString("Hub_TabStaging"), $"+{res.Value.StagedBlocksCount} blocks, +{res.Value.StagedRulesCount} rules", ToastSeverity.Success);
        }
        finally
        {
            _ownedTaskIds.TryRemove(taskId, out _);
            IsBusy = !_ownedTaskIds.IsEmpty;
        }
    }

    public async Task ApproveStagingAsync(KnowledgeStagingItem item, string? customMergedContent = null)
    {
        var audit = new AuditLogEntry(
            Guid.NewGuid().ToString("N"),
            "STAGING_APPROVED",
            item.TargetEntity,
            item.TargetId,
            JsonSerializer.Serialize(new { stagingId = item.Id, source = item.SourceType }),
            DateTimeOffset.UtcNow.ToString("O"));

        var res = await _repo.ResolveStagingItemAsync(
            item.Id,
            resolutionStatus: "MERGED",
            mergedContentMd: customMergedContent,
            reviewNote: "Approved via Knowledge Hub",
            expectedBaseVersion: null,
            auditLog: audit);

        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await LoadStagingAsync(_pageCts?.Token ?? CancellationToken.None);
        _toast.Show(_loc.GetString("Hub_TabStaging"), _loc.GetString("Hub_ApproveMerge"), ToastSeverity.Success);
    }

    public async Task RejectStagingAsync(KnowledgeStagingItem item, string reason = "Rejected by reviewer")
    {
        var audit = new AuditLogEntry(
            Guid.NewGuid().ToString("N"),
            "STAGING_REJECTED",
            item.TargetEntity,
            item.TargetId,
            JsonSerializer.Serialize(new { stagingId = item.Id, reason }),
            DateTimeOffset.UtcNow.ToString("O"));

        var res = await _repo.ResolveStagingItemAsync(
            item.Id,
            resolutionStatus: "REJECTED",
            mergedContentMd: null,
            reviewNote: reason,
            expectedBaseVersion: null,
            auditLog: audit);

        if (!res.IsSuccess)
        {
            FatalError = res.Error;
            return;
        }

        await LoadStagingAsync(_pageCts?.Token ?? CancellationToken.None);
    }

    public (string BaseOld, string IncomingNew, string UserOverride) ExtractThreeWayTexts(KnowledgeStagingItem item)
    {
        try
        {
            using var doc = JsonDocument.Parse(item.DiffPayloadJson);
            var r = doc.RootElement;
            var baseOld = TryGetFirstString(r, "baseOld", "baseContent") ?? string.Empty;
            var incoming = TryGetFirstString(r, "packNew", "incomingContent", "contentMd") ?? item.DiffPayloadJson;
            var userOvr = TryGetFirstString(r, "userOverride", "userOverrideContent") ?? string.Empty;
            return (baseOld, incoming, userOvr);
        }
        catch
        {
            return (string.Empty, item.DiffPayloadJson, string.Empty);
        }
    }

    private static string? TryGetFirstString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString();
            }
        }

        return null;
    }

    public void ApplyRadarFilter()
    {
        FilteredRadarItems.Clear();
        var eolCutoff = DateTimeOffset.UtcNow.AddDays(180);
        var filtered = _allRadarItems.Where(r => RadarFilter switch
        {
            "SAFE" => r.CveSeverity == "NONE",
            "CVE" => r.CveSeverity != "NONE",
            "EOL" => !string.IsNullOrWhiteSpace(r.EolDate) &&
                     DateTimeOffset.TryParse(r.EolDate, out var eolDate) &&
                     eolDate <= eolCutoff,
            _ => true
        }).ToList();

        foreach (var item in filtered)
        {
            FilteredRadarItems.Add(item);
        }

        IsRadarEmpty = _allRadarItems.Count == 0;
        IsRadarFilteredEmpty = _allRadarItems.Count > 0 && FilteredRadarItems.Count == 0;
    }

    public void ApplyStagingFilter()
    {
        FilteredStagingItems.Clear();
        var filtered = _allStagingItems
            .Where(s => StagingStatusFilter == "ALL" || s.Status.Equals(StagingStatusFilter, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var item in filtered)
        {
            FilteredStagingItems.Add(item);
        }

        IsStagingEmpty = _allStagingItems.Count == 0;
        IsStagingFilteredEmpty = _allStagingItems.Count > 0 && FilteredStagingItems.Count == 0;
        SelectedStagingItem = FilteredStagingItems.FirstOrDefault();
    }

    private async Task LoadAllAsync(CancellationToken ct)
    {
        IsLoading = true;
        FatalError = null;
        try
        {
            var cfgRes = await _configService.LoadAsync(ct);
            if (cfgRes.IsSuccess && cfgRes.Value is not null)
            {
                SyncSourceUrl = cfgRes.Value.Config.ActivePackRegistryUrl;
                _configuredOllamaModel = cfgRes.Value.Config.LlmModel;
                SelectedAiProvider = cfgRes.Value.Config.LlmProvider;
                SelectedAiModel = SelectedAiProvider == "ollama-compatible"
                    ? _configuredOllamaModel
                    : GetDefaultModelForProvider(SelectedAiProvider);
            }

            var packRes = await _repo.GetActivePackAsync(ct);
            if (packRes.IsSuccess)
            {
                ActivePack = packRes.Value;
                PackHistory.Clear();
                if (ActivePack is not null)
                {
                    var histRes = await _repo.GetPackHistoryListAsync(ActivePack.Id, ct);
                    if (histRes.IsSuccess && histRes.Value is not null)
                    {
                        foreach (var h in histRes.Value) PackHistory.Add(h);
                    }
                }

                IsPackHistoryEmpty = PackHistory.Count == 0;
            }

            var radarRes = await _radarService.GetCachedItemsAsync(ct);
            if (radarRes.IsSuccess && radarRes.Value is not null)
            {
                _allRadarItems = radarRes.Value.ToList();
                ApplyRadarFilter();
            }

            await LoadStagingAsync(ct);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadStagingAsync(CancellationToken ct)
    {
        var stagingRes = await _repo.GetStagingItemsAsync(null, ct);
        if (stagingRes.IsSuccess && stagingRes.Value is not null)
        {
            _allStagingItems = stagingRes.Value.ToList();
            var pendingCount = _allStagingItems.Count(s => s.Status.Equals("PENDING", StringComparison.OrdinalIgnoreCase));
            _appState.UpdatePendingStagingCount(pendingCount);
            ApplyStagingFilter();
        }
    }
}
