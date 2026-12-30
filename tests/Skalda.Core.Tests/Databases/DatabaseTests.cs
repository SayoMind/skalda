using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.Databases;

public class DatabaseTests
{
    [Fact]
    public void CreateDatabase_HasTitlePropertyAndTableView_RowsKeepManualOrder()
    {
        using var f = new DbFixture();
        var props = f.Db.GetProperties(f.Tasks.DatabaseId);
        Assert.Equal(["Name", "Status", "Tags", "Priority", "Points", "Done", "Due", "Notes"], props.Select(p => p.Name));
        Assert.Equal(PropertyTypes.Title, props[0].Type);
        Assert.Equal(ViewTypes.Table, Assert.Single(f.Db.GetViews(f.Tasks.DatabaseId)).Type);
        Assert.Equal(f.Page, f.T.Ws.Blocks.Get(f.Tasks.DatabaseId)!.PageId);

        var a = f.Row("A", points: 3);
        var c = f.Row("C");
        f.Db.CreateRow(f.T.Editor, f.Tasks.DatabaseId, "B", afterRowId: a);

        Assert.Equal(["A", "B", "C"], f.Titles());
        Assert.Equal(f.Tasks.DatabaseId, f.Db.GetDatabaseOfRow(c));
        Assert.Equal(Value.OfNumber(3), f.Db.GetValue(a, f.Points));
        Assert.Equal(Value.OfText("A"), f.Db.GetValue(a, f.Tasks.TitlePropertyId));
        Assert.Equal(Value.OfBool(false), f.Db.GetValue(c, f.Done));
    }

    [Fact]
    public void Values_AllStoredTypes_ReadBackAsValues()
    {
        using var f = new DbFixture();
        var r = f.Row("Task", "High", 5, true, "2027-01-20", ["ui", "docs"], "In progress", "hello **world**");
        var url = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Link", PropertyTypes.Url);
        var files = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Files", PropertyTypes.Files);
        f.Db.SetValue(f.T.Editor, r, url, Cells.String("https://example.org"));
        f.Db.SetValue(f.T.Editor, r, files, Cells.Files(("a.png", "asset:00")));

        var row = Assert.Single(f.Query().Rows);
        Assert.Equal(Value.OfText("High"), row[f.Priority]);
        Assert.Equal(Value.OfNumber(5), row[f.Points]);
        Assert.Equal(Value.OfBool(true), row[f.Done]);
        Assert.Equal(new DateValue(new DateTime(2027, 1, 20)), row[f.Due]);
        Assert.Equal(Value.OfList([Value.OfText("ui"), Value.OfText("docs")]), row[f.Tags]);
        Assert.Equal(Value.OfText("In progress"), row[f.Status]);
        Assert.Equal(Value.OfText("hello **world**"), row[f.Notes]);
        Assert.Equal(Value.OfText("https://example.org"), row[url]);
        Assert.Equal(Value.OfList([Value.OfText("a.png")]), row[files]);
    }

    [Fact]
    public void SetValue_Validates()
    {
        using var f = new DbFixture();
        var r = f.Row("R");
        var otherPage = f.T.Page("Not a row");
        var created = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Created", PropertyTypes.CreatedTime);

        Assert.Throws<ArgumentException>(() => f.Db.SetValue(f.T.Editor, r, f.Priority, Cells.Option("nope")));
        Assert.Throws<ArgumentException>(() => f.Db.SetValue(f.T.Editor, r, f.Points, Cells.String("x")));
        Assert.Throws<ArgumentException>(() => f.Db.SetValue(f.T.Editor, r, f.Due, new JsonObject { ["start"] = "garbage" }));
        Assert.Throws<InvalidOperationException>(() => f.Db.SetValue(f.T.Editor, r, created, Cells.String("x")));
        Assert.Throws<InvalidOperationException>(() => f.Db.SetValue(f.T.Editor, otherPage, f.Points, Cells.Number(1)));
    }

