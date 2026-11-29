using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.ViewModels.BlockEditor;

namespace Skalda.ViewModels.Tests;

/// <summary>
/// Links between pages as the editor uses them: [[ / @ mentions, link-to-page blocks, skalda://page links (copy and paste), opening
/// a link in this tab or a new one, titles and icons that follow the target, and the Backlinks list of the target.
/// </summary>
public class PageLinksTests
{
    private sealed class Ctx : IDisposable
    {
        public Harness H { get; } = new();
        public MainViewModel Main => H.Main;
        public PageEditorViewModel E => Main.SelectedTab!.Editor;
        public List<BlockFocusRequest> Focus { get; } = [];
        public string Source { get; }
        public string Target { get; }

        public Ctx()
        {
            Target = Main.CreatePage();
            Rename(Target, "Roadmap", "🚀");
            Source = Main.CreatePage();
            Rename(Source, "Notes", null);
            Main.OpenPage(Source);
        }

        public void Rename(string pageId, string title, string? icon)
        {
            var meta = Main.Workspace.Blocks.GetPageMeta(pageId)!;
            Main.Editor.Commit([new SetPageMeta(pageId, meta with { Title = title, Icon = icon })], "Rename");
        }

        public BlockViewModel First()
        {
            E.FocusRequested += (_, f) => Focus.Add(f);
            E.FocusEnd();
            return E.Find(Focus[^1].BlockId)!;
        }

        public void Type(BlockViewModel b, string text)
        {
            foreach (var ch in text)
            {
                var caret = b.Content.Length();
                E.TextChanged(b, b.Content.InsertText(caret, ch.ToString()), caret + 1);
                b = E.Find(b.Id) ?? b;
            }
        }

        public void Dispose() => H.Dispose();
    }

