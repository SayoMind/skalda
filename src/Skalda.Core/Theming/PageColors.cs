namespace Skalda.Core.Theming;

/// <summary>
/// A page colour adapted to one theme in OKLCH: the page background, its inks, inactive tab spine &amp; hover,
/// elevated card/banner surface, recessed code well, border tint, and accent strip — so every element on a
/// colored paper inherits the sheet's OKLCH hue with zero muddy neutral gray boxes.
/// </summary>
public sealed record PagePalette(
    Rgb Background,
    Rgb Text,
    Rgb SecondaryText,
    Rgb InactiveTab,
    Rgb Strip,
    Rgb InactiveTabHover,
    Rgb ElevatedCard,
    Rgb CodeWell,
    Rgb BorderTint);

/// <summary>A named page colour of the palette (the key is stored; the name is translated in the UI).</summary>
public sealed record PageColorPreset(string Key, Rgb Seed);

/// <summary>
/// Page backgrounds for Concept A ("Warm Tactile Paper &amp; Index Stack").
/// A page stores a preset key (<c>cream</c>, <c>sage</c>…) or any <c>#RRGGBB</c>; the colour is adapted in OKLCH:
/// its hue is preserved while lightness and chroma map cleanly onto warm cotton paper in Light mode and deep matte
/// stationery in Dark mode, with WCAG AAA primary ink (&gt;= 7:1) and WCAG AA secondary ink (&gt;= 4.5:1).
/// </summary>
public static class PageColors
{
    public const string Default = "default";

    public static readonly IReadOnlyList<PageColorPreset> Presets =
    [
        new("cream", Rgb.Parse("#F3E3C3")),     // warm parchment
        new("sand", Rgb.Parse("#D9C2A0")),
        new("peach", Rgb.Parse("#F4B89A")),     // terracotta clay
        new("rose", Rgb.Parse("#D8A0A8")),      // dusty rose
        new("lavender", Rgb.Parse("#B9A8E0")),
        new("sky", Rgb.Parse("#9CC8EE")),       // nordic mist
        new("ocean", Rgb.Parse("#7FB7C2")),     // deep fjord
        new("mint", Rgb.Parse("#A8DCC4")),
        new("sage", Rgb.Parse("#B4C7A4")),
        new("lemon", Rgb.Parse("#EEE29A")),     // warm amber
        new("graphite", Rgb.Parse("#8A8D92")),
    ];

    /// <summary>A preset key or <c>#RRGGBB</c>; null for the default (no colour, unknown keys, bad hex).</summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == Default) return null;
        var v = value.Trim();
        if (Presets.Any(p => p.Key == v)) return v;
        return Rgb.TryParse(v, out var rgb) ? rgb.Hex : null;
    }

    public static Rgb? Seed(string? value)
    {
        var v = Normalize(value);
        if (v is null) return null;
        return Presets.FirstOrDefault(p => p.Key == v)?.Seed ?? Rgb.Parse(v);
    }

    /// <summary>The Concept A default paper palette when no custom page background is set.</summary>
    public static PagePalette DefaultPalette(bool dark)
    {
        var s = ConceptATokens.ForTheme(dark);
        var accent = dark ? ConceptATokens.DefaultAccent.DarkFill : ConceptATokens.DefaultAccent.LightFill;
        return new PagePalette(
            s.Sheet, s.InkPrimary, s.InkSecondary, s.InactiveTabSpine, accent,
            s.InactiveTabHover, s.ElevatedCard, s.RecessedWell, s.BorderBase);
    }

    /// <summary>The colours of a page background for the light or dark theme, or null for the theme's own page colour.</summary>
    public static PagePalette? Adapt(string? value, bool dark)
    {
        if (Seed(value) is not { } seed) return null;
        var o = ColorSpace.ToOklch(seed);
        var neutral = o.C < 0.02; // graphite and greys stay neutral
        Rgb bg, inactive, inactiveHover, elevatedCard, codeWell, strip, text, secondary, borderTint;
        if (!dark)
        {
            var baseC = neutral ? 0.008 : Math.Min(o.C * 0.42, 0.028);
            bg = ColorSpace.ToRgb(new Oklch(neutral ? 0.946 : 0.966, baseC, o.H));
            inactive = ColorSpace.ToRgb(new Oklch(neutral ? 0.910 : 0.932, Math.Min(baseC * 1.12, 0.036), o.H));
            inactiveHover = ColorSpace.ToRgb(new Oklch(neutral ? 0.928 : 0.948, Math.Min(baseC * 1.06, 0.033), o.H));
            elevatedCard = ColorSpace.ToRgb(new Oklch(neutral ? 0.916 : 0.936, Math.Min(baseC * 1.12, 0.035), o.H));
            codeWell = ColorSpace.ToRgb(new Oklch(neutral ? 0.898 : 0.918, Math.Min(baseC * 1.10, 0.034), o.H));
            strip = ColorSpace.ToRgb(new Oklch(0.56, neutral ? 0.015 : Math.Clamp(o.C * 1.35, 0.06, 0.145), o.H));
            text = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.225, Math.Min(baseC * 0.65, 0.016), o.H)), [bg], towardDark: true, minRatio: 7);
            secondary = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.465, Math.Min(baseC * 0.75, 0.018), o.H)), [bg], towardDark: true);
            borderTint = ColorSpace.ToRgb(new Oklch(0.28, Math.Min(baseC * 1.2, 0.026), o.H));
        }
        else
        {
            var baseC = neutral ? 0.010 : Math.Min(o.C * 0.50, 0.052);
            bg = ColorSpace.ToRgb(new Oklch(neutral ? 0.265 : 0.295, baseC, o.H));
            inactive = ColorSpace.ToRgb(new Oklch(neutral ? 0.215 : 0.238, baseC * 0.92, o.H));
            inactiveHover = ColorSpace.ToRgb(new Oklch(neutral ? 0.240 : 0.264, baseC * 0.96, o.H));
            elevatedCard = ColorSpace.ToRgb(new Oklch(neutral ? 0.302 : 0.332, Math.Min(baseC * 1.08, 0.058), o.H));
            codeWell = ColorSpace.ToRgb(new Oklch(neutral ? 0.205 : 0.228, baseC * 0.90, o.H));
            strip = ColorSpace.ToRgb(new Oklch(0.70, neutral ? 0.015 : Math.Clamp(o.C * 1.2, 0.06, 0.13), o.H));
            text = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.922, Math.Min(baseC * 0.35, 0.014), o.H)), [bg], towardDark: false, minRatio: 7);
            secondary = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.735, Math.Min(baseC * 0.45, 0.018), o.H)), [bg], towardDark: false);
            borderTint = ColorSpace.ToRgb(new Oklch(0.92, Math.Min(baseC * 0.55, 0.020), o.H));
        }
        return new PagePalette(bg, text, secondary, inactive, strip, inactiveHover, elevatedCard, codeWell, borderTint);
    }
}
