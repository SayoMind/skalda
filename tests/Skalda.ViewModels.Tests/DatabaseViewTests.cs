using Skalda.Core.Databases;
using Skalda.Core.Model;
using Skalda.ViewModels.BlockEditor;
using Skalda.ViewModels.Databases;

namespace Skalda.ViewModels.Tests;

public class DatabaseViewTests
{
    private sealed class Ctx : IDisposable
    {
        public Harness H { get; } = new();
        public string DbId { get; }
        public DatabaseViewModel D => H.Main.SelectedTab!.Database!;
        public DatabaseService Db => H.Main.Workspace.Databases;

        public Ctx()
        {
            Db.TimeZone = TimeZoneInfo.Utc; // fake clock: 2027-01-15 08:00 UTC
            DbId = Db.CreateDatabase(H.Main.Editor, null, H.Main.Workspace.Blocks.KeyAtEnd(null), "Tasks").DatabaseId;
            H.Main.OpenPage(DbId);
        }

        public string Prop(string name) => D.AllProperties.Single(p => p.Name == name).Id;
        public RowViewModel Row(string title) => D.Rows.Single(r => r.Title == title);
        public CellViewModel Cell(string title, string prop) => Row(title).Cell(Prop(prop));
        public void Dispose() => H.Dispose();
    }

    [Fact]
    public void DatabasePage_ShowsTableView_RowsAndColumns()
    {
        using var c = new Ctx();
        Assert.True(c.H.Main.SelectedTab!.IsDatabase);
        Assert.Equal(ViewTypes.Table, c.D.ViewType);
        Assert.Equal(["Name"], c.D.Columns.Select(x => x.Name));
        Assert.Empty(c.D.Rows);

        var a = c.D.AddRow(title: "First")!;
        c.D.AddRow(title: "Second");
        Assert.Equal(["First", "Second"], c.D.Rows.Select(r => r.Title));
        Assert.Equal("First", c.D.Rows[0].Cell(c.Prop("Name")).Text);

        c.H.Main.UndoCommand.Execute(null);
        Assert.Single(c.D.Rows);
        c.D.OpenRow(a);
        Assert.True(c.H.Main.SelectedTab!.IsRow);
        Assert.Equal(c.DbId, c.H.Main.SelectedTab.RowDatabaseId);
    }

    [Fact]
    public void Properties_AddEditEveryKind_AndCellsReflectValues()
    {
        using var c = new Ctx();
        c.D.AddRow(title: "Task");
        var num = c.D.AddProperty(PropertyTypes.Number, "Points")!;
        var sel = c.D.AddProperty(PropertyTypes.Select, "Priority")!;
        var multi = c.D.AddProperty(PropertyTypes.MultiSelect, "Tags")!;
        var check = c.D.AddProperty(PropertyTypes.Checkbox, "Done")!;
        var date = c.D.AddProperty(PropertyTypes.Date, "Due")!;
        var url = c.D.AddProperty(PropertyTypes.Url)!;
        Assert.Equal(["Name", "Points", "Priority", "Tags", "Done", "Due", "URL"], c.D.Columns.Select(x => x.Name));

        var ed = c.D.Cells;
        Assert.True(ed.SetText(c.Cell("Task", "Points"), "1,250.5"));
        Assert.False(ed.SetText(c.Cell("Task", "Points"), "abc"));
        Assert.NotNull(c.H.Main.ErrorMessage);
        ed.SelectOption(c.Cell("Task", "Priority"), "High");
        ed.ToggleOption(c.Cell("Task", "Tags"), "ui");
        ed.ToggleOption(c.Cell("Task", "Tags"), "core");
        ed.ToggleOption(c.Cell("Task", "Tags"), "ui");
        ed.SetChecked(c.Cell("Task", "Done"), true);
        ed.SetDate(c.Cell("Task", "Due"), new DateTime(2027, 2, 3));
        ed.SetText(c.Cell("Task", "URL"), "https://skalda.app");
        ed.SetText(c.Cell("Task", "Name"), "Renamed");

        var r = c.Row("Renamed");
        Assert.Equal("1250.5", r.Cell(num).Text);
        Assert.Equal([new Chip("High", "default")], r.Cell(sel).Chips);
        Assert.Equal(["core"], r.Cell(multi).Chips.Select(x => x.Name));
        Assert.True(r.Cell(check).IsChecked);
        Assert.Equal("Feb 3, 2027", r.Cell(date).Text);
        Assert.Equal("https://skalda.app", r.Cell(url).Text);
        Assert.Equal("Renamed", c.H.Main.Workspace.Blocks.GetTitle(r.PageId));

        c.D.SetNumberFormat(num, "dollar");
        Assert.Equal("$1,250.50", c.Row("Renamed").Cell(num).Text);
        c.D.RenameProperty(num, "Cost");
        c.D.ChangePropertyType(sel, PropertyTypes.Text);
        Assert.Equal("High", c.Row("Renamed").Cell(sel).Text);
    }

