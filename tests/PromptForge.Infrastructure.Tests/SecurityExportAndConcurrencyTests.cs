using System.IO.Compression;
using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Infrastructure.Concurrency;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Diagnostics;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Workspace;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class SecurityExportAndConcurrencyTests
{
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WindowsDpapiSecretStore_ShouldStoreInSecretsBin_AndReturnDecryptFailedOnCorruptBlob()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempAppPaths();
        using var vault = new WindowsDpapiSecretStore(temp.Paths);

        (await vault.SetSecretAsync("gemini_api_key", "AIzaSyTestSecretKey1234567890")).IsSuccess.Should().BeTrue();
        File.Exists(vault.VaultFilePath).Should().BeTrue();
        Path.GetFileName(vault.VaultFilePath).Should().Be("secrets.bin");

        // Ensure plaintext is not present on disk
        var rawBytes = await File.ReadAllTextAsync(vault.VaultFilePath);
        rawBytes.Should().NotContain("AIzaSyTestSecretKey1234567890");

        var loaded = await vault.GetSecretAsync("gemini_api_key");
        loaded.IsSuccess.Should().BeTrue();
        loaded.Value.Should().Be("AIzaSyTestSecretKey1234567890");

        // Corrupt the vault blob -> VAULT_DECRYPT_FAILED
        await File.WriteAllBytesAsync(vault.VaultFilePath, [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02]);
        var corruptRes = await vault.GetSecretAsync("gemini_api_key");
        corruptRes.IsFailure.Should().BeTrue();
        corruptRes.Error!.Code.Should().Be(ErrorCodes.VaultDecryptFailed);
    }

    [Fact]
    public void FileSystemGuard_ShouldBlockTraversal_FakePrefix_AndSymlinkEscape()
    {
        using var temp = new TempAppPaths();
        var guard = new FileSystemGuard();

        var repoRoot = Path.Combine(temp.Paths.BaseDirectory, "repo");
        var evilSibling = Path.Combine(temp.Paths.BaseDirectory, "repo-evil");
        Directory.CreateDirectory(repoRoot);
        Directory.CreateDirectory(evilSibling);

        // Traversal attack
        var traversal = guard.ValidatePath(repoRoot, @"..\..\Windows\System32\cmd.exe");
        traversal.IsFailure.Should().BeTrue();
        traversal.Error!.Code.Should().Be(ErrorCodes.IoPathDenied);

        // Sibling fake prefix attack (C:\...\repo vs C:\...\repo-evil\secret.txt)
        var fakePrefix = guard.ValidatePath(repoRoot, Path.Combine(evilSibling, "secret.txt"));
        fakePrefix.IsFailure.Should().BeTrue();
        fakePrefix.Error!.Code.Should().Be(ErrorCodes.IoPathDenied);

        // Symlink / Junction escape check (Directory Junction works for Windows STANDARD_USER without elevation)
        var outsideFile = Path.Combine(evilSibling, "outside.txt");
        File.WriteAllText(outsideFile, "secret");
        var junctionDir = Path.Combine(repoRoot, "escape-junction");
        if (OperatingSystem.IsWindows())
        {
            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{junctionDir}\" \"{evilSibling}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            proc?.WaitForExit(5000);

            if (Directory.Exists(junctionDir))
            {
                var linkCheck = guard.ValidatePath(repoRoot, Path.Combine(junctionDir, "outside.txt"));
                linkCheck.IsFailure.Should().BeTrue();
                linkCheck.Error!.Code.Should().Be(ErrorCodes.IoSymlinkBlocked);
                Directory.Delete(junctionDir);
            }
        }
    }

    [Fact]
    public async Task LocalRepoScanner_And_ExportBridge_ShouldScanReadOnlyAndWriteAtomicallyWithAudit()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrator = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);
        (await migrator.RunMigrationsAsync()).IsSuccess.Should().BeTrue();

        var sampleRepo = Path.Combine(temp.Paths.BaseDirectory, "sample-repo");
        Directory.CreateDirectory(sampleRepo);
        Directory.CreateDirectory(Path.Combine(sampleRepo, "node_modules", "ignored-pkg"));
        await File.WriteAllTextAsync(Path.Combine(sampleRepo, "node_modules", "ignored-pkg", "package.json"), """{"dependencies":{"next":"15"}}""");
        await File.WriteAllTextAsync(Path.Combine(sampleRepo, "MyApp.csproj"), "<Project><PropertyGroup><UseWinUI>true</UseWinUI></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(sampleRepo, "Directory.Packages.props"), "<Project />");

        var guard = new FileSystemGuard();
        var scanner = new LocalRepoScanner(guard);
        var scanRes = await scanner.ScanAsync(sampleRepo);

        scanRes.IsSuccess.Should().BeTrue();
        scanRes.Value!.ProposedConfig.Platform.Should().Be("DESKTOP_NATIVE");
        scanRes.Value.ProposedConfig.Stack.Should().Be("DOTNET_10_WINUI3");
        scanRes.Value.Signals.Should().NotContain(s => s.IndicatorFile.Contains("node_modules"));

        // Export Zip + Diff Preview + Local Repo Atomic Write
        var exportBridge = new ExportBridgeService(guard, repo);
        var bundle = new CompiledPromptBundle(
            "pack_core_v1",
            "1.0.0",
            scanRes.Value.ProposedConfig,
            [new CompiledPhaseOutput("phase_0", "Phase 0", 0, "# Phase 0 Content", ["b0"], [], 5)],
            [],
            5,
            DateTimeOffset.UtcNow);

        var zipOut = Path.Combine(temp.Paths.BaseDirectory, "export.zip");
        var zipRes = await exportBridge.ExportZipAsync(bundle, zipOut);
        zipRes.IsSuccess.Should().BeTrue();
        File.Exists(zipOut).Should().BeTrue();

        var preview = await exportBridge.PreviewLocalRepoExportAsync(bundle, sampleRepo);
        preview.IsSuccess.Should().BeTrue();
        preview.Value!.Entries.Should().Contain(e => e.RelativePath == "prompts/PHASE_0.md" && e.Kind == ExportDiffKind.Add);

        var writeRes = await exportBridge.WriteToLocalRepoAsync(bundle, sampleRepo);
        writeRes.IsSuccess.Should().BeTrue();
        File.Exists(Path.Combine(sampleRepo, "prompts", "PHASE_0.md")).Should().BeTrue();

        var audits = (await repo.GetAuditLogsAsync()).Value!;
        audits.Should().Contain(a => a.Action == "REPO_EXPORT_WRITTEN");
    }

    [Fact]
    public async Task DiagnosticBundleService_ShouldScrubUsernameAndApiKeysInZip()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrator = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);
        (await migrator.RunMigrationsAsync()).IsSuccess.Should().BeTrue();

        // Create 7 log files to verify max-5 retention in Diagnostic Bundle
        for (var i = 1; i <= 7; i++)
        {
            var logFile = Path.Combine(temp.Paths.LogsDirectory, $"promptforge-2026122{i}.log");
            await File.WriteAllTextAsync(
                logFile,
                $"Log #{i} Opened C:\\Users\\{Environment.UserName}\\Documents\\secret.md with key sk-proj_1234567890abcdef and AIzaSyA12345678901234567890123 and Bearer eyJhbGciOiJIUzI1NiJ9");
            File.SetLastWriteTimeUtc(logFile, new DateTime(2026, 12, 20 + i, 0, 0, 0, DateTimeKind.Utc));
        }

        var diagService = new DiagnosticBundleService(temp.Paths, repo);
        var exportRes = await diagService.ExportBundleAsync(temp.Paths.BaseDirectory, "1.0.0", 125);

        exportRes.IsSuccess.Should().BeTrue();
        var zipPath = exportRes.Value!;
        File.Exists(zipPath).Should().BeTrue();
        Path.GetFileName(zipPath).Should().StartWith("PromptForge_Diagnostics_");

        using var archive = ZipFile.OpenRead(zipPath);
        archive.Entries.Should().Contain(e => e.FullName == "system-info.json");
        var logEntries = archive.Entries.Where(e => e.FullName.StartsWith("logs/", StringComparison.Ordinal)).ToList();
        logEntries.Should().HaveCount(5);
        using var reader = new StreamReader(logEntries[0].Open());
        var content = await reader.ReadToEndAsync();

        content.Should().Contain(@"C:\Users\<REDACTED>");
        content.Should().NotContain(Environment.UserName);
        content.Should().NotContain("sk-proj_1234567890abcdef");
        content.Should().NotContain("AIzaSyA12345678901234567890123");
        content.Should().NotContain("eyJhbGciOiJIUzI1NiJ9");
    }

    [Fact]
    public async Task BackgroundTaskRunner_ShouldSupportCancellationAndCleanResourceCleanup()
    {
        using var runner = new BackgroundTaskRunner(maxNetworkConcurrency: 3, maxIoConcurrency: 2);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progressEvents = new List<BackgroundTaskProgress>();
        var progress = new SynchronousProgress<BackgroundTaskProgress>(p => progressEvents.Add(p));

        var runningTask = runner.RunAsync<string>(
            "sync-job-1",
            BackgroundTaskCategory.Network,
            async (rep, ct) =>
            {
                rep.Report(new BackgroundTaskProgress("sync-job-1", 25, "Downloading", BackgroundTaskStatus.Running));
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return Result<string, AppError>.Ok("done");
            },
            progress);

        await started.Task;
        runner.GetActiveTaskIds().Should().Contain("sync-job-1");

        runner.CancelTask("sync-job-1").Should().BeTrue();
        var result = await runningTask;

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be(ErrorCodes.InternalCancelled);
        runner.GetActiveTaskIds().Should().BeEmpty();
        progressEvents.Should().Contain(p => p.Status == BackgroundTaskStatus.Cancelled);

        // Verify I/O concurrency cap (maxIoConcurrency = 2 across 5 concurrent tasks)
        var currentConcurrent = 0;
        var peakConcurrent = 0;
        var ioTasks = Enumerable.Range(1, 5).Select(i => runner.RunAsync<int>(
            $"io-job-{i}",
            BackgroundTaskCategory.Io,
            async (_, ct) =>
            {
                var now = Interlocked.Increment(ref currentConcurrent);
                int prev;
                do
                {
                    prev = Volatile.Read(ref peakConcurrent);
                } while (now > prev && Interlocked.CompareExchange(ref peakConcurrent, now, prev) != prev);

                await Task.Delay(40, ct);
                Interlocked.Decrement(ref currentConcurrent);
                return Result<int, AppError>.Ok(i);
            }));

        var ioResults = await Task.WhenAll(ioTasks);
        ioResults.Should().OnlyContain(r => r.IsSuccess);
        peakConcurrent.Should().BeLessThanOrEqualTo(2);
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
