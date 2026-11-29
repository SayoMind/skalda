using System.IO.Compression;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;

namespace Skalda.Core.Tests.NotionCompat;

public class NotionImportTests
{
    private static string Work() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "skalda-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static string PageByTitle(Workspace ws, string title) => ws.Blocks.GetPageTree().Single(p => p.Title == title).Id;

    private static List<(string Type, string Text)> Top(Workspace ws, string page) =>
        ws.Blocks.GetChildren(page).Select(b => (b.Type, b.IsPageLike ? ws.Blocks.GetTitle(b.Id) : b.Content.PlainText)).ToList();

    [Fact]
    public void MarkdownZip_ImportsPagesBlocksDatabaseAndFiles()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            var result = new NotionImporter(t.Ws, t.Editor).Import(NotionFixtures.MarkdownZip(work));
            Assert.Empty(result.Warnings);
            Assert.Equal(1, result.Databases);
            Assert.Equal(3, result.Rows);
            Assert.Equal(1, result.Files);

            var ws = t.Ws;
            var home = Assert.Single(result.RootIds);
            Assert.Equal("Home", ws.Blocks.GetTitle(home));
            var top = Top(ws, home);
            Assert.Equal(
            [
                BlockTypes.Paragraph, BlockTypes.Paragraph, BlockTypes.Heading2, BlockTypes.Bulleted, BlockTypes.Bulleted,
                BlockTypes.Numbered, BlockTypes.Numbered, BlockTypes.Todo, BlockTypes.Todo, BlockTypes.Quote, BlockTypes.Callout,
                BlockTypes.Code, BlockTypes.Equation, BlockTypes.Divider, BlockTypes.Table, BlockTypes.Image, BlockTypes.Database,
                BlockTypes.Page, BlockTypes.Bookmark, BlockTypes.Paragraph,
            ], top.Select(x => x.Type));

            var blocks = ws.Blocks.GetChildren(home);
            // inline marks, soft line break, link
            var first = blocks[0].Content;
            Assert.Equal("Welcome to Skalda and friends, with code, old and a link.\nSecond line of the same paragraph.", first.PlainText);
            Assert.Contains(first.Spans, s => s.Text == "Skalda" && s.EffectiveMarks.Bold);
            Assert.Contains(first.Spans, s => s.Text == "a link" && s.EffectiveMarks.Link == "https://example.org");
            // link to an exported page became a mention; $..$ an inline equation
            var sub = PageByTitle(ws, "Sub page");
            Assert.Contains(blocks[1].Content.Spans, s => s.Mention == sub && s.Text == "Sub page");
            Assert.Contains(blocks[1].Content.Spans, s => s.Equation == "E=mc^2");
            Assert.Single(ws.Search.GetBacklinks(sub));
            // nesting
            Assert.Equal(["Apple", "Pear"], ws.Blocks.GetChildren(blocks[3].Id).Select(b => b.Content.PlainText));
            Assert.True(blocks[8].Props["checked"]!.GetValue<bool>());
            var callout = blocks[10];
            Assert.Equal(("💡", "Remember the milk"), (callout.Props["icon"]!.GetValue<string>(), callout.Content.PlainText));
            Assert.Equal(("python", "print(\"hi\")\n\nx = 1"), (blocks[11].Props["language"]!.GetValue<string>(), blocks[11].Content.PlainText));
            Assert.Equal(@"\int_0^1 x\,dx", blocks[12].Props["expression"]!.GetValue<string>());
            var rows = ws.Blocks.GetChildren(blocks[14].Id);
            Assert.Equal(["Pears | plums", "5"], rows[2].Props["cells"]!.AsArray().Select(c => c!.GetValue<string>()));
            // image imported into the vault
            var asset = ws.Assets.Resolve(blocks[15].Props["src"]!.GetValue<string>());
            Assert.NotNull(asset);
            Assert.Equal(NotionFixtures.Png, File.ReadAllBytes(ws.Assets.GetPath(asset!)));
            Assert.Equal("https://skalda.app", blocks[18].Props["url"]!.GetValue<string>());
            Assert.Equal("Escaped *stars* and a [bracket].", blocks[19].Content.PlainText);
            // the subpage sits where its link was, and was not duplicated
            Assert.Equal(sub, blocks[17].Id);
            Assert.Single(ws.Blocks.GetPageTree(), p => p.Title == "Sub page");
            Assert.Equal("Nested content.", ws.Blocks.GetChildren(sub).Single().Content.PlainText);
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void Csv_InfersTypesAndValues_AndRowContent()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            new NotionImporter(t.Ws, t.Editor).Import(NotionFixtures.MarkdownExport(work));
            var db = t.Ws.Databases;
            var dbId = PageByTitle(t.Ws, "Tasks");
            Assert.True(t.Ws.Blocks.Get(dbId)!.Props["inline"]!.GetValue<bool>()); // linked from a page → inline
            var props = db.GetProperties(dbId).ToDictionary(p => p.Name);
            Assert.Equal(
                [PropertyTypes.Title, PropertyTypes.Status, PropertyTypes.Select, PropertyTypes.MultiSelect, PropertyTypes.Number, PropertyTypes.Date, PropertyTypes.Checkbox, PropertyTypes.Url],
                db.GetProperties(dbId).Select(p => p.Type));
            Assert.Equal("complete", props["Status"].Options.Single(o => o.Name == "Done").Group);

