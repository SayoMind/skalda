using Skalda.Core.Content;
using Skalda.Core.Databases;
using Skalda.Core.Model;
using Skalda.ViewModels.BlockEditor;

namespace Skalda.ViewModels.Tests;

/// <summary>Creating databases, templates and example pages from the interface, and choosing covers.</summary>
public class ContentFlowTests
{
    [Theory]
    [InlineData(ViewTypes.Table)]
    [InlineData(ViewTypes.Board)]
    [InlineData(ViewTypes.Calendar)]
    [InlineData(ViewTypes.Gallery)]
    [InlineData(ViewTypes.List)]
    [InlineData(ViewTypes.Timeline)]
    public void NewDatabase_FromTheSidebarMenu_OpensItInThatView(string type)
    {
        using var h = new Harness();
        h.Main.NewDatabaseCommand.Execute(type);
        var tab = h.Main.SelectedTab!;
        Assert.True(tab.IsDatabase);
        Assert.Equal(type, tab.Database!.SelectedView!.Type);
        Assert.Contains(h.Main.Sidebar.Pages, n => n.Id == tab.PageId);
    }

    [Fact]
    public void Database_ViewsCanBeAdded_AndSwitched()
    {
        using var h = new Harness();
        h.Main.NewDatabaseCommand.Execute(ViewTypes.Table);
        var db = h.Main.SelectedTab!.Database!;
        db.AddView(ViewTypes.Board);
        db.AddView(ViewTypes.Calendar);
        Assert.Equal(3, db.Views.Count);
        Assert.Equal(ViewTypes.Calendar, db.SelectedView!.Type);
        db.SelectedView = db.Views[0];
        Assert.Equal(ViewTypes.Table, db.SelectedView!.Type);
    }

    [Fact]
    public async Task Template_FromTheGallery_IsCreatedAndOpened()
    {
        using var h = new Harness();
        h.Dialogs.TemplateResult = StarterTemplates.Meeting;
        await h.Main.NewFromTemplateCommand.ExecuteAsync(null);
        var tab = h.Main.SelectedTab!;
        Assert.StartsWith("Meeting notes", tab.Title);
        Assert.Contains(h.Main.Workspace.Blocks.GetPageContent(tab.PageId), b => b.Type == BlockTypes.Todo);

        h.Dialogs.TemplateResult = null; // cancelled: nothing happens
        var count = h.Main.Workspace.Blocks.GetChildren(null).Count;
        await h.Main.NewFromTemplateCommand.ExecuteAsync(null);
        Assert.Equal(count, h.Main.Workspace.Blocks.GetChildren(null).Count);
    }

    [Fact]
    public void EmptyPage_OffersQuickStart_AndBecomesADatabase()
    {
        using var h = new Harness();
        h.Main.NewPageCommand.Execute(null);
        var tab = h.Main.SelectedTab!;
        Assert.True(tab.IsEmptyPage);

        tab.MakeDatabaseCommand.Execute(ViewTypes.Board);
        Assert.True(tab.IsDatabase);
        Assert.False(tab.IsEmptyPage);
        Assert.Equal(ViewTypes.Board, tab.Database!.SelectedView!.Type);

        h.Main.UndoCommand.Execute(null);
        Assert.False(tab.IsDatabase);
    }

    [Fact]
    public async Task EmptyPage_Template_TakesItsPlace()
    {
        using var h = new Harness();
        h.Main.NewPageCommand.Execute(null);
        var empty = h.Main.SelectedTab!;
        h.Dialogs.TemplateResult = StarterTemplates.Habits;
        await empty.UseTemplateCommand.ExecuteAsync(null);
        Assert.Null(h.Main.Workspace.Blocks.Get(empty.PageId)); // the untitled empty page went to the trash
        Assert.Equal("To-dos & habits", h.Main.SelectedTab!.Title);
    }

    [Fact]
    public void SlashMenu_OffersEveryInlineDatabaseView()
    {
        using var h = new Harness();
        var page = h.Main.SelectedTab!;
        var editor = page.Editor;
        var first = editor.Blocks[0];
        foreach (var id in new[] { BlockCatalog.DatabaseBoard, BlockCatalog.DatabaseCalendar, BlockCatalog.DatabaseTimeline })
            Assert.NotNull(BlockCatalog.Find(id));
        editor.ApplyKind(first, BlockCatalog.DatabaseCalendar);
        var db = h.Main.Workspace.Blocks.GetPageContent(page.PageId).Single(b => b.Type == BlockTypes.Database);
        Assert.Equal(ViewTypes.Calendar, h.Main.Workspace.Databases.GetViews(db.Id).Single().Type);
    }

    [Fact]
    public void ExamplePages_FromSettings_AreAddedAndOpened()
    {
        using var h = new Harness();
        h.Main.Settings.AddExamplePagesCommand.Execute(null);
        Assert.Equal("Welcome to Skalda", h.Main.SelectedTab!.Title);
        Assert.Contains(h.Main.Sidebar.Pages, n => n.DisplayTitle == "Skalda examples");
        Assert.Equal("The example pages were added to the sidebar.", h.Main.Settings.DemoNotice);
    }

    [Fact]
    public void NewVault_GetsTheExamples_OnlyWhenAsked()
    {
        var root = Path.Combine(Path.GetTempPath(), "skalda-vm-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new AppSettings();
            using (var ws = VaultLauncher.Open(Path.Combine(root, "a"), settings, seedDemo: true))
                Assert.Contains(ws.Blocks.GetPageTree(), p => p.Title == "Skalda examples");
            using (var ws = VaultLauncher.Open(Path.Combine(root, "b"), settings, seedDemo: false))
                Assert.DoesNotContain(ws.Blocks.GetPageTree(), p => p.Title == "Skalda examples");
            Assert.True(LaunchOptions.Parse(["--no-demo"]).NoDemo);
            Assert.False(LaunchOptions.Parse([]).NoDemo);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void Cover_IsChosenFromThePicker_AndRepositionedWithOneUndoStep()
    {
        using var h = new Harness();
        var tab = h.Main.SelectedTab!;
        tab.SetCoverCommand.Execute("pattern:waves");
        Assert.Equal("pattern:waves", tab.Cover);
        tab.SetCoverCommand.Execute("color:#0B6E99");
        Assert.Equal("color:#0B6E99", tab.Cover);
        tab.SetCoverCommand.Execute($"gradient:{PageTabViewModel.GradientCount - 1}");
        Assert.Equal("gradient:15", tab.Cover);

        tab.SetCoverOffset(0.1, commit: false); // dragging: preview only
        Assert.Equal(0.1, tab.CoverOffset);
        Assert.Equal(0.5, h.Main.Workspace.Blocks.GetPageMeta(tab.PageId)!.CoverOffset);
        tab.SetCoverOffset(0.2, commit: true);
        Assert.Equal(0.2, h.Main.Workspace.Blocks.GetPageMeta(tab.PageId)!.CoverOffset);
        h.Main.UndoCommand.Execute(null);
        Assert.Equal(0.5, h.Main.Workspace.Blocks.GetPageMeta(tab.PageId)!.CoverOffset);
        Assert.Equal(16, PageTabViewModel.CoverColors.Count);
        Assert.Equal(6, PageTabViewModel.CoverPatterns.Count);
    }
}
