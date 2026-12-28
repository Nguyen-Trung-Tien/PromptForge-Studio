using FluentAssertions;
using PromptForge.Application.Compilation;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Diff;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class CompilerLinterAndDiffTests
{
    private sealed class StubTokenCounter : ITokenCounterService
    {
        public TokenCountResult CountTokens(string text, TokenizerEncoding encoding = TokenizerEncoding.O200kBase) =>
            new(string.IsNullOrEmpty(text) ? 0 : text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Length, encoding, 0.1);
    }

    [Theory]
    [InlineData("{% if is_desktop %}hello{% endif %}")]
    [InlineData("{{#if desktop}}hello{{/if}}")]
    [InlineData("{{#each items}}item{{/each}}")]
    [InlineData("@if (true) { }")]
    [InlineData("<% var x = 1; %>")]
    public void TemplateValidator_ShouldRejectForbiddenLogicSyntax(string forbiddenMarkdown)
    {
        var validator = new TemplateValidator();
        var result = validator.Validate($"# Header\n{forbiddenMarkdown}", "bad-block");

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be(ErrorCodes.TemplateLogicForbidden);
        result.Error.Details!["blockSlug"].Should().Be("bad-block");
        result.Error.Details["lineNumber"].Should().Be("2");
    }

    [Fact]
    public void PromptCompiler_ShouldApplyTwoLayerOverride_AndGroupDynamicPhases()
    {
        var compiler = new PromptCompilerService(
            repository: null!,
            ruleEngine: null!,
            new TemplateValidator(),
            new StubTokenCounter());

        var manifest = new KnowledgePackManifest
        {
            PackId = "pack_custom",
            PackVersion = "2.0.0",
            Phases =
            [
                new ManifestPhase("phase_0", 0, "Phase_0"),
                new ManifestPhase("phase_5", 5, "Phase_5_PostLaunch")
            ]
        };

        var blocks = new List<PromptBlock>
        {
            new("blk_0", "pack_custom", "p0", "phase_0", "DESKTOP_NATIVE", "arch", "Arch", "Base {{project_name}}", "h0", 1, true, "2026-12-28T00:00:00Z"),
            new("blk_5", "pack_custom", "p5", "phase_5", "DESKTOP_NATIVE", "ops", "Ops", "Telemetry for {{project_name}}", "h5", 1, true, "2026-12-28T00:00:00Z")
        };

        var overrides = new Dictionary<string, UserBlockOverride>
        {
            ["blk_0"] = new("blk_0", 1, "h0", "Custom Override for {{project_name}}\r\nLine 2", "2026-12-28T00:00:00Z")
        };

        var config = new ProjectConfig { ProjectName = "PromptForge Studio" };

        var compiled = compiler.CompileInMemory(config, manifest, blocks, overrides);

        compiled.IsSuccess.Should().BeTrue();
        compiled.Value!.Phases.Should().HaveCount(2);
        compiled.Value.Phases[0].PhaseKey.Should().Be("phase_0");
        compiled.Value.Phases[0].MarkdownContent.Should().Be("Custom Override for PromptForge Studio\nLine 2");
        compiled.Value.Phases[0].OverriddenBlockIds.Should().ContainSingle().Which.Should().Be("blk_0");
        compiled.Value.Phases[1].PhaseKey.Should().Be("phase_5");
        compiled.Value.Phases[1].MarkdownContent.Should().Contain("Telemetry for PromptForge Studio");
    }

    [Fact]
    public void CrossPhaseContractLinter_ShouldDetectUnresolvedVarsAndCrossPhaseMismatch()
    {
        var linter = new CrossPhaseContractLinter();
        var config = new ProjectConfig
        {
            ProjectName = "DesktopApp",
            Platform = "DESKTOP_NATIVE",
            Stack = "DOTNET_10_WINUI3",
            DesktopStack = "DOTNET_10_WINUI3",
            InfraMode = "LOCAL_EMBEDDED",
            DesktopTopology = "LOCAL_EMBEDDED",
            DeclaredErrorCodes = ["IO_PATH_DENIED"]
        };

        var bundle = new CompiledPromptBundle(
            "pack_core_v1",
            "1.0.0",
            config,
            [
                new CompiledPhaseOutput("phase_0", "Phase 0", 0, "# Phase 0\nLOCAL_EMBEDDED WinUI 3 IO_PATH_DENIED", ["b0"], [], 10),
                new CompiledPhaseOutput("phase_1", "Phase 1", 1, "# Phase 1\nMissing {{missing_var}} and [Điền tên]\nRun docker-compose with PostgreSQL and ERR_UNKNOWN_CODE", ["b1"], [], 20)
            ],
            [],
            30,
            DateTimeOffset.UtcNow);

        var lintRes = linter.Lint(bundle);

        lintRes.IsSuccess.Should().BeTrue();
        lintRes.Value!.IsValid.Should().BeFalse();
        lintRes.Value.Issues.Should().Contain(i => i.Code == ErrorCodes.LintUnresolvedVar && i.Details["variable"] == "{{missing_var}}");
        lintRes.Value.Issues.Should().Contain(i => i.Code == ErrorCodes.LintUnresolvedVar && i.Details["variable"] == "[Điền tên]");
        lintRes.Value.Issues.Should().Contain(i => i.Code == ErrorCodes.LintCrossPhaseMismatch && i.Details["contractKey"] == "INFRA_MODE/DESKTOP_TOPOLOGY");
        lintRes.Value.Issues.Should().Contain(i => i.Code == ErrorCodes.LintCrossPhaseMismatch && i.Details["contractKey"] == "ERROR_CODES");
    }

    [Fact]
    public void ThreeWayDiffEngine_ShouldNormalizeLfCrlfWithoutFalseConflicts_AndDetectRealConflicts()
    {
        // LF vs CRLF identical content -> no false conflict
        var cleanLfCrlf = ThreeWayDiffEngine.Merge(
            "line 1\r\nline 2\r\nline 3",
            "line 1\nline 2\nline 3",
            "line 1\r\nline 2\r\nline 3");
        cleanLfCrlf.Status.Should().Be(ThreeWayMergeStatus.NoChange);
        cleanLfCrlf.Conflicts.Should().BeEmpty();

        // Disjoint edits -> clean auto-merge
        var autoMerged = ThreeWayDiffEngine.Merge(
            "line 1\nline 2\nline 3\nline 4",
            "line 1 (pack)\r\nline 2\r\nline 3\r\nline 4",
            "line 1\nline 2\nline 3\nline 4 (user)");
        autoMerged.Status.Should().Be(ThreeWayMergeStatus.CleanAutoMerged);
        autoMerged.MergedContent.Should().Be("line 1 (pack)\nline 2\nline 3\nline 4 (user)");

        // Overlapping edits on same line -> conflict
        var conflict = ThreeWayDiffEngine.Merge(
            "line 1\nshared line\nline 3",
            "line 1\npack changed\nline 3",
            "line 1\nuser changed\nline 3");
        conflict.Status.Should().Be(ThreeWayMergeStatus.ConflictDetected);
        conflict.Conflicts.Should().ContainSingle();
    }
}
