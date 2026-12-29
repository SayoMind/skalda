using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.ViewModels;

public enum DropPosition { Before, Inside, After }

/// <summary>A page or database in the sidebar tree (or the favorites list).</summary>
public sealed partial class PageNodeViewModel : ObservableObject
{
    private readonly SidebarViewModel _sidebar;

    internal PageNodeViewModel(SidebarViewModel sidebar, string id) { _sidebar = sidebar; Id = id; }

    public string Id { get; }
    public ObservableCollection<PageNodeViewModel> Children { get; } = [];
    internal ObservableCollection<PageNodeViewModel>? Owner { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayTitle))] public partial string Title { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon)), NotifyPropertyChangedFor(nameof(HasEmojiIcon))] public partial string? Icon { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon)), NotifyPropertyChangedFor(nameof(FallbackIconName))] public partial bool IsDatabase { get; set; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsExpanded { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }
    [ObservableProperty] public partial int Depth { get; set; }
    [ObservableProperty] public partial bool HasActiveDescendant { get; set; }
    /// <summary>
    /// True when the page has an explicit non-asset emoji icon; false when falling back to a vector document/database icon.
    /// </summary>
    public bool HasEmojiIcon => Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal);
    /// <summary>Vector fallback icon name for the collapsed emoji rail when no custom emoji is set.</summary>
    public string FallbackIconName => IsDatabase ? "table" : "page";
    /// <summary>
    /// Where this row sits on the shared backdrop of an expanded top-level branch: the parent and all its visible descendants
    /// share one rounded plate (top row, middle rows, last row). <see cref="TreeGroupPosition.None"/> outside a group.
    /// </summary>
    [ObservableProperty] public partial TreeGroupPosition GroupPosition { get; set; }

    public string DisplayTitle => Title.Length == 0 ? L.T("common.untitled") : Title;
    public string DisplayIcon => Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : IsDatabase ? "🗃️" : "📄";

    partial void OnIsExpandedChanged(bool value)
    {
        _sidebar.SetExpanded(Id, value);
        _sidebar.UpdateGroups();
    }

    [RelayCommand] private void Open() => _sidebar.Main.OpenPage(Id);
    [RelayCommand] private void AddSubpage() => _sidebar.Main.CreatePage(Id);
    [RelayCommand] private void ToggleFavorite() => _sidebar.Main.ToggleFavorite(Id);
    public MainViewModel Main => _sidebar.Main;

    [RelayCommand]
    private void DuplicatePage()
    {
        if (Main.IsRemoteReadOnly(Id)) return;
        Main.AutoSave.FlushNow("duplicate");
        var copy = Core.NotionCompat.SkaldaJson.Duplicate(Main.Workspace, Main.Editor, Id);
        Main.OpenPage(copy);
    }

    [RelayCommand] private Task Rename() => _sidebar.Main.RenamePageAsync(Id);
    [RelayCommand] private void Delete() => _sidebar.Main.DeletePage(Id);
    [RelayCommand] private void CopyLink() => _sidebar.Main.CopyPageLink(Id);
    /// <summary>Tree menu → "Share on LAN": shares this section over peer-to-peer LAN.</summary>
    [RelayCommand] private void ShareSection() => _sidebar.Main.RequestShareSection(Id);
    /// <summary>Tree menu → "Export to Markdown (.md)": this page only.</summary>
    [RelayCommand] private Task ExportMarkdown() => _sidebar.Main.ExportPageMarkdownAsync(Id);
    /// <summary>Tree menu → "Export section to Markdown": the page with all its subpages.</summary>
    [RelayCommand] private Task ExportSectionMarkdown() => _sidebar.Main.ExportSectionMarkdownAsync(Id);
    /// <summary>Tree menu → "Import Markdown here…": .md files become subpages of this page.</summary>
    [RelayCommand]
    private async Task ImportMarkdownHere()
    {
        var files = await _sidebar.Main.Dialogs.PickFilesAsync(Skalda.Core.Localization.L.T("md.pickFiles"), MainViewModel.MarkdownExtensions);
        if (files.Count > 0) _sidebar.Main.ImportMarkdown(files, Id);
    }
}

