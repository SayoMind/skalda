using System.Collections.Concurrent;

namespace Skalda.Core.Theming;

/// <summary>
/// How bright a page cover is, as WCAG relative luminance (0 = black … 1 = white): the mean, and a dark and a light percentile
/// (the 10th and the 90th) so text can be checked against the worst part of a photo, not only its average.
/// </summary>
public readonly record struct CoverTone(double Mean, double Low, double High)
{
    public static CoverTone Uniform(double luminance) => new(luminance, luminance, luminance);
}

/// <summary>The 16 curated calm cover gradients ("gradient:0" … "gradient:15"), top-left → bottom-right.</summary>
public static class CoverGradients
{
    public static readonly IReadOnlyList<(Rgb A, Rgb B)> All =
    [
        // Calm warm & airy studio washes (natural dark ink >= 4.5:1 without dark scrims)
        (new(236, 214, 206), new(226, 193, 184)), // 0: Soft Terracotta Mist
        (new(210, 232, 222), new(194, 218, 226)), // 1: Sage & Seafoam
        (new(222, 214, 235), new(235, 216, 226)), // 2: Dusty Lavender Rose
        (new(241, 225, 198), new(236, 206, 186)), // 3: Warm Linen Dune
        (new(198, 216, 236), new(212, 210, 232)), // 4: Nordic Morning Sky
        (new(215, 229, 211), new(196, 218, 206)), // 5: Meadow Dew
        (new(226, 222, 214), new(209, 214, 219)), // 6: Warm Pebble
        (new(236, 220, 228), new(216, 222, 238)), // 7: Porcelain Petal
        (new(242, 232, 216), new(235, 214, 199)), // 8: Oat & Peach Clay
        (new(206, 228, 228), new(229, 221, 230)), // 9: Misty Lagoon
        (new(225, 218, 208), new(240, 235, 222)), // 10: Limestone Cream
        (new(204, 221, 236), new(191, 209, 230)), // 11: Harbor Fog
        // Calm deep studio twilight washes (natural light ink >= 4.5:1 without dark scrims)
        (new(54, 68, 86), new(68, 60, 88)),       // 12: Deep Slate Twilight
        (new(46, 72, 68), new(56, 78, 92)),       // 13: Pine & Deep Tide
        (new(84, 58, 64), new(66, 54, 72)),       // 14: Muted Burgundy Dusk
        (new(50, 56, 66), new(70, 68, 78)),       // 15: Graphite Velvet
    ];

    public static (Rgb A, Rgb B) Get(int n) => All[((n % All.Count) + All.Count) % All.Count];

    /// <summary>Samples points along the tab band of gradient <paramref name="n"/> over a page of width <paramref name="pageWidth"/>.</summary>
    public static IReadOnlyList<Rgb> SampleTabBand(int n, double pageWidth = 1000, double coverHeight = 272)
    {
        var (a, b) = Get(n);
        var line = CoverGeometry.GradientLine(Math.Max(200, pageWidth), coverHeight, CoverGeometry.TabReach);
        var samples = new List<Rgb>(10);
        foreach (var y in new[] { -CoverGeometry.TabReach + 4, -CoverGeometry.TabReach * 0.5, -4.0 })
            for (var i = 0; i < 4; i++)
                samples.Add(CoverGeometry.GradientAt(a, b, line, pageWidth * (i / 6.0), y));
        return samples;
    }
}

/// <summary>
/// Measures covers: gradients and colours from their value, procedural patterns from a small rendering, uploaded images from
/// their decoded pixels (the UI decodes; this class only reads BGRA bytes). Image results are cached by the asset's SHA-256, so a
/// photo is measured once per run however many tabs show it.
/// </summary>
public static class CoverToneAnalyzer
{
    private static readonly ConcurrentDictionary<string, CoverTone> ByHash = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, CoverTone> ByPattern = new(StringComparer.Ordinal);

    /// <summary>The tone of a "gradient:n", "color:#RRGGBB" or "pattern:name" cover; null for an image or an unknown value.</summary>
    public static CoverTone? ForValue(string? cover)
    {
        if (cover is null) return null;
        if (cover.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(cover[9..], out var n))
        {
            var (a, b) = CoverGradients.Get(n);
            double la = Wcag.RelativeLuminance(a), lb = Wcag.RelativeLuminance(b);
            // the visible mean of a two-stop gradient is the mean in sRGB (that is how it is interpolated), converted back
            var mid = new Rgb((byte)((a.R + b.R) / 2), (byte)((a.G + b.G) / 2), (byte)((a.B + b.B) / 2));
            var lm = Wcag.RelativeLuminance(mid);
            return new CoverTone(lm, Math.Min(lm, Math.Min(la, lb)), Math.Max(lm, Math.Max(la, lb)));
        }
        if (cover.StartsWith("color:", StringComparison.Ordinal) && Rgb.TryParse(cover[6..], out var c))
            return CoverTone.Uniform(Wcag.RelativeLuminance(c));
        if (cover.StartsWith("pattern:", StringComparison.Ordinal) && CoverPattern.IsKnown(cover[8..]))
        {
            var name = cover[8..];
            return ByPattern.GetOrAdd(name, p => FromBgra(CoverPattern.Render(p, 320, 80), 320, 80));
        }
        return null;
    }

    /// <summary>The cached tone of an image asset (by its SHA-256), if it was measured in this run.</summary>
    public static CoverTone? Cached(string sha256) => ByHash.TryGetValue(sha256, out var t) ? t : null;

