using Skalda.Core.P2P;
using Skalda.Core.Model;
using Skalda.Core.P2P.Crdt;
using Skalda.Core.Revisions;

namespace Skalda.Core.Tests.P2P;

public sealed class CrdtConvergenceTests
{
    [Fact]
    public void ConcurrentTextEdits_ThreePeers_ConvergeRegardlessOfDeliveryOrder_AndPreserveCaret()
    {
        var peerA = new CrdtDocumentEngine("peer-a");
        var peerB = new CrdtDocumentEngine("peer-b");
        var peerC = new CrdtDocumentEngine("peer-c");

        // Initial shared block
        var init = peerA.CreateBlockInsert("sec1", "page1", "blk1", null, "a0", "paragraph", "u1", "Alice", @"CORP\alice");
        var cB = 0;
        var cC = 0;
        peerB.ApplyOperation(init, isRemote: true, ref cB);
        peerC.ApplyOperation(init, isRemote: true, ref cC);

        var opsA = peerA.CreateTextInsert("sec1", "page1", "blk1", 0, "Alpha", "u1", "Alice", @"CORP\alice");
        var opsB = peerB.CreateTextInsert("sec1", "page1", "blk1", 0, "Beta", "u2", "Bob", @"CORP\bob");
        var opsC = peerC.CreateTextInsert("sec1", "page1", "blk1", 0, "Gamma", "u3", "Carol", @"CORP\carol");

        var allOps = opsA.Concat(opsB).Concat(opsC).ToList();

        // Deliver in forward order to peer1, reverse order to peer2, interleaved to peer3
        var target1 = new CrdtDocumentEngine("t1");
        var target2 = new CrdtDocumentEngine("t2");
        var target3 = new CrdtDocumentEngine("t3");
        int caret1 = 0, caret2 = 0, caret3 = 0;

        target1.ApplyOperation(init, true, ref caret1);
        target2.ApplyOperation(init, true, ref caret2);
        target3.ApplyOperation(init, true, ref caret3);

        foreach (var op in allOps) target1.ApplyOperation(op, true, ref caret1);
        foreach (var op in allOps.AsEnumerable().Reverse()) target2.ApplyOperation(op, true, ref caret2);
        foreach (var op in allOps.OrderByDescending(o => o.Id.PeerId, StringComparer.Ordinal))
            target3.ApplyOperation(op, true, ref caret3);

        var text1 = target1.GetBlock("blk1")!.Text.GetText();
        var text2 = target2.GetBlock("blk1")!.Text.GetText();
        var text3 = target3.GetBlock("blk1")!.Text.GetText();

        Assert.Equal(text1, text2);
        Assert.Equal(text2, text3);
        Assert.Equal(14, text1.Length); // Alpha(5) + Beta(4) + Gamma(5)

        // Duplicate delivery must be ignored (no echo loop)
        Assert.False(target1.ApplyOperation(opsA[0], true, ref caret1));

        // Caret preservation: local user has caret at end of "Alpha" (5); remote insert before caret shifts it
        var localCaret = 5;
        var remoteBefore = new CrdtDocumentEngine("t4");
        var dummy = 0;
        remoteBefore.ApplyOperation(init, true, ref dummy);
        foreach (var op in opsA) remoteBefore.ApplyOperation(op, false, ref dummy);
        foreach (var op in opsB) remoteBefore.ApplyOperation(op, true, ref localCaret);
        Assert.True(localCaret >= 5);
    }

    [Fact]
    public void ConcurrentBlocksDbAndComments_ConvergeAndRecordRealAuthorsInRevisions()
    {
        var peerA = new CrdtDocumentEngine("peer-a");
        var peerB = new CrdtDocumentEngine("peer-b");

        var recordedRevisions = new List<RevisionEntry>();
        peerA.RevisionRecorded += r => recordedRevisions.Add(r);

        var op1 = peerA.CreateBlockInsert("sec1", "page1", "b1", null, "a0", "paragraph", "u1", "Alice", @"CORP\alice", "pkA");
        var op2 = peerB.CreateBlockInsert("sec1", "page1", "b2", null, "a1", "heading_1", "u2", "Bob", @"CORP\bob", "pkB");
        var op3 = peerB.CreateDatabasePropertyUpsert("sec1", "db1", "p1", "Status", "status", "{}", "u2", "Bob", @"CORP\bob", "pkB");
        var op4 = peerB.CreateDatabaseCellSet("sec1", "row1", "p1", "\"Done\"", "u2", "Bob", @"CORP\bob", "pkB");
        var op5 = peerB.CreateCommentAdd("sec1", "page1", "b1", "c1", "Looks good!", "u2", "Bob", @"CORP\bob", "pkB");

        int cA = 0, cB = 0;
        peerA.ApplyOperation(op2, true, ref cA);
        peerA.ApplyOperation(op3, true, ref cA);
        peerA.ApplyOperation(op4, true, ref cA);
        peerA.ApplyOperation(op5, true, ref cA);

        peerB.ApplyOperation(op1, true, ref cB);

        Assert.Equal(2, peerA.GetOrderedBlocks("page1").Count);
        Assert.Equal(2, peerB.GetOrderedBlocks("page1").Count);
        Assert.Equal("Status", peerA.GetDatabaseProperty("p1")!.Name);
        Assert.Equal("\"Done\"", peerA.GetDatabaseCell("row1", "p1")!.ValueJson);
        Assert.Single(peerA.GetComments("page1"));

        Assert.Contains(recordedRevisions, r => r.AuthorId == "u2" && r.AuthorName == "Bob" && r.AuthorDomainAccount == @"CORP\bob");
    }

