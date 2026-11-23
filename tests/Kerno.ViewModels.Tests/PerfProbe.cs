using System.Diagnostics;
using System.Text.Json.Nodes;
using Kerno.Core;
using Kerno.Core.Databases;
using Kerno.Core.Editing;
using Kerno.Core.Model;
using Kerno.Core.Ordering;
using Xunit.Abstractions;

namespace Kerno.ViewModels.Tests;

/// <summary>
/// Timings on a large vault: a 2,000-block page, a 5,000-row database and 1,000 searchable pages.
/// Opt-in (KERNO_PERF=1) because it takes about a minute. With KERNO_PERF_VAULT=&lt;folder&gt; the vault is kept
/// there for a manual or UI check (the folder must not exist yet).
/// </summary>
public class PerfProbe(ITestOutputHelper output)
{
    private static int Env(string name, int fallback) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) ? v : fallback;
    private static readonly int PageBlocks = Env("KERNO_PERF_BLOCKS", 2000), Rows = Env("KERNO_PERF_ROWS", 5000), SearchPages = Env("KERNO_PERF_PAGES", 1000);

    private double Time(string label, Action work, int repeat = 1)
    {
        work(); // warm-up
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < repeat; i++) work();
        var ms = sw.Elapsed.TotalMilliseconds / repeat;
        output.WriteLine($"PERF {label}: {ms:F1} ms");
        Console.WriteLine($"PERF {label}: {ms:F1} ms");
        return ms;
    }

    [Fact]
    public void LargeVault()
    {
        if (Environment.GetEnvironmentVariable("KERNO_PERF") != "1") return;
        var keep = Environment.GetEnvironmentVariable("KERNO_PERF_VAULT");
        var root = keep ?? Path.Combine(Path.GetTempPath(), "kerno-perf", Guid.NewGuid().ToString("N"));
        if (Directory.Exists(root)) throw new InvalidOperationException($"{root} already exists");
        var vault = Path.Combine(root, "vault");
        var results = new Dictionary<string, double>();

        try
        {
            var build = Stopwatch.StartNew();
            string bigPage, dbPage, dbId, points, priority, done;
            using (var ws = Workspace.Create(vault, "Perf"))
            {
                var ed = ws.CreateEditor();
                var p = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Big page");
                ed.Commit(p);
                bigPage = p.Block.Id;
                // One batch with increasing keys: the sort keys only need to be ordered.
                var ops = new List<Operation>();
                var keys = FractionalIndex.Sequence(null, null, PageBlocks);
                for (var i = 0; i < PageBlocks; i++)
                {
                    var key = keys[i];
                    ops.Add(i % 10 == 0
                        ? Ops.CreateBlock("heading_2", bigPage, key, RichText.Plain($"Section {i / 10}"))
                        : Ops.Paragraph(bigPage, key, $"Paragraph {i}: the quick brown fox jumps over the lazy dog, lorem ipsum dolor sit amet."));
                }
                ed.Commit(ops);

                var d = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Tasks page");
                ed.Commit(d);
                dbPage = d.Block.Id;
                var db = ws.Databases.CreateDatabase(ed, dbPage, "V", "Tasks", inline: true);
                dbId = db.DatabaseId;
                priority = ws.Databases.AddProperty(ed, dbId, "Priority", PropertyTypes.Select, PropertyConfig.Options("High", "Medium", "Low"));
                points = ws.Databases.AddProperty(ed, dbId, "Points", PropertyTypes.Number);
                done = ws.Databases.AddProperty(ed, dbId, "Done", PropertyTypes.Checkbox);
                var due = ws.Databases.AddProperty(ed, dbId, "Due", PropertyTypes.Date);
                ws.Databases.AddProperty(ed, dbId, "Double", PropertyTypes.Formula, PropertyConfig.Formula("prop(\"Points\") * 2"));
                var opts = new[] { "High", "Medium", "Low" }.Select(n => ws.Databases.GetProperty(priority)!.FindOption(n)!.Id).ToArray();
                ed.Group("rows", () =>
                {
                    for (var i = 0; i < Rows; i++)
                    {
                        ws.Databases.CreateRow(ed, dbId, $"Task {i}", new Dictionary<string, JsonNode?>
                        {
                            [priority] = Cells.Option(opts[i % 3]),
                            [points] = Cells.Number(i % 13),
                            [done] = Cells.Checkbox(i % 4 == 0),
                            [due] = Cells.Date(new DateTime(2027, 1, 1).AddDays(i % 365)),
                        });
                    }
                });

                ed.Group("search pages", () =>
                {
                    for (var i = 0; i < SearchPages; i++)
                    {
                        var sp = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), $"Note {i}");
                        ed.Commit(sp);
                        ed.Commit(
                            Ops.Paragraph(sp.Block.Id, keys[0], $"Meeting notes {i} about project kestrel{i % 50}"),
                            Ops.Paragraph(sp.Block.Id, keys[1], "Lorem ipsum dolor sit amet, consectetur adipiscing elit."),
                            Ops.Paragraph(sp.Block.Id, keys[2], "Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua."));
                    }
                });
                ws.Databases.TimeZone = TimeZoneInfo.Utc;

                Time("  part: load rows+values only", () => ws.Databases.GetRows(dbId), 5);
                results["query 5k rows, no view"] = Time("query 5k rows (no filter)", () => ws.Databases.Query(dbId, new ViewConfig()), 5);
                results["query 5k filter+sort"] = Time("query 5k rows filter+sort", () => ws.Databases.Query(dbId, new ViewConfig
                {
                    Filter = Filters.Where(points, FilterOps.GreaterThan, 5),
                    Sorts = [new SortSpec(points, SortSpec.Descending)],
                }), 5);
                results["query 5k group"] = Time("query 5k rows grouped by select", () => ws.Databases.Query(dbId, new ViewConfig
                {
                    Group = new GroupSpec { Property = priority },
                }), 5);
                results["query 5k formula sort"] = Time("query 5k rows sorted by formula", () =>
                {
                    var f = ws.Databases.GetProperties(dbId).Single(x => x.Name == "Double").Id;
                    ws.Databases.Query(dbId, new ViewConfig { Sorts = [new SortSpec(f)] });
                }, 5);
                results["search"] = Time("search 'kestrel7' over 1k pages + 2k blocks", () => ws.Search.Search("kestrel7"), 10);
                results["search prefix"] = Time("search 'lor' (common prefix)", () => ws.Search.Search("lor"), 10);
            }
            output.WriteLine($"PERF build vault: {build.Elapsed.TotalSeconds:F1} s");
            Console.WriteLine($"PERF build vault: {build.Elapsed.TotalSeconds:F1} s");

            var store = SettingsStore.InDirectory(Path.Combine(root, "settings"));
            var settings = store.Load();
            MainViewModel? main = null;
            results["open vault"] = Time("open vault + main VM", () =>
            {
                main?.Dispose();
                main = new MainViewModel(VaultLauncher.Open(vault, settings), settings, store, new FakeDialogs());
            }, 3);
            using var m = main!;

            results["open big page"] = Time("open 2,000-block page (VM)", () =>
            {
                m.OpenPage(bigPage);
                m.CloseTabCommand.Execute(m.SelectedTab);
            }, 3);
            m.OpenPage(bigPage);
            var editor = m.SelectedTab!.Editor;
            var last = editor.Blocks[^1];
            var n = 0;
            Time("  part: sidebar refresh", () => m.Sidebar.Refresh(), 10);
            Time("  part: editor refresh (2,000 blocks)", () => editor.Refresh(), 10);
            Time("  part: tab refresh", () => m.SelectedTab!.Refresh(), 10);
            results["keystroke"] = Time("keystroke + flush at end of 2,000-block page", () =>
            {
                var text = last.Content.InsertText(last.Content.Length(), "x");
                editor.TextChanged(last, text, text.Length());
                editor.FlushPending();
                n++;
            }, 50);
            results["enter"] = Time("Enter (new block) in 2,000-block page", () => editor.Enter(editor.Blocks[^1], editor.Blocks[^1].Content.Length()), 10);
            results["undo"] = Time("undo in 2,000-block page", () => m.UndoCommand.Execute(null), 10);

            results["open db page"] = Time("open page with 5k-row inline table (VM)", () =>
            {
                m.OpenPage(dbPage);
                m.CloseTabCommand.Execute(m.SelectedTab);
            }, 3);
            m.OpenPage(dbPage);
            var dbvm = m.SelectedTab!.Editor.Blocks.Single(b => b.IsInlineDatabase).Database!;
            var row = dbvm.Rows[0];
            results["db cell edit"] = Time("edit one number cell in 5k-row table (VM refresh)", () =>
                m.Workspace.Databases.SetValue(m.Editor, row.PageId, points, Cells.Number(n++)), 5);
        }
        finally
        {
            if (keep is null) try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
