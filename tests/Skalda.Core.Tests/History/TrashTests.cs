using Skalda.Core.Editing;

namespace Skalda.Core.Tests.History;

public class TrashTests
{
    [Fact]
    public void Delete_HidesSubtree_ListsOnlyRoot_RestoreBringsBack()
    {
        using var t = new TestVault();
        var page = t.Page("Projects");
        var child = t.Page("Skalda", page);
        var para = t.Para(child, "plan");

        t.Editor.Commit(new DeleteBlock(child));

        Assert.Null(t.Ws.Blocks.Get(child));
        Assert.Null(t.Ws.Blocks.Get(para));
        Assert.Empty(t.Ws.Blocks.GetChildren(page));
        var item = Assert.Single(t.Ws.Trash.List());
        Assert.Equal((child, "Skalda", "Projects"), (item.Id, item.Title, item.ParentPageTitle));
        Assert.Empty(t.Ws.Search.Search("plan"));
        Assert.Single(t.Ws.Search.Search("plan", new(IncludeTrash: true)));

        t.Ws.Trash.Restore(t.Editor, child);

        Assert.NotNull(t.Ws.Blocks.Get(para));
        Assert.Empty(t.Ws.Trash.List());
        Assert.Single(t.Ws.Search.Search("plan"));
    }

    [Fact]
    public void UndoDelete_Restores()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var a = t.Para(page, "x");
        t.Editor.Commit(new DeleteBlock(a));
        t.Editor.Undo();
        Assert.NotNull(t.Ws.Blocks.Get(a));
        t.Editor.Redo();
        Assert.Null(t.Ws.Blocks.Get(a));
    }

    [Fact]
    public void SeparatelyTrashedChild_StaysInTrash_WhenParentRestored()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var a = t.Para(page, "a");
        t.Clock.Advance(TimeSpan.FromSeconds(1));
        t.Editor.Commit(new DeleteBlock(a));
        t.Clock.Advance(TimeSpan.FromSeconds(1));
        t.Editor.Commit(new DeleteBlock(page));

        Assert.Equal(2, t.Ws.Trash.List().Count);
        t.Ws.Trash.Restore(t.Editor, page);

        Assert.NotNull(t.Ws.Blocks.Get(page));
        Assert.Null(t.Ws.Blocks.Get(a));
        Assert.Equal(a, Assert.Single(t.Ws.Trash.List()).Id);
    }

    [Fact]
    public void SeparatelyTrashedChild_StaysInTrash_EvenWithinTheSameMillisecond()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var a = t.Para(page, "a");
        t.Editor.Commit(new DeleteBlock(a));     // no clock advance between the two deletions
        t.Editor.Commit(new DeleteBlock(page));

        t.Ws.Trash.Restore(t.Editor, page);

        Assert.Null(t.Ws.Blocks.Get(a));
        Assert.Equal(a, Assert.Single(t.Ws.Trash.List()).Id);
    }

    [Fact]
    public void RestoringPage_WhoseParentIsTrashed_GoesToRoot_AndUndoPutsItBack()
    {
        using var t = new TestVault();
        var parent = t.Page("Parent");
        var child = t.Page("Child", parent);
        t.Clock.Advance(TimeSpan.FromSeconds(1));
        t.Editor.Commit(new DeleteBlock(child));
        t.Clock.Advance(TimeSpan.FromSeconds(1));
        t.Editor.Commit(new DeleteBlock(parent));

        t.Ws.Trash.Restore(t.Editor, child);
        var restored = t.Ws.Blocks.Get(child)!;
        Assert.Null(restored.ParentId);
        Assert.Null(restored.PageId);
        Assert.Contains(t.Ws.Blocks.GetChildren(null), b => b.Id == child);

        t.Editor.Undo();
        var back = t.Ws.Blocks.Get(child, includeDeleted: true)!;
        Assert.True(back.IsDeleted);
        Assert.Equal(parent, back.ParentId);
        Assert.Equal(2, t.Ws.Trash.List().Count);
    }

    [Fact]
    public void RestoringContentBlock_WhosePageIsTrashed_Throws()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        var a = t.Para(page, "a");
        t.Clock.Advance(TimeSpan.FromSeconds(1));
        t.Editor.Commit(new DeleteBlock(a));
        t.Clock.Advance(TimeSpan.FromSeconds(1));
        t.Editor.Commit(new DeleteBlock(page));

        Assert.Throws<InvalidOperationException>(() => t.Ws.Trash.Restore(t.Editor, a));
    }

    [Fact]
    public void Purge_RemovesRowsAndIndex_AndClearsHistory()
    {
        using var t = new TestVault();
        var page = t.Page("Gone");
        t.Para(page, "secretword");
        t.Editor.Commit(new DeleteBlock(page));

        t.Ws.Trash.Purge(page);

        var c = t.Ws.Vault.Connection;
        Assert.Equal(0L, c.Scalar("SELECT COUNT(*) FROM blocks"));
        Assert.Equal(0L, c.Scalar("SELECT COUNT(*) FROM pages"));
        Assert.Equal(0L, c.Scalar("SELECT COUNT(*) FROM search"));
        Assert.Equal(0L, c.Scalar("SELECT COUNT(*) FROM snapshots"));
        Assert.Empty(t.Ws.Search.Search("secretword", new(IncludeTrash: true)));
        Assert.False(t.Editor.CanUndo);
    }

    [Fact]
    public void Purge_AliveBlock_Throws()
    {
        using var t = new TestVault();
        var page = t.Page("P");
        Assert.Throws<InvalidOperationException>(() => t.Ws.Trash.Purge(page));
    }

    [Fact]
    public void PurgeOlderThan_OnlyPurgesOldItems()
    {
        using var t = new TestVault();
        var old = t.Page("Old");
        var recent = t.Page("Recent");
        t.Editor.Commit(new DeleteBlock(old));
        t.Clock.Advance(TimeSpan.FromDays(31));
        t.Editor.Commit(new DeleteBlock(recent));

        Assert.Equal(1, t.Ws.Trash.PurgeOlderThan(TimeSpan.FromDays(30)));
        Assert.Equal(recent, Assert.Single(t.Ws.Trash.List()).Id);
        Assert.Equal(1, t.Ws.Trash.Empty());
        Assert.Empty(t.Ws.Trash.List());
    }
}
