using FluentAssertions;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;
using Xunit;

namespace PromptForge.Domain.Tests;

public sealed class Phase4DomainTests
{
    [Theory]
    [InlineData(".NET 10", "\"NET\"* AND \"10\"*")]
    [InlineData("C# WinUI", "\"C\"* AND \"WinUI\"*")]
    [InlineData("\"quoted\" -term*", "\"quoted\"* AND \"term\"*")]
    [InlineData("   ", "")]
    [InlineData("tiếng Việt có dấu", "\"tiếng\"* AND \"Việt\"* AND \"có\"* AND \"dấu\"*")]
    public void FtsQuerySanitizer_ShouldProduceSafeFts5Queries(string input, string expected)
    {
        FtsQuerySanitizer.Sanitize(input).Should().Be(expected);
    }

    [Fact]
    public void ThemeContrastCalculator_DefaultPresets_ShouldPassWcag21Aa()
    {
        var presets = ThemeContrastCalculator.GetDefaultPresets();
        presets.Should().HaveCount(2);

        foreach (var preset in presets)
        {
            var report = ThemeContrastCalculator.Evaluate(preset);
            report.PassesWcagAa.Should().BeTrue($"Preset '{preset.Name}' must satisfy WCAG 2.1 AA");
            report.DarkTextOnCanvasRatio.Should().BeGreaterThanOrEqualTo(4.5);
            report.LightTextOnCanvasRatio.Should().BeGreaterThanOrEqualTo(4.5);
        }
    }

    [Fact]
    public void KnowledgePackManifest_WithoutWizardSteps_ShouldFallbackDeterministically()
    {
        const string legacyManifest = """
            {
              "manifestVersion": "1.0",
              "packId": "pack_legacy",
              "packVersion": "1.0.0",
              "platforms": ["DESKTOP_NATIVE"],
              "phases": ["phase_0", "phase_1"]
            }
            """;

        var parsed = KnowledgePackManifest.Parse(legacyManifest);
        parsed.WizardSteps.Should().HaveCountGreaterThanOrEqualTo(3);
        parsed.Phases.Should().HaveCount(2);
    }
}
