using Skalda.Core;
using Skalda.Core.Model;
using Skalda.ViewModels.BlockEditor;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// Notion-like saving in the app: typing in blocks and titles needs no Save button, a tab switch / page switch / close
/// writes everything at once, and what was written survives a sudden restart (the process killed without closing).
/// </summary>
public class AutoSaveTests
{
    private static (PageEditorViewModel Editor, BlockViewModel Block) NewPage(Harness h)
    {
        h.Main.CreatePage();
        var e = h.Main.SelectedTab!.Editor;
        BlockFocusRequest? focus = null;
        e.FocusRequested += (_, f) => focus = f;
        e.FocusEnd();
        return (e, e.Find(focus!.BlockId)!);
    }

    /// <summary>Opens a second connection on the vault folder without closing the app's one: a crashed process leaves it like this.</summary>
    private static List<string> TextsOnDisk(Harness h, string pageId)
    {
        using var ws = Workspace.Open(h.VaultDir);
        return ws.Blocks.GetChildren(pageId).Select(b => b.Content.PlainText).ToList();
    }

    [Fact]
    public void Typing_MarksTheCoordinatorDirty_AndAFlushWritesIt_SurvivingACrash()
    {
        using var h = new Harness();
        var (e, b) = NewPage(h);
        var pageId = h.Main.SelectedTab!.PageId;
        e.TextChanged(b, RichText.Plain("Draft that must not be lost"), 27);
        Assert.True(h.Main.AutoSave.HasPending);
        Assert.Equal(Skalda.Core.Saving.SaveState.Pending, h.Main.AutoSave.State);
        Assert.DoesNotContain("Draft that must not be lost", TextsOnDisk(h, pageId));

        Assert.True(h.Main.AutoSave.FlushNow("timer"));
        Assert.False(h.Main.AutoSave.HasPending);
        // no Dispose, no checkpoint: as if the process had been killed right now
        Assert.Contains("Draft that must not be lost", TextsOnDisk(h, pageId));
    }

    [Fact]
    public void SwitchingTabs_WritesTheTypingOfTheTabYouLeave()
    {
        using var h = new Harness();
        var (e, b) = NewPage(h);
        var first = h.Main.SelectedTab!;
        e.TextChanged(b, RichText.Plain("Left behind"), 11);
        h.Main.CreatePage(); // opens and selects another tab
        Assert.NotSame(first, h.Main.SelectedTab);
        Assert.Contains("Left behind", TextsOnDisk(h, first.PageId));
    }

    [Fact]
    public void ATitleBeingTyped_IsSavedWithoutTrimmingTheTextBox()
    {
        using var h = new Harness();
        NewPage(h);
        var tab = h.Main.SelectedTab!;
        tab.IsEditingTitle = true;
        tab.Title = "Quarterly plan "; // trailing space while the user is still typing
        Assert.True(h.Main.AutoSave.HasPending);
        h.Main.AutoSave.FlushNow("timer");
        Assert.Equal("Quarterly plan ", tab.Title); // the caret's text is left alone
        using var ws = Workspace.Open(h.VaultDir);
        Assert.Equal("Quarterly plan", ws.Blocks.GetPageMeta(tab.PageId)!.Title);
    }

    [Fact]
    public void ClosingTheApp_WritesPendingTyping_AndItIsThereAfterRestart()
    {
        using var h = new Harness();
        var (e, b) = NewPage(h);
        var pageId = h.Main.SelectedTab!.PageId;
        e.TextChanged(b, RichText.Plain("Written at close"), 16);
        h.Restart(); // Dispose (window closed) and open again
        Assert.Contains("Written at close", TextsOnDisk(h, pageId));
        h.Main.OpenPage(pageId);
        Assert.Contains(h.Main.SelectedTab!.Editor.Blocks, x => x.Text == "Written at close");
    }

    [Fact]
    public void ImmediateCommits_AreReportedAsSaved()
    {
        using var h = new Harness();
        NewPage(h);
        h.Main.AutoSave.FlushNow("settle");
        var states = new List<Skalda.Core.Saving.SaveState>();
        h.Main.AutoSave.StateChanged += (_, s) => states.Add(s);
        h.Main.SelectedTab!.SetIconCommand.Execute("🚀");
        Assert.Contains(Skalda.Core.Saving.SaveState.Saved, states);
    }

    [Fact]
    public void WinData09_FocusedInputsCoalesceAndCancel()
    {
        using var h = new Harness();
        var saves = h.Main.AutoSave;
        var values = new List<string>();
        foreach (var key in new[] { "equation", "caption", "bookmark", "table", "cell" })
        {
            saves.QueueInput(key, () => values.Add("obsolete"));
            saves.QueueInput(key, () => values.Add(key));
        }
        saves.QueueInput("escape", () => values.Add("cancelled"));
        saves.CancelInput("escape");
        saves.FlushNow("auto");
        Assert.Equal(["equation", "caption", "bookmark", "table", "cell"], values);
        Assert.False(saves.HasPending);
    }

    [Fact]
    public void WinData10_ShutdownFlushesWhileBridgeAndVaultAreLive()
    {
        using var h = new Harness();
        var (editor, block) = NewPage(h);
        var page = h.Main.SelectedTab!.PageId;
        bool live = false;
        h.Main.AutoSave.QueueInput(block, () => live = h.Main.P2P.Coordinator.LocalSectionTreeProvider != null);
        editor.TextChanged(block, RichText.Plain("last edit"), 9);
        h.Main.PrepareForCloseOrSwitch();
        Assert.True(live);
        Assert.Contains("last edit", TextsOnDisk(h, page));
    }

    [Fact]
    public void WinUi09_DuplicateCopiesPendingContentWithIndependentIds()
    {
        using var h = new Harness();
        var (editor, block) = NewPage(h);
        var original = h.Main.SelectedTab!.PageId;
        editor.TextChanged(block, RichText.Plain("copy this"), 9);
        h.Main.Sidebar.Find(original)!.DuplicatePageCommand.Execute(null);
        var copy = h.Main.SelectedTab!.PageId;
        Assert.NotEqual(original, copy);
        Assert.Contains("copy this", TextsOnDisk(h, copy));
        Assert.Contains("copy this", TextsOnDisk(h, original));
    }
}
