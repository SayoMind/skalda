using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Kerno.UI.Tests;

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

    /// <summary>A red colour cover (#E03E3E) on the welcome page, with the picker closed and the strip settled.</summary>
    private static void AddRedCover(AppSession s)
    {
        s.MainWindow.SetForeground();
        s.ById("AddCoverButton").AsButton().Invoke();
        var colors = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_colors")))!;
        if (colors.Patterns.SelectionItem.IsSupported) colors.Patterns.SelectionItem.Pattern.Select(); else colors.Click();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColor")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ChangeCoverButton") is not null), "the page has a cover");
        s.MainWindow.Focus(); // closes the picker
        Mouse.MoveTo(new Point(s.MainWindow.BoundingRectangle.Left + 30, s.MainWindow.BoundingRectangle.Bottom - 120)); // over the sidebar, not the cover
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + s.ById("PageScroller").BoundingRectangle), "settled");
        Thread.Sleep(400); // fades finish
    }

    [Fact]
    public void TheCover_RunsFromTheActiveTab_ThroughTheTopBar_WithoutAGap_AndItsButtonsShowOnHover()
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

        // the cover's buttons: hidden at rest (the cover shows through where they are)…
        var change = s.ById("ChangeCoverButton").BoundingRectangle;
        var centre = new Point(change.Left + change.Width / 2, change.Top + change.Height / 2);
        var atRest = Sample(s, centre.X - 1, centre.Y + (int)(10 * k));
        Assert.True(IsCoverRed(atRest), $"no buttons over the cover at rest ({atRest})");
        Assert.Contains("Change cover", s.ById("ChangeCoverButton").Name); // named for screen readers even while hidden

        // …and on one plate when the pointer is over the cover
        s.MainWindow.SetForeground();
        Glide(new Point(body.Left + (int)(200 * k), body.Top + (int)(60 * k))); // over the cover (the window onto it above the sheet)
        Assert.True(AppSession.WaitUntil(() => !IsCoverRed(Sample(s, centre.X - 1, centre.Y + (int)(10 * k))), 3), $"the plate fades in on hover (pointer {Mouse.Position}, button {change})");
        var plate = s.ById("CoverActions").BoundingRectangle;
        foreach (var id in new[] { "ChangeCoverButton", "UploadCoverButton", "RemoveCoverButton" })
        {
            var r = s.ById(id).BoundingRectangle;
            Assert.True(r.Left >= plate.Left && r.Right <= plate.Right && r.Top >= plate.Top && r.Bottom <= plate.Bottom, $"{id} is on the plate");
            Assert.True(Math.Abs(r.Width / k - 32) <= 1.5 && Math.Abs(r.Height / k - 32) <= 1.5, $"{id} is a 32×32 icon button");
        }

        // leaving the cover hides them again (down onto the page's text)
        Glide(new Point(body.Left + (int)(200 * k), body.Bottom - (int)(80 * k)));
        Assert.True(AppSession.WaitUntil(() => IsCoverRed(Sample(s, centre.X - 1, centre.Y + (int)(10 * k))), 3), "the plate fades out when the pointer leaves");
    }

    [Fact]
    public void TheGradientCover_JoinsTabAndPage_WithoutASeam()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        s.ById("AddCoverButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverGradient")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ChangeCoverButton") is not null), "the gradient cover is applied");
        s.MainWindow.Focus();
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].Properties.HelpText.ValueOrDefault ?? ""), "gradient settled");
        Thread.Sleep(350);

        var k = Scale(s);
        var tab = Tabs(s)[0].BoundingRectangle;
        var x = tab.Left + (int)(10 * k);
        var gradTabBottom = Sample(s, x, tab.Bottom - (int)(3 * k), 3, 2);
        var gradPageTop = Sample(s, x, tab.Bottom + (int)(2 * k), 3, 2);
        Assert.True(MaxDelta(gradTabBottom, gradPageTop) <= 1, $"gradient cover: seamless tab-to-page join ({gradTabBottom} vs {gradPageTop})");
    }

    [Fact]
    public void TheTopBarPlates_TurnDenseOverACover_AndTheSaveButton_SitsBetweenHistoryAndMore_AndSaves()
    {
        using var s = new AppSession();
        var k = Scale(s);
        Assert.Equal("plate=quiet", s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault);
        var history = s.ById("PageHistoryButton").BoundingRectangle;
        var save = s.ById("SaveButton").BoundingRectangle;
        var more = s.ById("PageMenuButton").BoundingRectangle;
        Assert.True(history.Right <= save.Left && save.Right <= more.Left, $"History {history} · Save {save} · ⋯ {more}");
        Assert.Equal("Save", s.ById("SaveButton").Name);
        // the plate holds all five actions, each aligned to the 36 DIP Shell grid height
        var plate = s.ById("PageActionsPlate").BoundingRectangle;
        foreach (var id in new[] { "PageColorButton", "PageCommentsButton", "PageHistoryButton", "SaveButton", "PageMenuButton" })
        {
            var r = s.ById(id).BoundingRectangle;
            Assert.True(r.Left >= plate.Left - 1 && r.Right <= plate.Right + 1 && r.Top >= plate.Top - 1 && r.Bottom <= plate.Bottom + 1, $"{id} {r} is on the plate {plate}");
            Assert.True(Math.Abs(r.Height / k - 36) <= 1.5, $"{id} is 36 DIP high ({r.Height / k:0.#})");
        }

        // type something, then save at once with the button: the state becomes "saved"
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("Saved by the button");
        s.ById("SaveButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => (s.ById("SaveButton").Properties.HelpText.ValueOrDefault ?? "").StartsWith("state=saved", StringComparison.Ordinal), 5),
            $"the button reports the save ({s.ById("SaveButton").Properties.HelpText.ValueOrDefault})");

        AddRedCover(s);
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 3), "over a cover the plates are the dense scrim");
    }
}