    [Fact]
    public void Title_IsThePageTitle()
    {
        using var f = new DbFixture();
        var r = f.Row("Old");
        f.Db.SetValue(f.T.Editor, r, f.Tasks.TitlePropertyId, Cells.String("New"));
        Assert.Equal("New", f.T.Ws.Blocks.GetTitle(r));
        Assert.Single(f.T.Ws.Search.Search("new"));
    }

    [Fact]
    public void Undo_RestoresValuesRowsAndProperties()
    {
        using var f = new DbFixture();
        var r = f.Row("R", points: 1);
        f.Db.SetValue(f.T.Editor, r, f.Points, Cells.Number(2));
        f.T.Editor.Undo();
        Assert.Equal(Value.OfNumber(1), f.Db.GetValue(r, f.Points));

        f.Db.RemoveProperty(f.T.Editor, f.Points);
        Assert.Null(f.Db.GetProperty(f.Points));
        f.T.Editor.Undo();
        Assert.Equal(Value.OfNumber(1), f.Db.GetValue(r, f.Points));

        f.T.Editor.Undo(); // the SetValue's redo was discarded; this undoes the row creation
        Assert.Empty(f.Query().Rows);
        Assert.Throws<InvalidOperationException>(() => f.Db.RemoveProperty(f.T.Editor, f.Tasks.TitlePropertyId));
    }

    [Fact]
    public void Timestamps_CreatedAndLastEdited()
    {
        using var f = new DbFixture();
        var created = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Created", PropertyTypes.CreatedTime);
        var edited = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Edited", PropertyTypes.LastEditedTime);
        var r = f.Row("R");
        f.T.Clock.Advance(TimeSpan.FromHours(2));
        f.Db.SetValue(f.T.Editor, r, f.Points, Cells.Number(1));

        Assert.Equal(new DateValue(new DateTime(2027, 1, 15, 8, 0, 0), null, true), f.Db.GetValue(r, created));
        Assert.Equal(new DateValue(new DateTime(2027, 1, 15, 10, 0, 0), null, true), f.Db.GetValue(r, edited));
    }

    [Fact]
    public void TrashedRows_AreExcluded_DeletingDatabaseHidesIt_PurgeCascades()
    {
        using var f = new DbFixture();
        var a = f.Row("A");
        f.Row("B");
        f.T.Editor.Commit(new DeleteBlock(a));
        Assert.Equal(["B"], f.Titles());

        f.T.Editor.Commit(new DeleteBlock(f.Tasks.DatabaseId));
        Assert.Throws<InvalidOperationException>(() => f.Query());
        f.T.Editor.Undo();
        Assert.Equal(["B"], f.Titles());

        f.T.Editor.Commit(new DeleteBlock(f.Tasks.DatabaseId));
        f.T.Ws.Trash.Empty();
        var c = f.T.Ws.Vault.Connection;
        foreach (var table in new[] { "db_properties", "db_values", "db_views", "db_templates" })
            Assert.Equal(0L, c.Scalar($"SELECT COUNT(*) FROM {table}"));
    }

    [Fact]
    public void UndoOfRemovedDatabase_RestoresSchemaAndValues()
    {
        using var f = new DbFixture();
        var r = f.Row("R", points: 7);
        f.T.Editor.Commit(new RemoveBlock(f.Tasks.DatabaseId));
        Assert.Equal(0L, f.T.Ws.Vault.Connection.Scalar("SELECT COUNT(*) FROM db_properties"));
        f.T.Editor.Undo();
        Assert.Equal(Value.OfNumber(7), f.Db.GetValue(r, f.Points));
        Assert.Single(f.Db.GetViews(f.Tasks.DatabaseId));
    }

    // ------------------------------------------------------------ filters, sorts, groups, calcs

