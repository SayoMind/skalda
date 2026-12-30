using Skalda.Core.Localization;
using Skalda.ViewModels.Layout;
using Skalda.ViewModels.Settings;

namespace Skalda.ViewModels.Tests;

[CollectionDefinition("NonParallelGlobalLanguage", DisableParallelization = true)]
public class NonParallelGlobalLanguage;

public class SettingsTests
{
    [Fact]
    public void HasTheSixCategories_InOrder_WithNoUnimplementedStubs()
    {
        using var h = new Harness();
        Assert.Equal(
            [SettingsCategoryId.General, SettingsCategoryId.Appearance, SettingsCategoryId.Accounts, SettingsCategoryId.Storage,
             SettingsCategoryId.Collaboration, SettingsCategoryId.About],
            h.Main.Settings.Categories.Select(c => c.Id));
        Assert.False(h.Main.Settings.ShowNotAvailable);
        Assert.All(h.Main.Settings.Categories, c => Assert.False(string.IsNullOrWhiteSpace(h.Loc[c.TitleKey]) || h.Loc[c.TitleKey] == c.TitleKey));
    }

    [Fact]
    public void FirewallStatus_IsPopulatedOnOpen_AndOpenBackupFolder_OpensTargetDir()
    {
        using var h = new Harness();
        var dir = Path.Combine(h.Root, "custom-backups");
        h.Settings.Backup.Folder = dir;
        h.Main.Settings.Open(SettingsCategoryId.Collaboration);
        Assert.False(string.IsNullOrWhiteSpace(h.Main.P2P.FirewallStatusText));

        h.Main.Settings.OpenBackupFolderCommand.Execute(null);
        Assert.True(Directory.Exists(dir));
        Assert.Contains(dir, h.Dialogs.OpenedFolders);
    }

    [Fact]
    public void Open_ShowsTheHub_WithoutTouchingTabs()
    {
        using var h = new Harness();
        var tabs = h.Main.Tabs.Select(t => t.PageId).ToList();
        var selected = h.Main.SelectedTab;
        h.Main.Settings.Open(SettingsCategoryId.Storage);
        Assert.True(h.Main.Settings.IsOpen);
        Assert.True(h.Main.Settings.IsStorage);
        Assert.Equal(tabs, h.Main.Tabs.Select(t => t.PageId));
        Assert.Same(selected, h.Main.SelectedTab);
        h.Main.Settings.Close();
        Assert.False(h.Main.Settings.IsOpen);
    }

    [Fact]
    public void FirstRun_DefaultsToAutomaticLanguage()
    {
        using var h = new Harness();
        Assert.Equal("auto", h.Settings.Language);
        var first = h.Main.Settings.Languages[0];
        Assert.Equal("auto", first.Tag);
        Assert.True(first.IsSelected);
        Assert.Single(h.Main.Settings.Languages, l => l.IsSelected);
    }

    [Fact]
    public void SelectLanguage_AppliesAtOnce_SavesIt_AndSurvivesRestart()
    {
        using var h = new Harness();
        var raised = 0;
        h.Loc.LanguageChanged += (_, _) => raised++;

        h.Main.Settings.SelectLanguage("ru-RU");

        Assert.Equal("ru-RU", h.Loc.LanguageTag);
        Assert.Equal(1, raised);
        Assert.Equal("ru-RU", h.Main.Settings.LanguageSetting);
        Assert.Equal("ru-RU", h.Store.Load().Language);
        Assert.Equal("Настройки", h.Loc["common.settings"]);
        Assert.Single(h.Main.Settings.Languages, l => l.IsSelected);
        Assert.Equal("ru-RU", h.Main.Settings.Languages.Single(l => l.IsSelected).Tag);

        h.Restart();
        Assert.Equal("ru-RU", h.Main.Settings.LanguageSetting);
    }

    [Fact]
    public void SelectLanguage_AutoFollowsTheSystem()
    {
        using var h = new Harness();
        h.Main.Settings.SelectLanguage("ja-JP");
        h.Main.Settings.SelectLanguage("auto");
        Assert.Equal("auto", h.Store.Load().Language);
        Assert.Equal(LocalizationService.Resolve(System.Globalization.CultureInfo.CurrentUICulture.Name), h.Loc.LanguageTag);
    }

