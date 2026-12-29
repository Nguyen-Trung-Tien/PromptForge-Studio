using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;
using PromptForge.Infrastructure.Database;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Updates;

public sealed class AppUpdateService : IAppUpdateService
{
    public const string ManifestHttpClientName = "PromptForge.AppUpdate.Manifest";
    public const string DownloadHttpClientName = "PromptForge.AppUpdate.Download";
    public const string SilentInstallerArgs =
        "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /FORCECLOSEAPPLICATIONS /SP- /AUTOUPDATE";

    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4)
    ];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AppPaths _paths;
    private readonly IFileSystemGuard _guard;
    private readonly IBackgroundTaskRunner _taskRunner;
    private readonly ISqliteWriteQueue _writeQueue;
    private readonly ILogger<AppUpdateService> _logger;
    private readonly ISecretStorePort? _secretStore;
    private readonly Func<string, long> _getAvailableFreeSpaceBytes;
    private readonly Func<int> _getCurrentOsBuild;
    private readonly Func<string, string, bool> _launchProcess;

    public AppUpdateService(
        IHttpClientFactory httpClientFactory,
        AppPaths paths,
        IFileSystemGuard guard,
        IBackgroundTaskRunner taskRunner,
        ISqliteWriteQueue writeQueue,
        ILogger<AppUpdateService> logger,
        Func<string, long>? getAvailableFreeSpaceBytes = null,
        Func<int>? getCurrentOsBuild = null,
        Func<string, string, bool>? launchProcess = null,
        ISecretStorePort? secretStore = null)
    {
        _httpClientFactory = httpClientFactory;
        _paths = paths;
        _guard = guard;
        _taskRunner = taskRunner;
        _writeQueue = writeQueue;
        _logger = logger;
        _secretStore = secretStore;
        _getAvailableFreeSpaceBytes = getAvailableFreeSpaceBytes ?? DefaultGetAvailableFreeSpace;
        _getCurrentOsBuild = getCurrentOsBuild ?? (() => Environment.OSVersion.Version.Build);
        _launchProcess = launchProcess ?? DefaultLaunchProcess;
    }

    public async Task<Result<UpdateCheckResult, AppError>> CheckForUpdateAsync(
        string manifestUrl,
        string currentAppVersion,
        string? cachedEtag = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(manifestUrl) || !Uri.TryCreate(manifestUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !IsLoopbackHttp(uri)))
        {
            return Result<UpdateCheckResult, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: $"Invalid update manifest URL: '{manifestUrl}'."));
        }

        if (!SemVer.TryParse(currentAppVersion, out var currentVer))
        {
            return Result<UpdateCheckResult, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: $"Invalid current app version '{currentAppVersion}'."));
        }

        try
        {
            var client = _httpClientFactory.CreateClient(ManifestHttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            if (!string.IsNullOrWhiteSpace(cachedEtag) && EntityTagHeaderValue.TryParse(cachedEtag, out var etagVal))
            {
                req.Headers.IfNoneMatch.Add(etagVal);
            }

            if (_secretStore is not null &&
                (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                 uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
                 uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
            {
                var tokRes = await _secretStore.GetSecretAsync("github_token", ct).ConfigureAwait(false);
                if (tokRes.IsSuccess && !string.IsNullOrWhiteSpace(tokRes.Value))
                {
                    req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {tokRes.Value}");
                }
            }

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotModified)
            {
                return Result<UpdateCheckResult, AppError>.Ok(
                    new UpdateCheckResult(false, true, currentVer.ToString(), null, cachedEtag));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return Result<UpdateCheckResult, AppError>.Fail(
                    AppError.Create(ErrorCodes.UpdateDownloadFailed, technicalDetail: $"Manifest HTTP {(int)resp.StatusCode}."));
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var manifest = await JsonSerializer.DeserializeAsync(
                stream,
                UpdateJsonContext.Default.UpdateManifest,
                ct).ConfigureAwait(false);

            var validationError = ValidateManifest(manifest);
            if (validationError is not null)
            {
                return Result<UpdateCheckResult, AppError>.Fail(validationError);
            }

            SemVer.TryParse(manifest!.Version, out var remoteVer);
            var osCompatible = _getCurrentOsBuild() >= manifest.MinOsBuild;
            var isNewer = osCompatible && remoteVer > currentVer;
            var newEtag = resp.Headers.ETag?.Tag ?? cachedEtag;

            return Result<UpdateCheckResult, AppError>.Ok(
                new UpdateCheckResult(isNewer, false, currentVer.ToString(), isNewer ? manifest : null, newEtag));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<UpdateCheckResult, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (JsonException ex)
        {
            return Result<UpdateCheckResult, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: $"Manifest JSON parse error: {ex.Message}"));
        }
        catch (Exception ex)
        {
            return Result<UpdateCheckResult, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateDownloadFailed, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<UpdateDownloadResult, AppError>> DownloadAndVerifyAsync(
        UpdateManifest manifest,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var validationError = ValidateManifest(manifest);
        if (validationError is not null)
        {
            return Result<UpdateDownloadResult, AppError>.Fail(validationError);
        }

        _paths.EnsureDirectoriesExist();

        var safeFileName = Path.GetFileName(manifest.FileName.Trim());
        if (string.IsNullOrWhiteSpace(safeFileName) || !safeFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return Result<UpdateDownloadResult, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: $"Invalid installer fileName '{manifest.FileName}'."));
        }

        var finalCheck = _guard.ValidatePath(_paths.UpdatesDirectory, safeFileName);
        if (finalCheck.IsFailure)
        {
            return Result<UpdateDownloadResult, AppError>.Fail(finalCheck.Error!);
        }

        var partCheck = _guard.ValidatePath(_paths.UpdatesDirectory, $"{safeFileName}.part");
        if (partCheck.IsFailure)
        {
            return Result<UpdateDownloadResult, AppError>.Fail(partCheck.Error!);
        }

        var finalPath = finalCheck.Value!;
        var partPath = partCheck.Value!;
        var expectedHash = manifest.Sha256.Trim().ToLowerInvariant();

        // 1. Reuse already-downloaded installer if size + SHA-256 match 100%
        if (File.Exists(finalPath))
        {
            var existingInfo = new FileInfo(finalPath);
            if (existingInfo.Length == manifest.FileSizeBytes)
            {
                var existingHash = await ComputeSha256StreamingAsync(finalPath, ct).ConfigureAwait(false);
                if (string.Equals(existingHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    progress?.Report(new UpdateDownloadProgress(manifest.FileSizeBytes, manifest.FileSizeBytes, 100, 0));
                    return Result<UpdateDownloadResult, AppError>.Ok(
                        new UpdateDownloadResult(finalPath, manifest.Version, existingHash, manifest.FileSizeBytes, ReusedExistingFile: true));
                }
            }

            TryDeleteFile(finalPath);
        }

        // 2. Enforce 3x free disk space before downloading
        var requiredBytes = manifest.FileSizeBytes * 3L;
        var availableBytes = _getAvailableFreeSpaceBytes(_paths.UpdatesDirectory);
        if (availableBytes < requiredBytes)
        {
            return Result<UpdateDownloadResult, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.UpdateDiskSpaceLow,
                    @params: new Dictionary<string, string>
                    {
                        ["requiredBytes"] = requiredBytes.ToString(),
                        ["availableBytes"] = availableBytes.ToString()
                    },
                    technicalDetail: $"Need {requiredBytes} bytes free, only {availableBytes} bytes available."));
        }

        // 3. Download to .part with up to 3 retries (1s -> 2s -> 4s)
        Exception? lastDownloadEx = null;
        var downloaded = false;
        for (var attempt = 0; attempt <= RetryDelays.Length; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            TryDeleteFile(partPath);
            try
            {
                await DownloadToPartAsync(manifest.DownloadUrl, partPath, manifest.FileSizeBytes, progress, ct).ConfigureAwait(false);
                downloaded = true;
                break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDeleteFile(partPath);
                return Result<UpdateDownloadResult, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
            }
            catch (Exception ex)
            {
                lastDownloadEx = ex;
                TryDeleteFile(partPath);
                if (attempt < RetryDelays.Length)
                {
                    _logger.LogWarning(ex, "Update download attempt {Attempt} failed; retrying in {Delay}s.", attempt + 1, RetryDelays[attempt].TotalSeconds);
                    await Task.Delay(RetryDelays[attempt], ct).ConfigureAwait(false);
                }
            }
        }

        if (!downloaded)
        {
            return Result<UpdateDownloadResult, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateDownloadFailed, technicalDetail: lastDownloadEx?.Message ?? "Download failed after retries."));
        }

        // 4. Verify exact file size
        var partInfo = new FileInfo(partPath);
        if (partInfo.Length != manifest.FileSizeBytes)
        {
            var actualLen = partInfo.Length;
            TryDeleteFile(partPath);
            return Result<UpdateDownloadResult, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.UpdateSizeMismatch,
                    @params: new Dictionary<string, string>
                    {
                        ["expectedSize"] = manifest.FileSizeBytes.ToString(),
                        ["actualSize"] = actualLen.ToString()
                    },
                    technicalDetail: $"Installer size mismatch: expected {manifest.FileSizeBytes}, got {actualLen}."));
        }

        // 5. Streaming SHA-256 verification
        var actualHash = await ComputeSha256StreamingAsync(partPath, ct).ConfigureAwait(false);
        if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(partPath);
            return Result<UpdateDownloadResult, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.UpdateHashMismatch,
                    @params: new Dictionary<string, string>
                    {
                        ["expectedSha256"] = expectedHash,
                        ["actualSha256"] = actualHash
                    },
                    technicalDetail: $"Installer SHA-256 mismatch: expected {expectedHash}, got {actualHash}."));
        }

        // 6. Atomic promote .part -> .exe
        File.Move(partPath, finalPath, overwrite: true);
        progress?.Report(new UpdateDownloadProgress(manifest.FileSizeBytes, manifest.FileSizeBytes, 100, 0));

        return Result<UpdateDownloadResult, AppError>.Ok(
            new UpdateDownloadResult(finalPath, manifest.Version, actualHash, manifest.FileSizeBytes, ReusedExistingFile: false));
    }

    public async Task<Result<Unit, AppError>> PrepareAndLaunchInstallerAsync(
        UpdateDownloadResult verifiedDownload,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(verifiedDownload);

        var pathCheck = _guard.ValidatePath(_paths.UpdatesDirectory, verifiedDownload.InstallerPath);
        if (pathCheck.IsFailure)
        {
            return Result<Unit, AppError>.Fail(pathCheck.Error!);
        }

        var installerPath = pathCheck.Value!;
        if (!File.Exists(installerPath))
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateInstallerLaunchFailed, technicalDetail: "Verified installer file no longer exists."));
        }

        // Re-verify size & SHA-256 right before execution
        var info = new FileInfo(installerPath);
        if (info.Length != verifiedDownload.FileSizeBytes)
        {
            TryDeleteFile(installerPath);
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.UpdateSizeMismatch));
        }

        var hash = await ComputeSha256StreamingAsync(installerPath, ct).ConfigureAwait(false);
        if (!string.Equals(hash, verifiedDownload.VerifiedSha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteFile(installerPath);
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.UpdateHashMismatch));
        }

        // 1. Cancel active background tasks
        _taskRunner.CancelAll();

        // 2. Drain SQLite Write Queue, checkpoint WAL, and release all file locks
        await _writeQueue.DrainAndCheckpointAsync(CancellationToken.None).ConfigureAwait(false);
        SqliteConnection.ClearAllPools();

        // 3. Persist pending_cleanup.json atomically (UTF-8 no BOM)
        var pending = new PendingUpdateCleanup(
            installerPath,
            verifiedDownload.TargetVersion,
            DateTimeOffset.UtcNow.ToString("O"));
        var json = JsonSerializer.Serialize(pending, UpdateJsonContext.Default.PendingUpdateCleanup);
        var tmpPending = $"{_paths.PendingCleanupPath}.tmp";
        await File.WriteAllTextAsync(tmpPending, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct).ConfigureAwait(false);
        File.Move(tmpPending, _paths.PendingCleanupPath, overwrite: true);

        // 4. Launch Silent Inno Setup installer
        try
        {
            var started = _launchProcess(installerPath, SilentInstallerArgs);
            if (!started)
            {
                return Result<Unit, AppError>.Fail(
                    AppError.Create(ErrorCodes.UpdateInstallerLaunchFailed, technicalDetail: "Process.Start returned false/null."));
            }

            return Result<Unit, AppError>.Ok(Unit.Value);
        }
        catch (Exception ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.UpdateInstallerLaunchFailed, technicalDetail: ex.Message));
        }
    }

    private async Task DownloadToPartAsync(
        string downloadUrl,
        string partPath,
        long expectedBytes,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(DownloadHttpClientName);
        using var resp = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long totalRead = 0;
        var sw = Stopwatch.StartNew();
        long lastReportMs = 0;

        int bytesRead;
        while ((bytesRead = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
            totalRead += bytesRead;

            if (progress is not null && (sw.ElapsedMilliseconds - lastReportMs >= 100 || totalRead >= expectedBytes))
            {
                lastReportMs = sw.ElapsedMilliseconds;
                var pct = expectedBytes > 0 ? (int)Math.Clamp(totalRead * 100L / expectedBytes, 0, 99) : 0;
                var elapsedSec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                var speedMb = Math.Round((totalRead / (1024.0 * 1024.0)) / elapsedSec, 2);
                progress.Report(new UpdateDownloadProgress(totalRead, expectedBytes, pct, speedMb));
            }
        }

        await fileStream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static AppError? ValidateManifest(UpdateManifest? manifest)
    {
        if (manifest is null || manifest.SchemaVersion != 1)
        {
            return AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: "Unsupported or null update manifest schemaVersion.");
        }

        if (!SemVer.TryParse(manifest.Version, out _))
        {
            return AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: $"Invalid SemVer '{manifest.Version}'.");
        }

        if (manifest.FileSizeBytes <= 0)
        {
            return AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: "Manifest fileSizeBytes must be > 0.");
        }

        var sha = manifest.Sha256?.Trim() ?? string.Empty;
        if (sha.Length != 64 || !sha.All(Uri.IsHexDigit))
        {
            return AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: "Manifest sha256 must be 64 hex characters.");
        }

        if (!Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var dlUri) ||
            (dlUri.Scheme != Uri.UriSchemeHttps && !IsLoopbackHttp(dlUri)))
        {
            return AppError.Create(ErrorCodes.UpdateManifestInvalid, technicalDetail: "Manifest downloadUrl must be HTTPS (or localhost HTTP for testing).");
        }

        return null;
    }

    private static bool IsLoopbackHttp(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;

    private static async Task<string> ComputeSha256StreamingAsync(string filePath, CancellationToken ct)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hashBytes = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static long DefaultGetAvailableFreeSpace(string directoryPath)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(directoryPath)) ?? "C:\\";
        return new DriveInfo(root).AvailableFreeSpace;
    }

    private static bool DefaultLaunchProcess(string filePath, string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = filePath,
            Arguments = arguments,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(filePath) ?? string.Empty
        };
        var proc = Process.Start(psi);
        return proc is not null;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
