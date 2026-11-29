using System.Text.Json.Nodes;
using Skalda.Core.Model;

namespace Skalda.Core.Databases;

/// <summary>
/// Stored cell JSON (<c>db_values.value</c>) per property type:
/// <list type="bullet">
/// <item>text: rich-text array (same format as block content)</item>
/// <item>number: JSON number</item>
/// <item>select / status: option id string</item>
/// <item>multi_select: array of option ids</item>
/// <item>date: {"start":"yyyy-MM-dd[THH:mm]","end":... or null}</item>
/// <item>checkbox: JSON bool</item>
/// <item>url / email / phone: string</item>
/// <item>files: array of {"name","ref"} where ref is "asset:&lt;hash&gt;" or a URL</item>
/// <item>relation: array of page ids</item>
/// </list>
/// </summary>
public static class Cells
{
    public static JsonNode Text(string text) => JsonNode.Parse(RichText.Plain(text).ToJson())!;
    public static JsonNode Text(RichText text) => JsonNode.Parse(text.ToJson())!;
    public static JsonNode Number(double n) => JsonValue.Create(n);
    public static JsonNode Option(string optionId) => JsonValue.Create(optionId);
    public static JsonNode Options(params string[] optionIds) => new JsonArray(optionIds.Select(i => (JsonNode)JsonValue.Create(i)).ToArray());
    public static JsonNode Checkbox(bool b) => JsonValue.Create(b);
    public static JsonNode String(string s) => JsonValue.Create(s);
    public static JsonNode Relation(params string[] pageIds) => Options(pageIds);

    public static JsonNode Date(DateTime start, DateTime? end = null, bool hasTime = false) => new JsonObject
    {
        ["start"] = DateValue.Format(start, hasTime),
        ["end"] = end is null ? null : DateValue.Format(end.Value, hasTime),
    };

    public static JsonNode Files(params (string Name, string Ref)[] files) =>
        new JsonArray(files.Select(f => (JsonNode)new JsonObject { ["name"] = f.Name, ["ref"] = f.Ref }).ToArray());