            var rows = db.GetRows(dbId);
            Assert.Equal(["Write docs", "Ship it", "Quoted, title"], rows.Select(r => r.Title)); // from _all.csv
            string V(string row, string prop) => db.GetValue(rows.Single(r => r.Title == row).PageId, props[prop].Id).ToPlainString();
            Assert.Equal("In progress", V("Write docs", "Status"));
            Assert.Equal("docs, ui", V("Write docs", "Tags"));
            Assert.Equal("1.5", V("Quoted, title", "Points"));
            Assert.Equal("2026-01-05 → 2026-01-08", V("Write docs", "Due"));
            Assert.Equal("2026-02-01T15:00", V("Ship it", "Due"));
            Assert.Equal("true", V("Ship it", "Done"));
            Assert.Equal("https://a.example", V("Write docs", "Website"));

            // row page content (property lines skipped)
            var row1 = rows.Single(r => r.Title == "Write docs").PageId;
            Assert.Equal(NotionFixtures.Row1Id.Length, row1.Length);
            Assert.Equal([(BlockTypes.Paragraph, "Row body text."), (BlockTypes.Todo, "subtask")], Top(t.Ws, row1));
            Assert.Empty(t.Ws.Blocks.GetChildren(rows.Single(r => r.Title == "Quoted, title").PageId));
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void Import_IsOneUndoStep()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            var before = t.Ws.Blocks.GetPageTree().Count;
            new NotionImporter(t.Ws, t.Editor).Import(NotionFixtures.MarkdownExport(work));
            Assert.Equal(before + 3, t.Ws.Blocks.GetPageTree().Count); // Home, Sub page, Tasks (rows are not in the tree)
            Assert.Equal("Import", t.Editor.UndoLabel);
            t.Editor.Undo();
            Assert.Equal(before, t.Ws.Blocks.GetPageTree().Count);
            t.Editor.Redo();
            Assert.Contains(t.Ws.Blocks.GetPageTree(), p => p.Title == "Tasks");
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void EditorGroup_RollsBackOnFailure()
    {
        using var t = new TestVault();
        var count = t.Ws.Blocks.GetPageTree().Count;
        Assert.Throws<InvalidOperationException>(() => t.Editor.Group("Bad", () =>
        {
            t.Editor.Commit(Ops.CreatePage(null, "V", "one"));
            t.Editor.Commit(Ops.CreatePage(null, "W", "two"));
            throw new InvalidOperationException("boom");
        }));
        Assert.Equal(count, t.Ws.Blocks.GetPageTree().Count);
        Assert.False(t.Editor.CanUndo);
    }

    [Fact]
    public void HtmlExport_ImportsBlocksDatabaseAndSubpages()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            var result = new NotionImporter(t.Ws, t.Editor).Import(NotionFixtures.HtmlExport(work));
            Assert.Empty(result.Warnings);
            var ws = t.Ws;
            var home = Assert.Single(result.RootIds);
            Assert.Equal(("Home", "🏠"), (ws.Blocks.GetTitle(home), ws.Blocks.GetPageMeta(home)!.Icon));
            var types = Top(ws, home).Select(x => x.Type).ToList();
            Assert.Equal(
            [
                BlockTypes.Heading2, BlockTypes.Paragraph, BlockTypes.Bulleted, BlockTypes.Bulleted, BlockTypes.Numbered, BlockTypes.Todo,
                BlockTypes.Toggle, BlockTypes.Quote, BlockTypes.Callout, BlockTypes.Code, BlockTypes.Divider, BlockTypes.Image,
                BlockTypes.Equation, BlockTypes.Page, BlockTypes.Table, BlockTypes.Database,
            ], types);
            var b = ws.Blocks.GetChildren(home);
            Assert.Equal("Section & more", b[0].Content.PlainText);
            var p = b[1].Content;
            Assert.Contains(p.Spans, s => s.Text == "bold" && s.EffectiveMarks.Bold);
            Assert.Contains(p.Spans, s => s.Text == "red" && s.EffectiveMarks.Color == "red");
            Assert.Contains(p.Spans, s => s.Mention == PageByTitle(ws, "Sub page"));
            Assert.Equal("Nested", ws.Blocks.GetChildren(b[2].Id).Single().Content.PlainText);
            Assert.True(b[5].Props["checked"]!.GetValue<bool>());
            Assert.Equal("Hidden text", ws.Blocks.GetChildren(b[6].Id).Single().Content.PlainText);
            Assert.Equal(("⚠️", "Careful now"), (b[8].Props["icon"]!.GetValue<string>(), b[8].Content.PlainText));
            Assert.Equal(("javascript", "let a = 1;\nlet b = 2;"), (b[9].Props["language"]!.GetValue<string>(), b[9].Content.PlainText.Replace("            ", "")));
            Assert.Equal("A photo", b[11].Props["caption"]!.GetValue<string>());
            Assert.Equal("a^2+b^2", b[12].Props["expression"]!.GetValue<string>());

