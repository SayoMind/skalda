using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Kerno.UI.Tests;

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
        // open: the sidebar button sits on its own plate, on the sidebar's left line (with the search field and the footer plate)
        var plate = R(s, "SidebarTogglePlate");
        Assert.True(Inside(plate, R(s, "SidebarToggleButton")), "the sidebar button is on its plate");
        Assert.True(Math.Abs(plate.Width / k - 44) <= 1.5 && Math.Abs(plate.Height / k - 44) <= 1.5, $"a 44 DIP plate ({plate.Width / k:0.#} × {plate.Height / k:0.#})");
        Assert.True(Math.Abs(plate.Left - R(s, "SidebarSearchButton").Left) <= 1.5 * k, "open: the plate is on the search field's line");

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = new[] { "TemplatesButton", "SettingsButton" }.Select(id => R(s, id)).ToArray(); return Math.Abs(c[0].Left - c[1].Left) <= 1; }, 5), "the rail's column");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Centred.Select(id => R(s, id)))), "the rail has settled");

        // the rail's axis: half the 56 DIP rail from the client area's left edge
        var axis = ClientLeft(s.Hwnd) + 28 * k;
        foreach (var id in Centred)
        {
            var c = CentreX(R(s, id));
            Assert.True(Math.Abs(c - axis) <= 1.0 + 0.5 * k, $"{id} is centred on the rail (centre {c:0.#}, axis {axis:0.#})");
        }
        // equal margins on both sides of the plates, to the pixel
        var footer = R(s, "SidebarFooterCard");
        var left = footer.Left - ClientLeft(s.Hwnd);
        var right = ClientLeft(s.Hwnd) + 56 * k - footer.Right;
        Assert.True(Math.Abs(left - right) <= 1.0 + 0.5 * k, $"left {left:0.#} px, right {right:0.#} px");
        Assert.True(Inside(R(s, "SidebarTogglePlate"), R(s, "SidebarToggleButton")), "the sidebar button keeps its plate on the rail");
        // nothing of the tree shows in the rail
        Assert.True(s.Find("PagesTree") is null || s.ById("PagesTree").BoundingRectangle.Width == 0 || s.ById("PagesTree").IsOffscreen, "the tree is hidden in the rail");

        s.ById("SidebarToggleButton").AsButton().Invoke();
    }

    [Fact]
    public void TheTabScrollButtons_SitTogetherRightOfTheTabs_AndNeverOverTheSidebarButton()
    {
        using var s = new AppSession();
        var k = Scale(s);
        Assert.Null(s.Find("TabScrollLeftButton")); // no overflow: no scroll buttons
        // open pages until the tabs overflow the strip
        for (var i = 0; i < 24 && s.Find("TabScrollLeftButton") is null; i++)
        {
            s.ById("NewPageButton").AsButton().Invoke();
            Thread.Sleep(120);
        }
        Assert.True(AppSession.WaitUntil(() => s.Find("TabScrollLeftButton") is not null, 5), "the tabs overflow and the ◂ ▸ pair shows");
        Assert.True(AppSession.WaitUntilStable(() => R(s, "TabScrollLeftButton") + "|" + R(s, "AddTabButton")), "settled");
        var left = R(s, "TabScrollLeftButton");
        var right = R(s, "TabScrollRightButton");
        var add = R(s, "AddTabButton");
        var toggle = R(s, "SidebarTogglePlate");
        // one pair, ◂ then ▸, right before +
        Assert.True(left.Right <= right.Left && right.Left - left.Right <= 4 * k, $"◂ {left} and ▸ {right} side by side");
        Assert.True(right.Right <= add.Left && add.Left - right.Right <= 4 * k, $"▸ {right} right before + {add}");
        // far from the sidebar button, right of the first tab
        Assert.True(left.Left > toggle.Right, "◂ is not on the left of the strip");
        Assert.False(left.IntersectsWith(toggle) || right.IntersectsWith(toggle), "no overlap with the sidebar button");
        var firstTab = s.ById("PageTabs").FindFirstDescendant(cf => cf.ByControlType(ControlType.TabItem))!.BoundingRectangle;
        Assert.True(left.Left >= firstTab.Right, "the pair is right of the tabs");
        // WinUI's own scroll buttons at the strip's ends are gone
        Assert.DoesNotContain(s.ById("PageTabs").FindAllDescendants(cf => cf.ByAutomationId("ScrollDecreaseButton")), e => !e.IsOffscreen && e.BoundingRectangle.Width > 0);
        // ▸ scrolls: afterwards ◂ is enabled
        s.ById("TabScrollRightButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("TabScrollLeftButton").IsEnabled, 3), "◂ becomes available after scrolling right");
    }
}
