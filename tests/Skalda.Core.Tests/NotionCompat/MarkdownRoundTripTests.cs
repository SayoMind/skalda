using System.IO.Compression;
using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Markdown;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.NotionCompat;

/// <summary>
/// Skalda page (every block kind, links, pictures) → Markdown export → Markdown import → the same structure and content; plus
/// imports of hand-written GFM / Obsidian files and folders (front matter, callouts, toggles, tables, wiki links, local images).
/// </summary>
public class MarkdownRoundTripTests
{
    private static string Work() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static string Add(TestVault t, string type, string parent, RichText? text = null, JsonObject? props = null)
    {
        var op = Ops.CreateBlock(type, parent, t.Ws.Blocks.KeyAtEnd(parent), text, props);
        t.Editor.Commit(op);
        return op.Block.Id;
    }

    /// <summary>Type, plain text and the props that matter, depth-first.</summary>
    private static List<string> Shape(Workspace ws, string parent, int depth = 0)
    {
        var list = new List<string>();
        foreach (var b in ws.Blocks.GetChildren(parent))
        {
            if (b.IsPageLike) { list.Add($"{depth}:{b.Type}:{ws.Blocks.GetTitle(b.Id)}"); continue; }
            var extra = b.Type switch
            {
                BlockTypes.Todo => b.Props["checked"]?.GetValue<bool>().ToString(),
                BlockTypes.Callout => b.Props["icon"]?.GetValue<string>(),
                BlockTypes.Code => b.Props["language"]?.GetValue<string>(),
                BlockTypes.Equation => b.Props["expression"]?.GetValue<string>(),
                BlockTypes.TableRow => string.Join("¦", (b.Props["cells"] as JsonArray)!.Select(c => c!.GetValue<string>())),
                BlockTypes.Bookmark => b.Props["url"]?.GetValue<string>(),
                BlockTypes.Image or BlockTypes.File => b.Props["src"]?.GetValue<string>(),
                _ => "",
            };
            list.Add($"{depth}:{b.Type}:{b.Content.PlainText}:{extra}");
            list.AddRange(Shape(ws, b.Id, depth + 1));
        }
        return list;
    }

