using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public class ColorSpaceTests
{
    [Theory]
    [InlineData("#FFFFFF", 1.0, 0.0)]
    [InlineData("#000000", 0.0, 0.0)]
    public void White_and_black_have_known_lightness(string hex, double l, double c)
    {
        var lch = ColorSpace.ToOklch(Rgb.Parse(hex));
        Assert.Equal(l, lch.L, 3);
        Assert.Equal(c, lch.C, 3);
    }

    [Fact]
    public void Pure_red_matches_the_reference_oklch_values()
    {
        // Reference (Ottosson / CSS Color 4): red = oklch(0.628 0.2577 29.23)
        var lch = ColorSpace.ToOklch(Rgb.Parse("#FF0000"));
        Assert.Equal(0.628, lch.L, 2);
        Assert.Equal(0.258, lch.C, 2);
        Assert.Equal(29.2, lch.H, 0);
    }

    [Theory]
    [InlineData("#7C5CFF")] [InlineData("#FF7AC6")] [InlineData("#4CC9F0")] [InlineData("#808080")] [InlineData("#123456")] [InlineData("#FEDCBA")]
    public void Roundtrip_through_oklch_is_stable(string hex)
    {
        var c = Rgb.Parse(hex);
        var back = ColorSpace.ToRgb(ColorSpace.ToOklch(c));
        Assert.True(Math.Abs(c.R - back.R) <= 1 && Math.Abs(c.G - back.G) <= 1 && Math.Abs(c.B - back.B) <= 1, $"{c.Hex} -> {back.Hex}");
    }

    [Fact]
    public void Out_of_gamut_colors_keep_lightness_and_hue_and_lose_chroma()
    {
        var rgb = ColorSpace.ToRgb(new Oklch(0.9, 0.35, 150));
        var lch = ColorSpace.ToOklch(rgb);
        Assert.Equal(0.9, lch.L, 1);
        Assert.True(lch.C < 0.35);
        Assert.True(Math.Abs(ColorSpace.HueDelta(lch.H, 150)) < 5);
    }

    [Fact]
    public void MaxChroma_is_inside_the_gamut_and_zero_at_the_extremes()
    {
        Assert.True(ColorSpace.MaxChroma(0.7, 30) > 0.1);
        Assert.True(ColorSpace.MaxChroma(0.999, 30) < 0.02);
        Assert.True(ColorSpace.MaxChroma(0.02, 30) < ColorSpace.MaxChroma(0.7, 30) / 3);
    }

    [Theory]
    [InlineData(-30, 330)] [InlineData(370, 10)] [InlineData(360, 0)] [InlineData(0, 0)]
    public void Hue_normalizes(double input, double expected) => Assert.Equal(expected, ColorSpace.NormalizeHue(input), 6);

    [Theory]
    [InlineData(350, 10, -20)] [InlineData(10, 350, 20)] [InlineData(90, 90, 0)]
    public void Hue_delta_takes_the_short_way(double a, double b, double expected) => Assert.Equal(expected, ColorSpace.HueDelta(a, b), 6);

    [Fact]
    public void Mix_endpoints_and_perceptual_midpoint()
    {
        var a = Rgb.Parse("#0000FF");
        var b = Rgb.Parse("#FFFF00");
        Assert.Equal(a, ColorSpace.Mix(a, b, 0));
        Assert.Equal(b, ColorSpace.Mix(a, b, 1));
        var mid = ColorSpace.ToOklch(ColorSpace.Mix(a, b, 0.5));
        Assert.Equal((ColorSpace.ToOklch(a).L + ColorSpace.ToOklch(b).L) / 2, mid.L, 1);
    }

    [Theory]
    [InlineData("#abc", "#AABBCC")] [InlineData("123456", "#123456")] [InlineData(" #ff00AA ", "#FF00AA")]
    public void Hex_parses(string text, string expected) => Assert.Equal(expected, Rgb.Parse(text).Hex);

    [Theory]
    [InlineData("")] [InlineData(null)] [InlineData("#12")] [InlineData("#GGGGGG")] [InlineData("#1234567")]
    public void Bad_hex_is_rejected(string? text) => Assert.False(Rgb.TryParse(text, out _));
}

