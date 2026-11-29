using System.Diagnostics;
using System.Text.Json;
using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.UI.Tests;

/// <summary>
/// Layout audit on virtual screens from 720p to 16K. Skalda.exe is started with <c>--viewport WxH@S</c> (physical pixels and
/// Windows scale in percent) and <c>--audit-out</c>: it walks the live visual tree of every screen (pages, all six database
/// views, the eight settings pages, search, trash, the floating sidebar) and reports text that is cut off, controls that
/// overlap, content outside the window, and click targets under 32×32. The test fails on any finding.
/// </summary>
[Collection("UI")]
public class ResolutionAuditTests
{
    // 720p ... 16K. DPI 100-200% at the common sizes, 250-400% on 8K/16K, and 16K at 100% (needs the UI zoom).
    public static IEnumerable<object[]> Screens() =>
    [
        ["1024x600@100"],
        ["1280x720@100"], ["1280x720@125"],
        ["1920x1080@100"], ["1920x1080@125"], ["1920x1080@150"], ["1920x1080@175"], ["1920x1080@200"],
        ["3840x2160@100"], ["3840x2160@125"], ["3840x2160@150"], ["3840x2160@175"], ["3840x2160@200"],
        ["7680x4320@100"], ["7680x4320@250"], ["7680x4320@300"],
        ["15360x8640@100"], ["15360x8640@300"], ["15360x8640@400"],
    ];

    [Theory, MemberData(nameof(Screens))]
    public void EveryScreen_HasNoClippedTextOverlapOrOffscreenControls(string viewport) => AssertClean(RunAudit(viewport, "en-US"), viewport);

    // The longest strings live in German and Russian; Arabic mirrors the layout; Japanese has no spaces to wrap at.
    [Theory]
    [InlineData("ru-RU", "1280x720@100"), InlineData("de-DE", "1280x720@100"), InlineData("ar-SA", "1280x720@100"), InlineData("ja-JP", "1280x720@100"),
     InlineData("ru-RU", "1024x600@100"), InlineData("de-DE", "1024x600@100"), InlineData("ar-SA", "1920x1080@100"), InlineData("fr-FR", "1920x1080@100")]
    public void LongLanguages_FitOnSmallScreens(string language, string viewport) => AssertClean(RunAudit(viewport, language), $"{language} {viewport}");

    [Fact]
    public void Audit_CoversEveryScreenOfTheApp()
    {
        using var report = RunAudit("1280x720@100", "en-US");
        var names = report.RootElement.GetProperty("scenarios").EnumerateArray().Select(s => s.GetProperty("name").GetString()!).ToList();
        foreach (var expected in new[]
                 {
                     "main", "search", "trash", "sidebar-overlay",
                     "settings:General", "settings:Appearance", "settings:Accounts", "settings:Storage",
                     "settings:Collaboration", "settings:Calendar", "settings:Ai", "settings:About",
                     "db:table", "db:board", "db:gallery", "db:list", "db:calendar", "db:timeline",
                 })
            Assert.Contains(expected, names);
        Assert.Contains(names, n => n.StartsWith("page:Layout lab", StringComparison.Ordinal));
        Assert.Equal("Compact", report.RootElement.GetProperty("mode").GetString());
        Assert.All(report.RootElement.GetProperty("scenarios").EnumerateArray(), s => Assert.True(s.GetProperty("elements").GetInt32() > 20, "a screen was actually laid out"));
    }

    [Theory]
    [InlineData("1280x720@100", "Compact", 1.0), InlineData("1920x1080@100", "Standard", 1.0), InlineData("3840x2160@150", "Expanded", 1.0),
     InlineData("3840x2160@100", "Ultra", 1.0), InlineData("7680x4320@250", "Expanded", 1.0), InlineData("15360x8640@100", "Ultra", 4.0), InlineData("15360x8640@400", "Ultra", 1.0)]
    public void LayoutMode_FollowsTheEffectiveSize(string viewport, string mode, double zoom)
    {
        using var report = RunAudit(viewport, "en-US");
        Assert.Equal(mode, report.RootElement.GetProperty("mode").GetString());
        Assert.Equal(zoom, report.RootElement.GetProperty("uiZoom").GetDouble(), 2);
    }

