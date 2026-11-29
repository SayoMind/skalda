using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// The four footer buttons (avatar, Templates, Trash, Settings) sit on one plate with the tokens of the tree's branch plates. Its left
/// edge is the line of the sidebar button, the search field and the plates above; it is a wide row plate when the sidebar is open and
/// a column plate centred on the rail, with a 3 DIP padding (+1 DIP stroke) around the buttons in both shapes.
/// </summary>
[Collection("UI")]
public class SidebarFooterCardUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;
    private static readonly string[] Buttons = ["ProfileButton", "TemplatesButton", "TrashButton", "SettingsButton"];

    private static bool Inside(Rectangle outer, Rectangle inner) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    private static string Snapshot(AppSession s) => string.Join(";", Buttons.Append("SidebarFooterCard").Select(id => R(s, id)));

    [Fact]
    public void OnePlate_HoldsTheFourButtons_OnTheSidebarsLeftLine_InBothShapes()
    {
        using var s = new AppSession();
        Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "the sidebar has settled");
        var k = Scale(s);
        var card = R(s, "SidebarFooterCard");
        var toggle = R(s, "SidebarTogglePlate");
        var newPage = R(s, "NewPageButton");
        var buttons = Buttons.Select(id => R(s, id)).ToArray();

        // one plate around all four, aligned on the left line of the top sidebar plate and flush with the right tree edge
        Assert.All(buttons, b => Assert.True(Inside(card, b), $"{b} is on the plate {card}"));
        Assert.True(Math.Abs(card.Left - toggle.Left) <= 1.5 * k, $"plate {card.Left} vs sidebar plate {toggle.Left}");
        Assert.True(Math.Abs(card.Right - newPage.Right) <= 2.5 * k, $"plate right {card.Right} vs tree edge {newPage.Right}");
        // the page tree's plates start on the same X
        var firstNode = s.Tree().FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem));
        Assert.NotNull(firstNode);
        Assert.True(Math.Abs(firstNode!.BoundingRectangle.Left - card.Left) <= 1.5 * k, $"tree {firstNode.BoundingRectangle.Left} vs plate {card.Left}");
        // open: buttons sit evenly distributed across the full-width plate inside 4 DIP outer inset
        Assert.True(buttons[0].Left - card.Left >= 4 * k - 1, $"left inset {(buttons[0].Left - card.Left) / k:0.#} DIP");
        Assert.True(Math.Abs((buttons[0].Top - card.Top) / k - 4) <= 1.5, $"top inset {(buttons[0].Top - card.Top) / k:0.#} DIP");
        Assert.True(Math.Abs(card.Height / k - 44) <= 1.5, $"open: a row plate 44 DIP high ({card.Height / k:0.#})");
        Assert.True(buttons.All(b => Math.Abs(b.Top - buttons[0].Top) <= 1), "open: one row");
        var g0 = buttons[1].Left - buttons[0].Right;
        var g1 = buttons[2].Left - buttons[1].Right;
        var g2 = buttons[3].Left - buttons[2].Right;
        Assert.True(Math.Abs(g0 - g1) <= 2 * k && Math.Abs(g1 - g2) <= 2 * k, $"even open distribution ({g0:0}, {g1:0}, {g2:0})");

        // closed: the rail's column plate, centred on the rail's axis like the sidebar button's plate, same padding
        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = Buttons.Select(id => R(s, id)).ToArray(); return c.All(b => Math.Abs(b.Left - c[0].Left) <= 1); }, 5), "closed: a column");
        Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "the plate and the buttons have settled");
        card = R(s, "SidebarFooterCard");
        buttons = Buttons.Select(id => R(s, id)).ToArray();
        Assert.All(buttons, b => Assert.True(Inside(card, b), $"closed: {b} is on the plate {card}"));
        toggle = R(s, "SidebarTogglePlate");
        Assert.True(Math.Abs((card.Left + card.Right) / 2.0 - (toggle.Left + toggle.Right) / 2.0) <= 1.5 * k, $"closed: plate {card} on the axis of {toggle}");
        Assert.True(Math.Abs(card.Width / k - 44) <= 1.5, $"closed: 44 DIP wide ({card.Width / k:0.#})");
        Assert.True(Math.Abs(card.Height / k - (4 * 36 + 3 * 4 + 8)) <= 2, $"closed: a column plate ({card.Height / k:0.#} DIP high)");
        Assert.True(buttons.Zip(buttons.Skip(1)).All(p => p.First.Bottom <= p.Second.Top), "closed: top to bottom");

        // open again: back to the wide row plate
        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => { var c = Buttons.Select(id => R(s, id)).ToArray(); return c.All(b => Math.Abs(b.Top - c[0].Top) <= 1); }, 5), "open again: a row");
        Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "settled again");
        card = R(s, "SidebarFooterCard");
        Assert.True(Math.Abs(card.Left - R(s, "SidebarTogglePlate").Left) <= 1.5 * k, "open again: aligned on the left");
        Assert.True(Math.Abs(card.Height / k - 44) <= 1.5, "open again: a row plate");
    }

    [Fact]
    public void ThePlate_IsNamed_AndItsButtonsStayClickable()
    {
        using var s = new AppSession();
        Assert.Equal("Account and tools", s.ById("SidebarFooterCard").Name);
        SettingsHub.Open(s); // the Settings button on the plate still takes the click
        SettingsHub.Close(s);
    }

    private static int MaxDelta(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void FooterPlate_HasUniformMatteSurface_WithNoRightEdgeGlareOrShadowBleed(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"" + theme.ToLowerInvariant() + "\" }");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "expanded footer settled");
            Thread.Sleep(250);
            var k = Scale(s);

            var card = R(s, "SidebarFooterCard");
            var profile = R(s, "ProfileButton");
            var templates = R(s, "TemplatesButton");
            var trash = R(s, "TrashButton");
            var settings = R(s, "SettingsButton");
            var topY = card.Top + (int)Math.Ceiling(6 * k);
            var patchH = Math.Max(2, card.Height - (int)Math.Ceiling(12 * k));

            var leftPatch = s.SampleRect(new Rectangle(card.Left + (int)Math.Ceiling(3 * k), topY, Math.Max(2, profile.Left - card.Left - (int)Math.Ceiling(5 * k)), patchH));
            var centerPatch = s.SampleRect(new Rectangle(templates.Right + (int)Math.Ceiling(4 * k), topY, Math.Max(2, trash.Left - templates.Right - (int)Math.Ceiling(8 * k)), patchH));
            var nearSettingsPatch = s.SampleRect(new Rectangle(trash.Right + (int)Math.Ceiling(4 * k), topY, Math.Max(2, settings.Left - trash.Right - (int)Math.Ceiling(8 * k)), patchH));
            var rightEdgePatch = s.SampleRect(new Rectangle(settings.Right + (int)Math.Ceiling(2 * k), topY, Math.Max(2, card.Right - settings.Right - (int)Math.Ceiling(5 * k)), patchH));

            Assert.True(MaxDelta(leftPatch, centerPatch) <= 1, $"{theme} expanded: left {leftPatch} vs center {centerPatch}");
            Assert.True(MaxDelta(centerPatch, nearSettingsPatch) <= 1, $"{theme} expanded: center {centerPatch} vs nearSettings {nearSettingsPatch}");
            Assert.True(MaxDelta(centerPatch, rightEdgePatch) <= 1, $"{theme} expanded: center {centerPatch} vs rightEdge {rightEdgePatch}");
            Assert.True(MaxDelta(leftPatch, rightEdgePatch) <= 1, $"{theme} expanded: left {leftPatch} vs rightEdge {rightEdgePatch}");

            // Verify collapsed rail footer background uniformity around all 4 buttons and right edge next to SettingsButton
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => { var c = Buttons.Select(id => R(s, id)).ToArray(); return c.All(b => Math.Abs(b.Left - c[0].Left) <= 1); }, 5), "collapsed to rail");
            Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "collapsed footer settled");
            Thread.Sleep(250);

            card = R(s, "SidebarFooterCard");
            profile = R(s, "ProfileButton");
            templates = R(s, "TemplatesButton");
            trash = R(s, "TrashButton");
            settings = R(s, "SettingsButton");
            var railX = card.Left + (int)Math.Ceiling(8 * k);
            var railW = Math.Max(2, card.Width - (int)Math.Ceiling(16 * k));
            var railGapTop = s.SampleRect(new Rectangle(railX, profile.Bottom + 1, railW, Math.Max(1, templates.Top - profile.Bottom - 2)));
            var railGapMid = s.SampleRect(new Rectangle(railX, templates.Bottom + 1, railW, Math.Max(1, trash.Top - templates.Bottom - 2)));
            var railGapBottom = s.SampleRect(new Rectangle(railX, trash.Bottom + 1, railW, Math.Max(1, settings.Top - trash.Bottom - 2)));
            var railRightEdge = s.SampleRect(new Rectangle(card.Right - (int)Math.Ceiling(2 * k), settings.Top + (int)Math.Ceiling(6 * k), 1, Math.Max(2, settings.Height - (int)Math.Ceiling(12 * k))));

            Assert.True(MaxDelta(railGapTop, railGapMid) <= 1, $"{theme} rail: top gap {railGapTop} vs mid gap {railGapMid}");
            Assert.True(MaxDelta(railGapMid, railGapBottom) <= 1, $"{theme} rail: mid gap {railGapMid} vs bottom gap {railGapBottom}");
            Assert.True(MaxDelta(railGapBottom, railRightEdge) <= 1, $"{theme} rail: bottom gap {railGapBottom} vs settings right edge {railRightEdge}");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
