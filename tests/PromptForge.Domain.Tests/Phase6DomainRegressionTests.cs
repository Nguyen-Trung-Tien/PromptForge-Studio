using FluentAssertions;
using PromptForge.Application.Compilation;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;
using PromptForge.Domain.Text;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class Phase6DomainRegressionTests
{
    [Fact]
    public void DagRuleEngine_ShouldDetectSelfCycle()
    {
        var validator = new GraphValidator();
        var rules = new List<LogicRule>
        {
            new("r_self", "pack_1", 100, "{}", "REQUIRE", "blk_a", "blk_a", null, true)
        };

        var res = validator.ValidateAndTopoSort(rules);
        res.IsFailure.Should().BeTrue();
        res.Error!.Code.Should().Be(ErrorCodes.RuleCycleDetected);
    }

    [Fact]
    public void DagRuleEngine_ShouldProduceIdenticalDeterministicOrder_Across20ShuffledRuns()
    {
        var engine = new DeterministicRuleEngine();
        var now = DateTimeOffset.UtcNow.ToString("O");
        var blocks = Enumerable.Range(1, 10)
            .Select(i => new PromptBlock($"blk_{i:D2}", "pack_1", $"slug_{i:D2}", "phase_0", "DESKTOP_NATIVE", "core", $"Block {i}", $"Content {i}", $"h{i}", 1, true, now))
            .ToList();

        var rules = new List<LogicRule>
        {
            new("r1", "pack_1", 100, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_01", null, null, true),
            new("r2", "pack_1", 90, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_02", "blk_01", null, true),
            new("r3", "pack_1", 80, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_03", "blk_02", null, true),
            new("r4", "pack_1", 70, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_04", "blk_01", null, true),
            new("r5", "pack_1", 60, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_05", "blk_04", null, true)
        };

        var cfg = new ProjectConfig { Platform = "DESKTOP_NATIVE", Stack = "DOTNET_10_WINUI3", InfraMode = "LOCAL_EMBEDDED" };
        var baseline = engine.Solve(cfg, blocks, rules);
        baseline.IsSuccess.Should().BeTrue();
        var expectedOrder = baseline.Value.Evaluation.OrderedBlocks.Select(b => b.Id).ToList();

        var rng = new Random(42);
        for (var run = 0; run < 20; run++)
        {
            var shuffledBlocks = blocks.OrderBy(_ => rng.Next()).ToList();
            var shuffledRules = rules.OrderBy(_ => rng.Next()).ToList();
            var res = engine.Solve(cfg, shuffledBlocks, shuffledRules);
            res.IsSuccess.Should().BeTrue();
            res.Value.Evaluation.OrderedBlocks.Select(b => b.Id).Should().Equal(expectedOrder);
        }
    }

    [Fact]
    public void DagRuleEngine_ShouldNotDropBlocksWithIdenticalSlug()
    {
        var engine = new DeterministicRuleEngine();
        var now = DateTimeOffset.UtcNow.ToString("O");
        var blocks = new List<PromptBlock>
        {
            new("blk_a", "pack_1", "dup_slug", "phase_0", "DESKTOP_NATIVE", "core", "A", "Content A", "ha", 1, true, now),
            new("blk_b", "pack_1", "dup_slug", "phase_0", "DESKTOP_NATIVE", "core", "B", "Content B", "hb", 1, true, now)
        };

        var rules = new List<LogicRule>
        {
            new("r_a", "pack_1", 100, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_a", null, null, true),
            new("r_b", "pack_1", 100, """{"field":"platform","op":"eq","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_b", null, null, true)
        };

        var cfg = new ProjectConfig { Platform = "DESKTOP_NATIVE" };
        var res = engine.Solve(cfg, blocks, rules);
        res.IsSuccess.Should().BeTrue();
        res.Value.Evaluation.OrderedBlocks.Should().HaveCount(2);
        res.Value.Evaluation.OrderedBlocks.Select(b => b.Id).Should().Equal("blk_a", "blk_b");
    }

    [Fact]
    public void CrossPhaseContractLinter_ShouldExemptLiteralFence_AndEnforceRulesBC_AndAllowCustomPhase0Errors()
    {
        var linter = new CrossPhaseContractLinter();

        // 1. Literal fence exemption + Custom Phase 0 ERR_* allowed + Undeclared ERR_* caught
        var desktopCfg = new ProjectConfig
        {
            ProjectName = "DeskApp",
            Platform = "DESKTOP_NATIVE",
            DesktopStack = "DOTNET_10_WINUI3",
            InfraMode = "LOCAL_EMBEDDED"
        };

        var desktopBundle = new CompiledPromptBundle(
            "pack_1",
            "1.0.1",
            desktopCfg,
            [
                new CompiledPhaseOutput("phase_0", "Phase_0", 0, "Phase 0\nDeclared: ERR_PAYMENT_DECLINED\n```literal\n{{example_var}} [Điền ví dụ]\n```", ["b0"], [], 20),
                new CompiledPhaseOutput("phase_1", "Phase_1", 1, "Uses ERR_PAYMENT_DECLINED and Next.js plus ERR_UNDECLARED_ROGUE", ["b1"], [], 20)
            ],
            [],
            40,
            DateTimeOffset.UtcNow);

        var lintRes = linter.Lint(desktopBundle);
        lintRes.IsSuccess.Should().BeTrue();
        var issues = lintRes.Value!.Issues;

        // Literal fence should NOT trigger LINT_UNRESOLVED_VAR
        issues.Should().NotContain(i => i.Code == ErrorCodes.LintUnresolvedVar);
        // Custom Phase 0 ERR_PAYMENT_DECLINED should NOT trigger mismatch
        issues.Any(i => i.Details != null && i.Details.TryGetValue("unexpectedErrorCode", out var u) && u == "ERR_PAYMENT_DECLINED")
            .Should().BeFalse();
        // Rule C (Next.js in Desktop WinUI) and Rule D (ERR_UNDECLARED_ROGUE) MUST trigger
        issues.Should().Contain(i => i.Code == ErrorCodes.LintCrossPhaseMismatch && i.Details != null && i.Details.ContainsKey("contractKey") && i.Details["contractKey"] == "DESKTOP_STACK");
        issues.Should().Contain(i => i.Code == ErrorCodes.LintCrossPhaseMismatch && i.Details != null && i.Details.ContainsKey("unexpectedErrorCode") && i.Details["unexpectedErrorCode"] == "ERR_UNDECLARED_ROGUE");

        // 2. Rule B: WEB_FULLSTACK referencing WinUI 3 / DPAPI
        var webCfg = new ProjectConfig
        {
            ProjectName = "WebApp",
            Platform = "WEB_FULLSTACK",
            WebStack = "NEXTJS_NESTJS_DRIZZLE",
            InfraMode = "DOCKER_COMPOSE"
        };
        var webBundle = new CompiledPromptBundle(
            "pack_1",
            "1.0.1",
            webCfg,
            [
                new CompiledPhaseOutput("phase_0", "Phase_0", 0, "Web Fullstack Blueprint", ["b0"], [], 10),
                new CompiledPhaseOutput("phase_2", "Phase_2", 2, "Store keys using WinUI 3 and DPAPI.", ["b2"], [], 10)
            ],
            [],
            20,
            DateTimeOffset.UtcNow);

        var webLint = linter.Lint(webBundle);
        webLint.IsSuccess.Should().BeTrue();
        webLint.Value!.Issues.Should().Contain(i => i.Code == ErrorCodes.LintCrossPhaseMismatch && i.Details!["contractKey"] == "WEB_STACK");
    }

    [Theory]
    [InlineData("-")]
    [InlineData(".NET")]
    [InlineData("C#")]
    [InlineData("\"unterminated quote")]
    [InlineData("AND OR NOT -")]
    public void FtsQuerySanitizer_ShouldHandleStandaloneHyphenAndSpecialSymbols(string raw)
    {
        var act = () => FtsQuerySanitizer.Sanitize(raw);
        act.Should().NotThrow();
    }

    [Fact]
    public async Task MonotonicSequenceGuard_20RapidOutOfOrderCompletions_ShouldCommitOnlyLatest()
    {
        long sequenceId = 0;
        var committed = new List<long>();
        var gate = new object();

        var tasks = new List<Task>();
        for (var i = 1; i <= 20; i++)
        {
            var seq = Interlocked.Increment(ref sequenceId);
            // Reverse delay so earlier sequences finish AFTER newer ones (worst-case race)
            var artificialDelayMs = (21 - i) * 5;
            tasks.Add(Task.Run(async () =>
            {
                await Task.Delay(artificialDelayMs);
                if (seq != Volatile.Read(ref sequenceId))
                {
                    return;
                }

                lock (gate)
                {
                    if (seq != Volatile.Read(ref sequenceId))
                    {
                        return;
                    }

                    committed.Add(seq);
                }
            }));
        }

        await Task.WhenAll(tasks);
        committed.Should().ContainSingle().Which.Should().Be(20);
    }
}