public class WcagTests
{
    [Fact]
    public void Black_on_white_is_21() => Assert.Equal(21, Wcag.Contrast(new Rgb(0, 0, 0), new Rgb(255, 255, 255)), 3);

    [Fact]
    public void Contrast_is_symmetric_and_one_for_equal_colors()
    {
        var a = Rgb.Parse("#336699");
        var b = Rgb.Parse("#EEEEEE");
        Assert.Equal(Wcag.Contrast(a, b), Wcag.Contrast(b, a), 9);
        Assert.Equal(1, Wcag.Contrast(a, a), 9);
    }

    [Fact]
    public void Known_pair_matches_the_spec_value()
    {
        // #767676 on white is the classic "just passes AA" gray: 4.54:1
        Assert.Equal(4.54, Wcag.Contrast(Rgb.Parse("#767676"), new Rgb(255, 255, 255)), 2);
    }

    [Fact]
    public void EnsureContrast_lifts_a_failing_color_to_AA_and_leaves_a_passing_one_alone()
    {
        var bg = new[] { Rgb.Parse("#F0F0F5"), Rgb.Parse("#E8E8F0") };
        var weak = Rgb.Parse("#B0B0C0");
        var fixedColor = Wcag.EnsureContrast(weak, bg, towardDark: true);
        Assert.True(Wcag.MinContrast(fixedColor, bg) >= 4.5);
        var strong = Rgb.Parse("#101020");
        Assert.Equal(strong, Wcag.EnsureContrast(strong, bg, towardDark: true));
    }
}

public class HarmonyTests
{
    private static ThemeSpec Spec(HarmonyMode mode, string anchor = "#FF5533") =>
        new ThemeSpec { Colors = [anchor, "#808080", "#808080"], Harmony = mode }.Normalize();

    [Theory]
    [InlineData(HarmonyMode.Analogous, 30, -30)]
    [InlineData(HarmonyMode.Complementary, 180, 20)]
    [InlineData(HarmonyMode.SplitComplementary, 150, 210)]
    [InlineData(HarmonyMode.Triadic, 120, 240)]
    public void Apply_puts_the_points_at_the_rule_offsets(HarmonyMode mode, double o1, double o2)
    {
        var spec = Spec(mode);
        var anchorHue = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[0])).H;
        Harmony.Apply(spec);
        Assert.Equal(spec.Colors[0], Spec(mode).Colors[0]); // the anchor does not move
        Assert.True(Math.Abs(ColorSpace.HueDelta(ColorSpace.ToOklch(Rgb.Parse(spec.Colors[1])).H, anchorHue + o1)) < 6);
        Assert.True(Math.Abs(ColorSpace.HueDelta(ColorSpace.ToOklch(Rgb.Parse(spec.Colors[2])).H, anchorHue + o2)) < 6);
    }

    [Fact]
    public void Custom_does_not_touch_the_colors()
    {
        var spec = Spec(HarmonyMode.Custom);
        var before = spec.Colors.ToList();
        Harmony.Apply(spec);
        Assert.Equal(before, spec.Colors);
    }

    [Fact]
    public void Dragging_in_custom_mode_moves_only_that_point()
    {
        var spec = Spec(HarmonyMode.Custom);
        var before = spec.Colors.ToList();
        Harmony.MovePoint(spec, 1, Rgb.Parse("#00FF00"));
        Assert.Equal("#00FF00", spec.Colors[1]);
        Assert.Equal(before[0], spec.Colors[0]);
        Assert.Equal(before[2], spec.Colors[2]);
    }

    [Fact]
    public void Dragging_in_a_harmony_mode_moves_the_group_and_keeps_the_offsets()
    {
        var spec = Spec(HarmonyMode.Triadic);
        Harmony.Apply(spec);
        var dragged = Rgb.Parse("#33AAFF");
        Harmony.MovePoint(spec, 1, dragged);
        Assert.Equal("#33AAFF", spec.Colors[1]);
        var h0 = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[0])).H;
        var h1 = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[1])).H;
        var h2 = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[2])).H;
        Assert.True(Math.Abs(ColorSpace.HueDelta(h1 - h0, 120)) < 6);
        Assert.True(Math.Abs(ColorSpace.HueDelta(h2 - h0, 240)) < 6);
    }

    [Fact]
    public void Points_can_be_added_up_to_three_and_removed_down_to_one()
    {
        var spec = new ThemeSpec { Colors = ["#FF0000"], Harmony = HarmonyMode.Triadic }.Normalize();
        Assert.True(Harmony.AddPoint(spec));
        Assert.True(Harmony.AddPoint(spec));
        Assert.False(Harmony.AddPoint(spec));
        Assert.Equal(3, spec.Colors.Count);
        Assert.True(Harmony.RemovePoint(spec, 1));
        Assert.True(Harmony.RemovePoint(spec, 1));
        Assert.False(Harmony.RemovePoint(spec, 0));
        Assert.Single(spec.Colors);
    }
}

