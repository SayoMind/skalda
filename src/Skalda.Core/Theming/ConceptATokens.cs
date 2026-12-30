namespace Skalda.Core.Theming;

/// <summary>Six-level surface and ink ladder for Concept A ("Warm Tactile Paper &amp; Index Stack").</summary>
public sealed record ConceptASurfaceLadder(
    Rgb WindowBackdrop,
    Rgb RailPlateGlass,
    byte RailPlateGlassAlpha,
    Rgb RailPlateMatte,
    Rgb InactiveTabSpine,
    Rgb InactiveTabHover,
    Rgb Sheet,
    Rgb ElevatedCard,
    Rgb RecessedWell,
    Rgb InkPrimary,
    Rgb InkSecondary,
    Rgb InkTertiary,
    Rgb BorderBase,
    byte BorderAlphaGlass,
    byte BorderAlphaMatte,
    Rgb HoverOverlay,
    byte HoverAlpha,
    byte PressedAlpha,
    byte BlockHoverAlpha);

/// <summary>One curated Concept A OKLCH accent preset with Light and Dark WCAG AA calibrated stops.</summary>
public sealed record ConceptAAccentPreset(
    string Id,
    string Name,
    double Hue,
    double LightChroma,
    double DarkChroma,
    Rgb LightFill,
    Rgb LightOnAccent,
    Rgb DarkFill,
    Rgb DarkOnAccent);

/// <summary>Semantic P2P and collaboration status colors calibrated for Concept A Light and Dark themes.</summary>
public sealed record ConceptASemanticPalette(
    Rgb Live,
    Rgb Reconnecting,
    Rgb Offline,
    Rgb Error,
    Rgb Synced);

/// <summary>
/// Canonical Concept A ("Warm Tactile Paper &amp; Index Stack") design tokens mirrored by
/// <c>docs/design/design-tokens.json</c> for parity across Windows (WinUI 3) and Android (Jetpack Compose).
/// </summary>
public static class ConceptATokens
{
    // Logical pixels. Keep these shared component measures in sync with design-tokens.json.
    public const double CardRadius = 8;
    public const double CardGap = 8;
    public const double BoardLanePadding = 8;
    public const double BoardLaneWidth = 212;
    public const double BoardLaneGap = 12;
    public const double PickerRowHeight = 50;
    public const double PickerMaxHeight = 6 * PickerRowHeight + 10;
    public const double TabFadeWidth = 12;

    public static readonly ConceptASurfaceLadder Light = new(
        WindowBackdrop: new(0xE9, 0xE2, 0xD7),
        RailPlateGlass: new(0xF1, 0xEB, 0xE1),
        RailPlateGlassAlpha: 214, // ~84%
        RailPlateMatte: new(0xF1, 0xEB, 0xE1),
        InactiveTabSpine: new(0xF1, 0xEB, 0xE1),
        InactiveTabHover: new(0xF6, 0xF1, 0xE9),
        Sheet: new(0xFA, 0xF7, 0xF1),
        ElevatedCard: new(0xF3, 0xED, 0xE3),
        RecessedWell: new(0xEF, 0xE8, 0xDC),
        InkPrimary: new(0x24, 0x1E, 0x1A),
        InkSecondary: new(0x63, 0x5A, 0x52),
        InkTertiary: new(0x7B, 0x70, 0x66),
        BorderBase: new(0x36, 0x2A, 0x20),
        BorderAlphaGlass: 26, // ~10%
        BorderAlphaMatte: 36, // ~14%
        HoverOverlay: new(0x36, 0x2A, 0x20),
        HoverAlpha: 22,       // ~8.8%
        PressedAlpha: 34,     // ~13.5%
        BlockHoverAlpha: 13); // ~5.2%

    public static readonly ConceptASurfaceLadder Dark = new(
        WindowBackdrop: new(0x14, 0x11, 0x0F),
        RailPlateGlass: new(0x2F, 0x29, 0x24),
        RailPlateGlassAlpha: 214, // ~84%
        RailPlateMatte: new(0x2F, 0x29, 0x24),
        InactiveTabSpine: new(0x1D, 0x18, 0x15),
        InactiveTabHover: new(0x24, 0x1E, 0x1A),
        Sheet: new(0x25, 0x20, 0x1C),
        ElevatedCard: new(0x2F, 0x29, 0x24),
        RecessedWell: new(0x1B, 0x17, 0x14),
        InkPrimary: new(0xED, 0xE6, 0xDC),
        InkSecondary: new(0xB2, 0xA8, 0x9C),
        InkTertiary: new(0x96, 0x8C, 0x81),
        BorderBase: new(0xF5, 0xE7, 0xD4),
        BorderAlphaGlass: 26, // ~10%
        BorderAlphaMatte: 33, // ~13%
        HoverOverlay: new(0xF5, 0xE7, 0xD4),
        HoverAlpha: 27,       // ~10.5%
        PressedAlpha: 40,     // ~15.5%
        BlockHoverAlpha: 15); // ~6.0%

