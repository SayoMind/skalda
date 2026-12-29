using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.ViewModels.BlockEditor;

namespace Skalda.ViewModels.Tests;

/// <summary>Block editor behaviour, driven the way the view drives it (text changes + key gestures).</summary>
public class EditorTests
{
    private sealed class Ctx : IDisposable
    {
        public Harness H { get; } = new();
        public PageEditorViewModel E => H.Main.SelectedTab!.Editor;
        public List<BlockFocusRequest> Focus { get; } = [];
        public string PageId { get; }

        public Ctx()
        {
            PageId = H.Main.CreatePage();
            E.FocusRequested += (_, f) => Focus.Add(f);
        }

        /// <summary>Simulates typing <paramref name="text"/> at the end of the block, char by char.</summary>
        public void Type(BlockViewModel b, string text)
        {
            foreach (var ch in text)
            {
                var caret = b.Content.Length();
                E.TextChanged(b, b.Content.InsertText(caret, ch.ToString()), caret + 1);
                b = E.Find(b.Id) ?? b;
            }
        }

        public BlockViewModel First()
        {
            E.FocusEnd();
            return E.Find(Focus[^1].BlockId)!;
        }

        public BlockViewModel Focused => E.Find(Focus[^1].BlockId)!;
        public List<string> Texts() => E.Blocks.Select(b => b.Text).ToList();
        public List<string> Types() => E.Blocks.Select(b => b.Type).ToList();
        public void Dispose() => H.Dispose();
    }

