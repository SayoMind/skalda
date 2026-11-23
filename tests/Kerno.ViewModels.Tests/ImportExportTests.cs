using System.IO.Compression;
using System.Text;

namespace Kerno.ViewModels.Tests;

public class ImportExportTests
{
    private static string WriteNotionExport(string root)
    {
        var dir = Path.Combine(root, "notion");
        var home = "Home 1a2b3c4d5e6f708192a3b4c5d6e7f801";
        Directory.CreateDirectory(Path.Combine(dir, home));
        File.WriteAllText(Path.Combine(dir, home + ".md"), "# Home\n\nHello **world**\n\n[Tasks](Home%201a2b3c4d5e6f708192a3b4c5d6e7f801/Tasks%203a2b3c4d5e6f708192a3b4c5d6e7f803.csv)\n", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, home, "Tasks 3a2b3c4d5e6f708192a3b4c5d6e7f803.csv"), "Name,Status\nA,Done\nB,Not started\n", new UTF8Encoding(false));
        var zip = Path.Combine(root, "notion.zip");
        ZipFile.CreateFromDirectory(dir, zip);
        return zip;
    }

    [Fact]
    public async Task ImportCommand_ImportsNotionZip_OpensPage_ReportsSummary_AndIsUndoable()
    {
        using var h = new Harness();
        h.Dialogs.FileResult = WriteNotionExport(h.Root);
        await h.Main.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Home", h.Main.SelectedTab!.Title);
        Assert.Contains(h.Main.Sidebar.Pages, p => p.Title == "Home");
        Assert.True(h.Main.IsNoticeInfo);
        Assert.StartsWith("Imported 1 page(s), 1 database(s), 2 row(s)", h.Main.ErrorMessage);
        var db = h.Main.SelectedTab.Editor.Blocks.Single(b => b.IsInlineDatabase).Database!;
        Assert.Equal(["A", "B"], db.Rows.Select(r => r.Title));

        h.Main.UndoCommand.Execute(null);
        Assert.DoesNotContain(h.Main.Sidebar.Pages, p => p.Title == "Home");
    }

    [Fact]
    public void Import_BadFile_ShowsError()
    {
        using var h = new Harness();
        var bad = Path.Combine(h.Root, "bad.zip");
        Directory.CreateDirectory(h.Root);
        File.WriteAllText(bad, "not a zip");
        Assert.Null(h.Main.ImportFrom(bad));
        Assert.False(h.Main.IsNoticeInfo);
        Assert.StartsWith("Import failed", h.Main.ErrorMessage);
    }

    [Theory]
    [InlineData("markdown", ".zip")]
    [InlineData("html", ".zip")]
    [InlineData("kerno", ".zip")]
    [InlineData("notion-api", ".json")]
    public async Task Export_EveryFormat_ThenImportBack(string format, string ext)
    {
        using var h = new Harness();
        var welcome = h.Main.Sidebar.Pages[0].Id; // "Getting started" with a subpage
        var target = Path.Combine(h.Root, "out" + ext);
        h.Dialogs.SaveResult = target;
        h.Main.OpenPage(welcome);
        await h.Main.SelectedTab!.ExportCommand.ExecuteAsync(format);
        Assert.True(File.Exists(target));
        Assert.StartsWith("Exported to", h.Main.ErrorMessage);

        var result = h.Main.ImportFrom(target);
        Assert.NotNull(result);
        Assert.Equal(2, h.Main.Sidebar.Pages.Count(p => p.Title == "Getting started"));
        Assert.Contains(h.Main.SelectedTab!.Editor.Blocks, b => b.Text.StartsWith("Welcome to Kerno", StringComparison.Ordinal));
    }

    [Fact]
    public void LaunchOptions_ParseImport()
    {
        var o = LaunchOptions.Parse(["--vault", "v", "--import", "C:\\x.zip"]);
        Assert.Equal("C:\\x.zip", o.ImportPath);
    }
}
