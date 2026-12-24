using System.Runtime.CompilerServices;
using System.Text;
using Skalda.Core.Model;
using Skalda.Core.Theming;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.UI;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Converts between <see cref="RichText"/> and a RichEditBox document without losing anything Skalda stores.
/// Marks map to character formatting (code = monospace font). Links, page mentions, dates and inline
/// equations become RichEdit links with "skalda:" targets. RichEdit keeps link targets as hidden text, so
/// document positions differ from visible positions; <see cref="DocMap"/> translates between them.
/// Soft line breaks are '\n' in Skalda and '\v' in RichEdit.
/// </summary>
public static class RichTextBridge
{
    public const string CodeFont = "Cascadia Mono";
    private const string MentionPrefix = "skalda:mention/", DatePrefix = "skalda:date/", EquationPrefix = "skalda:eq/";

    /// <summary>The hidden link target of a page mention in the editor ("skalda:mention/&lt;pageId&gt;").</summary>
    public const string MentionLinkPrefix = MentionPrefix;

    private static readonly Dictionary<string, Color> TextColors = new()
    {
        ["gray"] = Color.FromArgb(255, 120, 119, 116), ["brown"] = Color.FromArgb(255, 159, 107, 83), ["orange"] = Color.FromArgb(255, 217, 115, 13),
        ["yellow"] = Color.FromArgb(255, 203, 145, 47), ["green"] = Color.FromArgb(255, 68, 131, 97), ["blue"] = Color.FromArgb(255, 51, 126, 169),
        ["purple"] = Color.FromArgb(255, 144, 101, 176), ["pink"] = Color.FromArgb(255, 193, 76, 138), ["red"] = Color.FromArgb(255, 212, 76, 71),
    };

    /// <summary>Per-box reverse table mapping rendered OKLCH-adapted colors back to canonical DB tokens ("red", "#RRGGBB") without overwriting storage.</summary>
    private static readonly ConditionalWeakTable<RichEditBox, Dictionary<Color, string>> DisplayedTokenMaps = new();

    internal static Rgb? TryResolveTokenRgb(string? colorToken)
    {
        if (string.IsNullOrWhiteSpace(colorToken)) return null;
        if (TextColors.TryGetValue(colorToken, out var c)) return new Rgb(c.R, c.G, c.B);
        return Rgb.TryParse(colorToken, out var hex) ? hex : null;
    }

    private static Rgb DefaultEffectiveBg(RichEditBox box)
    {
        var bg = PageSurface.Active.Color;
        return new Rgb(bg.R, bg.G, bg.B);
    }

    /// <summary>Replaces the document with <paramref name="rt"/> using active surface contrast.</summary>
    public static void Load(RichEditBox box, RichText rt) => Load(box, rt, DefaultEffectiveBg(box));

