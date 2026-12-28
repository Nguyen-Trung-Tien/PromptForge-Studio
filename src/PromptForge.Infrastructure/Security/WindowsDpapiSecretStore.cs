using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Security;

[SupportedOSPlatform("windows")]
public sealed class WindowsDpapiSecretStore : ISecretStorePort, IDisposable
{
    public const string VaultFileName = "secrets.bin";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PromptForgeStudio.DpapiVault.v2");
    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WindowsDpapiSecretStore(AppPaths paths)
    {
        _paths = paths;
    }

    public string VaultFilePath => Path.Combine(_paths.VaultDirectory, VaultFileName);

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

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var dictRes = await LoadDictionaryUnlockedAsync(ct).ConfigureAwait(false);
            if (dictRes.IsFailure)
            {
                return Result<Unit, AppError>.Fail(dictRes.Error!);
            }

            var normalizedKey = NormalizeKey(keyName);
            dictRes.Value![normalizedKey] = plaintextValue ?? string.Empty;

            return await SaveDictionaryUnlockedAsync(dictRes.Value, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        finally
        {
            _gate.Release();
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

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var dictRes = await LoadDictionaryUnlockedAsync(ct).ConfigureAwait(false);
            if (dictRes.IsFailure)
            {
                return Result<string?, AppError>.Fail(dictRes.Error!);
            }

            var normalizedKey = NormalizeKey(keyName);
            return Result<string?, AppError>.Ok(
                dictRes.Value!.TryGetValue(normalizedKey, out var value) ? value : null);
        }
        catch (OperationCanceledException)
        {
            return Result<string?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<Unit, AppError>> DeleteSecretAsync(string keyName, CancellationToken ct = default)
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

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(VaultFilePath))
            {
                return Result<Unit, AppError>.Ok(Unit.Value);
            }

            var dictRes = await LoadDictionaryUnlockedAsync(ct).ConfigureAwait(false);
            if (dictRes.IsFailure)
            {
                return Result<Unit, AppError>.Fail(dictRes.Error!);
            }

            if (dictRes.Value!.Remove(NormalizeKey(keyName)))
            {
                return await SaveDictionaryUnlockedAsync(dictRes.Value, ct).ConfigureAwait(false);
            }

            return Result<Unit, AppError>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<bool, AppError>> HasSecretAsync(string keyName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return Result<bool, AppError>.Ok(false);
        }

        var getRes = await GetSecretAsync(keyName, ct).ConfigureAwait(false);
        return getRes.IsFailure
            ? Result<bool, AppError>.Fail(getRes.Error!)
            : Result<bool, AppError>.Ok(getRes.Value is not null);
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task<Result<Dictionary<string, string>, AppError>> LoadDictionaryUnlockedAsync(CancellationToken ct)
    {
        if (!File.Exists(VaultFilePath))
        {
            return Result<Dictionary<string, string>, AppError>.Ok(new Dictionary<string, string>(StringComparer.Ordinal));
        }

        try
        {
            var protectedBytes = await File.ReadAllBytesAsync(VaultFilePath, ct).ConfigureAwait(false);
            var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            var json = Encoding.UTF8.GetString(plainBytes);
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                       ?? new Dictionary<string, string>(StringComparer.Ordinal);
            return Result<Dictionary<string, string>, AppError>.Ok(
                new Dictionary<string, string>(dict, StringComparer.Ordinal));
        }
        catch (OperationCanceledException)
        {
            return Result<Dictionary<string, string>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (CryptographicException ex)
        {
            return Result<Dictionary<string, string>, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultDecryptFailed, technicalDetail: ex.Message));
        }
        catch (JsonException ex)
        {
            return Result<Dictionary<string, string>, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultDecryptFailed, technicalDetail: ex.Message));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Result<Dictionary<string, string>, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: ex.Message));
        }
    }

    private async Task<Result<Unit, AppError>> SaveDictionaryUnlockedAsync(
        Dictionary<string, string> secrets,
        CancellationToken ct)
    {
        try
        {
            _paths.EnsureDirectoriesExist();
            var json = JsonSerializer.Serialize(secrets);
            var plainBytes = Encoding.UTF8.GetBytes(json);
            var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);

            var tmpPath = $"{VaultFilePath}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllBytesAsync(tmpPath, protectedBytes, ct).ConfigureAwait(false);
            File.Move(tmpPath, VaultFilePath, overwrite: true);
            return Result<Unit, AppError>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (CryptographicException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultEncryptFailed, technicalDetail: ex.Message));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultAccessDenied, technicalDetail: ex.Message));
        }
        catch (IOException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.VaultEncryptFailed, technicalDetail: ex.Message));
        }
    }

    private static string NormalizeKey(string keyName) => keyName.Trim().ToLowerInvariant();
}