    /// <summary>Measures BGRA pixels and remembers the result under <paramref name="sha256"/>.</summary>
    public static CoverTone Measure(string sha256, ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (ByHash.TryGetValue(sha256, out var cached)) return cached;
        var tone = FromBgra(bgra, width, height);
        ByHash[sha256] = tone;
        return tone;
    }

    /// <summary>Mean, 10th and 90th percentile luminance of BGRA pixels (sampled on a grid of at most 128 × 128).</summary>
    public static CoverTone FromBgra(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4) throw new ArgumentException("The pixel buffer does not match the size.", nameof(bgra));
        var stepX = Math.Max(1, width / 128);
        var stepY = Math.Max(1, height / 128);
        var values = new List<double>((width / stepX + 1) * (height / stepY + 1));
        double sum = 0;
        for (var y = 0; y < height; y += stepY)
            for (var x = 0; x < width; x += stepX)
            {
                var i = (y * width + x) * 4;
                var a = bgra[i + 3] / 255.0;
                // transparent pixels show the page behind them: count them as mid-grey (a neutral, conservative choice)
                var l = Wcag.RelativeLuminance(new Rgb(bgra[i + 2], bgra[i + 1], bgra[i])) * a + 0.18 * (1 - a);
                values.Add(l);
                sum += l;
            }
        values.Sort();
        var low = values[(int)Math.Floor((values.Count - 1) * 0.10)];
        var high = values[(int)Math.Ceiling((values.Count - 1) * 0.90)];
        var mean = sum / values.Count;
        // a few dark (or bright) details can pull the mean past a percentile: the band always contains the mean
        return new CoverTone(mean, Math.Min(low, mean), Math.Max(high, mean));
    }
}

/// <summary>What the tab draws over a cover so its title and close button read at WCAG AA (4.5:1) or better.</summary>
/// <param name="LightText">White text (on a dark cover) or near-black text (on a light one).</param>
/// <param name="Text">The text and close-button colour.</param>
/// <param name="Scrim">The colour of the protective layer under the text (the opposite of the text).</param>
/// <param name="ScrimOpacity">0..1 at the text band (the layer fades a little towards the tab's top and bottom).</param>
/// <param name="Contrast">The contrast of the text against the worst part of the cover once veil and scrim are applied.</param>
public sealed record TabCoverStyle(bool LightText, Rgb Text, Rgb Scrim, double ScrimOpacity, double Contrast);

public static class TabCoverStyles
{
    public static readonly Rgb LightTextColor = new(255, 255, 255);
    public static readonly Rgb DarkTextColor = new(0x1B, 0x1B, 0x1B);

    /// <summary>The veil over a cover on an inactive tab (in the chrome's tone), and the lighter one under the pointer.</summary>
    public const double InactiveVeil = 0.30, InactiveVeilHover = 0.18;

    /// <summary>The scrim never goes below this on photos and patterns: a busy picture always gets a hint of calm under the text.</summary>
    public const double MinTexturedScrim = 0.12;

    /// <summary>The veil colour: the chrome's tone (dark theme: near-black; light theme: white).</summary>
    public static Rgb VeilColor(bool darkTheme) => darkTheme ? new Rgb(0x20, 0x20, 0x20) : new Rgb(0xF3, 0xF3, 0xF3);

    /// <summary>
    /// Picks the text colour with the better contrast against the cover's mean (after the veil), then the smallest scrim that lifts
    /// the contrast against the cover's worst percentile to <see cref="Wcag.AaNormalText"/>.
    /// </summary>
    public static TabCoverStyle Compute(CoverTone tone, double veilOpacity = 0, Rgb? veilColor = null, double minRatio = Wcag.AaNormalText, bool? textured = null)
    {
        var veil = veilColor ?? new Rgb(0, 0, 0);
        veilOpacity = Math.Clamp(veilOpacity, 0, 1);
        double Veiled(double l) => Composite(l, Wcag.RelativeLuminance(veil), veilOpacity);
        var mean = Veiled(tone.Mean);
        var low = Veiled(tone.Low);
        var high = Veiled(tone.High);

        var light = Contrast(Wcag.RelativeLuminance(LightTextColor), mean) >= Contrast(Wcag.RelativeLuminance(DarkTextColor), mean);
        var text = light ? LightTextColor : DarkTextColor;
        var scrim = light ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        var textL = Wcag.RelativeLuminance(text);
        var scrimL = Wcag.RelativeLuminance(scrim);
        var worst = light ? high : low; // light text suffers on the brightest part, dark text on the darkest
        var isTextured = textured ?? (tone.High - tone.Low > 0.02);
        var start = isTextured ? MinTexturedScrim : 0;
        for (var a = start; a <= 1.0001; a += 0.01)
        {
            var c = Contrast(textL, Composite(worst, scrimL, a));
            if (c >= minRatio) return new TabCoverStyle(light, text, scrim, Math.Round(a, 2), c);
        }
        return new TabCoverStyle(light, text, scrim, 1, Contrast(textL, scrimL));
    }

    /// <summary>Alpha compositing of two luminances the way the compositor blends (in sRGB, not in linear light).</summary>
    public static double Composite(double background, double layer, double alpha)
    {
        var b = ColorSpace.LinearToSrgb(Math.Clamp(background, 0, 1));
        var l = ColorSpace.LinearToSrgb(Math.Clamp(layer, 0, 1));
        return ColorSpace.SrgbToLinear(Math.Clamp(b * (1 - alpha) + l * alpha, 0, 1));
    }

    private static double Contrast(double a, double b)
    {
        var (hi, lo) = a >= b ? (a, b) : (b, a);
        return (hi + 0.05) / (lo + 0.05);
    }
}
