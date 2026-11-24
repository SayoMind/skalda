using System.Collections.ObjectModel;
using Kerno.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kerno.Core.Editing;
using Kerno.Core.Model;

namespace Kerno.ViewModels;

public enum SidePanelKind { None, Comments, History }

public sealed record BreadcrumbItem(string PageId, string Title, string Icon, bool ShowSeparator);

/// <summary>An open page: header (icon, cover, title, layout options), breadcrumbs and a content preview.</summary>
public sealed partial class PageTabViewModel : ObservableObject
{
    public static readonly IReadOnlyList<string> Emojis =
    [
        "📄", "📝", "📓", "📔", "📚", "📌", "📎", "🗂️", "🗃️", "📅", "✅", "☑️", "⭐", "🌟", "💡", "🔥", "🚀", "🎯", "🏆", "🎉",
        "❤️", "💼", "🏠", "🌱", "🌍", "☀️", "🌙", "⚡", "🔒", "🔑", "🛠️", "⚙️", "🧪", "🧠", "💬", "📣", "🎨", "🎵", "📷", "🎬",
        "🍎", "☕", "🍕", "🐱", "🐶", "🦊", "🐢", "🌸", "🍀", "🌊", "✈️", "🚲", "🏃", "💪", "🧘", "📈", "💰", "🧾", "🗓️", "⏰",
        "👋", "🙂", "😎", "🤔", "👀", "👍", "🙏", "✨", "🧩", "🔖",
    ];

    public const int GradientCount = 8;

    private readonly MainViewModel _main;
    private bool _loading;

    internal PageTabViewModel(MainViewModel main, string pageId)
    {
        _main = main;
        PageId = pageId;
        Editor = new BlockEditor.PageEditorViewModel(main, pageId);
        Refresh();
    }

    public string PageId { get; }

    /// <summary>Comment threads of this page (created on first use).</summary>
    public Collaboration.PageCommentsViewModel Comments => Editor.Comments;

    /// <summary>The change feed of this page (created on first use).</summary>
    public Collaboration.PageHistoryViewModel History => _history ??= new Collaboration.PageHistoryViewModel(_main, PageId);
    private Collaboration.PageHistoryViewModel? _history;

    /// <summary>Which panel sits to the right of the page: none, comments or history.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCommentsOpen), nameof(IsHistoryOpen), nameof(IsSidePanelOpen))]
    public partial SidePanelKind SidePanel { get; set; }

    public bool IsCommentsOpen => SidePanel == SidePanelKind.Comments;
    public bool IsHistoryOpen => SidePanel == SidePanelKind.History;
    public bool IsSidePanelOpen => SidePanel != SidePanelKind.None;

    [RelayCommand]
    private void ToggleComments()
    {
        SidePanel = IsCommentsOpen ? SidePanelKind.None : SidePanelKind.Comments;
        if (IsCommentsOpen) Comments.Refresh();
    }

    [RelayCommand]
    private void ToggleHistory()
    {
        SidePanel = IsHistoryOpen ? SidePanelKind.None : SidePanelKind.History;
        if (IsHistoryOpen) History.Refresh();
    }

    [RelayCommand] private void CloseSidePanel() => SidePanel = SidePanelKind.None;

    /// <summary>The block editor of this page.</summary>
    public BlockEditor.PageEditorViewModel Editor { get; }

    /// <summary>Set by the view while the title box has focus; refreshes then keep the typed text.</summary>
    public bool IsEditingTitle { get; set; }
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = [];

