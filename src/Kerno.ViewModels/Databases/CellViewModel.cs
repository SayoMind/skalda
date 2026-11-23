using System.Globalization;
using System.Text.Json.Nodes;
using Kerno.Core.Databases;

namespace Kerno.ViewModels.Databases;

/// <summary>A select / multi-select / status chip.</summary>
public sealed record Chip(string Name, string Color);

/// <summary>A related page shown in a relation cell.</summary>
public sealed record RelatedPage(string Id, string Title);

/// <summary>
/// One cell (a property value of a row) prepared for display. Editing goes through
/// <see cref="CellEditor"/> so every change is one undoable step.
/// </summary>
public sealed class CellViewModel
{
    internal CellViewModel(string pageId, DbProperty property, Value value)
    {
        PageId = pageId;
        Property = property;
        Value = value;
        Text = DisplayFormat.Text(value, property);
        Chips = DisplayFormat.Chips(value, property);
        IsChecked = value is BoolValue { Bool: true };
        Date = value as DateValue;
        Related = value is ListValue rl ? rl.Items.OfType<PageValue>().Select(p => new RelatedPage(p.Id, p.Title.Length == 0 ? "Untitled" : p.Title)).ToList() : [];
        IsError = value is ErrorValue;
    }

    public string PageId { get; }
    public DbProperty Property { get; }
    public Value Value { get; }
    public string Type => Property.Type;
    public string Text { get; }
    public IReadOnlyList<Chip> Chips { get; }
    public bool IsChecked { get; }
    public DateValue? Date { get; }
    public IReadOnlyList<RelatedPage> Related { get; }
    public bool IsError { get; }
    public bool IsEmpty => Value.IsEmpty && Value is not BoolValue;

    /// <summary>Computed properties (rollup, formula, timestamps) are read-only.</summary>
    public bool IsEditable => !PropertyTypes.IsComputed(Property.Type) || Property.Type == PropertyTypes.Title;

    public bool IsTitle => Type == PropertyTypes.Title;
    public bool IsCheckbox => Type == PropertyTypes.Checkbox;
    public bool HasChips => Type is PropertyTypes.Select or PropertyTypes.MultiSelect or PropertyTypes.Status;
    public bool IsDate => Type == PropertyTypes.Date;
    public bool IsRelation => Type == PropertyTypes.Relation;
    public bool IsFiles => Type == PropertyTypes.Files;
    public bool IsUrl => Type == PropertyTypes.Url;

    /// <summary>Text shown in a text editor box for this cell (unformatted number, raw text).</summary>
    public string EditText => Value switch
    {
        NumberValue n => n.Number.ToString("0.############", CultureInfo.InvariantCulture),
        NullValue => "",
        _ => Value.ToPlainString(),
    };
}

