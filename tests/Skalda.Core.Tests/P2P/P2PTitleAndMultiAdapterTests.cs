using System.Diagnostics;
using System.Net.NetworkInformation;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;

namespace Skalda.Core.Tests.P2P;

[Collection("P2PCoreNetworkSerial")]
public sealed class P2PTitleAndMultiAdapterTests
{
    [Theory]
    [InlineData("PPPoE", "WAN Miniport", NetworkInterfaceType.Ppp, "100.64.1.2")]
    [InlineData("Wi-Fi", "Wireless", NetworkInterfaceType.Wireless80211, "100.95.1.2")]
    [InlineData("Ethernet", "Cisco USB Ethernet", NetworkInterfaceType.Ethernet, "192.168.10.5")]
    public void ProviderAndPhysicalAdaptersRemainAvailable(string name, string description, NetworkInterfaceType type, string address)
    {
        var network = P2PNetworkInterfaceHelper.ClassifyAndOrderEndpoints([new(name, description, type, (int)type, [address], true)]);
        Assert.False(network.IsVpnActive);
        Assert.Equal(address, network.PrimaryIp);
        Assert.True(P2PNetworkInterfaceHelper.IsVpnInterface("Cisco AnyConnect"));
    }

    private static string NewTempDir(string prefix) =>
        Path.Combine(Path.GetTempPath(), $"skalda-p2p-title-{prefix}-{Guid.NewGuid():N}");

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TwoNode_TitleEdit1_BlockEdit_TitleEdit2_And_TitlePresence_SyncReliably(int iteration)
    {
        var dirHost = NewTempDir($"host-{iteration}");
        var dirGuest = NewTempDir($"guest-{iteration}");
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
            var blockId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Initial Shared Page", id: pageId)], "Create page");
            hostEditor.Commit([Ops.Paragraph(pageId, k1, "Initial body", id: blockId)], "Add paragraph");

            await using var hostNode = new P2PCoordinator($"host-peer-{iteration}")
            {
                DeviceName = "WIN11-HOST",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, hostNode);

            await using var guestNode = new P2PCoordinator($"guest-peer-{iteration}")
            {
                DeviceName = "WIN10-GUEST"
            };
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            using var guestBridge = new CrdtWorkspaceBridge(wsGuest, guestNode);

            var latestHostPresence = Array.Empty<PeerPresenceState>();
            hostNode.PresenceChanged += list => Volatile.Write(ref latestHostPresence, list.ToArray());

            hostNode.ShareSection(new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Initial Shared Page",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.Edit
            });
            hostBridge.SeedSectionSnapshot(pageId, emitInitialOps: true);
            hostNode.StartHost(0, enableDiscovery: false);

            var approvalTask = Task.Run(async () =>
            {
                while (hostNode.GetPendingRequests().Count == 0) await Task.Delay(15);
                var req = hostNode.GetPendingRequests()[0];
                await hostNode.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
            });

            var session = await guestNode.ConnectToPeerAsync("127.0.0.1", hostNode.BoundPort, pageId);
            await approvalTask;
            Assert.Equal(ShareAccessLevel.Edit, session.AccessLevel);

            // Wait for initial page and paragraph to land on Guest
            await WaitUntilAsync(() => wsGuest.Blocks.GetPageMeta(pageId)?.Title == "Initial Shared Page"
                && wsGuest.Blocks.Get(blockId) is not null, 4000, "Initial snapshot did not arrive on Guest");

            var guestEditor = wsGuest.CreateEditor();

            // Step 1: Guest focuses Title -> sends PresenceUpdate("__title__") + edits Title #1
            await guestNode.BroadcastPresenceAsync(pageId, P2PConstants.TitlePresenceBlockId, 0);
            var title1 = $"Edited Title #1 (run {iteration})";
            guestEditor.Commit([new SetPageMeta(pageId, (wsGuest.Blocks.GetPageMeta(pageId) ?? PageMeta.Default) with { Title = title1 })], "Rename #1");

            await WaitUntilAsync(() =>
                Volatile.Read(ref latestHostPresence).Any(p => p.PageId == pageId && p.BlockId == P2PConstants.TitlePresenceBlockId && p.DisplayName == "GuestBob"),
                2000, "Host did not receive Title PresenceUpdate('__title__')");

            var sw1 = Stopwatch.StartNew();
            await WaitUntilAsync(() => wsHost.Blocks.GetPageMeta(pageId)?.Title == title1, 2000, "Title edit #1 did not sync to Host within 2s");
            Assert.True(sw1.Elapsed < TimeSpan.FromSeconds(2));

            // Step 2: Guest moves focus to text block -> block Presence + text edit
            await guestNode.BroadcastPresenceAsync(pageId, blockId, 12);
            var bodyEdit = $"Body edited in run {iteration}";
            guestEditor.Commit([new UpdateBlock(blockId, RichText.Plain(bodyEdit))], "Edit block");

