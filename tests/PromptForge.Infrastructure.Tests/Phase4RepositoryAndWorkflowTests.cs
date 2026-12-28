using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Application.Compilation;
using PromptForge.Application.Ports;
using PromptForge.Application.Rules;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Tokenization;
using PromptForge.Infrastructure.Workspace;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class Phase4RepositoryAndWorkflowTests
{
    [Fact]
    public async Task ProjectsCrud_OptimisticLocking_CompiledRuns_And_FtsSanitizedSearch_ShouldWorkEndToEnd()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(writeQueue, NullLogger<DatabaseSeeder>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();
        (await seeder.SeedAsync()).IsSuccess.Should().BeTrue();

        // 1. Create Project + Optimistic Locking check
        var now = DateTimeOffset.UtcNow.ToString("O");
        var proj = new ProjectRecord("proj_b2_test", "Batch 2 App", null, 1, """{"projectName":"Batch 2 App","platform":"DESKTOP_NATIVE"}""", 1, now, now);
        var created = await repo.UpsertProjectAsync(proj);
        created.IsSuccess.Should().BeTrue();

        var conflict = await repo.UpsertProjectAsync(proj with { Name = "Stale" }, expectedVersion: 99);
        conflict.IsSuccess.Should().BeFalse();
        conflict.Error!.Code.Should().Be(ErrorCodes.DbConcurrencyConflict);

        var updated = await repo.UpsertProjectAsync(proj with { Name = "Batch 2 Updated" }, expectedVersion: 1);
        updated.IsSuccess.Should().BeTrue();
        updated.Value!.Version.Should().Be(2);

        // 2. Save CompiledRun + Update DoD Checklist
        var run = new CompiledRunRecord("run_b2_1", proj.Id, "1.0.0", "[]", "{}", """[{"Id":"c1","PhaseKey":"phase_0","Title":"DoD 1","IsCompleted":false}]""", now);
        (await repo.SaveCompiledRunAsync(run)).IsSuccess.Should().BeTrue();
        (await repo.UpdateCompiledRunChecklistAsync(run.Id, """[{"Id":"c1","PhaseKey":"phase_0","Title":"DoD 1","IsCompleted":true}]""")).IsSuccess.Should().BeTrue();

        var runs = await repo.GetCompiledRunsAsync(proj.Id);
        runs.IsSuccess.Should().BeTrue();
        runs.Value!.Should().ContainSingle(r => r.Id == "run_b2_1" && r.PhaseChecklistJson.Contains("true"));

        // 3. FTS5 Sanitized Search with special chars (.NET, C#, quotes, hyphens)
        foreach (var query in new[] { ".NET", "C#", "\"quoted\" -test*", "WinUI", "PostgreSQL" })
        {
            var ftsRes = await repo.SearchBlocksFtsAsync(DatabaseSeeder.CorePackId, query);
            ftsRes.IsSuccess.Should().BeTrue($"FTS5 query '{query}' must never crash");
        }

        // 4. Delete Project
        (await repo.DeleteProjectAsync(proj.Id)).IsSuccess.Should().BeTrue();
        (await repo.GetProjectByIdAsync(proj.Id)).Value.Should().BeNull();
    }

    [Fact]
    public async Task ExportBridge_WhenTargetFileIsLocked_ShouldRollbackCleanlyAndReturnIoFileLocked()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(writeQueue, NullLogger<DatabaseSeeder>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();
        (await seeder.SeedAsync()).IsSuccess.Should().BeTrue();

        var ruleEngine = new RuleEngineService(repo, new GraphValidator());
        var compiler = new PromptCompilerService(repo, ruleEngine, new TemplateValidator(), new TiktokenCounterService());
        var cfg = new ProjectConfig { ProjectName = "LockTest", Platform = "DESKTOP_NATIVE", Stack = "DOTNET_10_WINUI3", InfraMode = "LOCAL_EMBEDDED" };
        var compiled = await compiler.CompileAsync(cfg, DatabaseSeeder.CorePackId);
        compiled.IsSuccess.Should().BeTrue();

        var exportDir = Path.Combine(temp.Paths.BaseDirectory, "locked_export");
        var promptsDir = Path.Combine(exportDir, "prompts");
        Directory.CreateDirectory(promptsDir);
        var lockedFile = Path.Combine(promptsDir, "PHASE_0.md");
        await File.WriteAllTextAsync(lockedFile, "ORIGINAL_CONTENT");

        var bridge = new ExportBridgeService(new FileSystemGuard(), repo);

        // Hold an exclusive lock on PHASE_0.md to simulate external process lock
        using (new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var writeRes = await bridge.WriteToLocalRepoAsync(compiled.Value!, exportDir);
            writeRes.IsSuccess.Should().BeFalse();
            writeRes.Error!.Code.Should().Be(ErrorCodes.IoFileLocked);
        }

        // Verify original file content is intact after rollback
        (await File.ReadAllTextAsync(lockedFile)).Should().Be("ORIGINAL_CONTENT");
    }

    [Fact]
    public async Task StagingResolution_ShouldEnforceOptimisticLocking_AndPersistOverrideAndAuditLog()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(writeQueue, NullLogger<DatabaseSeeder>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();
        (await seeder.SeedAsync()).IsSuccess.Should().BeTrue();

        var blocks = (await repo.GetBlocksAsync(DatabaseSeeder.CorePackId)).Value!;
        var target = blocks[0];
        var now = DateTimeOffset.UtcNow.ToString("O");
        var staging = new KnowledgeStagingItem(
            "stg_b3_conflict",
            "PACK_SYNC",
            "PROMPT_BLOCK",
            target.Id,
            """{"baseContent":"old","incomingContent":"new","userOverrideContent":"user"}""",
            "PENDING",
            null,
            now,
            null);

        (await repo.EnqueueStagingItemsAsync([staging])).IsSuccess.Should().BeTrue();

        var audit = new AuditLogEntry("corr_b3", "STAGING_APPROVED", "PROMPT_BLOCK", target.Id, "{}", now);

        // Stale expectedBaseVersion -> DB_CONCURRENCY_CONFLICT
        var stale = await repo.ResolveStagingItemAsync(staging.Id, "MERGED", "# Merged", "note", expectedBaseVersion: 999, audit);
        stale.IsSuccess.Should().BeFalse();
        stale.Error!.Code.Should().Be(ErrorCodes.DbConcurrencyConflict);

        // Valid resolution -> persists UserOverride + marks MERGED + writes AuditLog
        var ok = await repo.ResolveStagingItemAsync(staging.Id, "MERGED", "# Merged Final", "approved", expectedBaseVersion: target.Version, audit);
        ok.IsSuccess.Should().BeTrue();

        var overrides = (await repo.GetOverridesAsync(DatabaseSeeder.CorePackId)).Value!;
        overrides.Should().ContainKey(target.Id);
        overrides[target.Id].OverrideContentMd.Should().Be("# Merged Final");
    }

    [Fact]
    public async Task PerformanceSlo_Compile5PhasesUnder50ms_And_Fts5SearchUnder30ms()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(writeQueue, NullLogger<DatabaseSeeder>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();
        (await seeder.SeedAsync()).IsSuccess.Should().BeTrue();

        var ruleEngine = new RuleEngineService(repo, new GraphValidator());
        var compiler = new PromptCompilerService(repo, ruleEngine, new TemplateValidator(), new TiktokenCounterService());
        var linter = new CrossPhaseContractLinter();
        var cfg = new ProjectConfig { ProjectName = "PerfBench", Platform = "DESKTOP_NATIVE", Stack = "DOTNET_10_WINUI3", InfraMode = "LOCAL_EMBEDDED" };

        // Warmup tokenizer & SQLite cache
        (await compiler.CompileAsync(cfg, DatabaseSeeder.CorePackId)).IsSuccess.Should().BeTrue();

        var compileSw = System.Diagnostics.Stopwatch.StartNew();
        var compiled = await compiler.CompileAsync(cfg, DatabaseSeeder.CorePackId);
        var lint = linter.Lint(compiled.Value!);
        compileSw.Stop();

        compiled.IsSuccess.Should().BeTrue();
        lint.IsSuccess.Should().BeTrue();
        compileSw.ElapsedMilliseconds.Should().BeLessThan(50, "Offline 5-phase compile + lint + tokenize must be < 50ms");

        var ftsSw = System.Diagnostics.Stopwatch.StartNew();
        var hits = await repo.SearchBlocksFtsAsync(DatabaseSeeder.CorePackId, ".NET WinUI");
        ftsSw.Stop();

        hits.IsSuccess.Should().BeTrue();
        ftsSw.ElapsedMilliseconds.Should().BeLessThan(30, "SQLite FTS5 sanitized search must be < 30ms");
    }
}
