using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

[Collection("UI")]
public class ConceptReview
{
    [Fact]
    public void Flyouts()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: """{"theme":"light","sidebarWidth":268}""", extraArgs: ["--demo", "--language", "ru-RU"]);
        var bounds = s.MainWindow.BoundingRectangle;
        bounds.Inflate(-10, -10);
        void Capture(string name)
        {
            Thread.Sleep(700);
            using var frame = s.GrabRect(bounds);
            frame.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots","review-" + name + ".png"),System.Drawing.Imaging.ImageFormat.Png);
            Kbd.Type(VirtualKeyShort.ESCAPE);
            Thread.Sleep(450);
        }
        Thread.Sleep(750);
        var sheet = s.ById("ContentSheet").BoundingRectangle;
        var cover = s.ById("CoverFrame").BoundingRectangle;

        s.Tree().FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))[0].RightClick();
        Capture("context");
        foreach (var id in new[] {"VaultSwitcher","PageIconButton","PageMenuButton","PageColorButton","PageCommentsButton","PageHistoryButton"})
        {
            if (id == "VaultSwitcher") s.ById(id).AsButton().Invoke();
            else s.ById(id).Click();
            Capture(id);
        }
        s.ById("NewMenuButton").AsButton().Invoke();
        s.ById("NewMenu_Database").AsMenuItem().Expand();
        s.ById("NewMenu_table").AsMenuItem().Invoke();
        Thread.Sleep(950);
        foreach (var id in new[] {"FilterButton","SortButton","PropertiesButton"})
        {
            if (id == "VaultSwitcher") s.ById(id).AsButton().Invoke();
            else s.ById(id).Click();
            Capture(id);
        }
        Assert.True(sheet.Left < cover.Left && sheet.Right > cover.Right, $"Sheet {sheet}, cover {cover}");
    }

    [Fact]
    public void TabFrames()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: """{"theme":"light","sidebarWidth":268}""", extraArgs: ["--demo", "--language", "ru-RU"]);
        var add = s.ById("AddTabButton").AsButton();
        Thread.Sleep(850);
        var r = s.MainWindow.BoundingRectangle;
        r.X = add.BoundingRectangle.Left - 195;
        r.Y += 8;
        r.Width = 560;
        r.Height = 90;
        using var strip = new System.Drawing.Bitmap(r.Width, r.Height * 16);
        using var g = System.Drawing.Graphics.FromImage(strip);
        for (int i = 0; i < 16; i++)
        {
            if (i == 1) add.Invoke();
            using var frame = s.GrabRect(r);
            g.DrawImageUnscaled(frame, 0, i * r.Height);
            Thread.Sleep(16);
        }
        strip.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots","review-frames.png"),System.Drawing.Imaging.ImageFormat.Png);
        s.Screenshot("review-blank");
        // A stale solid shadow used to expose long black horizontal runs above the old tab.
        for (var y = 0; y < strip.Height; y++)
        {
            var run = 0;
            for (var x = 0; x < strip.Width; x++)
            {
                var pixel = strip.GetPixel(x, y);
                run = pixel.R < 15 && pixel.G < 15 && pixel.B < 15 ? run + 1 : 0;
                Assert.True(run < 64, $"Black flash in frame {y / r.Height} at row {y % r.Height}");
            }
        }
    }

    [Fact]
    public void WorkspaceCommandsShareOneGrid()
    {
        using var s = new AppSession(initialSettings: """{"theme":"light","sidebarWidth":244}""", extraArgs: ["--demo", "--language", "ru-RU"]);
        var plus = s.ById("NewPageButton");
        var more = s.ById("NewMenuButton");
        Assert.True(AppSession.WaitUntilStable(() => plus.BoundingRectangle.ToString()));
        var rect = plus.BoundingRectangle;
        Assert.Equal(rect.Size, more.BoundingRectangle.Size);
        Assert.Equal(rect.Top, more.BoundingRectangle.Top);
        Assert.Equal(rect.Top, s.ById("UndoButton").BoundingRectangle.Top);
        Assert.Equal(rect.Size, s.ById("UndoButton").BoundingRectangle.Size);
        Assert.InRange((more.BoundingRectangle.Left - rect.Left) * 36.0 / rect.Width, 39, 41);
        Assert.True(s.ById("VaultSwitcher").BoundingRectangle.Right < rect.Left);
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        var tree = s.Tree();
        tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))[^1].Patterns.ExpandCollapse.Pattern.Expand();
        Thread.Sleep(500);
        tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))[^1].Click();
        Thread.Sleep(800);
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("Календарь и план на месяц");
        Thread.Sleep(800);
        s.Screenshot("review-narrow-tree");
        more.Click();
        s.ById("NewMenu_Database");
        Thread.Sleep(450);
        var bounds = s.MainWindow.BoundingRectangle;
        bounds.Inflate(-10, -10);
        using var capture = s.GrabRect(bounds);
        capture.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots", "review-create-menu.png"), System.Drawing.Imaging.ImageFormat.Png);
        Kbd.Type(VirtualKeyShort.ESCAPE);
    }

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
