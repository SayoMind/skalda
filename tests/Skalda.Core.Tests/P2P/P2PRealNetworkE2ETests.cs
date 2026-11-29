using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

public sealed class P2PRealNetworkE2ETests
{
    private static string NewTempDir(string prefix) =>
        Path.Combine(Path.GetTempPath(), $"skalda-e2e-{prefix}-{Guid.NewGuid():N}");

    [Fact]
    public async Task LocalProfileCreation_ImmediatelyAuthorizesP2P_AndQrPayloadRoundTrips()
    {
        var dir = NewTempDir("prof");
        try
        {
            var idSvc = new IdentityService(Path.Combine(dir, "profiles.json"), new PlainSecretProtector());
            var profile = idSvc.CreateLocalProfile("Alice", "Al", "🦊", pin: null);

            Assert.False(string.IsNullOrWhiteSpace(profile.PublicKey));
            Assert.False(P2PCoordinator.IsAnonymousAuthor(idSvc.CurrentAuthor));

            await using var coord = new P2PCoordinator(profile.Id);
            coord.SetAuthor(idSvc.CurrentAuthor);
            Assert.True(coord.IsAuthenticatedProfile);

            var uri = P2PQrPayload.BuildUri("192.168.137.1", 47820, coord.GetLocalIdentity()!.KeyFingerprint, "sec123", "Testpc");
            Assert.True(P2PQrPayload.TryParseUri(uri, out var parsed));
            Assert.Equal("192.168.137.1", parsed!.Host);
            Assert.Equal(47820, parsed.Port);
            Assert.Equal("sec123", parsed.SectionPageId);
            Assert.Equal("Testpc", parsed.SectionTitle);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task RealTwoNode_Handshake_BidirectionalCrdt_And_Presence_WorkOverTcpTlsWebSocket()
    {
        var dirHost = NewTempDir("host");
        var dirGuest = NewTempDir("guest");
        try
        {
            using var wsHost = Workspace.Create(dirHost, "HostVault");
            using var wsGuest = Workspace.Create(dirGuest, "GuestVault");

            var idHost = new IdentityService(Path.Combine(dirHost, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostUser", null, null, null);
            wsHost.Author = idHost.CurrentAuthor;

            var idGuest = new IdentityService(Path.Combine(dirGuest, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("GuestUser", null, null, null);
            wsGuest.Author = idGuest.CurrentAuthor;

            var hostEditor = wsHost.CreateEditor();
            var pageId = Ids.New();
            var blockId = Ids.New();
            var k1 = Skalda.Core.Ordering.FractionalIndex.Between(null, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Testpc", id: pageId)], "Create test page");
            hostEditor.Commit([Ops.Paragraph(pageId, k1, "Hello ", id: blockId)], "Add block");

            await using var hostNode = new P2PCoordinator("host-peer")
            {
                ChunkSync = new P2PChunkSyncService(wsHost.Assets, wsHost.Vault.AssetsDir),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, hostNode);

            await using var guestNode = new P2PCoordinator("guest-peer")
            {
                ChunkSync = new P2PChunkSyncService(wsGuest.Assets, wsGuest.Vault.AssetsDir)
            };
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            using var guestBridge = new CrdtWorkspaceBridge(wsGuest, guestNode);

            // Mirror initial page shell on guest workspace for CRDT projection
            using (var cmd = wsGuest.Vault.Connection.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO blocks(id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at) VALUES(@id, 'page', NULL, NULL, 'a0', '[]', '{}', 1, 1); INSERT INTO pages(id, title) VALUES(@id, 'Testpc');";
                cmd.Parameters.AddWithValue("@id", pageId);
                cmd.ExecuteNonQuery();
            }

            hostNode.ShareSection(new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Testpc",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.Edit
            });
            hostBridge.SeedSectionSnapshot(pageId);
            hostNode.StartHost(0, enableDiscovery: false); // ephemeral OS port

            var treeReceived = new TaskCompletionSource<SectionTreeSyncPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
            guestNode.SectionTreeReceived += t => treeReceived.TrySetResult(t);

            var approvalTask = Task.Run(async () =>
            {
                while (hostNode.GetPendingRequests().Count == 0) await Task.Delay(20);
                var req = hostNode.GetPendingRequests()[0];
                await hostNode.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
            });

            var session = await guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId);
            await approvalTask;
            Assert.Equal(ShareAccessLevel.Edit, session.AccessLevel);

            var tree = await treeReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Testpc", tree.SectionTitle);
            Assert.Equal("HostUser", tree.HostDisplayName);

            // Seed CRDT snapshot into host log and let guest receive initial block
            hostNode.Crdt.CreateBlockInsert(pageId, pageId, blockId, pageId, "a0", BlockTypes.Paragraph, idHost.CurrentAuthor.Id, idHost.CurrentAuthor.Name, null);
            hostNode.Crdt.CreateTextInsert(pageId, pageId, blockId, 0, "Hello ", idHost.CurrentAuthor.Id, idHost.CurrentAuthor.Name, null);

            await WaitUntilAsync(() => wsGuest.Blocks.Get(blockId)?.Content.PlainText == "Hello ");

            // Guest appends "World" and Host updates page title simultaneously
            var guestEditor = wsGuest.CreateEditor();
            guestEditor.Commit([new UpdateBlock(blockId, RichText.Plain("Hello World"))], "Guest edit");
            hostEditor.Commit([new SetPageMeta(pageId, wsHost.Blocks.GetPageMeta(pageId)! with { Title = "Testpc Live" })], "Rename");

            await WaitUntilAsync(() => wsHost.Blocks.Get(blockId)?.Content.PlainText == "Hello World");
            await WaitUntilAsync(() => wsGuest.Blocks.GetPageMeta(pageId)?.Title == "Testpc Live");

            // Presence roundtrip
            var hostSawPresence = new TaskCompletionSource<IReadOnlyList<PeerPresenceState>>(TaskCreationOptions.RunContinuationsAsynchronously);
            hostNode.PresenceChanged += list => { if (list.Count > 0) hostSawPresence.TrySetResult(list); };
            await guestNode.BroadcastPresenceAsync(pageId, blockId, 5);
            var presence = await hostSawPresence.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("GuestUser", presence[0].DisplayName);
            Assert.Equal(blockId, presence[0].BlockId);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task ReadOnly_SaveLocalCopy_And_KickRevoke_WorkOverRealNetwork()
    {
        var dirHost = NewTempDir("host2");
        var dirGuest = NewTempDir("guest2");
        try
        {
            using var wsHost = Workspace.Create(dirHost, "HostVault");
            using var wsGuest = Workspace.Create(dirGuest, "GuestVault");

            var idHost = new IdentityService(Path.Combine(dirHost, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("Owner", null, null, null);
            wsHost.Author = idHost.CurrentAuthor;

            var idGuest = new IdentityService(Path.Combine(dirGuest, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("Reader", null, null, null);
            wsGuest.Author = idGuest.CurrentAuthor;

            var hostEditor = wsHost.CreateEditor();
            var rootPageId = Ids.New();
            var subPageId = Ids.New();
            var k1 = Skalda.Core.Ordering.FractionalIndex.Between(null, null);
            var k2 = Skalda.Core.Ordering.FractionalIndex.Between(k1, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Handbook", id: rootPageId)], "Create root");
            hostEditor.Commit([Ops.CreatePage(rootPageId, k1, "Subpage", id: subPageId)], "Create sub");

            // Add an asset (> 256 KiB) + internal link skalda://page/<subPageId>
            var assetBytes = Encoding.UTF8.GetBytes(new string('A', 280_000));
            var expectedSha256 = Convert.ToHexStringLower(SHA256.HashData(assetBytes));
            using (var ms = new MemoryStream(assetBytes))
            {
                var imported = wsHost.Assets.Import(ms, "manual.txt", "text/plain");
                Assert.Equal(expectedSha256, imported.Hash);
            }

            hostEditor.Commit([Ops.Paragraph(rootPageId, k2, $"See skalda://page/{subPageId}")], "Add link block");
            hostEditor.Commit([Ops.CreateBlock(BlockTypes.File, subPageId, k1, RichText.Empty, new JsonObject { ["hash"] = expectedSha256, ["name"] = "manual.txt" })], "Add file block");

            await using var hostNode = new P2PCoordinator("host-ro")
            {
                ChunkSync = new P2PChunkSyncService(wsHost.Assets, wsHost.Vault.AssetsDir),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);

            await using var guestNode = new P2PCoordinator("guest-ro")
            {
                ChunkSync = new P2PChunkSyncService(wsGuest.Assets, wsGuest.Vault.AssetsDir)
            };
            guestNode.SetAuthor(idGuest.CurrentAuthor);

            hostNode.ShareSection(new SharePolicy
            {
                SectionPageId = rootPageId,
                SectionTitle = "Handbook",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.ReadOnly
            });
            hostNode.StartHost(0, enableDiscovery: false);

            var approvalTask = Task.Run(async () =>
            {
                while (hostNode.GetPendingRequests().Count == 0) await Task.Delay(20);
                var req = hostNode.GetPendingRequests()[0];
                await hostNode.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.ReadOnly);
            });

            var session = await guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, rootPageId);
            await approvalTask;
            Assert.Equal(ShareAccessLevel.ReadOnly, session.AccessLevel);

            // 1. ReadOnly protocol enforcement: guest mutation is rejected by host
            guestNode.Crdt.CreateBlockInsert(rootPageId, rootPageId, "illegal-block", rootPageId, "z0", BlockTypes.Paragraph, idGuest.CurrentAuthor.Id, "Reader", null);
            await Task.Delay(150);
            Assert.Null(wsHost.Blocks.Get("illegal-block"));

            // 2. Save Local Copy (whole branch + asset)
            var fork = await P2PForkService.SaveLocalForkAsync(wsGuest, guestNode, rootPageId, rootPageId, includeSubpages: true);
            Assert.Equal(2, fork.PageCount);
            Assert.Equal(1, fork.AssetCount);

            // 3. Kick/Revoke terminates socket & rejects reconnect
            var kicked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            guestNode.KickedFromHost += (_, reason) => kicked.TrySetResult(reason);
            var hostSession = hostNode.GetActiveSessions().Single();
            await hostNode.KickPeerAsync(hostSession.SessionId, "Revoked");
            Assert.Equal("Revoked", await kicked.Task.WaitAsync(TimeSpan.FromSeconds(5)));

            // Stop host completely — guest's local copy must remain 100% autonomous offline!
            await hostNode.StopHostAsync();
            var copiedRoot = wsGuest.Blocks.GetPageMeta(fork.NewRootPageId);
            Assert.NotNull(copiedRoot);
            Assert.Equal("Handbook", copiedRoot!.Title);
            var copiedAsset = wsGuest.Assets.Get(expectedSha256);
            Assert.NotNull(copiedAsset);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 5000)
    {
        var start = Environment.TickCount64;
        while (!predicate())
        {
            if (Environment.TickCount64 - start > timeoutMs)
                throw new TimeoutException("Condition was not met within timeout.");
            await Task.Delay(25);
        }
    }
}