    [Fact]
    public async Task DeleteProperty_IsConfirmed_AndUndoable()
    {
        using var c = new Ctx();
        var p = c.D.AddProperty(PropertyTypes.Text, "Notes")!;
        c.H.Dialogs.ConfirmResult = false;
        await c.D.DeletePropertyAsync(p);
        Assert.Contains(c.D.AllProperties, x => x.Id == p);
        c.H.Dialogs.ConfirmResult = true;
        await c.D.DeletePropertyAsync(p);
        Assert.DoesNotContain(c.D.AllProperties, x => x.Id == p);
        c.H.Main.UndoCommand.Execute(null);
        Assert.Contains(c.D.AllProperties, x => x.Id == p);
    }

    [Fact]
    public void FiltersSortsAndVisibility_AreSavedInTheView()
    {
        using var c = new Ctx();
        var pts = c.D.AddProperty(PropertyTypes.Number, "Points")!;
        foreach (var (t, n) in new[] { ("a", "3"), ("b", "8"), ("c", "1") })
        {
            var id = c.D.AddRow(title: t)!;
            c.D.Cells.SetText(c.Row(t).Cell(pts), n);
        }

        c.D.AddSort(pts, descending: true);
        Assert.Equal(["b", "a", "c"], c.D.Rows.Select(r => r.Title));
        c.D.SetSort(0, pts, descending: false);
        Assert.Equal(["c", "a", "b"], c.D.Rows.Select(r => r.Title));

        c.D.AddFilter(pts);
        Assert.Equal(FilterOps.Equals_, c.D.FilterRules[0].Op);
        c.D.UpdateFilter(0, new FilterRule(pts, FilterOps.GreaterThan, "2"));
        Assert.Equal(["a", "b"], c.D.Rows.Select(r => r.Title));
        c.D.AddFilter(c.Prop("Name"));
        c.D.UpdateFilter(1, new FilterRule(c.Prop("Name"), FilterOps.Equals_, "c"));
        Assert.Empty(c.D.Rows);
        c.D.SetFilterMatchAny(true);
        Assert.Equal(["c", "a", "b"], c.D.Rows.Select(r => r.Title));
        c.D.RemoveFilter(1);
        c.D.RemoveFilter(0);
        Assert.False(c.D.HasActiveFilter);

        c.D.Search = "b";
        Assert.Equal(["b"], c.D.Rows.Select(r => r.Title));
        c.D.Search = "";

        c.D.SetPropertyVisible(pts, false);
        Assert.Equal(["Name"], c.D.Columns.Select(x => x.Name));
        c.D.SetPropertyVisible(pts, true);
        c.D.MoveProperty(pts, 0);
        Assert.Equal(["Points", "Name"], c.D.Columns.Select(x => x.Name));
        c.D.SetColumnWidth(pts, 321.4);
        Assert.Equal(321, c.D.Columns[0].Width);

        c.D.SetCalculation(pts, Aggregates.Sum);
        Assert.Equal("12", c.D.Columns[0].CalcText);

        // the view config survives a reopen
        c.H.Restart();
        Assert.Equal(["Points", "Name"], c.D.Columns.Select(x => x.Name));
        Assert.Equal(["c", "a", "b"], c.D.Rows.Select(r => r.Title));
    }

