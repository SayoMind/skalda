using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Skalda.Core;
using Skalda.Core.Editing;

namespace Skalda.UI.Tests;

/// <summary>
/// The raised work area, the cover under the scrolling sheet, coloured pages and tabs, the bigger drag handles, the
/// sidebar branch plate and the "no transparency" switch, through the real window.
/// </summary>
[Collection("UI")]
public class VisualPolishUiTests
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static bool Shots => Environment.GetEnvironmentVariable("SKALDA_UI_SHOTS") == "1";

    /// <summary>A page with a cover, a colour, a long body and a to-do; a board with sub-pages for the sidebar plate.</summary>
    private static string Seed()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var ws = Workspace.Create(Path.Combine(root, "vault"), "Polish");
        var ed = ws.CreateEditor();
        var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Colour lab", "🎨");
        var id = page.Block.Id;
        var ops = new List<Operation> { page, Ops.CreateBlock(Skalda.Core.Model.BlockTypes.Todo, id, "A", Skalda.Core.Model.RichText.Plain("Check the handle")) };
        var keys = Skalda.Core.Ordering.FractionalIndex.Sequence("A", null, 40);
        for (var i = 0; i < 40; i++) ops.Add(Ops.Paragraph(id, keys[i], $"Line {i + 1}: a paragraph long enough to fill the page so that it can scroll over the cover."));
        ed.Commit(ops);
        ed.Commit([new SetPageMeta(id, ws.Blocks.GetPageMeta(id)! with { Cover = "color:#C84B45", Background = "sage" })]);
        var board = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Board", "📋");
        ed.Commit([board]);
        ed.Commit([Ops.CreatePage(board.Block.Id, "a", "First child"), Ops.CreatePage(board.Block.Id, "b", "Second child")]);
        return root;
    }

    /// <summary>Opens a page from the sidebar and waits until its tab is the selected one (a click can land on a row that is still moving).</summary>
    private static void Open(AppSession s, string title)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            s.Tree().FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem).And(cf.ByName(title)))!.Click();
            if (AppSession.WaitUntil(() => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))
                    .Any(t => t.Name == title && t.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true), 5))
                break;
        }
        Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox") is not null), $"{title} opens");
        Thread.Sleep(600);
    }

    [Fact]
    public void ColouredPage_TheSheetSlidesOverTheCover_AndTheIconScrollsWithIt()
    {
        var root = Seed();
        try
        {
            using var s = new AppSession(root);
            Open(s, "Colour lab");
            if (Shots) s.Screenshot("polish-top");
            var body = s.ById("PageScroller").BoundingRectangle;
            var icon = s.ById("PageIconButton").BoundingRectangle;
            var probe = new Point(body.Left + body.Width / 2 + 200, body.Top + 60); // inside the cover, away from text and buttons
            var before = Pixel(s, probe);
            Assert.True(before.R > 180 && before.R > before.B + 40, $"the cover is visible at the top ({before})");

            s.ById("PageScroller").Patterns.Scroll.Pattern.SetScrollPercent(-1, 60);
            Thread.Sleep(600);
            if (Shots) s.Screenshot("polish-scrolled");
            var after = Pixel(s, probe);
            // the sheet (page colour) now covers the cover where it was
            Assert.False(after.R > 180 && after.R > after.B + 40, $"the sheet covers the cover after scrolling ({after})");
            var iconAfter = s.Find("PageIconButton")?.BoundingRectangle ?? Rectangle.Empty;
            Assert.True(iconAfter.IsEmpty || iconAfter.Bottom <= body.Top + 1 || iconAfter.Top < icon.Top - 100, $"the icon scrolled up with the page ({icon.Top} → {iconAfter.Top})");

        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    /// <summary>A pixel of the window (screen coordinates), read from a PrintWindow capture.</summary>
    private static Color Pixel(AppSession s, Point screen)
    {
        var file = s.Screenshot("probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var bmp = new Bitmap(file);
            var w = s.MainWindow.BoundingRectangle;
            return bmp.GetPixel(Math.Clamp(screen.X - w.Left, 0, bmp.Width - 1), Math.Clamp(screen.Y - w.Top, 0, bmp.Height - 1));
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    /// <summary>Screenshots of the light theme for review (only with SKALDA_UI_SHOTS=1).</summary>
    [Fact]
    public void LightTheme_Screenshots()
    {
        if (!Shots) return;
        var root = Seed();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "settings"));
            File.WriteAllText(Path.Combine(root, "settings", "settings.json"), "{\"theme\":\"light\"}");
            using var s = new AppSession(root);
            Open(s, "Colour lab");
            s.Screenshot("polish-light");
            var board = s.Tree().FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem).And(cf.ByName("Board")))!;
            board.Patterns.ExpandCollapse.Pattern.Expand();
            Open(s, "Board");
            s.Screenshot("polish-light-board");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void PageBackgroundPicker_SetsAndResetsTheColour()
    {
        var root = Seed();
        try
        {
            using var s = new AppSession(root);
            Open(s, "Colour lab");
            s.ById("PageColorButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("PageColor_lavender") is not null), "the picker opens");
            Assert.Equal("sage", Background(root));
            s.ById("PageColor_lavender").AsButton().Invoke();
            var saved = AppSession.WaitUntil(() => Background(root) == "lavender");
            if (!saved)
            {
                s.Screenshot("polish-picker-debug");
                var logs = Directory.GetFiles(Path.Combine(root, "settings", "logs"), "*.log");
                Assert.Fail("not saved; log: " + (logs.Length > 0 ? File.ReadAllText(logs[0])[^Math.Min(3000, File.ReadAllText(logs[0]).Length)..] : "none") + " now=" + Background(root));
            }

            // the picker closed after the choice; open it again
            Assert.True(AppSession.WaitUntil(() => s.Find("PageColorReset") is null), "the picker closes after a choice");
            Thread.Sleep(400);
            s.ById("PageColorButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("PageColorReset") is not null), "the picker opens again");
            s.ById("PageColorReset").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Background(root) is null), "reset to the default colour");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    private static string? Background(string root)
    {
        using var ws = Workspace.Open(Path.Combine(root, "vault"));
        return ws.Blocks.GetPageMeta(ws.Blocks.GetPageTree().First(p => p.Title == "Colour lab").Id)!.Background;
    }

    [Fact]
    public void TheDragHandle_IsBig_AndNeverTouchesTheCheckBox()
    {
        var root = Seed();
        try
        {
            using var s = new AppSession(root);
            Open(s, "Colour lab");
            var todo = s.ById("TodoCheck", TimeSpan.FromSeconds(15));
            Mouse.MoveTo(new Point(todo.BoundingRectangle.Right + 60, todo.BoundingRectangle.Top + todo.BoundingRectangle.Height / 2));
            Thread.Sleep(400);
            var box = todo.BoundingRectangle;
            var handle = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("BlockHandle"))
                .Select(e => e.BoundingRectangle).First(r => r.Bottom > box.Top && r.Top < box.Bottom);
            var scale = Scale(s);
            Assert.True(handle.Width / scale >= 27.5 && handle.Height / scale >= 29.5, $"the handle is {handle.Width / scale:0}×{handle.Height / scale:0} DIPs");
            Assert.True(handle.Right + 6 * scale <= box.Left, $"a clear gap before the check box ({handle.Right} vs {box.Left})");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void TurningOffTransparency_DisablesTheMaterialControls_AndIsSaved()
    {
        using var s = new AppSession();
        s.ById("SettingsButton").AsButton().Invoke();
        var nav = s.ById("SettingsNav");
        Flaui.Retry(() => nav.FindFirstDescendant(cf => cf.ByName("Appearance & Themes")))!.Click();
        Assert.True(AppSession.WaitUntil(() => s.Find("ResetAppearanceButton") is not null), "the appearance page is shown");
        var toggle = Flaui.Retry(() => s.Find("DisableTransparencySwitch"));
        Assert.NotNull(toggle);
        Assert.NotNull(s.Find("PaperTextureSwitch"));
        toggle!.Patterns.Toggle.Pattern.Toggle();
        Assert.True(AppSession.WaitUntil(() => Settings(s).GetProperty("appearance").GetProperty("disableTransparency").GetBoolean()), "saved");
        s.ById("ExperimentalExpander").Patterns.ExpandCollapse.Pattern.Expand();
        Assert.True(AppSession.WaitUntil(() => s.Find("BackdropCombo") is { IsEnabled: false }), "the material choice is disabled");
        Assert.False(s.ById("TranslucentSidebarSwitch").IsEnabled);
        Assert.NotNull(s.Find("TransparencyOffNotice"));
        if (Shots) s.Screenshot("polish-no-transparency");
    }

    private static JsonElement Settings(AppSession s) => JsonDocument.Parse(File.ReadAllText(Path.Combine(s.SettingsDir, "settings.json"))).RootElement;

    [Fact]
    public void AnExpandedBoard_AndItsChildren_SitOnOnePlate()
    {
        var root = Seed();
        try
        {
            using var s = new AppSession(root);
            var board = s.Tree().FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem).And(cf.ByName("Board")))!;
            board.Patterns.ExpandCollapse.Pattern.Expand();
            Assert.True(AppSession.WaitUntil(() => s.TreeHas("Second child")), "the children appear");
            Assert.True(AppSession.WaitUntilStable(() => string.Join(";", new[] { "Board", "First child", "Second child" }
                .Select(n => s.Tree().FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem).And(cf.ByName(n)))?.BoundingRectangle.ToString()))), "rows settled");
            var rows = new[] { "Board", "First child", "Second child" }
                .Select(n => s.Tree().FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem).And(cf.ByName(n)))!.BoundingRectangle).ToList();
            // one surface: each row starts right where the previous ends (<= 3 px at fractional DPI)
            Assert.True(Math.Abs(rows[1].Top - rows[0].Bottom) <= 3 && Math.Abs(rows[2].Top - rows[1].Bottom) <= 3, $"rows touch: {string.Join(" ", rows)}");
            if (Shots) s.Screenshot("polish-sidebar-plate");
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
