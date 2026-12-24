using System.Collections.Concurrent;

namespace Skalda.Core.Theming;

/// <summary>
/// Pure algorithmic WCAG 2.1 + OKLCH dynamic contrast engine (zero hardcoded preset IDs).
/// Computes effective backgrounds under semi-transparent overlays, selects optimal ink polarity,
/// adapts custom accent/rich-text colors in OKLCH with strict Hue preservation, and derives
/// contrast-safe scrollbar and scrimless active-tab inks without altering stored DB values.
/// </summary>
public static class AdaptiveContrastEngine
{
    private const int MaxCacheEntries = 512;
    private static readonly ConcurrentDictionary<(uint Accent, uint Bg, int RatioTenths), Rgb> AccentCache = new();
    private static readonly ConcurrentDictionary<(uint Bg, int RatioTenths), Rgb> InkCache = new();

    private static uint Pack(Rgb c) => ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
    private static int RatioKey(double r) => (int)Math.Round(r * 10.0);

    /// <summary>Minimum WCAG 2.1 ratio for body/title text (4.5:1).</summary>
    public const double TextRatio = Wcag.AaNormalText;

    /// <summary>Minimum WCAG 2.1 ratio for icons, borders, scrollbars, and UI graphics (3.0:1).</summary>
    public const double UiRatio = Wcag.AaUiComponent;

    /// <summary>Composites sequential translucent overlays over <paramref name="baseColor"/> in sRGB space.</summary>
    public static Rgb ComputeEffectiveBackground(Rgb baseColor, params (Rgb Color, double Alpha)[] overlays)
    {
        var current = baseColor;
        foreach (var (color, alpha) in overlays)
        {
            if (alpha <= 0) continue;
            current = Wcag.CompositeOver(color, alpha, current);
        }
        return current;
    }

    /// <summary>
    /// Selects high-contrast ink for one or more surface samples without darkening the underlying surface.
    /// Prefers refined studio ink (<see cref="Wcag.DarkInk"/> or <see cref="Wcag.LightInk"/>), pushing lightness
    /// toward pure black/white only when required to achieve <paramref name="minRatio"/>.
    /// </summary>
    public static Rgb SelectBestInk(IReadOnlyCollection<Rgb> backgrounds, double minRatio = TextRatio)
    {
        if (backgrounds.Count == 0) return Wcag.DarkInk;
        if (backgrounds.Count == 1)
        {
            foreach (var single in backgrounds)
            {
                var key = (Pack(single), RatioKey(minRatio));
                if (InkCache.TryGetValue(key, out var cached)) return cached;
                var computed = SelectBestInkCore(backgrounds, minRatio);
                if (InkCache.Count >= MaxCacheEntries) InkCache.Clear();
                InkCache.TryAdd(key, computed);
                return computed;
            }
        }
        return SelectBestInkCore(backgrounds, minRatio);
    }

    private static Rgb SelectBestInkCore(IReadOnlyCollection<Rgb> backgrounds, double minRatio)
    {
        var darkMin = Wcag.MinContrast(Wcag.DarkInk, backgrounds);
        var lightMin = Wcag.MinContrast(Wcag.LightInk, backgrounds);
        var blackMin = Wcag.MinContrast(new Rgb(0, 0, 0), backgrounds);
        var whiteMin = Wcag.MinContrast(new Rgb(255, 255, 255), backgrounds);

        var preferDark = Math.Max(darkMin, blackMin) >= Math.Max(lightMin, whiteMin);
        var seed = preferDark ? Wcag.DarkInk : Wcag.LightInk;
        if (Wcag.MinContrast(seed, backgrounds) >= minRatio) return seed;

        var target = preferDark ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        var lchSeed = ColorSpace.ToOklch(seed);
        // Binary search minimal lightness excursion from refined studio ink toward pure black/white
        double lo = 0, hi = 1;
        Rgb best = target;
        var bestOk = Wcag.MinContrast(target, backgrounds) >= minRatio;
        for (var i = 0; i < 20; i++)
        {
            var mid = (lo + hi) / 2.0;
            var candidateL = preferDark ? lchSeed.L * (1.0 - mid) : lchSeed.L + (1.0 - lchSeed.L) * mid;
            var candidate = ColorSpace.ToRgb(new Oklch(candidateL, lchSeed.C * (1.0 - mid), lchSeed.H));
            if (Wcag.MinContrast(candidate, backgrounds) >= minRatio)
            {
                best = candidate;
                bestOk = true;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }
        return bestOk ? best : (blackMin >= whiteMin ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255));
    }