public class GradientEngineTests
{
    private static IEnumerable<ThemeSpec> AllSpecs() =>
        ThemePresets.All.Concat([
            new ThemeSpec { Colors = ["#FFFFFF"] }.Normalize(), new ThemeSpec { Colors = ["#000000", "#FFFFFF"] }.Normalize(),
            new ThemeSpec { Colors = ["#FFFF00", "#00FFFF", "#FF00FF"], Intensity = 1 }.Normalize(), new ThemeSpec { Colors = ["#0000FF"], Intensity = 0 }.Normalize(),
        ]);

    [Fact]
    public void Light_theme_keeps_every_stop_in_the_high_lightness_band()
    {
        foreach (var spec in AllSpecs())
            foreach (var stop in GradientEngine.Generate(spec, dark: false).Stops)
            {
                var l = ColorSpace.ToOklch(stop).L;
                Assert.InRange(l, GradientEngine.LightMin - 0.01, GradientEngine.LightMax + 0.01);
            }
    }

    [Fact]
    public void Dark_theme_keeps_every_stop_in_the_deep_band()
    {
        foreach (var spec in AllSpecs())
            foreach (var stop in GradientEngine.Generate(spec, dark: true).Stops)
            {
                var l = ColorSpace.ToOklch(stop).L;
                Assert.InRange(l, GradientEngine.DarkMin - 0.01, GradientEngine.DarkMax + 0.01);
            }
    }

    [Fact]
    public void Switching_theme_keeps_the_hue_of_every_color()
    {
        var spec = new ThemeSpec { Colors = ["#7C5CFF", "#FF3D7F", "#10B981"], Harmony = HarmonyMode.Custom, Intensity = 1 }.Normalize();
        var light = GradientEngine.Generate(spec, false);
        var dark = GradientEngine.Generate(spec, true);
        for (var i = 0; i < 3; i++)
        {
            var source = ColorSpace.ToOklch(Rgb.Parse(spec.Colors[i])).H;
            Assert.True(Math.Abs(ColorSpace.HueDelta(ColorSpace.ToOklch(light.Stops[i]).H, source)) < 8, $"light {i}");
            Assert.True(Math.Abs(ColorSpace.HueDelta(ColorSpace.ToOklch(dark.Stops[i]).H, source)) < 14, $"dark {i}");
        }
    }

    [Fact]
    public void Both_themes_keep_the_lightness_order_inside_their_band()
    {
        Assert.True(GradientEngine.MapLightness(0.9, dark: true) > GradientEngine.MapLightness(0.2, dark: true));
        Assert.True(GradientEngine.MapLightness(0.9, dark: false) > GradientEngine.MapLightness(0.2, dark: false));
        Assert.Equal(GradientEngine.DarkMin, GradientEngine.MapLightness(0, true), 9);
        Assert.Equal(GradientEngine.DarkMax, GradientEngine.MapLightness(1, true), 9);
        Assert.Equal(GradientEngine.LightMin, GradientEngine.MapLightness(0, false), 9);
        Assert.Equal(GradientEngine.LightMax, GradientEngine.MapLightness(1, false), 9);
    }

