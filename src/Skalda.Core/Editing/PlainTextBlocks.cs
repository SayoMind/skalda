using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Model;

namespace Skalda.Core.Editing;

/// <summary>
/// Converts pasted plain text / Markdown into blocks, and blocks into Markdown for copying. Supports
/// headings, bulleted/numbered lists, to-dos, quotes, toggles, dividers, fenced code, nesting by
/// indentation and inline bold/italic/code/strike/links. (Full Markdown import arrives with Notion
/// compatibility in Stage 6.)
/// </summary>
public static class PlainTextBlocks
{
    public static IReadOnlyList<NewBlock> Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var roots = new List<NewBlock>();
        // stack of (indent, children list of that block)
        var stack = new List<(int Indent, List<NewBlock> Children)>();
        var mutableChildren = new Dictionary<NewBlock, List<NewBlock>>(ReferenceEqualityComparer.Instance);

        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            if (raw.Trim().Length == 0) { stack.Clear(); continue; }

            var indent = 0;
            while (indent < raw.Length && (raw[indent] == ' ' || raw[indent] == '\t')) indent++;
            var indentWidth = raw[..indent].Sum(c => c == '\t' ? 4 : 1);
            var line = raw[indent..];

            NewBlock block;
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                var lang = line[3..].Trim();
                var code = new StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    if (code.Length > 0) code.Append('\n');
                    code.Append(lines[i]);
                    i++;
                }
                block = new NewBlock(BlockTypes.Code, RichText.Plain(code.ToString()),
                    new JsonObject { ["language"] = lang.Length == 0 ? "plain" : lang }.ToJsonString());
                stack.Clear();
                roots.Add(block);
                continue;
            }

            if (line is "---" or "***" or "___")
            {
                block = new NewBlock(BlockTypes.Divider, RichText.Empty);
            }
            else
            {
                var shortcut = MatchLinePrefix(line);
                if (shortcut is not null && shortcut.Type is not (BlockTypes.Divider or BlockTypes.Code or BlockTypes.Equation))
                {
                    var body = line[shortcut.PrefixLength..];
                    var type = shortcut.Type == BlockTypes.Toggle ? BlockTypes.Quote : shortcut.Type; // "> " in Markdown is a quote
                    block = new NewBlock(type, MarkdownShortcuts.ParseInline(body), shortcut.Type == BlockTypes.Toggle ? "{}" : shortcut.PropsJson);
                }
                else if (line.StartsWith("#### ", StringComparison.Ordinal))
                {
                    block = new NewBlock(BlockTypes.Heading3, MarkdownShortcuts.ParseInline(line.TrimStart('#').TrimStart()));
                }
                else
                {
                    block = new NewBlock(BlockTypes.Paragraph, MarkdownShortcuts.ParseInline(line));
                }
            }

            // nesting: attach under the nearest previous block with a smaller indent
            while (stack.Count > 0 && stack[^1].Indent >= indentWidth) stack.RemoveAt(stack.Count - 1);
            var kids = new List<NewBlock>();
            mutableChildren[block] = kids;
            if (stack.Count > 0 && indentWidth > 0) stack[^1].Children.Add(block);
            else { roots.Add(block); stack.Clear(); }
            stack.Add((indentWidth, kids));
        }

        NewBlock Freeze(NewBlock b) =>
            mutableChildren.TryGetValue(b, out var kids) && kids.Count > 0 ? b with { Children = kids.Select(Freeze).ToList() } : b;
        return roots.Select(Freeze).ToList();
    }

    /// <summary>
    /// The block shortcut at the start of a pasted line: GitHub-style task items ("- [ ] ", "- [x] ") first,
    /// then the shortest prefix ending in a space that is a typing shortcut ("# ", "[ ] ", "12. "…).
    /// </summary>
    private static BlockShortcut? MatchLinePrefix(string line)
    {
        foreach (var (prefix, done) in new[] { ("- [ ] ", false), ("* [ ] ", false), ("- [x] ", true), ("- [X] ", true), ("* [x] ", true) })
            if (line.StartsWith(prefix, StringComparison.Ordinal))
                return new BlockShortcut(BlockTypes.Todo, prefix.Length, done ? """{"checked":true}""" : """{"checked":false}""");

        for (var i = 0; i < Math.Min(line.Length, 6); i++)
        {
            if (line[i] != ' ') continue;
            if (MarkdownShortcuts.MatchBlock(line[..(i + 1)]) is { } s) return s;
        }
        return null;
    }

    /// <summary>Markdown for blocks (each with its nesting depth), used for copy.</summary>
    public static string ToMarkdown(IEnumerable<(Block Block, int Depth, string? PageTitle)> blocks)
    {
        var sb = new StringBuilder();
        var number = new Dictionary<int, int>();
        foreach (var (b, depth, pageTitle) in blocks)
        {
            var pad = new string(' ', depth * 2);
            var text = InlineMarkdown(b.Content);
            number[depth] = b.Type == BlockTypes.Numbered ? number.GetValueOrDefault(depth) + 1 : 0;
            foreach (var deeper in number.Keys.Where(k => k > depth).ToList()) number.Remove(deeper);
            var line = b.Type switch
            {
                BlockTypes.Heading1 or BlockTypes.ToggleHeading1 => "# " + text,
                BlockTypes.Heading2 or BlockTypes.ToggleHeading2 => "## " + text,
                BlockTypes.Heading3 or BlockTypes.ToggleHeading3 => "### " + text,
                BlockTypes.Bulleted or BlockTypes.Toggle => "- " + text,
                BlockTypes.Numbered => $"{number[depth]}. {text}",
                BlockTypes.Todo => (b.Props["checked"]?.GetValue<bool>() == true ? "- [x] " : "- [ ] ") + text,
                BlockTypes.Quote or BlockTypes.Callout => "> " + text,
                BlockTypes.Divider => "---",
                BlockTypes.Code => $"```{b.Props["language"]?.GetValue<string>()}\n{b.Content.PlainText}\n```",
                BlockTypes.Equation => $"$$\n{b.Props["expression"]?.GetValue<string>() ?? b.Content.PlainText}\n$$",
                BlockTypes.Page or BlockTypes.Database => pageTitle ?? "Untitled",
                _ => text,
            };
            sb.Append(pad).Append(line.Replace("\n", "\n" + pad)).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    public static string InlineMarkdown(RichText rt)
    {
        var sb = new StringBuilder();
        foreach (var s in rt.Spans)
        {
            var t = s.Text;
            var m = s.EffectiveMarks;
            if (m.Code) t = $"`{t}`";
            if (m.Strike) t = $"~~{t}~~";
            if (m.Italic) t = $"*{t}*";
            if (m.Bold) t = $"**{t}**";
            if (m.Link is not null) t = $"[{t}]({m.Link})";
            if (s.Equation is not null) t = $"${s.Equation}$";
            sb.Append(t);
        }
        return sb.ToString();
    }
}
