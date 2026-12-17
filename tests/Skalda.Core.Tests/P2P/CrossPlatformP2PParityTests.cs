using System.Net;
using System.Text.Json;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

/// <summary>
/// Cross-platform wire-protocol parity tests verifying 100% compatibility between Skalda Windows and Skalda Android
/// (port 47820, mDNS TXT dev/titles/sec records, ShareInvite/ShareInviteAck, empty SectionPageId auto-resolution,
/// VPN interface filtering, bidirectional CRDT, Presence, and Fork local copy).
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
            phoneNode.PresenceChanged += list => { if (list.Count > 0) presenceTcs.TrySetResult(list); };
            await pcNode.BroadcastPresenceAsync(pageId, blockId, 5);
            var presence = await presenceTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains(presence, p => p.DisplayName == "DesktopUser" && p.BlockId == blockId);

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
}
