using PromptForge.Domain.Common;
using PromptForge.Domain.Models;

namespace PromptForge.Application.Ports;

public interface IAppUpdateService
{
    Task<Result<UpdateCheckResult, AppError>> CheckForUpdateAsync(
        string manifestUrl,
        string currentAppVersion,
        string? cachedEtag = null,
        CancellationToken ct = default);

    Task<Result<UpdateDownloadResult, AppError>> DownloadAndVerifyAsync(
        UpdateManifest manifest,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> PrepareAndLaunchInstallerAsync(
        UpdateDownloadResult verifiedDownload,
        CancellationToken ct = default);
}

public interface IUpdateCleanupService
{
    Task<Result<UpdateCleanupSummary, AppError>> RunPostUpdateCleanupAsync(
        bool isPostUpdateLaunch,
        CancellationToken ct = default);
}
