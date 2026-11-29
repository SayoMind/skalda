using Skalda.Core.Model;
using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Theming;

/// <summary>Page backgrounds: stored per page (schema v3), adapted in OKLCH to each theme with readable text.</summary>
public class PageColorTests
{
    public static IEnumerable<object[]> AllColors() =>
        PageColors.Presets.Select(p => new object[] { p.Key }).Concat([["#FF0000"], ["#00FF00"], ["#0000FF"], ["#000000"], ["#FFFFFF"], ["#123456"]]);

    [Theory, MemberData(nameof(AllColors))]
    public void EveryColor_ReadsAtWcagAA_InBothThemes(string value)
    {
        foreach (var dark in new[] { false, true })
        {
            var p = PageColors.Adapt(value, dark)!;
            Assert.True(Wcag.Contrast(p.Text, p.Background) >= 7, $"{value} {(dark ? "dark" : "light")} text {Wcag.Contrast(p.Text, p.Background):0.0}:1");
            Assert.True(Wcag.Contrast(p.SecondaryText, p.Background) >= Wcag.AaNormalText, $"{value} secondary");
            Assert.True(Wcag.Contrast(p.Text, p.InactiveTab) >= Wcag.AaNormalText, $"{value} tab text");
        }
    }

    [Theory, MemberData(nameof(AllColors))]
    public void LightIsAPastel_DarkIsADeepToneOfTheSameHue(string value)
    {
        var light = ColorSpace.ToOklch(PageColors.Adapt(value, false)!.Background);
        var dark = ColorSpace.ToOklch(PageColors.Adapt(value, true)!.Background);
        Assert.InRange(light.L, 0.9, 0.98);
        Assert.InRange(dark.L, 0.2, 0.33);
        var seed = ColorSpace.ToOklch(PageColors.Seed(value)!.Value);
        if (seed.C > 0.04 && light.C > 0.01 && dark.C > 0.01)
        {
            Assert.True(HueDistance(light.H, seed.H) < 12, $"{value}: light hue {light.H:0} vs {seed.H:0}");
            Assert.True(HueDistance(dark.H, seed.H) < 12, $"{value}: dark hue {dark.H:0} vs {seed.H:0}");
        }
    }

    private static double HueDistance(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);

    [Fact]
    public void DefaultAndInvalidValues_MeanTheThemeColor()
    {
        Assert.Null(PageColors.Adapt(null, false));
        Assert.Null(PageColors.Adapt("default", true));
        Assert.Null(PageColors.Normalize("not-a-color"));
        Assert.Equal("#ABCDEF", PageColors.Normalize("abcdef"));
        Assert.Equal("sage", PageColors.Normalize(" sage "));
        Assert.Equal(11, PageColors.Presets.Count);
    }

    [Fact]
    public void TheBackgroundIsStoredWithThePage_AndSurvivesReopening()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"));
        try
        {
            string id;
            using (var ws = Workspace.Create(dir, "Colors"))
            {
                var ed = ws.CreateEditor();
                var page = Skalda.Core.Editing.Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Tinted");
                id = page.Block.Id;
                ed.Commit([page]);
                ed.Commit([new Skalda.Core.Editing.SetPageMeta(id, ws.Blocks.GetPageMeta(id)! with { Background = "lavender" })]);
                Assert.Equal("lavender", ws.Blocks.GetPageMeta(id)!.Background);
                ed.Undo();
                Assert.Null(ws.Blocks.GetPageMeta(id)!.Background);
                ed.Redo();
            }
            using var again = Workspace.Open(dir);
            Assert.Equal("lavender", again.Blocks.GetPageMeta(id)!.Background);
            Assert.Equal(4, Migrations.LatestVersion);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
