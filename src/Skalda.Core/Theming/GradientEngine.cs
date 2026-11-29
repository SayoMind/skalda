namespace Skalda.Core.Theming;

/// <summary>One named contrast check of the generated palette.</summary>
public sealed record ContrastCheck(string Name, double Ratio, bool Passes);

/// <summary>The colors the UI paints for one <see cref="ThemeSpec"/> in the light or the dark theme.</summary>
public sealed record ThemePalette(
    bool IsDark,
    IReadOnlyList<Rgb> Stops,
    IReadOnlyList<double> Positions,
    double AngleDegrees,
    Rgb Surface,
    Rgb Text,
    Rgb TextSecondary,
    Rgb Accent,
    Rgb OnAccent,
    Rgb Border,
    IReadOnlyList<ContrastCheck> Checks)
{
    /// <summary>The lowest contrast ratio among all text/icon pairs.</summary>
    public double MinContrast => Checks.Min(c => c.Ratio);

    /// <summary>True when every text pair reaches WCAG AA (4.5:1).</summary>
    public bool PassesAa => Checks.All(c => c.Passes);

    /// <summary>The gradient color at <paramref name="t"/> (0..1), interpolated in OKLab between the stops.</summary>
    public Rgb ColorAt(double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (t <= Positions[0]) return Stops[0];
        for (var i = 1; i < Stops.Count; i++)
            if (t <= Positions[i])
                return ColorSpace.Mix(Stops[i - 1], Stops[i], (t - Positions[i - 1]) / Math.Max(1e-9, Positions[i] - Positions[i - 1]));
        return Stops[^1];
    }

    /// <summary>Evenly spaced samples for a UI brush: many stops keep the blend perceptual even though brushes interpolate in sRGB.</summary>
    public IReadOnlyList<(double Offset, Rgb Color)> Sample(int count = 9)
    {
        count = Math.Max(2, count);
        return [.. Enumerable.Range(0, count).Select(i => ((double)i / (count - 1), ColorAt((double)i / (count - 1))))];
    }
}

/// <summary>
/// Turns the user's colors into a readable palette for the light or the dark theme, in OKLCH. Hue is kept; lightness is
/// replaced (light theme: 88–97%, soft chroma; dark theme: 10–22%, same order, stronger chroma); text and accents are pushed to WCAG AA.
/// </summary>
public static class GradientEngine
{
    public const double LightMin = 0.88, LightMax = 0.97;
    public const double DarkMin = 0.10, DarkMax = 0.22;
    private const double LightChromaCap = 0.075, DarkChromaCap = 0.11;

    public static ThemePalette Generate(ThemeSpec input, bool dark)
    {
        var spec = input.Clone().Normalize();
        var sources = spec.Colors.Select(c => ColorSpace.ToOklch(Rgb.Parse(c))).ToList();
        if (sources.Count == 1)
        {
            // One color: a gentle two-neighbor gradient so there is still something to see.
            var s = sources[0];
            sources = [new Oklch(s.L, s.C, ColorSpace.NormalizeHue(s.H - 24)), s, new Oklch(s.L, s.C, ColorSpace.NormalizeHue(s.H + 24))];
        }

        // Chroma is relative to what the gamut allows at the new lightness, so the intensity slider always has an effect
        // (a fixed chroma would saturate immediately at 88–97% lightness). Sources with no color stay neutral.
        var intensityScale = 0.1 + 0.9 * spec.Intensity;
        var stops = sources.Select(s =>
        {
            var l = MapLightness(s.L, dark);
            var relative = Math.Clamp(s.C / 0.22, 0, 1);
            // At 10–22% lightness the gamut allows very little chroma; scaling it down again (as in the light theme) left the
            // dark gradient almost black, so in the dark theme any colored source keeps at least a strong share of what is possible.
            var scale = intensityScale;
            if (dark && relative > 0.02)
            {
                relative = 0.7 + 0.3 * relative;
                scale = 0.4 + 0.6 * spec.Intensity;
            }
            var chroma = Math.Min(ColorSpace.MaxChroma(l, s.H) * relative * scale, dark ? DarkChromaCap : LightChromaCap);
            return ColorSpace.ToRgb(new Oklch(l, chroma, s.H));
        }).ToList();

        var positions = stops.Count == 2
            ? new List<double> { 0, 1 }
            : [0, spec.Spread, 1];

        var mid = ColorSpace.ToOklch(stops.Count == 2 ? ColorSpace.Mix(stops[0], stops[1], 0.5) : stops[1]);
        var surface = ColorSpace.ToRgb(mid);
        var hue = sources[0].H;

        var text = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(dark ? 0.96 : 0.20, 0.015, hue)), stops, towardDark: !dark);
        var textSecondary = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(dark ? 0.80 : 0.40, 0.02, hue)), stops, towardDark: !dark);
        var accent = Wcag.EnsureContrast(ColorSpace.ToRgb(new Oklch(dark ? 0.76 : 0.46, 0.16, hue)), stops, towardDark: !dark);
        var onAccent = Wcag.Contrast(new Rgb(255, 255, 255), accent) >= Wcag.Contrast(new Rgb(0, 0, 0), accent)
            ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        var border = ColorSpace.Mix(surface, text, 0.18);

        var checks = new List<ContrastCheck>
        {
            Check("text", Wcag.MinContrast(text, stops)),
            Check("textSecondary", Wcag.MinContrast(textSecondary, stops)),
            Check("accent", Wcag.MinContrast(accent, stops)),
            Check("onAccent", Wcag.Contrast(onAccent, accent)),
        };
        return new ThemePalette(dark, stops, positions, spec.Angle, surface, text, textSecondary, accent, onAccent, border, checks);
    }

    /// <summary>Maps the source lightness (0..1) into the theme's band (both themes keep the order of the source).</summary>
    public static double MapLightness(double sourceL, bool dark)
    {
        var t = Math.Clamp(sourceL, 0, 1);
        // Dark theme: the order is kept (a light source sits at the top of the band). Inverting it put the lightest hues (yellow,
        // cyan) at 10%, where the gamut leaves almost no chroma, so they turned black and the gradient looked switched off.
        return dark ? DarkMin + t * (DarkMax - DarkMin) : LightMin + t * (LightMax - LightMin);
    }

    /// <summary>
    /// Start and end of a linear gradient in a unit square for an angle in degrees (0 = left→right, 90 = top→bottom), so the
    /// gradient line passes through the center and reaches the corners.
    /// </summary>
    public static (double X0, double Y0, double X1, double Y1) Endpoints(double angleDegrees)
    {
        var rad = ColorSpace.NormalizeHue(angleDegrees) * Math.PI / 180;
        var dx = Math.Cos(rad);
        var dy = Math.Sin(rad);
        var half = (Math.Abs(dx) + Math.Abs(dy)) / 2; // projection of the half-diagonal onto the direction
        return (0.5 - dx * half, 0.5 - dy * half, 0.5 + dx * half, 0.5 + dy * half);
    }

    private static ContrastCheck Check(string name, double ratio) => new(name, ratio, ratio >= Wcag.AaNormalText);
}
