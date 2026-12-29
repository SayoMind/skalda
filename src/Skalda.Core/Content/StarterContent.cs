using System.Globalization;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Localization;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.Core.Content;

/// <summary>Collects the blocks of one page (or one container) with keys in order, then commits them in one step.</summary>
internal sealed class BlockList(string parentId)
{
    private readonly List<(string Type, RichText Text, JsonObject? Props, string Id, List<BlockList>? Children)> _items = [];

    public string ParentId { get; } = parentId;

    public string Add(string type, RichText text, JsonObject? props = null, Action<BlockList>? children = null)
    {
        var id = Ids.New();
        List<BlockList>? kids = null;
        if (children is not null)
        {
            var list = new BlockList(id);
            children(list);
            kids = [list];
        }
        _items.Add((type, text, props, id, kids));
        return id;
    }

    public string Text(string type, string text, JsonObject? props = null) => Add(type, RichText.Plain(text), props);
    public string P(string text) => Text(BlockTypes.Paragraph, text);
    public string H1(string text) => Text(BlockTypes.Heading1, text);
    public string H2(string text) => Text(BlockTypes.Heading2, text);
    public string H3(string text) => Text(BlockTypes.Heading3, text);
    public string Todo(string text, bool done = false) => Text(BlockTypes.Todo, text, new JsonObject { ["checked"] = done });
    public string Bullet(string text) => Text(BlockTypes.Bulleted, text);
    public string Numbered(string text) => Text(BlockTypes.Numbered, text);
    public string Quote(string text) => Text(BlockTypes.Quote, text);
    public string Divider() => Add(BlockTypes.Divider, RichText.Empty);
    public string Callout(string text, string icon) => Text(BlockTypes.Callout, text, new JsonObject { ["icon"] = icon });
    public string Code(string code, string language) => Text(BlockTypes.Code, code, new JsonObject { ["language"] = language });

    /// <summary>Turns the list into insert operations (parents before children).</summary>
    public void Build(List<Operation> ops, string? afterKey = null)
    {
        var keys = FractionalIndex.Sequence(afterKey, null, Math.Max(1, _items.Count));
        for (var i = 0; i < _items.Count; i++)
        {
            var it = _items[i];
            ops.Add(new InsertBlock(new Block
            {
                Id = it.Id, Type = it.Type, ParentId = ParentId, SortKey = keys[i],
                Content = it.Text, PropsJson = (it.Props ?? new JsonObject()).ToJsonString(),
            }));
            if (it.Children is not null) foreach (var c in it.Children) c.Build(ops);
        }
    }
}

/// <summary>Creates databases with a ready view (table, board, calendar…) and the properties that view needs.</summary>
public static class DatabaseKit
{
    /// <summary>
    /// A new database whose first view is <paramref name="viewType"/>. Board views get a Status property to group by;
    /// calendar and timeline views get a Date property (timeline also an End date). One undo step.
    /// </summary>
    public static DatabaseInfo Create(Workspace ws, Editor editor, string? parentId, string sortKey, string title, string viewType,
        bool inline = false, string? icon = null)
    {
        if (!ViewTypes.All.Contains(viewType)) throw new ArgumentException($"Unknown view type '{viewType}'.", nameof(viewType));
        return editor.Group("Create database", () =>
        {
            var db = ws.Databases;
            var info = db.CreateDatabase(editor, parentId, sortKey, title, inline);
            if (icon is not null)
                editor.Commit([new SetPageMeta(info.DatabaseId, (ws.Blocks.GetPageMeta(info.DatabaseId) ?? PageMeta.Default) with { Icon = icon })], "Icon");
            ConfigureFirstView(ws, editor, info, viewType);
            return info;
        });
    }

    public static string ViewName(string viewType) => L.T("db.view." + viewType);

