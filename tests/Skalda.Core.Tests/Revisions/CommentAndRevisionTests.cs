using Skalda.Core.Comments;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Revisions;

namespace Skalda.Core.Tests.Revisions;

public class CommentAnchorTests
{
    [Theory]
    [InlineData("Hello brave new world", "Oh, Hello brave new world", 6, 11, 10, 15, false)]      // text inserted before: shifted
    [InlineData("Hello brave new world", "Hello brave new world!!!", 6, 11, 6, 11, false)]          // text added after: untouched
    [InlineData("Hello brave new world", "Hello fine brave new world", 6, 11, 11, 16, false)]       // insert exactly at the start shifts, does not stretch
    [InlineData("Hello brave new world", "Hello brave! new world", 6, 11, 6, 11, false)]            // typing at the end border does not stretch
    [InlineData("Hello brave new world", "Hello bXrave new world", 6, 11, 6, 12, false)]            // edit inside stretches
    [InlineData("Hello brave new world", "Hello bve new world", 6, 11, 6, 9, false)]                // deletion inside shrinks
    [InlineData("Hello brave new world", "Hello new world", 6, 11, 6, 6, true)]                      // whole fragment deleted: detached
    [InlineData("Hello brave new world", "Hello bravo new world", 6, 11, 6, 11, false)]             // last letter changed: same width, still anchored
    public void Rebase_Cases(string oldText, string newText, int s, int e, int ns, int ne, bool detached)
    {
        var r = CommentAnchor.Rebase(oldText, newText, s, e, oldText[s..e]);
        Assert.Equal((ns, ne, detached), (r.Start, r.End, r.Detached));
    }

    [Fact]
    public void Rebase_CrossingEdit_FindsTheQuotedWordsAgain()
    {
        // the edit starts before the fragment and ends inside it, but the quoted words are still there
        var oldText = "one two three four";
        var newText = "one 2 two three four"; // inserted "2 " at 4: before the fragment, no crossing
        var r = CommentAnchor.Rebase(oldText, newText, 8, 13, "three");
        Assert.Equal((10, 15, false), (r.Start, r.End, r.Detached));

        var crossed = CommentAnchor.Rebase("aaa BBB ccc", "aaa XBBBY ccc", 4, 7, "BBB");
        Assert.Equal((4, 9, false), (crossed.Start, crossed.End, crossed.Detached));
    }

    [Fact]
    public void Rebase_QuoteGone_AfterBorderCrossingEdit_IsDetached()
    {
        var r = CommentAnchor.Rebase("say hello there", "say hxe", 4, 9, "hello");
        Assert.True(r.Detached);
    }
}

public class CommentServiceTests
{
    private static (TestVault t, string page, string block) Setup(string text = "The quick brown fox jumps")
    {
        var t = new TestVault();
        var page = t.Page("P");
        return (t, page, t.Para(page, text));
    }

    private static AuthorInfo Alice => new("S-1-5-21-1-2-3-1100", "Alice", @"CORP\alice");
    private static AuthorInfo Bob => new("local-bob", "Bob");

