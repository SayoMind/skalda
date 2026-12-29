using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Skalda.Core.Localization;
using Skalda.Core.Revisions;

namespace Skalda.ViewModels.Collaboration;

public sealed record AuthorFilterItem(string? Id, string Label);

/// <summary>A line of the history feed.</summary>
public sealed record RevisionItem(RevisionEntry Entry, string ActionText, string AuthorText, string TimeText, SignatureStatus Signature, string Preview)
{
    public string SignatureText => Signature switch
    {
        SignatureStatus.Valid => L.T("his.sigValid"),
        SignatureStatus.Invalid => L.T("his.sigInvalid"),
        _ => L.T("his.sigNone"),
    };
}

/// <summary>The change feed of one page with filters, the diff of the selected entry and the restore commands.</summary>
public sealed partial class PageHistoryViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly string _pageId;
    private bool _loading;

    private readonly Func<bool> _isReadOnly;

    internal PageHistoryViewModel(MainViewModel main, string pageId, Func<bool> isReadOnly)
    {
        _isReadOnly = isReadOnly;
        _main = main;
        _pageId = pageId;
        SelectedAuthor = AllAuthors;
    }

    private static AuthorFilterItem AllAuthors => new(null, L.T("his.allAuthors"));

    public ObservableCollection<RevisionItem> Items { get; } = [];
    public ObservableCollection<AuthorFilterItem> Authors { get; } = [];

    [ObservableProperty] public partial AuthorFilterItem SelectedAuthor { get; set; }
    [ObservableProperty] public partial DateTimeOffset? FromDate { get; set; }
    [ObservableProperty] public partial DateTimeOffset? ToDate { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanRestoreBlock))] public partial RevisionItem? Selected { get; set; }
    [ObservableProperty] public partial string? Notice { get; set; }

    /// <summary>The diff of the selected entry: red = removed, green = added, plain = unchanged.</summary>
    public ObservableCollection<DiffSegment> Diff { get; } = [];

    public bool HasSelection => Selected is not null;
    public bool CanRestoreBlock => !_isReadOnly() && Selected?.Entry is { BlockId: not null, ActionType: not RevisionAction.Commented };
    public bool HasItems => Items.Count > 0;
    public event EventHandler? Reloaded;

    partial void OnSelectedAuthorChanged(AuthorFilterItem value) { if (!_loading) Refresh(); }
    partial void OnFromDateChanged(DateTimeOffset? value) { if (!_loading) Refresh(); }
    partial void OnToDateChanged(DateTimeOffset? value) { if (!_loading) Refresh(); }
    partial void OnSelectedChanged(RevisionItem? value) => BuildDiff(value?.Entry);

    public void ClearDates()
    {
        _loading = true;
        FromDate = null;
        ToDate = null;
        _loading = false;
        Refresh();
    }

    public void Refresh()
    {
        _loading = true;
        try
        {
            var rev = _main.Workspace.Revisions;
            var keepAuthor = SelectedAuthor.Id;
            Authors.Clear();
            Authors.Add(AllAuthors);
            foreach (var (id, name, domain) in rev.Authors(_pageId))
                Authors.Add(new AuthorFilterItem(id, domain is null ? name : $"{name} ({domain})"));
            SelectedAuthor = Authors.FirstOrDefault(a => a.Id == keepAuthor) ?? Authors[0];

            var to = ToDate is { } t ? new DateTimeOffset(t.LocalDateTime.Date.AddDays(1).AddTicks(-1)) : (DateTimeOffset?)null;
            var from = FromDate is { } f ? new DateTimeOffset(f.LocalDateTime.Date) : (DateTimeOffset?)null;
            var selectedId = Selected?.Entry.RevisionId;
            Items.Clear();
            foreach (var e in rev.List(_pageId, new RevisionFilter(SelectedAuthor.Id, from, to)))
                Items.Add(ToItem(e));
            Selected = Items.FirstOrDefault(i => i.Entry.RevisionId == selectedId);
        }
        finally { _loading = false; }
        OnPropertyChanged(nameof(HasItems));
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    private RevisionItem ToItem(RevisionEntry e)
    {
        var action = e.ActionType switch
        {
            RevisionAction.Created => L.T("his.created"),
            RevisionAction.Updated => L.T("his.updated"),
            RevisionAction.Moved => L.T("his.moved"),
            RevisionAction.Deleted => L.T("his.deleted"),
            RevisionAction.PropertyChanged => L.T("his.property"),
            _ => L.T("his.commented"),
        };
        var author = e.AuthorDomainAccount is null ? e.AuthorName : $"{e.AuthorName} ({e.AuthorDomainAccount})";
        var when = L.Service.FormatDate(e.TimestampUtc.LocalDateTime, DateStyle.MediumDateTime);
        var preview = Trim(e.ActionType == RevisionAction.Deleted ? e.PreviousText : e.NewText);
        return new RevisionItem(e, action, author, when, RevisionService.Verify(e), preview);
    }

    private static string Trim(string s)
    {
        s = s.ReplaceLineEndings(" ");
        return s.Length > 80 ? s[..80] + "…" : s;
    }

    private void BuildDiff(RevisionEntry? e)
    {
        Diff.Clear();
        if (e is null) return;
        IEnumerable<DiffSegment> segments = e.ActionType switch
        {
            RevisionAction.Created => TextDiff.Compute("", e.NewText),
            RevisionAction.Deleted => TextDiff.Compute(e.PreviousText, ""),
            RevisionAction.Updated or RevisionAction.Moved => TextDiff.Compute(e.PreviousText, e.NewText),
            RevisionAction.Commented => TextDiff.Compute("", CommentText(e.NewContentJson)),
            _ => TextDiff.Compute(Describe(e.PreviousContentJson), Describe(e.NewContentJson)),
        };
        foreach (var s in segments) Diff.Add(s);
    }

    private static string CommentText(string? json)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(json ?? "{}")?["comment"]?["text"]?.GetValue<string>() ?? ""; }
        catch (System.Text.Json.JsonException) { return ""; }
    }

    /// <summary>Property changes are shown as their JSON, so a changed title or value shows up as a red/green word.</summary>
    private static string Describe(string? json) => json ?? "";

    /// <summary>Restores the block of the selected entry to the state right after it (for a deletion: before it).</summary>
    public void RestoreSelectedBlock()
    {
        if (Selected is null) return;
        Run(() => _main.Workspace.Revisions.RestoreBlockVersion(_main.Editor, Selected.Entry.RevisionId) ? 1 : 0);
    }

    /// <summary>Rolls the whole page back to its state right after the selected entry. Asks first.</summary>
    public async Task RestorePageAsync()
    {
        if (_isReadOnly()) return;
        if (Selected is not { } item) return;
        var when = item.TimeText;
        if (!await _main.Dialogs.ConfirmAsync(L.T("his.restorePage"), L.T("his.restoreConfirm", when), L.T("common.restore"))) return;
        Run(() => _main.Workspace.Revisions.RestorePageVersion(_main.Editor, _pageId, item.Entry.RevisionId));
    }

    private void Run(Func<int> restore)
    {
        if (_isReadOnly()) return;
        try
        {
            var changed = restore();
            Notice = changed > 0 ? L.T("his.restored") : L.T("his.nothing");
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException)
        {
            _main.ShowError(L.T("error.undoRedo", ex.Message));
        }
        Refresh();
    }
}