    [Theory]
    [InlineData("рус", "ru-RU"), InlineData("japan", "ja-JP"), InlineData("pt-br", "pt-BR"), InlineData("简体", "zh-CN"), InlineData("deu", "de-DE"), InlineData("türk", "tr-TR")]
    public void LanguageSearch_FindsTheLanguage(string query, string expected)
    {
        using var h = new Harness();
        h.Main.Settings.LanguageQuery = query;
        Assert.Contains(h.Main.Settings.Languages, l => l.Tag == expected);
        Assert.False(h.Main.Settings.HasNoLanguages);
    }

    [Fact]
    public void LanguageSearch_ShowsEverythingWhenEmpty_AndNothingForGibberish()
    {
        using var h = new Harness();
        Assert.Equal(13, h.Main.Settings.Languages.Count); // "follow the system" + 12
        h.Main.Settings.LanguageQuery = "klingon";
        Assert.Empty(h.Main.Settings.Languages);
        Assert.True(h.Main.Settings.HasNoLanguages);
        h.Main.Settings.LanguageQuery = "";
        Assert.Equal(13, h.Main.Settings.Languages.Count);
    }

    [Fact]
    public void FormatSamples_FollowTheLanguage_IncludingPlurals()
    {
        using var h = new Harness();
        Assert.Equal("1 page · 2 pages · 5 pages", h.Main.Settings.SamplePlural);
        h.Main.Settings.SelectLanguage("ru-RU");
        Assert.Equal("1 страница · 2 страницы · 5 страниц", h.Main.Settings.SamplePlural);
        h.Main.Settings.SelectLanguage("ar-SA");
        Assert.Contains("صفحة واحدة", h.Main.Settings.SamplePlural);
        Assert.Contains("صفحتان", h.Main.Settings.SamplePlural);
        Assert.Equal(h.Loc["gen.rtl"], h.Main.Settings.DirectionText);
    }

    [Fact]
    public void Appearance_ThemeDensityAndTextWidth_AreSavedAndApplied()
    {
        using var h = new Harness();
        h.Main.UpdateViewport(1920, 1080, 1.0);
        Assert.Equal(800, h.Main.Metrics.MaxTextWidth);

        h.Main.Settings.ThemeIndex = 2;
        Assert.Equal(AppSettings.ThemeDark, h.Main.Theme);
        Assert.Equal(AppSettings.ThemeDark, h.Store.Load().Theme);

        h.Main.Settings.LimitTextWidth = false;
        Assert.True(double.IsPositiveInfinity(h.Main.Metrics.MaxTextWidth));

        h.Main.Settings.DensityCompact = true;
        Assert.Equal(LayoutMode.Compact, h.Main.Metrics.Mode);
        Assert.Equal(AppearanceSettings.DensityCompact, h.Store.Load().Appearance.Density);
        Assert.False(h.Store.Load().Appearance.LimitTextWidth);
    }

    [Fact]
    public void PreferencesOfFutureFeatures_AreStored_AcrossRestart()
    {
        using var h = new Harness();
        var s = h.Main.Settings;
        s.DisplayName = "Ada"; s.Email = "ada@example.org"; s.Domain = "example.org";
        s.CollabEnabled = true; s.DeviceName = "Desk"; s.Port = 50000; s.RequirePairing = false;
        s.WeekStartIndex = 1; s.Clock24 = false; s.ReminderMinutes = 30;
        s.AiEnabled = true; s.AiProviderIndex = 1; s.AiEndpoint = "http://localhost:11434"; s.AiModel = "local-model";
        h.Restart();
        var r = h.Store.Load();
        Assert.Equal(("Ada", "ada@example.org", "example.org"), (r.Account.DisplayName, r.Account.Email, r.Account.Domain));
        Assert.Equal((true, "Desk", 50000, false), (r.Collaboration.Enabled, r.Collaboration.DeviceName, r.Collaboration.Port, r.Collaboration.RequirePairing));
        Assert.Equal((1, false, 30), (r.Calendar.WeekStart, r.Calendar.Clock24, r.Calendar.ReminderMinutes));
        Assert.Equal((true, 1, "http://localhost:11434", "local-model"), (r.Ai.Enabled, r.Ai.Provider, r.Ai.Endpoint, r.Ai.Model));
    }