            await WaitUntilAsync(() =>
                Volatile.Read(ref latestHostPresence).Any(p => p.PageId == pageId && p.BlockId == blockId && p.DisplayName == "GuestBob"),
                2000, "Host did not receive block PresenceUpdate");
            await WaitUntilAsync(() => wsHost.Blocks.Get(blockId)?.Content.PlainText == bodyEdit, 2000, "Block text edit did not sync to Host");

            // Step 3: Guest returns to Title -> Title Presence again + Title edit #2 (the regression!)
            await guestNode.BroadcastPresenceAsync(pageId, P2PConstants.TitlePresenceBlockId, 6);
            var title2 = $"Edited Title #2 After Block (run {iteration})";
            var sw2 = Stopwatch.StartNew();
            guestEditor.Commit([new SetPageMeta(pageId, (wsGuest.Blocks.GetPageMeta(pageId) ?? PageMeta.Default) with { Title = title2 })], "Rename #2");

            await WaitUntilAsync(() => wsHost.Blocks.GetPageMeta(pageId)?.Title == title2, 2000,
                $"Title edit #2 did not sync to Host within 2s (actual='{wsHost.Blocks.GetPageMeta(pageId)?.Title}')");
            Assert.True(sw2.Elapsed < TimeSpan.FromSeconds(2));
            await WaitUntilAsync(() =>
                Volatile.Read(ref latestHostPresence).Any(p => p.PageId == pageId && p.BlockId == P2PConstants.TitlePresenceBlockId),
                2000, "Host did not receive second Title PresenceUpdate('__title__')");

            // Step 4: Host edits Title #3 -> Guest receives within 2s
            var title3 = $"Host Title #3 (run {iteration})";
            hostEditor.Commit([new SetPageMeta(pageId, (wsHost.Blocks.GetPageMeta(pageId) ?? PageMeta.Default) with { Title = title3 })], "Rename #3");
            await WaitUntilAsync(() => wsGuest.Blocks.GetPageMeta(pageId)?.Title == title3, 2000, "Host title edit #3 did not sync to Guest");
        }
        finally
        {
            try { if (Directory.Exists(dirHost)) Directory.Delete(dirHost, true); } catch { }
            try { if (Directory.Exists(dirGuest)) Directory.Delete(dirGuest, true); } catch { }
        }
    }

    [Fact]
    public void MultiAdapterRanking_PrioritizesPhysicalLanOverVpnAndVirtualAdapters()
    {
        var candidates = new[]
        {
            new NetworkAdapterCandidate("AmneziaWG", "AmneziaWG Tunnel", NetworkInterfaceType.Tunnel, (int)NetworkInterfaceType.Tunnel, ["10.40.8.128"], HasGateway: true),
            new NetworkAdapterCandidate("sing-box", "sing-tun Wintun Userspace Tunnel", NetworkInterfaceType.Unknown, P2PNetworkInterfaceHelper.IfTypePropVirtual, ["172.19.0.1"], HasGateway: true),
            new NetworkAdapterCandidate("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, (int)NetworkInterfaceType.Ethernet, ["172.26.144.1"], HasGateway: false),
            new NetworkAdapterCandidate("VirtualBox Host-Only", "VirtualBox Host-Only Ethernet Adapter", NetworkInterfaceType.Ethernet, (int)NetworkInterfaceType.Ethernet, ["192.168.56.1"], HasGateway: false),
            new NetworkAdapterCandidate("Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz", NetworkInterfaceType.Wireless80211, (int)NetworkInterfaceType.Wireless80211, ["192.168.1.45"], HasGateway: true),
            new NetworkAdapterCandidate("Ethernet", "Realtek PCIe 2.5GbE Family Controller", NetworkInterfaceType.Ethernet, (int)NetworkInterfaceType.Ethernet, ["192.168.1.46"], HasGateway: true),
        };

        var snap = P2PNetworkInterfaceHelper.ClassifyAndOrderEndpoints(candidates);

        Assert.True(snap.IsVpnActive, "Active VPN tunnels must be detected");
        Assert.Equal(2, snap.Endpoints.Count);
        Assert.DoesNotContain(snap.Endpoints, e => e.Ip is "10.40.8.128" or "172.19.0.1" or "172.26.144.1" or "192.168.56.1");
        Assert.Equal("192.168.1.45", snap.Endpoints[0].Ip);
        Assert.Equal("192.168.1.46", snap.Endpoints[1].Ip);
        Assert.Equal("192.168.1.45", snap.PrimaryIp);

        // Candidate ordering for connecting to a peer that advertised both VPN and LAN IPs
        var ordered = P2PNetworkInterfaceHelper.OrderCandidateHostsForLan(
            ["10.40.8.128", "172.19.0.1", "192.168.1.77", "10.40.8.128"],
            localLanIps: ["192.168.1.45"]);
        Assert.Equal("192.168.1.77", ordered[0]);
        Assert.Equal(3, ordered.Count); // deduplicated
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs, string failureMessage)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate()) return;
            await Task.Delay(20);
        }
        Assert.True(predicate(), failureMessage);
    }
}