    [Fact]
    public void BlockThread_AndFragmentThread_AreStored_WithAuthorAndTime()
    {
        var (t, page, block) = Setup();
        using var _ = t;
        t.Ws.Author = Alice;
        var whole = t.Ws.Comments.CreateThread(block, "Check this block");
        var frag = t.Ws.Comments.CreateThread(block, "Why brown?", 10, 15);

        Assert.False(whole.IsFragment);
        Assert.True(frag.IsFragment);
        Assert.Equal("brown", frag.QuotedText);
        var c = frag.Comments.Single();
        Assert.Equal((Alice.Id, "Alice", @"CORP\alice"), (c.AuthorId, c.AuthorName, c.AuthorDomainAccount));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(t.Clock.NowMs), c.CreatedUtc);
        Assert.Equal(2, t.Ws.Comments.GetThreads(page).Count);
        Assert.Equal(2, t.Ws.Comments.CountOpen(page));
    }

    [Fact]
    public void Fragment_FollowsTheText_WhenEditedAndOnUndo()
    {
        var (t, _, block) = Setup();
        using var _ = t;
        var th = t.Ws.Comments.CreateThread(block, "note", 10, 15); // "brown"

        t.Editor.Commit(Ops.SetText(block, RichText.Plain("Yes! The quick brown fox jumps")));
        var moved = t.Ws.Comments.GetThread(th.Id)!;
        Assert.Equal((15, 20, "brown"), (moved.StartOffset, moved.EndOffset, moved.QuotedText));
        Assert.Equal("brown", t.Ws.Blocks.Get(block)!.Content.PlainText[moved.StartOffset!.Value..moved.EndOffset!.Value]);

        t.Editor.Undo();
        var back = t.Ws.Comments.GetThread(th.Id)!;
        Assert.Equal((10, 15), (back.StartOffset, back.EndOffset));

        t.Editor.Commit(Ops.SetText(block, RichText.Plain("The quick fox jumps")));
        var gone = t.Ws.Comments.GetThread(th.Id)!;
        Assert.True(gone.IsDetached);
        Assert.Equal("brown", gone.QuotedText);
    }

    [Fact]
    public void Replies_Nest_AndOnlyTheAuthorCanEditOrDelete()
    {
        var (t, _, block) = Setup();
        using var _ = t;
        t.Ws.Author = Alice;
        var th = t.Ws.Comments.CreateThread(block, "root");
        t.Ws.Author = Bob;
        var reply = t.Ws.Comments.Reply(th.Id, "answer", th.Comments[0].Id);
        var nested = t.Ws.Comments.Reply(th.Id, "answer to the answer", reply.Id);
        Assert.Equal(reply.Id, nested.ParentId);

        Assert.Throws<CommentException>(() => t.Ws.Comments.Edit(th.Comments[0].Id, "hijack"));
        Assert.Throws<CommentException>(() => t.Ws.Comments.Delete(th.Comments[0].Id));
        Assert.Throws<CommentException>(() => t.Ws.Comments.Reply(th.Id, "x", "no-such-comment"));
        Assert.Throws<CommentException>(() => t.Ws.Comments.Reply(th.Id, "   "));

        t.Clock.Advance(TimeSpan.FromMinutes(1));
        t.Ws.Comments.Edit(reply.Id, "better answer");
        var edited = t.Ws.Comments.GetThread(th.Id)!.Comments.Single(c => c.Id == reply.Id);
        Assert.Equal("better answer", edited.Body);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(t.Clock.NowMs), edited.EditedUtc);
        Assert.Equal("Bob", edited.AuthorName);
    }

    [Fact]
    public void Delete_KeepsStubWhenRepliesExist_AndRemovesEmptyThread()
    {
        var (t, page, block) = Setup();
        using var _ = t;
        t.Ws.Author = Alice;
        var th = t.Ws.Comments.CreateThread(block, "root");
        var reply = t.Ws.Comments.Reply(th.Id, "child", th.Comments[0].Id);

        t.Ws.Comments.Delete(th.Comments[0].Id);
        var stub = t.Ws.Comments.GetThread(th.Id)!.Comments.Single(c => c.Id == th.Comments[0].Id);
        Assert.True(stub.IsDeleted);
        Assert.Equal("", stub.Body);

        t.Ws.Comments.Delete(reply.Id);
        Assert.Null(t.Ws.Comments.GetThread(th.Id));
        Assert.Empty(t.Ws.Comments.GetThreads(page));
    }

    [Fact]
    public void Reactions_Toggle_PerUser()
    {
        var (t, _, block) = Setup();
        using var _ = t;
        t.Ws.Author = Alice;
        var th = t.Ws.Comments.CreateThread(block, "root");
        var id = th.Comments[0].Id;
        Assert.True(t.Ws.Comments.ToggleReaction(id, "👍"));
        t.Ws.Author = Bob;
        Assert.True(t.Ws.Comments.ToggleReaction(id, "👍"));

        var r = t.Ws.Comments.GetThread(th.Id)!.Comments[0].Reactions.Single();
        Assert.Equal((2, true), (r.Count, r.ByMe));
        Assert.Equal(["Alice", "Bob"], r.AuthorNames);

        Assert.False(t.Ws.Comments.ToggleReaction(id, "👍"));
        Assert.Equal(1, t.Ws.Comments.GetThread(th.Id)!.Comments[0].Reactions.Single().Count);
    }

    [Fact]
    public void Resolve_Filter_AndReopen()
    {
        var (t, page, block) = Setup();
        using var _ = t;
        var a = t.Ws.Comments.CreateThread(block, "a");
        t.Ws.Comments.CreateThread(block, "b");
        t.Ws.Author = Alice;
        t.Ws.Comments.SetResolved(a.Id, true);

        Assert.Equal(2, t.Ws.Comments.GetThreads(page).Count);
        var open = t.Ws.Comments.GetThreads(page, includeResolved: false);
        Assert.Single(open);
        Assert.Equal(1, t.Ws.Comments.CountOpen(page));
        var resolved = t.Ws.Comments.GetThread(a.Id)!;
        Assert.Equal((ThreadStatus.Resolved, "Alice"), (resolved.Status, resolved.ResolvedBy));

        t.Ws.Comments.SetResolved(a.Id, false);
        Assert.Equal(2, t.Ws.Comments.CountOpen(page));
    }

    [Fact]
    public void Validation_RejectsBadFragments()
    {
        var (t, _, block) = Setup("short");
        using var _ = t;
        Assert.Throws<CommentException>(() => t.Ws.Comments.CreateThread(block, "x", 3, 3));
        Assert.Throws<CommentException>(() => t.Ws.Comments.CreateThread(block, "x", 2, 99));
        Assert.Throws<CommentException>(() => t.Ws.Comments.CreateThread(block, "x", 2, null));
        Assert.Throws<CommentException>(() => t.Ws.Comments.CreateThread("missing", "x"));
        Assert.Throws<CommentException>(() => t.Ws.Comments.CreateThread(block, ""));
    }

    [Fact]
    public void Comments_Persist_AndAreLoggedAsCommented()
    {
        var (t, page, block) = Setup();
        using var _ = t;
        var th = t.Ws.Comments.CreateThread(block, "remember me", 0, 3);
        t.Reopen();
        Assert.Equal("remember me", t.Ws.Comments.GetThread(th.Id)!.Comments[0].Body);
        Assert.Contains(t.Ws.Revisions.List(page), r => r.ActionType == RevisionAction.Commented && r.BlockId == block);
    }
}

