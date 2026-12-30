using Skalda.ViewModels.Layout;

namespace Skalda.ViewModels.Tests;

/// <summary>Breakpoints from 720p to 16K at every common Windows scale.</summary>
public class AdaptiveLayoutTests
{
    private static LayoutMetrics At(string viewport, bool limit = true, bool compactDensity = false)
    {
        Assert.True(AdaptiveLayoutManager.TryParseViewport(viewport, out var w, out var h, out var s), viewport);
        return AdaptiveLayoutManager.Compute(w, h, s, limit, compactDensity);
    }

    [Theory]
    // 720p at native scale keeps the sidebar docked
    [InlineData("1024x600@100", LayoutMode.Compact), InlineData("1280x720@100", LayoutMode.Standard), InlineData("1366x768@100", LayoutMode.Standard),
     InlineData("1920x1080@150", LayoutMode.Standard), InlineData("1920x1080@125", LayoutMode.Standard)]
    // Full HD, 2K, 4K
    [InlineData("1920x1080@100", LayoutMode.Standard), InlineData("2560x1440@100", LayoutMode.Expanded), InlineData("2560x1440@125", LayoutMode.Standard),
     InlineData("3840x2160@200", LayoutMode.Standard), InlineData("3840x2160@175", LayoutMode.Standard), InlineData("3840x2160@150", LayoutMode.Expanded),
     InlineData("3840x2160@125", LayoutMode.Expanded), InlineData("3840x2160@100", LayoutMode.Ultra)]
    // 8K and 16K
    [InlineData("7680x4320@250", LayoutMode.Expanded), InlineData("7680x4320@300", LayoutMode.Expanded), InlineData("7680x4320@400", LayoutMode.Standard),
     InlineData("15360x8640@300", LayoutMode.Ultra), InlineData("15360x8640@400", LayoutMode.Ultra), InlineData("15360x8640@250", LayoutMode.Ultra)]
    public void Mode_FollowsTheEffectiveSize(string viewport, LayoutMode expected) => Assert.Equal(expected, At(viewport).Mode);

    [Theory]
    [InlineData("1199x720@100"), InlineData("1024x600@100"), InlineData("1920x1080@175")]
    public void Compact_FloatsTheSidebar_UsesOverflowToolbars_AndFreezesTheFirstColumn(string viewport)
    {
        var m = At(viewport);
        Assert.True(m.SidebarOverlay);
        Assert.True(m.CompactToolbars);
        Assert.True(m.FreezeFirstColumn);
        Assert.Equal(16, m.PagePadding);
    }

    [Theory]
    [InlineData("1920x1080@100"), InlineData("3840x2160@150"), InlineData("7680x4320@250")]
    public void Larger_DocksTheSidebar_AndDoesNotFreezeColumns(string viewport)
    {
        var m = At(viewport);
        Assert.False(m.SidebarOverlay);
        Assert.False(m.CompactToolbars);
        Assert.False(m.FreezeFirstColumn);
        Assert.False(m.StackColumns);
    }

    [Theory]
    [InlineData(800, true), InlineData(899, true), InlineData(1000, true), InlineData(1100, false), InlineData(1280, false), InlineData(1920, false)]
    public void ColumnBlocks_StackOnNarrowWindows(double widthDip, bool stacks) =>
        Assert.Equal(stacks, AdaptiveLayoutManager.Compute(widthDip, 800, 1.0).StackColumns);

    [Fact]
    public void ClickTargets_AreAtLeast32_AtEverySizeAndScale()
    {
        foreach (var (w, h) in new[] { (1024, 600), (1280, 720), (1920, 1080), (3840, 2160), (7680, 4320), (15360, 8640) })
            foreach (var scale in AdaptiveLayoutManager.CommonDpiScales)
                Assert.True(AdaptiveLayoutManager.Compute(w / scale, h / scale, scale).MinTarget >= 32, $"{w}x{h}@{scale}");
    }