    /// <summary>
    /// Turns an empty page into a full-page database whose first view is <paramref name="viewType"/> (like choosing "Table" on a
    /// new Notion page). The page keeps its id, title, icon and place in the tree. One undo step.
    /// </summary>
    public static DatabaseInfo Convert(Workspace ws, Editor editor, string pageId, string viewType)
    {
        if (!ViewTypes.All.Contains(viewType)) throw new ArgumentException($"Unknown view type '{viewType}'.", nameof(viewType));
        var page = ws.Blocks.Get(pageId) ?? throw new InvalidOperationException("The page does not exist.");
        if (page.Type != BlockTypes.Page) throw new InvalidOperationException("Only a page can become a database.");
        if (ws.Blocks.GetChildren(pageId).Any(b => !b.IsPageLike && !(b.Type == BlockTypes.Paragraph && b.Content.IsEmpty)))
            throw new InvalidOperationException("The page is not empty.");
        return editor.Group("Create database", () =>
        {
            var ops = new List<Operation>();
            foreach (var empty in ws.Blocks.GetChildren(pageId).Where(b => !b.IsPageLike)) ops.Add(new RemoveBlock(empty.Id));
            var title = new DbProperty(Ids.New(), pageId, Localization.L.T("id.name"), PropertyTypes.Title, "{}", "V");
            var view = new DbView(Ids.New(), pageId, null, ViewName(ViewTypes.Table), ViewTypes.Table, new ViewConfig().ToJson(), "V");
            ops.Add(new UpdateBlock(pageId, PropsJson: new JsonObject { ["inline"] = false }.ToJsonString(), Type: BlockTypes.Database));
            ops.Add(new AddProperty(title));
            ops.Add(new AddView(view));
            editor.Commit(ops, "Create database");
            var info = new DatabaseInfo(pageId, title.Id, view.Id);
            ConfigureFirstView(ws, editor, info, viewType);
            return info;
        });
    }

    /// <summary>Adds what the view needs (status to group by, dates) and switches the first view to that type.</summary>
    private static void ConfigureFirstView(Workspace ws, Editor editor, DatabaseInfo info, string viewType)
    {
        var db = ws.Databases;
        switch (viewType)
        {
            case ViewTypes.Board:
                db.AddProperty(editor, info.DatabaseId, L.T("kit.status"), PropertyTypes.Status, PropertyConfig.Status());
                break;
            case ViewTypes.Calendar:
                db.AddProperty(editor, info.DatabaseId, L.T("kit.date"), PropertyTypes.Date);
                break;
            case ViewTypes.Timeline:
            {
                var start = db.AddProperty(editor, info.DatabaseId, L.T("kit.start"), PropertyTypes.Date);
                var end = db.AddProperty(editor, info.DatabaseId, L.T("kit.end"), PropertyTypes.Date);
                var cfg = db.GetView(info.ViewId)!.Config;
                cfg.DateProperty = start;
                cfg.EndDateProperty = end;
                db.UpdateViewConfig(editor, info.ViewId, cfg);
                break;
            }
        }
        if (viewType != ViewTypes.Table) db.ChangeViewType(editor, info.ViewId, viewType);
        db.RenameView(editor, info.ViewId, ViewName(viewType));
    }

    internal static string OptionId(Workspace ws, string propertyId, int index) => ws.Databases.GetProperty(propertyId)!.Options[index].Id;

    internal static JsonObject Date(DateTime d, DateTime? end = null) => new()
    {
        ["start"] = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["end"] = end?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
    };
}

/// <summary>A ready-made page in the template gallery.</summary>
public sealed record StarterTemplate(string Id, string Icon)
{
    public string Name => L.T("tpl." + Id);
    public string Description => L.T("tpl." + Id + ".desc");
}

/// <summary>
/// The template gallery: six working templates built from real blocks and databases (no placeholders):
/// task tracker, content calendar, knowledge base, meeting notes, project timeline, personal to-dos and habits.
/// </summary>
public static class StarterTemplates
{
    public const string Tasks = "tasks", ContentCalendar = "content", Wiki = "wiki", Meeting = "meeting", Projects = "projects", Habits = "habits";

    public static readonly IReadOnlyList<StarterTemplate> All =
    [
        new(Tasks, "✅"), new(ContentCalendar, "🗓️"), new(Wiki, "📚"), new(Meeting, "📝"), new(Projects, "🚀"), new(Habits, "🌱"),
    ];

    /// <summary>Creates the template as a new page (or database) under <paramref name="parentId"/> (null = root). One undo step.</summary>
    public static string Create(Workspace ws, Editor editor, string templateId, string? parentId = null)
    {
        var t = All.FirstOrDefault(x => x.Id == templateId) ?? throw new ArgumentException($"Unknown template '{templateId}'.", nameof(templateId));
        return editor.Group(t.Name, () => templateId switch
        {
            Tasks => TaskTracker(ws, editor, parentId, t.Name, t.Icon, sampleRows: 5),
            ContentCalendar => ContentCalendarDb(ws, editor, parentId, t),
            Wiki => WikiPage(ws, editor, parentId, t),
            Meeting => MeetingPage(ws, editor, parentId, t),
            Projects => ProjectTimeline(ws, editor, parentId, t),
            _ => HabitsPage(ws, editor, parentId, t),
        });
    }

