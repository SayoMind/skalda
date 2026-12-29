using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.NotionCompat;

/// <summary>A page parsed from a Notion Markdown export.</summary>
public sealed record ParsedPage(string? Title, IReadOnlyList<(string Key, string Value)> Properties, List<ImportBlock> Blocks);

/// <summary>
/// Parses the Markdown that Notion writes for a page: "# Title", then (for database rows) "Key: value" lines,
/// then blocks. Supports headings, paragraphs (soft line breaks), bulleted/numbered lists, to-dos, quotes,
/// callouts (&lt;aside&gt;), code fences, block equations ($$), dividers, pipe tables, images, file and page links,
/// bare URLs (bookmarks), nesting by indentation, and inline bold/italic/code/strike/links/$equations$.
/// </summary>
public static partial class NotionMarkdown
{
    public static ParsedPage Parse(string markdown, IImportLinks links, bool isRow = false)
    {
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        var i = 0;
        while (i < lines.Count && lines[i].Trim().Length == 0) i++;
        string? title = null;
        if (i < lines.Count && lines[i].StartsWith("# ", StringComparison.Ordinal))
        {
            title = Unescape(lines[i][2..].Trim());
            i++;
        }

        var props = new List<(string, string)>();
        if (isRow)
        {
            while (i < lines.Count && lines[i].Trim().Length == 0) i++;
            while (i < lines.Count && PropertyLine().Match(lines[i]) is { Success: true } m)
            {
                props.Add((m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim()));
                i++;
            }
        }

        var blocks = new Parser(lines, i, links).ParseAll();
        return new ParsedPage(title, props, blocks);
    }

    private sealed class Parser(List<string> lines, int start, IImportLinks links)
    {
        private int _i = start;

        public List<ImportBlock> ParseAll()
        {
            var roots = new List<ImportBlock>();
            var stack = new List<(int Indent, ImportBlock Block)>();
            while (_i < lines.Count)
            {
                var raw = lines[_i];
                if (raw.Trim().Length == 0) { _i++; continue; }
                var indent = IndentOf(raw);
                var block = ParseBlock(indent);
                if (block is null) continue;

                while (stack.Count > 0 && stack[^1].Indent >= indent) stack.RemoveAt(stack.Count - 1);
                if (stack.Count > 0 && indent > 0) stack[^1].Block.Children.Add(block);
                else { roots.Add(block); stack.Clear(); }
                stack.Add((indent, block));
            }
            return roots;
        }

        private static int IndentOf(string s)
        {
            var n = 0;
            foreach (var c in s)
            {
                if (c == ' ') n++;
                else if (c == '\t') n += 4;
                else break;
            }
            return n;
        }

