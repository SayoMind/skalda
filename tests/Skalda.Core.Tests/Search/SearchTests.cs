using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Search;

namespace Skalda.Core.Tests.Search;

public class SearchTests
{
    [Fact]
    public void FindsTitlesAndBodies_WithPrefixAndDiacritics()
    {
        using var t = new TestVault();
        var p1 = t.Page("Заметки по проекту");
        t.Para(p1, "Встреча с командой в кафе");
        var p2 = t.Page("Café résumé");

        Assert.Equal(p1, Assert.Single(t.Ws.Search.Search("замет")).PageId);
        var body = Assert.Single(t.Ws.Search.Search("команд"));
        Assert.False(body.IsTitleMatch);
        Assert.Contains(SearchService.MatchStart + "командой" + SearchService.MatchEnd, body.Snippet);
        Assert.Equal("Заметки по проекту", body.PageTitle);
        Assert.Equal(p2, Assert.Single(t.Ws.Search.Search("cafe resume")).PageId);
    }

    [Fact]
    public void TitleMatches_RankAboveBodyMatches()
    {
        using var t = new TestVault();
        var bodyPage = t.Page("Misc");
        t.Para(bodyPage, "roadmap mentioned in passing");
        var titlePage = t.Page("Roadmap");

        var hits = t.Ws.Search.Search("roadmap");
        Assert.Equal([titlePage, bodyPage], hits.Select(h => h.PageId));
    }

    [Fact]
    public void OnePerPage_CollapsesHits()
    {
        using var t = new TestVault();
        var p = t.Page("P");
        t.Para(p, "apple one");
        t.Para(p, "apple two");

        Assert.Single(t.Ws.Search.Search("apple"));
        Assert.Equal(2, t.Ws.Search.Search("apple", new(OnePerPage: false)).Count);
    }

    [Fact]
    public void Edits_AreReindexed()
    {
        using var t = new TestVault();
        var p = t.Page("P");
        var a = t.Para(p, "before");
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("after")));

        Assert.Empty(t.Ws.Search.Search("before"));
        Assert.Single(t.Ws.Search.Search("after"));
    }

    [Fact]
    public void ContentOfTrashedPage_IsHidden()
    {
        using var t = new TestVault();
        var p = t.Page("P");
        t.Para(p, "hidden");
        t.Editor.Commit(new DeleteBlock(p));
        Assert.Empty(t.Ws.Search.Search("hidden"));
        Assert.True(Assert.Single(t.Ws.Search.Search("hidden", new(IncludeTrash: true))).IsDeleted);
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("AND OR NOT")]
    [InlineData("a* (b) NEAR(c d) col:e")]
    [InlineData("   ")]
    public void ArbitraryInput_NeverThrows(string input)
    {
        using var t = new TestVault();
        t.Page("and or not");
        _ = t.Ws.Search.Search(input);
    }

    [Fact]
    public void RebuildIndexes_ReproducesIndex()
    {
        using var t = new TestVault();
        var p = t.Page("Alpha");
        t.Para(p, "beta");
        t.Ws.Vault.Connection.Exec("DELETE FROM search");
        Assert.Empty(t.Ws.Search.Search("beta"));

        t.Ws.RebuildIndexes();

        Assert.Single(t.Ws.Search.Search("beta"));
        Assert.Single(t.Ws.Search.Search("alpha"));
    }

    [Fact]
    public void Backlinks_FollowMentions()
    {
        using var t = new TestVault();
        var target = t.Page("Target");
        var source = t.Page("Source");
        var mention = Ops.CreateBlock(BlockTypes.Paragraph, source, "V",
            RichText.From(new TextSpan("see "), new TextSpan("Target", Mention: target)));
        t.Editor.Commit(mention);

        var link = Assert.Single(t.Ws.Search.GetBacklinks(target));
        Assert.Equal((source, "Source", mention.Block.Id), (link.SourcePageId, link.SourcePageTitle, link.SourceBlockId));

        t.Editor.Commit(new DeleteBlock(mention.Block.Id));
        Assert.Empty(t.Ws.Search.GetBacklinks(target));
        t.Editor.Undo();
        Assert.Single(t.Ws.Search.GetBacklinks(target));

        t.Editor.Commit(Ops.SetText(mention.Block.Id, RichText.Plain("no link")));
        Assert.Empty(t.Ws.Search.GetBacklinks(target));
    }
}
