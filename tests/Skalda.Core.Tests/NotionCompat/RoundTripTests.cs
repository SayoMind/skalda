using Skalda.Core.Storage;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;

namespace Skalda.Core.Tests.NotionCompat;

public class RoundTripTests
{
    private static string Work() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>A page with most block kinds, a subpage, a mention, an image and a database with typed rows.</summary>
    private static (string Page, string Sub, string Db) Build(TestVault t)
    {
        var ws = t.Ws;
        var e = t.Editor;
        var page = t.Page("Project");
        var sub = Ids.New(); // created after the content blocks, but mentioned before
        var img = ws.Assets.Import(new MemoryStream(NotionFixtures.Png), "diagram.png");
        string Add(string type, string parent, RichText? text = null, JsonObject? props = null)
        {
            var op = Ops.CreateBlock(type, parent, ws.Blocks.KeyAtEnd(parent), text, props);
            e.Commit(op);
            return op.Block.Id;
        }
        Add(BlockTypes.Heading1, page, RichText.Plain("Overview"));
        Add(BlockTypes.Paragraph, page, RichText.From(new TextSpan("Bold", new Marks(Bold: true)), new TextSpan(" and "),
            new TextSpan("italic", new Marks(Italic: true)), new TextSpan(" see "), new TextSpan("Notes", Mention: sub),
            new TextSpan(" "), new TextSpan("site", new Marks(Link: "https://skalda.app")), new TextSpan(" * [x] $"), new TextSpan("x^2", Equation: "x^2")));
        var bullet = Add(BlockTypes.Bulleted, page, RichText.Plain("Parent item"));
        Add(BlockTypes.Bulleted, bullet, RichText.Plain("Child item"));
        Add(BlockTypes.Numbered, page, RichText.Plain("One"));
        Add(BlockTypes.Numbered, page, RichText.Plain("Two"));
        Add(BlockTypes.Todo, page, RichText.Plain("Task"), new JsonObject { ["checked"] = true });
        Add(BlockTypes.Quote, page, RichText.Plain("Quoted"));
        Add(BlockTypes.Callout, page, RichText.Plain("Heads up"), new JsonObject { ["icon"] = "🔥" });
        Add(BlockTypes.Code, page, RichText.Plain("var a = 1;\nvar b = 2;"), new JsonObject { ["language"] = "c#" });
        Add(BlockTypes.Equation, page, null, new JsonObject { ["expression"] = @"\frac{a}{b}" });
        Add(BlockTypes.Divider, page);
        var table = Add(BlockTypes.Table, page, null, new JsonObject { ["columns"] = 2, ["header_row"] = true });
        Add(BlockTypes.TableRow, table, null, new JsonObject { ["cells"] = new JsonArray("K", "V") });
        Add(BlockTypes.TableRow, table, null, new JsonObject { ["cells"] = new JsonArray("a|b", "1") });
        Add(BlockTypes.Image, page, null, new JsonObject { ["src"] = img.Reference, ["name"] = "diagram.png" });
        Add(BlockTypes.Bookmark, page, null, new JsonObject { ["url"] = "https://example.org" });
        e.Commit(Ops.CreatePage(page, ws.Blocks.KeyAtEnd(page), "Notes", id: sub));
        Add(BlockTypes.Paragraph, sub, RichText.Plain("Inside notes"));

        var db = ws.Databases.CreateDatabase(e, page, ws.Blocks.KeyAtEnd(page), "Tasks", inline: true);
        var status = ws.Databases.AddProperty(e, db.DatabaseId, "Status", PropertyTypes.Status);
        var tags = ws.Databases.AddProperty(e, db.DatabaseId, "Tags", PropertyTypes.MultiSelect, PropertyConfig.Options("ui", "core"));
        var pts = ws.Databases.AddProperty(e, db.DatabaseId, "Points", PropertyTypes.Number);
        var due = ws.Databases.AddProperty(e, db.DatabaseId, "Due", PropertyTypes.Date);
        var done = ws.Databases.AddProperty(e, db.DatabaseId, "Done", PropertyTypes.Checkbox);
        string Opt(string p, string n) => ws.Databases.GetProperty(p)!.FindOption(n)!.Id;
        var r1 = ws.Databases.CreateRow(e, db.DatabaseId, "Alpha", new Dictionary<string, JsonNode?>
        {
            [status] = Cells.Option(Opt(status, "Done")), [tags] = Cells.Options(Opt(tags, "ui"), Opt(tags, "core")),
            [pts] = Cells.Number(5), [due] = Cells.Date(new DateTime(2026, 3, 1), new DateTime(2026, 3, 4)), [done] = Cells.Checkbox(true),
        });
        ws.Databases.CreateRow(e, db.DatabaseId, "Beta", new Dictionary<string, JsonNode?> { [pts] = Cells.Number(2.5), [tags] = Cells.Options(Opt(tags, "core")) });
        Add(BlockTypes.Paragraph, r1, RichText.Plain("Row details"));
        return (page, sub, db.DatabaseId);
    }

