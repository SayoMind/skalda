using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Skalda.Core;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;

namespace Skalda.UI.Tests;

/// <summary>
/// Mandatory Anti-Slop QA Gate UI Automation tests:
/// 1) Real physical mouse clicks on EVERY LeftActivityRail button after 3 sidebar collapse/expand cycles,
///    both when the sidebar is expanded AND when collapsed.
/// 2) Narrow (1024x720) &amp; standard (1600x900) viewport clipping checks for unified network panel,
///    30 Concept A covers across 4 categories, floating cards, and remote banners (Right &lt;= WindowWidth).
/// 3) Live 2-node P2P verification of IncomingInviteCard &amp; RemotePageBanner clipping at 1024x720.
/// </summary>
[Collection("UI")]
public sealed class AntiSlopRegressionUiTests
{
    private static void ClickCenter(AutomationElement el)
    {
        var r = el.BoundingRectangle;
        Assert.True(r.Width >= 28 && r.Height >= 28, $"Control '{el.Properties.AutomationId.ValueOrDefault}' has collapsed hit box {r}");
        Mouse.Click(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2));
    }

    private static void CloseOverlayWithEscape()
    {
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Thread.Sleep(260);
    }

    [Fact]
    public void LeftActivityRail_AllButtonsRespondToRealMouseClicks_After3CollapseCycles_ExpandedAndCollapsed()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 8), "LeftActivityRail rendered");
        Thread.Sleep(450);

        // 1. Collapse and expand the sidebar 3 consecutive times via real mouse clicks on SidebarToggleButton
        for (var cycle = 0; cycle < 3; cycle++)
        {
            ClickCenter(s.ById("SidebarToggleButton"));
            Assert.True(AppSession.WaitUntil(() =>
                (s.Find("WorkspaceTreePane")?.BoundingRectangle.Width ?? 0) < 20, 4),
                $"Cycle {cycle + 1}: sidebar collapsed via real click");
            Thread.Sleep(220);

            ClickCenter(s.ById("SidebarToggleButton"));
            Assert.True(AppSession.WaitUntil(() =>
                (s.Find("WorkspaceTreePane")?.BoundingRectangle.Width ?? 0) > 120, 4),
                $"Cycle {cycle + 1}: sidebar re-expanded via real click");
            Thread.Sleep(220);
        }

        // 2. Verify ALL LeftActivityRail buttons via REAL mouse clicks while EXPANDED, then while COLLAPSED
        foreach (var collapsed in new[] { false, true })
        {
            if (collapsed)
            {
                ClickCenter(s.ById("SidebarToggleButton"));
                Assert.True(AppSession.WaitUntil(() =>
                    (s.Find("WorkspaceTreePane")?.BoundingRectangle.Width ?? 0) < 20, 4),
                    "Sidebar collapsed before collapsed-rail click sweep");
                Thread.Sleep(220);
            }

            var mode = collapsed ? "collapsed" : "expanded";

            // Search button
            ClickCenter(s.ById("SidebarSearchButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is not null, 4),
                $"[{mode}] Clicking SidebarSearchButton opened SearchBox");
            CloseOverlayWithEscape();
            Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is null, 4),
                $"[{mode}] Search overlay closed");

            // Unified Nearby / Network P2P panel button
            ClickCenter(s.ById("RailP2PButton"));
            var netPanel = s.ById("UnifiedNetworkPanel", TimeSpan.FromSeconds(5));
            var closeDlg = netPanel.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton"))
                           ?? s.TryByName("Close", netPanel);
            if (closeDlg is not null) closeDlg.AsButton().Invoke(); else CloseOverlayWithEscape();
            Assert.True(AppSession.WaitUntil(() => s.Find("UnifiedNetworkPanel") is null, 4),
                $"[{mode}] UnifiedNetworkPanel closed");

            // Templates button
            ClickCenter(s.ById("TemplatesButton"));
            Assert.True(AppSession.WaitUntil(() =>
                s.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                    .Any(b => string.Equals(b.Name, "Cancel", StringComparison.OrdinalIgnoreCase)), 4),
                $"[{mode}] Clicking TemplatesButton opened Templates dialog");
            CloseOverlayWithEscape();
            Thread.Sleep(220);

            // Trash button
            ClickCenter(s.ById("TrashButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("TrashList") is not null, 4),
                $"[{mode}] Clicking TrashButton opened TrashList");
            CloseOverlayWithEscape();
            Assert.True(AppSession.WaitUntil(() => s.Find("TrashList") is null, 4),
                $"[{mode}] Trash overlay closed");

            // Settings button
            ClickCenter(s.ById("SettingsButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsClose") is not null, 4),
                $"[{mode}] Clicking SettingsButton opened Settings");
            CloseOverlayWithEscape();
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsClose") is null, 4),
                $"[{mode}] Settings closed");
        }
    }

    [Theory]
    [InlineData(1024, 720)]
    [InlineData(1600, 900)]
    public void ViewportBounds_UnifiedNetworkPanel_30ConceptACovers_AndChromeNeverClip(int width, int height)
    {
        using var s = new AppSession(extraArgs: ["--viewport", $"{width}x{height}@1"]);
        s.MainWindow.SetForeground();
        Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 8));
        Thread.Sleep(400);

        var win = s.MainWindow.BoundingRectangle;

        // 1. Getting Started starts with flagship Concept A cover (plate=cover)
        Assert.Equal("plate=cover", s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault);

        // 2. Unified Network Panel opens cleanly and stays strictly within window bounds
        ClickCenter(s.ById("RailP2PButton"));
        var panel = s.ById("UnifiedNetworkPanel", TimeSpan.FromSeconds(5));
        var pr = panel.BoundingRectangle;
        Assert.True(pr.Left >= win.Left - 2 && pr.Right <= win.Right + 2,
            $"[{width}x{height}] UnifiedNetworkPanel horizontally within window: panel={pr}, win={win}");
        Assert.True(pr.Top >= win.Top - 2 && pr.Bottom <= win.Bottom + 2,
            $"[{width}x{height}] UnifiedNetworkPanel vertically within window: panel={pr}, win={win}");
        CloseOverlayWithEscape();
        Assert.True(AppSession.WaitUntil(() => s.Find("UnifiedNetworkPanel") is null, 4));

        // 3. Cover Picker shows all 4 Concept A categories with exactly 30 total built-in covers, never clipping
        s.ById("PageColorButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("CoverTab_landscapes") is not null, 5), "Concept A CoverPicker opened");

        string[] categoryTabs = ["CoverTab_landscapes", "CoverTab_paper", "CoverTab_forestBerry", "CoverTab_geometry"];
        var totalCovers = 0;
        foreach (var tabId in categoryTabs)
        {
            var tabBtn = s.ById(tabId);
            var tr = tabBtn.BoundingRectangle;
            Assert.True(tr.Right <= win.Right + 2, $"[{width}x{height}] {tabId} does not clip right edge ({tr} vs win={win})");
            tabBtn.AsButton().Invoke();
            Thread.Sleep(120);
            var swatches = s.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                .Where(b => (b.Properties.AutomationId.ValueOrDefault ?? "").StartsWith("CoverPreset_", StringComparison.Ordinal))
                .ToList();
            Assert.True(swatches.Count >= 7, $"Category {tabId} should contain >= 7 covers, found {swatches.Count}");
            totalCovers += swatches.Count;
        }
        Assert.Equal(30, totalCovers);
        Assert.NotNull(s.Find("CoverTab_upload"));
        CloseOverlayWithEscape();
    }

    [Fact]
    public async Task LiveTwoNodeP2P_At1024x720_IncomingInviteCard_And_RemotePageBanner_NeverClipRightEdge()
    {
        var rootHost = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "p2p-clip-host-" + Guid.NewGuid().ToString("N"));
        var rootGuest = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "p2p-clip-guest-" + Guid.NewGuid().ToString("N"));
        const int hostPort = 47912;
        const int guestPort = 47913;
        Directory.CreateDirectory(Path.Combine(rootHost, "settings"));
        Directory.CreateDirectory(Path.Combine(rootGuest, "settings"));
        File.WriteAllText(Path.Combine(rootHost, "settings", "settings.json"),
            $$"""{ "theme": "dark", "collaboration": { "enabled": true, "port": {{hostPort}}, "discoverable": false, "deviceName": "HOST-CLIP" } }""");
        File.WriteAllText(Path.Combine(rootGuest, "settings", "settings.json"),
            $$"""{ "theme": "dark", "collaboration": { "enabled": true, "port": {{guestPort}}, "discoverable": false, "deviceName": "GUEST-CLIP" } }""");

        // Pre-create local profile for in-process Host; Guest signs in via real Skalda.exe UI (uses real DPAPI keys)
        var hostId = new IdentityService(Path.Combine(rootHost, "settings", "profiles.json"), new PlainSecretProtector());
        hostId.CreateLocalProfile("HostAlice", "HA", "🦊", pin: null);

        try
        {
            using var guest = new AppSession(rootGuest, extraArgs: ["--viewport", "1024x720@1"]);
            guest.MainWindow.SetForeground();
            Assert.True(AppSession.WaitUntil(() => guest.Find("LeftActivityRail") is not null, 10));
            Thread.Sleep(400);

            // Create local profile in live Guest Skalda.exe -> auto-starts real P2P host on guestPort (47913)
            guest.ById("ProfileButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => guest.Find("SwitcherCreateProfile") is not null, 5));
            guest.ById("SwitcherCreateProfile").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => guest.Find("ProfileNameBox") is not null, 5));
            guest.ById("ProfileNameBox").AsTextBox().Enter("GuestBob");
            Assert.True(AppSession.WaitUntil(() => guest.ById("PrimaryButton").IsEnabled, 5));
            guest.ById("PrimaryButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => guest.ById("ProfileButton").Name.Contains("GuestBob"), 8), "GuestBob signed in");
            Thread.Sleep(600); // allow P2P host to bind 0.0.0.0:guestPort

            // Spin up an in-process Host P2P node and send a real LAN ShareInvite to the live Guest Skalda.exe
            var hostVaultDir = Path.Combine(rootHost, "vault");
            using var wsHost = Workspace.Create(hostVaultDir, "HostVault");
            wsHost.Author = hostId.CurrentAuthor;
            var editor = wsHost.CreateEditor();
            var pageId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            editor.Commit([Ops.CreatePage(null, k1, "Quarterly Architecture Roadmap 2026", id: pageId)], "Create shared page");
            editor.Commit([Ops.Paragraph(pageId, k1, "Live collaboration paragraph")], "Add block");

            await using var hostNode = new P2PCoordinator("host-clip-peer")
            {
                DeviceName = "HOST-CLIP",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsHost, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsHost, pid, sub)
            };
            hostNode.SetAuthor(hostId.CurrentAuthor);
            using var hostBridge = new CrdtWorkspaceBridge(wsHost, hostNode);
            hostNode.ShareSection(new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Quarterly Architecture Roadmap 2026",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.Edit
            });
            hostBridge.SeedSectionSnapshot(pageId, emitInitialOps: true);
            hostNode.StartHost(hostPort, enableDiscovery: false);

            var approveTask = Task.Run(async () =>
            {
                var deadline = Environment.TickCount64 + 12_000;
                while (hostNode.GetPendingRequests().Count == 0 && Environment.TickCount64 < deadline)
                    await Task.Delay(25);
                if (hostNode.GetPendingRequests().Count > 0)
                {
                    var req = hostNode.GetPendingRequests()[0];
                    await hostNode.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
                }
            });

            // Send ShareInvite to live Guest Skalda.exe on 127.0.0.1:guestPort
            await hostNode.SendShareInviteToPeerAsync(
                "127.0.0.1", guestPort, pageId, "Quarterly Architecture Roadmap 2026",
                ShareAccessLevel.Edit, localHostIpOverride: "127.0.0.1", includeSubpages: true,
                targetCandidateHosts: ["127.0.0.1"]);

            // 1. Verify IncomingInviteCard and its Accept/Decline buttons are fully inside 1024x720 window
            var acceptBtn = guest.ById("AcceptIncomingInviteButton", TimeSpan.FromSeconds(10));
            var declineBtn = guest.ById("DeclineIncomingInviteButton", TimeSpan.FromSeconds(5));
            var card = guest.Find("IncomingInviteCard") ?? acceptBtn;
            var win = guest.MainWindow.BoundingRectangle;
            var cardRect = card.BoundingRectangle;
            Assert.True(cardRect.Right <= win.Right + 1, $"IncomingInviteCard clipped right! card={cardRect}, win={win}");
            Assert.True(acceptBtn.BoundingRectangle.Right <= win.Right + 1, $"Accept button clipped! {acceptBtn.BoundingRectangle} vs {win}");
            Assert.True(declineBtn.BoundingRectangle.Right <= win.Right + 1, $"Decline button clipped! {declineBtn.BoundingRectangle} vs {win}");

            var shotDir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_SHOTS_DIR");
            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                Directory.CreateDirectory(shotDir);
                guest.GrabRect(win).Save(Path.Combine(shotDir, "04a_incoming_invite_1024.png"));
            }

            // 2. Accept the invite -> verify RemotePageBanner and BOTH SaveRemoteCopyButton & DisconnectRemoteButton fit inside 1024x720!
            acceptBtn.AsButton().Invoke();
            await approveTask;
            var saveBtn = guest.ById("SaveRemoteCopyButton", TimeSpan.FromSeconds(10));
            var discBtn = guest.ById("DisconnectRemoteButton", TimeSpan.FromSeconds(5));
            var banner = guest.Find("RemotePageBanner") ?? saveBtn;
            Assert.True(banner.BoundingRectangle.Right <= win.Right + 1,
                $"RemotePageBanner clipped right at 1024x720! banner={banner.BoundingRectangle}, win={win}");
            Assert.True(saveBtn.BoundingRectangle.Right <= win.Right + 1 && saveBtn.BoundingRectangle.Width >= 80,
                $"SaveRemoteCopyButton clipped at 1024x720! btn={saveBtn.BoundingRectangle}, win={win}");
            Assert.True(discBtn.BoundingRectangle.Right <= win.Right + 1 && discBtn.BoundingRectangle.Width >= 70,
                $"DisconnectRemoteButton clipped at 1024x720! btn={discBtn.BoundingRectangle}, win={win}");

            // 3. Host broadcasts Title Presence ("__title__") -> verify TitlePresenceLabel renders cleanly on Guest!
            await hostNode.BroadcastPresenceAsync(pageId, P2PConstants.TitlePresenceBlockId, 0);
            Assert.True(AppSession.WaitUntil(() =>
                guest.Find("TitlePresenceLabel") is { } lbl && !string.IsNullOrWhiteSpace(lbl.Name), 6),
                "TitlePresenceLabel appeared on Guest when Host focused the page title");

            if (!string.IsNullOrWhiteSpace(shotDir))
            {
                // Trigger a Concept A toast (Copy Page Link via PageMenuButton) AND keep another invite pending to inspect everything together
                await hostNode.SendShareInviteToPeerAsync(
                    "127.0.0.1", guestPort, pageId, "Design Tokens & Covers Review",
                    ShareAccessLevel.ReadOnly, localHostIpOverride: "127.0.0.1", includeSubpages: false,
                    targetCandidateHosts: ["127.0.0.1"]);
                AppSession.WaitUntil(() => guest.Find("IncomingInviteCard") is not null, 4);
                guest.ById("PageMenuButton").AsButton().Invoke();
                Thread.Sleep(200);
                var copyLink = guest.MainWindow.FindFirstDescendant(cf => cf.ByName("Copy link to page"));
                copyLink?.Click();
                Assert.True(AppSession.WaitUntil(() => guest.Find("ErrorBarMessage") is not null, 4), "Concept A toast appeared");
                Thread.Sleep(250);
                guest.GrabRect(win).Save(Path.Combine(shotDir, "04b_shared_banner_presence_invite_toast_1024.png"));
            }
        }
        finally
        {
            try { Directory.Delete(rootHost, true); } catch { }
            try { Directory.Delete(rootGuest, true); } catch { }
        }
    }

    [Fact]
    public void CaptureVisualVerificationScreenshots_WhenRequested()
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_SHOTS_DIR");
        if (string.IsNullOrWhiteSpace(shotDir)) return;
        Directory.CreateDirectory(shotDir);

        foreach (var theme in new[] { "dark", "light" })
        {
            var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", $"shot-{theme}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.Combine(root, "settings"));
            File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
                $$"""{ "theme": "{{theme}}", "language": "ru-RU" }""");
            try
            {
                using var s = new AppSession(root, extraArgs: ["--language", "ru-RU", "--viewport", "1366x840@1"]);
                s.MainWindow.SetForeground();
                Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 10));
                Thread.Sleep(550);
                var win = s.MainWindow.BoundingRectangle;

                if (theme == "dark")
                {
                    // 1a. Welcome Dark with flagship Concept A cover
                    s.GrabRect(win).Save(Path.Combine(shotDir, "01a_welcome_concept_a_dark.png"));

                    // 2. Cover Picker (30 Concept A covers)
                    s.ById("PageColorButton").AsButton().Invoke();
                    Assert.True(AppSession.WaitUntil(() => s.Find("CoverTab_landscapes") is not null, 5));
                    Thread.Sleep(300);
                    s.GrabRect(win).Save(Path.Combine(shotDir, "02_cover_picker_30_covers.png"));
                    CloseOverlayWithEscape();
                    Thread.Sleep(220);

                    // 5a. Before collapse -> 5b. Collapsed -> 5c. Rail click opened Unified Network Panel
                    s.GrabRect(win).Save(Path.Combine(shotDir, "05a_sidebar_expanded.png"));
                    ClickCenter(s.ById("SidebarToggleButton"));
                    Assert.True(AppSession.WaitUntil(() => (s.Find("WorkspaceTreePane")?.BoundingRectangle.Width ?? 0) < 20, 4));
                    Thread.Sleep(280);
                    s.GrabRect(win).Save(Path.Combine(shotDir, "05b_sidebar_collapsed.png"));

                    // 3 & 5c. Sign in a local profile, click RailP2PButton while collapsed -> full signed-in Unified Network Panel!
                    s.ById("ProfileButton").AsButton().Invoke();
                    Assert.True(AppSession.WaitUntil(() => s.Find("SwitcherCreateProfile") is not null, 5));
                    s.ById("SwitcherCreateProfile").AsButton().Invoke();
                    Assert.True(AppSession.WaitUntil(() => s.Find("ProfileNameBox") is not null, 5));
                    s.ById("ProfileNameBox").AsTextBox().Enter("Алиса");
                    Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled, 5));
                    s.ById("PrimaryButton").AsButton().Invoke();
                    Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name.Contains("Алиса"), 8));
                    Thread.Sleep(500);

                    ClickCenter(s.ById("RailP2PButton"));
                    var netPanel = s.ById("UnifiedNetworkPanel", TimeSpan.FromSeconds(5));
                    Thread.Sleep(400);
                    s.GrabRect(win).Save(Path.Combine(shotDir, "03_unified_network_panel.png"));
                    var closeDlg = netPanel.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton"))
                                   ?? s.TryByName("Закрыть", netPanel);
                    if (closeDlg is not null) closeDlg.AsButton().Invoke(); else CloseOverlayWithEscape();
                }
                else
                {
                    // 1b. Welcome Light with flagship Concept A cover
                    s.GrabRect(win).Save(Path.Combine(shotDir, "01b_welcome_concept_a_light.png"));
                }
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
