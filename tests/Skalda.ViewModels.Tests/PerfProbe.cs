using System.Diagnostics;
using System.Text.Json.Nodes;
using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Xunit.Abstractions;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// Timings on a large vault: a 2,000-block page, a 5,000-row database and 1,000 searchable pages.
/// Opt-in (SKALDA_PERF=1) because it takes about a minute. With SKALDA_PERF_VAULT=&lt;folder&gt; the vault is kept
/// there for a manual or UI check (the folder must not exist yet).
/// </summary>
public class PerfProbe(ITestOutputHelper output)
{
    private static int Env(string name, int fallback) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) ? v : fallback;
    private static readonly int PageBlocks = Env("SKALDA_PERF_BLOCKS", 2000), Rows = Env("SKALDA_PERF_ROWS", 5000), SearchPages = Env("SKALDA_PERF_PAGES", 1000);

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
        if (Environment.GetEnvironmentVariable("SKALDA_PERF") != "1") return;
        var keep = Environment.GetEnvironmentVariable("SKALDA_PERF_VAULT");
        var root = keep ?? Path.Combine(Path.GetTempPath(), "skalda-perf", Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void TabSwitchAndMemoryLeakCheck()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-perf-tabs-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vault = Path.Combine(root, "vault");
            var store = SettingsStore.InDirectory(Path.Combine(root, "settings"));
            var settings = store.Load();
            var ws = Workspace.Create(vault, "TabPerf");
            var ed = ws.CreateEditor();
            var pageIds = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                var p = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), $"Page {i}");
                ed.Commit(p);
                if (i == 1)
                {
                    var keys = FractionalIndex.Sequence(null, null, 150);
                    ed.Commit(keys.Select((k, idx) => Ops.Paragraph(p.Block.Id, k, $"Block {idx} content")).ToList());
                }
                pageIds.Add(p.Block.Id);
            }

            using var main = new MainViewModel(ws, settings, store, new FakeDialogs());
            foreach (var id in pageIds) main.OpenPage(id);

            // Warm-up + 100 tab switches across cached open tabs
            var perSwitchMs = RunTabSwitchLoop(main);
            output.WriteLine($"PERF 100 tab switches (VM): {perSwitchMs * 100.0:F1} ms total ({perSwitchMs:F3} ms/switch)");
            Assert.True(perSwitchMs < 15.0, $"Expected < 15 ms per VM tab switch, got {perSwitchMs:F2} ms");

            // 60 open/close cycles checking for ViewModel retention leaks
            var weakTabs = RunOpenCloseCycles(main, pageIds);
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            var aliveIdx = Enumerable.Range(0, weakTabs.Count).Where(idx => weakTabs[idx].IsAlive).ToList();
            var alive = aliveIdx.Count;
            output.WriteLine($"LEAK closed tabs retained: {alive}/{weakTabs.Count} indices=[{string.Join(",", aliveIdx)}]");
            Assert.Equal(0, alive);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static double RunTabSwitchLoop(MainViewModel main)
    {
        for (var i = 0; i < 10; i++) main.SelectedTab = main.Tabs[i % main.Tabs.Count];
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 100; i++)
            main.SelectedTab = main.Tabs[i % main.Tabs.Count];
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds / 100.0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static List<WeakReference> RunOpenCloseCycles(MainViewModel main, List<string> pageIds)
    {
        var weakTabs = new List<WeakReference>();
        for (var i = 0; i < 60; i++)
        {
            var id = pageIds[i % pageIds.Count];
            main.OpenPage(id);
            var tab = main.SelectedTab!;
            if (main.Tabs.Count > 2)
            {
                weakTabs.Add(new WeakReference(tab));
                main.CloseTabCommand.Execute(tab);
            }
        }
        return weakTabs;
    }
}
