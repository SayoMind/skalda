using Skalda.Core.Identity;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

public sealed class P2PAuthAndAccessControlTests
{
    private static AuthorInfo MakeSignedAuthor(string id, string name, string? domainAccount = null)
    {
        var seed = Ed25519.GenerateSeed();
        var pub = Convert.ToBase64String(Ed25519.GetPublicKey(seed));
        return new AuthorInfo(id, name, domainAccount, pub, msg => Ed25519.Sign(seed, msg));
    }

    [Fact]
    public void AnonymousUser_CannotStartHostOrShare()
    {
        var coord = new P2PCoordinator("anon-node");
        coord.SetAuthor(AuthorInfo.Anonymous);

        Assert.False(coord.IsAuthenticatedProfile);
        Assert.Throws<InvalidOperationException>(() => coord.StartHost(0, enableDiscovery: false));
        Assert.Throws<InvalidOperationException>(() => coord.ShareSection(new SharePolicy { SectionPageId = "p1", SectionTitle = "S1" }));
    }

    [Fact]
    public async Task MutualEd25519Auth_ManualApproval_ReadOnlyEnforced_AndKickRevokes()
    {
        await using var host = new P2PCoordinator("host-1");
        await using var client = new P2PCoordinator("client-1");

        var hostAuthor = MakeSignedAuthor("host-1", "Host User", @"CORP\host");
        var clientAuthor = MakeSignedAuthor("client-1", "Client User", @"CORP\client");
        host.SetAuthor(hostAuthor, ["Domain Users"]);
        client.SetAuthor(clientAuthor, ["Domain Users"]);

        host.ShareSection(new SharePolicy
        {
            SectionPageId = "sec-1",
            SectionTitle = "Engineering",
            AdmissionMode = ShareAdmissionMode.ManualApproval,
            DefaultAccess = ShareAccessLevel.ReadOnly
        });
        host.StartHost(0, enableDiscovery: false);

        var requestArrived = new TaskCompletionSource<PendingAccessRequest>();
        host.AccessRequested += req => requestArrived.TrySetResult(req);

        var connectTask = client.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-1");
        var pending = await requestArrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Client User", pending.Peer.DisplayName);
        Assert.Equal(@"CORP\client", pending.Peer.DomainAccount);

        await host.ResolvePendingRequestAsync(pending.RequestId, grant: true, ShareAccessLevel.ReadOnly);
        var session = await connectTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ShareAccessLevel.ReadOnly, session.AccessLevel);

        // ReadOnly peer tries to mutate host CRDT -> host rejects it
        var rogueOp = client.Crdt.CreateBlockInsert("sec-1", "sec-1", "rogue-blk", null, "a0", "paragraph", "client-1", "Client User", @"CORP\client");
        var activeSessions = host.GetActiveSessions();
        Assert.Single(activeSessions);
        await Task.Delay(150);
        Assert.Null(host.Crdt.GetBlock("rogue-blk"));

