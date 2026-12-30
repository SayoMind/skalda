using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Skalda.Core.Assets;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;
using Skalda.Core.P2P.Crdt;

namespace Skalda.Core.Tests.P2P;

/// <summary>
/// Cross-platform wire-protocol parity tests verifying 100% compatibility between Skalda Windows and Skalda Android
/// (port 47820, mDNS TXT dev/titles/sec records, bilateral ShareInvite/ShareInviteAck with 16- and 64-char Ed25519
/// fingerprints, Android chunkHashes ↔ Windows chunks AssetChunkManifest parity, empty SectionPageId auto-resolution,
/// VPN interface filtering, bidirectional CRDT, Presence with device name, and Fork local copy).
/// </summary>
public sealed class CrossPlatformP2PParityTests
{
    private static string NewTempDir(string prefix) =>
        Path.Combine(Path.GetTempPath(), $"skalda-xplat-{prefix}-{Guid.NewGuid():N}");

    [Fact]
    public void AndroidWireContract_ShareInviteAndAccessMessages_SerializeIdentically()
    {
        // Exact JSON emitted by Skalda Android kotlinx.serialization P2PProtocol.kt
        const string androidShareInviteJson = """
            {
              "type": 60,
              "corr": "c1",
              "payload": "{\"inviteId\":\"inv42\",\"sectionPageId\":\"pg1\",\"sectionTitle\":\"Roadmap\",\"hostIp\":\"192.168.1.50\",\"hostPort\":47820,\"hostDisplayName\":\"Alex\",\"hostDeviceName\":\"Galaxy S25\",\"accessLevel\":1}"
            }
            """;

        var msg = JsonSerializer.Deserialize<P2PMessage>(androidShareInviteJson, P2PMessage.JsonOptions);
        Assert.NotNull(msg);
        Assert.Equal(P2PMessageType.ShareInvite, msg!.Type);
        Assert.Equal("c1", msg.CorrelationId);

        var payload = msg.Deserialize<ShareInvitePayload>();
        Assert.NotNull(payload);
        Assert.Equal("inv42", payload!.InviteId);
        Assert.Equal("pg1", payload.SectionPageId);
        Assert.Equal("Roadmap", payload.SectionTitle);
        Assert.Equal("192.168.1.50", payload.HostIp);
        Assert.Equal(47820, payload.HostPort);
        Assert.Equal("Alex", payload.HostDisplayName);
        Assert.Equal("Galaxy S25", payload.HostDeviceName);
        Assert.Equal(ShareAccessLevel.Edit, payload.AccessLevel);

        // Round-trip ShareInviteAck (type 61)
        var ackMsg = P2PMessage.Create(P2PMessageType.ShareInviteAck, new ShareInviteAckPayload("inv42", true), "c1");
        var ackJson = JsonSerializer.Serialize(ackMsg, P2PMessage.JsonOptions);
        Assert.Contains("\"type\":61", ackJson);
        Assert.Contains("\"inviteId\":\"inv42\"", ackMsg.PayloadJson);
        Assert.Contains("\"received\":true", ackMsg.PayloadJson);
        var ackBack = JsonSerializer.Deserialize<P2PMessage>(ackJson, P2PMessage.JsonOptions)!.Deserialize<ShareInviteAckPayload>();
        Assert.NotNull(ackBack);
        Assert.Equal("inv42", ackBack!.InviteId);
        Assert.True(ackBack.Received);
    }