/// <summary>Favorites and the page tree. Rebuilt from the store after every change, reconciling in place.</summary>
public sealed partial class SidebarViewModel : ObservableObject
{
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PageNodeViewModel> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PageNodeViewModel> _favoriteNodes = new(StringComparer.Ordinal);
    private Dictionary<string, PageTreeEntry> _entries = new(StringComparer.Ordinal);
    private bool _refreshing;

    internal SidebarViewModel(MainViewModel main, IEnumerable<string> expanded)
    {
        Main = main;
        _expanded.UnionWith(expanded);
    }

    internal MainViewModel Main { get; }
    public ObservableCollection<PageNodeViewModel> Pages { get; } = [];
    public ObservableCollection<PageNodeViewModel> Favorites { get; } = [];
    /// <summary>Root pages plus the active descendant (if any) for the collapsed vertical emoji rail.</summary>
    public ObservableCollection<PageNodeViewModel> CompactRailPages { get; } = [];

    [ObservableProperty] public partial bool HasFavorites { get; set; }

    public IReadOnlyCollection<string> ExpandedIds => _expanded;

    public PageNodeViewModel? Find(string id) => _nodes.GetValueOrDefault(id);

    public bool IsDescendantOf(string childId, string ancestorId)
    {
        if (string.IsNullOrEmpty(childId) || string.IsNullOrEmpty(ancestorId) || childId == ancestorId) return false;
        for (var p = _entries.GetValueOrDefault(childId)?.ParentPageId; p is not null; p = _entries.GetValueOrDefault(p)?.ParentPageId)
        {
            if (p == ancestorId) return true;
        }
        return false;
    }

    internal void SetExpanded(string id, bool expanded)
    {
        if (_refreshing) return;
        if (expanded ? _expanded.Add(id) : _expanded.Remove(id)) Main.RequestSessionSave();
    }

    /// <summary>Expands every ancestor of <paramref name="id"/> so it is visible.</summary>
    public void Reveal(string id)
    {
        for (var p = _entries.GetValueOrDefault(id)?.ParentPageId; p is not null; p = _entries.GetValueOrDefault(p)?.ParentPageId)
            if (_nodes.TryGetValue(p, out var n)) n.IsExpanded = true;
            else _expanded.Add(p);
    }

    public void Refresh()
    {
        _refreshing = true;
        try
        {
            var entries = Main.Workspace.Blocks.GetPageTree()
                .Where(e => !Main.P2P.IsRemotePage(e.Id))
                .ToList();
            _entries = entries.ToDictionary(e => e.Id);
            var byParent = entries.ToLookup(e => e.ParentPageId is { } p && _entries.ContainsKey(p) ? p : "");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Reconcile(Pages, byParent[""].ToList(), byParent, seen, _nodes, recurse: true, depth: 0);
            foreach (var gone in _nodes.Keys.Where(k => !seen.Contains(k)).ToList()) _nodes.Remove(gone);
            _expanded.IntersectWith(_entries.Keys);

            var favorites = entries.Where(e => e.FavoriteKey is not null).OrderBy(e => e.FavoriteKey, StringComparer.Ordinal).ToList();
            var favSeen = new HashSet<string>(StringComparer.Ordinal);
            Reconcile(Favorites, favorites, null, favSeen, _favoriteNodes, recurse: false, depth: 0);
            foreach (var gone in _favoriteNodes.Keys.Where(k => !favSeen.Contains(k)).ToList()) _favoriteNodes.Remove(gone);
            HasFavorites = Favorites.Count > 0;
            UpdateActive();
        }
        finally
        {
            _refreshing = false;
        }
        UpdateGroups();
        SyncCompactRailPages();
    }

