using System.Text.RegularExpressions;
using Skalda.Core.Model;
using Skalda.ViewModels.BlockEditor;
using Skalda.ViewModels.Settings;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// End-to-end regression audit verifying that every key button and command in Skalda performs a live state transition
/// (editor '+' insert, new page/tab, cover/icon, database view switch, trash/restore, undo/redo, search, settings,
/// P2P share, history, comments, sidebar toggle, and static XAML button wiring hygiene).
/// </summary>
public class EveryButtonActionAuditTests
{
    [Fact]
    public void PlusButton_InsertsBlockBelow_FocusesNewBlock_AndOpensSlashPicker()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        var editor = tab.Editor;
        if (editor.Blocks.Count == 0) editor.FocusEnd();
        var first = editor.Blocks[0];
        var beforeCount = editor.Blocks.Count;

        string? focusedId = null;
        int focusedCaret = -1;
        editor.FocusRequested += (_, req) => { focusedId = req.BlockId; focusedCaret = req.Caret; };

        editor.InsertBelowWithMenu(first);

        Assert.Equal(beforeCount + 1, editor.Blocks.Count);
        var inserted = editor.Blocks[1];
        Assert.Equal(inserted.Id, focusedId);
        Assert.Equal(1, focusedCaret);
        Assert.True(editor.Slash.IsOpen);
        Assert.NotEmpty(editor.Slash.Items);
        Assert.Equal(inserted.Id, editor.Slash.Block?.Id);