    private static (string Page, string Sub, string ImageRef) Build(TestVault t)
    {
        var ws = t.Ws;
        var page = t.Page("Project plan");
        var sub = Ids.New();
        var img = ws.Assets.Import(new MemoryStream(NotionFixtures.Png), "diagram one.png");
        Add(t, BlockTypes.Heading1, page, RichText.Plain("Overview"));
        Add(t, BlockTypes.Heading2, page, RichText.Plain("Goals"));
        Add(t, BlockTypes.Heading3, page, RichText.Plain("Details"));
        Add(t, BlockTypes.Paragraph, page, RichText.From(new TextSpan("Bold", new Marks(Bold: true)), new TextSpan(" and "),
            new TextSpan("italic", new Marks(Italic: true)), new TextSpan(" and "), new TextSpan("gone", new Marks(Strike: true)),
            new TextSpan(" "), new TextSpan("code()", new Marks(Code: true)), new TextSpan(" see "), new TextSpan("Notes", Mention: sub),
            new TextSpan(" or "), new TextSpan("the site", new Marks(Link: "https://skalda.app")), new TextSpan(" * [x] costs $5")));
        var bullet = Add(t, BlockTypes.Bulleted, page, RichText.Plain("Parent item"));
        var child = Add(t, BlockTypes.Bulleted, bullet, RichText.Plain("Child item"));
        Add(t, BlockTypes.Numbered, child, RichText.Plain("Grandchild step"));
        Add(t, BlockTypes.Numbered, page, RichText.Plain("One"));
        Add(t, BlockTypes.Numbered, page, RichText.Plain("Two"));
        Add(t, BlockTypes.Todo, page, RichText.Plain("Done task"), new JsonObject { ["checked"] = true });
        Add(t, BlockTypes.Todo, page, RichText.Plain("Open task"), new JsonObject { ["checked"] = false });
        Add(t, BlockTypes.Quote, page, RichText.Plain("Quoted words"));
        Add(t, BlockTypes.Callout, page, RichText.Plain("Heads up"), new JsonObject { ["icon"] = "🔥" });
        var tip = Add(t, BlockTypes.Callout, page, RichText.Plain("A tip"), new JsonObject { ["icon"] = "💡" });
        Add(t, BlockTypes.Paragraph, tip, RichText.Plain("More inside the tip"));
        var toggle = Add(t, BlockTypes.Toggle, page, RichText.Plain("Show more"));
        Add(t, BlockTypes.Paragraph, toggle, RichText.Plain("Hidden text"));
        var th = Add(t, BlockTypes.ToggleHeading2, page, RichText.Plain("Folded section"));
        Add(t, BlockTypes.Bulleted, th, RichText.Plain("Inside"));
        Add(t, BlockTypes.Code, page, RichText.Plain("Get-ChildItem\nWrite-Host \"hi\""), new JsonObject { ["language"] = "powershell" });
        Add(t, BlockTypes.Equation, page, null, new JsonObject { ["expression"] = @"\frac{a}{b}" });
        Add(t, BlockTypes.Divider, page);
        var table = Add(t, BlockTypes.Table, page, null, new JsonObject { ["columns"] = 2, ["header_row"] = true });
        Add(t, BlockTypes.TableRow, table, null, new JsonObject { ["cells"] = new JsonArray("Key", "Value") });
        Add(t, BlockTypes.TableRow, table, null, new JsonObject { ["cells"] = new JsonArray("a|b", "1") });
        Add(t, BlockTypes.Image, page, null, new JsonObject { ["src"] = img.Reference, ["name"] = "diagram one.png" });
        Add(t, BlockTypes.Bookmark, page, null, new JsonObject { ["url"] = "https://example.org" });
        Add(t, BlockTypes.Paragraph, page); // an empty line between blocks
        Add(t, BlockTypes.LinkToPage, page, null, new JsonObject { ["page"] = sub });
        t.Editor.Commit(Ops.CreatePage(page, ws.Blocks.KeyAtEnd(page), "Notes: draft?", id: sub));
        Add(t, BlockTypes.Paragraph, sub, RichText.From(new TextSpan("Back to "), new TextSpan("Project plan", Mention: page)));
        var meta = ws.Blocks.GetPageMeta(page)!;
        t.Editor.Commit([new SetPageMeta(page, meta with { Icon = "🚀", Cover = img.Reference })]);
        return (page, sub, img.Reference);
    }