            var db = b[15].Id;
            Assert.Equal("Tasks", ws.Blocks.GetTitle(db));
            var rows = ws.Databases.GetRows(db);
            Assert.Equal(["Write docs", "Ship it"], rows.Select(r => r.Title));
            Assert.Equal("Row content", ws.Blocks.GetChildren(rows[0].PageId).Single().Content.PlainText);
            var points = ws.Databases.GetProperties(db).Single(x => x.Name == "Points");
            Assert.Equal(PropertyTypes.Number, points.Type);
            // row pages were imported as rows, not duplicated as subpages
            Assert.DoesNotContain(ws.Blocks.GetPageTree(), x => x.Title == "Write docs");
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void ZipSlipEntries_AreSkipped()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            var zip = Path.Combine(work, "evil.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("../escaped.md").Open())) w.Write("# Escaped");
                using (var w = new StreamWriter(z.CreateEntry("Safe 1a2b3c4d5e6f708192a3b4c5d6e7f899.md").Open())) w.Write("# Safe\n\nok");
            }
            var r = new NotionImporter(t.Ws, t.Editor).Import(zip);
            Assert.Contains(r.Warnings, w => w.Contains("unsafe"));
            Assert.Equal("Safe", t.Ws.Blocks.GetTitle(Assert.Single(r.RootIds)));
            Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "escaped.md")));
        }
        finally { Directory.Delete(work, true); }
    }

    [Fact]
    public void OversizedArchive_IsRejected_BeforeAnythingIsImported()
    {
        using var t = new TestVault();
        var work = Work();
        try
        {
            var zip = Path.Combine(work, "big.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                using (var w = new StreamWriter(z.CreateEntry("Big 1a2b3c4d5e6f708192a3b4c5d6e7f877.md").Open())) w.Write("# Big\n\n" + new string('x', 5000));
            var before = t.Ws.Blocks.GetChildren(null).Count;
            var ex = Assert.Throws<InvalidDataException>(() => new NotionImporter(t.Ws, t.Editor) { MaxUnpackedBytes = 1000 }.Import(zip));
            Assert.Contains("more data than is allowed", ex.Message);
            Assert.Equal(before, t.Ws.Blocks.GetChildren(null).Count);
        }
        finally { Directory.Delete(work, true); }
    }

    [Theory]
    [InlineData("January 5, 2026", 2026, 1, 5, false)]
    [InlineData("February 1, 2026 3:00 PM", 2026, 2, 1, true)]
    [InlineData("2026/03/04", 2026, 3, 4, false)]
    public void CsvDates(string text, int y, int m, int d, bool time)
    {
        Assert.True(CsvSchema.TryDate(text, out var s, out _, out var t));
        Assert.Equal((new DateTime(y, m, d), time), (s.Date, t));
    }

    [Fact]
    public void Csv_ParsesQuotedFields()
    {
        var rows = Csv.Parse("﻿a,b\n\"x, y\",\"he said \"\"hi\"\"\"\n\"multi\nline\",z\n");
        Assert.Equal(["x, y", "he said \"hi\""], rows[1]);
        Assert.Equal(["multi\nline", "z"], rows[2]);
        Assert.Equal(rows, Csv.Parse(Csv.Write(rows)));
    }

    [Fact]
    public void NotionNames_SplitIds()
    {
        Assert.Equal(("Meeting notes", "1a2b3c4d5e6f708192a3b4c5d6e7f801"), NotionNames.Split("Meeting notes 1a2b3c4d5e6f708192a3b4c5d6e7f801"));
        Assert.Equal(("No id", null), NotionNames.Split("No id"));
        Assert.Equal("Tasks", NotionNames.TitleOf("x/Tasks 3a2b3c4d5e6f708192a3b4c5d6e7f803_all.csv"));
        Assert.Equal("a b c 1a2b", NotionNames.Stem("a/b:c", "1a2b"));
    }
}
