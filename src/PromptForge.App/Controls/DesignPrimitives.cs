using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace PromptForge.App.Controls;

/// <summary>
/// Semantic loading placeholder matching real layout geometry (no full-screen spinners).
/// </summary>
public sealed class SkeletonBlock : UserControl
{
    private readonly Border _border;

    public SkeletonBlock()
    {
        Height = 20;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        _border = new Border
        {
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Content = _border;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AppSkeletonBrush", out var brushObj) &&
            brushObj is Brush brush)
        {
            _border.Background = brush;
        }
    }
}

public enum BadgeTone
{
    Neutral = 0,
    Info = 1,
    Success = 2,
    Warning = 3,
    Danger = 4
}

/// <summary>
/// Semantic status pill using ThemeResource brushes (0 hardcoded HEX, 0 Emoji).
/// </summary>
public sealed class StatusBadge : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusBadge),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(BadgeTone), typeof(StatusBadge),
        new PropertyMetadata(BadgeTone.Neutral, OnVisualPropertyChanged));

    private readonly Border _border;
    private readonly TextBlock _label;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public BadgeTone Tone
    {
        get => (BadgeTone)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public StatusBadge()
    {
        VerticalAlignment = VerticalAlignment.Center;
        _label = new TextBlock
        {
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        _border = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 2, 8, 2),
            Child = _label
        };
        Content = _border;

        Loaded += (_, _) => UpdateVisuals();
        ActualThemeChanged += (_, _) => UpdateVisuals();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusBadge badge)
        {
            badge.UpdateVisuals();
        }
    }

    private void UpdateVisuals()
    {
        _label.Text = Text ?? string.Empty;
        var (bgKey, fgKey) = Tone switch
        {
            BadgeTone.Success => ("AppSuccessSubtleBrush", "AppSuccessBrush"),
            BadgeTone.Warning => ("AppWarningSubtleBrush", "AppWarningBrush"),
            BadgeTone.Danger => ("AppDangerSubtleBrush", "AppDangerBrush"),
            BadgeTone.Info => ("AppInfoSubtleBrush", "AppInfoBrush"),
            _ => ("AppSurface2Brush", "AppTextMutedBrush")
        };

        if (TryGetBrush(bgKey, out var bg)) _border.Background = bg;
        if (TryGetBrush(fgKey, out var fg))
        {
            _label.Foreground = fg;
            _border.BorderBrush = fg;
        }
    }

    private bool TryGetBrush(string key, out Brush? brush)
    {
        if (Resources.TryGetValue(key, out var local) && local is Brush lb)
        {
            brush = lb;
            return true;
        }

        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var appRes) && appRes is Brush ab)
        {
            brush = ab;
            return true;
        }

        brush = null;
        return false;
    }
}

/// <summary>
/// Button with non-jittering inline IsLoading state.
/// </summary>
public sealed class AppButton : Button
{
    public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
        nameof(IsLoading), typeof(bool), typeof(AppButton),
        new PropertyMetadata(false, OnIsLoadingChanged));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(AppButton),
        new PropertyMetadata(string.Empty, OnLabelChanged));

    private readonly ProgressRing _ring;
    private readonly TextBlock _text;

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public AppButton()
    {
        MinWidth = 96;
        _ring = new ProgressRing
        {
            Width = 14,
            Height = 14,
            IsActive = false,
            Visibility = Visibility.Collapsed
        };
        _text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };

        var grid = new Grid();
        grid.Children.Add(_text);
        grid.Children.Add(_ring);
        Content = grid;
    }

    private static void OnIsLoadingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AppButton btn)
        {
            var loading = (bool)e.NewValue;
            btn.IsEnabled = !loading;
            btn._ring.IsActive = loading;
            btn._ring.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            btn._text.Opacity = loading ? 0.0 : 1.0;
        }
    }

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AppButton btn)
        {
            btn._text.Text = e.NewValue as string ?? string.Empty;
        }
    }
}