    public static ConceptASurfaceLadder ForTheme(bool dark) => dark ? Dark : Light;

    public static readonly ConceptASemanticPalette LightSemantic = new(
        Live: new(0x2A, 0x79, 0x46),
        Reconnecting: new(0x94, 0x5F, 0x00),
        Offline: new(0x71, 0x69, 0x63),
        Error: new(0xB7, 0x44, 0x43),
        Synced: new(0x00, 0x77, 0x75));

    public static readonly ConceptASemanticPalette DarkSemantic = new(
        Live: new(0x58, 0xA5, 0x6F),
        Reconnecting: new(0xC5, 0x8A, 0x35),
        Offline: new(0x9C, 0x94, 0x8D),
        Error: new(0xE9, 0x71, 0x6C),
        Synced: new(0x31, 0xA5, 0xA1));

    public static ConceptASemanticPalette SemanticForTheme(bool dark) => dark ? DarkSemantic : LightSemantic;

    /// <summary>Warm paper light ink for dark fills, and warm espresso ink for light fills.</summary>
    public static readonly Rgb OnDarkFillInk = new(0xFA, 0xF7, 0xF1);
    public static readonly Rgb OnLightFillInk = new(0x1A, 0x14, 0x12);

    /// <summary>Eight curated autumn/forest stationery accents (all >= 5.1:1 WCAG AA on default paper and fill).</summary>
    public static IReadOnlyList<ConceptAAccentPreset> Accents { get; } =
    [
        new("cranberry", "Cranberry",   18,  0.145, 0.132, new(0xB3, 0x43, 0x4E), OnDarkFillInk, new(0xDB, 0x71, 0x77), OnLightFillInk),
        new("rowan",     "Rowan",       38,  0.138, 0.128, new(0xAE, 0x4B, 0x2B), OnDarkFillInk, new(0xD7, 0x77, 0x59), OnLightFillInk),
        new("ochre",     "Ochre",       74,  0.115, 0.118, new(0x91, 0x5F, 0x00), OnDarkFillInk, new(0xBD, 0x87, 0x34), OnLightFillInk),
        new("moss",      "Pine Moss",   152, 0.106, 0.105, new(0x2E, 0x77, 0x47), OnDarkFillInk, new(0x58, 0xA0, 0x6D), OnLightFillInk),
        new("ladoga",    "Fjord Teal",  196, 0.102, 0.100, new(0x00, 0x75, 0x77), OnDarkFillInk, new(0x2A, 0xA0, 0xA1), OnLightFillInk),
        new("slate",     "Storm Slate", 252, 0.110, 0.105, new(0x35, 0x6C, 0xA6), OnDarkFillInk, new(0x5F, 0x95, 0xCF), OnLightFillInk),
        new("plum",      "Damson Plum", 322, 0.118, 0.112, new(0x8D, 0x54, 0x96), OnDarkFillInk, new(0xB5, 0x7D, 0xBE), OnLightFillInk),
        new("espresso",  "Espresso",    55,  0.024, 0.024, new(0x75, 0x66, 0x5D), OnDarkFillInk, new(0x9E, 0x8E, 0x84), OnLightFillInk),
    ];

    public static ConceptAAccentPreset DefaultAccent => Accents[0];

    public const string CustomAccentPrefix = "custom:";

