using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Workspace;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class LibraryAndWorkspaceSyncTests
{
    [Fact]
    public async Task Prompts_CrudFts5AndVersionRestore_WorksEndToEnd()
    {
        using var temp = new TempAppPaths();
        var (factory, queue, library, _, _) = await CreateStackAsync(temp);
        await using (queue)
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            var created = await library.UpsertPromptAsync(new PromptItem(
                "prm_test_1", "test-prompt", "SQLite Query Optimizer", "Database",
                ["sqlite", "perf"], "Optimize slow queries", "Analyze {{sql_query}}",
                true, 1, now, now), "v1");

            Assert.True(created.IsSuccess);
            Assert.Equal(1, created.Value!.Version);

            var updated = await library.UpsertPromptAsync(created.Value with
            {
                ContentMd = "Analyze {{sql_query}} with EXPLAIN QUERY PLAN"
            }, "v2");
            Assert.True(updated.IsSuccess);
            Assert.Equal(2, updated.Value!.Version);

            var ftsRes = await library.SearchPromptsAsync(query: "EXPLAIN");
            Assert.True(ftsRes.IsSuccess);
            Assert.Contains(ftsRes.Value!, p => p.Id == "prm_test_1");

            var versionsRes = await library.GetPromptVersionsAsync("prm_test_1");
            Assert.True(versionsRes.IsSuccess);
            Assert.Equal(2, versionsRes.Value!.Count);

            var v1 = versionsRes.Value!.Single(v => v.Version == 1);
            var restored = await library.RestorePromptVersionAsync("prm_test_1", v1.Id);
            Assert.True(restored.IsSuccess);
            Assert.Equal(3, restored.Value!.Version);
            Assert.Equal("Analyze {{sql_query}}", restored.Value.ContentMd);

            // Verify Shared Repository & ProjectType filtering (WEB / MOBILE / DESKTOP / APP_NATIVE)
            var webPrompts = await library.SearchPromptsAsync(projectType: PromptProjectTypes.Web, sharedOnly: true);
            Assert.True(webPrompts.IsSuccess);
            Assert.NotEmpty(webPrompts.Value!);
            Assert.All(webPrompts.Value!, p => { Assert.Equal(PromptProjectTypes.Web, p.ProjectType); Assert.True(p.IsShared); });

            var mobilePrompts = await library.SearchPromptsAsync(projectType: PromptProjectTypes.Mobile, sharedOnly: true);
            Assert.True(mobilePrompts.IsSuccess);
            Assert.NotEmpty(mobilePrompts.Value!);

            var desktopPrompts = await library.SearchPromptsAsync(projectType: PromptProjectTypes.Desktop, sharedOnly: true);
            Assert.True(desktopPrompts.IsSuccess);
            Assert.NotEmpty(desktopPrompts.Value!);

            var nativePrompts = await library.SearchPromptsAsync(projectType: PromptProjectTypes.AppNative, sharedOnly: true);
            Assert.True(nativePrompts.IsSuccess);
            Assert.NotEmpty(nativePrompts.Value!);
        }
    }

    [Fact]
    public async Task AntigravityWorkspaceSync_PreviewApplyDisableAndScan_WorksForProjectRepo()
    {
        using var temp = new TempAppPaths();
        var (_, queue, library, syncService, _) = await CreateStackAsync(temp);
        await using (queue)
        {
            var repoRoot = Path.Combine(temp.Paths.BaseDirectory, "sample-repo");
            Directory.CreateDirectory(repoRoot);

            var now = DateTimeOffset.UtcNow.ToString("O");
            var wsRes = await library.UpsertWorkspaceAsync(new WorkspaceItem(
                "ws_test_repo", "Sample Repo", repoRoot, false, null, now, now));
            Assert.True(wsRes.IsSuccess);

            var rules = await library.SearchRulesAsync();
            var skills = await library.SearchSkillsAsync();
            Assert.True(rules.Value!.Count >= 2);
            Assert.True(skills.Value!.Count >= 2);

            var rule = rules.Value![0];
            var skill = skills.Value![0];

            await library.SetWorkspaceRuleEnabledAsync("ws_test_repo", rule.Id, true);
            await library.SetWorkspaceSkillEnabledAsync("ws_test_repo", skill.Id, true);

            // 1. Preview should show Add for rule + skill files
            var preview1 = await syncService.PreviewSyncAsync("ws_test_repo");
            Assert.True(preview1.IsSuccess);
            Assert.True(preview1.Value!.AddedCount >= 2);

            // 2. Apply Sync writes files to disk
            var apply1 = await syncService.ApplySyncAsync("ws_test_repo");
            Assert.True(apply1.IsSuccess);
            Assert.True(apply1.Value!.WrittenCount >= 2);
            Assert.True(File.Exists(Path.Combine(repoRoot, ".agents", "skills", skill.Slug, "SKILL.md")));

            // 3. Re-preview should show 0 changes
            var preview2 = await syncService.PreviewSyncAsync("ws_test_repo");
            Assert.True(preview2.IsSuccess);
            Assert.False(preview2.Value!.HasChanges);

            // 4. Scan disk discovers the synced rules and skills
            var scanRes = await syncService.ScanWorkspaceAsync(repoRoot, isGlobal: false);
            Assert.True(scanRes.IsSuccess);
            Assert.Single(scanRes.Value!.Rules);
            Assert.Single(scanRes.Value!.Skills);

            // 5. Disable skill and sync removes its managed files cleanly
            await library.SetWorkspaceSkillEnabledAsync("ws_test_repo", skill.Id, false);
            var preview3 = await syncService.PreviewSyncAsync("ws_test_repo");
            Assert.True(preview3.Value!.DeletedCount >= 1);

            var apply3 = await syncService.ApplySyncAsync("ws_test_repo");
            Assert.True(apply3.IsSuccess);
            Assert.True(apply3.Value!.DeletedCount >= 1);
            Assert.False(File.Exists(Path.Combine(repoRoot, ".agents", "skills", skill.Slug, "SKILL.md")));
        }
    }

    private static async Task<(
        SqliteConnectionFactory Factory,
        SqliteWriteQueue Queue,
        SqliteLibraryRepository Library,
        AntigravityWorkspaceSyncService Sync,
        SqliteKnowledgeRepository Knowledge)> CreateStackAsync(TempAppPaths temp)
    {
        var factory = new SqliteConnectionFactory(temp.Paths);
        var queue = new SqliteWriteQueue(factory, NullLogger<SqliteWriteQueue>.Instance);
        var backups = new BackupRetentionManager(temp.Paths, factory, NullLogger<BackupRetentionManager>.Instance);
        var migrator = new MigrationRunner(temp.Paths, queue, backups, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var migRes = await migrator.RunMigrationsAsync();
        Assert.True(migRes.IsSuccess);

        var seeder = new DatabaseSeeder(queue, NullLogger<DatabaseSeeder>.Instance);
        var seedRes = await seeder.SeedAsync();
        Assert.True(seedRes.IsSuccess);

        var knowledge = new SqliteKnowledgeRepository(factory, queue);
        var library = new SqliteLibraryRepository(factory, queue);
        var guard = new FileSystemGuard();
        var sync = new AntigravityWorkspaceSyncService(library, knowledge, guard);
        return (factory, queue, library, sync, knowledge);
    }
}