        /// <summary>Parses the block starting at the current line (which may consume several lines).</summary>
        private ImportBlock? ParseBlock(int indent)
        {
            var line = lines[_i].Trim();
            var content = lines[_i].TrimStart();

            // fenced code
            if (content.StartsWith("```", StringComparison.Ordinal))
            {
                var lang = content[3..].Trim();
                var sb = new StringBuilder();
                _i++;
                while (_i < lines.Count && !lines[_i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    if (sb.Length > 0) sb.Append('\n');
                    var l = lines[_i];
                    sb.Append(l.Length >= indent && IndentOf(l) >= indent ? l[Math.Min(indent, l.Length)..] : l.TrimStart());
                    _i++;
                }
                _i++;
                return new ImportBlock(BlockTypes.Code, RichText.Plain(sb.ToString()), new JsonObject { ["language"] = NormalizeLanguage(lang) });
            }

            // block equation
            if (line == "$$" || (line.StartsWith("$$", StringComparison.Ordinal) && line.EndsWith("$$", StringComparison.Ordinal) && line.Length > 4))
            {
                string expr;
                if (line != "$$") { expr = line[2..^2].Trim(); _i++; }
                else
                {
                    var sb = new StringBuilder();
                    _i++;
                    while (_i < lines.Count && lines[_i].Trim() != "$$")
                    {
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append(lines[_i].Trim());
                        _i++;
                    }
                    _i++;
                    expr = sb.ToString();
                }
                return new ImportBlock(BlockTypes.Equation, RichText.Empty, new JsonObject { ["expression"] = expr });
            }

            // collapsible block: <details><summary>Title</summary> … </details> becomes a toggle (a "## " summary a toggle heading)
            if (line.StartsWith("<details", StringComparison.OrdinalIgnoreCase))
                return ParseDetails();

            // a lone "&nbsp;" (or <br>) line keeps an empty paragraph (written by the Markdown export)
            if (line is "&nbsp;" or "<br>" or "<br/>" or "<br />") { _i++; return new ImportBlock(BlockTypes.Paragraph); }

            // Obsidian embeds: ![[picture.png]] is an image or file, ![[Some page]] a link to that page
            if (EmbedLine().Match(line) is { Success: true } embed)
            {
                _i++;
                var target = embed.Groups[1].Value.Trim();
                if (Path.HasExtension(target) && !target.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                    return MediaBlock(IsImagePath(target) ? BlockTypes.Image : BlockTypes.File, target, embed.Groups[2].Success ? embed.Groups[2].Value : Path.GetFileName(target));
                var page = links.PageId(target) ?? links.PageByTitle(target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(target.Split('#')[0]) : target.Split('#')[0]);
                return page is not null
                    ? new ImportBlock(BlockTypes.LinkToPage, null, new JsonObject { ["page"] = page })
                    : new ImportBlock(BlockTypes.Paragraph, RichText.Plain(target));
            }

            // callout
            if (line.StartsWith("<aside>", StringComparison.OrdinalIgnoreCase))

            {
                var body = new List<string>();
                var first = line[7..].Trim();
                if (first.Length > 0) body.Add(first);
                _i++;
                while (_i < lines.Count && !lines[_i].Trim().StartsWith("</aside>", StringComparison.OrdinalIgnoreCase))
                {
                    body.Add(lines[_i]);
                    _i++;
                }
                _i++;
                var text = string.Join("\n", body).Trim();
                var icon = "💡";
                var m = LeadingEmoji().Match(text);
                if (m.Success) { icon = m.Value.Trim(); text = text[m.Length..].TrimStart(); }
                var callout = new ImportBlock(BlockTypes.Callout, null, new JsonObject { ["icon"] = icon });
                var parts = text.Split("\n\n", 2);
                callout.Content = Inline(parts[0].Trim());
                if (parts.Length > 1) callout.Children.AddRange(new Parser([.. parts[1].Split('\n')], 0, links).ParseAll());
                return callout;
            }

            // divider
            if (line is "---" or "***" or "___") { _i++; return new ImportBlock(BlockTypes.Divider); }

            // table
            if (line.StartsWith('|') && _i + 1 < lines.Count && TableSeparator().IsMatch(lines[_i + 1].Trim()))
                return ParseTable();

            // headings (the page title was consumed already; extra "# " are heading 1)
            if (HeadingPrefix().Match(line) is { Success: true } h)
            {
                _i++;
                var level = Math.Min(3, h.Groups[1].Length);
                return new ImportBlock(level switch { 1 => BlockTypes.Heading1, 2 => BlockTypes.Heading2, _ => BlockTypes.Heading3 }, Inline(line[h.Length..].Trim()));
            }

            // lists and to-dos
            if (TodoPrefix().Match(line) is { Success: true } td)
            {
                _i++;
                return new ImportBlock(BlockTypes.Todo, Inline(line[td.Length..]), new JsonObject { ["checked"] = td.Groups[1].Value is "x" or "X" });
            }
            if (BulletPrefix().Match(line) is { Success: true } bp)
            {
                _i++;
                return new ImportBlock(BlockTypes.Bulleted, Inline(line[bp.Length..]));
            }
            if (NumberPrefix().Match(line) is { Success: true } np)
            {
                _i++;
                return new ImportBlock(BlockTypes.Numbered, Inline(line[np.Length..]));
            }

            // quote (consecutive "> " lines)
            if (line.StartsWith('>'))
            {
                var parts = new List<string>();
                var raw = new List<string>();
                while (_i < lines.Count && lines[_i].Trim().StartsWith('>') && IndentOf(lines[_i]) == indent)
                {
                    var q = lines[_i].Trim()[1..];
                    raw.Add(q.StartsWith(' ') ? q[1..] : q);
                    parts.Add(q.TrimStart());
                    _i++;
                }
                // GitHub / Obsidian callout: "> [!NOTE] optional title" then the body
                if (CalloutHeader().Match(parts[0]) is { Success: true } ch)
                    return ParseCallout(ch.Groups[1].Value, ch.Groups[3].Value.Trim(), raw.Skip(1).ToList());
                return new ImportBlock(BlockTypes.Quote, Inline(string.Join("\n", parts)));

            }

            // lone image / link / URL lines
            if (ImageLine().Match(line) is { Success: true } img)
            {
                _i++;
                return MediaBlock(BlockTypes.Image, CleanTarget(img.Groups[2].Value), Unescape(img.Groups[1].Value));
            }

            if (LinkLine().Match(line) is { Success: true } link)
            {
                var target = CleanTarget(link.Groups[2].Value);

                var label = Unescape(link.Groups[1].Value);
                if (!IsWebLink(target))
                {
                    var page = links.PageId(target);
                    if (page is not null) { _i++; return ImportBlock.ChildRef(page); }
                    if (!target.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !target.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                        && !target.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    {
                        _i++;
                        return MediaBlock(IsImagePath(target) ? BlockTypes.Image : BlockTypes.File, target, label);
                    }
                }
                else if (label == target || label.Length == 0)
                {
                    _i++;
                    return new ImportBlock(BlockTypes.Bookmark, null, new JsonObject { ["url"] = target });
                }
            }
            if (IsWebLink(line) && !line.Contains(' '))
            {
                _i++;
                return new ImportBlock(BlockTypes.Bookmark, null, new JsonObject { ["url"] = line });
            }

            // paragraph: consecutive plain lines at the same indent are soft line breaks
            var para = new List<string> { line };
            _i++;
            while (_i < lines.Count && lines[_i].Trim().Length > 0 && IndentOf(lines[_i]) == indent && IsPlainContinuation(lines[_i].Trim()))
            {
                para.Add(lines[_i].Trim());
                _i++;
            }
            return new ImportBlock(BlockTypes.Paragraph, Inline(string.Join("\n", para)));
        }

        private static bool IsPlainContinuation(string l) =>
            !(l.StartsWith('#') || l.StartsWith('>') || l.StartsWith('|') || l.StartsWith("```", StringComparison.Ordinal) || l.StartsWith("$$", StringComparison.Ordinal)
              || l.StartsWith("<aside", StringComparison.OrdinalIgnoreCase) || l.StartsWith("<details", StringComparison.OrdinalIgnoreCase)
              || l.StartsWith("</details", StringComparison.OrdinalIgnoreCase) || l.StartsWith("![[", StringComparison.Ordinal)
              || l is "---" or "***" or "___" or "&nbsp;"

              || BulletPrefix().IsMatch(l) || NumberPrefix().IsMatch(l) || ImageLine().IsMatch(l));

        private ImportBlock ParseDetails()
        {
            var baseIndent = IndentOf(lines[_i]);
            var first = DetailsOpenTag().Replace(lines[_i].Trim(), "", 1).Trim();
            _i++;
            // the summary: on the <details> line or on the next non-empty line
            while (first.Length == 0 && _i < lines.Count && lines[_i].Trim().Length == 0) _i++;
            if (first.Length == 0 && _i < lines.Count && lines[_i].TrimStart().StartsWith("<summary", StringComparison.OrdinalIgnoreCase))
            {
                first = lines[_i].Trim();
                _i++;
            }
            var summary = "";
            if (SummaryTag().Match(first) is { Success: true } sm)
            {
                summary = sm.Groups[1].Value.Trim();
                first = first[(sm.Index + sm.Length)..].Trim();
            }
            var body = new List<string>();
            var closed = first.StartsWith("</details", StringComparison.OrdinalIgnoreCase);
            if (first.Length > 0 && !closed) body.Add(first);
            var depth = 0;
            while (!closed && _i < lines.Count)
            {
                var l = lines[_i];
                _i++;
                var t = l.TrimStart();
                if (t.StartsWith("<details", StringComparison.OrdinalIgnoreCase)) depth++;
                var close = t.IndexOf("</details>", StringComparison.OrdinalIgnoreCase);
                if (close >= 0)
                {
                    if (depth == 0)
                    {
                        var before = t[..close];
                        if (before.Trim().Length > 0) body.Add(Dedent(l[..(l.Length - t.Length)] + before, baseIndent));
                        closed = true;
                        break;
                    }
                    depth--;
                }
                body.Add(Dedent(l, baseIndent));
            }
            var text = HtmlTag().Replace(summary, "").Trim();
            var type = BlockTypes.Toggle;
            if (HeadingPrefix().Match(text) is { Success: true } h)
            {
                type = h.Groups[1].Length switch { 1 => BlockTypes.ToggleHeading1, 2 => BlockTypes.ToggleHeading2, _ => BlockTypes.ToggleHeading3 };
                text = text[h.Length..];
            }
            var toggle = new ImportBlock(type, Inline(System.Net.WebUtility.HtmlDecode(text)));
            toggle.Children.AddRange(new Parser(body, 0, links).ParseAll());
            return toggle;
        }

        private static string Dedent(string line, int indent)
        {
            var n = 0;
            while (n < line.Length && n < indent && line[n] == ' ') n++;
            return line[n..];
        }

        private static readonly Dictionary<string, string> CalloutIcons = new(StringComparer.OrdinalIgnoreCase)
        {
            ["note"] = "ℹ️", ["info"] = "ℹ️", ["tip"] = "💡", ["hint"] = "💡", ["important"] = "❗", ["warning"] = "⚠️", ["caution"] = "🛑",
            ["danger"] = "⛔", ["error"] = "⛔", ["success"] = "✅", ["check"] = "✅", ["done"] = "✅", ["question"] = "❓", ["help"] = "❓",
            ["faq"] = "❓", ["bug"] = "🐞", ["example"] = "📋", ["quote"] = "💬", ["cite"] = "💬", ["abstract"] = "📝", ["summary"] = "📝",
            ["tldr"] = "📝", ["todo"] = "☑️", ["failure"] = "❌", ["fail"] = "❌", ["missing"] = "❌", ["attention"] = "⚠️",
        };

        /// <summary>
        /// A callout block: the icon follows the type (an emoji written after the marker overrides it); the title, or else the first
        /// paragraph of the body, is the text of the callout, and the rest of the body becomes its children.
        /// </summary>
        private ImportBlock ParseCallout(string kind, string header, List<string> body)
        {
            var icon = CalloutIcons.GetValueOrDefault(kind, "💡");
            if (header.Length > 0 && LeadingEmoji().Match(header) is { Success: true } em && em.Length == header.Length)
            {
                icon = em.Value.Trim();
                header = "";
            }
            var callout = new ImportBlock(BlockTypes.Callout, null, new JsonObject { ["icon"] = icon });
            var rest = body;
            if (header.Length > 0) callout.Content = Inline(header);
            else
            {
                var end = rest.FindIndex(l => l.Trim().Length == 0);
                var para = end < 0 ? rest : rest.Take(end).ToList();
                callout.Content = Inline(string.Join("\n", para.Select(l => l.Trim())));
                rest = end < 0 ? [] : rest.Skip(end + 1).ToList();
            }
            if (rest.Any(l => l.Trim().Length > 0)) callout.Children.AddRange(new Parser(rest, 0, links).ParseAll());
            return callout;
        }

        /// <summary>A link target without angle brackets or a title part: (my file.png "Logo") gives my file.png.</summary>
        private static string CleanTarget(string target)
        {
            var t = target.Trim();
            if (t.StartsWith('<') && t.IndexOf('>') is var close and > 0) return t[1..close];
            var m = TitledTarget().Match(t);
            return m.Success ? m.Groups[1].Value : t;
        }

        private ImportBlock ParseTable()

        {
            var rows = new List<List<string>>();
            rows.Add(Cells(lines[_i]));
            _i += 2; // header + separator
            while (_i < lines.Count && lines[_i].Trim().StartsWith('|'))
            {
                rows.Add(Cells(lines[_i]));
                _i++;
            }
            var columns = rows.Max(r => r.Count);
            var table = new ImportBlock(BlockTypes.Table, null, new JsonObject { ["columns"] = columns, ["header_row"] = true });
            foreach (var r in rows)
            {
                var cells = new JsonArray(Enumerable.Range(0, columns).Select(c => (JsonNode)JsonValue.Create(c < r.Count ? Unescape(StripInline(r[c])) : "")).ToArray());
                table.Children.Add(new ImportBlock(BlockTypes.TableRow, null, new JsonObject { ["cells"] = cells }));
            }
            return table;
        }

        private static List<string> Cells(string line)
        {
            var t = line.Trim().Trim('|');
            return [.. Regex.Split(t, @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|"))];
        }

        private ImportBlock MediaBlock(string type, string target, string label)
        {
            if (IsWebLink(target))
                return new ImportBlock(BlockTypes.Bookmark, null, new JsonObject { ["url"] = target, ["caption"] = label });
            var asset = links.Asset(target);
            if (asset is null)
                return new ImportBlock(BlockTypes.Paragraph, RichText.Plain($"[missing file: {Uri.UnescapeDataString(target)}]"));
            if (label == "skalda-ink" && asset.StartsWith("asset:", StringComparison.Ordinal))
                return new ImportBlock(BlockTypes.Ink, null, new JsonObject { ["hash"] = asset[6..] });
            var name = Uri.UnescapeDataString(Path.GetFileName(target.Replace('/', Path.DirectorySeparatorChar)));
            return new ImportBlock(type, null, new JsonObject { ["src"] = asset, ["name"] = name, ["caption"] = label == name ? "" : label });
        }

        /// <summary>
        /// Inline Markdown → rich text; links to exported pages become mentions; $x$ becomes an equation; wiki links
        /// (<c>[[Title]]</c>, <c>[[Title|label]]</c>) become mentions of the page with that title (plain text if there is none).
        /// </summary>
        private RichText Inline(string raw)
        {
            // escaped characters (\$, \*…) become private-use placeholders first, so they never start any syntax
            var text = EscapedChar().Replace(raw, m => ((char)(0xE000 + m.Groups[1].Value[0])).ToString());
            var spans = new List<TextSpan>();
            var at = 0;
            foreach (Match w in WikiLink().Matches(text))
            {
                if (w.Index > at) spans.AddRange(InlinePart(text[at..w.Index]));
                var title = Restore(w.Groups[1].Value).Trim();
                var label = w.Groups[3].Success ? Restore(w.Groups[3].Value).Trim() : title;
                var page = links.PageByTitle(title);
                spans.Add(page is not null ? new TextSpan(label, Mention: page) : new TextSpan(label));
                at = w.Index + w.Length;
            }
            if (at < text.Length) spans.AddRange(InlinePart(text[at..]));
            return RichText.From(spans);
        }

        private List<TextSpan> InlinePart(string text)
        {
            var result = new List<TextSpan>();
            int pos = 0;
            while (text.IndexOf("<u>", pos, StringComparison.OrdinalIgnoreCase) is var start && start >= 0)
            {
                var end = text.IndexOf("</u>", start + 3, StringComparison.OrdinalIgnoreCase);
                if (end < 0) break;
                result.AddRange(ParseRuns(text[pos..start]));
                result.AddRange(ParseRuns(text[(start + 3)..end]).Select(s =>
                    s with { Marks = s.EffectiveMarks with { Underline = true } }));
                pos = end + 4;
            }
            result.AddRange(ParseRuns(text[pos..]));
            return result;
        }

        private List<TextSpan> ParseRuns(string text)
        {
            var spans = new List<TextSpan>();
            var pos = 0;
            foreach (Match m in InlineEquation().Matches(text))
            {
                if (m.Index > pos) spans.AddRange(Markdown(text[pos..m.Index]));
                var expr = Restore(m.Groups[1].Value);
                spans.Add(new TextSpan(expr, Equation: expr));
                pos = m.Index + m.Length;
            }
            if (pos < text.Length) spans.AddRange(Markdown(text[pos..]));
            return spans;
        }

        /// <param name="text">Already protected by <see cref="Inline"/>.</param>
        private IEnumerable<TextSpan> Markdown(string text)
        {
            foreach (var s in MarkdownShortcuts.ParseInline(text).Spans)
            {
                var span = s with { Text = Restore(s.Text) };
                if (span.Marks?.Link is { } link && !IsWebLink(link) && links.PageId(link) is { } pageId)
                    yield return span with { Marks = span.Marks with { Link = null }, Mention = pageId };
                else yield return span;
            }
        }
    }

    private static string Restore(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c is >= '' and < '' ? (char)(c - 0xE000) : c);
        return sb.ToString();
    }

    public static string Unescape(string s) => EscapedChar().Replace(s, m => m.Groups[1].Value);

    /// <summary>The callout type written for an icon by the Markdown export (the reverse of the import table).</summary>
    public static string CalloutKindFor(string? icon) => icon switch
    {
        "ℹ️" => "NOTE", "💡" => "TIP", "❗" => "IMPORTANT", "⚠️" => "WARNING", "🛑" => "CAUTION", "⛔" => "DANGER", "✅" => "SUCCESS",
        "❓" => "QUESTION", "🐞" => "BUG", "📋" => "EXAMPLE", "💬" => "QUOTE", "📝" => "SUMMARY", "☑️" => "TODO", "❌" => "FAILURE",
        _ => "",
    };


    private static string StripInline(string s) => MarkdownShortcuts.ParseInline(s).PlainText;

    public static bool IsWebLink(string s) =>
        s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase);

    public static bool IsImagePath(string s) =>
        Path.GetExtension(Uri.UnescapeDataString(s)).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg";

    private static string NormalizeLanguage(string lang) => lang.ToLowerInvariant() switch
    {
        "" => "plain",
        "cs" or "csharp" => "c#",
        "cpp" => "c++",
        "js" => "javascript",
        "ts" => "typescript",
        "py" => "python",
        "sh" or "shell" => "bash",
        "plain text" or "text" or "txt" => "plain",
        var l => l,
    };

    [GeneratedRegex(@"^([^:\[\]()#*`]{1,60}):\s(.*)$")] private static partial Regex PropertyLine();
    [GeneratedRegex(@"^(#{1,6})\s+")] private static partial Regex HeadingPrefix();
    [GeneratedRegex(@"^[-*+]\s+\[( |x|X)\]\s?")] private static partial Regex TodoPrefix();
    [GeneratedRegex(@"^[-*+]\s+")] private static partial Regex BulletPrefix();
    [GeneratedRegex(@"^\d{1,4}[.)]\s+")] private static partial Regex NumberPrefix();
    [GeneratedRegex(@"^!\[([^\]]*)\]\(([^)]+)\)$")] private static partial Regex ImageLine();
    [GeneratedRegex(@"^\[([^\]]*)\]\(([^)]+)\)$")] private static partial Regex LinkLine();
    [GeneratedRegex(@"^\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?$")] private static partial Regex TableSeparator();
    [GeneratedRegex(@"(?<!\$)\$([^$\n]+?)\$(?!\$)")] private static partial Regex InlineEquation();
    [GeneratedRegex(@"\\([\\`*_{}\[\]()#+\-.!|~<>$])")] private static partial Regex EscapedChar();
    [GeneratedRegex(@"^(\p{Cs}\p{Cs}|[☀-➿])(️|‍(\p{Cs}\p{Cs}|[☀-➿]))*\s*")] private static partial Regex LeadingEmoji();
    [GeneratedRegex(@"^<details\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex DetailsOpenTag();
    [GeneratedRegex(@"<summary\b[^>]*>(.*?)</summary>", RegexOptions.IgnoreCase)] private static partial Regex SummaryTag();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex HtmlTag();
    [GeneratedRegex(@"^\[!([A-Za-z]+)\]([+-])?\s*(.*)$")] private static partial Regex CalloutHeader();
    [GeneratedRegex(@"^!\[\[([^\]|]+)(?:\|([^\]]*))?\]\]$")] private static partial Regex EmbedLine();
    [GeneratedRegex(@"\[\[([^\[\]|#]+)(#[^\[\]|]*)?(?:\|([^\[\]]+))?\]\]")] private static partial Regex WikiLink();
    [GeneratedRegex(@"^(\S+)\s+""[^""]*""$")] private static partial Regex TitledTarget();

}
