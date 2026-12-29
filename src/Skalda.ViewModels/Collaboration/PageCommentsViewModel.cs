using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Skalda.Core.Comments;
using Skalda.Core.Localization;

namespace Skalda.ViewModels.Collaboration;

/// <summary>The comment threads of one page: the side panel and the markers inside the editor.</summary>
public sealed partial class PageCommentsViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> Reactions = ["👍", "❤️", "😄", "🎉", "👀", "✅"];

    private readonly MainViewModel _main;
    private readonly string _pageId;

    private readonly Func<bool> _isReadOnly;

    internal PageCommentsViewModel(MainViewModel main, string pageId, Func<bool> isReadOnly)
    {
        _isReadOnly = isReadOnly;
        _main = main;
        _pageId = pageId;
        _main.Workspace.Comments.Changed += OnCommentsChanged;
        Refresh();
    }

    private void OnCommentsChanged(object? sender, string page)
    {
        if (page == _pageId) Refresh();
    }

    /// <summary>Stops listening to the workspace (the tab was closed): a closed tab must not be kept alive by the event.</summary>
    public void Detach() => _main.Workspace.Comments.Changed -= OnCommentsChanged;

    public CommentService Service => _main.Workspace.Comments;
    public MainViewModel Main => _main;
    public bool IsReadOnly => _isReadOnly();
    public string MyId => _main.Workspace.Author.Id;

    /// <summary>The threads to show (resolved ones only when <see cref="ShowResolved"/>).</summary>
    public ObservableCollection<BlockCommentThread> Threads { get; } = [];

    /// <summary>Every thread of the page, resolved or not (the editor marks fragments of open threads).</summary>
    public IReadOnlyList<BlockCommentThread> All { get; private set; } = [];

    [ObservableProperty] public partial bool ShowResolved { get; set; }
    [ObservableProperty] public partial int OpenCount { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }

    /// <summary>Raised after the data was reloaded (the panel and the blocks redraw).</summary>
    public event EventHandler? Reloaded;

    partial void OnShowResolvedChanged(bool value) => Refresh();

    public void Refresh()
    {
        All = Service.GetThreads(_pageId, includeResolved: true);
        OpenCount = All.Count(t => t.Status == ThreadStatus.Open);
        Threads.Clear();
        foreach (var t in All.Where(t => ShowResolved || t.Status == ThreadStatus.Open)) Threads.Add(t);
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Open threads on <paramref name="blockId"/>, in creation order.</summary>
    public IReadOnlyList<BlockCommentThread> OpenOn(string blockId) =>
        All.Where(t => t.BlockId == blockId && t.Status == ThreadStatus.Open).ToList();

    public int CountOn(string blockId) => All.Count(t => t.BlockId == blockId && t.Status == ThreadStatus.Open);

    // the actions return false and set Error instead of throwing, so the views stay simple

    public bool AddThread(string blockId, string text, int? start = null, int? end = null) =>
        Guard(() => Service.CreateThread(blockId, text, start, end));

    public bool Reply(string threadId, string text, string? parentId = null) => Guard(() => Service.Reply(threadId, text, parentId));
    public bool Edit(string commentId, string text) => Guard(() => Service.Edit(commentId, text));
    public bool Delete(string commentId) => Guard(() => Service.Delete(commentId));
    public bool SetResolved(string threadId, bool resolved) => Guard(() => Service.SetResolved(threadId, resolved));
    public bool React(string commentId, string emoji) => Guard(() => Service.ToggleReaction(commentId, emoji));

    public string Format(DateTimeOffset utc) => L.Service.FormatDate(utc.LocalDateTime, DateStyle.MediumDateTime);

    private bool Guard(Action action)
    {
        if (_isReadOnly()) return false;
        Error = null;
        try { action(); return true; }
        catch (CommentException ex) { Error = ex.Message; return false; }
    }

    private bool Guard<T>(Func<T> action) => Guard(() => { action(); });
}