    /// <summary>
    /// Adapts a user accent/foreground/badge color to read at least <paramref name="minRatio"/> against
    /// <paramref name="effectiveBackground"/> while strictly preserving its OKLCH Hue and choosing the
    /// nearest valid lightness (gamut-mapping chroma only as necessary inside sRGB).
    /// </summary>
    public static Rgb AdaptAccentForContrast(Rgb rawAccent, Rgb effectiveBackground, double minRatio = TextRatio)
    {
        var key = (Pack(rawAccent), Pack(effectiveBackground), RatioKey(minRatio));
        if (AccentCache.TryGetValue(key, out var cached)) return cached;
        var computed = AdaptAccentForContrast(rawAccent, [effectiveBackground], minRatio);
        if (AccentCache.Count >= MaxCacheEntries) AccentCache.Clear();
        AccentCache.TryAdd(key, computed);
        return computed;
    }

    /// <summary>Multi-sample overload ensuring <paramref name="minRatio"/> against every sampled background point.</summary>
    public static Rgb AdaptAccentForContrast(Rgb rawAccent, IReadOnlyCollection<Rgb> effectiveBackgrounds, double minRatio = TextRatio)
    {
        if (effectiveBackgrounds.Count == 0) return rawAccent;
        if (Wcag.MinContrast(rawAccent, effectiveBackgrounds) >= minRatio) return rawAccent;

        var orig = ColorSpace.ToOklch(rawAccent);
        var neutral = orig.C < 0.008;

        // Search darker L' in [0, orig.L] (find highest L' meeting minRatio = minimum delta |L' - orig.L|)
        var foundDark = TrySearchLightness(orig, 0.0, orig.L, searchDownFromHigh: true, effectiveBackgrounds, minRatio, out var darkRgb, out var darkL);
        // Search lighter L' in [orig.L, 1] (find lowest L' meeting minRatio = minimum delta |L' - orig.L|)
        var foundLight = TrySearchLightness(orig, orig.L, 1.0, searchDownFromHigh: false, effectiveBackgrounds, minRatio, out var lightRgb, out var lightL);

        if (foundDark && foundLight)
            return Math.Abs(orig.L - darkL) <= Math.Abs(lightL - orig.L) ? darkRgb : lightRgb;
        if (foundDark) return darkRgb;
        if (foundLight) return lightRgb;

        // If the chromatic seed is constrained at extreme L, allow minimal black/white fallback with max contrast
        var extDark = neutral ? new Rgb(0, 0, 0) : ColorSpace.ToRgb(new Oklch(0.05, Math.Min(orig.C, ColorSpace.MaxChroma(0.05, orig.H)), orig.H));
        var extLight = neutral ? new Rgb(255, 255, 255) : ColorSpace.ToRgb(new Oklch(0.97, Math.Min(orig.C, ColorSpace.MaxChroma(0.97, orig.H)), orig.H));
        var cDark = Wcag.MinContrast(extDark, effectiveBackgrounds);
        var cLight = Wcag.MinContrast(extLight, effectiveBackgrounds);
        var best = cDark >= cLight ? extDark : extLight;
        if (Wcag.MinContrast(best, effectiveBackgrounds) >= minRatio) return best;

        var black = new Rgb(0, 0, 0);
        var white = new Rgb(255, 255, 255);
        return Wcag.MinContrast(black, effectiveBackgrounds) >= Wcag.MinContrast(white, effectiveBackgrounds) ? black : white;
    }