    [Fact]
    public void Board_GroupsByStatus_AddRowInGroup_DragBetweenGroups()
    {
        using var c = new Ctx();
        var status = c.D.AddProperty(PropertyTypes.Status, "Status")!;
        c.D.AddView(ViewTypes.Board);
        Assert.Equal(ViewTypes.Board, c.D.ViewType);
        Assert.Equal(status, c.D.Group!.Property);
        Assert.Equal(["Not started", "In progress", "Done"], c.D.Groups.Select(g => g.Label));

        var progress = c.D.Groups[1].Key;
        var row = c.D.AddRow(progress, title: "Card")!;
        Assert.Equal(["Card"], c.D.Groups[1].Rows.Select(r => r.Title));

        var done = c.D.Groups[2].Key;
        Assert.True(c.D.MoveRowToGroup(row, progress, done));
        Assert.Equal(["Card"], c.D.Groups.Single(g => g.Label == "Done").Rows.Select(r => r.Title));
        c.H.Main.UndoCommand.Execute(null);
        Assert.Equal(["Card"], c.D.Groups.Single(g => g.Label == "In progress").Rows.Select(r => r.Title));

        c.D.SetHideEmptyGroups(true);
        Assert.Equal(["In progress"], c.D.Groups.Select(g => g.Label));
        Assert.Equal(2, c.D.Views.Count);
        c.D.SelectedView = c.D.Views[0];
        Assert.Equal(ViewTypes.Table, c.D.ViewType);
        Assert.False(c.D.HasGroups);
    }

    [Fact]
    public void Calendar_PlacesRowsOnDays_NavigatesAndMovesRows()
    {
        using var c = new Ctx();
        var due = c.D.AddProperty(PropertyTypes.Date, "Due")!;
        c.D.AddView(ViewTypes.Calendar);
        Assert.Equal(due, c.D.DateProperty);
        Assert.Equal("January 2027", c.D.CalendarTitle);
        Assert.Equal(6, c.D.Weeks.Count);
        Assert.True(c.D.Weeks.SelectMany(w => w).Single(d => d.Date == new DateTime(2027, 1, 15)).IsToday);

        var id = c.D.AddRow(date: new DateTime(2027, 1, 20), title: "Launch")!;
        var day = c.D.Weeks.SelectMany(w => w).Single(d => d.Date == new DateTime(2027, 1, 20));
        Assert.Equal("Launch", Assert.Single(day.Rows).Title);

        Assert.True(c.D.MoveRowToDate(id, new DateTime(2027, 1, 22)));
        Assert.Single(c.D.Weeks.SelectMany(w => w).Single(d => d.Date == new DateTime(2027, 1, 22)).Rows);

        c.D.NextPeriod();
        Assert.Equal("February 2027", c.D.CalendarTitle);
        Assert.DoesNotContain(c.D.Weeks.SelectMany(w => w).Where(d => d.IsCurrentMonth), d => d.Rows.Count > 0);
        c.D.GoToToday();
        Assert.Equal("January 2027", c.D.CalendarTitle);
    }

    [Fact]
    public void Timeline_ComputesBars()
    {
        using var c = new Ctx();
        var start = c.D.AddProperty(PropertyTypes.Date, "Start")!;
        var end = c.D.AddProperty(PropertyTypes.Date, "End")!;
        c.D.AddView(ViewTypes.Timeline);
        c.D.SetEndDateProperty(end);
        var id = c.D.AddRow(title: "Sprint")!; // no date yet: outside the timeline
        Assert.Empty(c.D.TimelineItems);
        c.Db.SetValue(c.H.Main.Editor, id, start, Cells.Date(new DateTime(2027, 1, 10)));
        c.Db.SetValue(c.H.Main.Editor, id, end, Cells.Date(new DateTime(2027, 1, 12)));

        var bar = Assert.Single(c.D.TimelineItems);
        Assert.Equal(new DateTime(2027, 1, 8), c.D.TimelineStart); // today − 7 days
        Assert.Equal((2, 3, false, false), (bar.StartIndex, bar.Length, bar.ClippedStart, bar.ClippedEnd));
        c.D.NextPeriod();
        c.D.NextPeriod();
        c.D.NextPeriod();
        Assert.Empty(c.D.TimelineItems);
        Assert.NotNull(id);
    }

    [Fact]
    public void Gallery_UsesPageCoverImages_ListAndViewManagement()
    {
        using var c = new Ctx();
        var id = c.D.AddRow(title: "Pic")!;
        var file = Path.Combine(c.H.Root, "cover.png");
        File.WriteAllBytes(file, [137, 80, 78, 71]);
        var asset = c.H.Main.Workspace.Assets.Import(file);
        c.H.Main.Editor.Commit([new Skalda.Core.Editing.SetPageMeta(id, PageMeta.Default with { Title = "Pic", Cover = asset.Reference })]);

        c.D.AddView(ViewTypes.Gallery);
        Assert.Equal("page_cover", c.D.CardPreview);
        Assert.Equal(c.H.Main.Workspace.Assets.GetPath(asset), c.D.Rows.Single().CoverImagePath);

        var gallery = c.D.SelectedView!.Id;
        c.D.RenameView(gallery, "Pictures");
        Assert.Equal("Pictures", c.D.SelectedView!.Name);
        c.D.ChangeViewType(ViewTypes.List);
        Assert.Equal(ViewTypes.List, c.D.ViewType);
        c.D.DeleteView(gallery);
        Assert.Single(c.D.Views);
        c.D.DeleteView(c.D.Views[0].Id); // last view is protected
        Assert.Single(c.D.Views);
        Assert.NotNull(c.H.Main.ErrorMessage);
    }