    /// <summary>
    /// Recomputes the shared backdrops of the tree: an expanded top-level page (or board) with children is the top of a group,
    /// its visible descendants (through expanded sub-pages, at any depth) are the middle, the last visible one the bottom.
    /// One plate per root branch: deeper levels never get boxes of their own.
    /// </summary>
    internal void UpdateGroups()
    {
        if (_refreshing) return;
        foreach (var root in Pages)
        {
            var visible = new List<PageNodeViewModel>();
            if (root.IsExpanded && root.Children.Count > 0) CollectVisible(root.Children, visible);
            if (visible.Count == 0) { SetGroup(root, TreeGroupPosition.None); continue; }
            root.GroupPosition = TreeGroupPosition.Top;
            for (var i = 0; i < visible.Count; i++)
                visible[i].GroupPosition = i == visible.Count - 1 ? TreeGroupPosition.Bottom : TreeGroupPosition.Middle;
            ClearHidden(root.Children);
        }
    }

    private static void CollectVisible(IEnumerable<PageNodeViewModel> nodes, List<PageNodeViewModel> into)
    {
        foreach (var n in nodes)
        {
            into.Add(n);
            if (n.IsExpanded) CollectVisible(n.Children, into);
        }
    }

    /// <summary>Children of collapsed sub-pages are not on screen: they leave the group.</summary>
    private static void ClearHidden(IEnumerable<PageNodeViewModel> nodes)
    {
        foreach (var n in nodes)
            if (!n.IsExpanded) foreach (var c in n.Children) SetGroup(c, TreeGroupPosition.None);
            else ClearHidden(n.Children);
    }

    private static void SetGroup(PageNodeViewModel node, TreeGroupPosition position)
    {
        node.GroupPosition = position;
        foreach (var c in node.Children) SetGroup(c, TreeGroupPosition.None);
    }

    private string? _lastActiveId;

    internal void UpdateActive()
    {
        var active = Main.SelectedTab?.PageId;
        if (string.Equals(_lastActiveId, active, StringComparison.Ordinal))
        {
            if (active is not null)
            {
                if (_nodes.TryGetValue(active, out var cur)) cur.IsActive = true;
                if (_favoriteNodes.TryGetValue(active, out var curFav)) curFav.IsActive = true;
            }
            return;
        }
        if (_lastActiveId is not null)
        {
            if (_nodes.TryGetValue(_lastActiveId, out var prev)) prev.IsActive = false;
            if (_favoriteNodes.TryGetValue(_lastActiveId, out var prevFav)) prevFav.IsActive = false;
        }
        if (active is not null)
        {
            if (_nodes.TryGetValue(active, out var next)) next.IsActive = true;
            if (_favoriteNodes.TryGetValue(active, out var nextFav)) nextFav.IsActive = true;
        }
        _lastActiveId = active;
        UpdateActiveDescendants(active);
        SyncCompactRailPages();
    }

