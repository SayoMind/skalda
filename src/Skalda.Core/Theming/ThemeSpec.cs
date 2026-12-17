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
        Make("Aurora", ["#7C5CFF", "#4CC9F0", "#4ADE80"], HarmonyMode.Analogous, 135),
        Make("Sunset", ["#FF7A59", "#FF4D8D", "#FFB347"], HarmonyMode.Analogous, 120),
        Make("Ocean", ["#2B8CFF", "#00C2B8", "#6C7CFF"], HarmonyMode.Analogous, 160),
        Make("Forest", ["#3FA66B", "#B7C94A", "#2E8B8B"], HarmonyMode.Analogous, 100),
        Make("Rose & Teal", ["#FF5C8A", "#2EC4B6"], HarmonyMode.Complementary, 145),
        Make("Triad", ["#FF5C5C", "#5CFF8A", "#5C7CFF"], HarmonyMode.Triadic, 135),
        Make("Split", ["#F59E0B", "#3B82F6", "#A855F7"], HarmonyMode.SplitComplementary, 150),
        Make("Graphite", ["#8A94A6", "#6B7280", "#9CA3AF"], HarmonyMode.Custom, 135, intensity: 0.15),
    ];

    private static ThemeSpec Make(string name, string[] colors, HarmonyMode harmony, double angle, double intensity = 0.6) =>
        new ThemeSpec { Name = name, Colors = [.. colors], Harmony = harmony, Angle = angle, Intensity = intensity, Grain = 0.0, Enabled = true }.Normalize();
}