    [Fact]
    public void WikiLinkTrigger_ListsPagesOnly_AndInsertsALiveMention()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "see [[road");
        Assert.True(c.E.Mention.IsOpen);
        Assert.Equal("[[", c.E.Mention.Trigger);
        Assert.All(c.E.Mention.Items, i => Assert.False(i.Key.StartsWith("date:", StringComparison.Ordinal)));
        Assert.Equal(c.Target, c.E.Mention.Selected!.Key);
        c.E.AcceptPicker();

        var vm = c.E.Find(b.Id)!;
        Assert.Equal("see 🚀 Roadmap ", vm.Text); // the [[ and the query are replaced by the chip (icon + title)
        Assert.Equal(c.Target, vm.Content.Spans.Single(s => s.Mention is not null).Mention);
        Assert.Single(c.Main.Workspace.Search.GetBacklinks(c.Target));
    }

    [Fact]
    public void AtTrigger_StillOffersDates_AndATypedBracketClosesThePicker()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "@tod");
        Assert.Equal("@", c.E.Mention.Trigger);
        Assert.Equal("date:today", c.E.Mention.Selected!.Key);
        c.E.ClosePickers();
        c.Type(c.E.Find(b.Id)!, " [[x]");
        Assert.False(c.E.Mention.IsOpen);
    }

    [Fact]
    public void Mentions_FollowRenamesAndNewIcons()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "[[road");
        c.E.AcceptPicker();
        c.Rename(c.Target, "Plan 2027", "🗺️");
        var vm = c.E.Find(b.Id)!;
        Assert.Equal("🗺️ Plan 2027 ", vm.Text);
        Assert.True(vm.ContentVersion > 0); // the view reloads the chip
    }

    [Fact]
    public void LinkToPageBlock_IsInsertedFromTheSlashMenu_AndFollowsTheTarget()
    {
        using var c = new Ctx();
        Assert.Contains(BlockCatalog.Filter("link"), k => k.Id == BlockTypes.LinkToPage);
        var b = c.First();
        c.H.Dialogs.ChooseResult = c.Target;
        c.E.ApplyKind(b, BlockTypes.LinkToPage);
        var link = c.E.Blocks.Single(x => x.IsLinkToPage);
        Assert.Equal((c.Target, "Roadmap", "🚀"), (link.LinkTarget, link.LinkedTitle, link.LinkedIcon));
        Assert.True(link.IsLink);
        Assert.DoesNotContain(c.E.Blocks, x => x.Id == b.Id); // the empty line was replaced

        c.Rename(c.Target, "Roadmap v2", "🛰️");
        link = c.E.Blocks.Single(x => x.IsLinkToPage);
        Assert.Equal(("Roadmap v2", "🛰️"), (link.LinkedTitle, link.LinkedIcon));

        // the target moved to the trash: the block says so instead of pointing nowhere
        c.Main.Editor.Commit([new DeleteBlock(c.Target)], "Delete");
        Assert.Equal("Page not found", c.E.Blocks.Single(x => x.IsLinkToPage).LinkedTitle);
    }

    [Fact]
    public void Clicks_OpenTheTargetInThisTab_OrInANewTab()
    {
        using var c = new Ctx();
        c.Main.CloseTab(c.Main.Tabs.First(t => t.PageId == c.Target)); // the target is not open yet
        var tabs = c.Main.Tabs.Count;
        c.E.OpenPageLink(c.Target, newTab: false);
        Assert.Equal(c.Target, c.Main.SelectedTab!.PageId);
        Assert.Equal(tabs, c.Main.Tabs.Count);
        Assert.DoesNotContain(c.Main.Tabs, t => t.PageId == c.Source); // this tab now shows the target

        c.Main.SelectedTab!.Editor.OpenPageLink(c.Source, newTab: true);
        Assert.Equal(c.Source, c.Main.SelectedTab!.PageId);
        Assert.Equal(tabs + 1, c.Main.Tabs.Count);
        Assert.Contains(c.Main.Tabs, t => t.PageId == c.Target);

        // a target that already has a tab: that tab is selected (one tab per page)
        c.Main.SelectedTab!.Editor.OpenPageLink(c.Target, newTab: false);
        Assert.Equal(c.Target, c.Main.SelectedTab!.PageId);
        Assert.Equal(tabs + 1, c.Main.Tabs.Count);
    }

    [Fact]
    public void LinkToPageBlock_OpensItsTarget()
    {
        using var c = new Ctx();
        var b = c.First();
        c.H.Dialogs.ChooseResult = c.Target;
        c.E.ApplyKind(b, BlockTypes.LinkToPage);
        c.E.OpenLinked(c.E.Blocks.Single(x => x.IsLinkToPage), newTab: true);
        Assert.Equal(c.Target, c.Main.SelectedTab!.PageId);
        Assert.Contains(c.Main.Tabs, t => t.PageId == c.Source);
    }

    [Fact]
    public void CopiedPageLinks_PasteAsMentions()
    {
        using var c = new Ctx();
        c.Main.CopyPageLink(c.Target);
        Assert.Equal("skalda://page/" + c.Target, c.H.Dialogs.Clipboard);
        Assert.True(c.Main.IsNoticeInfo);

        var b = c.First();
        c.Type(b, "go ");
        c.E.Paste(c.E.Find(b.Id)!, 3, c.H.Dialogs.Clipboard!);
        var vm = c.E.Find(b.Id)!;
        Assert.Equal("go 🚀 Roadmap ", vm.Text);
        Assert.Single(c.Main.Workspace.Search.GetBacklinks(c.Target));

        // a link to a page that does not exist stays plain text
        c.E.Paste(vm, vm.Content.Length(), "skalda://page/doesnotexist");
        Assert.EndsWith("skalda://page/doesnotexist", c.E.Find(b.Id)!.Text);
    }

    [Fact]
    public void TheTreeAndThePageMenu_CopyTheLink()
    {
        using var c = new Ctx();
        var node = c.Main.Sidebar.Pages.First(p => p.Id == c.Target);
        node.CopyLinkCommand.Execute(null);
        Assert.Equal(PageLinks.ToUri(c.Target), c.H.Dialogs.Clipboard);
        c.Main.SelectedTab!.CopyLinkCommand.Execute(null);
        Assert.Equal(PageLinks.ToUri(c.Source), c.H.Dialogs.Clipboard);
    }

    [Fact]
    public void Backlinks_ListThePagesThatLinkHere()
    {
        using var c = new Ctx();
        var b = c.First();
        c.Type(b, "[[road");
        c.E.AcceptPicker();
        var other = c.Main.CreatePage();
        c.Rename(other, "Ideas", "💡");
        c.Main.OpenPage(other);
        c.H.Dialogs.ChooseResult = c.Target;
        c.Main.SelectedTab!.Editor.FocusEnd();
        var first = c.Main.SelectedTab!.Editor.Blocks[0];
        c.Main.SelectedTab!.Editor.ApplyKind(first, BlockTypes.LinkToPage);

        c.Main.OpenPage(c.Target);
        var tab = c.Main.SelectedTab!;
        Assert.True(tab.HasBacklinks);
        Assert.Equal(["Ideas", "Notes"], tab.Backlinks.Select(x => x.Title));
        Assert.Equal("💡", tab.Backlinks[0].Icon);
        Assert.Equal("Backlinks: 2", tab.BacklinksLabel);
        Assert.False(tab.BacklinksExpanded);
        tab.ToggleBacklinksCommand.Execute(null);
        Assert.True(tab.BacklinksExpanded);

        // the list follows edits: the mention is removed from "Notes"
        var notes = c.Main.Tabs.First(t => t.PageId == c.Source).Editor;
        var line = notes.Blocks.First(x => x.Content.Spans.Any(s => s.Mention is not null));
        notes.TextChanged(line, RichText.Plain("no link"), 7);
        notes.FlushPending();
        Assert.Equal(["Ideas"], tab.Backlinks.Select(x => x.Title));
    }

    [Fact]
    public void Breadcrumbs_ShowTheAncestorsOnly()
    {
        using var c = new Ctx();
        Assert.False(c.Main.SelectedTab!.HasBreadcrumbs); // a root page: its name is on the tab and in the title already
        var child = c.Main.CreatePage(c.Source);
        c.Main.OpenPage(child);
        var tab = c.Main.SelectedTab!;
        Assert.Equal(child, tab.PageId);
        var crumb = Assert.Single(tab.Breadcrumbs);
        Assert.Equal((c.Source, "Notes", false), (crumb.PageId, crumb.Title, crumb.ShowSeparator));
        var grandchild = c.Main.CreatePage(child);
        c.Main.OpenPage(grandchild);
        var deep = c.Main.SelectedTab!;
        Assert.Equal(2, deep.Breadcrumbs.Count);
        Assert.True(deep.Breadcrumbs[0].ShowSeparator);
        Assert.False(deep.Breadcrumbs[1].ShowSeparator);
    }

    [Fact]
    public void Headings_GetRoomAbove_UnlessTheyComeFirst()
    {
        using var c = new Ctx();
        var b = c.First();
        c.E.ApplyKind(b, BlockTypes.Heading1);
        c.Type(c.E.Find(b.Id)!, "Title");
        c.E.Enter(c.E.Find(b.Id)!, 5);
        c.Type(c.E.Find(c.Focus[^1].BlockId)!, "text");
        c.E.Enter(c.E.Find(c.Focus[^1].BlockId)!, 4);
        var h2 = c.E.Find(c.Focus[^1].BlockId)!;
        c.E.ApplyKind(h2, BlockTypes.Heading2);
        c.E.FlushPending();

        Assert.Equal(0, c.E.Blocks[0].HeadingGap); // the first block of the page
        Assert.Equal(0, c.E.Blocks[1].HeadingGap); // not a heading
        Assert.Equal(18, c.E.Blocks[2].HeadingGap);

        c.Main.SelectedTab!.SetHeadingSpacingCommand.Execute(HeadingSpacing.Compact);
        Assert.Equal(HeadingSpacing.Compact, c.Main.SelectedTab!.HeadingSpacing);
        Assert.Equal(8, c.E.Blocks[2].HeadingGap); // recomputed at once
        c.Main.SelectedTab!.SetHeadingSpacingCommand.Execute(HeadingSpacing.Spacious);
        Assert.Equal(24, c.E.Blocks[2].HeadingGap);
        Assert.Equal(HeadingSpacing.Spacious, c.Main.Workspace.Blocks.GetPageMeta(c.Source)!.HeadingSpacing);
    }
}