    /// <summary>Throws <see cref="ArgumentException"/> when <paramref name="value"/> does not fit the property.</summary>
    public static void Validate(DbProperty p, JsonNode value)
    {
        bool ok = p.Type switch
        {
            PropertyTypes.Text => value is JsonArray && TryRichText(value),
            PropertyTypes.Number => value is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d),
            PropertyTypes.Select or PropertyTypes.Status => value is JsonValue s && s.TryGetValue<string>(out var id) && p.Options.Any(o => o.Id == id),
            PropertyTypes.MultiSelect => value is JsonArray a && a.All(x => x is JsonValue xv && xv.TryGetValue<string>(out var oid) && p.Options.Any(o => o.Id == oid)),
            PropertyTypes.Date => value is JsonObject o && DateValue.TryParse(o["start"]?.GetValue<string>(), out _, out _)
                                  && (o["end"] is null || DateValue.TryParse(o["end"]!.GetValue<string>(), out _, out _)),
            PropertyTypes.Checkbox => value is JsonValue b && b.TryGetValue<bool>(out _),
            PropertyTypes.Url or PropertyTypes.Email or PropertyTypes.Phone => value is JsonValue t && t.TryGetValue<string>(out _),
            PropertyTypes.Files => value is JsonArray f && f.All(x => x is JsonObject fo && fo["name"] is JsonValue && fo["ref"] is JsonValue),
            PropertyTypes.Relation => value is JsonArray r && r.All(x => x is JsonValue rv && rv.TryGetValue<string>(out _)),
            _ => throw new ArgumentException($"Property type '{p.Type}' has no stored values."),
        };
        if (!ok) throw new ArgumentException($"Value {value.ToJsonString()} is not valid for {p.Type} property '{p.Name}'.");
    }

    private static bool TryRichText(JsonNode n)
    {
        try { RichText.FromJson(n.ToJsonString()); return true; }
        catch (FormatException) { return false; }
    }

    /// <summary>
    /// Converts stored JSON to a <see cref="Value"/>. Relation ids are resolved to titles with
    /// <paramref name="pageTitle"/>, which returns null for pages that are gone (they are skipped).
    /// </summary>
    public static Value ToValue(DbProperty p, string? json, Func<string, string?> pageTitle)
    {
        if (json is null) return p.Type is PropertyTypes.Checkbox ? Value.OfBool(false) : Value.Null;

        // Fast paths for scalar cells (most of a large table): no JSON tree needed.
        switch (p.Type)
        {
            case PropertyTypes.Number when double.TryParse(json, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fast):
                return Value.OfNumber(fast);
            case PropertyTypes.Checkbox when json is "true" or "false":
                return Value.OfBool(json == "true");
            case PropertyTypes.Select or PropertyTypes.Status when json.Length >= 2 && json[0] == '"' && json[^1] == '"' && !json.Contains('\\'):
            {
                var id = json[1..^1];
                foreach (var o in p.Options) if (o.Id == id) return Value.OfText(o.Name);
                return Value.Null;
            }
        }

        JsonNode? n;
        try { n = JsonNode.Parse(json); }
        catch (System.Text.Json.JsonException) { return new ErrorValue("corrupt value"); }
        if (n is null) return Value.Null;
        switch (p.Type)
        {
            case PropertyTypes.Text:
                return Value.OfText(RichText.FromJson(json).PlainText);
            case PropertyTypes.Number:
                return n is JsonValue nv && nv.TryGetValue<double>(out var d) ? Value.OfNumber(d) : Value.Null;
            case PropertyTypes.Select:
            case PropertyTypes.Status:
                return n is JsonValue sv && sv.TryGetValue<string>(out var id) && p.Options.FirstOrDefault(o => o.Id == id) is { } opt
                    ? Value.OfText(opt.Name) : Value.Null;
            case PropertyTypes.MultiSelect:
            {
                var opts = p.Options;
                return Value.OfList(n.AsArray().Select(x => x?.GetValue<string>()).Select(i => opts.FirstOrDefault(o => o.Id == i))
                    .Where(o => o is not null).Select(o => Value.OfText(o!.Name)));
            }
            case PropertyTypes.Date:
            {
                if (!DateValue.TryParse(n["start"]?.GetValue<string>(), out var start, out var hasTime)) return Value.Null;
                DateTime? end = DateValue.TryParse(n["end"]?.GetValue<string>(), out var e, out var endTime) ? e : null;
                return new DateValue(start, end, hasTime || endTime);
            }
            case PropertyTypes.Checkbox:
                return Value.OfBool(n is JsonValue bv && bv.TryGetValue<bool>(out var b) && b);
            case PropertyTypes.Url:
            case PropertyTypes.Email:
            case PropertyTypes.Phone:
                return n is JsonValue tv && tv.TryGetValue<string>(out var s) ? Value.OfText(s) : Value.Null;
            case PropertyTypes.Files:
                return Value.OfList(n.AsArray().OfType<JsonObject>().Select(f => Value.OfText(f["name"]?.GetValue<string>() ?? "")));
            case PropertyTypes.Relation:
                return Value.OfList(n.AsArray().Select(x => x?.GetValue<string>()).Where(x => x is not null)
                    .Select(pid => (pid!, title: pageTitle(pid!))).Where(t => t.title is not null)
                    .Select(t => (Value)new PageValue(t.Item1, t.title!)));
            default:
                return Value.Null;
        }
    }

    /// <summary>Page ids stored in a relation cell.</summary>
    public static IReadOnlyList<string> RelationIds(string? json) =>
        json is null ? [] : (JsonNode.Parse(json) as JsonArray)?.Select(x => x?.GetValue<string>()).OfType<string>().ToList() ?? [];
}