    [Fact]
    public void TextColumn_IsLimitedOnBigScreens_UnlessTurnedOff()
    {
        Assert.Equal(800, At("1920x1080@100").MaxTextWidth);
        Assert.Equal(820, At("2560x1440@100").MaxTextWidth);
        Assert.Equal(820, At("3840x2160@100").MaxTextWidth);
        Assert.All(new[] { "1280x720@100", "1920x1080@100", "3840x2160@100", "7680x4320@100", "15360x8640@100" },
            v => Assert.True(double.IsPositiveInfinity(At(v, limit: false).MaxTextWidth), v));
        Assert.All(new[] { "1280x720@100", "1920x1080@100", "3840x2160@100", "7680x4320@100", "15360x8640@100" },
            v => Assert.True(At(v).MaxTextWidth <= 820, v));
    }

    [Theory]
    [InlineData("7680x4320@100", 2.0), InlineData("15360x8640@100", 4.0), InlineData("15360x8640@200", 2.0), InlineData("15360x8640@400", 1.0),
     InlineData("3840x2160@100", 1.0), InlineData("1920x1080@100", 1.0), InlineData("7680x4320@250", 1.0)]
    public void HugeWindowsAtLowScale_AreMagnified_SoNothingIsMicroscopic(string viewport, double zoom) =>
        Assert.Equal(zoom, At(viewport).UiZoom, 3);

    [Fact]
    public void EffectiveLayoutWidth_NeverExceeds4K_AtAnyScale()
    {
        foreach (var (w, h) in new[] { (3840, 2160), (7680, 4320), (15360, 8640) })
            foreach (var scale in AdaptiveLayoutManager.CommonDpiScales)
            {
                var m = AdaptiveLayoutManager.Compute(w / scale, h / scale, scale);
                Assert.True(m.WidthDip <= 3840.5, $"{w}x{h}@{scale}: {m.WidthDip}");
                Assert.True(m.UiZoom >= 1 && m.UiZoom <= 4);
            }
    }

    [Fact]
    public void CompactDensity_ForcesTheCompactLayoutOnStandardWindows_ButNotOnBigOnes()
    {
        Assert.Equal(LayoutMode.Compact, At("1920x1080@100", compactDensity: true).Mode);
        Assert.Equal(LayoutMode.Expanded, At("2560x1440@100", compactDensity: true).Mode);
    }

    [Fact]
    public void Manager_RaisesChanged_OnlyWhenTheLayoutChanges()
    {
        var mgr = new AdaptiveLayoutManager();
        var raised = 0;
        mgr.Changed += (_, _) => raised++;
        Assert.True(mgr.Update(1280, 720, 1.0));
        Assert.False(mgr.Update(1280, 720, 1.0));
        Assert.True(mgr.Update(1920, 1080, 1.0));
        Assert.Equal(2, raised);
        mgr.Configure(limitTextWidth: false, compactDensity: false);
        Assert.True(double.IsPositiveInfinity(mgr.Current.MaxTextWidth));
        Assert.Equal(3, raised);
    }

    [Theory]
    [InlineData("1920x1080@100", 1920, 1080, 1.0), InlineData("3840x2160@150", 2560, 1440, 1.5), InlineData("15360x8640@400", 3840, 2160, 4.0), InlineData("1280x720", 1280, 720, 1.0)]
    public void Viewport_IsParsedIntoDips(string spec, double w, double h, double scale)
    {
        Assert.True(AdaptiveLayoutManager.TryParseViewport(spec, out var dw, out var dh, out var s));
        Assert.Equal((w, h, scale), (dw, dh, s));
    }

    [Theory]
    [InlineData(""), InlineData("abc"), InlineData("1280"), InlineData("1280x"), InlineData("0x0"), InlineData("1280x720@10"), InlineData("1280x720@x")]
    public void BadViewports_AreRejected(string spec) => Assert.False(AdaptiveLayoutManager.TryParseViewport(spec, out _, out _, out _));

    [Fact]
    public void SweepOfEveryResolutionAndScale_ProducesSaneMetrics()
    {
        foreach (var (w, h) in new[] { (1024, 600), (1280, 720), (1366, 768), (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160), (5120, 2880), (7680, 4320), (15360, 8640) })
            foreach (var scale in AdaptiveLayoutManager.CommonDpiScales)
            {
                var m = AdaptiveLayoutManager.Compute(w / scale, h / scale, scale);
                Assert.True(m.WidthDip > 0 && m.HeightDip > 0);
                Assert.True(m.PagePadding is >= 16 and <= 64);
                Assert.True(m.MaxSidebarWidth >= 480);
                Assert.Equal(m.Mode == LayoutMode.Compact, m.SidebarOverlay);
            }
    }
}
