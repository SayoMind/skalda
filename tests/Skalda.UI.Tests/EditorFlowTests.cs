using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Skalda.Core.Model;

namespace Skalda.UI.Tests;

/// <summary>Block editor flows against the real app; each test checks what was stored after closing it.</summary>
[Collection("UI")]
public class EditorFlowTests
{
    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));

    /// <summary>New page titled <paramref name="title"/>; Enter in the title puts the caret in the first block.</summary>
    private static void NewPage(AppSession s, string title)
    {
        s.ById("NewPageButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox") is { } t && t.AsTextBox().Text == "" && t.Properties.HasKeyboardFocus.ValueOrDefault));
        Kbd.Type(title);
        Kbd.Type(VirtualKeyShort.RETURN);
        Assert.True(AppSession.WaitUntil(() => FocusedBlock(s) is not null), "Enter in the title focuses the first block");
    }

    private static AutomationElement? FocusedBlock(AppSession s)
    {
        var f = s.Automation.FocusedElement();
        return f?.Properties.AutomationId.ValueOrDefault == "BlockText" ? f : null;
    }

    private static string FocusedText(AppSession s) =>
        FocusedBlock(s) is { } b ? b.Patterns.Text.Pattern.DocumentRange.GetText(-1).TrimEnd('\r') : "<no block focused>";

    private static void Line(string text)
    {
        Kbd.Type(text);
        Kbd.Type(VirtualKeyShort.RETURN);
    }

    private static void Close(AppSession s)
    {
        s.Close();
        Thread.Sleep(200);
    }

    [Fact]
    public void CaretFormattingAndQuotePersist()
    {
        using var s = new AppSession();
        NewPage(s, "Formats");
        foreach (var (key, text) in new[] { (VirtualKeyShort.KEY_B, "bold"), (VirtualKeyShort.KEY_I, "italic"), (VirtualKeyShort.KEY_U, "underline") })
        {
            s.Shortcut(VirtualKeyShort.CONTROL, key);
            Kbd.Type(text);
            s.Shortcut(VirtualKeyShort.CONTROL, key);
            Kbd.Type(" ");
        }
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("> quote");
        Close(s);
        var textRuns = VaultReader.FirstContent(s.VaultDir, "Formats", BlockTypes.Paragraph).Spans;
        Assert.Contains(textRuns, run => run.Text == "bold" && run.EffectiveMarks.Bold);
        Assert.Contains(textRuns, run => run.Text == "italic" && run.EffectiveMarks.Italic);
        Assert.Contains(textRuns, run => run.Text == "underline" && run.EffectiveMarks.Underline);
        Assert.Contains(VaultReader.Page(s.VaultDir, "Formats"), line => line.Type == BlockTypes.Quote && line.Text == "quote");
    }

    [Fact]
    public void Typing_ShortcutsListsAndMarks_ArePersisted()
    {
        var root = NewRoot();
        try
        {
            using (var s = new AppSession(root))
            {
                NewPage(s, "Notes");
                Line("# Plan");
                Line("Ship **fast** and *well*");
                Line("- one");
                Line("two");
                Kbd.Type(VirtualKeyShort.RETURN); // empty list item ends the list
                Line("[] review");
                Kbd.Type(VirtualKeyShort.RETURN);
                Kbd.Type("```");
                Kbd.Type("let x = 1;");
                Thread.Sleep(700); // > flush delay
                Close(s);
            }
            var lines = VaultReader.Page(Path.Combine(root, "vault"), "Notes");
            Assert.Equal(
                [(BlockTypes.Heading1, "Plan"), (BlockTypes.Paragraph, "Ship fast and well"), (BlockTypes.Bulleted, "one"), (BlockTypes.Bulleted, "two"),
                 (BlockTypes.Todo, "review"), (BlockTypes.Code, "let x = 1;")],
                lines.Where(l => l.Text.Length > 0).Select(l => (l.Type, l.Text)));
            var rt = VaultReader.FirstContent(Path.Combine(root, "vault"), "Notes", BlockTypes.Paragraph);
            Assert.Contains(rt.Spans, sp => sp.Text == "fast" && sp.EffectiveMarks.Bold);
            Assert.Contains(rt.Spans, sp => sp.Text == "well" && sp.EffectiveMarks.Italic);
            Assert.DoesNotContain(rt.Spans, sp => sp.Text.Contains(" and ") && sp.EffectiveMarks.Bold); // typing after **fast** is plain
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void SlashMenu_OpensFiltersAndConverts()
    {
        var root = NewRoot();
        try
        {
            using (var s = new AppSession(root))
            {
                NewPage(s, "Slash");
                Kbd.Type("/");
                var picker = s.ById("BlockPicker");
                Assert.True(AppSession.WaitUntil(() => s.TryByName("To-do list", picker, TimeSpan.Zero) is not null), "slash menu lists block types");
                Kbd.Type("todo");
                Kbd.Type(VirtualKeyShort.RETURN);
                Assert.True(AppSession.WaitUntil(() => s.Find("BlockPicker") is null || s.Find("BlockPicker")!.IsOffscreen), "menu closes");
                Kbd.Type("buy milk");
                var box = s.ById("PageScroller").FindFirstDescendant(cf => cf.ByName("Done"));
                Assert.NotNull(box);
                box!.AsCheckBox().Toggle();
                Thread.Sleep(700);
                Close(s);
            }
            var todo = Assert.Single(VaultReader.Page(Path.Combine(root, "vault"), "Slash"));
            Assert.Equal((BlockTypes.Todo, "buy milk"), (todo.Type, todo.Text));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void UndoRedo_OfTyping_AndBackspaceMerge()
    {
        using var s = new AppSession();
        NewPage(s, "History");
        Kbd.Type("hello");
        Thread.Sleep(700); // flushed as one undo step
        s.Shortcut(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Assert.True(AppSession.WaitUntil(() => FocusedText(s) == ""), $"undo removes the typing (was '{FocusedText(s)}')");
        s.Shortcut(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Y);
        Assert.True(AppSession.WaitUntil(() => FocusedText(s) == "hello"), $"redo restores it (was '{FocusedText(s)}', focused={s.Automation.FocusedElement()?.Properties.AutomationId.ValueOrDefault})");

        Kbd.Type(VirtualKeyShort.END);
        Kbd.Type(VirtualKeyShort.RETURN);
        Kbd.Type("world");
        Kbd.Type(VirtualKeyShort.HOME);
        Kbd.Type(VirtualKeyShort.BACK); // merge into the previous block
        Assert.True(AppSession.WaitUntil(() => FocusedText(s) == "helloworld"), $"backspace at the start merges (was '{FocusedText(s)}')");
    }

    [Fact]
    public void Tab_Nests_AndBlockMenuDeletes()
    {
        var root = NewRoot();
        try
        {
            using (var s = new AppSession(root))
            {
                NewPage(s, "Outline");
                Line("- parent");
                Kbd.Type("child");
                Kbd.Type(VirtualKeyShort.TAB);
                Thread.Sleep(300);
                Kbd.Type(VirtualKeyShort.RETURN);
                Kbd.Type(VirtualKeyShort.RETURN); // empty nested item → outdent
                Kbd.Type("doomed");
                Thread.Sleep(700);

                var handles = s.ById("PageScroller").FindAllDescendants(cf => cf.ByName("Block options"));
                handles[^1].AsButton().Invoke();
                s.ByName("Delete").AsMenuItem().Invoke();
                Thread.Sleep(700);
                Close(s);
            }
            var lines = VaultReader.Page(Path.Combine(root, "vault"), "Outline").Where(l => l.Text.Length > 0).ToList();
            Assert.Equal([("parent", 0), ("child", 1)], lines.Select(l => (l.Text, l.Depth)));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
