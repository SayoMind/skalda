using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

/// <summary>
/// The cover on a page's tab: its tone is measured for every kind of cover, and the title and close button always read at WCAG AA
/// (4.5:1) on the active tab (full cover) and on an inactive one (cover under the chrome's veil), in both themes.
/// </summary>
public class TabCoverRenderingTests
{
    private static byte[] Solid(int w, int h, Rgb c)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4) { px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = 255; }
        return px;
    }

    /// <summary>A "photo": mostly one colour with a band of another (to test the worst-percentile rule).</summary>
    private static byte[] Banded(int w, int h, Rgb main, Rgb band, double bandShare)
    {
        var px = Solid(w, h, main);
        for (var y = 0; y < (int)(h * bandShare); y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                px[i] = band.B; px[i + 1] = band.G; px[i + 2] = band.R;
            }
        return px;
    }

    public static TheoryData<string> CoverValues()
    {
        var d = new TheoryData<string>();
        for (var i = 0; i < CoverGradients.All.Count; i++) d.Add($"gradient:{i}");
        foreach (var c in new[] { "#E03E3E", "#FBF3DB", "#2F3437", "#FFFFFF", "#000000", "#0B6E99", "#DFAB01" }) d.Add("color:" + c);
        foreach (var p in CoverPattern.Names) d.Add("pattern:" + p);
        return d;
    }

    [Theory]
    [MemberData(nameof(CoverValues))]
    public void EveryBuiltInCover_HasATone_AndReadableTabTextActiveAndInactive_InBothThemes(string cover)
    {
        var tone = CoverToneAnalyzer.ForValue(cover);
        Assert.NotNull(tone);
        Assert.InRange(tone!.Value.Low, 0, tone.Value.Mean + 1e-9);
        Assert.InRange(tone.Value.High, tone.Value.Mean - 1e-9, 1);
        foreach (var dark in new[] { false, true })
        {
            var active = TabCoverStyles.Compute(tone.Value);
            var inactive = TabCoverStyles.Compute(tone.Value, TabCoverStyles.InactiveVeil, TabCoverStyles.VeilColor(dark));
            var hover = TabCoverStyles.Compute(tone.Value, TabCoverStyles.InactiveVeilHover, TabCoverStyles.VeilColor(dark));
            Assert.True(active.Contrast >= 4.5, $"{cover} active: {active.Contrast:0.00}");
            Assert.True(inactive.Contrast >= 4.5, $"{cover} inactive ({(dark ? "dark" : "light")}): {inactive.Contrast:0.00}");
            Assert.True(hover.Contrast >= 4.5, $"{cover} hover: {hover.Contrast:0.00}");
            // the veil and the scrim are gentle: the cover stays recognisable (never hidden under an opaque layer)
            Assert.True(inactive.ScrimOpacity <= 0.75, $"{cover}: scrim {inactive.ScrimOpacity}");
        }
    }

    [Fact]
    public void LightCover_GetsDarkText_AndDarkCover_GetsWhiteText()
    {
        var light = TabCoverStyles.Compute(CoverToneAnalyzer.ForValue("color:#FBF3DB")!.Value);
        Assert.False(light.LightText);
        Assert.Equal(TabCoverStyles.DarkTextColor, light.Text);
        Assert.Equal(0, light.ScrimOpacity); // a plain pale colour needs nothing under the text
        Assert.True(light.Contrast >= 4.5);

        var dark = TabCoverStyles.Compute(CoverToneAnalyzer.ForValue("color:#2F3437")!.Value);
        Assert.True(dark.LightText);
        Assert.Equal(TabCoverStyles.LightTextColor, dark.Text);
        Assert.True(dark.Contrast >= 4.5);
    }

    [Fact]
    public void MidToneCover_GetsAScrim_ThatLiftsTheContrastToAA()
    {
        // a mid grey reads at about 4:1 with either text colour, so a scrim is needed
        var tone = CoverTone.Uniform(Wcag.RelativeLuminance(new Rgb(0x80, 0x80, 0x80)));
        var s = TabCoverStyles.Compute(tone);
        Assert.True(s.ScrimOpacity > 0);
        Assert.True(s.Contrast >= 4.5);
        var without = Wcag.Contrast(s.Text, new Rgb(0x80, 0x80, 0x80));
        Assert.True(without < 4.5, $"without the scrim it was {without:0.00}");
    }

    [Fact]
    public void Photo_IsMeasuredOnItsWorstPart_AndCachedBySha256()
    {
        const int w = 400, h = 100;
        // a dark photo with a bright sky band on 20 %: white text must still read over the sky
        var px = Banded(w, h, new Rgb(20, 24, 30), new Rgb(250, 250, 245), 0.2);
        var hash = new string('a', 64);
        var tone = CoverToneAnalyzer.Measure(hash, px, w, h);
        Assert.True(tone.Mean < 0.3);
        Assert.True(tone.High > 0.9, $"the bright band is the 90th percentile ({tone.High:0.00})");
        var s = TabCoverStyles.Compute(tone, TabCoverStyles.InactiveVeil, TabCoverStyles.VeilColor(true));
        Assert.True(s.LightText);
        Assert.True(s.Contrast >= 4.5);
        Assert.True(s.ScrimOpacity >= TabCoverStyles.MinTexturedScrim);
        // the second measurement of the same asset is the cached one (even with other pixels)
        Assert.Equal(tone, CoverToneAnalyzer.Measure(hash, Solid(w, h, new Rgb(255, 255, 255)), w, h));
        Assert.Equal(tone, CoverToneAnalyzer.Cached(hash));
        Assert.Null(CoverToneAnalyzer.Cached(new string('b', 64)));
    }

    [Theory]
    [InlineData(255, 255, 255)]
    [InlineData(0, 0, 0)]
    [InlineData(128, 128, 128)]
    [InlineData(200, 40, 40)]
    [InlineData(250, 230, 120)]
    public void AnySolidPhoto_ReadsAtAA_OnActiveAndInactiveTabs(byte r, byte g, byte b)
    {
        var tone = CoverToneAnalyzer.FromBgra(Solid(64, 16, new Rgb(r, g, b)), 64, 16);
        foreach (var dark in new[] { false, true })
            Assert.True(TabCoverStyles.Compute(tone, TabCoverStyles.InactiveVeil, TabCoverStyles.VeilColor(dark)).Contrast >= 4.5);
        Assert.True(TabCoverStyles.Compute(tone).Contrast >= 4.5);
    }

    [Fact]
    public void ImagesAndUnknownValues_HaveNoValueTone()
    {
        Assert.Null(CoverToneAnalyzer.ForValue("asset:" + new string('c', 64)));
        Assert.Null(CoverToneAnalyzer.ForValue(null));
        Assert.Null(CoverToneAnalyzer.ForValue("pattern:unknown"));
        Assert.Throws<ArgumentException>(() => CoverToneAnalyzer.FromBgra(new byte[3], 1, 1));
    }
}