    [Fact]
    public void Chroma_stays_soft_in_both_themes()
    {
        var spec = new ThemeSpec { Colors = ["#FF0000", "#00FF00", "#0000FF"], Intensity = 1 }.Normalize();
        foreach (var dark in new[] { false, true })
            foreach (var stop in GradientEngine.Generate(spec, dark).Stops)
                Assert.True(ColorSpace.ToOklch(stop).C <= (dark ? 0.115 : 0.09), $"dark={dark} {stop.Hex}");
    }

    [Fact]
    public void Intensity_zero_is_nearly_neutral_and_more_intensity_is_more_colorful()
    {
        double Chroma(double intensity)
        {
            var spec = new ThemeSpec { Colors = ["#3366FF"], Intensity = intensity }.Normalize();
            return GradientEngine.Generate(spec, false).Stops.Average(s => ColorSpace.ToOklch(s).C);
        }
        Assert.True(Chroma(0) < Chroma(0.5));
        Assert.True(Chroma(0.5) < Chroma(1));
    }

    [Fact]
    public void Text_and_accents_reach_WCAG_AA_on_every_stop_in_both_themes()
    {
        foreach (var spec in AllSpecs())
            foreach (var dark in new[] { false, true })
            {
                var p = GradientEngine.Generate(spec, dark);
                Assert.True(p.PassesAa, $"{spec.Name} dark={dark} min={p.MinContrast:F2}");
                Assert.True(Wcag.MinContrast(p.Text, p.Stops) >= 4.5);
                Assert.True(Wcag.MinContrast(p.TextSecondary, p.Stops) >= 4.5);
                Assert.True(Wcag.MinContrast(p.Accent, p.Stops) >= 4.5);
                Assert.True(Wcag.Contrast(p.OnAccent, p.Accent) >= 4.5);
            }
    }

    [Fact]
    public void Text_is_dark_on_light_and_light_on_dark()
    {
        var spec = ThemePresets.All[0];
        Assert.True(ColorSpace.ToOklch(GradientEngine.Generate(spec, false).Text).L < 0.4);
        Assert.True(ColorSpace.ToOklch(GradientEngine.Generate(spec, true).Text).L > 0.7);
    }

    [Fact]
    public void One_color_expands_to_three_stops_and_two_colors_stay_two()
    {
        Assert.Equal(3, GradientEngine.Generate(new ThemeSpec { Colors = ["#FF0000"] }.Normalize(), false).Stops.Count);
        Assert.Equal(2, GradientEngine.Generate(new ThemeSpec { Colors = ["#FF0000", "#0000FF"] }.Normalize(), false).Stops.Count);
        Assert.Equal(3, GradientEngine.Generate(ThemePresets.All[0], false).Stops.Count);
    }

    [Fact]
    public void Spread_moves_the_middle_stop_and_the_gradient_samples_hit_the_ends()
    {
        var spec = ThemePresets.All[0].Clone();
        spec.Spread = 0.3;
        var p = GradientEngine.Generate(spec, false);
        Assert.Equal([0, 0.3, 1], p.Positions);
        Assert.Equal(p.Stops[0], p.ColorAt(0));
        Assert.Equal(p.Stops[2], p.ColorAt(1));
        Assert.Equal(p.Stops[1], p.ColorAt(0.3));
        var samples = p.Sample(5);
        Assert.Equal(5, samples.Count);
        Assert.Equal(0, samples[0].Offset);
        Assert.Equal(1, samples[^1].Offset);
    }

