using Microsoft.UI;
using Kerno.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Kerno.ViewModels;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>Pure functions used from x:Bind (instead of value converters).</summary>
public static class Bind
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;
    /// <summary>Slider read-outs ("45 %", "120°") in the interface culture.</summary>
    public static string Percent(double value) => string.Format(L.Service.Culture, "{0:0} %", value);
    public static string Degrees(double value) => string.Format(L.Service.Culture, "{0:0}°", value);
    public static InfoBarSeverity NoticeSeverity(bool isInfo) => isInfo ? InfoBarSeverity.Success : InfoBarSeverity.Warning;

    /// <summary>The sidebar column is empty when it is collapsed or floats over the content (compact layout).</summary>
    public static GridLength SidebarColumn(double width, bool open, Kerno.ViewModels.Layout.LayoutMetrics m) =>
        new(open && !m.SidebarOverlay ? Math.Min(width, m.MaxSidebarWidth) : 0);
    public static bool IsSidebarOverlay(Kerno.ViewModels.Layout.LayoutMetrics m) => m.SidebarOverlay;
    public static Thickness PagePadding(Kerno.ViewModels.Layout.LayoutMetrics m) => new(m.PagePadding, 16, m.PagePadding, 64);

    /// <summary>
    /// The editor reaches left into the page padding so the block gutter (+ and drag handle) hangs outside the text column,
    /// but never further than the padding: on narrow windows the gutter takes part of the content width instead of
    /// leaving the window.
    /// </summary>
    public static Thickness EditorMargin(Kerno.ViewModels.Layout.LayoutMetrics m) =>
        new(-Math.Min(Kerno.UI.WinUI.Views.BlockView.GutterColumnWidth, m.PagePadding), 0, 0, 0);

    public static FontFamily Font(string font) => (FontFamily)Application.Current.Resources[font switch
    {
        "serif" => "KernoSerifFont",
        "mono" => "KernoMonoFont",
        _ => "KernoSansFont",
    }];

    public static double TitleSize(bool small) => small ? 32 : 40;
    public static double BodySize(double size, bool small) => small ? size * 0.875 : size;
    /// <summary>Text pages are 900 px wide unless "full width"; full-page databases always use the full width.</summary>
    public static double ContentMaxWidth(bool fullWidth, bool isDatabase, Kerno.ViewModels.Layout.LayoutMetrics m) => fullWidth || isDatabase ? double.PositiveInfinity : m.MaxTextWidth;
    public static Thickness Indent(double left) => new(left, 2, 0, 2);
    public static string FavoriteText(bool isFavorite) => isFavorite ? L.T("shell.removeFavorite") : L.T("shell.addFavorite");
    public static Windows.UI.Text.FontWeight HeadingWeight(bool heading) => heading ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    // ---- gradient theme previews
    private static SolidColorBrush Solid(Kerno.Core.Theming.Rgb c) => new(Color.FromArgb(255, c.R, c.G, c.B));
    public static Brush PaletteText(Kerno.Core.Theming.ThemePalette p) => Solid(p.Text);
    public static Brush PaletteSecondary(Kerno.Core.Theming.ThemePalette p) => Solid(p.TextSecondary);
    public static Brush PaletteAccent(Kerno.Core.Theming.ThemePalette p) => Solid(p.Accent);
    public static Brush PaletteOnAccent(Kerno.Core.Theming.ThemePalette p) => Solid(p.OnAccent);

    /// <summary>The generated gradient of a palette (many stops, so the blend stays perceptual).</summary>
    public static Brush PaletteGradient(Kerno.Core.Theming.ThemePalette p)
    {
        var (x0, y0, x1, y1) = Kerno.Core.Theming.GradientEngine.Endpoints(p.AngleDegrees);
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(x0, y0), EndPoint = new Windows.Foundation.Point(x1, y1) };
        foreach (var (offset, c) in p.Sample(9)) brush.GradientStops.Add(new GradientStop { Offset = offset, Color = Color.FromArgb(255, c.R, c.G, c.B) });
        return brush;
    }

    /// <summary>A small swatch of a theme's picked colors (not lightness-mapped).</summary>
    public static Brush ColorsGradient(IList<string> hex)
    {
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        var colors = hex.Select(h => Kerno.Core.Theming.Rgb.TryParse(h, out var c) ? c : new Kerno.Core.Theming.Rgb(128, 128, 128)).ToList();
        if (colors.Count == 0) colors.Add(new Kerno.Core.Theming.Rgb(128, 128, 128));
        for (var i = 0; i < colors.Count; i++)
            brush.GradientStops.Add(new GradientStop { Offset = colors.Count == 1 ? 0 : (double)i / (colors.Count - 1), Color = Color.FromArgb(255, colors[i].R, colors[i].G, colors[i].B) });
        if (colors.Count == 1) brush.GradientStops.Add(new GradientStop { Offset = 1, Color = Color.FromArgb(255, colors[0].R, colors[0].G, colors[0].B) });
        return brush;
    }

    public static bool IsTheme(string current, string theme) => current == theme;
    public static bool IsFont(string current, string font) => current == font;

    private static readonly (Color A, Color B)[] Gradients =
    [
        (Color.FromArgb(255, 255, 154, 139), Color.FromArgb(255, 255, 106, 136)),
        (Color.FromArgb(255, 132, 250, 176), Color.FromArgb(255, 143, 211, 244)),
        (Color.FromArgb(255, 161, 140, 209), Color.FromArgb(255, 251, 194, 235)),
        (Color.FromArgb(255, 246, 211, 101), Color.FromArgb(255, 253, 160, 133)),
        (Color.FromArgb(255, 102, 126, 234), Color.FromArgb(255, 118, 75, 162)),
        (Color.FromArgb(255, 67, 233, 123), Color.FromArgb(255, 56, 249, 215)),
        (Color.FromArgb(255, 48, 207, 208), Color.FromArgb(255, 51, 8, 103)),
        (Color.FromArgb(255, 224, 195, 252), Color.FromArgb(255, 142, 197, 252)),
        (Color.FromArgb(255, 255, 236, 210), Color.FromArgb(255, 252, 182, 159)),
        (Color.FromArgb(255, 168, 237, 234), Color.FromArgb(255, 254, 214, 227)),
        (Color.FromArgb(255, 210, 153, 194), Color.FromArgb(255, 254, 249, 215)),
        (Color.FromArgb(255, 137, 247, 254), Color.FromArgb(255, 102, 166, 255)),
        (Color.FromArgb(255, 253, 251, 251), Color.FromArgb(255, 235, 237, 238)),
        (Color.FromArgb(255, 245, 87, 108), Color.FromArgb(255, 240, 147, 251)),
        (Color.FromArgb(255, 79, 172, 254), Color.FromArgb(255, 0, 242, 254)),
        (Color.FromArgb(255, 43, 88, 118), Color.FromArgb(255, 78, 67, 118)),
    ];

    /// <summary>The two colors of cover gradient <paramref name="n"/> (for the picker swatches).</summary>
    public static (Color A, Color B) CoverGradientColors(int n) => Gradients[((n % Gradients.Length) + Gradients.Length) % Gradients.Length];

    /// <summary>The page icon overlaps the lower edge of the cover by half its height (Notion layout).</summary>
    public static Thickness IconMargin(bool hasCover) => hasCover ? new Thickness(-4, -58, 0, 4) : new Thickness(-4, 0, 0, 4);

    /// <summary>The cover background for gradients, colors and patterns; an image cover is drawn by an Image (it can be repositioned).</summary>
    public static Brush CoverBackground(string? cover, string? imagePath) =>
        imagePath is not null && File.Exists(imagePath) ? new SolidColorBrush(Colors.Transparent) : CoverBrush(cover);

    private static readonly Dictionary<string, Brush> PatternBrushes = new(StringComparer.Ordinal);

    /// <summary>A procedural pattern cover, rendered once (1600 × 400) and reused.</summary>
    public static Brush PatternBrush(string name)
    {
        if (PatternBrushes.TryGetValue(name, out var cached)) return cached;
        const int w = 1600, h = 400;
        var bmp = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(w, h);
        var pixels = Kerno.Core.Theming.CoverPattern.Render(name, w, h);
        using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bmp.PixelBuffer))
            stream.Write(pixels, 0, pixels.Length);
        bmp.Invalidate();
        var brush = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
        PatternBrushes[name] = brush;
        return brush;
    }

    private static readonly Dictionary<string, Color> BlockColors = new()
    {
        ["gray"] = Color.FromArgb(255, 120, 119, 116), ["brown"] = Color.FromArgb(255, 159, 107, 83), ["orange"] = Color.FromArgb(255, 217, 115, 13),
        ["yellow"] = Color.FromArgb(255, 203, 145, 47), ["green"] = Color.FromArgb(255, 68, 131, 97), ["blue"] = Color.FromArgb(255, 51, 126, 169),
        ["purple"] = Color.FromArgb(255, 144, 101, 176), ["pink"] = Color.FromArgb(255, 193, 76, 138), ["red"] = Color.FromArgb(255, 212, 76, 71),
    };

    /// <summary>Text brush for a Notion block color ("red"); background variants keep the default text color.</summary>
    public static Brush? BlockForeground(string color) =>
        BlockColors.TryGetValue(color, out var c) ? new SolidColorBrush(c) : null;

    /// <summary>Background for "red_background" etc. (translucent so it works in both themes), or the selection highlight.</summary>
    public static Brush BlockBackground(string color, bool selected)
    {
        if (selected) return (Brush)Application.Current.Resources["AccentFillColorSelectedTextBackgroundBrush"] is SolidColorBrush s
            ? new SolidColorBrush(Color.FromArgb(60, s.Color.R, s.Color.G, s.Color.B))
            : new SolidColorBrush(Color.FromArgb(60, 0, 120, 215));
        if (color.EndsWith("_background", StringComparison.Ordinal) && BlockColors.TryGetValue(color[..^11], out var c))
            return new SolidColorBrush(Color.FromArgb(48, c.R, c.G, c.B));
        return new SolidColorBrush(Colors.Transparent);
    }

    /// <summary>Brush for a page cover value: "gradient:&lt;n&gt;", "color:#RRGGBB"; anything else is neutral.</summary>
    public static Brush CoverBrush(string? cover, string? imagePath)
    {
        if (imagePath is not null && File.Exists(imagePath))
            return new ImageBrush { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(imagePath)), Stretch = Stretch.UniformToFill };
        return CoverBrush(cover);
    }

    public static Brush CoverBrush(string? cover)
    {
        if (cover is not null && cover.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(cover[9..], out var n))
        {
            var (a, b) = Gradients[((n % Gradients.Length) + Gradients.Length) % Gradients.Length];
            var brush = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
            brush.GradientStops.Add(new GradientStop { Color = a, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = b, Offset = 1 });
            return brush;
        }
        if (cover is not null && cover.StartsWith("pattern:", StringComparison.Ordinal) && Kerno.Core.Theming.CoverPattern.IsKnown(cover[8..]))
            return PatternBrush(cover[8..]);
        if (cover is not null && cover.StartsWith("color:#", StringComparison.Ordinal) && cover.Length == 13
            && uint.TryParse(cover[7..], System.Globalization.NumberStyles.HexNumber, null, out var rgb))
            return new SolidColorBrush(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        return new SolidColorBrush(Colors.Gray);
    }
}

/// <summary>Attached property that renders search snippet runs with highlighted matches.</summary>
public static class Snippet
{
    public static readonly DependencyProperty RunsProperty = DependencyProperty.RegisterAttached(
        "Runs", typeof(object), typeof(Snippet), new PropertyMetadata(null, OnRunsChanged));

    public static object? GetRuns(DependencyObject o) => o.GetValue(RunsProperty);
    public static void SetRuns(DependencyObject o, object? value) => o.SetValue(RunsProperty, value);

    private static void OnRunsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();
        if (e.NewValue is not IEnumerable<SnippetRun> runs) return;
        foreach (var r in runs)
        {
            var run = new Run { Text = r.Text };
            if (r.IsMatch)
            {
                var bold = new Bold();
                bold.Inlines.Add(run);
                tb.Inlines.Add(bold);
            }
            else
            {
                tb.Inlines.Add(run);
            }
        }
    }
}
