using System.Security.Cryptography;
using Skalda.Core;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;
using Skalda.Core.P2P.Firewall;
using Skalda.Core.Theming;
using Skalda.ViewModels.Collaboration;

namespace Skalda.ViewModels.Tests;

[CollectionDefinition("P2PViewModelsSerial", DisableParallelization = true)]
public sealed class P2PViewModelsSerialCollection;

[Collection("P2PViewModelsSerial")]
public sealed class P2PUiAndDesignComplianceTests
{
    private sealed class CountingFirewall : IWindowsFirewallCoordinator
    {
        public int CheckCalls { get; private set; }
        public FirewallCheckResult CheckStatus(string executablePath, int tcpPort)
        {
            CheckCalls++;
            return new FirewallCheckResult(FirewallStatus.NotConfigured, executablePath, tcpPort, 5353);
        }
        public FirewallConfigureResult TryConfigureRules(string executablePath, int tcpPort) =>
            new(true, FirewallStatus.Allowed);
        public FirewallConfigureResult TryRemoveRules(string executablePath) =>
            new(true, FirewallStatus.NotConfigured);
    }

    [Fact]
    public async Task P2PDisabled_DoesNotProbeFirewallOrOpenSockets()
    {
        var fw = new CountingFirewall();
        await using var coord = new P2PCoordinator("p1");
        await using var vm = new P2PViewModel(coord, fw);

        Assert.False(vm.HostRunning);
        Assert.Equal(0, fw.CheckCalls);
        Assert.True(vm.IsAnonymousBlocked);
    }

    [Fact]
    public async Task AnonymousConnect_ShowsInlineError()
    {
        await using var coord = new P2PCoordinator("p-anon");
        await using var vm = new P2PViewModel(coord);
        vm.DirectAddressInput = "127.0.0.1:47820";
        await vm.ConnectDirectCommand.ExecuteAsync(null);
        Assert.False(string.IsNullOrWhiteSpace(vm.DirectConnectError));
    }

    [Fact]
    public async Task PresenceBadges_MeetWcagAaContrast_InLightAndDarkThemes()
    {
        await using var coord = new P2PCoordinator("p1");
        await using var vm = new P2PViewModel(coord);
        var lightBg = new Rgb(255, 255, 255);
        var darkBg = new Rgb(32, 32, 32);

        foreach (var bg in new[] { lightBg, darkBg })
        {
            var adapted = AdaptiveContrastEngine.AdaptAccentForContrast(new Rgb(37, 99, 235), bg, AdaptiveContrastEngine.UiRatio);
            var ink = AdaptiveContrastEngine.SelectBestInk([adapted], AdaptiveContrastEngine.TextRatio);
            Assert.True(Wcag.Contrast(ink, adapted) >= Wcag.AaNormalText);
        }
    }

