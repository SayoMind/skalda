namespace Skalda.Core.Theming;

/// <summary>Adaptive accessible foreground, icon, border, and subtle state fills for any colored or textured surface.</summary>
public sealed record AdaptiveControlPalette(
    bool IsDarkSurface,
    Rgb PrimaryText,
    Rgb SecondaryText,
    Rgb PlaceholderText,
    Rgb Icon,
    Rgb Border,
    Rgb HoverFill,
    double HoverFillAlpha,
    Rgb PressedFill,
    double PressedFillAlpha);

/// <summary>WCAG 2.x contrast math.</summary>
public static class Wcag
{
    /// <summary>The minimum contrast for normal-size text at level AA.</summary>
    public const double AaNormalText = 4.5;

    /// <summary>The minimum contrast for icons, focus rings, and control boundaries at level AA.</summary>
    public const double AaUiComponent = 3.0;

    /// <summary>Default warm espresso ink for light paper surfaces (#241E1A).</summary>
    public static readonly Rgb DarkInk = ConceptATokens.Light.InkPrimary;

    /// <summary>Default warm parchment ink for dark paper surfaces (#EDE6DC, anti-halation).</summary>
    public static readonly Rgb LightInk = ConceptATokens.Dark.InkPrimary;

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

    /// <summary>Alpha compositing matching standard sRGB UI composition.</summary>
    public static Rgb CompositeOver(Rgb foreground, double alpha, Rgb background)
    {
        var a = Math.Clamp(alpha, 0, 1);
        var r = (byte)Math.Clamp(Math.Round(foreground.R * a + background.R * (1 - a)), 0, 255);
        var g = (byte)Math.Clamp(Math.Round(foreground.G * a + background.G * (1 - a)), 0, 255);
        var b = (byte)Math.Clamp(Math.Round(foreground.B * a + background.B * (1 - a)), 0, 255);
        return new Rgb(r, g, b);
    }

    /// <summary>The lowest contrast of <paramref name="foreground"/> against any of the backgrounds.</summary>
    public static double MinContrast(Rgb foreground, IEnumerable<Rgb> backgrounds) =>
        backgrounds.Select(b => Contrast(foreground, b)).DefaultIfEmpty(21).Min();

    /// <summary>
    /// Picks high-contrast dark or light ink for a single background, guaranteeing at least <paramref name="minRatio"/> when achievable.
    /// </summary>
    public static Rgb BestTextColor(Rgb background, double minRatio = AaNormalText) =>
        BestTextColor([background], minRatio);

    /// <summary>
    /// Picks high-contrast dark or light ink across all sampled backgrounds, guaranteeing at least <paramref name="minRatio"/> when achievable.
    /// </summary>
    public static Rgb BestTextColor(IReadOnlyCollection<Rgb> backgrounds, double minRatio = AaNormalText)
    {
        if (backgrounds.Count == 0) return DarkInk;
        var darkMin = MinContrast(DarkInk, backgrounds);
        var lightMin = MinContrast(LightInk, backgrounds);
        var preferDark = darkMin >= lightMin;
        var seed = preferDark ? DarkInk : LightInk;
        return EnsureContrast(seed, backgrounds, towardDark: preferDark, minRatio: minRatio);
    }

    /// <summary>Computes an accessible palette of text, placeholder, icon, border, and hover/pressed fills for any surface.</summary>
    public static AdaptiveControlPalette ComputeAdaptivePalette(Rgb background) =>
        ComputeAdaptivePalette([background]);

    /// <summary>Computes an accessible palette across multiple gradient/surface samples.</summary>
    public static AdaptiveControlPalette ComputeAdaptivePalette(IReadOnlyCollection<Rgb> backgrounds)
    {
        var samples = backgrounds.Count > 0 ? backgrounds : [LightInk];
        var darkMin = MinContrast(DarkInk, samples);
        var lightMin = MinContrast(LightInk, samples);
        var isDarkSurface = lightMin > darkMin;
        var towardDark = !isDarkSurface;

        var primarySeed = isDarkSurface ? LightInk : DarkInk;
        var avgBg = Average(samples);
        var primary = EnsureContrast(primarySeed, samples, towardDark, AaNormalText);
        var secondary = EnsureContrast(ColorSpace.Mix(primary, avgBg, 0.28), samples, towardDark, AaNormalText);
        var placeholder = EnsureContrast(ColorSpace.Mix(primary, avgBg, 0.36), samples, towardDark, AaNormalText);
        var icon = EnsureContrast(primarySeed, samples, towardDark, Math.Max(AaNormalText, AaUiComponent));
        var border = EnsureContrast(ColorSpace.Mix(primary, avgBg, 0.56), samples, towardDark, AaUiComponent);

        var overlay = isDarkSurface ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        return new AdaptiveControlPalette(
            isDarkSurface,
            primary,
            secondary,
            placeholder,
            icon,
            border,
            overlay,
            isDarkSurface ? 0.08 : 0.06,
            overlay,
            isDarkSurface ? 0.13 : 0.10);
    }

    private static Rgb Average(IReadOnlyCollection<Rgb> colors)
    {
        if (colors.Count == 1) return colors.First();
        long r = 0, g = 0, b = 0;
        foreach (var c in colors) { r += c.R; g += c.G; b += c.B; }
        var n = colors.Count;
        return new Rgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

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
