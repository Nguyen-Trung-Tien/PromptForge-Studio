using PromptForge.Domain.Models;
using PromptForge.Domain.Text;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class PromptsSkillsRulesDomainTests
{
    [Fact]
    public void PromptVariableParser_ExtractsAndRendersVariables_AndTracksUnresolved()
    {
        const string template = "Review {{project_name}} written in {{language}} focusing on {{focus_area}} and {{project_name}}.";

        var vars = PromptVariableParser.ExtractVariables(template);
        Assert.Equal(["project_name", "language", "focus_area"], vars);

        var rendered = PromptVariableParser.Render(template, new Dictionary<string, string>
        {
            ["project_name"] = "PromptForge",
            ["language"] = "C#"
        });

        Assert.Equal("Review PromptForge written in C# focusing on {{focus_area}} and PromptForge.", rendered.RenderedMarkdown);
        Assert.Equal(["focus_area"], rendered.UnresolvedVariables);
    }

    [Fact]
    public void SkillFrontmatterParser_RoundTripsNameDescriptionAndBody()
    {
        var md = SkillFrontmatterParser.BuildSkillMarkdown(
            "code-review-workflow",
            "Structured review: security & tests",
            "# Code Review\n\nFollow steps.");

        var parsed = SkillFrontmatterParser.Parse(md);
        Assert.Equal("code-review-workflow", parsed.Name);
        Assert.Equal("Structured review: security & tests", parsed.Description);
        Assert.Contains("# Code Review", parsed.Body);
    }

    [Fact]
    public void PromptVariableParser_Slugify_ProducesCleanKebabCase()
    {
        Assert.Equal("my-custom-skill-01", PromptVariableParser.Slugify("  My Custom Skill_01!  "));
        Assert.Equal("fallback", PromptVariableParser.Slugify("   !!!   ", "fallback"));
    }

    [Fact]
    public void TaskWorkflowCompiler_CompilesGovernanceStepsAndSingleStepPrompt()
    {
        var steps = TaskWorkflowCompiler.CreatePresetSteps(TaskWorkflowTypes.Feature, isVietnamese: false);
        Assert.Equal(4, steps.Count);

        var spec = new TaskWorkflowSpec(
            TaskTitle: "Add OAuth Login",
            TaskType: TaskWorkflowTypes.Feature,
            TargetScope: "src/Auth/",
            AcceptanceCriteria: "- All tests pass",
            Constraints: "- Zero warnings",
            AttachedRules: ["AGENTS.md", ".agents/rules/00-clean-code.md"],
            AttachedSkills: [".agents/skills/code-review-workflow/SKILL.md"],
            Steps: steps);

        var full = TaskWorkflowCompiler.CompileFullPrompt(spec);
        Assert.Contains("# Agent Coding Task: Add OAuth Login", full);
        Assert.Contains(".agents/rules/00-clean-code.md", full);
        Assert.Contains(".agents/skills/code-review-workflow/SKILL.md", full);
        Assert.Contains("### Step 4:", full);

        var single = TaskWorkflowCompiler.CompileSingleStepPrompt(spec, steps[1]);
        Assert.Contains("### Step 1: Implement Core & UI", single);
        Assert.DoesNotContain("### Step 2:", single);
    }
}