    [Fact]
    public void Typing_IsBuffered_ThenOneUndoStepPerFlush()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "Hello");
        Assert.True(c.E.HasPending);
        Assert.Equal("", c.H.Main.Workspace.Blocks.Get(b.Id)!.Content.PlainText); // not committed yet
        c.E.FlushPending();
        Assert.Equal("Hello", c.H.Main.Workspace.Blocks.Get(b.Id)!.Content.PlainText);

        c.Type(b, " world");
        c.H.Main.UndoCommand.Execute(null); // flushes " world" then undoes it
        Assert.Equal("Hello", c.E.Find(b.Id)!.Text);
        Assert.True(c.E.Find(b.Id)!.ContentVersion > 0); // the view is told to reload
        c.H.Main.UndoCommand.Execute(null);
        Assert.Equal("", c.E.Find(b.Id)!.Text);
    }

    [Fact]
    public void Enter_SplitsAndContinuesLists_EmptyListItemEndsTheList()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "- ");
        Assert.Equal(BlockTypes.Bulleted, c.E.Find(b.Id)!.Type);
        c.Type(b, "milk");
        c.E.Enter(c.E.Find(b.Id)!, 4);
        var second = c.Focused;
        Assert.Equal(BlockTypes.Bulleted, second.Type);
        c.Type(second, "eggs");
        c.E.Enter(second, 2); // split "eg|gs"
        Assert.Equal(["milk", "eg", "gs"], c.Texts());

        var third = c.Focused;
        c.E.Enter(third, 0); // at the start: empty item inserted above, caret stays
        Assert.Equal(["milk", "eg", "", "gs"], c.Texts());
        var empty = c.E.Blocks[2];
        c.E.Enter(empty, 0); // Enter on an empty list item → paragraph
        Assert.Equal(BlockTypes.Paragraph, c.E.Blocks[2].Type);
    }

    [Fact]
    public void Backspace_ConvertsThenOutdentsThenMerges()
    {
        using var c = new Ctx();
        var a = c.First();
        c.Type(a, "Hello ");
        c.E.Enter(c.E.Find(a.Id)!, 6);
        var b = c.Focused;
        c.Type(b, "[] task");
        Assert.Equal(BlockTypes.Todo, c.E.Find(b.Id)!.Type);

        Assert.True(c.E.BackspaceAtStart(c.E.Find(b.Id)!)); // todo → paragraph
        Assert.Equal(BlockTypes.Paragraph, c.E.Find(b.Id)!.Type);
        Assert.True(c.E.BackspaceAtStart(c.E.Find(b.Id)!)); // paragraph → merge
        Assert.Equal(["Hello task"], c.Texts());
        Assert.Equal(new BlockFocusRequest(a.Id, 6), c.Focus[^1]);
        Assert.False(c.E.BackspaceAtStart(c.E.Blocks[0])); // nothing before the first block
    }

    [Fact]
    public void TabIndents_ShiftTabOutdents_BackspaceOutdentsNestedBlocks()
    {
        using var c = new Ctx();
        var a = c.First();
        c.Type(a, "- parent");
        c.E.Enter(c.E.Find(a.Id)!, 6);
        var b = c.Focused;
        c.Type(b, "child");

        Assert.True(c.E.Indent(c.E.Find(b.Id)!, 5));
        Assert.Equal("child", Assert.Single(c.E.Blocks[0].Children).Text);
        Assert.Equal(c.E.Blocks[0], c.E.Find(b.Id)!.Parent);

        Assert.True(c.E.Outdent(c.E.Find(b.Id)!, 5));
        Assert.Equal(2, c.E.Blocks.Count);
        c.E.Indent(c.E.Find(b.Id)!, 0);
        c.E.TurnInto(c.E.Find(b.Id)!, BlockTypes.Paragraph);
        Assert.True(c.E.BackspaceAtStart(c.E.Find(b.Id)!)); // nested paragraph → outdent
        Assert.Equal(2, c.E.Blocks.Count);
    }

    [Theory]
    [InlineData("# ", BlockTypes.Heading1)]
    [InlineData("## ", BlockTypes.Heading2)]
    [InlineData("1. ", BlockTypes.Numbered)]
    [InlineData("\" ", BlockTypes.Quote)]
    [InlineData("> ", BlockTypes.Toggle)]
    [InlineData("```", BlockTypes.Code)]
    public void MarkdownShortcuts_ConvertTheBlock(string typed, string type)
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, typed);
        Assert.Equal(type, c.E.Find(b.Id)!.Type);
        Assert.Equal("", c.E.Find(b.Id)!.Text);
    }

    [Fact]
    public void DividerShortcut_AddsAParagraphBelow_InlineShortcutsMarkText()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "---");
        Assert.Equal([BlockTypes.Divider, BlockTypes.Paragraph], c.Types());
        var p = c.Focused;
        c.Type(p, "a **bold**");
        var vm = c.E.Find(p.Id)!;
        Assert.Equal("a bold", vm.Text);
        Assert.True(vm.Content.Spans[^1].EffectiveMarks.Bold);
        Assert.Equal(new BlockFocusRequest(p.Id, 6), c.Focus[^1]);
    }

    [Fact]
    public void Numbering_And_Toc()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "# Intro");
        c.E.Enter(c.E.Find(b.Id)!, 5);
        var n1 = c.Focused;
        c.Type(n1, "1. a");
        c.E.Enter(c.E.Find(n1.Id)!, 1);
        c.Type(c.Focused, "b");
        c.E.FlushPending();
        Assert.Equal(["1.", "2."], c.E.Blocks.Where(x => x.IsNumbered).Select(x => x.Number));

        c.E.ApplyKind(c.E.Blocks[^1], BlockTypes.Toc);
        var toc = c.E.Blocks.Single(x => x.IsToc);
        Assert.Equal("Intro", Assert.Single(toc.Toc).Text);
    }

    [Fact]
    public void SlashMenu_FiltersAndConvertsEmptyBlock_OrInsertsAfterText()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "/");
        Assert.True(c.E.Slash.IsOpen);
        Assert.True(c.E.Slash.Items.Count > 10);
        c.Type(c.E.Find(b.Id)!, "todo");
        Assert.Equal(BlockTypes.Todo, c.E.Slash.Selected!.Key);
        c.E.Enter(c.E.Find(b.Id)!, 5); // Enter accepts the menu
        Assert.False(c.E.Slash.IsOpen);
        Assert.Equal(BlockTypes.Todo, c.E.Find(b.Id)!.Type);
        Assert.Equal("", c.E.Find(b.Id)!.Text);

        c.Type(c.E.Find(b.Id)!, "buy /div");
        Assert.Equal(BlockTypes.Divider, c.E.Slash.Selected!.Key);
        c.E.AcceptPicker();
        Assert.Equal(["buy ", ""], c.Texts());
        Assert.Equal(BlockTypes.Divider, c.E.Blocks[1].Type);

        c.Type(c.E.Find(b.Id)!, "/zzzz ");
        Assert.False(c.E.Slash.IsOpen); // no match + space closes the menu
        Assert.False(new Func<bool>(() => { c.Type(c.E.Find(b.Id)!, "a/b"); return c.E.Slash.IsOpen; })()); // '/' inside a word
    }

    [Fact]
    public void SlashMenu_SpecialKinds()
    {
        using var c = new Ctx();
        var b = c.First();
        c.E.ApplyKind(b, BlockCatalog.Columns2);
        var cols = Assert.Single(c.E.Blocks);
        Assert.True(cols.IsColumnList);
        Assert.Equal(2, cols.Children.Count);
        Assert.True(cols.Children[0].Children.Single().Type == BlockTypes.Paragraph);
        Assert.Equal(cols.Children[0].Children[0].Id, c.Focus[^1].BlockId);

        var inCol = cols.Children[0].Children[0];
        c.E.ApplyKind(inCol, BlockTypes.Table);
        var table = cols.Children[0].Children.Single(x => x.IsTable);
        Assert.Equal(2, table.Children.Count);
        c.E.SetCell(table.Children[0].Cells[1], "B1");
        c.E.AddTableColumn(table);
        c.E.AddTableRow(table);
        table = c.E.Find(table.Id)!;
        Assert.Equal(3, table.Children.Count);
        Assert.Equal(["", "B1", ""], table.Children[0].Cells.Select(x => x.Text));

        var last = c.E.Blocks[^1];
        c.E.ApplyKind(last, BlockTypes.Page);
        Assert.Equal("Untitled", c.H.Main.SelectedTab!.DisplayTitle); // the new subpage opened
    }

    [Fact]
    public void Mentions_InsertPageLinks_AndCreateBacklinks()
    {
        using var c = new Ctx();
        var welcome = c.H.Main.Sidebar.Pages[0].Id;
        c.H.Main.OpenPage(c.PageId);
        var b = c.First();
        c.Type(b, "see @getting");
        Assert.True(c.E.Mention.IsOpen);
        Assert.Equal(welcome, c.E.Mention.Selected!.Key);
        c.E.Enter(c.E.Find(b.Id)!, 12);

        var vm = c.E.Find(b.Id)!;
        var icon = c.H.Main.Workspace.Blocks.GetPageMeta(welcome)!.Icon ?? "📄";
        Assert.Equal($"see {icon} Getting started ", vm.Text); // a mention shows the page's icon and its title
        Assert.Equal(welcome, vm.Content.Spans.Single(s => s.Mention is not null).Mention);
        Assert.Single(c.H.Main.Workspace.Search.GetBacklinks(welcome)); // committed immediately

        c.Type(vm, "@tod");
        Assert.Equal("date:today", c.E.Mention.Selected!.Key);
        c.E.AcceptPicker();
        Assert.Contains(c.E.Find(b.Id)!.Content.Spans, s => s.Date is not null);
    }

    [Fact]
    public void TodoToggle_TogglesOpenState_AndOpenToggleCreatesChildLine()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "[] task");
        c.E.ToggleChecked(c.E.Find(b.Id)!);
        Assert.True(c.E.Find(b.Id)!.Checked);

        c.E.Enter(c.E.Find(b.Id)!, 4);
        var t = c.Focused;
        c.E.TurnInto(t, BlockTypes.Toggle);
        var toggle = c.E.Find(t.Id)!;
        Assert.True(toggle.IsOpen);
        Assert.False(toggle.ShowChildren && toggle.Children.Count > 0);
        c.E.ToggleOpen(toggle); // close
        Assert.False(c.E.Find(t.Id)!.IsOpen);
        c.E.ToggleOpen(c.E.Find(t.Id)!); // open again: empty toggle gets a child line
        Assert.Single(c.E.Find(t.Id)!.Children);
        Assert.Equal(c.E.Find(t.Id)!.Children[0].Id, c.Focus[^1].BlockId);
    }

    [Fact]
    public void Selection_DeleteDuplicateCopyAndExtend()
    {
        using var c = new Ctx();
        var a = c.First();
        c.Type(a, "one");
        foreach (var t in new[] { "two", "three" })
        {
            c.E.Enter(c.E.Find(c.Focus[^1].BlockId)!, c.Focused.Text.Length);
            c.Type(c.Focused, t);
        }
        c.E.FlushPending();
        c.E.Select(c.E.Blocks[0]);
        c.E.ExtendSelection(1);
        Assert.Equal(2, c.E.SelectedIds.Count);
        Assert.True(c.E.Blocks[1].IsSelected);
        Assert.Equal("one\ntwo", c.E.CopySelection());

        c.E.Duplicate(c.E.Blocks[0]);
        Assert.Equal(["one", "two", "one", "two", "three"], c.Texts());
        c.E.Select(c.E.Blocks[0]);
        c.E.Select(c.E.Blocks[1], extend: true);
        c.E.Delete(c.E.Blocks[0]);
        Assert.Equal(["one", "two", "three"], c.Texts());
        Assert.Empty(c.E.SelectedIds);

        c.E.SelectAll();
        Assert.Equal(3, c.E.SelectedIds.Count);
        var md = c.E.CutSelection();
        Assert.Equal("one\ntwo\nthree", md);
        Assert.True(c.E.IsEmpty);
    }

    [Fact]
    public void Paste_SingleLineAtCaret_MultiLineBecomesBlocks()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "ab");
        c.E.Paste(c.E.Find(b.Id)!, 1, "XY");
        Assert.Equal("aXYb", c.E.Find(b.Id)!.Text);
        Assert.Equal(new BlockFocusRequest(b.Id, 3), c.Focus[^1]);

        c.E.Paste(c.E.Find(b.Id)!, 2, "# Title\n- item\n- [ ] todo");
        Assert.Equal(["aX", "Title", "item", "todo", "Yb"], c.Texts());
        Assert.Equal([BlockTypes.Paragraph, BlockTypes.Heading1, BlockTypes.Bulleted, BlockTypes.Todo, BlockTypes.Paragraph], c.Types());
        c.H.Main.UndoCommand.Execute(null);
        Assert.Equal(["aXYb"], c.Texts());
    }

    [Fact]
    public void MoveFocus_MoveBlock_AndDragDrop()
    {
        using var c = new Ctx();
        var a = c.First();
        c.Type(a, "A");
        c.E.Enter(c.E.Find(a.Id)!, 1);
        var b = c.Focused;
        c.Type(b, "B");
        c.E.FlushPending();

        Assert.True(c.E.MoveFocus(c.E.Find(b.Id)!, -1));
        Assert.Equal(new BlockFocusRequest(a.Id, -1), c.Focus[^1]);
        Assert.False(c.E.MoveFocus(c.E.Find(a.Id)!, -1));

        c.E.MoveBlock(c.E.Find(b.Id)!, -1, 1);
        Assert.Equal(["B", "A"], c.Texts());
        Assert.True(c.E.MoveBlocks(b.Id, a.Id, Placement.After));
        Assert.Equal(["A", "B"], c.Texts());
        Assert.False(c.E.MoveBlocks(b.Id, b.Id, Placement.Before));
    }

    [Fact]
    public void Media_UploadAndDropFiles_ImportIntoVault()
    {
        using var c = new Ctx();
        var file = Path.Combine(c.H.Root, "photo.png");
        File.WriteAllBytes(file, [137, 80, 78, 71, 1, 2, 3]);
        c.H.Dialogs.FileResult = file;

        var b = c.First();
        c.E.ApplyKind(b, BlockTypes.Image); // replaces the empty paragraph and opens the picker
        var img = Assert.Single(c.E.Blocks);
        Assert.True(AppSessionWait(() => c.E.Find(img.Id)!.HasAsset));
        Assert.Equal("photo.png", c.E.Find(img.Id)!.AssetName);
        Assert.StartsWith(Path.Combine(c.H.VaultDir, "assets"), c.E.Find(img.Id)!.AssetPath);

        var doc = Path.Combine(c.H.Root, "notes.txt");
        File.WriteAllText(doc, "x");
        c.E.DropFiles(c.E.Blocks[0], [doc]);
        Assert.Equal([BlockTypes.Image, BlockTypes.File], c.Types());
    }

    private static bool AppSessionWait(Func<bool> condition)
    {
        for (var i = 0; i < 50 && !condition(); i++) Thread.Sleep(20);
        return condition();
    }

    [Fact]
    public void LockedPage_IsReadOnly()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "keep");
        c.E.FlushPending();
        c.H.Main.SelectedTab!.ToggleLockCommand.Execute(null);
        Assert.True(c.E.IsReadOnly);
        c.Type(c.E.Find(b.Id)!, "!");
        c.E.Enter(c.E.Find(b.Id)!, 4);
        c.E.Delete(c.E.Find(b.Id)!);
        c.E.FlushPending();
        Assert.Equal(["keep"], c.Texts());
    }

    [Fact]
    public void TitleEnter_FocusesFirstBlock_CreatingOneOnEmptyPage()
    {
        using var c = new Ctx();
        Assert.True(c.E.IsEmpty);
        c.H.Main.SelectedTab!.TitleEnter();
        Assert.Single(c.E.Blocks);
        Assert.Equal(c.E.Blocks[0].Id, c.Focus[^1].BlockId);
    }

    [Fact]
    public void TurnIntoPage_CreatesSubpage()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "Meeting notes");
        c.E.TurnInto(c.E.Find(b.Id)!, BlockTypes.Page);
        var link = Assert.Single(c.E.Blocks);
        Assert.True(link.IsPageLink);
        Assert.Equal("Meeting notes", link.LinkedTitle);
        Assert.Contains(c.H.Main.Sidebar.Find(c.PageId)!.Children, n => n.Title == "Meeting notes");
    }
    [Fact]
    public void WinNet04_RecycleBeforeUnloadReleasesAllEditorHandlers()
    {
        using var c = new Ctx();
        var editor = c.E;
        var calls = 0;
        var bindings = new BlockEditorSubscriptions((_, _) => calls++, (_, _) => calls++,
            (_, _) => calls++, (_, _) => calls++);
        void Raise()
        {
            editor.Main.IsDarkTheme = !editor.Main.IsDarkTheme;
            editor.Main.NotifyAppearanceChanged();
            editor.Comments.Refresh();
            editor.Slash.IsOpen = !editor.Slash.IsOpen;
        }
        for (var i = 0; i < 10; i++)
        {
            bindings.Bind(editor);
            bindings.Bind(editor);
            calls = 0;
            Raise();
            Assert.Equal(4, calls);
            bindings.Bind(null);
            bindings.Bind(null);
            Raise();
            Assert.Equal(4, calls);
        }
    }

    [Fact]
    public void WinData03_BackupRestoresFourAssetsIncludingBareInk()
    {
        using var h = new Harness();
        var page = h.Main.CreatePage();
        var ws = h.Main.Workspace;
        var assets = Enumerable.Range(1, 4).Select(n =>
            ws.Assets.Import(new MemoryStream([(byte)n]), $"{n}.png")).ToArray();
        h.Main.Editor.Commit(new SetPageMeta(page, ws.Blocks.GetPageMeta(page)! with { Cover = assets[0].Reference }));
        foreach (var (type, index) in new[] { (BlockTypes.Image, 1), (BlockTypes.File, 2), (BlockTypes.Ink, 3) })
        {
            var props = new System.Text.Json.Nodes.JsonObject();
            if (index == 3) props["hash"] = assets[index].Hash;
            else props["src"] = assets[index].Reference;
            h.Main.Editor.Commit(Ops.CreateBlock(type, page, ws.Blocks.KeyAtEnd(page), props: props));
        }
        var zip = BackupService.Run(ws, new BackupSettings { Folder = h.Root }, DateTime.UtcNow);
        using var dest = new Harness();
        var result = Skalda.Core.NotionCompat.SkaldaJson.Import(dest.Main.Workspace, dest.Main.Editor, zip!);
        Assert.Equal(4, result.Files);
        Assert.All(assets, asset => Assert.NotNull(dest.Main.Workspace.Assets.Get(asset.Hash)));
    }

    [Fact]
    public void WinNet03_ReadOnlyTabRejectsMetadataCommentsDropsAndBlockActions()
    {
        using var c = new Ctx();
        var b = c.First();
        var main = c.H.Main;
        var tab = main.SelectedTab!;
        var ws = main.Workspace;
        var meta = ws.Blocks.GetPageMeta(c.PageId);
        var before = ws.Blocks.GetPageTree().Count;
        var file = Path.Combine(c.H.Root, "note.md");
        File.WriteAllText(file, "note");
        tab.IsRemoteReadOnly = true;
        Assert.False(main.UndoCommand.CanExecute(null));
        main.UndoCommand.Execute(null);
        Assert.Null(main.ImportMarkdown([file], c.PageId));
        Assert.Null(main.CreateDatabase(c.PageId, "table"));
        tab.Title = "changed";
        Assert.Equal(meta!.Title, tab.Title);
        tab.CommitTitleLive();
        tab.CommitTitle();
        tab.SetBackground("#336699");
        tab.RandomIconCommand.Execute(null);
        Assert.False(c.E.Comments.AddThread(b.Id, "comment"));
        c.E.DropFiles(b, [file]);
        c.E.AttachFile(b, file);
        c.E.ApplyKind(b, BlockTypes.Todo);
        c.E.Duplicate(b);
        c.E.Delete(b);
        Assert.Null(c.E.InsertLinkToPage(c.PageId, ws.Blocks.KeyAtEnd(c.PageId), c.PageId));
        tab.DeleteCommand.Execute(null);
        Assert.Equal(meta, ws.Blocks.GetPageMeta(c.PageId));
        Assert.Equal(before, ws.Blocks.GetPageTree().Count);
        Assert.Equal(BlockTypes.Paragraph, Assert.Single(ws.Blocks.GetChildren(c.PageId)).Type);
        Assert.Empty(ws.Assets.List());
    }
}

public class EditorUndoTests
{
    [Fact]
    public void UndoOfStructuralEdit_KeepsTextTypedBeforeIt()
    {
        using var h = new Harness();
        h.Main.CreatePage();
        var e = h.Main.SelectedTab!.Editor;
        BlockFocusRequest? focus = null;
        e.FocusRequested += (_, f) => focus = f;
        e.FocusEnd();
        var b = e.Find(focus!.BlockId)!;
        e.TextChanged(b, Skalda.Core.Model.RichText.Plain("Hello"), 5); // typed, not yet flushed
        e.Enter(b, 5);
        Assert.Equal(2, e.Blocks.Count);

        h.Main.UndoCommand.Execute(null); // undoes the Enter only
        Assert.Equal(["Hello"], e.Blocks.Select(x => x.Text));
        h.Main.UndoCommand.Execute(null); // then the typing
        Assert.Equal([""], e.Blocks.Select(x => x.Text));
    }
}
