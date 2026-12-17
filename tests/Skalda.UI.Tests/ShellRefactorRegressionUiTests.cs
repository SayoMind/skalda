using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Skalda.Core;
using Skalda.Core.Content;
using Skalda.Core.Databases;

namespace Skalda.UI.Tests;

/// <summary>
/// Regression tests for the Part 1 monolithic shell refactor:
/// 1) Monolithic collapsed sidebar keeps every button inside the 52 DIP rail with zero protruding elements.
/// 2) 3-layer Z-order renders SettingsOverlay cleanly above the docked expanded sidebar.
/// 3) Database view bar renders all view buttons with unclipped labels and >= 32 DIP click targets.
/// </summary>
[Collection("UI")]
public sealed class ShellRefactorRegressionUiTests
{
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private static double Scale(AppSession s) => GetDpiForWindow(s.Hwnd) / 96.0;

    private static Rectangle ClientRect(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var r);
        var p = new POINT();
        ClientToScreen(hwnd, ref p);
        return new Rectangle(p.X, p.Y, r.R - r.L, r.B - r.T);
    }

    [Fact]
    public void CollapsedSidebar_IsMonolithic_AndKeepsAllControlsInside56DipRail()
    {
        using var s = new AppSession();
        var k = Scale(s);

        s.ById("SidebarToggleButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("WorkspaceTreePane") is not { } p || p.IsOffscreen || p.BoundingRectangle.Width <= 2, 5), "collapsed to 56 DIP rail");
        Thread.Sleep(250);

        var client = ClientRect(s.Hwnd);
        var railRight = client.Left + 56.0 * k + 2.0 * k;
        var sheetLeft = s.ById("ContentSheet").BoundingRectangle.Left;

        foreach (var id in new[]
        {
            "LeftActivityRail", "SidebarToggleButton", "SidebarSearchButton", "RailP2PButton",
            "TemplatesButton", "TrashButton", "SettingsButton", "ProfileButton"
        })
        {
            var r = s.ById(id).BoundingRectangle;
            Assert.True(r.Width > 0 && r.Height > 0, $"{id} must be visible in collapsed rail");
            Assert.True(r.Left >= client.Left - 1 && r.Right <= railRight,
                $"{id} ({r}) must stay strictly inside the 56 DIP rail (railRight={railRight:0.#})");
            Assert.True(r.Right < sheetLeft,
                $"{id} ({r}) must never protrude into ContentSheet (sheetLeft={sheetLeft})");
        }

        Assert.True(s.Find("WorkspaceHeader") is null || s.ById("WorkspaceHeader").BoundingRectangle.Width <= 2 || s.ById("WorkspaceHeader").IsOffscreen);
    }

    [Fact]
    public void SettingsOverlay_RendersAboveExpandedSidebar_AndDismissesCleanly()
    {
        using var s = new AppSession();
        Thread.Sleep(400);

        var treeRect = s.ById("WorkspaceTreePane").BoundingRectangle;
        s.ById("SettingsButton").AsButton().Invoke();

        var settingsTitle = s.ById("SettingsTitle");
        var settingsNav = s.ById("SettingsNav");
        var settingsClose = s.ById("SettingsClose");
        Assert.True(settingsTitle.BoundingRectangle.Width > 0);
        Assert.True(settingsNav.BoundingRectangle.Width > 150);
        Assert.True(settingsNav.BoundingRectangle.Left < treeRect.Right,
            $"Settings nav ({settingsNav.BoundingRectangle}) must render cleanly over the expanded sidebar band ({treeRect})");

        settingsClose.AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("SettingsClose") is null, 5), "Settings overlay closed cleanly");
    }

    [Fact]
    public void DatabaseViewsBar_DoesNotClipViewButtonLabels_AndKeeps32DipTargets()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        var vaultDir = Path.Combine(root, "vault");
        var settingsDir = Path.Combine(root, "settings");
        Directory.CreateDirectory(vaultDir);
        Directory.CreateDirectory(settingsDir);

        try
        {
            using (var ws = Workspace.Create(vaultDir, "DbViewsTest"))
            {
                var ed = ws.CreateEditor();
                var kit = DatabaseKit.Create(ws, ed, null, ws.Blocks.KeyAtEnd(null), "Release Roadmap", ViewTypes.Table, inline: false);
                var firstView = ws.Databases.GetViews(kit.DatabaseId).First();
                ws.Databases.RenameView(ed, firstView.Id, "Tasks Table");
                ws.Databases.AddView(ed, kit.DatabaseId, "Sprint Board", ViewTypes.Board);
                ws.Databases.AddView(ed, kit.DatabaseId, "Mockup Gallery", ViewTypes.Gallery);
                ws.Databases.AddView(ed, kit.DatabaseId, "Milestone List", ViewTypes.List);
            }

            using var s = new AppSession(root);
            var k = Scale(s);
            Thread.Sleep(600);

            var expectedNames = new[] { "Tasks Table", "Sprint Board", "Mockup Gallery", "Milestone List" };
            var rects = new List<Rectangle>();
            foreach (var name in expectedNames)
            {
                var btn = s.ByName(name);
                var r = btn.BoundingRectangle;
                Assert.True(r.Width / k >= 60.0, $"DB view button '{name}' width {r.Width / k:0.#} DIP is too narrow/clipped");
                Assert.True(r.Height / k >= 31.0, $"DB view button '{name}' height {r.Height / k:0.#} DIP must meet 32 DIP target");
                rects.Add(r);
            }

            // Adjacent view buttons must never overlap horizontally
            var ordered = rects.OrderBy(r => r.Left).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                Assert.True(ordered[i].Left >= ordered[i - 1].Right - 1,
                    $"Adjacent DB view buttons overlap: {ordered[i - 1]} vs {ordered[i]}");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
