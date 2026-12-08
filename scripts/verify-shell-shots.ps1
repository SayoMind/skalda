# Visual self-verification script for Skalda WinUI 3 shell refactoring.
# Uses compiled Release Skalda.exe + FlaUI.UIA3 + Skalda.Core on isolated temp directories
# to capture all 7 diagnostic PNG frames into .verify-shots/.

param(
    [string]$OutDir = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $repoRoot ".verify-shots"
}

$exe = Join-Path $repoRoot "src\Skalda.UI.WinUI\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\Skalda.exe"
$uiTestBin = Join-Path $repoRoot "tests\Skalda.UI.Tests\bin\Release\net10.0-windows"
if (-not (Test-Path $exe)) { throw "Release Skalda.exe not found at: $exe" }
if (-not (Test-Path (Join-Path $uiTestBin "FlaUI.UIA3.dll"))) { throw "FlaUI.UIA3.dll not found at: $uiTestBin" }

if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Path $OutDir | Out-Null

$runnerDir = Join-Path ([System.IO.Path]::GetTempPath()) ("skalda-shot-runner-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $runnerDir | Out-Null

try {
    $exeDir = Split-Path $exe
    $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <PlatformTarget>x64</PlatformTarget>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NoWarn>CA1416;MSB3277</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$repoRoot\src\Skalda.Core\Skalda.Core.csproj" />
    <Reference Include="FlaUI.Core"><HintPath>$uiTestBin\FlaUI.Core.dll</HintPath></Reference>
    <Reference Include="FlaUI.UIA3"><HintPath>$uiTestBin\FlaUI.UIA3.dll</HintPath></Reference>
    <Reference Include="Interop.UIAutomationClient"><HintPath>$uiTestBin\Interop.UIAutomationClient.dll</HintPath></Reference>
    <None Include="$exeDir\e_sqlite3.dll" CopyToOutputDirectory="PreserveNewest" Condition="Exists('$exeDir\e_sqlite3.dll')" />
  </ItemGroup>
</Project>
"@
    [System.IO.File]::WriteAllText((Join-Path $runnerDir "ShotRunner.csproj"), $csproj)

    $programCs = @'
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;
using Skalda.Core;
using Skalda.Core.Content;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;

internal static class Program
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT p);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_SHOWWINDOW = 0x0040;

    public static int Main(string[] args)
    {
        SetProcessDPIAware();
        SQLitePCL.Batteries_V2.Init();
        var exe = args[0];
        var outDir = args[1];
        var tempRoot = Path.Combine(Path.GetTempPath(), "skalda-shots-data-" + Guid.NewGuid().ToString("N")[..8]);
        var vaultDir = Path.Combine(tempRoot, "vault");
        var darkSettings = Path.Combine(tempRoot, "settings-dark");
        var lightSettings = Path.Combine(tempRoot, "settings-light");
        Directory.CreateDirectory(vaultDir);
        Directory.CreateDirectory(darkSettings);
        Directory.CreateDirectory(lightSettings);

        try
        {
            // Seed vault with clean Russian pages + a multi-view Database so all tabs, tree nodes, and DB views are rich and realistic
            string page1Id, page2Id, dbPageId;
            using (var ws = Workspace.OpenOrCreate(vaultDir, "Skalda"))
            {
                var ed = ws.CreateEditor();
                var p1 = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Архитектура оболочки", "🏛️");
                page1Id = p1.Block.Id;
                ed.Commit([
                    p1,
                    Ops.CreateBlock(BlockTypes.Heading1, page1Id, "V", RichText.Plain("Монолитная рабочая область Skalda")),
                    Ops.Paragraph(page1Id, "W", "Единый радиус скругления 10 DIP, тональные OKLCH-подложки кнопок и бесшовный стык активной вкладки с поверхностью листа."),
                    Ops.CreateBlock(BlockTypes.Todo, page1Id, "X", RichText.Plain("Монолитный сайдбар и строгий 3-слойный Z-order")),
                    Ops.CreateBlock(BlockTypes.Todo, page1Id, "Y", RichText.Plain("Отсутствие тёмных треугольников в углах корешков"))
                ]);

                var p2 = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Дизайн-токены", "🎨");
                page2Id = p2.Block.Id;
                ed.Commit([
                    p2,
                    Ops.Paragraph(page2Id, "V", "Концентричные внутренние углы 6 DIP внутри подложек с отступом 4 DIP.")
                ]);

                var dbKit = DatabaseKit.Create(ws, ed, null, ws.Blocks.KeyAtEnd(null), "Дорожная карта релиза", ViewTypes.Table, inline: false);
                dbPageId = dbKit.DatabaseId;
                var firstView = ws.Databases.GetViews(dbPageId).FirstOrDefault();
                if (firstView is not null)
                    ws.Databases.RenameView(ed, firstView.Id, "Таблица задач");
                ws.Databases.AddView(ed, dbPageId, "Доска спринта", ViewTypes.Board);
                ws.Databases.AddView(ed, dbPageId, "Галерея макетов", ViewTypes.Gallery);
                ws.Databases.AddView(ed, dbPageId, "Список этапов", ViewTypes.List);
                ws.Databases.AddView(ed, dbPageId, "Календарь", ViewTypes.Calendar);
            }

            // Pre-populate exact 3 openTabs [page1Id, page2Id, dbPageId] and activeTab = page1Id in BOTH settings.json and session.json!
            string vaultId = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(vaultDir, "vault.json"))).RootElement.GetProperty("id").GetString()!;
            WriteSettingsAndSession(darkSettings, dark: true, emerald: true, vaultId, [page1Id, page2Id, dbPageId], page1Id);
            WriteSettingsAndSession(lightSettings, dark: false, emerald: false, vaultId, [page1Id, page2Id, dbPageId], page1Id);

            using var uia = new UIA3Automation { ConnectionTimeout = TimeSpan.FromSeconds(30), TransactionTimeout = TimeSpan.FromSeconds(30) };

            // Run Emerald Dark session cleanly with the 3 seeded tabs in Standard docked layout (1480x900 DIP -> client >= 1460 >= 1366)!
            using (var app = Launch(exe, vaultDir, darkSettings))
            {
                var win = FindMainWindow(app, uia);
                var hwnd = win.Properties.NativeWindowHandle.Value;
                PositionWindow(hwnd, 16, 16, 1480, 900);
                Thread.Sleep(1200);

                // Ensure docked sidebar is open in case session started collapsed
                if (win.FindFirstDescendant(cf => cf.ByAutomationId("WorkspaceHeader")) is null)
                {
                    ById(win, "SidebarToggleButton").AsButton().Invoke();
                    Thread.Sleep(450);
                }

                var pageTabs = ById(win, "PageTabs");
                var tabs = pageTabs.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));
                // Select Tab 1 then back to Tab 0 -> Tab 0 Active, Tab 1 Previously-Selected Inactive, Tab 2 Never-Selected Inactive!
                if (tabs.Length >= 3)
                {
                    tabs[1].Patterns.SelectionItem.Pattern.Select();
                    Thread.Sleep(250);
                    tabs[0].Patterns.SelectionItem.Pattern.Select();
                    Thread.Sleep(450);
                }

                // 01: Emerald Dark Expanded (Docked Monolithic Sidebar + 3 Tabs)
                using (var bmp01 = CaptureClient(hwnd))
                {
                    bmp01.Save(Path.Combine(outDir, "01_dark_themed_expanded.png"), ImageFormat.Png);

                    // 06: 4x Zoom crop of top-left corner of active Tab 0 + left seam with ContentSheet
                    var client = GetClientScreenRect(hwnd);
                    tabs = pageTabs.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));
                    var t0 = tabs[0].BoundingRectangle;
                    int cx = Math.Max(0, t0.Left - client.Left - 16);
                    int cy = Math.Max(0, t0.Top - client.Top - 10);
                    int cw = Math.Min(120, t0.Width + 24);
                    int ch = t0.Height + 32;
                    SaveZoomCrop(bmp01, new Rectangle(cx, cy, cw, ch), 4, Path.Combine(outDir, "06_tab_corner_zoom_4x.png"));
                }

                // 04: Open Settings right over the EXPANDED docked sidebar (Panel X=232..1232 directly overlaps SidebarRoot X=0..268!)
                ById(win, "SettingsButton").AsButton().Invoke();
                Thread.Sleep(650);
                using (var bmp04 = CaptureClient(hwnd))
                    bmp04.Save(Path.Combine(outDir, "04_settings_open.png"), ImageFormat.Png);

                ById(win, "SettingsClose").AsButton().Invoke();
                Thread.Sleep(450);

                // 02: Emerald Dark Collapsed Sidebar Rail (52 DIP monolithic rail)
                ById(win, "SidebarToggleButton").AsButton().Invoke();
                Thread.Sleep(550);
                using (var bmp02 = CaptureClient(hwnd))
                    bmp02.Save(Path.Combine(outDir, "02_dark_themed_collapsed.png"), ImageFormat.Png);

                // Expand back and select Tab 2 ("Дорожная карта релиза" with 5 DB views!) -> 07: DB Views Bar
                ById(win, "SidebarToggleButton").AsButton().Invoke();
                Thread.Sleep(450);
                tabs = pageTabs.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));
                if (tabs.Length >= 3)
                {
                    tabs[2].Patterns.SelectionItem.Pattern.Select();
                    Thread.Sleep(700);
                }
                using (var bmp07 = CaptureClient(hwnd))
                    bmp07.Save(Path.Combine(outDir, "07_db_views_bar.png"), ImageFormat.Png);

                // 05: Narrow Window (820x640 DIP) on 3-Tab Strip + Database Views + Compact Rail
                PositionWindow(hwnd, 16, 16, 820, 640);
                Thread.Sleep(850);
                using (var bmp05 = CaptureClient(hwnd))
                    bmp05.Save(Path.Combine(outDir, "05_narrow_window.png"), ImageFormat.Png);

                app.Close();
            }

            // ===================== SESSION 2: LIGHT THEME =====================
            using (var app = Launch(exe, vaultDir, lightSettings))
            {
                var win = FindMainWindow(app, uia);
                var hwnd = win.Properties.NativeWindowHandle.Value;
                PositionWindow(hwnd, 16, 16, 1480, 900);
                Thread.Sleep(1200);

                if (win.FindFirstDescendant(cf => cf.ByAutomationId("WorkspaceHeader")) is null)
                {
                    ById(win, "SidebarToggleButton").AsButton().Invoke();
                    Thread.Sleep(450);
                }

                var pageTabs = ById(win, "PageTabs");
                var tabs = pageTabs.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem));
                if (tabs.Length >= 3)
                {
                    tabs[1].Patterns.SelectionItem.Pattern.Select();
                    Thread.Sleep(250);
                    tabs[0].Patterns.SelectionItem.Pattern.Select();
                    Thread.Sleep(450);
                }

                // 03: Light Theme (Docked Expanded Sidebar + 3 Tabs + Elevated White ContentSheet)
                using (var bmp03 = CaptureClient(hwnd))
                    bmp03.Save(Path.Combine(outDir, "03_light_theme.png"), ImageFormat.Png);

                app.Close();
            }

            Console.WriteLine("SUCCESS: All 7 verification screenshots captured.");
            return 0;
        }
        finally
        {
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    private static void WriteSettingsAndSession(string settingsDir, bool dark, bool emerald, string vaultId, string[] openTabs, string activeTab)
    {
        var tabsJson = string.Join(",", openTabs.Select(t => $"\"{t}\""));
        var sessionTabsJson = string.Join(",", openTabs.Select(t => $$"""{ "page": "{{t}}", "scroll": 0, "scrollX": 0, "focus": null, "caret": -1 }"""));
        var gradJson = emerald
            ? """
              {
                "name": "Emerald",
                "colors": ["#10B981", "#059669", "#0D9488"],
                "harmony": "Analogous",
                "angle": 125,
                "spread": 0.5,
                "intensity": 0.65,
                "grain": 0.03,
                "zone": "Workspace",
                "enabled": true
              }
              """
            : """{ "enabled": false }""";

        var settingsJson = $$"""
        {
          "theme": "{{(dark ? "dark" : "light")}}",
          "language": "ru-RU",
          "sidebarWidth": 260,
          "sidebarCollapsed": false,
          "restoreSession": true,
          "appearance": {
            "backdrop": "mica",
            "translucentSidebar": true,
            "translucentPopups": true,
            "paperTexture": false,
            "disableTransparency": false,
            "animations": false,
            "gradient": {{gradJson}}
          },
          "vaults": {
            "{{vaultId}}": {
              "openTabs": [{{tabsJson}}],
              "activeTab": "{{activeTab}}",
              "expanded": [],
              "recentPages": [{{tabsJson}}]
            }
          }
        }
        """;
        File.WriteAllText(Path.Combine(settingsDir, "settings.json"), settingsJson, Encoding.UTF8);

        var sessionJson = $$"""
        {
          "format": 1,
          "window": null,
          "vaults": {
            "{{vaultId}}": {
              "tabs": [{{sessionTabsJson}}],
              "activeTab": "{{activeTab}}",
              "expanded": [],
              "sidebarWidth": 260,
              "sidebarCollapsed": false,
              "databaseViews": {}
            }
          }
        }
        """;
        File.WriteAllText(Path.Combine(settingsDir, "session.json"), sessionJson, Encoding.UTF8);
    }

    private static FlaUI.Core.Application Launch(string exe, string vaultDir, string settingsDir)
    {
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var a in new[] { "--vault", vaultDir, "--settings-dir", settingsDir, "--language", "ru-RU", "--no-demo" })
            psi.ArgumentList.Add(a);
        return FlaUI.Core.Application.Launch(psi);
    }

    private static Window FindMainWindow(FlaUI.Core.Application app, UIA3Automation uia)
    {
        Window? main = null;
        Retry.WhileFalse(() =>
        {
            main = app.GetAllTopLevelWindows(uia).FirstOrDefault(w =>
            {
                try { return w.Title == "Skalda"; } catch { return false; }
            });
            return main is not null;
        }, TimeSpan.FromSeconds(25), TimeSpan.FromMilliseconds(100));
        return main ?? throw new InvalidOperationException("Skalda window did not appear.");
    }

    private static AutomationElement ById(AutomationElement scope, string id) =>
        Retry.WhileNull(() => scope.FindFirstDescendant(cf => cf.ByAutomationId(id)), TimeSpan.FromSeconds(10)).Result
        ?? throw new InvalidOperationException($"Element '{id}' not found.");

    private static AutomationElement ByType(AutomationElement scope, ControlType type) =>
        Retry.WhileNull(() => scope.FindFirstDescendant(cf => cf.ByControlType(type)), TimeSpan.FromSeconds(10)).Result
        ?? throw new InvalidOperationException($"ControlType '{type}' not found.");

    private static void OpenTreeItem(AutomationElement tree, string name)
    {
        var item = Retry.WhileNull(() => tree.FindFirstDescendant(cf => cf.ByName(name)), TimeSpan.FromSeconds(5)).Result;
        if (item is null) return;
        if (item.Patterns.Invoke.IsSupported) item.Patterns.Invoke.Pattern.Invoke();
        else if (item.Patterns.SelectionItem.IsSupported) item.Patterns.SelectionItem.Pattern.Select();
    }

    private static double Scale(IntPtr hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    private static void PositionWindow(IntPtr hwnd, int x, int y, int widthDip, int heightDip)
    {
        ShowWindow(hwnd, 9);
        var k = Scale(hwnd);
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, (int)Math.Round(widthDip * k), (int)Math.Round(heightDip * k), SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
    }

    private static Rectangle GetClientScreenRect(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var cr);
        var pt = new POINT();
        ClientToScreen(hwnd, ref pt);
        return new Rectangle(pt.X, pt.Y, Math.Max(1, cr.Right - cr.Left), Math.Max(1, cr.Bottom - cr.Top));
    }

    private static Bitmap CaptureClient(IntPtr hwnd)
    {
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
        Thread.Sleep(250);

        var client = GetClientScreenRect(hwnd);
        var bmp = new Bitmap(client.Width, client.Height, PixelFormat.Format32bppArgb);
        var copied = false;
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(client.Left, client.Top, 0, 0, client.Size, CopyPixelOperation.SourceCopy);
            copied = !IsBlank(bmp);
        }
        catch { copied = false; }

        if (!copied)
        {
            GetWindowRect(hwnd, out var wr);
            int ww = Math.Max(1, wr.Right - wr.Left);
            int wh = Math.Max(1, wr.Bottom - wr.Top);
            using var full = new Bitmap(ww, wh, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(full))
            {
                var hdc = g.GetHdc();
                try { PrintWindow(hwnd, hdc, 2); }
                finally { g.ReleaseHdc(hdc); }
            }
            int dx = Math.Max(0, client.Left - wr.Left);
            int dy = Math.Max(0, client.Top - wr.Top);
            var src = new Rectangle(dx, dy, Math.Min(client.Width, ww - dx), Math.Min(client.Height, wh - dy));
            using var cg = Graphics.FromImage(bmp);
            cg.DrawImage(full, new Rectangle(0, 0, src.Width, src.Height), src, GraphicsUnit.Pixel);
        }
        return bmp;
    }

    private static void SaveZoomCrop(Bitmap source, Rectangle crop, int zoom, string outPath)
    {
        int x = Math.Max(0, Math.Min(crop.X, source.Width - 2));
        int y = Math.Max(0, Math.Min(crop.Y, source.Height - 2));
        int w = Math.Max(2, Math.Min(crop.Width, source.Width - x));
        int h = Math.Max(2, Math.Min(crop.Height, source.Height - y));
        using var zoomed = new Bitmap(w * zoom, h * zoom, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(zoomed);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawImage(source, new Rectangle(0, 0, zoomed.Width, zoomed.Height), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        zoomed.Save(outPath, ImageFormat.Png);
    }

    private static bool IsBlank(Bitmap bmp)
    {
        var first = bmp.GetPixel(bmp.Width / 2, bmp.Height / 2);
        for (int y = 8; y < bmp.Height - 8; y += Math.Max(4, bmp.Height / 12))
            for (int x = 8; x < bmp.Width - 8; x += Math.Max(4, bmp.Width / 12))
                if (bmp.GetPixel(x, y) != first) return false;
        return true;
    }
}
'@
    [System.IO.File]::WriteAllText((Join-Path $runnerDir "Program.cs"), $programCs)

    dotnet run --project (Join-Path $runnerDir "ShotRunner.csproj") -c Release --disable-build-servers -- $exe $OutDir
    if ($LASTEXITCODE -ne 0) { throw "ShotRunner failed with exit code $LASTEXITCODE" }

    Get-ChildItem $OutDir | Select-Object Name, Length
}
finally {
    Remove-Item -Recurse -Force $runnerDir -ErrorAction SilentlyContinue
}
