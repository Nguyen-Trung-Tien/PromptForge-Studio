using System.Text.Json;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Updates;

public sealed class UpdateCleanupService : IUpdateCleanupService
{
    private const int MaxUnlockRetries = 10;
    private readonly AppPaths _paths;
    private readonly IFileSystemGuard _guard;
    private readonly IKnowledgeRepository _repo;
    private readonly ILogger<UpdateCleanupService> _logger;
    private readonly TimeSpan _retryDelay;

    public UpdateCleanupService(
        AppPaths paths,
        IFileSystemGuard guard,
        IKnowledgeRepository repo,
        ILogger<UpdateCleanupService> logger,
        TimeSpan? retryDelay = null)
    {
        _paths = paths;
        _guard = guard;
        _repo = repo;
        _logger = logger;
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(500);
    }

    public async Task<Result<UpdateCleanupSummary, AppError>> RunPostUpdateCleanupAsync(
        bool isPostUpdateLaunch,
        CancellationToken ct = default)
    {
        _paths.EnsureDirectoriesExist();

        PendingUpdateCleanup? pending = null;
        var hasPendingFile = File.Exists(_paths.PendingCleanupPath);

        if (hasPendingFile)
        {
            try
            {
                var json = await File.ReadAllTextAsync(_paths.PendingCleanupPath, ct).ConfigureAwait(false);
                pending = JsonSerializer.Deserialize(json, UpdateJsonContext.Default.PendingUpdateCleanup);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Corrupt pending_cleanup.json; removing it.");
            }
        }

        // Security check: if pending_cleanup.json references a path outside updates\, fail-fast with IO_PATH_DENIED
        var filesToDelete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (pending is not null && !string.IsNullOrWhiteSpace(pending.InstallerPath))
        {
            var pathCheck = _guard.ValidatePath(_paths.UpdatesDirectory, pending.InstallerPath);
            if (pathCheck.IsFailure)
            {
                return Result<UpdateCleanupSummary, AppError>.Fail(pathCheck.Error!);
            }

            filesToDelete.Add(pathCheck.Value!);
        }

        // Also sweep any leftover .exe / .part files inside updates\
        if (Directory.Exists(_paths.UpdatesDirectory))
        {
            foreach (var file in Directory.GetFiles(_paths.UpdatesDirectory))
            {
                var ext = Path.GetExtension(file);
                if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".part", StringComparison.OrdinalIgnoreCase))
                {
                    var check = _guard.ValidatePath(_paths.UpdatesDirectory, file);
                    if (check.IsSuccess && check.Value is not null)
                    {
                        filesToDelete.Add(check.Value);
                    }
                }
            }
        }

        var deletedPaths = new List<string>();
        foreach (var target in filesToDelete)
        {
            if (await TryDeleteWithRetryAsync(target, ct).ConfigureAwait(false))
            {
                deletedPaths.Add(target);
            }
        }

        if (hasPendingFile)
        {
            await TryDeleteWithRetryAsync(_paths.PendingCleanupPath, ct).ConfigureAwait(false);
        }

        var wasPostUpdate = isPostUpdateLaunch || pending is not null;
        if (wasPostUpdate)
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            var cid = Guid.NewGuid().ToString("N");
            var targetVer = pending?.TargetVersion ?? "unknown";

            await _repo.AppendAuditLogAsync(new AuditLogEntry(
                cid,
                "APP_UPDATE_INSTALLED",
                "APPLICATION",
                targetVer,
                JsonSerializer.Serialize(new { targetVersion = targetVer, appliedAtUtc = pending?.AppliedAtUtc }),
                now), ct).ConfigureAwait(false);

            await _repo.AppendAuditLogAsync(new AuditLogEntry(
                cid,
                "APP_UPDATE_CLEANUP_OK",
                "APPLICATION",
                targetVer,
                JsonSerializer.Serialize(new { deletedCount = deletedPaths.Count }),
                now), ct).ConfigureAwait(false);
        }

        return Result<UpdateCleanupSummary, AppError>.Ok(
            new UpdateCleanupSummary(wasPostUpdate, pending?.TargetVersion, deletedPaths.Count, deletedPaths));
    }

    private async Task<bool> TryDeleteWithRetryAsync(string filePath, CancellationToken ct)
    {
        if (!File.Exists(filePath))
        {
            return false;
        }

        for (var attempt = 0; attempt < MaxUnlockRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Delete(filePath);
                return true;
            }
            catch (IOException) when (attempt < MaxUnlockRetries - 1)
            {
                await Task.Delay(_retryDelay, ct).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException) when (attempt < MaxUnlockRetries - 1)
            {
                await Task.Delay(_retryDelay, ct).ConfigureAwait(false);
            }
        }

        _logger.LogWarning("Could not delete update file after {MaxRetries} retries: {File}", MaxUnlockRetries, filePath);
        return false;
    }
}