public class RevisionTests
{
    private static AuthorInfo Alice => new("alice", "Alice", @"CORP\alice");
    private static AuthorInfo Bob => new("bob", "Bob");

    private static AuthorInfo Signed(string id, string name, string? domain = null)
    {
        var seed = Ed25519.GenerateSeed();
        return new AuthorInfo(id, name, domain, Convert.ToBase64String(Ed25519.GetPublicKey(seed)), data => Ed25519.Sign(seed, data));
    }

    [Fact]
    public void Actions_AreLogged_WithAuthorAndTimes()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "one");
        var b = t.Para(page, "two");
        t.Clock.Advance(TimeSpan.FromMinutes(5));
        t.Editor.Commit(new MoveBlock(b, page, Ordering.FractionalIndex.Between(null, t.Ws.Blocks.Get(a)!.SortKey)));
        t.Editor.Commit(new SetPageMeta(page, PageMeta.Default with { Title = "Renamed" }));
        t.Editor.Commit(new DeleteBlock(a));

        var log = t.Ws.Revisions.List(page);
        var actions = log.Select(r => r.ActionType).ToList();
        Assert.Contains(RevisionAction.Created, actions);
        Assert.Contains(RevisionAction.Moved, actions);
        Assert.Contains(RevisionAction.PropertyChanged, actions);
        Assert.Contains(RevisionAction.Deleted, actions);
        Assert.All(log, r => Assert.Equal((Alice.Id, "Alice", @"CORP\alice"), (r.AuthorId, r.AuthorName, r.AuthorDomainAccount)));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(t.Clock.NowMs), log[0].TimestampUtc);
        var del = log.First(r => r.ActionType == RevisionAction.Deleted);
        Assert.NotNull(del.PreviousContentJson);
        Assert.Null(del.NewContentJson);
    }

    [Fact]
    public void Typing_ByOneAuthor_IsGrouped_ButAuthorOrBlockSwitchOrPauseStartsANewEntry()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "");
        var b = t.Para(page, "");
        var baseline = t.Ws.Revisions.List(page).Count;

        foreach (var text in new[] { "H", "He", "Hel", "Hell", "Hello" })
        {
            t.Clock.Advance(TimeSpan.FromSeconds(2));
            t.Editor.Commit(Ops.SetText(a, RichText.Plain(text)));
        }
        var log = t.Ws.Revisions.List(page);
        Assert.Equal(baseline + 1, log.Count);
        Assert.Equal("", log[0].PreviousText);
        Assert.Equal("Hello", log[0].NewText);

        t.Clock.Advance(TimeSpan.FromSeconds(2));
        t.Ws.Author = Bob;
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("Hello!")));          // another author
        t.Ws.Author = Alice;
        t.Clock.Advance(TimeSpan.FromSeconds(2));
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("Hello!!")));         // back to Alice: new entry again
        t.Editor.Commit(Ops.SetText(b, RichText.Plain("Other block")));      // another block
        t.Clock.Advance(TimeSpan.FromMinutes(5));
        t.Editor.Commit(Ops.SetText(b, RichText.Plain("Other block, later"))); // long pause
        Assert.Equal(baseline + 5, t.Ws.Revisions.List(page).Count);
        Assert.Equal(["Alice", "Bob", "Alice", "Alice", "Alice"], t.Ws.Revisions.List(page).Take(5).Reverse().Select(r => r.AuthorName).ToList());
    }

    [Fact]
    public void Filter_ByAuthorAndDate_AndAuthorList()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "x");
        t.Clock.Advance(TimeSpan.FromDays(2));
        t.Ws.Author = Bob;
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("y")));

        var rev = t.Ws.Revisions;
        Assert.All(rev.List(page, new RevisionFilter(AuthorId: "bob")), r => Assert.Equal("Bob", r.AuthorName));
        Assert.Single(rev.List(page, new RevisionFilter(AuthorId: "bob")));
        var cut = DateTimeOffset.FromUnixTimeMilliseconds(t.Clock.NowMs - 86_400_000);
        Assert.Single(rev.List(page, new RevisionFilter(FromUtc: cut)));
        Assert.All(rev.List(page, new RevisionFilter(ToUtc: cut)), r => Assert.Equal("Alice", r.AuthorName));
        Assert.Equal(["Bob", "Alice"], rev.Authors(page).Select(x => x.Name).ToList());
    }

    [Fact]
    public void Signatures_Verify_AndTamperingIsDetected()
    {
        using var t = new TestVault();
        var author = Signed("alice", "Alice", @"CORP\alice");
        t.Ws.Author = author;
        var page = t.Page("Doc");
        var a = t.Para(page, "one");
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("two")));

        var log = t.Ws.Revisions.List(page);
        Assert.NotEmpty(log);
        Assert.All(log, r => Assert.Equal(SignatureStatus.Valid, RevisionService.Verify(r)));

        // an edit to the stored text breaks the signature
        t.Ws.Vault.Connection.Exec("UPDATE revisions SET new_json = replace(new_json, 'two', 'evil') WHERE id=@id", ("@id", log[0].RevisionId));
        Assert.Equal(SignatureStatus.Invalid, RevisionService.Verify(t.Ws.Revisions.Get(log[0].RevisionId)!));

        // attributing it to someone else breaks it too
        var other = t.Ws.Revisions.Get(log[1].RevisionId)! with { AuthorId = "mallory" };
        Assert.Equal(SignatureStatus.Invalid, RevisionService.Verify(other));
    }

    [Fact]
    public void GroupedEntry_IsResigned_AndStillValid()
    {
        using var t = new TestVault();
        t.Ws.Author = Signed("alice", "Alice");
        var page = t.Page("Doc");
        var a = t.Para(page, "");
        for (var i = 1; i <= 4; i++)
        {
            t.Clock.Advance(TimeSpan.FromSeconds(1));
            t.Editor.Commit(Ops.SetText(a, RichText.Plain(new string('x', i))));
        }
        var top = t.Ws.Revisions.List(page)[0];
        Assert.Equal("xxxx", top.NewText);
        Assert.Equal(SignatureStatus.Valid, RevisionService.Verify(top));
    }

    [Fact]
    public void UnsignedAuthor_YieldsUnsignedEntries()
    {
        using var t = new TestVault();
        t.Ws.Author = Bob;
        var page = t.Page("Doc");
        Assert.All(t.Ws.Revisions.List(page).Concat(t.Ws.Revisions.List(page)), r => Assert.Equal(SignatureStatus.Unsigned, RevisionService.Verify(r)));
    }

    [Fact]
    public void RestoreBlock_BringsBackTheTextOfAnEarlierEntry_AsOneUndoableEdit()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "first");
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("second")));
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("third")));

        var entry = t.Ws.Revisions.ListForBlock(a).Single(r => r.NewText == "second");
        Assert.True(t.Ws.Revisions.RestoreBlockVersion(t.Editor, entry.RevisionId));
        Assert.Equal("second", t.Ws.Blocks.Get(a)!.Content.PlainText);
        Assert.False(t.Ws.Revisions.RestoreBlockVersion(t.Editor, entry.RevisionId)); // already there

        t.Editor.Undo();
        Assert.Equal("third", t.Ws.Blocks.Get(a)!.Content.PlainText);
    }

    [Fact]
    public void RestoreBlock_UndeletesFromTrash()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "precious");
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        t.Editor.Commit(new DeleteBlock(a));
        var del = t.Ws.Revisions.ListForBlock(a).First(r => r.ActionType == RevisionAction.Deleted);

        Assert.True(t.Ws.Revisions.RestoreBlockVersion(t.Editor, del.RevisionId));
        Assert.Equal("precious", t.Ws.Blocks.Get(a)!.Content.PlainText);
    }

    [Fact]
    public void RestorePage_RollsEverythingBackToTheChosenPoint()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "alpha");
        var b = t.Para(page, "beta");
        var c = t.Para(page, "gamma");
        t.Clock.Advance(TimeSpan.FromMinutes(10));
        var point = t.Ws.Revisions.List(page)[0]; // the state we want: alpha, beta, gamma, title "Doc"

        t.Clock.Advance(TimeSpan.FromMinutes(10));
        t.Ws.Author = Bob;
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("ALPHA edited")));
        t.Editor.Commit(new DeleteBlock(b));
        var d = t.Para(page, "delta added later");
        t.Editor.Commit(new SetPageMeta(page, PageMeta.Default with { Title = "Vandalised" }));
        t.Editor.Commit(Ops.SetText(c, RichText.Plain("gamma edited")));

        var changed = t.Ws.Revisions.RestorePageVersion(t.Editor, page, point.RevisionId);
        Assert.True(changed > 0);

        var texts = t.Ws.Blocks.GetChildren(page).Select(x => x.Content.PlainText).ToList();
        Assert.Equal(["alpha", "beta", "gamma"], texts);
        Assert.Null(t.Ws.Blocks.Get(d)); // created later: now in the trash
        Assert.Equal("Doc", t.Ws.Blocks.GetPageMeta(page)!.Title);
        Assert.Contains(t.Ws.Snapshots.List(page), s => s.Reason == "before-restore");

        t.Editor.Undo();
        Assert.Equal("ALPHA edited", t.Ws.Blocks.Get(a)!.Content.PlainText);
        Assert.Equal("Vandalised", t.Ws.Blocks.GetPageMeta(page)!.Title);
        Assert.Null(t.Ws.Blocks.Get(b));
    }

    [Fact]
    public void RestorePage_AtTheLatestEntry_ChangesNothing()
    {
        using var t = new TestVault();
        var page = t.Page("Doc");
        t.Para(page, "x");
        Assert.Equal(0, t.Ws.Revisions.RestorePageVersion(t.Editor, page, t.Ws.Revisions.List(page)[0].RevisionId));
    }

    [Fact]
    public void RestoreIsItselfLogged()
    {
        using var t = new TestVault();
        t.Ws.Author = Alice;
        var page = t.Page("Doc");
        var a = t.Para(page, "v1");
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        t.Editor.Commit(Ops.SetText(a, RichText.Plain("v2")));
        var v1 = t.Ws.Revisions.ListForBlock(a).Last(); // the creation entry: state "v1"
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        t.Ws.Author = Bob;
        t.Ws.Revisions.RestoreBlockVersion(t.Editor, v1.RevisionId);
        var top = t.Ws.Revisions.ListForBlock(a)[0];
        Assert.Equal(("Bob", "v1"), (top.AuthorName, top.NewText));
    }

    [Fact]
    public void DatabaseValueChanges_AreLogged_AsPropertyChanged()
    {
        using var t = new TestVault();
        var page = t.Page("Doc");
        var meta = t.Ws.Revisions.List(page);
        t.Editor.Commit(new SetPageMeta(page, PageMeta.Default with { Title = "T2" }));
        var entry = t.Ws.Revisions.List(page)[0];
        Assert.Equal(RevisionAction.PropertyChanged, entry.ActionType);
        Assert.Contains("T2", entry.NewContentJson);
        Assert.True(meta.Count < t.Ws.Revisions.List(page).Count);
    }
}