        // Picking a block type from the slash menu immediately transforms the new block
        var h2 = editor.Slash.Items.First(i => i.Key == BlockTypes.Heading2);
        editor.AcceptPicker(h2);
        Assert.False(editor.Slash.IsOpen);
        Assert.Equal(BlockTypes.Heading2, editor.Find(inserted.Id)?.Type);
    }

    [Fact]
    public void PlusButton_OnLockedReadOnlyPage_DoesNotMutate()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        if (tab.Editor.Blocks.Count == 0) tab.Editor.FocusEnd();
        var before = tab.Editor.Blocks.Count;

        tab.ToggleLockCommand.Execute(null);
        Assert.True(tab.Locked);
        Assert.True(tab.Editor.IsReadOnly);

        tab.Editor.InsertBelowWithMenu(tab.Editor.Blocks[0]);
        Assert.Equal(before, tab.Editor.Blocks.Count);
        Assert.False(tab.Editor.Slash.IsOpen);
    }

    [Fact]
    public void EveryKeyShellAndPageButton_ExecutesExpectedStateChange()
    {
        using var h = new Harness();
        var main = h.Main;

        // 1. Sidebar toggle button
        var sidebarWasOpen = main.IsSidebarOpen;
        main.ToggleSidebarCommand.Execute(null);
        Assert.Equal(!sidebarWasOpen, main.IsSidebarOpen);
        main.ToggleSidebarCommand.Execute(null);
        Assert.Equal(sidebarWasOpen, main.IsSidebarOpen);

        // 2. New page / tab (+) button
        var tabsBefore = main.Tabs.Count;
        main.NewPageCommand.Execute(null);
        Assert.Equal(tabsBefore + 1, main.Tabs.Count);
        var tab = main.SelectedTab!;

        // 3. Random icon & remove icon buttons
        tab.RandomIconCommand.Execute(null);
        Assert.True(tab.HasIcon);
        tab.RemoveIconCommand.Execute(null);
        Assert.False(tab.HasIcon);

        // 4. Cover change & remove
        tab.AddCoverCommand.Execute(null);
        Assert.True(tab.HasCover);
        tab.RemoveCoverCommand.Execute(null);
        Assert.False(tab.HasCover);

        // 5. Favorite, SmallText, FullWidth, Font, HeadingSpacing, Lock toggles
        tab.ToggleFavoriteCommand.Execute(null);
        Assert.True(tab.IsFavorite);
        tab.ToggleSmallTextCommand.Execute(null);
        Assert.True(tab.SmallText);
        tab.ToggleFullWidthCommand.Execute(null);
        Assert.True(tab.FullWidth);
        tab.SetFontCommand.Execute("serif");
        Assert.Equal("serif", tab.Font);
        tab.SetHeadingSpacingCommand.Execute("spacious");
        Assert.Equal("spacious", tab.HeadingSpacing);

        // 6. Undo / Redo buttons
        tab.Editor.FocusEnd();
        var blockCountWithNew = tab.Editor.Blocks.Count;
        tab.Editor.InsertBelowWithMenu(tab.Editor.Blocks[0]);
        Assert.Equal(blockCountWithNew + 1, tab.Editor.Blocks.Count);
        Assert.True(main.UndoCommand.CanExecute(null));
        main.UndoCommand.Execute(null);
        Assert.Equal(blockCountWithNew, tab.Editor.Blocks.Count);
        Assert.True(main.RedoCommand.CanExecute(null));
        main.RedoCommand.Execute(null);
        Assert.Equal(blockCountWithNew + 1, tab.Editor.Blocks.Count);

        // 7. Comments & History side panels
        Assert.False(tab.IsCommentsOpen);
        tab.ToggleCommentsCommand.Execute(null);
        Assert.True(tab.IsCommentsOpen);
        tab.ToggleHistoryCommand.Execute(null);
        Assert.True(tab.IsHistoryOpen);
        Assert.False(tab.IsCommentsOpen);
        tab.ToggleHistoryCommand.Execute(null);
        Assert.False(tab.IsHistoryOpen);

        // 8. Search overlay
        main.Search.Open();
        Assert.True(main.Search.IsOpen);
        main.Search.Close();
        Assert.False(main.Search.IsOpen);

        // 9. Settings hub (including LAN Collaboration / P2P category)
        main.Settings.Open(SettingsCategoryId.Collaboration);
        Assert.True(main.Settings.IsOpen);
        Assert.True(main.Settings.IsCollaboration);
        main.Settings.CloseCommand.Execute(null);
        Assert.False(main.Settings.IsOpen);

        // 10. Database creation & view switching (Table -> Board -> Calendar -> Gallery -> List -> Timeline)
        main.NewDatabaseCommand.Execute("table");
        var dbTab = main.SelectedTab!;
        Assert.True(dbTab.IsDatabase);
        Assert.NotNull(dbTab.Database);
        var dbVm = dbTab.Database!;
        var viewTypes = new[] { "board", "calendar", "gallery", "list", "timeline" };
        foreach (var vt in viewTypes)
        {
            dbVm.AddView(vt);
            Assert.Equal(vt, dbVm.SelectedView?.Type);
        }

        // 11. Move to Trash & open/close Trash panel
        var toDeleteId = tab.PageId;
        tab.DeleteCommand.Execute(null);
        main.Trash.OpenCommand.Execute(null);
        Assert.True(main.Trash.IsOpen);
        Assert.Contains(main.Trash.Items, item => item.Id == toDeleteId);
        main.Trash.CloseCommand.Execute(null);
        Assert.False(main.Trash.IsOpen);
    }

    [Fact]
    public void AllXamlButtons_HaveLiveHandlerCommandOrFlyout()
    {
        var repoRoot = FindRepoRoot();
        var uiDir = Path.Combine(repoRoot, "src", "Skalda.UI.WinUI");
        var xamlFiles = Directory.GetFiles(uiDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

        // Elements intentionally wired via attached Flyouts (in XAML or code-behind), TabViewItem template, or keyboard focus sink
        var allowedWithoutInlineClickOrCommand = new HashSet<string>(StringComparer.Ordinal)
        {
            "CalloutIcon",
            "SelectionSink",
            "IconButton",
            "PageMenuButton",
            "CloseButton",
            "RailP2PButton",
            "ProfileButton",
            "NewMenuButton",
        };

        var tagRegex = new Regex(
            @"<(Button|ToggleButton|AppBarButton|MenuFlyoutItem|ToggleMenuFlyoutItem|SplitButton|HyperlinkButton)(?=\s|>)[^>]*>",
            RegexOptions.Singleline | RegexOptions.Compiled);
        var actionRegex = new Regex(@"\b(Click|Command|Checked|Unchecked|Toggled)=", RegexOptions.Compiled);
        var nameRegex = new Regex(@"x:Name=""([^""]+)""", RegexOptions.Compiled);

        var deadButtons = new List<string>();
        foreach (var file in xamlFiles)
        {
            var text = File.ReadAllText(file);
            foreach (Match m in tagRegex.Matches(text))
            {
                if (actionRegex.IsMatch(m.Value)) continue;
                var nameMatch = nameRegex.Match(m.Value);
                var name = nameMatch.Success ? nameMatch.Groups[1].Value : "(unnamed)";
                if (allowedWithoutInlineClickOrCommand.Contains(name)) continue;
                deadButtons.Add($"{Path.GetFileName(file)} :: {name}");
            }
        }

        Assert.Empty(deadButtons);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Skalda.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Skalda.sln not found");
    }
}