    /// <summary>Replaces the document with <paramref name="rt"/> adapting user color marks dynamically against <paramref name="effectiveBg"/>.</summary>
    public static void Load(RichEditBox box, RichText rt, Rgb effectiveBg)
    {
        var doc = box.Document;
        var visible = rt.PlainText.Replace('\n', '\v');
        doc.SetText(TextSetOptions.None, visible);
        var all = doc.GetRange(0, int.MaxValue);
        all.CharacterFormat.Bold = FormatEffect.Off;
        all.CharacterFormat.Italic = FormatEffect.Off;
        all.CharacterFormat.Underline = UnderlineType.None;
        all.CharacterFormat.Strikethrough = FormatEffect.Off;

        var tokenMap = DisplayedTokenMaps.GetOrCreateValue(box);
        tokenMap.Clear();

        // 1) character formats (positions are still 1:1 with visible text)
        var pos = 0;
        var links = new List<(int Start, int End, string Target)>();
        foreach (var s in rt.Spans)
        {
            var start = pos;
            var end = pos + s.Text.Length;
            pos = end;
            if (end == start) continue;
            var m = s.EffectiveMarks;
            var r = doc.GetRange(start, end);
            var cf = r.CharacterFormat;
            if (m.Bold) cf.Bold = FormatEffect.On;
            if (m.Italic) cf.Italic = FormatEffect.On;
            if (m.Underline) cf.Underline = UnderlineType.Single;
            if (m.Strike) cf.Strikethrough = FormatEffect.On;
            if (m.Code) cf.Name = CodeFont;
            if (m.Color is not null && TryResolveTokenRgb(m.Color) is { } rawRgb)
            {
                var adapted = AdaptiveContrastEngine.AdaptAccentForContrast(rawRgb, effectiveBg, Wcag.AaNormalText);
                var rendered = Color.FromArgb(255, adapted.R, adapted.G, adapted.B);
                cf.ForegroundColor = rendered;
                tokenMap[rendered] = m.Color;
            }

            var target = s.Mention is not null ? MentionPrefix + s.Mention
                : s.Date is not null ? DatePrefix + s.Date
                : s.Equation is not null ? EquationPrefix + Uri.EscapeDataString(s.Equation)
                : m.Link;
            if (target is not null) links.Add((start, end, target));
        }

        // 2) links last-to-first: each inserts hidden text, which would shift later positions.
        // Set WCAG AA adapted link foreground right after setting Link so Win32 RichEdit never falls back to #0000EE in Dark theme.
        var linkRgb = AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(0x25, 0x63, 0xEB), effectiveBg, Wcag.AaNormalText);
        var linkColor = Color.FromArgb(255, linkRgb.R, linkRgb.G, linkRgb.B);
        for (var i = links.Count - 1; i >= 0; i--)
        {
            var (start, end, target) = links[i];
            try
            {
                var lr = doc.GetRange(start, end);
                lr.Link = "\"" + target.Replace("\"", "%22") + "\"";
                lr.CharacterFormat.ForegroundColor = linkColor;
                tokenMap[linkColor] = "__link__";
            }
            catch (ArgumentException) { /* invalid link target: keep the text */ }
        }
    }

    /// <summary>Re-adapts existing colored spans and links in <paramref name="box"/> when the theme or page surface changes without reloading text.</summary>
    public static void RefreshContrast(RichEditBox box, Rgb effectiveBg)
    {
        if (!DisplayedTokenMaps.TryGetValue(box, out var map) || map.Count == 0) return;
        var doc = box.Document;
        var end = doc.GetRange(0, int.MaxValue).EndPosition;
        if (end <= 0) return;
        var nextMap = new Dictionary<Color, string>(map.Count);
        var pos = 0;
        while (pos < end)
        {
            var r = doc.GetRange(pos, pos + 1);
            r.Expand(TextRangeUnit.CharacterFormat);
            var segEnd = Math.Min(Math.Max(r.EndPosition, pos + 1), end);
            var seg = doc.GetRange(pos, segEnd);
            var cf = seg.CharacterFormat;
            if (map.TryGetValue(cf.ForegroundColor, out var token))
            {
                var rawRgb = token == "__link__" ? new Rgb(0x25, 0x63, 0xEB) : TryResolveTokenRgb(token);
                if (rawRgb is { } rgb)
                {
                    var adapted = AdaptiveContrastEngine.AdaptAccentForContrast(rgb, effectiveBg, Wcag.AaNormalText);
                    var rendered = Color.FromArgb(255, adapted.R, adapted.G, adapted.B);
                    if (cf.ForegroundColor != rendered) cf.ForegroundColor = rendered;
                    nextMap[rendered] = token;
                }
            }
            pos = segEnd;
        }
        if (nextMap.Count > 0)
        {
            map.Clear();
            foreach (var kv in nextMap) map[kv.Key] = kv.Value;
        }
    }

    /// <summary>Reads the document back. <paramref name="map"/> translates document ↔ visible positions.</summary>
    public static RichText Read(RichEditBox box, out DocMap map)
    {
        var doc = box.Document;
        var end = doc.GetRange(0, int.MaxValue).EndPosition;
        var spans = new List<TextSpan>();
        var docToVis = new List<int>(end + 1);
        var visToDoc = new List<int>(end + 1);
        var vis = 0;
        var pos = 0;
        while (pos < end)
        {
            var r = doc.GetRange(pos, pos + 1);
            r.Expand(TextRangeUnit.CharacterFormat);
            var runEnd = Math.Min(Math.Max(r.EndPosition, pos + 1), end);
            var seg = doc.GetRange(pos, runEnd);
            var cf = seg.CharacterFormat;
            seg.GetText(TextGetOptions.None, out var raw);
            var hidden = cf.Hidden == FormatEffect.On;
            if (hidden)
            {
                for (var i = pos; i < runEnd; i++) docToVis.Add(vis);
                pos = runEnd;
                continue;
            }

            var text = new StringBuilder(raw.Length);
            foreach (var ch in raw)
            {
                if (ch == '\r') continue; // the final paragraph mark (blocks are single paragraphs)
                text.Append(ch == '\v' || ch == '\n' ? '\n' : ch);
            }
            // keep the maps 1:1 per document character
            var k = 0;
            for (var i = pos; i < runEnd; i++)
            {
                docToVis.Add(vis + Math.Min(k, text.Length));
                if (k < raw.Length && raw[k] != '\r') { visToDoc.Add(i); }
                k++;
            }
            vis += text.Length;

            if (text.Length > 0)
            {
                string? link = null;
                try { link = seg.Link; } catch (ArgumentException) { }
                link = string.IsNullOrEmpty(link) ? null : link.Trim('"');
                var marks = new Marks(
                    Bold: cf.Bold == FormatEffect.On,
                    Italic: cf.Italic == FormatEffect.On,
                    Underline: link is null && cf.Underline is not UnderlineType.None and not UnderlineType.Undefined,
                    Strike: cf.Strikethrough == FormatEffect.On,
                    Code: string.Equals(cf.Name, CodeFont, StringComparison.OrdinalIgnoreCase),
                    Color: link is null ? ColorName(box, cf.ForegroundColor) : null,
                    Link: link is not null && !link.StartsWith("skalda:", StringComparison.Ordinal) ? link : null);
                var t = text.ToString();
                spans.Add(link switch
                {
                    not null when link.StartsWith(MentionPrefix, StringComparison.Ordinal) => new TextSpan(t, marks with { Link = null }, Mention: link[MentionPrefix.Length..]),
                    not null when link.StartsWith(DatePrefix, StringComparison.Ordinal) => new TextSpan(t, marks with { Link = null }, Date: link[DatePrefix.Length..]),
                    not null when link.StartsWith(EquationPrefix, StringComparison.Ordinal) => new TextSpan(t, marks with { Link = null }, Equation: Uri.UnescapeDataString(link[EquationPrefix.Length..])),
                    _ => new TextSpan(t, marks),
                });
            }
            pos = runEnd;
        }
        docToVis.Add(vis);
        visToDoc.Add(end);
        map = new DocMap(docToVis, visToDoc);
        return MergeAtomic(spans);
    }

    /// <summary>A mention/date/equation split into several runs (e.g. partly bold) becomes one span again.</summary>
    private static RichText MergeAtomic(List<TextSpan> spans)
    {
        var result = new List<TextSpan>();
        foreach (var s in spans)
        {
            if (result.Count > 0 && !s.IsPlainRun && result[^1] is { IsPlainRun: false } prev
                && prev.Mention == s.Mention && prev.Date == s.Date && prev.Equation == s.Equation)
            {
                result[^1] = prev with { Text = prev.Text + s.Text };
                continue;
            }
            result.Add(s);
        }
        return RichText.From(result);
    }

    internal static bool HasExplicitColor(Color c) => HasExplicitColor(null, c);

    internal static bool HasExplicitColor(RichEditBox? box, Color c) => ColorName(box, c) is not null;

    private static string? ColorName(RichEditBox? box, Color c)
    {
        if (box is not null && DisplayedTokenMaps.TryGetValue(box, out var map) && map.TryGetValue(c, out var token))
            return token == "__link__" ? null : token;
        foreach (var (name, color) in TextColors)
            if (color == c) return name;
        return null;
    }

    /// <summary>Visible caret/selection of the box.</summary>
    public static (int Start, int End) Selection(RichEditBox box, DocMap map)
    {
        var sel = box.Document.Selection;
        return (map.ToVisible(sel.StartPosition), map.ToVisible(sel.EndPosition));
    }

    /// <summary>Typing at the caret continues without marks (after an inline shortcut such as **bold**).</summary>
    public static void ClearTypingMarks(RichEditBox box)
    {
        var cf = box.Document.Selection.CharacterFormat;
        cf.Bold = FormatEffect.Off;
        cf.Italic = FormatEffect.Off;
        cf.Strikethrough = FormatEffect.Off;
        cf.Underline = UnderlineType.None;
        cf.Name = box.FontFamily.Source.Split(',')[0].Trim();
    }

    public static void SetCaret(RichEditBox box, DocMap map, int visible)
    {
        var doc = map.ToDocument(visible);
        box.Document.Selection.SetRange(doc, doc);
    }

    public static void Select(RichEditBox box, DocMap map, int start, int end) =>
        box.Document.Selection.SetRange(map.ToDocument(start), map.ToDocument(end));
}

/// <summary>Document ↔ visible position mapping for one snapshot of a RichEditBox document.</summary>
public sealed class DocMap(IReadOnlyList<int> docToVis, IReadOnlyList<int> visToDoc)
{
    public static readonly DocMap Identity = new([0], [0]);

    public int ToVisible(int doc) => docToVis.Count == 0 ? 0 : docToVis[Math.Clamp(doc, 0, docToVis.Count - 1)];

    public int ToDocument(int visible) => visToDoc.Count == 0 ? visible : visToDoc[Math.Clamp(visible, 0, visToDoc.Count - 1)];

    public int VisibleLength => visToDoc.Count - 1;
}
