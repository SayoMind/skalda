using System.Drawing;
using FlaUI.Core.AutomationElements;

namespace Skalda.UI.Tests;

/// <summary>
/// The shell's geometry, measured in the running app through UI Automation (DIPs = pixels / DPI scale):
/// one title strip (sidebar button, tabs, +, Undo / Redo and the caption buttons share a line and a centre band), no logo or
/// vault name in it, search in the sidebar, the same 8 DIP gap around the raised sheet, no visible divider, and the three
/// footer icons as a row when the sidebar is open and a column on the rail when it is closed.
/// </summary>
[Collection("UI")]
public class WorkspaceGeometrySymmetryUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;
    private static double CentreY(Rectangle r) => r.Top + r.Height / 2.0;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    private struct RECT { public int L, T, R, B; }
    private struct POINT { public int X, Y; }

    private static Rectangle ClientRect(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var r);
        var p = new POINT();
        ClientToScreen(hwnd, ref p);
        return new Rectangle(p.X, p.Y, r.R - r.L, r.B - r.T);
    }

    [Fact]
    public void TitleStrip_IsOneLine_WithTabsUndoRedoAndCaptionButtons_AndNoLogo()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var k = Scale(s);
        var window = s.MainWindow.BoundingRectangle;
        var client = ClientRect(s.Hwnd);
        var stripTop = client.Top;
        var leftPill = R(s, "SidebarTogglePlate");
        var rightPill = R(s, "TitleRightPlate");
        Assert.True((leftPill.Top - stripTop) / k >= 6.0, $"top-left pill has symmetric top inset ({(leftPill.Top - stripTop) / k:0.#} DIP)");
        Assert.True(Math.Abs(leftPill.Top - rightPill.Top) <= 1.5 * k, "top-left and top-right pills share the same top inset");
        var ids = new[] { "SidebarToggleButton", "AddTabButton", "UndoButton", "RedoButton" };
        foreach (var id in ids)
        {
            var r = R(s, id);
            Assert.True(r.Bottom <= stripTop + 60 * k + 1.5 && r.Top >= stripTop - 1.5, $"{id} is inside the 60 DIP title strip ({r})");
        }
        var tab = s.ById("PageTabs").FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))!.BoundingRectangle;
        Assert.True(tab.Bottom <= stripTop + 60 * k + 1.5, $"the tabs are on the same line ({tab})");
        // Undo / Redo and the sidebar button share the shell pills' vertical centre (8 + 22 = 30 DIP)
        var centre = stripTop + 30 * k;
        foreach (var id in new[] { "SidebarToggleButton", "UndoButton", "RedoButton" })
            Assert.True(Math.Abs(CentreY(R(s, id)) - centre) <= 1.5 * k, $"{id} is centred in the strip");
        Assert.Equal(R(s, "UndoButton").Height, R(s, "RedoButton").Height);
        // Undo / Redo sit left of the caption buttons, never under them
        Assert.True(R(s, "RedoButton").Right <= window.Right - 130 * k, "Redo leaves room for the caption buttons");
        // no logo / app name / vault name in the corner; search sits inside the top-left plate beside/opposite sidebar toggle
        Assert.Null(s.Find("VaultNameText"));
        Assert.Null(s.Find("TitleSearchButton"));
        var toggle = R(s, "SidebarToggleButton");
        var search = R(s, "SidebarSearchButton");
        var topPlate = R(s, "SidebarTogglePlate");
        Assert.True(search.Left >= toggle.Right && search.Right <= topPlate.Right,
            $"search ({search}) sits inside stretched SidebarTogglePlate ({topPlate}) right of toggle ({toggle})");
        Assert.True(Math.Abs(CentreY(search) - CentreY(toggle)) <= 1.5 * k, "toggle and search share top horizontal line");
        Assert.True(Math.Abs(topPlate.Right - R(s, "SidebarFooterCard").Right) <= 1.5 * k, "top plate and footer plate share right edge");
    }

    [Fact]
    public void RaisedSheet_HasTheSameGapOnTheRightBottomAndLeft_AndNoVisibleDivider()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var k = Scale(s);
        var client = ClientRect(s.Hwnd); // the window's client area (the app's root grid fills it)
        var tabs = R(s, "PageTabs");
        var pageScroller = R(s, "PageScroller");
        var sheet = R(s, "ContentSheet");
        var sheetVisualTop = pageScroller.Top - 52.0 * k; // PageTopBar (52 DIP) starts directly at the top of the raised sheet
        var footerRight = R(s, "SidebarFooterCard").Right;
        var topPlateRight = R(s, "SidebarTogglePlate").Right;
        var rightPlate = R(s, "TitleRightPlate");
        var right = (client.Right - tabs.Right) / k;
        var bottom = (client.Bottom - tabs.Bottom) / k;
        var sheetLeft = sheet.Left;
        var left = (sheetLeft - footerRight) / k;
        var topPlateGap = (sheetLeft - topPlateRight) / k;
        var rightPlateBottomGap = (sheetVisualTop - rightPlate.Bottom) / k;
        Assert.True(Math.Abs(right - 8) <= 1.5, $"right gap {right:0.#} DIP");
        Assert.True(Math.Abs(bottom - 8) <= 1.5, $"bottom gap {bottom:0.#} DIP");
        Assert.True(Math.Abs(left - 8) <= 1.5, $"gap between footer card and sheet {left:0.#} DIP");
        Assert.True(Math.Abs(topPlateGap - 8) <= 1.5, $"gap between top sidebar plate and sheet {topPlateGap:0.#} DIP");
        Assert.True(Math.Abs(rightPlateBottomGap - 8) <= 1.5, $"bottom gap under TitleRightPlate above ContentSheet {rightPlateBottomGap:0.#} DIP");
        // the resize band is the gap itself (8 DIP), with nothing visible inside it
        var band = R(s, "SidebarSplitter");
        Assert.True(Math.Abs(band.Width / k - 8) <= 1.5 && band.Left >= footerRight - 1 && band.Right <= sheetLeft + 1, $"resize band fills the gap ({band})");
        Assert.Empty(s.ById("SidebarSplitter").FindAllChildren());
    }

    [Fact]
    public void FooterIcons_AreARowWhenOpen_AndAColumnOnTheRailWhenClosed()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var k = Scale(s);
        Rectangle[] Icons() => new[] { "TemplatesButton", "TrashButton", "SettingsButton" }.Select(id => R(s, id)).ToArray();
        var open = Icons();
        Assert.True(open.All(r => Math.Abs(r.Top - open[0].Top) <= 1), "open: one row");
        Assert.True(open[0].Right < open[1].Left && open[1].Right < open[2].Left, "open: left to right");
        Assert.All(open, r => Assert.True(Math.Abs(r.Width / k - 36) <= 1.5 && Math.Abs(r.Height / k - 36) <= 1.5, "36×36 buttons"));
        Assert.Equal("Templates", s.ById("TemplatesButton").Name); // icon only, but still named for screen readers

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = Icons(); return Math.Abs(c[0].Left - c[2].Left) <= 1 && c[0].Bottom <= c[1].Top; }, 5), "closed: one column");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Icons().Append(R(s, "SidebarFooterCard")))), "the glide settles");
        var closed = Icons();
        var toggle = R(s, "SidebarToggleButton");
        var card = R(s, "SidebarFooterCard");
        // the rail is 52 DIP (8 DIP left inset + 44 DIP plates): sheet starts at 52 + 8 = 60 DIP from the window's left edge
        var railAndGap = (R(s, "ContentSheet").Left - ClientRect(s.Hwnd).Left) / k;
        Assert.True(Math.Abs(railAndGap - 60) <= 1.5, $"rail 52 DIP + gap 8 DIP ({railAndGap:0.#})");
        Assert.True(Math.Abs((card.Left + card.Width / 2.0) - (toggle.Left + toggle.Width / 2.0)) <= 1.5 * k, $"the plate is on the sidebar button's axis ({card} vs {toggle})");
        foreach (var r in closed)
            Assert.True(Math.Abs((r.Left + r.Width / 2.0) - (card.Left + card.Width / 2.0)) <= 1.5 * k, "each icon is centred in the plate");
        Assert.True(Math.Abs((R(s, "SidebarSearchButton").Left + R(s, "SidebarSearchButton").Width / 2.0) - (toggle.Left + toggle.Width / 2.0)) <= 1.5 * k, "the magnifier too");

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = Icons(); return Math.Abs(c[0].Top - c[2].Top) <= 1; }, 5), "open again: back to a row");
    }
}
