using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Skalda.UI.Tests;

/// <summary>
/// A page with a cover reads as one surface from the active tab down: the cover starts at the very top of the sheet (under the top bar,
/// no unpainted band between the tab and the cover), the active tab and the cover meet without a seam, the cover's buttons are hidden
/// until the pointer is over the cover, and the save button sits between History and ⋯ and saves on a click.
/// </summary>
[Collection("UI")]
public class CoverHeaderContinuityUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;

    /// <summary>Puts the pointer near <paramref name="target"/> and glides onto it in small relative steps, as a hand does (absolute jumps
    /// do not always reach the app as pointer moves).</summary>
    private static void Glide(Point target)
    {
        Mouse.MoveTo(new Point(target.X - 80, target.Y));
        Thread.Sleep(100);
        for (var i = 0; i < 8; i++) { mouse_event(0x0001, 10, 0, 0, IntPtr.Zero); Thread.Sleep(20); }
        Thread.Sleep(150);
    }
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static Color Sample(AppSession s, int x, int y, int w = 3, int h = 2) =>
        s.SampleRect(new Rectangle(x, y, w, h));

    private static int MaxDelta(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    private static int Distance(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
    private static bool IsCoverRed(Color c) => c.R > 170 && c.G < 120 && c.B < 120;

    /// <summary>A red colour cover (#E03E3E) on the active page via Upload/Custom solid color, with picker closed.</summary>
    private static void AddRedCover(AppSession s)
    {
        s.MainWindow.SetForeground();
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_upload")))!.AsButton().Invoke();
        var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColorCustom")))!;
        if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
        else customExp.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput")) is not null, 5));
        s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput"))!.Patterns.Value.Pattern.SetValue("#E03E3E");
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverCustomApply")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover"), "the page has a cover");
        s.MainWindow.Focus(); // closes the picker
        Mouse.MoveTo(new Point(s.MainWindow.BoundingRectangle.Left + 30, s.MainWindow.BoundingRectangle.Bottom - 120)); // over the sidebar, not the cover
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + s.ById("PageScroller").BoundingRectangle), "settled");
        Thread.Sleep(400); // fades finish
    }

    [Fact]
    public void TheCover_RunsFromTheActiveTab_ThroughTheTopBar_WithoutAGap_AndLivesInTheAppearanceMenu()
    {
        using var s = new AppSession();
        AddRedCover(s);
        var k = Scale(s);
        var tab = Tabs(s)[0].BoundingRectangle;
        var body = s.ById("PageScroller").BoundingRectangle; // the page body under the 52 DIP top bar

        // the tab, the seam, the top bar's band and the cover below it are all the cover's red: exact pixel match (ΔRGB <= 1) across the seam
        var x = tab.Left + (int)(10 * k);
        var onTab = Sample(s, x, tab.Bottom - (int)(5 * k));
        var seam = Sample(s, x, tab.Bottom - 1, 3, 3);
        var topBar = Sample(s, x, tab.Bottom + (int)(20 * k));
        var below = Sample(s, x, tab.Bottom + (int)(80 * k));
        foreach (var (name, c) in new[] { ("tab", onTab), ("seam", seam), ("top bar band", topBar), ("cover", below) })
            Assert.True(IsCoverRed(c), $"{name} is the cover's red ({c})");
        Assert.True(MaxDelta(onTab, topBar) <= 1, $"solid cover: tab and top bar match pixel-for-pixel ({onTab} vs {topBar})");
        Assert.True(MaxDelta(seam, below) <= 1, $"solid cover: no seam between tab and cover ({seam} vs {below})");

        // Cover area is clean with no separate floating CoverActions plate (all cover controls live inside PageColorButton's flyout).
        Assert.Null(s.Find("CoverActions"));
        Assert.Null(s.Find("ChangeCoverButton"));
        var overCoverClearArea = Sample(s, body.Right - (int)(130 * k), tab.Bottom + (int)(120 * k));
        Assert.True(IsCoverRed(overCoverClearArea), $"cover stays unobstructed across open cover area ({overCoverClearArea})");

        // Opening PageColorButton shows the unified Appearance flyout containing background swatches AND cover picker/remove controls.
        s.ById("PageColorButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("PageColor_cream") is not null && s.Find("CoverTab_landscapes") is not null && s.Find("RemoveCoverButton") is not null, 4),
            "unified appearance menu shows both page color and cover controls");
        s.ById("PageTitleBox").Focus();
    }

    [Fact]
    public void TheGradientCover_JoinsTabAndPage_WithoutASeam()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_fjord-mist")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover"), "the Concept A cover is applied");
        s.MainWindow.Focus();
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].Properties.HelpText.ValueOrDefault ?? ""), "cover settled");
        Thread.Sleep(350);

        var k = Scale(s);
        var tab = Tabs(s)[0].BoundingRectangle;
        var x = tab.Left + (int)(10 * k);
        var gradTabBottom = Sample(s, x, tab.Bottom - (int)(3 * k), 3, 2);
        var gradPageTop = Sample(s, x, tab.Bottom + (int)(2 * k), 3, 2);
        Assert.True(MaxDelta(gradTabBottom, gradPageTop) <= 4, $"Concept A cover: seamless tab-to-page join ({gradTabBottom} vs {gradPageTop})");
    }

    [Fact]
    public void TheTopBarPlates_TurnDenseOverACover_CenterOnCoverUnderMaximize_AndScrollWithPage()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=quiet", 5));
        Assert.True(AppSession.WaitUntilStable(() => s.ById("PageActionsPlate").BoundingRectangle.ToString()), "actions settled");

        var color = s.ById("PageColorButton").BoundingRectangle;
        var comments = s.ById("PageCommentsButton").BoundingRectangle;
        var history = s.ById("PageHistoryButton").BoundingRectangle;
        var save = s.ById("SaveButton").BoundingRectangle;
        var more = s.ById("PageMenuButton").BoundingRectangle;
        Assert.True(color.Right <= comments.Left && comments.Right <= history.Left && history.Right <= save.Left && save.Right <= more.Left,
            $"horizontal order: Color {color} · History {history} · Save {save} · ⋯ {more}");
        Assert.Equal("Save", s.ById("SaveButton").Name);

        var plate = s.ById("PageActionsPlate").BoundingRectangle;
        Assert.True(plate.Width > plate.Height * 3, $"PageActionsPlate stays strictly horizontal ({plate})");
        foreach (var id in new[] { "PageColorButton", "PageCommentsButton", "PageHistoryButton", "SaveButton", "PageMenuButton" })
        {
            var r = s.ById(id).BoundingRectangle;
            Assert.True(r.Left >= plate.Left - 1 && r.Right <= plate.Right + 1 && r.Top >= plate.Top - 1 && r.Bottom <= plate.Bottom + 1, $"{id} {r} is inside plate {plate}");
            Assert.True(Math.Abs(r.Width / k - 36) <= 1.5 && Math.Abs(r.Height / k - 36) <= 1.5, $"{id} is 36×36 DIP ({r.Width / k:0.#}×{r.Height / k:0.#})");
        }

        // type something via UIA ValuePattern, then save at once with the button: the state becomes "saved"
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("Saved by the button");
        s.ById("SaveButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => (s.ById("SaveButton").Properties.HelpText.ValueOrDefault ?? "").StartsWith("state=saved", StringComparison.Ordinal), 5),
            $"the button reports the save ({s.ById("SaveButton").Properties.HelpText.ValueOrDefault})");

        AddRedCover(s);
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 3), "over a cover the plates are the dense scrim");

        Assert.True(AppSession.WaitUntilStable(() => s.ById("PageActionsPlate").BoundingRectangle + "|" + s.ById("CoverArea").BoundingRectangle), "cover plate settled");
        var pageScroller = s.ById("PageScroller").BoundingRectangle;
        var sheetVisualTop = pageScroller.Top - 52.0 * k;
        var coverPlate = s.ById("PageActionsPlate").BoundingRectangle;
        var topDist = (coverPlate.Top - sheetVisualTop) / k;
        var rightDist = (pageScroller.Right - coverPlate.Right) / k;
        Assert.True(coverPlate.Width > coverPlate.Height * 3, $"cover plate stays horizontal ({coverPlate})");
        Assert.True(topDist >= 2 && topDist <= 14, $"cover plate anchored at top of cover ({topDist:0.#} DIP)");
        Assert.True(rightDist >= 6 && rightDist <= 20, $"cover plate anchored at top-right of cover ({rightDist:0.#} DIP)");
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void WinUi04_SelectedCoveredTabCloseGlyphHasContrast(string theme)
    {
        using var s = new AppSession();
        SettingsHub.Category(s, "Appearance & Themes", "ThemeCombo");
        s.ById("ThemeCombo").AsComboBox().Select(theme);
        SettingsHub.Close(s);
        AddRedCover(s);
        var button = s.ById("CloseButton").BoundingRectangle;
        using var pixels = s.GrabRect(button);
        var background = pixels.GetPixel(2, 2);
        var contrasting = 0;
        for (var y = pixels.Height / 4; y < 3 * pixels.Height / 4; y++)
            for (var x = pixels.Width / 4; x < 3 * pixels.Width / 4; x++)
                if (Distance(pixels.GetPixel(x, y), background) > 280) contrasting++;
        Assert.True(contrasting > 3, $"Only {contrasting} contrasting glyph pixels in {theme}");
    }
}