/// <summary>Turns runtime values into display text and chips.</summary>
public static class DisplayFormat
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Text(Value v, DbProperty p) => v switch
    {
        NullValue => "",
        NumberValue n => Number(n.Number, p.Type == PropertyTypes.Number ? p.NumberFormat : "number"),
        DateValue d => Date(d),
        BoolValue b => p.Type == PropertyTypes.Checkbox ? "" : b.Bool ? "✓" : "✗",
        ErrorValue e => "⚠ " + e.Message,
        ListValue l => string.Join(", ", l.Items.Select(i => Text(i, p))),
        PageValue pg => pg.Title.Length == 0 ? "Untitled" : pg.Title,
        _ => v.ToPlainString(),
    };

    public static string Date(DateValue d)
    {
        string One(DateTime x) => d.HasTime ? x.ToString("MMM d, yyyy h:mm tt", Inv) : x.ToString("MMM d, yyyy", Inv);
        return d.End is { } e ? $"{One(d.Start)} → {One(e)}" : One(d.Start);
    }

    /// <summary>Number formats: number, number_with_commas, percent, dollar, euro, pound, yen, ruble, rupee, won, yuan.</summary>
    public static string Number(double n, string format)
    {
        string Money(string symbol, string pattern = "#,0.00") => (n < 0 ? "-" : "") + symbol + Math.Abs(n).ToString(pattern, Inv);
        return format switch
        {
            "number_with_commas" => n.ToString("#,0.##########", Inv),
            "percent" => (n * 100).ToString("0.##", Inv) + "%",
            "dollar" => Money("$"),
            "euro" => Money("€"),
            "pound" => Money("£"),
            "yen" => Money("¥", "#,0"),
            "ruble" => Money("₽"),
            "rupee" => Money("₹"),
            "won" => Money("₩", "#,0"),
            "yuan" => Money("CN¥"),
            _ => n.ToString("0.##########", Inv),
        };
    }

    public static IReadOnlyList<Chip> Chips(Value v, DbProperty p)
    {
        if (p.Type is not (PropertyTypes.Select or PropertyTypes.MultiSelect or PropertyTypes.Status)) return [];
        var names = v switch
        {
            ListValue l => l.Items.Select(i => i.ToPlainString()),
            NullValue => [],
            _ => [v.ToPlainString()],
        };
        return names.Select(n => new Chip(n, p.FindOption(n)?.Color ?? "default")).ToList();
    }

    public static readonly IReadOnlyList<(string Id, string Label)> NumberFormats =
    [
        ("number", "Number"), ("number_with_commas", "Number with commas"), ("percent", "Percent"), ("dollar", "US dollar"),
        ("euro", "Euro"), ("pound", "Pound"), ("yen", "Yen"), ("ruble", "Ruble"), ("rupee", "Rupee"), ("won", "Won"), ("yuan", "Yuan"),
    ];

    public static string TypeLabel(string type) => type switch
    {
        PropertyTypes.Title => "Title",
        PropertyTypes.Text => "Text",
        PropertyTypes.Number => "Number",
        PropertyTypes.Select => "Select",
        PropertyTypes.MultiSelect => "Multi-select",
        PropertyTypes.Status => "Status",
        PropertyTypes.Date => "Date",
        PropertyTypes.Checkbox => "Checkbox",
        PropertyTypes.Url => "URL",
        PropertyTypes.Email => "Email",
        PropertyTypes.Phone => "Phone",
        PropertyTypes.Files => "Files & media",
        PropertyTypes.Relation => "Relation",
        PropertyTypes.Rollup => "Rollup",
        PropertyTypes.Formula => "Formula",
        PropertyTypes.CreatedTime => "Created time",
        PropertyTypes.LastEditedTime => "Last edited time",
        _ => type,
    };

    /// <summary>A Segoe Fluent glyph for a property type (column headers, menus).</summary>
    public static string TypeGlyph(string type) => type switch
    {
        PropertyTypes.Title => "",
        PropertyTypes.Text => "",
        PropertyTypes.Number => "",
        PropertyTypes.Select => "",
        PropertyTypes.MultiSelect => "",
        PropertyTypes.Status => "",
        PropertyTypes.Date or PropertyTypes.CreatedTime or PropertyTypes.LastEditedTime => "",
        PropertyTypes.Checkbox => "",
        PropertyTypes.Url => "",
        PropertyTypes.Email => "",
        PropertyTypes.Phone => "",
        PropertyTypes.Files => "",
        PropertyTypes.Relation => "",
        PropertyTypes.Rollup => "",
        PropertyTypes.Formula => "",
        _ => "",
    };

    /// <summary>Property types offered when adding a property (title is implicit).</summary>
    public static readonly IReadOnlyList<string> AddableTypes =
    [
        PropertyTypes.Text, PropertyTypes.Number, PropertyTypes.Select, PropertyTypes.MultiSelect, PropertyTypes.Status,
        PropertyTypes.Date, PropertyTypes.Checkbox, PropertyTypes.Url, PropertyTypes.Email, PropertyTypes.Phone,
        PropertyTypes.Files, PropertyTypes.Relation, PropertyTypes.Rollup, PropertyTypes.Formula,
        PropertyTypes.CreatedTime, PropertyTypes.LastEditedTime,
    ];
}

/// <summary>Edits cells as undoable steps (shared by database views and row pages).</summary>
public sealed class CellEditor(MainViewModel main)
{
    private DatabaseService Db => main.Workspace.Databases;

