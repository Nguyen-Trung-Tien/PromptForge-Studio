using System.Globalization;

namespace PromptForge.Domain.Models;

public sealed record ThemePaletteSpec(
    string Name,
    string BackboneHex,
    string AccentHex,
    string DarkCanvasHex,
    string DarkSurfaceHex,
    string DarkTextHex,
    string LightCanvasHex,
    string LightSurfaceHex,
    string LightTextHex);

public sealed record ThemeContrastReport(
    double DarkTextOnCanvasRatio,
    double DarkAccentOnSurfaceRatio,
    double LightTextOnCanvasRatio,
    double LightAccentOnSurfaceRatio,
    bool PassesWcagAa);

/// <summary>
/// Pure WCAG 2.1 relative luminance and contrast ratio calculator.
/// </summary>
public static class ThemeContrastCalculator
{
    public const double WcagAaNormalTextThreshold = 4.5;
    public const double WcagAaUiComponentThreshold = 3.0;

    public static IReadOnlyList<ThemePaletteSpec> GetDefaultPresets() =>
    [
        new ThemePaletteSpec(
            Name: "Obsidian Slate + Cobalt Blue",
            BackboneHex: "#0D1117",
            AccentHex: "#3B82F6",
            DarkCanvasHex: "#0D1117",
            DarkSurfaceHex: "#161B22",
            DarkTextHex: "#E6EDF3",
            LightCanvasHex: "#F6F8FA",
            LightSurfaceHex: "#FFFFFF",
            LightTextHex: "#1F2328"),
        new ThemePaletteSpec(
            Name: "Carbon Graphite + Emerald Teal",
            BackboneHex: "#111318",
            AccentHex: "#0D9488",
            DarkCanvasHex: "#111318",
            DarkSurfaceHex: "#1A1E26",
            DarkTextHex: "#ECEFF4",
            LightCanvasHex: "#F7F9F8",
            LightSurfaceHex: "#FFFFFF",
            LightTextHex: "#18201D")
    ];

    public static ThemeContrastReport Evaluate(ThemePaletteSpec spec)
    {
        var darkText = ComputeContrastRatio(spec.DarkTextHex, spec.DarkCanvasHex);
        var darkAccent = ComputeContrastRatio(spec.AccentHex, spec.DarkSurfaceHex);
        var lightText = ComputeContrastRatio(spec.LightTextHex, spec.LightCanvasHex);
        var lightAccent = ComputeContrastRatio(spec.AccentHex, spec.LightSurfaceHex);

        var passes = darkText >= WcagAaNormalTextThreshold
            && lightText >= WcagAaNormalTextThreshold
            && darkAccent >= WcagAaUiComponentThreshold
            && lightAccent >= WcagAaUiComponentThreshold;

        return new ThemeContrastReport(
            Math.Round(darkText, 2),
            Math.Round(darkAccent, 2),
            Math.Round(lightText, 2),
            Math.Round(lightAccent, 2),
            passes);
    }

    public static double ComputeContrastRatio(string hexA, string hexB)
    {
        var lumA = RelativeLuminance(hexA);
        var lumB = RelativeLuminance(hexB);
        var lighter = Math.Max(lumA, lumB);
        var darker = Math.Min(lumA, lumB);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static double RelativeLuminance(string hex)
    {
        var (r, g, b) = ParseRgb(hex);
        return 0.2126 * Linearize(r) + 0.7152 * Linearize(g) + 0.0722 * Linearize(b);
    }

    private static double Linearize(byte channel)
    {
        var srgb = channel / 255.0;
        return srgb <= 0.03928
            ? srgb / 12.92
            : Math.Pow((srgb + 0.055) / 1.055, 2.4);
    }

    private static (byte R, byte G, byte B) ParseRgb(string hex)
    {
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 8)
        {
            clean = clean[2..];
        }

        if (clean.Length != 6)
        {
            return (0, 0, 0);
        }

        var r = byte.Parse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (r, g, b);
    }
}
