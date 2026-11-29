using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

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

        // the first tab's left edge is strictly flush with ContentSheet.Left (ΔX <= 0.5 DIP)
        var contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
        var first = Tabs(s)[0].BoundingRectangle;
        Assert.True(Math.Abs(first.Left - contentLeft) <= Math.Max(1.0, 0.5 * k), $"ΔX {Math.Abs(first.Left - contentLeft) / k:0.##} DIP (tab={first.Left}, sheet={contentLeft})");

        // active tab and upper page area must have identical pixel color (ΔRGB <= 1) on the initial tab
        var tabSample = Patch(s, first.Left + (int)(8 * k), first.Bottom - (int)(5 * k));
        var pageSample = Patch(s, first.Left + (int)(24 * k), first.Bottom + (int)(20 * k));
        Assert.True(MaxDelta(tabSample, pageSample) <= 1, $"Tab 1 pixel mismatch: tab={tabSample} page={pageSample}");

        // another tab active: still square, inactive first tab still strictly flush with ContentSheet.Left
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "the second tab is active");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle)) + Corners(s).Length), "settled");
        Thread.Sleep(250);
        Assert.Equal([0, 8, 8, 8], Corners(s));
        first = Tabs(s)[0].BoundingRectangle;
        var second = Tabs(s)[1].BoundingRectangle;
        contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
        Assert.True(Math.Abs(first.Left - contentLeft) <= Math.Max(1.0, 0.5 * k), $"ΔX {Math.Abs(first.Left - contentLeft) / k:0.##} DIP with another tab active");

        var tab2Sample = Patch(s, second.Left + (int)(8 * k), second.Bottom - (int)(5 * k));
        var tab2PageSample = Patch(s, contentLeft + (int)(24 * k), second.Bottom + (int)(20 * k));
        Assert.True(MaxDelta(tab2Sample, tab2PageSample) <= 1, $"Tab 2 plain pixel mismatch: tab={tab2Sample} page={tab2PageSample}");

        // give Tab 2 a coloured background (sky) and verify the active tab matches the page's adapted colour (ΔRGB <= 1)
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColor_sky")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle))), "coloured page settled");
        Thread.Sleep(250);
        var skyTabSample = Patch(s, second.Left + (int)(8 * k), second.Bottom - (int)(5 * k));
        var skyPageSample = Patch(s, contentLeft + (int)(24 * k), second.Bottom + (int)(20 * k));
        Assert.True(MaxDelta(skyTabSample, skyPageSample) <= 1, $"Tab 2 coloured pixel mismatch: tab={skyTabSample} page={skyPageSample}");

        // switch back to Tab 1 and add a cover: verify square corner and exact flush alignment across Tab 1, CoverArea, and ContentSheet
        Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntil(() => Tabs(s)[0].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "first tab re-selected");
        Thread.Sleep(250);
        first = Tabs(s)[0].BoundingRectangle;
        contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
        Assert.True(Math.Abs(first.Left - contentLeft) <= Math.Max(1.0, 0.5 * k), $"ΔX {Math.Abs(first.Left - contentLeft) / k:0.##} DIP on re-selected Tab 1");
        var top = first.Bottom + 1;
        var corner = Patch(s, contentLeft + 1, top + 1, 1, 1);
        var page = Patch(s, contentLeft + (int)(24 * k), top + (int)(24 * k), 5, 3);
        Assert.True(MaxDelta(corner, page) <= 2, $"the corner is square ({corner} vs page {page})");

        s.ById("AddCoverButton").AsButton().Invoke();
        var grads = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_gradients")))!;
        if (grads.Patterns.SelectionItem.IsSupported) grads.Patterns.SelectionItem.Pattern.Select(); else grads.Click();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverGradient")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("CoverArea") is not null, 4), "cover area visible");
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + s.ById("CoverArea").BoundingRectangle), "cover settled");
        first = Tabs(s)[0].BoundingRectangle;
        var coverLeft = s.ById("CoverArea").BoundingRectangle.Left;
        contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
        Assert.True(Math.Abs(first.Left - coverLeft) <= Math.Max(1.0, 0.5 * k), $"Tab 1 vs CoverArea ΔX={Math.Abs(first.Left - coverLeft) / k:0.##} DIP");
        Assert.True(Math.Abs(first.Left - contentLeft) <= Math.Max(1.0, 0.5 * k), $"Tab 1 vs ContentSheet ΔX={Math.Abs(first.Left - contentLeft) / k:0.##} DIP");
        // inactive Tab 1 over covered page also aligns flush with sheet/cover
        Tabs(s)[1].Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntil(() => Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "second tab selected");
        Thread.Sleep(200);
        first = Tabs(s)[0].BoundingRectangle;
        contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
        Assert.True(Math.Abs(first.Left - contentLeft) <= Math.Max(1.0, 0.5 * k), $"Inactive Tab 1 vs ContentSheet ΔX={Math.Abs(first.Left - contentLeft) / k:0.##} DIP");
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void ActiveTab_MatchesPageSurface_InBothThemes(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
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

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void LeftShellOuterGap_HasZeroShadowBleed_BetweenSidebarPlatesAndContentSheet(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            "{ \"theme\": \"" + theme.ToLowerInvariant() + "\", \"appearance\": { \"disableTransparency\": true } }");
        try
        {
            using var s = new AppSession(root);
            var k = Scale(s);
            Thread.Sleep(400);

            // Collapse sidebar to isolate clean 8 DIP left ShellOuterGap between rail plates (x=8..52) and ContentSheet (x=60)
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("SidebarFooterCard").BoundingRectangle.Width / k <= 50, 5));
            Thread.Sleep(450);

            var togglePlate = s.ById("SidebarTogglePlate").BoundingRectangle;
            var footer = s.ById("SidebarFooterCard").BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;

            var cleanRailBg = Patch(s, togglePlate.Left + (int)(10 * k), togglePlate.Bottom + (int)(60 * k), 6, 6);
            var gapXNearSheet = sheet.Left - (int)(3 * k);
            Assert.True(gapXNearSheet >= footer.Right + 1, $"gap sample X={gapXNearSheet} sits cleanly inside left gap [{footer.Right}..{sheet.Left}]");
            var gapSample = Patch(s, gapXNearSheet, togglePlate.Bottom + (int)(80 * k), 2, 12);
            var gapDelta = MaxDelta(cleanRailBg, gapSample);
            Assert.True(gapDelta <= 2, $"{theme}: left ShellOuterGap must stay free of dark shadow smudge ({gapSample} vs backdrop {cleanRailBg}, Δ={gapDelta})");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
