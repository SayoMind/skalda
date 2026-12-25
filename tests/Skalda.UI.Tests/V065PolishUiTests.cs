using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Skalda.Core.Theming;

namespace Skalda.UI.Tests;

/// <summary>
/// Headless-safe UI verification for v0.6.5:
/// - "Add icon" / "Add cover" contrast over Light, Dark, and custom colored coverless pages via AdaptiveContrastEngine
///   (muted secondary rest >= 3.5:1..4.5:1+ and full primary focus/hover contrast).
/// - Clean tab title visibility for short titles and isolated coverless tab fill across tab switching/closing/reopening.
/// </summary>
[Collection("UI")]
public class V065PolishUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static double MeasuredContrast(AppSession s, Rectangle rect)
    {
        var inset = 3;
        var w = Math.Max(4, rect.Width - 2 * inset);
        var h = Math.Max(4, rect.Height - 2 * inset);
        using var bmp = s.GrabRect(new Rectangle(rect.Left + inset, rect.Top + inset, w, h));
        double minL = 1, maxL = 0;
        for (var y = 0; y < bmp.Height; y++)
            for (var x = 0; x < bmp.Width; x++)
            {
                var p = bmp.GetPixel(x, y);
                var l = Wcag.RelativeLuminance(new Rgb(p.R, p.G, p.B));
                if (l < minL) minL = l;
                if (l > maxL) maxL = l;
            }
        return (maxL + 0.05) / (minL + 0.05);
    }

    [Theory]
    [InlineData("dark")]
    [InlineData("light")]
    public void HeaderActionButtons_AddIconAndAddCover_MeetContrast_InDarkAndLightThemes(string theme)
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), $$"""{ "theme": "{{theme}}", "appearance": { "animations": false } }""");
        try
        {
            using var s = new AppSession(root);
            s.MainWindow.SetForeground();
            // Create a fresh blank page (the default Welcome page already has an icon, so AddIconButton is collapsed there)
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2, 5));
            Thread.Sleep(250);

            // Focusing AddCoverButton reveals HeaderActions without needing hardware pointer SendInput:
            // AddIconButton remains in its resting secondary state while AddCoverButton receives primary focus highlight.
            var addIcon = s.ById("AddIconButton");
            var addCover = s.ById("AddCoverButton");
            addCover.Focus();
            Assert.True(AppSession.WaitUntil(() => !addIcon.IsOffscreen && addIcon.BoundingRectangle.Width > 20, 4));
            Thread.Sleep(150);

            var iconRestRatio = MeasuredContrast(s, addIcon.BoundingRectangle);
            var coverFocusedRatio = MeasuredContrast(s, addCover.BoundingRectangle);
            Assert.True(iconRestRatio >= 3.5, $"{theme}: resting AddIconButton pixel contrast {iconRestRatio:0.00}:1 must be >= 3.5:1");
            Assert.True(coverFocusedRatio >= 6.0, $"{theme}: focused AddCoverButton pixel contrast {coverFocusedRatio:0.00}:1 must be >= 6.0:1");

            // Focus AddIconButton so AddCoverButton moves to resting secondary contrast
            addIcon.Focus();
            Thread.Sleep(150);
            var coverRestRatio = MeasuredContrast(s, addCover.BoundingRectangle);
            var iconFocusedRatio = MeasuredContrast(s, addIcon.BoundingRectangle);
            Assert.True(coverRestRatio >= 3.5, $"{theme}: resting AddCoverButton pixel contrast {coverRestRatio:0.00}:1 must be >= 3.5:1");
            Assert.True(iconFocusedRatio >= 6.0, $"{theme}: focused AddIconButton pixel contrast {iconFocusedRatio:0.00}:1 must be >= 6.0:1");

            // Also verify contrast holds on a custom dark/colored page background (sage)
            s.ById("PageColorButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("PageColor_sage")))!.AsButton().Invoke();
            Thread.Sleep(250);
            addCover.Focus();
            Thread.Sleep(150);
            var coloredRestRatio = MeasuredContrast(s, addIcon.BoundingRectangle);
            Assert.True(coloredRestRatio >= 3.5, $"{theme} sage bg: resting AddIconButton contrast {coloredRestRatio:0.00}:1 >= 3.5:1");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void TabClosingAndReopeningPlainPage_NeverLeavesStaleCoverOrMissingTitle()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.MainWindow.SetForeground();

        // Create second tab with green color cover, select it, then close it and open a fresh plain tab "kzkz"
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2, 5));
        s.ById("AddCoverButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_forestBerry")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_pine-canopy")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));

        Tabs(s)[1].FindFirstDescendant(cf => cf.ByAutomationId("CloseButton"))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 1, 5));

        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2, 5));
        s.ById("PageTitleBox").Focus();
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("kzkz");
        Assert.True(AppSession.WaitUntil(() => Tabs(s)[1].Name == "kzkz", 5));
        Thread.Sleep(200);

        var t1 = Tabs(s)[1];
        Assert.True(t1.BoundingRectangle.Width / k >= 96.0, $"new plain tab width {t1.BoundingRectangle.Width / k:0.#} DIP >= 96 DIP");
        Assert.Contains("cover=none", t1.Properties.HelpText.ValueOrDefault ?? "");

        var sheet = s.ById("ContentSheet").BoundingRectangle;
        var tabPx = s.SampleRect(new Rectangle(t1.BoundingRectangle.Left + (int)(12 * k), t1.BoundingRectangle.Bottom - (int)(6 * k), 5, 3));
        var sheetPx = s.SampleRect(new Rectangle(sheet.Left + (int)(40 * k), t1.BoundingRectangle.Bottom + (int)(24 * k), 6, 4));
        var delta = Math.Max(Math.Abs(tabPx.R - sheetPx.R), Math.Max(Math.Abs(tabPx.G - sheetPx.G), Math.Abs(tabPx.B - sheetPx.B)));
        Assert.True(delta <= 1, $"reopened plain active tab ({tabPx}) matches sheet ({sheetPx}) cleanly");
    }
}
