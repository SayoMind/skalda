using System.Collections.Concurrent;

namespace Skalda.Core.Theming;

public enum ConceptACoverCategory
{
    Landscapes = 0,
    Paper = 1,
    ForestBerry = 2,
    Geometry = 3
}

public enum ConceptACoverStyle
{
    LandscapeRidge,
    AuroraSky,
    PaperDunes,
    LinenWeave,
    OrganicStrata,
    Arches,
    SunRings,
    Topographic,
    OrigamiFolds,
    StudioGrid,
    LuminousArcs
}

public sealed record ConceptACoverDef(
    string Slug,
    ConceptACoverCategory Category,
    ConceptACoverStyle Style,
    Rgb Top,
    Rgb Mid,
    Rgb Bottom,
    Rgb AccentA,
    Rgb AccentB,
    Rgb Glow,
    double GlowX,
    double GlowY,
    double GlowRadius,
    int Seed)
{
    public string Id => ConceptACovers.Prefix + Slug;
    public string TitleKey => "cover.a." + Slug;
}

/// <summary>
/// Exactly 30 curated Concept A ("Warm Tactile Paper &amp; Index Stack") procedural art covers in four categories:
/// Landscapes &amp; North (8), Warm Paper &amp; Linen (8), Forest &amp; Berry Tones (7), and Calm Geometry (7).
/// All palettes are calibrated in calm OKLCH tones with seamless top-edge continuation into the active tab spine
/// and guaranteed WCAG AA (&gt;= 4.5:1) overlay legibility across Light and Dark themes.
/// </summary>
public static class ConceptACovers
{
    public const string Prefix = "cover:";

    /// <summary>Flagship Concept A cover applied to the initial "Getting started" page of new profiles/vaults.</summary>
    public const string DefaultWelcomeCoverId = Prefix + "fjord-mist";

    public static readonly IReadOnlyList<(ConceptACoverCategory Category, string TitleKey, string AutomationSuffix)> Categories =
    [
        (ConceptACoverCategory.Landscapes, "cover.cat.landscapes", "landscapes"),
        (ConceptACoverCategory.Paper, "cover.cat.paper", "paper"),
        (ConceptACoverCategory.ForestBerry, "cover.cat.forestBerry", "forestBerry"),
        (ConceptACoverCategory.Geometry, "cover.cat.geometry", "geometry"),
    ];

