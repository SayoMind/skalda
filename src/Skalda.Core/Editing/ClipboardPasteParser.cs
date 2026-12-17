using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;

namespace Skalda.Core.Editing;

/// <summary>
/// Lossless clipboard paste parser for Notion, browsers, and plain text.
/// Handles Windows <c>CF_HTML</c> (using UTF-8 byte offsets for <c>StartFragment</c>/<c>EndFragment</c>, preventing
/// Cyrillic/Unicode truncation), parses rich block/inline structure, and cross-checks extracted text against
/// <c>CF_UNICODETEXT</c> (<paramref name="plainText"/>) with automatic multi-line plain-text fallback whenever
/// HTML is missing or loses content.
/// </summary>
public static partial class ClipboardPasteParser
{
    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "h1", "h2", "h3", "h4", "h5", "h6",
        "p", "div", "section", "article", "main", "aside", "header", "footer", "nav",
        "ul", "ol", "li", "blockquote", "pre", "hr", "table", "thead", "tbody", "tr", "figure", "details", "summary",
    };

    /// <summary>
    /// Parses clipboard payloads (<paramref name="cfHtml"/> and/or <paramref name="plainText"/>) into Skalda blocks
    /// without losing text or structure.
    /// </summary>
    public static IReadOnlyList<NewBlock> Parse(string? cfHtml, string? plainText)
    {
        var hasHtml = !string.IsNullOrWhiteSpace(cfHtml);
        var hasPlain = !string.IsNullOrWhiteSpace(plainText);
        if (!hasHtml && !hasPlain) return [];

        IReadOnlyList<NewBlock> htmlBlocks = hasHtml ? ParseHtml(cfHtml!) : [];
        if (!hasPlain) return htmlBlocks;

        if (htmlBlocks.Count == 0)
            return ParsePlainText(plainText!);

        // Cross-check extracted text volume against PlainText so malformed/truncated CF_HTML never drops content.
        var htmlTextLen = CountSignificantChars(FlattenText(htmlBlocks));
        var plainTextLen = CountSignificantChars(StripMarkdownMarkers(plainText!));
        if (plainTextLen > 0 && htmlTextLen < (int)Math.Ceiling(plainTextLen * 0.85))
            return ParsePlainText(plainText!);

        return htmlBlocks;
    }

    /// <summary>
    /// Extracts the HTML fragment from a Windows <c>CF_HTML</c> payload using UTF-8 byte offsets (per Microsoft
    /// CF_HTML spec) and/or <c>&lt;!--StartFragment--&gt;</c>…<c>&lt;!--EndFragment--&gt;</c> markers.
    /// Also accepts raw HTML without CF_HTML headers.
    /// </summary>
    public static string ExtractCfHtmlFragment(string cfHtml)
    {
        if (string.IsNullOrEmpty(cfHtml)) return "";

        // 1. Prefer explicit <!--StartFragment--> ... <!--EndFragment--> markers when present and well-formed,
        //    because they are completely immune to buggy producers writing char offsets instead of byte offsets.
        const string startMarker = "<!--StartFragment-->";
        const string endMarker = "<!--EndFragment-->";
        var markerStart = cfHtml.IndexOf(startMarker, StringComparison.OrdinalIgnoreCase);
        var markerEnd = markerStart >= 0 ? cfHtml.IndexOf(endMarker, markerStart + startMarker.Length, StringComparison.OrdinalIgnoreCase) : -1;
        if (markerStart >= 0 && markerEnd > markerStart)
            return cfHtml[(markerStart + startMarker.Length)..markerEnd];

        // 2. Otherwise slice using CF_HTML UTF-8 byte offsets (StartFragment / EndFragment, or StartHTML / EndHTML).
        var startFrag = TryParseHeaderOffset(cfHtml, "StartFragment:");
        var endFrag = TryParseHeaderOffset(cfHtml, "EndFragment:");
        if (startFrag is >= 0 && endFrag is > 0 && endFrag > startFrag)
        {
            var utf8 = Encoding.UTF8.GetBytes(cfHtml);
            if (endFrag <= utf8.Length)
                return Encoding.UTF8.GetString(utf8, startFrag.Value, endFrag.Value - startFrag.Value);
        }

        var startHtml = TryParseHeaderOffset(cfHtml, "StartHTML:");
        var endHtml = TryParseHeaderOffset(cfHtml, "EndHTML:");
        if (startHtml is >= 0 && endHtml is > 0 && endHtml > startHtml)
        {
            var utf8 = Encoding.UTF8.GetBytes(cfHtml);
            if (endHtml <= utf8.Length)
                return Encoding.UTF8.GetString(utf8, startHtml.Value, endHtml.Value - startHtml.Value);
        }

        // 3. Raw HTML without CF_HTML headers (strip any leading header block if present).
        var firstTag = cfHtml.IndexOf('<');
        return firstTag > 0 && cfHtml.StartsWith("Version:", StringComparison.OrdinalIgnoreCase)
            ? cfHtml[firstTag..]
            : cfHtml;
    }

    /// <summary>Parses a Notion/browser HTML fragment (or full CF_HTML string) into Skalda blocks.</summary>
    public static IReadOnlyList<NewBlock> ParseHtml(string htmlOrCfHtml)
    {
        var fragment = ExtractCfHtmlFragment(htmlOrCfHtml);
        if (string.IsNullOrWhiteSpace(fragment)) return [];

        var doc = HtmlDom.Parse(fragment);
        var body = doc.Find(n => n.Tag == "body") ?? doc;
        var result = new List<NewBlock>();
        ConvertContainer(body, result);
        return result;
    }

    /// <summary>Parses plain text / Markdown lines into Skalda blocks without dropping any lines.</summary>
    public static IReadOnlyList<NewBlock> ParsePlainText(string plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText)) return [];
        var normalized = plainText.Replace("\r\n", "\n").Replace('\r', '\n');
        var blocks = PlainTextBlocks.Parse(normalized);
        if (blocks.Count > 0) return blocks;

        // Safety net: if every line was whitespace-only except control chars, emit a single paragraph
        var trimmed = normalized.Trim();
        return trimmed.Length > 0 ? [new NewBlock(BlockTypes.Paragraph, RichText.Plain(trimmed))] : [];
    }

    // ------------------------------------------------------------------ HTML tree conversion

    private static void ConvertContainer(HtmlNode container, List<NewBlock> into)
    {
        var inlineBuffer = new List<HtmlNode>();

        void FlushInline()
        {
            if (inlineBuffer.Count == 0) return;
            EmitInlineSegments(inlineBuffer, into);
            inlineBuffer.Clear();
        }

        foreach (var child in container.Children)
        {
            if (child.IsText)
            {
                if (!string.IsNullOrWhiteSpace(child.Text))
                    inlineBuffer.Add(child);
                continue;
            }

            if (child.Tag is "style" or "script" or "head" or "title" or "meta" or "link" or "noscript")
                continue;

            if (IsBlockElement(child))
            {
                FlushInline();
                ConvertBlock(child, into);
            }
            else
            {
                inlineBuffer.Add(child);
            }
        }

        FlushInline();
    }

    private static bool IsBlockElement(HtmlNode node) =>
        !node.IsText && node.Tag is not null && BlockTags.Contains(node.Tag);

    private static void ConvertBlock(HtmlNode n, List<NewBlock> into)
    {
        switch (n.Tag)
        {
            case "h1":
                EmitTextBlock(BlockTypes.Heading1, n, into);
                return;
            case "h2":
                EmitTextBlock(BlockTypes.Heading2, n, into);
                return;
            case "h3" or "h4" or "h5" or "h6":
                EmitTextBlock(BlockTypes.Heading3, n, into);
                return;
            case "p":
                EmitInlineLinesAsBlocks(n, BlockTypes.Paragraph, "{}", into);
                return;
            case "hr":
                into.Add(new NewBlock(BlockTypes.Divider, RichText.Empty));
                return;
            case "blockquote":
            {
                if (HasDirectOrNestedBlockChildren(n))
                {
                    var inner = new List<NewBlock>();
                    ConvertContainer(n, inner);
                    foreach (var b in inner)
                    {
                        if (b.Type == BlockTypes.Paragraph)
                            into.Add(b with { Type = BlockTypes.Quote });
                        else
                            into.Add(b);
                    }
                }
                else
                {
                    EmitInlineLinesAsBlocks(n, BlockTypes.Quote, "{}", into);
                }
                return;
            }
            case "pre":
            {
                var code = n.Find(c => c.Tag == "code") ?? n;
                var lang = DetectCodeLanguage(n, code);
                var rawCode = code.InnerText.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n');
                into.Add(new NewBlock(
                    BlockTypes.Code,
                    RichText.Plain(rawCode),
                    new JsonObject { ["language"] = lang }.ToJsonString()));
                return;
            }
            case "ul" or "ol":
                ConvertList(n, into);
                return;
            case "li":
                ConvertListItem(n, isOrdered: false, isTodoList: false, into);
                return;
            case "details":
            {
                var summary = n.Elements.FirstOrDefault(e => e.Tag == "summary");
                var titleRt = summary is not null ? ExtractRichText(summary) : RichText.Empty;
                var kids = new List<NewBlock>();
                foreach (var c in n.Children)
                {
                    if (ReferenceEquals(c, summary)) continue;
                    if (c.IsText)
                    {
                        if (!string.IsNullOrWhiteSpace(c.Text))
                            kids.Add(new NewBlock(BlockTypes.Paragraph, RichText.Plain(c.Text.Trim())));
                    }
                    else if (IsBlockElement(c))
                    {
                        ConvertBlock(c, kids);
                    }
                    else
                    {
                        EmitInlineSegments([c], kids);
                    }
                }
                into.Add(new NewBlock(BlockTypes.Toggle, titleRt, "{}", kids));
                return;
            }
            case "table":
                ConvertTable(n, into);
                return;
            default:
            {
                // Notion often wraps todos in <div class="notion-to_do-block"> or <div data-block-id="..."> with <input type="checkbox">
                if (TryDetectTodoDiv(n, out var isChecked))
                {
                    var rt = ExtractRichText(n, skipCheckboxes: true);
                    if (!rt.IsEmpty)
                    {
                        into.Add(new NewBlock(
                            BlockTypes.Todo,
                            rt,
                            new JsonObject { ["checked"] = isChecked }.ToJsonString()));
                        return;
                    }
                }

                // Generic block wrapper (<div>, <section>, <article>, <figure>, etc.)
                if (HasDirectOrNestedBlockChildren(n))
                    ConvertContainer(n, into);
                else
                    EmitInlineLinesAsBlocks(n, BlockTypes.Paragraph, "{}", into);
                return;
            }
        }
    }

    private static void ConvertList(HtmlNode list, List<NewBlock> into)
    {
        var isOrdered = list.Tag == "ol";
        var isTodoList = list.HasClass("to-do-list");

        foreach (var child in list.Children)
        {
            if (child.IsText)
            {
                if (!string.IsNullOrWhiteSpace(child.Text))
                    into.Add(new NewBlock(BlockTypes.Paragraph, RichText.Plain(child.Text.Trim())));
                continue;
            }
            if (child.Tag == "li")
            {
                ConvertListItem(child, isOrdered, isTodoList, into);
            }
            else if (child.Tag is "ul" or "ol")
            {
                // Notion sometimes emits nested <ul>/<ol> as a direct sibling inside <ul>/<ol>
                if (into.Count > 0)
                {
                    var nested = new List<NewBlock>();
                    ConvertList(child, nested);
                    if (nested.Count > 0)
                    {
                        var last = into[^1];
                        var combined = new List<NewBlock>(last.Children ?? []);
                        combined.AddRange(nested);
                        into[^1] = last with { Children = combined };
                    }
                }
                else
                {
                    ConvertList(child, into);
                }
            }
            else if (IsBlockElement(child))
            {
                ConvertBlock(child, into);
            }
        }
    }

    private static void ConvertListItem(HtmlNode li, bool isOrdered, bool isTodoList, List<NewBlock> into)
    {
        var checkbox = li.Find(c =>
            (c.Tag == "input" && string.Equals(c["type"], "checkbox", StringComparison.OrdinalIgnoreCase))
            || c.HasClass("checkbox-on")
            || c.HasClass("checkbox-off"));
        var isTodo = isTodoList || checkbox is not null;
        var isChecked = false;
        if (checkbox is not null)
        {
            isChecked = checkbox.Attributes.ContainsKey("checked")
                || string.Equals(checkbox["aria-checked"], "true", StringComparison.OrdinalIgnoreCase)
                || checkbox.HasClass("checkbox-on");
        }

        // Collect direct inline content of the <li> (excluding nested lists / nested block containers)
        var ownInlineNodes = new List<HtmlNode>();
        var nestedBlocks = new List<NewBlock>();

        foreach (var child in li.Children)
        {
            if (child.IsText)
            {
                ownInlineNodes.Add(child);
                continue;
            }
            if (child.Tag is "ul" or "ol")
            {
                ConvertList(child, nestedBlocks);
            }
            else if (child.Tag is "pre" or "blockquote" or "hr" or "table" or "details")
            {
                ConvertBlock(child, nestedBlocks);
            }
            else if (child.Tag is "p" or "div" && ownInlineNodes.Count == 0 && !HasBlockDescendants(child))
            {
                // First <p> or <div> inside <li> is the item's own text
                ownInlineNodes.AddRange(child.Children);
            }
            else if (child.Tag is "p" or "div" && HasBlockDescendants(child))
            {
                ConvertContainer(child, nestedBlocks);
            }
            else if (child.Tag is "p" or "div")
            {
                // Subsequent <p>/<div> inside <li> becomes a child paragraph so no text is lost
                ConvertBlock(child, nestedBlocks);
            }
            else
            {
                ownInlineNodes.Add(child);
            }
        }

        var rt = BuildRichTextFromNodes(ownInlineNodes, skipCheckboxes: true);
        if (!isTodo && !rt.IsEmpty)
        {
            var plain = rt.PlainText;
            if (plain.StartsWith("[ ] ", StringComparison.Ordinal) || plain.StartsWith("☐ ", StringComparison.Ordinal))
            {
                isTodo = true;
                isChecked = false;
                rt = rt.Delete(0, plain.StartsWith("[ ] ", StringComparison.Ordinal) ? 4 : 2);
            }
            else if (plain.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase) || plain.StartsWith("☑ ", StringComparison.Ordinal))
            {
                isTodo = true;
                isChecked = true;
                rt = rt.Delete(0, plain.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase) ? 4 : 2);
            }
        }

        var type = isTodo ? BlockTypes.Todo : isOrdered ? BlockTypes.Numbered : BlockTypes.Bulleted;
        var props = isTodo ? new JsonObject { ["checked"] = isChecked }.ToJsonString() : "{}";

        if (!rt.IsEmpty || nestedBlocks.Count > 0)
            into.Add(new NewBlock(type, rt, props, nestedBlocks));
    }

    private static void ConvertTable(HtmlNode table, List<NewBlock> into)
    {
        var rows = table.Descendants().Where(n => n.Tag == "tr").ToList();
        if (rows.Count == 0) return;

        var tableRows = new List<NewBlock>();
        var maxCols = 1;
        foreach (var tr in rows)
        {
            var cells = tr.Elements.Where(e => e.Tag is "td" or "th").Select(e => e.InnerText.Trim()).ToList();
            if (cells.Count == 0) continue;
            maxCols = Math.Max(maxCols, cells.Count);
            var arr = new JsonArray(cells.Select(c => (JsonNode)JsonValue.Create(c)).ToArray());
            tableRows.Add(new NewBlock(BlockTypes.TableRow, RichText.Empty, new JsonObject { ["cells"] = arr }.ToJsonString()));
        }

        if (tableRows.Count > 0)
        {
            into.Add(new NewBlock(
                BlockTypes.Table,
                RichText.Empty,
                new JsonObject { ["columns"] = maxCols, ["hasHeader"] = true }.ToJsonString(),
                tableRows));
        }
    }

    private static bool TryDetectTodoDiv(HtmlNode div, out bool isChecked)
    {
        isChecked = false;
        if (div.Tag != "div") return false;
        var hasTodoClass = div.HasClass("notion-to_do-block") || div.HasClass("to-do");
        var directInput = div.Elements.FirstOrDefault(e =>
            e.Tag == "input" && string.Equals(e["type"], "checkbox", StringComparison.OrdinalIgnoreCase));
        if (!hasTodoClass && directInput is null) return false;
        if (HasDirectOrNestedBlockChildren(div) && directInput is null) return false;

        var cb = directInput ?? div.Find(e =>
            e.Tag == "input" && string.Equals(e["type"], "checkbox", StringComparison.OrdinalIgnoreCase));
        if (cb is not null)
            isChecked = cb.Attributes.ContainsKey("checked") || string.Equals(cb["aria-checked"], "true", StringComparison.OrdinalIgnoreCase);
        else if (div.Find(e => e.HasClass("checkbox-on")) is not null)
            isChecked = true;
        return true;
    }

    private static bool HasDirectOrNestedBlockChildren(HtmlNode node) =>
        node.Children.Any(c => !c.IsText && (IsBlockElement(c) || HasBlockDescendants(c)));

    private static bool HasBlockDescendants(HtmlNode node)
    {
        foreach (var c in node.Children)
        {
            if (c.IsText) continue;
            if (IsBlockElement(c)) return true;
            if (HasBlockDescendants(c)) return true;
        }
        return false;
    }

    private static string DetectCodeLanguage(HtmlNode pre, HtmlNode code)
    {
        var attrLang = pre["data-language"] ?? code["data-language"];
        if (!string.IsNullOrWhiteSpace(attrLang)) return attrLang.Trim().ToLowerInvariant();
        foreach (var cls in $"{pre["class"]} {code["class"]}".Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (cls.StartsWith("language-", StringComparison.OrdinalIgnoreCase) && cls.Length > 9)
                return cls[9..].ToLowerInvariant();
            if (cls.StartsWith("lang-", StringComparison.OrdinalIgnoreCase) && cls.Length > 5)
                return cls[5..].ToLowerInvariant();
        }
        return "plain";
    }

    // ------------------------------------------------------------------ Inline rich text extraction

    private static void EmitTextBlock(string type, HtmlNode n, List<NewBlock> into)
    {
        var rt = ExtractRichText(n);
        if (!rt.IsEmpty) into.Add(new NewBlock(type, rt));
    }

    private static void EmitInlineLinesAsBlocks(HtmlNode container, string blockType, string propsJson, List<NewBlock> into) =>
        EmitInlineSegments(container.Children, into, blockType, propsJson);

    private static void EmitInlineSegments(
        IEnumerable<HtmlNode> nodes,
        List<NewBlock> into,
        string blockType = BlockTypes.Paragraph,
        string propsJson = "{}")
    {
        var lines = new List<List<TextSpan>> { new() };
        foreach (var node in nodes)
            CollectInline(node, Marks.None, lines, skipCheckboxes: false);

        foreach (var line in lines)
        {
            var rt = TrimRichText(RichText.From(line));
            if (!rt.IsEmpty)
                into.Add(new NewBlock(blockType, rt, propsJson));
        }
    }

    private static RichText ExtractRichText(HtmlNode container, bool skipCheckboxes = false) =>
        BuildRichTextFromNodes(container.Children, skipCheckboxes);

    private static RichText BuildRichTextFromNodes(IEnumerable<HtmlNode> nodes, bool skipCheckboxes)
    {
        var lines = new List<List<TextSpan>> { new() };
        foreach (var node in nodes)
            CollectInline(node, Marks.None, lines, skipCheckboxes);

        var merged = new List<TextSpan>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0 && lines[i].Count > 0 && merged.Count > 0)
                merged.Add(new TextSpan(" "));
            merged.AddRange(lines[i]);
        }
        return TrimRichText(RichText.From(merged));
    }

    private static void CollectInline(HtmlNode n, Marks marks, List<List<TextSpan>> lines, bool skipCheckboxes)
    {
        if (n.IsText)
        {
            if (n.Text.Length > 0)
                lines[^1].Add(new TextSpan(n.Text, marks.IsNone ? null : marks));
            return;
        }

        if (n.Tag is "style" or "script" or "head" or "meta" or "title") return;
        if (skipCheckboxes && (n.Tag == "input" || n.HasClass("checkbox-on") || n.HasClass("checkbox-off"))) return;

        if (n.Tag == "br")
        {
            lines.Add([]);
            return;
        }

        var nextMarks = ApplyInlineMarks(n, marks);
        foreach (var child in n.Children)
            CollectInline(child, nextMarks, lines, skipCheckboxes);
    }

    private static Marks ApplyInlineMarks(HtmlNode n, Marks current)
    {
        var m = n.Tag switch
        {
            "strong" or "b" => current with { Bold = true },
            "em" or "i" => current with { Italic = true },
            "u" => current with { Underline = true },
            "s" or "del" or "strike" => current with { Strike = true },
            "code" or "kbd" => current with { Code = true },
            "a" when !string.IsNullOrWhiteSpace(n["href"]) => current with { Link = n["href"]!.Trim() },
            _ => current,
        };

        if (n["style"] is { Length: > 0 } style)
        {
            var s = style.ToLowerInvariant();
            if (s.Contains("font-weight:bold") || s.Contains("font-weight: bold") || s.Contains("font-weight:600") || s.Contains("font-weight: 600") || s.Contains("font-weight:700") || s.Contains("font-weight: 700"))
                m = m with { Bold = true };
            if (s.Contains("font-style:italic") || s.Contains("font-style: italic"))
                m = m with { Italic = true };
            if (s.Contains("underline"))
                m = m with { Underline = true };
            if (s.Contains("line-through"))
                m = m with { Strike = true };
        }

        return m;
    }

    private static RichText TrimRichText(RichText rt)
    {
        if (rt.IsEmpty) return RichText.Empty;
        var plain = rt.PlainText;
        var lead = 0;
        while (lead < plain.Length && char.IsWhiteSpace(plain[lead])) lead++;
        if (lead == plain.Length) return RichText.Empty;
        var trail = plain.Length;
        while (trail > lead && char.IsWhiteSpace(plain[trail - 1])) trail--;
        if (lead == 0 && trail == plain.Length) return rt;
        return rt.Slice(lead, trail);
    }

    // ------------------------------------------------------------------ Helpers

    private static int? TryParseHeaderOffset(string cfHtml, string headerName)
    {
        var idx = cfHtml.IndexOf(headerName, StringComparison.OrdinalIgnoreCase);
        if (idx < 0 || idx > 512) return null;
        var start = idx + headerName.Length;
        var end = start;
        while (end < cfHtml.Length && cfHtml[end] is not ('\r' or '\n')) end++;
        var raw = cfHtml[start..end].Trim();
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    private static string FlattenText(IReadOnlyList<NewBlock> blocks)
    {
        var sb = new StringBuilder();
        void Walk(IReadOnlyList<NewBlock> list)
        {
            foreach (var b in list)
            {
                if (!b.Content.IsEmpty) sb.Append(b.Content.PlainText).Append(' ');
                if (b.Children is { Count: > 0 }) Walk(b.Children);
            }
        }
        Walk(blocks);
        return sb.ToString();
    }

    private static string StripMarkdownMarkers(string text) =>
        MarkdownSyntaxRegex().Replace(text, " ");

    private static int CountSignificantChars(string text)
    {
        var count = 0;
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch)) count++;
        }
        return count;
    }

    [GeneratedRegex(@"(^|\n)\s*(#{1,6}\s+|[-*+]\s+\[[ xX]\]\s+|[-*+]\s+|\d+\.\s+|>\s+|```[^\n]*)", RegexOptions.Compiled)]
    private static partial Regex MarkdownSyntaxRegex();
}
