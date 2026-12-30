using Skalda.Core.Databases;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

[CollectionDefinition("P2PCoreNetworkSerial", DisableParallelization = true)]
public sealed class P2PCoreNetworkSerialCollection;

[Collection("P2PCoreNetworkSerial")]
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
            var k1 = FractionalIndex.Between(null, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Testpc", id: pageId)], "Create test page");
            hostEditor.Commit([Ops.Paragraph(pageId, k1, "Hello ", id: blockId)], "Add block");

            await using var hostNode = new P2PCoordinator("host-peer")
            {
                DeviceName = "Host-PC",
                ChunkSync = new P2PChunkSyncService(wsHost.Assets, wsHost.Vault.AssetsDir),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, hostNode);

            await using var guestNode = new P2PCoordinator("guest-peer")
            {
                DeviceName = "Pixel-Phone",
                ChunkSync = new P2PChunkSyncService(wsGuest.Assets, wsGuest.Vault.AssetsDir)
            };
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            using var guestBridge = new CrdtWorkspaceBridge(wsGuest, guestNode);

            hostNode.ShareSection(new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Testpc",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.Edit
            });
            hostBridge.SeedSectionSnapshot(pageId, emitInitialOps: true);
            hostNode.StartHost(0, enableDiscovery: false);

            var treeReceived = new TaskCompletionSource<SectionTreeSyncPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
            guestNode.SectionTreeReceived += t => treeReceived.TrySetResult(t);

            var approvalTask = Task.Run(async () =>
            {
                while (hostNode.GetPendingRequests().Count == 0) await Task.Delay(20);
                var req = hostNode.GetPendingRequests()[0];
                await hostNode.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
            });

            // WinNet05: the connection must fail before requesting section access.
            await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(() =>
                guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId,
                    expectedPeerFingerprint: guestNode.GetLocalIdentity()!.KeyFingerprint));
            var session = await guestNode.ConnectToPeerAsync(["127.0.0.1", "localhost"], hostNode.BoundPort, pageId,
                expectedPeerFingerprint: hostNode.GetLocalIdentity()!.KeyFingerprint);
            await approvalTask;
            Assert.Equal(ShareAccessLevel.Edit, session.AccessLevel);

            var tree = await treeReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Testpc", tree.SectionTitle);
            Assert.Equal("HostUser", tree.HostDisplayName);

            await WaitUntilAsync(() => wsGuest.Blocks.Get(blockId)?.Content.PlainText == "Hello ");

            // Guest appends "World" and Host updates page title simultaneously
            var guestEditor = wsGuest.CreateEditor();
            guestEditor.Commit([new UpdateBlock(blockId, RichText.Plain("Hello World"))], "Guest edit");
            hostEditor.Commit([new SetPageMeta(pageId, wsHost.Blocks.GetPageMeta(pageId)! with { Title = "Testpc Live" })], "Rename");

            await WaitUntilAsync(() => wsHost.Blocks.Get(blockId)?.Content.PlainText == "Hello World");
            await WaitUntilAsync(() => wsGuest.Blocks.GetPageMeta(pageId)?.Title == "Testpc Live");

            // WinNet13: a formatting-only change must also make the wire roundtrip.
            var formatted = RichText.From(new TextSpan("Hello ", new Marks(Bold: true, Link: "https://example.org")),
                new TextSpan("World", Mention: pageId));
            guestEditor.Commit(new UpdateBlock(blockId, formatted));
            await WaitUntilAsync(() => formatted.Equals(wsHost.Blocks.Get(blockId)?.Content));

            // WinNet14: only pages in this connection's actual shared section can receive presence.
            Assert.True(hostNode.AllowsGuestPresence(pageId, pageId));
            Assert.False(hostNode.AllowsGuestPresence(pageId, Ids.New()));

            // Presence roundtrip with specific blockId & device name
            var hostSawBlockPresence = new TaskCompletionSource<PeerPresenceState>(TaskCreationOptions.RunContinuationsAsynchronously);
            hostNode.PresenceChanged += list =>
            {
                var hit = list.FirstOrDefault(p => p.DisplayName == "GuestUser" && p.BlockId == blockId);
                if (hit is not null) hostSawBlockPresence.TrySetResult(hit);
            };
            await guestNode.BroadcastPresenceAsync(pageId, blockId, 5);
            var presence = await hostSawBlockPresence.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("GuestUser", presence.DisplayName);
            Assert.Equal("Pixel-Phone", presence.DeviceName);
            Assert.Equal(blockId, presence.BlockId);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task LivePhotoCoverAndImageAsset_TransferBidirectionallyBySha256_AndPopulateLocalCache()
    {
        var dirPhone = NewTempDir("phone-cover");
        var dirPc = NewTempDir("pc-cover");
        try
        {
            using var wsPhone = Workspace.Create(dirPhone, "PhoneVault");
            using var wsPc = Workspace.Create(dirPc, "PcVault");

            var idPhone = new IdentityService(Path.Combine(dirPhone, "profiles.json"), new PlainSecretProtector());
            idPhone.CreateLocalProfile("PhoneAuthor", null, null, null);
            wsPhone.Author = idPhone.CurrentAuthor;

            var idPc = new IdentityService(Path.Combine(dirPc, "profiles.json"), new PlainSecretProtector());
            idPc.CreateLocalProfile("PcAuthor", null, null, null);
            wsPc.Author = idPc.CurrentAuthor;

            var phoneEditor = wsPhone.CreateEditor();
            var pageId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            phoneEditor.Commit([Ops.CreatePage(null, k1, "Photo Journal", id: pageId)], "Create page");

            await using var phoneNode = new P2PCoordinator("phone-cover-node")
            {
                DeviceName = "Galaxy S25",
                ChunkSync = new P2PChunkSyncService(wsPhone.Assets, wsPhone.Vault.AssetsDir),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsPhone, secId)
            };
            phoneNode.SetAuthor(idPhone.CurrentAuthor);
            using var phoneBridge = new CrdtWorkspaceBridge(wsPhone, phoneNode);

            await using var pcNode = new P2PCoordinator("pc-cover-node")
            {
                DeviceName = "Win11-Workstation",
                ChunkSync = new P2PChunkSyncService(wsPc.Assets, wsPc.Vault.AssetsDir),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsPc, secId)
            };
            pcNode.SetAuthor(idPc.CurrentAuthor);
            using var pcBridge = new CrdtWorkspaceBridge(wsPc, pcNode);

            var pcPageNotifications = 0;
            wsPc.Changed += (_, change) =>
            {
                if (change.Pages.Contains(pageId) && wsPc.Assets.Resolve(wsPc.Blocks.GetPageMeta(pageId)?.Cover) is { } a && File.Exists(wsPc.Assets.GetPath(a)))
                    Interlocked.Increment(ref pcPageNotifications);
            };

            phoneNode.StartHost(0, enableDiscovery: false);
            pcNode.StartHost(0, enableDiscovery: false);

            var inviteTcs = new TaskCompletionSource<IncomingShareInvite>(TaskCreationOptions.RunContinuationsAsynchronously);
            pcNode.ShareInviteReceived += inv => inviteTcs.TrySetResult(inv);

            await phoneNode.SendShareInviteToPeerAsync("127.0.0.1", pcNode.BoundPort, pageId, "Photo Journal", ShareAccessLevel.Edit);
            var inv = await inviteTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await pcNode.AcceptShareInviteAsync(inv.InviteId);

            await WaitUntilAsync(() => wsPc.Blocks.GetPageMeta(pageId)?.Title == "Photo Journal");

            // 1. Phone adds a 310 KB photo cover AFTER connection is already open -> Windows must auto-fetch chunks & notify UI!
            var coverBytes = new byte[310_000];
            Random.Shared.NextBytes(coverBytes);
            var coverSha = Convert.ToHexStringLower(SHA256.HashData(coverBytes));
            using (var ms = new MemoryStream(coverBytes))
            {
                var stored = wsPhone.Assets.Import(ms, "mountain-cover.jpg", "image/jpeg");
                Assert.Equal(coverSha, stored.Hash);
                phoneEditor.Commit([new SetPageMeta(pageId, wsPhone.Blocks.GetPageMeta(pageId)! with { Cover = stored.Reference })], "Set photo cover");
            }

            await WaitUntilAsync(() =>
            {
                var pcAsset = wsPc.Assets.Get(coverSha);
                return pcAsset is not null && File.Exists(wsPc.Assets.GetPath(pcAsset)) &&
                       wsPc.Blocks.GetPageMeta(pageId)?.Cover == $"asset:{coverSha}" &&
                       Volatile.Read(ref pcPageNotifications) > 0;
            }, timeoutMs: 8000);

            var downloadedCoverBytes = await File.ReadAllBytesAsync(wsPc.Assets.GetPath(wsPc.Assets.Get(coverSha)!));
            Assert.Equal(coverBytes, downloadedCoverBytes);

            // 2. Reverse direction: Windows Guest uploads an image block -> Phone Host auto-fetches SHA-256 chunks from Guest!
            var inlineImgBytes = new byte[150_000];
            Random.Shared.NextBytes(inlineImgBytes);
            var inlineSha = Convert.ToHexStringLower(SHA256.HashData(inlineImgBytes));
            var imgBlockId = Ids.New();
            using (var ms2 = new MemoryStream(inlineImgBytes))
            {
                var pcImg = wsPc.Assets.Import(ms2, "diagram.png", "image/png");
                var pcEditor = wsPc.CreateEditor();
                pcEditor.Commit([Ops.CreateBlock(BlockTypes.Image, pageId, k1, RichText.Empty, new JsonObject { ["src"] = pcImg.Reference, ["caption"] = "Architecture" }, id: imgBlockId)], "Insert image");
            }

            await WaitUntilAsync(() =>
            {
                var phoneImg = wsPhone.Assets.Get(inlineSha);
                return phoneImg is not null && File.Exists(wsPhone.Assets.GetPath(phoneImg)) &&
                       wsPhone.Blocks.Get(imgBlockId) is not null;
            }, timeoutMs: 8000);
        }
        finally
        {
            if (Directory.Exists(dirPhone)) Directory.Delete(dirPhone, true);
            if (Directory.Exists(dirPc)) Directory.Delete(dirPc, true);
        }
    }

    [Fact]
    public async Task SilentVpnDrop_TransitionsOnlineToReconnectingToOffline_ThenMdnsAutoReconnectsAndDeliversEdits()
    {
        var dirPhone = NewTempDir("vpn-phone");
        var dirPc = NewTempDir("vpn-pc");
        try
        {
            using var wsPhone = Workspace.Create(dirPhone, "PhoneVpnVault");
            using var wsPc = Workspace.Create(dirPc, "PcVpnVault");

            var idPhone = new IdentityService(Path.Combine(dirPhone, "profiles.json"), new PlainSecretProtector());
            idPhone.CreateLocalProfile("MobileUser", null, null, null);
            wsPhone.Author = idPhone.CurrentAuthor;

            var idPc = new IdentityService(Path.Combine(dirPc, "profiles.json"), new PlainSecretProtector());
            idPc.CreateLocalProfile("DesktopUser", null, null, null);
            wsPc.Author = idPc.CurrentAuthor;

            var phoneEditor = wsPhone.CreateEditor();
            var pageId = Ids.New();
            var blockId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            phoneEditor.Commit([Ops.CreatePage(null, k1, "VPN Resilience", id: pageId)], "Create page");
            phoneEditor.Commit([Ops.Paragraph(pageId, k1, "Before VPN", id: blockId)], "Initial text");

            await using var phoneNode = new P2PCoordinator("phone-vpn")
            {
                DeviceName = "Android-Phone",
                HeartbeatPingInterval = TimeSpan.FromMilliseconds(200),
                HeartbeatPongTimeout = TimeSpan.FromMilliseconds(600),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsPhone, secId)
            };
            phoneNode.SetAuthor(idPhone.CurrentAuthor);
            using var phoneBridge = new CrdtWorkspaceBridge(wsPhone, phoneNode);

            await using var pcNode = new P2PCoordinator("pc-vpn")
            {
                DeviceName = "Windows-PC",
                HeartbeatPingInterval = TimeSpan.FromMilliseconds(200),
                HeartbeatPongTimeout = TimeSpan.FromMilliseconds(600),
                ConnectTimeout = TimeSpan.FromMilliseconds(350),
                ReconnectBackoffDelays =
                [
                    TimeSpan.FromMilliseconds(200),
                    TimeSpan.FromMilliseconds(300),
                    TimeSpan.FromMilliseconds(400)
                ]
            };
            pcNode.SetAuthor(idPc.CurrentAuthor);
            using var pcBridge = new CrdtWorkspaceBridge(wsPc, pcNode);

            var observedStatuses = new List<RemoteSectionStatus>();
            pcNode.StateChanged += () =>
            {
                var st = pcNode.GetRemoteSectionStatus(pageId);
                lock (observedStatuses)
                {
                    if (observedStatuses.Count == 0 || observedStatuses[^1] != st)
                        observedStatuses.Add(st);
                }
            };

            var policy = new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "VPN Resilience",
                DefaultAccess = ShareAccessLevel.Edit
            };
            policy.ApprovedPeers[pcNode.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            phoneNode.ShareSection(policy);
            phoneNode.StartHost(0, enableDiscovery: false);

            await pcNode.ConnectToPeerAsync("127.0.0.1", phoneNode.BoundPort, pageId);
            await WaitUntilAsync(() => wsPc.Blocks.Get(blockId)?.Content.PlainText == "Before VPN");
            Assert.Equal(RemoteSectionStatus.Online, pcNode.GetRemoteSectionStatus(pageId));

            var phoneFingerprint = phoneNode.GetLocalIdentity()!.KeyFingerprint;

            // 1. Simulate phone enabling VPN -> host becomes unreachable & socket silently dies (no Close frame)
            await phoneNode.StopHostAsync();
            pcNode.SimulateSilentConnectionDrop(pageId);

            // Must transition through Reconnecting and then settle on Offline after 3 failed backoff attempts (no zombie Online!)
            await WaitUntilAsync(() => pcNode.GetRemoteSectionStatus(pageId) == RemoteSectionStatus.Offline, timeoutMs: 6000);
            lock (observedStatuses)
            {
                Assert.Contains(RemoteSectionStatus.Reconnecting, observedStatuses);
                Assert.Equal(RemoteSectionStatus.Offline, observedStatuses[^1]);
            }

            // 2. While disconnected, user edits text on the phone, then turns VPN off (phone binds a fresh port & announces via mDNS)
            phoneEditor.Commit([new UpdateBlock(blockId, RichText.Plain("Before VPN -> After VPN Reconnect!"))], "Phone offline edit");
            phoneNode.ShareSection(policy);
            phoneNode.StartHost(0, enableDiscovery: false);

            // mDNS announcement with matching Ed25519 fingerprint wakes PC reconnect immediately!
            pcNode.NotifyPeerAnnounced(new DiscoveredPeer(
                "phone-vpn",
                "MobileUser",
                null,
                "127.0.0.1",
                phoneNode.BoundPort,
                phoneFingerprint,
                [pageId],
                DateTimeOffset.UtcNow,
                "Android-Phone",
                ["VPN Resilience"]));

            await WaitUntilAsync(() =>
                pcNode.GetRemoteSectionStatus(pageId) == RemoteSectionStatus.Online &&
                wsPc.Blocks.Get(blockId)?.Content.PlainText == "Before VPN -> After VPN Reconnect!",
                timeoutMs: 6000);
        }
        finally
        {
            if (Directory.Exists(dirPhone)) Directory.Delete(dirPhone, true);
            if (Directory.Exists(dirPc)) Directory.Delete(dirPc, true);
        }
    }

    [Fact]
    public async Task PresenceUpdate_AppliesToBlockId_ExpiresBlockMarkerAfterInactivity_AndClearsOnDisconnect()
    {
        var dirHost = NewTempDir("pres-host");
        var dirGuest = NewTempDir("pres-guest");
        try
        {
            using var wsHost = Workspace.Create(dirHost, "PresHost");
            using var wsGuest = Workspace.Create(dirGuest, "PresGuest");

            var idHost = new IdentityService(Path.Combine(dirHost, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostEditor", null, null, null);
            wsHost.Author = idHost.CurrentAuthor;

            var idGuest = new IdentityService(Path.Combine(dirGuest, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("PhoneEditor", null, null, null);
            wsGuest.Author = idGuest.CurrentAuthor;

            var hostEditor = wsHost.CreateEditor();
            var pageId = Ids.New();
            var blockId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Live Presence Doc", id: pageId)], "Create page");
            hostEditor.Commit([Ops.Paragraph(pageId, k1, "Target paragraph", id: blockId)], "Add paragraph");

            await using var hostNode = new P2PCoordinator("pres-host-node")
            {
                DeviceName = "Win11-PC",
                PresenceInactivityTimeout = TimeSpan.FromSeconds(15),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);

            await using var guestNode = new P2PCoordinator("pres-guest-node")
            {
                DeviceName = "Galaxy-Fold"
            };
            guestNode.SetAuthor(idGuest.CurrentAuthor);

            var policy = new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Live Presence Doc",
                DefaultAccess = ShareAccessLevel.Edit
            };
            policy.ApprovedPeers[guestNode.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            hostNode.ShareSection(policy);
            hostNode.StartHost(0, enableDiscovery: false);

            await guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId);

            // 1. Phone broadcasts active editing presence on blockId
            await guestNode.BroadcastPresenceAsync(pageId, blockId, 7);
            await WaitUntilAsync(() =>
            {
                var active = hostNode.GetActiveBlockPresenceForPage(pageId);
                return active.Count == 1 && active[0].BlockId == blockId && active[0].DeviceName == "Galaxy-Fold";
            });

            // 2. Lower inactivity timeout to 350ms to verify automatic expiry of block marker while connected avatar remains
            hostNode.PresenceInactivityTimeout = TimeSpan.FromMilliseconds(350);
            await WaitUntilAsync(() => hostNode.GetActiveBlockPresenceForPage(pageId).Count == 0, timeoutMs: 4000);
            Assert.Single(hostNode.GetPresenceForPage(pageId)); // connected participant avatar stays in page header

            // 3. Restore normal 15s window, re-focus block, then disconnect -> both block marker and header avatar clear immediately
            hostNode.PresenceInactivityTimeout = TimeSpan.FromSeconds(15);
            await guestNode.BroadcastPresenceAsync(pageId, blockId, 2);
            await WaitUntilAsync(() => hostNode.GetActiveBlockPresenceForPage(pageId).Count == 1);
            await guestNode.DisconnectFromSectionAsync(pageId);
            await WaitUntilAsync(() => hostNode.GetPresenceForPage(pageId).Count == 0);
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
            var k1 = FractionalIndex.Between(null, null);
            var k2 = FractionalIndex.Between(k1, null);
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

            hostEditor.Commit([Ops.CreateBlock(BlockTypes.Paragraph, rootPageId, k2, RichText.From([new TextSpan("See Subpage", Marks.None with { Link = $"skalda://page/{subPageId}" })]))], "Add link block");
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
            var copiedSubPage = wsGuest.Blocks.GetChildren(fork.NewRootPageId).Single(b => b.IsPageLike);
            Assert.NotEqual(subPageId, copiedSubPage.Id);
            var backlinks = wsGuest.Search.GetBacklinks(copiedSubPage.Id);
            Assert.Contains(backlinks, bl => bl.SourcePageId == fork.NewRootPageId);
            var ftsHits = wsGuest.Search.Search("Handbook");
            Assert.Contains(ftsHits, h => h.PageId == fork.NewRootPageId);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task P2P02_DisconnectAndReconnect_RestoresAllBodyBlocksAndMetadata()
    {
        var dirHost = NewTempDir("p2p02-host");
        var dirGuest = NewTempDir("p2p02-guest");
        try
        {
            using var wsHost = Workspace.Create(dirHost, "HostVault");
            using var wsGuest = Workspace.Create(dirGuest, "GuestVault");

            var idHost = new IdentityService(Path.Combine(dirHost, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostAlice", null, null, null);
            wsHost.Author = idHost.CurrentAuthor;

            var idGuest = new IdentityService(Path.Combine(dirGuest, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("GuestBob", null, null, null);
            wsGuest.Author = idGuest.CurrentAuthor;

            var hostEditor = wsHost.CreateEditor();
            var pageId = Ids.New();
            var b1 = Ids.New();
            var b2 = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            var k2 = FractionalIndex.Between(k1, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Reconnect Doc", id: pageId)], "Create page");
            hostEditor.Commit([
                Ops.Paragraph(pageId, k1, "First paragraph body", id: b1),
                Ops.CreateBlock(BlockTypes.Todo, pageId, k2, RichText.Plain("Checklist item"), new JsonObject { ["checked"] = true }, id: b2)
            ], "Add body blocks");

            await using var hostNode = new P2PCoordinator("p2p02-host")
            {
                DeviceName = "Win-Host",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, hostNode);

            await using var guestNode = new P2PCoordinator("p2p02-guest")
            {
                DeviceName = "Win-Guest"
            };
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            using var guestBridge = new CrdtWorkspaceBridge(wsGuest, guestNode);

            var policy = new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Reconnect Doc",
                DefaultAccess = ShareAccessLevel.Edit
            };
            policy.ApprovedPeers[guestNode.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            hostNode.ShareSection(policy);
            hostNode.StartHost(0, enableDiscovery: false);

            // 1. Initial connect -> body blocks arrive in guest SQLite
            await guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId);
            await WaitUntilAsync(() =>
                wsGuest.Blocks.Get(b1)?.Content.PlainText == "First paragraph body" &&
                wsGuest.Blocks.Get(b2)?.Content.PlainText == "Checklist item");

            // 2. Explicit Disconnect -> guest SQLite & CRDT state for the section are cleared
            await guestNode.DisconnectFromSectionAsync(pageId);
            await WaitUntilAsync(() => wsGuest.Blocks.Get(b1) is null && wsGuest.Blocks.Get(b2) is null);
            Assert.Null(guestNode.Crdt.GetBlock(b1));
            Assert.DoesNotContain(guestNode.Crdt.OperationLog, o => o.SectionPageId == pageId);

            // 3. Reconnect to the exact same section without restarting -> all body blocks MUST restore!
            await guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId);
            await WaitUntilAsync(() =>
                wsGuest.Blocks.Get(b1)?.Content.PlainText == "First paragraph body" &&
                wsGuest.Blocks.Get(b2)?.Content.PlainText == "Checklist item",
                timeoutMs: 6000);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task P2P04_And_P2P08_TlsSniUsesMultiLabelFqdn_AndRejectsSelfHandshake()
    {
        var dirA = NewTempDir("sni-a");
        var dirB = NewTempDir("sni-b");
        try
        {
            Assert.Equal("skalda.p2p.local", P2PTransportHost.TlsSniHost);

            var idA = new IdentityService(Path.Combine(dirA, "profiles.json"), new PlainSecretProtector());
            idA.CreateLocalProfile("NodeA", null, null, null);
            var idB = new IdentityService(Path.Combine(dirB, "profiles.json"), new PlainSecretProtector());
            idB.CreateLocalProfile("NodeB", null, null, null);

            var peerA = new PeerIdentity(idA.CurrentAuthor.Id, "NodeA", null, [], idA.CurrentAuthor.PublicKey!,
                P2PTransportHost.ComputeKeyFingerprint(Convert.FromBase64String(idA.CurrentAuthor.PublicKey!)));
            var peerB = new PeerIdentity(idB.CurrentAuthor.Id, "NodeB", null, [], idB.CurrentAuthor.PublicKey!,
                P2PTransportHost.ComputeKeyFingerprint(Convert.FromBase64String(idB.CurrentAuthor.PublicKey!)));

            await using var host = new P2PTransportHost(() => peerA, idA.CurrentAuthor.Sign!);
            Assert.Contains("CN=skalda.p2p.local", host.EphemeralCertificate.Subject, StringComparison.OrdinalIgnoreCase);

            var serverConnTcs = new TaskCompletionSource<P2PConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
            host.ClientConnected += c => serverConnTcs.TrySetResult(c);
            host.Start(0);

            // 1. Valid peer B connects -> both sides observe NegotiatedSni == "skalda.p2p.local"
            await using (var clientConn = await P2PPeerClient.ConnectAsync("127.0.0.1", host.BoundPort, peerB, idB.CurrentAuthor.Sign!))
            {
                var serverConn = await serverConnTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal("skalda.p2p.local", clientConn.NegotiatedSni);
                Assert.Equal("skalda.p2p.local", serverConn.NegotiatedSni);
                await serverConn.DisposeAsync();
            }

            // 2. P2P-08: Self-connection with identical Ed25519 fingerprint must be rejected
            await Assert.ThrowsAnyAsync<Exception>(() =>
                P2PPeerClient.ConnectAsync("127.0.0.1", host.BoundPort, peerA, idA.CurrentAuthor.Sign!));
        }
        finally
        {
            if (Directory.Exists(dirA)) Directory.Delete(dirA, true);
            if (Directory.Exists(dirB)) Directory.Delete(dirB, true);
        }
    }

    [Fact]
    public async Task P2P05_DeclineShareInvite_NotifiesHost_AndRevokesApprovedPeers()
    {
        var dirHost = NewTempDir("p2p05-host");
        var dirGuest = NewTempDir("p2p05-guest");
        try
        {
            var idHost = new IdentityService(Path.Combine(dirHost, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostAlice", null, null, null);
            var idGuest = new IdentityService(Path.Combine(dirGuest, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("GuestBob", null, null, null);

            var pageId = Ids.New();
            await using var hostNode = new P2PCoordinator("p2p05-host") { DeviceName = "HostPC" };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            hostNode.StartHost(0, enableDiscovery: false);

            await using var guestNode = new P2PCoordinator("p2p05-guest") { DeviceName = "GuestPC" };
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            guestNode.StartHost(0, enableDiscovery: false);

            var inviteTcs = new TaskCompletionSource<IncomingShareInvite>(TaskCreationOptions.RunContinuationsAsynchronously);
            guestNode.ShareInviteReceived += inv => inviteTcs.TrySetResult(inv);

            var declinedTcs = new TaskCompletionSource<ShareInviteDeclinedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            hostNode.ShareInviteDeclined += evt => declinedTcs.TrySetResult(evt);

            await hostNode.SendShareInviteToPeerAsync(
                "127.0.0.1", guestNode.BoundPort, pageId, "Secret Plan", ShareAccessLevel.Edit, localHostIpOverride: "127.0.0.1");

            var inv = await inviteTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var guestFp = guestNode.GetLocalIdentity()!.KeyFingerprint;
            var hostPolicy = Assert.Single(hostNode.GetSharedSections());
            Assert.True(hostPolicy.ApprovedPeers.ContainsKey(guestFp));

            // Guest declines -> host receives ShareInviteDeclined AND immediately revokes ApprovedPeers!
            await guestNode.DeclineShareInviteAsync(inv.InviteId);

            var declinedEvt = await declinedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(inv.InviteId, declinedEvt.InviteId);
            Assert.Equal(pageId, declinedEvt.SectionPageId);
            Assert.Equal("GuestBob", declinedEvt.Peer.DisplayName);
            Assert.False(hostPolicy.ApprovedPeers.ContainsKey(guestFp));

            // Subsequent connect attempt by GuestBob MUST NOT auto-admit; it must queue a PendingAccessRequest
            var pendingTcs = new TaskCompletionSource<PendingAccessRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
            hostNode.AccessRequested += req => pendingTcs.TrySetResult(req);

            var connectTask = guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId);
            var pendingReq = await pendingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(guestFp, pendingReq.Peer.KeyFingerprint);

            await hostNode.ResolvePendingRequestAsync(pendingReq.RequestId, grant: false);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => connectTask);
        }
        finally
        {
            if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true);
            if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true);
        }
    }

    [Fact]
    public async Task P2P06_ClosingOneOfTwoSessionsWithSamePeer_ClearsPresenceOnlyOnClosedSection()
    {
        var dirA = NewTempDir("p2p06-a");
        var dirB = NewTempDir("p2p06-b");
        try
        {
            var idA = new IdentityService(Path.Combine(dirA, "profiles.json"), new PlainSecretProtector());
            idA.CreateLocalProfile("Alice", null, null, null);
            var idB = new IdentityService(Path.Combine(dirB, "profiles.json"), new PlainSecretProtector());
            idB.CreateLocalProfile("Bob", null, null, null);

            var pageA = Ids.New();
            var pageB = Ids.New();
            var blockA = Ids.New();
            var blockB = Ids.New();

            await using var nodeA = new P2PCoordinator("peer-alice") { DeviceName = "PC-A" };
            nodeA.SetAuthor(idA.CurrentAuthor);
            nodeA.StartHost(0, enableDiscovery: false);

            await using var nodeB = new P2PCoordinator("peer-bob") { DeviceName = "PC-B" };
            nodeB.SetAuthor(idB.CurrentAuthor);
            nodeB.StartHost(0, enableDiscovery: false);

            var policyA = new SharePolicy { SectionPageId = pageA, SectionTitle = "Page A", DefaultAccess = ShareAccessLevel.Edit };
            policyA.ApprovedPeers[nodeB.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            nodeA.ShareSection(policyA);

            var policyB = new SharePolicy { SectionPageId = pageB, SectionTitle = "Page B", DefaultAccess = ShareAccessLevel.Edit };
            policyB.ApprovedPeers[nodeA.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            nodeB.ShareSection(policyB);

            // Establish two bidirectional sessions between the exact same two peers:
            // 1) Bob -> Alice on pageA
            // 2) Alice -> Bob on pageB
            await nodeB.ConnectToPeerAsync("127.0.0.1", nodeA.BoundPort, pageA);
            await nodeA.ConnectToPeerAsync("127.0.0.1", nodeB.BoundPort, pageB);

            await nodeB.BroadcastPresenceAsync(pageA, blockA, 1);
            await nodeB.BroadcastPresenceAsync(pageB, blockB, 2);

            await WaitUntilAsync(() =>
                nodeA.GetPresenceForPage(pageA).Any(p => p.PeerId == idB.CurrentAuthor.Id && p.BlockId == blockA) &&
                nodeA.GetPresenceForPage(pageB).Any(p => p.PeerId == idB.CurrentAuthor.Id && p.BlockId == blockB));

            // Bob disconnects ONLY from pageA (session on pageB stays alive!)
            await nodeB.DisconnectFromSectionAsync(pageA);

            // Alice MUST immediately lose Bob's Presence on pageA while keeping Bob's Presence on pageB!
            await WaitUntilAsync(() => nodeA.GetPresenceForPage(pageA).Count == 0, timeoutMs: 5000);
            Assert.Empty(nodeA.GetPresenceForPage(pageA));
            Assert.Single(nodeA.GetPresenceForPage(pageB), p => p.PeerId == idB.CurrentAuthor.Id);
        }
        finally
        {
            if (Directory.Exists(dirA)) Directory.Delete(dirA, true);
            if (Directory.Exists(dirB)) Directory.Delete(dirB, true);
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

    [Fact]
    public async Task WinNet01_OnlyMatchingHostMaySupplyTreeAndPrivateCollisionsRejectWholeBatch()
    {
        using var t = new TestVault();
        var local = t.Page("Private");
        var section = Ids.New();
        await using var coordinator = new P2PCoordinator("local");
        using var bridge = new CrdtWorkspaceBridge(t.Ws, coordinator);
        var peer = new PeerIdentity("remote", "Host", null, [], "key", "fingerprint");
        var session = new ActivePeerSession("session", peer, section, ShareAccessLevel.ReadOnly, false, DateTimeOffset.UtcNow);
        Assert.False(P2PCoordinator.CanAcceptSectionTree(null, section));
        Assert.False(P2PCoordinator.CanAcceptSectionTree(session with { IsIncoming = true }, section));
        Assert.False(P2PCoordinator.CanAcceptSectionTree(session, local));
        Assert.True(P2PCoordinator.CanAcceptSectionTree(session, section));
        bridge.OnSectionTreeReceived(new SectionTreeSyncPayload(section, "Shared", "remote", "Host", "PC",
            ShareAccessLevel.ReadOnly, [
                new(section, null, "Shared", null, null, "a", false),
                new(local, section, "Foreign", null, null, "b", false)
            ]));
        Assert.Equal("Private", t.Ws.Blocks.GetTitle(local));
        Assert.Null(t.Ws.Blocks.Get(section));
    }

    [Fact]
    public async Task WinNet02_PreExistingDatabaseAndWinData05_RemoteEditSurviveSyncAndUndo()
    {
        using var host = new TestVault();
        using var guest = new TestVault();
        static P2PCoordinator Node(TestVault vault, string name)
        {
            var identity = new IdentityService(Path.Combine(vault.Root, "profiles.json"), new PlainSecretProtector());
            identity.CreateLocalProfile(name, null, null, null);
            vault.Ws.Author = identity.CurrentAuthor;
            var node = new P2PCoordinator(name) { LocalSectionTreeProvider = id => P2PForkService.BuildSectionTree(vault.Ws, id) };
            node.SetAuthor(identity.CurrentAuthor);
            return node;
        }
        var page = host.Page("Share");
        var block = host.Para(page, "v0");
        var db = host.Ws.Databases;
        var id = db.CreateDatabase(host.Editor, page, host.Ws.Blocks.KeyAtEnd(page), "Data").DatabaseId;
        var prop = db.AddProperty(host.Editor, id, "Score", PropertyTypes.Number);
        var row = db.CreateRow(host.Editor, id, "Row", new Dictionary<string, JsonNode?> { [prop] = Cells.Number(42) });
        db.AddView(host.Editor, id, "Cards", ViewTypes.Gallery);
        await using var h = Node(host, "Host");
        await using var g = Node(guest, "Guest");
        using var hb = new CrdtWorkspaceBridge(host.Ws, h);
        using var gb = new CrdtWorkspaceBridge(guest.Ws, g);
        var policy = new SharePolicy { SectionPageId = page, SectionTitle = "Share", IncludeSubpages = true, DefaultAccess = ShareAccessLevel.Edit };
        policy.ApprovedPeers[g.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
        h.ShareSection(policy);
        h.StartHost(0, enableDiscovery: false);
        await g.ConnectToPeerAsync("127.0.0.1", h.BoundPort, page);
        var mirror = guest.Ws.Databases;
        await WaitUntilAsync(() => mirror.GetValueJson(row, prop) == "42" && mirror.GetViews(id).Count == 2);
        Assert.Equal(db.GetProperties(id), mirror.GetProperties(id));
        Assert.Equal(db.GetViews(id), mirror.GetViews(id));

        db.SetValue(host.Editor, row, prop, null);
        await WaitUntilAsync(() => mirror.GetValueJson(row, prop) is null);
        Assert.True(host.Editor.Undo());
        await WaitUntilAsync(() => mirror.GetValueJson(row, prop) == "42");
        db.RemoveProperty(host.Editor, prop);
        await WaitUntilAsync(() => mirror.GetProperty(prop) is null);
        Assert.True(host.Editor.Undo());
        await WaitUntilAsync(() => mirror.GetValueJson(row, prop) == "42");

        host.Editor.ClearHistory();
        host.Editor.Commit(new UpdateBlock(block, RichText.Plain("local-v1")));
        await WaitUntilAsync(() => guest.Ws.Blocks.Get(block)?.Content.PlainText == "local-v1");
        guest.Editor.Commit(new UpdateBlock(block, RichText.Plain("peer-local-v1")));
        await WaitUntilAsync(() => host.Ws.Blocks.Get(block)?.Content.PlainText == "peer-local-v1" && !host.Editor.CanUndo);
        Assert.False(host.Editor.Undo());
        Assert.Equal("peer-local-v1", host.Ws.Blocks.Get(block)!.Content.PlainText);
    }

    [Fact]
    public void WinData05_InvalidateStaleUndoAndRedoAcrossWindowsButKeepUnrelatedHistory()
    {
        using var t = new TestVault();
        var page = t.Page("Shared");
        var target = t.Para(page, "initial");
        var other = t.Para(page, "unrelated");
        var second = t.Ws.CreateEditor();
        second.Commit(new UpdateBlock(target, RichText.Plain("draft")));
        Assert.True(second.Undo());
        t.Editor.Commit(new UpdateBlock(other, RichText.Plain("independent")));
        t.Editor.Commit(new UpdateBlock(target, RichText.Plain("local")));
        t.Ws.InvalidateRemoteEdits(new HashSet<string> { target });
        Assert.False(second.Redo());
        Assert.True(t.Editor.Undo());
        Assert.Equal("unrelated", t.Ws.Blocks.Get(other)!.Content.PlainText);
        Assert.True(t.Editor.Undo());
        Assert.False(t.Editor.Undo());
        Assert.NotNull(t.Ws.Blocks.Get(target));
    }
}