    [Theory]
    [InlineData(0, 0, 0.5, 1, 0.5)]   // left → right
    [InlineData(90, 0.5, 0, 0.5, 1)]  // top → bottom
    [InlineData(180, 1, 0.5, 0, 0.5)]
    public void Endpoints_follow_the_angle(double angle, double x0, double y0, double x1, double y1)
    {
        var e = GradientEngine.Endpoints(angle);
        Assert.Equal(x0, e.X0, 6); Assert.Equal(y0, e.Y0, 6); Assert.Equal(x1, e.X1, 6); Assert.Equal(y1, e.Y1, 6);
    }

    [Fact]
    public void A_45_degree_gradient_runs_corner_to_corner()
    {
        var e = GradientEngine.Endpoints(45);
        Assert.Equal(0, e.X0, 6); Assert.Equal(0, e.Y0, 6); Assert.Equal(1, e.X1, 6); Assert.Equal(1, e.Y1, 6);
    }
}

public class ColorWheelAndGrainTests
{
    [Fact]
    public void Center_is_neutral_and_the_rim_is_colorful()
    {
        Assert.True(ColorSpace.ToOklch(ColorWheel.ColorAt(0, 0)).C < 0.01);
        Assert.True(ColorSpace.ToOklch(ColorWheel.ColorAt(1, 0)).C > 0.05);
    }

    [Fact]
    public void Position_and_color_round_trip()
    {
        foreach (var (x, y) in new[] { (0.6, 0.0), (-0.3, 0.4), (0.0, -0.4), (-0.4, -0.4) })
        {
            var c = ColorWheel.ColorAt(x, y);
            var (px, py) = ColorWheel.PositionOf(c);
            Assert.True(Math.Abs(px - x) < 0.06 && Math.Abs(py - y) < 0.06, $"({x},{y}) -> ({px:F3},{py:F3})");
        }
    }

    [Fact]
    public void Points_outside_the_rim_are_clamped()
    {
        Assert.Equal(ColorWheel.ColorAt(1, 0), ColorWheel.ColorAt(5, 0));
        var (x, y) = ColorWheel.PositionOf(Rgb.Parse("#FF00FF"));
        Assert.True(Math.Sqrt(x * x + y * y) <= 1.0000001);
    }

    [Fact]
    public void Rendered_disc_is_transparent_outside_and_opaque_inside()
    {
        var px = ColorWheel.Render(32);
        Assert.Equal(32 * 32 * 4, px.Length);
        Assert.Equal(0, px[3]);                         // corner
        Assert.Equal(255, px[(16 * 32 + 16) * 4 + 3]);  // center
    }

    [Fact]
    public void Grain_is_deterministic_empty_at_zero_and_scales_with_the_amount()
    {
        Assert.Equal(Grain.Create(64, 0.05, 7), Grain.Create(64, 0.05, 7));
        Assert.NotEqual(Grain.Create(64, 0.05, 7), Grain.Create(64, 0.05, 8));
        Assert.All(Grain.Create(32, 0, 1), b => Assert.Equal(0, b));

        double MeanAlpha(double amount)
        {
            var p = Grain.Create(128, amount, 3);
            return Enumerable.Range(0, 128 * 128).Average(i => p[i * 4 + 3]) / 255.0;
        }
        Assert.Equal(0.05, MeanAlpha(0.05), 2);
        Assert.Equal(0.15, MeanAlpha(0.15), 2);
        Assert.True(MeanAlpha(0.02) < MeanAlpha(0.10));
    }

    [Fact]
    public void Grain_amount_is_capped_at_15_percent()
    {
        var capped = Grain.Create(64, 0.15, 1);
        Assert.Equal(capped, Grain.Create(64, 0.9, 1));
    }

    [Fact]
    public void Grain_pixels_are_valid_premultiplied_values()
    {
        var p = Grain.Create(64, 0.1, 2);
        for (var i = 0; i < 64 * 64; i++)
            Assert.True(p[i * 4] <= p[i * 4 + 3]);
    }
}

