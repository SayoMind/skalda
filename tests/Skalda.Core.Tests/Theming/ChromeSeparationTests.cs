using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public class ChromeSeparationTests
{
    private static readonly Rgb Black = new(0, 0, 0), White = new(255, 255, 255), DarkChrome = new(32, 32, 32), LightChrome = new(243, 243, 243);

    [Theory]
    [InlineData(0, 0, 0, true)]         // pure black page in the dark theme, black chrome
    [InlineData(255, 255, 255, false)]  // pure white page in the light theme, white chrome
    [InlineData(255, 255, 255, true)]   // a white page in the dark theme
    [InlineData(0, 0, 0, false)]        // a black page in the light theme
    [InlineData(30, 30, 30, true)]
    [InlineData(250, 250, 250, false)]
    public void Chrome_Tabs_AndHover_StayAtLeastFivePercentFromThePage(byte r, byte g, byte b, bool dark)
    {
        var page = new Rgb(r, g, b);
        foreach (var baseChrome in new[] { Black, White, DarkChrome, LightChrome, page })
        {
            var p = ChromeSeparation.Compute(baseChrome, page, dark);
            Assert.True(ChromeSeparation.DeltaL(p.Chrome, page) >= ChromeSeparation.MinDeltaL - 1e-3, $"chrome {p.Chrome} vs {page}");
            Assert.True(ChromeSeparation.DeltaL(p.InactiveTab, page) >= ChromeSeparation.MinDeltaL - 1e-3, $"tab {p.InactiveTab} vs {page}");
            Assert.True(ChromeSeparation.DeltaL(p.InactiveTabHover, page) >= ChromeSeparation.MinDeltaL - 1e-3, $"hover {p.InactiveTabHover} vs {page}");
        }
    }

    [Fact]
    public void FarEnoughChrome_IsReturnedUnchanged() =>
        Assert.Equal(LightChrome, ChromeSeparation.Separate(LightChrome, new Rgb(30, 30, 30), dark: true));

    [Fact]
    public void BlackPageInTheDarkTheme_LiftsTheChromeUp_WhitePageInTheLightTheme_PushesItDown()
    {
        Assert.True(ColorSpace.ToOklch(ChromeSeparation.Separate(Black, Black, dark: true)).L > 0.049);
        Assert.True(ColorSpace.ToOklch(ChromeSeparation.Separate(White, White, dark: false)).L < 0.951);
    }

    [Fact]
    public void Separation_KeepsTheHue()
    {
        var tinted = ColorSpace.ToRgb(new Oklch(0.30, 0.04, 250));
        var page = ColorSpace.ToRgb(new Oklch(0.28, 0.03, 250));
        var moved = ChromeSeparation.Separate(tinted, page, dark: true);
        Assert.True(Math.Abs(ColorSpace.HueDelta(ColorSpace.ToOklch(moved).H, 250)) < 12);
    }
}
