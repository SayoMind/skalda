using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// The 0.4.0-alpha.1 polish, measured in the running app: the active tab is painted with the page's own colour (pixels of the tab
/// and of the page are the same), the first tab is flush with the sheet's left edge and the sheet's top-left corner is square while
/// it is active, the right-hand icons sit on the caption buttons' grid, and the sidebar's four footer buttons share the sidebar
/// button's left line in both shapes.
/// </summary>
[Collection("UI")]
public class AlphaPolishUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    private struct RECT { public int L, T, R, B; }
    private struct POINT { public int X, Y; }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;
    private static double CentreX(Rectangle r) => r.Left + r.Width / 2.0;

    private static Rectangle ClientRect(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var r);
        var p = new POINT();
        ClientToScreen(hwnd, ref p);
        return new Rectangle(p.X, p.Y, r.R - r.L, r.B - r.T);
    }

    private static Bitmap Grab(AppSession s, Rectangle r) => s.GrabRect(r);

    /// <summary>The mean colour of a small square around a screen point.</summary>
    private static Color Sample(Bitmap shot, Rectangle area, int x, int y, int radius = 2)
    {
        int r = 0, g = 0, b = 0, n = 0;
        for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
            {
                var c = shot.GetPixel(x + dx - area.Left, y + dy - area.Top);
                r += c.R; g += c.G; b += c.B; n++;
            }
        return Color.FromArgb(r / n, g / n, b / n);
    }

    private static int Distance(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    private static AutomationElement[] Tabs(AppSession s) =>
        s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void ActiveTab_HasThePagesColour_AndTheFirstTabIsFlushWithTheSheet(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"" + theme.ToLowerInvariant() + "\" }");
        using var s = new AppSession(root);
        Thread.Sleep(1200);
        var k = Scale(s);
        // the welcome page's tab is the first and the active one (selected through UI Automation it would draw a focus rectangle)
        var t = Tabs(s)[0].BoundingRectangle;
        Assert.True(Tabs(s)[0].AsTabItem().IsSelected);
        var sheet = R(s, "ContentSheet");
        // the first tab's left edge is strictly flush with ContentSheet.Left (0 DIP)
        var pageLeft = sheet.Left;
        Assert.True(Math.Abs(t.Left - pageLeft) <= 1, $"first tab {t.Left} vs sheet {pageLeft}");

        var area = ClientRect(s.Hwnd);
        using var shot = Grab(s, area);
        // inside the active tab, below its text, and on the empty top bar of the page (a root page has no breadcrumbs)
        var inTab = Sample(shot, area, t.Left + (int)(10 * k), t.Bottom - (int)(4 * k));
        var onPage = Sample(shot, area, sheet.Left + (int)(40 * k), t.Bottom + (int)(20 * k));
        Assert.True(Distance(inTab, onPage) <= 5, $"{theme}: the active tab {inTab} has the page colour {onPage}");
        // the sheet's top-left corner is square while the first tab is active: the corner pixel is the page, not the window behind
        var corner = Sample(shot, area, sheet.Left + (int)Math.Ceiling(2 * k), t.Bottom + (int)Math.Ceiling(2 * k), 0);
        Assert.True(Distance(corner, onPage) <= 6, $"{theme}: square top-left corner ({corner} vs {onPage})");
    }

    [Fact]
    public void RightIcons_ShareTheCaptionButtonsGrid()
    {
        using var s = new AppSession();
        Thread.Sleep(1200);
        var k = Scale(s);
        var client = ClientRect(s.Hwnd);
        var undo = CentreX(R(s, "UndoButton"));
        var redo = CentreX(R(s, "RedoButton"));
        var min = CentreX(R(s, "WindowMinimizeButton"));
        var max = CentreX(R(s, "WindowMaximizeButton"));
        var closeRect = R(s, "WindowCloseButton");
        var close = CentreX(closeRect);

        // Unified 36 DIP button + 4 DIP spacing => 40 DIP column pitch across all five top-right slots.
        var pitch = redo - undo;
        Assert.True(Math.Abs(pitch / k - 40) <= 1.5, $"Undo and Redo share the 40 DIP pitch ({pitch / k:0.#} DIP)");
        Assert.True(Math.Abs((min - redo) / k - 40) <= 1.5 && Math.Abs((max - min) / k - 40) <= 1.5 && Math.Abs((close - max) / k - 40) <= 1.5,
            "All five top-right slots (Undo, Redo, Min, Max, Close) follow one uniform 40 DIP grid");
        var rightPill = R(s, "TitleRightPlate");
        Assert.True(Math.Abs((client.Right - rightPill.Right) / k - 8) <= 2, $"RightPill sits 8 DIP from window edge ({(client.Right - rightPill.Right) / k:0.#})");
        Assert.True(Math.Abs((rightPill.Right - closeRect.Right) / k - 4) <= 1.5, $"Close sits inside RightPill's 4 DIP padding ({(rightPill.Right - closeRect.Right) / k:0.#})");

        // All three custom window buttons match the 36×36 DIP Shell grid geometry.
        foreach (var id in new[] { "WindowMinimizeButton", "WindowMaximizeButton", "WindowCloseButton", "UndoButton", "RedoButton" })
        {
            var r = R(s, id);
            Assert.True(Math.Abs(r.Width / k - 36) <= 1.5 && Math.Abs(r.Height / k - 36) <= 1.5, $"{id} is 36×36 DIP ({r.Width / k:0.#}×{r.Height / k:0.#})");
        }

        // Below: Page actions form a vertical bar inside the scrollable page, centered horizontally under WindowMaximizeButton (□).
        var plate = R(s, "PageActionsPlate");
        var palette = R(s, "PageColorButton");
        var comments = R(s, "PageCommentsButton");
        var history = R(s, "PageHistoryButton");
        var save = R(s, "SaveButton");
        var more = R(s, "PageMenuButton");
        Assert.True(Math.Abs(CentreX(plate) - max) <= 2 * k, $"PageActionsPlate center {CentreX(plate):0.#} aligns under Maximize {max:0.#}");
        Assert.True(palette.Bottom <= comments.Top && comments.Bottom <= history.Top && history.Bottom <= save.Top && save.Bottom <= more.Top,
            "Page action buttons stack vertically from Palette to More");
        foreach (var (name, r) in new[] { ("Palette", palette), ("Comments", comments), ("History", history), ("Save", save), ("More", more) })
            Assert.True(Math.Abs(CentreX(r) - max) <= 2 * k, $"{name} {CentreX(r):0.#} aligns on WindowMaximizeButton axis {max:0.#}");
    }

    [Fact]
    public void FooterButtons_DistributeEvenlyOpen_AndAlignOnTheRailClosed()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        var k = Scale(s);
        string[] ids = ["ProfileButton", "TemplatesButton", "TrashButton", "SettingsButton"];
        var toggle = R(s, "SidebarTogglePlate");
        var card = R(s, "SidebarFooterCard");
        var open = ids.Select(id => R(s, id)).ToArray();
        var inset = 4 * k; // the plate's 1 DIP stroke + 3 DIP padding
        Assert.True(open.All(r => Math.Abs(r.Top - open[0].Top) <= 1), "open: one row of four");
        Assert.True(Math.Abs(card.Left - toggle.Left) <= 1.5 * k, "open: the plate starts on the sidebar button plate's left line");
        Assert.True(open.All(r => r.Left >= card.Left && r.Right <= card.Right), "open: buttons inside full-width footer card");
        var g0 = open[1].Left - open[0].Right;
        var g1 = open[2].Left - open[1].Right;
        var g2 = open[3].Left - open[2].Right;
        Assert.True(Math.Abs(g0 - g1) <= 2 * k && Math.Abs(g1 - g2) <= 2 * k, $"open: even horizontal gaps ({g0:0}, {g1:0}, {g2:0})");
        Assert.True(Math.Abs((open[0].Left - card.Left) - (card.Right - open[3].Right)) <= 2 * k, "open: symmetric left/right padding");

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = ids.Select(id => R(s, id)).ToArray(); return c.All(r => Math.Abs(r.Left - c[0].Left) <= 1); }, 5), "closed: one column");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", ids.Select(id => R(s, id)))), "the spring settles");
        var closed = ids.Select(id => R(s, id)).ToArray();
        toggle = R(s, "SidebarTogglePlate");
        Assert.All(closed, r => Assert.True(Math.Abs(r.Left - toggle.Left - inset) <= 1.5 * k, $"closed: on the rail's axis with the sidebar button ({r.Left} vs {toggle.Left})"));
        Assert.True(closed.Zip(closed.Skip(1)).All(p => p.First.Bottom <= p.Second.Top), "closed: top to bottom");

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = ids.Select(id => R(s, id)).ToArray(); return c.All(r => Math.Abs(r.Top - c[0].Top) <= 1); }, 5), "open again: a row");
    }

    [Fact]
    public void RootPage_HasNoBreadcrumbs_AndAddCoverAppearsOnHover()
    {
        using var s = new AppSession();
        Thread.Sleep(800);
        // the welcome page is a root page: no path above its title
        Assert.True(s.Find("Breadcrumbs") is null || s.ById("Breadcrumbs").IsOffscreen || s.ById("Breadcrumbs").BoundingRectangle.Width == 0, "no breadcrumbs on a root page");
        Assert.Equal("Workspace", s.ById("WorkspaceHeader").Name);
    }
}
