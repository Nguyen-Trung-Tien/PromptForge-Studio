using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Infrastructure.Database;

public sealed class SqliteKnowledgeRepository : IKnowledgeRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ISqliteWriteQueue _writeQueue;

    public SqliteKnowledgeRepository(
        ISqliteConnectionFactory connectionFactory,
        ISqliteWriteQueue writeQueue)
    {
        _connectionFactory = connectionFactory;
        _writeQueue = writeQueue;
    }

    public async Task<Result<KnowledgePack?, AppError>> GetActivePackAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, source_url, pack_version, manifest_version, min_app_version,
                       manifest_hash, manifest_json, is_active, synced_at
                FROM knowledge_packs
                WHERE is_active = 1
                ORDER BY synced_at DESC
                LIMIT 1;
                """;

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return Result<KnowledgePack?, AppError>.Ok(null);
            }

            var pack = new KnowledgePack(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetInt32(8) == 1,
                reader.GetString(9));

            return Result<KnowledgePack?, AppError>.Ok(pack);
        }
        catch (OperationCanceledException)
        {
            return Result<KnowledgePack?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<KnowledgePack?, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<KnowledgePack?, AppError>> GetPackByIdAsync(string packId, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, source_url, pack_version, manifest_version, min_app_version,
                       manifest_hash, manifest_json, is_active, synced_at
                FROM knowledge_packs
                WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", packId);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return Result<KnowledgePack?, AppError>.Ok(null);
            }

            var pack = new KnowledgePack(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetInt32(8) == 1,
                reader.GetString(9));

            return Result<KnowledgePack?, AppError>.Ok(pack);
        }
        catch (OperationCanceledException)
        {
            return Result<KnowledgePack?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<KnowledgePack?, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<PromptBlock>, AppError>> GetBlocksAsync(string packId, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, pack_id, slug, phase_key, platform_key, category, title,
                       content_md, content_hash, version, is_active, updated_at
                FROM prompt_blocks
                WHERE pack_id = @pack_id
                ORDER BY phase_key ASC, slug ASC;
                """;
            cmd.Parameters.AddWithValue("@pack_id", packId);

            var list = new List<PromptBlock>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new PromptBlock(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.GetInt32(9),
                    reader.GetInt32(10) == 1,
                    reader.GetString(11)));
            }

            return Result<IReadOnlyList<PromptBlock>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<PromptBlock>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<PromptBlock>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyDictionary<string, UserBlockOverride>, AppError>> GetOverridesAsync(
        string packId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT u.block_id, u.base_version, u.base_hash, u.override_content_md, u.updated_at
                FROM user_block_overrides u
                INNER JOIN prompt_blocks b ON b.id = u.block_id
                WHERE b.pack_id = @pack_id;
                """;
            cmd.Parameters.AddWithValue("@pack_id", packId);

            var dict = new Dictionary<string, UserBlockOverride>(StringComparer.Ordinal);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var item = new UserBlockOverride(
                    reader.GetString(0),
                    reader.GetInt32(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4));
                dict[item.BlockId] = item;
            }

            return Result<IReadOnlyDictionary<string, UserBlockOverride>, AppError>.Ok(dict);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyDictionary<string, UserBlockOverride>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyDictionary<string, UserBlockOverride>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<LogicRule>, AppError>> GetRulesAsync(string packId, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, pack_id, priority, if_expr_json, action_type,
                       target_block_id, depends_on_block_id, error_code, is_active
                FROM logic_rules
                WHERE pack_id = @pack_id
                ORDER BY priority DESC, id ASC;
                """;
            cmd.Parameters.AddWithValue("@pack_id", packId);

            var list = new List<LogicRule>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new LogicRule(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.GetInt32(8) == 1));
            }

            return Result<IReadOnlyList<LogicRule>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<LogicRule>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<LogicRule>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<PackHistoryRecord?, AppError>> GetPackHistoryByIdAsync(string historyId, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, pack_id, pack_version, manifest_hash, snapshot_json, archived_at
                FROM pack_history
                WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", historyId);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return Result<PackHistoryRecord?, AppError>.Ok(null);
            }

            var rec = new PackHistoryRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5));
            return Result<PackHistoryRecord?, AppError>.Ok(rec);
        }
        catch (OperationCanceledException)
        {
            return Result<PackHistoryRecord?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<PackHistoryRecord?, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<TechRadarItem>, AppError>> GetTechRadarItemsAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT stack_key, current_lts, eol_date, cve_severity, recommended_version, source_url, checked_at
                FROM tech_radar_items
                ORDER BY stack_key ASC;
                """;

            var list = new List<TechRadarItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new TechRadarItem(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6)));
            }

            return Result<IReadOnlyList<TechRadarItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<TechRadarItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<TechRadarItem>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<KnowledgeStagingItem>, AppError>> GetStagingItemsAsync(
        string? status = null,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            if (string.IsNullOrWhiteSpace(status))
            {
                cmd.CommandText = """
                    SELECT id, source_type, target_entity, target_id, diff_payload_json, status, review_note, created_at, resolved_at
                    FROM knowledge_staging
                    ORDER BY created_at DESC;
                    """;
            }
            else
            {
                cmd.CommandText = """
                    SELECT id, source_type, target_entity, target_id, diff_payload_json, status, review_note, created_at, resolved_at
                    FROM knowledge_staging
                    WHERE status = @status
                    ORDER BY created_at DESC;
                    """;
                cmd.Parameters.AddWithValue("@status", status);
            }

            var list = new List<KnowledgeStagingItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new KnowledgeStagingItem(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8)));
            }

            return Result<IReadOnlyList<KnowledgeStagingItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<KnowledgeStagingItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<KnowledgeStagingItem>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<AuditLogEntry>, AppError>> GetAuditLogsAsync(
        int limit = 50,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT correlation_id, action, entity_type, entity_id, metadata_json, created_at
                FROM audit_logs
                ORDER BY id DESC
                LIMIT @limit;
                """;
            cmd.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 500));

            var list = new List<AuditLogEntry>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new AuditLogEntry(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5)));
            }

            return Result<IReadOnlyList<AuditLogEntry>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<AuditLogEntry>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<AuditLogEntry>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public Task<Result<Unit, AppError>> UpsertUserOverrideAsync(UserBlockOverride userOverride, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO user_block_overrides (block_id, base_version, base_hash, override_content_md, updated_at)
                VALUES (@block_id, @base_version, @base_hash, @override_content_md, @updated_at)
                ON CONFLICT(block_id) DO UPDATE SET
                    base_version = excluded.base_version,
                    base_hash = excluded.base_hash,
                    override_content_md = excluded.override_content_md,
                    updated_at = excluded.updated_at;
                """;
            cmd.Parameters.AddWithValue("@block_id", userOverride.BlockId);
            cmd.Parameters.AddWithValue("@base_version", userOverride.BaseVersion);
            cmd.Parameters.AddWithValue("@base_hash", userOverride.BaseHash);
            cmd.Parameters.AddWithValue("@override_content_md", userOverride.OverrideContentMd);
            cmd.Parameters.AddWithValue("@updated_at", userOverride.UpdatedAt);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct);
    }

    public Task<Result<Unit, AppError>> SavePackHistoryAsync(PackHistoryRecord history, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO pack_history (id, pack_id, pack_version, manifest_hash, snapshot_json, archived_at)
                VALUES (@id, @pack_id, @pack_version, @manifest_hash, @snapshot_json, @archived_at);
                """;
            cmd.Parameters.AddWithValue("@id", history.Id);
            cmd.Parameters.AddWithValue("@pack_id", history.PackId);
            cmd.Parameters.AddWithValue("@pack_version", history.PackVersion);
            cmd.Parameters.AddWithValue("@manifest_hash", history.ManifestHash);
            cmd.Parameters.AddWithValue("@snapshot_json", history.SnapshotJson);
            cmd.Parameters.AddWithValue("@archived_at", history.ArchivedAt);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct);
    }

    public Task<Result<Unit, AppError>> ApplyPackUpdateAsync(
        KnowledgePack updatedPack,
        IReadOnlyList<PromptBlock> updatedBlocks,
        IReadOnlyList<LogicRule> updatedRules,
        IReadOnlyList<UserBlockOverride> autoMergedOverrides,
        IReadOnlyList<KnowledgeStagingItem> stagedConflicts,
        AuditLogEntry auditLog,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                if (updatedPack.IsActive)
                {
                    await using var deactCmd = conn.CreateCommand();
                    deactCmd.Transaction = tx;
                    deactCmd.CommandText = "UPDATE knowledge_packs SET is_active = 0 WHERE id <> @id;";
                    deactCmd.Parameters.AddWithValue("@id", updatedPack.Id);
                    await deactCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await UpsertPackInternalAsync(conn, tx, updatedPack, token).ConfigureAwait(false);

                var incomingBlockIds = new HashSet<string>(updatedBlocks.Select(b => b.Id), StringComparer.Ordinal);
                foreach (var block in updatedBlocks)
                {
                    await UpsertBlockInternalAsync(conn, tx, block, token).ConfigureAwait(false);
                }

                // Remove blocks that were deleted in the new pack version
                var obsoleteBlockIds = new List<string>();
                await using (var selBlocks = conn.CreateCommand())
                {
                    selBlocks.Transaction = tx;
                    selBlocks.CommandText = "SELECT id FROM prompt_blocks WHERE pack_id = @pack_id;";
                    selBlocks.Parameters.AddWithValue("@pack_id", updatedPack.Id);
                    await using var r = await selBlocks.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await r.ReadAsync(token).ConfigureAwait(false))
                    {
                        var existingId = r.GetString(0);
                        if (!incomingBlockIds.Contains(existingId))
                        {
                            obsoleteBlockIds.Add(existingId);
                        }
                    }
                }

                foreach (var obsoleteId in obsoleteBlockIds)
                {
                    await using var delBlock = conn.CreateCommand();
                    delBlock.Transaction = tx;
                    delBlock.CommandText = "DELETE FROM prompt_blocks WHERE id = @id;";
                    delBlock.Parameters.AddWithValue("@id", obsoleteId);
                    await delBlock.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await using (var delRules = conn.CreateCommand())
                {
                    delRules.Transaction = tx;
                    delRules.CommandText = "DELETE FROM logic_rules WHERE pack_id = @pack_id;";
                    delRules.Parameters.AddWithValue("@pack_id", updatedPack.Id);
                    await delRules.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                foreach (var rule in updatedRules)
                {
                    await InsertRuleInternalAsync(conn, tx, rule, token).ConfigureAwait(false);
                }

                foreach (var ov in autoMergedOverrides)
                {
                    await using var ovCmd = conn.CreateCommand();
                    ovCmd.Transaction = tx;
                    ovCmd.CommandText = """
                        UPDATE user_block_overrides
                        SET base_version = @base_version,
                            base_hash = @base_hash,
                            override_content_md = @override_content_md,
                            updated_at = @updated_at
                        WHERE block_id = @block_id;
                        """;
                    ovCmd.Parameters.AddWithValue("@block_id", ov.BlockId);
                    ovCmd.Parameters.AddWithValue("@base_version", ov.BaseVersion);
                    ovCmd.Parameters.AddWithValue("@base_hash", ov.BaseHash);
                    ovCmd.Parameters.AddWithValue("@override_content_md", ov.OverrideContentMd);
                    ovCmd.Parameters.AddWithValue("@updated_at", ov.UpdatedAt);
                    await ovCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                foreach (var stg in stagedConflicts)
                {
                    await InsertStagingInternalAsync(conn, tx, stg, token).ConfigureAwait(false);
                }

                await InsertAuditLogInternalAsync(conn, tx, auditLog, token).ConfigureAwait(false);
                await tx.CommitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }, ct);
    }

    public Task<Result<Unit, AppError>> RestorePackSnapshotAsync(
        PackSnapshot snapshot,
        AuditLogEntry auditLog,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                await UpsertPackInternalAsync(conn, tx, snapshot.Pack, token).ConfigureAwait(false);

                await using (var delRules = conn.CreateCommand())
                {
                    delRules.Transaction = tx;
                    delRules.CommandText = "DELETE FROM logic_rules WHERE pack_id = @pack_id;";
                    delRules.Parameters.AddWithValue("@pack_id", snapshot.Pack.Id);
                    await delRules.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                // Restore blocks by upserting snapshot blocks and deactivating any newer blocks not in snapshot
                var snapshotBlockIds = new HashSet<string>(snapshot.Blocks.Select(b => b.Id), StringComparer.Ordinal);
                foreach (var block in snapshot.Blocks)
                {
                    await UpsertBlockInternalAsync(conn, tx, block, token).ConfigureAwait(false);
                }

                // Delete blocks added after the snapshot
                var existingIds = new List<string>();
                await using (var selCmd = conn.CreateCommand())
                {
                    selCmd.Transaction = tx;
                    selCmd.CommandText = "SELECT id FROM prompt_blocks WHERE pack_id = @pack_id;";
                    selCmd.Parameters.AddWithValue("@pack_id", snapshot.Pack.Id);
                    await using var reader = await selCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        var id = reader.GetString(0);
                        if (!snapshotBlockIds.Contains(id))
                        {
                            existingIds.Add(id);
                        }
                    }
                }

                foreach (var extraId in existingIds)
                {
                    await using var delBlock = conn.CreateCommand();
                    delBlock.Transaction = tx;
                    delBlock.CommandText = "DELETE FROM prompt_blocks WHERE id = @id;";
                    delBlock.Parameters.AddWithValue("@id", extraId);
                    await delBlock.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                foreach (var rule in snapshot.Rules)
                {
                    await InsertRuleInternalAsync(conn, tx, rule, token).ConfigureAwait(false);
                }

                await InsertAuditLogInternalAsync(conn, tx, auditLog, token).ConfigureAwait(false);
                await tx.CommitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }, ct);
    }

    public Task<Result<Unit, AppError>> UpsertTechRadarItemsAsync(
        IReadOnlyList<TechRadarItem> items,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                foreach (var item in items)
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        INSERT INTO tech_radar_items (
                            stack_key, current_lts, eol_date, cve_severity,
                            recommended_version, source_url, checked_at
                        )
                        VALUES (
                            @stack_key, @current_lts, @eol_date, @cve_severity,
                            @recommended_version, @source_url, @checked_at
                        )
                        ON CONFLICT(stack_key) DO UPDATE SET
                            current_lts = excluded.current_lts,
                            eol_date = excluded.eol_date,
                            cve_severity = excluded.cve_severity,
                            recommended_version = excluded.recommended_version,
                            source_url = excluded.source_url,
                            checked_at = excluded.checked_at;
                        """;
                    cmd.Parameters.AddWithValue("@stack_key", item.StackKey);
                    cmd.Parameters.AddWithValue("@current_lts", item.CurrentLts);
                    cmd.Parameters.AddWithValue("@eol_date", (object?)item.EolDate ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("@cve_severity", item.CveSeverity);
                    cmd.Parameters.AddWithValue("@recommended_version", item.RecommendedVersion);
                    cmd.Parameters.AddWithValue("@source_url", item.SourceUrl);
                    cmd.Parameters.AddWithValue("@checked_at", item.CheckedAt);
                    await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                await tx.CommitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }, ct);
    }

    public Task<Result<Unit, AppError>> EnqueueStagingItemsAsync(
        IReadOnlyList<KnowledgeStagingItem> items,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                foreach (var item in items)
                {
                    await InsertStagingInternalAsync(conn, tx, item, token).ConfigureAwait(false);
                }

                await tx.CommitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }, ct);
    }

    public Task<Result<Unit, AppError>> AppendAuditLogAsync(AuditLogEntry entry, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(async (conn, token) =>
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                await InsertAuditLogInternalAsync(conn, tx, entry, token).ConfigureAwait(false);
                await tx.CommitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }, ct);
    }

    private static async Task UpsertPackInternalAsync(SqliteConnection conn, SqliteTransaction tx, KnowledgePack pack, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO knowledge_packs (
                id, name, source_url, pack_version, manifest_version, min_app_version,
                manifest_hash, manifest_json, is_active, synced_at
            )
            VALUES (
                @id, @name, @source_url, @pack_version, @manifest_version, @min_app_version,
                @manifest_hash, @manifest_json, @is_active, @synced_at
            )
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                source_url = excluded.source_url,
                pack_version = excluded.pack_version,
                manifest_version = excluded.manifest_version,
                min_app_version = excluded.min_app_version,
                manifest_hash = excluded.manifest_hash,
                manifest_json = excluded.manifest_json,
                is_active = excluded.is_active,
                synced_at = excluded.synced_at;
            """;
        cmd.Parameters.AddWithValue("@id", pack.Id);
        cmd.Parameters.AddWithValue("@name", pack.Name);
        cmd.Parameters.AddWithValue("@source_url", pack.SourceUrl);
        cmd.Parameters.AddWithValue("@pack_version", pack.PackVersion);
        cmd.Parameters.AddWithValue("@manifest_version", pack.ManifestVersion);
        cmd.Parameters.AddWithValue("@min_app_version", pack.MinAppVersion);
        cmd.Parameters.AddWithValue("@manifest_hash", pack.ManifestHash);
        cmd.Parameters.AddWithValue("@manifest_json", pack.ManifestJson);
        cmd.Parameters.AddWithValue("@is_active", pack.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("@synced_at", pack.SyncedAt);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task UpsertBlockInternalAsync(SqliteConnection conn, SqliteTransaction tx, PromptBlock block, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO prompt_blocks (
                id, pack_id, slug, phase_key, platform_key, category, title,
                content_md, content_hash, version, is_active, updated_at
            )
            VALUES (
                @id, @pack_id, @slug, @phase_key, @platform_key, @category, @title,
                @content_md, @content_hash, @version, @is_active, @updated_at
            )
            ON CONFLICT(id) DO UPDATE SET
                slug = excluded.slug,
                phase_key = excluded.phase_key,
                platform_key = excluded.platform_key,
                category = excluded.category,
                title = excluded.title,
                content_md = excluded.content_md,
                content_hash = excluded.content_hash,
                version = excluded.version,
                is_active = excluded.is_active,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("@id", block.Id);
        cmd.Parameters.AddWithValue("@pack_id", block.PackId);
        cmd.Parameters.AddWithValue("@slug", block.Slug);
        cmd.Parameters.AddWithValue("@phase_key", block.PhaseKey);
        cmd.Parameters.AddWithValue("@platform_key", block.PlatformKey);
        cmd.Parameters.AddWithValue("@category", block.Category);
        cmd.Parameters.AddWithValue("@title", block.Title);
        cmd.Parameters.AddWithValue("@content_md", block.ContentMd);
        cmd.Parameters.AddWithValue("@content_hash", block.ContentHash);
        cmd.Parameters.AddWithValue("@version", block.Version);
        cmd.Parameters.AddWithValue("@is_active", block.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("@updated_at", block.UpdatedAt);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertRuleInternalAsync(SqliteConnection conn, SqliteTransaction tx, LogicRule rule, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO logic_rules (
                id, pack_id, priority, if_expr_json, action_type,
                target_block_id, depends_on_block_id, error_code, is_active
            )
            VALUES (
                @id, @pack_id, @priority, @if_expr_json, @action_type,
                @target_block_id, @depends_on_block_id, @error_code, @is_active
            );
            """;
        cmd.Parameters.AddWithValue("@id", rule.Id);
        cmd.Parameters.AddWithValue("@pack_id", rule.PackId);
        cmd.Parameters.AddWithValue("@priority", rule.Priority);
        cmd.Parameters.AddWithValue("@if_expr_json", rule.IfExprJson);
        cmd.Parameters.AddWithValue("@action_type", rule.ActionType);
        cmd.Parameters.AddWithValue("@target_block_id", rule.TargetBlockId);
        cmd.Parameters.AddWithValue("@depends_on_block_id", (object?)rule.DependsOnBlockId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@error_code", (object?)rule.ErrorCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@is_active", rule.IsActive ? 1 : 0);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertStagingInternalAsync(SqliteConnection conn, SqliteTransaction tx, KnowledgeStagingItem item, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO knowledge_staging (
                id, source_type, target_entity, target_id, diff_payload_json,
                status, review_note, created_at, resolved_at
            )
            VALUES (
                @id, @source_type, @target_entity, @target_id, @diff_payload_json,
                @status, @review_note, @created_at, @resolved_at
            );
            """;
        cmd.Parameters.AddWithValue("@id", item.Id);
        cmd.Parameters.AddWithValue("@source_type", item.SourceType);
        cmd.Parameters.AddWithValue("@target_entity", item.TargetEntity);
        cmd.Parameters.AddWithValue("@target_id", (object?)item.TargetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@diff_payload_json", item.DiffPayloadJson);
        cmd.Parameters.AddWithValue("@status", item.Status);
        cmd.Parameters.AddWithValue("@review_note", (object?)item.ReviewNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@created_at", item.CreatedAt);
        cmd.Parameters.AddWithValue("@resolved_at", (object?)item.ResolvedAt ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertAuditLogInternalAsync(SqliteConnection conn, SqliteTransaction tx, AuditLogEntry entry, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO audit_logs (correlation_id, action, entity_type, entity_id, metadata_json, created_at)
            VALUES (@correlation_id, @action, @entity_type, @entity_id, @metadata_json, @created_at);
            """;
        cmd.Parameters.AddWithValue("@correlation_id", entry.CorrelationId);
        cmd.Parameters.AddWithValue("@action", entry.Action);
        cmd.Parameters.AddWithValue("@entity_type", entry.EntityType);
        cmd.Parameters.AddWithValue("@entity_id", (object?)entry.EntityId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@metadata_json", entry.MetadataJson);
        cmd.Parameters.AddWithValue("@created_at", entry.CreatedAt);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<Result<IReadOnlyList<PackHistoryRecord>, AppError>> GetPackHistoryListAsync(
        string packId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, pack_id, pack_version, manifest_hash, snapshot_json, archived_at
                FROM pack_history
                WHERE pack_id = @pack_id
                ORDER BY archived_at DESC;
                """;
            cmd.Parameters.AddWithValue("@pack_id", packId);

            var list = new List<PackHistoryRecord>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new PackHistoryRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5)));
            }

            return Result<IReadOnlyList<PackHistoryRecord>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<PackHistoryRecord>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<PackHistoryRecord>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<FtsBlockSearchHit>, AppError>> SearchBlocksFtsAsync(
        string packId,
        string? rawQuery,
        string? platformKey = null,
        string? phaseKey = null,
        bool? overriddenOnly = null,
        CancellationToken ct = default)
    {
        try
        {
            var sanitized = FtsQuerySanitizer.Sanitize(rawQuery);
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();

            var hasQuery = !string.IsNullOrEmpty(sanitized);
            var sb = new StringBuilder();
            if (hasQuery)
            {
                sb.Append("""
                    SELECT b.id, b.pack_id, b.slug, b.phase_key, b.platform_key, b.category, b.title,
                           b.content_md, b.content_hash, b.version, b.is_active, b.updated_at,
                           CASE WHEN o.block_id IS NOT NULL THEN 1 ELSE 0 END AS is_overridden,
                           bm25(prompt_blocks_fts) AS rank
                    FROM prompt_blocks_fts f
                    INNER JOIN prompt_blocks b ON b.id = f.block_id
                    LEFT JOIN user_block_overrides o ON o.block_id = b.id
                    WHERE b.pack_id = @pack_id AND prompt_blocks_fts MATCH @match_query
                    """);
                cmd.Parameters.AddWithValue("@match_query", sanitized);
            }
            else
            {
                sb.Append("""
                    SELECT b.id, b.pack_id, b.slug, b.phase_key, b.platform_key, b.category, b.title,
                           b.content_md, b.content_hash, b.version, b.is_active, b.updated_at,
                           CASE WHEN o.block_id IS NOT NULL THEN 1 ELSE 0 END AS is_overridden,
                           0.0 AS rank
                    FROM prompt_blocks b
                    LEFT JOIN user_block_overrides o ON o.block_id = b.id
                    WHERE b.pack_id = @pack_id
                    """);
            }

            cmd.Parameters.AddWithValue("@pack_id", packId);

            if (!string.IsNullOrWhiteSpace(platformKey) && !platformKey.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(" AND b.platform_key = @platform_key");
                cmd.Parameters.AddWithValue("@platform_key", platformKey);
            }

            if (!string.IsNullOrWhiteSpace(phaseKey) && !phaseKey.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(" AND b.phase_key = @phase_key");
                cmd.Parameters.AddWithValue("@phase_key", phaseKey);
            }

            if (overriddenOnly == true)
            {
                sb.Append(" AND o.block_id IS NOT NULL");
            }
            else if (overriddenOnly == false)
            {
                sb.Append(" AND o.block_id IS NULL");
            }

            sb.Append(hasQuery ? " ORDER BY rank ASC, b.slug ASC;" : " ORDER BY b.phase_key ASC, b.slug ASC;");
            cmd.CommandText = sb.ToString();

            var hits = new List<FtsBlockSearchHit>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var block = new PromptBlock(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.GetInt32(9),
                    reader.GetInt32(10) == 1,
                    reader.GetString(11));

                hits.Add(new FtsBlockSearchHit(block, reader.GetInt32(12) == 1, reader.GetDouble(13)));
            }

            return Result<IReadOnlyList<FtsBlockSearchHit>, AppError>.Ok(hits);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<FtsBlockSearchHit>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<FtsBlockSearchHit>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public Task<Result<Unit, AppError>> UpdatePackManifestAsync(
        string packId,
        string manifestJson,
        string manifestHash,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE knowledge_packs
                    SET manifest_json = @manifest_json,
                        manifest_hash = @manifest_hash,
                        synced_at = @synced_at
                    WHERE id = @id;
                    """;
                cmd.Parameters.AddWithValue("@id", packId);
                cmd.Parameters.AddWithValue("@manifest_json", manifestJson);
                cmd.Parameters.AddWithValue("@manifest_hash", manifestHash);
                cmd.Parameters.AddWithValue("@synced_at", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public Task<Result<Unit, AppError>> UpsertPromptBlockAsync(PromptBlock block, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    await UpsertBlockInternalAsync(conn, tx, block, token).ConfigureAwait(false);
                    await tx.CommitAsync(token).ConfigureAwait(false);
                    return Unit.Value;
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            },
            ct);
    }

    public Task<Result<Unit, AppError>> DeletePromptBlockAsync(string blockId, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    await using (var delOvr = conn.CreateCommand())
                    {
                        delOvr.Transaction = tx;
                        delOvr.CommandText = "DELETE FROM user_block_overrides WHERE block_id = @id;";
                        delOvr.Parameters.AddWithValue("@id", blockId);
                        await delOvr.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await using (var delRules = conn.CreateCommand())
                    {
                        delRules.Transaction = tx;
                        delRules.CommandText = "DELETE FROM logic_rules WHERE target_block_id = @id OR depends_on_block_id = @id;";
                        delRules.Parameters.AddWithValue("@id", blockId);
                        await delRules.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await using (var delBlk = conn.CreateCommand())
                    {
                        delBlk.Transaction = tx;
                        delBlk.CommandText = "DELETE FROM prompt_blocks WHERE id = @id;";
                        delBlk.Parameters.AddWithValue("@id", blockId);
                        await delBlk.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await tx.CommitAsync(token).ConfigureAwait(false);
                    return Unit.Value;
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            },
            ct);
    }

    public Task<Result<Unit, AppError>> DeleteUserOverrideAsync(string blockId, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM user_block_overrides WHERE block_id = @block_id;";
                cmd.Parameters.AddWithValue("@block_id", blockId);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public Task<Result<Unit, AppError>> UpsertLogicRuleAsync(LogicRule rule, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO logic_rules (
                        id, pack_id, priority, if_expr_json, action_type,
                        target_block_id, depends_on_block_id, error_code, is_active
                    )
                    VALUES (
                        @id, @pack_id, @priority, @if_expr_json, @action_type,
                        @target_block_id, @depends_on_block_id, @error_code, @is_active
                    )
                    ON CONFLICT(id) DO UPDATE SET
                        priority = excluded.priority,
                        if_expr_json = excluded.if_expr_json,
                        action_type = excluded.action_type,
                        target_block_id = excluded.target_block_id,
                        depends_on_block_id = excluded.depends_on_block_id,
                        error_code = excluded.error_code,
                        is_active = excluded.is_active;
                    """;
                cmd.Parameters.AddWithValue("@id", rule.Id);
                cmd.Parameters.AddWithValue("@pack_id", rule.PackId);
                cmd.Parameters.AddWithValue("@priority", rule.Priority);
                cmd.Parameters.AddWithValue("@if_expr_json", rule.IfExprJson);
                cmd.Parameters.AddWithValue("@action_type", rule.ActionType);
                cmd.Parameters.AddWithValue("@target_block_id", rule.TargetBlockId);
                cmd.Parameters.AddWithValue("@depends_on_block_id", (object?)rule.DependsOnBlockId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@error_code", (object?)rule.ErrorCode ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@is_active", rule.IsActive ? 1 : 0);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public Task<Result<Unit, AppError>> DeleteLogicRuleAsync(string ruleId, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM logic_rules WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", ruleId);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public async Task<Result<Unit, AppError>> ResolveStagingItemAsync(
        string stagingId,
        string resolutionStatus,
        string? mergedContentMd,
        string? reviewNote,
        int? expectedBaseVersion,
        AuditLogEntry auditLog,
        CancellationToken ct = default)
    {
        var result = await _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    // Load staging item
                    string? targetEntity = null;
                    string? targetId = null;
                    string? diffPayloadJson = null;
                    string? currentStatus = null;

                    await using (var getCmd = conn.CreateCommand())
                    {
                        getCmd.Transaction = tx;
                        getCmd.CommandText = "SELECT target_entity, target_id, diff_payload_json, status FROM knowledge_staging WHERE id = @id;";
                        getCmd.Parameters.AddWithValue("@id", stagingId);
                        await using var r = await getCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                        if (!await r.ReadAsync(token).ConfigureAwait(false))
                        {
                            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.DbConcurrencyConflict, technicalDetail: "Staging item not found."));
                        }

                        targetEntity = r.GetString(0);
                        targetId = r.IsDBNull(1) ? null : r.GetString(1);
                        diffPayloadJson = r.GetString(2);
                        currentStatus = r.GetString(3);
                    }

                    if (!string.Equals(currentStatus, "PENDING", StringComparison.OrdinalIgnoreCase))
                    {
                        await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                        return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.DbConcurrencyConflict, technicalDetail: "Staging item was already resolved."));
                    }

                    var now = DateTimeOffset.UtcNow.ToString("O");
                    if ((resolutionStatus.Equals("APPROVED", StringComparison.OrdinalIgnoreCase) ||
                         resolutionStatus.Equals("MERGED", StringComparison.OrdinalIgnoreCase)) &&
                        targetEntity.Equals("PROMPT_BLOCK", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(targetId))
                    {
                        string activePackId = "pack_core_v1";
                        await using (var packCmd = conn.CreateCommand())
                        {
                            packCmd.Transaction = tx;
                            packCmd.CommandText = "SELECT id FROM knowledge_packs WHERE is_active = 1 LIMIT 1;";
                            var pObj = await packCmd.ExecuteScalarAsync(token).ConfigureAwait(false);
                            if (pObj is string s && !string.IsNullOrWhiteSpace(s))
                            {
                                activePackId = s;
                            }
                        }

                        // Check if block exists by id OR by (pack_id, slug) to avoid UNIQUE constraint crashes
                        string? resolvedBlockId = null;
                        int? currentVersion = null;
                        string? currentHash = null;
                        string? payloadSlug = null;
                        string? payloadContent = null;
                        if (!string.IsNullOrWhiteSpace(diffPayloadJson))
                        {
                            using var payloadDoc = JsonDocument.Parse(diffPayloadJson);
                            var pr = payloadDoc.RootElement;
                            payloadSlug = pr.TryGetProperty("slug", out var slEl) && slEl.ValueKind == JsonValueKind.String ? slEl.GetString() : null;
                            if (pr.TryGetProperty("packNew", out var pn) && pn.ValueKind == JsonValueKind.String) payloadContent = pn.GetString();
                            else if (pr.TryGetProperty("incomingContent", out var ic) && ic.ValueKind == JsonValueKind.String) payloadContent = ic.GetString();
                            else if (pr.TryGetProperty("contentMd", out var cm) && cm.ValueKind == JsonValueKind.String) payloadContent = cm.GetString();
                        }

                        await using (var chk = conn.CreateCommand())
                        {
                            chk.Transaction = tx;
                            chk.CommandText = """
                                SELECT id, version, content_hash
                                FROM prompt_blocks
                                WHERE id = @id OR (pack_id = @pack_id AND slug = @slug)
                                LIMIT 1;
                                """;
                            chk.Parameters.AddWithValue("@id", targetId);
                            chk.Parameters.AddWithValue("@pack_id", activePackId);
                            chk.Parameters.AddWithValue("@slug", payloadSlug ?? targetId);
                            await using var r = await chk.ExecuteReaderAsync(token).ConfigureAwait(false);
                            if (await r.ReadAsync(token).ConfigureAwait(false))
                            {
                                resolvedBlockId = r.GetString(0);
                                currentVersion = r.GetInt32(1);
                                currentHash = r.GetString(2);
                            }
                        }

                        if (expectedBaseVersion.HasValue && currentVersion.HasValue && currentVersion.Value != expectedBaseVersion.Value)
                        {
                            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                            return Result<Unit, AppError>.Fail(AppError.Create(
                                ErrorCodes.DbConcurrencyConflict,
                                technicalDetail: $"Expected block version {expectedBaseVersion.Value} but found {currentVersion.Value}."));
                        }

                        var effectiveMergedContent = !string.IsNullOrWhiteSpace(mergedContentMd)
                            ? mergedContentMd
                            : payloadContent;

                        if (!string.IsNullOrWhiteSpace(effectiveMergedContent) && currentVersion.HasValue && currentHash is not null && resolvedBlockId is not null)
                        {
                            await using var upOvr = conn.CreateCommand();
                            upOvr.Transaction = tx;
                            upOvr.CommandText = """
                                INSERT INTO user_block_overrides (block_id, base_version, base_hash, override_content_md, updated_at)
                                VALUES (@block_id, @base_version, @base_hash, @override_content_md, @updated_at)
                                ON CONFLICT(block_id) DO UPDATE SET
                                    base_version = excluded.base_version,
                                    base_hash = excluded.base_hash,
                                    override_content_md = excluded.override_content_md,
                                    updated_at = excluded.updated_at;
                                """;
                            upOvr.Parameters.AddWithValue("@block_id", resolvedBlockId);
                            upOvr.Parameters.AddWithValue("@base_version", currentVersion.Value);
                            upOvr.Parameters.AddWithValue("@base_hash", currentHash);
                            upOvr.Parameters.AddWithValue("@override_content_md", effectiveMergedContent.Replace("\r\n", "\n", StringComparison.Ordinal));
                            upOvr.Parameters.AddWithValue("@updated_at", now);
                            await upOvr.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }
                        else if (!currentVersion.HasValue && !string.IsNullOrWhiteSpace(diffPayloadJson))
                        {
                            // Insert new AI-proposed block into active pack
                            using var doc = JsonDocument.Parse(diffPayloadJson);
                            var root = doc.RootElement;
                            var slug = payloadSlug ?? targetId;
                            var phase = root.TryGetProperty("phaseKey", out var ph) ? ph.GetString() ?? "phase_0" : "phase_0";
                            var platform = root.TryGetProperty("platformKey", out var pl) ? pl.GetString() ?? "DESKTOP_NATIVE" : "DESKTOP_NATIVE";
                            var category = root.TryGetProperty("category", out var ca) ? ca.GetString() ?? "general" : "general";
                            var title = root.TryGetProperty("title", out var ti) ? ti.GetString() ?? slug : slug;
                            var content = effectiveMergedContent ?? string.Empty;

                            var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
                            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
                            var newBlock = new PromptBlock(targetId, activePackId, slug, phase, platform, category, title, normalized, hash, 1, true, now);
                            await UpsertBlockInternalAsync(conn, tx, newBlock, token).ConfigureAwait(false);
                        }
                    }
                    else if ((resolutionStatus.Equals("APPROVED", StringComparison.OrdinalIgnoreCase) ||
                              resolutionStatus.Equals("MERGED", StringComparison.OrdinalIgnoreCase)) &&
                             targetEntity.Equals("LOGIC_RULE", StringComparison.OrdinalIgnoreCase) &&
                             !string.IsNullOrWhiteSpace(diffPayloadJson))
                    {
                        using var doc = JsonDocument.Parse(diffPayloadJson);
                        var root = doc.RootElement;
                        var activePackId = "pack_core_v1";
                        await using (var packCmd = conn.CreateCommand())
                        {
                            packCmd.Transaction = tx;
                            packCmd.CommandText = "SELECT id FROM knowledge_packs WHERE is_active = 1 LIMIT 1;";
                            var pObj = await packCmd.ExecuteScalarAsync(token).ConfigureAwait(false);
                            if (pObj is string s && !string.IsNullOrWhiteSpace(s))
                            {
                                activePackId = s;
                            }
                        }

                        var ruleId = !string.IsNullOrWhiteSpace(targetId)
                            ? targetId
                            : (root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? $"rule_{Guid.NewGuid():N}" : $"rule_{Guid.NewGuid():N}");
                        var priority = root.TryGetProperty("priority", out var prEl) && prEl.TryGetInt32(out var prVal) ? prVal : 100;
                        var ifExprJson = root.TryGetProperty("ifExprJson", out var ifEl) ? ifEl.GetString() ?? "{}" : "{}";
                        var actionType = root.TryGetProperty("actionType", out var actEl) ? actEl.GetString() ?? "REQUIRE" : "REQUIRE";
                        var targetBlockId = root.TryGetProperty("targetBlockId", out var tbEl) ? tbEl.GetString() ?? string.Empty : string.Empty;
                        var dependsOnBlockId = root.TryGetProperty("dependsOnBlockId", out var depEl) && depEl.ValueKind == JsonValueKind.String
                            ? depEl.GetString()
                            : null;
                        var errorCode = root.TryGetProperty("errorCode", out var errEl) && errEl.ValueKind == JsonValueKind.String
                            ? errEl.GetString()
                            : null;

                        if (string.IsNullOrWhiteSpace(targetBlockId))
                        {
                            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Staged logic rule is missing targetBlockId."));
                        }

                        // Validate JSON AST expression before committing to prevent poisoning RuleEngineService
                        var astCheck = PromptForge.Domain.Rules.JsonAstEvaluator.Evaluate(ifExprJson, new ProjectConfig());
                        if (astCheck.IsFailure)
                        {
                            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                            return Result<Unit, AppError>.Fail(astCheck.Error!);
                        }

                        // Verify target block exists in active pack
                        await using (var blkChk = conn.CreateCommand())
                        {
                            blkChk.Transaction = tx;
                            blkChk.CommandText = "SELECT COUNT(*) FROM prompt_blocks WHERE pack_id = @pack_id AND id = @block_id;";
                            blkChk.Parameters.AddWithValue("@pack_id", activePackId);
                            blkChk.Parameters.AddWithValue("@block_id", targetBlockId);
                            var existsCount = Convert.ToInt32(await blkChk.ExecuteScalarAsync(token).ConfigureAwait(false));
                            if (existsCount == 0)
                            {
                                await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                                return Result<Unit, AppError>.Fail(AppError.Create(
                                    ErrorCodes.ValidationFailed,
                                    technicalDetail: $"Target block '{targetBlockId}' does not exist in pack '{activePackId}'."));
                            }
                        }

                        var existingRules = new List<LogicRule>();
                        await using (var loadRulesCmd = conn.CreateCommand())
                        {
                            loadRulesCmd.Transaction = tx;
                            loadRulesCmd.CommandText = """
                                SELECT id, pack_id, priority, if_expr_json, action_type, target_block_id, depends_on_block_id, error_code, is_active
                                FROM logic_rules
                                WHERE pack_id = @pack_id AND id <> @rule_id;
                                """;
                            loadRulesCmd.Parameters.AddWithValue("@pack_id", activePackId);
                            loadRulesCmd.Parameters.AddWithValue("@rule_id", ruleId);
                            await using var r = await loadRulesCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                            while (await r.ReadAsync(token).ConfigureAwait(false))
                            {
                                existingRules.Add(new LogicRule(
                                    r.GetString(0),
                                    r.GetString(1),
                                    r.GetInt32(2),
                                    r.GetString(3),
                                    r.GetString(4),
                                    r.GetString(5),
                                    r.IsDBNull(6) ? null : r.GetString(6),
                                    r.IsDBNull(7) ? null : r.GetString(7),
                                    r.GetInt32(8) == 1));
                            }
                        }

                        var newRule = new LogicRule(ruleId, activePackId, priority, ifExprJson, actionType, targetBlockId, dependsOnBlockId, errorCode, true);
                        existingRules.Add(newRule);
                        var graphCheck = new PromptForge.Domain.Rules.GraphValidator().ValidateAndTopoSort(existingRules);
                        if (graphCheck.IsFailure)
                        {
                            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                            return Result<Unit, AppError>.Fail(graphCheck.Error!);
                        }

                        await using var upRule = conn.CreateCommand();
                        upRule.Transaction = tx;
                        upRule.CommandText = """
                            INSERT INTO logic_rules (
                                id, pack_id, priority, if_expr_json, action_type,
                                target_block_id, depends_on_block_id, error_code, is_active
                            )
                            VALUES (
                                @id, @pack_id, @priority, @if_expr_json, @action_type,
                                @target_block_id, @depends_on_block_id, @error_code, @is_active
                            )
                            ON CONFLICT(id) DO UPDATE SET
                                priority = excluded.priority,
                                if_expr_json = excluded.if_expr_json,
                                action_type = excluded.action_type,
                                target_block_id = excluded.target_block_id,
                                depends_on_block_id = excluded.depends_on_block_id,
                                error_code = excluded.error_code,
                                is_active = excluded.is_active;
                            """;
                        upRule.Parameters.AddWithValue("@id", newRule.Id);
                        upRule.Parameters.AddWithValue("@pack_id", newRule.PackId);
                        upRule.Parameters.AddWithValue("@priority", newRule.Priority);
                        upRule.Parameters.AddWithValue("@if_expr_json", newRule.IfExprJson);
                        upRule.Parameters.AddWithValue("@action_type", newRule.ActionType);
                        upRule.Parameters.AddWithValue("@target_block_id", newRule.TargetBlockId);
                        upRule.Parameters.AddWithValue("@depends_on_block_id", (object?)newRule.DependsOnBlockId ?? DBNull.Value);
                        upRule.Parameters.AddWithValue("@error_code", (object?)newRule.ErrorCode ?? DBNull.Value);
                        upRule.Parameters.AddWithValue("@is_active", newRule.IsActive ? 1 : 0);
                        await upRule.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }
                    else if ((resolutionStatus.Equals("APPROVED", StringComparison.OrdinalIgnoreCase) ||
                              resolutionStatus.Equals("MERGED", StringComparison.OrdinalIgnoreCase)) &&
                             targetEntity.Equals("TECH_RADAR_ITEM", StringComparison.OrdinalIgnoreCase) &&
                             !string.IsNullOrWhiteSpace(diffPayloadJson))
                    {
                        using var doc = JsonDocument.Parse(diffPayloadJson);
                        var root = doc.RootElement;
                        var stackKey = (root.TryGetProperty("stackKey", out var sk) ? sk.GetString() : null) ?? targetId ?? string.Empty;
                        var recVer = root.TryGetProperty("recommendedVersion", out var rv) ? rv.GetString() ?? string.Empty : string.Empty;
                        var advisoryMd = !string.IsNullOrWhiteSpace(mergedContentMd)
                            ? mergedContentMd
                            : (root.TryGetProperty("contentMd", out var cm) ? cm.GetString() ?? string.Empty : string.Empty);

                        if (!string.IsNullOrWhiteSpace(stackKey) && !string.IsNullOrWhiteSpace(recVer))
                        {
                            await using var updRadar = conn.CreateCommand();
                            updRadar.Transaction = tx;
                            updRadar.CommandText = """
                                UPDATE tech_radar_items
                                SET recommended_version = @ver, checked_at = @now
                                WHERE stack_key = @stack_key;
                                """;
                            updRadar.Parameters.AddWithValue("@ver", recVer);
                            updRadar.Parameters.AddWithValue("@now", now);
                            updRadar.Parameters.AddWithValue("@stack_key", stackKey);
                            await updRadar.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        if (!string.IsNullOrWhiteSpace(stackKey) && !string.IsNullOrWhiteSpace(advisoryMd))
                        {
                            var activePackId = "pack_core_v1";
                            await using (var packCmd = conn.CreateCommand())
                            {
                                packCmd.Transaction = tx;
                                packCmd.CommandText = "SELECT id FROM knowledge_packs WHERE is_active = 1 LIMIT 1;";
                                var pObj = await packCmd.ExecuteScalarAsync(token).ConfigureAwait(false);
                                if (pObj is string s && !string.IsNullOrWhiteSpace(s))
                                {
                                    activePackId = s;
                                }
                            }

                            var slug = $"radar-advisory-{stackKey.ToLowerInvariant().Replace(' ', '-')}";
                            var blockId = $"blk_radar_{stackKey.ToLowerInvariant().Replace(' ', '_')}";
                            var platform = stackKey.Contains("dotnet", StringComparison.OrdinalIgnoreCase) ? "DESKTOP_NATIVE" : "WEB_FULLSTACK";
                            var title = root.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? $"Tech Radar: {stackKey}" : $"Tech Radar: {stackKey}";
                            var normalized = advisoryMd.Replace("\r\n", "\n", StringComparison.Ordinal);
                            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
                            var advisoryBlock = new PromptBlock(blockId, activePackId, slug, "phase_0", platform, "radar", title, normalized, hash, 1, true, now);
                            await UpsertBlockInternalAsync(conn, tx, advisoryBlock, token).ConfigureAwait(false);
                        }
                    }

                    await using (var updCmd = conn.CreateCommand())
                    {
                        updCmd.Transaction = tx;
                        updCmd.CommandText = """
                            UPDATE knowledge_staging
                            SET status = @status, review_note = @review_note, resolved_at = @resolved_at
                            WHERE id = @id AND status = 'PENDING';
                            """;
                        updCmd.Parameters.AddWithValue("@id", stagingId);
                        updCmd.Parameters.AddWithValue("@status", resolutionStatus.ToUpperInvariant());
                        updCmd.Parameters.AddWithValue("@review_note", (object?)reviewNote ?? DBNull.Value);
                        updCmd.Parameters.AddWithValue("@resolved_at", now);
                        var affected = await updCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        if (affected == 0)
                        {
                            await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.DbConcurrencyConflict));
                        }
                    }

                    await InsertAuditLogInternalAsync(conn, tx, auditLog, token).ConfigureAwait(false);
                    await tx.CommitAsync(token).ConfigureAwait(false);
                    return Result<Unit, AppError>.Ok(Unit.Value);
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            },
            ct).ConfigureAwait(false);

        return result.IsSuccess ? result.Value : Result<Unit, AppError>.Fail(result.Error!);
    }

    public async Task<Result<IReadOnlyList<ProjectRecord>, AppError>> GetProjectsAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, local_repo_path, config_schema_version, config_json, version, created_at, updated_at
                FROM projects
                ORDER BY updated_at DESC;
                """;

            var list = new List<ProjectRecord>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new ProjectRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetInt32(3),
                    reader.GetString(4),
                    reader.GetInt32(5),
                    reader.GetString(6),
                    reader.GetString(7)));
            }

            return Result<IReadOnlyList<ProjectRecord>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<ProjectRecord>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<ProjectRecord>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<ProjectRecord?, AppError>> GetProjectByIdAsync(string projectId, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, local_repo_path, config_schema_version, config_json, version, created_at, updated_at
                FROM projects
                WHERE id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", projectId);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return Result<ProjectRecord?, AppError>.Ok(null);
            }

            return Result<ProjectRecord?, AppError>.Ok(new ProjectRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetInt32(3),
                reader.GetString(4),
                reader.GetInt32(5),
                reader.GetString(6),
                reader.GetString(7)));
        }
        catch (OperationCanceledException)
        {
            return Result<ProjectRecord?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<ProjectRecord?, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<ProjectRecord, AppError>> UpsertProjectAsync(
        ProjectRecord project,
        int? expectedVersion = null,
        CancellationToken ct = default)
    {
        var result = await _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                if (expectedVersion.HasValue)
                {
                    await using var upd = conn.CreateCommand();
                    upd.CommandText = """
                        UPDATE projects
                        SET name = @name,
                            local_repo_path = @local_repo_path,
                            config_schema_version = @config_schema_version,
                            config_json = @config_json,
                            version = version + 1,
                            updated_at = @updated_at
                        WHERE id = @id AND version = @expected_version;
                        """;
                    upd.Parameters.AddWithValue("@id", project.Id);
                    upd.Parameters.AddWithValue("@name", project.Name);
                    upd.Parameters.AddWithValue("@local_repo_path", (object?)project.LocalRepoPath ?? DBNull.Value);
                    upd.Parameters.AddWithValue("@config_schema_version", project.ConfigSchemaVersion);
                    upd.Parameters.AddWithValue("@config_json", project.ConfigJson);
                    upd.Parameters.AddWithValue("@updated_at", now);
                    upd.Parameters.AddWithValue("@expected_version", expectedVersion.Value);
                    var rows = await upd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    if (rows == 0)
                    {
                        return Result<ProjectRecord, AppError>.Fail(AppError.Create(
                            ErrorCodes.DbConcurrencyConflict,
                            technicalDetail: $"Project '{project.Id}' version mismatch (expected {expectedVersion.Value})."));
                    }

                    return Result<ProjectRecord, AppError>.Ok(project with { Version = expectedVersion.Value + 1, UpdatedAt = now });
                }

                await using var ins = conn.CreateCommand();
                ins.CommandText = """
                    INSERT INTO projects (
                        id, name, local_repo_path, config_schema_version,
                        config_json, version, created_at, updated_at
                    )
                    VALUES (
                        @id, @name, @local_repo_path, @config_schema_version,
                        @config_json, @version, @created_at, @updated_at
                    )
                    ON CONFLICT(id) DO UPDATE SET
                        name = excluded.name,
                        local_repo_path = excluded.local_repo_path,
                        config_schema_version = excluded.config_schema_version,
                        config_json = excluded.config_json,
                        version = projects.version + 1,
                        updated_at = excluded.updated_at;
                    """;
                var created = string.IsNullOrWhiteSpace(project.CreatedAt) ? now : project.CreatedAt;
                ins.Parameters.AddWithValue("@id", project.Id);
                ins.Parameters.AddWithValue("@name", project.Name);
                ins.Parameters.AddWithValue("@local_repo_path", (object?)project.LocalRepoPath ?? DBNull.Value);
                ins.Parameters.AddWithValue("@config_schema_version", project.ConfigSchemaVersion);
                ins.Parameters.AddWithValue("@config_json", project.ConfigJson);
                ins.Parameters.AddWithValue("@version", Math.Max(1, project.Version));
                ins.Parameters.AddWithValue("@created_at", created);
                ins.Parameters.AddWithValue("@updated_at", now);
                await ins.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                var persistedVersion = Math.Max(1, project.Version);
                await using (var verCmd = conn.CreateCommand())
                {
                    verCmd.CommandText = "SELECT version FROM projects WHERE id = @id;";
                    verCmd.Parameters.AddWithValue("@id", project.Id);
                    var vObj = await verCmd.ExecuteScalarAsync(token).ConfigureAwait(false);
                    if (vObj is not null && vObj is not DBNull)
                    {
                        persistedVersion = Convert.ToInt32(vObj);
                    }
                }

                return Result<ProjectRecord, AppError>.Ok(project with
                {
                    Version = persistedVersion,
                    CreatedAt = created,
                    UpdatedAt = now
                });
            },
            ct).ConfigureAwait(false);

        return result.IsSuccess ? result.Value! : Result<ProjectRecord, AppError>.Fail(result.Error!);
    }

    public Task<Result<Unit, AppError>> DeleteProjectAsync(string projectId, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM projects WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", projectId);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public async Task<Result<IReadOnlyList<CompiledRunRecord>, AppError>> GetCompiledRunsAsync(
        string projectId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, project_id, pack_version, phases_snapshot_json, lint_report_json, phase_checklist_json, created_at
                FROM compiled_runs
                WHERE project_id = @project_id
                ORDER BY created_at DESC;
                """;
            cmd.Parameters.AddWithValue("@project_id", projectId);

            var list = new List<CompiledRunRecord>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new CompiledRunRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6)));
            }

            return Result<IReadOnlyList<CompiledRunRecord>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<CompiledRunRecord>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<CompiledRunRecord>, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public Task<Result<Unit, AppError>> SaveCompiledRunAsync(CompiledRunRecord run, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO compiled_runs (
                        id, project_id, pack_version, phases_snapshot_json,
                        lint_report_json, phase_checklist_json, created_at
                    )
                    VALUES (
                        @id, @project_id, @pack_version, @phases_snapshot_json,
                        @lint_report_json, @phase_checklist_json, @created_at
                    );
                    """;
                cmd.Parameters.AddWithValue("@id", run.Id);
                cmd.Parameters.AddWithValue("@project_id", run.ProjectId);
                cmd.Parameters.AddWithValue("@pack_version", run.PackVersion);
                cmd.Parameters.AddWithValue("@phases_snapshot_json", run.PhasesSnapshotJson);
                cmd.Parameters.AddWithValue("@lint_report_json", run.LintReportJson);
                cmd.Parameters.AddWithValue("@phase_checklist_json", run.PhaseChecklistJson);
                cmd.Parameters.AddWithValue("@created_at", run.CreatedAt);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public Task<Result<Unit, AppError>> UpdateCompiledRunChecklistAsync(
        string runId,
        string phaseChecklistJson,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE compiled_runs
                    SET phase_checklist_json = @phase_checklist_json
                    WHERE id = @id;
                    """;
                cmd.Parameters.AddWithValue("@id", runId);
                cmd.Parameters.AddWithValue("@phase_checklist_json", phaseChecklistJson);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }
}
