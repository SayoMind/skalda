namespace Skalda.Core.Model;

/// <summary>Inline marks that can be toggled on a range.</summary>
public enum MarkKind { Bold, Italic, Underline, Strike, Code }

/// <summary>
/// Pure editing functions over <see cref="RichText"/>. Positions are UTF-16 offsets into the plain text.
/// Mention/date/equation spans are atomic: a span belongs to whichever side of a cut contains its start,
/// so splitting and re-joining never duplicates or drops them.
/// </summary>
public static class RichTextEditing
{
    public static int Length(this RichText rt)
    {
        var n = 0;
        foreach (var s in rt.Spans) n += s.Text.Length;
        return n;
    }

    /// <summary>The part of <paramref name="rt"/> in [start, end).</summary>
    public static RichText Slice(this RichText rt, int start, int end)
    {
        var len = rt.Length();
        start = Math.Clamp(start, 0, len);
        end = Math.Clamp(end, start, len);
        if (start == 0 && end == len) return rt;
        var result = new List<TextSpan>();
        var pos = 0;
        foreach (var s in rt.Spans)
        {
            var spanStart = pos;
            var spanEnd = pos + s.Text.Length;
            pos = spanEnd;
            if (!s.IsPlainRun)
            {
                if (spanStart >= start && spanStart < end) result.Add(s);
                continue;
            }
            var from = Math.Max(start, spanStart);
            var to = Math.Min(end, spanEnd);
            if (to > from) result.Add(s with { Text = s.Text.Substring(from - spanStart, to - from) });
        }
        return RichText.From(result);
    }

    public static RichText Concat(this RichText a, RichText b) =>
        a.IsEmpty ? b : b.IsEmpty ? a : RichText.From(a.Spans.Concat(b.Spans));

    public static RichText Insert(this RichText rt, int position, RichText insert)
    {
        var len = rt.Length();
        position = Math.Clamp(position, 0, len);
        return rt.Slice(0, position).Concat(insert).Concat(rt.Slice(position, len));
    }

    /// <summary>Inserts plain text that takes the marks of the character before it (like typing).</summary>
    public static RichText InsertText(this RichText rt, int position, string text)
    {
        if (text.Length == 0) return rt;
        var marks = MarksAt(rt, position - 1);
        return rt.Insert(position, RichText.From(new TextSpan(text, marks)));
    }

    public static RichText Delete(this RichText rt, int start, int end)
    {
        var len = rt.Length();
        return rt.Slice(0, Math.Clamp(start, 0, len)).Concat(rt.Slice(Math.Clamp(end, 0, len), len));
    }

    /// <summary>Changes the marks of everything in [start, end) (atomic spans included).</summary>
    public static RichText ApplyMarks(this RichText rt, int start, int end, Func<Marks, Marks> change)
    {
        var len = rt.Length();
        start = Math.Clamp(start, 0, len);
        end = Math.Clamp(end, start, len);
        if (start == end) return rt;
        var middle = rt.Slice(start, end);
        var changed = RichText.From(middle.Spans.Select(s => s with { Marks = change(s.EffectiveMarks) }));
        return rt.Slice(0, start).Concat(changed).Concat(rt.Slice(end, len));
    }

    /// <summary>True when every character in [start, end) satisfies <paramref name="predicate"/>.</summary>
    public static bool AllMarked(this RichText rt, int start, int end, Func<Marks, bool> predicate)
    {
        var range = rt.Slice(start, end);
        return !range.IsEmpty && range.Spans.All(s => predicate(s.EffectiveMarks));
    }

    /// <summary>Adds the mark to [start, end), or removes it when the whole range already has it.</summary>
    public static RichText ToggleMark(this RichText rt, int start, int end, MarkKind kind)
    {
        var has = rt.AllMarked(start, end, m => Get(m, kind));
        return rt.ApplyMarks(start, end, m => Set(m, kind, !has));
    }

    /// <summary>Sets (or clears, with null) a link on [start, end).</summary>
    public static RichText SetLink(this RichText rt, int start, int end, string? url) =>
        rt.ApplyMarks(start, end, m => m with { Link = string.IsNullOrWhiteSpace(url) ? null : url });

    public static Marks MarksAt(RichText rt, int index)
    {
        if (index < 0) return Marks.None;
        var pos = 0;
        foreach (var s in rt.Spans)
        {
            if (index < pos + s.Text.Length) return s.IsPlainRun ? s.EffectiveMarks with { Link = null } : Marks.None;
            pos += s.Text.Length;
        }
        return Marks.None;
    }

    public static bool Get(Marks m, MarkKind kind) => kind switch
    {
        MarkKind.Bold => m.Bold,
        MarkKind.Italic => m.Italic,
        MarkKind.Underline => m.Underline,
        MarkKind.Strike => m.Strike,
        _ => m.Code,
    };

    public static Marks Set(Marks m, MarkKind kind, bool on) => kind switch
    {
        MarkKind.Bold => m with { Bold = on },
        MarkKind.Italic => m with { Italic = on },
        MarkKind.Underline => m with { Underline = on },
        MarkKind.Strike => m with { Strike = on },
        _ => m with { Code = on },
    };
}