    [Fact]
    public void Filters_AllCommonOperators()
    {
        using var f = new DbFixture();
        f.Row("Write docs", "Low", 1, tags: ["docs"], due: "2027-01-10", notes: "README");
        f.Row("Build UI", "High", 8, done: true, tags: ["ui", "core"], due: "2027-01-15");
        f.Row("Fix bug", "Medium", 3, tags: ["core"], due: "2027-01-18");
        f.Row("Someday");

        ViewConfig W(JsonNode filter) => new() { Filter = filter };
        Assert.Equal(["Build UI"], f.Titles(W(Filters.Where(f.Tasks.TitlePropertyId, FilterOps.Contains, "ui"))));
        Assert.Equal(["Build UI", "Fix bug"], f.Titles(W(Filters.Where(f.Points, FilterOps.GreaterThan, 2))));
        Assert.Equal(["Fix bug"], f.Titles(W(Filters.Where(f.Priority, FilterOps.Equals_, "medium"))));
        Assert.Equal(["Build UI", "Fix bug"], f.Titles(W(Filters.Where(f.Tags, FilterOps.Contains, "core"))));
        Assert.Equal(["Build UI"], f.Titles(W(Filters.Where(f.Done, FilterOps.Equals_, true))));
        Assert.Equal(["Someday"], f.Titles(W(Filters.Where(f.Due, FilterOps.IsEmpty))));
        Assert.Equal(["Build UI"], f.Titles(W(Filters.Where(f.Due, FilterOps.Equals_, "today"))));
        Assert.Equal(["Write docs"], f.Titles(W(Filters.Where(f.Due, FilterOps.Before, "today"))));
        Assert.Equal(["Build UI", "Fix bug"], f.Titles(W(Filters.Where(f.Due, FilterOps.IsWithin, "next_week"))));
        Assert.Equal(["Write docs"], f.Titles(W(Filters.Where(f.Notes, FilterOps.StartsWith, "read"))));
        Assert.Equal(["Write docs", "Someday"], f.Titles(W(Filters.Where(f.Tags, FilterOps.DoesNotContain, "core"))));

        var nested = Filters.Or(
            Filters.And(Filters.Where(f.Tags, FilterOps.Contains, "core"), Filters.Where(f.Done, FilterOps.Equals_, false)),
            Filters.Where(f.Priority, FilterOps.Equals_, "Low"));
        Assert.Equal(["Write docs", "Fix bug"], f.Titles(W(nested)));

        Assert.Equal(4, f.Titles(W(Filters.Where("deleted-prop", FilterOps.Equals_, "x"))).Count);
    }

    [Fact]
    public void Sorts_EmptyLast_OptionOrder_StableFallback()
    {
        using var f = new DbFixture();
        f.Row("a", "Low", 2);
        f.Row("b", "High");
        f.Row("c", null, 5);
        f.Row("d", "High", 2);

        var byPoints = new ViewConfig { Sorts = [new SortSpec(f.Points, SortSpec.Descending)] };
        Assert.Equal(["c", "a", "d", "b"], f.Titles(byPoints));

        var byPriority = new ViewConfig { Sorts = [new SortSpec(f.Priority)] };
        Assert.Equal(["b", "d", "a", "c"], f.Titles(byPriority));

        var multi = new ViewConfig { Sorts = [new SortSpec(f.Points), new SortSpec(f.Tasks.TitlePropertyId, SortSpec.Descending)] };
        Assert.Equal(["d", "a", "c", "b"], f.Titles(multi));
    }

    [Fact]
    public void Grouping_BySelectMultiCheckboxAndDate()
    {
        using var f = new DbFixture();
        f.Row("a", "High", tags: ["ui", "core"], due: "2027-01-03", done: true);
        f.Row("b", "High", due: "2027-02-10");
        f.Row("c", null, tags: ["core"], due: "2027-01-28");

        var bySelect = f.Query(new ViewConfig { Group = new GroupSpec { Property = f.Priority } }).Groups!;
        Assert.Equal(["No Priority", "High", "Medium", "Low"], bySelect.Select(g => g.Label));
        Assert.Equal([1, 2, 0, 0], bySelect.Select(g => g.Rows.Count));

        var hide = f.Query(new ViewConfig { Group = new GroupSpec { Property = f.Priority, HideEmpty = true } }).Groups!;
        Assert.Equal(["No Priority", "High"], hide.Select(g => g.Label));

        var byTags = f.Query(new ViewConfig { Group = new GroupSpec { Property = f.Tags, HideEmpty = true } }).Groups!;
        Assert.Equal(["No Tags", "ui", "core"], byTags.Select(g => g.Label));
        Assert.Equal(["a", "c"], byTags.Single(g => g.Label == "core").Rows.Select(r => r.Title));

        var byDone = f.Query(new ViewConfig { Group = new GroupSpec { Property = f.Done } }).Groups!;
        Assert.Equal([("false", 2), ("true", 1)], byDone.Select(g => (g.Key, g.Rows.Count)));

        var byMonth = f.Query(new ViewConfig { Group = new GroupSpec { Property = f.Due } }).Groups!;
        Assert.Equal(["January 2027", "February 2027"], byMonth.Select(g => g.Label));
        Assert.Equal(2, byMonth[0].Rows.Count);

        var high = f.Opt(f.Priority, "High");
        var ordered = f.Query(new ViewConfig
        {
            Group = new GroupSpec { Property = f.Priority, Order = [f.Opt(f.Priority, "Low"), high], Hidden = [""] },
        }).Groups!;
        Assert.Equal(["Low", "High", "Medium"], ordered.Select(g => g.Label));
    }

