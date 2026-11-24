using Kerno.Core.Comments;
using Kerno.Core.Editing;
using Kerno.Core.Identity;
using Kerno.Core.Model;
using Kerno.Core.Revisions;
using Kerno.ViewModels.Collaboration;

namespace Kerno.ViewModels.Tests;

public class CollaborationTests
{
    private sealed class FakeDomain : IDomainProvider
    {
        public DomainInfo GetDomainInfo() => new(true, "corp.local");
        public DomainUser? GetCurrentUser() => new(@"CORP\alice", "alice@corp.local", "Alice Liddell", "S-1-5-21-1-2-3-1100", [@"CORP\Editors"]);
        public DomainUser? Authenticate(string login, string password) =>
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
    public void Identity_LocalProfile_ShowsStatus_AndStampsTheWorkspaceAuthor()
    {
        using var h = new Harness();
        var id = h.Main.Identity;
        Assert.Equal("Not signed in", id.StatusText);

        id.NewName = "Ada Lovelace";
        id.NewNickname = "ada";
        id.CreateLocalCommand.Execute(null);

        Assert.Equal("Local profile: ada", id.StatusText);
        Assert.False(id.IsDomainUser);
        Assert.Equal("ada", h.Main.Workspace.Author.Name);
        Assert.NotNull(h.Main.Workspace.Author.Sign); // edits will be signed
        Assert.Single(id.Profiles);
    }

    [Fact]
    public void Identity_Validation_MessageInsteadOfException()
    {
        using var h = new Harness();
        h.Main.Identity.CreateLocalCommand.Execute(null); // no name
        Assert.Equal("A name is required.", h.Main.Identity.Message);
    }

    [Fact]
    public async Task Identity_DomainUser_ShowsDomainStatus_AndComments_CarryTheDomainAccount()
    {
        using var h = new Harness(new FakeDomain());
        var id = h.Main.Identity;
        Assert.True(id.CanUseWindowsAccount);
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
    public async Task Identity_ManualDomainLogin_WrongPasswordIsReported_RightOneSignsIn()
    {
        using var h = new Harness(new FakeDomain());
        var id = h.Main.Identity;
        id.DomainLogin = @"CORP\bob";
        id.DomainPassword = "nope";
        await id.SignInDomainCommand.ExecuteAsync(null);
        Assert.Equal("The domain rejected the user name or password.", id.Message);
        Assert.Equal("", id.DomainPassword);
        Assert.False(id.HasUser);

        id.DomainPassword = "ok";
        await id.SignInDomainCommand.ExecuteAsync(null);
        Assert.Equal(@"Domain user CORP\bob", id.StatusText);
    }

    [Fact]
    public async Task Identity_SwitchProfile_AsksForPin()
    {
        using var h = new Harness();
        var id = h.Main.Identity;
        id.NewName = "Locked"; id.NewPin = "1234"; id.CreateLocalCommand.Execute(null);
        id.NewName = "Open"; id.CreateLocalCommand.Execute(null);
        var locked = id.Profiles.Single(p => p.Title == "Locked");
        Assert.True(locked.HasPin);

        h.Dialogs.PromptResult = "0000";
        await id.SwitchCommand.ExecuteAsync(locked);
        Assert.Equal("Local profile: Open", id.StatusText);
        Assert.Equal("Wrong PIN.", id.Message);

        h.Dialogs.PromptResult = "1234";
        await id.SwitchCommand.ExecuteAsync(locked);
        Assert.Equal("Local profile: Locked", id.StatusText);
        Assert.Equal(locked.Id, h.Main.Workspace.Author.Id);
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
