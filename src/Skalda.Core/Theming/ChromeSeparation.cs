namespace Skalda.Core.Theming;

/// <summary>The colours of the window chrome next to the raised sheet: the strip behind the tabs and the sidebar.</summary>
/// <param name="Chrome">What the title bar, sidebar and gaps around the sheet are painted with.</param>
/// <param name="InactiveTab">The body of a tab that is not selected (a hair away from <paramref name="Chrome"/>, never close to the sheet).</param>
/// <param name="InactiveTabHover">The same tab under the pointer.</param>
public sealed record ChromePalette(Rgb Chrome, Rgb InactiveTab, Rgb InactiveTabHover);

/// <summary>
/// Tabs and the sheet are told apart by colour alone (no divider lines), so the colour of the chrome must stay measurably away from
/// the colour of the page, even when the user picks a pure black page in the dark theme or a pure white one in the light theme.
/// The distance is measured as the difference of OKLCH lightness (<c>ΔL</c>); <see cref="MinDeltaL"/> (5 %) is the guaranteed floor.
/// </summary>
public static class ChromeSeparation
{
    /// <summary>The guaranteed minimum lightness difference between the chrome / inactive tabs and the active sheet (5 %).</summary>
    public const double MinDeltaL = 0.05;

    /// <summary>The lightness difference (always positive) between two colours.</summary>
    public static double DeltaL(Rgb a, Rgb b) => Math.Abs(ColorSpace.ToOklch(a).L - ColorSpace.ToOklch(b).L);

    /// <summary>
    /// Returns <paramref name="chrome"/> unchanged when it is already at least <paramref name="minDelta"/> away from the page in
    /// lightness; otherwise moves its lightness (hue and chroma kept) away from the page: lighter in the dark theme, darker in
    /// the light theme — or the other way round when that direction has no room left (a white page in a dark theme).
    /// </summary>
    public static Rgb Separate(Rgb chrome, Rgb page, bool dark, double minDelta = MinDeltaL)
    {
        if (DeltaL(chrome, page) >= minDelta) return chrome;
        var c = ColorSpace.ToOklch(chrome);
        var p = ColorSpace.ToOklch(page);
        var up = dark;
        var target = up ? p.L + minDelta : p.L - minDelta;
        if (target is > 0.985 or < 0.015) { up = !up; target = up ? p.L + minDelta : p.L - minDelta; }
        target = Math.Clamp(target, 0.0, 1.0);
        // gamut mapping can eat a little lightness: nudge until the measured distance holds
        for (var i = 0; i < 40; i++)
        {
            var rgb = ColorSpace.ToRgb(new Oklch(target, c.C, c.H));
            if (DeltaL(rgb, page) >= minDelta) return rgb;
            target = Math.Clamp(up ? target + 0.005 : target - 0.005, 0.0, 1.0);
        }
        return ColorSpace.ToRgb(new Oklch(target, c.C, c.H));
    }

    /// <summary>
    /// Chrome, inactive tab and hover colours for a page background. The inactive tab sits <c>ΔL</c> = 2 % beside the chrome,
    /// away from the page, so it reads as a tab body yet stays far from the sheet.
    /// </summary>
    public static ChromePalette Compute(Rgb baseChrome, Rgb page, bool dark, double minDelta = MinDeltaL)
    {
        var chrome = Separate(baseChrome, page, dark, minDelta);
        var c = ColorSpace.ToOklch(chrome);
        var p = ColorSpace.ToOklch(page);
        var away = c.L >= p.L ? 1.0 : -1.0; // the direction that increases the distance to the page
        Rgb Shift(double dl)
        {
            var l = Math.Clamp(c.L + away * dl, 0.0, 1.0);
            return ColorSpace.ToRgb(new Oklch(l, c.C, c.H));
        }
        var tab = Shift(0.02);
        var hover = Shift(0.045);
        // clamped at an extreme (pure white/black chrome): fall back to the other side, still away from the page by ≥ minDelta
        if (DeltaL(tab, page) < minDelta) tab = chrome;
        if (DeltaL(hover, page) < minDelta) hover = chrome;
        return new ChromePalette(chrome, tab, hover);
    }
}
