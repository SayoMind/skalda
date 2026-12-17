using System.Text;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.Core.Tests;

public class NotionClipboardPasteTests
{
    /// <summary>Builds a spec-compliant Windows CF_HTML clipboard payload with exact UTF-8 byte offsets.</summary>
    private static string BuildCfHtml(string fragment, bool includeMarkers = true)
    {
        var prefix = includeMarkers ? "<html><body><!--StartFragment-->" : "<html><body>";
        var suffix = includeMarkers ? "<!--EndFragment--></body></html>" : "</body></html>";

        // 10-digit fixed-width offsets per Windows CF_HTML specification
        const string headerTemplate =
            "Version:0.9\r\n" +
            "StartHTML:{0:D10}\r\n" +
            "EndHTML:{1:D10}\r\n" +
            "StartFragment:{2:D10}\r\n" +
            "EndFragment:{3:D10}\r\n";

        var dummyHeader = string.Format(headerTemplate, 0, 0, 0, 0);
        var headerBytes = Encoding.UTF8.GetByteCount(dummyHeader);
        var prefixBytes = Encoding.UTF8.GetByteCount(prefix);
        var fragmentBytes = Encoding.UTF8.GetByteCount(fragment);
        var suffixBytes = Encoding.UTF8.GetByteCount(suffix);

        var startHtml = headerBytes;
        var startFragment = startHtml + prefixBytes;
        var endFragment = startFragment + fragmentBytes;
        var endHtml = endFragment + suffixBytes;

        var header = string.Format(headerTemplate, startHtml, endHtml, startFragment, endFragment);
        return header + prefix + fragment + suffix;
    }

    [Fact]
    public void CfHtml_WithCyrillicUtf8ByteOffsets_DoesNotTruncateText()
    {
        var fragment =
            "<h1>Привет, мир! Заголовок документа</h1>" +
            "<p>Первый длинный абзац с кириллицей, <strong>жирным текстом</strong>, <em>курсивом</em>, <code>кодом</code> и <a href=\"https://example.org/docs\">ссылкой</a>.</p>" +
            "<p>Последний абзац в самом конце буфера обмена — ни один символ не потерян! 🚀</p>";

        // Test BOTH with explicit markers and with pure UTF-8 byte offsets (no markers)
        foreach (var withMarkers in new[] { true, false })
        {
            var cfHtml = BuildCfHtml(fragment, includeMarkers: withMarkers);
            var blocks = ClipboardPasteParser.Parse(cfHtml, plainText: null);

            Assert.Equal(3, blocks.Count);
            Assert.Equal(BlockTypes.Heading1, blocks[0].Type);
            Assert.Equal("Привет, мир! Заголовок документа", blocks[0].Content.PlainText);

            Assert.Equal(BlockTypes.Paragraph, blocks[1].Type);
            Assert.Contains("Первый длинный абзац с кириллицей", blocks[1].Content.PlainText);
            Assert.Contains(blocks[1].Content.Spans, s => s.Text == "жирным текстом" && s.EffectiveMarks.Bold);
            Assert.Contains(blocks[1].Content.Spans, s => s.Text == "курсивом" && s.EffectiveMarks.Italic);
            Assert.Contains(blocks[1].Content.Spans, s => s.Text == "кодом" && s.EffectiveMarks.Code);
            Assert.Contains(blocks[1].Content.Spans, s => s.Text == "ссылкой" && s.EffectiveMarks.Link == "https://example.org/docs");

            Assert.Equal(BlockTypes.Paragraph, blocks[2].Type);
            Assert.Equal("Последний абзац в самом конце буфера обмена — ни один символ не потерян! 🚀", blocks[2].Content.PlainText);
        }
    }

