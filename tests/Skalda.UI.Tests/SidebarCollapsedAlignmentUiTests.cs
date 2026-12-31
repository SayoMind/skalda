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
        var theme = Environment.GetEnvironmentVariable("SKALDA_REVIEW_THEME") == "light" ? "light" : "dark";
        var prefix = theme == "light" ? "review-" : "review-dark-";
        using var s = new AppSession(initialSettings: System.Text.Json.JsonSerializer.Serialize(new { theme }));
        var k = Scale(s);
        Assert.Null(s.Find("TabScrollLeftButton"));
        Assert.Null(s.Find("TabScrollRightButton"));

        for (var i = 0; i < 20; i++)
        {
            s.ById("AddTabButton").AsButton().Invoke();
            Thread.Sleep(80);
        }
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)).Where(t => !t.IsOffscreen).Select(t => t.BoundingRectangle.ToString())), 5), "tabs settled");

        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") == "1") s.Screenshot(prefix + "stress-end");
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
        var pitch = visible[visible.Length / 2].BoundingRectangle.Width;
        var allWidths = string.Join(",", visible.Select(v => v.BoundingRectangle.Width));
        foreach (var interior in visible.Skip(1).Take(visible.Length - 2))
            Assert.InRange(Math.Abs(interior.BoundingRectangle.Width - pitch), 0, 1);
        Assert.True(pitch / k >= 111, $"slot width {pitch / k} DIP");
        var selected = visible.Single(t => t.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true);
        Assert.NotNull(selected.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton")));

        // Automation peers can report clipped virtual bounds. Check both edges of
        // the actual painted strip and the glyph in every slot on the same frame.
        void CheckSpines()
        {
            var strip = R(s, "PageTabs");
            var arrow = R(s, "PreviousTabs");
            var left = strip.Left;
            var width = arrow.Left - (int)Math.Round(8 * k) - left;
            int slots = (int)Math.Round((double)width / pitch);
            Assert.True(slots >= 3 && Math.Abs(width - slots * pitch) <= 2,
                $"viewport {width}, pitch {pitch}, peers [{allWidths}], strip {strip}, arrow {arrow}");
            using var frame = s.GrabRect(new Rectangle(left, arrow.Top, width, arrow.Height));
            for (int i = 0; i < slots; i++)
            {
                var min = 255;
                var max = 0;
                for (int x = i * pitch + (int)(6 * k); x < i * pitch + (int)(24 * k); x++)
                    for (int y = frame.Height / 4; y < frame.Height * 3 / 4; y++)
                    {
                        var red = (int)frame.GetPixel(x, y).R;
                        min = Math.Min(min, red);
                        max = Math.Max(max, red);
                    }
                Assert.True(max - min > 18, $"missing page icon at slot {i}, contrast {max - min}");
            }
        }
        CheckSpines();

        // Mouse wheel over tabs scrolls horizontally by whole slots (scroll up shifts right-scrolled strip back left -> tab moves right)
        var target = visible[Math.Min(1, visible.Length - 1)];
        var targetBefore = target.BoundingRectangle.Left;
        var rect = target.BoundingRectangle;
        FlaUI.Core.Input.Mouse.Position = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") == "1")
        {
            var strip = R(s, "PageTabs");
            var area = new Rectangle(strip.Left, R(s, "PreviousTabs").Top - 8, strip.Width, 64);
            using var frames = new Bitmap(area.Width, area.Height * 16);
            using var g = Graphics.FromImage(frames);
            for (int i = 0; i < 16; ++i)
            {
                if (i == 1) FlaUI.Core.Input.Mouse.Scroll(2);
                using var frame = s.GrabRect(area);
                g.DrawImageUnscaled(frame, 0, i * area.Height);
                Thread.Sleep(12);
            }
            frames.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots", prefix + "stress-motion.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        else FlaUI.Core.Input.Mouse.Scroll(2);
        Assert.True(AppSession.WaitUntil(() => target.BoundingRectangle.Left > targetBefore + 10, 4),
            "mouse wheel scrolls the tab strip horizontally");
        Assert.True(AppSession.WaitUntilStable(() => target.BoundingRectangle.ToString(), 5, reads: 6));
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") == "1") s.Screenshot(prefix + "stress-wheel");
        var slots = (target.BoundingRectangle.Left - targetBefore) / (double)pitch;
        Assert.InRange(Math.Abs(slots - Math.Round(slots)), 0, 0.02);
        CheckSpines();
    }
}
