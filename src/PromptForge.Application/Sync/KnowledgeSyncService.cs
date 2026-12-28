using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Diff;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;
using PromptForge.Domain.Text;

namespace PromptForge.Application.Sync;

public sealed class KnowledgeSyncService : IKnowledgeSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IPackFetcherPort _packFetcher;
    private readonly IKnowledgeRepository _repository;
    private readonly IBackupRetentionManager _backupManager;
    private readonly ITemplateValidator _templateValidator;
    private readonly IGraphValidator _graphValidator;

    public KnowledgeSyncService(
        IPackFetcherPort packFetcher,
        IKnowledgeRepository repository,
        IBackupRetentionManager backupManager,
        ITemplateValidator templateValidator,
        IGraphValidator graphValidator)
    {
        _packFetcher = packFetcher;
        _repository = repository;
        _backupManager = backupManager;
        _templateValidator = templateValidator;
        _graphValidator = graphValidator;
    }

    public async Task<Result<PackSyncSummary, AppError>> SyncPackAsync(
        string sourceUriOrZipPath,
        string currentAppVersion,
        CancellationToken ct = default)
    {
        var correlationId = Guid.NewGuid().ToString("N");

        var fetched = await _packFetcher.FetchPackAsync(sourceUriOrZipPath, ct).ConfigureAwait(false);
        if (fetched.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(fetched.Error!);
        }

        var payload = fetched.Value!;
        var manifest = payload.Manifest;

        // 1. Compatibility Guard (SemVer comparison: currentAppVersion >= manifest.MinAppVersion)
        if (!SemVer.TryParse(currentAppVersion, out var appVer) ||
            !SemVer.TryParse(manifest.MinAppVersion, out var minVer))
        {
            return Result<PackSyncSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.ValidationSchemaFailed,
                    correlationId,
                    technicalDetail: $"Invalid SemVer: current='{currentAppVersion}', min='{manifest.MinAppVersion}'."));
        }

        if (appVer < minVer)
        {
            return Result<PackSyncSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.SyncAppVersionOutdated,
                    correlationId,
                    new Dictionary<string, string>
                    {
                        ["currentAppVersion"] = appVer.ToString(),
                        ["minAppVersion"] = minVer.ToString()
                    },
                    $"App version {appVer} is older than required {minVer}."));
        }

        // 2. SHA-256 Integrity Check (Manifest + per-block content_hash normalized to LF)
        var computedManifestHash = MarkdownNormalizer.ComputeSha256Lf(payload.CanonicalBundleContent);
        if (!string.Equals(computedManifestHash, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return Result<PackSyncSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.SyncHashMismatch,
                    correlationId,
                    new Dictionary<string, string>
                    {
                        ["expected"] = manifest.Sha256,
                        ["actual"] = computedManifestHash
                    },
                    "Manifest SHA-256 hash mismatch."));
        }

        foreach (var block in payload.Blocks)
        {
            var computedBlockHash = MarkdownNormalizer.ComputeSha256Lf(block.ContentMd);
            if (!string.Equals(computedBlockHash, block.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                return Result<PackSyncSummary, AppError>.Fail(
                    AppError.Create(
                        ErrorCodes.SyncHashMismatch,
                        correlationId,
                        new Dictionary<string, string> { ["blockSlug"] = block.Slug },
                        $"Block '{block.Slug}' content_hash mismatch."));
            }

            var templateCheck = _templateValidator.Validate(block.ContentMd, block.Slug);
            if (templateCheck.IsFailure)
            {
                return Result<PackSyncSummary, AppError>.Fail(templateCheck.Error!);
            }
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var incomingRules = payload.Rules
            .Select(r => new LogicRule(
                r.Id,
                manifest.PackId,
                r.Priority,
                r.IfExprJson,
                r.ActionType,
                r.TargetBlockId,
                r.DependsOnBlockId,
                r.ErrorCode,
                r.IsActive))
            .ToList();

        var graphCheck = _graphValidator.ValidateAndTopoSort(incomingRules);
        if (graphCheck.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(graphCheck.Error!);
        }

        // 3. Load existing state, create DB backup & snapshot into pack_history before applying
        var existingPackRes = await _repository.GetPackByIdAsync(manifest.PackId, ct).ConfigureAwait(false);
        if (existingPackRes.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(existingPackRes.Error!);
        }

        var existingBlocksRes = await _repository.GetBlocksAsync(manifest.PackId, ct).ConfigureAwait(false);
        if (existingBlocksRes.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(existingBlocksRes.Error!);
        }

        var existingRulesRes = await _repository.GetRulesAsync(manifest.PackId, ct).ConfigureAwait(false);
        if (existingRulesRes.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(existingRulesRes.Error!);
        }

        var overridesRes = await _repository.GetOverridesAsync(manifest.PackId, ct).ConfigureAwait(false);
        if (overridesRes.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(overridesRes.Error!);
        }

        var backupRes = await _backupManager.CreateBackupAsync($"pack-sync-{manifest.PackVersion}", ct).ConfigureAwait(false);
        if (backupRes.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(backupRes.Error!);
        }

        var historyId = $"hist_{Guid.NewGuid():N}";
        var oldVersion = existingPackRes.Value?.PackVersion ?? "0.0.0";
        if (existingPackRes.Value is not null)
        {
            var snapshot = new PackSnapshot(existingPackRes.Value, existingBlocksRes.Value!, existingRulesRes.Value!);
            var historyRecord = new PackHistoryRecord(
                historyId,
                manifest.PackId,
                existingPackRes.Value.PackVersion,
                existingPackRes.Value.ManifestHash,
                JsonSerializer.Serialize(snapshot, JsonOptions),
                now);

            var saveHistRes = await _repository.SavePackHistoryAsync(historyRecord, ct).ConfigureAwait(false);
            if (saveHistRes.IsFailure)
            {
                return Result<PackSyncSummary, AppError>.Fail(saveHistRes.Error!);
            }
        }

        // 4. Compare per-block content_hash & run 3-Way Diff for overridden blocks
        var existingById = existingBlocksRes.Value!.ToDictionary(b => b.Id, StringComparer.Ordinal);
        var overrides = overridesRes.Value!;
        var updatedBlocks = new List<PromptBlock>(payload.Blocks.Count);
        var autoMergedOverrides = new List<UserBlockOverride>();
        var stagedConflicts = new List<KnowledgeStagingItem>();

        foreach (var incoming in payload.Blocks)
        {
            var normalizedMd = MarkdownNormalizer.NormalizeToLf(incoming.ContentMd);
            var normalizedHash = MarkdownNormalizer.ComputeSha256Lf(normalizedMd);
            var nextVersion = existingById.TryGetValue(incoming.Id, out var existingBlock)
                ? (string.Equals(existingBlock.ContentHash, normalizedHash, StringComparison.OrdinalIgnoreCase)
                    ? existingBlock.Version
                    : existingBlock.Version + 1)
                : incoming.Version;

            updatedBlocks.Add(new PromptBlock(
                incoming.Id,
                manifest.PackId,
                incoming.Slug,
                incoming.PhaseKey,
                incoming.PlatformKey,
                incoming.Category,
                incoming.Title,
                normalizedMd,
                normalizedHash,
                nextVersion,
                incoming.IsActive,
                now));

            if (overrides.TryGetValue(incoming.Id, out var userOverride) &&
                existingBlock is not null &&
                !string.Equals(existingBlock.ContentHash, normalizedHash, StringComparison.OrdinalIgnoreCase))
            {
                var diff = ThreeWayDiffEngine.Merge(
                    existingBlock.ContentMd,
                    normalizedMd,
                    userOverride.OverrideContentMd);

                if (diff.Status == ThreeWayMergeStatus.ConflictDetected)
                {
                    var diffPayload = JsonSerializer.Serialize(new
                    {
                        blockId = incoming.Id,
                        slug = incoming.Slug,
                        baseOld = MarkdownNormalizer.NormalizeToLf(existingBlock.ContentMd),
                        packNew = normalizedMd,
                        userOverride = MarkdownNormalizer.NormalizeToLf(userOverride.OverrideContentMd),
                        conflicts = diff.Conflicts
                    }, JsonOptions);

                    stagedConflicts.Add(new KnowledgeStagingItem(
                        $"stg_{Guid.NewGuid():N}",
                        "PACK_SYNC",
                        "PROMPT_BLOCK",
                        incoming.Id,
                        diffPayload,
                        "PENDING",
                        null,
                        now,
                        null));
                }
                else if (diff.MergedContent is not null)
                {
                    autoMergedOverrides.Add(new UserBlockOverride(
                        incoming.Id,
                        nextVersion,
                        normalizedHash,
                        diff.MergedContent,
                        now));
                }
            }
        }

        var updatedPack = new KnowledgePack(
            manifest.PackId,
            manifest.Name,
            payload.SourceUrl,
            manifest.PackVersion,
            manifest.ManifestVersion,
            manifest.MinAppVersion,
            computedManifestHash,
            payload.RawManifestJson,
            IsActive: true,
            SyncedAt: now);

        var auditEntry = new AuditLogEntry(
            correlationId,
            "PACK_SYNC_APPLIED",
            "KNOWLEDGE_PACK",
            manifest.PackId,
            JsonSerializer.Serialize(new
            {
                oldVersion,
                newVersion = manifest.PackVersion,
                historyId,
                updatedBlocks = updatedBlocks.Count,
                autoMergedOverrides = autoMergedOverrides.Count,
                stagedConflicts = stagedConflicts.Count
            }, JsonOptions),
            now);

        var applyRes = await _repository.ApplyPackUpdateAsync(
            updatedPack,
            updatedBlocks,
            incomingRules,
            autoMergedOverrides,
            stagedConflicts,
            auditEntry,
            ct).ConfigureAwait(false);

        if (applyRes.IsFailure)
        {
            return Result<PackSyncSummary, AppError>.Fail(applyRes.Error!);
        }

        return Result<PackSyncSummary, AppError>.Ok(new PackSyncSummary(
            manifest.PackId,
            oldVersion,
            manifest.PackVersion,
            historyId,
            updatedBlocks.Count,
            autoMergedOverrides.Count,
            stagedConflicts.Count,
            incomingRules.Count));
    }

    public async Task<Result<PackRollbackSummary, AppError>> RollbackPackAsync(
        string historyId,
        CancellationToken ct = default)
    {
        var correlationId = Guid.NewGuid().ToString("N");

        if (string.IsNullOrWhiteSpace(historyId))
        {
            return Result<PackRollbackSummary, AppError>.Fail(
                AppError.Create(ErrorCodes.PackRollbackFailed, correlationId, technicalDetail: "historyId is required."));
        }

        var historyRes = await _repository.GetPackHistoryByIdAsync(historyId, ct).ConfigureAwait(false);
        if (historyRes.IsFailure || historyRes.Value is null)
        {
            return Result<PackRollbackSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.PackRollbackFailed,
                    correlationId,
                    new Dictionary<string, string> { ["historyId"] = historyId },
                    $"Pack history '{historyId}' not found."));
        }

        PackSnapshot? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<PackSnapshot>(historyRes.Value.SnapshotJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Result<PackRollbackSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.PackRollbackFailed,
                    correlationId,
                    new Dictionary<string, string> { ["historyId"] = historyId },
                    $"Corrupt snapshot JSON: {ex.Message}"));
        }

        if (snapshot is null)
        {
            return Result<PackRollbackSummary, AppError>.Fail(
                AppError.Create(ErrorCodes.PackRollbackFailed, correlationId, technicalDetail: "Deserialized snapshot was null."));
        }

        var backupRes = await _backupManager.CreateBackupAsync($"pre-rollback-{snapshot.Pack.PackVersion}", ct).ConfigureAwait(false);
        if (backupRes.IsFailure)
        {
            return Result<PackRollbackSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.PackRollbackFailed,
                    correlationId,
                    technicalDetail: $"Pre-rollback backup failed: {backupRes.Error?.TechnicalDetail}"));
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var auditEntry = new AuditLogEntry(
            correlationId,
            "PACK_ROLLBACK_EXECUTED",
            "KNOWLEDGE_PACK",
            snapshot.Pack.Id,
            JsonSerializer.Serialize(new
            {
                historyId,
                restoredVersion = snapshot.Pack.PackVersion,
                blocksCount = snapshot.Blocks.Count,
                rulesCount = snapshot.Rules.Count
            }, JsonOptions),
            now);

        var restoreRes = await _repository.RestorePackSnapshotAsync(snapshot, auditEntry, ct).ConfigureAwait(false);
        if (restoreRes.IsFailure)
        {
            return Result<PackRollbackSummary, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.PackRollbackFailed,
                    correlationId,
                    technicalDetail: restoreRes.Error!.TechnicalDetail));
        }

        return Result<PackRollbackSummary, AppError>.Ok(new PackRollbackSummary(
            snapshot.Pack.Id,
            snapshot.Pack.PackVersion,
            historyId,
            snapshot.Blocks.Count,
            snapshot.Rules.Count));
    }
}
