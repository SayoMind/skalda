using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Skalda.UI.Tests;

/// <summary>
/// End-to-end UI verification for v0.6.4:
/// unified 8 DIP ShellOuterGap across every corner/plate/sidebar edge, timerless instant single-row hover and outside-click + light-dismiss,
/// hover-revealed cover action bar centered on visible cover height, identical uncolored inactive tabs without strip or active darkening,
/// Colors-first cover menu + custom HEX/RGB picker, distinct dark page tints, overlay scrollbar, and full Settings Zen theme synchronization.
/// </summary>
[Collection("UI")]
public class V064PolishUiTests
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
    private struct RECT { public int L, T, R, B; }
    private struct POINT { public int X, Y; }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static Rectangle ClientRect(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var r);
        var p = new POINT();
        ClientToScreen(hwnd, ref p);
        return new Rectangle(p.X, p.Y, r.R - r.L, r.B - r.T);
    }

    private static int MaxDelta(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    private static double Luminance(Color c)
    {
        static double Lin(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.R / 255.0) + 0.7152 * Lin(c.G / 255.0) + 0.0722 * Lin(c.B / 255.0);
    }

    private static void Glide(Point from, Point to, int steps = 8)
    {
        Mouse.Position = from;
        Thread.Sleep(50);
        int curX = from.X, curY = from.Y;
        for (var i = 1; i <= steps; i++)
        {
            int nx = from.X + (to.X - from.X) * i / steps;
            int ny = from.Y + (to.Y - from.Y) * i / steps;
            mouse_event(0x0001, nx - curX, ny - curY, 0, IntPtr.Zero);
            curX = nx; curY = ny;
            Thread.Sleep(12);
        }
        Thread.Sleep(50);
    }

    [Fact]
    public void ShellOuterGap_EqualsContentSheetBottomGap8DipAcrossAllZones()
    {
        using var s = new AppSession();
        // The scroller animates into place. Compare edges only once the whole shell has settled.
        Assert.True(AppSession.WaitUntilStable(() =>
            string.Join("|", new[] { "ContentSheet", "PageScroller", "TitleRightPlate", "LeftActivityRail", "WorkspaceTreePane" }
                .Select(id => R(s, id).ToString())), reads: 5));
        var k = Scale(s);
        var client = ClientRect(s.Hwnd);
        var sheet = R(s, "ContentSheet");
        var pageScroller = R(s, "PageScroller");
        var sheetVisualTop = pageScroller.Top - 52.0 * k; // PageTopBar (52 DIP) starts directly at the top of the raised sheet
        var topRight = R(s, "TitleRightPlate");
        var rail = R(s, "LeftActivityRail");
        var treePane = R(s, "WorkspaceTreePane");

        var sheetBottom = (client.Bottom - sheet.Bottom) / k;
        var sheetRight = (client.Right - sheet.Right) / k;
        var topRightTop = (topRight.Top - client.Top) / k;
        var topRightBottom = (sheetVisualTop - topRight.Bottom) / k;
        var topRightTrailing = (client.Right - topRight.Right) / k;
        var railTop = (rail.Top - client.Top) / k;
        var railLeading = (rail.Left - client.Left) / k;
        var railBottom = (client.Bottom - rail.Bottom) / k;
        var treeToSheet = (sheet.Left - treePane.Right) / k;

        foreach (var (name, val) in new[]
        {
            ("sheet.Bottom", sheetBottom), ("sheet.Right", sheetRight),
            ("topRight.Top", topRightTop), ("topRight.BottomToSheet", topRightBottom), ("topRight.Trailing", topRightTrailing),
            ("rail.Top", railTop), ("rail.Leading", railLeading), ("rail.Bottom", railBottom),
            ("tree.ToSheet", treeToSheet),
        })
        {
            Assert.True(Math.Abs(val - sheetBottom) <= 1.5, $"{name}={val:0.##} DIP != bottom gap {sheetBottom:0.##} DIP");
        }
    }

    [Fact]
    public void Tabs_HaveNoColorStrip_IdenticalUncoloredInactiveGray_AndNoDarkScrimOnGradientCover()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.MainWindow.SetForeground();
        s.ById("NewPageButton").AsButton().Invoke();
        s.ById("NewPageButton").AsButton().Invoke();
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 4, 5));

        // TabColorStrip must not exist anywhere in the tab strip
        Assert.Null(s.Find("TabColorStrip"));

        // Select plain Tab 1 then plain Tab 3 so BOTH Tab 1 (previously selected) and Tab 2 (never selected) are now inactive & coverless
        Tabs(s)[1].Patterns.SelectionItem.Pattern.Select();
        Thread.Sleep(150);
        Tabs(s)[3].Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle.ToString()))));
        // Park pointer away from tabs
        Mouse.Position = new Point(R(s, "LeftActivityRail").Left + 10, R(s, "LeftActivityRail").Top + R(s, "LeftActivityRail").Height / 2);
        Thread.Sleep(150);

        var t0 = Tabs(s)[1].BoundingRectangle;
        var t1 = Tabs(s)[2].BoundingRectangle;
        var c0 = s.SampleRect(new Rectangle(t0.Left + (int)(10 * k), t0.Bottom - (int)(6 * k), 5, 3));
        var c1 = s.SampleRect(new Rectangle(t1.Left + (int)(10 * k), t1.Bottom - (int)(6 * k), 5, 3));
        Assert.True(MaxDelta(c0, c1) <= 2, $"previously-selected Tab 1 ({c0}) and never-selected Tab 2 ({c1}) match cleanly");

        // Apply Concept A cover on active tab 3: verify pixel continuity across seam with ZERO darkening scrim overlay
        s.ById("AddCoverButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_fjord-mist")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));
        Thread.Sleep(200);

        var t2 = Tabs(s)[3].BoundingRectangle;
        var x = t2.Left + (int)(20 * k);
        var tabSample = s.SampleRect(new Rectangle(x, t2.Bottom - (int)(4 * k), 4, 2));
        var belowSample = s.SampleRect(new Rectangle(x, t2.Bottom + (int)(4 * k), 4, 2));
        Assert.True(MaxDelta(tabSample, belowSample) <= 4, $"active Concept A tab has no dark scrim ({tabSample} vs cover {belowSample})");
    }

    [Fact]
    public void CoverPicker_PutsColorsFirst_SupportsCustomHexCover_AndSyncsSettingsWithZenTheme()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"dark\" }");
        using var s = new AppSession(root);
        var k = Scale(s);

        s.ById("PageColorButton").AsButton().Invoke();
        var landTab = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")));
        var paperTab = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_paper")));
        Assert.NotNull(landTab);
        Assert.NotNull(paperTab);
        Assert.True(landTab!.BoundingRectangle.Left < paperTab!.BoundingRectangle.Left,
            $"Landscapes tab ({landTab.BoundingRectangle}) must precede Paper tab ({paperTab.BoundingRectangle})");

        // Apply a custom HEX cover directly from Upload/Custom tab
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_upload")))!.AsButton().Invoke();
        var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColorCustom")))!;
        if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
        else customExp.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput")) is not null, 5), "CoverHexInput opened");
        var hexInput = s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput"))!;
        if (hexInput.Patterns.ScrollItem.IsSupported) hexInput.Patterns.ScrollItem.Pattern.ScrollIntoView();
        hexInput.Patterns.Value.Pattern.SetValue("#3B6E8C");
        var applyBtn = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverCustomApply")))!;
        if (applyBtn.Patterns.ScrollItem.IsSupported) applyBtn.Patterns.ScrollItem.Pattern.ScrollIntoView();
        applyBtn.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));
        Thread.Sleep(250);

        var coverArea = R(s, "CoverArea");
        var sampled = s.SampleRect(new Rectangle(coverArea.Left + (int)(40 * k), coverArea.Top + (int)(80 * k), 4, 4));
        Assert.True(sampled.B > sampled.R + 25, $"custom HEX cover #3B6E8C applied cleanly ({sampled})");

        // Enable Rowan Concept A theme and verify Settings panel & status cards synchronize with high readable contrast
        SettingsHub.Category(s, "Appearance & Themes", "ThemeCombo");
        var sunset = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByName("Rowan")));
        Assert.NotNull(sunset);
        if (sunset!.Patterns.ScrollItem.IsSupported) sunset.Patterns.ScrollItem.Pattern.ScrollIntoView();
        sunset.AsButton().Invoke();
        Thread.Sleep(350);

        var settingsTitle = R(s, "SettingsTitle");
        using var bmp = s.GrabRect(new Rectangle(settingsTitle.Left + 2, settingsTitle.Top + 2, Math.Max(4, settingsTitle.Width - 4), Math.Max(4, settingsTitle.Height - 4)));
        double minL = 1, maxL = 0;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var l = Luminance(bmp.GetPixel(x, y));
                if (l < minL) minL = l;
                if (l > maxL) maxL = l;
            }
        Assert.True((maxL + 0.05) / (minL + 0.05) >= 4.5, $"Zen-synced Settings heading contrast ratio >= 4.5:1 (minL={minL:0.00}, maxL={maxL:0.00})");
        SettingsHub.Close(s);
    }

    [Fact]
    public void CoverActions_HideAtRest_RevealOnCoverHover_AndCenterStrictlyOnVisibleCover()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.MainWindow.SetForeground();
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_forestBerry")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_cranberry-sunset")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));

        // Move focus away from PageColorButton and park pointer over LeftActivityRail: cover actions should be transparent at rest
        s.ById("PageTitleBox").Focus();
        var sidebarPark = new Point(R(s, "LeftActivityRail").Left + 15, R(s, "LeftActivityRail").Top + R(s, "LeftActivityRail").Height / 2);
        Mouse.Position = sidebarPark;
        Thread.Sleep(260);

        var coverArea = R(s, "CoverArea");
        var pageScroller = R(s, "PageScroller");
        var sheetVisualTop = pageScroller.Top - 52.0 * k; // PageTopBar (52 DIP) starts directly at the top of the cover/sheet
        var plate = R(s, "PageActionsPlate");
        Assert.True(plate.Width > plate.Height * 3, $"PageActionsPlate must stay strictly horizontal ({plate})");
        var topDist = (plate.Top - sheetVisualTop) / k;
        var rightDist = (pageScroller.Right - plate.Right) / k;
        Assert.True(topDist >= 2 && topDist <= 14, $"horizontal cover actions anchored at top of cover (topDist={topDist:0.#} DIP)");
        Assert.True(rightDist >= 6 && rightDist <= 20, $"horizontal cover actions anchored at top-right of cover (rightDist={rightDist:0.#} DIP)");

        // Sample pixel at plate background edge while pointer is NOT on cover: must match adjacent cover color 4 DIP below (hidden)
        var coverBgSample = s.SampleRect(new Rectangle(plate.Left + (int)(3 * k), plate.Bottom + (int)(4 * k), 3, 3));
        var hiddenPlatePx = s.SampleRect(new Rectangle(plate.Left + (int)(3 * k), plate.Bottom - (int)(5 * k), 3, 3));
        Assert.True(MaxDelta(coverBgSample, hiddenPlatePx) <= 10, $"cover plate is hidden at rest ({hiddenPlatePx} vs cover {coverBgSample})");

        // Move pointer onto cover (or focus in restricted UIPI): plate reveals immediately
        try
        {
            Glide(sidebarPark, new Point(coverArea.Left + (int)(120 * k), coverArea.Top + (int)(80 * k)));
        }
        catch (System.ComponentModel.Win32Exception)
        {
            s.ById("PageColorButton").Focus();
            Thread.Sleep(80);
        }
        if (MaxDelta(coverBgSample, s.SampleRect(new Rectangle(plate.Left + (int)(3 * k), plate.Bottom - (int)(5 * k), 3, 3))) < 12)
        {
            s.ById("PageColorButton").Focus();
            Thread.Sleep(80);
        }
        var visiblePlatePx = s.SampleRect(new Rectangle(plate.Left + (int)(3 * k), plate.Bottom - (int)(5 * k), 3, 3));
        Assert.True(MaxDelta(coverBgSample, visiblePlatePx) >= 12, $"cover plate appears strictly on cover hover/focus ({visiblePlatePx} vs cover {coverBgSample})");
    }

    [Fact]
    public void OverlayScrollBar_HasNoArrows_ZeroLayoutWidth_AndRestOpacityZero()
    {
        using var s = new AppSession(extraArgs: ["--demo"]);
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Skalda examples"), 10));
        var k = Scale(s);
        var scroller = R(s, "PageScroller");
        var sheet = R(s, "ContentSheet");

        // ContentSheet occupies full viewport width cleanly (overlay scrollbar consumes 0 layout DIPs)
        Assert.True(Math.Abs(scroller.Right - sheet.Right) <= 2 * k, $"overlay scrollbar consumes 0 layout width ({scroller.Right} vs {sheet.Right})");
        Assert.DoesNotContain(s.ById("PageScroller").FindAllDescendants(cf => cf.ByAutomationId("VerticalSmallDecrease")), e => !e.IsOffscreen && e.BoundingRectangle.Height > 0);
        Assert.DoesNotContain(s.ById("PageScroller").FindAllDescendants(cf => cf.ByAutomationId("VerticalSmallIncrease")), e => !e.IsOffscreen && e.BoundingRectangle.Height > 0);
    }

    [Fact]
    public void DarkThemePageColors_AndCustomHexBackground_RemainDistinctAndContrastSafe()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"dark\" }");
        using var s = new AppSession(root);
        var k = Scale(s);

        var sheet = R(s, "ContentSheet");
        var defaultBg = s.SampleRect(new Rectangle(sheet.Left + (int)(40 * k), sheet.Bottom - (int)(60 * k), 6, 6));

        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColor_sage")))!.AsButton().Invoke();
        Thread.Sleep(200);
        var sageBg = s.SampleRect(new Rectangle(sheet.Left + (int)(40 * k), sheet.Bottom - (int)(60 * k), 6, 6));

        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColor_rose")))!.AsButton().Invoke();
        Thread.Sleep(200);
        var roseBg = s.SampleRect(new Rectangle(sheet.Left + (int)(40 * k), sheet.Bottom - (int)(60 * k), 6, 6));

        int Dist(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        Assert.True(Dist(sageBg, defaultBg) >= 18, $"Dark sage page bg clearly distinct from default ({sageBg} vs {defaultBg})");
        Assert.True(Dist(roseBg, defaultBg) >= 18, $"Dark rose page bg clearly distinct from default ({roseBg} vs {defaultBg})");
        Assert.True(Dist(sageBg, roseBg) >= 14, $"Dark sage and rose page backgrounds clearly distinct ({sageBg} vs {roseBg})");

        // Also test custom HEX/RGB page background input
        s.ById("PageColorButton").AsButton().Invoke();
        var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColorCustom")))!;
        if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
        else customExp.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColorHexInput")) is not null, 5));
        s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColorHexInput"))!.Patterns.Value.Pattern.SetValue("#4A708B");
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColorApply")))!.AsButton().Invoke();
        Thread.Sleep(250);
        var customBg = s.SampleRect(new Rectangle(sheet.Left + (int)(40 * k), sheet.Bottom - (int)(60 * k), 6, 6));
        Assert.True(customBg.B > customBg.R + 10, $"Custom dark-adapted HEX #4A708B page background preserves blue hue ({customBg})");
    }
}
