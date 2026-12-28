using FluentAssertions;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Rules;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class DagRuleEngineTests
{
    private static PromptBlock MakeBlock(string id, string slug, string phase = "phase_1", string platform = "DESKTOP_NATIVE") =>
        new(id, "pack_1", slug, phase, platform, "core", slug, $"# {slug}", "hash", 1, true, "2026-12-28T00:00:00Z");

    [Fact]
    public void GraphValidator_ShouldDetectCycle_AndReturnCycleNodes()
    {
        var validator = new GraphValidator();
        var rules = new List<LogicRule>
        {
            new("r1", "pack_1", 100, "{}", "REQUIRE", "blk_b", "blk_a", null, true),
            new("r2", "pack_1", 100, "{}", "REQUIRE", "blk_c", "blk_b", null, true),
            new("r3", "pack_1", 100, "{}", "REQUIRE", "blk_a", "blk_c", null, true)
        };

        var result = validator.ValidateAndTopoSort(rules);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be(ErrorCodes.RuleCycleDetected);
        result.Error.Details.Should().ContainKey("cycleNodes");
        result.Error.Details!["cycleNodes"].Should().Contain("blk_a").And.Contain("blk_b").And.Contain("blk_c");
    }

    [Fact]
    public void RuleEngine_ShouldFailFastOnEqualPriorityRequireVsExcludeConflict()
    {
        var engine = new DeterministicRuleEngine();
        var config = new ProjectConfig { Platform = "DESKTOP_NATIVE", InfraMode = "LOCAL_EMBEDDED" };
        var blocks = new List<PromptBlock> { MakeBlock("blk_target", "target-block") };
        var rules = new List<LogicRule>
        {
            new("r_req", "pack_1", 200, """{"op":"eq","field":"platform","value":"DESKTOP_NATIVE"}""", "REQUIRE", "blk_target", null, null, true),
            new("r_exc", "pack_1", 200, """{"op":"eq","field":"infraMode","value":"LOCAL_EMBEDDED"}""", "EXCLUDE", "blk_target", null, null, true)
        };

        var result = engine.Solve(config, blocks, rules);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be(ErrorCodes.RuleConflictAmbiguous);
        result.Error.Details!["targetBlockId"].Should().Be("blk_target");
        result.Error.Details["priority"].Should().Be("200");
    }

    [Fact]
    public void RuleEngine_ShouldSortTopologically_AndEvaluateAstOperators_AndProduceDryRunTrace()
    {
        var engine = new DeterministicRuleEngine();
        var config = new ProjectConfig
        {
            Platform = "DESKTOP_NATIVE",
            Stack = "DOTNET_10_WINUI3",
            InfraMode = "LOCAL_EMBEDDED",
            Variables = new Dictionary<string, string> { ["tier"] = "pro" }
        };

        var blocks = new List<PromptBlock>
        {
            MakeBlock("blk_c", "c-final"),
            MakeBlock("blk_a", "a-base"),
            MakeBlock("blk_b", "b-middle"),
            MakeBlock("blk_excluded", "d-docker")
        };

        var rules = new List<LogicRule>
        {
            new("r_b_after_a", "pack_1", 200, """{"and":[{"op":"eq","field":"platform","value":"DESKTOP_NATIVE"},{"op":"in","field":"tier","value":["pro","enterprise"]}]}""", "REQUIRE", "blk_b", "blk_a", null, true),
            new("r_c_after_b", "pack_1", 190, """{"or":[{"op":"not_in","field":"infraMode","value":["CLOUD"]},{"op":"neq","field":"stack","value":"OTHER"}]}""", "REQUIRE", "blk_c", "blk_b", null, true),
            new("r_exclude_docker", "pack_1", 250, """{"op":"eq","field":"infraMode","value":"LOCAL_EMBEDDED"}""", "EXCLUDE", "blk_excluded", null, null, true),
            new("r_warn_sqlite", "pack_1", 150, """{"op":"eq","field":"infraMode","value":"LOCAL_EMBEDDED"}""", "WARN", "blk_a", null, "WARN_WAL_REQUIRED", true),
            new("r_skipped", "pack_1", 100, """{"op":"eq","field":"platform","value":"WEB_FULLSTACK"}""", "REQUIRE", "blk_excluded", null, null, true)
        };

        var result = engine.Solve(config, blocks, rules);

        result.IsSuccess.Should().BeTrue();
        var (eval, trace) = result.Value;

        eval.OrderedBlocks.Select(b => b.Id).Should().Equal("blk_a", "blk_b", "blk_c");
        eval.ExcludedBlockIds.Should().Contain("blk_excluded");
        eval.Warnings.Should().ContainSingle(w => w.RuleId == "r_warn_sqlite");

        trace.MatchedRules.Should().HaveCount(4);
        trace.SkippedRules.Should().ContainSingle(r => r.RuleId == "r_skipped");
        trace.SelectedBlocks.Should().HaveCount(3);
        trace.ExcludedBlocks.Should().ContainSingle(b => b.BlockId == "blk_excluded" && b.Reason.Contains("r_exclude_docker"));
        trace.Warnings.Should().HaveCount(1);
    }
}
