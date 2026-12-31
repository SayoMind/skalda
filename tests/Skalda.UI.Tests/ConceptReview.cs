using Skalda.Core;
using Skalda.Core.Editing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

[Collection("UI")]
public class ConceptReview
{
    private static bool Dark => Environment.GetEnvironmentVariable("SKALDA_REVIEW_THEME") == "dark";
    private static string Prefix => Dark ? "review-dark-" : "review-";
    private static string Settings(int width) => System.Text.Json.JsonSerializer.Serialize(new { theme = Dark ? "dark" : "light", sidebarWidth = width });
    [Fact]
    public void Materials()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        var root = Directory.CreateTempSubdirectory("skalda-materials-").FullName;
        try
        {
            using (var ws = Workspace.Create(Path.Combine(root, "vault"), "Materials"))
            {
                var editor = ws.CreateEditor();
                using var bitmap = new System.Drawing.Bitmap(1800, 500);
                using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new System.Drawing.Rectangle(0,0,1800,500),
                    System.Drawing.Color.MidnightBlue, System.Drawing.Color.Gold, 12f);
                graphics.FillRectangle(brush, 0, 0, 1800, 500);
                graphics.FillEllipse(System.Drawing.Brushes.Ivory, 1040, 80, 260, 260);
                var path = Path.Combine(root, "sun.png");
                bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                var picture = ws.Assets.Import(path);
                string[] covers = ["color:#FFC576", picture.Reference, "color:#27223B", .. Skalda.Core.Theming.ConceptACovers.All.Select(c => c.Id)];
                for (int i = 0; i < covers.Length; i++)
                {
                    var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), $"Палитра {i + 1}", "👋");
                    editor.Commit([page]);
                    var id = page.Block.Id;
                    editor.Commit([new SetPageMeta(id, ws.Blocks.GetPageMeta(id)! with { Cover = covers[i] })]);
                }
            }
            using var s = new AppSession(root, initialSettings: Settings(268), extraArgs: ["--language", "ru-RU"]);
            for (var i = 0; i < 3 + Skalda.Core.Theming.ConceptACovers.All.Count; i++)
            {
                var title = $"Палитра {i + 1}";
                AutomationElement? FindPage() => s.Tree().FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName(title)));
                var item = FindPage();
                for (int attempt = 0; attempt < 4 && (item == null || item.IsOffscreen || item.BoundingRectangle.Bottom >= s.Tree().BoundingRectangle.Bottom); attempt++)
                {
                    var tree = s.Tree().BoundingRectangle;
                    FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(tree.Left + tree.Width / 2, tree.Top + 125));
                    FlaUI.Core.Input.Mouse.Scroll(-2);
                    Thread.Sleep(450);
                    item = FindPage();
                }
                Assert.NotNull(item);
                item.Click();
                Assert.True(AppSession.WaitUntil(() => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
                    .Any(t => t.Name == title && t.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true), 5), title);
                Thread.Sleep(650);
                s.Screenshot(Prefix + "material-" + i);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void WideCover()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--demo", "--language", "ru-RU"]);
        s.MainWindow.Patterns.Transform.Pattern.Resize(3300, 1100);
        Thread.Sleep(2600);
        s.Screenshot(Prefix + "wide");
        var bounds = s.ById("PageScroller").BoundingRectangle;
        var title = s.ById("PageTitleBox").BoundingRectangle;
        foreach (var id in new[] {"PageCommentsButton", "PageHistoryButton"})
        {
            s.ById(id).AsButton().Invoke();
            Thread.Sleep(650);
            Assert.Equal(bounds, s.ById("PageScroller").BoundingRectangle);
            Assert.Equal(title, s.ById("PageTitleBox").BoundingRectangle);
            s.Screenshot(Prefix + "wide-" + id);
            s.ById("CloseSidePanelButton").AsButton().Invoke();
            Thread.Sleep(300);
        }
    }

    [Fact]
    public void StackMotion()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--demo", "--language", "ru-RU"]);
        s.MainWindow.Patterns.Transform.Pattern.Resize(1320, 820);
        Thread.Sleep(850);
        var add = s.ById("AddTabButton").AsButton();
        var r = s.ById("ContentSheet").BoundingRectangle;
        var top = s.MainWindow.BoundingRectangle.Top + 8;
        var seam = s.ById("PageScroller").BoundingRectangle.Top + (int)Math.Round(add.BoundingRectangle.Height * 220.0 / 36);
        void Record(string name, Action change, bool paper)
        {
            var area = new System.Drawing.Rectangle(r.Left, top, r.Width, paper ? seam - top + 32 : 85);
            const int count = 20;
            using var strip = new System.Drawing.Bitmap(area.Width, 85 * count);
            using var g = System.Drawing.Graphics.FromImage(strip);
            for (var i = 0; i < count; ++i)
            {
                if (i == 1) change();
                using var frame = s.GrabRect(area);
                g.DrawImage(frame, new System.Drawing.Rectangle(0, i * 85, r.Width, 85),
                    new System.Drawing.Rectangle(0, area.Height - 85, r.Width, 85), System.Drawing.GraphicsUnit.Pixel);
                Thread.Sleep(12);
            }
            strip.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots",Prefix + name + ".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        Record("leave", () => add.Invoke(), true);
        for (int i = 0; i < 8; ++i) { add.Invoke(); Thread.Sleep(310); }
        Record("overflow", () => add.Invoke(), false);
        Thread.Sleep(500);
        s.Screenshot(Prefix + "many");
        s.ById("PreviousTabs").AsButton().Invoke();
        Thread.Sleep(400);
        s.Screenshot(Prefix + "middle");
        s.ById("NextTabs").AsButton().Invoke();
        var first = s.Tree().FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))[0];
        s.MainWindow.SetForeground();
        FlaUI.Core.Input.Mouse.MoveTo(first.BoundingRectangle.Location + new System.Drawing.Size(135, 15));
        Record("join", () => FlaUI.Core.Input.Mouse.Click(), true);
        Thread.Sleep(600);
        s.Screenshot(Prefix + "back");
        Assert.NotNull(s.Find("CoverFrame"));
    }

    [Fact]
    public void Flyouts()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--demo", "--language", "ru-RU"]);
        var bounds = s.MainWindow.BoundingRectangle;
        bounds.Inflate(-10, -10);
        void Capture(string name)
        {
            Thread.Sleep(700);
            using var frame = s.GrabRect(bounds);
            frame.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots",Prefix + name + ".png"),System.Drawing.Imaging.ImageFormat.Png);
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
            if (id is "PageCommentsButton" or "PageHistoryButton")
            {
                Thread.Sleep(350);
                Assert.Equal(sheet.Width, s.ById("ContentSheet").BoundingRectangle.Width);
            }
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
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--demo", "--language", "ru-RU"]);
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
        strip.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots",Prefix + "frames.png"),System.Drawing.Imaging.ImageFormat.Png);
        s.Screenshot(Prefix + "blank");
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
        using var s = new AppSession(initialSettings: Settings(244), extraArgs: ["--demo", "--language", "ru-RU"]);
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
        s.Screenshot(Prefix + "narrow-tree");
        more.Click();
        s.ById("NewMenu_Database");
        Thread.Sleep(450);
        var bounds = s.MainWindow.BoundingRectangle;
        bounds.Inflate(-10, -10);
        using var capture = s.GrabRect(bounds);
        capture.Save(Path.Combine(Path.GetTempPath(), "skalda-ui-screenshots", Prefix + "create-menu.png"), System.Drawing.Imaging.ImageFormat.Png);
        Kbd.Type(VirtualKeyShort.ESCAPE);
    }

    [Fact]
    public void Sections()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--demo", "--language", "ru-RU"]);
        void Shot(string name)
        {
            Thread.Sleep(1100);
            s.Screenshot(Prefix + name);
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
            if (i == 2)
            {
                FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(body.Left + 150, body.Top + 250));
                FlaUI.Core.Input.Mouse.Scroll(-7);
                Shot("scrolled-editor");
            }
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
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--demo", "--language", "ru-RU"]);
        s.MainWindow.Patterns.Transform.Pattern.Resize(880, 660);
        Thread.Sleep(1000);
        var body = s.ById("PageScroller").BoundingRectangle;
        FlaUI.Core.Input.Mouse.MoveTo(new System.Drawing.Point(body.Left + body.Width / 2, body.Top + body.Height / 2));
        FlaUI.Core.Input.Mouse.Scroll(-1);
        Thread.Sleep(800);
        s.Screenshot(Prefix + "compact-cover");
        s.ById("SettingsButton").AsButton().Invoke();
        Thread.Sleep(850);
        s.Screenshot(Prefix + "compact-settings");
    }

    [Fact]
    public void Databases()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_REVIEW") != "1") return;
        using var s = new AppSession(initialSettings: Settings(268), extraArgs: ["--language", "ru-RU"]);
        foreach (var kind in new[] {"table","board","calendar","gallery","list","timeline"})
        {
            s.ById("NewMenuButton").AsButton().Invoke();
            s.ById("NewMenu_Database").AsMenuItem().Expand();
            s.ById("NewMenu_" + kind).AsMenuItem().Invoke();
            Thread.Sleep(900);
            s.Screenshot(Prefix + "db-" + kind);
        }
    }
}
