using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.Search;

/// <summary>Links between pages in Core: the skalda://page URI, link-to-page blocks in the backlinks index, heading spacing.</summary>
public class PageLinksTests
{
    [Theory]
    [InlineData("skalda://page/abc123", "abc123")]
    [InlineData("  skalda://page/Ab_c-9/  ", "Ab_c-9")]
    [InlineData("SKALDA://PAGE/x1?from=menu", "x1")]
    public void PageUris_AreParsed(string text, string expected)
    {
        Assert.True(PageLinks.TryParse(text, out var id));
        Assert.Equal(expected, id);
        Assert.Equal("skalda://page/" + expected, PageLinks.ToUri(expected));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://example.com/page/1")]
    [InlineData("skalda://page/")]
    [InlineData("skalda://page/a b")]
    [InlineData("see skalda://page/abc")]
    public void OtherText_IsNotAPageUri(string? text) => Assert.False(PageLinks.TryParse(text, out _));

    [Fact]
    public void LinkToPageBlocks_FeedTheBacklinks_AndFollowUndo()
    {
        using var t = new TestVault();
        var target = t.Page("Target");
        var source = t.Page("Source");
        var link = Ops.CreateBlock(BlockTypes.LinkToPage, source, "V", props: new JsonObject { ["page"] = target });
        t.Editor.Commit(link);

        var back = Assert.Single(t.Ws.Search.GetBacklinks(target));
        Assert.Equal((source, "Source", link.Block.Id), (back.SourcePageId, back.SourcePageTitle, back.SourceBlockId));
        Assert.Equal(target, PageLinks.TargetOf(t.Ws.Blocks.Get(link.Block.Id)!));

        t.Editor.Commit(new DeleteBlock(link.Block.Id));
        Assert.Empty(t.Ws.Search.GetBacklinks(target));
        t.Editor.Undo();
        Assert.Single(t.Ws.Search.GetBacklinks(target));

        // a full rebuild of the index keeps the link
        t.Ws.RebuildIndexes();
        Assert.Single(t.Ws.Search.GetBacklinks(target));
    }

    [Fact]
    public void AMentionAndALinkBlockOnOnePage_AreOneBacklink()
    {
        using var t = new TestVault();
        var target = t.Page("Target");
        var source = t.Page("Source");
        t.Editor.Commit(Ops.CreateBlock(BlockTypes.Paragraph, source, "V", RichText.From(new TextSpan("Target", Mention: target))));
        t.Editor.Commit(Ops.CreateBlock(BlockTypes.LinkToPage, source, "W", props: new JsonObject { ["page"] = target }));
        Assert.Single(t.Ws.Search.GetBacklinks(target));
    }

    [Fact]
    public void HeadingSpacing_IsStoredWithThePage_AndDefaultsToStandard()
    {
        using var t = new TestVault();
        var page = t.Page("Notes");
        Assert.Equal(HeadingSpacing.Standard, t.Ws.Blocks.GetPageMeta(page)!.HeadingSpacing);
        t.Editor.Commit(new SetPageMeta(page, t.Ws.Blocks.GetPageMeta(page)! with { HeadingSpacing = HeadingSpacing.Spacious }));
        t.Reopen();
        Assert.Equal(HeadingSpacing.Spacious, t.Ws.Blocks.GetPageMeta(page)!.HeadingSpacing);
        t.Editor.Commit(new SetPageMeta(page, t.Ws.Blocks.GetPageMeta(page)! with { HeadingSpacing = "nonsense" }));
        Assert.Equal(HeadingSpacing.Standard, t.Ws.Blocks.GetPageMeta(page)!.HeadingSpacing);
    }

    [Theory]
    [InlineData(HeadingSpacing.Standard, 24, 18, 12)]
    [InlineData(HeadingSpacing.Compact, 12, 8, 6)]
    [InlineData(HeadingSpacing.Spacious, 32, 24, 16)]
    public void HeadingGaps_PerLevel(string spacing, double h1, double h2, double h3)
    {
        Assert.Equal(h1, HeadingSpacing.Gap(spacing, 1));
        Assert.Equal(h2, HeadingSpacing.Gap(spacing, 2));
        Assert.Equal(h3, HeadingSpacing.Gap(spacing, 3));
        Assert.Equal(0, HeadingSpacing.Gap(spacing, 4));
    }
}
