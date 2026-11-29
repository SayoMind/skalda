using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Skalda.Core.Databases;

public static class ViewTypes
{
    public const string Table = "table", Board = "board", Gallery = "gallery", List = "list", Calendar = "calendar", Timeline = "timeline";
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Table, Board, Gallery, List, Calendar, Timeline };
}

/// <summary>A row of <c>db_views</c>. <see cref="OwnerBlock"/> is the linked_view block that owns it (null = source database).</summary>
public sealed record DbView(string Id, string DatabaseId, string? OwnerBlock, string Name, string Type, string ConfigJson, string SortKey)
{
    public ViewConfig Config => ViewConfig.Parse(ConfigJson);
}

/// <summary>A row of <c>db_templates</c>. Payload: see <see cref="TemplatePayload"/>.</summary>
public sealed record DbTemplate(string Id, string DatabaseId, string Name, string PayloadJson, bool IsDefault)
{
    public TemplatePayload Payload => JsonSerializer.Deserialize<TemplatePayload>(PayloadJson, ViewConfig.Json) ?? new TemplatePayload();
}

public sealed class TemplatePayload
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("icon")] public string? Icon { get; set; }
    /// <summary>Stored cell JSON per property id.</summary>
    [JsonPropertyName("values")] public Dictionary<string, JsonNode?> Values { get; set; } = [];
    [JsonPropertyName("blocks")] public List<TemplateBlock> Blocks { get; set; } = [];

    public string ToJson() => JsonSerializer.Serialize(this, ViewConfig.Json);
}

public sealed class TemplateBlock
{
    [JsonPropertyName("type")] public string Type { get; set; } = Model.BlockTypes.Paragraph;
    /// <summary>Rich text JSON.</summary>
    [JsonPropertyName("content")] public string Content { get; set; } = "[]";
    [JsonPropertyName("props")] public string Props { get; set; } = "{}";
    [JsonPropertyName("children")] public List<TemplateBlock> Children { get; set; } = [];
}

/// <summary>View configuration stored as JSON in <c>db_views.config</c>. Unknown fields are preserved.</summary>
public sealed class ViewConfig
{
    internal static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Filter tree: {"and":[...]} / {"or":[...]} groups of {"property","op","value"} conditions.</summary>
    [JsonPropertyName("filter")] public JsonNode? Filter { get; set; }
    [JsonPropertyName("sorts")] public List<SortSpec> Sorts { get; set; } = [];
    [JsonPropertyName("group")] public GroupSpec? Group { get; set; }
    /// <summary>Property order, visibility and width. Properties missing here are appended.</summary>
    [JsonPropertyName("properties")] public List<ViewProperty> Properties { get; set; } = [];
    /// <summary>Column calculation per property id (an <see cref="Aggregates"/> function).</summary>
    [JsonPropertyName("calcs")] public Dictionary<string, string> Calcs { get; set; } = [];
    [JsonPropertyName("card")] public CardSpec? Card { get; set; }
    /// <summary>Calendar/timeline date property; timeline may also use an end-date property.</summary>
    [JsonPropertyName("date_property")] public string? DateProperty { get; set; }
    [JsonPropertyName("end_date_property")] public string? EndDateProperty { get; set; }
    [JsonPropertyName("wrap_cells")] public bool? WrapCells { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public static ViewConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new ViewConfig();
        try { return JsonSerializer.Deserialize<ViewConfig>(json, Json) ?? new ViewConfig(); }
        catch (JsonException ex) { throw new FormatException("View config is not valid JSON.", ex); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>All properties in view order with visibility; new properties are appended (visible in tables).</summary>
    public IReadOnlyList<(DbProperty Property, bool Visible, double? Width)> Layout(IReadOnlyList<DbProperty> all, string viewType)
    {
        var byId = all.ToDictionary(p => p.Id);
        var result = new List<(DbProperty, bool, double?)>();
        foreach (var vp in Properties)
            if (byId.Remove(vp.Id, out var p)) result.Add((p, vp.Visible, vp.Width));
        foreach (var p in all.Where(p => byId.ContainsKey(p.Id)))
            result.Add((p, viewType == ViewTypes.Table || p.Type == PropertyTypes.Title, null));
        return result;
    }
}

public sealed record SortSpec(
    [property: JsonPropertyName("property")] string Property,
    [property: JsonPropertyName("direction")] string Direction = SortSpec.Ascending)
{
    public const string Ascending = "ascending", Descending = "descending";
}

public sealed class GroupSpec
{
    [JsonPropertyName("property")] public string Property { get; set; } = "";
    /// <summary>For dates: day, week, month (default) or year.</summary>
    [JsonPropertyName("granularity")] public string? Granularity { get; set; }
    [JsonPropertyName("hide_empty")] public bool HideEmpty { get; set; }
    /// <summary>Manual group order (group keys); groups not listed follow in natural order.</summary>
    [JsonPropertyName("order")] public List<string>? Order { get; set; }
    [JsonPropertyName("hidden")] public List<string>? Hidden { get; set; }
}

public sealed record ViewProperty(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("visible")] bool Visible = true,
    [property: JsonPropertyName("width")] double? Width = null);

public sealed class CardSpec
{
    /// <summary>none, page_cover, page_content, or a files property id.</summary>
    [JsonPropertyName("preview")] public string Preview { get; set; } = "none";
    [JsonPropertyName("size")] public string Size { get; set; } = "medium";
    [JsonPropertyName("fit")] public bool Fit { get; set; }
}
