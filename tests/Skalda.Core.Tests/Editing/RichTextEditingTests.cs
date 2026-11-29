using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.Editing;

public class RichTextEditingTests
{
    private static readonly Marks B = new(Bold: true);
    private static RichText Sample => RichText.From(new TextSpan("Hello "), new TextSpan("bold", B), new TextSpan(" world"));

    [Fact]
    public void SliceConcatInsertDelete()
    {
        var rt = Sample;
        Assert.Equal(16, rt.Length());
        Assert.Equal("lo bo", rt.Slice(3, 8).PlainText);
        Assert.Equal(B, rt.Slice(6, 8).Spans.Single().Marks);
        Assert.Equal(rt, rt.Slice(0, 9).Concat(rt.Slice(9, 99)));
        Assert.Equal("Hello brave bold world", rt.InsertText(6, "brave ").PlainText);
        Assert.Equal("Hello world", rt.Delete(5, 10).PlainText);
        Assert.Equal("Hello boldly world", rt.InsertText(10, "ly").PlainText);
        Assert.True(rt.InsertText(10, "ly").Slice(10, 12).Spans.Single().EffectiveMarks.Bold); // typing continues the mark
        Assert.Same(RichText.Empty, RichText.Empty.Slice(0, 5));
    }

    [Fact]
    public void AtomicSpans_AreNeverDuplicatedOrLost_WhenSplit()
    {
        var rt = RichText.From(new TextSpan("see "), new TextSpan("Page", Mention: "p1"), new TextSpan(" now"));
        for (var cut = 0; cut <= rt.Length(); cut++)
        {
            var joined = rt.Slice(0, cut).Concat(rt.Slice(cut, rt.Length()));
            Assert.Equal(rt, joined);
            Assert.Single(joined.Spans, s => s.Mention == "p1");
        }
    }

    [Fact]
    public void ToggleMark_AddsThenRemoves_AndLinks()
    {
        var rt = RichText.Plain("make this bold");
        var once = rt.ToggleMark(5, 9, MarkKind.Bold);
        Assert.True(once.AllMarked(5, 9, m => m.Bold));
        Assert.False(once.AllMarked(0, 9, m => m.Bold));
        Assert.Equal(rt, once.ToggleMark(5, 9, MarkKind.Bold));
        var mixed = once.ToggleMark(0, 14, MarkKind.Bold); // partially bold → all bold
        Assert.True(mixed.AllMarked(0, 14, m => m.Bold));

        var linked = rt.SetLink(0, 4, "https://skalda.app");
        Assert.Equal("https://skalda.app", linked.Spans[0].Marks!.Link);
        Assert.Equal(rt, linked.SetLink(0, 4, null));
    }

    [Theory]
    [InlineData("# ", BlockTypes.Heading1, 2)]
    [InlineData("### ", BlockTypes.Heading3, 4)]
    [InlineData("- ", BlockTypes.Bulleted, 2)]
    [InlineData("* ", BlockTypes.Bulleted, 2)]
    [InlineData("12. ", BlockTypes.Numbered, 4)]
    [InlineData("[] ", BlockTypes.Todo, 3)]
    [InlineData("[x] ", BlockTypes.Todo, 4)]
    [InlineData("> ", BlockTypes.Toggle, 2)]
    [InlineData("\" ", BlockTypes.Quote, 2)]
    [InlineData("```", BlockTypes.Code, 3)]
    [InlineData("---", BlockTypes.Divider, 3)]
    public void BlockShortcuts(string typed, string type, int prefix)
    {
        var s = MarkdownShortcuts.MatchBlock(typed);
        Assert.NotNull(s);
        Assert.Equal((type, prefix), (s!.Type, s.PrefixLength));
    }

    [Theory]
    [InlineData("#")]
    [InlineData("#hashtag ")]
    [InlineData("text - ")]
    [InlineData("1.5 ")]
    public void BlockShortcuts_IgnoreOrdinaryText(string typed) => Assert.Null(MarkdownShortcuts.MatchBlock(typed));

    [Theory]
    [InlineData("a **bold**", 10, "a bold", 6, MarkKind.Bold)]
    [InlineData("an *em*", 7, "an em", 5, MarkKind.Italic)]
    [InlineData("_em_", 4, "em", 2, MarkKind.Italic)]
    [InlineData("run `ls`", 8, "run ls", 6, MarkKind.Code)]
    [InlineData("~~old~~", 7, "old", 3, MarkKind.Strike)]
    public void InlineShortcuts_ConvertJustClosedPatterns(string text, int caret, string expected, int newCaret, MarkKind kind)
    {
        var r = MarkdownShortcuts.MatchInline(RichText.Plain(text), caret);
        Assert.NotNull(r);
        Assert.Equal(expected, r!.Value.Text.PlainText);
        Assert.Equal(newCaret, r.Value.Caret);
        Assert.True(r.Value.Text.Spans[^1].EffectiveMarks is var m && RichTextEditing.Get(m, kind));
    }

    [Theory]
    [InlineData("2 * 3 * 4", 9)]
    [InlineData("**bold*", 7)]
    [InlineData("snake_case_name", 15)]
    [InlineData("a **b**", 3)] // caret not at the closing marker
    public void InlineShortcuts_LeaveOtherTextAlone(string text, int caret) =>
        Assert.Null(MarkdownShortcuts.MatchInline(RichText.Plain(text), caret));

    [Fact]
    public void ParseInline_AndBackToMarkdown()
    {
        var rt = MarkdownShortcuts.ParseInline("a **b** *i* `c` ~~s~~ [link](https://x.y)");
        Assert.Equal("a b i c s link", rt.PlainText);
        Assert.Equal("a **b** *i* `c` ~~s~~ [link](https://x.y)", PlainTextBlocks.InlineMarkdown(rt));
    }

    [Fact]
    public void PasteParse_HandlesStructure()
    {
        var blocks = PlainTextBlocks.Parse("""
            # Title
            Intro with **bold**

            - one
              - nested
            - two
            1. first
            [ ] task
            [x] done
            > quoted
            ---
            ```cs
            var x = 1;

            return x;
            ```
            """);
        Assert.Equal(
            [BlockTypes.Heading1, BlockTypes.Paragraph, BlockTypes.Bulleted, BlockTypes.Bulleted, BlockTypes.Numbered,
             BlockTypes.Todo, BlockTypes.Todo, BlockTypes.Quote, BlockTypes.Divider, BlockTypes.Code],
            blocks.Select(b => b.Type));
        Assert.Equal("nested", blocks[2].Children!.Single().Content.PlainText);
        Assert.True(blocks[1].Content.Spans[1].EffectiveMarks.Bold);
        Assert.Contains("\"checked\":true", blocks[6].PropsJson);
        Assert.Equal("var x = 1;\n\nreturn x;", blocks[9].Content.PlainText);
        Assert.Contains("\"language\":\"cs\"", blocks[9].PropsJson);
    }
}
