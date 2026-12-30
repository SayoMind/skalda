using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Skalda.Core;
using Skalda.Core.Databases;

namespace Skalda.UI.Tests;

/// <summary>Database UI flows against the real app over a seeded "Tasks" database.</summary>
[Collection("UI")]
public class DatabaseFlowTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Cleanup(string root)
    {
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    private static void OpenTasks(AppSession s)
    {
        s.Tree().FindFirstDescendant(cf => cf.ByName("Tasks"))!.Click();
        Assert.True(AppSession.WaitUntil(() => s.Find("ColumnHeader") is not null), "the table view appears"); // panels have no UIA peer: look for headers
    }

    private static T Read<T>(string root, Func<Workspace, string, T> read)
    {
        using var ws = Workspace.Open(Path.Combine(root, "vault"));
        var db = ws.Blocks.GetPageTree().First(p => p.Title == "Tasks").Id;
        return read(ws, db);
    }

    [Fact]
    public void Table_NewRowTitleAndNumberCell_ArePersisted()
    {
        var root = NewRoot();
        try
        {
            DatabaseProbe.SeedTasks(root);
            using (var s = new AppSession(root))
            {
                OpenTasks(s);
                s.ById("NewRowButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell")).Length == 6), "a sixth row appears");

                var titles = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell"));
                titles[^1].Click();
                Kbd.Type("Write docs");
                Kbd.Type(VirtualKeyShort.RETURN);
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell")).Any(t => t.HelpText == "Write docs")), "the title is saved and shown");

                var points = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("CellText").And(cf.ByName("Points")));
                points[^1].Click();
                Kbd.Type("21");
                Kbd.Type(VirtualKeyShort.RETURN);
                Thread.Sleep(500);
                s.Close();
            }
            var (title, pts) = Read(root, (ws, db) =>
            {
                var row = ws.Databases.GetRows(db).Single(r => r.Title == "Write docs");
                var p = ws.Databases.GetProperties(db).Single(x => x.Name == "Points");
                return (row.Title, ws.Databases.GetValue(row.PageId, p.Id));
            });
            Assert.Equal("Write docs", title);
            Assert.Equal(Value.OfNumber(21), pts);
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void SelectCell_PicksAndCreatesOptions()
    {
        var root = NewRoot();
        try
        {
            DatabaseProbe.SeedTasks(root);
            using (var s = new AppSession(root))
            {
                OpenTasks(s);
                var cell = s.MainWindow.FindFirstDescendant(cf => cf.ByName("Priority: Low").And(cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button)))!;
                cell.AsButton().Invoke();
                var search = s.ById("OptionSearch").AsTextBox();
                Assert.True(AppSession.WaitUntil(() => search.Properties.HasKeyboardFocus.ValueOrDefault), "option search gets focus");
                Kbd.Type("Urgent");
                Kbd.Type(VirtualKeyShort.RETURN);
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByName("Priority: Urgent")) is not null), "the new option is shown");
                s.Close();
            }
            var options = Read(root, (ws, db) => ws.Databases.GetProperties(db).Single(p => p.Name == "Priority").Options.Select(o => o.Name).ToList());
            Assert.Contains("Urgent", options);
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void Calendar_OverflowOpensTheRemainingRows()
    {
        var root = NewRoot();
        try
        {
            var id = DatabaseProbe.SeedTasks(root);
            using (var ws = Workspace.Open(Path.Combine(root, "vault")))
            {
                var due = ws.Databases.GetProperties(id).Single(p => p.Name == "Due");
                var editor = ws.CreateEditor();
                for (int i = 1; i <= 6; i++)
                    ws.Databases.CreateRow(editor, id, $"Meeting {i}", new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                    {
                        [due.Id] = Cells.Date(DateTime.Today, DateTime.Today),
                    });
            }
            using var s = new AppSession(root);
            OpenTasks(s);
            s.ById("AddViewButton").AsButton().Invoke();
            s.ByName("Calendar").AsMenuItem().Invoke();
            var more = s.ById("CalendarMore");
            more.AsButton().Invoke();
            var item = Flaui.Retry(() => s.MainWindow.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.MenuItem))
                .FirstOrDefault(e => e.Name.StartsWith("Meeting ")));
            Assert.NotNull(item);
            var title = item.Name;
            item.AsMenuItem().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox")?.AsTextBox().Text == title));
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void Views_BoardCalendarTimeline_RenderSeededRows()
    {
        var root = NewRoot();
        try
        {
            DatabaseProbe.SeedTasks(root);
            using var s = new AppSession(root);
            OpenTasks(s);

            s.ById("AddViewButton").AsButton().Invoke();
            s.ByName("Board").AsMenuItem().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("DatabaseCard")).Length == 5), "five cards");

            s.ById("AddViewButton").AsButton().Invoke();
            s.ByName("Calendar").AsMenuItem().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("CalendarItem")).Length > 0), "dated rows on the calendar");

            s.ById("AddViewButton").AsButton().Invoke();
            s.ByName("Timeline").AsMenuItem().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TimelineBar")).Length > 0), "timeline bars");

            // views persist: 4 tabs
            Assert.Equal(4, s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab")).Length);
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void RowPage_ShowsPropertiesAndEditsThem()
    {
        var root = NewRoot();
        try
        {
            DatabaseProbe.SeedTasks(root);
            using (var s = new AppSession(root))
            {
                OpenTasks(s);
                s.MainWindow.FindFirstDescendant(cf => cf.ByName("Open Release build"))!.AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox")?.AsTextBox().Text == "Release build"), "the row opens as a page");
                var props = s.MainWindow; // the properties panel has no UIA peer; the table tab is not in the tree while hidden
                Assert.NotNull(s.TryByName("Status: Not started", props, TimeSpan.FromSeconds(5)));
                props.FindFirstDescendant(cf => cf.ByAutomationId("CellText").And(cf.ByName("Points")))!.Click();
                Kbd.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
                Kbd.Type("40");
                Kbd.Type(VirtualKeyShort.RETURN);
                Thread.Sleep(500);
                s.Close();
            }
            var pts = Read(root, (ws, db) =>
            {
                var row = ws.Databases.GetRows(db).Single(r => r.Title == "Release build");
                return ws.Databases.GetValue(row.PageId, ws.Databases.GetProperties(db).Single(x => x.Name == "Points").Id);
            });
            Assert.Equal(Value.OfNumber(40), pts);
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void InlineDatabase_FromSlashMenu()
    {
        var root = NewRoot();
        try
        {
            using (var s = new AppSession(root))
            {
                s.ById("NewPageButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox") is { } t && t.Properties.HasKeyboardFocus.ValueOrDefault));
                Kbd.Type("Planning");
                Kbd.Type(VirtualKeyShort.RETURN);
                Thread.Sleep(300);
                Kbd.Type("/inline");
                Assert.True(AppSession.WaitUntil(() => s.Find("BlockPicker") is { } p && s.TryByName("Database – inline", p, TimeSpan.Zero) is not null));
                Kbd.Type(VirtualKeyShort.RETURN);
                Assert.True(AppSession.WaitUntil(() => s.Find("DatabaseTitle") is not null), "an inline database appears in the page");
                s.ById("NewRowButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell")).Length == 1), "a row is added inline");
                s.Close();
            }
            using var ws = Workspace.Open(Path.Combine(root, "vault"));
            var page = ws.Blocks.GetPageTree().First(p => p.Title == "Planning").Id;
            var db = ws.Blocks.GetChildren(page).Single(b => b.Type == "database");
            Assert.True(db.Props["inline"]!.GetValue<bool>());
            Assert.Single(ws.Databases.GetRows(db.Id));
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void WinUi08_SevenViewsKeepAddVisibleAndOverflowAccessible()
    {
        var root = NewRoot();
        try
        {
            var id = DatabaseProbe.SeedTasks(root);
            using (var ws = Workspace.Open(Path.Combine(root, "vault")))
            {
                var editor = ws.CreateEditor();
                foreach (var name in new[] { "Доска", "Календарь", "Галерея", "Список", "Проекты", "Таймлайн" })
                    ws.Databases.AddView(editor, id, name, ViewTypes.Table);
            }
            using var s = new AppSession(root, extraArgs: ["--viewport", "1440x900@1", "--language", "ru-RU"]);
            OpenTasks(s);
            var add = s.ById("AddViewButton");
            Assert.True(add.BoundingRectangle.Width >= 24 && !add.IsOffscreen);
            if (s.Find("ViewOverflowButton") is { } more && !more.IsOffscreen)
                more.Click();
            Assert.True(s.ByName("Таймлайн").BoundingRectangle.Width >= 60);
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void WinData09_DatabaseTypingSurvivesDebounceAndImmediateClose()
    {
        var root = NewRoot();
        try
        {
            DatabaseProbe.SeedTasks(root);
            using (var s = new AppSession(root))
            {
                OpenTasks(s);
                s.ById("NewRowButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell")).Length == 6));
                s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell"))[^1].Click();
                Kbd.Type("first");
                Assert.True(AppSession.WaitUntil(() => Read(root, (ws, id) =>
                    ws.Databases.GetRows(id).Any(r => r.Title == "first"))));
                Kbd.Type(" second");
                s.Close();
            }
            Assert.Contains("first second", Read(root, (ws, id) => ws.Databases.GetRows(id).Select(r => r.Title).ToList()));
        }
        finally { Cleanup(root); }
    }
}
