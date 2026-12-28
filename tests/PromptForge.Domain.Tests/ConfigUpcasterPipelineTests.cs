using System.Text.Json.Nodes;
using FluentAssertions;
using PromptForge.Application.Config;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class ConfigUpcasterPipelineTests
{
    private sealed class V1ToV2Step : IConfigUpcasterStep
    {
        public int FromVersion => 1;
        public int ToVersion => 2;

        public Result<string, AppError> Upcast(string rawConfigJson)
        {
            var node = JsonNode.Parse(rawConfigJson)!.AsObject();
            node["schemaVersion"] = 2;
            node["migratedFlag"] = true;
            return Result<string, AppError>.Ok(node.ToJsonString());
        }
    }

    [Fact]
    public void Upcast_ShouldUpgradeSequentially_WhenStepsExist()
    {
        var pipeline = new ConfigUpcasterPipeline([new V1ToV2Step()]);
        var input = """{"schemaVersion":1,"themeMode":"Dark"}""";

        var result = pipeline.Upcast(input, 1, 2);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TargetVersion.Should().Be(2);
        result.Value.UpgradedJson.Should().Contain("\"migratedFlag\":true");
    }

    [Fact]
    public void Upcast_ShouldFailFast_WhenJsonIsCorruptOrStepMissing()
    {
        var pipeline = new ConfigUpcasterPipeline();

        var invalidJson = pipeline.Upcast("{not-valid-json", 1, 1);
        invalidJson.IsFailure.Should().BeTrue();
        invalidJson.Error!.Code.Should().Be(ErrorCodes.ConfigUpcastFailed);

        var missingStep = pipeline.Upcast("""{"schemaVersion":1}""", 1, 3);
        missingStep.IsFailure.Should().BeTrue();
        missingStep.Error!.Code.Should().Be(ErrorCodes.ConfigUpcastFailed);
    }
}
