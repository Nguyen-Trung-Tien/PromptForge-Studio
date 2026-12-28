using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Infrastructure.AI;
using PromptForge.Infrastructure.Concurrency;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Tokenization;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class Phase6InfraRegressionTests
{
    [Fact]
    public async Task BackupRetentionManager_MixedReasons_ShouldAlwaysKeep5NewestByTimestamp()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();

        // Mixed alphabetical reasons where newer reasons sort alphabetically BEFORE older ones
        var reasons = new[] { "z_first", "y_second", "x_third", "m_fourth", "c_fifth", "b_sixth", "a_seventh" };
        var createdFiles = new List<string>();
        foreach (var reason in reasons)
        {
            await Task.Delay(25);
            var res = await backupMgr.CreateBackupAsync(reason);
            res.IsSuccess.Should().BeTrue();
            createdFiles.Add(res.Value!.FileName);
        }

        var list = await backupMgr.ListBackupsAsync();
        list.IsSuccess.Should().BeTrue();
        list.Value!.Should().HaveCount(BackupRetentionManager.MaxRetainedBackups);

        // Must retain the 5 newest backups (x_third .. a_seventh), NOT z_first / y_second
        var retainedNames = list.Value!.Select(b => b.FileName).ToList();
        retainedNames.Should().Contain(createdFiles[^1]); // a_seventh (newest)
        retainedNames.Should().Contain(createdFiles[^2]); // b_sixth
        retainedNames.Should().NotContain(createdFiles[0]); // z_first (oldest)
        retainedNames.Should().NotContain(createdFiles[1]); // y_second (2nd oldest)
    }

    [Fact]
    public async Task StagingResolution_LogicRuleApproval_ShouldValidateDagAndInsertRule()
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
        var targetBlock = blocks[0];
        var now = DateTimeOffset.UtcNow.ToString("O");

        // 1. Valid staged LOGIC_RULE should be inserted into logic_rules upon approval
        var validRulePayload = JsonSerializer.Serialize(new
        {
            id = "rule_ai_staged_01",
            priority = 250,
            ifExprJson = """{"field":"platform","op":"==","value":"DESKTOP_NATIVE"}""",
            actionType = "REQUIRE",
            targetBlockId = targetBlock.Id,
            dependsOnBlockId = (string?)null,
            errorCode = (string?)null
        });

        var validItem = new KnowledgeStagingItem(
            "stg_rule_valid", "AI_INGEST", "LOGIC_RULE", "rule_ai_staged_01",
            validRulePayload, "PENDING", null, now, null);
        (await repo.EnqueueStagingItemsAsync([validItem])).IsSuccess.Should().BeTrue();

        var audit = new AuditLogEntry("cid_rule_1", "STAGING_APPROVED", "LOGIC_RULE", "rule_ai_staged_01", "{}", now);
        var approveRes = await repo.ResolveStagingItemAsync("stg_rule_valid", "APPROVED", null, "ok", null, audit);
        approveRes.IsSuccess.Should().BeTrue();

        var allRules = (await repo.GetRulesAsync(DatabaseSeeder.CorePackId)).Value!;
        allRules.Should().Contain(r => r.Id == "rule_ai_staged_01" && r.Priority == 250);

        // 2. Self-cyclic staged LOGIC_RULE must be rejected with RULE_CYCLE_DETECTED
        var cyclicPayload = JsonSerializer.Serialize(new
        {
            id = "rule_ai_cyclic",
            priority = 250,
            ifExprJson = "{}",
            actionType = "REQUIRE",
            targetBlockId = targetBlock.Id,
            dependsOnBlockId = targetBlock.Id
        });

        var cyclicItem = new KnowledgeStagingItem(
            "stg_rule_cyclic", "AI_INGEST", "LOGIC_RULE", "rule_ai_cyclic",
            cyclicPayload, "PENDING", null, now, null);
        (await repo.EnqueueStagingItemsAsync([cyclicItem])).IsSuccess.Should().BeTrue();

        var cyclicRes = await repo.ResolveStagingItemAsync("stg_rule_cyclic", "APPROVED", null, "bad", null, audit);
        cyclicRes.IsFailure.Should().BeTrue();
        cyclicRes.Error!.Code.Should().Be(ErrorCodes.RuleCycleDetected);
    }

    [Fact]
    public async Task LlmAdapters_EmptyOrSafetyBlockedResponse_ShouldReturnSchemaFailedWithoutUnhandledException()
    {
        var secretStore = new InMemorySecretStore(new Dictionary<string, string>
        {
            ["gemini_api_key"] = "AIzaTestKey123",
            ["openai_api_key"] = "sk-test-123"
        });

        var doc = new SanitizedDocument("doc.md", "hello", "nonce", "sys", "prompt");

        // Gemini returns empty candidates array (safety blocked)
        var geminiFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"candidates":[]}""", Encoding.UTF8, "application/json")
        });
        var gemini = new GeminiLlmAdapter(geminiFactory, secretStore);
        var gRes = await gemini.ExtractKnowledgeAsync(doc, new LlmRequestOptions("gemini-2.5-flash", SecretKeyName: "gemini_api_key"));
        gRes.IsFailure.Should().BeTrue();
        gRes.Error!.Code.Should().Be(ErrorCodes.ValidationSchemaFailed);

        // OpenAI returns empty choices array
        var openAiFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[]}""", Encoding.UTF8, "application/json")
        });
        var openAi = new OpenAiCompatibleLlmAdapter(openAiFactory, secretStore, "openai", "https://api.openai.com/v1", true);
        var oRes = await openAi.ExtractKnowledgeAsync(doc, new LlmRequestOptions("gpt-4o-mini", SecretKeyName: "openai_api_key"));
        oRes.IsFailure.Should().BeTrue();
        oRes.Error!.Code.Should().Be(ErrorCodes.ValidationSchemaFailed);
    }

    [Fact]
    public async Task SqliteConcurrency_RadarAndFtsAndSaveProject_ShouldHaveZeroSqliteBusy()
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

        var queries = new[] { ".NET", "C#", "\"quote", "-", "SQLite WAL" };
        var tasks = new List<Task>();

        for (var i = 0; i < 10; i++)
        {
            var idx = i;
            tasks.Add(Task.Run(async () =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var radarRes = await repo.UpsertTechRadarItemsAsync([
                    new TechRadarItem($"stack_{idx}", "10.0", "2028-11-14", "NONE", "10.0.1", "https://endoflife.date", now)
                ]);
                radarRes.IsSuccess.Should().BeTrue();
            }));

            tasks.Add(Task.Run(async () =>
            {
                var ftsRes = await repo.SearchBlocksFtsAsync(DatabaseSeeder.CorePackId, queries[idx % queries.Length]);
                ftsRes.IsSuccess.Should().BeTrue();
            }));

            tasks.Add(Task.Run(async () =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var projRes = await repo.UpsertProjectAsync(new ProjectRecord(
                    $"proj_conc_{idx}", $"Concurrent {idx}", null, 1, """{"projectName":"C"}""", 1, now, now));
                projRes.IsSuccess.Should().BeTrue();
            }));
        }

        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task SqliteExplainQueryPlan_With1000Blocks_ShouldHaveZeroFullTableScan()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var seeder = new DatabaseSeeder(writeQueue, NullLogger<DatabaseSeeder>.Instance);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();
        (await seeder.SeedAsync()).IsSuccess.Should().BeTrue();

        // Seed 1,000 blocks to validate query plans at scale
        var bulkRes = await writeQueue.EnqueueAsync(async (conn, ct) =>
        {
            await using var tx = await conn.BeginTransactionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
            cmd.CommandText = """
                INSERT INTO prompt_blocks (id, pack_id, slug, phase_key, platform_key, category, title, content_md, content_hash, version, is_active, updated_at)
                VALUES (@id, @pack_id, @slug, @phase, @platform, 'perf', @title, @md, @hash, 1, 1, @ts);
                """;
            var pId = cmd.Parameters.Add("@id", Microsoft.Data.Sqlite.SqliteType.Text);
            var pPack = cmd.Parameters.Add("@pack_id", Microsoft.Data.Sqlite.SqliteType.Text);
            var pSlug = cmd.Parameters.Add("@slug", Microsoft.Data.Sqlite.SqliteType.Text);
            var pPhase = cmd.Parameters.Add("@phase", Microsoft.Data.Sqlite.SqliteType.Text);
            var pPlat = cmd.Parameters.Add("@platform", Microsoft.Data.Sqlite.SqliteType.Text);
            var pTitle = cmd.Parameters.Add("@title", Microsoft.Data.Sqlite.SqliteType.Text);
            var pMd = cmd.Parameters.Add("@md", Microsoft.Data.Sqlite.SqliteType.Text);
            var pHash = cmd.Parameters.Add("@hash", Microsoft.Data.Sqlite.SqliteType.Text);
            var pTs = cmd.Parameters.Add("@ts", Microsoft.Data.Sqlite.SqliteType.Text);

            var ts = DateTimeOffset.UtcNow.ToString("O");
            for (var i = 0; i < 1000; i++)
            {
                pId.Value = $"blk_scale_{i:D4}";
                pPack.Value = DatabaseSeeder.CorePackId;
                pSlug.Value = $"scale_slug_{i:D4}";
                pPhase.Value = $"phase_{i % 5}";
                pPlat.Value = i % 2 == 0 ? "DESKTOP_NATIVE" : "WEB_FULLSTACK";
                pTitle.Value = $"Scale Block {i}";
                pMd.Value = $"# Block {i}\nContent for .NET 10 WinUI 3 benchmark.";
                pHash.Value = $"hash_{i:D4}";
                pTs.Value = ts;
                await cmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
            return Unit.Value;
        });
        bulkRes.IsSuccess.Should().BeTrue();

        await using var conn = await connFactory.OpenConnectionAsync(readOnly: true);

        async Task<List<string>> ExplainAsync(string sql)
        {
            var details = new List<string>();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"EXPLAIN QUERY PLAN {sql}";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                details.Add(r.GetString(3));
            }

            return details;
        }

        // Primary queries must use indexes or FTS5 virtual table (0 full table SCAN)
        var planBlocks = await ExplainAsync($"SELECT id, slug FROM prompt_blocks WHERE pack_id = '{DatabaseSeeder.CorePackId}' AND phase_key = 'phase_0';");
        planBlocks.Should().AllSatisfy(d => d.Should().NotStartWith("SCAN prompt_blocks", "blocks query must use index"));

        var planRules = await ExplainAsync($"SELECT id FROM logic_rules WHERE pack_id = '{DatabaseSeeder.CorePackId}' AND is_active = 1 ORDER BY priority DESC;");
        planRules.Should().AllSatisfy(d => d.Should().NotStartWith("SCAN logic_rules", "rules query must use index"));

        var planFts = await ExplainAsync("SELECT rowid FROM prompt_blocks_fts WHERE prompt_blocks_fts MATCH '\"WinUI\"*';");
        planFts.Should().Contain(d => d.Contains("VIRTUAL TABLE INDEX", StringComparison.OrdinalIgnoreCase));

        var planRuns = await ExplainAsync("SELECT id FROM compiled_runs WHERE project_id = 'proj_1' ORDER BY created_at DESC;");
        planRuns.Should().AllSatisfy(d => d.Should().NotStartWith("SCAN compiled_runs", "compiled_runs query must use index"));
    }

    [Fact]
    public void TiktokenCounter_VietnameseConsistency_AndUnder30ms()
    {
        var counter = new TiktokenCounterService();
        var sample = string.Join('\n', Enumerable.Repeat(
            "Biên dịch prompt kiến trúc sạch .NET 10 LTS WinUI 3 với SQLite WAL + FTS5 và bảo vệ dữ liệu DPAPI.", 30));

        // Warmup lazy tokenizer load
        var first = counter.CountTokens(sample, TokenizerEncoding.O200kBase);
        first.TokenCount.Should().BeGreaterThan(100);

        var sw = Stopwatch.StartNew();
        var second = counter.CountTokens(sample, TokenizerEncoding.O200kBase);
        sw.Stop();

        second.TokenCount.Should().Be(first.TokenCount);
        sw.Elapsed.TotalMilliseconds.Should().BeLessThan(30);
    }

    [Fact]
    public async Task BackgroundTaskRunner_ActiveTasksChanged_ShouldTrackConcurrentTasksAndCancelIndependently()
    {
        using var runner = new BackgroundTaskRunner();
        var snapshots = new List<int>();
        runner.ActiveTasksChanged += (_, tasks) =>
        {
            lock (snapshots) snapshots.Add(tasks.Count);
        };

        var startedA = new TaskCompletionSource();
        var startedB = new TaskCompletionSource();

        var taskA = runner.RunAsync<string>("task_a", BackgroundTaskCategory.Network, async (_, ct) =>
        {
            startedA.TrySetResult();
            await Task.Delay(5000, ct);
            return Result<string, AppError>.Ok("A");
        });

        var taskB = runner.RunAsync<string>("task_b", BackgroundTaskCategory.Network, async (_, ct) =>
        {
            startedB.TrySetResult();
            await Task.Delay(80, ct);
            return Result<string, AppError>.Ok("B");
        });

        await Task.WhenAll(startedA.Task, startedB.Task);
        runner.ActiveTasks.Should().HaveCount(2);

        runner.CancelTask("task_a").Should().BeTrue();
        var resA = await taskA;
        var resB = await taskB;

        resA.IsFailure.Should().BeTrue();
        resA.Error!.Code.Should().Be(ErrorCodes.InternalCancelled);
        resB.IsSuccess.Should().BeTrue();
        resB.Value.Should().Be("B");
        runner.ActiveTasks.Should().BeEmpty();
        snapshots.Should().Contain(2);
    }

    [Fact]
    public void WebView2Assets_StaticSecurityAudit_ShouldEnforceCspAndXssEscaping()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PromptForgeStudio.slnx")))
        {
            dir = dir.Parent;
        }

        dir.Should().NotBeNull("repo root should be discoverable from test bin directory");
        var webDir = Path.Combine(dir!.FullName, "src", "PromptForge.App", "Assets", "WebView");
        var html = File.ReadAllText(Path.Combine(webDir, "index.html"));
        var js = File.ReadAllText(Path.Combine(webDir, "viewer.js"));
        var css = File.ReadAllText(Path.Combine(webDir, "viewer.css"));

        html.Should().Contain("connect-src 'none'");
        html.Should().Contain("object-src 'none'");
        js.Should().Contain("function escapeHtml");
        js.Should().Contain("function computeLcsDiff");
        css.Should().Contain("high-contrast");
        css.Should().Contain("forced-colors: active");
    }

    private sealed class InMemorySecretStore(Dictionary<string, string> secrets) : ISecretStorePort
    {
        public Task<Result<Unit, AppError>> SetSecretAsync(string keyName, string plaintextValue, CancellationToken ct = default)
        {
            secrets[keyName] = plaintextValue;
            return Task.FromResult(Result<Unit, AppError>.Ok(Unit.Value));
        }

        public Task<Result<string?, AppError>> GetSecretAsync(string keyName, CancellationToken ct = default) =>
            Task.FromResult(Result<string?, AppError>.Ok(secrets.TryGetValue(keyName, out var v) ? v : null));

        public Task<Result<bool, AppError>> HasSecretAsync(string keyName, CancellationToken ct = default) =>
            Task.FromResult(Result<bool, AppError>.Ok(secrets.ContainsKey(keyName)));

        public Task<Result<Unit, AppError>> DeleteSecretAsync(string keyName, CancellationToken ct = default)
        {
            secrets.Remove(keyName);
            return Task.FromResult(Result<Unit, AppError>.Ok(Unit.Value));
        }
    }

    private sealed class StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler(responder));

        private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(responder(request));
        }
    }
}
