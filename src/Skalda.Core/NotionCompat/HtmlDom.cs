using System.Net;
using System.Text;

namespace Skalda.Core.NotionCompat;

/// <summary>A minimal HTML tree (elements and text) for reading exported pages.</summary>
public sealed class HtmlNode
{
    public string? Tag { get; init; }
    public string Text { get; set; } = "";
    public Dictionary<string, string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<HtmlNode> Children { get; } = [];
    public HtmlNode? Parent { get; set; }

    public bool IsText => Tag is null;
    public string? this[string attribute] => Attributes.GetValueOrDefault(attribute);
    public bool HasClass(string c) => (this["class"] ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(c, StringComparer.OrdinalIgnoreCase);

    public IEnumerable<HtmlNode> Elements => Children.Where(c => !c.IsText);

    public IEnumerable<HtmlNode> Descendants()
    {
        foreach (var c in Children)
        {
            yield return c;
            foreach (var d in c.Descendants()) yield return d;
        }
    }

    public HtmlNode? Find(Func<HtmlNode, bool> predicate) => Descendants().FirstOrDefault(predicate);

    /// <summary>Concatenated text (whitespace collapsed unless inside &lt;pre&gt;).</summary>
    public string InnerText
    {
        get
        {
            var sb = new StringBuilder();
            Collect(this, sb);
            return sb.ToString();
        }
    }

    private static void Collect(HtmlNode n, StringBuilder sb)
    {
        if (n.IsText) { sb.Append(n.Text); return; }
        if (n.Tag is "br") { sb.Append('\n'); return; }
        if (n.Tag is "style" or "script") return;
        foreach (var c in n.Children) Collect(c, sb);
    }
}

/// <summary>Tolerant HTML parser: handles void tags, implicit closes of p/li, comments, entities and raw-text style/script.</summary>
public static class HtmlDom
{
    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
        { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr" };

    public static HtmlNode Parse(string html)
    {
        var root = new HtmlNode { Tag = "#root" };
        var current = root;
        var i = 0;
        var preDepth = 0;
        while (i < html.Length)
        {
            if (html[i] != '<')
            {
                var next = html.IndexOf('<', i);
                if (next < 0) next = html.Length;
                AddText(current, html[i..next], preDepth > 0);
                i = next;
                continue;
            }
            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                var end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = end < 0 ? html.Length : end + 3;
                continue;
            }
            if (i + 1 < html.Length && html[i + 1] is '!' or '?')
            {
                var end = html.IndexOf('>', i);
                i = end < 0 ? html.Length : end + 1;
                continue;
            }
            var close = html.IndexOf('>', i);
            if (close < 0) { AddText(current, html[i..], preDepth > 0); break; }
            var tagText = html[(i + 1)..close];
            i = close + 1;
            if (tagText.StartsWith('/'))
            {
                var name = tagText[1..].Trim().ToLowerInvariant();
                for (var n = current; n is not null && n != root; n = n.Parent)
                {
                    if (n.Tag != name) continue;
                    if (name == "pre") preDepth = Math.Max(0, preDepth - 1);
                    current = n.Parent!;
                    break;
                }
                continue;
            }
            var selfClosing = tagText.EndsWith('/');
            if (selfClosing) tagText = tagText[..^1];
            var (tag, attrs) = ParseTag(tagText);
            if (tag.Length == 0) continue;

            // implicit closes (HTML optional end tags)
            current = tag switch
            {
                "p" => CloseOpen(current, root, n => n.Tag == "p", n => n.Tag is "div" or "ul" or "ol" or "table" or "details" or "figure" or "blockquote" or "li"),
                "li" => CloseOpen(current, root, n => n.Tag == "li", n => n.Tag is "ul" or "ol"),
                "td" or "th" => CloseOpen(current, root, n => n.Tag is "td" or "th", n => n.Tag is "tr" or "table"),
                "tr" => CloseOpen(current, root, n => n.Tag == "tr", n => n.Tag is "table" or "thead" or "tbody"),
                _ => current,
            };

            var el = new HtmlNode { Tag = tag, Parent = current };
            foreach (var (k, v) in attrs) el.Attributes[k] = v;
            current.Children.Add(el);
            if (Void.Contains(tag) || selfClosing) continue;
            if (tag is "style" or "script")
            {
                var endTag = html.IndexOf("</" + tag, i, StringComparison.OrdinalIgnoreCase);
                var raw = endTag < 0 ? html[i..] : html[i..endTag];
                el.Children.Add(new HtmlNode { Text = raw, Parent = el });
                i = endTag < 0 ? html.Length : html.IndexOf('>', endTag) + 1;
                continue;
            }
            if (tag == "pre") preDepth++;
            current = el;
        }
        return root;
    }

    /// <summary>If an element matching <paramref name="open"/> is open below the nearest <paramref name="stop"/>, closes it.</summary>
    private static HtmlNode CloseOpen(HtmlNode current, HtmlNode root, Func<HtmlNode, bool> open, Func<HtmlNode, bool> stop)
    {
        for (var n = current; n is not null && n != root; n = n.Parent)
        {
            if (open(n)) return n.Parent!;
            if (stop(n)) break;
        }
        return current;
    }

    private static void AddText(HtmlNode parent, string raw, bool pre)
    {
        var text = WebUtility.HtmlDecode(raw);
        if (!pre) text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
        if (text.Length == 0) return;
        parent.Children.Add(new HtmlNode { Text = text, Parent = parent });
    }

    private static (string Tag, List<(string, string)> Attrs) ParseTag(string s)
    {
        var i = 0;
        while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
        var tag = s[..i].ToLowerInvariant();
        var attrs = new List<(string, string)>();
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            var start = i;
            while (i < s.Length && s[i] != '=' && !char.IsWhiteSpace(s[i])) i++;
            if (i == start) { i++; continue; }
            var name = s[start..i];
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            var value = "";
            if (i < s.Length && s[i] == '=')
            {
                i++;
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                if (i < s.Length && s[i] is '"' or '\'')
                {
                    var q = s[i++];
                    var end = s.IndexOf(q, i);
                    if (end < 0) end = s.Length;
                    value = s[i..end];
                    i = Math.Min(s.Length, end + 1);
                }
                else
                {
                    var vs = i;
                    while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
                    value = s[vs..i];
                }
            }
            attrs.Add((name, WebUtility.HtmlDecode(value)));
        }
        return (tag, attrs);
    }
}
