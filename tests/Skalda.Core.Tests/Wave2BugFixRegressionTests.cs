using System.Net.NetworkInformation;
using System.Text.Json.Nodes;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.Core.Localization;
using Skalda.Core.Model;
using Skalda.Core.P2P;
using Skalda.Core.Saving;
using Skalda.Core.Session;
using Skalda.Core.Storage;
using Skalda.Core.Theming;
using Xunit;

namespace Skalda.Core.Tests;

[CollectionDefinition("AmbientLanguage", DisableParallelization = true)]
public sealed class AmbientLanguageCollection;

[Collection("AmbientLanguage")]
public sealed class Wave2BugFixRegressionTests
{
    [Fact]
    public void WinUi07_RussianDatabaseDefaultsUseStableGroupIds()
    {
        var before = L.Service;
        try
        {
            L.Service = new LocalizationService("ru-RU");
            using var t = new TestVault();
            var db = t.Ws.Databases;
            var id = db.CreateDatabase(t.Editor, null, t.Ws.Blocks.KeyAtEnd(null), "Задачи").DatabaseId;
            Assert.Equal("Имя", db.GetProperties(id).Single().Name);
            var status = db.AddProperty(t.Editor, id, "Статус", Skalda.Core.Databases.PropertyTypes.Status);
            var options = db.GetProperty(status)!.Options;
            Assert.Equal(["Не начато", "В работе", "Готово"], options.Select(o => o.Name));
            Assert.Equal(["to_do", "in_progress", "complete"], options.Select(o => o.Group));
        }
        finally { L.Service = before; }
    }

    [Fact]
    public void WinBug09_PageActionsScrimPalette_GuaranteedWcagAaOnAll30CoversBothThemes()
    {
        Assert.Equal(30, ConceptACovers.All.Count);
        foreach (var dark in new[] { false, true })
        {
            var c = HeaderPlates.ScrimColor(dark);
            var alpha = HeaderPlates.ScrimOpacity(dark);
            var overDark = Wcag.CompositeOver(c, alpha, new Rgb(0, 0, 0));
            var overLight = Wcag.CompositeOver(c, alpha, new Rgb(255, 255, 255));
            var ink = AdaptiveContrastEngine.SelectBestInk([overDark, overLight], Wcag.AaNormalText);

            foreach (var cover in ConceptACovers.All)
            {
                var band = ConceptACovers.SampleTabBand(cover, 8);
                foreach (var sample in band)
                {
                    var compositedPlate = Wcag.CompositeOver(c, alpha, sample);
                    var ratio = Wcag.Contrast(ink, compositedPlate);
                    Assert.True(ratio >= Wcag.AaNormalText,
                        $"Cover '{cover.Slug}' (dark={dark}) contrast {ratio:F2}:1 fell below WCAG AA 4.5:1.");
                }
            }
        }
    }

    [Fact]
    public void WinBug14_ConceptAAccents_All8PresetsAndCustomHex_ResolveWithWcagAaAndHarmonize()
    {
        Assert.Equal(8, ConceptATokens.Accents.Count);
        foreach (var preset in ConceptATokens.Accents)
        {
            Assert.Equal(preset.Id, ConceptATokens.NormalizeAccentId(preset.Id.ToUpperInvariant()));
            foreach (var dark in new[] { false, true })
            {
                var stops = ConceptATokens.ResolveAccentStops(preset.Id, dark);
                var sheet = ConceptATokens.ForTheme(dark).Sheet;
                Assert.True(Wcag.Contrast(stops.OnAccent, stops.Fill) >= Wcag.AaNormalText);
                Assert.True(Wcag.Contrast(stops.TextOnSheet, sheet) >= Wcag.AaNormalText);
            }
        }

        Assert.Equal("custom:#12AB89", ConceptATokens.NormalizeAccentId("custom:#12ab89"));
        Assert.Equal("custom:#12AB89", ConceptATokens.NormalizeAccentId("#12ab89"));
        Assert.Equal("cranberry", ConceptATokens.NormalizeAccentId("not-a-color"));

        foreach (var dark in new[] { false, true })
        {
            var custom = ConceptATokens.ResolveAccentStops("custom:#FFE066", dark);
            var sheet = ConceptATokens.ForTheme(dark).Sheet;
            Assert.True(Wcag.Contrast(custom.Fill, sheet) >= 4.9);
            Assert.True(Wcag.Contrast(custom.OnAccent, custom.Fill) >= Wcag.AaNormalText);

            // Complementary clash (cranberry ~18 deg on ocean ~205 deg, deltaH ~173 deg) dampens chroma while maintaining >= 4.8:1
            var ocean = PageColors.Adapt("ocean", dark)!;
            var oceanHue = ColorSpace.ToOklch(ocean.Background).H;
            var rawCranberry = ConceptATokens.ResolveAccentStops("cranberry", dark).Fill;
            var harmonized = AdaptiveContrastEngine.HarmonizePageAccent(rawCranberry, ocean.Background, oceanHue, dark);
            Assert.True(Wcag.Contrast(harmonized, ocean.Background) >= 4.8);
            Assert.True(ColorSpace.ToOklch(harmonized).C < ColorSpace.ToOklch(rawCranberry).C);
        }
    }

