using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Security;

[SupportedOSPlatform("windows")]
public sealed class WindowsDpapiSecretStore : ISecretStorePort
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PromptForgeStudio.DpapiVault.v1");
    private readonly AppPaths _paths;

    public WindowsDpapiSecretStore(AppPaths paths)
    {
        _paths = paths;
    }

    public async Task<Result<Unit, AppError>> SetSecretAsync(
        string keyName,
        string plaintextValue,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "Secret keyName is required."));
        }

        if (!OperatingSystem.IsWindows())
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: "DPAPI is only supported on Windows."));
        }

        try
        {
            _paths.EnsureDirectoriesExist();
            var plainBytes = Encoding.UTF8.GetBytes(plaintextValue ?? string.Empty);
            var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
            var filePath = GetSecretFilePath(keyName);
            await File.WriteAllBytesAsync(filePath, protectedBytes, ct).ConfigureAwait(false);
            return Result<Unit, AppError>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (CryptographicException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: ex.Message));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<string?, AppError>> GetSecretAsync(string keyName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return Result<string?, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "Secret keyName is required."));
        }

        if (!OperatingSystem.IsWindows())
        {
            return Result<string?, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: "DPAPI is only supported on Windows."));
        }

        var filePath = GetSecretFilePath(keyName);
        if (!File.Exists(filePath))
        {
            return Result<string?, AppError>.Ok(null);
        }

        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
            var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return Result<string?, AppError>.Ok(Encoding.UTF8.GetString(plainBytes));
        }
        catch (OperationCanceledException)
        {
            return Result<string?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (CryptographicException ex)
        {
            return Result<string?, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultDecryptFailed, technicalDetail: ex.Message));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Result<string?, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: ex.Message));
        }
    }

    public Task<Result<Unit, AppError>> DeleteSecretAsync(string keyName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return Task.FromResult(Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "Secret keyName is required.")));
        }

        var filePath = GetSecretFilePath(keyName);
        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        return Task.FromResult(Result<Unit, AppError>.Ok(Unit.Value));
    }

    public Task<Result<bool, AppError>> HasSecretAsync(string keyName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return Task.FromResult(Result<bool, AppError>.Ok(false));
        }

        return Task.FromResult(Result<bool, AppError>.Ok(File.Exists(GetSecretFilePath(keyName))));
    }

    private string GetSecretFilePath(string keyName)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyName.Trim().ToLowerInvariant())));
        return Path.Combine(_paths.VaultDirectory, $"{hash}.dpapi");
    }
}