        // Kick revokes access immediately
        var kickedTcs = new TaskCompletionSource<string>();
        client.KickedFromHost += (_, reason) => kickedTcs.TrySetResult(reason);
        await host.KickPeerAsync(activeSessions[0].SessionId, "Access revoked");
        var kickReason = await kickedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Access revoked", kickReason);
        Assert.Empty(host.GetActiveSessions());
    }

    [Fact]
    public async Task AdDomainAndGroup_RequiresAttestation_AndAutoAdmitsAttestedPeer()
    {
        await using var host = new P2PCoordinator("host-ad");
        await using var unattestedClient = new P2PCoordinator("client-spoof");
        await using var attestedClient = new P2PCoordinator("client-ad");

        host.SetAuthor(MakeSignedAuthor("host-ad", "Owner", @"CORP\owner"), ["CORP\\Admins"]);
        unattestedClient.SetAuthor(MakeSignedAuthor("client-spoof", "Spoofer", @"CORP\member"), ["CORP\\Engineering"]);
        attestedClient.SetAuthor(MakeSignedAuthor("client-ad", "Member", @"CORP\member"), ["CORP\\Engineering", "CORP\\Domain Users"]);

        host.ShareSection(new SharePolicy
        {
            SectionPageId = "sec-ad",
            SectionTitle = "AD Shared",
            AdmissionMode = ShareAdmissionMode.AdDomainOrGroup,
            DefaultAccess = ShareAccessLevel.Edit,
            AllowedDomain = "CORP",
            AllowedGroup = "CORP\\Engineering"
        });
        host.StartHost(0, enableDiscovery: false);

        // 1. Without cryptographic domain attestation, self-asserted DomainAccount/Groups MUST fall back to ManualApproval (BUG-02)
        var pendingTcs = new TaskCompletionSource<PendingAccessRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.AccessRequested += req => pendingTcs.TrySetResult(req);

        var spoofConnect = unattestedClient.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-ad");
        var pending = await pendingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Spoofer", pending.Peer.DisplayName);
        await host.ResolvePendingRequestAsync(pending.RequestId, grant: false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => spoofConnect.WaitAsync(TimeSpan.FromSeconds(5)));

        // 2. With a cryptographic DomainAttestationVerifier approving the peer's verified fingerprint, AD auto-admits
        var trustedFp = attestedClient.GetLocalIdentity()!.KeyFingerprint;
        host.DomainAttestationVerifier = peer => string.Equals(peer.KeyFingerprint, trustedFp, StringComparison.OrdinalIgnoreCase);

        var session = await attestedClient.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-ad").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ShareAccessLevel.Edit, session.AccessLevel);
    }

    [Fact]
    public async Task GuestCrdt_CrossPagePrivateMutation_And_UnsharedAssetExfiltration_AreBlocked()
    {
        var dirHost = Path.Combine(Path.GetTempPath(), "skalda-sec-host-" + Guid.NewGuid().ToString("N"));
        var dirGuest = Path.Combine(Path.GetTempPath(), "skalda-sec-guest-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var wsHost = Workspace.Create(dirHost, "HostSec");
            using var wsGuest = Workspace.Create(dirGuest, "GuestSec");
            var hostAuthor = MakeSignedAuthor("host-sec", "Host");
            var guestAuthor = MakeSignedAuthor("guest-sec", "Guest");
            wsHost.Author = hostAuthor;
            wsGuest.Author = guestAuthor;

            var ed = wsHost.CreateEditor();
            var sharedPageId = Ids.New();
            var privatePageId = Ids.New();
            var privateBlockId = Ids.New();
            var k1 = Skalda.Core.Ordering.FractionalIndex.Between(null, null);
            var k2 = Skalda.Core.Ordering.FractionalIndex.Between(k1, null);
            ed.Commit([
                Skalda.Core.Editing.Ops.CreatePage(null, k1, "Shared", id: sharedPageId),
                Skalda.Core.Editing.Ops.CreatePage(null, k2, "Private", id: privatePageId),
                Skalda.Core.Editing.Ops.Paragraph(privatePageId, k1, "Secret text", id: privateBlockId)
            ], "Setup");

            // Private asset only referenced on private page
            using var secretStream = new MemoryStream("super-secret-bytes"u8.ToArray());
            var secretAsset = wsHost.Assets.Import(secretStream, "secret.txt", "text/plain");
            ed.Commit([new Skalda.Core.Editing.SetPageMeta(privatePageId, wsHost.Blocks.GetPageMeta(privatePageId)! with { Cover = secretAsset.Reference })], "Private cover");

            await using var host = new P2PCoordinator("host-sec")
            {
                ChunkSync = new P2PChunkSyncService(wsHost.Assets, wsHost.Vault.AssetsDir),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            host.LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId, includeSubpages: false);
            host.SetAuthor(hostAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, host);

            await using var guest = new P2PCoordinator("guest-sec")
            {
                ChunkSync = new P2PChunkSyncService(wsGuest.Assets, wsGuest.Vault.AssetsDir)
            };
            guest.SetAuthor(guestAuthor);

            var policy = new SharePolicy
            {
                SectionPageId = sharedPageId,
                SectionTitle = "Shared",
                DefaultAccess = ShareAccessLevel.Edit,
                IncludeSubpages = false
            };
            policy.ApprovedPeers[guest.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            host.ShareSection(policy);
            host.StartHost(0, enableDiscovery: false);

            await guest.ConnectToPeerAsync("127.0.0.1", host.BoundPort, sharedPageId);

            // 1. Guest attempts to delete a block belonging to host's private page (spoofing SectionPageId = sharedPageId)
            guest.Crdt.CreateBlockDelete(sharedPageId, sharedPageId, privateBlockId, "spoofed-author", "Admin", null);
            // 2. Guest attempts to create a subpage when IncludeSubpages = false
            guest.Crdt.CreateBlockInsert(sharedPageId, sharedPageId, "illegal-subpage", sharedPageId, "a1", Skalda.Core.Model.BlockTypes.Page, "spoofed-author", "Admin", null);
            await Task.Delay(200);

            Assert.NotNull(wsHost.Blocks.Get(privateBlockId));
            Assert.False(wsHost.Blocks.Get(privateBlockId)!.IsDeleted);
            Assert.Null(wsHost.Blocks.Get("illegal-subpage"));

            // 3. Guest attempts to exfiltrate private asset hash via ChunkManifestRequest / ChunkDataRequest (BUG-04)
            var downloaded = await guest.DownloadAssetFromSectionAsync(sharedPageId, secretAsset.Hash);
            Assert.False(downloaded);
            Assert.Null(wsGuest.Assets.Get(secretAsset.Hash));
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task ChunkSync_RejectsManifestExceedingMaxSizeOrChunkCount()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-dos-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var ws = Workspace.Create(dir, "DosVault");
            var sync = new P2PChunkSyncService(ws.Assets, ws.Vault.AssetsDir);
            var fakeHash = new string('a', 64);

            // Excessive declared TotalSize (> MaxAssetBytes) must fail before downloading any chunks (BUG-05)
            var hugeManifest = new Skalda.Core.Assets.AssetChunkManifest(1, fakeHash, P2PChunkSyncService.MaxAssetBytes + 1, 65536, null, 0, [fakeHash]);
            await Assert.ThrowsAsync<InvalidDataException>(() => sync.SyncAssetAsync(
                fakeHash,
                (_, _) => Task.FromResult(new ChunkManifestResponsePayload(fakeHash, true, hugeManifest, "bin", "application/octet-stream", "bomb.bin")),
                (_, _) => throw new InvalidOperationException("Must not request chunks for oversized manifest!")));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CrdtLww_BlockInsertDoesNotClobberNewerMoveOrTypeChange()
    {
        // BUG-22: independent MoveClock / TypeClock / InsertClock must converge commutatively
        var engine = new Skalda.Core.P2P.Crdt.CrdtDocumentEngine("peer-local");
        var caret = 0;

        var moveOp = new Skalda.Core.P2P.Crdt.CrdtOperation(
            new Skalda.Core.P2P.Crdt.CrdtOpId(5, "peer-a", 1),
            Skalda.Core.P2P.Crdt.CrdtOpKind.BlockMove, "sec", "sec", "blk1", "peer-a", "A", null, null, 2000)
        {
            ParentId = "new-parent",
            SortKey = "z9"
        };
        var typeOp = new Skalda.Core.P2P.Crdt.CrdtOperation(
            new Skalda.Core.P2P.Crdt.CrdtOpId(5, "peer-a", 2),
            Skalda.Core.P2P.Crdt.CrdtOpKind.BlockTypeChange, "sec", "sec", "blk1", "peer-a", "A", null, null, 2000)
        {
            BlockType = Skalda.Core.Model.BlockTypes.Heading1
        };
        var olderPropsInsert = new Skalda.Core.P2P.Crdt.CrdtOperation(
            new Skalda.Core.P2P.Crdt.CrdtOpId(4, "peer-b", 1),
            Skalda.Core.P2P.Crdt.CrdtOpKind.BlockInsert, "sec", "sec", "blk1", "peer-b", "B", null, null, 1500)
        {
            ParentId = "old-parent",
            SortKey = "a0",
            BlockType = Skalda.Core.Model.BlockTypes.Todo,
            PropsJson = "{\"checked\":true}"
        };

        engine.ApplyOperation(moveOp, isRemote: true, ref caret);
        engine.ApplyOperation(typeOp, isRemote: true, ref caret);
        engine.ApplyOperation(olderPropsInsert, isRemote: true, ref caret);

        var blk = engine.GetBlock("blk1")!;
        Assert.Equal("new-parent", blk.ParentId);
        Assert.Equal("z9", blk.SortKey);
        Assert.Equal(Skalda.Core.Model.BlockTypes.Heading1, blk.BlockType);
        Assert.Equal("{\"checked\":true}", blk.PropsJson);
    }

    [Fact]
    public async Task RelayedPresence_PreservesGuestIdentity_AndPrivatePagePresenceIsNotBroadcast()
    {
        await using var host = new P2PCoordinator("host-p") { DeviceName = "HostBox" };
        await using var guestA = new P2PCoordinator("guest-a") { DeviceName = "PhoneA" };
        await using var guestB = new P2PCoordinator("guest-b") { DeviceName = "PhoneB" };

        host.SetAuthor(MakeSignedAuthor("host-p", "HostOwner"));
        guestA.SetAuthor(MakeSignedAuthor("guest-a", "Alice"));
        guestB.SetAuthor(MakeSignedAuthor("guest-b", "Bob"));

        var policy = new SharePolicy { SectionPageId = "sec-p", SectionTitle = "Shared", DefaultAccess = ShareAccessLevel.Edit };
        policy.ApprovedPeers[guestA.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
        policy.ApprovedPeers[guestB.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.ReadOnly;
        host.ShareSection(policy);
        host.StartHost(0, enableDiscovery: false);

        await guestA.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-p");
        await guestB.ConnectToPeerAsync("127.0.0.1", host.BoundPort, "sec-p");

        // 1. Private page presence must NEVER be broadcast (BUG-24)
        await guestA.BroadcastPresenceAsync("private-unshared-page", "secret-blk", 0);
        await Task.Delay(120);
        Assert.Empty(host.GetPresenceForPage("private-unshared-page"));

        // 2. Relayed presence from Guest A -> Host -> Guest B must preserve Alice's PeerId/DisplayName/Edit (BUG-23)
        var sawAliceTcs = new TaskCompletionSource<PeerPresenceState>(TaskCreationOptions.RunContinuationsAsynchronously);
        guestB.PresenceChanged += list =>
        {
            var alice = list.FirstOrDefault(p => p.PeerId == "guest-a" && p.BlockId == "blk-shared");
            if (alice is not null) sawAliceTcs.TrySetResult(alice);
        };
        await guestA.BroadcastPresenceAsync("sec-p", "blk-shared", 3);
        var relayed = await sawAliceTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Alice", relayed.DisplayName);
        Assert.Equal(ShareAccessLevel.Edit, relayed.AccessLevel);
    }
}
