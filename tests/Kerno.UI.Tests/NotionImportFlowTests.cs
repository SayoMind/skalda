using System.IO.Compression;
using System.Text;
using FlaUI.Core.AutomationElements;

namespace Kerno.UI.Tests;

[Collection("UI")]
public class NotionImportFlowTests
{
    [Fact]
    public void ImportOnLaunch_ShowsImportedPagesAndDatabase()
    {
        var root = Path.Combine(Path.GetTempPath(), "kerno-ui-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var dir = Path.Combine(root, "notion");
            var home = "Team wiki 1a2b3c4d5e6f708192a3b4c5d6e7f801";
            Directory.CreateDirectory(Path.Combine(dir, home));
            File.WriteAllText(Path.Combine(dir, home + ".md"),
                "# Team wiki\n\n## Onboarding\n\n- [ ] Read the handbook\n\n[Projects](Team%20wiki%201a2b3c4d5e6f708192a3b4c5d6e7f801/Projects%203a2b3c4d5e6f708192a3b4c5d6e7f803.csv)\n",
                new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, home, "Projects 3a2b3c4d5e6f708192a3b4c5d6e7f803.csv"), "Name,Status,Points\nKerno,In progress,8\nSite,Done,3\n", new UTF8Encoding(false));
            var zip = Path.Combine(root, "export.zip");
            ZipFile.CreateFromDirectory(dir, zip);

            using var s = new AppSession(root, extraArgs: ["--import", zip]);
            Assert.True(AppSession.WaitUntil(() => s.TreeHas("Team wiki"), 15), "the imported page is in the sidebar");
            Assert.True(AppSession.WaitUntil(() => s.Find("PageTitleBox")?.AsTextBox().Text == "Team wiki"), "the imported page opens");
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants().Any(e => (e.Properties.Name.ValueOrDefault ?? "").StartsWith("Imported 1 page(s), 1 database(s), 2 row(s)", StringComparison.Ordinal))),
                "the import summary is shown");
            Assert.True(AppSession.WaitUntil(() => s.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("RowTitleCell")).Length == 2), "the inline database shows its rows");
            Assert.NotNull(s.MainWindow.FindFirstDescendant(cf => cf.ByName("Status: In progress")));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