    private static List<string> Types(Workspace ws, string parent) => ws.Blocks.GetChildren(parent).Select(b => b.Type).ToList();

    private static Dictionary<string, Dictionary<string, string>> Rows(Workspace ws, string db)
    {
        var props = ws.Databases.GetProperties(db);
        return ws.Databases.GetRows(db).ToDictionary(r => r.Title,
            r => props.Where(p => p.Type != PropertyTypes.Title).ToDictionary(p => p.Name, p => ws.Databases.GetValue(r.PageId, p.Id).ToPlainString()));
    }

    [Fact]
    public void Markdown_ExportThenImport_PreservesStructureAndValues()
    {
        using var source = new TestVault();
        var (page, _, db) = Build(source);
        var work = Work();
        try
        {
            var zip = Path.Combine(work, "export.zip");
            var exported = new MarkdownExporter(source.Ws).Export([page], zip);
            Assert.Equal((4, 1, 1), (exported.Pages, exported.Databases, exported.Files)); // Project, Notes, 2 rows

            using var target = new TestVault();
            var result = new NotionImporter(target.Ws, target.Editor).Import(zip);
            Assert.Empty(result.Warnings);
            var ws = target.Ws;
            var p = Assert.Single(result.RootIds);
            Assert.Equal("Project", ws.Blocks.GetTitle(p));
            Assert.Equal(
            [
                BlockTypes.Heading1, BlockTypes.Paragraph, BlockTypes.Bulleted, BlockTypes.Numbered, BlockTypes.Numbered, BlockTypes.Todo,
                BlockTypes.Quote, BlockTypes.Callout, BlockTypes.Code, BlockTypes.Equation, BlockTypes.Divider, BlockTypes.Table,
                BlockTypes.Image, BlockTypes.Bookmark, BlockTypes.Page, BlockTypes.Database,
            ], Types(ws, p));
            var blocks = ws.Blocks.GetChildren(p);
            var sourcePara = source.Ws.Blocks.GetChildren(page)[1].Content;
            Assert.Equal(sourcePara.PlainText, blocks[1].Content.PlainText);
            var notes = ws.Blocks.GetPageTree().Single(x => x.Title == "Notes").Id;
            Assert.Contains(blocks[1].Content.Spans, s => s.Mention == notes);
            Assert.Contains(blocks[1].Content.Spans, s => s.Equation == "x^2");
            Assert.Contains(blocks[1].Content.Spans, s => s.Text == "Bold" && s.EffectiveMarks.Bold);
            Assert.Equal("Child item", ws.Blocks.GetChildren(blocks[2].Id).Single().Content.PlainText);
            Assert.Equal("c#", blocks[8].Props["language"]!.GetValue<string>());
            Assert.Equal("var a = 1;\nvar b = 2;", blocks[8].Content.PlainText);
            Assert.Equal(@"\frac{a}{b}", blocks[9].Props["expression"]!.GetValue<string>());
            Assert.Equal(["a|b", "1"], ws.Blocks.GetChildren(blocks[11].Id)[1].Props["cells"]!.AsArray().Select(c => c!.GetValue<string>()));
            Assert.Equal(NotionFixtures.Png, File.ReadAllBytes(ws.Assets.GetPath(ws.Assets.Resolve(blocks[12].Props["src"]!.GetValue<string>())!)));
            Assert.Equal("Inside notes", ws.Blocks.GetChildren(notes).Single().Content.PlainText);

            var newDb = blocks[15].Id;
            Assert.Equal(Rows(source.Ws, db), Rows(ws, newDb));
            Assert.Equal(source.Ws.Databases.GetProperties(db).Select(x => x.Type), ws.Databases.GetProperties(newDb).Select(x => x.Type));
            var alpha = ws.Databases.GetRows(newDb).Single(r => r.Title == "Alpha").PageId;
            Assert.Equal("Row details", ws.Blocks.GetChildren(alpha).Single().Content.PlainText);
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void Html_ExportThenImport_PreservesStructureAndValues()
    {
        using var source = new TestVault();
        var (page, _, db) = Build(source);
        var work = Work();
        try
        {
            var folder = Path.Combine(work, "html");
            new HtmlExporter(source.Ws).Export([page], folder);
            var html = File.ReadAllText(Directory.GetFiles(folder, "*.html").Single());
            Assert.Contains("<h1 class=\"page-title\">Project</h1>", html);

            using var target = new TestVault();
            var result = new NotionImporter(target.Ws, target.Editor).Import(folder);
            Assert.Empty(result.Warnings);
            var ws = target.Ws;
            var p = Assert.Single(result.RootIds);
            Assert.Equal(
            [
                BlockTypes.Heading1, BlockTypes.Paragraph, BlockTypes.Bulleted, BlockTypes.Numbered, BlockTypes.Numbered, BlockTypes.Todo,
                BlockTypes.Quote, BlockTypes.Callout, BlockTypes.Code, BlockTypes.Equation, BlockTypes.Divider, BlockTypes.Table,
                BlockTypes.Image, BlockTypes.Bookmark, BlockTypes.Page, BlockTypes.Database,
            ], Types(ws, p));
            var blocks = ws.Blocks.GetChildren(p);
            Assert.Equal(source.Ws.Blocks.GetChildren(page)[1].Content.PlainText, blocks[1].Content.PlainText);
            Assert.Equal(("🔥", "Heads up"), (blocks[7].Props["icon"]!.GetValue<string>(), blocks[7].Content.PlainText));
            var newDb = blocks[15].Id;
            Assert.Equal(Rows(source.Ws, db).Keys.Order(), Rows(ws, newDb).Keys.Order());
            Assert.Equal("5", Rows(ws, newDb)["Alpha"]["Points"]);
            var alpha = ws.Databases.GetRows(newDb).Single(r => r.Title == "Alpha").PageId;
            Assert.Equal("Row details", ws.Blocks.GetChildren(alpha).Single().Content.PlainText);
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void SkaldaJson_IsLossless_AndCanBeImportedTwice()
    {
        using var source = new TestVault();
        var (page, sub, db) = Build(source);
        source.Ws.Databases.AddView(source.Editor, db, "Board", ViewTypes.Board);
        source.Editor.Commit(new SetPageMeta(page, PageMeta.Default with { Title = "Project", Icon = "🚀", Cover = "gradient:2", Font = "serif", FavoriteKey = "V" }));
        var work = Work();
        try
        {
            var zip = Path.Combine(work, "skalda.zip");
            var exp = SkaldaJson.Export(source.Ws, [page], zip);
            Assert.Equal(1, exp.Files);

            using var target = new TestVault();
            var r1 = SkaldaJson.Import(target.Ws, target.Editor, zip);
            var r2 = SkaldaJson.Import(target.Ws, target.Editor, zip);
            var ws = target.Ws;
            var a = Assert.Single(r1.RootIds);
            var b = Assert.Single(r2.RootIds);
            Assert.NotEqual(a, b);
            Assert.NotEqual(page, a);

            var meta = ws.Blocks.GetPageMeta(a)!;
            Assert.Equal(("🚀", "gradient:2", "serif", (string?)"V"), (meta.Icon, meta.Cover, meta.Font, meta.FavoriteKey));
            Assert.Equal(Types(source.Ws, page), Types(ws, a));
            // every block's content and props survive, with ids remapped inside the subtree
            var srcContent = source.Ws.Blocks.GetChildren(page).Select(x => x.Content.PlainText);
            Assert.Equal(srcContent, ws.Blocks.GetChildren(a).Select(x => x.Content.PlainText));
            var newSub = ws.Blocks.GetChildren(a).Single(x => x.Type == BlockTypes.Page).Id;
            Assert.Contains(ws.Blocks.GetChildren(a)[1].Content.Spans, s => s.Mention == newSub);
            Assert.NotEqual(sub, newSub);

            var newDb = ws.Blocks.GetChildren(a).Single(x => x.Type == BlockTypes.Database).Id;
            Assert.Equal(Rows(source.Ws, db), Rows(ws, newDb));
            Assert.Equal(["Table", "Board"], ws.Databases.GetViews(newDb).Select(v => v.Name));
            Assert.Equal(2, ws.Search.Search("Inside notes", new(OnePerPage: false)).Count);

            target.Editor.Undo();
            Assert.Null(ws.Blocks.Get(b));
            Assert.NotNull(ws.Blocks.Get(a));
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void SkaldaJson_RejectsForeignOrUnsafeContent()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            File.WriteAllText(Path.Combine(work, "skalda.json"), """{"format":"other"}""");
            Assert.Throws<InvalidDataException>(() => SkaldaJson.Import(t.Ws, t.Editor, work));

            // a column name that is not a real column must never reach the SQL
            File.WriteAllText(Path.Combine(work, "skalda.json"), """
                {"format":"skalda-export","version":1,"roots":[{"root":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                 "blocks":[{"id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","type":"page","parent":null,"page":null,"sort":"V","content":"[]","props":"{}","created":1,"updated":1}],
                 "tables":{"pages":[{"id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","title":"Safe","icon) VALUES ('x');DROP TABLE blocks;--":"x"}]}}]}
                """);
            var r = SkaldaJson.Import(t.Ws, t.Editor, work);
            Assert.Equal("Safe", t.Ws.Blocks.GetTitle(Assert.Single(r.RootIds)));
            Assert.NotNull(t.Ws.Vault.Connection.Scalar("SELECT name FROM sqlite_master WHERE name='blocks'"));
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void NotionApi_RichTextAndBlocksRoundTrip()
    {
        using var t = new TestVault();
        var (page, _, _) = Build(t);
        var ws = t.Ws;
        var para = ws.Blocks.GetChildren(page)[1].Content;
        Assert.Equal(para, NotionApi.FromRichText(NotionApi.ToRichText(para)));

        var api = NotionApi.ToBlocks(ws, page);
        Assert.Equal("heading_1", api[0]!["type"]!.GetValue<string>());
        Assert.True(api[2]!["has_children"]!.GetValue<bool>());
        var back = NotionApi.FromBlocks(api);
        Assert.Equal(Types(ws, page).Count, back.Count);
        var imageIndex = Types(ws, page).IndexOf(BlockTypes.Image);
        Assert.Equal(BlockTypes.Bookmark, back[imageIndex].Type); // a file is a link outside its vault
        Assert.Equal(["Child item"], back[2].Children.Select(c => c.Content.PlainText));
        Assert.Equal("c#", back[8].Props["language"]!.GetValue<string>());
        Assert.Equal(2, back[11].Children.Count);
    }

    [Fact]
    public void NotionApi_DatabaseExportImport_PreservesSchemaAndValues()
    {
        using var source = new TestVault();
        var (_, _, db) = Build(source);
        var json = NotionApi.ExportDatabase(source.Ws, db).ToJsonString();
        Assert.Contains("\"type\":\"multi_select\"", json);

        using var target = new TestVault();
        var r = NotionApi.Import(target.Ws, target.Editor, json);
        var newDb = Assert.Single(r.RootIds);
        Assert.Equal(source.Ws.Databases.GetProperties(db).Select(p => (p.Name, p.Type)), target.Ws.Databases.GetProperties(newDb).Select(p => (p.Name, p.Type)));
        Assert.Equal(Rows(source.Ws, db), Rows(target.Ws, newDb));
        var alpha = target.Ws.Databases.GetRows(newDb).Single(x => x.Title == "Alpha").PageId;
        Assert.Equal("Row details", target.Ws.Blocks.GetChildren(alpha).Single().Content.PlainText);
        Assert.Equal("complete", target.Ws.Databases.GetProperties(newDb).Single(p => p.Name == "Status").Options.Single(o => o.Name == "Done").Group);
    }

    [Fact]
    public void NotionApi_ImportsAPageResponse()
    {
        using var t = new TestVault();
        var json = """
            {"object":"page","id":"11111111-2222-3333-4444-555555555555","icon":{"type":"emoji","emoji":"📘"},
             "properties":{"title":{"id":"title","type":"title","title":[{"type":"text","text":{"content":"From API"},"plain_text":"From API"}]}},
             "children":[
               {"object":"block","type":"heading_2","heading_2":{"rich_text":[{"type":"text","text":{"content":"Hello"},"plain_text":"Hello","annotations":{"bold":true,"color":"blue"}}],"is_toggleable":true},
                "children":[{"object":"block","type":"paragraph","paragraph":{"rich_text":[{"type":"text","text":{"content":"inside"},"plain_text":"inside"}]}}]},
               {"object":"block","type":"to_do","to_do":{"rich_text":[{"type":"text","text":{"content":"Task"},"plain_text":"Task"}],"checked":true}},
               {"object":"block","type":"callout","callout":{"rich_text":[{"type":"equation","equation":{"expression":"e^x"},"plain_text":"e^x"}],"icon":{"type":"emoji","emoji":"🧪"}}},
               {"object":"block","type":"image","image":{"type":"external","external":{"url":"https://img.example/a.png"}}},
               {"object":"block","type":"unsupported","unsupported":{}}
             ]}
            """;
        var r = NotionApi.Import(t.Ws, t.Editor, json);
        var page = Assert.Single(r.RootIds);
        Assert.Equal(("From API", "📘"), (t.Ws.Blocks.GetTitle(page), t.Ws.Blocks.GetPageMeta(page)!.Icon));
        var b = t.Ws.Blocks.GetChildren(page);
        Assert.Equal([BlockTypes.ToggleHeading2, BlockTypes.Todo, BlockTypes.Callout, BlockTypes.Bookmark], b.Select(x => x.Type));
        Assert.True(b[0].Content.Spans[0].EffectiveMarks.Bold);
        Assert.Equal("blue", b[0].Content.Spans[0].EffectiveMarks.Color);
        Assert.Equal("inside", t.Ws.Blocks.GetChildren(b[0].Id).Single().Content.PlainText);
        Assert.Equal("e^x", b[2].Content.Spans[0].Equation);
        Assert.Equal("https://img.example/a.png", b[3].Props["url"]!.GetValue<string>());
        t.Editor.Undo();
        Assert.Null(t.Ws.Blocks.Get(page));
    }

    [Fact]
    public void WinData01_CorruptionIsLocalAndRawContentSurvivesReopen()
    {
        using var t = new TestVault();
        var page = t.Page("Healthy");
        var bad = t.Para(page, "before");
        var good = t.Para(page, "after");
        const string raw = "[{t:\"broken";
        t.Ws.Vault.Connection.Exec("UPDATE blocks SET content=@raw WHERE id=@id", ("@raw", raw), ("@id", bad));
        t.Reopen();
        Assert.Equal(raw, t.Ws.Blocks.GetChildren(page).First().Content.PlainText);
        Assert.Equal("after", t.Ws.Blocks.Get(good)!.Content.PlainText);
        Assert.Equal(raw, t.Ws.Vault.Connection.Scalar("SELECT content FROM blocks WHERE id=@id", ("@id", bad)));
        Assert.Throws<FormatException>(() => RichText.FromJson(raw));
    }

    [Fact]
    public void WinData02_GarbageCollectionKeepsBareInkOnly()
    {
        using var t = new TestVault();
        var page = t.Page("Drawing");
        var ink = t.Ws.Assets.Import(new MemoryStream([1, 2]), "live.png");
        t.Ws.Assets.Import(new MemoryStream([3, 4]), "unused.png");
        t.Editor.Commit(Ops.CreateBlock(BlockTypes.Ink, page, t.Ws.Blocks.KeyAtEnd(page),
            props: new JsonObject { ["hash"] = ink.Hash.ToUpperInvariant() }));
        Assert.Equal(1, t.Ws.Assets.CollectGarbage());
        Assert.NotNull(t.Ws.Assets.Get(ink.Hash));
        Assert.True(File.Exists(t.Ws.Assets.GetPath(ink)));
    }

    [Fact]
    public void WinData04_GlobalRemapPreservesForwardMentionAndTwoWayRelation()
    {
        using var t = new TestVault();
        var a = t.Page("A");
        var b = t.Page("B");
        t.Editor.Commit(Ops.CreateBlock(BlockTypes.Paragraph, a, t.Ws.Blocks.KeyAtEnd(a),
            RichText.From(new TextSpan("B", Mention: b))));
        var db = t.Ws.Databases;
        string Create(string name) => db.CreateDatabase(t.Editor, null, t.Ws.Blocks.KeyAtEnd(null), name).DatabaseId;
        var x = Create("X");
        var y = Create("Y");
        var rel = db.AddRelation(t.Editor, x, "Target", y, twoWay: true);
        var rx = db.CreateRow(t.Editor, x, "from");
        var ry = db.CreateRow(t.Editor, y, "to");
        db.SetValue(t.Editor, rx, rel.PropertyId, Cells.Relation(ry));
        var zip = SkaldaJson.Export(t.Ws, [a, b, x, y], Path.Combine(t.Root, "roots.zip"));
        using var dest = new TestVault();
        var roots = SkaldaJson.Import(dest.Ws, dest.Editor, zip.Path).RootIds;
        Assert.Equal(roots[1], dest.Ws.Blocks.GetChildren(roots[0]).Single().Content.Spans.Single().Mention);
        var restored = dest.Ws.Databases;
        void Check(string from, string to)
        {
            var prop = restored.GetProperties(from).Single(p => p.Type == PropertyTypes.Relation);
            Assert.Equal(to, prop.Relation!.DatabaseId);
            var json = restored.GetValueJson(restored.GetRows(from).Single().PageId, prop.Id);
            Assert.Equal(restored.GetRows(to).Single().PageId, Assert.Single(Cells.RelationIds(json!)));
        }
        Check(roots[2], roots[3]);
        Check(roots[3], roots[2]);
    }

    [Fact]
    public void WinData06_HistoryCommentsAndFavoriteSurviveBackup()
    {
        using var t = new TestVault();
        var id = t.Page("history");
        var block = t.Para(id, "old");
        t.Ws.Comments.CreateThread(block, "discussion " + id);
        var comment = (string)t.Ws.Vault.Connection.Scalar("SELECT id FROM comments")!;
        t.Ws.Comments.ToggleReaction(comment, "👍");
        t.Ws.Snapshots.Take(id, "manual");
        var conn = t.Ws.Vault.Connection;
        conn.Exec("UPDATE pages SET favorite_key='abc'");
        var zip = SkaldaJson.Export(t.Ws, [id], Path.Combine(t.Root, "history.zip"));
        using var dest = new TestVault();
        var page = SkaldaJson.Import(dest.Ws, dest.Editor, zip.Path).RootIds.Single();
        var db = dest.Ws.Vault.Connection;
        Assert.Equal("abc", db.Scalar("SELECT favorite_key FROM pages"));
        foreach (var table in new[] { "revisions", "comment_threads", "snapshots" })
        {
            var count = (long)conn.Scalar($"SELECT COUNT(*) FROM {table}")!;
            // The import itself records a new root creation.
            if (table == "revisions") count++;
            Assert.NotEqual(0L, count);
            Assert.Equal(count, db.Scalar($"SELECT COUNT(*) FROM {table} WHERE page_id=@id", ("@id", page)));
        }
        Assert.Equal("discussion " + id, db.Scalar("SELECT body FROM comments"));
        Assert.Equal(1L, db.Scalar("SELECT COUNT(*) FROM comment_reactions r JOIN comments c ON r.comment_id=c.id"));
        var snapshot = dest.Ws.Snapshots.List(page).Single(s => s.Reason == "manual");
        Assert.Contains(dest.Ws.Snapshots.Read(snapshot.Id).Blocks, b => b.ParentId == page && b.Id == dest.Ws.Blocks.GetChildren(page).Single().Id && b.Content.PlainText == "old");
    }

    [Fact]
    public void WinData11_HistoryEvictsLargeEntriesBeforeDepthLimit()
    {
        using var t = new TestVault();
        var page = t.Page("bounded");
        var editor = t.Ws.CreateEditor(maxUndoBytes: 4000);
        for (int i = 0; i < 10; i++)
            editor.Commit(Ops.Paragraph(page, t.Ws.Blocks.KeyAtEnd(page), new string('x', 1200)));
        Assert.InRange(editor.HistoryBytes, 2400L, 4000L);
        Assert.True(editor.Undo());
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void WinData12_GroupRollsBackSideEffectsAndPublishesOnlyAfterCommit()
    {
        using var t = new TestVault();
        int events = 0;
        t.Ws.Changed += (_, _) => events++;
        Assert.Throws<InvalidOperationException>(() => t.Editor.Group("rollback", () =>
        {
            t.Page("first");
            throw new InvalidOperationException();
        }));
        Assert.Equal(0L, t.Ws.Vault.Connection.Scalar("SELECT COUNT(*) FROM blocks"));
        Assert.Equal(0, events);
        t.Editor.Group("commit", () => { t.Page("one"); t.Page("two"); });
        Assert.Equal(1, events);
    }
}