public class TextDiffTests
{
    [Fact]
    public void Diff_MarksRemovedAndAddedWords()
    {
        var d = TextDiff.Compute("The quick brown fox", "The slow brown fox jumps");
        Assert.Contains(new DiffSegment(DiffKind.Delete, "quick"), d);
        Assert.Contains(new DiffSegment(DiffKind.Insert, "slow"), d);
        Assert.Contains(d, s => s.Kind == DiffKind.Insert && s.Text.Contains("jumps"));
        Assert.Equal("The quick brown fox", string.Concat(d.Where(s => s.Kind != DiffKind.Insert).Select(s => s.Text)));
        Assert.Equal("The slow brown fox jumps", string.Concat(d.Where(s => s.Kind != DiffKind.Delete).Select(s => s.Text)));
    }

    [Fact]
    public void Diff_Identical_AndEmpty()
    {
        Assert.Equal([new DiffSegment(DiffKind.Equal, "same")], TextDiff.Compute("same", "same"));
        Assert.Empty(TextDiff.Compute("", ""));
        Assert.Equal([new DiffSegment(DiffKind.Insert, "new")], TextDiff.Compute(null, "new"));
        Assert.Equal([new DiffSegment(DiffKind.Delete, "old")], TextDiff.Compute("old", null));
    }

    [Fact]
    public void Diff_HugeInputs_FallBackWithoutHanging()
    {
        var a = string.Join(' ', Enumerable.Range(0, 5000).Select(i => "a" + i));
        var b = string.Join(' ', Enumerable.Range(0, 5000).Select(i => "b" + i));
        var d = TextDiff.Compute(a, b);
        Assert.Equal(a, string.Concat(d.Where(s => s.Kind != DiffKind.Insert).Select(s => s.Text)));
    }
}
