using System.Text.Json.Nodes;
using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.ViewModels.Databases;

namespace Skalda.ViewModels.Tests;

public sealed class Wave1ViewModelBugFixRegressionTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate Skalda.sln");
    }

    // WIN-BUG-04 (ViewModel): PageEditorViewModel resolves Ink block previewAsset and updates reactively when asset lands.
    [Fact]
    public void WinBug04_InkBlock_ResolvesPreviewAssetInEditorViewModel()
    {
        using var h = new Harness();
        var pageId = h.Main.SelectedTab!.PageId;
        var pngPath = Path.Combine(h.Root, "ink-preview.png");
        File.WriteAllBytes(pngPath, "PNG-INK-BYTES"u8.ToArray());
        var asset = h.Main.Workspace.Assets.Import(pngPath, "image/png");

        var inkId = Ids.New();
        h.Main.Editor.Commit([Ops.CreateBlock(
            BlockTypes.Ink,
            pageId,
            FractionalIndex.Between(null, null),
            props: new JsonObject { ["previewAsset"] = asset.Reference, ["hash"] = asset.Hash },
            id: inkId)], "insert ink");

        var vm = h.Main.SelectedTab.Editor.Find(inkId);
        Assert.NotNull(vm);
        Assert.True(vm!.IsInk);
        Assert.True(vm.HasAsset);
        Assert.Equal(h.Main.Workspace.Assets.GetPath(asset), vm.AssetPath);
    }

    // WIN-BUG-05 (Static Guard): Verify WinUI async void Drop & ShareDialog handlers have GetDeferral() and try/catch guards.
    [Fact]
    public void WinBug05_WinUiAsyncVoidHandlers_HaveTryCatchAndDeferrals()
    {
        var uiDir = Path.Combine(RepoRoot(), "src", "Skalda.UI.WinUI");

        var dbView = File.ReadAllText(Path.Combine(uiDir, "Views", "Database", "DatabaseView.cs"));
        Assert.Contains("Database table row drop failed", dbView);
        Assert.Contains("Database board lane drop failed", dbView);
        Assert.Contains("Database calendar drop failed", dbView);
        // All 3 Drop handlers must call GetDeferral()
        Assert.True(dbView.Split("e.GetDeferral()").Length - 1 >= 3, "All 3 DatabaseView Drop handlers must acquire deferral");

        var blockView = File.ReadAllText(Path.Combine(uiDir, "Views", "BlockView.xaml.cs"));
        Assert.Contains("Ctrl+K link prompt failed", blockView);
        Assert.Contains("Clipboard paste failed", blockView);

        var mainWin = File.ReadAllText(Path.Combine(uiDir, "MainWindow.xaml.cs"));
        Assert.Contains("Tree node DragOver failed", mainWin);

        var shareDlg = File.ReadAllText(Path.Combine(uiDir, "Views", "ShareDialog.cs"));
        Assert.Contains("Toggling P2P host failed", shareDlg);
        Assert.Contains("Send share invite failed", shareDlg);
        Assert.Contains("Join shared page failed", shareDlg);
        Assert.Contains("Direct IP connect failed", shareDlg);
    }

    // WIN-BUG-07 (ViewModel): SettingsStore.Load normalizes null nested sections and backs up corrupt JSON.
    [Fact]
    public void WinBug07_SettingsStore_HandlesNullSectionsAndCorruptJson()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"skalda-w1-set-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var store = SettingsStore.InDirectory(dir);
            File.WriteAllText(store.Path, """{"appearance":null,"collaboration":null,"vaults":null,"account":null,"backup":null,"theme":null,"language":null}""");
            var s = store.Load();
            Assert.NotNull(s.Appearance);
            Assert.NotNull(s.Appearance.Backdrop);
            Assert.NotNull(s.Appearance.Gradient);
            Assert.NotNull(s.Collaboration);
            Assert.NotNull(s.Vaults);
            Assert.NotNull(s.Account);
            Assert.NotNull(s.Backup);
            Assert.NotNull(s.Theme);
            Assert.NotNull(s.Language);

            File.WriteAllText(store.Path, "{corrupt json");
            var recovered = store.Load();
            Assert.NotNull(recovered.Appearance);
            Assert.True(File.Exists(store.Path + ".bad"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // WIN-BUG-10: ClearFocusIfUnfocused clears FocusBlockId and emits FocusedBlockChanged(null) so blur clears P2P presence immediately.
    [Fact]
    public void WinBug10_BlockBlur_ClearsFocusBlockIdAndEmitsNullPresence()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        var blk = tab.Editor.Blocks[0];

        string? lastEventBlockId = "unset";
        tab.Editor.FocusedBlockChanged += (_, id) => lastEventBlockId = id;

        tab.Editor.BlockFocused(blk);
        Assert.Equal(blk.Id, tab.FocusBlockId);
        Assert.Equal(blk.Id, lastEventBlockId);

        // Simulate TextBox_LostFocus clearing blk.IsFocused and running ClearFocusIfUnfocused
        blk.IsFocused = false;
        tab.Editor.ClearFocusIfUnfocused();
        Assert.Null(tab.FocusBlockId);
        Assert.Null(lastEventBlockId);
    }

    // WIN-BUG-11 (ViewModel): Reverting title edit back to Meta.Title resets HasPendingTitleEdit so future remote titles are never ignored.
    [Fact]
    public void WinBug11_RevertingTitleBackToStoredMeta_ResetsHasPendingTitleEdit()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        var storedMeta = h.Main.Workspace.Blocks.GetPageMeta(tab.PageId) ?? PageMeta.Default;
        var original = storedMeta.Title;

        tab.Title = original + "X";
        Assert.True(tab.HasPendingTitleEdit);

        // User backspaces the character within 250 ms before timer fires
        tab.Title = original;
        Assert.False(tab.HasPendingTitleEdit);

        // Subsequent remote title update MUST apply cleanly to tab.Title!
        h.Main.Editor.Commit([new SetPageMeta(tab.PageId, storedMeta with { Title = "Remote Updated Title" })], "remote");
        Assert.Equal("Remote Updated Title", tab.Title);
    }

    // WIN-BUG-12 (ViewModel): CellEditor parses Russian decimal commas ("12,5" -> 12.5) and percentages ("50%" -> 0.5 -> "50%").
    [Fact]
    public void WinBug12_CellEditor_ParsesRussianCommaDecimalsAndPercent()
    {
        using var h = new Harness();
        h.Loc.SetLanguage("ru-RU");
        var db = h.Main.Workspace.Databases;
        var info = db.CreateDatabase(h.Main.Editor, null, h.Main.Workspace.Blocks.KeyAtEnd(null), "Numbers");
        var numProp = db.AddProperty(h.Main.Editor, info.DatabaseId, "Price", PropertyTypes.Number);
        var pctProp = db.AddProperty(h.Main.Editor, info.DatabaseId, "Progress", PropertyTypes.Number);
        var rowId = db.CreateRow(h.Main.Editor, info.DatabaseId, "Item 1");

        var dbVm = new DatabaseViewModel(h.Main, info.DatabaseId);
        dbVm.SetNumberFormat(pctProp, "percent");

        var row = dbVm.Rows.Single(r => r.PageId == rowId);
        var priceCell = row.Cells[numProp];
        var pctCell = row.Cells[pctProp];

        Assert.True(dbVm.Cells.SetText(priceCell, "12,5"));
        Assert.Equal(Value.OfNumber(12.5), db.GetValue(rowId, numProp));

        Assert.True(dbVm.Cells.SetText(pctCell, "50%"));
        Assert.Equal(Value.OfNumber(0.5), db.GetValue(rowId, pctProp));
        Assert.Equal("50%", DisplayFormat.Number(0.5, "percent"));
    }
}
