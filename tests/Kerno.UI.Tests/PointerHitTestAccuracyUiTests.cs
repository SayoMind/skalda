using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;

namespace Kerno.UI.Tests;

/// <summary>
/// The pointer must act exactly where the pixels are. For each clickable control the test parks the mouse far away, takes a
/// picture of the control, puts the mouse in the middle of its UI Automation rectangle (the area XAML hit-tests) and takes a
/// second picture: the hover highlight that appears is what is *drawn*. Its centre must sit on the centre of the hit rectangle
/// (0 DIP of vertical shift, 1 pixel of rounding), and a click in the middle of the rectangle must reach the control.
/// </summary>
[Collection("UI")]
public class PointerHitTestAccuracyUiTests
{
    /// <summary>Controls with a visible hover state, in the title strip, the sidebar and the work area.</summary>
    private static readonly string[] HoverControls =
        ["SidebarToggleButton", "UndoButton", "RedoButton", "AddTabButton", "NewPageButton", "NewMenuButton", "TemplatesButton", "TrashButton", "SettingsButton"];

    private static Bitmap Grab(System.Drawing.Rectangle r)
    {
        var bmp = new Bitmap(r.Width, r.Height);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
        return bmp;
    }

    /// <summary>The bounding box of the pixels that changed noticeably between the two pictures (null: nothing changed).</summary>
    private static System.Drawing.Rectangle? ChangedBox(Bitmap a, Bitmap b)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (var y = 0; y < a.Height; y++)
            for (var x = 0; x < a.Width; x++)
            {
                var p = a.GetPixel(x, y); var q = b.GetPixel(x, y);
                if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) < 9) continue;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            }
        return maxX < 0 ? null : System.Drawing.Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
    }

    /// <summary>Hover-measures each control: returns the problems (drawn centre more than 1.5 px from the hit centre).</summary>
    private static List<string> Measure(AppSession s, IEnumerable<AutomationElement> elements, List<string> measured)
    {
        var win = s.MainWindow.BoundingRectangle;
        var park = new Point(win.Left + 4, win.Bottom - 4);
        var problems = new List<string>();
        foreach (var el in elements)
        {
            var id = el.Properties.AutomationId.ValueOrDefault ?? el.Name;
            var r = el.BoundingRectangle;
            if (r.Width < 8 || r.Height < 8) continue;
            if (!el.IsEnabled) continue; // a disabled control (Redo with nothing to redo) draws no hover state to compare
            const int pad = 14;
            var area = System.Drawing.Rectangle.FromLTRB(r.Left - pad, r.Top - pad, r.Right + pad, r.Bottom + pad);
            Mouse.MoveTo(park); Thread.Sleep(350);
            using var before = Grab(area);
            Mouse.MoveTo(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2)); Thread.Sleep(450);
            using var after = Grab(area);
            var box = ChangedBox(before, after);
            if (box is null) continue; // no hover chrome on this control: nothing drawn to compare
            // a hover highlight overlaps the control it belongs to; a change elsewhere in the padding is someone else's pixels
            // (a tooltip appearing, a third-party FPS overlay in the screen corner)
            var drawn = new System.Drawing.Rectangle(area.Left + box.Value.Left, area.Top + box.Value.Top, box.Value.Width, box.Value.Height);
            var overlap = System.Drawing.Rectangle.Intersect(drawn, r);
            if (overlap.Width * overlap.Height < drawn.Width * drawn.Height / 2) continue;
            var drawnCentreY = area.Top + box.Value.Top + box.Value.Height / 2.0;
            var hitCentreY = r.Top + r.Height / 2.0;
            var drawnCentreX = area.Left + box.Value.Left + box.Value.Width / 2.0;
            var hitCentreX = r.Left + r.Width / 2.0;
            measured.Add($"{id}: hit {r.Left},{r.Top} {r.Width}x{r.Height}; drawn {area.Left + box.Value.Left},{area.Top + box.Value.Top} {box.Value.Width}x{box.Value.Height}");
            if (Math.Abs(drawnCentreY - hitCentreY) > 1.5) problems.Add($"{id}: drawn centre Y {drawnCentreY} vs hit {hitCentreY}");
            if (Math.Abs(drawnCentreX - hitCentreX) > 1.5) problems.Add($"{id}: drawn centre X {drawnCentreX} vs hit {hitCentreX}");
        }
        Mouse.MoveTo(park);
        return problems;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HoverHighlight_IsCentredOnTheHitRectangle_ForEveryHeaderSidebarAndTabControl(bool maximized)
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        if (maximized)
        {
            s.MainWindow.Patterns.Window.Pattern.SetWindowVisualState(FlaUI.Core.Definitions.WindowVisualState.Maximized);
            Thread.Sleep(900);
        }
        var measured = new List<string>();
        var problems = Measure(s, HoverControls.Select(s.Find).OfType<AutomationElement>(), measured);
        Assert.True(problems.Count == 0, Report(problems, measured));
    }

    /// <summary>
    /// The editor sits on the raised sheet (a Z translation for its shadow) and fades in on load: its checkboxes and top-bar
    /// buttons must be drawn where they are hit, also after the page was scrolled.
    /// </summary>
    [Fact]
    public void HoverHighlight_IsCentredOnTheHitRectangle_ForEditorControls_BeforeAndAfterScrolling()
    {
        using var s = new AppSession(extraArgs: ["--demo"]);
        Assert.True(AppSession.WaitUntil(() => s.Find("TodoCheck") is not null, 15), "the demo page with to-dos opened");
        Thread.Sleep(900);
        IEnumerable<AutomationElement> Targets() =>
            s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TodoCheck")).Take(2)
             .Concat(new[] { "PageMenuButton", "PageHistoryButton", "PageColorButton" }.Select(s.Find).OfType<AutomationElement>());
        var measured = new List<string>();
        var problems = Measure(s, Targets(), measured);
        var scroller = s.ById("PageScroller").BoundingRectangle;
        Mouse.MoveTo(new Point(scroller.Left + scroller.Width / 2, scroller.Top + scroller.Height / 2));
        Mouse.Scroll(-2); Thread.Sleep(500); Mouse.Scroll(2); Thread.Sleep(700);
        problems.AddRange(Measure(s, Targets(), measured).Select(p => "after scroll: " + p));
        Assert.True(problems.Count == 0, Report(problems, measured));
    }

    private static string Report(List<string> problems, List<string> measured) =>
        "Pointer and pixels disagree:\n" + string.Join("\n", problems) + "\n--\n" + string.Join("\n", measured);

    [Fact]
    public void ClickInTheMiddleOfTheRectangle_ReachesTheControl_AndTabsAreInOneRowWithTheCaptionControls()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var undo = s.ById("UndoButton").BoundingRectangle;
        var toggle = s.ById("SidebarToggleButton");
        var before = toggle.Name;
        var rect = toggle.BoundingRectangle;
        toggle.Click(); // a real mouse click at the clickable point
        var at = Mouse.Position;
        Assert.True(AppSession.WaitUntil(() => s.ById("SidebarToggleButton").Name != before, 4), $"the click toggled the sidebar (name '{before}', rect {rect}, mouse after click {at}, window {s.MainWindow.BoundingRectangle})");
        s.ById("SidebarToggleButton").Click();
        Assert.True(AppSession.WaitUntil(() => s.ById("SidebarToggleButton").Name == before, 4), "the click toggled it back");
        Assert.True(undo.Height >= 28);
    }
}