public class ThemeSerializationTests
{
    [Fact]
    public void A_theme_round_trips_through_json()
    {
        var spec = new ThemeSpec
        {
            Name = "Mine", Colors = ["#112233", "#445566"], Harmony = HarmonyMode.Complementary, Angle = 60, Spread = 0.4,
            Intensity = 0.8, Grain = 0.1, Zone = GradientZone.Workspace, Enabled = true,
        };
        Assert.True(ThemeSerializer.TryParse(ThemeSerializer.ToJson(spec), out var back, out _));
        Assert.Equal("Mine", back.Name);
        Assert.Equal(["#112233", "#445566"], back.Colors);
        Assert.Equal(HarmonyMode.Complementary, back.Harmony);
        Assert.Equal(60, back.Angle);
        Assert.Equal(0.4, back.Spread);
        Assert.Equal(0.8, back.Intensity);
        Assert.Equal(0.1, back.Grain);
        Assert.Equal(GradientZone.Workspace, back.Zone);
        Assert.True(back.Enabled);
    }

    [Fact]
    public void Json_uses_readable_enum_names_and_a_format_marker()
    {
        var json = ThemeSerializer.ToJson(ThemePresets.All[0]);
        Assert.Contains("\"skalda-theme\"", json);
        Assert.Contains("\"analogous\"", json);
    }

    [Fact]
    public void Hostile_values_are_clamped_and_bad_colors_dropped()
    {
        const string json = """{"format":"skalda-theme","version":1,"theme":{"name":"x","colors":["nope","#FF0000","#00FF00","#0000FF","#FFFFFF"],"angle":725,"spread":9,"intensity":-3,"grain":5,"harmony":"custom","zone":"workspace"}}""";
        Assert.True(ThemeSerializer.TryParse(json, out var spec, out _));
        Assert.Equal(["#FF0000", "#00FF00", "#0000FF"], spec.Colors);
        Assert.Equal(5, spec.Angle, 6);
        Assert.Equal(0.85, spec.Spread);
        Assert.Equal(0, spec.Intensity);
        Assert.Equal(ThemeSpec.MaxGrain, spec.Grain);
    }

    [Theory]
    [InlineData("")] [InlineData("not json")] [InlineData("{}")] [InlineData("""{"format":"other","theme":{}}""")]
    [InlineData("""{"format":"skalda-theme","version":99,"theme":{}}""")]
    public void Foreign_or_broken_input_is_rejected_without_throwing(string json)
    {
        Assert.False(ThemeSerializer.TryParse(json, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Oversized_input_is_rejected() =>
        Assert.False(ThemeSerializer.TryParse(new string(' ', ThemeSerializer.MaxBytes + 1), out _, out _));

    [Fact]
    public void Normalize_leaves_at_least_one_valid_color()
    {
        var spec = new ThemeSpec { Colors = ["x", "y"] }.Normalize();
        Assert.Single(spec.Colors);
        Assert.True(Rgb.TryParse(spec.Colors[0], out _));
    }

    [Fact]
    public void Every_preset_is_valid_and_passes_AA_in_both_themes()
    {
        Assert.NotEmpty(ThemePresets.All);
        Assert.Equal(ThemePresets.All.Count, ThemePresets.All.Select(p => p.Name).Distinct().Count());
        foreach (var p in ThemePresets.All)
        {
            Assert.InRange(p.Colors.Count, 1, 3);
            Assert.True(GradientEngine.Generate(p, false).PassesAa);
            Assert.True(GradientEngine.Generate(p, true).PassesAa);
        }
    }
}

public class SystemTextContrastTests
{
    [Fact]
    public void Default_Windows_text_colors_also_reach_AA_on_every_preset_stop()
    {
        // The app keeps the system text colors (white in dark, #1B1B1B in light) on top of the gradient; the lightness bands guarantee it.
        var darkText = new Rgb(255, 255, 255);
        var lightText = new Rgb(0x1B, 0x1B, 0x1B);
        foreach (var preset in ThemePresets.All)
        {
            Assert.True(Wcag.MinContrast(darkText, GradientEngine.Generate(preset, true).Stops) >= 4.5, preset.Name);
            Assert.True(Wcag.MinContrast(lightText, GradientEngine.Generate(preset, false).Stops) >= 4.5, preset.Name);
        }
    }
}