    private void UpdateActiveDescendants(string? activeId)
    {
        var activeAncestors = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(activeId))
        {
            for (var p = _entries.GetValueOrDefault(activeId)?.ParentPageId; p is not null; p = _entries.GetValueOrDefault(p)?.ParentPageId)
                activeAncestors.Add(p);
        }
        foreach (var node in _nodes.Values)
            node.HasActiveDescendant = activeAncestors.Contains(node.Id);
    }

    internal void SyncCompactRailPages()
    {
        var desired = new List<PageNodeViewModel>(Pages.Count + 1);
        PageNodeViewModel? activeChild = _lastActiveId is not null && _nodes.TryGetValue(_lastActiveId, out var a) && a.Depth > 0 ? a : null;
        foreach (var root in Pages)
        {
            desired.Add(root);
            if (activeChild is not null && root.HasActiveDescendant)
                desired.Add(activeChild);
        }
        for (var i = 0; i < desired.Count; i++)
        {
            var node = desired[i];
            var cur = CompactRailPages.IndexOf(node);
            if (cur < 0) CompactRailPages.Insert(i, node);
            else if (cur != i) CompactRailPages.Move(cur, i);
        }
        while (CompactRailPages.Count > desired.Count)
            CompactRailPages.RemoveAt(CompactRailPages.Count - 1);
    }

    private void Reconcile(ObservableCollection<PageNodeViewModel> target, List<PageTreeEntry> source,
        ILookup<string, PageTreeEntry>? byParent, HashSet<string> seen, Dictionary<string, PageNodeViewModel> pool, bool recurse, int depth = 0)
    {
        for (var i = 0; i < source.Count; i++)
        {
            var e = source[i];
            seen.Add(e.Id);
            if (!pool.TryGetValue(e.Id, out var node)) pool[e.Id] = node = new PageNodeViewModel(this, e.Id);
            node.Title = e.Title;
            node.Icon = e.Icon;
            node.IsDatabase = e.IsDatabase;
            node.IsFavorite = e.FavoriteKey is not null;
            node.Depth = depth;

            // A node lives in exactly one collection: detach it from its old parent before re-attaching.
            if (node.Owner is { } owner && !ReferenceEquals(owner, target)) owner.Remove(node);
            node.Owner = target;

            var current = target.IndexOf(node);
            if (current < 0) target.Insert(i, node);
            else if (current != i) target.Move(current, i);

            if (recurse && byParent is not null)
            {
                var kids = e.IsDatabase ? [] : byParent[e.Id].ToList();
                Reconcile(node.Children, kids, byParent, seen, pool, recurse, depth + 1);
                node.IsExpanded = kids.Count > 0 && _expanded.Contains(e.Id);
            }
        }
        while (target.Count > source.Count)
        {
            target[^1].Owner = null;
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>
    /// Moves page <paramref name="dragId"/> before/after/inside <paramref name="targetId"/> as one undoable
    /// edit. Returns false (and changes nothing) for impossible moves, such as into its own subpage.
    /// </summary>
    public bool Move(string dragId, string targetId, DropPosition position)
    {
        if (Main.IsRemoteReadOnly(dragId) || Main.IsRemoteReadOnly(targetId)) return false;
        if (dragId == targetId) return false;
        var blocks = Main.Workspace.Blocks;
        var target = blocks.Get(targetId);
        if (target is null || blocks.Get(dragId) is null) return false;
        if (position == DropPosition.Inside && target.Type == BlockTypes.Database) return false;

        MoveBlock op;
        if (position == DropPosition.Inside)
        {
            op = new MoveBlock(dragId, targetId, blocks.KeyAtEnd(targetId));
        }
        else
        {
            // keys among the target's siblings, ignoring the dragged block itself
            var siblings = blocks.GetChildren(target.ParentId).Where(b => b.Id != dragId).ToList();
            var idx = siblings.FindIndex(b => b.Id == targetId);
            var lo = position == DropPosition.Before ? (idx > 0 ? siblings[idx - 1].SortKey : null) : target.SortKey;
            var hi = position == DropPosition.Before ? target.SortKey : (idx + 1 < siblings.Count ? siblings[idx + 1].SortKey : null);
            if (lo is not null && hi is not null && string.CompareOrdinal(lo, hi) >= 0) hi = null; // tie in legacy keys
            op = new MoveBlock(dragId, target.ParentId, FractionalIndex.Between(lo, hi));
        }

        try
        {
            Main.Editor.Commit([op], "Move page");
            if (position == DropPosition.Inside) { _expanded.Add(targetId); Refresh(); }
            return true;
        }
        catch (InvalidOperationException ex)
        {
            Main.ShowError(ex.Message);
            return false;
        }
    }
}

/// <summary>A row's place on the shared backdrop of an expanded sidebar branch.</summary>
public enum TreeGroupPosition { None, Top, Middle, Bottom }
