using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// The collapsed sidebar (the rail) is centred to the pixel: the sidebar button's plate, the search magnifier, the footer plate and its
/// four buttons all share the rail's vertical axis. The sidebar button has its own plate in both shapes, and the tab strip's scroll
/// buttons (◂ ▸) sit together right of the tabs, never over the sidebar button.
/// </summary>
[Collection("UI")]
public class SidebarCollapsedAlignmentUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    private struct POINT { public int X, Y; }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;
    private static double CentreX(Rectangle r) => r.Left + r.Width / 2.0;

    private static int ClientLeft(IntPtr hwnd)
    {
        var p = new POINT();
        ClientToScreen(hwnd, ref p);
        return p.X;
    }

    private static readonly string[] Centred =
        ["LeftActivityRail", "SidebarToggleButton", "SidebarSearchButton", "TemplatesButton", "TrashButton", "RailP2PButton", "SettingsButton", "ProfileButton"];

    private static bool Inside(Rectangle outer, Rectangle inner) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    [Fact]
    public void TheRail_CentresEveryIconOnOneAxis_InBothOpenAndCollapsedStates()
    {
        using var s = new AppSession();
        var k = Scale(s);
        var rail = R(s, "LeftActivityRail");
        var axis = ClientLeft(s.Hwnd) + 32 * k; // 8 DIP outer gap + 24 DIP half of 48 DIP rail
        foreach (var id in Centred)
        {
            var r = R(s, id);
            Assert.True(Inside(rail, r), $"open: {id} ({r}) sits inside LeftActivityRail ({rail})");
            var c = CentreX(r);
            Assert.True(Math.Abs(c - axis) <= 1.5 + 0.5 * k, $"open: {id} is centred on axis (centre {c:0.#}, axis {axis:0.#})");
        }

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => (R(s, "ContentSheet").Left - ClientLeft(s.Hwnd)) / k <= 66.0, 5), "collapsed to rail");
        Assert.True(AppSession.WaitUntilStable(() => R(s, "ContentSheet").ToString()), "the rail has settled");

        foreach (var id in Centred)
        {
            var r = R(s, id);
            Assert.True(Inside(R(s, "LeftActivityRail"), r), $"closed: {id} sits inside LeftActivityRail");
            var c = CentreX(r);
            Assert.True(Math.Abs(c - axis) <= 1.5 + 0.5 * k, $"closed: {id} is centred on the rail (centre {c:0.#}, axis {axis:0.#})");
        }
        // exact 8 DIP (ShellOuterGap) margins on both left edge and right gap to ContentSheet for LeftActivityRail
        var sheetLeft = R(s, "ContentSheet").Left;
        var pRect = R(s, "LeftActivityRail");
        var left = pRect.Left - ClientLeft(s.Hwnd);
        var right = sheetLeft - pRect.Right;
        Assert.True(Math.Abs(left / k - 8) <= 1.5 && Math.Abs(right / k - 8) <= 1.5, $"LeftActivityRail: left {left / k:0.#} DIP, right-to-sheet {right / k:0.#} DIP");
        // nothing of the tree shows when collapsed
        Assert.True(s.Find("PagesTree") is null || s.ById("PagesTree").BoundingRectangle.Width == 0 || s.ById("PagesTree").IsOffscreen, "the tree is hidden when collapsed");

        s.ById("SidebarToggleButton").AsButton().Invoke();
    }

    [Fact]
    public void ManyTabs_SnapToWholeSlots_WithArrowsAndWheel()
    {
        using var s = new AppSession();
        var k = Scale(s);
        Assert.Null(s.Find("TabScrollLeftButton"));
        Assert.Null(s.Find("TabScrollRightButton"));

        for (var i = 0; i < 20; i++)
        {
            s.ById("AddTabButton").AsButton().Invoke();
            Thread.Sleep(80);
        }
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)).Where(t => !t.IsOffscreen).Select(t => t.BoundingRectangle.ToString())), 5), "tabs settled");

        Assert.True(s.ById("PreviousTabs").IsEnabled);
        Assert.False(s.ById("NextTabs").IsEnabled);
        // No duplicate controls from the platform template
        Assert.Null(s.Find("TabScrollLeftButton"));
        Assert.Null(s.Find("TabScrollRightButton"));
        Assert.DoesNotContain(s.ById("PageTabs").FindAllDescendants(cf => cf.ByAutomationId("ScrollDecreaseButton")), e => !e.IsOffscreen && e.BoundingRectangle.Width > 0);
        Assert.DoesNotContain(s.ById("PageTabs").FindAllDescendants(cf => cf.ByAutomationId("HorizontalScrollBar")), e => !e.IsOffscreen && e.BoundingRectangle.Height > 0);

        var visible = s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
            .Where(t => !t.IsOffscreen && t.BoundingRectangle.Width > 0).ToArray();
        Assert.True(visible.Length >= 3, $"expected multiple compact visible tabs (got {visible.Length})");
        var prev = visible[^2];
        var active = visible[^1];
        var activeRect = active.BoundingRectangle;
        var allWidths = string.Join(",", visible.Select(v => Math.Round(v.BoundingRectangle.Width / k)));
        foreach (var interior in visible.Skip(1).Take(visible.Length - 2))
            Assert.True(Math.Abs(interior.BoundingRectangle.Width - activeRect.Width) <= 1,
                $"interior compact tab width {interior.BoundingRectangle.Width / k:0.#} DIP (all=[{allWidths}])");
        var minTabWidthDip = activeRect.Width / k;
        var closeBtn = active.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton"));
        Assert.NotNull(closeBtn);
        var closeSpanDip = (closeBtn!.BoundingRectangle.Right - prev.BoundingRectangle.Right) / k;
        Assert.True(minTabWidthDip >= 111.0 && closeSpanDip >= 96.0 && closeSpanDip <= minTabWidthDip,
            $"compact tab width {minTabWidthDip:0.#} DIP, closeSpan={closeSpanDip:0.#} DIP (all=[{allWidths}])");

        // Mouse wheel over tabs scrolls horizontally by whole slots (scroll up shifts right-scrolled strip back left -> tab moves right)
        var target = visible[Math.Min(1, visible.Length - 1)];
        var targetBefore = target.BoundingRectangle.Left;
        var rect = target.BoundingRectangle;
        FlaUI.Core.Input.Mouse.Position = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        FlaUI.Core.Input.Mouse.Scroll(2);
        Assert.True(AppSession.WaitUntil(() => target.BoundingRectangle.Left > targetBefore + 10, 4),
            "mouse wheel scrolls the tab strip horizontally");
        var slots = (target.BoundingRectangle.Left - targetBefore) / (double)activeRect.Width;
        Assert.InRange(Math.Abs(slots - Math.Round(slots)), 0, 0.02);
    }
}
