using System.Text.Json;
using FlaUI.Core.AutomationElements;

namespace Skalda.UI.Tests;

/// <summary>Appearance &amp; Themes through the real window: material, gradient switch, presets, hex codes. Checks what was saved.</summary>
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
        // materials, transparency, intensity and grain live in the collapsed "Experimental" section
        SettingsHub.Settled(s, "ExperimentalExpander").Patterns.ExpandCollapse.Pattern.Expand();
        SettingsHub.Settled(s, "BackdropCombo"); // the section has opened and stopped moving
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
    public void A_gradient_preset_turns_the_gradient_on_and_a_hex_code_is_applied()
    {
        using var s = new AppSession();
        OpenAppearance(s);
        s.ById("HarmonyCombo").AsComboBox().Select("Custom");

        var preset = Flaui.Retry(() => s.MainWindow
            .FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button).And(cf.ByName("Rowan")))
            .FirstOrDefault(e => !(e.Properties.AutomationId.ValueOrDefault ?? "").StartsWith("AccentTile_", StringComparison.Ordinal)));
        Assert.NotNull(preset);
        preset!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("gradient").GetProperty("enabled").GetBoolean()), "a preset enables the gradient");

        var box = s.ById("HexBox1").AsTextBox();
        box.Enter("#123456");
        Kbd.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ENTER);
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("gradient").GetProperty("colors")[0].GetString() == "#123456"),
            "the typed HEX code is saved");
        Assert.Contains("WCAG AA passed", s.ById("ContrastText").Name);
    }

    [Fact]
    public void A_bad_hex_code_is_rejected_and_colors_can_be_added_and_removed()
    {
        using var s = new AppSession();
        OpenAppearance(s);
        s.ById("HarmonyCombo").AsComboBox().Select("Custom");
        var before = Appearance(s).GetProperty("gradient").GetProperty("colors")[0].GetString();

        var box = s.ById("HexBox1").AsTextBox();
        box.Enter("not-a-color");
        Kbd.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ENTER);
        Assert.True(AppSession.WaitUntil(() => s.ById("HexBox1").AsTextBox().Text == before), "an invalid code is reverted");

        s.ById("RemoveColorButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("gradient").GetProperty("colors").GetArrayLength() == 2), "a point was removed");
        s.ById("AddColorButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Appearance(s).GetProperty("gradient").GetProperty("colors").GetArrayLength() == 3), "a point was added");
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
