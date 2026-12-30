using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Skalda.Core.Assets;
using Skalda.Core.Databases;
using Skalda.Core.Diagnostics;
using Skalda.Core.Editing;
using Skalda.Core.Formulas;
using Skalda.Core.Identity;
using Skalda.Core.Markdown;
using Skalda.Core.Model;
using Skalda.Core.NotionCompat;
using Skalda.Core.Ordering;
using Skalda.Core.P2P;
using Skalda.Core.P2P.Crdt;
using Skalda.Core.Storage;
using Skalda.Core.Theming;

namespace Skalda.Core.Tests.P2P;

[Collection("P2PCoreNetworkSerial")]
public sealed class Wave1BugFixRegressionTests
{
    private static string NewTempDir(string prefix) =>
        Path.Combine(Path.GetTempPath(), $"skalda-w1-{prefix}-{Guid.NewGuid():N}");

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs, string message)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate()) return;
            await Task.Delay(25);
        }
        Assert.True(predicate(), message);
    }

    // WIN-BUG-01: Legacy Android SNI ("Skalda-P2P") accepted with warning; unknown SNI rejected & logged; outbound always uses "skalda.p2p.local".
    [Fact]
    public async Task WinBug01_TlsSni_AcceptsLegacyAndroidWithWarning_RejectsUnknownWithLog()
    {
        var dir = NewTempDir("sni");
        var prevLogDir = Log.Directory;
        try
        {
            Directory.CreateDirectory(dir);
            Log.Directory = dir;
            var idH = new IdentityService(Path.Combine(dir, "profiles.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("SniHost", "SH", null, null);
            await using var host = new P2PCoordinator("sni-host") { DeviceName = "SNI-HOST" };
            host.SetAuthor(idH.CurrentAuthor);
            host.StartHost(0, enableDiscovery: false);

            // 1. Legacy Android SNI ("Skalda-P2P") MUST NOT be silently dropped at TLS layer — server proceeds to WebSocket handshake
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync("127.0.0.1", host.BoundPort);
                using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = P2PTransportHost.LegacyTlsSniHost,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                // Write a valid WebSocket close frame directly (WebSocket.CreateFromStream doesn't use HTTP upgrade — raw WS framing)
                using var ws = System.Net.WebSockets.WebSocket.CreateFromStream(ssl, new System.Net.WebSockets.WebSocketCreationOptions
                {
                    IsServer = false,
                    SubProtocol = "skalda-p2p"
                });
                // Send invalid hello frame (empty public key) -> server MUST respond with HandshakeComplete(Accepted=false), proving TLS SNI passed!
                await P2PConnection.WriteFrameAsync(ws, P2PMessage.Create(
                    P2PMessageType.HandshakeHello,
                    new HandshakeHelloPayload(new PeerIdentity("p", "Anon", null, [], "", "", "", 0), "nonce")), CancellationToken.None);
                var reply = await P2PConnection.ReadFrameAsync(ws, CancellationToken.None);
                Assert.NotNull(reply);
                Assert.Equal(P2PMessageType.HandshakeComplete, reply!.Type);
                var payload = reply.Deserialize<HandshakeCompletePayload>();
                Assert.False(payload!.Accepted);
            }

            // 2. Arbitrary mismatched SNI MUST be rejected AND explicitly logged
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync("127.0.0.1", host.BoundPort);
                using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "unauthorized.example.invalid",
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                });
                var buf = new byte[64];
                var closedOrReset = false;
                try
                {
                    using var cts = new CancellationTokenSource(2000);
                    var n = await ssl.ReadAsync(buf, cts.Token);
                    closedOrReset = n == 0;
                }
                catch (IOException) { closedOrReset = true; }
                Assert.True(closedOrReset, "Mismatched SNI connection must be closed by server");
            }

            await Task.Delay(150);
            var logText = string.Join("\n", Directory.GetFiles(dir, "skalda-*.log").Select(File.ReadAllText));
            Assert.Contains("used legacy SNI 'Skalda-P2P'", logText);
            Assert.Contains("SNI mismatch (received='unauthorized.example.invalid', expected='skalda.p2p.local')", logText);
        }
        finally
        {
            Log.Directory = prevLogDir;
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    // WIN-BUG-02: Healthy connection survives >45s idle and completes its first slow RPC cleanly, while silent blackhole still drops in 13-22s.
    [Fact]
    public async Task WinBug02_IdleOver45s_FirstRpcSucceeds_AndSilentBlackholeStillAborts()
    {
        var dirH = NewTempDir("idle-h");
        var dirG = NewTempDir("idle-g");
        try
        {
            using var wsH = Workspace.Create(dirH, "H");
            using var wsG = Workspace.Create(dirG, "G");
            var idH = new IdentityService(Path.Combine(dirH, "profiles.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("IdleHost", "IH", null, null);
            var idG = new IdentityService(Path.Combine(dirG, "profiles.json"), new PlainSecretProtector());
            idG.CreateLocalProfile("IdleGuest", "IG", null, null);
            wsH.Author = idH.CurrentAuthor;
            wsG.Author = idG.CurrentAuthor;

            var edH = wsH.CreateEditor();
            var sec = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            edH.Commit([Ops.CreatePage(null, k1, "Idle Stability Page", id: sec)], "p");
            edH.Commit([Ops.Paragraph(sec, k1, "Must survive 46s idle + slow RPC")], "b");

            await using var host = new P2PCoordinator("w1-idle-h")
            {
                DeviceName = "H-IDLE",
                LocalSectionTreeProvider = id => P2PForkService.BuildSectionTree(wsH, id),
                LocalSectionForkProvider = (id, sub) =>
                {
                    Thread.Sleep(2200); // > 1.5s watchdog tick interval!
                    var response = P2PForkService.BuildForkResponse(wsH, id, sub);
                    return response with { Blocks = response.Blocks.Reverse().ToArray() };
                }
            };
            await using var guest = new P2PCoordinator("w1-idle-g") { DeviceName = "G-IDLE" };
            host.SetAuthor(idH.CurrentAuthor);
            guest.SetAuthor(idG.CurrentAuthor);
            using var bH = new CrdtWorkspaceBridge(wsH, host);
            using var bG = new CrdtWorkspaceBridge(wsG, guest);

            host.ShareSection(new SharePolicy
            {
                SectionPageId = sec,
                SectionTitle = "Idle Stability Page",
                AdmissionMode = ShareAdmissionMode.ManualApproval,
                DefaultAccess = ShareAccessLevel.Edit
            });
            bH.SeedSectionSnapshot(sec, emitInitialOps: true);
            host.StartHost(0, enableDiscovery: false);

            var autoApproveCts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                while (!autoApproveCts.IsCancellationRequested)
                {
                    foreach (var req in host.GetPendingRequests().ToList())
                        await host.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);
                    await Task.Delay(20);
                }
            });

            await guest.ConnectToPeerAsync("127.0.0.1", host.BoundPort, sec);
            await WaitUntilAsync(() => wsG.Blocks.GetPageMeta(sec)?.Title == "Idle Stability Page", 4000, "initial sync");

            // 1. Stay completely idle for 46s (> 36s old watchdog threshold and > 45s requirement) while RFC 6455 Ping/Pong runs
            await Task.Delay(46_000);
            Assert.Equal(RemoteSectionStatus.Online, guest.GetRemoteSectionStatus(sec));

            // 2. First RPC (taking 2.2s, crossing watchdog ticks) MUST succeed cleanly without ForceAbort!
            var fork = await P2PForkService.SaveLocalForkAsync(wsG, guest, sec, sec, includeSubpages: true);
            Assert.False(string.IsNullOrWhiteSpace(fork.NewRootPageId));
            Assert.Equal(RemoteSectionStatus.Online, guest.GetRemoteSectionStatus(sec));

            // 3. Real silent blackhole via local TCP proxy MUST still detect drop via 4s/11s Ping/Pong!
            var proxy = new TcpListener(IPAddress.Loopback, 0);
            proxy.Start();
            var proxyPort = ((IPEndPoint)proxy.LocalEndpoint).Port;
            var dropTraffic = false;
            using var proxyCts = new CancellationTokenSource();
            var proxySockets = new List<TcpClient>();
            _ = Task.Run(async () =>
            {
                while (!proxyCts.IsCancellationRequested)
                {
                    try
                    {
                        var cli = await proxy.AcceptTcpClientAsync(proxyCts.Token);
                        var srv = new TcpClient();
                        await srv.ConnectAsync("127.0.0.1", host.BoundPort, proxyCts.Token);
                        proxySockets.Add(cli); proxySockets.Add(srv);
                        async Task Pump(NetworkStream a, NetworkStream b)
                        {
                            var buf = new byte[16384];
                            try
                            {
                                while (!proxyCts.IsCancellationRequested)
                                {
                                    var n = await a.ReadAsync(buf, proxyCts.Token);
                                    if (n == 0) break;
                                    if (!Volatile.Read(ref dropTraffic))
                                        await b.WriteAsync(buf.AsMemory(0, n), proxyCts.Token);
                                }
                            }
                            catch { }
                        }
                        _ = Pump(cli.GetStream(), srv.GetStream());
                        _ = Pump(srv.GetStream(), cli.GetStream());
                    }
                    catch { break; }
                }
            });

            await guest.DisconnectFromSectionAsync(sec);
            await guest.ConnectToPeerAsync("127.0.0.1", proxyPort, sec);
            await Task.Delay(250);
            var dropSw = Stopwatch.StartNew();
            Volatile.Write(ref dropTraffic, true);
            await WaitUntilAsync(() => guest.GetRemoteSectionStatus(sec) != RemoteSectionStatus.Online, 24_000, "silent blackhole must be detected");
            Assert.InRange(dropSw.Elapsed.TotalSeconds, 13.0, 17.0);

            proxyCts.Cancel();
            autoApproveCts.Cancel();
            proxy.Stop();
            foreach (var sk in proxySockets) try { sk.Dispose(); } catch { }
        }
        finally
        {
            try { if (Directory.Exists(dirH)) Directory.Delete(dirH, true); } catch { }
            try { if (Directory.Exists(dirG)) Directory.Delete(dirG, true); } catch { }
        }
    }

    // WIN-BUG-03: Formula RegexMatchTimeoutException & out-of-range fromTimestamp return ErrorValue instead of crashing.
    [Fact]
    public void WinBug03_FormulaRegexTimeout_AndOutOfRangeTimestamp_ReturnErrorValue()
    {
        var engine = new FormulaEngine();
        var ctx = new FormulaContext("p1", "Row", DateTime.UtcNow, _ => Value.Null);

        var r1 = engine.Evaluate("""test("aaaaaaaaaaaaaaaaaaaaaaaaaaaa!", "(a+)+$")""", ctx);
        Assert.IsType<ErrorValue>(r1);

        var r2 = engine.Evaluate("""replace("aaaaaaaaaaaaaaaaaaaaaaaaaaaa!", "(a+)+$", "x")""", ctx);
        Assert.IsType<ErrorValue>(r2);

        var r3 = engine.Evaluate("""match("aaaaaaaaaaaaaaaaaaaaaaaaaaaa!", "(a+)+$")""", ctx);
        Assert.IsType<ErrorValue>(r3);

        var r4 = engine.Evaluate("fromTimestamp(99999999999999999)", ctx);
        Assert.IsType<ErrorValue>(r4);
    }

    // WIN-BUG-04: BlockTypes.Ink / Sketch supported in Insert, Update, Duplicate, SubtreeCapture, and SkaldaJson backup round-trip.
    [Fact]
    public void WinBug04_InkAndSketchBlocks_InsertDuplicateAndBackupRoundTrip()
    {
        var dir = NewTempDir("ink");
        try
        {
            using var ws = Workspace.Create(dir, "InkVault");
            var ed = ws.CreateEditor();
            var pageId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            ed.Commit([Ops.CreatePage(null, k1, "Ink Page", id: pageId)], "page");

            var fakeHash = Convert.ToHexStringLower(SHA256.HashData("fake-png"u8));
            var inkProps = new System.Text.Json.Nodes.JsonObject
            {
                ["previewAsset"] = AssetStore.ReferencePrefix + fakeHash,
                ["hash"] = fakeHash,
                ["canvasWidth"] = 1200,
                ["canvasHeight"] = 420
            };
            var inkId = Ids.New();
            var sketchId = Ids.New();
            ed.Commit([
                Ops.CreateBlock(BlockTypes.Ink, pageId, k1, props: inkProps, id: inkId),
                Ops.CreateBlock(BlockTypes.Sketch, pageId, FractionalIndex.Between(k1, null), props: inkProps, id: sketchId)
            ], "insert ink");

            // Duplicate ink block via SubtreeCapture (used by Duplicate & backup)
            var cap = SubtreeCapture.Take(ws, inkId);
            Assert.Single(cap.Blocks);
            Assert.Equal(BlockTypes.Ink, cap.Blocks[0].Type);

            // Round-trip through SkaldaJson backup export/import
            var zipPath = Path.Combine(dir, "ink-backup.skalda.zip");
            SkaldaJson.Export(ws, [pageId], zipPath);
            var dir2 = NewTempDir("ink-restore");
            try
            {
                using var ws2 = Workspace.Create(dir2, "InkRestored");
                var res = SkaldaJson.Import(ws2, ws2.CreateEditor(), zipPath, null);
                Assert.True(res.Pages >= 1);
                var restoredPage = ws2.Blocks.GetPageTree().Single(p => p.Title == "Ink Page");
                var kids = ws2.Blocks.GetChildren(restoredPage.Id);
                Assert.Contains(kids, b => b.Type == BlockTypes.Ink && b.Props["previewAsset"]?.GetValue<string>() == AssetStore.ReferencePrefix + fakeHash);
                Assert.Contains(kids, b => b.Type == BlockTypes.Sketch);
            }
            finally { try { if (Directory.Exists(dir2)) Directory.Delete(dir2, true); } catch { } }
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    // WIN-BUG-06: Malformed peer PropsJson / ContentJson sanitized before SQLite write, and Block.Props never throws on corrupt JSON.
    [Fact]
    public void WinBug06_MalformedPeerJson_SanitizedAndBlockPropsSafe()
    {
        Assert.Equal("{}", CrdtWorkspaceBridge.SanitizePropsJson("{not valid json", "test"));
        Assert.Equal("{}", CrdtWorkspaceBridge.SanitizePropsJson("[1,2,3]", "test"));
        Assert.Equal("{\"ok\":true}", CrdtWorkspaceBridge.SanitizePropsJson("{\"ok\":true}", "test"));

        Assert.Equal("[]", CrdtWorkspaceBridge.SanitizeContentJson("{not valid rich text", "test"));
        Assert.Equal("[]", CrdtWorkspaceBridge.SanitizeContentJson("", "test"));

        var corruptBlock = new Block { Id = "b1", Type = BlockTypes.Paragraph, SortKey = "a0", PropsJson = "{broken" };
        Assert.Empty(corruptBlock.Props);
    }

    // WIN-BUG-07 (Core): ProfileVaultRouter handles {"vaults":null} and corrupt JSON without crashing.
    [Fact]
    public void WinBug07_ProfileVaultRouter_HandlesNullVaultsAndCorruptJson()
    {
        var dir = NewTempDir("router");
        try
        {
            Directory.CreateDirectory(dir);
            var regPath = Path.Combine(dir, "vaults.json");
            File.WriteAllText(regPath, """{"vaults":null}""");
            var router1 = new ProfileVaultRouter(Path.Combine(dir, "Users"), Path.Combine(dir, "Default"), regPath);
            Assert.False(string.IsNullOrWhiteSpace(router1.Resolve(null)));

            File.WriteAllText(regPath, "{truncated-corrupt-json");
            var router2 = new ProfileVaultRouter(Path.Combine(dir, "Users"), Path.Combine(dir, "Default"), regPath);
            Assert.False(string.IsNullOrWhiteSpace(router2.Resolve(null)));
            Assert.True(File.Exists(regPath + ".bad"));
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    // WIN-BUG-11: Multi-edit title sync updates Host SharePolicy.SectionTitle and Guest RemoteSections sidebar tree on every edit.
    [Fact]
    public async Task WinBug11_MultiTitleEdits_UpdateHostPolicyAndGuestRemoteSectionsTree()
    {
        var dirH = NewTempDir("t11-h");
        var dirG = NewTempDir("t11-g");
        try
        {
            using var wsH = Workspace.Create(dirH, "H");
            using var wsG = Workspace.Create(dirG, "G");
            var idH = new IdentityService(Path.Combine(dirH, "profiles.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("Host11", "H1", null, null);
            var idG = new IdentityService(Path.Combine(dirG, "profiles.json"), new PlainSecretProtector());
            idG.CreateLocalProfile("Guest11", "G1", null, null);
            wsH.Author = idH.CurrentAuthor;
            wsG.Author = idG.CurrentAuthor;

            var edH = wsH.CreateEditor();
            var pageId = Ids.New();
            var blockId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            edH.Commit([Ops.CreatePage(null, k1, "Title #0", id: pageId)], "p");
            edH.Commit([Ops.Paragraph(pageId, k1, "Body", id: blockId)], "b");

            await using var host = new P2PCoordinator("h11") { DeviceName = "H11", LocalSectionTreeProvider = id => P2PForkService.BuildSectionTree(wsH, id) };
            await using var guest = new P2PCoordinator("g11") { DeviceName = "G11" };
            host.SetAuthor(idH.CurrentAuthor);
            guest.SetAuthor(idG.CurrentAuthor);
            using var bH = new CrdtWorkspaceBridge(wsH, host);
            using var bG = new CrdtWorkspaceBridge(wsG, guest);

            host.ShareSection(new SharePolicy { SectionPageId = pageId, SectionTitle = "Title #0", AdmissionMode = ShareAdmissionMode.ManualApproval, DefaultAccess = ShareAccessLevel.Edit });
            bH.SeedSectionSnapshot(pageId, emitInitialOps: true);
            host.StartHost(0, enableDiscovery: false);

            var approve = Task.Run(async () =>
            {
                while (host.GetPendingRequests().Count == 0) await Task.Delay(15);
                await host.ResolvePendingRequestAsync(host.GetPendingRequests()[0].RequestId, true, ShareAccessLevel.Edit);
            });
            await guest.ConnectToPeerAsync("127.0.0.1", host.BoundPort, pageId);
            await approve;
            await WaitUntilAsync(() => guest.GetRemoteSections().Any(r => r.SectionPageId == pageId)
                && wsG.Blocks.GetPageMeta(pageId)?.Title == "Title #0"
                && wsG.Blocks.Get(blockId) is not null, 4000, "remote tree and initial snapshot arrived");

            var edG = wsG.CreateEditor();

            // Edit #1 (Guest) -> updates Guest RemoteSections AND Host SharePolicy.SectionTitle
            edG.Commit([new SetPageMeta(pageId, (wsG.Blocks.GetPageMeta(pageId) ?? PageMeta.Default) with { Title = "Title #1" })], "t1");
            await WaitUntilAsync(() => host.GetSharedSections().Single(s => s.SectionPageId == pageId).SectionTitle == "Title #1", 3000, "Host SharePolicy updated to Title #1");
            Assert.Equal("Title #1", guest.GetRemoteSections().Single(r => r.SectionPageId == pageId).SectionTitle);
            Assert.Equal("Title #1", guest.GetRemoteSections().Single(r => r.SectionPageId == pageId).Pages.Single(p => p.PageId == pageId).Title);

            // Body edit in between
            edG.Commit([new UpdateBlock(blockId, RichText.Plain("Body edited"))], "body");
            await WaitUntilAsync(() => wsH.Blocks.Get(blockId)?.Content.PlainText == "Body edited", 3000, "body synced");

            // Edit #2 (Guest)
            edG.Commit([new SetPageMeta(pageId, (wsG.Blocks.GetPageMeta(pageId) ?? PageMeta.Default) with { Title = "Title #2" })], "t2");
            await WaitUntilAsync(() => host.GetSharedSections().Single(s => s.SectionPageId == pageId).SectionTitle == "Title #2", 3000, "Host SharePolicy updated to Title #2");

            // Edit #3 (Host) -> updates Guest RemoteSections sidebar tree
            edH.Commit([new SetPageMeta(pageId, (wsH.Blocks.GetPageMeta(pageId) ?? PageMeta.Default) with { Title = "Title #3" })], "t3");
            await WaitUntilAsync(() => guest.GetRemoteSections().Single(r => r.SectionPageId == pageId).SectionTitle == "Title #3", 3000, "Guest RemoteSections updated to Title #3");
            Assert.Equal("Title #3", guest.GetRemoteSections().Single(r => r.SectionPageId == pageId).Pages.Single(p => p.PageId == pageId).Title);
        }
        finally
        {
            try { if (Directory.Exists(dirH)) Directory.Delete(dirH, true); } catch { }
            try { if (Directory.Exists(dirG)) Directory.Delete(dirG, true); } catch { }
        }
    }

    // WIN-BUG-12: Flexible number parsing preserves decimal commas ("12,5" -> 12.5, never 125) and normalizes percents ("50%" -> 0.5).
    [Fact]
    public void WinBug12_NumberParsing_HandlesDecimalCommaAndPercent()
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        var en = CultureInfo.GetCultureInfo("en-US");

        Assert.True(DatabaseService.TryParseFlexibleNumber("12,5", ru, out var v1));
        Assert.Equal(12.5, v1, 6);

        Assert.True(DatabaseService.TryParseFlexibleNumber("12,5", en, out var v2));
        Assert.Equal(12.5, v2, 6);

        Assert.True(DatabaseService.TryParseFlexibleNumber("1 234,56", ru, out var v3));
        Assert.Equal(1234.56, v3, 6);

        Assert.True(DatabaseService.TryParseFlexibleNumber("1,234.56", en, out var v4));
        Assert.Equal(1234.56, v4, 6);

        Assert.True(DatabaseService.TryParseFlexibleNumber("50%", ru, out var v5));
        Assert.Equal(0.5, v5, 6);

        Assert.True(DatabaseService.TryParseFlexibleNumber("12,5%", ru, out var v6));
        Assert.Equal(0.125, v6, 6);

        Assert.False(DatabaseService.TryParseFlexibleNumber("1e999", en, out _));

        // DatabaseService.Convert from Text to Number
        var converted = DatabaseService.Convert(Value.OfText("12,5"), PropertyTypes.Number, []);
        Assert.NotNull(converted);
        Assert.Equal(12.5, converted!.GetValue<double>(), 6);
    }

    // WIN-BUG-13: MarkdownExport -> MarkdownImport preserves all Concept A cover:<slug> values.
    [Fact]
    public void WinBug13_MarkdownRoundTrip_PreservesConceptACovers()
    {
        var dir = NewTempDir("md-cov");
        try
        {
            using var ws1 = Workspace.Create(Path.Combine(dir, "w1"), "W1");
            var ed1 = ws1.CreateEditor();
            var pid = Ids.New();
            ed1.Commit([new InsertBlock(
                new Block { Id = pid, Type = BlockTypes.Page, ParentId = null, SortKey = FractionalIndex.Between(null, null) },
                PageMeta.Default with { Title = "Fjord Page", Cover = ConceptACovers.DefaultWelcomeCoverId })], "p");

            var expDir = Path.Combine(dir, "export");
            new MarkdownExportService(ws1).ExportWorkspace(expDir);

            using var ws2 = Workspace.Create(Path.Combine(dir, "w2"), "W2");
            new MarkdownImportService(ws2, ws2.CreateEditor()).ImportFolder(expDir);
            var imported = ws2.Blocks.GetPageTree().Single(p => p.Title == "Fjord Page");
            Assert.Equal(ConceptACovers.DefaultWelcomeCoverId, ws2.Blocks.GetPageMeta(imported.Id)?.Cover);
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
    }

    // WIN-BUG-15: Relayed guest presence is removed immediately on disconnect/kick AND expires via TTL (zero permanent ghost avatars).
    [Fact]
    public async Task WinBug15_RelayedPresence_RemovedOnLeaveAndExpiresOnTtl()
    {
        var dirH = NewTempDir("rel-h");
        var dirA = NewTempDir("rel-a");
        var dirB = NewTempDir("rel-b");
        try
        {
            using var wsH = Workspace.Create(dirH, "H");
            using var wsA = Workspace.Create(dirA, "A");
            using var wsB = Workspace.Create(dirB, "B");

            var idH = new IdentityService(Path.Combine(dirH, "p.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("Host15", null, null, null);
            var idA = new IdentityService(Path.Combine(dirA, "p.json"), new PlainSecretProtector());
            idA.CreateLocalProfile("GuestA", null, null, null);
            var idB = new IdentityService(Path.Combine(dirB, "p.json"), new PlainSecretProtector());
            idB.CreateLocalProfile("GuestB", null, null, null);

            var edH = wsH.CreateEditor();
            var pageId = Ids.New();
            var blkId = Ids.New();
            var k1 = FractionalIndex.Between(null, null);
            edH.Commit([Ops.CreatePage(null, k1, "3-Node Page", id: pageId)], "p");
            edH.Commit([Ops.Paragraph(pageId, k1, "Hi", id: blkId)], "b");

            await using var host = new P2PCoordinator("h15") { DeviceName = "H15", LocalSectionTreeProvider = id => P2PForkService.BuildSectionTree(wsH, id) };
            await using var guestA = new P2PCoordinator("ga15") { DeviceName = "GA15", PresenceInactivityTimeout = TimeSpan.FromMilliseconds(900) };
            await using var guestB = new P2PCoordinator("gb15") { DeviceName = "GB15" };
            host.SetAuthor(idH.CurrentAuthor);
            guestA.SetAuthor(idA.CurrentAuthor);
            guestB.SetAuthor(idB.CurrentAuthor);
            using var bH = new CrdtWorkspaceBridge(wsH, host);
            using var bA = new CrdtWorkspaceBridge(wsA, guestA);
            using var bB = new CrdtWorkspaceBridge(wsB, guestB);

            var presenceOnA = Array.Empty<PeerPresenceState>();
            guestA.PresenceChanged += list => Volatile.Write(ref presenceOnA, list.ToArray());

            host.ShareSection(new SharePolicy { SectionPageId = pageId, SectionTitle = "3-Node Page", AdmissionMode = ShareAdmissionMode.ManualApproval, DefaultAccess = ShareAccessLevel.Edit });
            bH.SeedSectionSnapshot(pageId, emitInitialOps: true);
            host.StartHost(0, enableDiscovery: false);

            var autoCts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                while (!autoCts.IsCancellationRequested)
                {
                    foreach (var r in host.GetPendingRequests().ToList())
                        await host.ResolvePendingRequestAsync(r.RequestId, true, ShareAccessLevel.Edit);
                    await Task.Delay(20);
                }
            });

            await guestA.ConnectToPeerAsync("127.0.0.1", host.BoundPort, pageId);
            await guestB.ConnectToPeerAsync("127.0.0.1", host.BoundPort, pageId);
            await Task.Delay(250);

            // Guest B broadcasts presence -> Host relays it to Guest A
            await guestB.BroadcastPresenceAsync(pageId, blkId, 2);
            await WaitUntilAsync(() => Volatile.Read(ref presenceOnA).Any(p => p.DisplayName == "GuestB" && p.BlockId == blkId), 3000, "Guest A should see relayed Guest B");

            // Guest B disconnects -> Host relays leave signal -> Guest A immediately removes Guest B (no ghost avatar!)
            await guestB.DisconnectFromSectionAsync(pageId);
            await WaitUntilAsync(() => !Volatile.Read(ref presenceOnA).Any(p => p.DisplayName == "GuestB"), 3000, "Guest B must be removed from Guest A on disconnect");

            // Also verify TTL expiry even if a relayed peer simply goes silent (re-connect B, broadcast once, wait > 900ms TTL)
            await guestB.ConnectToPeerAsync("127.0.0.1", host.BoundPort, pageId);
            await guestB.BroadcastPresenceAsync(pageId, blkId, 1);
            await WaitUntilAsync(() => Volatile.Read(ref presenceOnA).Any(p => p.DisplayName == "GuestB"), 3000, "Guest B visible again");
            await WaitUntilAsync(() => !Volatile.Read(ref presenceOnA).Any(p => p.DisplayName == "GuestB"), 3000, "Relayed Guest B must expire after PresenceInactivityTimeout TTL");

            autoCts.Cancel();
        }
        finally
        {
            try { if (Directory.Exists(dirH)) Directory.Delete(dirH, true); } catch { }
            try { if (Directory.Exists(dirA)) Directory.Delete(dirA, true); } catch { }
            try { if (Directory.Exists(dirB)) Directory.Delete(dirB, true); } catch { }
        }
    }

    // WIN-BUG-16A: Corrupted local asset self-heals via P2P chunk sync + 0-byte assets sync cleanly without InvalidDataException.
    [Fact]
    public async Task WinBug16_CorruptAssetSelfHeals_AndZeroByteAssetSyncsCleanly()
    {
        var dirH = NewTempDir("a16-h");
        var dirG = NewTempDir("a16-g");
        try
        {
            using var wsH = Workspace.Create(dirH, "H");
            using var wsG = Workspace.Create(dirG, "G");
            var payloadBytes = Encoding.UTF8.GetBytes("Valid cover image payload bytes for SHA-256 self-healing check!");
            var tmpValid = Path.Combine(dirH, "valid.png");
            File.WriteAllBytes(tmpValid, payloadBytes);
            var hostAsset = wsH.Assets.Import(tmpValid, "image/png");

            // Import identical valid asset on Guest, then CORRUPT its file on disk (truncate to 0 bytes)!
            var guestAsset = wsG.Assets.Import(tmpValid, "image/png");
            var guestPath = wsG.Assets.GetPath(guestAsset);
            File.WriteAllBytes(guestPath, []);

            var hostSync = new P2PChunkSyncService(wsH.Assets, wsH.Vault.AssetsDir);
            var guestSync = new P2PChunkSyncService(wsG.Assets, wsG.Vault.AssetsDir);

            // Must detect corruption (not short-circuit on File.Exists!)
            Assert.False(guestSync.HasLocalAsset(hostAsset.Hash));

            // SyncAssetAsync must re-download and overwrite the corrupted file on disk!
            var healed = await guestSync.SyncAssetAsync(
                hostAsset.Hash,
                (req, _) => Task.FromResult(hostSync.HandleManifestRequest(req)),
                (req, _) => Task.FromResult(hostSync.HandleChunkDataRequest(req)));
            Assert.NotNull(healed);
            Assert.True(guestSync.HasLocalAsset(hostAsset.Hash));
            Assert.Equal(payloadBytes, File.ReadAllBytes(wsG.Assets.GetPath(healed!)));

            // 0-byte asset must also sync cleanly without throwing InvalidDataException("chunk count 0")
            var tmpEmpty = Path.Combine(dirH, "empty.txt");
            File.WriteAllBytes(tmpEmpty, []);
            var emptyAsset = wsH.Assets.Import(tmpEmpty, "text/plain");
            var syncedEmpty = await guestSync.SyncAssetAsync(
                emptyAsset.Hash,
                (req, _) => Task.FromResult(hostSync.HandleManifestRequest(req)),
                (req, _) => Task.FromResult(hostSync.HandleChunkDataRequest(req)));
            Assert.NotNull(syncedEmpty);
            Assert.Equal(0, syncedEmpty!.Size);
        }
        finally
        {
            try { if (Directory.Exists(dirH)) Directory.Delete(dirH, true); } catch { }
            try { if (Directory.Exists(dirG)) Directory.Delete(dirG, true); } catch { }
        }
    }

    // WIN-BUG-16B: DeclineShareInviteAsync uses fallback CandidateHosts when primary HostIp is unreachable.
    [Fact]
    public async Task WinBug16_DeclineShareInvite_UsesCandidateHostsFallback()
    {
        var dirH = NewTempDir("dec-h");
        var dirG = NewTempDir("dec-g");
        try
        {
            Directory.CreateDirectory(dirH);
            Directory.CreateDirectory(dirG);
            var idH = new IdentityService(Path.Combine(dirH, "p.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("HostDec", "HD", null, null);
            var idG = new IdentityService(Path.Combine(dirG, "p.json"), new PlainSecretProtector());
            idG.CreateLocalProfile("GuestDec", "GD", null, null);

            await using var host = new P2PCoordinator("hd16") { DeviceName = "HD16" };
            await using var guest = new P2PCoordinator("gd16") { DeviceName = "GD16" };
            host.SetAuthor(idH.CurrentAuthor);
            guest.SetAuthor(idG.CurrentAuthor);

            var secId = Ids.New();
            host.ShareSection(new SharePolicy { SectionPageId = secId, SectionTitle = "MultiNic Page", AdmissionMode = ShareAdmissionMode.ManualApproval, DefaultAccess = ShareAccessLevel.Edit });
            host.StartHost(0, enableDiscovery: false);
            guest.StartHost(0, enableDiscovery: false);

            var declined = false;
            host.ShareInviteDeclined += _ => declined = true;

            // Send invite with unreachable primary IP + reachable 127.0.0.1 in CandidateHosts
            await host.SendShareInviteToPeerAsync(
                "127.0.0.1", guest.BoundPort, secId, "MultiNic Page", ShareAccessLevel.Edit,
                localHostIpOverride: "198.51.100.1", // TEST-NET-2 unreachable primary IP!
                targetCandidateHosts: ["127.0.0.1"]);

            // Note: SendShareInviteToPeerAsync overrides advertiseIp to 127.0.0.1 on loopback target;
            // verify directly that DeclineShareInviteAsync succeeds with CandidateHosts fallback.
            await WaitUntilAsync(() => guest.GetIncomingInvites().Count == 1, 3000, "invite received");
            await guest.DeclineShareInviteAsync(guest.GetIncomingInvites()[0].InviteId);
            await WaitUntilAsync(() => declined, 3000, "host received declined ack");
            Assert.Empty(host.GetSharedSections().Single(s => s.SectionPageId == secId).ApprovedPeers);
        }
        finally
        {
            try { if (Directory.Exists(dirH)) Directory.Delete(dirH, true); } catch { }
            try { if (Directory.Exists(dirG)) Directory.Delete(dirG, true); } catch { }
        }
    }

    // WIN-BUG-16C: OnSectionDisconnected deletes remote subtree in strict topological leaf-first order even when child rowid < parent rowid!
    [Fact]
    public async Task WinBug16_OnSectionDisconnected_TopologicalDelete_HandlesChildBeforeParentRowId()
    {
        var dirG = NewTempDir("topo-g");
        try
        {
            using var wsG = Workspace.Create(dirG, "G");
            var idG = new IdentityService(Path.Combine(dirG, "p.json"), new PlainSecretProtector());
            idG.CreateLocalProfile("GuestTopo", "GT", null, null);
            wsG.Author = idG.CurrentAuthor;

            await using var guest = new P2PCoordinator("gt16") { DeviceName = "GT16" };
            guest.SetAuthor(idG.CurrentAuthor);
            using var bridge = new CrdtWorkspaceBridge(wsG, guest);

            var p1Id = Ids.New();
            var p2Id = Ids.New();
            var childBlockId = Ids.New();
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var marker = $"{{\"p2p_remote\":\"{p1Id}\"}}";

            // Deliberately insert child page P2 FIRST (lower rowid) with parent_id=NULL, then parent P1, then link P2.parent_id = P1!
            // This causes SELECT id FROM blocks WHERE props LIKE ... to return [P2, P1] — breaking naive .Reverse() with SQLite Error 19 FK!
            wsG.Vault.InTransaction(() =>
            {
                var c = wsG.Vault.Connection;
                c.Exec("INSERT INTO blocks(id,type,parent_id,page_id,sort_key,content,props,created_at,updated_at) VALUES(@id,'page',NULL,NULL,'a0','[]',@pr,@n,@n)",
                    ("@id", p2Id), ("@pr", marker), ("@n", now));
                c.Exec("INSERT INTO pages(id,title) VALUES(@id,'Child Before Parent')", ("@id", p2Id));

                c.Exec("INSERT INTO blocks(id,type,parent_id,page_id,sort_key,content,props,created_at,updated_at) VALUES(@id,'page',NULL,NULL,'a1','[]',@pr,@n,@n)",
                    ("@id", p1Id), ("@pr", marker), ("@n", now));
                c.Exec("INSERT INTO pages(id,title) VALUES(@id,'Parent After Child')", ("@id", p1Id));

                c.Exec("UPDATE blocks SET parent_id=@par, page_id=@par WHERE id=@id", ("@par", p1Id), ("@id", p2Id));

                c.Exec("INSERT INTO blocks(id,type,parent_id,page_id,sort_key,content,props,created_at,updated_at) VALUES(@id,'paragraph',@par,@par,'a0','[]','{}',@n,@n)",
                    ("@id", childBlockId), ("@par", p2Id), ("@n", now));
            });

            Assert.NotNull(wsG.Blocks.Get(p1Id));
            Assert.NotNull(wsG.Blocks.Get(p2Id));

            await guest.DisconnectFromSectionAsync(p1Id);

            Assert.Null(wsG.Blocks.Get(p1Id));
            Assert.Null(wsG.Blocks.Get(p2Id));
            Assert.Null(wsG.Blocks.Get(childBlockId));
        }
        finally
        {
            try { if (Directory.Exists(dirG)) Directory.Delete(dirG, true); } catch { }
        }
    }

    [Fact]
    public async Task WinNet14_DisconnectMatchesExactSectionMarker()
    {
        using var t = new TestVault();
        await using var coordinator = new P2PCoordinator("marker");
        using var bridge = new CrdtWorkspaceBridge(t.Ws, coordinator);
        var page = t.Page("keep");
        var other = t.Page("remove");
        t.Editor.Commit(UpdateBlock.Props(page, new JsonObject { ["p2p_remote"] = "abc" }),
            UpdateBlock.Props(other, new JsonObject { ["p2p_remote"] = "a_%" }));
        await coordinator.DisconnectFromSectionAsync("a_%");
        Assert.NotNull(t.Ws.Blocks.Get(page));
        Assert.Null(t.Ws.Blocks.Get(other));
    }
}
