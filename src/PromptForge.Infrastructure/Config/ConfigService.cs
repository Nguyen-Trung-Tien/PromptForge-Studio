using System.Text.Json;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Config;

public sealed class ConfigService : IConfigService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly AppPaths _paths;
    private readonly IConfigUpcaster _upcaster;
    private readonly ILogger<ConfigService> _logger;

    public ConfigService(
        AppPaths paths,
        IConfigUpcaster upcaster,
        ILogger<ConfigService> logger)
    {
        _paths = paths;
        _upcaster = upcaster;
        _logger = logger;
    }

    public async Task<Result<ConfigLoadResult, AppError>> LoadAsync(CancellationToken ct = default)
    {
        _paths.EnsureDirectoriesExist();

        if (!File.Exists(_paths.ConfigPath))
        {
            var defaultConfig = AppConfig.CreateDefault();
            var saveResult = await SaveAsync(defaultConfig, ct).ConfigureAwait(false);
            if (saveResult.IsFailure)
            {
                return Result<ConfigLoadResult, AppError>.Fail(saveResult.Error!);
            }

            return Result<ConfigLoadResult, AppError>.Ok(new ConfigLoadResult(defaultConfig, false, null));
        }

        string rawJson;
        try
        {
            rawJson = await File.ReadAllTextAsync(_paths.ConfigPath, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result<ConfigLoadResult, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (IOException ex)
        {
            return Result<ConfigLoadResult, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, technicalDetail: ex.Message));
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return await RecoverCorruptConfigAsync("Root JSON element is not an object.", ct).ConfigureAwait(false);
            }

            var schemaVersion = 0;
            if (doc.RootElement.TryGetProperty("schemaVersion", out var versionProp)
                && versionProp.ValueKind == JsonValueKind.Number
                && versionProp.TryGetInt32(out var parsedVersion))
            {
                schemaVersion = parsedVersion;
            }

            if (schemaVersion <= 0)
            {
                return await RecoverCorruptConfigAsync("Missing or invalid schemaVersion.", ct).ConfigureAwait(false);
            }

            var jsonToDeserialize = rawJson;
            if (schemaVersion < AppConfig.CurrentSchemaVersion)
            {
                var upcastResult = _upcaster.Upcast(rawJson, schemaVersion, AppConfig.CurrentSchemaVersion);
                if (upcastResult.IsFailure)
                {
                    return Result<ConfigLoadResult, AppError>.Fail(upcastResult.Error!);
                }

                jsonToDeserialize = upcastResult.Value!.UpgradedJson;
            }

            var config = JsonSerializer.Deserialize<AppConfig>(jsonToDeserialize, SerializerOptions);
            if (config is null)
            {
                return await RecoverCorruptConfigAsync("Deserialized config was null.", ct).ConfigureAwait(false);
            }

            if (schemaVersion < AppConfig.CurrentSchemaVersion)
            {
                var persistedConfig = config with { SchemaVersion = AppConfig.CurrentSchemaVersion };
                await SaveAsync(persistedConfig, ct).ConfigureAwait(false);
                return Result<ConfigLoadResult, AppError>.Ok(new ConfigLoadResult(persistedConfig, false, null));
            }

            return Result<ConfigLoadResult, AppError>.Ok(new ConfigLoadResult(config, false, null));
        }
        catch (JsonException ex)
        {
            return await RecoverCorruptConfigAsync(ex.Message, ct).ConfigureAwait(false);
        }
    }

    public async Task<Result<Unit, AppError>> SaveAsync(AppConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        try
        {
            _paths.EnsureDirectoriesExist();
            var normalized = config with { SchemaVersion = AppConfig.CurrentSchemaVersion };
            var json = JsonSerializer.Serialize(normalized, SerializerOptions);
            var tempPath = $"{_paths.ConfigPath}.{Guid.NewGuid():N}.tmp";

            await File.WriteAllTextAsync(tempPath, json, ct).ConfigureAwait(false);
            File.Move(tempPath, _paths.ConfigPath, overwrite: true);
            return Result<Unit, AppError>.Ok(Unit.Value);
        }
        catch (OperationCanceledException)
        {
            return Result<Unit, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (IOException ex)
        {
            return Result<Unit, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, technicalDetail: ex.Message));
        }
    }

    private async Task<Result<ConfigLoadResult, AppError>> RecoverCorruptConfigAsync(
        string reason,
        CancellationToken ct)
    {
        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var corruptPath = Path.Combine(_paths.BaseDirectory, $"config.corrupt.{timestamp}.json");

        try
        {
            if (File.Exists(_paths.ConfigPath))
            {
                File.Move(_paths.ConfigPath, corruptPath, overwrite: true);
            }

            _logger.LogWarning(
                "Corrupt config.json detected ({Reason}). Backed up to {CorruptPath} and recreated defaults.",
                reason,
                corruptPath);

            var defaultConfig = AppConfig.CreateDefault();
            var saveResult = await SaveAsync(defaultConfig, ct).ConfigureAwait(false);
            if (saveResult.IsFailure)
            {
                return Result<ConfigLoadResult, AppError>.Fail(saveResult.Error!);
            }

            return Result<ConfigLoadResult, AppError>.Ok(new ConfigLoadResult(defaultConfig, true, corruptPath));
        }
        catch (IOException ex)
        {
            return Result<ConfigLoadResult, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, technicalDetail: ex.Message));
        }
    }
}
