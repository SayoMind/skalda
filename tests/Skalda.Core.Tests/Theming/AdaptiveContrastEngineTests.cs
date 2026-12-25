using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

public class AdaptiveContrastEngineTests
{
    private static double HueDistance(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);

    [Theory]
    [InlineData("#FFFFFF")]
    [InlineData("#FBF3DB")]
    [InlineData("#DDEBF1")]
    [InlineData("#808080")]
    [InlineData("#2F3437")]
    [InlineData("#1E1E1E")]
    [InlineData("#000000")]
    public void SelectBestInk_MeetsWcagAA_OnAnyBackground(string hex)
    {
        var bg = Rgb.Parse(hex);
        var ink = AdaptiveContrastEngine.SelectBestInk([bg]);
        Assert.True(Wcag.Contrast(ink, bg) >= Wcag.AaNormalText, $"{hex}: ink {ink.Hex} ratio {Wcag.Contrast(ink, bg):0.00}");
    }

    [Fact]
    public void ComputeEffectiveBackground_CompositesAlphaOverlaysAccurately()
    {
        var baseSurface = new Rgb(255, 255, 255);
        var eff = AdaptiveContrastEngine.ComputeEffectiveBackground(baseSurface, (new Rgb(0, 0, 0), 0.5));
        Assert.InRange(eff.R, 126, 129);
        Assert.InRange(eff.G, 126, 129);
        Assert.InRange(eff.B, 126, 129);
    }

    [Theory]
    [InlineData("#D9730D", "#FFFFFF")]
    [InlineData("#D9730D", "#1E1E1E")]
    [InlineData("#DFAB01", "#FFFFFF")]
    [InlineData("#DFAB01", "#F5EFE0")]
    [InlineData("#6940A5", "#1E1E1E")]
    [InlineData("#0F7B6C", "#1E1E1E")]
    [InlineData("#AD1A72", "#2B2538")]
    [InlineData("#4CC9F0", "#FFFFFF")]
    public void AdaptAccentForContrast_PreservesHueInOklch_AndGuaranteesAA(string rawHex, string bgHex)
    {
        var raw = Rgb.Parse(rawHex);
        var bg = Rgb.Parse(bgHex);
        var adapted = AdaptiveContrastEngine.AdaptAccentForContrast(raw, bg, Wcag.AaNormalText);
        Assert.True(Wcag.Contrast(adapted, bg) >= Wcag.AaNormalText,
            $"{rawHex} on {bgHex} -> {adapted.Hex}: contrast {Wcag.Contrast(adapted, bg):0.00}");

        var origLch = ColorSpace.ToOklch(raw);
        var adaptedLch = ColorSpace.ToOklch(adapted);
        if (origLch.C > 0.03 && adaptedLch.C > 0.02)
            Assert.True(HueDistance(origLch.H, adaptedLch.H) < 10.0,
                $"{rawHex} on {bgHex}: hue drifted from {origLch.H:0.0} to {adaptedLch.H:0.0}");
    }

    [Fact]
    public void ActiveNoScrimTabStyle_NeverAppliesScrim_AndMeetsAAAcrossAllConceptACovers()
    {
        Assert.Equal(30, ConceptACovers.All.Count);
        foreach (var cover in ConceptACovers.All)
        {
            var band = ConceptACovers.SampleTabBand(cover);
            var tone = CoverToneAnalyzer.ForValue(cover.Id)!.Value;
            var style = AdaptiveContrastEngine.ComputeActiveNoScrimTabStyle(tone, band);
            Assert.Equal(0.0, style.ScrimOpacity);
            Assert.True(Wcag.MinContrast(style.Text, band) >= Wcag.AaNormalText,
                $"{cover.Id} contrast {Wcag.MinContrast(style.Text, band):0.00}");
        }
    }

    [Fact]
    public void DarkThemePageColors_RemainVisiblyDistinctFromEachOther()
    {
        var darkColors = PageColors.Presets.Select(p => PageColors.Adapt(p.Key, dark: true)!.Background).ToList();
        var defaultDark = new Rgb(0x1E, 0x1E, 0x1E);
        var colorfulDiffs = PageColors.Presets.Where(p => p.Key != "graphite")
            .Select(p =>
            {
                var bg = PageColors.Adapt(p.Key, dark: true)!.Background;
                return Math.Abs(bg.R - defaultDark.R) + Math.Abs(bg.G - defaultDark.G) + Math.Abs(bg.B - defaultDark.B);
            })
            .ToList();
        Assert.All(colorfulDiffs, d => Assert.True(d >= 20, $"dark tint difference too faint ({d})"));
        var distinctPairs = new HashSet<Rgb>(darkColors);
        Assert.Equal(PageColors.Presets.Count, distinctPairs.Count);
    }

    [Theory]
    [InlineData("#FFFFFF", false)]
    [InlineData("#1E1E1E", true)]
    [InlineData("#31404A", true)]
    public void ScrollbarThumb_MeetsUiContrastWhenHoveredOrPressed(string bgHex, bool pressed)
    {
        var bg = Rgb.Parse(bgHex);
        var (color, alpha) = AdaptiveContrastEngine.ComputeScrollbarThumb(bg, hovered: true, pressed: pressed);
        var composited = Wcag.CompositeOver(color, alpha, bg);
        Assert.True(Wcag.Contrast(composited, bg) >= Wcag.AaUiComponent,
            $"thumb over {bgHex}: ratio {Wcag.Contrast(composited, bg):0.00}");
    }

    [Theory]
    [InlineData("#FFFFFF")]
    [InlineData("#1E1E1E")]
    [InlineData("#F3E3C3")]
    [InlineData("#28352E")]
    [InlineData("#2B2538")]
    public void HeaderActionControlPalette_MeetsMutedRestAndFullHoverContrast(string bgHex)
    {
        var bg = Rgb.Parse(bgHex);
        var palette = AdaptiveContrastEngine.ComputeHeaderActionControlPalette(bg);
        var restRatio = Wcag.Contrast(palette.SecondaryText, bg);
        var hoverRatio = Wcag.Contrast(palette.PrimaryText, bg);

        Assert.True(restRatio >= Wcag.AaNormalText, $"{bgHex}: rest contrast {restRatio:0.00} < 4.5");
        Assert.True(hoverRatio >= 7.0, $"{bgHex}: hover contrast {hoverRatio:0.00} < 7.0");
        Assert.True(hoverRatio > restRatio + 1.0, $"{bgHex}: hover ({hoverRatio:0.00}) should step up clearly from muted rest ({restRatio:0.00})");
    }

    [Theory]
    [InlineData("#FFFFFF", false)]
    [InlineData("#1E1E1E", true)]
    [InlineData("#28352E", true)]
    public void SheetBorderStroke_ReturnsSubtleLowOpacityContourInBothThemes(string bgHex, bool dark)
    {
        var bg = Rgb.Parse(bgHex);
        var (stroke, alpha) = AdaptiveContrastEngine.ComputeSheetBorderStroke(bg, dark);
        Assert.InRange(alpha, 16, 42);
        if (dark)
            Assert.True(Wcag.RelativeLuminance(stroke) > 0.75, $"Dark rim stroke {stroke.Hex} stays soft light");
        else
            Assert.True(Wcag.RelativeLuminance(stroke) < 0.15, $"Light contour stroke {stroke.Hex} stays soft dark");
    }
}
