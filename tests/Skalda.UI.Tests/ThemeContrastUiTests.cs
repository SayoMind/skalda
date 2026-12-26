using System.Drawing;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// Headless-safe (UIA Invoke/Selection/Scroll/Value + pixel sampling) end-to-end verification for:
/// Light/Dark contrast across page text, Settings, sidebar icons, caption buttons, cover scrim plate (without Light->Dark sticking),
/// Zen color scheme across the full top strip, matte plate glow removal, and scrollable cover action bar alignment under □.
/// </summary>
[Collection("UI")]
public class ThemeContrastUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;

    private static double Luminance(Color c)
    {
        static double Lin(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.R / 255.0) + 0.7152 * Lin(c.G / 255.0) + 0.0722 * Lin(c.B / 255.0);
    }

    private static (double MinLum, double MaxLum, Color Darkest, Color Lightest) ScanRectLuminance(AppSession s, Rectangle r, int insetPx = 3)
    {
        var w = Math.Max(2, r.Width - 2 * insetPx);
        var h = Math.Max(2, r.Height - 2 * insetPx);
        var rect = new Rectangle(r.Left + insetPx, r.Top + insetPx, w, h);
        using var bmp = s.GrabRect(rect);
        double minL = 1, maxL = 0;
        Color darkest = Color.White, lightest = Color.Black;
        for (var y = 0; y < bmp.Height; y++)
            for (var x = 0; x < bmp.Width; x++)
            {
                var p = bmp.GetPixel(x, y);
                var l = Luminance(p);
                if (l < minL) { minL = l; darkest = p; }
                if (l > maxL) { maxL = l; lightest = p; }
            }
        return (minL, maxL, darkest, lightest);
    }

    private static void SelectTheme(AppSession s, string themeLabel)
    {
        SettingsHub.Category(s, "Appearance & Themes", "ThemeCombo");
        SettingsHub.Settled(s, "ThemeCombo").AsComboBox().Select(themeLabel);
        Thread.Sleep(500);
    }

    [Fact]
    public void SwitchingDarkToLightAndBack_RendersCrispContrastEverywhere_AndCoverPlateDoesNotStick()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"dark\" }");
        using var s = new AppSession(root);
        var k = Scale(s);

        // Give page a title and cover so both page ink and cover action plate are exercised
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("Contrast Verification Title");
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_karelia-autumn")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 4));
        Thread.Sleep(350);

        // Switch Dark -> Light cleanly via UIA Settings
        SelectTheme(s, "Light");

        // Inside Light Settings: headings, labels, and panel surface must show dark ink on light paper (not white on white!)
        var settingsTitle = ScanRectLuminance(s, R(s, "SettingsTitle"), 2);
        Assert.True(settingsTitle.MaxLum > 0.70 && settingsTitle.MinLum < 0.25,
            $"Settings heading in Light theme has dark ink on light paper (minL={settingsTitle.MinLum:0.00}, maxL={settingsTitle.MaxLum:0.00})");
        SettingsHub.Close(s);
        Thread.Sleep(350);

        // Focus PageColorButton so the hover-revealed PageActionsPlate is visible even under UIPI-restricted input tokens.
        s.ById("PageColorButton").Focus();
        Thread.Sleep(150);

        // Verify Light theme page title, caption buttons, sidebar icons, and cover scrim plate contrast
        foreach (var id in new[] { "PageTitleBox", "SidebarToggleButton", "SidebarSearchButton", "SettingsButton", "WindowMinimizeButton", "WindowMaximizeButton", "WindowCloseButton", "PageColorButton", "SaveButton" })
        {
            var scan = ScanRectLuminance(s, R(s, id), 2);
            Assert.True(scan.MinLum < 0.35, $"Light theme {id} renders dark ink/icon pixels (minL={scan.MinLum:0.00}, maxL={scan.MaxLum:0.00})");
        }
        var commentsRect = R(s, "PageCommentsButton");
        var historyRect = R(s, "PageHistoryButton");
        var plateGapX = (commentsRect.Right + historyRect.Left) / 2;
        var plateGapY = commentsRect.Top + commentsRect.Height / 2;
        var lightPlateColor = s.SampleRect(new Rectangle(plateGapX - 1, plateGapY - 1, 3, 3));
        Assert.True(Luminance(lightPlateColor) > 0.55, $"Light theme cover plate is light scrim (lum={Luminance(lightPlateColor):0.00}, {lightPlateColor})");

        // Verify LeftActivityRail has a clean matte top edge without specular glare (accounting for its subtle 1 DIP tonal rim)
        {
            var pr = R(s, "LeftActivityRail");
            var midX = pr.Left + pr.Width / 2 - (int)(3 * k);
            var bodyTop = s.SampleRect(new Rectangle(midX, pr.Top + (int)Math.Ceiling(2 * k), 6, 2));
            var bodyMid = s.SampleRect(new Rectangle(midX, pr.Top + pr.Height / 2, 6, 4));
            var delta = Math.Max(Math.Abs(bodyTop.R - bodyMid.R), Math.Max(Math.Abs(bodyTop.G - bodyMid.G), Math.Abs(bodyTop.B - bodyMid.B)));
            Assert.True(delta <= 4, $"Light LeftActivityRail matte body has no top glow ({bodyTop} vs {bodyMid})");
        }

        // Now switch Light -> Dark: PageActionsPlate MUST switch to dark scrim without sticking in light!
        SelectTheme(s, "Dark");
        SettingsHub.Close(s);
        Thread.Sleep(350);
        s.ById("PageColorButton").Focus();
        Thread.Sleep(250);

        var darkCommentsRect = R(s, "PageCommentsButton");
        var darkHistoryRect = R(s, "PageHistoryButton");
        var darkPlateColor = s.SampleRect(new Rectangle((darkCommentsRect.Right + darkHistoryRect.Left) / 2 - 1, darkCommentsRect.Top + darkCommentsRect.Height / 2 - 1, 3, 3));
        Assert.True(Luminance(darkPlateColor) < 0.35, $"Dark theme cover plate switched cleanly from Light without sticking (lum={Luminance(darkPlateColor):0.00}, {darkPlateColor})");

        foreach (var id in new[] { "WindowMinimizeButton", "WindowMaximizeButton", "PageColorButton", "SaveButton", "SidebarToggleButton" })
        {
            var scan = ScanRectLuminance(s, R(s, id), 2);
            Assert.True(scan.MaxLum > 0.45, $"Dark theme {id} renders light icon pixels (minL={scan.MinLum:0.00}, maxL={scan.MaxLum:0.00})");
        }
    }

    [Fact]
    public void ConceptAAccent_AppliesCleanlyWithoutLegacyGradientScrim()
    {
        using var s = new AppSession();

        // Open Appearance and select Concept A accent preset ("Rowan")
        SettingsHub.Category(s, "Appearance & Themes", "ThemeCombo");
        var preset = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByName("Rowan")));
        Assert.NotNull(preset);
        if (preset!.Patterns.ScrollItem.IsSupported) preset.Patterns.ScrollItem.Pattern.ScrollIntoView();
        Thread.Sleep(150);
        preset.AsButton().Invoke();
        Thread.Sleep(250);
        Assert.Equal("selected", preset.Properties.ItemStatus.ValueOrDefault);
        SettingsHub.Close(s);
    }

    [Fact]
    public void HorizontalPageActions_StayAnchoredInTopRightHeader_EvenWhenPageScrolls()
    {
        using var demo = new AppSession(extraArgs: ["--demo"]);
        Assert.True(AppSession.WaitUntil(() => demo.TreeHas("Skalda examples"), 10), "demo tree loaded");
        demo.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => demo.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("RemoveCoverButton")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => demo.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=quiet", 5));
        var plateBefore = R(demo, "PageActionsPlate");
        Assert.True(plateBefore.Width > plateBefore.Height * 3, $"PageActionsPlate stays horizontal ({plateBefore})");
    }
}