    [Fact]
    public void Refresh_OnlyWhenTheChangeCanAffectTheDatabase()
    {
        using var c = new Ctx();
        var row = c.D.AddRow(title: "Task")!;
        var d = c.D;
        var ws = c.H.Main.Workspace;
        var ed = c.H.Main.Editor;
        var other = Skalda.Core.Editing.Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Elsewhere");
        ed.Commit(other);
        var v = d.Version;

        ed.Commit(Skalda.Core.Editing.Ops.Paragraph(other.Block.Id, ws.Blocks.KeyAtEnd(other.Block.Id), "typing on another page"));
        Assert.Equal(v, d.Version); // a change on another page does not re-run the query

        ws.Databases.CreateRow(ed, c.DbId, "Second");
        Assert.True(d.Version > v); // a new row does
        Assert.Contains(d.Rows, r => r.Title == "Second");

        v = d.Version;
        ed.Commit(new Skalda.Core.Editing.SetPageMeta(row, (ws.Blocks.GetPageMeta(row) ?? Skalda.Core.Model.PageMeta.Default) with { Title = "Renamed" }));
        Assert.True(d.Version > v); // a row rename does
        Assert.Contains(d.Rows, r => r.Title == "Renamed");

        v = d.Version;
        c.H.Main.UndoCommand.Execute(null);
        Assert.True(d.Version > v); // and so does undoing it
        Assert.Contains(d.Rows, r => r.Title == "Task");
    }
    [Fact]
    public void Rows_ArePaged_LoadMoreShowsTheNextPage()
    {
        using var c = new Ctx();
        c.H.Main.Editor.Group("rows", () =>
        {
            for (var i = 0; i < DatabaseViewModel.RowPageSize + 30; i++) c.Db.CreateRow(c.H.Main.Editor, c.DbId, $"Row {i}");
        });
        Assert.Equal(DatabaseViewModel.RowPageSize + 30, c.D.RowCount);
        Assert.Equal(DatabaseViewModel.RowPageSize, c.D.Visible(c.D.Rows).Count);
        Assert.Equal(30, c.D.HiddenCount(c.D.Rows));

        var v = c.D.Version;
        c.D.LoadMoreRows();
        Assert.True(c.D.Version > v);
        Assert.Equal(DatabaseViewModel.RowPageSize + 30, c.D.Visible(c.D.Rows).Count);
        Assert.Equal(0, c.D.HiddenCount(c.D.Rows));

        c.D.Search = "Row 1"; // a new search starts from the first page again
        Assert.Equal(DatabaseViewModel.RowPageSize, c.D.RowLimit);
    }
    [Fact]
    public void Relations_AndRollups_FromTheUi()
    {
        using var c = new Ctx();
        var projects = c.Db.CreateDatabase(c.H.Main.Editor, null, c.H.Main.Workspace.Blocks.KeyAtEnd(null), "Projects").DatabaseId;
        var p1 = c.Db.CreateRow(c.H.Main.Editor, projects, "Skalda");
        c.Db.CreateRow(c.H.Main.Editor, projects, "Site");
        Assert.Null(c.D.AddProperty(PropertyTypes.Rollup)); // needs a relation first
        var rel = c.D.AddRelation(projects, twoWay: true, "Project")!;
        c.D.AddRow(title: "Task");

        var cell = c.Row("Task").Cell(rel);
        Assert.Equal(["Skalda", "Site"], c.D.Cells.RelationCandidates(cell).Select(x => x.Title));
        c.D.Cells.ToggleRelation(cell, p1);
        Assert.Equal(["Skalda"], c.Row("Task").Cell(rel).Related.Select(x => x.Title));

        var roll = c.D.AddProperty(PropertyTypes.Rollup, "Count")!;
        Assert.Equal("1", c.Row("Task").Cell(roll).Text);
        Assert.False(c.Row("Task").Cell(roll).IsEditable);
    }

