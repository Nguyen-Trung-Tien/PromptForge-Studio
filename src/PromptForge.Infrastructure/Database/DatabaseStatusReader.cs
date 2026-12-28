using PromptForge.Application.Ports;
using PromptForge.Domain.Common;

namespace PromptForge.Infrastructure.Database;

public sealed class DatabaseStatusReader : IDatabaseStatusReader
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly IBackupRetentionManager _backupRetentionManager;

    public DatabaseStatusReader(
        ISqliteConnectionFactory connectionFactory,
        IBackupRetentionManager backupRetentionManager)
    {
        _connectionFactory = connectionFactory;
        _backupRetentionManager = backupRetentionManager;
    }

    public async Task<Result<DatabaseStatusSnapshot, AppError>> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct).ConfigureAwait(false);

            var journalMode = await ExecuteScalarStringAsync(conn, "PRAGMA journal_mode;", ct).ConfigureAwait(false);
            var latestMigration = await ExecuteScalarStringAsync(
                conn,
                "SELECT COALESCE((SELECT version FROM __schema_migrations ORDER BY version DESC LIMIT 1), 'none');",
                ct).ConfigureAwait(false);

            var packCount = await ExecuteScalarIntAsync(conn, "SELECT COUNT(*) FROM knowledge_packs;", ct).ConfigureAwait(false);
            var blockCount = await ExecuteScalarIntAsync(conn, "SELECT COUNT(*) FROM prompt_blocks;", ct).ConfigureAwait(false);
            var ruleCount = await ExecuteScalarIntAsync(conn, "SELECT COUNT(*) FROM logic_rules;", ct).ConfigureAwait(false);
            var radarCount = await ExecuteScalarIntAsync(conn, "SELECT COUNT(*) FROM tech_radar_items;", ct).ConfigureAwait(false);
            var projectCount = await ExecuteScalarIntAsync(conn, "SELECT COUNT(*) FROM projects;", ct).ConfigureAwait(false);

            var backupsResult = await _backupRetentionManager.ListBackupsAsync(ct).ConfigureAwait(false);
            var backupCount = backupsResult.IsSuccess ? backupsResult.Value!.Count : 0;

            return Result<DatabaseStatusSnapshot, AppError>.Ok(new DatabaseStatusSnapshot(
                _connectionFactory.DatabasePath,
                journalMode,
                latestMigration,
                packCount,
                blockCount,
                ruleCount,
                radarCount,
                projectCount,
                backupCount));
        }
        catch (OperationCanceledException)
        {
            return Result<DatabaseStatusSnapshot, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<DatabaseStatusSnapshot, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    private static async Task<string> ExecuteScalarStringAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string sql,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var val = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return val?.ToString() ?? string.Empty;
    }

    private static async Task<int> ExecuteScalarIntAsync(
        Microsoft.Data.Sqlite.SqliteConnection conn,
        string sql,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var val = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(val);
    }
}
