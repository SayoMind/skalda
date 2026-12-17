using Skalda.Core.Model;

namespace Skalda.ViewModels.Tests;

public class NotionPasteEditorTests
{
    [Fact]
    public void PasteNotionHtml_PersistsAllBlocksAndSupportsAtomicUndoRedo()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        var editor = tab.Editor;
        if (editor.Blocks.Count == 0) editor.FocusEnd();
        var target = editor.Blocks[0];
        var initialCount = editor.Blocks.Count;

        var html = """
            <html><body><!--StartFragment-->
            <h2>Раздел из Notion</h2>
            <p>Абзац с <strong>жирным</strong> и <a href="https://example.org">ссылкой</a>.</p>
            <ul>
                <li>Первый пункт</li>
                <li>Второй пункт</li>
            </ul>
            <!--EndFragment--></body></html>
            """;

        editor.Paste(target, 0, plainText: "Раздел из Notion\nАбзац с жирным и ссылкой.\n- Первый пункт\n- Второй пункт", html: html);

        var types = editor.Blocks.Select(b => b.Type).ToList();
        Assert.Contains(BlockTypes.Heading2, types);
        Assert.Contains(BlockTypes.Paragraph, types);
        Assert.Equal(2, editor.Blocks.Count(b => b.Type == BlockTypes.Bulleted));
        Assert.Contains(editor.Blocks, b => b.Content.PlainText == "Раздел из Notion");
        Assert.Contains(editor.Blocks, b => b.Content.PlainText == "Первый пункт");
        Assert.Contains(editor.Blocks, b => b.Content.PlainText == "Второй пункт");

        // Atomic Undo restores exact pre-paste block count
        Assert.True(h.Main.UndoCommand.CanExecute(null));
        h.Main.UndoCommand.Execute(null);
        Assert.Equal(initialCount, editor.Blocks.Count);

        // Redo restores all pasted blocks
        Assert.True(h.Main.RedoCommand.CanExecute(null));
        h.Main.RedoCommand.Execute(null);
        Assert.Contains(editor.Blocks, b => b.Content.PlainText == "Раздел из Notion");
        Assert.Contains(editor.Blocks, b => b.Content.PlainText == "Второй пункт");
    }
}