    [Fact]
    public void Page_ExportedToMarkdown_AndImported_KeepsEveryBlockLinkAndPicture()
    {
        using var source = new TestVault();
        var (page, sub, _) = Build(source);
        var work = Work();
        var zip = Path.Combine(work, "export.zip");
        var result = new MarkdownExportService(source.Ws).ExportPage(page, zip, includeSubpages: true);
        Assert.Equal(2, result.Pages);
        Assert.Equal(1, result.Files); // the picture is used twice (cover and block) and stored once

        using (var archive = ZipFile.OpenRead(zip))
        {
            var names = archive.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            Assert.Contains("Project plan.md", names);
            Assert.Contains("Project plan/Notes draft.md", names); // ':' and '?' are not allowed in Windows file names
            Assert.Contains("assets/diagram one.png", names);
            using var reader = new StreamReader(archive.GetEntry("Project plan.md")!.Open());
            var md = reader.ReadToEnd();
            Assert.StartsWith("---\ntitle: \"Project plan\"\nicon: \"🚀\"\ncover: \"assets/diagram one.png\"\n---", md);
            Assert.Contains("> [!TIP]", md);
            Assert.Contains("> [!NOTE] 🔥", md);
            Assert.Contains("<details>", md);
            Assert.Contains("<summary>## Folded section</summary>", md);
            Assert.Contains("```powershell", md);
            Assert.Contains("| Key | Value |", md);
            Assert.Contains("![diagram one.png](assets/diagram%20one.png)", md);
            Assert.Contains("[Notes](Project%20plan/Notes%20draft.md)", md);
            Assert.Contains("- [x] Done task", md);
            Assert.Contains("- [ ] Open task", md);
        }

        using var target = new TestVault();
        var imported = new MarkdownImportService(target.Ws, target.Editor).ImportFiles(Extract(zip, work));
        var root = Assert.Single(imported.RootIds);
        Assert.Equal("Project plan", target.Ws.Blocks.GetTitle(root));
        var meta = target.Ws.Blocks.GetPageMeta(root)!;
        Assert.Equal("🚀", meta.Icon);
        Assert.StartsWith("asset:", meta.Cover);

        // same blocks in the same order; asset references are content hashes, so they are equal across vaults
        var expected = Shape(source.Ws, page).Select(s => s.Replace(sub, "SUB")).ToList();
        var newSub = target.Ws.Blocks.GetChildren(root).Single(b => b.Type == BlockTypes.Page).Id;
        var actual = Shape(target.Ws, root).Select(s => s.Replace(newSub, "SUB")).ToList();
        Assert.Equal(expected, actual);

        // the mention and the link-to-page point at the imported subpage; the subpage links back
        var para = target.Ws.Blocks.GetChildren(root).First(b => b.Type == BlockTypes.Paragraph);
        Assert.Equal(newSub, para.Content.Spans.Single(s => s.Mention is not null).Mention);
        Assert.Equal(newSub, PageLinks.TargetOf(target.Ws.Blocks.GetChildren(root).Single(b => b.Type == BlockTypes.LinkToPage)));
        Assert.Equal("Notes: draft?", target.Ws.Blocks.GetTitle(newSub));
        var back = target.Ws.Blocks.GetChildren(newSub).Single();
        Assert.Equal(root, back.Content.Spans.Single(s => s.Mention is not null).Mention);
        // marks survive
        Assert.Contains(para.Content.Spans, s => s.Text == "Bold" && s.EffectiveMarks.Bold);
        Assert.Contains(para.Content.Spans, s => s.Text == "gone" && s.EffectiveMarks.Strike);
        Assert.Contains(para.Content.Spans, s => s.Text == "code()" && s.EffectiveMarks.Code);
        Assert.Contains(para.Content.Spans, s => s.EffectiveMarks.Link == "https://skalda.app");
        // the whole import is one undo step
        Assert.True(target.Editor.Undo());
        Assert.Null(target.Ws.Blocks.Get(root));
    }

    /// <summary>Unzips the export and returns its top-level .md files.</summary>
    private static List<string> Extract(string zip, string work)
    {
        var dir = Path.Combine(work, "unzipped");
        ZipFile.ExtractToDirectory(zip, dir);
        return [.. Directory.GetFiles(dir, "*.md")];
    }

    [Fact]
    public void SinglePage_WithoutPictures_IsOneMarkdownFile_AndAPageWithPicturesNeedsAFolder()
    {
        using var v = new TestVault();
        var plain = v.Page("Plain");
        v.Para(plain, "Just text");
        var svc = new MarkdownExportService(v.Ws);
        Assert.False(svc.UsesAssets(plain, includeSubpages: false));
        var file = Path.Combine(Work(), "plain.md");
        var r = new MarkdownExportService(v.Ws).ExportPage(plain, file, includeSubpages: false);
        Assert.True(r.IsSingleFile);
        Assert.Contains("Just text", File.ReadAllText(file));

        var (rich, _, _) = Build(v);
        Assert.True(new MarkdownExportService(v.Ws).UsesAssets(rich, includeSubpages: false));
        Assert.Throws<InvalidOperationException>(() => new MarkdownExportService(v.Ws).ExportPage(rich, Path.Combine(Work(), "rich.md"), includeSubpages: false));
        var folder = Path.Combine(Work(), "rich");
        var r2 = new MarkdownExportService(v.Ws).ExportPage(rich, folder, includeSubpages: false);
        Assert.False(r2.IsSingleFile);
        Assert.True(File.Exists(Path.Combine(folder, "Project plan.md")));
        Assert.True(File.Exists(Path.Combine(folder, "assets", "diagram one.png")));
        Assert.False(Directory.Exists(Path.Combine(folder, "Project plan"))); // subpages were not asked for
    }