    [Fact]
    public void NotionRichStructure_NestedListsTodosQuotesCodeAndDivs_Preserves100PercentOfContent()
    {
        var fragment = """
            <div class="notion-page-content">
                <div data-block-id="b1"><h2>План релиза</h2></div>
                <div data-block-id="b2"><h3>Подзадачи</h3></div>
                <div data-block-id="b3">
                    <p>Первая строка<br/>Вторая строка через br</p>
                </div>
                <ul>
                    <li>Пункт списка 1
                        <ul>
                            <li>Вложенный подпункт 1.1</li>
                            <li>Вложенный подпункт 1.2</li>
                        </ul>
                    </li>
                    <li>Пункт списка 2</li>
                </ul>
                <ol>
                    <li>Шаг первый</li>
                    <li>Шаг второй</li>
                </ol>
                <ul class="to-do-list">
                    <li><input type="checkbox" checked /><span>Готовая задача</span></li>
                    <li><input type="checkbox" /><span>Открытая задача</span></li>
                </ul>
                <blockquote><p>Важная цитата из Notion</p></blockquote>
                <pre data-language="csharp"><code class="language-csharp">var x = 42;
            Console.WriteLine(x);</code></pre>
            </div>
            """;

        var cfHtml = BuildCfHtml(fragment, includeMarkers: true);
        var blocks = ClipboardPasteParser.Parse(cfHtml, plainText: null);

        Assert.Equal(BlockTypes.Heading2, blocks[0].Type);
        Assert.Equal("План релиза", blocks[0].Content.PlainText);

        Assert.Equal(BlockTypes.Heading3, blocks[1].Type);
        Assert.Equal("Подзадачи", blocks[1].Content.PlainText);

        Assert.Equal(BlockTypes.Paragraph, blocks[2].Type);
        Assert.Equal("Первая строка", blocks[2].Content.PlainText);
        Assert.Equal(BlockTypes.Paragraph, blocks[3].Type);
        Assert.Equal("Вторая строка через br", blocks[3].Content.PlainText);

        var bullet1 = blocks.First(b => b.Type == BlockTypes.Bulleted && b.Content.PlainText == "Пункт списка 1");
        Assert.NotNull(bullet1.Children);
        Assert.Equal(2, bullet1.Children!.Count);
        Assert.Equal("Вложенный подпункт 1.1", bullet1.Children[0].Content.PlainText);
        Assert.Equal("Вложенный подпункт 1.2", bullet1.Children[1].Content.PlainText);

        Assert.Contains(blocks, b => b.Type == BlockTypes.Numbered && b.Content.PlainText == "Шаг первый");
        Assert.Contains(blocks, b => b.Type == BlockTypes.Numbered && b.Content.PlainText == "Шаг второй");

        var doneTodo = blocks.First(b => b.Type == BlockTypes.Todo && b.Content.PlainText == "Готовая задача");
        Assert.Contains("\"checked\":true", doneTodo.PropsJson);
        var openTodo = blocks.First(b => b.Type == BlockTypes.Todo && b.Content.PlainText == "Открытая задача");
        Assert.Contains("\"checked\":false", openTodo.PropsJson);

        Assert.Contains(blocks, b => b.Type == BlockTypes.Quote && b.Content.PlainText == "Важная цитата из Notion");

        var code = blocks.First(b => b.Type == BlockTypes.Code);
        Assert.Contains("\"language\":\"csharp\"", code.PropsJson);
        Assert.Contains("var x = 42;", code.Content.PlainText);
        Assert.Contains("Console.WriteLine(x);", code.Content.PlainText);
    }

    [Fact]
    public void TruncatedCfHtml_AutomaticallyFallsBackToLosslessPlainText()
    {
        var truncatedHtml = BuildCfHtml("<p>Только начало</p>", includeMarkers: true);
        var fullPlainText = """
            # Полный документ из Notion

            Только начало

            Второй абзац, который был обрезан в HTML-фрагменте.

            - Элемент списка А
            - Элемент списка Б
            - [x] Выполненный пункт
            """;

        var blocks = ClipboardPasteParser.Parse(truncatedHtml, fullPlainText);

        Assert.Equal(6, blocks.Count);
        Assert.Equal(BlockTypes.Heading1, blocks[0].Type);
        Assert.Equal("Полный документ из Notion", blocks[0].Content.PlainText);
        Assert.Equal("Только начало", blocks[1].Content.PlainText);
        Assert.Equal("Второй абзац, который был обрезан в HTML-фрагменте.", blocks[2].Content.PlainText);
        Assert.Equal(BlockTypes.Bulleted, blocks[3].Type);
        Assert.Equal(BlockTypes.Bulleted, blocks[4].Type);
        Assert.Equal(BlockTypes.Todo, blocks[5].Type);
        Assert.Contains("\"checked\":true", blocks[5].PropsJson);
    }
}
