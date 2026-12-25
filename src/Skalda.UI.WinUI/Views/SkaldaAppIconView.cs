using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Skalda.Core.Theming;
using Windows.Foundation;
using Windows.UI;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Pure vector renderer for the Skalda V6 (K2B — Clean Two-Tier Deck) brand mark in any of the 6 Concept A color skins.
/// Renders crisply at any DPI (100%–400% / 8K–16K) with zero bitmap scaling artifacts.
/// </summary>
public sealed partial class SkaldaAppIconView : UserControl
{
    private const string BackCardPathData =
        "M 16 32 C 16 24.3 22.3 18 30 18 L 62 18 L 62 16 C 62 12.1 65.1 9 69 9 L 99 9 C 106.7 9 113 15.3 113 23 L 113 62 L 16 62 Z";

    private const string FrontCardPathData =
        "M 10 38 C 10 31.4 15.4 26 22 26 L 54 26 C 60.6 26 66 31.4 66 38 L 66 42 L 100 42 C 109.9 42 118 50.1 118 60 L 118 101 C 118 110.9 109.9 119 100 119 L 28 119 C 18.1 119 10 110.9 10 101 Z";

    public static readonly DependencyProperty IconThemeProperty = DependencyProperty.Register(
        nameof(IconTheme),
        typeof(string),
        typeof(SkaldaAppIconView),
        new PropertyMetadata(AppIconThemes.Paper, (d, _) => ((SkaldaAppIconView)d).ApplySkin()));

    private readonly Microsoft.UI.Xaml.Shapes.Path _backCard;
    private readonly Microsoft.UI.Xaml.Shapes.Path _frontCard;
    private readonly Ellipse _dot;
    private readonly Rectangle _primaryBar;
    private readonly Rectangle _mutedBar;

    public SkaldaAppIconView()
    {
        IsTabStop = false;
        var canvas = new Canvas { Width = 128, Height = 128 };

        _backCard = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = ParseGeometry(BackCardPathData),
        };
        _frontCard = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = ParseGeometry(FrontCardPathData),
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round,
        };
        _dot = new Ellipse { Width = 18, Height = 18 };
        Canvas.SetLeft(_dot, 24);
        Canvas.SetTop(_dot, 65);

        _primaryBar = new Rectangle { Width = 48, Height = 13, RadiusX = 6.5, RadiusY = 6.5 };
        Canvas.SetLeft(_primaryBar, 51);
        Canvas.SetTop(_primaryBar, 67.5);

        _mutedBar = new Rectangle { Width = 58, Height = 10, RadiusX = 5, RadiusY = 5 };
        Canvas.SetLeft(_mutedBar, 24);
        Canvas.SetTop(_mutedBar, 92);

        canvas.Children.Add(_backCard);
        canvas.Children.Add(_frontCard);
        canvas.Children.Add(_dot);
        canvas.Children.Add(_primaryBar);
        canvas.Children.Add(_mutedBar);

        Content = new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = canvas,
        };

        ApplySkin();
    }

    public string IconTheme
    {
        get => (string)GetValue(IconThemeProperty);
        set => SetValue(IconThemeProperty, value);
    }

    private void ApplySkin()
    {
        var spec = AppIconThemes.Get(IconTheme);
        var accentBrush = new SolidColorBrush(ToColor(spec.Accent));

        _backCard.Fill = accentBrush;
        _dot.Fill = accentBrush;

        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(12, 6),
            EndPoint = new Point(116, 122),
            MappingMode = BrushMappingMode.Absolute,
        };
        gradient.GradientStops.Add(new GradientStop { Offset = 0.0, Color = ToColor(spec.SurfaceTop) });
        gradient.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ToColor(spec.SurfaceBottom) });

        _frontCard.Fill = gradient;
        _frontCard.Stroke = new SolidColorBrush(ToColor(spec.Rim, spec.RimAlpha));
        _primaryBar.Fill = new SolidColorBrush(ToColor(spec.OnSurface));
        _mutedBar.Fill = new SolidColorBrush(ToColor(spec.OnSurfaceMuted, spec.OnSurfaceMutedAlpha));
    }

    private static Color ToColor(Rgb c, byte alpha = 255) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Geometry ParseGeometry(string pathData) =>
        (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), pathData);
}
