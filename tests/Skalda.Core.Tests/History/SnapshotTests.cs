using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests.History;

public class SnapshotTests
{
    [Fact]
    public void AutoSnapshot_OnFirstEditInSession_ThenEveryTenMinutes()
    {
        using var t = new TestVault();
        var page = t.Page("P");           // creating a root page touches no existing page
        Assert.Empty(t.Ws.Snapshots.List(page));

        var a = t.Para(page, "v1");       // first edit of P: snapshot of the (empty) state before it
        Assert.Single(t.Ws.Snapshots.List(page));

        t.Clock.Advance(TimeSpan.FromMinutes(5));
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("v2")));
        Assert.Single(t.Ws.Snapshots.List(page));

        t.Clock.Advance(TimeSpan.FromMinutes(6));
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("v3")));
        var list = t.Ws.Snapshots.List(page);
        Assert.Equal(2, list.Count);
        Assert.Equal("v2", t.Ws.Snapshots.Read(list[0].Id).Blocks.Single().Content.PlainText);

        t.Reopen(); // new session: first edit snapshots again
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("v4")));
        Assert.Equal(3, t.Ws.Snapshots.List(page).Count);
    }

    [Fact]
    public void Restore_ReplacesContentAndMeta_KeepsChildPages_IsUndoable()
    {
        using var t = new TestVault();
        var page = t.Page("Doc");
        var a = t.Para(page, "original");
        var toggle = Ops.CreateBlock(BlockTypes.Toggle, page, t.Ws.Blocks.KeyAtEnd(page), RichText.Plain("tog"));
        t.Editor.Commit(toggle);
        var inner = t.Para(toggle.Block.Id, "inner");
        var snap = t.Ws.Snapshots.Take(page, "manual");

        t.Editor.Commit(Ops.SetText(a, RichText.Plain("changed")));
        t.Editor.Commit(new DeleteBlock(toggle.Block.Id));
        var added = t.Para(page, "added later");
        var keeper = Ops.CreateBlock(BlockTypes.Callout, page, t.Ws.Blocks.KeyAtEnd(page));
        t.Editor.Commit(keeper);
        var childPage = t.Page("Child inside callout", keeper.Block.Id);
        t.Editor.Commit(new SetPageMeta(page, PageMeta.Default with { Title = "Renamed" }));

        t.Ws.Snapshots.Restore(t.Editor, snap.Id);

        Assert.Equal("Doc", t.Ws.Blocks.GetTitle(page));
        Assert.Equal("original", t.Ws.Blocks.Get(a)!.Content.PlainText);
        Assert.Null(t.Ws.Blocks.Get(added, includeDeleted: true));
        var children = t.Ws.Blocks.GetChildren(page);
        Assert.Contains(children, b => b.Id == childPage);  // child page survived, moved to the page
        var restoredToggle = children.Single(b => b.Type == BlockTypes.Toggle);
        Assert.NotEqual(toggle.Block.Id, restoredToggle.Id);  // old id is still used by the trashed copy
        Assert.Equal("inner", t.Ws.Blocks.GetChildren(restoredToggle.Id).Single().Content.PlainText);
        Assert.Contains(t.Ws.Snapshots.List(page), s => s.Reason == "before-restore");

        t.Editor.Undo();
        Assert.Equal("Renamed", t.Ws.Blocks.GetTitle(page));
        Assert.Equal("changed", t.Ws.Blocks.Get(a)!.Content.PlainText);
        Assert.NotNull(t.Ws.Blocks.Get(added));
        Assert.Equal(keeper.Block.Id, t.Ws.Blocks.Get(childPage)!.ParentId);
        Assert.Null(t.Ws.Blocks.Get(inner));
    }
}
