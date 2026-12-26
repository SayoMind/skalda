using Microsoft.UI;
using Skalda.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Skalda.ViewModels;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>Pure functions used from x:Bind (instead of value converters).</summary>
public static class Bind
{
    public static Brush ThemeBrush(string key, bool dark) => ThemeResolver.Brush(key, dark);

    public static Brush HexBrush(string? hex) =>
        Skalda.Core.Theming.Rgb.TryParse(hex, out var rgb)
            ? new SolidColorBrush(Color.FromArgb(255, rgb.R, rgb.G, rgb.B))
            : new SolidColorBrush(Colors.Transparent);

    public static Brush HexAlphaBrush(string? hex, double opacity) =>
        Skalda.Core.Theming.Rgb.TryParse(hex, out var rgb)
            ? new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(Math.Round(opacity * 255), 0, 255), rgb.R, rgb.G, rgb.B))
            : new SolidColorBrush(Colors.Transparent);

    public static Brush RemoteStatusBrush(Skalda.Core.P2P.RemoteSectionStatus status) => status switch
    {
        Skalda.Core.P2P.RemoteSectionStatus.Online => ThemeResolver.Brush("SystemFillColorSuccessBrush", ThemeResolver.IsDark),
        Skalda.Core.P2P.RemoteSectionStatus.Reconnecting => ThemeResolver.Brush("SystemFillColorCautionBrush", ThemeResolver.IsDark),
        _ => ThemeResolver.Brush("TextFillColorTertiaryBrush", ThemeResolver.IsDark),
    };

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility VisibleIfText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;
    /// <summary>Slider read-outs ("45 %", "120°") in the interface culture.</summary>
    public static string Percent(double value) => string.Format(L.Service.Culture, "{0:0} %", value);
    public static string Degrees(double value) => string.Format(L.Service.Culture, "{0:0}°", value);
    public static InfoBarSeverity NoticeSeverity(bool isInfo) => isInfo ? InfoBarSeverity.Success : InfoBarSeverity.Warning;

    /// <summary>The sidebar column is empty when it is collapsed or floats over the content (compact layout).</summary>
    public static GridLength SidebarColumn(double width, bool open, Skalda.ViewModels.Layout.LayoutMetrics m) =>
        new(open && !m.SidebarOverlay ? Math.Min(width, m.MaxSidebarWidth) : MainWindow.RailWidth); // closed: the rail
    public static bool IsSidebarOverlay(Skalda.ViewModels.Layout.LayoutMetrics m) => m.SidebarOverlay;
    public static Thickness PagePadding(Skalda.ViewModels.Layout.LayoutMetrics m) => new(m.PagePadding, 16, m.PagePadding, 64);

    /// <summary>
    /// The editor reaches left into the page padding so the block gutter (+ and drag handle) hangs outside the text column,
    /// but never further than the padding: on narrow windows the gutter takes part of the content width instead of
    /// leaving the window.
    /// </summary>
    public static Thickness EditorMargin(Skalda.ViewModels.Layout.LayoutMetrics m) =>
        new(-Math.Min(Skalda.UI.WinUI.Views.BlockView.GutterColumnWidth, m.PagePadding), 0, 0, 0);

    public static FontFamily Font(string font) => (FontFamily)Application.Current.Resources[font switch
    {
        "serif" => "SkaldaSerifFont",
        "mono" => "SkaldaMonoFont",
        _ => "SkaldaSansFont",
    }];

    public static double TitleSize(bool small) => small ? 32 : 40;
    public static double BodySize(double size, bool small) => small ? size * 0.875 : size;
    /// <summary>Text pages are 900 px wide unless "full width"; full-page databases always use the full width.</summary>
    public static double ContentMaxWidth(bool fullWidth, bool isDatabase, Skalda.ViewModels.Layout.LayoutMetrics m) => fullWidth || isDatabase ? double.PositiveInfinity : m.MaxTextWidth;
    public static Thickness Indent(double left) => new(left, 2, 0, 2);
    public static string FavoriteText(bool isFavorite) => isFavorite ? L.T("shell.removeFavorite") : L.T("shell.addFavorite");
    public static Windows.UI.Text.FontWeight HeadingWeight(bool heading) => heading ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    // ---- gradient theme previews
    private static SolidColorBrush Solid(Skalda.Core.Theming.Rgb c) => new(Color.FromArgb(255, c.R, c.G, c.B));
    public static Brush PaletteText(Skalda.Core.Theming.ThemePalette p) => Solid(p.Text);
    public static Brush PaletteSecondary(Skalda.Core.Theming.ThemePalette p) => Solid(p.TextSecondary);
    public static Brush PaletteAccent(Skalda.Core.Theming.ThemePalette p) => Solid(p.Accent);
    public static Brush PaletteOnAccent(Skalda.Core.Theming.ThemePalette p) => Solid(p.OnAccent);

    /// <summary>The generated gradient of a palette (many stops, so the blend stays perceptual).</summary>
    public static Brush PaletteGradient(Skalda.Core.Theming.ThemePalette p)
    {
        var (x0, y0, x1, y1) = Skalda.Core.Theming.GradientEngine.Endpoints(p.AngleDegrees);
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(x0, y0), EndPoint = new Windows.Foundation.Point(x1, y1) };
        foreach (var (offset, c) in p.Sample(9)) brush.GradientStops.Add(new GradientStop { Offset = offset, Color = Color.FromArgb(255, c.R, c.G, c.B) });
        return brush;
    }

    /// <summary>A small swatch of a theme's picked colors (not lightness-mapped).</summary>
    public static Brush ColorsGradient(IList<string> hex)
    {
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        var colors = hex.Select(h => Skalda.Core.Theming.Rgb.TryParse(h, out var c) ? c : new Skalda.Core.Theming.Rgb(128, 128, 128)).ToList();
        if (colors.Count == 0) colors.Add(new Skalda.Core.Theming.Rgb(128, 128, 128));
        for (var i = 0; i < colors.Count; i++)
            brush.GradientStops.Add(new GradientStop { Offset = colors.Count == 1 ? 0 : (double)i / (colors.Count - 1), Color = Color.FromArgb(255, colors[i].R, colors[i].G, colors[i].B) });
        if (colors.Count == 1) brush.GradientStops.Add(new GradientStop { Offset = 1, Color = Color.FromArgb(255, colors[0].R, colors[0].G, colors[0].B) });
        return brush;
    }

    public static bool IsTheme(string current, string theme) => current == theme;
    public static bool IsFont(string current, string font) => current == font;
    /// <summary>True when <paramref name="current"/> is <paramref name="value"/> (radio menu items).</summary>
    public static bool Is(string? current, string value) => current == value;
    /// <summary>Extra room above a heading (its top margin; see <c>HeadingSpacing</c>).</summary>
    public static Thickness TopGap(double gap) => new(0, gap, 0, 0);
    /// <summary>The chevron of a fold-out list: down when open, right when folded.</summary>
    public static string ChevronName(bool expanded) => expanded ? "chevron-down" : "chevron-right";
    /// <summary>Vector geometry of a fold-out chevron for single-step x:Bind.</summary>
    public static Geometry ChevronIcon(bool expanded) => Icons.Geometry(expanded ? "chevron-down" : "chevron-right");

    /// <summary>The page icon overlaps the lower edge of the cover by half its height (Notion layout).</summary>
    /// <summary>The page surface: the page colour adapted to the theme, or the theme's own page colour.</summary>
    public static Brush PageBackground(Skalda.Core.Theming.PagePalette? palette) =>
        palette is null ? PageSurface.ThemeBrush("SkaldaPageBackground", PageSurface.IsDark) : new SolidColorBrush(ToColor(palette.Background));

    /// <summary>Text on a coloured page (null: the theme's text colour).</summary>
    public static Brush PageText(Skalda.Core.Theming.PagePalette? palette) =>
        palette is null ? PageSurface.ThemeBrush("TextFillColorPrimaryBrush", PageSurface.IsDark) : new SolidColorBrush(ToColor(palette.Text));

    /// <summary>The thin accent strip of a coloured page's tab (transparent without a colour).</summary>
    public static Brush TabStrip(Skalda.Core.Theming.PagePalette? palette) =>
        palette is null ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : new SolidColorBrush(ToColor(palette.Strip));

    public static Visibility VisibleIfPalette(Skalda.Core.Theming.PagePalette? palette) => palette is null ? Visibility.Collapsed : Visibility.Visible;

    // ---- sidebar: clean active-only tactile pill & quiet nested guide line (no false folder cards)

    public static Visibility VisibleIfNested(int depth) => depth > 0 ? Visibility.Visible : Visibility.Collapsed;

    public static Brush ActiveTreeRowBackground(bool isActive)
    {
        if (!isActive) return new SolidColorBrush(Colors.Transparent);
        var dark = PageSurface.IsDark;
        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        var bg = dark ? ladder.ElevatedCard : ladder.ElevatedCard;
        return new SolidColorBrush(Color.FromArgb(dark ? (byte)238 : (byte)242, bg.R, bg.G, bg.B));
    }

    public static Brush ActiveTreeRowBorder(bool isActive) =>
        isActive ? PageSurface.ThemeBrush("SkaldaPlateStroke", PageSurface.IsDark) : new SolidColorBrush(Colors.Transparent);

    public static Thickness ActiveTreeRowBorderThickness(bool isActive) =>
        isActive ? new Thickness(1) : new Thickness(0);

    public static Brush CollapsedRailTileBackground(bool isActive, bool hasActiveDescendant)
    {
        var dark = PageSurface.IsDark;
        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        if (isActive)
            return new SolidColorBrush(Color.FromArgb(dark ? (byte)242 : (byte)246, ladder.ElevatedCard.R, ladder.ElevatedCard.G, ladder.ElevatedCard.B));
        if (hasActiveDescendant)
            return new SolidColorBrush(Color.FromArgb(dark ? (byte)135 : (byte)145, ladder.ElevatedCard.R, ladder.ElevatedCard.G, ladder.ElevatedCard.B));
        return new SolidColorBrush(Colors.Transparent);
    }

    public static Brush CollapsedRailTileBorder(bool isActive, bool hasActiveDescendant) =>
        (isActive || hasActiveDescendant) ? PageSurface.ThemeBrush("SkaldaPlateStroke", PageSurface.IsDark) : new SolidColorBrush(Colors.Transparent);

    public static Visibility VisibleIfAnyActive(bool isActive, bool hasActiveDescendant) =>
        (isActive || hasActiveDescendant) ? Visibility.Visible : Visibility.Collapsed;

    public static Brush GroupBrush(TreeGroupPosition p) =>
        p == TreeGroupPosition.None ? PageSurface.ThemeBrush("TreeViewItemBackground", PageSurface.IsDark) : PageSurface.ThemeBrush("SkaldaPlateFill", PageSurface.IsDark);

    public static Brush GroupStroke(TreeGroupPosition p) =>
        p == TreeGroupPosition.None ? new SolidColorBrush(Colors.Transparent) : PageSurface.ThemeBrush("SkaldaPlateStroke", PageSurface.IsDark);

    /// <summary>The plate's 1 DIP border: sides on every row, the top edge on the first row, the bottom edge on the last.</summary>
    public static Thickness GroupBorder(TreeGroupPosition p) => p switch
    {
        TreeGroupPosition.Top => new Thickness(1, 1, 1, 0),
        TreeGroupPosition.Middle => new Thickness(1, 0, 1, 0),
        TreeGroupPosition.Bottom => new Thickness(1, 0, 1, 1),
        _ => new Thickness(0),
    };

    public static CornerRadius GroupCorners(TreeGroupPosition p) => p switch
    {
        TreeGroupPosition.Top => new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, 0, 0),
        TreeGroupPosition.Middle => new CornerRadius(0),
        TreeGroupPosition.Bottom => new CornerRadius(0, 0, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius),
        _ => new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellInnerCornerRadius),
    };

    /// <summary>Balanced section spacing (8–10 DIP between expanded groups, 2 DIP between standalone root rows, touching inside a branch).</summary>
    public static Thickness GroupMargin(TreeGroupPosition p) => p switch
    {
        TreeGroupPosition.Top => new Thickness(0, 5, 0, 0),
        TreeGroupPosition.Bottom => new Thickness(0, 0, 0, 5),
        TreeGroupPosition.Middle => new Thickness(0),
        _ => new Thickness(0, 1, 0, 1),
    };

    /// <summary>The sidebar toggle: a window outline with the side panel on the left, filled while the sidebar is open.</summary>
    public static Geometry SidebarIcon(bool open) => (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), open
        ? "M3,2 H13 A2,2 0 0 1 15,4 V12 A2,2 0 0 1 13,14 H3 A2,2 0 0 1 1,12 V4 A2,2 0 0 1 3,2 Z M6.6,3.25 V12.75 H13 A0.75,0.75 0 0 0 13.75,12 V4 A0.75,0.75 0 0 0 13,3.25 Z"
        : "M3,2 H13 A2,2 0 0 1 15,4 V12 A2,2 0 0 1 13,14 H3 A2,2 0 0 1 1,12 V4 A2,2 0 0 1 3,2 Z M3,3.25 A0.75,0.75 0 0 0 2.25,4 V12 A0.75,0.75 0 0 0 3,12.75 H5.4 V3.25 Z M6.6,3.25 V12.75 H13 A0.75,0.75 0 0 0 13.75,12 V4 A0.75,0.75 0 0 0 13,3.25 Z");

    /// <summary>A named outline icon for <c>PathIcon.Data</c>.</summary>
    public static Geometry Icon(string name) => Icons.Geometry(name);

    /// <summary>The outline icon for a Segoe Fluent glyph that a view model still exposes.</summary>
    public static Geometry IconFromGlyph(string glyph) => Icons.Geometry(Icons.NameOf(glyph) ?? "dot");

    /// <summary>Six grip dots (2×3) for the drag handles.</summary>
    public const string GripDotsData =
        "M4.4,3.5 A1.6,1.6 0 1 0 7.6,3.5 A1.6,1.6 0 1 0 4.4,3.5 Z M8.4,3.5 A1.6,1.6 0 1 0 11.6,3.5 A1.6,1.6 0 1 0 8.4,3.5 Z " +
        "M4.4,8 A1.6,1.6 0 1 0 7.6,8 A1.6,1.6 0 1 0 4.4,8 Z M8.4,8 A1.6,1.6 0 1 0 11.6,8 A1.6,1.6 0 1 0 8.4,8 Z " +
        "M4.4,12.5 A1.6,1.6 0 1 0 7.6,12.5 A1.6,1.6 0 1 0 4.4,12.5 Z M8.4,12.5 A1.6,1.6 0 1 0 11.6,12.5 A1.6,1.6 0 1 0 8.4,12.5 Z";

    public static PathIcon GripIcon() => new()
    {
        Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), GripDotsData),
    };

    /// <summary>The content sheet has rounded top corners where it rises over a cover, and rounded bottom corners matching ShellCornerRadius.</summary>
    public static CornerRadius SheetCorners(bool hasCover) =>
        hasCover
            ? new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius)
            : new CornerRadius(0, 0, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);

    private static Windows.UI.Color ToColor(Skalda.Core.Theming.Rgb c) => Windows.UI.Color.FromArgb(255, c.R, c.G, c.B);

    public static Thickness IconMargin(bool hasCover) => hasCover ? new Thickness(-4, -78, 0, 4) : new Thickness(-4, 0, 0, 4);
    public static Thickness IconMarginForPage(bool hasCover, bool isRemote) => (hasCover && !isRemote) ? new Thickness(-4, -78, 0, 4) : new Thickness(-4, 0, 0, 4);

    /// <summary>The cover background for gradients, colors and patterns; an image cover is drawn by an Image (it can be repositioned).</summary>
    public static Brush CoverBackground(string? cover, string? imagePath) =>
        imagePath is not null && File.Exists(imagePath) ? new SolidColorBrush(Colors.Transparent) : CoverBrush(cover);

    private static readonly Dictionary<string, Brush> ConceptACoverFullBrushes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Brush> ConceptACoverThumbBrushes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Renders and caches a Concept A procedural art cover (crisp 2560×440 for wide 3440px banners/tabs, or 240×124 for spacious picker swatches).</summary>
    public static Brush ConceptACoverBrush(string idOrSlug, bool thumbnail = false)
    {
        var def = Skalda.Core.Theming.ConceptACovers.ResolveOrFallback(idOrSlug)
            ?? Skalda.Core.Theming.ConceptACovers.All[0];
        var cache = thumbnail ? ConceptACoverThumbBrushes : ConceptACoverFullBrushes;
        if (cache.TryGetValue(def.Slug, out var cached)) return cached;
        var (w, h) = thumbnail ? (240, 124) : (2560, 440);
        var bmp = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(w, h);
        var pixels = Skalda.Core.Theming.ConceptACovers.Render(def, w, h);
        using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bmp.PixelBuffer))
            stream.Write(pixels, 0, pixels.Length);
        bmp.Invalidate();
        var brush = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
        cache[def.Slug] = brush;
        return brush;
    }

    private static readonly Dictionary<string, Color> BlockColors = new()
    {
        ["gray"] = Color.FromArgb(255, 120, 119, 116), ["brown"] = Color.FromArgb(255, 159, 107, 83), ["orange"] = Color.FromArgb(255, 217, 115, 13),
        ["yellow"] = Color.FromArgb(255, 203, 145, 47), ["green"] = Color.FromArgb(255, 68, 131, 97), ["blue"] = Color.FromArgb(255, 51, 126, 169),
        ["purple"] = Color.FromArgb(255, 144, 101, 176), ["pink"] = Color.FromArgb(255, 193, 76, 138), ["red"] = Color.FromArgb(255, 212, 76, 71),
    };

    /// <summary>Text brush for a Notion block color ("red" or "#RRGGBB"), adapted via OKLCH for >= 4.5:1 against the active page surface.</summary>
    public static Brush? BlockForeground(string color) =>
        BlockForeground(color, new Skalda.Core.Theming.Rgb(PageSurface.Active.Color.R, PageSurface.Active.Color.G, PageSurface.Active.Color.B));

    /// <summary>OKLCH hue-locked WCAG-AA adapted foreground brush against <paramref name="effectiveBackground"/>.</summary>
    public static Brush? BlockForeground(string color, Skalda.Core.Theming.Rgb effectiveBackground)
    {
        var rgb = TryBlockSeedRgb(color);
        if (rgb is null) return null;
        var adapted = Skalda.Core.Theming.AdaptiveContrastEngine.AdaptAccentForContrast(rgb.Value, effectiveBackground, Skalda.Core.Theming.Wcag.AaNormalText);
        return new SolidColorBrush(Color.FromArgb(255, adapted.R, adapted.G, adapted.B));
    }

    /// <summary>Computes the composited effective background of a block (for callouts or tinted block backgrounds).</summary>
    public static Skalda.Core.Theming.Rgb BlockEffectiveBackground(string color, Skalda.Core.Theming.Rgb pageSurface)
    {
        if (color.EndsWith("_background", StringComparison.Ordinal) && BlockColors.TryGetValue(color[..^11], out var c))
            return Skalda.Core.Theming.AdaptiveContrastEngine.ComputeEffectiveBackground(pageSurface, (new Skalda.Core.Theming.Rgb(c.R, c.G, c.B), 48.0 / 255.0));
        return pageSurface;
    }

    private static Skalda.Core.Theming.Rgb? TryBlockSeedRgb(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        if (BlockColors.TryGetValue(color, out var c)) return new Skalda.Core.Theming.Rgb(c.R, c.G, c.B);
        return Skalda.Core.Theming.Rgb.TryParse(color, out var hex) ? hex : null;
    }

    /// <summary>Background for "red_background" etc. (translucent so it works in both themes), or the selection highlight.</summary>
    public static Brush BlockBackground(string color, bool selected)
    {
        if (selected) return ThemeResolver.Brush("AccentFillColorSelectedTextBackgroundBrush", ThemeResolver.IsDark) is SolidColorBrush s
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
        if (cover is not null && Skalda.Core.Theming.ConceptACovers.ResolveOrFallback(cover) is { } def)
            return ConceptACoverBrush(def.Id, thumbnail: false);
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
