using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

/// <summary>
/// The cover is laid out once for the page and its tab (CoverGeometry): the tab shows the piece right above the page, so the two meet
/// without a seam; and the plates of the page's top bar read at AA over any cover (HeaderPlates).
/// </summary>
public class CoverGeometryTests
{
    [Fact]
    public void ProceduralArtCancelsAtRowBoundary()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => ConceptACovers.Render(ConceptACovers.All[0], 512, 88, cts.Token));
    }

    [Fact]
    public void UltraWideCoverHasFullBgraBuffer()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        const int width = 16384, height = 2816;
        var pixels = ConceptACovers.Render(ConceptACovers.All[0], width, height);
        Assert.Equal(width * height * 4, pixels.Length);
        Assert.Equal(255, pixels[^1]);
        Assert.False(pixels.AsSpan(0, width * 4).SequenceEqual(pixels.AsSpan(pixels.Length - width * 4)));
    }

    [Theory]
    [InlineData(1200, 252, 1600, 400, 0.5)]
    [InlineData(900, 252, 400, 1600, 0.0)]
    [InlineData(1600, 252, 4000, 1000, 1.0)]
    [InlineData(640, 252, 640, 100, 0.3)]
    public void APicture_CoversTheVirtualBox_FromUnderTheTabToTheCoversBottom(double w, double h, double iw, double ih, double offset)
    {
        var r = CoverGeometry.ImageRect(w, h, CoverGeometry.TabReach, iw, ih, offset);
        Assert.True(r.X <= 0.001 && r.Right >= w - 0.001, $"the full width is covered ({r})");
        Assert.True(r.Y <= -CoverGeometry.TabReach + 0.001, $"the tab's piece above the page is covered ({r})");
        Assert.True(r.Bottom >= h - 0.001, $"down to the cover's bottom ({r})");
        Assert.Equal(iw / ih, r.Width / r.Height, 6); // never distorted
    }

    [Fact]
    public void TheOffset_MovesThePictureFromItsTopToItsBottom()
    {
        var top = CoverGeometry.ImageRect(1000, 252, 40, 1000, 3000, 0);
        var bottom = CoverGeometry.ImageRect(1000, 252, 40, 1000, 3000, 1);
        Assert.Equal(-40, top.Y, 6);
        Assert.Equal(252, bottom.Bottom, 6);
    }

    [Fact]
    public void TheTabAndThePage_SeeTheSamePixelAtTheirSeam()
    {
        // a tab from x = 120 to 280 directly above the page (its bottom edge at y = 0)
        var cover = CoverGeometry.ImageRect(1200, 252, 40, 1600, 400, 0.5);
        var inTab = CoverGeometry.Into(cover, (120, -40));
        // the same page point (x 200, y 0) seen from the page and from the tab maps to the same place in the picture
        var u1 = (200 - cover.X) / cover.Width;
        var v1 = (0 - cover.Y) / cover.Height;
        var u2 = (200 - 120 - inTab.X) / inTab.Width;
        var v2 = (40 - inTab.Y) / inTab.Height;
        Assert.Equal(u1, u2, 9);
        Assert.Equal(v1, v2, 9);
    }

    [Fact]
    public void TheGradient_IsContinuousAcrossTheSeam()
    {
        var cover = ConceptACovers.All[3];
        var (a, b) = (cover.Top, cover.Bottom);
        var line = CoverGeometry.GradientLine(1200, 252, 40);
        // just above and just below the seam (y = 0) at several x: the colours differ by at most one step per channel
        foreach (var x in new[] { 0.0, 150, 600, 1199 })
        {
            var above = CoverGeometry.GradientAt(a, b, line, x, -0.5);
            var below = CoverGeometry.GradientAt(a, b, line, x, 0.5);
            Assert.True(Math.Abs(above.R - below.R) <= 1 && Math.Abs(above.G - below.G) <= 1 && Math.Abs(above.B - below.B) <= 1, $"x {x}: {above} vs {below}");
        }
        // and the line spans the tab's piece too: its start is under the tab, not at the page's top
        Assert.Equal(-40, line.Y0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HeaderPlates_ReadAtAA_OverAnyCover(bool dark) =>
        Assert.True(HeaderPlates.WorstContrast(dark) >= Wcag.AaNormalText, $"worst contrast {HeaderPlates.WorstContrast(dark):0.00}");

    [Fact]
    public void AThinnerPlate_WouldNotBeEnough_SoTheOpacityIsChosenForAReason() =>
        Assert.True(HeaderPlates.WorstContrast(dark: true, opacity: 0.2) < Wcag.AaNormalText);

    [Fact]
    public void ShellOuterGap_AndDerivedTitleRailConstants_AreMathematicallyConsistent()
    {
        Assert.Equal(8.0, CoverGeometry.ShellOuterGap);
        Assert.Equal(48.0, CoverGeometry.ActivityRailWidth);
        Assert.Equal(CoverGeometry.ShellOuterGap + CoverGeometry.TitleBarPlateHeight + CoverGeometry.ShellOuterGap, CoverGeometry.TitleBarHeight);
        Assert.Equal(CoverGeometry.TitleBarHeight - CoverGeometry.ShellOuterGap, CoverGeometry.TabReach);
        Assert.Equal(CoverGeometry.ShellOuterGap + CoverGeometry.ActivityRailWidth, CoverGeometry.CollapsedRailWidth);
    }
}
