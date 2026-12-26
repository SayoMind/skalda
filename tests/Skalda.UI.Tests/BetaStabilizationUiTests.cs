using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// Regression tests &amp; 5-frame visual capture suite for v0.4.0-beta.1 stabilization:
/// - Block 1.2: Zero ClassFactory or unhandled errors in startup/restore log
/// - Block 2: theme=system + Dark OS + backdrop=mica + gradient=off (dark SettingsCards with WCAG AA contrast + pure dark shadow with 0 whitish haze)
/// - Block 3: All 4 rounded 10 DIP corners of ContentSheet (6x nearest-neighbor composite crop)
/// - Block 4: Deterministic TreeView expand/collapse cycles with animations ON (all child subpages visible, zero Opacity=0 blank gaps)
/// </summary>
[Collection("UI")]
public sealed class BetaStabilizationUiTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;

    private static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    [Fact]
    public void ThemeSystem_WithDarkOs_AndMica_RendersDarkSettingsCards_CleanDarkShadow_AndCleanStartupLog()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        // Save a window geometry in session.json so RestoreWindowGeometry() ALSO runs at startup (verifying 0 ClassFactory errors!)
        File.WriteAllText(Path.Combine(root, "settings", "session.json"),
            """{ "format": 1, "window": { "x": 80, "y": 60, "width": 1340, "height": 840, "maximized": false }, "vaults": {} }""");
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """
            {
              "theme": "system",
              "appearance": {
                "backdrop": "mica",
                "disableTransparency": false,
                "animations": true,
                "paperTexture": false,
                "gradient": { "enabled": false }
              }
            }
            """);

        var prevEnv = Environment.GetEnvironmentVariable("SKALDA_SIMULATE_OS_THEME");
        Environment.SetEnvironmentVariable("SKALDA_SIMULATE_OS_THEME", "dark");
        try
        {
            using var s = new AppSession(root, extraArgs: ["--demo"]);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntil(() => s.Find("ContentSheet") is not null, 8));
            Thread.Sleep(500);

            // 1. Check log file: 0 ClassFactory messages, 0 ERROR/WARN lines!
            var logDir = Path.Combine(s.SettingsDir, "logs");
            var logFiles = Directory.Exists(logDir) ? Directory.GetFiles(logDir, "*.log") : [];
            Assert.NotEmpty(logFiles);
            var logContent = string.Join("\n", logFiles.Select(File.ReadAllText));
            Assert.DoesNotContain("ClassFactory", logContent, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("window position was not restored", logContent, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ExecuteReader", logContent, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ERROR ", logContent, StringComparison.Ordinal);

            // 2. Verify ContentSheet interior is Dark (#1E1E1E) and bottom/left shadow perimeter has ZERO whitish/milky haze
            var pageTabs = s.ById("PageTabs").BoundingRectangle;
            var sheet = s.ById("ContentSheet").BoundingRectangle;
            var sheetInterior = s.SampleRect(new Rectangle(sheet.Left + (int)(50 * k), sheet.Top + (int)(80 * k), 12, 12));
            Assert.True(sheetInterior.R < 55 && sheetInterior.G < 55 && sheetInterior.B < 55,
                $"Expected dark ContentSheet under theme=system + Dark OS; got {sheetInterior}");

            // Sample clean Mica backdrop in empty header strip vs shadow corridor 3 DIP below ContentSheet
            var cleanMica = s.SampleRect(new Rectangle(sheet.Left + sheet.Width / 2, pageTabs.Top + (int)(18 * k), 12, 4));
            var shadowBelow = s.SampleRect(new Rectangle(sheet.Left + sheet.Width / 2, pageTabs.Bottom + Math.Max(2, (int)Math.Round(3 * k)), 24, 2));
            // Pure black DropShadow MUST darken (never brighten/whiten!) the Mica backdrop below ContentSheet
            Assert.True(shadowBelow.R <= cleanMica.R + 1 && shadowBelow.G <= cleanMica.G + 1 && shadowBelow.B <= cleanMica.B + 1,
                $"Expected pure dark shadow below ContentSheet on dark Mica (never whitish/brighter than backdrop!); backdrop={cleanMica}, shadow={shadowBelow}");
            var shadowLum = (shadowBelow.R + shadowBelow.G + shadowBelow.B) / 3;
            var micaLum = (cleanMica.R + cleanMica.G + cleanMica.B) / 3;
            Assert.True(shadowLum <= micaLum && shadowLum < 72,
                $"Shadow perimeter must be darker than Mica backdrop ({micaLum}) and free of milky haze; got {shadowBelow} (lum={shadowLum})");

            MaybeSaveVerifyShot(s, "01_system_dark_mica_main.png");

            // 3. Open Settings in theme=system + Dark OS + Mica and verify every SettingsCard is dark (never light-gray #B3FFFFFF!)
            SettingsHub.Open(s);
            SettingsHub.Settled(s, "LanguageCombo");
            SettingsHub.Settled(s, "RestoreSessionSwitch");
            Thread.Sleep(250);

            var langCombo = s.ById("LanguageCombo").BoundingRectangle;
            var restoreSwitch = s.ById("RestoreSessionSwitch").BoundingRectangle;
            // Sample inside the RestoreSession SettingsCard background (left of the toggle switch, clear of text)
            var cardSampleX = restoreSwitch.Left - (int)Math.Round(36 * k);
            var cardSampleY = restoreSwitch.Top + restoreSwitch.Height / 2;
            var cardBg = s.SampleRect(new Rectangle(cardSampleX, cardSampleY, 10, 6));
            Assert.True(cardBg.R < 72 && cardBg.G < 72 && cardBg.B < 76,
                $"SettingsCard in theme=system + Dark OS MUST be dark (~#2D2D2D), never light-gray! Got {cardBg}");
            // Contrast of white text (#FFFFFF, lum=1.0) against cardBg must be >= 4.5:1 ( in fact > 10:1 )
            var contrast = (1.0 + 0.05) / (Luminance(cardBg) + 0.05);
            Assert.True(contrast >= 7.0, $"Expected high WCAG contrast (>= 4.5:1) for white text on SettingsCard; got {contrast:0.00}:1 on {cardBg}");

            var langComboBg = s.SampleRect(new Rectangle(langCombo.Left - (int)Math.Round(24 * k), langCombo.Top + langCombo.Height / 2, 8, 6));
            Assert.True(langComboBg.R < 80 && langComboBg.G < 80 && langComboBg.B < 84,
                $"Language card surface in theme=system + Dark OS must stay dark; got {langComboBg}");

            MaybeSaveVerifyShot(s, "02_system_dark_mica_settings.png");
        }
        finally
        {
            Environment.SetEnvironmentVariable("SKALDA_SIMULATE_OS_THEME", prevEnv);
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void WorkspaceTree_RepeatedCollapseAndExpand_WithAnimationsOn_KeepsAllChildSubpagesVisible_WithoutBlankGaps()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """
            {
              "theme": "dark",
              "appearance": {
                "backdrop": "mica",
                "disableTransparency": false,
                "animations": true,
                "animationSpeed": 1.0,
                "paperTexture": false
              }
            }
            """);
        try
        {
            // Launch with --demo so the multi-child "Skalda examples" ("Примеры в Skalda") branch is populated
            using var s = new AppSession(root, extraArgs: ["--demo", "--language", "ru-RU"]);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            var tree = s.Tree();
            Assert.True(AppSession.WaitUntil(() => tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem)).Length >= 2, 8));
            Thread.Sleep(350);

            // Find the expandable "Skalda examples" ("Примеры возможностей" / last root branch with >= 3 subpages)
            var items = tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem));
            var expandableBranches = items.Where(i => i.Patterns.ExpandCollapse.IsSupported &&
                i.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value != ExpandCollapseState.LeafNode).ToArray();
            var examplesBranch = expandableBranches.LastOrDefault() ?? items[^1];

            // Perform 3 rapid + settled collapse -> expand cycles with animations enabled
            for (var cycle = 0; cycle < 3; cycle++)
            {
                examplesBranch.Patterns.ExpandCollapse.Pattern.Collapse();
                Thread.Sleep(cycle == 1 ? 60 : 220); // cycle 1 tests mid-animation interruption!
                examplesBranch.Patterns.ExpandCollapse.Pattern.Expand();
                Thread.Sleep(cycle == 1 ? 60 : 280);
            }
            Assert.True(AppSession.WaitUntil(() =>
                examplesBranch.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value == ExpandCollapseState.Expanded, 5));
            Thread.Sleep(350);

            var visibleItems = tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))
                .Where(i => !i.IsOffscreen && i.BoundingRectangle.Height > 10)
                .OrderBy(i => i.BoundingRectangle.Top)
                .ToArray();
            Assert.True(visibleItems.Length >= 5, $"Expected root + expanded example subpages in tree; found {visibleItems.Length}");

            // Pixel-verify that every child row below examplesBranch actually paints visible icon/text pixels (NOT stuck at Opacity = 0!)
            var branchIdx = Array.FindIndex(visibleItems, i => i.Name == examplesBranch.Name);
            Assert.True(branchIdx >= 0 && branchIdx + 2 < visibleItems.Length);

            for (var idx = branchIdx + 1; idx < Math.Min(visibleItems.Length, branchIdx + 4); idx++)
            {
                var rowRect = visibleItems[idx].BoundingRectangle;
                using var rowBmp = s.GrabRect(new Rectangle(rowRect.Left + (int)(8 * k), rowRect.Top + 2, Math.Max(24, rowRect.Width - (int)(16 * k)), Math.Max(8, rowRect.Height - 4)));
                int minLum = 255, maxLum = 0;
                for (var y = 0; y < rowBmp.Height; y++)
                {
                    for (var x = 0; x < rowBmp.Width; x++)
                    {
                        var px = rowBmp.GetPixel(x, y);
                        var lum = (px.R + px.G + px.B) / 3;
                        if (lum < minLum) minLum = lum;
                        if (lum > maxLum) maxLum = lum;
                    }
                }
                // An invisible Opacity=0 row over dark background has flat luminance (maxLum - minLum <= 6).
                // A visible rendered child row with light text/emoji over dark plate has contrast span > 70!
                Assert.True(maxLum - minLum >= 60,
                    $"Child tree row '{visibleItems[idx].Name}' appears blank/invisible! Luminance range=[{minLum}..{maxLum}]");
            }

            MaybeSaveVerifyShot(s, "04_tree_expanded_after_toggle.png");
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CaptureAllRemainingVerificationShots_WhenRequested()
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_BETA_VERIFY_DIR");
        if (string.IsNullOrWhiteSpace(shotDir)) return;
        Directory.CreateDirectory(shotDir);

        // Shot 03 (6x 4-corner composite on brown-covered light sheet) + Shot 05 (Light theme full)
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "settings"));
        File.WriteAllText(Path.Combine(root, "settings", "settings.json"),
            """
            {
              "theme": "light",
              "appearance": {
                "backdrop": "mica",
                "disableTransparency": false,
                "animations": true,
                "paperTexture": false,
                "gradient": { "enabled": false }
              }
            }
            """);
        try
        {
            using var s = new AppSession(root, extraArgs: ["--demo", "--language", "ru-RU"]);
            s.MainWindow.SetForeground();
            var k = Scale(s);
            Assert.True(AppSession.WaitUntil(() => s.Find("ContentSheet") is not null, 8));
            Thread.Sleep(450);

            // Open a 2nd tab with a warm brown cover (#6E472B) over a light sheet so all 4 corners are 10 DIP rounded
            s.ById("NewPageButton").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() =>
                s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)).Length >= 2, 6));
            s.ById("AddCoverButton").AsButton().Invoke();
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverTab_upload")))!.AsButton().Invoke();
            var customExp = Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverColorCustom")))!;
            if (customExp.Patterns.ExpandCollapse.IsSupported) customExp.Patterns.ExpandCollapse.Pattern.Expand();
            else customExp.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput")) is not null, 5));
            s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverHexInput"))!.Patterns.Value.Pattern.SetValue("#6E472B");
            Flaui.Retry(() => s.MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("CoverCustomApply")))!.AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => s.ById("PageActionsPlate").Properties.HelpText.ValueOrDefault == "plate=cover", 5));
            s.MainWindow.Focus();
            Thread.Sleep(450);

            MaybeSaveVerifyShot(s, "05_light_theme_full.png");
            SaveAll4CornersZoom6xComposite(s, k, Path.Combine(shotDir, "03_sheet_all_4_corners_zoom6x.png"));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private static void MaybeSaveVerifyShot(AppSession s, string fileName)
    {
        var shotDir = Environment.GetEnvironmentVariable("SKALDA_BETA_VERIFY_DIR");
        if (string.IsNullOrWhiteSpace(shotDir)) return;
        Directory.CreateDirectory(shotDir);
        using var bmp = s.GrabRect(s.MainWindow.BoundingRectangle);
        bmp.Save(Path.Combine(shotDir, fileName), ImageFormat.Png);
    }

    private static void SaveAll4CornersZoom6xComposite(AppSession s, double k, string outPath)
    {
        var tabs = s.ById("PageTabs").FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));
        var pageTabs = s.ById("PageTabs").BoundingRectangle;
        var sheet = s.ById("ContentSheet").BoundingRectangle;
        var seamY = tabs[0].BoundingRectangle.Bottom;
        var left = sheet.Left;
        var right = pageTabs.Right;
        var bottom = pageTabs.Bottom;

        var box = Math.Max(32, (int)Math.Round(36 * k));
        var pad = Math.Max(8, (int)Math.Round(10 * k));

        Rectangle[] rects =
        [
            new(left - pad, seamY - pad, box, box),              // Top-Left (seam + Tab 0 pocket)
            new(right - box + pad, seamY - pad, box, box),       // Top-Right (cover top-right 10 DIP arc)
            new(left - pad, bottom - box + pad, box, box),       // Bottom-Left (sheet bottom-left 10 DIP arc + shadow)
            new(right - box + pad, bottom - box + pad, box, box) // Bottom-Right (sheet bottom-right 10 DIP arc + shadow)
        ];
        string[] labels = ["TOP-LEFT (6x)", "TOP-RIGHT (6x)", "BOTTOM-LEFT (6x)", "BOTTOM-RIGHT (6x)"];

        const int zoom = 6;
        var tileW = box * zoom;
        var tileH = box * zoom;
        const int gap = 24;
        const int headerH = 30;

        using var canvas = new Bitmap(tileW * 2 + gap * 3, (tileH + headerH) * 2 + gap * 3);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.FromArgb(24, 26, 32));
            using var font = new Font("Segoe UI", 12, FontStyle.Bold);
            for (var i = 0; i < 4; i++)
            {
                var col = i % 2;
                var row = i / 2;
                var dx = gap + col * (tileW + gap);
                var dy = gap + row * (tileH + headerH + gap);
                g.DrawString(labels[i], font, Brushes.White, dx, dy);
                using var crop = s.GrabRect(rects[i]);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(crop, new Rectangle(dx, dy + headerH, tileW, tileH));
                using var pen = new Pen(Color.FromArgb(90, 255, 255, 255), 1);
                g.DrawRectangle(pen, dx, dy + headerH, tileW, tileH);
            }
        }
        canvas.Save(outPath, ImageFormat.Png);
    }
}
