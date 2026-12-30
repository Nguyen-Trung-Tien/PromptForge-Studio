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
}
