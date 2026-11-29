using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Model;
using Skalda.Core.Search;

namespace Skalda.ViewModels;

public sealed record SnippetRun(string Text, bool IsMatch);

public sealed record SearchResultViewModel(string PageId, string Title, string Icon, string Path, IReadOnlyList<SnippetRun> Snippet)
{
    public string SnippetText => string.Concat(Snippet.Select(r => r.Text));
    public bool HasSnippet => Snippet.Count > 0;
}

/// <summary>Quick search (Ctrl+P): full-text results as you type; recent pages when the box is empty.</summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    internal SearchViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<SearchResultViewModel> Results { get; } = [];

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial string Query { get; set; } = "";
    [ObservableProperty] public partial int SelectedIndex { get; set; } = -1;
    [ObservableProperty] public partial string Heading { get; set; } = L.T("search.recent");
    [ObservableProperty] public partial bool IncludeTrash { get; set; }
    [ObservableProperty] public partial bool HasNoResults { get; set; }

    partial void OnQueryChanged(string value) => Run();
    partial void OnIncludeTrashChanged(bool value) => Run();

    [RelayCommand]
    public void Open()
    {
        Query = "";
        IsOpen = true;
        Run();
    }

    [RelayCommand] public void Close() => IsOpen = false;

    public void Run()
    {
        Results.Clear();
        var ws = _main.Workspace;
        if (string.IsNullOrWhiteSpace(Query))
        {
            Heading = L.T("search.recent");
            foreach (var id in _main.RecentPages)
            {
                var b = ws.Blocks.Get(id);
                if (b is null) continue;
                var m = ws.Blocks.GetPageMeta(id) ?? PageMeta.Default;
                Results.Add(new SearchResultViewModel(id, Display(m.Title), IconOf(m.Icon, b.Type), PathOf(id), []));
            }
        }
        else
        {
            Heading = L.T("search.results");
            foreach (var hit in ws.Search.Search(Query, new SearchOptions(Limit: 30, IncludeTrash: IncludeTrash)))
            {
                var m = ws.Blocks.GetPageMeta(hit.PageId) ?? PageMeta.Default;
                var type = ws.Blocks.Get(hit.PageId, includeDeleted: true)?.Type ?? BlockTypes.Page;
                Results.Add(new SearchResultViewModel(hit.PageId, Display(hit.PageTitle), IconOf(m.Icon, type),
                    (hit.IsDeleted ? L.T("search.inTrash") + " · " : "") + PathOf(hit.PageId), hit.IsTitleMatch ? [] : SplitSnippet(hit.Snippet)));
            }
        }
        SelectedIndex = Results.Count > 0 ? 0 : -1;
        HasNoResults = Results.Count == 0 && !string.IsNullOrWhiteSpace(Query);
    }

    /// <summary>Opens the selected result (Enter).</summary>
    [RelayCommand]
    public void Accept()
    {
        if (SelectedIndex >= 0 && SelectedIndex < Results.Count) Choose(Results[SelectedIndex]);
    }

    [RelayCommand]
    public void Choose(SearchResultViewModel result)
    {
        IsOpen = false;
        if (_main.Workspace.Blocks.Get(result.PageId) is null)
        {
            _main.Trash.IsOpen = true; // a trashed page: show it in the trash
            return;
        }
        _main.OpenPage(result.PageId);
    }

    public void MoveSelection(int delta)
    {
        if (Results.Count == 0) return;
        SelectedIndex = Math.Clamp(SelectedIndex + delta, 0, Results.Count - 1);
    }

    private static string Display(string title) => title.Length == 0 ? L.T("common.untitled") : title;

    private static string IconOf(string? icon, string type) =>
        icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : type == BlockTypes.Database ? "🗃️" : "📄";

    private string PathOf(string pageId)
    {
        var path = _main.Workspace.Blocks.GetPagePath(pageId);
        return string.Join(" / ", path.Take(path.Count - 1).Select(b => Display(_main.Workspace.Blocks.GetTitle(b.Id))));
    }

    internal static IReadOnlyList<SnippetRun> SplitSnippet(string snippet)
    {
        var runs = new List<SnippetRun>();
        var match = false;
        foreach (var part in snippet.Split(SearchService.MatchStart[0], SearchService.MatchEnd[0]))
        {
            if (part.Length > 0) runs.Add(new SnippetRun(part, match));
            match = !match;
        }
        return runs;
    }
}
