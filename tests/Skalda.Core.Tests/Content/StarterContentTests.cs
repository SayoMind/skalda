using Skalda.Core.Content;
using Skalda.Core.Databases;
using Skalda.Core.Model;
using Skalda.Core.Theming;

namespace Skalda.Core.Tests.Content;

public class DatabaseKitTests
{
    [Theory]
    [InlineData(ViewTypes.Table)]
    [InlineData(ViewTypes.Board)]
    [InlineData(ViewTypes.Calendar)]
    [InlineData(ViewTypes.Gallery)]
    [InlineData(ViewTypes.List)]
    [InlineData(ViewTypes.Timeline)]
    public void Create_GivesTheRequestedFirstView_WithWhatItNeeds(string type)
    {
        using var t = new TestVault();
        var info = DatabaseKit.Create(t.Ws, t.Editor, null, t.Ws.Blocks.KeyAtEnd(null), "Tasks", type);
        var views = t.Ws.Databases.GetViews(info.DatabaseId);
        var view = Assert.Single(views);
        Assert.Equal(type, view.Type);
        var props = t.Ws.Databases.GetProperties(info.DatabaseId);
        if (type == ViewTypes.Board)
        {
            var status = Assert.Single(props, p => p.Type == PropertyTypes.Status);
            Assert.Equal(status.Id, view.Config.Group!.Property);
        }
        if (type is ViewTypes.Calendar or ViewTypes.Timeline) Assert.NotNull(view.Config.DateProperty);
        if (type == ViewTypes.Timeline) Assert.NotNull(view.Config.EndDateProperty);
        t.Ws.Databases.CreateRow(t.Editor, info.DatabaseId, "Row");
        Assert.Single(t.Ws.Databases.Query(view.Id).Rows);

        t.Editor.Undo(); // the row
        t.Editor.Undo(); // the whole database is one step
        Assert.Null(t.Ws.Blocks.Get(info.DatabaseId));
    }

    [Fact]
    public void Convert_TurnsAnEmptyPageIntoADatabase_KeepingItsIdAndTitle()
    {
        using var t = new TestVault();
        var page = t.Page("Reading list");
        t.Para(page, ""); // a new page often has one empty paragraph
        var info = DatabaseKit.Convert(t.Ws, t.Editor, page, ViewTypes.Board);

        Assert.Equal(page, info.DatabaseId);
        var block = t.Ws.Blocks.Get(page)!;
        Assert.Equal(BlockTypes.Database, block.Type);
        Assert.Equal("Reading list", t.Ws.Blocks.GetPageMeta(page)!.Title);
        Assert.Equal(ViewTypes.Board, t.Ws.Databases.GetViews(page).Single().Type);
        Assert.Empty(t.Ws.Blocks.GetChildren(page));

        t.Editor.Undo();
        Assert.Equal(BlockTypes.Page, t.Ws.Blocks.Get(page)!.Type);
        Assert.Empty(t.Ws.Databases.GetViews(page));
    }

    [Fact]
    public void Convert_RefusesPagesWithContent()
    {
        using var t = new TestVault();
        var page = t.Page("Notes");
        t.Para(page, "important");
        Assert.Throws<InvalidOperationException>(() => DatabaseKit.Convert(t.Ws, t.Editor, page, ViewTypes.Table));
        Assert.Equal(BlockTypes.Page, t.Ws.Blocks.Get(page)!.Type);
    }
}

public class StarterTemplateTests
{
    [Fact]
    public void Gallery_HasSixTemplates_WithNamesAndDescriptions()
    {
        Assert.Equal(6, StarterTemplates.All.Count);
        Assert.All(StarterTemplates.All, x =>
        {
            Assert.False(string.IsNullOrWhiteSpace(x.Name));
            Assert.NotEqual("tpl." + x.Id, x.Name);
            Assert.NotEqual("tpl." + x.Id + ".desc", x.Description);
        });
    }

