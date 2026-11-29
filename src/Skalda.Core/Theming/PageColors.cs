namespace Skalda.Core.Theming;

/// <summary>A page colour adapted to one theme: the page background, its text, the inactive-tab tint and the tab accent strip.</summary>
public sealed record PagePalette(Rgb Background, Rgb Text, Rgb SecondaryText, Rgb InactiveTab, Rgb Strip);

/// <summary>A named page colour of the palette (the key is stored; the name is translated in the UI).</summary>
public sealed record PageColorPreset(string Key, Rgb Seed);

/// <summary>
/// Page backgrounds. A page stores a preset key (<c>cream</c>, <c>sage</c>…) or any <c>#RRGGBB</c>; the colour is never used
/// as is but adapted in OKLCH: its hue (and a little of its chroma) is kept and the lightness is set for the theme — a soft
/// pastel in the light theme, a deep muted tone of the same hue in the dark theme — so text always reads at WCAG AA
/// (4.5:1) or better. The same adaptation tints the page's tabs.
/// </summary>
public static class PageColors
{
    public const string Default = "default";

    public static readonly IReadOnlyList<PageColorPreset> Presets =
    [
        new("cream", Rgb.Parse("#F3E3C3")),     // warm paper
        new("sand", Rgb.Parse("#D9C2A0")),
        new("peach", Rgb.Parse("#F4B89A")),
        new("rose", Rgb.Parse("#D8A0A8")),      // dusty rose
        new("lavender", Rgb.Parse("#B9A8E0")),
        new("sky", Rgb.Parse("#9CC8EE")),
        new("ocean", Rgb.Parse("#7FB7C2")),
        new("mint", Rgb.Parse("#A8DCC4")),
        new("sage", Rgb.Parse("#B4C7A4")),
        new("lemon", Rgb.Parse("#EEE29A")),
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

    /// <summary>The colours of a page background for the light or dark theme, or null for the theme's own page colour.</summary>
    public static PagePalette? Adapt(string? value, bool dark)
    {
        if (Seed(value) is not { } seed) return null;
        var o = ColorSpace.ToOklch(seed);
        var neutral = o.C < 0.02; // graphite and greys stay grey
        Rgb bg, inactive, strip, text, secondary;
        if (!dark)
        {
            bg = ColorSpace.ToRgb(new Oklch(neutral ? 0.935 : 0.962, Math.Min(o.C * 0.45, 0.04), o.H));
            inactive = ColorSpace.ToRgb(new Oklch(neutral ? 0.905 : 0.93, Math.Min(o.C * 0.6, 0.05), o.H));
            strip = ColorSpace.ToRgb(new Oklch(0.62, neutral ? 0.01 : Math.Clamp(o.C * 1.4, 0.06, 0.15), o.H));
            text = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.22, Math.Min(o.C * 0.3, 0.02), o.H)), [bg], towardDark: true, minRatio: 7);
            secondary = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.42, Math.Min(o.C * 0.3, 0.02), o.H)), [bg], towardDark: true);
        }
        else
        {
            bg = ColorSpace.ToRgb(new Oklch(neutral ? 0.265 : 0.305, Math.Min(o.C * 0.52, 0.058), o.H));
            inactive = ColorSpace.ToRgb(new Oklch(neutral ? 0.30 : 0.335, Math.Min(o.C * 0.62, 0.068), o.H));
            strip = ColorSpace.ToRgb(new Oklch(0.72, neutral ? 0.01 : Math.Clamp(o.C * 1.2, 0.06, 0.13), o.H));
            text = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.95, Math.Min(o.C * 0.2, 0.015), o.H)), [bg], towardDark: false, minRatio: 7);
            secondary = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(0.78, Math.Min(o.C * 0.2, 0.015), o.H)), [bg], towardDark: false);
        }
        return new PagePalette(bg, text, secondary, inactive, strip);
    }
}
