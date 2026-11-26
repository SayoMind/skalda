using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Kerno.UI.Tests;

/// <summary>
/// The sheet's top-left corner is square for good (whichever tab is active), and the first tab's left edge and the sheet's left edge are
/// one vertical line (ΔX = 0).
/// </summary>
[Collection("UI")]
public class WorkspaceCornerAndTabFlushUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static double[] Corners(AppSession s)
    {
        var help = s.ById("PageTabs").Properties.HelpText.ValueOrDefault ?? "";
        var value = help.Split(';').FirstOrDefault(p => p.StartsWith("sheetCorners=", StringComparison.Ordinal))?["sheetCorners=".Length..] ?? "";
        return value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    private static Color Patch(AppSession s, int x, int y, int w = 5, int h = 3) =>
        s.SampleRect(new Rectangle(x, y, w, h));

    private static int MaxDelta(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    [Fact]
    public void TheSheetsTopLeftCorner_IsAlwaysSquare_AndTheFirstTabIsFlushWithIt()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        var k = Scale(s);
        Assert.True(AppSession.WaitUntil(() => Corners(s).Length == 4, 5), "the sheet reports its corners");
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle.ToString()), "initial tab settled");
        Thread.Sleep(200);
        Assert.Equal([0, 8, 8, 8], Corners(s));

        // the first tab's left edge is the sheet's left edge (the page starts after the sheet's 1 DIP rim)
        var sheetLeft = s.ById("PageScroller").BoundingRectangle.Left - Math.Round(k);
        var first = Tabs(s)[0].BoundingRectangle;
        Assert.True(Math.Abs(first.Left - sheetLeft) <= 1, $"ΔX {first.Left - sheetLeft} px");

        // active tab and upper page area must have identical pixel color (ΔRGB <= 1) on the initial tab
        var tabSample = Patch(s, first.Left + (int)(8 * k), first.Bottom - (int)(5 * k));
        var pageSample = Patch(s, first.Left + (int)(24 * k), first.Bottom + (int)(20 * k));
        Assert.True(MaxDelta(tabSample, pageSample) <= 1, $"Tab 1 pixel mismatch: tab={tabSample} page={pageSample}");

        // another tab active: still square, first tab still on the line, and Tab 2 matches its page color (both plain and coloured)
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "the second tab is active");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle)) + Corners(s).Length), "settled");
        Thread.Sleep(250);
        Assert.Equal([0, 8, 8, 8], Corners(s));
        first = Tabs(s)[0].BoundingRectangle;
        var second = Tabs(s)[1].BoundingRectangle;
        sheetLeft = s.ById("PageScroller").BoundingRectangle.Left - Math.Round(k);
        Assert.True(Math.Abs(first.Left - sheetLeft) <= 1, $"ΔX {first.Left - sheetLeft} px with another tab active");

        var tab2Sample = Patch(s, second.Left + (int)(8 * k), second.Bottom - (int)(5 * k));
        var tab2PageSample = Patch(s, (int)sheetLeft + (int)(24 * k), second.Bottom + (int)(20 * k));
        Assert.True(MaxDelta(tab2Sample, tab2PageSample) <= 1, $"Tab 2 plain pixel mismatch: tab={tab2Sample} page={tab2PageSample}");

        // give Tab 2 a coloured background (sky) and verify the active tab matches the page's adapted colour (ΔRGB <= 1)
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColor_sky")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle))), "coloured page settled");
        Thread.Sleep(250);
        var skyTabSample = Patch(s, second.Left + (int)(8 * k), second.Bottom - (int)(5 * k));
        var skyPageSample = Patch(s, (int)sheetLeft + (int)(24 * k), second.Bottom + (int)(20 * k));
        Assert.True(MaxDelta(skyTabSample, skyPageSample) <= 1, $"Tab 2 coloured pixel mismatch: tab={skyTabSample} page={skyPageSample}");

        // switch back to Tab 1: verify square top-left corner pixel is the page, not chrome
        Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntil(() => Tabs(s)[0].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "first tab re-selected");
        Thread.Sleep(250);
        first = Tabs(s)[0].BoundingRectangle;
        var top = first.Bottom + 1;
        var corner = Patch(s, (int)sheetLeft + 1, top + 1, 1, 1);
        var page = Patch(s, (int)sheetLeft + (int)(24 * k), top + (int)(24 * k), 5, 3);
        Assert.True(MaxDelta(corner, page) <= 2, $"the corner is square ({corner} vs page {page})");
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void ActiveTab_MatchesPageSurface_InBothThemes(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "kerno-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"" + theme.ToLowerInvariant() + "\" }");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + s.ById("PageScroller").BoundingRectangle), "settled");
            Thread.Sleep(250);
            var t = Tabs(s)[0].BoundingRectangle;
            var tabSample = Patch(s, t.Left + (int)(8 * k), t.Bottom - (int)(5 * k));
            var pageSample = Patch(s, t.Left + (int)(24 * k), t.Bottom + (int)(20 * k));
            Assert.True(MaxDelta(tabSample, pageSample) <= 1, $"{theme}: active tab {tabSample} vs page {pageSample}");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
