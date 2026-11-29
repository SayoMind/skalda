using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Skalda.Core;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.UI.Tests;

/// <summary>Every control a person can operate must have a name that a screen reader can announce.</summary>
[Collection("UI")]
public class AccessibilityTests
{
    private static string Seed()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-ui-tests", Guid.NewGuid().ToString("N"));
        using var ws = Workspace.Create(Path.Combine(root, "vault"), "A11y");
        var ed = ws.CreateEditor();
        var page = Ops.CreatePage(null, ws.Blocks.KeyAtEnd(null), "Showcase");
        ed.Commit(page);
        var id = page.Block.Id;
        string[] types = [BlockTypes.Paragraph, BlockTypes.Heading1, BlockTypes.Bulleted, BlockTypes.Todo, BlockTypes.Toggle, BlockTypes.Quote,
            BlockTypes.Callout, BlockTypes.Code, BlockTypes.Table, BlockTypes.Bookmark, BlockTypes.File, BlockTypes.Image, BlockTypes.Toc, BlockTypes.Equation, BlockTypes.Divider];
        var keys = FractionalIndex.Sequence(null, null, types.Length);
        ed.Commit(types.Select((t, i) => (Operation)Ops.CreateBlock(t, id, keys[i], RichText.Plain(t), BlockCommands.PropsFor(t))).ToList());
        var db = ws.Databases.CreateDatabase(ed, id, ws.Blocks.KeyAtEnd(id), "Items", inline: true);
        ws.Databases.CreateRow(ed, db.DatabaseId, "One");
        return root;
    }

    private static List<string> Unnamed(AppSession s) => s.MainWindow
        .FindAllDescendants(cf => cf.ByControlType(ControlType.Button)
            .Or(cf.ByControlType(ControlType.CheckBox)).Or(cf.ByControlType(ControlType.ComboBox)).Or(cf.ByControlType(ControlType.MenuItem))
            .Or(cf.ByControlType(ControlType.Edit)).Or(cf.ByControlType(ControlType.Hyperlink)).Or(cf.ByControlType(ControlType.TabItem)))
        .Where(e => !e.Properties.IsOffscreen.ValueOrDefault && string.IsNullOrWhiteSpace(e.Properties.Name.ValueOrDefault) && string.IsNullOrWhiteSpace(e.Properties.HelpText.ValueOrDefault))
        .Select(e => $"{e.Properties.ControlType.ValueOrDefault} id='{e.Properties.AutomationId.ValueOrDefault}' class='{e.Properties.ClassName.ValueOrDefault}'")
        .ToList();

    [Fact]
    public void MainScreens_HaveNoUnnamedControls()
    {
        var root = Seed();
        try
        {
            using var s = new AppSession(root);
            Assert.True(AppSession.WaitUntil(() => s.TreeHas("Showcase")));
            Assert.True(Unnamed(s).Count == 0, "welcome: " + string.Join("; ", Unnamed(s)));

            s.Tree().FindFirstDescendant(cf => cf.ByControlType(ControlType.TreeItem).And(cf.ByName("Showcase")))!.Click();
            Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox")?.AsTextBox().Text == "Showcase"));
            Assert.True(AppSession.WaitUntil(() => s.Find("DatabaseView") is not null || s.Find("DatabaseTitle") is not null, 10));
            Thread.Sleep(500);
            Assert.True(Unnamed(s).Count == 0, "page: " + string.Join("; ", Unnamed(s)));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
