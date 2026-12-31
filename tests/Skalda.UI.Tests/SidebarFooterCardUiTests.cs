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
    private static readonly string[] Buttons =
        ["SidebarToggleButton", "SidebarSearchButton", "TemplatesButton", "TrashButton", "RailP2PButton", "SettingsButton", "ProfileButton"];

    private static bool Inside(Rectangle outer, Rectangle inner) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    private static string Snapshot(AppSession s) => string.Join(";", Buttons.Append("LeftActivityRail").Select(id => R(s, id)));

    [Fact]
    public void OneActivityRail_HoldsAllSevenButtons_StationaryInBothOpenAndCollapsedStates()
    {
        using var s = new AppSession();
        Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "the activity rail has settled");
        var k = Scale(s);
        var rail = R(s, "LeftActivityRail");
        var treePane = R(s, "WorkspaceTreePane");
        var buttons = Buttons.Select(id => R(s, id)).ToArray();

        Assert.All(buttons, b => Assert.True(Inside(rail, b), $"{b} is inside LeftActivityRail {rail}"));
        Assert.True(Math.Abs(rail.Width / k - 48) <= 1.5, $"LeftActivityRail is 48 DIP wide ({rail.Width / k:0.#})");
        Assert.True(treePane.Left >= rail.Right - 1, $"WorkspaceTreePane ({treePane}) sits right of LeftActivityRail ({rail})");
        Assert.True(buttons.All(b => Math.Abs(b.Left - buttons[0].Left) <= 1), "one clean vertical column");
        Assert.True(buttons.Zip(buttons.Skip(1)).All(p => p.First.Bottom <= p.Second.Top), "top to bottom order");
        Assert.True(Math.Abs((buttons[0].Left - rail.Left) / k - 6) <= 1.5, $"6 DIP horizontal inset ({(buttons[0].Left - rail.Left) / k:0.#} DIP)");

        // Collapse tree: LeftActivityRail and all 7 buttons stay stationary
        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("WorkspaceTreePane") is not { } p || p.IsOffscreen || p.BoundingRectangle.Width <= 2, 5), "WorkspaceTreePane collapsed");
        Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "rail settled");
        var railClosed = R(s, "LeftActivityRail");
        var buttonsClosed = Buttons.Select(id => R(s, id)).ToArray();
        Assert.True(Math.Abs(rail.Left - railClosed.Left) <= 1 && Math.Abs(rail.Width - railClosed.Width) <= 1, "LeftActivityRail never jumps");
        for (var i = 0; i < Buttons.Length; i++)
            Assert.True(Math.Abs(buttons[i].Left - buttonsClosed[i].Left) <= 1 && Math.Abs(buttons[i].Top - buttonsClosed[i].Top) <= 1,
                $"{Buttons[i]} stayed stationary on collapse");

        // Expand again
        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("WorkspaceTreePane").BoundingRectangle.Width / k >= 150, 5), "WorkspaceTreePane re-expanded");
    }

    [Fact]
    public void ThePlate_IsNamed_AndItsButtonsStayClickable()
    {
        using var s = new AppSession();
        Assert.False(string.IsNullOrWhiteSpace(s.ById("LeftActivityRail").Name));
        SettingsHub.Open(s);
        SettingsHub.Close(s);
    }

    private static int MaxDelta(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void ActivityRail_HasUniformMatteSurface_WithNoShadowBleed(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"" + theme.ToLowerInvariant() + "\", \"appearance\": { \"disableTransparency\": true, \"animations\": false } }");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "expanded rail settled");
            Thread.Sleep(250);
            var k = Scale(s);

            // Collapse WorkspaceTreePane so LeftActivityRail sits directly across the 8 DIP ShellOuterGap from ContentSheet's Tier-1 DropShadow
            s.ById("SidebarToggleButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("WorkspaceTreePane") is not { } p || p.IsOffscreen || p.BoundingRectangle.Width <= 2, 5), "collapsed to rail");
            Assert.True(AppSession.WaitUntilStable(() => Snapshot(s)), "collapsed rail settled");
            Thread.Sleep(250);

            var rail = R(s, "LeftActivityRail");
            var templates = R(s, "TemplatesButton");
            var trash = R(s, "TrashButton");
            // Sample the empty stretch between page tiles and the pinned add button.
            var lastTile = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("CollapsedPageTile"))
                .Where(t => !t.IsOffscreen).Max(t => t.BoundingRectangle.Bottom);
            var add = R(s, "CollapsedRailNewPageButton");
            var midSpanTop = Math.Max(templates.Bottom, lastTile) + (int)Math.Ceiling(10 * k);
            var midSpanHeight = Math.Min(trash.Top, add.Top) - midSpanTop - (int)Math.Ceiling(10 * k);
            Assert.True(midSpanHeight >= 4, $"No clear strip between {lastTile} and {add}");

            var leftInterior = s.SampleRect(new Rectangle(rail.Left + (int)Math.Ceiling(4 * k), midSpanTop, 4, midSpanHeight));
            var centerInterior = s.SampleRect(new Rectangle(rail.Left + rail.Width / 2 - 2, midSpanTop, 4, midSpanHeight));
            var rightInterior = s.SampleRect(new Rectangle(rail.Right - (int)Math.Ceiling(6 * k), midSpanTop, 3, midSpanHeight));

            Assert.True(MaxDelta(leftInterior, centerInterior) <= 1, $"{theme} rail: left {leftInterior} vs center {centerInterior}");
            Assert.True(MaxDelta(centerInterior, rightInterior) <= 1, $"{theme} rail: center {centerInterior} vs right {rightInterior}");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
