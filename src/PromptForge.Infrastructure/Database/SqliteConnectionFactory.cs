using Microsoft.Data.Sqlite;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Database;

public interface ISqliteConnectionFactory
{
    string DatabasePath { get; }
    Task<SqliteConnection> OpenConnectionAsync(bool readOnly = false, CancellationToken ct = default);
}

public sealed class SqliteConnectionFactory : ISqliteConnectionFactory
{
    private static int _sqliteInitialized;
    private readonly AppPaths _paths;

    public SqliteConnectionFactory(AppPaths paths)
    {
        _paths = paths;
        EnsureSqliteInitialized();
    }

    public string DatabasePath => _paths.DatabasePath;

    public async Task<SqliteConnection> OpenConnectionAsync(bool readOnly = false, CancellationToken ct = default)
    {
        _paths.EnsureDirectoriesExist();

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _paths.DatabasePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        };

        var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(ct).ConfigureAwait(false);

        await using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = readOnly
            ? """
              PRAGMA foreign_keys = ON;
              PRAGMA busy_timeout = 5000;
              PRAGMA temp_store = MEMORY;
              """
            : """
              PRAGMA journal_mode = WAL;
              PRAGMA synchronous = NORMAL;
              PRAGMA foreign_keys = ON;
              PRAGMA busy_timeout = 5000;
              PRAGMA temp_store = MEMORY;
              """;
        await pragmaCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        return connection;
    }

    private static void EnsureSqliteInitialized()
    {
        if (Interlocked.Exchange(ref _sqliteInitialized, 1) == 0)
        {
            SQLitePCL.Batteries_V2.Init();
        }
    }
}