    [Fact]
    public async Task AndroidWireContract_ChunkManifest_ChunkHashesAndWindowsChunks_InteroperateBothWays()
    {
        var dir = NewTempDir("manifest-parity");
        try
        {
            using var ws = Workspace.Create(dir, "ManifestParityVault");

            // Simulate 3 chunks of 64 KB + tail (140,000 bytes total) as sent by Skalda Android AssetStore.kt
            var rawBytes = new byte[140_000];
            Random.Shared.NextBytes(rawBytes);
            var fullHash = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
            const int androidChunkSize = 64 * 1024;
            var h0 = Convert.ToHexStringLower(SHA256.HashData(rawBytes.AsSpan(0, androidChunkSize)));
            var h1 = Convert.ToHexStringLower(SHA256.HashData(rawBytes.AsSpan(androidChunkSize, androidChunkSize)));
            var h2 = Convert.ToHexStringLower(SHA256.HashData(rawBytes.AsSpan(androidChunkSize * 2)));

            var androidManifestPayloadJson = $$"""
                {
                  "assetHash": "{{fullHash}}",
                  "found": true,
                  "manifest": {
                    "assetHash": "{{fullHash}}",
                    "chunkSize": {{androidChunkSize}},
                    "totalSize": {{rawBytes.Length}},
                    "chunkHashes": ["{{h0}}", "{{h1}}", "{{h2}}"]
                  },
                  "ext": "jpg",
                  "mime": "image/jpeg",
                  "originalName": "cover.jpg"
                }
                """;

            var parsedResp = JsonSerializer.Deserialize<ChunkManifestResponsePayload>(androidManifestPayloadJson, P2PMessage.JsonOptions);
            Assert.NotNull(parsedResp);
            Assert.True(parsedResp!.Found);
            Assert.NotNull(parsedResp.Manifest);
            Assert.Equal(3, parsedResp.Manifest!.Chunks.Count);
            Assert.Equal(androidChunkSize, parsedResp.Manifest.Chunks[0].Length);
            Assert.Equal(androidChunkSize, parsedResp.Manifest.Chunks[1].Length);
            Assert.Equal(rawBytes.Length - 2 * androidChunkSize, parsedResp.Manifest.Chunks[2].Length);
            Assert.Equal([h0, h1, h2], parsedResp.Manifest.ChunkHashes);

            // Download Android-format chunks into Windows AssetStore and verify SHA-256
            var sync = new P2PChunkSyncService(ws.Assets, ws.Vault.AssetsDir);
            var imported = await sync.SyncAssetAsync(
                fullHash,
                (_, _) => Task.FromResult(parsedResp),
                (req, _) =>
                {
                    var offset = req.ChunkIndex * androidChunkSize;
                    var len = Math.Min(androidChunkSize, rawBytes.Length - offset);
                    var slice = rawBytes.AsSpan(offset, len).ToArray();
                    var sha = Convert.ToHexStringLower(SHA256.HashData(slice));
                    return Task.FromResult(new ChunkDataResponsePayload(fullHash, req.ChunkIndex, true, Convert.ToBase64String(slice), sha));
                });

            Assert.NotNull(imported);
            Assert.Equal(fullHash, imported!.Hash);
            Assert.True(File.Exists(ws.Assets.GetPath(imported)));

            // Reverse direction: Windows serves ChunkManifestResponsePayload -> must emit "chunkHashes" for Android kotlinx.serialization!
            var winManifestResp = sync.HandleManifestRequest(new ChunkManifestRequestPayload(fullHash));
            Assert.True(winManifestResp.Found);
            var winWireJson = JsonSerializer.Serialize(winManifestResp, P2PMessage.JsonOptions);
            Assert.Contains("\"chunkHashes\":", winWireJson);
            Assert.Contains($"\"{fullHash}\"", winWireJson);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task IncomingAndroidFormatInvitation_With64CharFingerprint_DeliversToWindowsAndConnects()
    {
        var dirPc = NewTempDir("pc-in");
        var dirAndroid = NewTempDir("android-out");
        try
        {
            using var wsPc = Workspace.Create(dirPc, "PcVault");
            using var wsAndroid = Workspace.Create(dirAndroid, "AndroidVault");

            var idPc = new IdentityService(Path.Combine(dirPc, "profiles.json"), new PlainSecretProtector());
            idPc.CreateLocalProfile("WindowsOwner", null, null, null);
            wsPc.Author = idPc.CurrentAuthor;

            var idAndroid = new IdentityService(Path.Combine(dirAndroid, "profiles.json"), new PlainSecretProtector());
            idAndroid.CreateLocalProfile("SayoPhone", null, null, null);
            wsAndroid.Author = idAndroid.CurrentAuthor;

            var androidEditor = wsAndroid.CreateEditor();
            var sharedPageId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            androidEditor.Commit([Ops.CreatePage(null, k1, "Field Notes", id: sharedPageId)], "Create phone page");
            androidEditor.Commit([Ops.Paragraph(sharedPageId, k1, "Captured from Android")], "Phone text");

            await using var pcNode = new P2PCoordinator("pc-host") { DeviceName = "Desktop-Win11" };
            pcNode.SetAuthor(idPc.CurrentAuthor);
            using var pcBridge = new CrdtWorkspaceBridge(wsPc, pcNode);
            pcNode.StartHost(0, enableDiscovery: false);

            await using var androidNode = new P2PCoordinator("android-host")
            {
                DeviceName = "Samsung SM-S938B",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsAndroid, secId)
            };
            androidNode.SetAuthor(idAndroid.CurrentAuthor);
            using var androidBridge = new CrdtWorkspaceBridge(wsAndroid, androidNode);
            androidNode.StartHost(0, enableDiscovery: false);

            var policy = new SharePolicy
            {
                SectionPageId = sharedPageId,
                SectionTitle = "Field Notes",
                DefaultAccess = ShareAccessLevel.Edit
            };
            androidNode.ShareSection(policy);

            var inviteReceivedTcs = new TaskCompletionSource<IncomingShareInvite>(TaskCreationOptions.RunContinuationsAsynchronously);
            pcNode.ShareInviteReceived += inv => inviteReceivedTcs.TrySetResult(inv);

            // Simulate Android connecting to Windows with a 64-char SHA-256 fingerprint and raw Android ShareInvite JSON
            var androidPubBytes = Convert.FromBase64String(idAndroid.CurrentAuthor.PublicKey!);
            var full64Fp = Convert.ToHexStringLower(SHA256.HashData(androidPubBytes));
            var androidWireIdentity = new PeerIdentity(
                idAndroid.CurrentAuthor.Id,
                "SayoPhone",
                null,
                [],
                idAndroid.CurrentAuthor.PublicKey!,
                full64Fp,
                "127.0.0.1",
                androidNode.BoundPort);

            var declined = false;
            pcNode.ShareInviteDeclined += _ => declined = true;
            var disconnected = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (var rawConn = await P2PPeerClient.ConnectAsync("127.0.0.1", pcNode.BoundPort, androidWireIdentity, idAndroid.CurrentAuthor.Sign!))
            {
                rawConn.Disconnected += (_, reason) => disconnected.TrySetResult(reason);
                await rawConn.SendAsync(P2PMessage.Create(P2PMessageType.ShareInviteAck,
                    new ShareInviteAckPayload("unknown", Accepted: false), "unrelated"));
                // Pre-approve Windows PC's verified 16-char wire fingerprint on Android host
                policy.ApprovedPeers[rawConn.RemotePeer.KeyFingerprint] = ShareAccessLevel.Edit;

                var androidInvitePayload = $$"""
                    {"inviteId":"android_inv_01","sectionPageId":"{{sharedPageId}}","sectionTitle":"Field Notes","hostIp":"127.0.0.1","hostPort":{{androidNode.BoundPort}},"hostDisplayName":"SayoPhone","hostDeviceName":"Samsung SM-S938B","accessLevel":1}
                    """;
                var rawInviteMsg = new P2PMessage(P2PMessageType.ShareInvite, "corr_android_1", androidInvitePayload);
                var ack = await rawConn.RequestAsync(rawInviteMsg, TimeSpan.FromSeconds(5));
                Assert.Equal(P2PMessageType.ShareInviteAck, ack.Type);
                var ackPayload = ack.Deserialize<ShareInviteAckPayload>();
                Assert.NotNull(ackPayload);
                Assert.True(ackPayload!.Received);
            }

            Assert.False(declined);
            Assert.Equal("Normal closure", await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(2)));
            var incoming = await inviteReceivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("android_inv_01", incoming.InviteId);
            Assert.Equal("SayoPhone", incoming.FromPeer.DisplayName);
            Assert.Equal("Samsung SM-S938B", incoming.HostDeviceName);
            Assert.Equal("Field Notes", incoming.SectionTitle);
            Assert.Equal(16, incoming.FromPeer.KeyFingerprint.Length); // normalized to canonical 16-char wire fingerprint

            // Windows user clicks "Accept" -> connects back to Android and receives page + block text
            var acceptedSession = await pcNode.AcceptShareInviteAsync(incoming.InviteId);
            Assert.Equal(sharedPageId, acceptedSession.SectionPageId);
            Assert.Empty(pcNode.GetIncomingInvites());

            var deadline = Environment.TickCount64 + 5000;
            while (wsPc.Blocks.GetPageMeta(sharedPageId)?.Title != "Field Notes" && Environment.TickCount64 < deadline)
                await Task.Delay(25);
            Assert.Equal("Field Notes", wsPc.Blocks.GetPageMeta(sharedPageId)?.Title);
        }
        finally
        {
            if (Directory.Exists(dirPc)) Directory.Delete(dirPc, true);
            if (Directory.Exists(dirAndroid)) Directory.Delete(dirAndroid, true);
        }
    }

