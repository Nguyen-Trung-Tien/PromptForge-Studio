using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Domain.Common;
using PromptForge.Infrastructure.Database;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class SqliteFoundationTests
{
    [Fact]
    public async Task SqliteWriteQueue_ShouldSerialize50ConcurrentWritesWithoutBusyError()
    {
        using var temp = new TempAppPaths();
        var factory = new SqliteConnectionFactory(temp.Paths);
        await using var queue = new SqliteWriteQueue(factory, NullLogger<SqliteWriteQueue>.Instance);
        var backups = new BackupRetentionManager(temp.Paths, factory, NullLogger<BackupRetentionManager>.Instance);
        var runner = new MigrationRunner(temp.Paths, queue, backups, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);

        var migrate = await runner.RunMigrationsAsync();
        migrate.IsSuccess.Should().BeTrue();

        var tasks = Enumerable.Range(1, 50).Select(i => queue.EnqueueAsync(
            async (conn, ct) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO audit_logs (correlation_id, action, entity_type, entity_id, metadata_json, created_at)
                    VALUES (@cid, 'CONCURRENT_TEST', 'AUDIT', @eid, '{}', @ts);
                    """;
                cmd.Parameters.AddWithValue("@cid", $"cid-{i}");
                cmd.Parameters.AddWithValue("@eid", $"ent-{i}");
                cmd.Parameters.AddWithValue("@ts", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync(ct);
            }));

        var results = await Task.WhenAll(tasks);
        results.Should().AllSatisfy(r => r.IsSuccess.Should().BeTrue());

        await using var readConn = await factory.OpenConnectionAsync(readOnly: true);
        await using var countCmd = readConn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM audit_logs;";
        var count = Convert.ToInt32(await countCmd.ExecuteScalarAsync());
        count.Should().Be(50);

        await using var walCmd = readConn.CreateCommand();
        walCmd.CommandText = "PRAGMA journal_mode;";
        var journalMode = (await walCmd.ExecuteScalarAsync())?.ToString();
        journalMode.Should().BeEquivalentTo("wal");
    }

    [Fact]
    public async Task MigrationRunner_ShouldFailFast_WhenAppliedMigrationChecksumIsTampered()
    {
        using var temp = new TempAppPaths();
        var migrationDir = Path.Combine(temp.Paths.BaseDirectory, "custom_migrations");
        Directory.CreateDirectory(migrationDir);

        var migFile = Path.Combine(migrationDir, "0001_test_table.sql");
        await File.WriteAllTextAsync(migFile, "CREATE TABLE test_items (id TEXT PRIMARY KEY);");

        var factory = new SqliteConnectionFactory(temp.Paths);
        await using var queue = new SqliteWriteQueue(factory, NullLogger<SqliteWriteQueue>.Instance);
        var backups = new BackupRetentionManager(temp.Paths, factory, NullLogger<BackupRetentionManager>.Instance);
        var source = new DirectoryMigrationSource(migrationDir);
        var runner = new MigrationRunner(temp.Paths, queue, backups, source, NullLogger<MigrationRunner>.Instance);

        var firstRun = await runner.RunMigrationsAsync();
        firstRun.IsSuccess.Should().BeTrue();
        firstRun.Value!.AppliedCount.Should().Be(1);

        // Tamper with already-applied migration
        await File.WriteAllTextAsync(migFile, "CREATE TABLE test_items (id TEXT PRIMARY KEY, extra TEXT);");

        var tamperedRun = await runner.RunMigrationsAsync();
        tamperedRun.IsFailure.Should().BeTrue();
        tamperedRun.Error!.Code.Should().Be(ErrorCodes.DbMigrationFailed);
    }

    [Fact]
    public async Task Fts5Triggers_ShouldSyncInsertUpdateDeleteForBlocksAndOverrides()
    {
        using var temp = new TempAppPaths();
        var factory = new SqliteConnectionFactory(temp.Paths);
        await using var queue = new SqliteWriteQueue(factory, NullLogger<SqliteWriteQueue>.Instance);
        var backups = new BackupRetentionManager(temp.Paths, factory, NullLogger<BackupRetentionManager>.Instance);
        var runner = new MigrationRunner(temp.Paths, queue, backups, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(queue, NullLogger<DatabaseSeeder>.Instance);

        (await runner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();
        (await seeder.SeedAsync()).IsSuccess.Should().BeTrue();

        // 1. Insert new block with Vietnamese diacritics -> FTS5 indexed
        (await queue.EnqueueAsync(async (conn, ct) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO prompt_blocks (
                    id, pack_id, slug, phase_key, platform_key, category, title,
                    content_md, content_hash, version, is_active, updated_at
                )
                VALUES (
                    'blk_fts_test', 'pack_core_v1', 'fts-sync-test', 'phase_1', 'DESKTOP_NATIVE', 'test',
                    'Kiểm thử FTS5 tiếng Việt', 'Nội dung gốc đặc thù alpha_token_vn', 'hash1', 1, 1, '2026-12-28T00:00:00Z'
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        })).IsSuccess.Should().BeTrue();

        (await SearchFtsIdsAsync(factory, "alpha_token_vn")).Should().Contain("blk_fts_test");

        // 2. Insert User Override -> FTS5 switches to override content
        (await queue.EnqueueAsync(async (conn, ct) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO user_block_overrides (block_id, base_version, base_hash, override_content_md, updated_at)
                VALUES ('blk_fts_test', 1, 'hash1', 'Nội dung ghi đè beta_override_vn', '2026-12-28T01:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        })).IsSuccess.Should().BeTrue();

        (await SearchFtsIdsAsync(factory, "beta_override_vn")).Should().Contain("blk_fts_test");
        (await SearchFtsIdsAsync(factory, "alpha_token_vn")).Should().NotContain("blk_fts_test");

        // 3. Delete User Override (Reset to Base) -> FTS5 restores Base content
        (await queue.EnqueueAsync(async (conn, ct) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM user_block_overrides WHERE block_id = 'blk_fts_test';";
            await cmd.ExecuteNonQueryAsync(ct);
        })).IsSuccess.Should().BeTrue();

        (await SearchFtsIdsAsync(factory, "alpha_token_vn")).Should().Contain("blk_fts_test");

        // 4. Delete Base Block -> FTS5 removes entry
        (await queue.EnqueueAsync(async (conn, ct) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM prompt_blocks WHERE id = 'blk_fts_test';";
            await cmd.ExecuteNonQueryAsync(ct);
        })).IsSuccess.Should().BeTrue();

        (await SearchFtsIdsAsync(factory, "alpha_token_vn")).Should().NotContain("blk_fts_test");
    }

    [Fact]
    public async Task DatabaseSeeder_ShouldBeIdempotent_AcrossConsecutiveRuns()
    {
        using var temp = new TempAppPaths();
        var factory = new SqliteConnectionFactory(temp.Paths);
        await using var queue = new SqliteWriteQueue(factory, NullLogger<SqliteWriteQueue>.Instance);
        var backups = new BackupRetentionManager(temp.Paths, factory, NullLogger<BackupRetentionManager>.Instance);
        var runner = new MigrationRunner(temp.Paths, queue, backups, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(queue, NullLogger<DatabaseSeeder>.Instance);

        (await runner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();

        var run1 = await seeder.SeedAsync();
        var run2 = await seeder.SeedAsync();

        run1.IsSuccess.Should().BeTrue();
        run2.IsSuccess.Should().BeTrue();
        run1.Value!.PromptBlocksCount.Should().BeGreaterThanOrEqualTo(10);
        run2.Value.Should().BeEquivalentTo(run1.Value);
    }

    [Fact]
    public async Task BackupRetentionManager_ShouldRetainAtMost5LatestBackups()
    {
        using var temp = new TempAppPaths();
        var factory = new SqliteConnectionFactory(temp.Paths);
        await using var queue = new SqliteWriteQueue(factory, NullLogger<SqliteWriteQueue>.Instance);
        var backups = new BackupRetentionManager(temp.Paths, factory, NullLogger<BackupRetentionManager>.Instance);
        var runner = new MigrationRunner(temp.Paths, queue, backups, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);

        (await runner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();

        for (var i = 1; i <= 8; i++)
        {
            var res = await backups.CreateBackupAsync($"000{i}");
            res.IsSuccess.Should().BeTrue();
            await Task.Delay(15); // ensure distinct millisecond timestamps
        }

        var list = await backups.ListBackupsAsync();
        list.IsSuccess.Should().BeTrue();
        list.Value!.Should().HaveCount(BackupRetentionManager.MaxRetainedBackups);
    }

    private static async Task<List<string>> SearchFtsIdsAsync(ISqliteConnectionFactory factory, string query)
    {
        await using var conn = await factory.OpenConnectionAsync(readOnly: true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT block_id FROM prompt_blocks_fts WHERE prompt_blocks_fts MATCH @q;";
        cmd.Parameters.AddWithValue("@q", query);

        var ids = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }
}
