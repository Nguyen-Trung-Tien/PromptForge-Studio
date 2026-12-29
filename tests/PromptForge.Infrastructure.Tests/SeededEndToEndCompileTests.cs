using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Application.Compilation;
using PromptForge.Application.Ports;
using PromptForge.Application.Rules;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;
using PromptForge.Infrastructure.AI;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Tokenization;
using PromptForge.Infrastructure.Workspace;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class SeededEndToEndCompileTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    [Fact]
    public async Task SeededPack_DesktopAndWeb_ShouldCompileWithZeroUnresolvedVariables_AndReflectRenamedProjectName()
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

        // 1. Desktop Native with stale snake_case variable in Variables must still use updated ProjectName & UI/Theme vars
        var desktopConfig = new ProjectConfig
        {
            ProjectName = "Renamed Desktop Studio",
            Platform = "DESKTOP_NATIVE",
            Stack = "DOTNET_10_WINUI3",
            InfraMode = "LOCAL_EMBEDDED",
            DesktopTopology = "LOCAL_EMBEDDED",
            Variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["project_name"] = "Stale Old Name",
                ["ui_style"] = "LINEAR_SOLID",
                ["theme_name"] = "Nord Frost",
                ["i18n_locale"] = "bilingual",
                ["repoMode"] = "BROWNFIELD_UPGRADE"
            }
        };

        var desktopCompile = await compiler.CompileAsync(desktopConfig, DatabaseSeeder.CorePackId);
        desktopCompile.IsSuccess.Should().BeTrue();
        var desktopLint = linter.Lint(desktopCompile.Value!);
        desktopLint.IsSuccess.Should().BeTrue();
        desktopLint.Value!.Issues.Where(i => i.Code == ErrorCodes.LintUnresolvedVar).Should().BeEmpty();
        desktopCompile.Value!.Phases[0].MarkdownContent.Should().Contain("Renamed Desktop Studio");
        desktopCompile.Value!.Phases[0].MarkdownContent.Should().NotContain("Stale Old Name");
        desktopCompile.Value!.Phases[0].MarkdownContent.Should().Contain("LINEAR_SOLID");
        desktopCompile.Value!.Phases[0].MarkdownContent.Should().Contain("Nord Frost");
        desktopCompile.Value!.Phases[0].MarkdownContent.Should().Contain("bilingual");
        desktopCompile.Value!.Phases[0].MarkdownContent.Should().Contain("BROWNFIELD_UPGRADE");

        // 2. Web Fullstack should compile cleanly with 0 unresolved variables and no Desktop blocks
        var webConfig = new ProjectConfig
        {
            ProjectName = "Acme Web SaaS",
            Platform = "WEB_FULLSTACK",
            Stack = "NEXTJS_NESTJS_DRIZZLE",
            InfraMode = "DOCKER_COMPOSE",
            DesktopTopology = "CLIENT_SERVER"
        };

        var webCompile = await compiler.CompileAsync(webConfig, DatabaseSeeder.CorePackId);
        webCompile.IsSuccess.Should().BeTrue();
        var webLint = linter.Lint(webCompile.Value!);
        webLint.IsSuccess.Should().BeTrue();
        webLint.Value!.Issues.Where(i => i.Code == ErrorCodes.LintUnresolvedVar).Should().BeEmpty();
        webCompile.Value!.Phases[0].MarkdownContent.Should().Contain("Acme Web SaaS");
        webCompile.Value!.Phases.SelectMany(p => p.BlockIds).Should().NotContain(id => id.StartsWith("blk_desk_"));
    }

    [Fact]
    public void CrossPhaseContractLinter_ShouldNotFlagStandardEnvVarsAsErrorCodeMismatch()
    {
        var linter = new CrossPhaseContractLinter();
        var config = new ProjectConfig
        {
            ProjectName = "EnvVarApp",
            Platform = "WEB_FULLSTACK",
            Stack = "NEXTJS_NESTJS_DRIZZLE",
            InfraMode = "DOCKER_COMPOSE",
            DeclaredErrorCodes = ["ERR_AUTH_FAILED"]
        };

        var bundle = new CompiledPromptBundle(
            DatabaseSeeder.CorePackId,
            "1.0.0",
            config,
            [
                new CompiledPhaseOutput("phase_0", "Phase 0", 0, "# Phase 0\nError: ERR_AUTH_FAILED", ["b0"], [], 10),
                new CompiledPhaseOutput("phase_1", "Phase 1", 1, "# Phase 1\nConfigure DB_HOST, DB_PORT, AI_MODEL and IO_TIMEOUT.", ["b1"], [], 15)
            ],
            [],
            25,
            DateTimeOffset.UtcNow);

        var res = linter.Lint(bundle);
        res.IsSuccess.Should().BeTrue();
        res.Value!.IsValid.Should().BeTrue();
        res.Value.Issues.Should().BeEmpty();
    }

    [Fact]
    public async Task BackupRetentionManager_RestoreBackupAsync_ShouldRestorePreviousDatabaseStateSafely()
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

        var backupRes = await backupMgr.CreateBackupAsync("before_delete");
        backupRes.IsSuccess.Should().BeTrue();

        // Delete sample project after backup
        var projectsBefore = (await repo.GetProjectsAsync()).Value!;
        projectsBefore.Should().NotBeEmpty();
        (await repo.DeleteProjectAsync(projectsBefore[0].Id)).IsSuccess.Should().BeTrue();
        (await repo.GetProjectsAsync()).Value!.Should().BeEmpty();

        // Restore backup -> sample project must return
        var restoreRes = await backupMgr.RestoreBackupAsync(backupRes.Value!.FullPath);
        restoreRes.IsSuccess.Should().BeTrue();

        var projectsAfter = (await repo.GetProjectsAsync()).Value!;
        projectsAfter.Should().HaveCount(1);
        projectsAfter[0].Id.Should().Be(projectsBefore[0].Id);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task ClaudeLlmAdapter_ShouldRequireKey_AndParseModelsAndProposals()
    {
        using var temp = new TempAppPaths();
        var secretStore = new WindowsDpapiSecretStore(temp.Paths);

        using var httpClient = new HttpClient(new StubHttpMessageHandler(req =>
        {
            req.Headers.GetValues("x-api-key").Single().Should().Be("sk-ant-test-123");
            req.Headers.GetValues("anthropic-version").Single().Should().Be(ClaudeLlmAdapter.AnthropicVersion);

            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"data":[{"id":"claude-3-5-sonnet-latest"}]}""", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"content":[{"type":"text","text":"{\"blocks\":[{\"slug\":\"claude-blk\",\"phaseKey\":\"phase_0\",\"platformKey\":\"DESKTOP_NATIVE\",\"category\":\"arch\",\"title\":\"Claude Block\",\"contentMd\":\"Hello {{project_name}}\"}],\"rules\":[]}"}]}""",
                    Encoding.UTF8,
                    "application/json")
            };
        }));

        var adapter = new ClaudeLlmAdapter(new SingleClientFactory(httpClient), secretStore);

        // Missing key must fail fast with AI_KEY_MISSING
        var missingRes = await adapter.ListAvailableModelsAsync();
        missingRes.IsFailure.Should().BeTrue();
        missingRes.Error!.Code.Should().Be(ErrorCodes.AiKeyMissing);

        // Save key & verify models + extraction
        (await secretStore.SetSecretAsync("claude_api_key", "sk-ant-test-123")).IsSuccess.Should().BeTrue();
        var modelsRes = await adapter.ListAvailableModelsAsync();
        modelsRes.IsSuccess.Should().BeTrue();
        modelsRes.Value!.Should().ContainSingle(m => m.Id == "claude-3-5-sonnet-latest");

        var doc = new SanitizedDocument("doc.md", "body", "nonce1", "sys", "user");
        var extractRes = await adapter.ExtractKnowledgeAsync(doc, new LlmRequestOptions("claude-3-5-sonnet-latest"));
        extractRes.IsSuccess.Should().BeTrue();
        extractRes.Value!.Blocks.Should().ContainSingle(b => b.Slug == "claude-blk");
    }

    [Fact]
    public async Task LocalRepoScanner_MonorepoWithNextAndNest_ShouldDetectBothAndEmitCanonicalStack()
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), $"pf_monorepo_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRepo);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(tempRepo, "package.json"),
                """{"dependencies":{"next":"15.5.0","@nestjs/core":"11.0.0","drizzle-orm":"0.40.0"}}""");

            var scanner = new LocalRepoScanner(new FileSystemGuard());
            var res = await scanner.ScanAsync(tempRepo);

            res.IsSuccess.Should().BeTrue();
            res.Value!.ProposedConfig.Platform.Should().Be("WEB_FULLSTACK");
            res.Value.ProposedConfig.Stack.Should().Be("NEXTJS_NESTJS_DRIZZLE");
            res.Value.Signals.Should().Contain(s => s.StackKey == "NEXTJS");
            res.Value.Signals.Should().Contain(s => s.StackKey == "NESTJS");
        }
        finally
        {
            if (Directory.Exists(tempRepo)) Directory.Delete(tempRepo, recursive: true);
        }
    }

    [Fact]
    public async Task StagingResolution_TechRadarAndExistingBlockWithoutCustomMerged_ShouldPersistChanges()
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

        var now = DateTimeOffset.UtcNow.ToString("O");
        var audit = new AuditLogEntry("cid_e2e", "STAGING_APPROVED", "TECH_RADAR_ITEM", "dotnet", "{}", now);

        // 1. Tech Radar approval should update tech_radar_items & create advisory block
        var radarPayload = JsonSerializer.Serialize(new
        {
            stackKey = "dotnet",
            recommendedVersion = "10.0.99",
            title = "Upgrade .NET to 10.0.99",
            contentMd = "# Tech Radar Advisory\nUpgrade to 10.0.99"
        });
        (await repo.EnqueueStagingItemsAsync([
            new KnowledgeStagingItem("stg_radar_1", "TECH_RADAR", "TECH_RADAR_ITEM", "dotnet", radarPayload, "PENDING", null, now, null)
        ])).IsSuccess.Should().BeTrue();

        (await repo.ResolveStagingItemAsync("stg_radar_1", "MERGED", null, "ok", null, audit)).IsSuccess.Should().BeTrue();
        var radarItems = (await repo.GetTechRadarItemsAsync()).Value!;
        radarItems.First(r => r.StackKey == "dotnet").RecommendedVersion.Should().Be("10.0.99");

        // 2. Existing block approval without custom mergedContentMd should persist packNew to user_block_overrides
        var blkPayload = JsonSerializer.Serialize(new
        {
            blockId = "blk_desk_p0_arch",
            slug = "desktop-phase0-architecture-spec",
            packNew = "# Updated Phase 0 for {{project_name}}"
        });
        (await repo.EnqueueStagingItemsAsync([
            new KnowledgeStagingItem("stg_blk_1", "PACK_SYNC", "PROMPT_BLOCK", "blk_desk_p0_arch", blkPayload, "PENDING", null, now, null)
        ])).IsSuccess.Should().BeTrue();

        (await repo.ResolveStagingItemAsync("stg_blk_1", "MERGED", null, "ok", null, audit)).IsSuccess.Should().BeTrue();
        var overrides = (await repo.GetOverridesAsync(DatabaseSeeder.CorePackId)).Value!;
        overrides.Should().ContainKey("blk_desk_p0_arch");
        overrides["blk_desk_p0_arch"].OverrideContentMd.Should().Be("# Updated Phase 0 for {{project_name}}");
    }
}