    [Fact]
    public void MdnsPacket_IncludesDeviceNameAndSectionTitles_AndDetectsPtrQueries()
    {
        var id = new PeerIdentity("peer-android-1", "Sayo", null, [], "AAAA", "fp-1234", "192.168.1.88", 47820);
        var pkt = MdnsPeerDiscovery.BuildAnnouncementPacket(
            id,
            IPAddress.Parse("192.168.1.88"),
            47820,
            ["sec-1", "sec-2"],
            ["Project Plan", "Meeting Notes"],
            "Galaxy S25");

        var parsed = MdnsPeerDiscovery.TryParseAnnouncement(pkt, IPAddress.Parse("192.168.1.99"));
        Assert.NotNull(parsed);
        Assert.Equal("peer-android-1", parsed!.PeerId);
        Assert.Equal("Sayo", parsed.DisplayName);
        Assert.Equal("192.168.1.88", parsed.Host);
        Assert.Equal(47820, parsed.Port);
        Assert.Equal("fp-1234", parsed.KeyFingerprint);
        Assert.Equal("Galaxy S25", parsed.DeviceName);
        Assert.Equal(["sec-1", "sec-2"], parsed.SharedSectionIds);
        Assert.Equal(["Project Plan", "Meeting Notes"], parsed.SharedSectionTitles);

        var query = MdnsPeerDiscovery.BuildPtrQueryPacket(MdnsPeerDiscovery.ServiceType);
        Assert.True(MdnsPeerDiscovery.IsPtrQueryForSkalda(query));
        Assert.False(MdnsPeerDiscovery.IsPtrQueryForSkalda(pkt));
    }