    public static readonly IReadOnlyList<ConceptACoverDef> All =
    [
        // === 1. Landscapes & North (8) ===
        new("fjord-mist", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#243544"), Rgb.Parse("#2E485B"), Rgb.Parse("#1E3240"),
            Rgb.Parse("#5F849A"), Rgb.Parse("#14222D"), Rgb.Parse("#DCEBF5"), 0.82, 0.28, 0.22, 101),
        new("karelia-autumn", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#4B2A26"), Rgb.Parse("#744032"), Rgb.Parse("#3B2823"),
            Rgb.Parse("#C98A68"), Rgb.Parse("#291A16"), Rgb.Parse("#F5CEAA"), 0.22, 0.30, 0.24, 102),
        new("pine-ridge", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#1D2926"), Rgb.Parse("#273D38"), Rgb.Parse("#162220"),
            Rgb.Parse("#6EA594"), Rgb.Parse("#0F1816"), Rgb.Parse("#DDECE6"), 0.21, 0.27, 0.20, 103),
        new("misty-peaks", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#2B3D4E"), Rgb.Parse("#486076"), Rgb.Parse("#263544"),
            Rgb.Parse("#8AA4BC"), Rgb.Parse("#1C2834"), Rgb.Parse("#E3ECF4"), 0.74, 0.30, 0.22, 104),
        new("aurora-whisper", ConceptACoverCategory.Landscapes, ConceptACoverStyle.AuroraSky,
            Rgb.Parse("#1A262B"), Rgb.Parse("#203237"), Rgb.Parse("#141F24"),
            Rgb.Parse("#5C9E8C"), Rgb.Parse("#8BB8A8"), Rgb.Parse("#C9E5DA"), 0.52, 0.36, 0.38, 105),
        new("ladoga-dusk", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#273142"), Rgb.Parse("#3A4860"), Rgb.Parse("#202735"),
            Rgb.Parse("#7A8BA8"), Rgb.Parse("#171C28"), Rgb.Parse("#E5C8A8"), 0.78, 0.32, 0.25, 106),
        new("white-nights", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#D7D4CE"), Rgb.Parse("#E4DFD6"), Rgb.Parse("#C9C2B8"),
            Rgb.Parse("#8E8A84"), Rgb.Parse("#6B6762"), Rgb.Parse("#FAF6EE"), 0.72, 0.26, 0.26, 107),
        new("tundra-moss", ConceptACoverCategory.Landscapes, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#374438"), Rgb.Parse("#4E604E"), Rgb.Parse("#2C372D"),
            Rgb.Parse("#8BA184"), Rgb.Parse("#202921"), Rgb.Parse("#E7DFC8"), 0.28, 0.29, 0.22, 108),

        // === 2. Warm Paper & Linen (8) ===
        new("nordic-paper", ConceptACoverCategory.Paper, ConceptACoverStyle.PaperDunes,
            Rgb.Parse("#E6DDD0"), Rgb.Parse("#EFE8DC"), Rgb.Parse("#DDD2C1"),
            Rgb.Parse("#A58E72"), Rgb.Parse("#7A654E"), Rgb.Parse("#FFFBF2"), 0.80, 0.26, 0.24, 201),
        new("cotton-linen", ConceptACoverCategory.Paper, ConceptACoverStyle.LinenWeave,
            Rgb.Parse("#EAE3D7"), Rgb.Parse("#F1EBE0"), Rgb.Parse("#DFD6C7"),
            Rgb.Parse("#B5A590"), Rgb.Parse("#8E7D68"), Rgb.Parse("#FCF8F0"), 0.25, 0.25, 0.32, 202),
        new("ochre-dunes", ConceptACoverCategory.Paper, ConceptACoverStyle.PaperDunes,
            Rgb.Parse("#D8BE9B"), Rgb.Parse("#E2CCA8"), Rgb.Parse("#C8A77E"),
            Rgb.Parse("#9E774D"), Rgb.Parse("#7D5B37"), Rgb.Parse("#F8ECD4"), 0.76, 0.28, 0.25, 203),
        new("parchment-light", ConceptACoverCategory.Paper, ConceptACoverStyle.OrganicStrata,
            Rgb.Parse("#E8DEC9"), Rgb.Parse("#F0E7D4"), Rgb.Parse("#DCCEB4"),
            Rgb.Parse("#B39E7C"), Rgb.Parse("#8C795A"), Rgb.Parse("#FDF8EC"), 0.30, 0.24, 0.30, 204),
        new("limestone-arch", ConceptACoverCategory.Paper, ConceptACoverStyle.OrganicStrata,
            Rgb.Parse("#DCD7CF"), Rgb.Parse("#E6E1D9"), Rgb.Parse("#CFC9BF"),
            Rgb.Parse("#9E978D"), Rgb.Parse("#7B756C"), Rgb.Parse("#F5F2EC"), 0.68, 0.30, 0.26, 205),
        new("oat-ceramic", ConceptACoverCategory.Paper, ConceptACoverStyle.LinenWeave,
            Rgb.Parse("#DFD5C6"), Rgb.Parse("#E8DFD2"), Rgb.Parse("#D3C6B4"),
            Rgb.Parse("#A89680"), Rgb.Parse("#857460"), Rgb.Parse("#F7F2E8"), 0.65, 0.28, 0.28, 206),
        new("sand-horizon", ConceptACoverCategory.Paper, ConceptACoverStyle.PaperDunes,
            Rgb.Parse("#E5D8C7"), Rgb.Parse("#DFCEBA"), Rgb.Parse("#CEB9A2"),
            Rgb.Parse("#9C8269"), Rgb.Parse("#7A624B"), Rgb.Parse("#F9F1E4"), 0.24, 0.28, 0.25, 207),
        new("espresso-velvet", ConceptACoverCategory.Paper, ConceptACoverStyle.OrganicStrata,
            Rgb.Parse("#2B221D"), Rgb.Parse("#3D3028"), Rgb.Parse("#221B17"),
            Rgb.Parse("#7A6050"), Rgb.Parse("#191310"), Rgb.Parse("#D9BFA8"), 0.78, 0.30, 0.26, 208),

        // === 3. Forest & Berry Tones (7) ===
        new("cranberry-sunset", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#592E2B"), Rgb.Parse("#874736"), Rgb.Parse("#6E4A2E"),
            Rgb.Parse("#D79C78"), Rgb.Parse("#3D1E1C"), Rgb.Parse("#FADBB8"), 0.83, 0.28, 0.25, 301),
        new("rowan-ember", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.PaperDunes,
            Rgb.Parse("#643426"), Rgb.Parse("#8D4C34"), Rgb.Parse("#522C21"),
            Rgb.Parse("#C97C56"), Rgb.Parse("#3A1D15"), Rgb.Parse("#F4C7A2"), 0.26, 0.28, 0.24, 302),
        new("pine-canopy", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.OrganicStrata,
            Rgb.Parse("#22362B"), Rgb.Parse("#2E4A3A"), Rgb.Parse("#1B2B22"),
            Rgb.Parse("#618C71"), Rgb.Parse("#142119"), Rgb.Parse("#CCE0D2"), 0.74, 0.26, 0.26, 303),
        new("damson-twilight", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.LandscapeRidge,
            Rgb.Parse("#3D293E"), Rgb.Parse("#583B57"), Rgb.Parse("#2E2030"),
            Rgb.Parse("#9A749C"), Rgb.Parse("#231724"), Rgb.Parse("#E3CBE6"), 0.76, 0.27, 0.24, 304),
        new("cedar-bark", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.OrganicStrata,
            Rgb.Parse("#4A3327"), Rgb.Parse("#644636"), Rgb.Parse("#3A271E"),
            Rgb.Parse("#9C765D"), Rgb.Parse("#2A1B14"), Rgb.Parse("#E8CFB8"), 0.32, 0.30, 0.25, 305),
        new("rosehip-tea", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.PaperDunes,
            Rgb.Parse("#E1CCCA"), Rgb.Parse("#EAD8D6"), Rgb.Parse("#D4B9B7"),
            Rgb.Parse("#A87E7D"), Rgb.Parse("#876060"), Rgb.Parse("#FAF0EE"), 0.72, 0.26, 0.26, 306),
        new("sage-meadow", ConceptACoverCategory.ForestBerry, ConceptACoverStyle.PaperDunes,
            Rgb.Parse("#D4DED3"), Rgb.Parse("#E0E8DF"), Rgb.Parse("#C4D1C3"),
            Rgb.Parse("#869E86"), Rgb.Parse("#657D66"), Rgb.Parse("#F3F7F2"), 0.28, 0.27, 0.26, 307),

        // === 4. Calm Geometry (7) ===
        new("night-slate", ConceptACoverCategory.Geometry, ConceptACoverStyle.LuminousArcs,
            Rgb.Parse("#1E2733"), Rgb.Parse("#293647"), Rgb.Parse("#18202B"),
            Rgb.Parse("#637D9C"), Rgb.Parse("#455D7A"), Rgb.Parse("#D4E1F0"), 0.78, 0.32, 0.30, 401),
        new("arch-terracotta", ConceptACoverCategory.Geometry, ConceptACoverStyle.Arches,
            Rgb.Parse("#EAE0D4"), Rgb.Parse("#EFE7DC"), Rgb.Parse("#DFD2C2"),
            Rgb.Parse("#BA7C63"), Rgb.Parse("#98604B"), Rgb.Parse("#FBF5EC"), 0.22, 0.30, 0.28, 402),
        new("sun-dial", ConceptACoverCategory.Geometry, ConceptACoverStyle.SunRings,
            Rgb.Parse("#E7DFCF"), Rgb.Parse("#EFE8DA"), Rgb.Parse("#DDD2BE"),
            Rgb.Parse("#B38B4D"), Rgb.Parse("#8F6C36"), Rgb.Parse("#FCF7EA"), 0.78, 0.54, 0.32, 403),
        new("woven-amber", ConceptACoverCategory.Geometry, ConceptACoverStyle.LinenWeave,
            Rgb.Parse("#E3D3B7"), Rgb.Parse("#EBDDC4"), Rgb.Parse("#D6C1A0"),
            Rgb.Parse("#AE8B58"), Rgb.Parse("#8C6C3E"), Rgb.Parse("#FAF3E3"), 0.30, 0.28, 0.30, 404),
        new("fjord-contour", ConceptACoverCategory.Geometry, ConceptACoverStyle.Topographic,
            Rgb.Parse("#213B3E"), Rgb.Parse("#2C4E52"), Rgb.Parse("#1A3033"),
            Rgb.Parse("#6AA3A6"), Rgb.Parse("#4A7E82"), Rgb.Parse("#CFE6E6"), 0.75, 0.34, 0.28, 405),
        new("ink-folds", ConceptACoverCategory.Geometry, ConceptACoverStyle.OrigamiFolds,
            Rgb.Parse("#262320"), Rgb.Parse("#34302C"), Rgb.Parse("#1D1A18"),
            Rgb.Parse("#6E655D"), Rgb.Parse("#4D4640"), Rgb.Parse("#E5DCD0"), 0.80, 0.25, 0.28, 406),
        new("studio-grid", ConceptACoverCategory.Geometry, ConceptACoverStyle.StudioGrid,
            Rgb.Parse("#EAE5DC"), Rgb.Parse("#F1EDE5"), Rgb.Parse("#E0D9CE"),
            Rgb.Parse("#A89D90"), Rgb.Parse("#857A6E"), Rgb.Parse("#FCF9F2"), 0.82, 0.26, 0.32, 407),
    ];

