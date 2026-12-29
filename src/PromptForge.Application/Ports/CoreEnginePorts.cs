using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

namespace PromptForge.Application.Ports;

public interface IKnowledgeRepository
{
    Task<Result<KnowledgePack?, AppError>> GetActivePackAsync(CancellationToken ct = default);
    Task<Result<KnowledgePack?, AppError>> GetPackByIdAsync(string packId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<PromptBlock>, AppError>> GetBlocksAsync(string packId, CancellationToken ct = default);
    Task<Result<IReadOnlyDictionary<string, UserBlockOverride>, AppError>> GetOverridesAsync(string packId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<LogicRule>, AppError>> GetRulesAsync(string packId, CancellationToken ct = default);
    Task<Result<PackHistoryRecord?, AppError>> GetPackHistoryByIdAsync(string historyId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<TechRadarItem>, AppError>> GetTechRadarItemsAsync(CancellationToken ct = default);
    Task<Result<IReadOnlyList<KnowledgeStagingItem>, AppError>> GetStagingItemsAsync(string? status = null, CancellationToken ct = default);
    Task<Result<IReadOnlyList<AuditLogEntry>, AppError>> GetAuditLogsAsync(int limit = 50, CancellationToken ct = default);
    Task<Result<IReadOnlyList<PackHistoryRecord>, AppError>> GetPackHistoryListAsync(string packId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<FtsBlockSearchHit>, AppError>> SearchBlocksFtsAsync(
        string packId,
        string? rawQuery,
        string? platformKey = null,
        string? phaseKey = null,
        bool? overriddenOnly = null,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> UpsertPromptBlockAsync(PromptBlock block, CancellationToken ct = default);
    Task<Result<Unit, AppError>> DeletePromptBlockAsync(string blockId, CancellationToken ct = default);
    Task<Result<Unit, AppError>> UpdatePackManifestAsync(string packId, string manifestJson, string manifestHash, CancellationToken ct = default);
    Task<Result<Unit, AppError>> UpsertUserOverrideAsync(UserBlockOverride userOverride, CancellationToken ct = default);
    Task<Result<Unit, AppError>> DeleteUserOverrideAsync(string blockId, CancellationToken ct = default);
    Task<Result<Unit, AppError>> UpsertLogicRuleAsync(LogicRule rule, CancellationToken ct = default);
    Task<Result<Unit, AppError>> DeleteLogicRuleAsync(string ruleId, CancellationToken ct = default);
    Task<Result<Unit, AppError>> ResolveStagingItemAsync(
        string stagingId,
        string resolutionStatus,
        string? mergedContentMd,
        string? reviewNote,
        int? expectedBaseVersion,
        AuditLogEntry auditLog,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<ProjectRecord>, AppError>> GetProjectsAsync(CancellationToken ct = default);
    Task<Result<ProjectRecord?, AppError>> GetProjectByIdAsync(string projectId, CancellationToken ct = default);
    Task<Result<ProjectRecord, AppError>> UpsertProjectAsync(
        ProjectRecord project,
        int? expectedVersion = null,
        CancellationToken ct = default);
    Task<Result<Unit, AppError>> DeleteProjectAsync(string projectId, CancellationToken ct = default);

    Task<Result<IReadOnlyList<CompiledRunRecord>, AppError>> GetCompiledRunsAsync(string projectId, CancellationToken ct = default);
    Task<Result<Unit, AppError>> SaveCompiledRunAsync(CompiledRunRecord run, CancellationToken ct = default);
    Task<Result<Unit, AppError>> UpdateCompiledRunChecklistAsync(
        string runId,
        string phaseChecklistJson,
        CancellationToken ct = default);
    Task<Result<Unit, AppError>> SavePackHistoryAsync(PackHistoryRecord history, CancellationToken ct = default);
    Task<Result<Unit, AppError>> ApplyPackUpdateAsync(
        KnowledgePack updatedPack,
        IReadOnlyList<PromptBlock> updatedBlocks,
        IReadOnlyList<LogicRule> updatedRules,
        IReadOnlyList<UserBlockOverride> autoMergedOverrides,
        IReadOnlyList<KnowledgeStagingItem> stagedConflicts,
        AuditLogEntry auditLog,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> RestorePackSnapshotAsync(
        PackSnapshot snapshot,
        AuditLogEntry auditLog,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> UpsertTechRadarItemsAsync(
        IReadOnlyList<TechRadarItem> items,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> EnqueueStagingItemsAsync(
        IReadOnlyList<KnowledgeStagingItem> items,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> AppendAuditLogAsync(AuditLogEntry entry, CancellationToken ct = default);
}

public interface IRuleEngineService
{
    Task<Result<RuleEvaluationResult, AppError>> EvaluateAsync(
        ProjectConfig config,
        string packId,
        CancellationToken ct = default);
}

public interface IDryRunSimulator
{
    Task<Result<DryRunTrace, AppError>> SimulateAsync(
        ProjectConfig hypotheticalConfig,
        string packId,
        CancellationToken ct = default);
}

public interface ITemplateValidator
{
    Result<Unit, AppError> Validate(string contentMd, string blockSlug);
}

public interface IPromptCompilerService
{
    Task<Result<CompiledPromptBundle, AppError>> CompileAsync(
        ProjectConfig config,
        string packId,
        TokenizerEncoding encoding = TokenizerEncoding.O200kBase,
        CancellationToken ct = default);

    Result<CompiledPromptBundle, AppError> CompileInMemory(
        ProjectConfig config,
        KnowledgePackManifest manifest,
        IReadOnlyList<PromptBlock> orderedBlocks,
        IReadOnlyDictionary<string, UserBlockOverride> overrides,
        IReadOnlyList<RuleWarning>? warnings = null,
        TokenizerEncoding encoding = TokenizerEncoding.O200kBase);
}

public interface ICrossPhaseContractLinter
{
    Result<LintReport, AppError> Lint(CompiledPromptBundle bundle);
}

public interface ITokenCounterService
{
    TokenCountResult CountTokens(string text, TokenizerEncoding encoding = TokenizerEncoding.O200kBase);
}

public interface IPackFetcherPort
{
    Task<Result<KnowledgePackPayload, AppError>> FetchPackAsync(string sourceUriOrZipPath, CancellationToken ct = default);
}

public interface IKnowledgeSyncService
{
    Task<Result<PackSyncSummary, AppError>> SyncPackAsync(
        string sourceUriOrZipPath,
        string currentAppVersion,
        CancellationToken ct = default);

    Task<Result<PackRollbackSummary, AppError>> RollbackPackAsync(
        string historyId,
        CancellationToken ct = default);
}

public sealed record RadarScanProgress(
    string CurrentStackKey,
    int CompletedCount,
    int TotalCount);

public interface ITechRadarService
{
    Task<Result<IReadOnlyList<TechRadarItem>, AppError>> RefreshRadarAsync(
        bool forceRefresh = false,
        IProgress<RadarScanProgress>? progress = null,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<TechRadarItem>, AppError>> GetCachedItemsAsync(CancellationToken ct = default);
}

public sealed record SanitizedDocument(
    string FileName,
    string Content,
    string Nonce,
    string SystemInstruction,
    string FramedPrompt);

public sealed record LlmRequestOptions(
    string Model,
    string? BaseUrl = null,
    string? SecretKeyName = null,
    double Temperature = 0.1,
    int MaxTokens = 4096);

public sealed record LlmModelInfo(
    string Id,
    string ProviderKey,
    int ContextWindow);

public interface ILlmProviderPort
{
    string ProviderKey { get; }

    Task<Result<StagingProposalDto, AppError>> ExtractKnowledgeAsync(
        SanitizedDocument document,
        LlmRequestOptions options,
        CancellationToken ct = default);

    Task<Result<IReadOnlyList<LlmModelInfo>, AppError>> ListAvailableModelsAsync(
        LlmRequestOptions? options = null,
        CancellationToken ct = default);
}

public sealed record AiIngestionResult(
    int StagedBlocksCount,
    int StagedRulesCount,
    IReadOnlyList<string> StagingIds);

public interface IAiKnowledgeIngestionService
{
    Task<Result<AiIngestionResult, AppError>> IngestDocumentAsync(
        string filePath,
        string providerKey,
        LlmRequestOptions options,
        CancellationToken ct = default);
}

public sealed record DetectedStackSignal(
    string IndicatorFile,
    string StackKey,
    string Platform,
    double Confidence);

public sealed record RepoScanSummary(
    string RepoRootPath,
    int FilesScanned,
    IReadOnlyList<DetectedStackSignal> Signals,
    ProjectConfig ProposedConfig,
    double OverallConfidence);

public interface ILocalRepoScanner
{
    Task<Result<RepoScanSummary, AppError>> ScanAsync(string repoRootPath, CancellationToken ct = default);
}

public enum ExportDiffKind
{
    Add = 0,
    Modify = 1,
    Unchanged = 2
}

public sealed record ExportFileEntry(
    string RelativePath,
    string Content);

public sealed record ExportFileDiff(
    string RelativePath,
    ExportDiffKind Kind,
    string? ExistingSha256,
    string NewSha256,
    string? NewContent = null);

public sealed record ExportDiffPreview(
    string RepoRootPath,
    IReadOnlyList<ExportFileDiff> Entries);

public sealed record ExportWriteSummary(
    string TargetPath,
    int FilesWritten,
    IReadOnlyList<string> RelativePaths);

public interface IExportBridgeService
{
    Task<Result<ExportWriteSummary, AppError>> ExportZipAsync(
        CompiledPromptBundle bundle,
        string destinationZipPath,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles = null,
        CancellationToken ct = default);

    Task<Result<ExportDiffPreview, AppError>> PreviewLocalRepoExportAsync(
        CompiledPromptBundle bundle,
        string repoRootPath,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles = null,
        CancellationToken ct = default);

    Task<Result<ExportWriteSummary, AppError>> WriteToLocalRepoAsync(
        CompiledPromptBundle bundle,
        string repoRootPath,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles = null,
        CancellationToken ct = default);
}

public sealed record DiagnosticSystemInfo(
    string OsVersion,
    string AppVersion,
    string ActivePackVersion,
    int DpiScalePercent,
    long DatabaseSizeBytes,
    DateTimeOffset GeneratedAtUtc);

public interface IDiagnosticBundleService
{
    Task<Result<string, AppError>> ExportBundleAsync(
        string destinationDirectoryOrZipPath,
        string appVersion,
        int dpiScalePercent = 100,
        CancellationToken ct = default);
}

public enum BackgroundTaskCategory
{
    Network = 0,
    Io = 1
}

public enum BackgroundTaskStatus
{
    Queued = 0,
    Running = 1,
    Completed = 2,
    Cancelled = 3,
    Failed = 4
}

public sealed record BackgroundTaskProgress(
    string TaskId,
    int Percent,
    string CurrentStep,
    BackgroundTaskStatus Status);

public sealed record BackgroundTaskState(
    string TaskId,
    BackgroundTaskCategory Category,
    int Percent,
    string CurrentStep,
    BackgroundTaskStatus Status);

public interface IBackgroundTaskRunner : IDisposable
{
    event EventHandler<IReadOnlyList<BackgroundTaskState>>? ActiveTasksChanged;

    IReadOnlyList<BackgroundTaskState> ActiveTasks { get; }

    Task<Result<T, AppError>> RunAsync<T>(
        string taskId,
        BackgroundTaskCategory category,
        Func<IProgress<BackgroundTaskProgress>, CancellationToken, Task<Result<T, AppError>>> work,
        IProgress<BackgroundTaskProgress>? progress = null,
        CancellationToken externalCt = default);

    bool CancelTask(string taskId);
    void CancelAll();
    IReadOnlyCollection<string> GetActiveTaskIds();
}
