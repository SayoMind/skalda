using System.Text.Json;
using System.Text.Json.Serialization;

namespace Skalda.Core.Theming;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HarmonyMode { Analogous, Complementary, SplitComplementary, Triadic, Custom }

/// <summary>Where the gradient is painted: only the window frame (title bar and sidebar), or softly under the whole workspace.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GradientZone { Frame, Workspace }

/// <summary>
/// A user theme: one to three colors, how they relate, and how the gradient is drawn. Only hue and chroma of the colors matter:
/// lightness is recomputed for the light or dark theme by <see cref="GradientEngine"/>. The JSON form is what users save and share.
/// </summary>
public sealed class ThemeSpec
{
    public const int MinPoints = 1, MaxPoints = 3;
    public const double MaxGrain = 0.15;
    public const string DefaultPointHex = "#7C5CFF";

    [JsonPropertyName("name")] public string Name { get; set; } = "Custom";
    /// <summary>1–3 colors as <c>#RRGGBB</c>.</summary>
    [JsonPropertyName("colors")] public List<string> Colors { get; set; } = [DefaultPointHex, "#FF7AC6", "#4CC9F0"];
    [JsonPropertyName("harmony")] public HarmonyMode Harmony { get; set; } = HarmonyMode.Analogous;
    /// <summary>Gradient direction in degrees (0 = left to right, 90 = top to bottom).</summary>
    [JsonPropertyName("angle")] public double Angle { get; set; } = 135;
    /// <summary>Position of the middle stop, 0.15..0.85 (the distribution of the gradient).</summary>
    [JsonPropertyName("spread")] public double Spread { get; set; } = 0.5;
    /// <summary>Color intensity 0..1 (0.5 keeps the colors as picked).</summary>
    [JsonPropertyName("intensity")] public double Intensity { get; set; } = 0.6;
    /// <summary>Noise overlay 0..0.15 (slider range; off by default for clean profiles).</summary>
    [JsonPropertyName("grain")] public double Grain { get; set; } = 0.0;
    [JsonPropertyName("zone")] public GradientZone Zone { get; set; } = GradientZone.Frame;
    /// <summary>Master switch: false = no gradient, the plain system theme.</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }

    public ThemeSpec Clone() => new()
    {
        Name = Name, Colors = [.. Colors], Harmony = Harmony, Angle = Angle, Spread = Spread, Intensity = Intensity,
        Grain = Grain, Zone = Zone, Enabled = Enabled,
    };

    /// <summary>Brings every value into its valid range and every color into <c>#RRGGBB</c> (invalid colors are dropped).</summary>
    public ThemeSpec Normalize()
    {
        Colors = [.. (Colors ?? []).Select(c => Rgb.TryParse(c, out var rgb) ? rgb.Hex : null).Where(c => c is not null).Cast<string>().Take(MaxPoints)];
        if (Colors.Count < MinPoints) Colors = [DefaultPointHex];
        if (!Enum.IsDefined(Harmony)) Harmony = HarmonyMode.Custom;
        Angle = double.IsFinite(Angle) ? ColorSpace.NormalizeHue(Angle) : 135;
        Spread = double.IsFinite(Spread) ? Math.Clamp(Spread, 0.15, 0.85) : 0.5;
        Intensity = double.IsFinite(Intensity) ? Math.Clamp(Intensity, 0, 1) : 0.6;
        Grain = double.IsFinite(Grain) ? Math.Clamp(Grain, 0, MaxGrain) : 0;
        if (!Enum.IsDefined(Zone)) Zone = GradientZone.Frame;
        Name = string.IsNullOrWhiteSpace(Name) ? "Custom" : Name.Trim()[..Math.Min(Name.Trim().Length, 60)];
        return this;
    }
}

/// <summary>Reads and writes the shareable JSON form of a <see cref="ThemeSpec"/>.</summary>
public static class ThemeSerializer
{
    public const string Format = "skalda-theme";
    public const int Version = 1;
    public const int MaxBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed class Envelope
    {
        [JsonPropertyName("format")] public string Format { get; set; } = ThemeSerializer.Format;
        [JsonPropertyName("version")] public int Version { get; set; } = ThemeSerializer.Version;
        [JsonPropertyName("theme")] public ThemeSpec? Theme { get; set; }
    }

    public static string ToJson(ThemeSpec spec) =>
        JsonSerializer.Serialize(new Envelope { Theme = spec.Clone().Normalize() }, Options);

    /// <summary>Parses a theme file. Never throws: returns false (with a reason key) for foreign, too large or broken input.</summary>
    public static bool TryParse(string? json, out ThemeSpec spec, out string error)
    {
        spec = new ThemeSpec();
        error = "";
        if (string.IsNullOrWhiteSpace(json)) { error = "empty"; return false; }
        if (json.Length > MaxBytes) { error = "too-large"; return false; }
        try
        {
            var env = JsonSerializer.Deserialize<Envelope>(json, Options);
            if (env?.Format != Format || env.Theme is null) { error = "not-a-theme"; return false; }
            if (env.Version > Version) { error = "newer-version"; return false; }
            spec = env.Theme.Normalize();
            return true;
        }
        catch (JsonException) { error = "invalid-json"; return false; }
        catch (NotSupportedException) { error = "invalid-json"; return false; }
    }
}

/// <summary>Built-in palettes. Each one is a complete <see cref="ThemeSpec"/>.</summary>
public static class ThemePresets
{
    public static IReadOnlyList<ThemeSpec> All { get; } =
    [
        Make("Cranberry", ["#B3434E", "#AE4B2B", "#C28B38"], HarmonyMode.Analogous, 135, intensity: 0.48),
        Make("Rowan", ["#AE4B2B", "#C28B38", "#D9A47C"], HarmonyMode.Analogous, 125, intensity: 0.50),
        Make("Ochre", ["#915F00", "#C28B38", "#B36A3E"], HarmonyMode.Analogous, 120, intensity: 0.46),
        Make("Pine Moss", ["#2E7747", "#58A06D", "#2AA0A1"], HarmonyMode.Analogous, 115, intensity: 0.48),
        Make("Fjord Teal", ["#007577", "#356CA6", "#58A06D"], HarmonyMode.Analogous, 150, intensity: 0.50),
        Make("Storm Slate", ["#356CA6", "#5F95CF", "#75665D"], HarmonyMode.Analogous, 145, intensity: 0.42),
        Make("Damson Plum", ["#8D5496", "#B3434E", "#5F95CF"], HarmonyMode.Analogous, 140, intensity: 0.48),
        Make("Warm Espresso", ["#75665D", "#9E8E84", "#B2A89C"], HarmonyMode.Custom, 135, intensity: 0.16),
    ];

    private static ThemeSpec Make(string name, string[] colors, HarmonyMode harmony, double angle, double intensity = 0.6) =>
        new ThemeSpec { Name = name, Colors = [.. colors], Harmony = harmony, Angle = angle, Intensity = intensity, Grain = 0.0, Enabled = true }.Normalize();
}
