using System.Drawing;
using System.Globalization;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Kerno.UI.Tests;

/// <summary>
/// The page's cover on its tab, in the running app: the active tab shows the cover's colour, an inactive tab still shows it (under a
/// veil), the title's measured contrast is at least 4.5:1 in both states, and removing the cover gives the tab its usual look back.
/// (The contrast rule for every built-in cover and for photos is covered by Kerno.Core.Tests.Theming.TabCoverRenderingTests.)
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

    private static Color Sample(Rectangle area)
    {
        using var bmp = new Bitmap(area.Width, area.Height);
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(area.Left, area.Top, 0, 0, area.Size);
        int r = 0, gg = 0, b = 0, n = 0;
        for (var y = 0; y < bmp.Height; y++)
            for (var x = 0; x < bmp.Width; x++) { var c = bmp.GetPixel(x, y); r += c.R; gg += c.G; b += c.B; n++; }
        return Color.FromArgb(r / n, gg / n, b / n);
    }

    /// <summary>A small square near the tab's left edge, below the colour strip and away from the title text.</summary>
    private static Rectangle Swatch(AppSession s, AutomationElement tab)
    {
        var k = Scale(s);
        var t = tab.BoundingRectangle;
        return new Rectangle(t.Left + (int)(4 * k), t.Bottom - (int)(8 * k), (int)(4 * k), (int)(3 * k));
    }

    /// <summary>Opt-in (KERNO_SCREENSHOTS=1): a gradient and a pattern cover on active and inactive tabs, in %TEMP%\kerno-ui-screenshots.</summary>
    [Fact]
    public void Screenshots_OfCoveredTabs()
    {
        if (Environment.GetEnvironmentVariable("KERNO_SCREENSHOTS") != "1") return;
        foreach (var theme in new[] { "dark", "light" })
        {
            var root = Path.Combine(Path.GetTempPath(), "kerno-ui-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "settings"));
            File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{ \"theme\": \"" + theme + "\" }");
            using var s = new AppSession(root);
            s.ById("AddCoverButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverGradient")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("ChangeCoverButton") is not null));
            s.MainWindow.Focus();
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2));
            s.ById("AddCoverButton").AsButton().Invoke();
            var patterns = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_patterns")))!;
            if (patterns.Patterns.SelectionItem.IsSupported) patterns.Patterns.SelectionItem.Pattern.Select(); else patterns.Click();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPattern")))!.AsButton().Invoke();
            s.MainWindow.Focus();
            AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle)));
            s.Screenshot($"tabcover-{theme}-1");
            Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
            AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.Properties.HelpText.ValueOrDefault)));
            s.Screenshot($"tabcover-{theme}-2");
            s.ById("SidebarToggleButton").AsButton().Invoke();
            AppSession.WaitUntilStable(() => s.ById("SidebarFooterCard").BoundingRectangle.ToString());
            s.Screenshot($"tabcover-{theme}-3-rail");
        }
    }

    [Fact]
    public void TheCover_ShowsOnTheActiveAndTheInactiveTab_WithReadableTitles_AndGoesAwayWithTheCover()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        // a red cover (#E03E3E) on the welcome page
        s.ById("AddCoverButton").AsButton().Invoke();
        var colors = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_colors")))!;
        if (colors.Patterns.SelectionItem.IsSupported) colors.Patterns.SelectionItem.Pattern.Select(); else colors.Click();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColor")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("ChangeCoverButton") is not null), "the page has a cover");
        Assert.True(AppSession.WaitUntil(() => State(Tabs(s)[0]).GetValueOrDefault("cover") == "color"), "the tab shows the cover");
        s.MainWindow.Focus(); // close the picker
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle.ToString()), "the tab has settled");

        var active = State(Tabs(s)[0]);
        Assert.Equal("active", active["state"]);
        Assert.True(double.Parse(active["contrast"], CultureInfo.InvariantCulture) >= 4.5, $"active contrast {active["contrast"]}");
        var onActive = Sample(Swatch(s, Tabs(s)[0]));
        Assert.True(onActive.R > 170 && onActive.G < 110 && onActive.B < 110, $"the active tab is the cover's red ({onActive})");

        // another page becomes active: the first tab keeps its cover, quietened by the veil, and stays readable
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2 && State(Tabs(s)[0]).GetValueOrDefault("state") == "inactive"), "the first tab is inactive");
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Select(t => t.BoundingRectangle))), "the strip has settled");
        var inactive = State(Tabs(s)[0]);
        Assert.Equal("color", inactive["cover"]);
        Assert.True(double.Parse(inactive["contrast"], CultureInfo.InvariantCulture) >= 4.5, $"inactive contrast {inactive["contrast"]}");
        var onInactive = Sample(Swatch(s, Tabs(s)[0]));
        Assert.True(onInactive.R > onInactive.G + 40 && onInactive.R > onInactive.B + 40, $"the inactive tab still shows the red cover ({onInactive})");
        Assert.True(Math.Abs(onInactive.R - onActive.R) + Math.Abs(onInactive.G - onActive.G) + Math.Abs(onInactive.B - onActive.B) > 12,
            $"the inactive tab is quieter than the active one ({onInactive} vs {onActive})");
        Assert.Equal("none", State(Tabs(s)[1]).GetValueOrDefault("cover", "none")); // the new page has no cover

        // back to the first page and remove its cover: the tab returns to the usual look
        Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
        Assert.True(AppSession.WaitUntil(() => s.Find("RemoveCoverButton") is not null), "the first page is shown");
        s.ById("RemoveCoverButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => State(Tabs(s)[0]).GetValueOrDefault("cover") == "none"), "the tab's cover is gone");
    }
}
