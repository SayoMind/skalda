using Skalda.Core.Comments;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Revisions;
using Skalda.ViewModels.Collaboration;

namespace Skalda.ViewModels.Tests;

public class CollaborationTests
{
    private sealed class FakeDomain : IDomainProvider
    {
        public DomainInfo GetDomainInfo() => new(true, "corp.local");
        public DomainUser? GetCurrentUser() => new(@"CORP\alice", "alice@corp.local", "Alice Liddell", "S-1-5-21-1-2-3-1100", [@"CORP\Editors"]);
        public DomainUser? Authenticate(string login, string password, string? server = null) =>
            password == "ok" ? new DomainUser(@"CORP\bob", "bob@corp.local", "Bob", "S-1-5-21-1-2-3-1200", []) : null;
    }

    private static string FirstParagraph(Harness h, string text)
    {
        var page = h.Main.SelectedTab!.PageId;
        var op = Ops.Paragraph(page, h.Main.Workspace.Blocks.KeyAtEnd(page), text);
        h.Main.Editor.Commit(op);
        return op.Block.Id;
    }

    [Fact]
    public async Task Identity_DomainUser_ShowsDomainStatus_AndComments_CarryTheDomainAccount()
    {
        using var h = new Harness(new FakeDomain());
        var id = h.Main.Identity;
        await id.DomainInfoLoaded;
        Assert.True(id.DomainInfo.IsJoined);
        Assert.Contains("corp.local", id.DomainText);

        await id.UseWindowsAccountCommand.ExecuteAsync(null);
        Assert.Equal(@"Domain user CORP\alice", id.StatusText);
        Assert.True(id.IsDomainUser);
        Assert.Contains("S-1-5-21-1-2-3-1100", id.CurrentDetails);
        Assert.Equal(@"CORP\alice", h.Main.Workspace.Author.DomainAccount);

        var block = FirstParagraph(h, "hello");
        var tab = h.Main.SelectedTab!;
        Assert.True(tab.Comments.AddThread(block, "from the domain"));
        var c = tab.Comments.All.Single().Comments.Single();
        Assert.Equal((@"CORP\alice", "Alice Liddell"), (c.AuthorDomainAccount, c.AuthorName));
        Assert.Equal("S-1-5-21-1-2-3-1100", c.AuthorId);
    }

    [Fact]
    public void Comments_ThreadLifecycle_ThroughTheViewModel()
    {
        using var h = new Harness();
        var block = FirstParagraph(h, "some text here");
        var vm = h.Main.SelectedTab!.Comments;

        Assert.False(vm.AddThread(block, "  "));
        Assert.NotNull(vm.Error);
        Assert.True(vm.AddThread(block, "look at this", 5, 9)); // "text"
        Assert.Equal(1, vm.OpenCount);
        Assert.Equal(1, vm.CountOn(block));
        var t = vm.Threads.Single();
        Assert.Equal("text", t.QuotedText);

        Assert.True(vm.SetResolved(t.Id, true));
        Assert.Empty(vm.Threads);
        Assert.Equal(0, vm.OpenCount);
        vm.ShowResolved = true;
        Assert.Single(vm.Threads);
        Assert.Empty(vm.OpenOn(block));
    }

    [Fact]
    public void Comments_PanelToggle_IsExclusiveWithHistory()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        tab.ToggleCommentsCommand.Execute(null);
        Assert.True(tab.IsCommentsOpen);
        tab.ToggleHistoryCommand.Execute(null);
        Assert.True(tab.IsHistoryOpen);
        Assert.False(tab.IsCommentsOpen);
        tab.ToggleHistoryCommand.Execute(null);
        Assert.False(tab.IsSidePanelOpen);
    }

    [Fact]
    public async Task History_FeedFiltersAndRestorePage()
    {
        using var h = new Harness();
        var ws = h.Main.Workspace;
        var tab = h.Main.SelectedTab!;
        var page = tab.PageId;

        ws.Author = new AuthorInfo("alice", "Alice");
        var a = FirstParagraph(h, "first version");
        h.Clock.NowMs += 120_000;
        var pointText = tab.History;
        pointText.Refresh();
        var restorePoint = pointText.Items[0];

        h.Clock.NowMs += 120_000;
        ws.Author = new AuthorInfo("bob", "Bob");
        h.Main.Editor.Commit(Ops.SetText(a, RichText.Plain("second version, changed by Bob")));

        var vm = tab.History;
        vm.Refresh();
        Assert.True(vm.HasItems);
        Assert.Contains(vm.Authors, x => x.Id == "bob");
        vm.SelectedAuthor = vm.Authors.First(x => x.Id == "bob");
        Assert.All(vm.Items, i => Assert.Equal("Bob", i.Entry.AuthorName));

        // the diff of Bob's edit shows what was removed and added
        vm.Selected = vm.Items[0];
        Assert.Contains(vm.Diff, s => s.Kind == DiffKind.Delete && s.Text.Contains("first"));
        Assert.Contains(vm.Diff, s => s.Kind == DiffKind.Insert && s.Text.Contains("second"));

        vm.SelectedAuthor = vm.Authors[0];
        vm.Selected = vm.Items.First(i => i.Entry.RevisionId == restorePoint.Entry.RevisionId);
        h.Dialogs.ConfirmResult = true;
        await vm.RestorePageAsync();
        Assert.Equal("first version", ws.Blocks.Get(a)!.Content.PlainText);
        Assert.Equal("Restored.", vm.Notice);

        // declining the confirmation changes nothing
        h.Main.Editor.Commit(Ops.SetText(a, RichText.Plain("third")));
        h.Dialogs.ConfirmResult = false;
        vm.Refresh();
        vm.Selected = vm.Items.First(i => i.Entry.RevisionId == restorePoint.Entry.RevisionId);
        await vm.RestorePageAsync();
        Assert.Equal("third", ws.Blocks.Get(a)!.Content.PlainText);
    }

    [Fact]
    public void History_RestoreBlock_FromAnEntry()
    {
        using var h = new Harness();
        var ws = h.Main.Workspace;
        var a = FirstParagraph(h, "one");
        h.Clock.NowMs += 120_000;
        h.Main.Editor.Commit(Ops.SetText(a, RichText.Plain("two")));
        var vm = h.Main.SelectedTab!.History;
        vm.Refresh();
        vm.Selected = vm.Items.Last(i => i.Entry.BlockId == a && i.Entry.ActionType == RevisionAction.Created);
        Assert.True(vm.CanRestoreBlock);
        vm.RestoreSelectedBlock();
        Assert.Equal("one", ws.Blocks.Get(a)!.Content.PlainText);
        Assert.Equal("Restored.", vm.Notice);
    }
}
