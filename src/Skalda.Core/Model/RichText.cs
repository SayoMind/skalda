using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Skalda.Core.Model;

/// <summary>Inline formatting of a span. Colors are named tokens (e.g. "red") or "#RRGGBB".</summary>
public sealed record Marks(
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    bool Strike = false,
    bool Code = false,
    string? Color = null,
    string? Bg = null,
    string? Link = null)
{
    public static readonly Marks None = new();
    public bool IsNone => this == None;
}

/// <summary>
/// A run of text with uniform marks. At most one of <see cref="Mention"/> (target page id),
/// <see cref="Date"/> (ISO-8601) or <see cref="Equation"/> (LaTeX) is set; <see cref="Text"/> is then the display text.
/// </summary>
public sealed record TextSpan(string Text, Marks? Marks = null, string? Mention = null, string? Date = null, string? Equation = null)
{
    public Marks EffectiveMarks => Marks ?? Model.Marks.None;
    public bool IsPlainRun => Mention is null && Date is null && Equation is null;
}

/// <summary>Immutable rich text: an ordered list of spans. Stored as JSON in <c>blocks.content</c>.</summary>
public sealed class RichText : IEquatable<RichText>
{
    public static readonly RichText Empty = new(ImmutableArray<TextSpan>.Empty);

    public ImmutableArray<TextSpan> Spans { get; }

    private RichText(ImmutableArray<TextSpan> spans) => Spans = spans;

    public static RichText Plain(string text) =>
        string.IsNullOrEmpty(text) ? Empty : new([new TextSpan(text)]);

    /// <summary>Builds rich text, dropping empty plain runs and merging adjacent runs with equal marks.</summary>
    public static RichText From(IEnumerable<TextSpan> spans)
    {
        var b = ImmutableArray.CreateBuilder<TextSpan>();
        foreach (var raw in spans)
        {
            var s = raw.Marks is { IsNone: true } ? raw with { Marks = null } : raw;
            if (s.IsPlainRun && s.Text.Length == 0) continue;
            if (b.Count > 0 && s.IsPlainRun && b[^1].IsPlainRun && b[^1].EffectiveMarks == s.EffectiveMarks)
            {
                b[^1] = b[^1] with { Text = b[^1].Text + s.Text };
                continue;
            }
            b.Add(s);
        }
        return b.Count == 0 ? Empty : new(b.ToImmutable());
    }

    public static RichText From(params TextSpan[] spans) => From((IEnumerable<TextSpan>)spans);

    public bool IsEmpty => Spans.IsEmpty;

    /// <summary>Text for search, previews and plain-text export.</summary>
    public string PlainText
    {
        get
        {
            if (Spans.Length == 1) return Spans[0].Equation ?? Spans[0].Text;
            var sb = new StringBuilder();
            foreach (var s in Spans) sb.Append(s.Equation ?? s.Text);
            return sb.ToString();
        }
    }

    /// <summary>Distinct page ids referenced by mention spans or internal <c>skalda://page/&lt;id&gt;</c> links (feeds backlinks).</summary>
    public IEnumerable<string> MentionedPages
    {
        get
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in Spans)
            {
                if (!string.IsNullOrEmpty(s.Mention)) set.Add(s.Mention!);
                if (PageLinks.TryParse(s.EffectiveMarks.Link, out var linkedId)) set.Add(linkedId);
            }
            return set;
        }
    }

    // ---- JSON: [{"t":"..","marks":{"b":true,"i":true,"u":true,"s":true,"code":true,"color":"red","bg":"..","link":".."},
    //              "mention":"<pageId>","date":"2026-01-01","eq":"x^2"}]

    public string ToJson()
    {
        var arr = new JsonArray();
        foreach (var s in Spans)
        {
            var o = new JsonObject { ["t"] = s.Text };
            var m = s.EffectiveMarks;
            if (!m.IsNone)
            {
                var mo = new JsonObject();
                if (m.Bold) mo["b"] = true;
                if (m.Italic) mo["i"] = true;
                if (m.Underline) mo["u"] = true;
                if (m.Strike) mo["s"] = true;
                if (m.Code) mo["code"] = true;
                if (m.Color is not null) mo["color"] = m.Color;
                if (m.Bg is not null) mo["bg"] = m.Bg;
                if (m.Link is not null) mo["link"] = m.Link;
                o["marks"] = mo;
            }
            if (s.Mention is not null) o["mention"] = s.Mention;
            if (s.Date is not null) o["date"] = s.Date;
            if (s.Equation is not null) o["eq"] = s.Equation;
            arr.Add(o);
        }
        return arr.ToJsonString();
    }

    internal static RichText FromStorage(string? json, string blockId)
    {
        try { return FromJson(json); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or JsonException)
        {
            Diagnostics.Log.Error($"Corrupt rich text in block {blockId}. Displaying the original content as plain text.", ex);
            return Plain(json ?? "");
        }
    }

    public static RichText FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Empty;
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException ex) { throw new FormatException("Rich text is not valid JSON.", ex); }
        if (root is not JsonArray arr) throw new FormatException("Rich text JSON must be an array.");

        var spans = new List<TextSpan>(arr.Count);
        foreach (var node in arr)
        {
            if (node is not JsonObject o) throw new FormatException("Rich text span must be an object.");
            Marks? marks = null;
            if (o["marks"] is JsonObject mo)
            {
                marks = new Marks(
                    Bool(mo, "b"), Bool(mo, "i"), Bool(mo, "u"), Bool(mo, "s"), Bool(mo, "code"),
                    Str(mo, "color"), Str(mo, "bg"), Str(mo, "link"));
            }
            spans.Add(new TextSpan(Str(o, "t") ?? "", marks, Str(o, "mention"), Str(o, "date"), Str(o, "eq")));
        }
        return From(spans);
    }

    private static bool Bool(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public bool Equals(RichText? other) => other is not null && Spans.SequenceEqual(other.Spans);
    public override bool Equals(object? obj) => Equals(obj as RichText);
    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var s in Spans) h.Add(s);
        return h.ToHashCode();
    }
    public override string ToString() => PlainText;
}
