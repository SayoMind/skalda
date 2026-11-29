using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;

namespace Skalda.UI.Tests;

/// <summary>
/// Geometry of the real window, read through UI Automation (BoundingRectangle, physical pixels): neighbouring controls of
/// the database header, the to-do block and its gutter, and the sidebar footer never cover each other, and every control
/// of the database header is exactly 32 DIPs high. The database header is checked at several window widths, down to the
/// one where view tabs move into the "+N" menu and the tools fold into "…".
/// </summary>
[Collection("UI")]
public class LayoutOverlapUiTests
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    private static readonly string[] HeaderIds =
        ["ViewTab", "AddViewButton", "ViewOverflowButton", "DatabaseSearch", "DatabaseSearchButton", "FilterButton", "SortButton", "GroupButton", "PropertiesButton", "DatabaseActionsButton", "NewRowButton"];

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ResolutionAuditTests.SeedVault(root); // Tasks in all six views + a page with a to-do block
        return root;
    }

    private static void Resize(AppSession s, int widthDip, int heightDip = 820)
    {
        var scale = GetDpiForWindow(s.Hwnd) / 96.0;
        ShowWindow(s.Hwnd, 9); // restore (not maximized), so the size applies
        SetWindowPos(s.Hwnd, IntPtr.Zero, 20, 20, (int)(widthDip * scale), (int)(heightDip * scale), 0x0004 /* NOZORDER */);
        Thread.Sleep(700);
    }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;

    private static List<(string Id, Rectangle R)> Rects(AppSession s, IEnumerable<string> ids) =>
        ids.SelectMany(id => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId(id)).Select(e => (Id: id, R: e.BoundingRectangle)))
            .Where(x => x.R.Width > 0 && x.R.Height > 0)
            .ToList();

    private static void AssertNoOverlap(List<(string Id, Rectangle R)> items, string where)
    {
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
            {
                var a = items[i].R; var b = items[j].R;
                var inter = Rectangle.Intersect(a, b);
                Assert.True(inter.Width <= 1 || inter.Height <= 1,
                    $"{where}: {items[i].Id} {a} overlaps {items[j].Id} {b} by {inter.Width}x{inter.Height}px");
            }
    }

    private static void OpenTasks(AppSession s)
    {
        s.Tree().FindFirstDescendant(cf => cf.ByName("Tasks"))!.Click();
        Assert.True(AppSession.WaitUntil(() => s.Find("ColumnHeader") is not null), "the table view appears");
    }

    [Fact]
    public void DatabaseHeader_NeverOverlaps_AndEveryControlIs32High_AtAnyWidth()
    {
        var root = NewRoot();
        try
        {
            using var s = new AppSession(root);
            Resize(s, 1600);
            OpenTasks(s);
            var seen = new HashSet<string>();
            foreach (var width in new[] { 1920, 1600, 1280, 1100, 1024, 960, 860, 760, 720, 680, 560, 480 })
            {
                Resize(s, width);
                Assert.True(AppSession.WaitUntil(() => s.Find("NewRowButton") is not null), $"the header is laid out at {width}");
                Thread.Sleep(300);
                var items = Rects(s, HeaderIds);
                foreach (var (id, _) in items) seen.Add(id);
                if (Environment.GetEnvironmentVariable("SKALDA_UI_SHOTS") == "1") s.Screenshot($"layout-db-{width}");
                AssertNoOverlap(items, $"database header at {width} DIPs");

                var scale = Scale(s);
                foreach (var (id, r) in items)
                    Assert.True(Math.Abs(r.Height / scale - 32) <= 1.5, $"{id} is {r.Height / scale:0.#} DIPs high at {width} (expected 32)");

                // one axis: every control shares the same vertical centre
                var centres = items.Select(x => x.R.Top + x.R.Height / 2.0).ToList();
                Assert.True(centres.Max() - centres.Min() <= 2 * scale, $"the header controls are on one line at {width}");

                // the header stays inside the window, nothing is pushed off to the right
                var window = s.MainWindow.BoundingRectangle;
                Assert.All(items, x => Assert.True(x.R.Right <= window.Right + 1, $"{x.Id} ends inside the window at {width}"));

                // every view stays reachable: visible tabs + the ones in the "+N" menu
                var visible = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab")).Length;
                var more = s.Find("ViewOverflowButton");
                var hidden = more is null ? 0 : int.Parse(more.Name.Split(' ')[0]);
                Assert.Equal(6, visible + hidden);
                Assert.NotNull(s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab")).FirstOrDefault(e => e.Properties.ItemStatus.ValueOrDefault == "selected"));
            }
            Assert.Contains("DatabaseSearch", seen);        // wide: the search box
            Assert.Contains("DatabaseSearchButton", seen);  // narrower: the magnifier
            Assert.Contains("ViewOverflowButton", seen);    // narrow: "+N"
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    /// <summary>An inline database in a third of the page: the narrowest header, where the tools fold into one menu.</summary>
    [Fact]
    public void InlineDatabaseInANarrowColumn_FoldsTheToolsIntoOneMenu()
    {
        var root = NewRoot();
        try
        {
            using (var ws = Skalda.Core.Workspace.Open(Path.Combine(root, "vault")))
            {
                var ed = ws.CreateEditor();
                var page = Skalda.Core.Editing.Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Narrow lab", "📐");
                var columns = Skalda.Core.Ids.New();
                var keys = Skalda.Core.Ordering.FractionalIndex.Sequence(null, null, 3);
                var ops = new List<Skalda.Core.Editing.Operation> { page, Skalda.Core.Editing.Ops.CreateBlock(Skalda.Core.Model.BlockTypes.ColumnList, page.Block.Id, "V", id: columns) };
                var cols = new List<string>();
                foreach (var k in keys)
                {
                    var col = Skalda.Core.Ids.New();
                    cols.Add(col);
                    ops.Add(Skalda.Core.Editing.Ops.CreateBlock(Skalda.Core.Model.BlockTypes.Column, columns, k, props: new System.Text.Json.Nodes.JsonObject { ["ratio"] = 1.0 / 3 }, id: col));
                }
                ed.Commit(ops);
                var db = Skalda.Core.Content.DatabaseKit.Create(ws, ed, cols[0], "V", "Narrow tasks", Skalda.Core.Databases.ViewTypes.Table, inline: true);
                foreach (var type in new[] { "board", "calendar", "gallery", "list", "timeline" }) ws.Databases.AddView(ed, db.DatabaseId, type, type);
                foreach (var c in cols.Skip(1)) ed.Commit([Skalda.Core.Editing.Ops.Paragraph(c, "V", "Another column")]);
            }
            using var s = new AppSession(root);
            Resize(s, 1600);
            s.Tree().FindFirstDescendant(cf => cf.ByName("Narrow lab"))!.Click();
            Assert.True(AppSession.WaitUntil(() => s.Find("DatabaseActionsButton") is not null, 15), "the tools are in one menu");
            Thread.Sleep(400);
            var items = Rects(s, HeaderIds);
            AssertNoOverlap(items, "narrow inline database header");
            // nothing is cut off by the column: every control ends inside the database's own width (its title box)
            var column = s.ById("DatabaseTitle").BoundingRectangle;
            Assert.All(items, x => Assert.True(x.R.Left >= column.Left - 1 && x.R.Right <= column.Right + 1, $"{x.Id} {x.R} stays inside the column {column}"));
            Assert.Contains(items, x => x.Id == "NewRowButton");
            if (Environment.GetEnvironmentVariable("SKALDA_UI_SHOTS") == "1") s.Screenshot("layout-db-narrow");
            Assert.Null(s.Find("FilterButton"));
            Assert.NotNull(s.Find("ViewOverflowButton"));
            var scale = Scale(s);
            foreach (var (id, r) in items)
                Assert.True(Math.Abs(r.Height / scale - 32) <= 1.5, $"{id} is {r.Height / scale:0.#} DIPs high (expected 32)");

            // the tools are still one click away
            s.ById("DatabaseActionsButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.App.GetAllTopLevelWindows(s.Automation)
                .Any(w => w.FindFirstDescendant(cf => cf.ByAutomationId("FilterButtonItem")) is not null), 5), "the menu lists Filter");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void MagnifierOpensTheSearchField_AndAnEmptyFieldFoldsBack()
    {
        var root = NewRoot();
        try
        {
            using var s = new AppSession(root);
            Resize(s, 1600);
            OpenTasks(s);
            Resize(s, 1000);
            var magnifier = s.ById("DatabaseSearchButton");
            magnifier.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("DatabaseSearch") is not null), "the field opens");
            Thread.Sleep(400);
            AssertNoOverlap(Rects(s, HeaderIds), "header with the search open");
            s.ById("PageTitleBox").Click(); // focus leaves the empty field
            Assert.True(AppSession.WaitUntil(() => s.Find("DatabaseSearchButton") is not null), "an empty field folds back into the magnifier");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void HiddenViews_AreInTheMoreMenu_AndPickingOneBringsItIntoTheStrip()
    {
        var root = NewRoot();
        try
        {
            using var s = new AppSession(root);
            Resize(s, 1600);
            OpenTasks(s);
            Resize(s, 760);
            var more = s.ById("ViewOverflowButton");
            more.AsButton().Invoke();
            var items = Retry(() => s.App.GetAllTopLevelWindows(s.Automation).SelectMany(w => w.FindAllDescendants(cf => cf.ByAutomationId("ViewOverflowItem"))).ToArray());
            Assert.NotEmpty(items);
            var name = items[^1].Name;
            items[^1].AsMenuItem().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab"))
                .Any(e => e.Name == name && e.Properties.ItemStatus.ValueOrDefault == "selected")), "the chosen view is selected and visible in the strip");
            AssertNoOverlap(Rects(s, HeaderIds), "header after picking a hidden view");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void TodoCheckbox_AndTheBlockGutter_DoNotOverlap()
    {
        var root = NewRoot();
        try
        {
            using var s = new AppSession(root);
            Resize(s, 1400);
            s.Tree().FindFirstDescendant(cf => cf.ByName("Layout lab: a deliberately long page title that has to wrap without breaking the layout of the window"))!.Click();
            var todo = s.ById("TodoCheck", TimeSpan.FromSeconds(15));
            Mouse.MoveTo(new Point(todo.BoundingRectangle.Right + 40, todo.BoundingRectangle.Top + todo.BoundingRectangle.Height / 2));
            Thread.Sleep(400);
            var box = todo.BoundingRectangle;
            // the gutter of the same row: the handle and + whose vertical span meets the check box
            var gutter = Rects(s, ["BlockHandle", "BlockAddButton"]).Where(x => x.R.Bottom > box.Top && x.R.Top < box.Bottom).ToList();
            Assert.Equal(2, gutter.Count);
            foreach (var (id, r) in gutter)
            {
                Assert.True(Rectangle.Intersect(r, box).Width <= 0, $"{id} {r} overlaps the to-do box {box}");
                Assert.True(r.Right + 6 * Scale(s) <= box.Left, $"{id} keeps its gap before the to-do box ({r.Right} vs {box.Left})");
            }
            AssertNoOverlap(gutter, "gutter buttons");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void SidebarFooter_IsOneRowOfFourEqualButtons_OnTheSidebarButtonsLeftLine()
    {
        var root = NewRoot();
        try
        {
            using var s = new AppSession(root);
            Resize(s, 1600); // a docked sidebar (narrower windows float it and close it)
            var footer = Rects(s, ["ProfileButton", "TemplatesButton", "TrashButton", "SettingsButton"]);
            Assert.Equal(4, footer.Count);
            AssertNoOverlap(footer, "sidebar footer");
            // the avatar, Templates, Trash and Settings: one row of equal 36×36 buttons with one step between them
            var icons = footer.Select(x => x.R).ToList();
            var k = Scale(s);
            Assert.True(icons.All(r => Math.Abs(r.Top - icons[0].Top) <= 1 && Math.Abs(r.Width / k - 36) <= 1.5 && Math.Abs(r.Height / k - 36) <= 1.5), "one row of 36×36 DIP buttons");
            var steps = icons.Zip(icons.Skip(1), (a, b) => b.Left - a.Left).ToList();
            Assert.True(steps.Max() - steps.Min() <= (int)Math.Ceiling(2 * k), $"even spacing between the buttons ({string.Join(", ", steps)})");
            // The footer plate aligns strictly with SidebarTogglePlate on both left and right edges, and Search sits inside the top plate's right slot.
            var toggle = s.ById("SidebarTogglePlate").BoundingRectangle;
            var card = s.ById("SidebarFooterCard").BoundingRectangle;
            var toggleBtn = s.ById("SidebarToggleButton").BoundingRectangle;
            var searchBtn = s.ById("SidebarSearchButton").BoundingRectangle;
            Assert.True(Math.Abs(card.Left - toggle.Left) <= 1.5 * k, $"the plate starts under the sidebar button's plate ({card.Left} vs {toggle.Left})");
            Assert.True(Math.Abs(card.Right - toggle.Right) <= 1.5 * k, $"the footer plate aligns with the right edge of the top plate ({card.Right} vs {toggle.Right})");
            Assert.True(icons[0].Left >= card.Left + 3 * k, $"the avatar sits inside the plate ({icons[0].Left} vs {card.Left})");
            Assert.True(Math.Abs((icons[0].Left - card.Left) - (card.Right - icons[3].Right)) <= 2 * k, $"outer padding symmetric ({icons[0].Left - card.Left} vs {card.Right - icons[3].Right})");
            Assert.True(Math.Abs((toggleBtn.Left - toggle.Left) - (toggle.Right - searchBtn.Right)) <= 2 * k, $"toggle and search slots sit symmetrically inside SidebarTogglePlate ({toggleBtn.Left - toggle.Left} vs {toggle.Right - searchBtn.Right})");
            // no separate "Not signed in / click to sign in" line: the status is the avatar's name and lives in the account switcher
            Assert.Null(s.Find("SidebarProfileName"));
            Assert.Null(s.Find("SidebarIdentityStatus"));
            Assert.Contains("Not signed in", s.ById("ProfileButton").Name);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static T[] Retry<T>(Func<T[]> find)
    {
        T[] result = [];
        AppSession.WaitUntil(() => (result = find()).Length > 0, 5);
        return result;
    }
}