    [Fact]
    public void RowPage_ShowsAndEditsProperties()
    {
        using var c = new Ctx();
        var pts = c.D.AddProperty(PropertyTypes.Number, "Points")!;
        var id = c.D.AddRow(title: "Row")!;
        c.H.Main.OpenPage(id);
        var tab = c.H.Main.SelectedTab!;
        Assert.True(tab.IsRow);
        var cell = Assert.Single(tab.RowProperties);
        Assert.Equal("Points", cell.Property.Name);
        tab.CellEditor.SetText(cell, "5");
        Assert.Equal("5", tab.RowProperties.Single().Text);
        Assert.Contains(tab.Breadcrumbs, b => b.Title == "Tasks");
        tab.AddRowPropertyCommand.Execute(null);
        Assert.Equal(2, tab.RowProperties.Count);
        Assert.Equal(pts, tab.RowProperties[0].Property.Id);
    }

    [Fact]
    public void InlineDatabase_AndLinkedView_AreEmbeddedInPages()
    {
        using var h = new Harness();
        h.Main.CreatePage();
        var e = h.Main.SelectedTab!.Editor;
        BlockFocusRequest? f = null;
        e.FocusRequested += (_, r) => f = r;
        e.FocusEnd();
        e.ApplyKind(e.Find(f!.BlockId)!, BlockCatalog.DatabaseInline);
        var block = Assert.Single(e.Blocks);
        Assert.True(block.IsInlineDatabase);
        Assert.False(block.IsLink);
        block.Database!.AddRow(title: "Inline row");
        Assert.Equal(["Inline row"], e.Blocks[0].Database!.Rows.Select(r => r.Title));
        block.Database.SetTitle("Inline DB");
        Assert.Equal("Inline DB", e.Blocks[0].Database!.Title);

        // a linked view of it: separate views, same rows
        e.FocusEnd();
        e.ApplyKind(e.Find(f.BlockId)!, Skalda.Core.Model.BlockTypes.LinkedView);
        var linked = e.Blocks.Single(b => b.Type == Skalda.Core.Model.BlockTypes.LinkedView);
        Assert.True(linked.Database!.IsLinked);
        Assert.Equal(["Inline row"], linked.Database.Rows.Select(r => r.Title));
        linked.Database.AddView(ViewTypes.Board);
        Assert.Equal(2, linked.Database.Views.Count);
        Assert.Single(e.Blocks[0].Database!.Views);
    }

    [Fact]
    public void LockedDatabasePage_IsReadOnly()
    {
        using var c = new Ctx();
        c.H.Main.SelectedTab!.ToggleLockCommand.Execute(null);
        Assert.True(c.D.IsReadOnly);
        Assert.Null(c.D.AddRow(title: "x"));
        Assert.Null(c.D.AddProperty(PropertyTypes.Text));
        Assert.Empty(c.D.Rows);
    }

    [Theory]
    [InlineData(1234.5, "number", "1234.5")]
    [InlineData(1234.5, "number_with_commas", "1,234.5")]
    [InlineData(0.256, "percent", "25.6%")]
    [InlineData(-5, "euro", "-€5.00")]
    [InlineData(1500, "yen", "¥1,500")]
    public void NumberFormats(double n, string format, string expected) => Assert.Equal(expected, DisplayFormat.Number(n, format));

    [Fact]
    public void WinNet03_ReadOnlyDatabaseRejectsSchemaViewsCellsAndDeletes()
    {
        using var c = new Ctx();
        var prop = c.D.AddProperty(PropertyTypes.Text, "Original")!;
        var row = c.D.AddRow(title: "Row")!;
        var view = c.Db.GetViews(c.DbId).Single();
        c.H.Main.SelectedTab!.IsRemoteReadOnly = true;
        c.D.RenameProperty(prop, "Changed");
        c.D.RenameView(view.Id, "Changed");
        c.D.AddFilter(prop);
        Assert.False(c.D.Cells.SetText(c.Cell("Row", "Original"), "changed"));
        c.D.DeleteRows([row]);
        c.H.Main.SelectedTab.DeleteCommand.Execute(null);
        Assert.Equal("Original", c.Db.GetProperty(prop)!.Name);
        Assert.Equal(view, Assert.Single(c.Db.GetViews(c.DbId)));
        Assert.Equal(row, Assert.Single(c.Db.GetRows(c.DbId)).PageId);
        Assert.Null(c.Db.GetValueJson(row, prop));
    }
}