    [Fact]
    public void VpnInterfaceFilter_DetectsTunnelsAndPreservesLanAdapters()
    {
        Assert.True(P2PNetworkInterfaceHelper.IsVpnInterface("tun0", "WireGuard Tunnel"));
        Assert.True(P2PNetworkInterfaceHelper.IsVpnInterface("wg0", "wg-quick"));
        Assert.True(P2PNetworkInterfaceHelper.IsVpnInterface("tap0", "TAP-Windows Adapter V9"));
        Assert.True(P2PNetworkInterfaceHelper.IsVpnInterface("Ethernet 3", "OpenVPN Data Channel Offload"));
        Assert.True(P2PNetworkInterfaceHelper.IsVpnInterface("Tailscale", "Tailscale Tunnel"));

        Assert.False(P2PNetworkInterfaceHelper.IsVpnInterface("Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz"));
        Assert.False(P2PNetworkInterfaceHelper.IsVpnInterface("Ethernet", "Realtek PCIe GbE Family Controller"));
    }

    [Fact]
    public async Task TwoClickInviteAndEmptySectionIdConnect_WorkEndToEndWithCrdtPresenceAndFork()
    {
        var dirPc = NewTempDir("pc");
        var dirPhone = NewTempDir("phone");
        try
        {
            using var wsPc = Workspace.Create(dirPc, "PcVault");
            using var wsPhone = Workspace.Create(dirPhone, "PhoneVault");

            var idPc = new IdentityService(Path.Combine(dirPc, "profiles.json"), new PlainSecretProtector());
            idPc.CreateLocalProfile("DesktopUser", null, null, null);
            wsPc.Author = idPc.CurrentAuthor;

            var idPhone = new IdentityService(Path.Combine(dirPhone, "profiles.json"), new PlainSecretProtector());
            idPhone.CreateLocalProfile("PhoneUser", null, null, null);
            wsPhone.Author = idPhone.CurrentAuthor;

            var pcEditor = wsPc.CreateEditor();
            var pageId = Ids.New();
            var blockId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            pcEditor.Commit([Ops.CreatePage(null, k1, "Shared Sprint", id: pageId)], "Create page");
            pcEditor.Commit([Ops.Paragraph(pageId, k1, "Initial line", id: blockId)], "Add block");

            await using var pcNode = new P2PCoordinator("pc-peer")
            {
                DeviceName = "Windows-PC",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsPc, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsPc, pid, sub)
            };
            pcNode.SetAuthor(idPc.CurrentAuthor);
            using var pcBridge = new CrdtWorkspaceBridge(wsPc, pcNode);

            await using var phoneNode = new P2PCoordinator("phone-peer")
            {
                DeviceName = "Android-Phone",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsPhone, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsPhone, pid, sub)
            };
            phoneNode.SetAuthor(idPhone.CurrentAuthor);
            using var phoneBridge = new CrdtWorkspaceBridge(wsPhone, phoneNode);

