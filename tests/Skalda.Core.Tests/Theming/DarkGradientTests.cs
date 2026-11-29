using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public class DarkGradientTests
{
    [Fact]
    public void DarkTheme_KeepsTheUsersColors_Visible_InsideTheDarkBand()
    {
        var spec = new ThemeSpec { Colors = ["#FF3D7F", "#FFB830", "#2EC4B6"], Enabled = true }.Normalize();
        var dark = GradientEngine.Generate(spec, dark: true);
        var light = GradientEngine.Generate(spec, dark: false);
        for (var i = 0; i < dark.Stops.Count; i++)
        {
            var d = ColorSpace.ToOklch(dark.Stops[i]);
            var l = ColorSpace.ToOklch(light.Stops[i]);
            Assert.InRange(d.L, GradientEngine.DarkMin - 0.005, GradientEngine.DarkMax + 0.005);
            // at 10–22% lightness little chroma is possible at all: at least half of it must remain (the old mapping kept a fifth)
            var possible = ColorSpace.MaxChroma(d.L, d.H);
            Assert.True(d.C >= 0.5 * possible - 0.002, $"stop {i} chroma {d.C:0.000} of {possible:0.000} possible: the dark gradient must not collapse to gray");
            var hueDiff = Math.Abs(ColorSpace.NormalizeHue(d.H - l.H + 180) - 180);
            Assert.True(hueDiff < 12, $"stop {i}: hue {d.H:0} vs {l.H:0}");
        }
        Assert.All(dark.Checks, c => Assert.True(c.Passes, $"{c.Name} {c.Ratio:0.00}"));
    }
}
