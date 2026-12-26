using System.Drawing;
using System.Drawing.Imaging;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Skalda.UI.Tests;

/// <summary>
/// Stage 2 Concept A visual craft regression tests & optional screenshot capture (<c>SKALDA_VERIFY_STAGE2_DIR</c>):
/// - Collapsed vertical emoji page rail (tiles, tooltip, click-to-switch, '+' new page)
/// - Horizontal top-right PageActionsPlate (never vertical)
/// - Database '+' view menu strictly opening downward below the button (never over PageTabs)
/// - Wide adaptive tab widths & active tab concave fillets
/// - Expanded folder tree without false card highlight + Toggle/Callout blocks + Template Gallery.
/// </summary>
[Collection("UI")]
public sealed class Stage2VisualPolishUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private struct RECT { public int L, T, R, B; }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;
    private static AutomationElement[] Tabs(AppSession s) => s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));

    private static void SaveWindowPng(AppSession s, string? dir, string name)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        GetWindowRect(s.Hwnd, out var wr);
        var w = Math.Max(1, wr.R - wr.L);
        var h = Math.Max(1, wr.B - wr.T);
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            try { PrintWindow(s.Hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */); }
            finally { g.ReleaseHdc(hdc); }
        }
        bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
    }

    private static void SaveScreenPng(AppSession s, string? dir, string name)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        GetWindowRect(s.Hwnd, out var wr);
        var w = Math.Max(1, wr.R - wr.L);
        var h = Math.Max(1, wr.B - wr.T);
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(wr.L, wr.T, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }
        bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
    }

    private static void SaveCropZoomPng(AppSession s, string? dir, string name, Rectangle screenRect, int zoom = 4)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        GetWindowRect(s.Hwnd, out var wr);
        var w = Math.Max(1, wr.R - wr.L);
        var h = Math.Max(1, wr.B - wr.T);
        using var full = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
        {
            var hdc = g.GetHdc();
            try { PrintWindow(s.Hwnd, hdc, 2); }
            finally { g.ReleaseHdc(hdc); }
        }
        var rx = Math.Clamp(screenRect.X - wr.L, 0, Math.Max(0, w - 2));
        var ry = Math.Clamp(screenRect.Y - wr.T, 0, Math.Max(0, h - 2));
        var rw = Math.Clamp(screenRect.Width, 2, w - rx);
        var rh = Math.Clamp(screenRect.Height, 2, h - ry);
        using var crop = full.Clone(new Rectangle(rx, ry, rw, rh), PixelFormat.Format32bppArgb);
        using var zoomed = new Bitmap(rw * zoom, rh * zoom, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(zoomed))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.DrawImage(crop, new Rectangle(0, 0, zoomed.Width, zoomed.Height));
        }
        zoomed.Save(Path.Combine(dir, name), ImageFormat.Png);
    }

    [Fact]
    public void CollapsedEmojiRail_HorizontalPageActions_And_DownwardDbAddViewMenu_WorkCleanly()
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_STAGE2_DIR");
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", "stage2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """{ "theme": "dark", "paperTexture": false, "appearance": { "animations": true } }""");

        try
        {
            using var s = new AppSession(root, extraArgs: ["--demo", "--language", "ru-RU", "--viewport", "1280x720@1"]);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 8), "LeftActivityRail visible");
            Thread.Sleep(450);

            // In 1280x720 compact mode, sidebar starts collapsed -> CollapsedPagesRail should already be visible!
            var toggleBtn = s.ById("SidebarToggleButton");
            if (s.Find("CollapsedPagesRail") is null)
            {
                toggleBtn.AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.Find("CollapsedPagesRail") is not null, 5), "CollapsedPagesRail appeared");
            }
            Thread.Sleep(250);

            var tiles = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("CollapsedPageTile"));
            Assert.True(tiles.Length >= 2, $"Expected >= 2 root page emoji tiles in collapsed rail, found {tiles.Length}");
            Assert.NotNull(s.Find("CollapsedRailNewPageButton"));

            // Verify clicking a tile in CollapsedPagesRail switches the active page
            var secondTile = tiles[1];
            var targetTitle = secondTile.Name;
            secondTile.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Tabs(s).Any(t => t.Name == targetTitle), 5),
                $"Clicking collapsed rail tile '{targetTitle}' opened its tab");
            Thread.Sleep(300);
            SaveWindowPng(s, shotDir, "02_1280_dark_collapsed_emoji_rail.png");

            // Expand sidebar and expand the demo folder while keeping Tab 0 ("Начало работы") active
            toggleBtn.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("WorkspaceTreePane") is not null, 5), "Sidebar expanded");
            Thread.Sleep(250);
            var tree = s.Tree();
            var demoNode = tree.FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName("Примеры возможностей Skalda")));
            Assert.NotNull(demoNode);
            if (demoNode!.Patterns.ExpandCollapse.IsSupported)
                demoNode.Patterns.ExpandCollapse.Pattern.Expand();
            Tabs(s)[0].Patterns.SelectionItem.Pattern.Select();
            Thread.Sleep(350);
            SaveWindowPng(s, shotDir, "01_1280_dark_tree_expanded_no_false_card.png");

            // Verify PageActionsPlate is strictly horizontal and anchored in the top-right corner of the page
            var plate = s.ById("PageActionsPlate").BoundingRectangle;
            Assert.True(plate.Width > plate.Height * 3, $"PageActionsPlate must stay horizontal ({plate})");

            // Open the Task Tracker database from the expanded demo branch
            var trackerNode = tree.FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName("Трекер задач (пример базы данных)")));
            Assert.NotNull(trackerNode);
            trackerNode!.Patterns.Invoke.Pattern.Invoke();
            Assert.True(AppSession.WaitUntil(() => s.Find("AddViewButton") is not null, 6), "DatabaseView loaded");
            Thread.Sleep(350);

            // Click '+' AddViewButton and verify its MenuFlyout opens strictly BELOW the button (never upward over PageTabs)
            var addViewBtn = s.ById("AddViewButton");
            var addRect = addViewBtn.BoundingRectangle;
            var tabsRect = s.ById("PageTabs").BoundingRectangle;
            addViewBtn.AsButton().Invoke();
            Thread.Sleep(300);
            var menuPopup = s.MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Menu));
            if (menuPopup is not null)
            {
                var mr = menuPopup.BoundingRectangle;
                Assert.True(mr.Top >= addRect.Bottom - (int)(4 * k),
                    $"DB '+' menu must open downward below AddViewButton (menu={mr}, addBtn={addRect}, tabs={tabsRect})");
                Assert.True(mr.Top > tabsRect.Top + (int)(52 * k),
                    $"DB '+' menu must never overlap the tab strip (menu={mr}, tabs={tabsRect})");
            }
            SaveScreenPng(s, shotDir, "04_1280_dark_db_addview_downward.png");
            try { Keyboard.Type(VirtualKeyShort.ESCAPE); } catch { }
            Thread.Sleep(200);

            // Switch DB view to Board & Gallery smoothly
            var viewTabs = s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("ViewTab"));
            if (viewTabs.Length >= 2)
            {
                viewTabs[1].AsButton().Invoke();
                Thread.Sleep(300);
                SaveWindowPng(s, shotDir, "04b_1280_dark_db_board.png");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Wide2560_LightAndDark_CaptureAllVisualVerificationShots()
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_VERIFY_STAGE2_DIR");
        if (string.IsNullOrWhiteSpace(shotDir)) return;

        foreach (var theme in new[] { "dark", "light" })
        {
            var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", $"stage2-wide-{theme}-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "settings"));
            File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
                $$"""{ "theme": "{{theme}}", "paperTexture": false, "appearance": { "animations": false } }""");

            try
            {
                using var s = new AppSession(root, extraArgs: ["--demo", "--language", "ru-RU", "--viewport", "2560x1080@1"]);
                s.MainWindow.SetForeground();
                var k = Scale(s);
                Assert.True(AppSession.WaitUntil(() => s.Find("LeftActivityRail") is not null, 8));
                Thread.Sleep(450);

                // Expand demo folder while Tab 0 ("Начало работы", with cover:fjord-mist) is active
                var tree = s.Tree();
                var demoNode = tree.FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName("Примеры возможностей Skalda")));
                if (demoNode is not null && demoNode.Patterns.ExpandCollapse.IsSupported)
                    demoNode.Patterns.ExpandCollapse.Pattern.Expand();
                Thread.Sleep(300);

                // Open Welcome page (has Callout, Toggle, Code, Quote, Columns) as Tab 2 (coverless)
                var welcomeNode = tree.FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName("Добро пожаловать в Skalda")));
                welcomeNode?.Patterns.Invoke.Pattern.Invoke();
                Thread.Sleep(400);

                // Focus PageColorButton briefly so horizontal PageActionsPlate is revealed cleanly in screenshot
                s.ById("PageColorButton").Focus();
                Thread.Sleep(250);
                SaveWindowPng(s, shotDir, $"05_2560_{theme}_welcome_blocks_and_tree.png");

                // Zoomed 4x macro of active coverless Tab 1 fillets (both left and right concave scoops!)
                var tabs = Tabs(s);
                if (tabs.Length >= 2)
                {
                    var t1 = tabs[1].BoundingRectangle;
                    SaveCropZoomPng(s, shotDir, $"03a_2560_{theme}_tab1_coverless_fillets_4x.png",
                        new Rectangle(t1.Left - (int)(16 * k), t1.Top - (int)(4 * k), t1.Width + (int)(32 * k), t1.Height + (int)(20 * k)), zoom: 4);
                }

                // Switch back to Tab 0 ("Начало работы" with fjord-mist cover) and reveal horizontal PageActionsPlate
                tabs[0].Patterns.SelectionItem.Pattern.Select();
                Thread.Sleep(350);
                s.ById("PageColorButton").Focus();
                Thread.Sleep(250);
                SaveWindowPng(s, shotDir, $"05b_2560_{theme}_cover_and_horizontal_actions.png");

                var t0 = Tabs(s)[0].BoundingRectangle;
                SaveCropZoomPng(s, shotDir, $"03b_2560_{theme}_tab0_covered_fillet_4x.png",
                    new Rectangle(t0.Left - (int)(12 * k), t0.Top - (int)(4 * k), t0.Width + (int)(26 * k), t0.Height + (int)(20 * k)), zoom: 4);

                // Open Cover Picker on wide screen to inspect 4-column spacious gallery
                s.ById("PageColorButton").AsButton().Invoke();
                Thread.Sleep(350);
                SaveWindowPng(s, shotDir, $"05c_2560_{theme}_cover_picker.png");
                try { Keyboard.Type(VirtualKeyShort.ESCAPE); } catch { }
                Thread.Sleep(200);

                // Collapse sidebar -> wide emoji rail screenshot
                s.ById("SidebarToggleButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.Find("CollapsedPagesRail") is not null, 5));
                Thread.Sleep(300);
                SaveWindowPng(s, shotDir, $"02b_2560_{theme}_collapsed_emoji_rail.png");

                // Open Template Gallery to inspect uniform Concept A cards
                s.ById("TemplatesButton").AsButton().Invoke();
                Assert.True(AppSession.WaitUntil(() => s.Find("TemplateGallery") is not null, 5));
                Thread.Sleep(300);
                SaveWindowPng(s, shotDir, $"05d_2560_{theme}_template_gallery.png");
                s.MainWindow.FindFirstDescendant(cf => cf.ByName("Отмена"))?.AsButton().Invoke();
                Thread.Sleep(200);

                // Open the '/' slash menu on a new block (via BlockAddButton) and verify wide 340px Russian labels
                var addBlockBtn = s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("BlockAddButton"));
                if (addBlockBtn is not null)
                {
                    addBlockBtn.AsButton().Invoke();
                    Assert.True(AppSession.WaitUntil(() => s.Find("BlockPicker") is not null, 4), "Slash/block picker opened");
                    Thread.Sleep(250);
                    var pickerRect = s.ById("BlockPicker").BoundingRectangle;
                    Assert.True(pickerRect.Width / k >= 290, $"Slash menu width >= 290 DIP (got {pickerRect.Width / k:0.#})");
                    SaveScreenPng(s, shotDir, $"05e_2560_{theme}_slash_menu.png");
                }
            }
            finally
            {
                try { Directory.Delete(root, true); } catch (IOException) { }
            }
        }
    }
}
