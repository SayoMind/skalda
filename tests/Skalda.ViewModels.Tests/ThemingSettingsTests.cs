using Skalda.Core.Theming;

namespace Skalda.ViewModels.Tests;

public class ThemingSettingsTests
{
    [Fact]
    public void Material_choices_are_saved_and_announced_for_the_window()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        var changes = 0;
        h.Main.AppearanceChanged += (_, _) => changes++;

        Assert.Equal(0, vm.BackdropIndex);
        vm.BackdropIndex = 2;
        vm.TranslucentSidebar = false;
        vm.TranslucentPopups = false;
        vm.TintPercent = 30;
        vm.LuminosityPercent = 95;

        Assert.Equal(5, changes);
        h.Restart();
        var ap = h.Settings.Appearance;
        Assert.Equal(BackdropKinds.Acrylic, ap.Backdrop);
        Assert.False(ap.TranslucentSidebar);
        Assert.False(ap.TranslucentPopups);
        Assert.Equal(0.30, ap.TintOpacity, 3);
        Assert.Equal(0.95, ap.LuminosityOpacity, 3);
    }

    [Fact]
    public void Solid_has_no_tint_sliders_and_bad_values_are_clamped()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.BackdropIndex = 3;
        Assert.False(vm.BackdropHasTint);
        vm.BackdropIndex = 99;
        Assert.Equal(3, vm.BackdropIndex);
        vm.TintPercent = 500;
        Assert.Equal(100, vm.TintPercent);
        vm.TintPercent = double.NaN;
        Assert.Equal(0, vm.TintPercent);
        h.Settings.Appearance.Backdrop = "nonsense";
        Assert.Equal(0, vm.BackdropIndex);
    }

    [Fact]
    public void Dragging_a_point_previews_live_and_is_saved_only_when_committed()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.HarmonyIndex = 4; // custom
        var seen = 0;
        h.Main.AppearanceChanged += (_, _) => seen++;
        File.Delete(h.Store.Path);

        vm.MovePoint(1, Rgb.Parse("#00FF00"), commit: false);
        vm.MovePoint(1, Rgb.Parse("#00EE00"), commit: false);
        Assert.Equal(2, seen);
        Assert.Equal("#00EE00", vm.CurrentSpec.Colors[1]);
        Assert.False(File.Exists(h.Store.Path)); // nothing written while dragging

        vm.CommitTheme();
        Assert.True(File.Exists(h.Store.Path));
        h.Restart();
        Assert.Equal("#00EE00", h.Settings.Appearance.Gradient.Colors[1]);
    }

    [Fact]
    public void Hex_codes_are_validated()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.HarmonyIndex = 4;
        Assert.False(vm.SetPointHex(0, "zzz"));
        Assert.False(vm.SetPointHex(7, "#FFFFFF"));
        Assert.True(vm.SetPointHex(0, "336699"));
        Assert.Equal("#336699", vm.CurrentSpec.Colors[0]);
    }

    [Fact]
    public void Points_are_limited_to_one_to_three_and_the_buttons_know()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        Assert.Equal(3, vm.CurrentSpec.Colors.Count);
        Assert.False(vm.CanAddPoint);
        vm.RemovePointCommand.Execute(null);
        vm.RemovePointCommand.Execute(null);
        vm.RemovePointCommand.Execute(null); // the last one stays
        Assert.Single(vm.CurrentSpec.Colors);
        Assert.False(vm.CanRemovePoint);
        Assert.True(vm.CanAddPoint);
        vm.AddPointCommand.Execute(null);
        vm.AddPointCommand.Execute(null);
        vm.AddPointCommand.Execute(null);
        Assert.Equal(3, vm.CurrentSpec.Colors.Count);
    }

    [Fact]
    public void Choosing_a_harmony_rewrites_the_points_and_sliders_are_clamped()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.HarmonyIndex = 3; // triadic
        var hues = vm.CurrentSpec.Colors.Select(c => ColorSpace.ToOklch(Rgb.Parse(c)).H).ToArray();
        Assert.True(Math.Abs(ColorSpace.HueDelta(hues[1] - hues[0], 120)) < 8);
        Assert.True(Math.Abs(ColorSpace.HueDelta(hues[2] - hues[0], 240)) < 8);

        vm.GradientGrain = 99;
        Assert.Equal(15, vm.GradientGrain);
        vm.GradientSpread = 0;
        Assert.Equal(15, vm.GradientSpread);
        vm.GradientAngle = 720;
        Assert.Equal(360, vm.GradientAngle);
        vm.GradientIntensity = -4;
        Assert.Equal(0, vm.GradientIntensity);
        vm.ZoneIndex = 1;
        Assert.Equal(GradientZone.Workspace, vm.CurrentSpec.Zone);
    }

    [Fact]
    public void A_preset_replaces_the_theme_and_turns_it_on()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        Assert.False(vm.GradientEnabled);
        var rowan = vm.Presets.First(p => p.Name == "Rowan");
        vm.ApplyPresetCommand.Execute(rowan);
        Assert.True(vm.GradientEnabled);
        Assert.Equal(rowan.Colors, vm.CurrentSpec.Colors);
        rowan.Colors[0] = "#000000"; // the preset itself is never edited by later changes
        Assert.NotEqual("#000000", vm.CurrentSpec.Colors[0]);
    }

    [Fact]
    public async Task A_theme_can_be_saved_by_name_listed_and_deleted()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        h.Dialogs.PromptResult = "My dusk";
        await vm.SaveThemeCommand.ExecuteAsync(null);
        Assert.Single(vm.MyThemes);
        Assert.Equal("My dusk", vm.MyThemes[0].Name);
        h.Restart();
        Assert.Single(h.Main.Settings.MyThemes);

        h.Dialogs.PromptResult = "my DUSK"; // same name (any case) replaces instead of duplicating
        await h.Main.Settings.SaveThemeCommand.ExecuteAsync(null);
        Assert.Single(h.Main.Settings.MyThemes);

        h.Main.Settings.DeleteMyThemeCommand.Execute(h.Main.Settings.MyThemes[0]);
        Assert.Empty(h.Main.Settings.MyThemes);
    }

    [Fact]
    public async Task A_theme_can_be_exported_and_imported_as_json()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.ApplyPresetCommand.Execute(vm.Presets.First(p => p.Name == "Fjord Teal"));
        var file = Path.Combine(h.Root, "fjord.json");
        h.Dialogs.SaveResult = file;
        await vm.ExportThemeCommand.ExecuteAsync(null);
        Assert.True(File.Exists(file));
        Assert.Contains("skalda-theme", File.ReadAllText(file));

        vm.ApplyPresetCommand.Execute(vm.Presets.First(p => p.Name == "Rowan"));
        h.Dialogs.FileResult = file;
        await vm.ImportThemeCommand.ExecuteAsync(null);
        Assert.Equal("Fjord Teal", vm.CurrentSpec.Name);
        Assert.True(vm.GradientEnabled);
        Assert.Equal(vm.Presets.First(p => p.Name == "Fjord Teal").Colors, vm.CurrentSpec.Colors);
    }

    [Fact]
    public async Task Importing_garbage_changes_nothing_and_says_why()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        var before = vm.CurrentSpec.Colors.ToList();
        var file = Path.Combine(h.Root, "bad.json");
        File.WriteAllText(file, "{\"format\":\"something-else\"}");
        h.Dialogs.FileResult = file;
        await vm.ImportThemeCommand.ExecuteAsync(null);
        Assert.Equal(before, vm.CurrentSpec.Colors);
        Assert.True(vm.HasThemeNotice);
    }

    [Fact]
    public void Contrast_summary_follows_the_effective_theme_and_passes_AA()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.ApplyPresetCommand.Execute(vm.Presets[0]);
        Assert.True(vm.LightPalette.PassesAa);
        Assert.True(vm.DarkPalette.PassesAa);
        vm.ReportEffectiveTheme(false);
        var light = vm.ContrastSummary;
        vm.ReportEffectiveTheme(true);
        Assert.NotEqual(light, vm.ContrastSummary);
    }

    [Fact]
    public void Switching_the_base_theme_keeps_the_palette_and_stays_readable()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        vm.ApplyPresetCommand.Execute(vm.Presets.First(p => p.Name == "Pine Moss"));
        var colorsBefore = vm.CurrentSpec.Colors.ToList();
        vm.ThemeIndex = 1; // light
        vm.ThemeIndex = 2; // dark
        Assert.Equal(colorsBefore, vm.CurrentSpec.Colors); // the user's colors are never overwritten by a theme switch
        Assert.True(vm.LightPalette.PassesAa && vm.DarkPalette.PassesAa);
    }

    [Fact]
    public void Old_settings_files_without_the_new_fields_still_load()
    {
        using var h = new Harness();
        Directory.CreateDirectory(h.SettingsDir);
        File.WriteAllText(h.Store.Path, "{\"theme\":\"dark\",\"appearance\":{\"density\":\"compact\"}}");
        var s = h.Store.Load();
        Assert.Equal("dark", s.Theme);
        Assert.Equal(BackdropKinds.Mica, s.Appearance.Backdrop);
        Assert.Equal(AppIconThemes.Paper, s.Appearance.AppIconTheme);
        Assert.False(s.Appearance.Gradient.Enabled);
        Assert.NotEmpty(s.Appearance.Gradient.Colors);
    }

    [Fact]
    public void AppIconTheme_Persists_AnnouncesLiveChange_AndFallsBackSafely()
    {
        using var h = new Harness();
        var vm = h.Main.Settings;
        var notified = new List<string>();
        h.Main.AppIconThemeChanged += (_, id) => notified.Add(id);

        Assert.Equal(AppIconThemes.Paper, vm.AppIconTheme);

        vm.SelectAppIconThemeCommand.Execute(AppIconThemes.Cranberry);
        Assert.Equal(AppIconThemes.Cranberry, vm.AppIconTheme);
        Assert.Equal([AppIconThemes.Cranberry], notified);

        // Selecting the same value again does not spam notifications
        vm.SelectAppIconThemeCommand.Execute("CRANBERRY");
        Assert.Single(notified);

        // Persists across restart
        h.Restart();
        Assert.Equal(AppIconThemes.Cranberry, h.Main.Settings.AppIconTheme);

        // Unknown value in settings.json safely falls back to paper
        var rawPath = Path.Combine(h.SettingsDir, "bad-icon.json");
        File.WriteAllText(rawPath, "{\"appearance\":{\"appIconTheme\":\"neon-magenta\"}}");
        var loaded = new SettingsStore(rawPath).Load();
        Assert.Equal(AppIconThemes.Paper, AppIconThemes.Normalize(loaded.Appearance.AppIconTheme));
        h.Settings.Appearance.AppIconTheme = "neon-magenta";
        Assert.Equal(AppIconThemes.Paper, h.Main.Settings.AppIconTheme);

        // ResetAppearance restores paper
        h.Main.Settings.SelectAppIconThemeCommand.Execute(AppIconThemes.Slate);
        Assert.Equal(AppIconThemes.Slate, h.Main.Settings.AppIconTheme);
        h.Main.Settings.ResetAppearanceCommand.Execute(null);
        Assert.Equal(AppIconThemes.Paper, h.Main.Settings.AppIconTheme);
    }
}
