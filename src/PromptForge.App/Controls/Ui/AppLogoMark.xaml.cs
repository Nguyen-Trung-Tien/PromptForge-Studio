using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace PromptForge.App.Controls.Ui;

/// <summary>
/// Vector-first Brand Logo Mark matching assets/branding/logo-master.svg
/// and adapting automatically to Dark, Light, and High-Contrast themes.
/// </summary>
public sealed partial class AppLogoMark : UserControl
{
    public static readonly DependencyProperty LogoSizeProperty = DependencyProperty.Register(
        nameof(LogoSize),
        typeof(double),
        typeof(AppLogoMark),
        new PropertyMetadata(24.0, OnLogoSizeChanged));

    public double LogoSize
    {
        get => (double)GetValue(LogoSizeProperty);
        set => SetValue(LogoSizeProperty, value);
    }

    public AppLogoMark()
    {
        InitializeComponent();
        Width = LogoSize;
        Height = LogoSize;
        LogoViewbox.Width = LogoSize;
        LogoViewbox.Height = LogoSize;
    }

    private static void OnLogoSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is AppLogoMark mark && e.NewValue is double size && size > 0)
        {
            mark.Width = size;
            mark.Height = size;
            mark.LogoViewbox.Width = size;
            mark.LogoViewbox.Height = size;
        }
    }
}
