using System.Text.Json.Nodes;
using Skalda.Core.Databases;

namespace Skalda.Core.Tests.Databases;

/// <summary>A "Tasks" database: Name, Status (status), Tags (multi), Priority (select), Points (number), Done (checkbox), Due (date), Notes (text).</summary>
public sealed class DbFixture : IDisposable
{
    public TestVault T { get; } = new();
    public DatabaseService Db => T.Ws.Databases;
    public string Page { get; }
    public DatabaseInfo Tasks { get; }
    public string Status { get; }
    public string Tags { get; }
    public string Priority { get; }
    public string Points { get; }
    public string Done { get; }
    public string Due { get; }
    public string Notes { get; }

    public DbFixture()
    {
        Db.TimeZone = TimeZoneInfo.Utc; // clock starts 2027-01-15 08:00 UTC
        Page = T.Page("Workspace");
        Tasks = Db.CreateDatabase(T.Editor, Page, "V", "Tasks", inline: true);
        Status = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Status", PropertyTypes.Status);
        Tags = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Tags", PropertyTypes.MultiSelect, PropertyConfig.Options("ui", "core", "docs"));
        Priority = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Priority", PropertyTypes.Select, PropertyConfig.Options("High", "Medium", "Low"));
        Points = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Points", PropertyTypes.Number);
        Done = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Done", PropertyTypes.Checkbox);
        Due = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Due", PropertyTypes.Date);
        Notes = Db.AddProperty(T.Editor, Tasks.DatabaseId, "Notes", PropertyTypes.Text);
    }

    public string Opt(string propId, string name) => Db.GetProperty(propId)!.FindOption(name)!.Id;

    public string Row(string title, string? priority = null, double? points = null, bool done = false, string? due = null,
        string[]? tags = null, string? status = null, string? notes = null)
    {
        var values = new Dictionary<string, JsonNode?>();
        if (priority is not null) values[Priority] = Cells.Option(Opt(Priority, priority));
        if (points is not null) values[Points] = Cells.Number(points.Value);
        if (done) values[Done] = Cells.Checkbox(true);
        if (due is not null) values[Due] = Cells.Date(DateTime.Parse(due, System.Globalization.CultureInfo.InvariantCulture));
        if (tags is not null) values[Tags] = Cells.Options(tags.Select(t => Opt(Tags, t)).ToArray());
        if (status is not null) values[Status] = Cells.Option(Opt(Status, status));
        if (notes is not null) values[Notes] = Cells.Text(notes);
        return Db.CreateRow(T.Editor, Tasks.DatabaseId, title, values);
    }

    public QueryResult Query(ViewConfig? cfg = null, QueryOptions? o = null) => Db.Query(Tasks.DatabaseId, cfg ?? new ViewConfig(), o);

    public IReadOnlyList<string> Titles(ViewConfig? cfg = null, QueryOptions? o = null) => Query(cfg, o).Rows.Select(r => r.Title).ToList();

    public void Dispose() => T.Dispose();
}
