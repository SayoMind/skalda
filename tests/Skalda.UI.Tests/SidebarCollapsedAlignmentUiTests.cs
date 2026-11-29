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
        ["SidebarTogglePlate", "SidebarToggleButton", "SidebarSearchButton", "SidebarFooterCard", "ProfileButton", "TemplatesButton", "TrashButton", "SettingsButton"];

    private static bool Inside(Rectangle outer, Rectangle inner) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    [Fact]
    public void TheRail_CentresEveryIconOnOneAxis_AndTheSidebarButtonHasAPlate()
    {
        using var s = new AppSession();
        var k = Scale(s);
        // open: the top plate holds both SidebarToggleButton and SidebarSearchButton side by side on the sidebar's left line
        var plate = R(s, "SidebarTogglePlate");
        var toggleBtn = R(s, "SidebarToggleButton");
        var searchBtn = R(s, "SidebarSearchButton");
        Assert.True(Inside(plate, toggleBtn), "the sidebar button is on its plate");
        Assert.True(Inside(plate, searchBtn), "the search button shares the top plate when expanded");
        Assert.True(Math.Abs(plate.Height / k - 44) <= 1.5 && Math.Abs(plate.Right - R(s, "SidebarFooterCard").Right) <= 1.5 * k,
            $"stretched 44 DIP high top plate flush with footer right ({plate.Width / k:0.#} × {plate.Height / k:0.#})");
        Assert.True(Math.Abs(plate.Left - R(s, "SidebarFooterCard").Left) <= 1.5 * k, "open: the top plate aligns with footer card left line");

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = new[] { "TemplatesButton", "SettingsButton" }.Select(id => R(s, id)).ToArray(); return Math.Abs(c[0].Left - c[1].Left) <= 1; }, 5), "the rail's column");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Centred.Select(id => R(s, id)))), "the rail has settled");

        // the rail's plates start at 8 DIP from window left (52 DIP rail): centre axis = 8 + 22 = 30 DIP
        var axis = ClientLeft(s.Hwnd) + 30 * k;
        foreach (var id in Centred)
        {
            var c = CentreX(R(s, id));
            Assert.True(Math.Abs(c - axis) <= 1.5 + 0.5 * k, $"{id} is centred on the rail (centre {c:0.#}, axis {axis:0.#})");
        }
        // exact 8 DIP (ShellOuterGap) margins on both left edge and right gap to ContentSheet for BOTH rail plates
        var sheetLeft = R(s, "ContentSheet").Left;
        foreach (var plateId in new[] { "SidebarTogglePlate", "SidebarFooterCard" })
        {
            var pRect = R(s, plateId);
            var left = pRect.Left - ClientLeft(s.Hwnd);
            var right = sheetLeft - pRect.Right;
            Assert.True(Math.Abs(left / k - 8) <= 1.5 && Math.Abs(right / k - 8) <= 1.5, $"{plateId}: left {left / k:0.#} DIP, right-to-sheet {right / k:0.#} DIP");
        }
        Assert.True(Inside(R(s, "SidebarTogglePlate"), R(s, "SidebarToggleButton")), "the sidebar button keeps its plate on the rail");
        Assert.True(Inside(R(s, "SidebarTogglePlate"), R(s, "SidebarSearchButton")), "the search button shares the vertical rail plate");
        Assert.True(R(s, "SidebarSearchButton").Top >= R(s, "SidebarToggleButton").Bottom, "rail: search sits vertically beneath toggle");
        // nothing of the tree shows in the rail
        Assert.True(s.Find("PagesTree") is null || s.ById("PagesTree").BoundingRectangle.Width == 0 || s.ById("PagesTree").IsOffscreen, "the tree is hidden in the rail");

        s.ById("SidebarToggleButton").AsButton().Invoke();
    }

    [Fact]
    public void ManyTabs_ShrinkTo68Dip_ScrollWithMouseWheel_WithoutScrollArrowsOrScrollbar()
    {
        using var s = new AppSession();
        var k = Scale(s);
        Assert.Null(s.Find("TabScrollLeftButton"));
        Assert.Null(s.Find("TabScrollRightButton"));

        for (var i = 0; i < 20; i++)
        {
            s.ById("NewPageButton").AsButton().Invoke();
            Thread.Sleep(80);
        }
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)).Where(t => !t.IsOffscreen).Select(t => t.BoundingRectangle.ToString())), 5), "tabs settled");

        // No custom or built-in scroll arrows and no visible horizontal scrollbar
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
            Assert.True(interior.BoundingRectangle.Width / k is >= 66.5 and <= 70.0,
                $"interior compact tab width {interior.BoundingRectangle.Width / k:0.#} DIP (all=[{allWidths}])");
        var minTabWidthDip = activeRect.Width / k;
        var closeBtn = active.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton"));
        Assert.NotNull(closeBtn);
        var closeSpanDip = (closeBtn!.BoundingRectangle.Right - prev.BoundingRectangle.Right) / k;
        Assert.True(minTabWidthDip is >= 66.5 and <= 77.5 && closeSpanDip is >= 58.0 and <= 68.0,
            $"compact tab width {minTabWidthDip:0.#} DIP, closeSpan={closeSpanDip:0.#} DIP (all=[{allWidths}])");

        // Mouse wheel over tabs scrolls horizontally without arrows (scroll up shifts right-scrolled strip back left -> tab moves right)
        var target = visible[Math.Max(0, visible.Length - 2)];
        var targetBefore = target.BoundingRectangle.Left;
        var rect = target.BoundingRectangle;
        FlaUI.Core.Input.Mouse.Position = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        FlaUI.Core.Input.Mouse.Scroll(4);
        Assert.True(AppSession.WaitUntil(() => target.BoundingRectangle.Left > targetBefore + 10, 4),
            "mouse wheel scrolls the tab strip horizontally");
    }
}
