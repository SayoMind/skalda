using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>
/// Page links in the real app: typing [[ opens the page list, Enter inserts a chip with the page's icon and title, a click on the
/// chip opens the page, and the target lists the source under Backlinks.
/// </summary>
[Collection("UI")]
public class PageLinksUiTests
{
    private static AutomationElement[] Tabs(AppSession s) =>
        s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem));

    private static void NewPage(AppSession s, string title)
    {
        var before = Tabs(s).Length;
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == before + 1 && s.Find("PageTitleBox") is { } t && t.AsTextBox().Text == ""
                                               && t.Properties.HasKeyboardFocus.ValueOrDefault));
        Kbd.Type(title);
        Kbd.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(400);
    }

    private static string SelectedTitle(AppSession s) => s.Find("PageTitleBox")?.AsTextBox().Text ?? "";

    [Fact]
    public void WikiLink_InsertsAChip_AClickOpensThePage_AndTheTargetShowsTheBacklink()
    {
        using var s = new AppSession();
        NewPage(s, "Target");
        NewPage(s, "Source");
        Kbd.Type("see [[Targ");
        Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByName("Target").And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem))) is not null, 5),
            "[[ opens the page list");
        Kbd.Type(VirtualKeyShort.RETURN);
        var text = s.ById("PageScroller").FindFirstDescendant(cf => cf.ByAutomationId("BlockText"))!;
        Assert.True(AppSession.WaitUntil(() => text.AsTextBox().Text.Contains("Target")), "the chip is in the text");
        Assert.DoesNotContain("[[", text.AsTextBox().Text);

        // a plain click on the chip (after "see ") opens the target in this tab
        Kbd.Type(VirtualKeyShort.END);
        var r = text.BoundingRectangle;
        var k = s.MainWindow.Properties.NativeWindowHandle.ValueOrDefault != IntPtr.Zero ? GetDpiForWindow(s.Hwnd) / 96.0 : 1.0;
        Mouse.Click(new Point(r.Left + (int)(70 * k), r.Top + r.Height / 2));
        Assert.True(AppSession.WaitUntil(() => SelectedTitle(s) == "Target", 5), $"the click opened the target (title: '{SelectedTitle(s)}')");

        // the target lists the page that links to it
        Assert.True(AppSession.WaitUntil(() => s.Find("BacklinksButton") is { } b && b.Name.Contains("1"), 5), "Backlinks: 1");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
}
