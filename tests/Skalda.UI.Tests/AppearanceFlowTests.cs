using System.Text.Json;
using FlaUI.Core.AutomationElements;

namespace Skalda.UI.Tests;

/// <summary>Appearance &amp; Themes through the real window: unified Concept A theme/accent, app icons, and material persistence.</summary>
[Collection("UI")]
public class AppearanceFlowTests
{
    private static JsonElement Appearance(AppSession s)
    {
        var file = Path.Combine(s.SettingsDir, "settings.json");
        Assert.True(AppSession.WaitUntil(() => File.Exists(file)), "settings.json is written");
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.GetProperty("appearance").Clone();
    }

    private static void OpenAppearance(AppSession s)
    {
        SettingsHub.Category(s, "Appearance & Themes", "ResetAppearanceButton");
        SettingsHub.Settled(s, "ExperimentalExpander").Patterns.ExpandCollapse.Pattern.Expand();
        SettingsHub.Settled(s, "BackdropCombo");
    }

    [Fact]
    public void The_material_can_be_changed_and_is_saved()
    {
        using var s = new AppSession();
        OpenAppearance(s);
        var combo = s.ById("BackdropCombo").AsComboBox();
        combo.Select("Solid");
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("backdrop").GetString() == "solid"), "Solid is saved");
        Assert.True(AppSession.WaitUntil(() => s.Find("TintSlider") is null), "the tint sliders are hidden for Solid");
        combo.Select("Acrylic");
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("backdrop").GetString() == "acrylic"), "Acrylic is saved");
        Assert.NotNull(s.ById("TintSlider"));
    }

    [Fact]
    public void ConceptA_Accents_SwitchAndPersist_AndLegacyGradientUiIsRemoved()
    {
        using var s = new AppSession();
        SettingsHub.Category(s, "Appearance & Themes", "AccentTile_cranberry");

        // Legacy gradient UI must be completely absent
        Assert.Null(s.Find("GradientSwitch"));
        Assert.Null(s.Find("PresetList"));
        Assert.Null(s.Find("HarmonyCombo"));
        Assert.Null(s.Find("ZoneCombo"));

        s.ById("AccentTile_moss").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("accentTheme").GetString() == "moss"),
            "moss accent is saved");

        s.ById("AccentTile_ochre").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("accentTheme").GetString() == "ochre"),
            "ochre accent is saved");

        s.ById("AccentTile_cranberry").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("accentTheme").GetString() == "cranberry"),
            "cranberry accent is restored");
    }

    [Fact]
    public void App_icon_color_tiles_switch_and_persist_in_settings()
    {
        using var s = new AppSession();
        SettingsHub.Category(s, "Appearance & Themes", "AppIconTile_paper");

        s.ById("AppIconTile_cranberry").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("appIconTheme").GetString() == "cranberry"),
            "cranberry appIconTheme is saved");

        s.ById("AppIconTile_moss").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("appIconTheme").GetString() == "moss"),
            "moss appIconTheme is saved");

        s.ById("AppIconTile_paper").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("appIconTheme").GetString() == "paper"),
            "paper appIconTheme is restored");
    }
}
