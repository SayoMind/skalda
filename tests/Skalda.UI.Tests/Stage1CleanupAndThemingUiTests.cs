using System.Drawing;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>
/// Stage 1 live UI Automation verification:
/// 1) 3 consecutive cycles of opening/closing Settings &amp; Search via real mouse clicks (×, Esc, scrim outside,
///    Templates, Trash, Settings) proving zero sticking in LeftActivityRail.
/// 2) Live Theme switching (Dark -> Light -> Dark) + Concept A Accent switching (Cranberry -> Pine Moss -> Ochre),
///    unified ShareDialog ("Рядом и сеть") without gear button, compact LanguageCombo, unclipped Settings buttons,
///    and screenshot capture to SKALDA_VERIFY_SHOTS_DIR for human visual inspection.
/// </summary>
[Collection("UI")]
public sealed class Stage1CleanupAndThemingUiTests
{
    private static void ClickCenter(AutomationElement el)
    {
        var r = el.BoundingRectangle;
        Assert.True(r.Width >= 24 && r.Height >= 24, $"Control '{el.Properties.AutomationId.ValueOrDefault}' has collapsed hit box {r}");
        Mouse.Click(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2));
    }

    [Fact]
    public void GalleryAndNetwork_DismissFromCaptionScrim()
    {
        using var s = new AppSession();
        foreach (var (button, marker) in new[] { ("TemplatesButton", "TemplateGallery"), ("RailP2PButton", "UnifiedNetworkPanel") })
        {
            s.ById(button).AsButton().Invoke();
            SettingsHub.Settled(s, marker);
            var bounds = s.MainWindow.BoundingRectangle;
            FlaUI.Core.Input.Mouse.Click(new System.Drawing.Point(bounds.Left + 110, bounds.Top + 22));
            Assert.True(AppSession.WaitUntil(() => s.Find(marker) is null, 5), marker);
        }
    }

    [Fact]
    public void SettingsAndSearch_ReopenAndCloseReliably_Across3ConsecutiveCycles_InAnyCombination()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 8));
        Thread.Sleep(450);

        for (var cycle = 1; cycle <= 3; cycle++)
        {
            // 1. Settings -> close via ×
            ClickCenter(s.ById("SettingsButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsTitle") is not null, 5), $"Cycle {cycle}: Settings opened (1)");
            SettingsHub.Settled(s, "SettingsClose");
            ClickCenter(s.ById("SettingsClose"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsTitle") is null, 5), $"Cycle {cycle}: Settings closed via ×");
            Thread.Sleep(240);

            // 2. Settings -> close via Esc
            ClickCenter(s.ById("SettingsButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsTitle") is not null, 5), $"Cycle {cycle}: Settings reopened (2)");
            Thread.Sleep(200);
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsTitle") is null, 5), $"Cycle {cycle}: Settings closed via Esc");
            Thread.Sleep(240);

            // 3. Search -> close via outside scrim click
            ClickCenter(s.ById("SidebarSearchButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is not null, 5), $"Cycle {cycle}: Search opened (1)");
            Thread.Sleep(220);
            var win = s.MainWindow.BoundingRectangle;
            Mouse.Click(new Point(win.Left + 24, win.Bottom - 24));
            Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is null, 5), $"Cycle {cycle}: Search closed via outside click");
            Thread.Sleep(240);

            // 4. Search -> close via Esc
            ClickCenter(s.ById("SidebarSearchButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is not null, 5), $"Cycle {cycle}: Search reopened (2)");
            Thread.Sleep(200);
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            Assert.True(AppSession.WaitUntil(() => s.Find("SearchBox") is null, 5), $"Cycle {cycle}: Search closed via Esc");
            Thread.Sleep(240);

            // 5. Templates -> Esc -> Trash -> close via × -> Settings -> close via ×
            ClickCenter(s.ById("TemplatesButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("TemplateGallery") is not null, 5), $"Cycle {cycle}: Templates opened");
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            Assert.True(AppSession.WaitUntil(() => s.Find("TemplateGallery") is null, 5), $"Cycle {cycle}: Templates closed");
            Thread.Sleep(220);

            ClickCenter(s.ById("TrashButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("TrashList") is not null, 5), $"Cycle {cycle}: Trash opened");
            SettingsHub.Settled(s, "CloseTrashButton");
            ClickCenter(s.ById("CloseTrashButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("TrashList") is null, 5), $"Cycle {cycle}: Trash closed");
            Thread.Sleep(220);

            ClickCenter(s.ById("SettingsButton"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsTitle") is not null, 5), $"Cycle {cycle}: Settings opened after Templates & Trash");
            SettingsHub.Settled(s, "SettingsClose");
            ClickCenter(s.ById("SettingsClose"));
            Assert.True(AppSession.WaitUntil(() => s.Find("SettingsTitle") is null, 5), $"Cycle {cycle}: Settings closed at end of cycle");
            Thread.Sleep(240);
        }
    }

    [Fact]
    public void ConceptA_ThemeAndAccentLiveSwitch_CleanedShareDialog_AndSettingsScreenshots()
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_SHOTS_DIR");
        if (!string.IsNullOrWhiteSpace(shotDir)) Directory.CreateDirectory(shotDir);

        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "stage1-theme-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        // Seed a legacy settings.json with gradient.enabled=true to also verify clean migration
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), """
        {
          "theme": "dark",
          "language": "ru-RU",
          "appearance": {
            "accentTheme": "cranberry",
            "gradient": { "enabled": true, "name": "Aurora", "colors": ["#FF00FF", "#00FFFF"] }
          }
        }
        """);

        try
        {
            using var s = new AppSession(root, extraArgs: ["--language", "ru-RU", "--viewport", "1366x840@1"]);
            s.MainWindow.SetForeground();
            Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 10));
            Thread.Sleep(450);

            // Sign in a local profile so ShareDialog & LAN Collaboration settings render full controls
            s.ById("ProfileButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("SwitcherCreateProfile") is not null, 5));
            s.ById("SwitcherCreateProfile").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("ProfileNameBox") is not null, 5));
            s.ById("ProfileNameBox").AsTextBox().Enter("Алиса");
            Assert.True(AppSession.WaitUntil(() => s.ById("PrimaryButton").IsEnabled, 5));
            s.ById("PrimaryButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("ProfileButton").Name.Contains("Алиса"), 8));
            Thread.Sleep(500);

            var win = s.MainWindow.BoundingRectangle;

            // 1. Open Settings -> General & Language: compact LanguageCombo (no LanguageList/LanguageSearch)
            SettingsHub.Open(s);
            SettingsHub.Settled(s, "LanguageCombo");
            Assert.Null(s.Find("LanguageList"));
            Assert.Null(s.Find("LanguageSearch"));
            Thread.Sleep(250);
            SaveShot(s, win, shotDir, "01_settings_general_ru_dark.png");

            // 2. Appearance & Themes: no legacy Gradient UI; switch accents Cranberry -> Pine Moss -> Ochre & Theme Dark -> Light -> Dark
            SettingsHub.Category(s, "Внешний вид и темы", "AccentTile_cranberry");
            Assert.Null(s.Find("GradientSwitch"));
            Assert.Null(s.Find("PresetList"));
            Assert.Null(s.Find("HarmonyCombo"));
            Assert.Null(s.Find("ZoneCombo"));

            // Switch Accent -> Pine Moss (Dark)
            s.ById("AccentTile_moss").AsButton().Invoke();
            Thread.Sleep(300);
            SaveShot(s, win, shotDir, "02_settings_appearance_dark_moss.png");

            // Switch Theme -> Light, Accent -> Ochre
            s.ById("ThemeCombo").AsComboBox().Select("Светлая");
            Thread.Sleep(350);
            s.ById("AccentTile_ochre").AsButton().Invoke();
            Thread.Sleep(300);
            SaveShot(s, win, shotDir, "03_settings_appearance_light_ochre.png");

            // Check Storage & Backups buttons are wide and unclipped in Light + Ochre
            SettingsHub.Category(s, "Хранилище и резервные копии", "BackupNowButton");
            Thread.Sleep(250);
            var backupNow = s.ById("BackupNowButton").BoundingRectangle;
            var changeFolder = s.ById("BackupFolderButton").BoundingRectangle;
            Assert.True(backupNow.Width >= 100 && backupNow.Right <= win.Right, $"BackupNowButton bounds: {backupNow}");
            Assert.True(changeFolder.Width >= 80 && changeFolder.Right <= win.Right, $"BackupFolderButton bounds: {changeFolder}");
            SaveShot(s, win, shotDir, "04_settings_storage_light_ochre.png");

            // Check LAN Collaboration buttons are wide and unclipped
            SettingsHub.Category(s, "Совместная работа по сети", "OpenNearbyPanelButton");
            Thread.Sleep(250);
            var openNearby = s.ById("OpenNearbyPanelButton").BoundingRectangle;
            Assert.True(openNearby.Width >= 110 && openNearby.Right <= win.Right, $"OpenNearbyPanelButton bounds: {openNearby}");
            SaveShot(s, win, shotDir, "05_settings_p2p_light_ochre.png");

            // Close Settings and open ShareDialog ("Рядом и сеть") in Light + Ochre
            SettingsHub.Close(s);
            Thread.Sleep(250);
            ClickCenter(s.ById("RailP2PButton"));
            var netPanelLight = s.ById("UnifiedNetworkPanel", TimeSpan.FromSeconds(5));
            Thread.Sleep(350);
            // Useless gear button must NOT exist
            Assert.Null(s.Find("NetworkPanelSettingsButton"));
            SaveShot(s, win, shotDir, "06_share_dialog_light_ochre.png");
            var closeLight = netPanelLight.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton")) ?? s.TryByName("Закрыть", netPanelLight);
            if (closeLight is not null) closeLight.AsButton().Invoke(); else Keyboard.Type(VirtualKeyShort.ESCAPE);
            Assert.True(AppSession.WaitUntil(() => s.Find("UnifiedNetworkPanel") is null, 4));
            Thread.Sleep(250);

            // Switch Theme back -> Dark & Accent -> Pine Moss, reopen ShareDialog
            SettingsHub.Category(s, "Внешний вид и темы", "ThemeCombo");
            s.ById("ThemeCombo").AsComboBox().Select("Тёмная");
            Thread.Sleep(350);
            s.ById("AccentTile_moss").AsButton().Invoke();
            Thread.Sleep(300);
            SettingsHub.Close(s);
            Thread.Sleep(250);

            ClickCenter(s.ById("RailP2PButton"));
            var netPanelDark = s.ById("UnifiedNetworkPanel", TimeSpan.FromSeconds(5));
            Thread.Sleep(350);
            Assert.Null(s.Find("NetworkPanelSettingsButton"));
            SaveShot(s, win, shotDir, "07_share_dialog_dark_moss.png");
            var closeDark = netPanelDark.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton")) ?? s.TryByName("Закрыть", netPanelDark);
            if (closeDark is not null) closeDark.AsButton().Invoke(); else Keyboard.Type(VirtualKeyShort.ESCAPE);
            Assert.True(AppSession.WaitUntil(() => s.Find("UnifiedNetworkPanel") is null, 4));

            // Verify final persisted settings.json
            var settingsFiles = Directory.GetFiles(Path.Combine(root, "settings"), "settings.json", SearchOption.AllDirectories);
            Assert.NotEmpty(settingsFiles);
            var latest = settingsFiles.OrderByDescending(File.GetLastWriteTimeUtc).First();
            using var doc = JsonDocument.Parse(File.ReadAllText(latest));
            Assert.Equal("dark", doc.RootElement.GetProperty("theme").GetString());
            Assert.Equal("moss", doc.RootElement.GetProperty("appearance").GetProperty("accentTheme").GetString());
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void SaveShot(AppSession s, Rectangle win, string? shotDir, string name)
    {
        if (string.IsNullOrWhiteSpace(shotDir)) return;
        using var bmp = s.GrabRect(win);
        bmp.Save(Path.Combine(shotDir, name));
    }
}
