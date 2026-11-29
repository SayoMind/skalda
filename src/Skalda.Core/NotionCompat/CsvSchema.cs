using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skalda.Core.Databases;

namespace Skalda.Core.NotionCompat;

/// <summary>A column of an imported CSV with its inferred property type.</summary>
public sealed record CsvColumn(string Name, string Type, IReadOnlyList<string> Options);

/// <summary>
/// Infers Skalda property types from Notion CSV columns (Notion does not export types) and converts the
/// exported text back into stored cell JSON. Dates use Notion's "January 5, 2026 3:00 PM → …" format.
/// </summary>
public static partial class CsvSchema
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] DateFormats =
    [
        "MMMM d, yyyy h:mm tt", "MMMM d, yyyy H:mm", "MMMM d, yyyy", "MMM d, yyyy h:mm tt", "MMM d, yyyy",
        "yyyy/MM/dd HH:mm", "yyyy/MM/dd", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd", "MM/dd/yyyy h:mm tt", "MM/dd/yyyy",
        "dd.MM.yyyy HH:mm", "dd.MM.yyyy",
    ];

    public static IReadOnlyList<CsvColumn> Infer(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var columns = new List<CsvColumn>();
        for (var c = 0; c < headers.Count; c++)
        {
            var values = rows.Select(r => c < r.Count ? r[c].Trim() : "").Where(v => v.Length > 0).ToList();
            if (c == 0) { columns.Add(new CsvColumn(headers[c], PropertyTypes.Title, [])); continue; }
            columns.Add(InferColumn(headers[c], values, rows.Count));
        }
        return columns;
    }

    private static CsvColumn InferColumn(string name, List<string> values, int rowCount)
    {
        if (values.Count == 0) return new CsvColumn(name, PropertyTypes.Text, []);
        if (values.All(v => v is "Yes" or "No")) return new CsvColumn(name, PropertyTypes.Checkbox, []);
        if (values.All(v => TryNumber(v, out _))) return new CsvColumn(name, PropertyTypes.Number, []);
        if (values.All(v => TryDate(v, out _, out _, out _))) return new CsvColumn(name, PropertyTypes.Date, []);
        if (values.All(v => NotionMarkdown.IsWebLink(v) && !v.Contains(' '))) return new CsvColumn(name, PropertyTypes.Url, []);
        if (values.All(v => EmailLike().IsMatch(v))) return new CsvColumn(name, PropertyTypes.Email, []);

        var tokens = values.SelectMany(v => v.Split(", ")).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        var distinct = tokens.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var shortTokens = distinct.All(t => t.Length <= 40);
        var repeats = distinct.Count <= Math.Max(3, tokens.Count / 2) || distinct.Count <= 3;
        if (shortTokens && repeats && distinct.Count <= 50)
        {
            var multi = values.Any(v => v.Contains(", "));
            var type = multi ? PropertyTypes.MultiSelect
                : string.Equals(name, "Status", StringComparison.OrdinalIgnoreCase) ? PropertyTypes.Status
                : PropertyTypes.Select;
            return new CsvColumn(name, type, distinct);
        }
        return new CsvColumn(name, PropertyTypes.Text, []);
    }

    /// <summary>Config for a new property of the inferred type (options with status groups for status).</summary>
    public static JsonObject? ConfigFor(CsvColumn col)
    {
        if (col.Type is PropertyTypes.Select or PropertyTypes.MultiSelect)
            return PropertyConfig.Options(col.Options.Select((o, i) => new SelectOption(PropertyConfig.NewOptionId(), o, OptionColors[i % OptionColors.Length])));
        if (col.Type == PropertyTypes.Status)
        {
            var cfg = PropertyConfig.Status();
            cfg["options"] = PropertyConfig.OptionsArray(col.Options.Select(o => new SelectOption(PropertyConfig.NewOptionId(), o,
                StatusGroupOf(o) switch { "complete" => "green", "in_progress" => "blue", _ => "default" }, StatusGroupOf(o))));
            return cfg;
        }
        return null;
    }

    private static readonly string[] OptionColors = ["blue", "green", "orange", "purple", "pink", "yellow", "red", "brown", "gray"];

    private static string StatusGroupOf(string name)
    {
        var n = name.ToLowerInvariant();
        if (n is "done" or "complete" or "completed" or "finished" or "closed" or "shipped") return "complete";
        if (n.Contains("progress") || n is "doing" or "started" or "review" or "in review") return "in_progress";
        return "to_do";
    }

    /// <summary>Stored cell JSON for an exported text value (null = empty or not convertible).</summary>
    public static JsonNode? Value(DbProperty p, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        switch (p.Type)
        {
            case PropertyTypes.Checkbox: return text == "Yes" ? Cells.Checkbox(true) : null;
            case PropertyTypes.Number: return TryNumber(text, out var n) ? Cells.Number(n) : null;
            case PropertyTypes.Date: return TryDate(text, out var s, out var e, out var t) ? Cells.Date(s, e, t) : null;
            case PropertyTypes.Url:
            case PropertyTypes.Email:
            case PropertyTypes.Phone: return Cells.String(text);
            case PropertyTypes.Select:
            case PropertyTypes.Status:
                return p.FindOption(text) is { } o ? Cells.Option(o.Id) : null;
            case PropertyTypes.MultiSelect:
            {
                var ids = text.Split(", ").Select(x => p.FindOption(x.Trim())?.Id).OfType<string>().Distinct().ToArray();
                return ids.Length == 0 ? null : Cells.Options(ids);
            }
            default: return Cells.Text(text);
        }
    }

    /// <summary>Text for a value in an exported CSV (Notion formats).</summary>
    public static string Text(Value v, DbProperty p) => v switch
    {
        NullValue => "",
        BoolValue b => b.Bool ? "Yes" : "No",
        NumberValue n => n.Number.ToString("0.############", Inv),
        DateValue d => FormatDate(d),
        ListValue l => string.Join(", ", l.Items.Select(i => Text(i, p))),
        PageValue pg => pg.Title,
        ErrorValue => "",
        _ => v.ToPlainString(),
    };

    public static string FormatDate(DateValue d)
    {
        string One(DateTime x) => d.HasTime ? x.ToString("MMMM d, yyyy h:mm tt", Inv) : x.ToString("MMMM d, yyyy", Inv);
        return d.End is { } e ? $"{One(d.Start)} → {One(e)}" : One(d.Start);
    }

    public static bool TryNumber(string s, out double n)
    {
        var t = s.Trim().Replace(",", "").TrimEnd('%').TrimStart('$', '€', '£', '¥', '₽');
        var ok = double.TryParse(t, NumberStyles.Float, Inv, out n) && double.IsFinite(n);
        if (ok && s.Trim().EndsWith('%')) n /= 100;
        return ok;
    }

    public static bool TryDate(string s, out DateTime start, out DateTime? end, out bool hasTime)
    {
        end = null;
        var parts = s.Split('→');
        if (!One(parts[0].Trim(), out start, out hasTime)) return false;
        if (parts.Length == 2)
        {
            if (!One(parts[1].Trim(), out var e, out var t2)) return false;
            end = e;
            hasTime |= t2;
        }
        return parts.Length <= 2;

        static bool One(string x, out DateTime d, out bool time)
        {
            time = false;
            foreach (var f in DateFormats)
            {
                if (DateTime.TryParseExact(x, f, Inv, DateTimeStyles.None, out d))
                {
                    time = f.Contains('H') || f.Contains('h');
                    return true;
                }
            }
            d = default;
            return false;
        }
    }

    [GeneratedRegex(@"^[^@\s,]+@[^@\s,]+\.[^@\s,]+$")] private static partial Regex EmailLike();
}
