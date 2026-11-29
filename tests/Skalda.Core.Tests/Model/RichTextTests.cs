using Skalda.Core.Model;

namespace Skalda.Core.Tests.Model;

public class RichTextTests
{
    [Fact]
    public void Json_RoundTrips_AllMarksAndInlineKinds()
    {
        var rt = RichText.From(
            new TextSpan("Hello ", new Marks(Bold: true, Italic: true, Underline: true, Strike: true, Code: true, Color: "red", Bg: "#FFEE00", Link: "https://x")),
            new TextSpan("Page", Mention: "abc"),
            new TextSpan("2026-01-02", Date: "2026-01-02"),
            new TextSpan("", Equation: "e^{i\\pi}+1=0"),
            new TextSpan(" — привет"));

        var back = RichText.FromJson(rt.ToJson());

        Assert.Equal(rt, back);
        Assert.Equal("Hello Page2026-01-02e^{i\\pi}+1=0 — привет", back.PlainText);
        Assert.Equal(["abc"], back.MentionedPages);
    }

    [Fact]
    public void From_MergesAdjacentRunsWithEqualMarks_AndDropsEmptyRuns()
    {
        var rt = RichText.From(
            new TextSpan("a"), new TextSpan("b", Marks.None), new TextSpan(""),
            new TextSpan("c", new Marks(Bold: true)), new TextSpan("d", new Marks(Bold: true)));

        Assert.Equal(2, rt.Spans.Length);
        Assert.Equal("ab", rt.Spans[0].Text);
        Assert.Equal("cd", rt.Spans[1].Text);
    }

    [Fact]
    public void Json_OmitsDefaults()
    {
        Assert.Equal("""[{"t":"x"}]""", RichText.Plain("x").ToJson());
        Assert.Equal("[]", RichText.Empty.ToJson());
        Assert.Same(RichText.Empty, RichText.FromJson("[]"));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("[1]")]
    public void FromJson_RejectsMalformed(string json) => Assert.Throws<FormatException>(() => RichText.FromJson(json));
}
