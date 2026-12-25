using System.Drawing;
using System.Globalization;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// The page's cover on its tab, in the running app: the active tab shows the cover's colour, an inactive tab still shows it (under a
/// veil), the title's measured contrast is at least 4.5:1 in both states, and removing the cover gives the tab its usual look back.
/// (The contrast rule for every built-in cover and for photos is covered by Skalda.Core.Tests.Theming.TabCoverRenderingTests.)
/// </summary>
[Collection("UI")]
public class TabCoverRenderingUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;

    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static Dictionary<string, string> State(AutomationElement tab) =>
        (tab.Properties.HelpText.ValueOrDefault ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);

    private static Color Sample(AppSession s, Rectangle area) => s.SampleRect(area);

    /// <summary>A small square near the tab's left edge, below the colour strip and away from the title text.</summary>
    private static Rectangle Swatch(AppSession s, AutomationElement tab)
    {
        var k = Scale(s);
        var t = tab.BoundingRectangle;
        return new Rectangle(t.Left + (int)(4 * k), t.Bottom - (int)(8 * k), (int)(4 * k), (int)(3 * k));
    }

    /// <summary>Opt-in (SKALDA_SCREENSHOTS=1): a gradient and a pattern cover on active and inactive tabs, in %TEMP%\skalda-ui-screenshots.</summary>
    [Fact]
    public void Screenshots_OfCoveredTabs()
    {
        if (Environment.GetEnvironmentVariable("SKALDA_SCREENSHOTS") != "1") return;
        foreach (var theme in new[] { "dark", "light" })
        {
            var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "settings"));
            File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"" + theme + "\" }");
            using var s = new AppSession(root);
            s.ById("PageColorButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_fjord-mist")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover"));
            s.MainWindow.Focus();
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2));
            s.ById("AddCoverButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_geometry")))!.AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_arch-terracotta")))!.AsButton().Invoke();
            s.MainWindow.Focus();
            AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle)));
            s.Screenshot($"tabcover-{theme}-1");
            Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
            AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.Properties.HelpText.ValueOrDefault)));
            s.Screenshot($"tabcover-{theme}-2");
            s.ById("SidebarToggleButton").AsButton().Invoke();
            AppSession.WaitUntilStable(() => s.ById("ContentSheet").BoundingRectangle.ToString());
            s.Screenshot($"tabcover-{theme}-3-rail");
        }
    }

    [Fact]
    public void TheCover_ShowsOnTheActiveAndTheInactiveTab_WithReadableTitles_AndGoesAwayWithTheCover()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        // a red cover (#E03E3E) on the welcome page via Upload/Custom solid color
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_upload")))!.AsButton().Invoke();
        var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColorCustom")))!;
        if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
        else customExp.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput")) is not null, 5));
        s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput"))!.Patterns.Value.Pattern.SetValue("#E03E3E");
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverCustomApply")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => State(Tabs(s)[0]).GetValueOrDefault("cover") == "color"), "the tab shows the cover");
        s.MainWindow.Focus(); // close the picker
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle.ToString()), "the tab has settled");

        var active = State(Tabs(s)[0]);
        Assert.Equal("active", active["state"]);
        Assert.True(double.Parse(active["contrast"], CultureInfo.InvariantCulture) >= 4.5, $"active contrast {active["contrast"]}");
        var onActive = Sample(s, Swatch(s, Tabs(s)[0]));
        Assert.True(onActive.R > 170 && onActive.G < 110 && onActive.B < 110, $"the active tab is the cover's red ({onActive})");

        // another page becomes active: the first tab keeps its cover, quietened by the veil, and stays readable
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && State(Tabs(s)[0]).GetValueOrDefault("state") == "inactive"), "the first tab is inactive");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle))), "the strip has settled");
        var inactive = State(Tabs(s)[0]);
        Assert.Equal("color", inactive["cover"]);
        Assert.True(double.Parse(inactive["contrast"], CultureInfo.InvariantCulture) >= 4.5, $"inactive contrast {inactive["contrast"]}");
        var onInactive = Sample(s, Swatch(s, Tabs(s)[0]));
        Assert.True(onInactive.R > onInactive.G + 40 && onInactive.R > onInactive.B + 40, $"the inactive tab still shows the red cover ({onInactive})");
        Assert.True(Math.Abs(onInactive.R - onActive.R) + Math.Abs(onInactive.G - onActive.G) + Math.Abs(onInactive.B - onActive.B) > 12,
            $"the inactive tab is quieter than the active one ({onInactive} vs {onActive})");
        Assert.Equal("none", State(Tabs(s)[1]).GetValueOrDefault("cover", "none")); // the new page has no cover

        // back to the first page and remove its cover via the unified appearance menu: the tab returns to the usual look
        Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover"), "the first page is shown");
        s.ById("PageColorButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("RemoveCoverButton")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => State(Tabs(s)[0]).GetValueOrDefault("cover") == "none"), "the tab's cover is gone");
    }

    [Fact]
    public void ActiveCoverlessUncoloredTab_NeverLeaksGreenZenOrStaleCover_AndMatchesSheetPixels()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        // Green Zen backdrop ("Forest") behind the top strip to prove uncovered active tab remains opaque ContentSheet color
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"), """
        {
          "theme": "dark",
          "appearance": {
            "gradient": {
              "name": "Forest",
              "colors": ["#3FA66B", "#B7C94A", "#2E8B8B"],
              "enabled": true,
              "zone": "Frame",
              "intensity": 1.0
            }
          }
        }
        """);
        try
        {
            using var s = new AppSession(root);
            var k = Scale(s);
            s.MainWindow.SetForeground();

            // Tab 0 already has Concept A cover, switch to pine-canopy then open brand-new plain coverless uncolored tab ("kzkz")
            s.ById("PageColorButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_forestBerry")))!.AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_pine-canopy")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => State(Tabs(s)[0]).GetValueOrDefault("cover") != "none", 5));

            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2, 5));
            s.ById("PageTitleBox").Focus();
            s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("kzkz");
            Assert.True(AppSession.WaitUntil(() => Tabs(s)[1].Name == "kzkz", 5));
            Thread.Sleep(250);

            var activeTab = Tabs(s)[1].BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;
            var tabPx = Sample(s, new Rectangle(activeTab.Left + (int)(12 * k), activeTab.Bottom - (int)(6 * k), 5, 3));
            var sheetPx = Sample(s, new Rectangle(sheet.Left + (int)(40 * k), activeTab.Bottom + (int)(24 * k), 6, 4));
            var delta = Math.Max(Math.Abs(tabPx.R - sheetPx.R), Math.Max(Math.Abs(tabPx.G - sheetPx.G), Math.Abs(tabPx.B - sheetPx.B)));
            Assert.True(delta <= 1, $"coverless uncolored active tab 'kzkz' ({tabPx}) must match ContentSheet ({sheetPx}) within Δ<=1 under green Zen gradient");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