    /// <summary>Normalizes a persisted accent setting (one of the 8 preset ids or <c>custom:#RRGGBB</c>).</summary>
    public static string NormalizeAccentId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return DefaultAccent.Id;
        var trimmed = value.Trim();
        foreach (var preset in Accents)
        {
            if (string.Equals(preset.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                return preset.Id;
        }
        if (trimmed.StartsWith(CustomAccentPrefix, StringComparison.OrdinalIgnoreCase) &&
            Rgb.TryParse(trimmed[CustomAccentPrefix.Length..], out var rgb))
        {
            return CustomAccentPrefix + rgb.Hex;
        }
        if (Rgb.TryParse(trimmed, out var rawRgb))
            return CustomAccentPrefix + rawRgb.Hex;
        return DefaultAccent.Id;
    }

    /// <summary>
    /// Resolves a normalized accent setting into WCAG AA calibrated Light or Dark stops (fill, hover, pressed,
    /// on-accent ink, and primary accent text on the default sheet).
    /// </summary>
    public static (Rgb Fill, Rgb Hover, Rgb Pressed, Rgb OnAccent, Rgb TextOnSheet) ResolveAccentStops(string? accentSetting, bool dark)
    {
        var normalized = NormalizeAccentId(accentSetting);
        var sheet = ForTheme(dark).Sheet;
        Rgb fill;
        Rgb onAccent;
        if (normalized.StartsWith(CustomAccentPrefix, StringComparison.Ordinal) &&
            Rgb.TryParse(normalized[CustomAccentPrefix.Length..], out var seed))
        {
            (fill, onAccent) = AdaptCustomAccent(seed, sheet, dark, minRatio: 5.0);
        }
        else
        {
            var preset = Accents.FirstOrDefault(a => string.Equals(a.Id, normalized, StringComparison.OrdinalIgnoreCase)) ?? DefaultAccent;
            fill = dark ? preset.DarkFill : preset.LightFill;
            onAccent = dark ? preset.DarkOnAccent : preset.LightOnAccent;
        }

        var hover = dark
            ? ColorSpace.Mix(fill, new Rgb(255, 255, 255), 0.10)
            : ColorSpace.Mix(fill, new Rgb(0, 0, 0), 0.11);
        var pressed = dark
            ? ColorSpace.Mix(fill, new Rgb(0, 0, 0), 0.12)
            : ColorSpace.Mix(fill, new Rgb(0, 0, 0), 0.22);
        var textOnSheet = AdaptiveContrastEngine.AdaptAccentForContrast(fill, sheet, Wcag.AaNormalText);
        return (fill, hover, pressed, onAccent, textOnSheet);
    }

    /// <summary>Six-color warm OKLCH Presence peer palette (adapted per sheet via AdaptiveContrastEngine).</summary>
    public static IReadOnlyList<string> PresencePaletteHex { get; } =
    [
        "#C78D37", // Ochre
        "#DE7C80", // Cranberry
        "#57A96B", // Moss
        "#559EDF", // Slate
        "#BA84CF", // Plum
        "#DB815D", // Terracotta
    ];

    /// <summary>Warm stationery database select chip colors (harmonized with Concept A paper).</summary>
    public static IReadOnlyDictionary<string, Rgb> DatabaseTagColors { get; } = new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase)
    {
        ["gray"] = new(0x75, 0x66, 0x5D),
        ["brown"] = new(0x9B, 0x6A, 0x49),
        ["orange"] = new(0xB3, 0x56, 0x2D),
        ["yellow"] = new(0x9A, 0x6C, 0x12),
        ["green"] = new(0x2E, 0x77, 0x47),
        ["blue"] = new(0x35, 0x6C, 0xA6),
        ["purple"] = new(0x8D, 0x54, 0x96),
        ["pink"] = new(0xAD, 0x46, 0x62),
        ["red"] = new(0xB3, 0x43, 0x4E),
    };

    /// <summary>
    /// Adapts an arbitrary custom seed color in OKLCH to guarantee WCAG AA contrast (&gt;= <paramref name="minRatio"/>)
    /// against <paramref name="sheet"/> and returns the matching high-contrast <c>OnAccent</c> ink.
    /// </summary>
    public static (Rgb Fill, Rgb OnAccent) AdaptCustomAccent(Rgb seed, Rgb sheet, bool dark, double minRatio = 5.0)
    {
        var lch = ColorSpace.ToOklch(seed);
        var hue = lch.C < 0.008 ? 55.0 : lch.H;
        var chroma = lch.C < 0.008 ? 0.022 : Math.Min(lch.C, dark ? 0.138 : 0.148);
        var target = ColorSpace.ToRgb(new Oklch(dark ? 0.67 : 0.53, chroma, hue));
        var adapted = AdaptiveContrastEngine.AdaptAccentForContrast(target, sheet, minRatio);
        var onAccent = Wcag.Contrast(OnDarkFillInk, adapted) >= Wcag.Contrast(OnLightFillInk, adapted)
            ? OnDarkFillInk
            : OnLightFillInk;
        if (Wcag.Contrast(onAccent, adapted) < Wcag.AaNormalText)
            onAccent = AdaptiveContrastEngine.SelectBestInk([adapted], Wcag.AaNormalText);
        return (adapted, onAccent);
    }
}