    [Theory]
    [InlineData(StarterTemplates.Tasks)]
    [InlineData(StarterTemplates.ContentCalendar)]
    [InlineData(StarterTemplates.Wiki)]
    [InlineData(StarterTemplates.Meeting)]
    [InlineData(StarterTemplates.Projects)]
    [InlineData(StarterTemplates.Habits)]
    public void EveryTemplate_BuildsRealContent_InOneUndoStep(string id)
    {
        using var t = new TestVault();
        var root = StarterTemplates.Create(t.Ws, t.Editor, id);
        var block = t.Ws.Blocks.Get(root)!;
        Assert.Equal(StarterTemplates.All.Single(x => x.Id == id).Icon, t.Ws.Blocks.GetPageMeta(root)!.Icon);

        var databases = new List<string>();
        if (block.Type == BlockTypes.Database) databases.Add(root);
        databases.AddRange(t.Ws.Blocks.GetPageContent(root).Where(b => b.Type == BlockTypes.Database).Select(b => b.Id));
        if (block.Type == BlockTypes.Page) Assert.Contains(t.Ws.Blocks.GetPageContent(root), b => !b.IsPageLike);
        foreach (var db in databases)
            foreach (var view in t.Ws.Databases.GetViews(db))
            {
                var result = t.Ws.Databases.Query(view.Id);
                Assert.NotEmpty(result.Rows);
                Assert.All(result.Rows, r => Assert.All(r.Values.Values, v => Assert.IsNotType<ErrorValue>(v)));
            }

        t.Editor.Undo();
        Assert.Null(t.Ws.Blocks.Get(root));
    }

    [Fact]
    public void TaskTracker_HasAllSixViews_AFormula_AndAWorkingFilter()
    {
        using var t = new TestVault();
        var db = StarterTemplates.Create(t.Ws, t.Editor, StarterTemplates.Tasks);
        var views = t.Ws.Databases.GetViews(db);
        foreach (var type in ViewTypes.All) Assert.Contains(views, v => v.Type == type);

        var props = t.Ws.Databases.GetProperties(db);
        var formula = Assert.Single(props, p => p.Type == PropertyTypes.Formula);
        var priority = props.Single(p => p.Name == "Priority");
        var high = priority.Options[0].Id;

        var all = t.Ws.Databases.Query(views[0].Id).Rows;
        Assert.All(all, r => Assert.IsType<TextValue>(r[formula.Id]));

        var filtered = views.Single(v => v.Name == "High priority");
        var rows = t.Ws.Databases.Query(filtered.Id).Rows;
        Assert.NotEmpty(rows);
        Assert.True(rows.Count < all.Count);
        Assert.All(rows, r => Assert.Equal(high, t.Ws.Databases.GetValueJson(r.PageId, priority.Id)!.Trim('"')));
    }
}

public class DemoContentTests
{
    [Fact]
    public void Demo_CreatesTheExamplesSection_WithWelcomeTrackerAndMonthPlan()
    {
        using var t = new TestVault();
        var r = DemoContent.Create(t.Ws, t.Editor);

        var children = t.Ws.Blocks.GetChildren(r.SectionId).Where(b => b.IsPageLike).Select(b => b.Id).ToList();
        Assert.Equal([r.WelcomeId, r.TrackerId, r.CalendarPageId], children);

        var welcome = t.Ws.Blocks.GetPageContent(r.WelcomeId).Select(b => b.Type).ToHashSet();
        foreach (var type in new[] { BlockTypes.Heading2, BlockTypes.Callout, BlockTypes.Todo, BlockTypes.Toggle, BlockTypes.Code, BlockTypes.Quote, BlockTypes.ColumnList, BlockTypes.Column })
            Assert.Contains(type, welcome);
        var formatted = t.Ws.Blocks.GetChildren(r.WelcomeId).First(b => b.Type == BlockTypes.Paragraph).Content.Spans;
        Assert.Contains(formatted, s => s.EffectiveMarks.Bold);
        Assert.Contains(formatted, s => s.EffectiveMarks.Code);

        var views = t.Ws.Databases.GetViews(r.TrackerId);
        Assert.True(views.Count >= 7);
        var board = views.Single(v => v.Type == ViewTypes.Board);
        Assert.Equal(3, t.Ws.Databases.Query(board.Id).Groups!.Count(g => g.Rows.Count > 0));
        var calendar = views.Single(v => v.Type == ViewTypes.Calendar);
        Assert.Equal(8, t.Ws.Databases.Query(calendar.Id).Rows.Count);

        var linked = t.Ws.Blocks.GetPageContent(r.CalendarPageId).Single(b => b.Type == BlockTypes.LinkedView);
        var linkedView = t.Ws.Databases.GetViewsOwnedBy(linked.Id).Single();
        Assert.Equal(ViewTypes.Calendar, linkedView.Type);
        Assert.NotNull(linkedView.Config.DateProperty);
        Assert.Contains(t.Ws.Blocks.GetPageContent(r.CalendarPageId), b => b.Type == BlockTypes.Todo);

        // the whole section is one undo step
        t.Editor.Undo();
        Assert.Null(t.Ws.Blocks.Get(r.SectionId));
    }

