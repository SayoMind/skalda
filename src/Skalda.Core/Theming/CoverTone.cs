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

/// <summary>
/// Measures covers: Concept A curated procedural art covers (<c>cover:&lt;slug&gt;</c>), custom hex colors
/// (<c>color:#RRGGBB</c>), and uploaded images from their decoded pixels (cached by SHA-256).
/// </summary>
public static class CoverToneAnalyzer
{
    private static readonly ConcurrentDictionary<string, CoverTone> ByHash = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The tone of a "cover:slug" or "color:#RRGGBB" cover (with graceful legacy fallback); null for an image or unknown value.</summary>
    public static CoverTone? ForValue(string? cover)
    {
        if (string.IsNullOrWhiteSpace(cover)) return null;
        if (cover.StartsWith(ConceptACovers.Prefix, StringComparison.Ordinal))
        {
            var def = ConceptACovers.TryGet(cover);
            return def is null ? null : ConceptACovers.MeasureTopBandTone(def.Slug);
        }
        if (cover.StartsWith("color:", StringComparison.Ordinal) && Rgb.TryParse(cover[6..], out var c))
            return CoverTone.Uniform(Wcag.RelativeLuminance(c));
        if (cover.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(cover[9..], out _))
        {
            var fallback = ConceptACovers.ResolveOrFallback(cover);
            return fallback is null ? null : ConceptACovers.MeasureTopBandTone(fallback.Slug);
        }
        if (cover.StartsWith("pattern:", StringComparison.Ordinal))
        {
            var fallback = ConceptACovers.ResolveOrFallback(cover);
            return fallback is null ? null : ConceptACovers.MeasureTopBandTone(fallback.Slug);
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
public sealed record TabCoverStyle(bool LightText, Rgb Text, Rgb Scrim, double ScrimOpacity, double Contrast);

public static class TabCoverStyles
{
    public static readonly Rgb LightTextColor = new(250, 247, 241);
    public static readonly Rgb DarkTextColor = new(0x24, 0x1E, 0x1A);

    /// <summary>The veil over a cover on an inactive tab (in the chrome's tone), and the lighter one under the pointer.</summary>
    public const double InactiveVeil = 0.30, InactiveVeilHover = 0.18;

    /// <summary>The scrim never goes below this on photos and art covers: a busy picture always gets a hint of calm under the text.</summary>
    public const double MinTexturedScrim = 0.12;

    /// <summary>The veil colour: Concept A chrome tone (warm espresso in dark theme, warm linen in light theme).</summary>
    public static Rgb VeilColor(bool darkTheme) => darkTheme ? ConceptATokens.Dark.InactiveTabSpine : ConceptATokens.Light.InactiveTabSpine;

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
        var scrim = light ? new Rgb(0x14, 0x11, 0x0F) : new Rgb(0xFA, 0xF7, 0xF1);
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
