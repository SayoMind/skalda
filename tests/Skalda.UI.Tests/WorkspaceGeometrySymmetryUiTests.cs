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
        var leftRail = R(s, "LeftActivityRail");
        var rightPill = R(s, "TitleRightPlate");
        Assert.True((leftRail.Top - stripTop) / k >= 6.0, $"left activity rail has symmetric top inset ({(leftRail.Top - stripTop) / k:0.#} DIP)");
        Assert.True(Math.Abs(leftRail.Top - rightPill.Top) <= 1.5 * k, "left rail and top-right pill share the same 8 DIP top inset");
        var ids = new[] { "SidebarToggleButton", "AddTabButton", "UndoButton", "RedoButton" };
        foreach (var id in ids)
        {
            var r = R(s, id);
            Assert.True(r.Bottom <= stripTop + 60 * k + 1.5 && r.Top >= stripTop - 1.5, $"{id} is inside the 60 DIP title strip ({r})");
        }
        var tab = s.ById("PageTabs").FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))!.BoundingRectangle;
        Assert.True(tab.Bottom <= stripTop + 60 * k + 1.5, $"the tabs are on the same line ({tab})");
        // Undo / Redo sit centred inside TitleRightPlate (8 + 22 = 30 DIP)
        var centre = stripTop + 30 * k;
        foreach (var id in new[] { "UndoButton", "RedoButton" })
            Assert.True(Math.Abs(CentreY(R(s, id)) - centre) <= 1.5 * k, $"{id} is centred in the strip");
        Assert.Equal(R(s, "UndoButton").Height, R(s, "RedoButton").Height);
        // Undo / Redo sit left of the caption buttons, never under them
        Assert.True(R(s, "RedoButton").Right <= window.Right - 130 * k, "Redo leaves room for the caption buttons");
        // no logo / app name / vault name in the corner; search sits inside LeftActivityRail directly beneath SidebarToggleButton
        Assert.Null(s.Find("VaultNameText"));
        Assert.Null(s.Find("TitleSearchButton"));
        var toggle = R(s, "SidebarToggleButton");
        var search = R(s, "SidebarSearchButton");
        Assert.True(search.Top >= toggle.Bottom && search.Left >= leftRail.Left && search.Right <= leftRail.Right,
            $"search ({search}) sits vertically inside LeftActivityRail ({leftRail}) beneath toggle ({toggle})");
        Assert.True(Math.Abs(leftRail.Width / k - 48.0) <= 1.5, $"LeftActivityRail is 48 DIP wide ({leftRail.Width / k:0.#} DIP)");
    }

    [Fact]
    public void RaisedSheet_HasTheSameGapOnTheRightBottomAndLeft_AndNoVisibleDivider()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var k = Scale(s);
        var client = ClientRect(s.Hwnd);
        var tabs = R(s, "PageTabs");
        var pageScroller = R(s, "PageScroller");
        var sheet = R(s, "ContentSheet");
        var sheetVisualTop = pageScroller.Top - 52.0 * k; // PageTopBar (52 DIP) starts directly at the top of the raised sheet
        var treePaneRight = R(s, "WorkspaceTreePane").Right;
        var rightPlate = R(s, "TitleRightPlate");
        var right = (client.Right - tabs.Right) / k;
        var bottom = (client.Bottom - tabs.Bottom) / k;
        var sheetLeft = sheet.Left;
        var left = (sheetLeft - treePaneRight) / k;
        var rightPlateBottomGap = (sheetVisualTop - rightPlate.Bottom) / k;
        Assert.True(Math.Abs(right - 8) <= 1.5, $"right gap {right:0.#} DIP");
        Assert.True(Math.Abs(bottom - 8) <= 1.5, $"bottom gap {bottom:0.#} DIP");
        Assert.True(Math.Abs(left - 8) <= 1.5, $"gap between WorkspaceTreePane and sheet {left:0.#} DIP");
        Assert.True(Math.Abs(rightPlateBottomGap - 8) <= 1.5, $"bottom gap under TitleRightPlate above ContentSheet {rightPlateBottomGap:0.#} DIP");
        // the resize band is the gap itself (8 DIP), with nothing visible inside it
        var band = R(s, "SidebarSplitter");
        Assert.True(Math.Abs(band.Width / k - 8) <= 1.5 && band.Left >= treePaneRight - 1 && band.Right <= sheetLeft + 1, $"resize band fills the gap ({band})");
        Assert.Empty(s.ById("SidebarSplitter").FindAllChildren());
    }

    [Fact]
    public void ActivityRailIcons_StayStationaryOnOneColumn_WhenTreeCollapsesAndExpands()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var k = Scale(s);
        var railIds = new[] { "SidebarToggleButton", "SidebarSearchButton", "RailP2PButton", "TemplatesButton", "TrashButton", "SettingsButton", "ProfileButton" };
        Rectangle[] Icons() => railIds.Select(id => R(s, id)).ToArray();
        var open = Icons();
        var railOpen = R(s, "LeftActivityRail");
        Assert.True(open.All(r => Math.Abs(r.Left - open[0].Left) <= 1), "open: one stationary vertical column");
        Assert.True(open.Zip(open.Skip(1)).All(p => p.First.Bottom <= p.Second.Top), "open: top to bottom");
        Assert.All(open, r => Assert.True(Math.Abs(r.Width / k - 36) <= 1.5 && Math.Abs(r.Height / k - 36) <= 1.5, "36×36 buttons"));
        Assert.Equal("Templates", s.ById("TemplatesButton").Name);

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => (R(s, "ContentSheet").Left - ClientRect(s.Hwnd).Left) / k <= 66.0, 5), "closed: WorkspaceTreePane collapsed");
        Assert.True(AppSession.WaitUntilStable(() => R(s, "ContentSheet").ToString()), "the glide settles");
        var closed = Icons();
        var railClosed = R(s, "LeftActivityRail");
        // LeftActivityRail is 56 DIP (8 DIP left inset + 48 DIP rail): sheet starts at 56 + 8 = 64 DIP from the window's left edge
        var railAndGap = (R(s, "ContentSheet").Left - ClientRect(s.Hwnd).Left) / k;
        Assert.True(Math.Abs(railAndGap - 64) <= 1.5, $"rail 56 DIP + gap 8 DIP = 64 DIP ({railAndGap:0.#})");
        Assert.True(Math.Abs(railOpen.Left - railClosed.Left) <= 1 && Math.Abs(railOpen.Width - railClosed.Width) <= 1,
            $"LeftActivityRail never jumps ({railOpen} vs {railClosed})");
        for (var i = 0; i < railIds.Length; i++)
            Assert.True(Math.Abs(open[i].Left - closed[i].Left) <= 1 && Math.Abs(open[i].Top - closed[i].Top) <= 1,
                $"{railIds[i]} stayed stationary ({open[i]} vs {closed[i]})");

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => R(s, "WorkspaceTreePane").Width / k >= 150, 5), "open again: WorkspaceTreePane expanded");
    }
}
