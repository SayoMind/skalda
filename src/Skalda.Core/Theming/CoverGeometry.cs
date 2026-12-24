namespace Skalda.Core.Theming;

/// <summary>An axis-aligned rectangle in DIPs.</summary>
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>
/// Where a page's cover lies, so the active tab can show exactly the piece of it that would be there if the cover went on upwards:
/// the tab and the page's top read as one continuous surface (same gradient, same picture, no seam).
/// <para>
/// Coordinates are the page's own (0, 0 = the top-left of the sheet, under the active tab). The cover box is the page's top area
/// (<c>width × height</c>, from y = 0, under the page's top bar); the <i>virtual</i> cover goes on above it by <c>reach</c> DIPs (the
/// tab's height), and pictures are laid out over that taller box, so the piece under the tab exists.
/// </para>
/// </summary>
public static class CoverGeometry
{
    /// <summary>
    /// Single-source-of-truth outer and inter-zone shell gap (DIP), matching the distance from the window's
    /// bottom/right edges to ContentSheet. Every chrome inset, top/bottom title-plate gap, and sidebar spacing
    /// aligns to this value.
    /// </summary>
    public const double ShellOuterGap = 8;

    /// <summary>Unified outer corner radius (DIP) across tab spines, ContentSheet, covers, and shell button plates.</summary>
    public const double ShellCornerRadius = 10;

    /// <summary>Uniform inner padding (DIP) of shell button plates (SidebarTogglePlate, FooterCard, TitleRightPlate, PageActionsPlate).</summary>
    public const double ShellPlatePadding = 4;

    /// <summary>Strictly concentric inner corner radius (DIP) for buttons/avatars inside shell plates: max(4, ShellCornerRadius - ShellPlatePadding) = 6 DIP.</summary>
    public const double ShellInnerCornerRadius = 6;

    /// <summary>Concentric inner corner radius rule: <c>max(4, outerRadius - padding)</c>.</summary>
    public static double ConcentricInnerRadius(double outerRadius, double padding) =>
        Math.Max(4.0, outerRadius - padding);

    /// <summary>Height of the top shell plates (4 + 36 + 4 DIP) and single-row footer plate.</summary>
    public const double TitleBarPlateHeight = 44;

    /// <summary>Total height of the title strip: top ShellOuterGap + plate height + bottom ShellOuterGap (8 + 44 + 8 = 60 DIP).</summary>
    public const double TitleBarHeight = ShellOuterGap + TitleBarPlateHeight + ShellOuterGap;

    /// <summary>Width of a single-button header/page plate (4 + 36 + 4 DIP).</summary>
    public const double SidebarPlateWidth = 44;

    /// <summary>Width of the permanent vertical LeftActivityRail (6 + 36 + 6 = 48 DIP).</summary>
    public const double ActivityRailWidth = 48;

    /// <summary>Inner padding of LeftActivityRail (6 DIP around 36×36 DIP slots).</summary>
    public const double ActivityRailPadding = 6;

    /// <summary>Width of the collapsed left rail column (ShellOuterGap + ActivityRailWidth = 56 DIP), keeping 8 DIP on both sides via the 8 DIP splitter gap.</summary>
    public const double CollapsedRailWidth = ShellOuterGap + ActivityRailWidth;

    /// <summary>The height of a tab: the virtual cover reaches this far above the page (60 − 8 = 52 DIP).</summary>
    public const double TabReach = TitleBarHeight - ShellOuterGap;

    /// <summary>
    /// A picture (<paramref name="imageWidth"/> × <paramref name="imageHeight"/>) laid out like CSS <c>cover</c> over the virtual box
    /// (x 0..width, y −reach..height): scaled to fill it, centred horizontally, and moved vertically by <paramref name="offset"/>
    /// (0 shows its top, 1 its bottom, 0.5 its middle). The result is the picture's rectangle in page coordinates.
    /// </summary>
    public static Box ImageRect(double width, double height, double reach, double imageWidth, double imageHeight, double offset)
    {
        if (width <= 0 || height + reach <= 0 || imageWidth <= 0 || imageHeight <= 0) return new Box(0, -reach, Math.Max(0, width), Math.Max(0, height + reach));
        var boxH = height + reach;
        var scale = Math.Max(width / imageWidth, boxH / imageHeight);
        var w = imageWidth * scale;
        var h = imageHeight * scale;
        var overflow = Math.Max(0, h - boxH);
        return new Box((width - w) / 2, -reach - overflow * Math.Clamp(offset, 0, 1), w, h);
    }

