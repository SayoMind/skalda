using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

[Collection("UI")]
public class ConceptReview
{
    [Fact]
    public void Sections()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: """{"theme":"light","sidebarWidth":268}""", extraArgs: ["--demo", "--language", "ru-RU"]);
        void Shot(string name)
        {
            Thread.Sleep(1100);
            s.Screenshot("review-" + name);
        }
        void Open(string id) => s.ById(id).AsButton().Invoke();
        Shot("home");
        var body = s.ById("PageScroller").BoundingRectangle;
        FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(body.Left + body.Width / 2, body.Top + body.Height / 2));
        FlaUI.Core.Input.Mouse.Scroll(-1);
        Shot("scroll");
        AutomationElement[] Pages() => s.Tree().FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem));
        Pages()[^1].Patterns.ExpandCollapse.Pattern.Expand();
        Thread.Sleep(400);
        foreach (var i in Enumerable.Range(1, Pages().Length - 1))
        {
            Pages()[i].Click();
            Shot("page" + i);
            if (s.Find("DatabaseCalendar") is { } calendar)
                Assert.True(calendar.BoundingRectangle.Width > body.Width * 0.75, "The linked calendar uses the sheet width");
        }
        Open("SidebarToggleButton");
        Shot("rail");
        Open("SidebarToggleButton");
        Thread.Sleep(500);
        foreach (var id in new[] {"SidebarSearchButton","TemplatesButton","TrashButton","RailP2PButton","ProfileButton"})
        {
            Open(id);
            Shot(id);
            Kbd.Type(VirtualKeyShort.ESCAPE);
            Thread.Sleep(400);
        }
        SettingsHub.Open(s);
        var nav = s.ById("SettingsNav").FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Assert.Equal(6, nav.Length);
        for (int i = 0; i < nav.Length; i++)
        {
            nav[i].Patterns.SelectionItem.Pattern.Select();
            Shot("settings" + i);
        }
    }

    [Fact]
    public void Compact()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: """{"theme":"dark"}""", extraArgs: ["--demo", "--language", "ru-RU"]);
        s.MainWindow.Patterns.Transform.Pattern.Resize(880, 660);
        Thread.Sleep(1000);
        var body = s.ById("PageScroller").BoundingRectangle;
        FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(body.Left + body.Width / 2, body.Top + body.Height / 2));
        FlaUI.Core.Input.Mouse.Scroll(-1);
        Thread.Sleep(800);
        s.Screenshot("review-compact-cover");
        s.ById("SettingsButton").AsButton().Invoke();
        Thread.Sleep(850);
        s.Screenshot("review-compact-settings");
    }

    [Fact]
    public void Databases()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: """{"theme":"light","sidebarWidth":268}""", extraArgs: ["--language", "ru-RU"]);
        foreach (var kind in new[] {"table","board","calendar","gallery","list","timeline"})
        {
            s.ById("NewMenuButton").AsButton().Invoke();
            s.ById("NewMenu_Database").AsMenuItem().Expand();
            s.ById("NewMenu_" + kind).AsMenuItem().Invoke();
            Thread.Sleep(900);
            s.Screenshot("review-db-" + kind);
        }
    }
}