    /// <summary>Writes the audit vault to %TEMP%\skalda-audit-seed so a developer can run the app against it (SKALDA_SEED_AUDIT=1).</summary>
    [Fact]
    public void SeedForManualAudit()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_SEED_AUDIT") != "1") return;
        var root = Path.Combine(Path.GetTempPath(), "skalda-audit-seed");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        SeedVault(root);
    }

    // ------------------------------------------------------------------ plumbing

    private static void AssertClean(JsonDocument report, string what)
    {
        using (report)
        {
            var issues = new List<string>();
            foreach (var s in report.RootElement.GetProperty("scenarios").EnumerateArray())
                foreach (var i in s.GetProperty("issues").EnumerateArray())
                    issues.Add($"[{s.GetProperty("name").GetString()}] {i.GetProperty("kind").GetString()} {i.GetProperty("type").GetString()}: {i.GetProperty("element").GetString()} " +
                               $"@({i.GetProperty("x").GetDouble():0},{i.GetProperty("y").GetDouble():0}) {i.GetProperty("w").GetDouble():0}x{i.GetProperty("h").GetDouble():0}");
            Assert.True(issues.Count == 0, $"{what}: {issues.Count} layout problem(s):\n" + string.Join("\n", issues.Take(25)));
        }
    }

    private static JsonDocument RunAudit(string viewport, string language)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            SeedVault(root);
            var report = Path.Combine(root, "audit.json");
            var exe = AppSession.LocateExe();
            var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! };
            foreach (var a in new[] { "--vault", Path.Combine(root, "vault"), "--settings-dir", Path.Combine(root, "settings"), "--language", language, "--viewport", viewport, "--audit-out", report })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            try
            {
                var deadline = DateTime.UtcNow.AddSeconds(150);
                while (!File.Exists(report) && !p.HasExited && DateTime.UtcNow < deadline) Thread.Sleep(250);
                Assert.True(File.Exists(report), $"the audit produced no report for {viewport} (app exited: {p.HasExited})");
                return JsonDocument.Parse(File.ReadAllText(report));
            }
            finally
            {
                if (!p.HasExited) { p.Kill(true); p.WaitForExit(5000); }
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>A vault with a Tasks database in all six views, and a page that uses most block types, columns and a table.</summary>
    internal static void SeedVault(string root)
    {
        DatabaseProbe.SeedTasks(root);
        using var ws = Workspace.Open(Path.Combine(root, "vault"));
        var ed = ws.CreateEditor();
        var db = ws.Blocks.GetPageTree().First(p => p.Title == "Tasks").Id;
        foreach (var type in new[] { ViewTypes.Board, ViewTypes.Gallery, ViewTypes.List, ViewTypes.Calendar, ViewTypes.Timeline })
            ws.Databases.AddView(ed, db, type, type);

        var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Layout lab: a deliberately long page title that has to wrap without breaking the layout of the window", "🧪");
        var id = page.Block.Id;
        var k = FractionalIndex.Sequence(null, null, 14);
        const string longText = "A long paragraph that keeps going so that it must wrap at every window width, including the narrowest one, without ever being cut off or running under another control. ";
        var ops = new List<Operation>
        {
            page,
            Ops.CreateBlock(BlockTypes.Heading1, id, k[0], RichText.Plain("Heading one")),
            Ops.Paragraph(id, k[1], longText + longText),
            Ops.CreateBlock(BlockTypes.Todo, id, k[2], RichText.Plain("A to-do item with some text")),
            Ops.CreateBlock(BlockTypes.Bulleted, id, k[3], RichText.Plain("A bulleted item " + longText)),
            Ops.CreateBlock(BlockTypes.Quote, id, k[4], RichText.Plain("A quote")),
            Ops.CreateBlock(BlockTypes.Callout, id, k[5], RichText.Plain("A callout " + longText)),
            Ops.CreateBlock(BlockTypes.Code, id, k[6], RichText.Plain("var x = 1;"), new System.Text.Json.Nodes.JsonObject { ["language"] = "c#" }),
        };
        var columns = Ids.New();
        ops.Add(Ops.CreateBlock(BlockTypes.ColumnList, id, k[7], id: columns));
        var colKeys = FractionalIndex.Sequence(null, null, 3);
        for (var c = 0; c < 3; c++)
        {
            var col = Ids.New();
            ops.Add(Ops.CreateBlock(BlockTypes.Column, columns, colKeys[c], props: new System.Text.Json.Nodes.JsonObject { ["ratio"] = 1.0 / 3 }, id: col));
            ops.Add(Ops.Paragraph(col, "V", $"Column {c + 1}: " + longText));
        }
        var table = Ids.New();
        ops.Add(Ops.CreateBlock(BlockTypes.Table, id, k[8], props: BlockCommands.PropsFor(BlockTypes.Table), id: table));
        foreach (var rk in FractionalIndex.Sequence(null, null, 2))
            ops.Add(Ops.CreateBlock(BlockTypes.TableRow, table, rk, props: new System.Text.Json.Nodes.JsonObject { ["cells"] = new System.Text.Json.Nodes.JsonArray("cell", "cell") }));
        ops.Add(Ops.CreateBlock(BlockTypes.Divider, id, k[9]));
        ed.Commit(ops);
    }
}
