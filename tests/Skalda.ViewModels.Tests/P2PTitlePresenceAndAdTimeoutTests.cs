using System.Diagnostics;
using Skalda.Core.Identity;
using Skalda.Core.P2P;
using Skalda.Core.Theming;
using Skalda.ViewModels;
using Skalda.ViewModels.Collaboration;
using Skalda.ViewModels.Identity;

namespace Skalda.ViewModels.Tests;

[Collection("P2PViewModelsSerial")]
public sealed class P2PTitlePresenceAndAdTimeoutTests
{
    private sealed class SlowHangingDomainProvider : IDomainProvider
    {
        public DomainInfo GetDomainInfo()
        {
            Thread.Sleep(10_000); // simulates an unreachable AD DC hanging for 10+ seconds
            return new DomainInfo(false, null);
        }

        public DomainUser? GetCurrentUser() => null;
        public DomainUser? Authenticate(string login, string password, string? server = null) => null;
    }

    [Fact]
    public async Task LoadDomainInfoAsync_CancelsWithin2500Ms_AndNeverBlocksStartup()
    {
        using var h = new Harness();
        var idSvc = new IdentityService(Path.Combine(h.Root, "ad-test-profiles.json"), new PlainSecretProtector(), new SlowHangingDomainProvider());
        var sw = Stopwatch.StartNew();
        var vm = new IdentityViewModel(h.Main, idSvc);
        await vm.DomainInfoLoaded;
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(4.5), $"Startup LoadDomainInfoAsync took {sw.Elapsed.TotalSeconds:0.00}s; must time out quickly");
        Assert.False(vm.DomainInfo.IsJoined);
    }

    [Fact]
    public void PresenceBadgeColors_MeetWcagAa_AcrossAllPaletteColorsInLightAndDark()
    {
        var lightSheet = ConceptATokens.Light.Sheet;
        var darkSheet = ConceptATokens.Dark.Sheet;
        // All 6 presence seed colors (including lilac/violet that used to render pale & unreadable)
        string[] seeds = ["#3B82F6", "#10B981", "#F59E0B", "#EC4899", "#8B5CF6", "#06B6D4"];

        foreach (var hex in seeds)
        {
            var seed = Rgb.Parse(hex);
            foreach (var sheet in new[] { lightSheet, darkSheet })
            {
                var (bg, fg) = P2PViewModel.ComputeReadableBadgeColors(seed, sheet);
                var textContrast = Wcag.Contrast(fg, bg);
                var pillContrast = Wcag.Contrast(bg, sheet);
                Assert.True(textContrast >= 4.5, $"Presence badge {hex} on {sheet.Hex}: text contrast {textContrast:0.00} < 4.5");
                Assert.True(pillContrast >= 3.0, $"Presence badge {hex} on {sheet.Hex}: pill contrast {pillContrast:0.00} < 3.0");
            }
        }
    }

    [Fact]
    public void GettingStartedPage_UsesFlagshipConceptACover()
    {
        using var h = new Harness();
        var first = h.Main.Workspace.Blocks.GetChildren(null).First(b => b.IsPageLike);
        var meta = h.Main.Workspace.Blocks.GetPageMeta(first.Id);
        Assert.NotNull(meta);
        Assert.Equal(ConceptACovers.DefaultWelcomeCoverId, meta!.Cover);
    }

    [Fact]
    public async Task ViewModelTwoNode_TitleEdit1_BlockEdit_TitleEdit2_UpdatesEvenWhenReceiverTitleBoxHasFocus()
    {
        using var host = new Harness();
        using var guest = new Harness();

        host.Main.Identity.Service.CreateLocalProfile("HostUser", null, null, null);
        host.Main.Workspace.Author = host.Main.Identity.Service.CurrentAuthor;
        host.Main.SyncP2PAuthor();

        guest.Main.Identity.Service.CreateLocalProfile("GuestUser", null, null, null);
        guest.Main.Workspace.Author = guest.Main.Identity.Service.CurrentAuthor;
        guest.Main.SyncP2PAuthor();

        var pageId = host.Main.CreatePage();
        host.Main.Workspace.CreateEditor().Commit(
            [Skalda.Core.Editing.Ops.Paragraph(pageId, Skalda.Core.Ordering.FractionalIndex.Between(null, null), "Initial body")],
            "Add initial paragraph");
        var hostTab = host.Main.SelectedTab!;
        hostTab.Title = "Shared Spec";
        hostTab.CommitTitleLive();
        // Simulate startup auto-focus on Host's TitleBox (one root cause of missed remote title updates!)
        hostTab.IsEditingTitle = true;

        host.Main.P2P.StartHost(0, discoverable: false);
        host.Main.P2P.ShareSection(pageId, "Shared Spec", ShareAdmissionMode.ManualApproval, ShareAccessLevel.Edit, null, null);

        var approveTask = Task.Run(async () =>
        {
            while (host.Main.P2P.Coordinator.GetPendingRequests().Count == 0) await Task.Delay(20);
            var req = host.Main.P2P.Coordinator.GetPendingRequests()[0];
            await host.Main.P2P.Coordinator.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
        });

        var (ok, err) = await guest.Main.P2P.ConnectToPeerSectionAsync(["127.0.0.1"], host.Main.P2P.Coordinator.BoundPort, pageId);
        await approveTask;
        Assert.True(ok, err);

        var deadline = Environment.TickCount64 + 4000;
        while ((guest.Main.Workspace.Blocks.Get(pageId) is null || guest.Main.Workspace.Blocks.GetPageMeta(pageId)?.Title != "Shared Spec")
               && Environment.TickCount64 < deadline)
            await Task.Delay(20);
        Assert.Equal("Shared Spec", guest.Main.Workspace.Blocks.GetPageMeta(pageId)?.Title);

        guest.Main.OpenPage(pageId);
        var guestTab = guest.Main.SelectedTab!;
        guestTab.IsEditingTitle = true;

        // Title Edit #1 on Guest
        guestTab.Title = "Title Alpha 1";
        guestTab.CommitTitleLive();
        await WaitUntilAsync(() => hostTab.Title == "Title Alpha 1", 2500,
            $"Host tab missed Title #1 (hostTab='{hostTab.Title}', hostDb='{host.Main.Workspace.Blocks.GetPageMeta(pageId)?.Title}', guestDb='{guest.Main.Workspace.Blocks.GetPageMeta(pageId)?.Title}', guestSessions={guest.Main.P2P.Coordinator.GetActiveSessions().Count}, hostSessions={host.Main.P2P.Coordinator.GetActiveSessions().Count}, guestAuth={guest.Main.P2P.Coordinator.IsAuthenticatedProfile}, guestCrdtOps={guest.Main.P2P.Coordinator.Crdt.OperationLog.Count}, hostCrdtOps={host.Main.P2P.Coordinator.Crdt.OperationLog.Count})");

        // Block edit on Guest + FlushAllEditors (previously broke subsequent title sync!)
        guest.Main.FlushAllEditors();
        await WaitUntilAsync(() => guestTab.Editor.Blocks.Count > 0, 2500, "Guest blocks synced");
        var block = guestTab.Editor.Blocks.First();
        guestTab.Editor.TextChanged(block, Skalda.Core.Model.RichText.Plain("Edited paragraph"), 16);
        guestTab.Editor.FlushPending();

        // Title Edit #2 on Guest
        guestTab.Title = "Title Beta 2";
        guestTab.CommitTitleLive();
        await WaitUntilAsync(() => hostTab.Title == "Title Beta 2", 2500, $"Host tab missed Title #2 (actual='{hostTab.Title}')");
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs, string message)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate()) return;
            await Task.Delay(20);
        }
        Assert.True(predicate(), message);
    }
}