    /// <summary>
    /// The two end points of the cover gradient (relative 0,0 → 1,1 over the virtual box) in absolute page coordinates; a tab shows the
    /// same gradient by shifting them by its own position.
    /// </summary>
    public static (double X0, double Y0, double X1, double Y1) GradientLine(double width, double height, double reach) =>
        (0, -reach, Math.Max(1, width), Math.Max(1, height));

    /// <summary>Moves a rectangle in page coordinates into the coordinates of an element whose top-left is at <paramref name="origin"/>.</summary>
    public static Box Into(Box rect, (double X, double Y) origin) => rect with { X = rect.X - origin.X, Y = rect.Y - origin.Y };

    /// <summary>
    /// The colour of a linear gradient from <paramref name="a"/> (at <c>p0</c>) to <paramref name="b"/> (at <c>p1</c>) at point
    /// (<paramref name="x"/>, <paramref name="y"/>), clamped beyond the ends (the "pad" spread every XAML gradient uses).
    /// </summary>
    public static Rgb GradientAt(Rgb a, Rgb b, (double X0, double Y0, double X1, double Y1) line, double x, double y)
    {
        var dx = line.X1 - line.X0;
        var dy = line.Y1 - line.Y0;
        var len2 = dx * dx + dy * dy;
        var t = len2 <= 0 ? 0 : Math.Clamp(((x - line.X0) * dx + (y - line.Y0) * dy) / len2, 0, 1);
        static byte Mix(byte p, byte q, double t) => (byte)Math.Round(p + (q - p) * t);
        return new Rgb(Mix(a.R, b.R, t), Mix(a.G, b.G, t), Mix(a.B, b.B, t));
    }
}

/// <summary>
/// The plates under the page's top bar (breadcrumbs on the left, the page actions on the right): a neutral scrim with a hairline edge.
/// Over a cover the plate is dense enough that its text reads at WCAG AA on any picture, light or dark; without a cover it is the
/// sidebar's quiet plate.
/// </summary>
public static class HeaderPlates
{
    /// <summary>
    /// The plate's opacity over a cover: 88 % in both themes so Concept A warm secondary ink (#B2A89C Dark / #635A52 Light)
    /// always exceeds WCAG AA (>= 4.5:1) even over pure white or pure black photographs.
    /// </summary>
    public static double ScrimOpacity(bool dark) => 0.88;

    /// <summary>The plate's colour: Concept A's warm page surface.</summary>
    public static Rgb ScrimColor(bool dark) => ConceptATokens.ForTheme(dark).Sheet;

    /// <summary>The weakest text drawn on the plate (secondary text: breadcrumbs, icons in their rest state).</summary>
    public static Rgb WeakestText(bool dark) => ConceptATokens.ForTheme(dark).InkSecondary;

    /// <summary>
    /// The lowest contrast of the plate's weakest text over any cover: the scrim composited (sRGB, like the compositor) over pure black,
    /// pure white and mid grey.
    /// </summary>
    public static double WorstContrast(bool dark, double? opacity = null)
    {
        var a = opacity ?? ScrimOpacity(dark);
        var scrim = ScrimColor(dark);
        var text = WeakestText(dark);
        Rgb Over(Rgb under) => new(
            (byte)Math.Round(scrim.R * a + under.R * (1 - a)),
            (byte)Math.Round(scrim.G * a + under.G * (1 - a)),
            (byte)Math.Round(scrim.B * a + under.B * (1 - a)));
        return Wcag.MinContrast(text, [Over(new Rgb(0, 0, 0)), Over(new Rgb(255, 255, 255)), Over(new Rgb(128, 128, 128))]);
    }
}
