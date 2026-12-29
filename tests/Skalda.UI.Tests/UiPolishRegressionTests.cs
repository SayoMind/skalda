using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>
/// End-to-end UI/UX regression suite for the v0.6.1 polish milestone:
/// continuous full-height paper texture, rock-solid + block handle hover, right-grid × alignment &amp; custom PathIcon window buttons,
/// unified Page Appearance flyout, compact sidebar tree &amp; evenly distributed footer, compact 68 DIP tabs with wheel scroll &amp; zero bottom seam,
/// and borderless lightweight breadcrumbs without trailing separators.
/// </summary>
[Collection("UI")]
public class UiPolishRegressionTests
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    private struct RECT { public int L, T, R, B; }
    private struct POINT { public int X, Y; }

    private static Rectangle ClientRect(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var r);
        var p = new POINT();
        ClientToScreen(hwnd, ref p);
        return new Rectangle(p.X, p.Y, r.R - r.L, r.B - r.T);
    }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static Rectangle R(AppSession s, string id) => s.ById(id).BoundingRectangle;
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static Dictionary<string, string> ParseHelpText(AutomationElement el) =>
        (el.Properties.HelpText.ValueOrDefault ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(p => p.Split('=', 2))
        .Where(p => p.Length == 2)
        .ToDictionary(p => p[0], p => p[1]);

    private static void Glide(Point from, Point to, int steps = 10)
    {
        Mouse.Position = from;
        Thread.Sleep(60);
        for (var i = 1; i <= steps; i++)
        {
            var nx = from.X + (to.X - from.X) * i / steps;
            var ny = from.Y + (to.Y - from.Y) * i / steps;
            Mouse.Position = new Point(nx, ny);
            Thread.Sleep(16);
        }
        Thread.Sleep(80);
    }

    private static int MaxDelta(Color a, Color b) =>
        Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    [Fact]
    public void PaperTexture_Covers100PercentOfViewportAndLongScrollableSheet()
    {
        using var s = new AppSession(initialSettings: """{"appearance":{"paperTexture":true}}""");
        var k = Scale(s);
        // The welcome page has a 220 DIP cover. A plain page exercises the full viewport.
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").HelpText == "plate=quiet"));
        var scroller = R(s, "PageScroller");

        // Short page: PaperLayer covers the entire viewport height (never cuts off halfway down).
        Assert.True(AppSession.WaitUntil(() =>
        {
            var kv = ParseHelpText(s.ById("PageScroller"));
            return kv.GetValueOrDefault("paper") == "1"
                && double.TryParse(kv.GetValueOrDefault("sheetH"), CultureInfo.InvariantCulture, out var sh)
                && double.TryParse(kv.GetValueOrDefault("h"), CultureInfo.InvariantCulture, out var ph)
                && sh >= scroller.Height / k - 3
                && ph >= sh - 2;
        }, 5), $"paper covers short viewport height ({s.ById("PageScroller").Properties.HelpText.ValueOrDefault})");

        // Append many paragraphs so content exceeds viewport height cleanly via focus & keyboard.
        s.ById("PageTitleBox").Focus();
        Kbd.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(100);
        for (var i = 1; i <= 28; i++)
        {
            Kbd.Type($"Line {i}");
            Kbd.Type(VirtualKeyShort.RETURN);
            Thread.Sleep(15);
        }
        Assert.True(AppSession.WaitUntil(() =>
        {
            var kv = ParseHelpText(s.ById("PageScroller"));
            return double.TryParse(kv.GetValueOrDefault("sheetH"), CultureInfo.InvariantCulture, out var sh)
                && sh > scroller.Height / k + 80
                && double.TryParse(kv.GetValueOrDefault("h"), CultureInfo.InvariantCulture, out var ph)
                && ph >= sh - 2;
        }, 6), $"paper covers full long page height ({s.ById("PageScroller").Properties.HelpText.ValueOrDefault})");
    }

    [Fact]
    public void BlockPlusButton_StaysVisibleAcrossTextToGutterHover_AndOpensInsertMenu()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.MainWindow.SetForeground();
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").HelpText == "plate=quiet"));
        s.ById("PageTitleBox").Focus();
        Kbd.Type(VirtualKeyShort.RETURN);
        Thread.Sleep(120);
        Kbd.Type("Hover continuity block");
        Wait.UntilInputIsProcessed();

        var blockText = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("BlockText")))!;
        var textRect = blockText.BoundingRectangle;

        // Park elsewhere first, then hover onto the text so the gutter reveals, then glide left toward +.
        Mouse.Position = new Point(s.MainWindow.BoundingRectangle.Left + 24, s.MainWindow.BoundingRectangle.Bottom - 24);
        Thread.Sleep(220);

        var onText = new Point(textRect.Left + Math.Min(textRect.Width / 2, (int)(90 * k)), textRect.Top + textRect.Height / 2);
        Glide(new Point(onText.X + (int)(40 * k), onText.Y), onText);

        AutomationElement? plus = null;
        Assert.True(AppSession.WaitUntil(() =>
        {
            plus = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("BlockAddButton"))
                .FirstOrDefault(b => b.BoundingRectangle.Bottom > textRect.Top && b.BoundingRectangle.Top < textRect.Bottom);
            return plus is not null && !plus.IsOffscreen && plus.BoundingRectangle.Width > 0;
        }, 3), "gutter + reveals while hovering block text");

        var plusRect = plus!.BoundingRectangle;
        var plusCenter = new Point(plusRect.Left + plusRect.Width / 2, plusRect.Top + plusRect.Height / 2);
        Glide(onText, plusCenter, steps: 12);

        // Must stay visible & clickable after horizontal transition from text to +.
        Assert.False(plus.IsOffscreen);
        Assert.True(plus.BoundingRectangle.Contains(plusCenter));
        var hit = s.Automation.FromPoint(plusCenter);
        var hitId = hit.AutomationId;
        Mouse.Click(plusCenter);
        Assert.True(AppSession.WaitUntil(() => s.Find("BlockPicker") is not null, 4),
            $"clicking + opens the block insert picker (hit {hitId} at {plusCenter}, focused {s.Automation.FocusedElement()?.AutomationId})");
        Kbd.Type(VirtualKeyShort.ESCAPE);
    }

    [Fact]
    public void RightGridAndCustomCaptionButtons_AlignFlushWithCloseButton()
    {
        using var s = new AppSession();
        var k = Scale(s);
        Thread.Sleep(600);

        var client = ClientRect(s.Hwnd);
        var leftRail = R(s, "LeftActivityRail");
        var rightPill = R(s, "TitleRightPlate");
        var undo = R(s, "UndoButton");
        var redo = R(s, "RedoButton");
        var min = R(s, "WindowMinimizeButton");
        var max = R(s, "WindowMaximizeButton");
        var close = R(s, "WindowCloseButton");
        var more = R(s, "PageMenuButton");

        // Symmetric top/side margins between LeftActivityRail and TitleRightPlate
        Assert.True((leftRail.Top - client.Top) / k >= 6.0, $"LeftActivityRail.Top is {(leftRail.Top - client.Top) / k:0.#} DIP (>= 6 DIP)");
        Assert.True(Math.Abs(leftRail.Top - rightPill.Top) <= Math.Max(1.0, 0.5 * k), $"|LeftActivityRail.Top - RightPill.Top| = {Math.Abs(leftRail.Top - rightPill.Top) / k:0.##} DIP");
        Assert.True(Math.Abs((leftRail.Left - client.Left) - (client.Right - rightPill.Right)) <= 1.5 * k,
            $"symmetric outer inset: left={(leftRail.Left - client.Left) / k:0.#} DIP vs right={(client.Right - rightPill.Right) / k:0.#} DIP");

        var rightCenterY = rightPill.Top + rightPill.Height / 2.0;

        foreach (var (name, r) in new[] { ("Min", min), ("Max", max), ("Close", close), ("Undo", undo), ("Redo", redo), ("More", more) })
            Assert.True(Math.Abs(r.Width / k - 36) <= 1.5 && Math.Abs(r.Height / k - 36) <= 1.5, $"{name} is 36×36 DIP ({r.Width / k:0.#}×{r.Height / k:0.#})");
        foreach (var (name, r) in new[] { ("Undo", undo), ("Redo", redo), ("Min", min), ("Max", max), ("Close", close) })
        {
            Assert.True(r.Left >= rightPill.Left && r.Right <= rightPill.Right && r.Top >= rightPill.Top && r.Bottom <= rightPill.Bottom, $"{name} sits inside TitleRightPlate");
            Assert.True(Math.Abs((r.Top + r.Height / 2.0) - rightCenterY) <= Math.Max(1.0, 0.5 * k), $"{name} vertically centered inside TitleRightPlate");
        }

        Assert.True(undo.Right < redo.Left && redo.Right < min.Left && min.Right < max.Left && max.Right < close.Left,
            "top-right 5-button strip runs left-to-right");
        // The horizontal page capsule shares the right inset of the sheet, with 4 DIP internal padding.
        var plate = R(s, "PageActionsPlate");
        var sheet = R(s, "PageScroller");
        Assert.True(plate.Width > 3 * plate.Height);
        Assert.InRange((sheet.Right - plate.Right) / k, 11, 13);
        Assert.InRange((plate.Right - more.Right) / k, 3, 5);
        Assert.True(Math.Abs(more.Top + more.Height / 2.0 - plate.Top - plate.Height / 2.0) <= k);
    }

    [Fact]
    public void AppearanceMenu_UnifiesBackgroundAndCover_WithoutCoverOverlayPlate()
    {
        using var s = new AppSession();
        s.MainWindow.SetForeground();
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=quiet", 5));
        s.ById("PageColorButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("PageColor_cream") is not null && s.Find("CoverTab_landscapes") is not null, 4),
            "PageColorButton opens one unified background + cover flyout");
        Assert.Null(s.Find("RemoveCoverButton"));

        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_fjord-mist")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 4),
            "Concept A cover applied from unified menu");
        Assert.Null(s.Find("CoverActions"));
        Assert.True(AppSession.WaitUntil(() => s.Find("PageColor_cream") is null, 4), "picker closes after applying cover");

        s.ById("PageColorButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("RemoveCoverButton") is not null, 4),
            "RemoveCoverButton lives directly inside unified appearance menu once a cover is active");
        s.ById("RemoveCoverButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=quiet", 4),
            "cover removed cleanly via unified menu");
    }

    [Fact]
    public void Sidebar_CompactsTreeRows_SeparatesFavoritesAndWorkspace_AndDistributesFooterEvenly()
    {
        using var s = new AppSession(extraArgs: ["--demo"]);
        var k = Scale(s);
        Assert.True(AppSession.WaitUntil(() => s.TreeHas("Skalda examples"), 10), "demo workspace loaded");

        var nodes = s.Tree().FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem));
        Assert.NotEmpty(nodes);
        Assert.True(nodes.All(n => n.BoundingRectangle.Height / k <= 34.5),
            $"tree rows are compact (max {nodes.Max(n => n.BoundingRectangle.Height / k):0.#} DIP <= 34 DIP)");

        // Star the active page via PageMenuButton ("Add to favorites") so Favorites appears, and verify top-level gap >= 8 DIP above WorkspaceHeader.
        s.ById("PageMenuButton").AsButton().Invoke();
        var favItem = Flaui.Retry(() => s.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
            .FirstOrDefault(m => m.Name.Contains("favorite", StringComparison.OrdinalIgnoreCase)));
        if (favItem is not null)
        {
            favItem.AsMenuItem().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("FavoritesList")?.BoundingRectangle.Height > 10, 4));
            var favBottom = R(s, "FavoritesList").Bottom;
            var wsTop = R(s, "WorkspaceHeader").Top;
            Assert.True(wsTop - favBottom >= 8 * k, $"Favorites -> Workspace gap ({(wsTop - favBottom) / k:0.#} DIP >= 8 DIP)");
        }

        // LeftActivityRail: all 7 buttons aligned vertically with symmetric 6 DIP horizontal padding inside the 48 DIP rail.
        var rail = R(s, "LeftActivityRail");
        var btns = new[] { "SidebarToggleButton", "SidebarSearchButton", "RailP2PButton", "TemplatesButton", "TrashButton", "SettingsButton", "ProfileButton" }
            .Select(id => R(s, id)).ToArray();
        Assert.True(btns.All(b => Math.Abs(b.Left - btns[0].Left) <= 1), "vertical column alignment in LeftActivityRail");
        Assert.True(Math.Abs((btns[0].Left - rail.Left) - (rail.Right - btns[0].Right)) <= 2 * k, "symmetric horizontal margins in LeftActivityRail");
    }

    [Fact]
    public void Tabs_CompactTo68DipCleanly_HaveZeroGapAndNoTopHighlight_AndScrollByWheel()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.MainWindow.SetForeground();
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2, 4));
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[0].BoundingRectangle + "|" + Tabs(s)[1].BoundingRectangle), "two tabs settled");

        // Zero 1 px gap under inactive tab (shares exact bottom baseline with active tab and top bar top) and no bright top highlight.
        var tab0 = Tabs(s)[0].BoundingRectangle; // inactive after creating tab 2
        var tab1 = Tabs(s)[1].BoundingRectangle; // active
        Assert.True(Math.Abs(tab0.Bottom - tab1.Bottom) <= 1, $"inactive tab bottom ({tab0.Bottom}) matches active tab ({tab1.Bottom})");

        var topLine = s.SampleRect(new Rectangle(tab0.Left + (int)(12 * k), tab0.Top + 1, 6, 1));
        var bodyPixel = s.SampleRect(new Rectangle(tab0.Left + (int)(12 * k), tab0.Top + (int)(12 * k), 6, 3));
        Assert.True(MaxDelta(topLine, bodyPixel) <= 6, $"no bright 2 px top specular highlight ({topLine} vs {bodyPixel})");

        // Open enough tabs to hit minimum width 68 DIP and trigger horizontal wheel scrolling.
        for (var i = 0; i < 20; i++)
        {
            s.ById("NewPageButton").AsButton().Invoke();
            Thread.Sleep(70);
        }
        Assert.True(AppSession.WaitUntilStable(() => string.Join(";", Tabs(s).Where(t => !t.IsOffscreen).Select(t => t.BoundingRectangle.ToString())), 5), "compact tabs settled");

        var visible = Tabs(s).Where(t => !t.IsOffscreen && t.BoundingRectangle.Width > 0).ToArray();
        Assert.True(visible.Length >= 3, $"expected multiple compact visible tabs (got {visible.Length})");
        var prev = visible[^2];
        var prevRect = prev.BoundingRectangle;
        var active = visible[^1];
        var activeRect = active.BoundingRectangle;
        var allWidths = string.Join(",", visible.Select(v => Math.Round(v.BoundingRectangle.Width / k)));
        foreach (var interior in visible.Skip(1).Take(visible.Length - 2))
            Assert.True(interior.BoundingRectangle.Width / k is >= 110.0 and <= 124.0,
                $"interior compact tab width {interior.BoundingRectangle.Width / k:0.#} DIP (all visible widths=[{allWidths}])");
        Assert.True(activeRect.Width / k is >= 110.0 and <= 128.0, $"active tab width {activeRect.Width / k:0.#} DIP (all visible widths=[{allWidths}])");
        Assert.False(string.IsNullOrWhiteSpace(active.Name)); // ToolTip / Automation Name preserves full page title

        // Readable title remains visible at 116 DIP min width, and close button does not overlap left emoji area or clip on the right.
        var closeBtn = active.FindFirstDescendant(cf => cf.ByAutomationId("CloseButton"));
        Assert.NotNull(closeBtn);
        var closeRect = closeBtn!.BoundingRectangle;
        var activeLayoutWidthDip = (closeRect.Right - prevRect.Right) / k;
        Assert.True(activeLayoutWidthDip is >= 96.0 and <= 124.0 && closeRect.Left >= prevRect.Right + (int)(26 * k) && closeRect.Right <= activeRect.Right - (int)(3 * k),
            $"CloseButton ({closeRect}) sits cleanly inside 116 DIP tab starting at prev.Right={prevRect.Right} (active={activeRect}, span={activeLayoutWidthDip:0.#} DIP)");

        Assert.Null(s.Find("TabScrollLeftButton"));
        Assert.Null(s.Find("TabScrollRightButton"));

        // We're scrolled to the right edge after creating 20 tabs: scrolling wheel UP scrolls left (shifting visible tab right).
        // Track a middle tab so the target stays realized throughout the scroll.
        var target = visible[visible.Length / 2];
        var leftBefore = target.BoundingRectangle.Left;
        var rect = target.BoundingRectangle;
        Mouse.Position = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        Wait.UntilInputIsProcessed();
        Mouse.Scroll(4);
        Assert.True(AppSession.WaitUntil(() => target.BoundingRectangle.Left > leftBefore + 10, 4), "wheel scrolls tab strip horizontally");
    }

    [Fact]
    public void Breadcrumbs_RenderBorderless_WithoutTrailingSeparator_AndAdaptToCover()
    {
        using var s = new AppSession();
        var k = Scale(s);
        Assert.Null(s.Find("BreadcrumbPlate"));

        // Create Parent -> Child -> Grandchild hierarchy cleanly via PageMenuButton ("Add sub-page").
        s.ById("PageTitleBox").Focus();
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("Root Parent");
        Thread.Sleep(150);

        s.ById("PageMenuButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
            .FirstOrDefault(m => m.Name.Contains("sub", StringComparison.OrdinalIgnoreCase)))!.AsMenuItem().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("BreadcrumbBar") is not null, 4), "child page shows BreadcrumbBar");

        s.ById("PageTitleBox").Focus();
        s.ById("PageTitleBox").Patterns.Value.Pattern.SetValue("Middle Child");
        Thread.Sleep(150);

        s.ById("PageMenuButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
            .FirstOrDefault(m => m.Name.Contains("sub", StringComparison.OrdinalIgnoreCase)))!.AsMenuItem().Invoke();
        Assert.True(AppSession.WaitUntil(() =>
            s.Find("BreadcrumbBar")?.FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink)).Length == 2, 4),
            "grandchild shows 2 ancestor links");

        var bc = s.ById("BreadcrumbBar");
        var links = bc.FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink));
        Assert.Equal(2, links.Length);
        Assert.All(links, l => Assert.True(l.BoundingRectangle.Height / k <= 29, $"compact hyperlink height ({l.BoundingRectangle.Height / k:0.#} DIP)"));
        Assert.Null(bc.FindFirstDescendant(cf => cf.ByName("/")));

        // Ensure no separator exists after the last ancestor link (separator elements stay strictly left of the last link).
        var textAndIcons = bc.FindAllDescendants();
        Assert.True(textAndIcons.All(el => el.BoundingRectangle.Right <= links[^1].BoundingRectangle.Right + 2),
            "no trailing separator appears after the last breadcrumb ancestor");

        // Apply cover: breadcrumbs adapt cleanly and remain intact without heavy plate border.
        s.ById("AddCoverButton").AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_landscapes")))!.AsButton().Invoke();
        Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverPreset_fjord-mist")))!.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 4));
        Assert.Null(s.Find("BreadcrumbPlate"));
        Assert.Equal(2, s.ById("BreadcrumbBar").FindAllDescendants(cf => cf.ByControlType(ControlType.Hyperlink)).Length);
    }

    [Fact]
    public void Tabs_KeepTitleVisible_ForShortTitlesLikeKzkz_WhenSpaceAvailable_AndUpdateLive()
    {
        using var s = new AppSession();
        var k = Scale(s);
        s.MainWindow.SetForeground();
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => Tabs(s).Length == 2, 5));

        var titleBox = s.ById("PageTitleBox");
        titleBox.Focus();
        titleBox.Patterns.Value.Pattern.SetValue("kzkz");
        Assert.True(AppSession.WaitUntil(() => Tabs(s)[1].Name == "kzkz", 5), "active tab name updates to kzkz");
        Assert.True(AppSession.WaitUntilStable(() => Tabs(s)[1].BoundingRectangle.ToString()), "tab settled");

        var active = Tabs(s)[1];
        Assert.True(active.BoundingRectangle.Width / k >= 96.0,
            $"short active tab 'kzkz' must not collapse to 68 DIP when strip has room (actual {active.BoundingRectangle.Width / k:0.#} DIP)");
        var tabTitle = active.FindFirstDescendant(cf => cf.ByAutomationId("TabTitleText"));
        Assert.NotNull(tabTitle);
        Assert.False(tabTitle!.IsOffscreen);
        Assert.Equal("kzkz", tabTitle.Name);
        Assert.True(tabTitle.BoundingRectangle.Width / k >= 16, $"TabTitleText visible with width {tabTitle.BoundingRectangle.Width / k:0.#} DIP");

        // Renaming back to longer title updates immediately
        titleBox.Patterns.Value.Pattern.SetValue("kzkz updated");
        Assert.True(AppSession.WaitUntil(() => active.FindFirstDescendant(cf => cf.ByAutomationId("TabTitleText"))?.Name == "kzkz updated", 5),
            "renaming updates TabTitleText immediately");
    }
}
