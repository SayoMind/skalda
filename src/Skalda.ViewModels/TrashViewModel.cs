using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.History;
using Skalda.Core.Model;

namespace Skalda.ViewModels;

public sealed record TrashItemViewModel(string Id, string Title, string Icon, string Location, string DeletedText);

/// <summary>The trash panel: filter, restore (undoable), delete forever and empty (both confirmed).</summary>
public sealed partial class TrashViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    internal TrashViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<TrashItemViewModel> Items { get; } = [];

    [ObservableProperty] public partial bool IsOpen { get; set; }
    [ObservableProperty] public partial string Filter { get; set; } = "";
    [ObservableProperty] public partial bool IsEmpty { get; set; } = true;

    partial void OnFilterChanged(string value) => Refresh();
    partial void OnIsOpenChanged(bool value) { if (value) Refresh(); }

    [RelayCommand] private void Open() => IsOpen = true;
    [RelayCommand] private void Close() => IsOpen = false;

    public void Refresh()
    {
        var now = _main.Workspace.Vault.Clock.NowMs;
        Items.Clear();
        foreach (var t in _main.Workspace.Trash.List(Filter))
        {
            var icon = t.Type switch { BlockTypes.Page => "📄", BlockTypes.Database => "🗃️", _ => "¶" };
            if (BlockTypes.IsPageLike(t.Type) && _main.Workspace.Blocks.GetPageMeta(t.Id)?.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal)) icon = i;
            var title = t.Title.Length == 0 ? (BlockTypes.IsPageLike(t.Type) ? L.T("common.untitled") : L.T("trash.emptyBlock")) : t.Title;
            var location = t.ParentPageId is null ? L.T("trash.workspace") : (t.ParentPageTitle.Length == 0 ? L.T("common.untitled") : t.ParentPageTitle);
            Items.Add(new TrashItemViewModel(t.Id, title, icon, location, Ago(now - t.DeletedAt)));
        }
        IsEmpty = Items.Count == 0;
        EmptyTrashCommand.NotifyCanExecuteChanged();
    }

    internal static string Ago(long ms)
    {
        var span = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        if (span.TotalMinutes < 1) return L.T("time.justNow");
        if (span.TotalHours < 1) return L.Plural("time.minutesAgo", (int)span.TotalMinutes);
        if (span.TotalDays < 1) return L.Plural("time.hoursAgo", (int)span.TotalHours);
        return span.TotalDays < 2 ? L.T("time.yesterday") : L.Plural("time.daysAgo", (int)span.TotalDays);
    }

    [RelayCommand]
    private void Restore(TrashItemViewModel item)
    {
        try
        {
            _main.Workspace.Trash.Restore(_main.Editor, item.Id);
            if (BlockTypes.IsPageLike(_main.Workspace.Blocks.Get(item.Id)?.Type ?? "")) _main.OpenPage(item.Id);
        }
        catch (InvalidOperationException ex)
        {
            _main.ShowError(ex.Message);
        }
        Refresh();
    }

    [RelayCommand]
    private async Task DeleteForever(TrashItemViewModel item)
    {
        if (!await _main.Dialogs.ConfirmAsync(L.T("trash.confirmItem.title"),
                L.T("trash.confirmItem.body", item.Title), L.T("trash.deleteForever")))
            return;
        _main.Workspace.Trash.Purge(item.Id);
        Refresh();
    }

    private bool CanEmptyTrash() => !IsEmpty;

    [RelayCommand(CanExecute = nameof(CanEmptyTrash))]
    private async Task EmptyTrash()
    {
        if (Items.Count == 0) return;
        if (!await _main.Dialogs.ConfirmAsync(L.T("trash.confirmEmpty.title"),
                L.Plural("trash.confirmEmpty.body", Items.Count), L.T("trash.emptyAction")))
            return;
        _main.Workspace.Trash.Empty();
        Refresh();
    }
}
