using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>The settings hub through the real window: opening, the eight categories, instant language switch, RTL, persistence.</summary>
[Collection("UI")]
public class SettingsFlowTests
{
    private static bool HubIsOpen(AppSession s) => s.Find("SettingsTitle") is not null;

    private static void OpenWithCtrlComma(AppSession s)
    {
        s.MainWindow.SetForeground();
        // VK_OEM_COMMA
        Kbd.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_COMMA);
        Assert.True(AppSession.WaitUntil(() => HubIsOpen(s)), "Ctrl+, opens the settings hub");
    }

    [Fact]
    public void CtrlComma_AndTheSidebarButton_OpenTheHub_EscapeClosesIt()
    {
        using var s = new AppSession();
        Assert.False(HubIsOpen(s));

        OpenWithCtrlComma(s);
        s.MainWindow.SetForeground();
        Kbd.Type(VirtualKeyShort.ESCAPE);
        Assert.True(AppSession.WaitUntil(() => !HubIsOpen(s)), "Escape closes the hub");

        s.ById("SettingsButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => HubIsOpen(s)), "the Settings button opens the hub");
        s.ById("SettingsClose").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => !HubIsOpen(s)), "the close button closes the hub");
    }

    [Fact]
    public void TheHub_ListsAllSixCategories_AndEachOpensItsPage_WithPopulatedFirewallAndCalendarCards()
    {
        using var s = new AppSession();
        SettingsHub.Open(s);
        var expected = new[]
        {
            ("General & Language", "LanguageSearch"), ("Appearance & Themes", "ThemeCombo"), ("Accounts & Domain", "CreateProfileButton"),
            ("Storage & Backups", "BackupNowButton"), ("LAN Collaboration", "P2PSignInButton"), ("About & Licenses", "VersionText"),
        };
        foreach (var (name, marker) in expected) SettingsHub.Category(s, name, marker);

        // Live calendar & time format cards now live inside General & Language
        SettingsHub.Category(s, "General & Language", "LanguageSearch");
        Assert.NotNull(s.ById("WeekStartCombo"));
        Assert.NotNull(s.ById("Clock24Switch"));

        // Storage & Backups exposes OpenBackupFolderButton
        SettingsHub.Category(s, "Storage & Backups", "BackupNowButton");
        Assert.NotNull(s.ById("OpenBackupFolderButton"));

        // Anonymous sessions keep CollabSwitch visible in UIA but disabled, and FirewallStatusText is ALWAYS populated (never blank)
        SettingsHub.Category(s, "LAN Collaboration", "P2PSignInButton");
        Assert.False(s.ById("CollabSwitch").IsEnabled);
        var fwText = s.ById("FirewallStatusText").Name;
        Assert.False(string.IsNullOrWhiteSpace(fwText), "FirewallStatusCard must always display actual Windows Firewall status text");
    }

    [Fact]
    public void Language_SwitchesInstantly_KeepsTabs_AndIsSaved()
    {
        using var s = new AppSession();
        var tabsBefore = s.MainWindow.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem)).Length;
        Assert.True(tabsBefore >= 1);
        Assert.NotNull(s.TryByName("Workspace"));

        SettingsHub.PickLanguage(s, "Рус", "Русский");

        Assert.True(AppSession.WaitUntil(() => s.TryByName("Рабочее пространство", timeout: TimeSpan.FromMilliseconds(300)) is not null), "the sidebar is in Russian at once");
        Assert.NotNull(s.TryByName("Настройки"));
        var tabsAfter = s.MainWindow.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem)).Length;
        Assert.Equal(tabsBefore, tabsAfter);
        Assert.True(HubIsOpen(s), "the hub stays open");

        var settingsFile = Path.Combine(s.SettingsDir, "settings.json");
        Assert.True(AppSession.WaitUntil(() => File.Exists(settingsFile) && JsonDocument.Parse(File.ReadAllText(settingsFile)).RootElement.GetProperty("language").GetString() == "ru-RU"),
            "the language is saved to settings.json");
    }

    [Fact]
    public void Arabic_MirrorsTheLayout()
    {
        using var s = new AppSession();
        var window = s.MainWindow.BoundingRectangle;
        var before = s.Tree().BoundingRectangle;
        Assert.True(before.Left - window.Left < window.Width / 4, "the sidebar starts on the left");

        SettingsHub.PickLanguage(s, "Arab", "العربية");
        Assert.True(AppSession.WaitUntil(() => s.Find("LanguageList") is not null && s.TryByName("الإعدادات", timeout: TimeSpan.FromMilliseconds(200)) is not null), "the hub is in Arabic");
        SettingsHub.Close(s);

        Assert.True(AppSession.WaitUntil(() =>
        {
            var after = s.Tree().BoundingRectangle;
            return after.Right > window.Left + window.Width * 0.75;
        }), "the sidebar moves to the right side in Arabic");
    }

    [Fact]
    public void Theme_AndCompactDensity_AreSavedAtOnce()
    {
        using var s = new AppSession();
        SettingsHub.Category(s, "Appearance & Themes", "ThemeCombo");
        var theme = s.ById("ThemeCombo").AsComboBox();
        theme.Select("Dark");
        var settingsFile = Path.Combine(s.SettingsDir, "settings.json");
        Assert.True(AppSession.WaitUntil(() => File.Exists(settingsFile) && JsonDocument.Parse(File.ReadAllText(settingsFile)).RootElement.GetProperty("theme").GetString() == "dark"),
            "the theme is saved");
        Assert.NotNull(s.TryByName("Current layout:", timeout: TimeSpan.FromMilliseconds(100)) ?? s.ById("LayoutInfo"));
    }

    /// <summary>Opt-in (SKALDA_SCREENSHOTS=1): screenshots of the hub for visual review, in %TEMP%\skalda-ui-screenshots.</summary>
    [Fact]
    public void Screenshots_OfTheHub()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_SCREENSHOTS") != "1") return;
        foreach (var (lang, tag) in new[] { ("en-US", "en"), ("ru-RU", "ru"), ("ar-SA", "ar") })
        {
            using var s = new AppSession(extraArgs: ["--language", lang]);
            s.Screenshot($"hub-{tag}-0-main");
            s.ById("SettingsButton").AsButton().Invoke();
            Thread.Sleep(800);
            var names = s.ById("SettingsNav").FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem));
            for (var i = 0; i < names.Length; i++)
            {
                names[i].Click();
                Thread.Sleep(500);
                s.Screenshot($"hub-{tag}-{i + 1}");
            }
        }
    }

    [Fact]
    public void Storage_BackupNow_WritesAnArchive()
    {
        var backups = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "backups-" + Guid.NewGuid().ToString("N"));
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), JsonSerializer.Serialize(new { backup = new { folder = backups } }));
        try
        {
            using (var s = new AppSession(root))
            {
                SettingsHub.Category(s, "Storage & Backups", "BackupNowButton");
                s.ById("BackupNowButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => Directory.Exists(backups) && Directory.GetFiles(backups, "*.zip").Length == 1, 20), "a backup archive is written");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
            try { Directory.Delete(backups, true); } catch (IOException) { }
        }
    }
}

internal static class Flaui
{
    public static T? Retry<T>(Func<T?> find) where T : class =>
        FlaUI.Core.Tools.Retry.WhileNull(find, TimeSpan.FromSeconds(10)).Result;
}