    [Fact]
    public void Calculations_PerViewAndPerGroup()
    {
        using var f = new DbFixture();
        f.Row("a", "High", 2, done: true);
        f.Row("b", "High", 4);
        f.Row("c", "Low");

        var cfg = new ViewConfig
        {
            Calcs = { [f.Points] = Aggregates.Sum, [f.Done] = Aggregates.PercentChecked, [f.Priority] = Aggregates.CountEmpty },
            Group = new GroupSpec { Property = f.Priority, HideEmpty = true },
        };
        var res = f.Query(cfg);
        Assert.Equal(Value.OfNumber(6), res.Calculations[f.Points]);
        Assert.Equal(Value.OfNumber(1.0 / 3), res.Calculations[f.Done]);
        Assert.Equal(Value.OfNumber(0), res.Calculations[f.Priority]);
        Assert.Equal(Value.OfNumber(6), res.Groups!.Single(g => g.Label == "High").Calculations[f.Points]);
    }

    [Fact]
    public void Search_AndCalendarWindow()
    {
        using var f = new DbFixture();
        f.Row("Alpha", due: "2027-01-05", notes: "contains needle");
        f.Row("Beta", due: "2027-02-05");
        f.Row("Gamma");

        Assert.Equal(["Alpha"], f.Titles(null, new QueryOptions(Search: "NEEDLE")));
        var cal = new ViewConfig { DateProperty = f.Due };
        Assert.Equal(["Alpha"], f.Titles(cal, new QueryOptions(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31))));
    }

    // ------------------------------------------------------------ relations and rollups

    [Fact]
    public void TwoWayRelation_StaysInSync_AndUndoRevertsBothSides()
    {
        using var f = new DbFixture();
        var projects = f.Db.CreateDatabase(f.T.Editor, null, "W", "Projects");
        var (rel, back) = f.Db.AddRelation(f.T.Editor, f.Tasks.DatabaseId, "Project", projects.DatabaseId, twoWay: true, backName: "Tasks");
        Assert.NotNull(back);
        var p1 = f.Db.CreateRow(f.T.Editor, projects.DatabaseId, "Skalda");
        var p2 = f.Db.CreateRow(f.T.Editor, projects.DatabaseId, "Other");
        var t1 = f.Row("t1");
        var t2 = f.Row("t2");

        f.Db.SetValue(f.T.Editor, t1, rel, Cells.Relation(p1));
        f.Db.SetValue(f.T.Editor, t2, rel, Cells.Relation(p1, p2));
        Assert.Equal(["t1", "t2"], ((ListValue)f.Db.GetValue(p1, back!)).Items.Select(v => v.ToPlainString()));

        f.Db.SetValue(f.T.Editor, t2, rel, Cells.Relation(p2));
        Assert.Equal(["t1"], ((ListValue)f.Db.GetValue(p1, back!)).Items.Select(v => v.ToPlainString()));
        f.T.Editor.Undo();
        Assert.Equal(2, ((ListValue)f.Db.GetValue(p1, back!)).Items.Length);

        // editing the back side updates the forward side too
        f.Db.SetValue(f.T.Editor, p2, back!, null);
        Assert.Equal(["Skalda"], ((ListValue)f.Db.GetValue(t2, rel)).Items.Select(v => v.ToPlainString()));

        Assert.Throws<ArgumentException>(() => f.Db.SetValue(f.T.Editor, t1, rel, Cells.Relation(t2))); // not a project row

        f.Db.RemoveProperty(f.T.Editor, rel);
        Assert.Null(f.Db.GetProperty(back!)!.Relation!.SyncedPropertyId);
    }

    [Fact]
    public void Rollups_AggregateRelatedRows_IgnoringTrashedOnes()
    {
        using var f = new DbFixture();
        var projects = f.Db.CreateDatabase(f.T.Editor, null, "W", "Projects");
        var (_, back) = f.Db.AddRelation(f.T.Editor, f.Tasks.DatabaseId, "Project", projects.DatabaseId, twoWay: true);
        var total = f.Db.AddProperty(f.T.Editor, projects.DatabaseId, "Total", PropertyTypes.Rollup, PropertyConfig.Rollup(back!, f.Points, Aggregates.Sum));
        var count = f.Db.AddProperty(f.T.Editor, projects.DatabaseId, "Count", PropertyTypes.Rollup, PropertyConfig.Rollup(back!, f.Points, Aggregates.CountAll));
        var names = f.Db.AddProperty(f.T.Editor, projects.DatabaseId, "Tags", PropertyTypes.Rollup, PropertyConfig.Rollup(back!, f.Tags, Aggregates.ShowUnique));
        var p = f.Db.CreateRow(f.T.Editor, projects.DatabaseId, "Skalda");
        var a = f.Row("a", points: 3, tags: ["ui", "core"]);
        var b = f.Row("b", points: 5, tags: ["core"]);
        f.Db.SetValue(f.T.Editor, p, back!, Cells.Relation(a, b));

        Assert.Equal(Value.OfNumber(8), f.Db.GetValue(p, total));
        Assert.Equal(Value.OfNumber(2), f.Db.GetValue(p, count));
        Assert.Equal(Value.OfList([Value.OfText("ui"), Value.OfText("core")]), f.Db.GetValue(p, names));

        f.T.Editor.Commit(new DeleteBlock(b));
        Assert.Equal(Value.OfNumber(3), f.Db.GetValue(p, total));

        // rollups can be filtered and sorted like any value
        var res = f.Db.Query(projects.DatabaseId, new ViewConfig { Filter = Filters.Where(total, FilterOps.GreaterThan, 2) });
        Assert.Single(res.Rows);
    }

    [Fact]
    public void CircularRollups_YieldErrors_NotStackOverflow()
    {
        using var f = new DbFixture();
        var (rel, back) = f.Db.AddRelation(f.T.Editor, f.Tasks.DatabaseId, "Peer", f.Tasks.DatabaseId, twoWay: true, backName: "Peer of");
        var r1 = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "R1", PropertyTypes.Rollup, PropertyConfig.Rollup(rel, "placeholder", Aggregates.Sum));
        var r2 = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "R2", PropertyTypes.Rollup, PropertyConfig.Rollup(back!, r1, Aggregates.Sum));
        f.Db.UpdatePropertyConfig(f.T.Editor, r1, PropertyConfig.Rollup(rel, r2, Aggregates.Sum));
        var a = f.Row("a");
        var b = f.Row("b");
        f.Db.SetValue(f.T.Editor, a, rel, Cells.Relation(b));
        f.Db.SetValue(f.T.Editor, b, rel, Cells.Relation(a));

        Assert.IsType<ErrorValue>(f.Db.GetValue(a, r1));
        _ = f.Query(); // whole table evaluates without throwing
    }

    [Fact]
    public void Formulas_UseThePluggedEngine_WithPropAccessAndErrors()
    {
        using var f = new DbFixture();
        f.Db.FormulaEngine = new DoublingEngine();
        var formula = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Double", PropertyTypes.Formula, PropertyConfig.Formula("Points"));
        var broken = f.Db.AddProperty(f.T.Editor, f.Tasks.DatabaseId, "Broken", PropertyTypes.Formula, PropertyConfig.Formula("Missing"));
        var r = f.Row("r", points: 21);

        Assert.Equal(Value.OfNumber(42), f.Db.GetValue(r, formula));
        Assert.IsType<ErrorValue>(f.Db.GetValue(r, broken));
        Assert.Single(f.Query(new ViewConfig { Filter = Filters.Where(formula, FilterOps.Equals_, 42) }).Rows);

        f.Db.FormulaEngine = null;
        Assert.Equal(Value.Null, f.Db.GetValue(r, formula));
    }

    private sealed class DoublingEngine : IFormulaEngine
    {
        public Value Evaluate(string expression, FormulaContext context) =>
            context.Prop(expression) is NumberValue n ? Value.OfNumber(n.Number * 2) : Value.Null;
    }

    // ------------------------------------------------------------ schema changes

    [Fact]
    public void ChangePropertyType_ConvertsValues_AndUndoRestores()
    {
        using var f = new DbFixture();
        var a = f.Row("a", notes: "Red");
        var b = f.Row("b", notes: "Blue");
        var c = f.Row("c", notes: "red");

        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.Select);
        var p = f.Db.GetProperty(f.Notes)!;
        Assert.Equal(["Red", "Blue"], p.Options.Select(o => o.Name));
        Assert.Equal(Value.OfText("Red"), f.Db.GetValue(c, f.Notes));

        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.MultiSelect);
        Assert.Equal(Value.OfList([Value.OfText("Blue")]), f.Db.GetValue(b, f.Notes));

        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.Status);
        Assert.All(f.Db.GetProperty(f.Notes)!.Options, o => Assert.NotNull(o.Group));

        f.T.Editor.Undo();
        f.T.Editor.Undo();
        f.T.Editor.Undo();
        Assert.Equal(PropertyTypes.Text, f.Db.GetProperty(f.Notes)!.Type);
        Assert.Equal(Value.OfText("Red"), f.Db.GetValue(a, f.Notes));
    }

    [Fact]
    public void ChangePropertyType_TextNumberCheckboxDate()
    {
        using var f = new DbFixture();
        var a = f.Row("a", notes: "1,250.5 kg");
        var b = f.Row("b", notes: "yes");
        var c = f.Row("c", notes: "2027-03-04");

        Assert.Equal(2, f.Db.CountClearedValues(f.Notes, PropertyTypes.Number));
        foreach (var culture in new[] { "ru-RU", "en-US" })
        {
            Assert.True(DatabaseService.TryParseFlexibleNumber("1,234", new System.Globalization.CultureInfo(culture), out var value));
            Assert.Equal(1.234, value);
        }
        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.Number);
        Assert.Equal(Value.OfNumber(1250.5), f.Db.GetValue(a, f.Notes));
        Assert.Equal(Value.Null, f.Db.GetValue(b, f.Notes));
        f.T.Editor.Undo();

        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.Checkbox);
        Assert.Equal(Value.OfBool(true), f.Db.GetValue(b, f.Notes));
        Assert.Equal(Value.OfBool(false), f.Db.GetValue(a, f.Notes));
        f.T.Editor.Undo();

        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.Date);
        Assert.Equal(new DateValue(new DateTime(2027, 3, 4)), f.Db.GetValue(c, f.Notes));

        f.Db.ChangePropertyType(f.T.Editor, f.Notes, PropertyTypes.Text);
        Assert.Equal(Value.OfText("2027-03-04"), f.Db.GetValue(c, f.Notes));
        Assert.Throws<InvalidOperationException>(() => f.Db.ChangePropertyType(f.T.Editor, f.Tasks.TitlePropertyId, PropertyTypes.Text));
    }

    [Fact]
    public void Options_AddReuseAndRemoveClearsRows()
    {
        using var f = new DbFixture();
        var id = f.Db.AddOption(f.T.Editor, f.Priority, "Urgent", "red");
        Assert.Equal(id, f.Db.AddOption(f.T.Editor, f.Priority, "urgent"));
        var a = f.Row("a", "Urgent", tags: ["ui", "docs"]);

        f.Db.RemoveOption(f.T.Editor, f.Priority, id);
        f.Db.RemoveOption(f.T.Editor, f.Tags, f.Opt(f.Tags, "ui"));
        Assert.Equal(Value.Null, f.Db.GetValue(a, f.Priority));
        Assert.Equal(Value.OfList([Value.OfText("docs")]), f.Db.GetValue(a, f.Tags));
        Assert.Null(f.Db.GetProperty(f.Priority)!.FindOption("Urgent"));

        var statusOpt = f.Db.AddOption(f.T.Editor, f.Status, "Blocked", statusGroup: "in_progress");
        Assert.Equal("in_progress", f.Db.GetProperty(f.Status)!.Options.Single(o => o.Id == statusOpt).Group);
    }

    // ------------------------------------------------------------ views and templates

    [Fact]
    public void Views_DefaultsPerType_LinkedViews_LastViewProtected()
    {
        using var f = new DbFixture();
        var board = f.Db.AddView(f.T.Editor, f.Tasks.DatabaseId, "Board", ViewTypes.Board);
        Assert.Equal(f.Status, f.Db.GetView(board)!.Config.Group!.Property);

        f.Db.ChangeViewType(f.T.Editor, f.Tasks.ViewId, ViewTypes.Calendar);
        Assert.Equal(f.Due, f.Db.GetView(f.Tasks.ViewId)!.Config.DateProperty);
        Assert.Equal(["Table", "Board"], f.Db.GetViews(f.Tasks.DatabaseId).Select(v => v.Name));

        var (block, linkedView) = f.Db.CreateLinkedView(f.T.Editor, f.Page, f.T.Ws.Blocks.KeyAtEnd(f.Page), f.Tasks.DatabaseId, ViewTypes.Gallery);
        Assert.Equal(BlockTypes.LinkedView, f.T.Ws.Blocks.Get(block)!.Type);
        Assert.Equal(linkedView, Assert.Single(f.Db.GetViewsOwnedBy(block)).Id);
        Assert.Equal(2, f.Db.GetViews(f.Tasks.DatabaseId).Count); // linked views are separate
        Assert.Throws<InvalidOperationException>(() => f.Db.RemoveView(f.T.Editor, linkedView));

        f.Db.RemoveView(f.T.Editor, board);
        Assert.Throws<InvalidOperationException>(() => f.Db.RemoveView(f.T.Editor, f.Tasks.ViewId));
        f.T.Editor.Undo();
        Assert.Equal(2, f.Db.GetViews(f.Tasks.DatabaseId).Count);
    }

    [Fact]
    public void ViewQuery_UsesStoredConfig_AndLayoutAppendsNewProperties()
    {
        using var f = new DbFixture();
        f.Row("a", points: 1);
        f.Row("b", points: 9);
        var cfg = new ViewConfig
        {
            Sorts = [new SortSpec(f.Points, SortSpec.Descending)],
            Properties = [new ViewProperty(f.Points, true, 120), new ViewProperty(f.Notes, false)],
        };
        f.Db.UpdateViewConfig(f.T.Editor, f.Tasks.ViewId, cfg);

        Assert.Equal(["b", "a"], f.Db.Query(f.Tasks.ViewId).Rows.Select(r => r.Title));
        var layout = f.Db.GetView(f.Tasks.ViewId)!.Config.Layout(f.Db.GetProperties(f.Tasks.DatabaseId), ViewTypes.Table);
        Assert.Equal(("Points", true, (double?)120), (layout[0].Property.Name, layout[0].Visible, layout[0].Width));
        Assert.False(layout[1].Visible);
        Assert.Equal(8, layout.Count);
        var gallery = cfg.Layout(f.Db.GetProperties(f.Tasks.DatabaseId), ViewTypes.Gallery);
        Assert.True(gallery.Single(l => l.Property.Type == PropertyTypes.Title).Visible);
        Assert.False(gallery.Single(l => l.Property.Name == "Done").Visible);
    }

    [Fact]
    public void ViewConfig_PreservesUnknownFields()
    {
        var json = """{"sorts":[{"property":"p","direction":"descending"}],"future_option":{"x":1}}""";
        var round = ViewConfig.Parse(ViewConfig.Parse(json).ToJson()).ToJson();
        Assert.Contains("\"future_option\":{\"x\":1}", round);
        Assert.Contains("descending", round);
        Assert.Throws<FormatException>(() => ViewConfig.Parse("{"));
    }

    [Fact]
    public void Templates_DefaultAppliedToNewRows_ExplicitOverrides()
    {
        using var f = new DbFixture();
        var bug = new TemplatePayload
        {
            Title = "Bug: ",
            Icon = "🐞",
            Values = { [f.Priority] = Cells.Option(f.Opt(f.Priority, "High")), [f.Tags] = Cells.Options(f.Opt(f.Tags, "core")) },
            Blocks =
            [
                new TemplateBlock { Type = BlockTypes.Heading2, Content = RichText.Plain("Steps").ToJson() },
                new TemplateBlock { Type = BlockTypes.Toggle, Content = RichText.Plain("Logs").ToJson(),
                    Children = [new TemplateBlock { Content = RichText.Plain("paste here").ToJson() }] },
            ],
        };
        var bugId = f.Db.AddTemplate(f.T.Editor, f.Tasks.DatabaseId, "Bug", bug, isDefault: true);
        var featureId = f.Db.AddTemplate(f.T.Editor, f.Tasks.DatabaseId, "Feature", new TemplatePayload { Title = "Feature" });

        var r = f.Db.CreateRow(f.T.Editor, f.Tasks.DatabaseId, values: new Dictionary<string, JsonNode?> { [f.Priority] = Cells.Option(f.Opt(f.Priority, "Low")) });
        Assert.Equal("Bug: ", f.T.Ws.Blocks.GetTitle(r));
        Assert.Equal("🐞", f.T.Ws.Blocks.GetPageMeta(r)!.Icon);
        Assert.Equal(Value.OfText("Low"), f.Db.GetValue(r, f.Priority));
        Assert.Equal(Value.OfList([Value.OfText("core")]), f.Db.GetValue(r, f.Tags));
        var content = f.T.Ws.Blocks.GetChildren(r);
        Assert.Equal([BlockTypes.Heading2, BlockTypes.Toggle], content.Select(b => b.Type));
        Assert.Equal("paste here", f.T.Ws.Blocks.GetChildren(content[1].Id).Single().Content.PlainText);

        var plain = f.Db.CreateRow(f.T.Editor, f.Tasks.DatabaseId, "No template", useDefaultTemplate: false);
        Assert.Empty(f.T.Ws.Blocks.GetChildren(plain));
        Assert.Equal("Feature", f.T.Ws.Blocks.GetTitle(f.Db.CreateRow(f.T.Editor, f.Tasks.DatabaseId, templateId: featureId)));

        f.Db.SetDefaultTemplate(f.T.Editor, featureId);
        Assert.Equal(featureId, f.Db.GetTemplates(f.Tasks.DatabaseId).Single(t => t.IsDefault).Id);
        f.T.Editor.Undo();
        Assert.Equal(bugId, f.Db.GetTemplates(f.Tasks.DatabaseId).Single(t => t.IsDefault).Id);

        f.T.Editor.Undo(); // undo the "Feature" row
        f.T.Editor.Undo(); // undo the plain row
        f.T.Editor.Undo(); // undo the templated row in one step
        Assert.Null(f.T.Ws.Blocks.Get(r, includeDeleted: true));
    }
}

public class DatabaseUndoTests
{
    [Fact]
    public void UndoOfCreateDatabase_RemovesIt_AndRedoRestores()
    {
        using var t = new TestVault();
        var info = t.Ws.Databases.CreateDatabase(t.Editor, null, "V", "Tasks");
        t.Editor.Undo();
        Assert.Null(t.Ws.Blocks.Get(info.DatabaseId, includeDeleted: true));
        Assert.Equal(0L, t.Ws.Vault.Connection.Scalar("SELECT COUNT(*) FROM db_properties"));
        t.Editor.Redo();
        Assert.Equal("Name", t.Ws.Databases.GetTitleProperty(info.DatabaseId).Name);
    }
}