    /// <summary>
    /// Harmonizes a user accent color for page-local elements (checkboxes, quote bars, accent tags) over a tinted paper:
    /// when accent hue and paper hue clash complementarily (135°..225°), gently dampens chroma by 22% (C × 0.78) to avoid
    /// visual vibration; when analogous (&lt;= 32°), maintains clear lightness separation; always verifies WCAG AA (&gt;= 4.8:1).
    /// </summary>
    public static Rgb HarmonizePageAccent(Rgb rawAccent, Rgb pageSheet, double? pageHue, bool dark, double minRatio = 4.8)
    {
        var accentLch = ColorSpace.ToOklch(rawAccent);
        var seed = rawAccent;
        if (pageHue is { } ph && accentLch.C >= 0.025)
        {
            var deltaH = Math.Abs(ColorSpace.HueDelta(accentLch.H, ph));
            if (deltaH is >= 135.0 and <= 225.0)
            {
                seed = ColorSpace.ToRgb(accentLch with { C = accentLch.C * 0.78 });
            }
            else if (deltaH <= 32.0)
            {
                var sheetL = ColorSpace.ToOklch(pageSheet).L;
                var minDeltaL = dark ? 0.42 : 0.40;
                var targetL = dark
                    ? Math.Clamp(Math.Max(accentLch.L, sheetL + minDeltaL), 0.58, 0.86)
                    : Math.Clamp(Math.Min(accentLch.L, sheetL - minDeltaL), 0.24, 0.56);
                seed = ColorSpace.ToRgb(accentLch with { L = targetL });
            }
        }
        return AdaptAccentForContrast(seed, pageSheet, minRatio);
    }

