using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;
using PromptForge.Infrastructure.Concurrency;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Updates;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class AppUpdateServiceTests
{
    private static byte[] MakeFakeInstallerBytes(int sizeBytes = 4096)
    {
        var bytes = new byte[sizeBytes];
        new Random(12345).NextBytes(bytes);
        return bytes;
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public async Task CheckForUpdate_SemVerComparison_ShouldBlockDowngradeAndSameVersionLoop()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        var manifest = new UpdateManifest(
            SchemaVersion: 1,
            Version: "1.0.1",
            ReleaseDateUtc: "2026-12-28T12:00:00Z",
            MinOsBuild: 19041,
            DownloadUrl: "https://github.com/Nguyen-Trung-Tien/PromptForge-Studio/releases/download/v1.0.1/PromptForgeStudio-Setup-v1.0.1.exe",
            FileName: "PromptForgeStudio-Setup-v1.0.1.exe",
            FileSizeBytes: 1024,
            Sha256: new string('a', 64),
            Mandatory: false,
            Changelog: new UpdateChangelog(["Bản vá"], ["Patch"]));

        var manifestJson = JsonSerializer.Serialize(manifest, UpdateJsonContext.Default.UpdateManifest);
        var httpFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(manifestJson, Encoding.UTF8, "application/json")
        });

        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            getCurrentOsBuild: () => 22631);

        // 1.0.0 -> 1.0.1 => update available
        var upgradeRes = await svc.CheckForUpdateAsync("https://example.com/latest.json", "1.0.0");
        upgradeRes.IsSuccess.Should().BeTrue();
        upgradeRes.Value!.IsUpdateAvailable.Should().BeTrue();
        upgradeRes.Value.Manifest!.Version.Should().Be("1.0.1");

        // 1.0.1 -> 1.0.1 => NO update (prevents infinite loop)
        var sameRes = await svc.CheckForUpdateAsync("https://example.com/latest.json", "1.0.1");
        sameRes.IsSuccess.Should().BeTrue();
        sameRes.Value!.IsUpdateAvailable.Should().BeFalse();

        // 1.2.0 -> 1.0.1 => NO update (prevents downgrade)
        var downgradeRes = await svc.CheckForUpdateAsync("https://example.com/latest.json", "1.2.0");
        downgradeRes.IsSuccess.Should().BeTrue();
        downgradeRes.Value!.IsUpdateAvailable.Should().BeFalse();

        // 1.0.10 > 1.0.2 (proves numeric SemVer, not lexicographical string compare)
        SemVer.TryParse("1.0.10", out var v10).Should().BeTrue();
        SemVer.TryParse("1.0.2", out var v2).Should().BeTrue();
        (v10 > v2).Should().BeTrue();
    }

    [Fact]
    public async Task DownloadAndVerify_WrongSha256_ShouldReturnUpdateHashMismatchAndDeletePartFile()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        var payload = MakeFakeInstallerBytes(2048);
        var wrongHash = new string('f', 64);

        var manifest = new UpdateManifest(
            1, "1.0.1", "2026-12-28T12:00:00Z", 19041,
            "https://example.com/PromptForgeStudio-Setup-v1.0.1.exe",
            "PromptForgeStudio-Setup-v1.0.1.exe",
            payload.Length, wrongHash, false, null);

        var httpFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });

        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            getAvailableFreeSpaceBytes: _ => 100L * 1024 * 1024);

        var res = await svc.DownloadAndVerifyAsync(manifest);
        res.IsFailure.Should().BeTrue();
        res.Error!.Code.Should().Be(ErrorCodes.UpdateHashMismatch);

        // .part and .exe must NOT remain on disk
        Directory.GetFiles(temp.Paths.UpdatesDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task DownloadAndVerify_WrongFileSize_ShouldReturnUpdateSizeMismatchAndDeletePartFile()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        var payload = MakeFakeInstallerBytes(1024);
        var manifest = new UpdateManifest(
            1, "1.0.1", "2026-12-28T12:00:00Z", 19041,
            "https://example.com/PromptForgeStudio-Setup-v1.0.1.exe",
            "PromptForgeStudio-Setup-v1.0.1.exe",
            FileSizeBytes: 2048, // mismatch vs 1024 actual bytes
            Sha256: Sha256Hex(payload),
            Mandatory: false,
            Changelog: null);

        var httpFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });

        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            getAvailableFreeSpaceBytes: _ => 100L * 1024 * 1024);

        var res = await svc.DownloadAndVerifyAsync(manifest);
        res.IsFailure.Should().BeTrue();
        res.Error!.Code.Should().Be(ErrorCodes.UpdateSizeMismatch);
        Directory.GetFiles(temp.Paths.UpdatesDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task DownloadAndVerify_LowDiskSpace_ShouldReturnUpdateDiskSpaceLow()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        var manifest = new UpdateManifest(
            1, "1.0.1", "2026-12-28T12:00:00Z", 19041,
            "https://example.com/PromptForgeStudio-Setup-v1.0.1.exe",
            "PromptForgeStudio-Setup-v1.0.1.exe",
            FileSizeBytes: 50L * 1024 * 1024,
            Sha256: new string('1', 64),
            Mandatory: false,
            Changelog: null);

        var httpFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            getAvailableFreeSpaceBytes: _ => 100L * 1024 * 1024); // < 3 * 50MB (150MB)

        var res = await svc.DownloadAndVerifyAsync(manifest);
        res.IsFailure.Should().BeTrue();
        res.Error!.Code.Should().Be(ErrorCodes.UpdateDiskSpaceLow);
    }

    [Fact]
    public async Task DownloadAndVerify_CancellationToken_ShouldCancelCleanlyAndDeletePartFile()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        using var cts = new CancellationTokenSource();
        var httpFactory = new StubHttpClientFactory(async (_, ct) =>
        {
            cts.Cancel();
            await Task.Delay(5000, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var manifest = new UpdateManifest(
            1, "1.0.1", "2026-12-28T12:00:00Z", 19041,
            "https://example.com/PromptForgeStudio-Setup-v1.0.1.exe",
            "PromptForgeStudio-Setup-v1.0.1.exe",
            FileSizeBytes: 1024,
            Sha256: new string('a', 64),
            Mandatory: false,
            Changelog: null);

        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            getAvailableFreeSpaceBytes: _ => 100L * 1024 * 1024);

        var res = await svc.DownloadAndVerifyAsync(manifest, ct: cts.Token);
        res.IsFailure.Should().BeTrue();
        res.Error!.Code.Should().Be(ErrorCodes.InternalCancelled);
        Directory.GetFiles(temp.Paths.UpdatesDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateCleanupService_ShouldDeleteOldInstallersInsideUpdatesDir_AndDenyPathsOutsideUpdates()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        var backupMgr = new BackupRetentionManager(temp.Paths, connFactory, NullLogger<BackupRetentionManager>.Instance);
        var migrationRunner = new MigrationRunner(temp.Paths, writeQueue, backupMgr, new EmbeddedMigrationSource(), NullLogger<MigrationRunner>.Instance);
        var repo = new SqliteKnowledgeRepository(connFactory, writeQueue);

        (await migrationRunner.RunMigrationsAsync()).IsSuccess.Should().BeTrue();

        var cleanupSvc = new UpdateCleanupService(
            temp.Paths, new FileSystemGuard(), repo, NullLogger<UpdateCleanupService>.Instance,
            retryDelay: TimeSpan.FromMilliseconds(10));

        // 1. Valid pending_cleanup.json pointing inside updates\
        var installerPath = Path.Combine(temp.Paths.UpdatesDirectory, "PromptForgeStudio-Setup-v1.0.1.exe");
        var leftoverPart = Path.Combine(temp.Paths.UpdatesDirectory, "old.exe.part");
        await File.WriteAllBytesAsync(installerPath, MakeFakeInstallerBytes(512));
        await File.WriteAllBytesAsync(leftoverPart, MakeFakeInstallerBytes(128));

        var pending = new PendingUpdateCleanup(installerPath, "1.0.1", DateTimeOffset.UtcNow.ToString("O"));
        await File.WriteAllTextAsync(temp.Paths.PendingCleanupPath, JsonSerializer.Serialize(pending, UpdateJsonContext.Default.PendingUpdateCleanup));

        var cleanRes = await cleanupSvc.RunPostUpdateCleanupAsync(isPostUpdateLaunch: true);
        cleanRes.IsSuccess.Should().BeTrue();
        cleanRes.Value!.WasPostUpdate.Should().BeTrue();
        cleanRes.Value.DeletedFilesCount.Should().Be(2);
        File.Exists(installerPath).Should().BeFalse();
        File.Exists(leftoverPart).Should().BeFalse();
        File.Exists(temp.Paths.PendingCleanupPath).Should().BeFalse();

        var logs = (await repo.GetAuditLogsAsync(10)).Value!;
        logs.Should().Contain(l => l.Action == "APP_UPDATE_INSTALLED");
        logs.Should().Contain(l => l.Action == "APP_UPDATE_CLEANUP_OK");

        // 2. Malicious pending_cleanup.json pointing OUTSIDE updates\ must be denied with IO_PATH_DENIED
        var outsideFile = Path.Combine(temp.Paths.BaseDirectory, "config.json");
        await File.WriteAllTextAsync(outsideFile, "{}");
        var evilPending = new PendingUpdateCleanup(outsideFile, "9.9.9", DateTimeOffset.UtcNow.ToString("O"));
        await File.WriteAllTextAsync(temp.Paths.PendingCleanupPath, JsonSerializer.Serialize(evilPending, UpdateJsonContext.Default.PendingUpdateCleanup));

        var deniedRes = await cleanupSvc.RunPostUpdateCleanupAsync(isPostUpdateLaunch: true);
        deniedRes.IsFailure.Should().BeTrue();
        deniedRes.Error!.Code.Should().Be(ErrorCodes.IoPathDenied);
        File.Exists(outsideFile).Should().BeTrue("file outside updates\\ must NEVER be deleted");
    }

    [Fact]
    public async Task CheckForUpdate_NotModified304_ShouldSendIfNoneMatchAndReturnNoUpdate()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        string? capturedIfNoneMatch = null;
        var httpFactory = new StubHttpClientFactory(req =>
        {
            capturedIfNoneMatch = req.Headers.IfNoneMatch.ToString();
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        });

        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance);

        var res = await svc.CheckForUpdateAsync("https://example.com/latest.json", "1.0.1", cachedEtag: "\"v101-etag\"");
        res.IsSuccess.Should().BeTrue();
        res.Value!.IsNotModified.Should().BeTrue();
        res.Value.IsUpdateAvailable.Should().BeFalse();
        capturedIfNoneMatch.Should().Be("\"v101-etag\"");
    }

    [Fact]
    public async Task DownloadAndVerify_ExistingValidInstaller_ShouldReuseWithoutRedownloading()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        var payload = MakeFakeInstallerBytes(2048);
        var hash = Sha256Hex(payload);
        var existingPath = Path.Combine(temp.Paths.UpdatesDirectory, "PromptForgeStudio-Setup-v1.0.1.exe");
        await File.WriteAllBytesAsync(existingPath, payload);

        var httpCalls = 0;
        var httpFactory = new StubHttpClientFactory(_ =>
        {
            httpCalls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var manifest = new UpdateManifest(
            1, "1.0.1", "2026-12-28T12:00:00Z", 19041,
            "https://example.com/PromptForgeStudio-Setup-v1.0.1.exe",
            "PromptForgeStudio-Setup-v1.0.1.exe",
            payload.Length, hash, false, null);

        var svc = new AppUpdateService(
            httpFactory, temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            getAvailableFreeSpaceBytes: _ => 100L * 1024 * 1024);

        var res = await svc.DownloadAndVerifyAsync(manifest);
        res.IsSuccess.Should().BeTrue();
        res.Value!.ReusedExistingFile.Should().BeTrue();
        httpCalls.Should().Be(0, "valid pre-downloaded installer must be reused without HTTP download");
    }

    [Fact]
    public async Task PrepareAndLaunchInstaller_ShouldWritePendingCleanupAndLaunchWithAutoUpdateFlag()
    {
        using var temp = new TempAppPaths();
        var connFactory = new SqliteConnectionFactory(temp.Paths);
        await using var writeQueue = new SqliteWriteQueue(connFactory, NullLogger<SqliteWriteQueue>.Instance);
        using var runner = new BackgroundTaskRunner();

        var payload = MakeFakeInstallerBytes(1024);
        var hash = Sha256Hex(payload);
        var installerPath = Path.Combine(temp.Paths.UpdatesDirectory, "PromptForgeStudio-Setup-v1.0.1.exe");
        await File.WriteAllBytesAsync(installerPath, payload);

        string? launchedPath = null;
        string? launchedArgs = null;
        var svc = new AppUpdateService(
            new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            temp.Paths, new FileSystemGuard(), runner, writeQueue,
            NullLogger<AppUpdateService>.Instance,
            launchProcess: (path, args) =>
            {
                launchedPath = path;
                launchedArgs = args;
                return true;
            });

        var download = new UpdateDownloadResult(installerPath, "1.0.1", hash, payload.Length, false);
        var res = await svc.PrepareAndLaunchInstallerAsync(download);

        res.IsSuccess.Should().BeTrue();
        launchedPath.Should().Be(installerPath);
        launchedArgs.Should().Contain("/VERYSILENT").And.Contain("/AUTOUPDATE");
        File.Exists(temp.Paths.PendingCleanupPath).Should().BeTrue();
        var pendingText = await File.ReadAllTextAsync(temp.Paths.PendingCleanupPath);
        pendingText.Should().Contain("1.0.1");
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> syncResponder)
            => _responder = (req, _) => Task.FromResult(syncResponder(req));

        public StubHttpClientFactory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> asyncResponder)
            => _responder = asyncResponder;

        public HttpClient CreateClient(string name) => new(new StubHandler(_responder));

        private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                responder(request, cancellationToken);
        }
    }
}