            pcNode.StartHost(0, enableDiscovery: false);
            phoneNode.StartHost(0, enableDiscovery: false);

            var inviteTcs = new TaskCompletionSource<IncomingShareInvite>(TaskCreationOptions.RunContinuationsAsynchronously);
            phoneNode.ShareInviteReceived += inv => inviteTcs.TrySetResult(inv);

            // 1. PC sends 1-click ShareInvite to Phone (no manual IP/Section ID on Phone!)
            await pcNode.SendShareInviteToPeerAsync(
                "127.0.0.1",
                phoneNode.BoundPort,
                pageId,
                "Shared Sprint",
                ShareAccessLevel.Edit,
                localHostIpOverride: "127.0.0.1");

            var invite = await inviteTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(pageId, invite.SectionPageId);
            Assert.Equal("Shared Sprint", invite.SectionTitle);
            Assert.Equal("Windows-PC", invite.HostDeviceName);
            Assert.Equal(ShareAccessLevel.Edit, invite.AccessLevel);

            var treeTcs = new TaskCompletionSource<SectionTreeSyncPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
            phoneNode.SectionTreeReceived += t => treeTcs.TrySetResult(t);

            // 2. Phone accepts invite in 1 click (pre-approved by verified Ed25519 fingerprint)
            var session = await phoneNode.AcceptShareInviteAsync(invite.InviteId);
            Assert.Equal(pageId, session.SectionPageId);
            Assert.Equal(ShareAccessLevel.Edit, session.AccessLevel);

            var tree = await treeTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(pageId, tree.SectionPageId);