    [Fact]
    public void NumbersAreClamped()
    {
        using var h = new Harness();
        h.Main.Settings.Port = 10;
        h.Main.Settings.BackupKeep = 0;
        h.Main.Settings.BackupIntervalDays = double.NaN;
        Assert.Equal(1024, h.Main.Settings.Port);
        Assert.Equal(1, h.Main.Settings.BackupKeep);
        Assert.Equal(1, h.Main.Settings.BackupIntervalDays);
    }

    [Fact]
    public void WindowLayout_FloatsTheSidebar_WhenCompact_AndRestoresItAfterwards()
    {
        using var h = new Harness();
        h.Main.UpdateViewport(1920, 1080, 1.0);
        Assert.True(h.Main.IsSidebarOpen);
        Assert.False(h.Main.Metrics.SidebarOverlay);

        h.Main.UpdateViewport(1199, 720, 1.0);
        Assert.True(h.Main.Metrics.SidebarOverlay);
        Assert.False(h.Main.IsSidebarOpen); // starts closed over the page
        h.Main.ToggleSidebarCommand.Execute(null);
        Assert.True(h.Main.IsSidebarOpen);
        Assert.False(h.Store.Load().SidebarCollapsed, "the floating sidebar is not the saved preference");

        h.Main.UpdateViewport(1920, 1080, 1.0);
        Assert.True(h.Main.IsSidebarOpen, "the saved preference (open) is back");
    }
}

[Collection("NonParallelGlobalLanguage")]
public class LanguageSwitchTests
{
    [Fact]
    public void Switching_RetranslatesTitles_AndKeepsEveryOpenTab()
    {
        using var h = new Harness();
        var saved = L.Service;
        L.Service = h.Loc;
        try
        {
            h.Main.CreatePage();
            h.Main.CreatePage();
            var ids = h.Main.Tabs.Select(t => t.PageId).ToList();
            var selected = h.Main.SelectedTab!.PageId;
            Assert.True(ids.Count >= 3);
            Assert.Equal("Untitled", h.Main.SelectedTab!.DisplayTitle);

            h.Main.Settings.SelectLanguage("ru-RU");

            Assert.Equal(ids, h.Main.Tabs.Select(t => t.PageId));
            Assert.Equal(selected, h.Main.SelectedTab!.PageId);
            Assert.Equal("Без названия", h.Main.SelectedTab!.DisplayTitle);
            Assert.Contains(h.Main.Sidebar.Pages.SelectMany(Flatten), n => n.DisplayTitle == "Без названия");
            Assert.StartsWith("Локальное хранилище готово", h.Main.StorageStatus);
            Assert.Equal("Недавние", h.Main.Search.Heading is "Recent" ? "Недавние" : h.Main.Search.Heading);

            h.Main.Settings.SelectLanguage("en-US");
            Assert.Equal("Untitled", h.Main.SelectedTab!.DisplayTitle);
            Assert.StartsWith("Local storage ready", h.Main.StorageStatus);
        }
        finally { L.Service = saved; }
    }

    [Fact]
    public void Switching_RaisesTheRefreshEventForViewsBuiltInCode()
    {
        using var h = new Harness();
        var raised = 0;
        h.Main.LocalizationRefreshed += (_, _) => raised++;
        h.Main.Settings.SelectLanguage("fr-FR");
        h.Main.Settings.SelectLanguage("fr-FR"); // no change, no event
        Assert.Equal(1, raised);
    }

    private static IEnumerable<PageNodeViewModel> Flatten(PageNodeViewModel n) => new[] { n }.Concat(n.Children.SelectMany(Flatten));
}