    [Fact]
    public void Demo_RowsAreDatedInTheCurrentMonth()
    {
        using var t = new TestVault();
        var r = DemoContent.Create(t.Ws, t.Editor);
        var due = t.Ws.Databases.GetProperties(r.TrackerId).Single(p => p.Name == "Due");
        var now = t.Ws.Databases.ToLocalNow();
        foreach (var row in t.Ws.Databases.GetRows(r.TrackerId))
        {
            var json = t.Ws.Databases.GetValueJson(row.PageId, due.Id)!;
            Assert.Contains($"\"{now:yyyy-MM}-", json);
        }
    }
}

public class ConceptACoversTests
{
    [Fact]
    public void Exactly30Covers_In4Categories_OpaqueRichArtwork_AndReadableInBothThemes()
    {
        Assert.Equal(30, ConceptACovers.All.Count);
        Assert.Equal(30, ConceptACovers.All.Select(c => c.Slug).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(4, ConceptACovers.All.Select(c => c.Category).Distinct().Count());
        Assert.True(ConceptACovers.IsCoverId(ConceptACovers.DefaultWelcomeCoverId));

        foreach (var cover in ConceptACovers.All)
        {
            var px = ConceptACovers.Render(cover, 240, 96);
            Assert.Equal(240 * 96 * 4, px.Length);
            var colors = new HashSet<int>();
            for (var i = 0; i < px.Length; i += 4)
            {
                Assert.Equal(255, px[i + 3]);
                colors.Add(px[i] | px[i + 1] << 8 | px[i + 2] << 16);
            }
            Assert.True(colors.Count >= 8, $"{cover.Slug} should render rich layered artwork, got {colors.Count} colors");

            // Seamless tab spine continuity & >= 4.5:1 WCAG AA contrast in both Light and Dark themes
            var tone = CoverToneAnalyzer.ForValue(cover.Id);
            Assert.NotNull(tone);
            var band = ConceptACovers.SampleTabBand(cover);
            var activeStyle = AdaptiveContrastEngine.ComputeActiveNoScrimTabStyle(tone!.Value, band);
            Assert.True(Wcag.MinContrast(activeStyle.Text, band) >= Wcag.AaNormalText,
                $"{cover.Slug} active tab contrast {Wcag.MinContrast(activeStyle.Text, band):0.00} < 4.5");
            foreach (var dark in new[] { false, true })
            {
                var inactive = TabCoverStyles.Compute(tone.Value, TabCoverStyles.InactiveVeil, TabCoverStyles.VeilColor(dark));
                Assert.True(inactive.Contrast >= Wcag.AaNormalText,
                    $"{cover.Slug} inactive ({(dark ? "dark" : "light")}) contrast {inactive.Contrast:0.00} < 4.5");
            }
        }
    }

    [Fact]
    public void LegacyStockCoverIds_AreNotInNewCatalog_AndResolveGracefully()
    {
        Assert.False(ConceptACovers.IsCoverId("gradient:0"));
        Assert.False(ConceptACovers.IsCoverId("pattern:dots"));
        Assert.NotNull(ConceptACovers.ResolveOrFallback("gradient:0"));
        Assert.NotNull(ConceptACovers.ResolveOrFallback("pattern:dots"));
    }
}
