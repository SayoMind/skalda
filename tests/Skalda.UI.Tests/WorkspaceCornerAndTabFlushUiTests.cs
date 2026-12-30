using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// Verifies Index Card Stack physics and pixel-exact structural alignment (ΔX = 0 px) between the leftmost tab spine,
/// CoverArea, and ContentSheet across expanded and collapsed sidebars, active and inactive first-tab states, and Light/Dark themes:
/// - |TabLeftPixelX - SheetLeftPixelX| == 0 px
/// - +16 DIP tab tail fills the 10×10 DIP top-left rounded corner pocket behind ContentSheet when Tab 0 is inactive (zero window backdrop pixels)
/// - Zero tail bleed-through inside opaque ContentSheet at Y = SheetTop + 8 DIP
/// - Dynamic top-left rounding (0,10,10,10 when Tab 0 is active; 10,10,10,10 when inactive) and clean downward floating DropShadow.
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

    private static bool IsTreeCollapsed(AppSession s) =>
        s.Find("WorkspaceTreePane") is not { } p || p.IsOffscreen || p.BoundingRectangle.Width <= 2;

    private static int LeftWorkspaceNeighborRight(AppSession s) =>
        s.Find("WorkspaceTreePane") is { IsOffscreen: false } tree && tree.BoundingRectangle.Width > 4
            ? tree.BoundingRectangle.Right
            : s.ById("LeftActivityRail").BoundingRectangle.Right;

    private static void AssertPixelFlushAtSeam(AppSession s, double k, bool firstTabActive, string context)
    {
        var leftNeighborRight = LeftWorkspaceNeighborRight(s);
        var first = Tabs(s)[0].BoundingRectangle;
        var paper = s.ById("ContentSheet").BoundingRectangle;
        var sheet = Rectangle.Inflate(paper, -(int)Math.Round(10 * k), 0);

        // UIA layout bounds check
        Assert.True(Math.Abs(first.Left - sheet.Left) <= Math.Max(1.0, 0.5 * k),
            $"{context}: UIA ΔX {Math.Abs(first.Left - sheet.Left) / k:0.##} DIP (tab={first.Left}, sheet={sheet.Left})");

        // Real rendered pixel scan above the seam (first.Bottom == 60 DIP) and below the 10 DIP top-left corner arc
        var seamY = first.Bottom;
        // Sample the inactive spine above the 11 DIP contact gradient, which crosses the backdrop tone.
        var yAbove = seamY - Math.Max(3, (int)Math.Round((firstTabActive ? 3 : 16) * k));
        var yBelow = firstTabActive ? seamY + Math.Max(5, (int)Math.Round(5 * k)) : seamY + Math.Max(14, (int)Math.Ceiling(14 * k));

        var scanStart = leftNeighborRight + 1;
        var scanEnd = sheet.Left + (int)Math.Ceiling(20 * k);
        var interiorX = sheet.Left + (int)Math.Ceiling(18 * k);

        var backdropAbove = Patch(s, scanStart, seamY - Math.Max(14, (int)Math.Round(14 * k)), 1, 1);
        var tabInterior = Patch(s, interiorX, yAbove, 3, 1);
        var tabLeftPixelX = FindRenderedLeftEdgePixelX(s, scanStart, scanEnd, yAbove, backdropAbove, tabInterior);

        var sheetInterior = Patch(s, interiorX, yBelow, 3, 1);
        var sheetLeftPixelX = FindRenderedLeftEdgePixelX(s, scanStart, scanEnd, yBelow, backdropAbove, sheetInterior);

        var pixelDelta = Math.Abs(tabLeftPixelX - sheetLeftPixelX);
        Assert.True(pixelDelta == 0,
            $"{context}: rendered pixel seam mismatch |TabLeftPixelX ({tabLeftPixelX}) - SheetLeftPixelX ({sheetLeftPixelX})| = {pixelDelta} px (expected 0 px)");

        // 8 DIP outer gap plus 10 DIP paper overhang.
        var tabGapDip = (tabLeftPixelX - leftNeighborRight) / k;
        var sheetGapDip = (sheetLeftPixelX - leftNeighborRight) / k;
        Assert.True(Math.Abs(tabGapDip - 18.0) <= 1.5, $"{context}: rendered tab gap to left pane/rail = {tabGapDip:0.##} DIP (expected 18 DIP)");
        Assert.True(Math.Abs(sheetGapDip - 18.0) <= 1.5, $"{context}: rendered sheet gap to left pane/rail = {sheetGapDip:0.##} DIP (expected 18 DIP)");

        if (!firstTabActive)
            AssertCornerPocketShowsFirstTabTailAndSheetIsOpaque(s, k, tabLeftPixelX, seamY, backdropAbove, Patch(s, interiorX, seamY - (int)Math.Round(3 * k), 3, 1), context);
    }

    /// <summary>
    /// Index Card Stack invariant when Tab 0 is inactive:
    /// 1) Inside the 10×10 DIP top-left rounded corner pocket (SheetLeft + 1..2 px, SheetTop + 1..2 px), the rendered pixel
    ///    MUST match Tab 0's spine color and MUST NOT show the window backdrop.
    /// 2) Inside the active sheet body at Y = SheetTop + 8 DIP (directly above Tab 0's +16 DIP tail), the opaque sheet
    ///    MUST show zero tail bleed-through compared to deep sheet interior (Y = SheetTop + 28 DIP).
    /// </summary>
    private static void AssertCornerPocketShowsFirstTabTailAndSheetIsOpaque(
        AppSession s, double k, int leftEdgeX, int seamY, Color windowBackdrop, Color firstTabColor, string context)
    {
        var pocketX = leftEdgeX + Math.Max(1, (int)Math.Round(1.5 * k));
        var pocketY = seamY + Math.Max(1, (int)Math.Round(1.5 * k));
        var pocket = Patch(s, pocketX, pocketY, 1, 1);

        var distToTab = MaxDelta(pocket, firstTabColor);
        var distToBackdrop = MaxDelta(pocket, windowBackdrop);
        Assert.True(distToTab <= 12 && distToTab < distToBackdrop,
            $"{context}: top-left 10×10 corner pocket at ({pocketX},{pocketY}) must show 1st inactive tab tail ({firstTabColor}), not window backdrop ({windowBackdrop}); got {pocket} (Δtab={distToTab}, Δbg={distToBackdrop})");

        // Verify opaque active sheet at Y = SheetTop + 8 DIP (over the +16 DIP tail zone) has zero bleed-through
        var bodyX = leftEdgeX + (int)Math.Ceiling(18 * k);
        var overTailY = seamY + (int)Math.Round(8 * k);
        var deepSheetY = seamY + (int)Math.Round(28 * k);
        var overTail = Patch(s, bodyX, overTailY, 4, 2);
        var deepSheet = Patch(s, bodyX, deepSheetY, 4, 2);
        Assert.True(MaxDelta(overTail, deepSheet) <= 1,
            $"{context}: tab tail bled through active sheet at Y=SheetTop+8 DIP ({overTail} vs sheet body {deepSheet})");
    }

    private static void SaveZoom6xCrop(AppSession s, double k, string fileName)
    {
        var dir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_CARDSTACK_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var first = Tabs(s)[0].BoundingRectangle;
        var cropW = (int)Math.Round(96 * k);
        var cropH = (int)Math.Round(88 * k);
        var x = Math.Max(0, first.Left - (int)Math.Round(22 * k));
        var y = Math.Max(0, first.Top - (int)Math.Round(12 * k));
        using var src = s.GrabRect(new Rectangle(x, y, cropW, cropH));
        const int zoom = 6;
        using var zoomed = new Bitmap(src.Width * zoom, src.Height * zoom);
        using (var g = Graphics.FromImage(zoomed))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(src, new Rectangle(0, 0, zoomed.Width, zoomed.Height));
        }
        zoomed.Save(Path.Combine(dir, fileName), System.Drawing.Imaging.ImageFormat.Png);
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

            // 1. Expanded sidebar + Active first tab -> square top-left corner (0, 10, 10, 10) and |TabLeftPixelX - SheetLeftPixelX| == 0 px
            Assert.Equal([0, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: true, "Expanded + Active Tab 1");
            SaveZoom6xCrop(s, k, "02_light_tab1_active_6x.png");

            var first = Tabs(s)[0].BoundingRectangle;
            var contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
            var tabSample = Patch(s, first.Left + (int)(10 * k), first.Bottom - (int)(5 * k));
            var pageSample = Patch(s, first.Left + (int)(24 * k), first.Bottom + (int)(20 * k));
            Assert.True(MaxDelta(tabSample, pageSample) <= 4, $"Tab 1 pixel mismatch: tab={tabSample} page={pageSample}");

            // 2. Expanded sidebar + Inactive first tab (Tab 2 active) -> rounded top-left corner (10, 10, 10, 10) and pixel-flush left spine
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), "the second tab is active");
            Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle)) + string.Join(",", Corners(s))), "settled");
            Thread.Sleep(250);
            Assert.Equal([10, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: false, "Expanded + Inactive Tab 1");
            SaveZoom6xCrop(s, k, "01_light_tab2_active_6x.png");

            var second = Tabs(s)[1].BoundingRectangle;
            contentLeft = s.ById("ContentSheet").BoundingRectangle.Left;
            var tab2Sample = Patch(s, second.Left + (int)(10 * k), second.Bottom - (int)(5 * k));
            var tab2PageSample = Patch(s, contentLeft + (int)(24 * k), second.Bottom + (int)(20 * k));
            Assert.True(MaxDelta(tab2Sample, tab2PageSample) <= 1, $"Tab 2 plain pixel mismatch: tab={tab2Sample} page={tab2PageSample}");

            // 3. Collapsed sidebar + Inactive first tab -> still rounded (10, 10, 10, 10) and pixel-flush
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => IsTreeCollapsed(s), 5), "collapsed to rail");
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
            var corner = Patch(s, contentLeft + (int)Math.Round(10 * k) + 1, top + 1, 1, 1);
            var page = Patch(s, contentLeft + (int)(24 * k), top + (int)(24 * k), 5, 3);
            Assert.True(MaxDelta(corner, page) <= 2, $"the joined top-left corner is square ({corner} vs page {page})");

            // Expand sidebar back, add a gradient cover on Tab 1, and verify pixel-exact flushness with CoverArea
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("WorkspaceTreePane").BoundingRectangle.Width / k > 120, 5), "sidebar re-expanded");
            Thread.Sleep(250);

            s.ById("PageColorButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_karelia-autumn")))!.AsButton().Invoke();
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
            Assert.True(MaxDelta(tabSample, pageSample) <= 4, $"{theme}: active tab {tabSample} vs page {pageSample}");
            AssertPixelFlushAtSeam(s, k, firstTabActive: true, $"{theme} Active Tab 1");

            // Open a 2nd tab and verify inactive Tab 1's +16 DIP tail fills the 10×10 corner pocket in both Light and Dark themes
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5), $"{theme}: second tab active");
            Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(x => x.BoundingRectangle)) + string.Join(",", Corners(s))), $"{theme}: settled");
            Thread.Sleep(250);
            Assert.Equal([10, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: false, $"{theme} Inactive Tab 1");

            if (string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase))
            {
                // Collapse sidebar & re-activate Tab 1 for 4th 6x visual verification shot
                Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
                Assert.True(AppSession.WaitUntil(() => Tabs(s)[0].Patterns.SelectionItem.Pattern.IsSelected.Value, 5));
                s.ById("SidebarToggleButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => IsTreeCollapsed(s), 5));
                Thread.Sleep(300);
                Assert.Equal([0, 10, 10, 10], Corners(s));
                AssertPixelFlushAtSeam(s, k, firstTabActive: true, "Dark Collapsed Rail + Active Tab 1");
                SaveZoom6xCrop(s, k, "04_dark_tab1_active_collapsed_6x.png");
            }
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void ColoredDarkZenTheme_InactiveFirstTabTail_FillsCornerPocket_WithZeroLeftDelta()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """
            {
              "theme": "dark",
              "paperTexture": false,
              "appearance": {
                "disableTransparency": false,
                "animations": false,
                "gradient": { "enabled": true, "preset": "aurora", "dots": [ { "h": 265, "s": 0.72, "l": 0.42, "x": 0.25, "y": 0.25 }, { "h": 195, "s": 0.68, "l": 0.38, "x": 0.75, "y": 0.75 } ] }
              }
            }
            """);
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntil(() => Corners(s).Length == 4, 5));
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5));
            Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(x => x.BoundingRectangle)) + string.Join(",", Corners(s))));
            Thread.Sleep(300);
            Assert.Equal([10, 10, 10, 10], Corners(s));
            AssertPixelFlushAtSeam(s, k, firstTabActive: false, "Dark Zen Colored + Inactive Tab 1");
            SaveZoom6xCrop(s, k, "03_dark_colored_tab2_active_6x.png");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void FloatingShadow_ElevatesBottomAndLeftCorridor_WithoutBleedingIntoActivityRail(string theme)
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

            // Collapse WorkspaceTreePane so LeftActivityRail (x=8..56) sits across the 8 DIP left ShellOuterGap from ContentSheet (x=64)
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => IsTreeCollapsed(s), 5));
            Thread.Sleep(350);

            var rail = s.ById("LeftActivityRail").BoundingRectangle;
            var templates = s.ById("TemplatesButton").BoundingRectangle;
            var trash = s.ById("TrashButton").BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;
            var pageTabs = s.ById("PageTabs").BoundingRectangle;

            // LeftActivityRail interior must remain 100% clean and uniform (ShadowReceiver clips left at 56 DIP)
            var railMidY = templates.Bottom + Math.Max(8, (trash.Top - templates.Bottom) / 2);
            var railLeftSample = Patch(s, rail.Left + (int)Math.Ceiling(4 * k), railMidY, 3, 8);
            var railRightSample = Patch(s, rail.Right - (int)Math.Ceiling(6 * k), railMidY, 3, 8);
            Assert.True(MaxDelta(railLeftSample, railRightSample) <= 1,
                $"{theme}: LeftActivityRail interior must stay free of shadow bleed ({railLeftSample} vs {railRightSample})");

            // Pure window backdrop sampled in empty tab header strip (clear of tabs and TitleRightPlate)
            var cleanBackdrop = Patch(s, sheet.Left + sheet.Width / 2, pageTabs.Top + (int)(20 * k), 8, 4);

            // Downward Tier-1 floating DropShadow beneath ContentSheet inside bottom 8 DIP ShellOuterGap
            var bottomShadowY = pageTabs.Bottom + Math.Max(2, (int)Math.Round(3 * k));
            var bottomShadowSample = Patch(s, sheet.Left + sheet.Width / 2, bottomShadowY, 16, 2);
            var darkening = cleanBackdrop.R - bottomShadowSample.R;
            Assert.True(darkening >= 4,
                $"{theme}: expected expressive downward Tier-1 DropShadow below ContentSheet (backdrop={cleanBackdrop}, belowSheet={bottomShadowSample}, darkening={darkening})");

            if (string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase))
            {
                // Left ShellOuterGap corridor right next to ContentSheet fades smoothly instead of cutting off sharply at X=0
                var leftShadowSample = Patch(s, sheet.Left - Math.Max(2, (int)Math.Round(2 * k)), sheet.Top + sheet.Height / 2, 1, 16);
                Assert.True(cleanBackdrop.R - leftShadowSample.R >= 2,
                    $"Light: expected soft ambient shadow falloff in left ShellOuterGap (backdrop={cleanBackdrop}, nearSheetLeft={leftShadowSample})");
            }
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void ColoredCoverOnSecondTab_HasZeroWhiteFringePixels_OnTopLeftRoundedCornerArc_AndShowsTier2Elevation()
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
            Thread.Sleep(250);

            // Remove flagship cover on Tab 0 so Tab 0 is a plain light inactive tab showing Tier-2 contact shadow
            s.ById("PageColorButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("RemoveCoverButton")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=quiet", 5));

            // Open Tab 2 and apply a deep navy custom HEX cover (#1E3A5F) while Tab 0 stays inactive in Light theme
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5));

            s.ById("AddCoverButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_upload")))!.AsButton().Invoke();
            var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColorCustom")))!;
            if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
            else customExp.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput")) is not null, 5));
            s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput"))!.Patterns.Value.Pattern.SetValue("#1E3A5F");
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverCustomApply")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));
            s.MainWindow.Focus();
            Thread.Sleep(300);

            var tab0 = Tabs(s)[0].BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;
            var seamY = tab0.Bottom;

            // 1) Tier-2 elevation: inactive Tab 0 shows directional contact darkening right above ContentSheet's top edge
            var tab0UpperBody = Patch(s, tab0.Left + (int)(20 * k), seamY - (int)Math.Round(18 * k), 6, 2);
            var tab0SeamContact = Patch(s, tab0.Left + (int)(20 * k), seamY - 2, 6, 1);
            Assert.True(tab0UpperBody.R - tab0SeamContact.R >= 8,
                $"Tier-2 contact shadow must darken inactive Tab 0 above ContentSheet top seam (upper={tab0UpperBody}, contact={tab0SeamContact})");

            // 2) Zero white pixels (#F0F0F0..#FFFFFF) anywhere in the 12×12 DIP top-left rounded corner box!
            var boxSize = Math.Max(12, (int)Math.Ceiling(12 * k));
            using var cornerBmp = s.GrabRect(new Rectangle(sheet.Left, seamY, boxSize, boxSize));
            var whitePixels = 0;
            Color brightest = Color.Black;
            for (var y = 0; y < cornerBmp.Height; y++)
            {
                for (var x = 0; x < cornerBmp.Width; x++)
                {
                    var px = cornerBmp.GetPixel(x, y);
                    if (px.R + px.G + px.B > brightest.R + brightest.G + brightest.B)
                        brightest = px;
                    // Inactive Tab 0 shaded tail is <= ~218; deep navy cover is ~30..95. Any pixel > 238 in all channels is a white leak!
                    if (px.R > 238 && px.G > 238 && px.B > 238)
                        whitePixels++;
                }
            }
            Assert.True(whitePixels == 0,
                $"Expected 0 white fringe pixels on top-left rounded corner arc under inactive Tab 0 with #1E3A5F cover; found {whitePixels} (brightest={brightest})");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("Light", true)]
    [InlineData("Light", false)]
    [InlineData("Dark", true)]
    [InlineData("Dark", false)]
    public void AllFourCornersOfContentSheet_AreCleanlyClippedTo10Dip_WithZeroProtrudingTriangles(string theme, bool withBrownCover)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            $$"""{ "theme": "{{theme.ToLowerInvariant()}}", "paperTexture": true, "appearance": { "disableTransparency": true, "animations": false, "paperTexture": true } }""");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntil(() => Corners(s).Length == 4, 5));
            Thread.Sleep(250);

            // Open Tab 2 so ALL 4 corners of PageHost / ContentSheet are rounded 10 DIP (10,10,10,10); plain sheets retain the first tab's tail
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && Tabs(s)[1].Patterns.SelectionItem.Pattern.IsSelected.Value, 5));

            if (withBrownCover)
            {
                s.ById("AddCoverButton").AsButton().Invoke();
                Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_upload")))!.AsButton().Invoke();
                var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColorCustom")))!;
                if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
                else customExp.AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput")) is not null, 5));
                s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput"))!.Patterns.Value.Pattern.SetValue("#6E472B");
                Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverCustomApply")))!.AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));
                s.MainWindow.Focus();
            }

            Assert.True(AppSession.WaitUntilStable(() => string.Join(",", Corners(s)) + "|" + s.ById("ContentSheet").BoundingRectangle), "settled");
            Thread.Sleep(300);
            Assert.Equal([10, 10, 10, 10], Corners(s));

            var pageTabs = s.ById("PageTabs").BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;
            var seamY = Tabs(s)[0].BoundingRectangle.Bottom;
            var sheetLeft = sheet.Left;
            var sheetRight = pageTabs.Right;
            var sheetBottom = pageTabs.Bottom;

            // Compare all four corners with the same app frame. Desktop popups can
            // otherwise cover a reference patch between independent screen reads.
            var bounds = s.MainWindow.BoundingRectangle;
            using var frame = s.CaptureWindow();
            Color Sample(int x, int y, int width, int height) =>
                AppSession.AverageColor(frame, new Rectangle(x - bounds.Left, y - bounds.Top, width, height));
            // Sample reference colors: pure window backdrop, Tab 0 tail in upper pocket (including Tier-2 contact occlusion), sheet interior, and brown cover interior
            var cleanBackdrop = Sample(sheetLeft + sheet.Width / 2, pageTabs.Top + (int)(20 * k), 6, 3);
            var tab0Upper = Sample(sheetLeft + (int)(18 * k), seamY - (int)Math.Round(18 * k), 3, 2);
            var bodyInterior = Sample(sheetLeft + (int)(40 * k), sheetBottom - (int)(40 * k), 5, 5);
            var brownCover = Color.FromArgb(0x6E, 0x47, 0x2B);

            // At 1 px inside the 90° bounding-box corner (outside the 10 DIP rounded arc, where arc chord inset is ~2.93 DIP at 45°):
            // - Top-Left (sheetLeft + 1, seamY + 1) shows the backdrop outside a cover and the shaded tab tail on plain paper.
            // - Top-Right (sheetRight - 2, seamY + 1) must match clean window backdrop/shadow (never cover brown or white sheet!)
            // - Bottom-Left (sheetLeft + 1, sheetBottom - 2) must match window backdrop / dark shadow (NEVER brown cover or white sheet!)
            // - Bottom-Right (sheetRight - 2, sheetBottom - 2) must match window backdrop / dark shadow (NEVER brown cover or white sheet!)
            var tl = Sample(sheetLeft + 1, seamY + 1, 1, 1);
            var tr = Sample(sheetRight - 2, seamY + 1, 1, 1);
            var bl = Sample(sheetLeft + 1, sheetBottom - 2, 1, 1);
            var br = Sample(sheetRight - 2, sheetBottom - 2, 1, 1);

            if (withBrownCover)
            {
                Assert.True(MaxDelta(tl, tr) <= 12 && DistSq(tl, brownCover) > 900,
                    $"{theme}: covered sheet has a stray tab tail at the top-left corner ({tl} vs {tr})");
            }
            else
            {
                Assert.True(tl.R <= tab0Upper.R + 2 && tab0Upper.R - tl.R <= 36 && Math.Abs(tl.R - tl.B) <= 16,
                    $"{theme}: plain sheet corner {tl} should show the shaded tab tail (upper={tab0Upper})");
            }
            Assert.True(MaxDelta(tr, cleanBackdrop) <= 18,
                $"{theme} (cover={withBrownCover}): Top-Right corner exterior pixel {tr} leaked past 10 DIP arc (expected backdrop {cleanBackdrop})");

            // Bottom corners sit over the downward black DropShadow over cleanBackdrop (so pixel is slightly darker than cleanBackdrop, never brighter/whiter and never brown!)
            foreach (var (name, px) in new[] { ("Bottom-Left", bl), ("Bottom-Right", br) })
            {
                if (string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.True(DistSq(px, cleanBackdrop) < DistSq(px, bodyInterior),
                        $"Light (cover={withBrownCover}): {name} corner exterior pixel {px} poked out with sheet color {bodyInterior} (backdrop={cleanBackdrop})");
                }
                if (withBrownCover)
                {
                    // Brown cover has R >> B (0x6E - 0x2B = 67); neutral gray/slate backdrop+shadow has |R - B| <= 16
                    Assert.True(Math.Abs(px.R - px.B) <= 18 && DistSq(px, brownCover) > 900,
                        $"{theme}: {name} corner exterior pixel {px} leaked brown cover triangle (#6E472B)!");
                }
            }
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
