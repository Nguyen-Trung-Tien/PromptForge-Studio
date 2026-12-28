using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PromptForge.App.Controls;
using PromptForge.App.Services;
using PromptForge.Domain.Models;
using Windows.UI;

namespace PromptForge.App.Dialogs;

/// <summary>
/// Step 0.5 Theme Advisor Dialog: 2 curated Backbone + Accent presets,
/// simultaneous Dark & Light previews, and real-time WCAG 2.1 AA contrast ratios.
/// </summary>
public sealed class ThemeAdvisorDialog
{
    private readonly ILocalizationService _loc;
    private readonly DialogService _dialogs;
    private readonly IReadOnlyList<ThemePaletteSpec> _presets = ThemeContrastCalculator.GetDefaultPresets();

    public ThemeAdvisorDialog(ILocalizationService loc, DialogService dialogs)
    {
        _loc = loc;
        _dialogs = dialogs;
    }

    public async Task<ThemePaletteSpec?> ShowAsync(XamlRoot xamlRoot)
    {
        var selected = _presets[0];

        var root = new StackPanel { Spacing = 14, MinWidth = 560, MaxWidth = 640 };
        root.Children.Add(new TextBlock
        {
            Text = _loc.GetString("ThemeAdvisor_Subtitle"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85
        });

        var selector = new RadioButtons
        {
            MaxColumns = 2,
            ItemsSource = _presets.Select(p => p.Name).ToList(),
            SelectedIndex = 0
        };

        var previewGrid = new Grid { ColumnSpacing = 12 };
        previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var darkCard = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14), BorderThickness = new Thickness(1) };
        var lightCard = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14), BorderThickness = new Thickness(1) };
        Grid.SetColumn(darkCard, 0);
        Grid.SetColumn(lightCard, 1);
        previewGrid.Children.Add(darkCard);
        previewGrid.Children.Add(lightCard);

        var wcagRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var wcagBadge = new StatusBadge();
        var wcagMetrics = new TextBlock
        {
            FontFamily = new FontFamily("Cascadia Code"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        wcagRow.Children.Add(wcagBadge);
        wcagRow.Children.Add(wcagMetrics);

        void RenderSelection(ThemePaletteSpec spec)
        {
            selected = spec;
            var report = ThemeContrastCalculator.Evaluate(spec);

            darkCard.Background = BrushFromHex(spec.DarkCanvasHex);
            darkCard.BorderBrush = BrushFromHex(spec.AccentHex);
            darkCard.Child = BuildPreviewCardContent(
                _loc.GetString("ThemeAdvisor_DarkPreview"),
                spec.DarkSurfaceHex,
                spec.DarkTextHex,
                spec.AccentHex,
                $"Text/Canvas {report.DarkTextOnCanvasRatio:F2}:1");

            lightCard.Background = BrushFromHex(spec.LightCanvasHex);
            lightCard.BorderBrush = BrushFromHex(spec.AccentHex);
            lightCard.Child = BuildPreviewCardContent(
                _loc.GetString("ThemeAdvisor_LightPreview"),
                spec.LightSurfaceHex,
                spec.LightTextHex,
                spec.AccentHex,
                $"Text/Canvas {report.LightTextOnCanvasRatio:F2}:1");

            wcagBadge.Text = report.PassesWcagAa
                ? _loc.GetString("ThemeAdvisor_WcagPass")
                : _loc.GetString("ThemeAdvisor_WcagFail");
            wcagBadge.Tone = report.PassesWcagAa ? BadgeTone.Success : BadgeTone.Danger;
            wcagMetrics.Text = $"Dark {report.DarkTextOnCanvasRatio:F2}:1 | Light {report.LightTextOnCanvasRatio:F2}:1 | Accent {report.DarkAccentOnSurfaceRatio:F2}:1";
        }

        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex >= 0 && selector.SelectedIndex < _presets.Count)
            {
                RenderSelection(_presets[selector.SelectedIndex]);
            }
        };

        RenderSelection(selected);

        root.Children.Add(selector);
        root.Children.Add(previewGrid);
        root.Children.Add(wcagRow);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = _loc.GetString("ThemeAdvisor_Title"),
            Content = root,
            PrimaryButtonText = _loc.GetString("ThemeAdvisor_ApplyPhase0"),
            CloseButtonText = _loc.GetString("Action_Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        var result = await _dialogs.ShowTrackedDialogAsync(dialog);
        return result == ContentDialogResult.Primary ? selected : null;
    }

    private static UIElement BuildPreviewCardContent(
        string heading,
        string surfaceHex,
        string textHex,
        string accentHex,
        string ratioLabel)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = heading,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = BrushFromHex(textHex)
        });

        var surface = new Border
        {
            Background = BrushFromHex(surfaceHex),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = ratioLabel,
                        FontFamily = new FontFamily("Cascadia Code"),
                        FontSize = 12,
                        Foreground = BrushFromHex(textHex)
                    },
                    new Border
                    {
                        Background = BrushFromHex(accentHex),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(8, 3, 8, 3),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Child = new TextBlock
                        {
                            Text = accentHex,
                            FontFamily = new FontFamily("Cascadia Code"),
                            FontSize = 11,
                            Foreground = ThemeBrushResolver.TryGetBrushForTheme("Dark", "AppTextOnAccentBrush", out var onAccent) && onAccent is not null
                                ? onAccent
                                : BrushFromHex("#FFFFFF")
                        }
                    }
                }
            }
        };

        stack.Children.Add(surface);
        return stack;
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        var clean = hex.Trim().TrimStart('#');
        var r = byte.Parse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new SolidColorBrush(Color.FromArgb(255, r, g, b));
    }
}
