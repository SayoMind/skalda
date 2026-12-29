using System.Text.Json.Nodes;

namespace Skalda.Core.Databases;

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
    /// <summary>A fresh, mutable copy of the config (callers may change it and save it back).</summary>
    public JsonObject Config => JsonNode.Parse(ConfigJson) as JsonObject ?? new JsonObject();

    public IReadOnlyList<SelectOption> Options => Parsed.Options;

    public IReadOnlyList<StatusGroup> StatusGroups => Parsed.StatusGroups;

    public SelectOption? FindOption(string idOrName) =>
        Options.FirstOrDefault(o => o.Id == idOrName) ?? Options.FirstOrDefault(o => ValueComparer.TextEquals(o.Name, idOrName));

    public RelationConfig? Relation => Type == PropertyTypes.Relation && Parsed.Database is { } db
        ? new RelationConfig(db, Parsed.SyncedProperty)
        : null;

    public RollupConfig? Rollup => Type == PropertyTypes.Rollup && Parsed.RollupRelation is { } rel && Parsed.RollupProperty is { } prop
        ? new RollupConfig(rel, prop, Parsed.RollupFunction ?? Aggregates.ShowOriginal)
        : null;

    public string? FormulaExpression => Type == PropertyTypes.Formula ? Parsed.Expression : null;

    public string NumberFormat => Parsed.Format ?? "number";

    // Queries read these per cell and per sort comparison. Parsing the JSON each time dominated a 5,000-row
    // query, so the immutable parts are parsed once per config string. (A weak table, not fields: record
    // equality must not see a cache.)
    private ParsedConfig Parsed => ParsedCache.GetValue(ConfigJson, static json => new ParsedConfig(json));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, ParsedConfig> ParsedCache = new();

    private sealed class ParsedConfig
    {
        public ParsedConfig(string json)
        {
            var c = JsonNode.Parse(json) as JsonObject ?? new JsonObject();
            Options = PropertyConfig.ReadOptions(c);
            StatusGroups = PropertyConfig.ReadStatusGroups(c);
            Database = Str(c, "database");
            SyncedProperty = Str(c, "synced_property");
            RollupRelation = Str(c, "relation");
            RollupProperty = Str(c, "property");
            RollupFunction = Str(c, "function");
            Expression = Str(c, "expression");
            Format = Str(c, "format");
        }

        private static string? Str(JsonObject c, string key) => c[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        public IReadOnlyList<SelectOption> Options { get; }
        public IReadOnlyList<StatusGroup> StatusGroups { get; }
        public string? Database { get; }
        public string? SyncedProperty { get; }
        public string? RollupRelation { get; }
        public string? RollupProperty { get; }
        public string? RollupFunction { get; }
        public string? Expression { get; }
        public string? Format { get; }
    }
}

/// <summary>Builders and readers for property config JSON.</summary>
public static class PropertyConfig
{
    public static IReadOnlyList<StatusGroup> DefaultStatusGroups =>
    [
        new("to_do", Localization.L.T("db.notStarted"), "gray"),
        new("in_progress", Localization.L.T("db.inProgress"), "blue"),
        new("complete", Localization.L.T("db.done"), "green"),
    ];

    public static string NewOptionId() => Ids.New()[..8];

    public static JsonObject Options(params string[] names) => Options(names.Select(n => new SelectOption(NewOptionId(), n)));

    public static JsonObject Options(IEnumerable<SelectOption> options) => new() { ["options"] = OptionsArray(options) };

    /// <summary>Default status config: Not started / In progress / Done.</summary>
    public static JsonObject Status() => new()
    {
        ["options"] = OptionsArray(
        [
            new SelectOption(NewOptionId(), Localization.L.T("db.notStarted"), "default", "to_do"),
            new SelectOption(NewOptionId(), Localization.L.T("db.inProgress"), "blue", "in_progress"),
            new SelectOption(NewOptionId(), Localization.L.T("db.done"), "green", "complete"),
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