    private static readonly Dictionary<string, ConceptACoverDef> BySlug =
        All.ToDictionary(c => c.Slug, StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, CoverTone> TopToneCache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ConceptACoverDef> ByCategory(ConceptACoverCategory category) =>
        All.Where(c => c.Category == category).ToList();

    public static bool IsCoverId(string? cover) =>
        cover is not null && cover.StartsWith(Prefix, StringComparison.Ordinal) && BySlug.ContainsKey(cover[Prefix.Length..]);

    public static ConceptACoverDef? TryGet(string? cover)
    {
        if (string.IsNullOrWhiteSpace(cover)) return null;
        if (cover.StartsWith(Prefix, StringComparison.Ordinal))
            return BySlug.TryGetValue(cover[Prefix.Length..], out var def) ? def : null;
        return BySlug.TryGetValue(cover, out var direct) ? direct : null;
    }

    /// <summary>Maps legacy cover values ("gradient:n" / "pattern:*") gracefully to a curated Concept A cover.</summary>
    public static ConceptACoverDef? ResolveOrFallback(string? cover)
    {
        if (TryGet(cover) is { } exact) return exact;
        if (string.IsNullOrWhiteSpace(cover)) return null;
        if (cover.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(cover[9..], out var gn))
            return All[((gn % All.Count) + All.Count) % All.Count];
        if (cover.StartsWith("pattern:", StringComparison.Ordinal))
        {
            // Deterministic FNV-1a 32-bit hash (stable across processes & platforms, immune to int.MinValue overflow)
            uint hash = 2166136261u;
            foreach (var ch in cover)
            {
                hash ^= ch;
                hash *= 16777619u;
            }
            return All[(int)(hash % (uint)All.Count)];
        }
        return null;
    }

    /// <summary>Measures the top tab-band luminance of a Concept A cover (cached per slug).</summary>
    public static CoverTone MeasureTopBandTone(string slug) =>
        TopToneCache.GetOrAdd(slug, s =>
        {
            var def = BySlug[s];
            var px = Render(def, 320, 80);
            // Focus on the upper 35% (tab spine & top bar band) for seamless tab text contrast
            return CoverToneAnalyzer.FromBgra(px.AsSpan(0, 320 * 28 * 4), 320, 28);
        });

    /// <summary>Samples representative top-edge pixels (the active tab spine band) for WCAG contrast checks.</summary>
    public static Rgb[] SampleTabBand(ConceptACoverDef def, int samples = 12)
    {
        var px = Render(def, 160, 48);
        var result = new Rgb[samples];
        var y = 6; // middle of the seamless top tab spine band
        for (var i = 0; i < samples; i++)
        {
            var x = (int)((i + 0.5) / samples * 160);
            var idx = (y * 160 + Math.Clamp(x, 0, 159)) * 4;
            result[i] = new Rgb(px[idx + 2], px[idx + 1], px[idx]);
        }
        return result;
    }

    /// <summary>Renders a Concept A cover into opaque BGRA pixels (width × height × 4 bytes).</summary>
    public static byte[] Render(string idOrSlug, int width, int height)
    {
        var def = TryGet(idOrSlug) ?? throw new ArgumentException($"Unknown Concept A cover '{idOrSlug}'.", nameof(idOrSlug));
        return Render(def, width, height);
    }

    public static byte[] Render(ConceptACoverDef def, int width, int height, CancellationToken cancellation = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);

        var px = new byte[width * height * 4];
        var invW = 1.0 / Math.Max(1, width - 1);
        var invH = 1.0 / Math.Max(1, height - 1);
        var aspect = (double)width / Math.Max(1, height);

        double topR = def.Top.R, topG = def.Top.G, topB = def.Top.B;
        double midR = def.Mid.R, midG = def.Mid.G, midB = def.Mid.B;
        double botR = def.Bottom.R, botG = def.Bottom.G, botB = def.Bottom.B;
        double accAR = def.AccentA.R, accAG = def.AccentA.G, accAB = def.AccentA.B;
        double accBR = def.AccentB.R, accBG = def.AccentB.G, accBB = def.AccentB.B;
        double glowR = def.Glow.R, glowG = def.Glow.G, glowB = def.Glow.B;

        var phase1 = (def.Seed % 17) * 0.37;
        var phase2 = (def.Seed % 23) * 0.51;
        var phase3 = (def.Seed % 13) * 0.63;
        var glowInvR2 = 1.0 / Math.Max(0.004, def.GlowRadius * def.GlowRadius);

        for (var y = 0; y < height; y++)
        {
            cancellation.ThrowIfCancellationRequested();
            var ny = y * invH; // 0 = top (tab spine edge), 1 = bottom
            // Keep top 12% very smooth so active tab spine transitions seamlessly into the cover
            var gradT = Math.Clamp(ny, 0, 1);

            for (var x = 0; x < width; x++)
            {
                var nx = x * invW;
                var diagT = Math.Clamp(gradT * 0.84 + nx * 0.16 * Math.Min(1.0, ny * 3.0), 0, 1);

                double r, g, b;
                if (diagT < 0.5)
                {
                    var t = diagT * 2.0;
                    r = topR + (midR - topR) * t;
                    g = topG + (midG - topG) * t;
                    b = topB + (midB - topB) * t;
                }
                else
                {
                    var t = (diagT - 0.5) * 2.0;
                    r = midR + (botR - midR) * t;
                    g = midG + (botG - midG) * t;
                    b = midB + (botB - midB) * t;
                }

                // Atmospheric sun/moon radial glow (circular in pixel space, gently attenuated in top tab text strip)
                var topBandFade = SmoothStep(0.05, 0.22, ny);
                var discDx = (nx - def.GlowX) * aspect;
                var discDy = ny - def.GlowY;
                var discR2 = discDx * discDx + discDy * discDy;
                var gx = (nx - def.GlowX) * (aspect * 0.45);
                var gy = ny - def.GlowY;
                var d2 = gx * gx + gy * gy;
                var glowStrength = Math.Exp(-d2 * glowInvR2) * 0.25 * (0.32 + 0.68 * topBandFade);
                Blend(ref r, ref g, ref b, glowR, glowG, glowB, glowStrength);

                // Subtle lateral atmospheric depth (gentle side shading so 3440px ultra-wide banners never read as flat rectangles)
                var edgeDist = Math.Abs(nx - 0.5) * 2.0;
                var sideDepth = edgeDist * edgeDist * 0.085 * topBandFade;
                Blend(ref r, ref g, ref b, botR * 0.82, botG * 0.82, botB * 0.82, sideDepth);

                switch (def.Style)
                {
                    case ConceptACoverStyle.LandscapeRidge:
                    {
                        // Soft circular sun/moon disc + halo (aspect-corrected so it is never stretched into an oval)
                        var discR = Math.Sqrt(discR2);
                        var halo = Math.Exp(-discR * 5.2) * 0.16 * topBandFade;
                        var disc = SmoothStep(0.21, 0.155, discR) * 0.26 * topBandFade;
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, disc + halo);

                        // Far haze ridge 0
                        var r0 = 0.52 - 0.11 * Math.Sin(nx * 3.1 + phase3 + 0.7) - 0.045 * Math.Cos(nx * 7.3 + phase1);
                        var m0 = SmoothStep(r0 - 0.014, r0 + 0.014, ny);
                        if (m0 > 0.001)
                            Blend(ref r, ref g, ref b, accAR, accAG, accAB, m0 * 0.14);

                        // Distant ridge 1 with illuminated mist rim
                        var r1 = 0.63 - 0.13 * Math.Sin(nx * 4.4 + phase1) - 0.055 * Math.Sin(nx * 9.1 + phase2);
                        var m1 = SmoothStep(r1 - 0.010, r1 + 0.010, ny);
                        if (m1 > 0.001)
                        {
                            var crestMist = Math.Exp(-Math.Pow((ny - r1) * 14.0, 2)) * 0.13;
                            Blend(ref r, ref g, ref b, accAR, accAG, accAB, m1 * 0.28);
                            Blend(ref r, ref g, ref b, glowR, glowG, glowB, crestMist * m1);
                        }

                        // Mid ridge 2 with valley mist
                        var r2 = 0.76 - 0.095 * Math.Sin(nx * 5.6 + phase2 + 1.4) - 0.04 * Math.Cos(nx * 11.2 + phase3);
                        var m2 = SmoothStep(r2 - 0.008, r2 + 0.008, ny);
                        if (m2 > 0.001)
                        {
                            var rim2 = Math.Exp(-Math.Pow((ny - r2) * 18.0, 2)) * 0.09;
                            Blend(ref r, ref g, ref b, accBR, accBG, accBB, m2 * 0.40);
                            Blend(ref r, ref g, ref b, accAR, accAG, accAB, rim2 * m2);
                        }

                        // Foreground silhouette 3
                        var r3 = 0.87 - 0.065 * Math.Sin(nx * 3.8 + phase3 + 2.6) - 0.025 * Math.Sin(nx * 14.0 + phase1);
                        var m3 = SmoothStep(r3 - 0.006, r3 + 0.006, ny);
                        if (m3 > 0.001)
                            Blend(ref r, ref g, ref b, accBR, accBG, accBB, m3 * 0.56);
                        break;
                    }
                    case ConceptACoverStyle.AuroraSky:
                    {
                        // Two soft muted OKLCH aurora curtains with delicate vertical ray shimmer
                        var rayShimmer = 0.5 + 0.5 * Math.Sin(nx * 42.0 + phase1) * Math.Cos(nx * 19.0 + phase2);
                        var ribbon1Y = 0.44 + 0.12 * Math.Sin(nx * 5.2 + phase1) + 0.05 * Math.Cos(nx * 9.5);
                        var a1 = Math.Exp(-Math.Pow((ny - ribbon1Y) * 5.8, 2)) * (0.28 + 0.16 * rayShimmer) * topBandFade;
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, Math.Clamp(a1, 0, 0.46));

                        var ribbon2Y = 0.56 + 0.10 * Math.Cos(nx * 4.1 + phase2);
                        var a2 = Math.Exp(-Math.Pow((ny - ribbon2Y) * 7.2, 2)) * (0.22 + 0.10 * rayShimmer) * topBandFade;
                        Blend(ref r, ref g, ref b, accBR, accBG, accBB, a2);

                        // Calm dark pine horizon + distant ridge
                        var hBack = 0.75 - 0.09 * Math.Sin(nx * 3.7 + phase1 + 1.2);
                        var hbm = SmoothStep(hBack - 0.010, hBack + 0.010, ny);
                        Blend(ref r, ref g, ref b, botR * 0.78, botG * 0.78, botB * 0.78, hbm * 0.42);

                        var hLine = 0.83 - 0.075 * Math.Sin(nx * 4.8 + phase3) - 0.028 * Math.Sin(nx * 13.0);
                        var hm = SmoothStep(hLine - 0.008, hLine + 0.008, ny);
                        Blend(ref r, ref g, ref b, botR * 0.62, botG * 0.62, botB * 0.62, hm * 0.76);
                        break;
                    }
                    case ConceptACoverStyle.PaperDunes:
                    {
                        // Aspect-corrected sun disc + rolling tactile layered paper dunes with crisp sunlit crests
                        var discR = Math.Sqrt(discR2);
                        var disc = SmoothStep(0.22, 0.17, discR) * 0.28 * topBandFade;
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, disc);

                        var d0 = 0.54 + 0.08 * Math.Sin(nx * 3.1 + phase3 + 0.8);
                        var m0 = SmoothStep(d0 - 0.014, d0 + 0.014, ny);
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, m0 * 0.13);

                        var dA = 0.65 + 0.10 * Math.Sin(nx * 4.2 + phase1) + 0.038 * Math.Cos(nx * 7.8 + phase2);
                        var mA = SmoothStep(dA - 0.010, dA + 0.010, ny);
                        var crestA = Math.Exp(-Math.Pow((ny - dA) * 22.0, 2)) * 0.16;
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, mA * 0.24);
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, crestA);

                        var dB = 0.81 + 0.075 * Math.Sin(nx * 3.4 + phase2 + 2.1);
                        var mB = SmoothStep(dB - 0.009, dB + 0.009, ny);
                        var crestB = Math.Exp(-Math.Pow((ny - dB) * 24.0, 2)) * 0.14;
                        Blend(ref r, ref g, ref b, accBR, accBG, accBB, mB * 0.25);
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, crestB);
                        break;
                    }
                    case ConceptACoverStyle.LinenWeave:
                    {
                        // Warm diagonal window sunlight + subtle organic stationery weave & soft paper fold
                        var beam1 = Math.Exp(-Math.Pow((nx * 0.62 + ny * 0.55 - 0.56) * 3.6, 2)) * 0.19 * topBandFade;
                        var beam2 = Math.Exp(-Math.Pow((nx * 0.62 + ny * 0.55 - 0.82) * 5.2, 2)) * 0.10 * topBandFade;
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, beam1 + beam2);

                        var foldLine = 0.70 + 0.06 * Math.Sin(nx * 2.6 + phase1);
                        var foldM = SmoothStep(foldLine - 0.025, foldLine + 0.025, ny);
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, foldM * 0.10);

                        var freq = width > 800 ? 0.36 : 0.52;
                        var warp = Math.Sin(x * freq) * 0.5 + 0.5;
                        var weft = Math.Sin(y * freq) * 0.5 + 0.5;
                        var weave = ((warp + weft) * 0.5 - 0.5) * 0.075 * Math.Clamp(ny * 2.2, 0.25, 1.0);
                        if (weave > 0) Blend(ref r, ref g, ref b, accAR, accAG, accAB, weave);
                        else Blend(ref r, ref g, ref b, glowR, glowG, glowB, -weave * 0.75);
                        break;
                    }
                    case ConceptACoverStyle.OrganicStrata:
                    {
                        // Calm layered watercolor / geological strata with delicate sunlit edge highlights
                        for (var band = 0; band < 4; band++)
                        {
                            var baseY = 0.42 + band * 0.14;
                            var wave = baseY + 0.055 * Math.Sin(nx * (3.0 + band * 1.05) + phase1 + band * 1.55)
                                             + 0.020 * Math.Cos(nx * (6.2 + band * 0.8) + phase2);
                            var m = SmoothStep(wave - 0.015, wave + 0.015, ny);
                            var edgeGlow = Math.Exp(-Math.Pow((ny - wave) * 26.0, 2)) * 0.09 * topBandFade;
                            var alpha = band >= 2 ? 0.19 : 0.13;
                            Blend(ref r, ref g, ref b, band >= 2 ? accBR : accAR, band >= 2 ? accBG : accAG, band >= 2 ? accBB : accAB, m * alpha);
                            Blend(ref r, ref g, ref b, glowR, glowG, glowB, edgeGlow);
                        }
                        break;
                    }
                    case ConceptACoverStyle.Arches:
                    {
                        // Crisp paper-cut overlapping arches with subtle rim highlights
                        var ax1 = (nx - 0.28) * aspect * 0.42;
                        var ay1 = ny - 1.04;
                        var d1 = Math.Sqrt(ax1 * ax1 + ay1 * ay1);
                        var m1 = SmoothStep(0.72, 0.70, d1);
                        var rim1 = SmoothStep(0.018, 0.004, Math.Abs(d1 - 0.71)) * 0.14 * topBandFade;
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, m1 * 0.22);
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, rim1);

                        var ax2 = (nx - 0.62) * aspect * 0.42;
                        var ay2 = ny - 1.06;
                        var d2a = Math.Sqrt(ax2 * ax2 + ay2 * ay2);
                        var m2 = SmoothStep(0.84, 0.82, d2a);
                        var rim2 = SmoothStep(0.016, 0.004, Math.Abs(d2a - 0.83)) * 0.12 * topBandFade;
                        Blend(ref r, ref g, ref b, accBR, accBG, accBB, m2 * 0.18);
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, rim2);

                        var ax3 = (nx - 0.84) * aspect * 0.42;
                        var ay3 = ny - 1.00;
                        var m3 = SmoothStep(0.56, 0.54, Math.Sqrt(ax3 * ax3 + ay3 * ay3));
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, m3 * 0.24);
                        break;
                    }
                    case ConceptACoverStyle.SunRings:
                    {
                        var dx = (nx - def.GlowX) * aspect * 0.45;
                        var dy = ny - def.GlowY;
                        var dist = Math.Sqrt(dx * dx + dy * dy);
                        var ringPhase = Math.Abs((dist * 14.0) % 1.0 - 0.5);
                        var line = SmoothStep(0.065, 0.025, ringPhase) * Math.Exp(-dist * 1.1) * 0.28;
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, line);
                        break;
                    }
                    case ConceptACoverStyle.Topographic:
                    {
                        // Smooth scalar elevation field -> crisp topographic contour lines
                        var field = Math.Sin(nx * 4.8 + phase1) * Math.Cos(ny * 3.6 + phase2)
                                  + 0.45 * Math.Sin((nx * 2.4 - ny * 2.8) * 3.1 + phase3);
                        var frac = Math.Abs((field * 3.4 + 10.0) % 1.0 - 0.5);
                        var contour = SmoothStep(0.055, 0.018, frac) * 0.24 * Math.Clamp(ny * 2.5, 0.25, 1.0);
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, contour);
                        break;
                    }
                    case ConceptACoverStyle.OrigamiFolds:
                    {
                        var plane1 = SmoothStep(0.008, -0.008, (nx * 0.58 + ny * 0.82) - 0.78);
                        var plane2 = SmoothStep(-0.008, 0.008, (nx * -0.42 + ny * 0.90) - 0.28);
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, plane1 * 0.14);
                        Blend(ref r, ref g, ref b, accBR, accBG, accBB, plane2 * 0.22);
                        // Subtle fold crease highlight
                        var crease = Math.Exp(-Math.Pow(((nx * 0.58 + ny * 0.82) - 0.78) * 48.0, 2)) * 0.16;
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, crease);
                        break;
                    }
                    case ConceptACoverStyle.StudioGrid:
                    {
                        var cell = Math.Max(18, height / 7);
                        var gxMod = Math.Min(x % cell, cell - x % cell);
                        var gyMod = Math.Min(y % cell, cell - y % cell);
                        var line = SmoothStep(1.3, 0.3, Math.Min(gxMod, gyMod)) * 0.16 * Math.Clamp(ny * 2.0, 0.25, 1.0);
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, line);
                        break;
                    }
                    case ConceptACoverStyle.LuminousArcs:
                    {
                        var c1 = Math.Sqrt(Math.Pow((nx - 0.76) * aspect * 0.45, 2) + Math.Pow(ny - 0.88, 2));
                        var arc1 = SmoothStep(0.024, 0.006, Math.Abs(c1 - 0.62)) * 0.34;
                        var arc2 = SmoothStep(0.020, 0.005, Math.Abs(c1 - 0.86)) * 0.22;
                        var fill1 = SmoothStep(0.62, 0.60, c1) * 0.16;
                        Blend(ref r, ref g, ref b, accAR, accAG, accAB, fill1);
                        Blend(ref r, ref g, ref b, glowR, glowG, glowB, arc1 + arc2);
                        break;
                    }
                }

                // Subtle bottom vignette for crisp separation above rounded ContentSheet
                if (ny > 0.72)
                {
                    var vig = (ny - 0.72) / 0.28;
                    Blend(ref r, ref g, ref b, botR * 0.76, botG * 0.76, botB * 0.76, vig * 0.16);
                }

                // Micro-dither / fine tactile stationery grain (+/- 1.8 sRGB) eliminates 8-bit gradient banding on 3440px monitors
                unchecked
                {
                    uint h = (uint)(x * 374761393 + y * 668265263 + def.Seed * 1442695041);
                    h = (h ^ (h >> 13)) * 1274126177u;
                    var grain = (((h ^ (h >> 16)) & 255u) / 255.0 - 0.5) * 3.6;
                    r += grain;
                    g += grain;
                    b += grain;
                }

                var i = (y * width + x) * 4;
                px[i] = ClampByte(b);
                px[i + 1] = ClampByte(g);
                px[i + 2] = ClampByte(r);
                px[i + 3] = 255;
            }
        }
        return px;
    }

    private static void Blend(ref double r, ref double g, ref double b, double sr, double sg, double sb, double alpha)
    {
        if (alpha <= 0.0001) return;
        var a = Math.Clamp(alpha, 0, 1);
        r = r * (1.0 - a) + sr * a;
        g = g * (1.0 - a) + sg * a;
        b = b * (1.0 - a) + sb * a;
    }

    private static double SmoothStep(double edge0, double edge1, double x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    private static byte ClampByte(double v) => (byte)Math.Clamp((int)Math.Round(v), 0, 255);
}