    [Fact]
    public void Workspace_Export_WritesEveryRootPage_AndADatabaseAsATableWithCards()
    {
        using var v = new TestVault();
        var a = v.Page("Alpha");
        v.Page("CON"); // a reserved device name
        v.Page("Alpha"); // the same title twice
        var db = v.Ws.Databases.CreateDatabase(v.Editor, a, v.Ws.Blocks.KeyAtEnd(a), "Tasks", inline: true);
        var pts = v.Ws.Databases.AddProperty(v.Editor, db.DatabaseId, "Points", Skalda.Core.Databases.PropertyTypes.Number);
        v.Ws.Databases.CreateRow(v.Editor, db.DatabaseId, "First", new Dictionary<string, JsonNode?> { [pts] = Skalda.Core.Databases.Cells.Number(3) });
        var dir = Path.Combine(Work(), "all");
        var r = new MarkdownExportService(v.Ws).ExportWorkspace(dir);
        Assert.Equal(1, r.Databases);
        Assert.True(File.Exists(Path.Combine(dir, "Alpha.md")));
        Assert.True(File.Exists(Path.Combine(dir, "Alpha (2).md")));
        Assert.True(File.Exists(Path.Combine(dir, "_CON.md")));
        var dbFile = File.ReadAllText(Path.Combine(dir, "Alpha", "Tasks.md"));
        Assert.Contains("| Name | Points |", dbFile);
        Assert.Contains("[First](Tasks/First.md)", dbFile);
        var card = File.ReadAllText(Path.Combine(dir, "Alpha", "Tasks", "First.md"));
        Assert.Contains("\"Points\": \"3\"", card);
    }

