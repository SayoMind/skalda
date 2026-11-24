using System.Collections.ObjectModel;
using Kerno.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kerno.Core.Editing;
using Kerno.Core.Model;
using Kerno.Core.Ordering;

namespace Kerno.ViewModels;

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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon))] public partial string? Icon { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon))] public partial bool IsDatabase { get; set; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsExpanded { get; set; }
    [ObservableProperty] public partial bool IsActive { get; set; }

    public string DisplayTitle => Title.Length == 0 ? L.T("common.untitled") : Title;
    public string DisplayIcon => Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : IsDatabase ? "🗃️" : "📄";

    partial void OnIsExpandedChanged(bool value) => _sidebar.SetExpanded(Id, value);

    [RelayCommand] private void Open() => _sidebar.Main.OpenPage(Id);
    [RelayCommand] private void AddSubpage() => _sidebar.Main.CreatePage(Id);
    [RelayCommand] private void ToggleFavorite() => _sidebar.Main.ToggleFavorite(Id);
    [RelayCommand] private Task Rename() => _sidebar.Main.RenamePageAsync(Id);
    [RelayCommand] private void Delete() => _sidebar.Main.DeletePage(Id);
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

    [ObservableProperty] public partial bool HasFavorites { get; set; }

    public IReadOnlyCollection<string> ExpandedIds => _expanded;

    public PageNodeViewModel? Find(string id) => _nodes.GetValueOrDefault(id);

    internal void SetExpanded(string id, bool expanded)
    {
        if (_refreshing) return;
        if (expanded) _expanded.Add(id); else _expanded.Remove(id);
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
            var entries = Main.Workspace.Blocks.GetPageTree();
            _entries = entries.ToDictionary(e => e.Id);
            var byParent = entries.ToLookup(e => e.ParentPageId is { } p && _entries.ContainsKey(p) ? p : "");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Reconcile(Pages, byParent[""].ToList(), byParent, seen, _nodes, recurse: true);
            foreach (var gone in _nodes.Keys.Where(k => !seen.Contains(k)).ToList()) _nodes.Remove(gone);
            _expanded.IntersectWith(_entries.Keys);

            var favorites = entries.Where(e => e.FavoriteKey is not null).OrderBy(e => e.FavoriteKey, StringComparer.Ordinal).ToList();
            var favSeen = new HashSet<string>(StringComparer.Ordinal);
            Reconcile(Favorites, favorites, null, favSeen, _favoriteNodes, recurse: false);
            foreach (var gone in _favoriteNodes.Keys.Where(k => !favSeen.Contains(k)).ToList()) _favoriteNodes.Remove(gone);
            HasFavorites = Favorites.Count > 0;
            UpdateActive();
        }
        finally
        {
            _refreshing = false;
        }
    }

    internal void UpdateActive()
    {
        var active = Main.SelectedTab?.PageId;
        foreach (var n in _nodes.Values) n.IsActive = n.Id == active;
        foreach (var n in _favoriteNodes.Values) n.IsActive = n.Id == active;
    }

    private void Reconcile(ObservableCollection<PageNodeViewModel> target, List<PageTreeEntry> source,
        ILookup<string, PageTreeEntry>? byParent, HashSet<string> seen, Dictionary<string, PageNodeViewModel> pool, bool recurse)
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

            // A node lives in exactly one collection: detach it from its old parent before re-attaching.
            if (node.Owner is { } owner && !ReferenceEquals(owner, target)) owner.Remove(node);
            node.Owner = target;

            var current = target.IndexOf(node);
            if (current < 0) target.Insert(i, node);
            else if (current != i) target.Move(current, i);

            if (recurse && byParent is not null)
            {
                var kids = e.IsDatabase ? [] : byParent[e.Id].ToList();
                Reconcile(node.Children, kids, byParent, seen, pool, recurse);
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
