using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;

namespace Skalda.UI.Tests;

[Collection("UI")]
public sealed class Wave2VisualRegressionUiTests
{
    private static void SaveShotIfRequested(AppSession s, string fileName)
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_SHOTS_DIR");
        if (string.IsNullOrWhiteSpace(shotDir)) return;
        Directory.CreateDirectory(shotDir);
        s.GrabRect(s.MainWindow.BoundingRectangle).Save(Path.Combine(shotDir, fileName));
    }

    [Fact]
    public void WinBug12_18_23_KanbanBoardWithDoneColumn_AndRuRuCommaDecimal_AndCalendarUnderline()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "w2-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """{ "theme": "dark", "language": "ru-RU", "sidebarCollapsed": false, "appearance": { "accentTheme": "ladoga", "animations": false } }""");

        string dbId;
        string hoursPropId;
        string row1Id;
        using (var ws = Workspace.Create(Path.Combine(root, "vault"), "Wave2DB"))
        {
            var ed = ws.CreateEditor();
            var db = ws.Databases;
            var info = db.CreateDatabase(ed, null, "V", "Спринт задач");
            dbId = info.DatabaseId;
            var o1 = new SelectOption("s1", "Бэклог", "gray");
            var o2 = new SelectOption("s2", "К работе", "blue");
            var o3 = new SelectOption("s3", "В процессе", "orange");
            var o4 = new SelectOption("s4", "Done", "green");
            var statusId = db.AddProperty(ed, dbId, "Статус", PropertyTypes.Select, PropertyConfig.Options([o1, o2, o3, o4]));
            hoursPropId = db.AddProperty(ed, dbId, "Часы", PropertyTypes.Number);
            var dateId = db.AddProperty(ed, dbId, "Срок", PropertyTypes.Date);

            row1Id = db.CreateRow(ed, dbId, "Задача #1: Архитектура");
            db.SetValue(ed, row1Id, statusId, Cells.Option("s1"));
            db.SetValue(ed, row1Id, hoursPropId, Cells.Number(4));
            var r2 = db.CreateRow(ed, dbId, "Задача #2: Интерфейс");
            db.SetValue(ed, r2, statusId, Cells.Option("s2"));
            db.SetValue(ed, r2, hoursPropId, Cells.Number(8));
            var r3 = db.CreateRow(ed, dbId, "Задача #3: Сеть P2P");
            db.SetValue(ed, r3, statusId, Cells.Option("s3"));
            db.SetValue(ed, r3, hoursPropId, Cells.Number(6));
            var r4 = db.CreateRow(ed, dbId, "Задача #4: Verify subsystem");
            db.SetValue(ed, r4, statusId, Cells.Option("s4"));
            db.SetValue(ed, r4, hoursPropId, Cells.Number(3));
            db.SetValue(ed, r4, dateId, Cells.Date(DateTime.Today));

            db.AddView(ed, dbId, "Доска", ViewTypes.Board, new ViewConfig { Group = new GroupSpec { Property = statusId } });
            db.AddView(ed, dbId, "Календарь", ViewTypes.Calendar, new ViewConfig { DateProperty = dateId });
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        try
        {
            using (var s = new AppSession(root, extraArgs: ["--language", "ru-RU", "--viewport", "1280x800@1"]))
            {
                s.MainWindow.SetForeground();
                Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 10), "Window loaded");
                if (s.Find("NewRowButton") is null)
                {
                    if ((s.Find("WorkspaceTreePane")?.BoundingRectangle.Width ?? 0) < 40)
                    {
                        s.ById("SidebarToggleButton").AsButton().Invoke();
                        Thread.Sleep(350);
                    }
                    var dbNode = s.MainWindow.FindFirstDescendant(cf => cf.ByName("Спринт задач"));
                    Assert.NotNull(dbNode);
                    var nr = dbNode!.BoundingRectangle;
                    Mouse.Click(new Point(nr.Left + 40, nr.Top + nr.Height / 2));
                }
                Assert.True(AppSession.WaitUntil(() => s.Find("NewRowButton") is not null, 10), "DB loaded");
                Thread.Sleep(450);

                // Edit numeric cell "Часы" -> click cell, type "12,5" in ru-RU and verify it stores 12.5 (NOT 125!)
                var cell = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("CellText").And(cf.ByName("Часы"))).FirstOrDefault();
                Assert.NotNull(cell);
                cell!.Click();
                Thread.Sleep(220);
                Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
                Thread.Sleep(80);
                Kbd.Type("12,5");
                Kbd.Type(VirtualKeyShort.RETURN);
                Thread.Sleep(500);
                SaveShotIfRequested(s, "w2_01_table_ru_12_5.png");

                // Switch to Kanban Board ("Доска") and verify Done lane exists and board scrolls horizontally cleanly
                var boardTab = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab"))
                    .FirstOrDefault(v => v.Name == "Доска");
                Assert.NotNull(boardTab);
                boardTab!.AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByName("Done")) is not null, 5), "Kanban board rendered");
                Thread.Sleep(450);
                SaveShotIfRequested(s, "w2_02_kanban_done.png");

                // Switch to Calendar ("Календарь") to inspect aligned active view underline
                var calTab = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab"))
                    .FirstOrDefault(v => v.Name == "Календарь");
                Assert.NotNull(calTab);
                calTab!.AsButton().Invoke();
                Thread.Sleep(450);
                SaveShotIfRequested(s, "w2_03_calendar_underline.png");

                s.Close();
            }

            using var verifyWs = Workspace.Open(Path.Combine(root, "vault"));
            var rawJson = verifyWs.Databases.GetValueJson(row1Id, hoursPropId);
            Assert.Equal("12.5", rawJson);
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task WinBug23_Narrow900x640_RemotePageBannerAndIncomingInviteCard_ZeroOverlap()
    {
        var rootHost = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "w2-p2p-h-" + Guid.NewGuid().ToString("N"));
        var rootGuest = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "w2-p2p-g-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootHost);
        Directory.CreateDirectory(Path.Combine(rootGuest, "settings"));

        var guestPort = 49300 + Random.Shared.Next(100, 900);
        File.WriteAllText(Path.Combine(rootGuest, "settings", "settings.json"),
            $$"""{ "theme": "dark", "language": "ru-RU", "collaboration": { "enabled": true, "port": {{guestPort}} }, "appearance": { "animations": false } }""");

        try
        {
            using var wsH = Workspace.Create(Path.Combine(rootHost, "vault"), "Host");
            var edH = wsH.CreateEditor();
            var pageId = Ids.New();
            edH.Commit([Ops.CreatePage(null, FractionalIndex.Between(null, null), "Совместный документ 900x640", id: pageId)], "create");
            edH.Commit([Ops.CreateBlock(BlockTypes.Paragraph, pageId, FractionalIndex.Between(null, null), RichText.Plain("Проверка отсутствия наложения баннера и карточки приглашения на узком окне."))], "body");

            var idH = new IdentityService(Path.Combine(rootHost, "profiles.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("Хост", "Х", null, null);

            await using var hostNode = new P2PCoordinator("w2-900-host")
            {
                DeviceName = "HOST-PC",
                LocalSectionTreeProvider = secId => P2PForkService.BuildSectionTree(wsH, secId),
                LocalSectionForkProvider = (pid, sub) => P2PForkService.BuildForkResponse(wsH, pid, sub)
            };
            hostNode.SetAuthor(idH.CurrentAuthor);
            using var bridgeH = new CrdtWorkspaceBridge(wsH, hostNode);
            hostNode.ShareSection(new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Совместный документ 900x640",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.Edit,
                IncludeSubpages = false,
            });
            bridgeH.SeedSectionSnapshot(pageId, emitInitialOps: true);
            hostNode.StartHost(0, enableDiscovery: false);

            using var guest = new AppSession(rootGuest, extraArgs: ["--language", "ru-RU", "--viewport", "900x640@1"]);
            guest.MainWindow.SetForeground();
            Assert.True(AppSession.WaitUntil(() => guest.Find("ProfileButton") is not null, 10));

            // Create Guest local profile so P2P activates on guestPort
            guest.ById("ProfileButton").AsButton().Invoke();
            guest.ById("SwitcherCreateProfile", TimeSpan.FromSeconds(5)).AsButton().Invoke();
            guest.ById("ProfileNameBox", TimeSpan.FromSeconds(5)).AsTextBox().Enter("Гость");
            Assert.True(AppSession.WaitUntil(() => guest.ById("PrimaryButton").IsEnabled, 5));
            guest.ById("PrimaryButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => guest.ById("ProfileButton").Name.Contains("Гость"), 8));
            Thread.Sleep(700);

            var approveTask = Task.Run(async () =>
            {
                var deadline = Environment.TickCount64 + 10_000;
                while (Environment.TickCount64 < deadline)
                {
                    var req = hostNode.GetPendingRequests().FirstOrDefault();
                    if (req is not null) { await hostNode.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit); return; }
                    await Task.Delay(30);
                }
            });

            // 1. Send invite #1 and accept -> opens remote page with RemotePageBanner at top
            await hostNode.SendShareInviteToPeerAsync(
                "127.0.0.1", guestPort, pageId, "Совместный документ 900x640",
                ShareAccessLevel.Edit, localHostIpOverride: "127.0.0.1", includeSubpages: false,
                targetCandidateHosts: ["127.0.0.1"]);
            guest.ById("AcceptIncomingInviteButton", TimeSpan.FromSeconds(10)).AsButton().Invoke();
            await approveTask;
            var banner = guest.ById("RemotePageBanner", TimeSpan.FromSeconds(10));

            // 2. Send invite #2 while RemotePageBanner is visible at 900x640 -> IncomingInviteCard must dock Bottom-Right with ZERO overlap!
            var page2Id = Ids.New();
            await hostNode.SendShareInviteToPeerAsync(
                "127.0.0.1", guestPort, page2Id, "Второе приглашение",
                ShareAccessLevel.ReadOnly, localHostIpOverride: "127.0.0.1", includeSubpages: false,
                targetCandidateHosts: ["127.0.0.1"]);

            var card = guest.ById("IncomingInviteCard", TimeSpan.FromSeconds(8));
            var accept2 = guest.ById("AcceptIncomingInviteButton", TimeSpan.FromSeconds(5));
            Thread.Sleep(350);

            var win = guest.MainWindow.BoundingRectangle;
            var bannerRect = banner.BoundingRectangle;
            var cardRect = card.BoundingRectangle;
            var overlaps = bannerRect.IntersectsWith(cardRect);

            SaveShotIfRequested(guest, "w2_04_p2p_900x640_no_overlap.png");

            Assert.False(overlaps, $"IncomingInviteCard {cardRect} overlapped RemotePageBanner {bannerRect} at 900x640!");
            Assert.True(cardRect.Right <= win.Right + 1 && cardRect.Bottom <= win.Bottom + 1,
                $"IncomingInviteCard {cardRect} clipped outside 900x640 window {win}!");
            Assert.True(accept2.BoundingRectangle.Right <= win.Right + 1,
                $"Accept button {accept2.BoundingRectangle} clipped outside {win}!");
            Assert.True(bannerRect.Right <= win.Right + 1,
                $"RemotePageBanner {bannerRect} clipped outside {win}!");
        }
        finally
        {
            try { Directory.Delete(rootHost, true); } catch { }
            try { Directory.Delete(rootGuest, true); } catch { }
        }
    }
}
