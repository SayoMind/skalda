using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.Editing;

public class EditorTests
{
    [Fact]
    public void CreatePageAndBlocks_SetsPageIdsTimestampsAndOrder()
    {
        using var t = new TestVault();
        var page = t.Page("Notes");
        var a = t.Para(page, "first");
        var b = t.Para(page, "second");
        var first = Ops.Paragraph(page, t.Ws.Blocks.KeyAtStart(page), "zeroth");
        var mid = Ops.Paragraph(page, t.Ws.Blocks.KeyAfter(a), "between");
        t.Editor.Commit(first, mid);

        var texts = t.Ws.Blocks.GetChildren(page).Select(x => x.Content.PlainText).ToList();
        Assert.Equal(["zeroth", "first", "between", "second"], texts);

        var block = t.Ws.Blocks.Get(a)!;
        Assert.Equal(page, block.PageId);
        Assert.Equal(t.Clock.NowMs, block.CreatedAt);
        Assert.Null(t.Ws.Blocks.Get(page)!.PageId);
        Assert.Equal(4, t.Ws.Blocks.GetPageContent(page).Count);
        Assert.Single(t.Ws.Blocks.GetChildren(null));
    }

    [Fact]
    public void NestedBlocks_InheritPageId_AndChildPagesStartNewScope()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var toggle = Ops.CreateBlock(BlockTypes.Toggle, page, t.Ws.Blocks.KeyAtEnd(page), RichText.Plain("t"));
        t.Editor.Commit(toggle);
        var inner = t.Para(toggle.Block.Id, "inner");
        var child = t.Page("Child", toggle.Block.Id);
        var childPara = t.Para(child, "in child");

