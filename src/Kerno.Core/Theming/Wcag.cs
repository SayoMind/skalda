namespace Kerno.Core.Theming;

/// <summary>WCAG 2.x contrast math.</summary>
public static class Wcag
{
    /// <summary>The minimum contrast for normal-size text at level AA.</summary>
    public const double AaNormalText = 4.5;

    public static double RelativeLuminance(Rgb c) =>
        0.2126 * ColorSpace.SrgbToLinear(c.R / 255.0) + 0.7152 * ColorSpace.SrgbToLinear(c.G / 255.0) + 0.0722 * ColorSpace.SrgbToLinear(c.B / 255.0);

    /// <summary>Contrast ratio 1..21 (symmetric).</summary>
    public static double Contrast(Rgb a, Rgb b)
    {
        var la = RelativeLuminance(a);
        var lb = RelativeLuminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>The lowest contrast of <paramref name="foreground"/> against any of the backgrounds.</summary>
    public static double MinContrast(Rgb foreground, IEnumerable<Rgb> backgrounds) =>
        backgrounds.Select(b => Contrast(foreground, b)).DefaultIfEmpty(21).Min();

    /// <summary>
    /// Moves <paramref name="foreground"/> toward black (<paramref name="towardDark"/>) or white, keeping hue and as much chroma as
    /// fits, until it reads at least <paramref name="minRatio"/> on every background. Falls back to pure black or white.
    /// </summary>
    public static Rgb EnsureContrast(Rgb foreground, IReadOnlyCollection<Rgb> backgrounds, bool towardDark, double minRatio = AaNormalText)
    {
        if (MinContrast(foreground, backgrounds) >= minRatio) return foreground;
        var lch = ColorSpace.ToOklch(foreground);
        for (var step = 1; step <= 100; step++)
        {
            var l = towardDark ? lch.L - step * 0.01 : lch.L + step * 0.01;
            if (l is < 0 or > 1) break;
            var candidate = ColorSpace.ToRgb(new Oklch(l, lch.C, lch.H));
            if (MinContrast(candidate, backgrounds) >= minRatio) return candidate;
        }
        var extreme = towardDark ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        return MinContrast(extreme, backgrounds) >= minRatio ? extreme : (towardDark ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0));
    }
}
