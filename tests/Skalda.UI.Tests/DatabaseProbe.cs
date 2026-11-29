using FlaUI.Core.AutomationElements;
using Skalda.Core;
using Skalda.Core.Databases;

namespace Skalda.UI.Tests;

/// <summary>Screenshots of every database view over a seeded vault (SKALDA_SCREENSHOTS=1).</summary>
[Collection("UI")]
public class DatabaseProbe
{
    /// <summary>Creates a vault with a "Tasks" database (status, priority, points, due date, done) before the app starts.</summary>
    internal static string SeedTasks(string root)
    {
        var vault = Path.Combine(root, "vault");
        using var ws = Workspace.Create(vault, "vault");
        var ed = ws.CreateEditor();
        var db = ws.Databases;
        var info = db.CreateDatabase(ed, null, ws.Blocks.KeyAtEnd(null), "Tasks");
        var status = db.AddProperty(ed, info.DatabaseId, "Status", PropertyTypes.Status);
        var prio = db.AddProperty(ed, info.DatabaseId, "Priority", PropertyTypes.Select, PropertyConfig.Options("High", "Medium", "Low"));
        var pts = db.AddProperty(ed, info.DatabaseId, "Points", PropertyTypes.Number);
        var due = db.AddProperty(ed, info.DatabaseId, "Due", PropertyTypes.Date);
        var done = db.AddProperty(ed, info.DatabaseId, "Done", PropertyTypes.Checkbox);
        var today = DateTime.Today;
        var opt = (string p, string n) => db.GetProperty(p)!.FindOption(n)!.Id;
        var rows = new (string Title, string St, string Pr, double Pt, int Day, bool Done)[]
        {
            ("Design the sidebar", "Done", "High", 3, -6, true),
            ("Block editor", "In progress", "High", 8, 2, false),
            ("Database views", "In progress", "Medium", 13, 9, false),
            ("Notion import", "Not started", "Medium", 5, 16, false),
            ("Release build", "Not started", "Low", 2, 24, false),
        };
        foreach (var r in rows)
        {
            db.CreateRow(ed, info.DatabaseId, r.Title, new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
            {
                [status] = Cells.Option(opt(status, r.St)), [prio] = Cells.Option(opt(prio, r.Pr)), [pts] = Cells.Number(r.Pt),
                [due] = Cells.Date(today.AddDays(r.Day), today.AddDays(r.Day + 3)), [done] = r.Done ? Cells.Checkbox(true) : null,
            });
        }
        return info.DatabaseId;
    }

    [Fact]
    public void Take()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_SCREENSHOTS") != "1") return;
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "dbprobe");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(root);
        SeedTasks(root);
        using var s = new AppSession(root);
        s.Tree().FindFirstDescendant(cf => cf.ByName("Tasks"))!.Click();
        Thread.Sleep(1500);
        s.Screenshot("d1-table");
        foreach (var (type, name) in new[] { ("Board", "d2-board"), ("Gallery", "d3-gallery"), ("List", "d4-list"), ("Calendar", "d5-calendar"), ("Timeline", "d6-timeline") })
        {
            s.ById("AddViewButton").AsButton().Invoke();
            s.ByName(type).AsMenuItem().Invoke();
            Thread.Sleep(1200);
            s.Screenshot(name);
        }
    }
}