    [Fact]
    public void Folder_Import_KeepsTheHierarchy_ResolvesLinksWikiLinksAndImages_WithFrontMatter()
    {
        var dir = Path.Combine(Work(), "Vault");
        Directory.CreateDirectory(Path.Combine(dir, "Projects", "Skalda"));
        Directory.CreateDirectory(Path.Combine(dir, "attachments"));
        Directory.CreateDirectory(Path.Combine(dir, ".obsidian"));
        File.WriteAllText(Path.Combine(dir, ".obsidian", "app.md"), "# not a note");
        File.WriteAllBytes(Path.Combine(dir, "attachments", "logo.png"), NotionFixtures.Png);
        File.WriteAllText(Path.Combine(dir, "Home.md"), """
            ---
            title: Start here
            icon: 🏠
            tags: [inbox, "daily"]
            aliases:
              - Main
            ---
            Welcome. See [the plan](Projects/Skalda/Plan.md) and [[Ideas|my ideas]] or [[Missing page]].

            > [!WARNING]
            > Careful now
            >
            > - nested item

            <details><summary>Open me</summary>

            Hidden **bold**

            </details>

            ![[logo.png]]

            ![Logo again](./attachments/logo.png)

            | A | B |
            |---|:-:|
            | 1 | 2 |

            - [ ] todo
                - [x] nested done

            1. first
            2. second
            """);
        File.WriteAllText(Path.Combine(dir, "Ideas.md"), "# Ideas\n\nBack to [[Main]].\n");
        File.WriteAllText(Path.Combine(dir, "Projects.md"), "Folder note of Projects.\n");
        File.WriteAllText(Path.Combine(dir, "Projects", "Skalda", "Plan.md"), "## Steps\n\n```powershell\nGet-Date\n```\n\n---\n\nEnd.\n");

        using var v = new TestVault();
        var r = new MarkdownImportService(v.Ws, v.Editor).ImportFolder(dir);
        var vault = Assert.Single(r.RootIds);
        Assert.Equal("Vault", v.Ws.Blocks.GetTitle(vault));
        Assert.Equal(6, r.Pages); // Vault, Start here, Ideas, Projects (folder + its note), Skalda (a folder without a note), Plan
        var pages = v.Ws.Blocks.GetChildren(vault).Where(b => b.IsPageLike).Select(b => v.Ws.Blocks.GetTitle(b.Id)).ToList();
        Assert.Equal(["Start here", "Ideas", "Projects"], pages);

        var home = v.Ws.Blocks.GetChildren(vault).First(b => v.Ws.Blocks.GetTitle(b.Id) == "Start here");
        var homeMeta = v.Ws.Blocks.GetPageMeta(home.Id)!;
        Assert.Equal("🏠", homeMeta.Icon);
        Assert.Equal(["inbox", "daily"], (home.Props["tags"] as JsonArray)!.Select(x => x!.GetValue<string>()));
        var blocks = v.Ws.Blocks.GetChildren(home.Id);
        var welcome = blocks[0];
        var projects = v.Ws.Blocks.GetChildren(vault).First(b => v.Ws.Blocks.GetTitle(b.Id) == "Projects");
        var skalda = v.Ws.Blocks.GetChildren(projects.Id).Single(b => b.IsPageLike);
        Assert.Equal("Skalda", v.Ws.Blocks.GetTitle(skalda.Id));
        var plan = v.Ws.Blocks.GetChildren(skalda.Id).Single(b => b.IsPageLike);
        Assert.Equal("Plan", v.Ws.Blocks.GetTitle(plan.Id));
        var ideas = v.Ws.Blocks.GetChildren(vault).First(b => v.Ws.Blocks.GetTitle(b.Id) == "Ideas");
        Assert.Contains(welcome.Content.Spans, s => s.Text == "the plan" && s.Mention == plan.Id);
        Assert.Contains(welcome.Content.Spans, s => s.Text == "my ideas" && s.Mention == ideas.Id);
        Assert.DoesNotContain(welcome.Content.Spans, s => s.Text.Contains("Missing") && s.Mention is not null);
        Assert.Contains("or Missing page.", welcome.Content.PlainText);
        Assert.Equal(home.Id, v.Ws.Blocks.GetChildren(ideas.Id).Single().Content.Spans.Single(s => s.Mention is not null).Mention); // alias "Main"

        var types = blocks.Select(b => b.Type).ToList();
        Assert.Equal([BlockTypes.Paragraph, BlockTypes.Callout, BlockTypes.Toggle, BlockTypes.Image, BlockTypes.Image, BlockTypes.Table,
            BlockTypes.Todo, BlockTypes.Numbered, BlockTypes.Numbered], types);
        var callout = blocks[1];
        Assert.Equal("⚠️", callout.Props["icon"]!.GetValue<string>());
        Assert.Equal("Careful now", callout.Content.PlainText);
        Assert.Equal(BlockTypes.Bulleted, v.Ws.Blocks.GetChildren(callout.Id).Single().Type);
        Assert.Equal("Open me", blocks[2].Content.PlainText);
        Assert.Contains(v.Ws.Blocks.GetChildren(blocks[2].Id).Single().Content.Spans, s => s.Text == "bold" && s.EffectiveMarks.Bold);
        // both pictures are the same file: one asset
        Assert.Equal(blocks[3].Props["src"]!.GetValue<string>(), blocks[4].Props["src"]!.GetValue<string>());
        Assert.Equal("Logo again", blocks[4].Props["caption"]!.GetValue<string>());
        Assert.Equal(1, r.Files);
        Assert.Equal(2, v.Ws.Blocks.GetChildren(blocks[5].Id).Count);
        Assert.True(v.Ws.Blocks.GetChildren(blocks[6].Id).Single().Props["checked"]!.GetValue<bool>());
        Assert.Equal("powershell", v.Ws.Blocks.GetChildren(plan.Id).Single(b => b.Type == BlockTypes.Code).Props["language"]!.GetValue<string>());
        Assert.Equal("Folder note of Projects.", v.Ws.Blocks.GetChildren(projects.Id).First().Content.PlainText);
    }

    [Fact]
    public void Files_Import_TakesSeveralFiles_AndIgnoresOtherFiles()
    {
        var dir = Work();
        var a = Path.Combine(dir, "a.md");
        var b = Path.Combine(dir, "b.markdown");
        var c = Path.Combine(dir, "c.txt");
        File.WriteAllText(a, "Links to [B](b.markdown)");
        File.WriteAllText(b, "# Bee\n\ntext");
        File.WriteAllText(c, "not markdown");
        using var v = new TestVault();
        var r = new MarkdownImportService(v.Ws, v.Editor).ImportPaths([a, b, c]);
        Assert.Equal(2, r.RootIds.Count);
        Assert.Equal("Bee", v.Ws.Blocks.GetTitle(r.RootIds[1]));
        Assert.Single(r.Warnings, w => w.Contains("c.txt"));
        var link = v.Ws.Blocks.GetChildren(r.RootIds[0]).Single();
        Assert.Equal(r.RootIds[1], link.Content.Spans.Single(s => s.Mention is not null).Mention);
        Assert.Throws<InvalidDataException>(() => new MarkdownImportService(v.Ws, v.Editor).ImportPaths([c]));
    }

