using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skalda.Core.Model;

namespace Skalda.Core.Editing;

/// <summary>A block-level shortcut: the block becomes <see cref="Type"/> and the first <see cref="PrefixLength"/> chars are removed.</summary>
public sealed record BlockShortcut(string Type, int PrefixLength, string PropsJson = "{}");

/// <summary>
/// Markdown-style typing shortcuts (as in Notion). Block shortcuts fire when the user types the space after
/// a prefix at the start of a block: <c>#</c>, <c>##</c>, <c>###</c>, <c>-</c>/<c>*</c>/<c>+</c>, <c>1.</c>,
/// <c>[]</c>/<c>[x]</c>, <c>&gt;</c> (toggle), <c>"</c> (quote); <c>```</c> (code) and <c>---</c> (divider) fire
/// as soon as they are typed. Inline shortcuts convert a just-closed <c>**bold**</c>, <c>*italic*</c>,
/// <c>_italic_</c>, <c>`code`</c> or <c>~~strike~~</c>.
/// </summary>
public static partial class MarkdownShortcuts
{
    /// <summary>
    /// Checks the text before the caret (the block's whole text up to the caret) for a block shortcut.
    /// Only plain prefixes at position 0 count.
    /// </summary>
    public static BlockShortcut? MatchBlock(string textBeforeCaret)
    {
        switch (textBeforeCaret)
        {
            case "# ": return new(BlockTypes.Heading1, 2);
            case "## ": return new(BlockTypes.Heading2, 3);
            case "### ": return new(BlockTypes.Heading3, 4);
            case "- " or "* " or "+ ": return new(BlockTypes.Bulleted, 2);
            case "[] " or "[ ] ": return new(BlockTypes.Todo, textBeforeCaret.Length, """{"checked":false}""");
            case "[x] " or "[X] ": return new(BlockTypes.Todo, 4, """{"checked":true}""");
            case "> ": return new(BlockTypes.Toggle, 2);
            case "\" ": return new(BlockTypes.Quote, 2);
            case "```": return new(BlockTypes.Code, 3, """{"language":"plain"}""");
            case "---": return new(BlockTypes.Divider, 3);
            case "$$ ": return new(BlockTypes.Equation, 3);
        }
        return NumberedPrefix().IsMatch(textBeforeCaret) ? new(BlockTypes.Numbered, textBeforeCaret.Length) : null;
    }

    /// <summary>
    /// If an inline pattern was just closed at <paramref name="caret"/>, returns the converted text and the
    /// caret after the markers were removed; otherwise null.
    /// </summary>
    public static (RichText Text, int Caret)? MatchInline(RichText rt, int caret)
    {
        // Find the plain run that contains the character before the caret.
        var pos = 0;
        foreach (var s in rt.Spans)
        {
            var end = pos + s.Text.Length;
            if (caret > pos && caret <= end)
            {
                if (!s.IsPlainRun || s.EffectiveMarks.Code) return null;
                var local = s.Text[..(caret - pos)];
                foreach (var (regex, kind, marker) in InlineRules)
                {
                    var m = regex.Match(local);
                    if (!m.Success) continue;
                    var openAt = pos + m.Index;
                    var inner = m.Groups[1].Value;
                    var closeAt = caret - marker; // start of the closing marker
                    var result = rt.Delete(closeAt, caret)                       // closing marker
                        .Delete(openAt, openAt + marker)                         // opening marker
                        .ApplyMarks(openAt, openAt + inner.Length, mk => RichTextEditing.Set(mk, kind, true));
                    return (result, caret - 2 * marker);
                }
                return null;
            }
            pos = end;
        }
        return null;
    }

    private static readonly (Regex Rx, MarkKind Kind, int Marker)[] InlineRules =
    [
        (BoldStars(), MarkKind.Bold, 2),
        (BoldUnderscores(), MarkKind.Bold, 2),
        (Strike(), MarkKind.Strike, 2),
        (Code(), MarkKind.Code, 1),
        (ItalicStar(), MarkKind.Italic, 1),
        (ItalicUnderscore(), MarkKind.Italic, 1),
    ];

    /// <summary>Parses a line of Markdown inline syntax (bold, italic, code, strike, links) into rich text.</summary>
    public static RichText ParseInline(string text)
    {
        var spans = new List<TextSpan>();
        var i = 0;
        foreach (Match m in InlineToken().Matches(text))
        {
            if (m.Index > i) spans.Add(new TextSpan(text[i..m.Index]));
            if (m.Groups["link"].Success)
                spans.Add(new TextSpan(m.Groups["label"].Value, new Marks(Link: m.Groups["url"].Value)));
            else if (m.Groups["b"].Success) spans.Add(new TextSpan(m.Groups["b"].Value, new Marks(Bold: true)));
            else if (m.Groups["s"].Success) spans.Add(new TextSpan(m.Groups["s"].Value, new Marks(Strike: true)));
            else if (m.Groups["c"].Success) spans.Add(new TextSpan(m.Groups["c"].Value, new Marks(Code: true)));
            else if (m.Groups["i"].Success) spans.Add(new TextSpan(m.Groups["i"].Value, new Marks(Italic: true)));
            i = m.Index + m.Length;
        }
        if (i < text.Length) spans.Add(new TextSpan(text[i..]));
        return RichText.From(spans);
    }

    public static JsonObject PropsFor(BlockShortcut s) => JsonNode.Parse(s.PropsJson)!.AsObject();

    [GeneratedRegex(@"^\d{1,3}[.)] $")] private static partial Regex NumberedPrefix();
    [GeneratedRegex(@"\*\*([^*]+)\*\*$")] private static partial Regex BoldStars();
    [GeneratedRegex(@"(?<![\w_])__([^_]+)__$")] private static partial Regex BoldUnderscores();
    [GeneratedRegex(@"~~([^~]+)~~$")] private static partial Regex Strike();
    [GeneratedRegex(@"`([^`]+)`$")] private static partial Regex Code();
    [GeneratedRegex(@"(?<![*\w])\*([^*\s](?:[^*]*[^*\s])?)\*$")] private static partial Regex ItalicStar();
    [GeneratedRegex(@"(?<![_\w])_([^_\s](?:[^_]*[^_\s])?)_$")] private static partial Regex ItalicUnderscore();
    [GeneratedRegex(@"(?<link>\[(?<label>[^\]]+)\]\((?<url>[^)\s]+)\))|\*\*(?<b>[^*]+)\*\*|~~(?<s>[^~]+)~~|`(?<c>[^`]+)`|(?<![*\w])\*(?<i>[^*\s](?:[^*]*[^*\s])?)\*")]
    private static partial Regex InlineToken();
}