    private bool Run(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            main.ShowError(ex.Message);
            return false;
        }
    }

    public bool Set(CellViewModel cell, JsonNode? value) => Run(() => Db.SetValue(main.Editor, cell.PageId, cell.Property.Id, value));

    /// <summary>Text-like input for title, text, number, url, email and phone cells. Empty clears.</summary>
    public bool SetText(CellViewModel cell, string text)
    {
        text = text.Trim();
        var p = cell.Property;
        if (text == cell.EditText) return true;
        switch (p.Type)
        {
            case PropertyTypes.Title: return Set(cell, JsonValue.Create(text.ReplaceLineEndings(" ")));
            case PropertyTypes.Text: return Set(cell, text.Length == 0 ? null : Cells.Text(text));
            case PropertyTypes.Url:
            case PropertyTypes.Email:
            case PropertyTypes.Phone: return Set(cell, text.Length == 0 ? null : Cells.String(text));
            case PropertyTypes.Number:
                if (text.Length == 0) return Set(cell, null);
                if (TryParseNumber(text, out var n)) return Set(cell, Cells.Number(n));
                main.ShowError($"\"{text}\" is not a number.");
                return false;
            default:
                main.ShowError($"{DisplayFormat.TypeLabel(p.Type)} values are not edited as text.");
                return false;
        }
    }

    internal static bool TryParseNumber(string s, out double n)
    {
        s = s.Trim().TrimEnd('%').Replace("$", "").Replace("€", "").Replace("£", "").Replace("₽", "").Trim();
        if (double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out n)) return double.IsFinite(n);
        return double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out n) && double.IsFinite(n);
    }

    public bool SetChecked(CellViewModel cell, bool on) => Set(cell, on ? Cells.Checkbox(true) : null);

    /// <summary>Select/status: picks the option with this name (created if missing); empty name clears.</summary>
    public bool SelectOption(CellViewModel cell, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Set(cell, null);
        string? id = null;
        if (!Run(() => id = Db.AddOption(main.Editor, cell.Property.Id, name.Trim()))) return false;
        return Set(cell, Cells.Option(id!));
    }

    /// <summary>Multi-select: adds or removes the option with this name (created if missing).</summary>
    public bool ToggleOption(CellViewModel cell, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return false;
        var current = cell.Chips.Select(c => c.Name).ToList();
        var has = current.Any(c => ValueComparer.TextEquals(c, name));
        var names = has ? current.Where(c => !ValueComparer.TextEquals(c, name)).ToList() : [.. current, name];
        var ids = new List<string>();
        foreach (var n in names)
        {
            string? id = null;
            if (!Run(() => id = Db.AddOption(main.Editor, cell.Property.Id, n))) return false;
            ids.Add(id!);
        }
        return Set(cell, ids.Count == 0 ? null : Cells.Options([.. ids]));
    }

    public bool SetDate(CellViewModel cell, DateTime? start, DateTime? end = null, bool hasTime = false) =>
        Set(cell, start is null ? null : Cells.Date(start.Value, end, hasTime));

    public bool SetRelation(CellViewModel cell, IEnumerable<string> pageIds)
    {
        var ids = pageIds.Distinct().ToArray();
        return Set(cell, ids.Length == 0 ? null : Cells.Relation(ids));
    }

    public bool ToggleRelation(CellViewModel cell, string pageId)
    {
        var ids = cell.Related.Select(r => r.Id).ToList();
        if (!ids.Remove(pageId)) ids.Add(pageId);
        return SetRelation(cell, ids);
    }

    /// <summary>Rows of the related database that can be linked from this relation cell.</summary>
    public IReadOnlyList<RelatedPage> RelationCandidates(CellViewModel cell)
    {
        if (cell.Property.Relation is not { } rel) return [];
        return Db.GetRows(rel.DatabaseId).Select(r => new RelatedPage(r.PageId, r.Title.Length == 0 ? "Untitled" : r.Title)).ToList();
    }

    /// <summary>Imports a file into the vault and appends it to a files cell.</summary>
    public bool AttachFile(CellViewModel cell, string path)
    {
        try
        {
            var asset = main.Workspace.Assets.Import(path);
            var json = Db.GetValueJson(cell.PageId, cell.Property.Id);
            var arr = (json is null ? null : JsonNode.Parse(json) as JsonArray) ?? [];
            arr.Add(new JsonObject { ["name"] = asset.OriginalName, ["ref"] = asset.Reference });
            return Set(cell, arr);
        }
        catch (IOException ex)
        {
            main.ShowError($"Could not import the file: {ex.Message}");
            return false;
        }
    }

    public bool ClearFiles(CellViewModel cell) => Set(cell, null);

    /// <summary>File paths of the vault assets in a files cell (for opening).</summary>
    public IReadOnlyList<(string Name, string? Path)> Files(CellViewModel cell)
    {
        var json = Db.GetValueJson(cell.PageId, cell.Property.Id);
        if (json is null || JsonNode.Parse(json) is not JsonArray arr) return [];
        return arr.OfType<JsonObject>().Select(o =>
        {
            var name = o["name"]?.GetValue<string>() ?? "";
            var asset = main.Workspace.Assets.Resolve(o["ref"]?.GetValue<string>());
            return (name, asset is null ? null : main.Workspace.Assets.GetPath(asset));
        }).ToList();
    }
}
