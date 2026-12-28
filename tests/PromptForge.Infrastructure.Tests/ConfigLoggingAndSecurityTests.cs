using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PromptForge.Application.Config;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Infrastructure.Config;
using PromptForge.Infrastructure.Logging;
using PromptForge.Infrastructure.Security;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class ConfigLoggingAndSecurityTests
{
    private sealed class InMemorySink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    [Fact]
    public async Task ConfigService_ShouldBackupCorruptJsonAndRecreateDefaults()
    {
        using var temp = new TempAppPaths();
        await File.WriteAllTextAsync(temp.Paths.ConfigPath, "{ invalid json :::");

        var service = new ConfigService(
            temp.Paths,
            new ConfigUpcasterPipeline(),
            NullLogger<ConfigService>.Instance);

        var result = await service.LoadAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.RecoveredFromCorruption.Should().BeTrue();
        result.Value.CorruptBackupPath.Should().NotBeNullOrWhiteSpace();
        File.Exists(result.Value.CorruptBackupPath!).Should().BeTrue();
        Path.GetFileName(result.Value.CorruptBackupPath!).Should().StartWith("config.corrupt.");
        result.Value.Config.SchemaVersion.Should().Be(AppConfig.CurrentSchemaVersion);

        // Subsequent load should succeed cleanly without corruption
        var secondLoad = await service.LoadAsync();
        secondLoad.IsSuccess.Should().BeTrue();
        secondLoad.Value!.RecoveredFromCorruption.Should().BeFalse();
    }

    [Fact]
    public void SecretScrubbingEnricher_ShouldMaskSensitiveKeysAndPatterns()
    {
        var sink = new InMemorySink();
        using var logger = new LoggerConfiguration()
            .Enrich.With(new SecretScrubbingEnricher())
            .WriteTo.Sink(sink)
            .CreateLogger();

        logger.Information(
            "Auth test {ApiKey} {Password} {Header} {InlineOpenAi} {InlineGh}",
            "my-raw-api-key",
            "SuperSecret123!",
            "Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig",
            "using sk-proj_1234567890abcdef",
            "token ghp_1234567890abcdef123456");

        sink.Events.Should().HaveCount(1);
        var props = sink.Events[0].Properties;
        props["ApiKey"].ToString().Should().Contain(SecretScrubbingEnricher.RedactedValue);
        props["Password"].ToString().Should().Contain(SecretScrubbingEnricher.RedactedValue);
        props["Header"].ToString().Should().NotContain("eyJhbGci");
        props["InlineOpenAi"].ToString().Should().NotContain("sk-proj_1234567890abcdef");
        props["InlineGh"].ToString().Should().NotContain("ghp_1234567890abcdef123456");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task WindowsDpapiSecretStore_ShouldRoundTripAndDeleteSecret()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new TempAppPaths();
        var vault = new WindowsDpapiSecretStore(temp.Paths);

        (await vault.SetSecretAsync("openai_api_key", "sk-test-secret-value")).IsSuccess.Should().BeTrue();
        (await vault.HasSecretAsync("openai_api_key")).Value.Should().BeTrue();

        var loaded = await vault.GetSecretAsync("openai_api_key");
        loaded.IsSuccess.Should().BeTrue();
        loaded.Value.Should().Be("sk-test-secret-value");

        (await vault.DeleteSecretAsync("openai_api_key")).IsSuccess.Should().BeTrue();
        (await vault.HasSecretAsync("openai_api_key")).Value.Should().BeFalse();
    }

    [Fact]
    public void FileSystemGuard_ShouldAllowInsideRootAndBlockTraversalOrUnc()
    {
        using var temp = new TempAppPaths();
        var guard = new FileSystemGuard();

        var valid = guard.ValidatePath(temp.Paths.BaseDirectory, Path.Combine("data", "promptforge.db"));
        valid.IsSuccess.Should().BeTrue();

        var traversal = guard.ValidatePath(temp.Paths.BaseDirectory, @"..\..\Windows\System32\drivers\etc\hosts");
        traversal.IsFailure.Should().BeTrue();
        traversal.Error!.Code.Should().Be(ErrorCodes.IoPathDenied);

        var unc = guard.ValidatePath(temp.Paths.BaseDirectory, @"\\server\share\file.txt");
        unc.IsFailure.Should().BeTrue();
        unc.Error!.Code.Should().Be(ErrorCodes.IoPathDenied);
    }
}
