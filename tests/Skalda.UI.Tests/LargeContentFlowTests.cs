using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using Skalda.Core;
using Skalda.Core.Databases;
using Skalda.Core.Editing;
using Skalda.Core.Ordering;

namespace Skalda.UI.Tests;

/// <summary>Long pages (virtualized block list) and large tables (rows shown in pages).</summary>
[Collection("UI")]
public class LargeContentFlowTests
{
    private const int Blocks = 600, Rows = 120;

    private static string Seed()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        using var ws = Workspace.Create(Path.Combine(root, "vault"), "Large");
        var ed = ws.CreateEditor();
        var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Long page");
        ed.Commit(page);
        var keys = FractionalIndex.Sequence(null, null, Blocks);
        ed.Commit(Enumerable.Range(0, Blocks).Select(i => (Operation)Ops.Paragraph(page.Block.Id, keys[i], $"Line {i}")).ToList());

        var dbPage = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Big table");
        ed.Commit(dbPage);
        var db = ws.Databases.CreateDatabase(ed, dbPage.Block.Id, "V", "Items", inline: true);
        ed.Group("rows", () =>
        {
            for (var i = 0; i < Rows; i++) ws.Databases.CreateRow(ed, db.DatabaseId, $"Item {i}", new Dictionary<string, JsonNode?>());
        });
        return root;
    }

    private static List<string> BlockTexts(AppSession s) => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("BlockText"))
        .Select(e => e.Patterns.Text.IsSupported ? e.Patterns.Text.Pattern.DocumentRange.GetText(-1).TrimEnd('\r') : "").ToList();

    private static void Open(AppSession s, string title)
    {
        // The first click can land while the window is still settling: click again until the page opens.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            s.Tree().FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName(title)))?.Click();
            if (AppSession.WaitUntil(() => s.Find("PageTitleBox")?.AsTextBox().Text == title, 4)) return;
        }
        Assert.Fail($"{title} did not open");
    }

    [Fact]
    public void LongPage_ShowsBlocks_AndClickBelowTheEndWritesANewLastLine()
    {
        var root = Seed();
        try
        {
            using (var s = new AppSession(root))
            {
                Open(s, "Long page");
                Assert.True(AppSession.WaitUntil(() => BlockTexts(s).Contains("Line 0")), "the first lines show");
                Assert.DoesNotContain($"Line {Blocks - 1}", BlockTexts(s)); // far below: not built (virtualized)

                // Scroll to the end; the extent grows while blocks get built, so keep going until the click area shows.
                var scroller = s.ById("PageScroller").Patterns.Scroll.Pattern;
                Assert.True(AppSession.WaitUntil(() =>
                {
                    scroller.SetScrollPercent(-1, 100);
                    return s.Find("EditorClickArea") is { IsOffscreen: false } && BlockTexts(s).Contains($"Line {Blocks - 1}");
                }, 20), "the end of the page can be reached");

                Assert.True(AppSession.WaitUntilStable(() => s.ById("EditorClickArea").BoundingRectangle.ToString()));
                var area = s.ById("EditorClickArea");
                var bounds = area.BoundingRectangle;
                area.Click();
                Assert.True(AppSession.WaitUntil(() => s.Automation.FocusedElement()?.AutomationId == "BlockText", 4),
                    $"New paragraph focus after tapping {bounds}, focused={s.Automation.FocusedElement()?.AutomationId}, end={area.BoundingRectangle}, tail={string.Join("|", BlockTexts(s).TakeLast(3))}");
                Kbd.Type("The very end");
                Thread.Sleep(700); // buffered typing flushes after 400 ms
                s.Close();
            }
            using var ws = Workspace.Open(Path.Combine(root, "vault"));
            var page = ws.Blocks.GetPageTree().First(p => p.Title == "Long page").Id;
            var blocks = ws.Blocks.GetChildren(page);
            Assert.Equal("The very end", blocks[^1].Content.PlainText);
            Assert.Equal($"Line {Blocks - 1}", blocks[^2].Content.PlainText);
            Assert.Equal(Blocks + 1, blocks.Count);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void LargeTable_ShowsFiftyRows_LoadMoreShowsMore()
    {
        var root = Seed();
        try
        {
            using var s = new AppSession(root);
            Open(s, "Big table");
            int Count() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell")).Length;
            Assert.True(AppSession.WaitUntil(() => Count() == 50), "the first 50 rows show");
            s.ById("LoadMoreRows").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Count() == 100), "50 more rows show");
            s.ById("LoadMoreRows").AsButton().Invoke();
            Assert.True(AppSession.WaitUntil(() => Count() == Rows), "the rest show");
            Assert.Null(s.Find("LoadMoreRows"));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