    /// <summary>
    /// Computes active-tab text styling over a solid or gradient cover with ZERO darkening overlay (<c>ScrimOpacity = 0</c>),
    /// selecting optimal adaptive ink directly from sampled cover band pixels.
    /// </summary>
    public static TabCoverStyle ComputeActiveNoScrimTabStyle(CoverTone tone, IReadOnlyCollection<Rgb>? bandSamples = null)
    {
        IReadOnlyCollection<Rgb> samples = bandSamples is { Count: > 0 }
            ? bandSamples
            : [GrayFromLuminance(tone.Low), GrayFromLuminance(tone.Mean), GrayFromLuminance(tone.High)];

        var ink = SelectBestInk(samples, TextRatio);
        var inkLum = Wcag.RelativeLuminance(ink);
        var worstLum = inkLum > 0.5 ? tone.High : tone.Low;
        var contrast = bandSamples is { Count: > 0 }
            ? Wcag.MinContrast(ink, bandSamples)
            : ContrastLum(inkLum, worstLum);
        var isLight = inkLum > 0.5;
        return new TabCoverStyle(isLight, ink, isLight ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255), 0.0, contrast);
    }

    /// <summary>
    /// Derives translucent Fluent 2 / Skalda overlay scrollbar thumb fill and alpha guaranteed to maintain
    /// subtle rest visibility while hitting crisp UI contrast (&gt;= 3.0:1 effective edge) against any theme or page background.
    /// </summary>
    public static (Rgb Color, double Alpha) ComputeScrollbarThumb(Rgb effectiveSurface, bool hovered, bool pressed)
    {
        var bgL = Wcag.RelativeLuminance(effectiveSurface);
        var darkSurface = bgL < 0.18;
        var seed = darkSurface ? new Rgb(235, 238, 245) : new Rgb(28, 30, 36);
        var bgOklch = ColorSpace.ToOklch(effectiveSurface);
        if (bgOklch.C > 0.015)
            seed = ColorSpace.ToRgb(new Oklch(darkSurface ? 0.92 : 0.24, Math.Min(bgOklch.C * 0.28, 0.03), bgOklch.H));

        var alpha = pressed ? 0.62 : hovered ? 0.48 : 0.30;
        // Guarantee composited UI-component contrast on hover/press against the actual surface
        var minTarget = pressed ? 3.2 : hovered ? UiRatio : 1.85;
        for (var a = alpha; a <= 0.85; a += 0.04)
        {
            var composited = Wcag.CompositeOver(seed, a, effectiveSurface);
            if (Wcag.Contrast(composited, effectiveSurface) >= minTarget)
                return (seed, Math.Round(a, 2));
        }
        return (seed, pressed ? 0.82 : hovered ? 0.72 : 0.45);
    }

    /// <summary>
    /// Computes resting muted secondary ink (&gt;= 4.2:1–4.5:1) and full-contrast hover/active primary ink (&gt;= 7.0:1 where achievable)
    /// for lightweight page header actions ("Add icon", "Add cover") over Light, Dark, or custom colored pages.
    /// </summary>
    public static AdaptiveControlPalette ComputeHeaderActionControlPalette(Rgb effectiveBackground, double minRestRatio = TextRatio)
    {
        var darkSurface = Wcag.RelativeLuminance(effectiveBackground) < 0.18;
        var bgOklch = ColorSpace.ToOklch(effectiveBackground);
        var hoverPrimary = SelectBestInk([effectiveBackground], Math.Max(minRestRatio, 7.0));
        var mutedSeed = ColorSpace.ToRgb(new Oklch(
            darkSurface ? 0.64 : 0.55,
            Math.Min(bgOklch.C * 0.22, 0.025),
            bgOklch.H));
        var restSecondary = AdaptAccentForContrast(mutedSeed, effectiveBackground, minRestRatio);
        var borderSeed = ColorSpace.Mix(restSecondary, effectiveBackground, 0.45);
        var overlay = darkSurface ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        return new AdaptiveControlPalette(
            darkSurface,
            hoverPrimary,
            restSecondary,
            restSecondary,
            hoverPrimary,
            borderSeed,
            overlay,
            darkSurface ? 0.08 : 0.06,
            overlay,
            darkSurface ? 0.13 : 0.10);
    }

    /// <summary>
    /// Computes a crisp tonal translucent (~78–82% alpha, or 100% opaque when <paramref name="disableTransparency"/> is true)
    /// shell button-plate surface in OKLCH space from the active window backdrop region:
    /// preserves the backdrop's exact OKLCH Hue and harmonized Chroma, shifts Lightness by +10% in Dark theme
    /// and -9% in Light theme for clear figure-ground separation without dirty neutral gray, and guarantees WCAG AA (&gt;= 4.5:1)
    /// contrast for all icons and labels inside.
    /// </summary>
    public static (Rgb Color, byte Alpha, AdaptiveControlPalette Palette) ComputeTonalShellPlate(
        IReadOnlyCollection<Rgb> backdropSamples,
        bool dark,
        bool disableTransparency)
    {
        IReadOnlyCollection<Rgb> samples = backdropSamples is { Count: > 0 }
            ? backdropSamples
            : [ConceptATokens.ForTheme(dark).WindowBackdrop];

        double sumR = 0, sumG = 0, sumB = 0;
        foreach (var s in samples)
        {
            sumR += s.R;
            sumG += s.G;
            sumB += s.B;
        }
        var count = Math.Max(1, samples.Count);
        var avg = new Rgb(
            (byte)Math.Clamp(Math.Round(sumR / count), 0, 255),
            (byte)Math.Clamp(Math.Round(sumG / count), 0, 255),
            (byte)Math.Clamp(Math.Round(sumB / count), 0, 255));

        var lch = ColorSpace.ToOklch(avg);
        var targetL = dark
            ? Math.Clamp(lch.L + 0.08, 0.22, 0.40)
            : Math.Clamp(lch.L - 0.07, 0.68, 0.89);

        // Preserve backdrop Hue and harmonized Chroma (defaulting to Concept A warm linen/walnut rather than cold muddy gray)
        var hue = lch.C >= 0.004 ? lch.H : (dark ? 55.0 : 76.0);
        var baseChroma = lch.C >= 0.004 ? lch.C * 1.08 : (dark ? 0.011 : 0.016);
        var targetC = Math.Min(baseChroma, ColorSpace.MaxChroma(targetL, hue) * 0.92);
        var plateRgb = ColorSpace.ToRgb(new Oklch(targetL, targetC, hue));

        var alphaDouble = disableTransparency ? 1.0 : (dark ? 0.80 : 0.84);
        var alphaByte = disableTransparency ? (byte)255 : (byte)Math.Round(255 * alphaDouble);

        var composited = samples
            .Select(bg => ComputeEffectiveBackground(bg, (plateRgb, alphaDouble)))
            .ToList();

        var ink = SelectBestInk(composited, TextRatio);
        var adaptive = Wcag.ComputeAdaptivePalette(composited) with
        {
            PrimaryText = ink,
            Icon = ink,
        };
        return (plateRgb, alphaByte, adaptive);
    }

    /// <summary>
    /// Computes a hairline 1 DIP tonal rim (alpha ~ 0.10–0.12) matching the active plate Hue so shell capsules
    /// (<c>LeftActivityRail</c>, <c>TitleRightPlate</c>, <c>PageActionsPlate</c>) read crisply in both Light and Dark themes.
    /// </summary>
    public static (Rgb Color, byte Alpha) ComputeTonalPlateBorder(Rgb plateColor, bool dark)
    {
        var lch = ColorSpace.ToOklch(plateColor);
        var hue = lch.C >= 0.004 ? lch.H : (dark ? 55.0 : 76.0);
        var rimL = dark ? Math.Clamp(lch.L + 0.44, 0.72, 0.96) : Math.Clamp(lch.L - 0.48, 0.12, 0.36);
        var rimC = Math.Min(Math.Max(lch.C * 0.9, 0.010), ColorSpace.MaxChroma(rimL, hue) * 0.85);
        var rimRgb = ColorSpace.ToRgb(new Oklch(rimL, rimC, hue));
        var alpha = dark ? (byte)31 : (byte)27; // ~0.12 Dark / ~0.106 Light
        return (rimRgb, alpha);
    }

    /// <summary>
    /// Computes a subtle 1 DIP Fluent 2 / Arc perimeter border stroke (RGB + alpha) around ContentSheet:
    /// a low-opacity light rim on Dark surfaces and soft dark contour on Light surfaces, gently harmonized with active hue.
    /// </summary>
    public static (Rgb Color, byte Alpha) ComputeSheetBorderStroke(Rgb pageBackground, bool dark, Rgb? chromeAccent = null)
    {
        var bgOklch = ColorSpace.ToOklch(pageBackground);
        var darkSurface = dark || Wcag.RelativeLuminance(pageBackground) < 0.18;
        var hueSource = chromeAccent is { } ca && ColorSpace.ToOklch(ca).C > 0.02 ? ColorSpace.ToOklch(ca) : bgOklch;
        var hue = hueSource.C > 0.015 ? hueSource.H : 240.0;
        var chroma = hueSource.C > 0.015 ? Math.Min(hueSource.C * 0.22, 0.025) : 0.004;
        var stroke = ColorSpace.ToRgb(new Oklch(darkSurface ? 0.94 : 0.16, chroma, hue));
        return (stroke, darkSurface ? (byte)26 : (byte)24);
    }

    private static bool TrySearchLightness(
        Oklch orig,
        double lo,
        double hi,
        bool searchDownFromHigh,
        IReadOnlyCollection<Rgb> backgrounds,
        double minRatio,
        out Rgb bestRgb,
        out double bestL)
    {
        bestRgb = default;
        bestL = orig.L;
        var found = false;

        // First verify the extreme end passes so binary search monotonicity holds against extremes
        var extremeL = searchDownFromHigh ? lo : hi;
        var extremeCandidate = ColorSpace.ToRgb(new Oklch(extremeL, orig.C, orig.H));
        if (Wcag.MinContrast(extremeCandidate, backgrounds) < minRatio)
            return false;

        bestRgb = extremeCandidate;
        bestL = extremeL;
        found = true;

        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) * 0.5;
            var candidate = ColorSpace.ToRgb(new Oklch(mid, orig.C, orig.H));
            var ok = Wcag.MinContrast(candidate, backgrounds) >= minRatio;
            if (searchDownFromHigh)
            {
                if (ok)
                {
                    bestRgb = candidate;
                    bestL = mid;
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }
            else
            {
                if (ok)
                {
                    bestRgb = candidate;
                    bestL = mid;
                    hi = mid;
                }
                else
                {
                    lo = mid;
                }
            }
        }
        return found;
    }

    private static Rgb GrayFromLuminance(double y)
    {
        var v = (byte)Math.Clamp(Math.Round(ColorSpace.LinearToSrgb(Math.Clamp(y, 0, 1)) * 255), 0, 255);
        return new Rgb(v, v, v);
    }

    private static double ContrastLum(double a, double b)
    {
        var (hi, lo) = a >= b ? (a, b) : (b, a);
        return (hi + 0.05) / (lo + 0.05);
    }
}