    [Fact]
    public void WinNet11_TitleDiagnosticsOnlyIncludeLength()
    {
        Assert.Equal("titleLen=6", P2PCoordinator.TitleDiagnostic("secret"));
    }

    [Theory]
    [InlineData("a0")]
    [InlineData("")]
    [InlineData(null)]
    public void WinNet12_NeighborKeysAreAlwaysUsable(string? invalid)
    {
        var key = CrdtWorkspaceBridge.SafeSortKey(invalid);
        Assert.True(Ordering.FractionalIndex.IsValid(Ordering.FractionalIndex.Between(key, null)));
    }

    [Fact]
    public void WinNet13_RichRunsConvergeAcrossInsertAndDelete()
    {
        var source = new CrdtDocumentEngine("a");
        var dest = new CrdtDocumentEngine("b");
        var bold = new Marks(Bold: true, Link: "https://example.org");
        var rich = RichText.From(new TextSpan("link!", bold), new TextSpan("Alice", Mention: "target"));
        var ops = source.CreateTextInsert("s", "p", "b", 0, rich.PlainText, "a", "Alice", null,
            styles: RgaTextBuffer.Styles(rich));
        int caret = 0;
        foreach (var op in ops.Reverse()) dest.ApplyOperation(op, true, ref caret);
        Assert.Equal(rich, dest.GetBlockRichText("b"));
        foreach (var op in source.CreateTextDelete("s", "p", "b", 4, 1, "a", "Alice", null))
            dest.ApplyOperation(op, true, ref caret);
        Assert.Equal(RichText.From(new TextSpan("link", bold), new TextSpan("Alice", Mention: "target")), dest.GetBlockRichText("b"));
    }

    [Fact]
    public void WinNet14_InvalidDatabaseJsonNeverReachesStorage()
    {
        Assert.Equal("{}", CrdtWorkspaceBridge.SanitizePropsJson("[]", "view"));
        Assert.Equal("{}", CrdtWorkspaceBridge.SanitizePropsJson("{", "property"));
        Assert.Equal("null", CrdtWorkspaceBridge.SafeValue("["));
        Assert.Equal("[123]", CrdtWorkspaceBridge.SafeValue("[123]"));
    }

    [Fact]
    public void WinNet15_ConcurrentApprovalUsesCaseInsensitiveKeys()
    {
        var policy = new SharePolicy();
        Parallel.For(0, 1000, i => policy.ApprovedPeers[$"ABC{i}"] = ShareAccessLevel.Edit);
        Assert.Equal(1000, policy.ApprovedPeers.Count);
        Parallel.For(0, 1000, i => policy.ApprovedPeers.TryRemove($"abc{i}", out _));
        Assert.Empty(policy.ApprovedPeers);
    }

    [Fact]
    public void WinNet16_OrphansAreBoundedAndDrainByAnchor()
    {
        var engine = new CrdtDocumentEngine("test");
        var op = engine.CreateTextInsert("s", "p", "b", 0, "x", "a", "b", null).Single();
        var buffer = new RgaTextBuffer();
        for (int i = 5000; i >= 1; i--)
            buffer.QueuePending(op with { Id = new(i, "peer", i), AnchorOpId = new(i-1, "peer", i-1) });
        Assert.Equal(4096, buffer.PendingCount);
        int caret = 0;
        var first = new CrdtOpId(904, "peer", 904);
        buffer.ApplyInsert(first, null, 'x', ref caret);
        buffer.DrainPending(first, ref caret);
        Assert.Equal(0, buffer.PendingCount);
        Assert.Equal(4097, buffer.VisibleLength);
    }
}