    private static string Key(Workspace ws, string? parentId) => ws.Blocks.KeyAtEnd(parentId);

    /// <summary>
    /// Task tracker database: Status, Priority, Start, Due, Estimate (hours) and a formula, with Table, Board, Calendar,
    /// Gallery, Timeline and a filtered "High priority" view. Rows are dated in the current month.
    /// </summary>
    internal static string TaskTracker(Workspace ws, Editor editor, string? parentId, string title, string icon, int sampleRows)
    {
        var db = ws.Databases;
        var info = DatabaseKit.Create(ws, editor, parentId, Key(ws, parentId), title, ViewTypes.Table, icon: icon);
        var id = info.DatabaseId;
        var status = db.AddProperty(editor, id, L.T("kit.status"), PropertyTypes.Status, PropertyConfig.Status());
        var priority = db.AddProperty(editor, id, L.T("kit.priority"), PropertyTypes.Select,
            PropertyConfig.Options([new SelectOption(PropertyConfig.NewOptionId(), L.T("kit.high"), "red"),
                new SelectOption(PropertyConfig.NewOptionId(), L.T("kit.medium"), "yellow"), new SelectOption(PropertyConfig.NewOptionId(), L.T("kit.low"), "gray")]));
        var start = db.AddProperty(editor, id, L.T("kit.start"), PropertyTypes.Date);
        var due = db.AddProperty(editor, id, L.T("kit.due"), PropertyTypes.Date);
        var estimate = db.AddProperty(editor, id, L.T("kit.estimate"), PropertyTypes.Number);
        var dueName = L.T("kit.due").Replace("\"", "");
        var statusName = L.T("kit.status").Replace("\"", "");
        var done = L.T("kit.statusDone");
        db.AddProperty(editor, id, L.T("kit.state"), PropertyTypes.Formula, PropertyConfig.Formula(
            $"if(prop(\"{statusName}\") == \"{L.T("db.done")}\", \"{done}\", if(empty(prop(\"{dueName}\")), \"\", if(dateBetween(prop(\"{dueName}\"), now(), \"days\") < 0, \"{L.T("kit.overdue")}\", \"{L.T("kit.onTrack")}\")))"));

        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Board), ViewTypes.Board);
        var calendar = db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Calendar), ViewTypes.Calendar);
        var calCfg = db.GetView(calendar)!.Config;
        calCfg.DateProperty = due;
        db.UpdateViewConfig(editor, calendar, calCfg);
        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Gallery), ViewTypes.Gallery);
        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.List), ViewTypes.List);
        var timeline = db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Timeline), ViewTypes.Timeline);
        var tlCfg = db.GetView(timeline)!.Config;
        tlCfg.DateProperty = start;
        tlCfg.EndDateProperty = due;
        db.UpdateViewConfig(editor, timeline, tlCfg);
        var high = db.AddView(editor, id, L.T("kit.highView"), ViewTypes.Table);
        var highCfg = db.GetView(high)!.Config;
        highCfg.Filter = Filters.Where(priority, FilterOps.Equals_, db.GetProperty(priority)!.Options[0].Name); // select filters compare option names
        highCfg.Sorts = [new SortSpec(due)];
        db.UpdateViewConfig(editor, high, highCfg);

        var today = db.ToLocalNow().Date;
        var month = new DateTime(today.Year, today.Month, 1);
        var rows = new (string Key, int Status, int Priority, int StartDay, int Length, double Hours)[]
        {
            ("kit.task1", 2, 0, 1, 3, 4), ("kit.task2", 1, 0, 4, 6, 8), ("kit.task3", 1, 1, 8, 4, 3), ("kit.task4", 0, 1, 12, 5, 6),
            ("kit.task5", 0, 2, 16, 3, 2), ("kit.task6", 0, 0, 18, 6, 10), ("kit.task7", 2, 2, 2, 2, 1), ("kit.task8", 0, 1, 22, 4, 5),
        };
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
        foreach (var r in rows.Take(sampleRows))
        {
            var s = month.AddDays(Math.Min(r.StartDay, daysInMonth) - 1);
            var e = month.AddDays(Math.Min(r.StartDay + r.Length, daysInMonth) - 1);
            db.CreateRow(editor, id, L.T(r.Key), new Dictionary<string, JsonNode?>
            {
                [status] = DatabaseKit.OptionId(ws, status, r.Status),
                [priority] = DatabaseKit.OptionId(ws, priority, r.Priority),
                [start] = DatabaseKit.Date(s),
                [due] = DatabaseKit.Date(e),
                [estimate] = r.Hours,
            });
        }
        return id;
    }

    private static string ContentCalendarDb(Workspace ws, Editor editor, string? parentId, StarterTemplate t)
    {
        var db = ws.Databases;
        var info = DatabaseKit.Create(ws, editor, parentId, Key(ws, parentId), t.Name, ViewTypes.Calendar, icon: t.Icon);
        var id = info.DatabaseId;
        var date = db.GetView(info.ViewId)!.Config.DateProperty!;
        var channel = db.AddProperty(editor, id, L.T("kit.channel"), PropertyTypes.Select,
            PropertyConfig.Options([new SelectOption(PropertyConfig.NewOptionId(), L.T("kit.blog"), "blue"),
                new SelectOption(PropertyConfig.NewOptionId(), L.T("kit.newsletter"), "purple"), new SelectOption(PropertyConfig.NewOptionId(), L.T("kit.social"), "pink")]));
        var status = db.AddProperty(editor, id, L.T("kit.status"), PropertyTypes.Status, PropertyConfig.Status());
        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Table), ViewTypes.Table);
        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Board), ViewTypes.Board);
        var today = db.ToLocalNow().Date;
        var month = new DateTime(today.Year, today.Month, 1);
        var items = new[] { ("kit.post1", 3, 0, 2), ("kit.post2", 9, 1, 1), ("kit.post3", 15, 2, 0), ("kit.post4", 22, 0, 0) };
        foreach (var (key, day, ch, st) in items)
            db.CreateRow(editor, id, L.T(key), new Dictionary<string, JsonNode?>
            {
                [date] = DatabaseKit.Date(month.AddDays(Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)) - 1)),
                [channel] = DatabaseKit.OptionId(ws, channel, ch),
                [status] = DatabaseKit.OptionId(ws, status, st),
            });
        return id;
    }

    private static string NewPage(Workspace ws, Editor editor, string? parentId, string title, string icon, Action<BlockList> content)
    {
        var page = Ops.CreatePage(parentId, Key(ws, parentId), title, icon);
        var ops = new List<Operation> { page };
        var list = new BlockList(page.Block.Id);
        content(list);
        list.Build(ops);
        editor.Commit(ops, "New page");
        return page.Block.Id;
    }

    private static string WikiPage(Workspace ws, Editor editor, string? parentId, StarterTemplate t)
    {
        var id = NewPage(ws, editor, parentId, t.Name, t.Icon, b =>
        {
            b.Callout(L.T("tpl.wiki.intro"), "📌");
            b.Add(BlockTypes.Toc, RichText.Empty);
            b.H2(L.T("tpl.wiki.start"));
            b.P(L.T("tpl.wiki.startText"));
            b.H2(L.T("tpl.wiki.rules"));
            b.Bullet(L.T("tpl.wiki.rule1"));
            b.Bullet(L.T("tpl.wiki.rule2"));
            b.Bullet(L.T("tpl.wiki.rule3"));
            b.H2(L.T("tpl.wiki.sections"));
        });
        foreach (var (key, icon) in new[] { ("tpl.wiki.guide", "🧭"), ("tpl.wiki.faq", "❓"), ("tpl.wiki.processes", "⚙️") })
            NewPage(ws, editor, id, L.T(key), icon, b => b.P(L.T(key + ".text")));
        return id;
    }

    private static string MeetingPage(Workspace ws, Editor editor, string? parentId, StarterTemplate t)
    {
        var today = ws.Databases.ToLocalNow().Date;
        return NewPage(ws, editor, parentId, $"{t.Name} — {L.Service.FormatDate(today, DateStyle.LongNoWeekday)}", t.Icon, b =>
        {
            b.Callout(L.T("tpl.meeting.info"), "🗓️");
            b.H2(L.T("tpl.meeting.agenda"));
            b.Numbered(L.T("tpl.meeting.agenda1"));
            b.Numbered(L.T("tpl.meeting.agenda2"));
            b.Numbered(L.T("tpl.meeting.agenda3"));
            b.H2(L.T("tpl.meeting.notes"));
            b.P(L.T("tpl.meeting.notesText"));
            b.H2(L.T("tpl.meeting.decisions"));
            b.Bullet(L.T("tpl.meeting.decision1"));
            b.H2(L.T("tpl.meeting.actions"));
            b.Todo(L.T("tpl.meeting.action1"));
            b.Todo(L.T("tpl.meeting.action2"));
        });
    }

    private static string ProjectTimeline(Workspace ws, Editor editor, string? parentId, StarterTemplate t)
    {
        var db = ws.Databases;
        var info = DatabaseKit.Create(ws, editor, parentId, Key(ws, parentId), t.Name, ViewTypes.Timeline, icon: t.Icon);
        var id = info.DatabaseId;
        var cfg = db.GetView(info.ViewId)!.Config;
        var start = cfg.DateProperty!;
        var end = cfg.EndDateProperty!;
        var status = db.AddProperty(editor, id, L.T("kit.status"), PropertyTypes.Status, PropertyConfig.Status());
        var owner = db.AddProperty(editor, id, L.T("kit.owner"), PropertyTypes.Text);
        var progress = db.AddProperty(editor, id, L.T("kit.progress"), PropertyTypes.Number, PropertyConfig.Number("percent"));
        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Table), ViewTypes.Table);
        db.AddView(editor, id, DatabaseKit.ViewName(ViewTypes.Board), ViewTypes.Board);
        var today = db.ToLocalNow().Date;
        var items = new[] { ("kit.project1", -10, 12, 1, 0.6), ("kit.project2", 0, 20, 0, 0.1), ("kit.project3", -20, 5, 2, 1.0) };
        foreach (var (key, from, length, st, done) in items)
            db.CreateRow(editor, id, L.T(key), new Dictionary<string, JsonNode?>
            {
                [start] = DatabaseKit.Date(today.AddDays(from)),
                [end] = DatabaseKit.Date(today.AddDays(from + length)),
                [status] = DatabaseKit.OptionId(ws, status, st),
                [owner] = JsonNode.Parse(RichText.Plain(L.T("kit.ownerName")).ToJson()),
                [progress] = done,
            });
        return id;
    }

    private static string HabitsPage(Workspace ws, Editor editor, string? parentId, StarterTemplate t)
    {
        var id = NewPage(ws, editor, parentId, t.Name, t.Icon, b =>
        {
            b.H2(L.T("tpl.habits.today"));
            b.Todo(L.T("tpl.habits.todo1"));
            b.Todo(L.T("tpl.habits.todo2"), done: true);
            b.Todo(L.T("tpl.habits.todo3"));
            b.H2(L.T("tpl.habits.tracker"));
        });
        var db = ws.Databases;
        var info = DatabaseKit.Create(ws, editor, id, Key(ws, id), L.T("tpl.habits.db"), ViewTypes.Table, inline: true);
        var doneToday = db.AddProperty(editor, info.DatabaseId, L.T("tpl.habits.doneToday"), PropertyTypes.Checkbox);
        var streak = db.AddProperty(editor, info.DatabaseId, L.T("tpl.habits.streak"), PropertyTypes.Number);
        foreach (var (key, d, s) in new[] { ("tpl.habits.h1", true, 5.0), ("tpl.habits.h2", false, 2.0), ("tpl.habits.h3", true, 12.0) })
            db.CreateRow(editor, info.DatabaseId, L.T(key), new Dictionary<string, JsonNode?> { [doneToday] = d, [streak] = s });
        return id;
    }
}

