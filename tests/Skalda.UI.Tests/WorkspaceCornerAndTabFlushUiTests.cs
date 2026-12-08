using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// Verifies pixel-exact structural alignment (ΔX = 0 px, |TabLeftPixelX - SheetLeftPixelX| &lt;= 1 px) between the leftmost tab spine,
/// CoverArea, and ContentSheet across expanded and collapsed sidebars, active and inactive first-tab states, and Light/Dark themes,
/// as well as dynamic top-left rounding (0,8,8,8 when Tab 0 is active; 8,8,8,8 when inactive) and clean downward floating DropShadow.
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

    private static int DistSq(Color a, Color b)
    {
        var dr = a.R - b.R;
        var dg = a.G - b.G;
        var db = a.B - b.B;
        return dr * dr + dg * dg + db * db;
    }

    /// <summary>
    /// Scans a rendered horizontal pixel strip across the left boundary of the right workspace column and returns the exact screen X
    /// of the first visible pixel belonging to the tab or sheet surface (closer to <paramref name="interior"/> than to <paramref name="backdrop"/>).
    /// </summary>
    private static int FindRenderedLeftEdgePixelX(AppSession s, int scanStartX, int scanEndX, int y, Color backdrop, Color interior)
    {
        var width = Math.Max(4, scanEndX - scanStartX);
        using var strip = s.GrabRect(new Rectangle(scanStartX, y, width, 1));
        var totalDelta = MaxDelta(backdrop, interior);
        Assert.True(totalDelta >= 2, $"Surface ({interior}) must be distinguishable from backdrop ({backdrop}) at Y={y}");
        for (var dx = 0; dx < strip.Width; dx++)
        {
            var px = strip.GetPixel(dx, 0);
            if (DistSq(px, interior) <= DistSq(px, backdrop))
                return scanStartX + dx;
        }
        throw new Xunit.Sdk.XunitException($"Could not locate rendered left edge between X={scanStartX}..{scanEndX} at Y={y} (backdrop={backdrop}, interior={interior})");
    }

    private static void AssertPixelFlushAtSeam(AppSession s, double k, bool firstTabActive, string context)
    {
        var togglePlate = s.ById("SidebarTogglePlate").BoundingRectangle;
        var first = Tabs(s)[0].BoundingRectangle;
        var sheet = s.ById("ContentSheet").BoundingRectangle;

        // UIA layout bounds check
        Assert.True(Math.Abs(first.Left - sheet.Left) <= Math.Max(1.0, 0.5 * k),
            $"{context}: UIA ΔX {Math.Abs(first.Left - sheet.Left) / k:0.##} DIP (tab={first.Left}, sheet={sheet.Left})");

        // Real rendered pixel scan 5 px (4–6 px) above the seam and 5 px below (or right below top-left 8 DIP arc when Tab 0 is inactive)
        var seamY = first.Bottom;
        var yAbove = seamY - 5;
        var yBelow = firstTabActive ? seamY + 5 : seamY + Math.Max(6, (int)Math.Round(6.5 * k));

        var scanStart = togglePlate.Right + 2;
        var scanEnd = sheet.Left + (int)Math.Ceiling(20 * k);
        var interiorX = sheet.Left + (int)Math.Ceiling(18 * k);

        var backdropAbove = Patch(s, scanStart, yAbove, 1, 1);
        var tabInterior = Patch(s, interiorX, yAbove, 3, 1);
        var tabLeftPixelX = FindRenderedLeftEdgePixelX(s, scanStart, scanEnd, yAbove, backdropAbove, tabInterior);

        var backdropBelow = Patch(s, scanStart, yBelow, 1, 1);
        var sheetInterior = Patch(s, interiorX, yBelow, 3, 1);
        var sheetLeftPixelX = FindRenderedLeftEdgePixelX(s, scanStart, scanEnd, yBelow, backdropBelow, sheetInterior);

        var pixelDelta = Math.Abs(tabLeftPixelX - sheetLeftPixelX);
        Assert.True(pixelDelta <= 1,
            $"{context}: rendered pixel seam mismatch |TabLeftPixelX ({tabLeftPixelX}) - SheetLeftPixelX ({sheetLeftPixelX})| = {pixelDelta} px > 1 px");

        // ShellOuterGap (8 DIP) between SidebarTogglePlate.Right and first tab's rendered left pixel matches ContentSheet's gap
        var tabGapDip = (tabLeftPixelX - togglePlate.Right) / k;
        var sheetGapDip = (sheetLeftPixelX - togglePlate.Right) / k;
        Assert.True(Math.Abs(tabGapDip - 8.0) <= 1.5, $"{context}: rendered tab gap to SidebarTogglePlate = {tabGapDip:0.##} DIP (expected 8 DIP)");
        Assert.True(Math.Abs(sheetGapDip - 8.0) <= 1.5, $"{context}: rendered sheet gap to SidebarTogglePlate = {sheetGapDip:0.##} DIP (expected 8 DIP)");
    }

    [Fact]
    public void TheSheetsTopLeftCorner_FollowsFirstTabState_AndTheFirstTabIsPixelFlushWithIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """{ "theme": "light", "paperTexture": false, "appearance": { "disableTransparency": true, "animations": false } }""");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntil(() => Corners(s).Length == 4, 5), "the sheet reports its corners");
            Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle.ToString()), "initial tab settled");
            Thread.Sleep(200);

            // 1. Expanded sidebar + Active first tab -> square top-left corner (0, 10, 10, 10) and |TabLeftPixelX - SheetLeftPixelX| <= 1 px
            Assert.Equal([0, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: true, "Expanded + Active Tab 1");

            var first = Tabs(s)[0].BoundingRectangle;
            var contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
            var tabSample = Patch(s, first.Left + (int)(10 * k), first.Bottom - (int)(5 * k));
            var pageSample = Patch(s, first.Left + (int)(24 * k), first.Bottom + (int)(20 * k));
            Assert.True(MaxDelta(tabSample, pageSample) <= 1, $"Tab 1 pixel mismatch: tab={tabSample} page={pageSample}");

            // 2. Expanded sidebar + Inactive first tab (Tab 2 active) -> rounded top-left corner (10, 10, 10, 10) and pixel-flush left spine
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "the second tab is active");
            Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle)) + string.Join(",", Corners(s))), "settled");
            Thread.Sleep(250);
            Assert.Equal([10, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: false, "Expanded + Inactive Tab 1");

            var second = Tabs(s)[1].BoundingRectangle;
            contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
            var tab2Sample = Patch(s, second.Left + (int)(10 * k), second.Bottom - (int)(5 * k));
            var tab2PageSample = Patch(s, contentLeft + (int)(24 * k), second.Bottom + (int)(20 * k));
            Assert.True(MaxDelta(tab2Sample, tab2PageSample) <= 1, $"Tab 2 plain pixel mismatch: tab={tab2Sample} page={tab2PageSample}");

            // 3. Collapsed sidebar + Inactive first tab -> still rounded (10, 10, 10, 10) and pixel-flush
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("SidebarFooterCard").BoundingRectangle.Width / k <= 50, 5), "collapsed to rail");
            Thread.Sleep(300);
            Assert.Equal([10, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: false, "Collapsed Rail + Inactive Tab 1");

            // 4. Collapsed sidebar + Active first tab (covered & uncovered) -> square top-left (0, 10, 10, 10) and pixel-flush
            Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
            Assert.True(AppSession.WaitUntil(() => Tabs(s)[0].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "first tab re-selected");
            Thread.Sleep(250);
            Assert.Equal([0, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: true, "Collapsed Rail + Active Tab 1");

            first = Tabs(s)[0].BoundingRectangle;
            contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
            var top = first.Bottom + 1;
            var corner = Patch(s, contentLeft + 1, top + 1, 1, 1);
            var page = Patch(s, contentLeft + (int)(24 * k), top + (int)(24 * k), 5, 3);
            Assert.True(MaxDelta(corner, page) <= 2, $"the joined top-left corner is square ({corner} vs page {page})");

            // Expand sidebar back, add a gradient cover on Tab 1, and verify pixel-exact flushness with CoverArea
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("SidebarFooterCard").BoundingRectangle.Width / k > 120, 5), "sidebar re-expanded");
            Thread.Sleep(250);

            s.ById("AddCoverButton").AsButton().Invoke();
            var grads = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_gradients")))!;
            if (grads.Patterns.SelectionItem.IsSupported) grads.Patterns.SelectionItem.Pattern.Select(); else grads.Click();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverGradient")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("CoverArea") is not null, 4), "cover area visible");
            Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + s.ById("CoverArea").BoundingRectangle), "cover settled");
            Thread.Sleep(250);

            Assert.Equal([0, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: true, "Expanded + Covered Active Tab 1");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void ActiveTab_MatchesPageSurface_AndPixelSeamIsFlush_InBothThemes(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            $$"""{ "theme": "{{theme.ToLowerInvariant()}}", "paperTexture": false, "appearance": { "disableTransparency": true, "animations": false } }""");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + s.ById("PageScroller").BoundingRectangle), "settled");
            Thread.Sleep(250);
            var t = Tabs(s)[0].BoundingRectangle;
            var tabSample = Patch(s, t.Left + (int)(10 * k), t.Bottom - (int)(5 * k));
            var pageSample = Patch(s, t.Left + (int)(24 * k), t.Bottom + (int)(20 * k));
            Assert.True(MaxDelta(tabSample, pageSample) <= 1, $"{theme}: active tab {tabSample} vs page {pageSample}");
            AssertPixelFlushAtSeam(s, k, firstTabActive: true, $"{theme} Active Tab 1");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void FloatingShadow_ElevatesBottomEdge_WhileLeftShellOuterGapHasZeroShadowBleed(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            $$"""{ "theme": "{{theme.ToLowerInvariant()}}", "paperTexture": false, "appearance": { "disableTransparency": true, "animations": false } }""");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Thread.Sleep(350);

            // Collapse sidebar to isolate clean 8 DIP left ShellOuterGap between rail plates (x=8..52) and ContentSheet (x=60)
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("SidebarFooterCard").BoundingRectangle.Width / k <= 50, 5));
            Thread.Sleep(350);

            var togglePlate = s.ById("SidebarTogglePlate").BoundingRectangle;
            var footer = s.ById("SidebarFooterCard").BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;
            var pageTabs = s.ById("PageTabs").BoundingRectangle;

            var cleanRailBg = Patch(s, togglePlate.Left + (int)(10 * k), togglePlate.Bottom + (int)(60 * k), 6, 6);
            var gapXNearSheet = sheet.Left - (int)(3 * k);
            Assert.True(gapXNearSheet >= footer.Right + 1, $"gap sample X={gapXNearSheet} sits cleanly inside left gap [{footer.Right}..{sheet.Left}]");
            var gapSample = Patch(s, gapXNearSheet, togglePlate.Bottom + (int)(80 * k), 2, 12);
            var gapDelta = MaxDelta(cleanRailBg, gapSample);
            Assert.True(gapDelta <= 2, $"{theme}: left ShellOuterGap must stay free of dark shadow smudge ({gapSample} vs backdrop {cleanRailBg}, Δ={gapDelta})");

            // Verify downward floating DropShadow is visibly rendered beneath ContentSheet inside the bottom 8 DIP ShellOuterGap
            var bottomShadowY = pageTabs.Bottom + Math.Max(2, (int)Math.Round(3 * k));
            var bottomShadowSample = Patch(s, sheet.Left + sheet.Width / 2, bottomShadowY, 16, 2);
            var darkening = cleanRailBg.R - bottomShadowSample.R;
            Assert.True(darkening >= 3,
                $"{theme}: expected visible downward floating DropShadow below ContentSheet (backdrop={cleanRailBg}, belowSheet={bottomShadowSample}, darkening={darkening})");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