    [Fact]
    public void WinBug20_QueryEngineGroup_LocalizesCheckboxEmptyAndWeekLabels()
    {
        var prevLoc = L.Service;
        var dir = Path.Combine(Path.GetTempPath(), "skalda-winbug20-" + Guid.NewGuid().ToString("N"));
        try
        {
            L.Service = new LocalizationService("ru-RU");
            using var ws = Workspace.Create(dir, "Test");
            var ed = new Editor(ws, 100);
            var db = ws.Databases;
            var info = db.CreateDatabase(ed, null, "V", "Tasks");
            var doneId = db.AddProperty(ed, info.DatabaseId, "Готово", PropertyTypes.Checkbox);
            var whenId = db.AddProperty(ed, info.DatabaseId, "Дата", PropertyTypes.Date);
            var tagId = db.AddProperty(ed, info.DatabaseId, "Тег", PropertyTypes.Select);

            var r1 = db.CreateRow(ed, info.DatabaseId, "One");
            db.SetValue(ed, r1, doneId, Cells.Checkbox(true));
            db.SetValue(ed, r1, whenId, Cells.Date(new DateTime(2026, 6, 10)));

            var byCheck = db.Query(info.DatabaseId, new ViewConfig { Group = new GroupSpec { Property = doneId } });
            Assert.Contains(byCheck.Groups!, g => g.Label == L.T("db.group.unchecked"));
            Assert.Contains(byCheck.Groups!, g => g.Label == L.T("db.group.checked"));

            var byTag = db.Query(info.DatabaseId, new ViewConfig { Group = new GroupSpec { Property = tagId } });
            Assert.Contains(byTag.Groups!, g => g.Label == L.T("db.group.empty", "Тег"));

            var byWeek = db.Query(info.DatabaseId, new ViewConfig { Group = new GroupSpec { Property = whenId, Granularity = "week" } });
            Assert.Contains(byWeek.Groups!, g => g.Label.StartsWith("Неделя с ", StringComparison.Ordinal));
        }
        finally
        {
            L.Service = prevLoc;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class TrackingScheduler : ISaveScheduler
    {
        public int Created { get; private set; }
        public int Disposed { get; private set; }
        public Action? LastCallback { get; private set; }

        public IDisposable Schedule(TimeSpan delay, Action callback)
        {
            Created++;
            LastCallback = callback;
            return new Handle(this);
        }

        private sealed class Handle(TrackingScheduler owner) : IDisposable
        {
            private bool _done;
            public void Dispose()
            {
                if (_done) return;
                _done = true;
                owner.Disposed++;
            }
        }
    }

    [Fact]
    public void WinBug21A_DebouncerFire_DisposesScheduledHandle()
    {
        var sched = new TrackingScheduler();
        var fired = 0;
        using var d = new Debouncer(sched, TimeSpan.FromMilliseconds(50), () => fired++);
        d.Request();
        Assert.Equal(1, sched.Created);
        Assert.Equal(0, sched.Disposed);

        sched.LastCallback!();
        Assert.Equal(1, fired);
        Assert.Equal(1, sched.Disposed);
    }

    [Fact]
    public void WinBug21B_ListFilter_ContainsAndDoesNotContain_AreStrictlySymmetric()
    {
        var list = new ListValue([Value.OfText("High Priority"), Value.OfText("Backend")]);
        var arg = JsonValue.Create("High");
        var now = new DateTime(2026, 6, 10);

        Assert.True(Filters.Test(list, FilterOps.Contains, arg, now));
        Assert.False(Filters.Test(list, FilterOps.DoesNotContain, arg, now));
        Assert.False(Filters.Test(list, FilterOps.Contains, JsonValue.Create("Missing"), now));
        Assert.True(Filters.Test(list, FilterOps.DoesNotContain, JsonValue.Create("Missing"), now));
    }

    [Fact]
    public async Task WinBug21C_AuthorizedAssetCache_AvoidsRepeatedFullSectionScans()
    {
        var hostDir = Path.Combine(Path.GetTempPath(), "skalda-winbug21c-h-" + Guid.NewGuid().ToString("N"));
        var guestDir = Path.Combine(Path.GetTempPath(), "skalda-winbug21c-g-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(hostDir);
            Directory.CreateDirectory(guestDir);
            using var hostWs = Workspace.Create(hostDir, "Host");
            using var guestWs = Workspace.Create(guestDir, "Guest");
            var ed = new Editor(hostWs, 100);
            var pageId = Ids.New();
            ed.Commit([Ops.CreatePage(null, "V", "Asset Cache Test", id: pageId)], "create page");

            var bigData = new byte[200 * 1024]; // 4 chunks of 64 KB
            new Random(42).NextBytes(bigData);
            var bigPath = Path.Combine(hostDir, "cover.bin");
            File.WriteAllBytes(bigPath, bigData);
            var asset = hostWs.Assets.Import(bigPath, "application/octet-stream");

            var idH = new IdentityService(Path.Combine(hostDir, "profiles.json"), new PlainSecretProtector());
            idH.CreateLocalProfile("Host", "H", null, null);
            var idG = new IdentityService(Path.Combine(guestDir, "profiles.json"), new PlainSecretProtector());
            idG.CreateLocalProfile("Guest", "G", null, null);

            var providerCalls = 0;
            await using var host = new P2PCoordinator("cache-host") { DeviceName = "HostPC", ChunkSync = new P2PChunkSyncService(hostWs.Assets, hostWs.Vault.AssetsDir) };
            host.SetAuthor(idH.CurrentAuthor);
            host.LocalSectionAssetHashesProvider = _ =>
            {
                Interlocked.Increment(ref providerCalls);
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase) { asset.Hash };
            };

            await using var guest = new P2PCoordinator("cache-guest") { DeviceName = "GuestPC", ChunkSync = new P2PChunkSyncService(guestWs.Assets, guestWs.Vault.AssetsDir) };
            guest.SetAuthor(idG.CurrentAuthor);

            host.StartHost(0, enableDiscovery: false);
            host.ShareSection(new SharePolicy
            {
                SectionPageId = pageId,
                SectionTitle = "Asset Cache Test",
                IncludeSubpages = false,
                DefaultAccess = ShareAccessLevel.Edit,
                AdmissionMode = ShareAdmissionMode.ManualApproval,
            });
            host.AccessRequested += req => _ = host.ResolvePendingRequestAsync(req.RequestId, true, ShareAccessLevel.Edit);

            await guest.ConnectToPeerAsync("127.0.0.1", host.BoundPort, pageId);
            var synced = await guest.DownloadAssetFromSectionAsync(pageId, asset.Hash);
            Assert.True(synced);
            Assert.True(guest.ChunkSync!.HasLocalAsset(asset.Hash));
            // Manifest + 4 chunks = 5 auth checks, yet provider is only scanned ONCE thanks to the cache!
            Assert.Equal(1, providerCalls);
        }
        finally
        {
            try { Directory.Delete(hostDir, true); } catch { }
            try { Directory.Delete(guestDir, true); } catch { }
        }
    }

    [Fact]
    public void WinBug24A_VpnClassifier_DoesNotFlagHyperVOrWslPropVirtualAsVpn()
    {
        var noVpn = P2PNetworkInterfaceHelper.ClassifyAndOrderEndpoints(
        [
            new NetworkAdapterCandidate("Wi-Fi", "Intel(R) Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211, (int)NetworkInterfaceType.Wireless80211, ["192.168.1.50"], true),
            new NetworkAdapterCandidate("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, P2PNetworkInterfaceHelper.IfTypePropVirtual, ["172.24.0.1"], false),
            new NetworkAdapterCandidate("Teredo Tunneling Pseudo-Interface", "Microsoft Teredo Tunneling Adapter", NetworkInterfaceType.Tunnel, (int)NetworkInterfaceType.Tunnel, ["10.200.0.1"], false),
        ]);
        Assert.False(noVpn.IsVpnActive);
        Assert.Equal("192.168.1.50", noVpn.PrimaryIp);

        var withVpn = P2PNetworkInterfaceHelper.ClassifyAndOrderEndpoints(
        [
            new NetworkAdapterCandidate("Wi-Fi", "Intel(R) Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211, (int)NetworkInterfaceType.Wireless80211, ["192.168.1.50"], true),
            new NetworkAdapterCandidate("AmneziaWG", "Wintun Userspace Tunnel", NetworkInterfaceType.Unknown, P2PNetworkInterfaceHelper.IfTypePropVirtual, ["10.8.0.2"], true),
        ]);
        Assert.True(withVpn.IsVpnActive);
        Assert.Equal("192.168.1.50", withVpn.PrimaryIp);
    }

    [Fact]
    public void WinBug24B_LegacyPatternCover_DeterministicHashAndCoverTone()
    {
        var first = ConceptACovers.ResolveOrFallback("pattern:dots");
        var second = ConceptACovers.ResolveOrFallback("pattern:dots");
        Assert.NotNull(first);
        Assert.Equal(first!.Id, second!.Id);

        // Verify deterministic FNV-1a index
        uint h = 2166136261u;
        foreach (var ch in "pattern:dots") { h ^= ch; h *= 16777619u; }
        Assert.Equal(ConceptACovers.All[(int)(h % (uint)ConceptACovers.All.Count)].Id, first.Id);

        var tone = CoverToneAnalyzer.ForValue("pattern:dots");
        Assert.NotNull(tone);
        Assert.InRange(tone!.Value.Mean, 0.0, 1.0);
    }

    [Fact]
    public void WinBug24C_QueryEngineGroup_HandlesDuplicateSpecOrder_AndDeletedOptionRows()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skalda-winbug24c-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var ws = Workspace.Create(dir, "Test");
            var ed = new Editor(ws, 100);
            var db = ws.Databases;
            var info = db.CreateDatabase(ed, null, "V", "Board");
            var optA = new SelectOption("opt-a", "Open", "blue");
            var optB = new SelectOption("opt-b", "Closed", "green");
            var statusId = db.AddProperty(ed, info.DatabaseId, "Status", PropertyTypes.Select, PropertyConfig.Options([optA, optB]));

            var r1 = db.CreateRow(ed, info.DatabaseId, "Active row");
            var r2 = db.CreateRow(ed, info.DatabaseId, "Orphaned option row");
            db.SetValue(ed, r1, statusId, Cells.Option("opt-a"));
            // Simulate a row referencing an option that was later removed from property config
            db.SetValue(ed, r2, statusId, Cells.Option("opt-b"));
            db.UpdatePropertyConfig(ed, statusId, PropertyConfig.Options([optA]));

            // Duplicate keys in GroupSpec.Order must not throw, and orphaned option row must not vanish
            var cfg = new ViewConfig { Group = new GroupSpec { Property = statusId, Order = ["opt-b", "opt-b", "opt-a"] } };
            var res = db.Query(info.DatabaseId, cfg);
            Assert.NotNull(res.Groups);
            var totalRows = res.Groups!.Sum(g => g.Rows.Count);
            Assert.Equal(2, totalRows);
            Assert.Contains(res.Groups!, g => g.Key == "" && g.Rows.Any(r => r.PageId == r2));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void WinBug24D_Localization_SettingsNotAvailable_HasNoPreAlphaText()
    {
        foreach (var lang in LocalizationService.SupportedLanguages)
        {
            var loc = new LocalizationService(lang.Tag);
            var text = loc["settings.notAvailable"];
            Assert.DoesNotContain("pre-alpha", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("пре-альфа", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