    /// <summary>File path of an uploaded cover image (null for gradient/color covers).</summary>
    [ObservableProperty] public partial string? CoverImagePath { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayTitle))] public partial string Title { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon), nameof(HasIcon))] public partial string? Icon { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCover))] public partial string? Cover { get; set; }
    [ObservableProperty] public partial string Font { get; set; } = "sans";
    [ObservableProperty] public partial bool FullWidth { get; set; }
    [ObservableProperty] public partial bool SmallText { get; set; }
    [ObservableProperty] public partial bool Locked { get; set; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsDatabase { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string Placeholder { get; set; } = "";

    public string DisplayTitle => Title.Length == 0 ? L.T("common.untitled") : Title;
    public bool HasIcon => Icon is { Length: > 0 };
    public bool HasCover => Cover is { Length: > 0 };
    public string DisplayIcon => HasIcon && !Icon!.StartsWith("asset:", StringComparison.Ordinal) ? Icon! : IsDatabase ? "🗃️" : "📄";

    public MainViewModel Main => _main;

    private PageMeta Meta => _main.Workspace.Blocks.GetPageMeta(PageId) ?? PageMeta.Default;

    /// <summary>Re-translates what this tab shows (title fallback, breadcrumbs, placeholders) after a language switch.</summary>
    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(DisplayTitle));
        Refresh();
    }

    /// <summary>Reloads everything from the vault. Returns false when the page is gone (trashed/purged).</summary>
    public bool Refresh()
    {
        var ws = _main.Workspace;
        var block = ws.Blocks.Get(PageId);
        if (block is null) return false;
        _loading = true;
        try
        {
            var m = Meta;
            IsDatabase = block.Type == BlockTypes.Database;
            if (!IsEditingTitle) Title = m.Title; // never clobber text the user is typing
            Icon = m.Icon;
            Cover = m.Cover;
            Font = m.Font;
            FullWidth = m.FullWidth;
            SmallText = m.SmallText;
            Locked = m.Locked;
            IsFavorite = m.FavoriteKey is not null;

            Breadcrumbs.Clear();
            var path = ws.Blocks.GetPagePath(PageId);
            foreach (var b in path)
            {
                var bm = ws.Blocks.GetPageMeta(b.Id) ?? PageMeta.Default;
                Breadcrumbs.Add(new BreadcrumbItem(b.Id, bm.Title.Length == 0 ? L.T("common.untitled") : bm.Title,
                    bm.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : b.Type == BlockTypes.Database ? "🗃️" : "📄",
                    b.Id != path[^1].Id));
            }

            var coverAsset = ws.Assets.Resolve(m.Cover);
            CoverImagePath = coverAsset is null ? null : ws.Assets.GetPath(coverAsset);

            Editor.IsReadOnly = Locked;
            if (IsDatabase)
            {
                if (Database is null) Database = new Databases.DatabaseViewModel(_main, PageId); // queries once
                else if (Database.IsAffectedBy(_main.CurrentChange)) Database.Refresh();
                Database.IsReadOnly = Locked;
                Placeholder = "";
            }
            else
            {
                Editor.Refresh();
                Placeholder = "";
            }
            RefreshRowProperties();
            IsEmpty = Editor.IsEmpty;
            if (IsHistoryOpen) History.Refresh();
        }
        finally
        {
            _loading = false;
        }
        return true;
    }

    /// <summary>The database shown when this page is a database (null otherwise).</summary>
    [ObservableProperty] public partial Databases.DatabaseViewModel? Database { get; set; }

    /// <summary>The database this page is a row of (null otherwise).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRow))] public partial string? RowDatabaseId { get; set; }
    public bool IsRow => RowDatabaseId is not null;

    /// <summary>Property values of a row page (title excluded), shown under the title.</summary>
    public ObservableCollection<Databases.CellViewModel> RowProperties { get; } = [];

    public IDialogService Dialogs => _main.Dialogs;

    /// <summary>Edits row-page property values.</summary>
    public Databases.CellEditor CellEditor => _cellEditor ??= new Databases.CellEditor(_main);
    private Databases.CellEditor? _cellEditor;

    private void RefreshRowProperties()
    {
        var db = _main.Workspace.Databases;
        RowDatabaseId = db.GetDatabaseOfRow(PageId);
        RowProperties.Clear();
        if (RowDatabaseId is null) return;
        foreach (var p in db.GetProperties(RowDatabaseId).Where(p => p.Type != Kerno.Core.Databases.PropertyTypes.Title))
            RowProperties.Add(new Databases.CellViewModel(PageId, p, db.GetValue(PageId, p.Id)));
    }

    /// <summary>Adds a property to the row's database (from the row page).</summary>
    [RelayCommand]
    private void AddRowProperty()
    {
        if (RowDatabaseId is null) return;
        new Databases.DatabaseViewModel(_main, RowDatabaseId).AddProperty(Kerno.Core.Databases.PropertyTypes.Text);
    }

    /// <summary>Enter in the title moves the caret to the first block (creating one on an empty page).</summary>
    public void TitleEnter()
    {
        CommitTitle();
        if (!IsDatabase) Editor.FocusStart();
    }

    [RelayCommand]
    private async Task UploadCover()
    {
        var path = await _main.Dialogs.PickFileAsync(L.T("dialog.chooseCover"), BlockEditor.PageEditorViewModel.ImageExtensions);
        if (path is null) return;
        try
        {
            var asset = _main.Workspace.Assets.Import(path);
            SetMeta(m => m with { Cover = asset.Reference, CoverOffset = 0.5 }, "Change cover");
        }
        catch (IOException ex) { _main.ShowError(L.T("error.importImage", ex.Message)); }
    }

    private void SetMeta(Func<PageMeta, PageMeta> change, string label)
    {
        if (_loading) return;
        var before = Meta;
        var after = change(before);
        if (after == before) return;
        _main.Editor.Commit([new SetPageMeta(PageId, after)], label);
    }

    /// <summary>Commits the title typed in the title box (called on Enter / focus loss) as one undo step.</summary>
    [RelayCommand]
    public void CommitTitle()
    {
        var title = (Title ?? "").ReplaceLineEndings(" ").Trim();
        if (title != Title) Title = title;
        SetMeta(m => m with { Title = title }, "Rename page");
    }

    [RelayCommand] private void SetIcon(string emoji) => SetMeta(m => m with { Icon = emoji }, "Change icon");
    [RelayCommand] private void RandomIcon() => SetMeta(m => m with { Icon = Emojis[Random.Shared.Next(Emojis.Count)] }, "Change icon");
    [RelayCommand] private void RemoveIcon() => SetMeta(m => m with { Icon = null }, "Remove icon");

    [RelayCommand] private void AddCover() => SetMeta(m => m with { Cover = $"gradient:{Random.Shared.Next(GradientCount)}", CoverOffset = 0.5 }, "Add cover");
    [RelayCommand]
    private void NextCover() => SetMeta(m =>
    {
        var n = m.Cover is { } c && c.StartsWith("gradient:", StringComparison.Ordinal) && int.TryParse(c[9..], out var i) ? i : -1;
        return m with { Cover = $"gradient:{(n + 1) % GradientCount}" };
    }, "Change cover");
    [RelayCommand] private void RemoveCover() => SetMeta(m => m with { Cover = null }, "Remove cover");

    [RelayCommand] private void ToggleFullWidth() => SetMeta(m => m with { FullWidth = !m.FullWidth }, "Full width");
    [RelayCommand] private void ToggleSmallText() => SetMeta(m => m with { SmallText = !m.SmallText }, "Small text");
    [RelayCommand] private void ToggleLock() => SetMeta(m => m with { Locked = !m.Locked }, "Lock page");
    [RelayCommand]
    private void SetFont(string font)
    {
        if (font is "sans" or "serif" or "mono") SetMeta(m => m with { Font = font }, "Change font");
    }

    /// <summary>Exports this page (with subpages) or database; <paramref name="format"/> is a <see cref="MainViewModel.ExportFormats"/> id.</summary>
    [RelayCommand] private Task Export(string format) => _main.ExportPageAsync(PageId, format);

    [RelayCommand] private void ToggleFavorite() => _main.ToggleFavorite(PageId);
    [RelayCommand] private void Delete() => _main.DeletePage(PageId);
    [RelayCommand] private void OpenBreadcrumb(string pageId) => _main.OpenPage(pageId);
    [RelayCommand] private void AddSubpage() => _main.CreatePage(PageId);
}