    [Theory]
    [InlineData("a<b>c:d\"e/f\\g|h?i*j", "a b c d e f g h i j")]
    [InlineData("trailing dots...", "trailing dots")]
    [InlineData("   ", "Untitled")]
    [InlineData("nul", "_nul")]
    [InlineData("COM1.txt", "_COM1.txt")]
    public void FileNames_AreSafeOnWindows(string title, string expected) => Assert.Equal(expected, MarkdownExportService.SafeFileName(title));

    [Fact]
    public void Frontmatter_ReadsQuotedListsAndIgnoresAFileWithoutIt()
    {
        var (meta, body) = Frontmatter.Split("---\ntitle: \"A \\\"quoted\\\" title\"\ntags:\n  - x\n  - 'y z'\ncover: gradient:3 # comment\n---\n# Body\n");
        Assert.Equal("A \"quoted\" title", meta.Text("title"));
        Assert.Equal(["x", "y z"], meta.List("tags"));
        Assert.Equal("gradient:3", meta.Text("cover"));
        Assert.Equal("# Body\n", body);
        var (none, all) = Frontmatter.Split("# Title\n---\ntext");
        Assert.True(none.IsEmpty);
        Assert.Equal("# Title\n---\ntext", all);
    }

    [Fact]
    public void WinData13_MarkdownPreservesSchemaInkUnderlineAndAppearance()
    {
        using var v = new TestVault();
        var page = v.Page("Source");
        var meta = new PageMeta("Source", Font: "serif", Background: "#abcdef", HeadingSpacing: "compact", SmallText: true, FullWidth: true);
        v.Editor.Commit(new SetPageMeta(page, meta));
        Add(v, BlockTypes.Paragraph, page, RichText.From(new TextSpan("marked", new Marks(Underline: true))));
        var asset = v.Ws.Assets.Import(new MemoryStream(NotionFixtures.Png), "drawing.png");
        Add(v, BlockTypes.Ink, page, props: new JsonObject { ["hash"] = asset.Hash });
        var db = v.Ws.Databases;
        var id = db.CreateDatabase(v.Editor, page, v.Ws.Blocks.KeyAtEnd(page), "Tasks").DatabaseId;
        var col = db.AddProperty(v.Editor, id, "Points", Skalda.Core.Databases.PropertyTypes.Number);
        db.CreateRow(v.Editor, id, "Card", new Dictionary<string, JsonNode?> { [col] = Skalda.Core.Databases.Cells.Number(3) });
        var dir = Path.Combine(v.Root, "markdown");
        new MarkdownExportService(v.Ws).ExportWorkspace(dir);
        using var dest = new TestVault();
        new MarkdownImportService(dest.Ws, dest.Editor).ImportFolder(dir);
        var root = dest.Ws.Blocks.GetPageTree().Single(p => p.Title == "Source");
        Assert.Equal(meta, dest.Ws.Blocks.GetPageMeta(root.Id));
        var children = dest.Ws.Blocks.GetChildren(root.Id);
        Assert.True(children.Single(b => b.Type == BlockTypes.Paragraph).Content.Spans.Single().EffectiveMarks.Underline);
        Assert.Equal(asset.Hash, children.Single(b => b.Type == BlockTypes.Ink).Props["hash"]!.GetValue<string>());
        Assert.NotNull(dest.Ws.Assets.Get(asset.Hash));
        var restored = children.Single(b => b.Type == BlockTypes.Database).Id;
        var tables = dest.Ws.Databases;
        Assert.Single(tables.GetViews(restored));
        var points = tables.GetProperties(restored).Single(p => p.Name == "Points");
        Assert.Equal("3", tables.GetValueJson(tables.GetRows(restored).Single().PageId, points.Id));
    }
}
