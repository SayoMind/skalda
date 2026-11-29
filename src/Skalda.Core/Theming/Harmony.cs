namespace Skalda.Core.Theming;

/// <summary>Color harmony rules: the hue offsets of points 2 and 3 from point 1 (the anchor).</summary>
public static class Harmony
{
    /// <summary>Hue offsets in degrees for up to three points; <see cref="HarmonyMode.Custom"/> has none (points move freely).</summary>
    public static IReadOnlyList<double> Offsets(HarmonyMode mode) => mode switch
    {
        HarmonyMode.Analogous => [0, 30, -30],
        HarmonyMode.Complementary => [0, 180, 20],
        HarmonyMode.SplitComplementary => [0, 150, 210],
        HarmonyMode.Triadic => [0, 120, 240],
        _ => [0, 0, 0],
    };

    /// <summary>
    /// Rewrites the colors so that they follow the rule. The anchor (first color) keeps its hue and chroma; the others take its
    /// chroma and the rule's hue offsets, and keep their own lightness. A no-op for Custom.
    /// </summary>
    public static void Apply(ThemeSpec spec)
    {
        if (spec.Harmony == HarmonyMode.Custom || spec.Colors.Count == 0) return;
        var anchor = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[0]));
        var offsets = Offsets(spec.Harmony);
        for (var i = 1; i < spec.Colors.Count; i++)
        {
            var own = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[i]));
            spec.Colors[i] = ColorSpace.ToRgb(new Oklch(own.L, anchor.C, ColorSpace.NormalizeHue(anchor.H + offsets[i]))).Hex;
        }
    }

    /// <summary>
    /// The user dragged point <paramref name="index"/> to a new color. In a harmony mode the whole group follows (the anchor is
    /// moved so that the dragged point keeps its rule offset); in Custom only that point changes.
    /// </summary>
    public static void MovePoint(ThemeSpec spec, int index, Rgb color)
    {
        if (index < 0 || index >= spec.Colors.Count) return;
        if (spec.Harmony == HarmonyMode.Custom || spec.Colors.Count == 1)
        {
            spec.Colors[index] = color.Hex;
            return;
        }
        var moved = ColorSpace.ToOklch(color);
        var anchorHue = ColorSpace.NormalizeHue(moved.H - Offsets(spec.Harmony)[index]);
        var anchorOld = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[0]));
        spec.Colors[0] = ColorSpace.ToRgb(new Oklch(index == 0 ? moved.L : anchorOld.L, moved.C, anchorHue)).Hex;
        if (index != 0) spec.Colors[index] = color.Hex;
        Apply(spec);
        if (index != 0) spec.Colors[index] = ColorSpace.ToRgb(new Oklch(moved.L, moved.C, ColorSpace.NormalizeHue(anchorHue + Offsets(spec.Harmony)[index]))).Hex;
    }

    /// <summary>Adds a point (up to three) in the harmony's next slot, or a neighbor hue in Custom. Returns false at the limit.</summary>
    public static bool AddPoint(ThemeSpec spec)
    {
        if (spec.Colors.Count >= ThemeSpec.MaxPoints) return false;
        var anchor = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[0]));
        var offset = spec.Harmony == HarmonyMode.Custom ? 40 * spec.Colors.Count : Offsets(spec.Harmony)[spec.Colors.Count];
        spec.Colors.Add(ColorSpace.ToRgb(new Oklch(anchor.L, anchor.C, ColorSpace.NormalizeHue(anchor.H + offset))).Hex);
        return true;
    }

    /// <summary>Removes a point (never the last one). Returns false when only one is left.</summary>
    public static bool RemovePoint(ThemeSpec spec, int index)
    {
        if (spec.Colors.Count <= ThemeSpec.MinPoints || index < 0 || index >= spec.Colors.Count) return false;
        spec.Colors.RemoveAt(index);
        return true;
    }
}