    [Fact]
    public async Task IncomingAndroidInvite_ReactiveCoverTabRefresh_AndPresenceDeviceBadges_WorkInMainViewModel()
    {
        var root = Path.Combine(Path.GetTempPath(), $"skalda-vm-p2p-{Guid.NewGuid():N}");
        var phoneDir = Path.Combine(root, "phone");
        try
        {
            using var h = new Harness();
            h.Main.Identity.Service.CreateLocalProfile("WinUser", "W", "💻", null);
            h.Main.Workspace.Author = h.Main.Identity.Service.CurrentAuthor;
            h.Main.SyncP2PAuthor();
            h.Main.P2P.Coordinator.StartHost(0, enableDiscovery: false);

            using var wsPhone = Workspace.Create(phoneDir, "Phone");
            var idPhone = new IdentityService(Path.Combine(phoneDir, "profiles.json"), new PlainSecretProtector());
            idPhone.CreateLocalProfile("Sayo", null, null, null);
            wsPhone.Author = idPhone.CurrentAuthor;

            var phoneEditor = wsPhone.CreateEditor();
            var pageId = Ids.New();
            var blockId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            phoneEditor.Commit([Ops.CreatePage(null, k1, "Mobile Plan", id: pageId)], "Create page");
            phoneEditor.Commit([Ops.Paragraph(pageId, k1, "Hello from phone", id: blockId)], "Add text");

            await using var phoneNode = new P2PCoordinator("phone-vm-node")
            {
                DeviceName = "Galaxy S25",
                ChunkSync = new P2PChunkSyncService(wsPhone.Assets, wsPhone.Vault.AssetsDir),
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsPhone, secId)
            };
            phoneNode.SetAuthor(idPhone.CurrentAuthor);
            using var phoneBridge = new CrdtWorkspaceBridge(wsPhone, phoneNode);
            phoneNode.StartHost(0, enableDiscovery: false);

            // 1. Phone sends ShareInvite -> Windows P2PViewModel exposes CardHeadline with Name + Device + Title
            await phoneNode.SendShareInviteToPeerAsync("127.0.0.1", h.Main.P2P.Coordinator.BoundPort, pageId, "Mobile Plan", ShareAccessLevel.Edit);

            var deadline = Environment.TickCount64 + 5000;
            while (h.Main.P2P.IncomingInvites.Count == 0 && Environment.TickCount64 < deadline)
                await Task.Delay(25);

            Assert.Single(h.Main.P2P.IncomingInvites);
            var inviteItem = h.Main.P2P.IncomingInvites[0];
            Assert.Contains("Sayo", inviteItem.CardHeadline);
            Assert.Contains("Galaxy S25", inviteItem.CardHeadline);
            Assert.Contains("Mobile Plan", inviteItem.CardHeadline);

            // 2. Accept invite -> automatically opens remote page tab once SectionTreeSync arrives
            h.Main.OpenRemotePageHookForTests();
            await h.Main.P2P.AcceptShareInviteAsync(inviteItem.InviteId);

            deadline = Environment.TickCount64 + 5000;
            while ((h.Main.SelectedTab?.PageId != pageId || h.Main.SelectedTab.Editor.Blocks.Count == 0) && Environment.TickCount64 < deadline)
                await Task.Delay(25);

            var openTab = h.Main.SelectedTab!;
            Assert.Equal(pageId, openTab.PageId);
            Assert.True(openTab.IsRemote);
            Assert.Single(openTab.Editor.Blocks);
            Assert.Equal("Hello from phone", openTab.Editor.Blocks[0].Content.PlainText);
            Assert.False(openTab.HasCover);

            // 3. Phone adds a photo cover -> open tab reactively updates CoverImagePath & HasCover without closing/reopening!
            var coverBytes = new byte[90_000];
            Random.Shared.NextBytes(coverBytes);
            var coverSha = Convert.ToHexStringLower(SHA256.HashData(coverBytes));
            using (var ms = new MemoryStream(coverBytes))
            {
                var imported = wsPhone.Assets.Import(ms, "cover.jpg", "image/jpeg");
                phoneEditor.Commit([new SetPageMeta(pageId, wsPhone.Blocks.GetPageMeta(pageId)! with { Cover = imported.Reference })], "Set cover");
            }

            deadline = Environment.TickCount64 + 6000;
            while (!openTab.HasCover && Environment.TickCount64 < deadline)
                await Task.Delay(25);

            Assert.True(openTab.HasCover);
            Assert.NotNull(openTab.CoverImagePath);
            Assert.Contains(coverSha, openTab.CoverImagePath!, StringComparison.OrdinalIgnoreCase);
            Assert.Same(openTab, h.Main.SelectedTab); // same tab instance, zero reload!

            // 4. Phone broadcasts PresenceUpdate on blockId -> WCAG-AA badge carries "Sayo · Galaxy S25"
            await phoneNode.BroadcastPresenceAsync(pageId, blockId, 3);
            deadline = Environment.TickCount64 + 5000;
            IReadOnlyList<PresenceBadgeItem> badges = [];
            while (Environment.TickCount64 < deadline)
            {
                badges = h.Main.P2P.GetPresenceBadges(pageId, new Rgb(255, 255, 255));
                if (badges.Any(b => b.BlockId == blockId)) break;
                await Task.Delay(25);
            }

            var blockBadge = Assert.Single(badges, b => b.BlockId == blockId);
            Assert.Equal("Sayo · Galaxy S25", blockBadge.BadgeLabel);
            Assert.True(Rgb.TryParse(blockBadge.BackgroundHex, out var bgRgb));
            Assert.True(Rgb.TryParse(blockBadge.ForegroundHex, out var fgRgb));
            Assert.True(Wcag.Contrast(fgRgb, bgRgb) >= Wcag.AaNormalText);

            await h.Main.P2P.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task P2P02_ViewModelDisconnectAndReconnect_RestoresAllBodyBlocksInEditorUi()
    {
        var root = Path.Combine(Path.GetTempPath(), $"skalda-vm-p2p02-{Guid.NewGuid():N}");
        var hostDir = Path.Combine(root, "host");
        try
        {
            using var h = new Harness();
            h.Main.Identity.Service.CreateLocalProfile("GuestWin", "G", "💻", null);
            h.Main.Workspace.Author = h.Main.Identity.Service.CurrentAuthor;
            h.Main.SyncP2PAuthor();
            h.Main.P2P.Coordinator.StartHost(0, enableDiscovery: false);
            h.Main.OpenRemotePageHookForTests();

            using var wsHost = Workspace.Create(hostDir, "Host");
            var idHost = new IdentityService(Path.Combine(hostDir, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostWin", null, null, null);
            wsHost.Author = idHost.CurrentAuthor;

            var hostEditor = wsHost.CreateEditor();
            var pageId = Ids.New();
            var b1 = Ids.New();
            var b2 = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            var k2 = FractionalIndex.Between(k1, null);
            hostEditor.Commit([Ops.CreatePage(null, k1, "Rejoin Page", id: pageId)], "Create page");
            hostEditor.Commit([
                Ops.Paragraph(pageId, k1, "Alpha line", id: b1),
                Ops.Paragraph(pageId, k2, "Beta line", id: b2)
            ], "Add blocks");

            await using var hostNode = new P2PCoordinator("p2p02-vm-host")
            {
                DeviceName = "HostPC",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId)
            };
            hostNode.SetAuthor(idHost.CurrentAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, hostNode);

            var policy = new SharePolicy { SectionPageId = pageId, SectionTitle = "Rejoin Page", DefaultAccess = ShareAccessLevel.Edit };
            policy.ApprovedPeers[h.Main.P2P.Coordinator.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;
            hostNode.ShareSection(policy);
            hostNode.StartHost(0, enableDiscovery: false);

            // Connect #1
            var (ok1, err1) = await h.Main.P2P.ConnectToPeerSectionAsync("127.0.0.1", hostNode.BoundPort, pageId);
            Assert.True(ok1, err1);

            var deadline = Environment.TickCount64 + 5000;
            while ((h.Main.SelectedTab?.PageId != pageId || h.Main.SelectedTab.Editor.Blocks.Count < 2) && Environment.TickCount64 < deadline)
                await Task.Delay(25);
            Assert.Equal(2, h.Main.SelectedTab!.Editor.Blocks.Count);

            // Disconnect -> remote tab closes & SQLite rows removed
            await h.Main.P2P.Coordinator.DisconnectFromSectionAsync(pageId);
            deadline = Environment.TickCount64 + 5000;
            while (h.Main.Workspace.Blocks.Get(b1) is not null && Environment.TickCount64 < deadline)
                await Task.Delay(25);
            Assert.Null(h.Main.Workspace.Blocks.Get(b1));

            // Reconnect #2 -> both body blocks reappear in SQLite AND PageEditorViewModel!
            var (ok2, err2) = await h.Main.P2P.ConnectToPeerSectionAsync("127.0.0.1", hostNode.BoundPort, pageId);
            Assert.True(ok2, err2);
            deadline = Environment.TickCount64 + 6000;
            while ((h.Main.SelectedTab?.PageId != pageId || h.Main.SelectedTab.Editor.Blocks.Count < 2) && Environment.TickCount64 < deadline)
                await Task.Delay(25);

            Assert.Equal(pageId, h.Main.SelectedTab!.PageId);
            Assert.Equal(2, h.Main.SelectedTab.Editor.Blocks.Count);
            Assert.Equal("Alpha line", h.Main.SelectedTab.Editor.Blocks[0].Content.PlainText);
            Assert.Equal("Beta line", h.Main.SelectedTab.Editor.Blocks[1].Content.PlainText);

            await h.Main.P2P.DisposeAsync();
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task P2P03_TypingWithoutLostFocus_WithNullSynchronizationContext_AutoSavesAndSyncsCrdtByTimer()
    {
        var root = Path.Combine(Path.GetTempPath(), $"skalda-vm-p2p03-{Guid.NewGuid():N}");
        var guestDir = Path.Combine(root, "guest");
        var prevCtx = SynchronizationContext.Current;
        try
        {
            // Explicitly simulate WinUI 3 App.OnLaunched where SynchronizationContext.Current == null
            SynchronizationContext.SetSynchronizationContext(null);
            Assert.Null(SynchronizationContext.Current);

            using var h = new Harness();
            h.Main.Identity.Service.CreateLocalProfile("HostWin", "H", "💻", null);
            h.Main.Workspace.Author = h.Main.Identity.Service.CurrentAuthor;
            h.Main.SyncP2PAuthor();
            h.Main.P2P.Coordinator.StartHost(0, enableDiscovery: false);

            var tab = h.Main.SelectedTab!;
            var block = tab.Editor.Blocks.FirstOrDefault(b => b.IsText);
            if (block is null)
            {
                var bid = Ids.New();
                h.Main.Editor.Commit([Ops.Paragraph(tab.PageId, FractionalIndex.Between(null, null), "", id: bid)], "Add paragraph");
                block = tab.Editor.Find(bid)!;
            }

            using var wsGuest = Workspace.Create(guestDir, "Guest");
            var idGuest = new IdentityService(Path.Combine(guestDir, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("GuestPeer", null, null, null);
            wsGuest.Author = idGuest.CurrentAuthor;

            await using var guestNode = new P2PCoordinator("p2p03-guest") { DeviceName = "GuestPhone" };
            guestNode.SetAuthor(idGuest.CurrentAuthor);
            using var guestBridge = new CrdtWorkspaceBridge(wsGuest, guestNode);

            h.Main.P2P.ShareSection(tab.PageId, tab.Title, ShareAdmissionMode.ManualApproval, ShareAccessLevel.Edit, null, null);
            h.Main.P2P.Coordinator.GetSharedSections().Single().ApprovedPeers[guestNode.GetLocalIdentity()!.KeyFingerprint] = ShareAccessLevel.Edit;

            await guestNode.ConnectToPeerAsync("127.0.0.1", h.Main.P2P.Coordinator.BoundPort, tab.PageId);
            var deadline = Environment.TickCount64 + 5000;
            while (wsGuest.Blocks.Get(block.Id) is null && Environment.TickCount64 < deadline)
                await Task.Delay(25);

            // Type text into the active block WITHOUT calling FlushPending() / LostFocus!
            tab.Editor.TextChanged(block, RichText.Plain("Live typed without blur"), 23);
            Assert.True(tab.Editor.HasPending);

            // AutoSave timer MUST fire automatically (~350ms), commit to SQLite, AND push CRDT delta to guest!
            deadline = Environment.TickCount64 + 4000;
            while ((h.Main.Workspace.Blocks.Get(block.Id)?.Content.PlainText != "Live typed without blur" ||
                    wsGuest.Blocks.Get(block.Id)?.Content.PlainText != "Live typed without blur") &&
                   Environment.TickCount64 < deadline)
                await Task.Delay(30);

            Assert.Equal("Live typed without blur", h.Main.Workspace.Blocks.Get(block.Id)?.Content.PlainText);
            Assert.Equal("Live typed without blur", wsGuest.Blocks.Get(block.Id)?.Content.PlainText);
            Assert.False(tab.Editor.HasPending);

            await h.Main.P2P.DisposeAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prevCtx);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task P2P07_ResolvedPendingRequest_IsNoLongerActive_PreventingStaleDialog()
    {
        var root = Path.Combine(Path.GetTempPath(), $"skalda-vm-p2p07-{Guid.NewGuid():N}");
        var hostDir = Path.Combine(root, "host");
        var guestDir = Path.Combine(root, "guest");
        try
        {
            var idHost = new IdentityService(Path.Combine(hostDir, "profiles.json"), new PlainSecretProtector());
            idHost.CreateLocalProfile("HostUser", null, null, null);
            var idGuest = new IdentityService(Path.Combine(guestDir, "profiles.json"), new PlainSecretProtector());
            idGuest.CreateLocalProfile("GuestUser", null, null, null);

            var pageId = Ids.New();
            await using var hostCoord = new P2PCoordinator("p2p07-host");
            hostCoord.SetAuthor(idHost.CurrentAuthor);
            hostCoord.ShareSection(new SharePolicy { SectionPageId = pageId, SectionTitle = "Lab", DefaultAccess = ShareAccessLevel.Edit });
            hostCoord.StartHost(0, enableDiscovery: false);
            await using var hostVm = new P2PViewModel(hostCoord);

            await using var guestCoord = new P2PCoordinator("p2p07-guest");
            guestCoord.SetAuthor(idGuest.CurrentAuthor);

            var reqTcs = new TaskCompletionSource<PendingAccessRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
            hostCoord.AccessRequested += r => reqTcs.TrySetResult(r);

            // Guest initiates request while ShareDialog is open -> resolved inside ShareDialog
            var connectTask = guestCoord.ConnectToPeerAsync("127.0.0.1", hostCoord.BoundPort, pageId);
            var req = await reqTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(hostVm.IsPendingRequestActive(req.RequestId));

            // Approve inside ShareDialog -> RequestId must immediately become inactive so queued modal skips showing
            await hostCoord.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
            await connectTask;
            Assert.False(hostVm.IsPendingRequestActive(req.RequestId));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}

internal static class MainViewModelP2PTestExtensions
{
    public static void OpenRemotePageHookForTests(this MainViewModel main) =>
        main.P2P.OpenRemotePageRequested += (_, pageId) => main.OpenPage(pageId);
}