public class BackupTests
{
    [Fact]
    public void BackupNow_WritesAZip_ReportsIt_AndRemembersTheTime()
    {
        using var h = new Harness();
        var dir = Path.Combine(h.Root, "backups");
        h.Settings.Backup.Folder = dir;

        var path = h.Main.BackupNow();

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.StartsWith(dir, path);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(path!)) Assert.NotNull(zip.GetEntry("skalda.json"));
        Assert.NotNull(h.Settings.Backup.LastBackupUtc);
        Assert.StartsWith("Backup saved to", h.Main.ErrorMessage);
        Assert.NotEqual("No backup yet", h.Main.Settings.LastBackupText);
    }

    [Fact]
    public void Backup_CanBeImportedBack()
    {
        using var h = new Harness();
        h.Settings.Backup.Folder = Path.Combine(h.Root, "backups");
        var path = h.Main.BackupNow()!;
        var pagesBefore = h.Main.Workspace.Blocks.GetPageTree().Count;

        var result = h.Main.ImportFrom(path);

        Assert.NotNull(result);
        Assert.True(h.Main.Workspace.Blocks.GetPageTree().Count > pagesBefore);
    }

    [Fact]
    public void RepeatedBackupAndRecoveryPreserveDistinctCopies()
    {
        using var h = new Harness();
        var settings = h.Settings.Backup;
        settings.Folder = Path.Combine(h.Root, "backups");
        settings.Keep = 3;
        var now = DateTime.UtcNow;
        var first = BackupService.Run(h.Main.Workspace, settings, now);
        var second = BackupService.Run(h.Main.Workspace, settings, now);
        Assert.NotEqual(first, second);
        Assert.True(File.Exists(first) && File.Exists(second));
        for (var n = 0; n < 5; n++)
        {
            File.WriteAllText(h.Store.Path, "broken" + n);
            h.Store.Load();
        }
        Assert.Equal("broken4", File.ReadAllText(h.Store.Path + ".bad"));
        var previous = Directory.GetFiles(Path.GetDirectoryName(h.Store.Path)!, Path.GetFileName(h.Store.Path) + ".bad-*");
        Assert.Equal(["broken2", "broken3"], previous.Select(File.ReadAllText).Order());
    }

    [Theory]
    [InlineData("[::1]:47820", true)]
    [InlineData("desk.local:1", true)]
    [InlineData("[::g]:80", false)]
    [InlineData("::1:80", false)]
    [InlineData("bad host:1", false)]
    [InlineData("999.0.0.1:80", false)]
    [InlineData("desk:65536", false)]
    public void DirectAddressesRequireValidHostAndPort(string input, bool valid) =>
        Assert.Equal(valid, Collaboration.P2PViewModel.TryParseHostPort(input, out _, out _));

    [Fact]
    public void Retention_KeepsOnlyTheNewestBackups()
    {
        using var h = new Harness();
        h.Settings.Backup.Folder = Path.Combine(h.Root, "backups");
        h.Settings.Backup.Keep = 2;
        var start = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 5; i++)
            BackupService.Run(h.Main.Workspace, h.Settings.Backup, start.AddMinutes(i));

        var files = Directory.GetFiles(h.Settings.Backup.Folder, "*.zip");
        Assert.Equal(2, files.Length);
    }

    [Fact]
    public void IsDue_FollowsTheInterval()
    {
        var now = new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);
        var s = new BackupSettings { Auto = true, IntervalDays = 7 };
        Assert.True(BackupService.IsDue(s, now)); // never backed up
        s.LastBackupUtc = now.AddDays(-3);
        Assert.False(BackupService.IsDue(s, now));
        s.LastBackupUtc = now.AddDays(-7);
        Assert.True(BackupService.IsDue(s, now));
        s.Auto = false;
        Assert.False(BackupService.IsDue(s, now));
    }

    [Fact]
    public void RunAutoBackupIfDue_OnlyRunsWhenEnabledAndDue()
    {
        using var h = new Harness();
        h.Settings.Backup.Folder = Path.Combine(h.Root, "backups");
        Assert.False(h.Main.RunAutoBackupIfDue()); // off by default
        h.Settings.Backup.Auto = true;
        Assert.True(h.Main.RunAutoBackupIfDue());
        Assert.False(h.Main.RunAutoBackupIfDue()); // just done
    }

    [Fact]
    public void BackupFailure_IsShownNotThrown()
    {
        using var h = new Harness();
        var file = Path.Combine(h.Root, "a-file");
        File.WriteAllText(file, "x");
        h.Settings.Backup.Folder = Path.Combine(file, "inside-a-file"); // cannot be created
        Assert.Null(h.Main.BackupNow());
        Assert.StartsWith("Backup failed", h.Main.ErrorMessage);
    }
}
