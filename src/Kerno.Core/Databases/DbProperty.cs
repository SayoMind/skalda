using System.Text.Json.Nodes;

namespace Kerno.Core.Databases;

/// <summary>Property type names as stored in <c>db_properties.type</c>.</summary>
public static class PropertyTypes
{
    public const string Title = "title", Text = "text", Number = "number", Select = "select", MultiSelect = "multi_select";
    public const string Status = "status", Date = "date", Checkbox = "checkbox", Url = "url", Email = "email", Phone = "phone";
    public const string Files = "files", Relation = "relation", Rollup = "rollup", Formula = "formula";
    public const string CreatedTime = "created_time", LastEditedTime = "last_edited_time";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Title, Text, Number, Select, MultiSelect, Status, Date, Checkbox, Url, Email, Phone,
        Files, Relation, Rollup, Formula, CreatedTime, LastEditedTime,
    };

    /// <summary>Types whose value is computed, never stored in <c>db_values</c> (title lives in <c>pages.title</c>).</summary>
    public static bool IsComputed(string type) => type is Title or Rollup or Formula or CreatedTime or LastEditedTime;

    public static bool HasOptions(string type) => type is Select or MultiSelect or Status;

    public static bool IsValid(string type) => All.Contains(type);
}

/// <summary>An option of a select, multi-select or status property. <see cref="Group"/> is the status group id.</summary>
public sealed record SelectOption(string Id, string Name, string Color = "default", string? Group = null);

public sealed record StatusGroup(string Id, string Name, string Color);

/// <summary>Relation config: target database and, for two-way relations, the paired property in it.</summary>
public sealed record RelationConfig(string DatabaseId, string? SyncedPropertyId);

/// <summary>Rollup config: which relation, which property of the related rows, and the aggregate function.</summary>
public sealed record RollupConfig(string RelationPropertyId, string TargetPropertyId, string Function);

/// <summary>A row of <c>db_properties</c>.</summary>
public sealed record DbProperty(string Id, string DatabaseId, string Name, string Type, string ConfigJson, string SortKey)
{
    public JsonObject Config => JsonNode.Parse(ConfigJson) as JsonObject ?? new JsonObject();

    public IReadOnlyList<SelectOption> Options => PropertyConfig.ReadOptions(Config);

    public IReadOnlyList<StatusGroup> StatusGroups => PropertyConfig.ReadStatusGroups(Config);

    public SelectOption? FindOption(string idOrName) =>
        Options.FirstOrDefault(o => o.Id == idOrName) ?? Options.FirstOrDefault(o => ValueComparer.TextEquals(o.Name, idOrName));

    public RelationConfig? Relation => Type == PropertyTypes.Relation && Config["database"]?.GetValue<string>() is { } db
        ? new RelationConfig(db, Config["synced_property"]?.GetValue<string>())
        : null;

    public RollupConfig? Rollup => Type == PropertyTypes.Rollup
        && Config["relation"]?.GetValue<string>() is { } rel && Config["property"]?.GetValue<string>() is { } prop
        ? new RollupConfig(rel, prop, Config["function"]?.GetValue<string>() ?? Aggregates.ShowOriginal)
        : null;

    public string? FormulaExpression => Type == PropertyTypes.Formula ? Config["expression"]?.GetValue<string>() : null;

    public string NumberFormat => Config["format"]?.GetValue<string>() ?? "number";
}

/// <summary>Builders and readers for property config JSON.</summary>
public static class PropertyConfig
{
    public static readonly IReadOnlyList<StatusGroup> DefaultStatusGroups =
    [
        new("to_do", "To-do", "gray"),
        new("in_progress", "In progress", "blue"),
        new("complete", "Complete", "green"),
    ];

    public static string NewOptionId() => Ids.New()[..8];

    public static JsonObject Options(params string[] names) => Options(names.Select(n => new SelectOption(NewOptionId(), n)));

    public static JsonObject Options(IEnumerable<SelectOption> options) => new() { ["options"] = OptionsArray(options) };

    /// <summary>Default status config: Not started / In progress / Done.</summary>
    public static JsonObject Status() => new()
    {
        ["options"] = OptionsArray(
        [
            new SelectOption(NewOptionId(), "Not started", "default", "to_do"),
            new SelectOption(NewOptionId(), "In progress", "blue", "in_progress"),
            new SelectOption(NewOptionId(), "Done", "green", "complete"),
        ]),
        ["groups"] = new JsonArray(DefaultStatusGroups.Select(g => (JsonNode)new JsonObject { ["id"] = g.Id, ["name"] = g.Name, ["color"] = g.Color }).ToArray()),
    };

    public static JsonObject Number(string format = "number") => new() { ["format"] = format };

    public static JsonObject Relation(string targetDatabaseId, string? syncedPropertyId = null) =>
        new() { ["database"] = targetDatabaseId, ["synced_property"] = syncedPropertyId };

    public static JsonObject Rollup(string relationPropertyId, string targetPropertyId, string function) =>
        new() { ["relation"] = relationPropertyId, ["property"] = targetPropertyId, ["function"] = function };

    public static JsonObject Formula(string expression) => new() { ["expression"] = expression };

    /// <summary>Default config for a new property of the given type.</summary>
    public static JsonObject DefaultFor(string type) => type switch
    {
        PropertyTypes.Select or PropertyTypes.MultiSelect => new JsonObject { ["options"] = new JsonArray() },
        PropertyTypes.Status => Status(),
        PropertyTypes.Number => Number(),
        PropertyTypes.Formula => Formula(""),
        _ => new JsonObject(),
    };

    public static JsonArray OptionsArray(IEnumerable<SelectOption> options) => new(options.Select(o =>
    {
        var n = new JsonObject { ["id"] = o.Id, ["name"] = o.Name, ["color"] = o.Color };
        if (o.Group is not null) n["group"] = o.Group;
        return (JsonNode)n;
    }).ToArray());

    internal static IReadOnlyList<SelectOption> ReadOptions(JsonObject config) =>
        config["options"] is JsonArray arr
            ? arr.OfType<JsonObject>().Select(o => new SelectOption(
                o["id"]?.GetValue<string>() ?? "", o["name"]?.GetValue<string>() ?? "",
                o["color"]?.GetValue<string>() ?? "default", o["group"]?.GetValue<string>())).ToList()
            : [];

    internal static IReadOnlyList<StatusGroup> ReadStatusGroups(JsonObject config) =>
        config["groups"] is JsonArray arr
            ? arr.OfType<JsonObject>().Select(o => new StatusGroup(
                o["id"]?.GetValue<string>() ?? "", o["name"]?.GetValue<string>() ?? "", o["color"]?.GetValue<string>() ?? "default")).ToList()
            : DefaultStatusGroups;
}