        Assert.Equal(page, t.Ws.Blocks.Get(inner)!.PageId);
        Assert.Equal(page, t.Ws.Blocks.Get(child)!.PageId);
        Assert.Equal(child, t.Ws.Blocks.Get(childPara)!.PageId);
        Assert.Equal(["P", "Child"], t.Ws.Blocks.GetPagePath(childPara).Select(b => t.Ws.Blocks.GetTitle(b.Id)));
    }

    [Fact]
    public void Update_ThenUndoRedo()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var a = t.Para(page, "v1");
        var props = new JsonObject { ["checked"] = true };

        t.Editor.Commit(new UpdateBlock(a, RichText.Plain("v2"), props.ToJsonString(), BlockTypes.Todo));
        Assert.Equal("v2", t.Ws.Blocks.Get(a)!.Content.PlainText);
        Assert.Equal(BlockTypes.Todo, t.Ws.Blocks.Get(a)!.Type);
        Assert.True(t.Ws.Blocks.Get(a)!.Props["checked"]!.GetValue<bool>());

        Assert.True(t.Editor.Undo());
        var undone = t.Ws.Blocks.Get(a)!;
        Assert.Equal("v1", undone.Content.PlainText);
        Assert.Equal(BlockTypes.Paragraph, undone.Type);
        Assert.Equal("{}", undone.PropsJson);

        Assert.True(t.Editor.Redo());
        Assert.Equal("v2", t.Ws.Blocks.Get(a)!.Content.PlainText);
    }

    [Fact]
    public void UndoOfInsert_RemovesBlock_RedoBringsItBackWithSameId()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var a = t.Para(page, "x");

        t.Editor.Undo();
        Assert.Null(t.Ws.Blocks.Get(a, includeDeleted: true));
        t.Editor.Undo();
        Assert.Null(t.Ws.Blocks.Get(page, includeDeleted: true));
        Assert.False(t.Editor.CanUndo);

        t.Editor.Redo();
        t.Editor.Redo();
        Assert.Equal("x", t.Ws.Blocks.Get(a)!.Content.PlainText);
        Assert.Equal("P", t.Ws.Blocks.GetPageMeta(page)!.Title);
    }

    [Fact]
    public void Move_AcrossPages_UpdatesPageIdOfSubtree_AndUndoRestores()
    {
        using var t = new TestVault();
        var p1 = t.Page("One");
        var p2 = t.Page("Two");
        var toggle = Ops.CreateBlock(BlockTypes.Toggle, p1, t.Ws.Blocks.KeyAtEnd(p1));
        t.Editor.Commit(toggle);
        var inner = t.Para(toggle.Block.Id, "inner");
        var nestedPage = t.Page("Nested", toggle.Block.Id);
        var nestedPara = t.Para(nestedPage, "deep");

        t.Editor.Commit(new MoveBlock(toggle.Block.Id, p2, t.Ws.Blocks.KeyAtEnd(p2)));

        Assert.Equal(p2, t.Ws.Blocks.Get(toggle.Block.Id)!.PageId);
        Assert.Equal(p2, t.Ws.Blocks.Get(inner)!.PageId);
        Assert.Equal(p2, t.Ws.Blocks.Get(nestedPage)!.PageId);
        Assert.Equal(nestedPage, t.Ws.Blocks.Get(nestedPara)!.PageId);
        Assert.Contains(t.Ws.Search.Search("inner"), h => h.PageId == p2);

        t.Editor.Undo();
        Assert.Equal(p1, t.Ws.Blocks.Get(inner)!.PageId);
        Assert.Contains(t.Ws.Search.Search("inner"), h => h.PageId == p1);
    }

    [Fact]
    public void Move_IntoOwnDescendant_IsRejected_AndNothingChanges()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var child = t.Page("C", page);

        Assert.Throws<InvalidOperationException>(() => t.Editor.Commit(new MoveBlock(page, child, "V")));
        Assert.Null(t.Ws.Blocks.Get(page)!.ParentId);
    }

    [Fact]
    public void FailedBatch_RollsBackEverything_AndIsNotRecorded()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var good = Ops.Paragraph(page, "V", "ok");
        var bad = Ops.Paragraph("does-not-exist", "V", "bad");

        Assert.Throws<InvalidOperationException>(() => t.Editor.Commit(good, bad));

        Assert.Null(t.Ws.Blocks.Get(good.Block.Id, includeDeleted: true));
        Assert.Empty(t.Ws.Search.Search("ok"));
        t.Editor.Undo(); // undoes the page creation, not the failed batch
        Assert.Null(t.Ws.Blocks.Get(page, includeDeleted: true));
    }

    [Theory]
    [InlineData("nonsense", "V", "{}")]
    [InlineData(BlockTypes.Paragraph, "a0", "{}")]
    [InlineData(BlockTypes.Paragraph, "V", "[1]")]
    public void Insert_ValidatesInput(string type, string key, string props)
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var op = new InsertBlock(new Block { Id = Ids.New(), Type = type, ParentId = page, SortKey = key, PropsJson = props });
        Assert.ThrowsAny<Exception>(() => t.Editor.Commit(op));
        Assert.Empty(t.Ws.Blocks.GetChildren(page));
    }

    [Fact]
    public void ContentBlock_AtRoot_IsRejected()
    {
        using var t = new TestVault();
        var op = new InsertBlock(new Block { Id = Ids.New(), Type = BlockTypes.Paragraph, SortKey = "V" });
        Assert.Throws<InvalidOperationException>(() => t.Editor.Commit(op));
    }

    [Fact]
    public void NewCommit_ClearsRedo_AndDepthIsCapped()
    {
        using var t = new TestVault();
        var editor = t.Ws.CreateEditor(maxUndoDepth: 3);
        var page = Ops.CreatePage(null, "V", "P");
        editor.Commit(page);
        var a = Ops.Paragraph(page.Block.Id, "V", "a");
        editor.Commit(a);
        for (var i = 0; i < 5; i++) editor.Commit(Ops.SetText(a.Block.Id, RichText.Plain($"v{i}")));

        var undos = 0;
        while (editor.Undo()) undos++;
        Assert.Equal(3, undos);
        Assert.Equal("v1", t.Ws.Blocks.Get(a.Block.Id)!.Content.PlainText);

        Assert.True(editor.CanRedo);
        editor.Commit(Ops.SetText(a.Block.Id, RichText.Plain("new")));
        Assert.False(editor.CanRedo);
    }

    [Fact]
    public void PageMeta_SetAndUndo()
    {
        using var t = new TestVault();
        var page = t.Page("Old");
        t.Editor.Commit(new SetPageMeta(page, new PageMeta("New", "📓", "gradient:3", 0.2, "serif", true, true, true, "V")));

        var m = t.Ws.Blocks.GetPageMeta(page)!;
        Assert.Equal(("New", "📓", "serif", true), (m.Title, m.Icon, m.Font, m.FullWidth));
        Assert.Single(t.Ws.Blocks.GetFavorites());
        Assert.Contains(t.Ws.Search.Search("new"), h => h.PageId == page && h.IsTitleMatch);

        t.Editor.Undo();
        Assert.Equal(PageMeta.Default with { Title = "Old" }, t.Ws.Blocks.GetPageMeta(page));
        Assert.Empty(t.Ws.Blocks.GetFavorites());
    }

    [Fact]
    public void Changed_IsRaisedWithTouchedIds()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        ChangeSet? seen = null;
        t.Ws.Changed += (_, c) => seen = c;

        var a = t.Para(page, "x");

        Assert.NotNull(seen);
        Assert.Contains(a, seen!.Blocks);
        Assert.Contains(page, seen.Pages);
    }

    [Fact]
    public void Editors_HaveIndependentHistories()
    {
        using var t = new TestVault();
        var other = t.Ws.CreateEditor();
        var page = t.Page("P");
        Assert.False(other.CanUndo);
        Assert.True(t.Editor.CanUndo);
    }
}
