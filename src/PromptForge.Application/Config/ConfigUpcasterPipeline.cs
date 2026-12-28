using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;

namespace PromptForge.Application.Config;

public sealed class ConfigUpcasterPipeline : IConfigUpcaster
{
    private readonly IReadOnlyDictionary<int, IConfigUpcasterStep> _stepsByFromVersion;

    public ConfigUpcasterPipeline(IEnumerable<IConfigUpcasterStep>? steps = null)
    {
        var map = new Dictionary<int, IConfigUpcasterStep>();
        if (steps is not null)
        {
            foreach (var step in steps)
            {
                if (step.ToVersion != step.FromVersion + 1)
                {
                    throw new ArgumentException(
                        $"Config upcaster step must increment version by 1 (got {step.FromVersion} -> {step.ToVersion}).");
                }

                map[step.FromVersion] = step;
            }
        }

        _stepsByFromVersion = map;
    }

    public Result<UpcastedConfig, AppError> Upcast(string rawConfigJson, int fromVersion, int targetVersion)
    {
        if (string.IsNullOrWhiteSpace(rawConfigJson))
        {
            return Result<UpcastedConfig, AppError>.Fail(
                AppError.Create(ErrorCodes.ConfigUpcastFailed, technicalDetail: "Config JSON is empty."));
        }

        if (fromVersion <= 0 || targetVersion <= 0 || fromVersion > targetVersion)
        {
            return Result<UpcastedConfig, AppError>.Fail(
                AppError.Create(
                    ErrorCodes.ConfigUpcastFailed,
                    technicalDetail: $"Invalid schema version range: {fromVersion} -> {targetVersion}."));
        }

        try
        {
            using var _ = JsonDocument.Parse(rawConfigJson);
        }
        catch (JsonException ex)
        {
            return Result<UpcastedConfig, AppError>.Fail(
                AppError.Create(ErrorCodes.ConfigUpcastFailed, technicalDetail: $"Invalid JSON: {ex.Message}"));
        }

        if (fromVersion == targetVersion)
        {
            return Result<UpcastedConfig, AppError>.Ok(new UpcastedConfig(rawConfigJson, fromVersion, targetVersion));
        }

        var currentJson = rawConfigJson;
        var currentVersion = fromVersion;

        while (currentVersion < targetVersion)
        {
            if (!_stepsByFromVersion.TryGetValue(currentVersion, out var step))
            {
                return Result<UpcastedConfig, AppError>.Fail(
                    AppError.Create(
                        ErrorCodes.ConfigUpcastFailed,
                        technicalDetail: $"Missing upcaster step for schema version {currentVersion} -> {currentVersion + 1}."));
            }

            var stepResult = step.Upcast(currentJson);
            if (stepResult.IsFailure)
            {
                return Result<UpcastedConfig, AppError>.Fail(stepResult.Error!);
            }

            currentJson = stepResult.Value!;
            currentVersion = step.ToVersion;
        }

        return Result<UpcastedConfig, AppError>.Ok(new UpcastedConfig(currentJson, fromVersion, targetVersion));
    }
}