/// <summary>
/// The "Skalda examples" section: a welcome page that shows the editor's blocks, a task tracker database with all six views,
/// a formula and a filtered view, and a monthly plan with a calendar of those tasks. Created in every new vault and on demand
/// (Settings ▸ General ▸ Add example pages).
/// </summary>
public static class DemoContent
{
    public sealed record Result(string SectionId, string WelcomeId, string TrackerId, string CalendarPageId);

    public static Result Create(Workspace ws, Editor editor) => editor.Group(L.T("demo.section"), () =>
    {
        var section = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), L.T("demo.section"), "🧭");
        var sid = section.Block.Id;
        var ops = new List<Operation> { section };
        var intro = new BlockList(sid);
        intro.P(L.T("demo.sectionIntro"));
        intro.Build(ops);
        editor.Commit(ops, "Examples");

        var welcome = Welcome(ws, editor, sid);
        var tracker = StarterTemplates.TaskTracker(ws, editor, sid, L.T("demo.tracker"), "✅", sampleRows: 8);
        var calendarPage = MonthPlan(ws, editor, sid, tracker);
        return new Result(sid, welcome, tracker, calendarPage);
    });

    private static string Welcome(Workspace ws, Editor editor, string parent)
    {
        var page = Ops.CreatePage(parent, ws.Blocks.KeyAtEnd(parent), L.T("demo.welcome"), "👋");
        var id = page.Block.Id;
        var ops = new List<Operation> { page };
        var b = new BlockList(id);
        b.Add(BlockTypes.Paragraph, RichText.From(
            new TextSpan(L.T("demo.w.intro1")),
            new TextSpan(L.T("demo.w.bold"), new Marks(Bold: true)),
            new TextSpan(", "),
            new TextSpan(L.T("demo.w.italic"), new Marks(Italic: true)),
            new TextSpan(", "),
            new TextSpan(L.T("demo.w.code"), new Marks(Code: true)),
            new TextSpan(", "),
            new TextSpan(L.T("demo.w.color"), new Marks(Color: "blue")),
            new TextSpan(L.T("demo.w.intro2"))));
        b.Callout(L.T("demo.w.callout"), "💡");
        b.H2(L.T("demo.w.todoTitle"));
        b.Todo(L.T("demo.w.todo1"), done: true);
        b.Todo(L.T("demo.w.todo2"));
        b.Todo(L.T("demo.w.todo3"));
        b.Add(BlockTypes.Toggle, RichText.Plain(L.T("demo.w.toggle")), null, inner =>
        {
            inner.P(L.T("demo.w.toggleText"));
        });
        b.H2(L.T("demo.w.codeTitle"));
        b.Code("// " + L.T("demo.w.codeComment") + "\nvar notes = workspace.Search(\"skalda\");\nforeach (var n in notes)\n    Console.WriteLine(n.Title);", "c#");
        b.Quote(L.T("demo.w.quote"));
        b.Add(BlockTypes.ColumnList, RichText.Empty, null, cols =>
        {
            foreach (var (h, t) in new[] { ("demo.w.col1", "demo.w.col1Text"), ("demo.w.col2", "demo.w.col2Text") })
                cols.Add(BlockTypes.Column, RichText.Empty, new JsonObject { ["ratio"] = 0.5 }, col =>
                {
                    col.H3(L.T(h));
                    col.P(L.T(t));
                });
        });
        b.Divider();
        b.P(L.T("demo.w.next"));
        b.Build(ops);
        editor.Commit(ops, "Welcome");
        return id;
    }

    private static string MonthPlan(Workspace ws, Editor editor, string parent, string trackerId)
    {
        var page = Ops.CreatePage(parent, ws.Blocks.KeyAtEnd(parent), L.T("demo.month"), "🗓️");
        var id = page.Block.Id;
        var ops = new List<Operation> { page };
        var b = new BlockList(id);
        b.P(L.T("demo.m.intro"));
        b.H2(L.T("demo.m.calendar"));
        b.Build(ops);
        editor.Commit(ops, "Month plan");

        var (_, viewId) = ws.Databases.CreateLinkedView(editor, id, ws.Blocks.KeyAtEnd(id), trackerId, ViewTypes.Calendar);
        var due = ws.Databases.GetViews(trackerId).First(v => v.Type == ViewTypes.Calendar).Config.DateProperty;
        var cfg = ws.Databases.GetView(viewId)!.Config;
        cfg.DateProperty = due;
        ws.Databases.UpdateViewConfig(editor, viewId, cfg);
        ws.Databases.RenameView(editor, viewId, DatabaseKit.ViewName(ViewTypes.Calendar));

        var rest = new List<Operation>();
        var after = new BlockList(id);
        after.H2(L.T("demo.m.goals"));
        after.Todo(L.T("demo.m.goal1"));
        after.Todo(L.T("demo.m.goal2"));
        after.Todo(L.T("demo.m.goal3"), done: true);
        after.Build(rest, ws.Blocks.KeyAtEnd(id));
        editor.Commit(rest, "Month plan");
        return id;
    }
}
