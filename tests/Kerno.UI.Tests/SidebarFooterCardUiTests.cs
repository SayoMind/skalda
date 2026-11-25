using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Kerno.UI.Tests;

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
        var search = R(s, "SidebarSearchButton");
        var buttons = Buttons.Select(id => R(s, id)).ToArray();

        // one plate around all four, on the left line of the sidebar button and the search field
        Assert.All(buttons, b => Assert.True(Inside(card, b), $"{b} is on the plate {card}"));
        Assert.True(Math.Abs(card.Left - toggle.Left) <= 1.5 * k, $"plate {card.Left} vs sidebar button {toggle.Left}");
        Assert.True(Math.Abs(card.Left - search.Left) <= 1.5 * k, $"plate {card.Left} vs search {search.Left}");
        // as wide as the search field above it (the same right margin), like the branch plates of the tree
        Assert.True(Math.Abs(card.Right - search.Right) <= 1.5 * k, $"plate right {card.Right} vs search right {search.Right}");
        // the page tree's plates start on the same X
        var firstNode = s.Tree().FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem));
        Assert.NotNull(firstNode);
        Assert.True(Math.Abs(firstNode!.BoundingRectangle.Left - card.Left) <= 1.5 * k, $"tree {firstNode.BoundingRectangle.Left} vs plate {card.Left}");
        // padding 3 DIP + 1 DIP stroke around the 36 DIP buttons (the sidebar's one plate size: 44 DIP)
        Assert.True(Math.Abs((buttons[0].Left - card.Left) / k - 4) <= 1.5, $"left inset {(buttons[0].Left - card.Left) / k:0.#} DIP");
        Assert.True(Math.Abs((buttons[0].Top - card.Top) / k - 4) <= 1.5, $"top inset {(buttons[0].Top - card.Top) / k:0.#} DIP");
        Assert.True(Math.Abs(card.Height / k - 44) <= 1.5, $"open: a row plate 44 DIP high ({card.Height / k:0.#})");
        Assert.True(buttons.All(b => Math.Abs(b.Top - buttons[0].Top) <= 1), "open: one row");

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
        Assert.True(Math.Abs(card.Right - R(s, "SidebarSearchButton").Right) <= 1.5 * k, "open again: as wide as the search field");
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
}