            // 3. Presence broadcast PC -> Phone
            var presenceTcs = new TaskCompletionSource<IReadOnlyList<PeerPresenceState>>(TaskCreationOptions.RunContinuationsAsynchronously);
            phoneNode.PresenceChanged += list =>
            {
                if (list.Any(p => p.DisplayName == "DesktopUser" && p.BlockId == blockId))
                    presenceTcs.TrySetResult(list);
            };
            await pcNode.BroadcastPresenceAsync(pageId, blockId, 5);
            var presence = await presenceTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains(presence, p => p.DisplayName == "DesktopUser" && p.BlockId == blockId && p.DeviceName == "Windows-PC");

            // 4. Fork / Save local copy
            var forkResult = await P2PForkService.SaveLocalForkAsync(wsPhone, phoneNode, pageId, pageId, includeSubpages: true);
            Assert.False(string.IsNullOrEmpty(forkResult.NewRootPageId));
            Assert.Equal("Shared Sprint", wsPhone.Blocks.GetTitle(forkResult.NewRootPageId));

            // 5. Connect with EMPTY sectionPageId (no manual Section Page ID needed!)
            await phoneNode.DisconnectFromSectionAsync(pageId);
            var autoResolvedSession = await phoneNode.ConnectToPeerAsync("127.0.0.1", pcNode.BoundPort, "");
            Assert.Equal(pageId, autoResolvedSession.SectionPageId);
        }
        finally
        {
            if (Directory.Exists(dirPc)) Directory.Delete(dirPc, true);
            if (Directory.Exists(dirPhone)) Directory.Delete(dirPhone, true);
        }
    }

    [Fact]
    public void CrdtLwwConvergence_PageMetaAndDeleteNeverResurrectStaleOps()
    {
        var dir = NewTempDir("crdt-lww");
        try
        {
            using var ws = Workspace.Create(dir, "LwwVault");
            var crdt = new CrdtDocumentEngine("peer-local");
            var pageId = Ids.New();
            var blockId = Ids.New();

            var newerMeta = new CrdtOperation(
                new CrdtOpId(10, "peer-b", 1),
                CrdtOpKind.PageMetaUpdate, pageId, pageId, pageId,
                "peer-b", "Bob", null, null, 2000)
            {
                MetaKey = "title",
                MetaValue = "Newer Title"
            };
            var staleMeta = new CrdtOperation(
                new CrdtOpId(5, "peer-a", 1),
                CrdtOpKind.PageMetaUpdate, pageId, pageId, pageId,
                "peer-a", "Alice", null, null, 1000)
            {
                MetaKey = "title",
                MetaValue = "Stale Title"
            };

            var caret = 0;
            Assert.True(crdt.ApplyOperation(newerMeta, isRemote: true, ref caret));
            Assert.True(crdt.ApplyOperation(staleMeta, isRemote: true, ref caret));
            Assert.Equal("Newer Title", crdt.GetPageMeta(pageId, "title")?.Value);

            var delOp = new CrdtOperation(
                new CrdtOpId(20, "peer-b", 2),
                CrdtOpKind.BlockDelete, pageId, pageId, blockId,
                "peer-b", "Bob", null, null, 2500);
            var staleInsert = new CrdtOperation(
                new CrdtOpId(12, "peer-a", 2),
                CrdtOpKind.BlockInsert, pageId, pageId, blockId,
                "peer-a", "Alice", null, null, 1500)
            {
                ParentId = pageId,
                SortKey = "a0",
                BlockType = BlockTypes.Paragraph,
                PropsJson = "{}"
            };

            Assert.True(crdt.ApplyOperation(delOp, isRemote: true, ref caret));
            Assert.True(crdt.ApplyOperation(staleInsert, isRemote: true, ref caret));
            Assert.True(crdt.GetBlock(blockId)?.IsDeleted);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task SectionScopeAuthorization_EnforcesIncludeSubpagesAndRejectsForeignForkRequests()
    {
        var dirHost = NewTempDir("scope-host");
        var dirGuest = NewTempDir("scope-guest");
        try
        {
            using var wsHost = Workspace.Create(dirHost, "HostScope");
            using var wsGuest = Workspace.Create(dirGuest, "GuestScope");

            var idHost = new IdentityService(Path.Combine(dirHost, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostUser", null, null, null);
            wsHost.Author = idHost.CurrentAuthor;

            var idGuest = new IdentityService(Path.Combine(dirGuest, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("GuestUser", null, null, null);
            wsGuest.Author = idGuest.CurrentAuthor;

            var ed = wsHost.CreateEditor();
            var sharedId = Ids.New();
            var childId = Ids.New();
            var privateId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            var k2 = FractionalIndex.Between(k1, null);
            ed.Commit([
                Ops.CreatePage(null, k1, "Shared Only", id: sharedId),
                Ops.CreatePage(sharedId, k1, "Hidden Child", id: childId),
                Ops.CreatePage(null, k2, "Private Page", id: privateId)
            ], "Create hierarchy");

            // BuildSectionTree(includeSubpages: false) excludes child subpages
            var singlePageTree = P2PForkService.BuildSectionTree(wsHost, sharedId, includeSubpages: false);
            Assert.Single(singlePageTree);
            Assert.Equal(sharedId, singlePageTree[0].PageId);

            await using var hostNode = new P2PCoordinator("host-scope")
            {
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            hostNode.LocalSectionTreeProvider = secId =>
            {
                var inc = hostNode.GetSharedSections().FirstOrDefault(s => s.SectionPageId == secId)?.IncludeSubpages ?? true;
                return P2PForkService.BuildSectionTree(wsHost, secId, inc);
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            hostNode.StartHost(0, enableDiscovery: false);

            await using var guestNode = new P2PCoordinator("guest-scope");
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            guestNode.StartHost(0, enableDiscovery: false);

            var inviteTcs = new TaskCompletionSource<IncomingShareInvite>(TaskCreationOptions.RunContinuationsAsynchronously);
            guestNode.ShareInviteReceived += inv => inviteTcs.TrySetResult(inv);

            await hostNode.SendShareInviteToPeerAsync(
                "127.0.0.1", guestNode.BoundPort, sharedId, "Shared Only", ShareAccessLevel.ReadOnly,
                localHostIpOverride: "127.0.0.1", includeSubpages: false);

            var inv = await inviteTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await guestNode.AcceptShareInviteAsync(inv.InviteId);

            // Requesting a foreign private page outside the shared section must be denied
            var foreignFork = await guestNode.RequestSectionForkAsync(sharedId, privateId, includeSubpages: true);
            Assert.NotNull(foreignFork);
            Assert.False(foreignFork!.Found);

            // Requesting the shared root with includeSubpages=true must still obey policy.IncludeSubpages=false
            var rootFork = await guestNode.RequestSectionForkAsync(sharedId, sharedId, includeSubpages: true);
            Assert.NotNull(rootFork);
            Assert.True(rootFork!.Found);
            Assert.Single(rootFork.Pages);
            Assert.Equal(sharedId, rootFork.Pages[0].Id);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task ChunkSync_PreservesExtensionWhenOriginalNameHasNoDot()
    {
        var dir = NewTempDir("chunk-ext");
        try
        {
            using var ws = Workspace.Create(dir, "ChunkExtVault");
            var payload = "hello-android-cover-bytes"u8.ToArray();
            var hash = Convert.ToHexStringLower(SHA256.HashData(payload));
            var sync = new P2PChunkSyncService(ws.Assets, ws.Vault.AssetsDir);
            var manifest = new AssetChunkManifest(1, hash, payload.Length, 65536, null, 0, [hash]);

            var asset = await sync.SyncAssetAsync(
                hash,
                (_, _) => Task.FromResult(new ChunkManifestResponsePayload(hash, true, manifest, "jpg", "image/jpeg", "cover_photo_no_ext")),
                (_, _) => Task.FromResult(new ChunkDataResponsePayload(hash, 0, true, Convert.ToBase64String(payload), hash)));

            Assert.NotNull(asset);
            Assert.Equal("jpg", asset!.Ext);
            Assert.EndsWith(".jpg", asset.OriginalName, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
