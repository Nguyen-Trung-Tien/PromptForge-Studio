using Microsoft.Data.Sqlite;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;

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
                await UpsertPackInternalAsync(conn, tx, updatedPack, token).ConfigureAwait(false);

                foreach (var block in updatedBlocks)
                {
                    await UpsertBlockInternalAsync(conn, tx, block, token).ConfigureAwait(false);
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
}
