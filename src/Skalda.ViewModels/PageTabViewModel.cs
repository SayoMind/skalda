using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core.Editing;
using Skalda.Core.Model;

namespace Skalda.ViewModels;

public enum SidePanelKind { None, Comments, History }

public sealed record BreadcrumbItem(string PageId, string Title, string Icon, bool ShowSeparator);

/// <summary>A page that links to the open page (shown in its Backlinks list).</summary>
public sealed record BacklinkItem(string PageId, string Title, string Icon);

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

    /// <summary>30 curated Concept A built-in cover presets ("cover:&lt;slug&gt;").</summary>
    public static IReadOnlyList<Skalda.Core.Theming.ConceptACoverDef> BuiltInCovers => Skalda.Core.Theming.ConceptACovers.All;

    private readonly MainViewModel _main;
    private bool _loading;

    internal PageTabViewModel(MainViewModel main, string pageId)
    {
        _main = main;
        PageId = pageId;
        Editor = new BlockEditor.PageEditorViewModel(main, pageId);
        Editor.BlocksRefreshed += (_, _) => HasInlineDatabase = Editor.Blocks.Any(b => b.IsInlineDatabase);
        Refresh();
        // auto-save: typing in the blocks and in the title is written 350 ms after a pause (2 s at the latest)
        _saveSources =
        [
            main.AutoSave.Register("editor:" + pageId, () => Editor.HasPending, Editor.FlushPending),
            main.AutoSave.Register("title:" + pageId, () => HasPendingTitleEdit && NormalizeTitle(Title) != Meta.Title, CommitTitleLive),
        ];
        Editor.PendingChanged += (_, _) => _main.AutoSave.MarkDirty();
        Editor.FocusedBlockChanged += (_, id) => ReportFocus(id);
        SyncRemoteStatus();
    }

    private readonly IDisposable[] _saveSources;

    /// <summary>True only while the user has typed uncommitted characters in the page title box.</summary>
    public bool HasPendingTitleEdit { get; private set; }

    /// <summary>True while <see cref="Refresh"/> is applying stored/remote state to the view model.</summary>
    public bool IsLoadingFromStore => _loading;

    private void OnTitleChanged(string value)
    {
        if (IsReadOnlyEffective || _loading || _detached || _main.IsDisposed || !_main.Workspace.IsOpen) return;
        var hasDiff = NormalizeTitle(value) != Meta.Title;
        HasPendingTitleEdit = hasDiff;
        if (hasDiff)
            _main.AutoSave.MarkDirty();
    }

    private static string NormalizeTitle(string? title) => (title ?? "").ReplaceLineEndings(" ").Trim();

    /// <summary>Writes the title being typed without touching the text box (no trimming under the caret, works on 1st, 2nd, N-th edit).</summary>
    public void CommitTitleLive()
    {
        lock (_main.Workspace.Vault.SyncRoot)
        {
            if (IsReadOnlyEffective || _loading || _detached || _main.IsDisposed || !_main.Workspace.IsOpen) return;
            HasPendingTitleEdit = false;
            var title = NormalizeTitle(Title);
            SetMeta(m => m with { Title = title }, "Rename page");
        }
    }

    public string PageId { get; }

    // ---- view state kept by the session (continue where you left off)

    /// <summary>The page's vertical scroll position (DIP), reported by the view while scrolling.</summary>
    public double ScrollOffset { get; private set; }
    /// <summary>The horizontal scroll position (wide tables).</summary>
    public double HorizontalOffset { get; private set; }
    /// <summary>The block the caret is in (null when no block has focus).</summary>
    public string? FocusBlockId { get; private set; }
    public int FocusCaret { get; private set; } = -1;

    /// <summary>
    /// A scroll position from the last session that the view applies once the page's content is laid out (then cleared), so lazy
    /// block loading cannot jump it back to the top.
    /// </summary>
    public double? PendingScroll { get; private set; }
    public double? PendingHorizontalScroll { get; private set; }
    /// <summary>The block to put the caret back into after a restore (consumed by the view).</summary>
    public string? PendingFocusBlockId { get; private set; }

    internal void RestoreViewState(double scroll, double horizontal, string? focusBlockId, int caret)
    {
        ScrollOffset = Math.Max(0, scroll);
        HorizontalOffset = Math.Max(0, horizontal);
        FocusBlockId = focusBlockId;
        FocusCaret = caret;
        PendingScroll = ScrollOffset > 0 ? ScrollOffset : null;
        PendingHorizontalScroll = HorizontalOffset > 0 ? HorizontalOffset : null;
        PendingFocusBlockId = focusBlockId is not null && _main.Workspace.Blocks.Get(focusBlockId) is not null ? focusBlockId : null;
    }

    /// <summary>The view applied (or gave up on) the restored scroll position.</summary>
    public void ScrollRestored()
    {
        PendingScroll = null;
        PendingHorizontalScroll = null;
    }

    /// <summary>The view put the caret back (or the block is gone).</summary>
    public void FocusRestored() => PendingFocusBlockId = null;

    /// <summary>The view reports scrolling (many times a second; the session writes once, 600 ms after the last one).</summary>
    public void ReportScroll(double vertical, double horizontal)
    {
        vertical = Math.Max(0, Math.Round(vertical, 1));
        horizontal = Math.Max(0, Math.Round(horizontal, 1));
        if (vertical == ScrollOffset && horizontal == HorizontalOffset) return;
        ScrollOffset = vertical;
        HorizontalOffset = horizontal;
        _main.RequestSessionSave();
    }

    /// <summary>The view reports the block that has the caret (null when focus left the blocks).</summary>
    public void ReportFocus(string? blockId, int caret = -1)
    {
        if (blockId == FocusBlockId && caret == FocusCaret) return;
        FocusBlockId = blockId;
        FocusCaret = caret;
        _main.RequestSessionSave();
    }


    private bool _detached;

    /// <summary>Called when the tab closes or profile switches: flushes while DB is open and drops subscriptions.</summary>
    public void Detach()
    {
        if (_detached) return;
        if (IsEditingTitle && !_main.IsDisposed && _main.Workspace.IsOpen)
        {
            IsEditingTitle = false;
            CommitTitle();
        }
        Editor.Detach();
        _detached = true;
        Editor.Comments.Detach();
        foreach (var s in _saveSources) s.Dispose();
    }

    /// <summary>Comment threads of this page (created on first use).</summary>
    public Collaboration.PageCommentsViewModel Comments => Editor.Comments;

    /// <summary>The change feed of this page (created on first use).</summary>
    public Collaboration.PageHistoryViewModel History => _history ??= new Collaboration.PageHistoryViewModel(_main, PageId, () => IsReadOnlyEffective);
    private Collaboration.PageHistoryViewModel? _history;

    /// <summary>Which panel sits to the right of the page: none, comments or history.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsCommentsOpen), nameof(IsHistoryOpen), nameof(IsSidePanelOpen))]
    public partial SidePanelKind SidePanel { get; set; }

    public bool IsCommentsOpen => SidePanel == SidePanelKind.Comments;
    public bool IsHistoryOpen => SidePanel == SidePanelKind.History;
    public bool IsSidePanelOpen => SidePanel != SidePanelKind.None;

    [ObservableProperty] public partial bool IsRemote { get; set; }
    [ObservableProperty] public partial string RemoteSectionId { get; set; } = "";
    [ObservableProperty] public partial string RemoteHostDisplay { get; set; } = "";
    [ObservableProperty] public partial string RemoteAccessLabel { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsReadOnlyEffective), nameof(IsEmptyPage))] public partial bool IsRemoteReadOnly { get; set; }
    [ObservableProperty] public partial string RemoteBannerText { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRemoteOnline), nameof(IsRemoteReconnecting), nameof(IsRemoteOffline))]
    public partial Skalda.Core.P2P.RemoteSectionStatus RemoteStatus { get; set; } = Skalda.Core.P2P.RemoteSectionStatus.Online;
    [ObservableProperty] public partial string RemoteStatusLabel { get; set; } = "";

    public bool IsRemoteOnline => RemoteStatus == Skalda.Core.P2P.RemoteSectionStatus.Online;
    public bool IsRemoteReconnecting => RemoteStatus == Skalda.Core.P2P.RemoteSectionStatus.Reconnecting;
    public bool IsRemoteOffline => RemoteStatus == Skalda.Core.P2P.RemoteSectionStatus.Offline;
    partial void OnIsRemoteReadOnlyChanged(bool value)
    {
        UpdatePermissions();
        _main.UndoCommand.NotifyCanExecuteChanged();
        _main.RedoCommand.NotifyCanExecuteChanged();
    }
    partial void OnLockedChanged(bool value) => UpdatePermissions();

    private void UpdatePermissions()
    {
        if (IsReadOnlyEffective) HasPendingTitleEdit = false;
        Editor.IsReadOnly = IsReadOnlyEffective;
        if (Database is not null) Database.IsReadOnly = IsReadOnlyEffective;
    }

    public bool IsReadOnlyEffective => Locked || IsRemoteReadOnly;

    public void SyncRemoteStatus()
    {
        var info = _main.P2P?.GetRemoteInfoForPage(PageId);
        if (info is { IsRemote: true } r)
        {
            IsRemote = true;
            RemoteSectionId = r.SectionId;
            RemoteHostDisplay = r.HostDisplay;
            RemoteStatus = r.Status;
            RemoteStatusLabel = r.Status switch
            {
                Skalda.Core.P2P.RemoteSectionStatus.Online => L.T("p2p.status.online"),
                Skalda.Core.P2P.RemoteSectionStatus.Reconnecting => L.T("p2p.status.reconnecting"),
                _ => L.T("p2p.status.offline")
            };
            IsRemoteReadOnly = r.AccessLevel == Skalda.Core.P2P.ShareAccessLevel.ReadOnly;
            RemoteAccessLabel = IsRemoteReadOnly ? L.T("p2p.access.readOnly") : L.T("p2p.access.edit");
            RemoteBannerText = L.T("p2p.remoteBanner", r.HostDisplay);
            if (Editor is not null) Editor.IsReadOnly = IsReadOnlyEffective;
            if (Database is not null) Database.IsReadOnly = IsReadOnlyEffective;
        }
        else
        {
            IsRemote = false;
            RemoteSectionId = "";
            RemoteHostDisplay = "";
            RemoteStatus = Skalda.Core.P2P.RemoteSectionStatus.Offline;
            RemoteStatusLabel = "";
            IsRemoteReadOnly = false;
            RemoteAccessLabel = "";
            RemoteBannerText = "";
            if (Editor is not null) Editor.IsReadOnly = Locked;
            if (Database is not null) Database.IsReadOnly = Locked;
        }
    }

    [RelayCommand]
    private void SaveRemoteCopy()
    {
        if (IsRemote) _main.P2P.RequestSaveRemoteCopy(RemoteSectionId, PageId);
    }

    [RelayCommand]
    private async Task DisconnectRemoteAsync()
    {
        if (IsRemote)
            await _main.P2P.Coordinator.DisconnectFromSectionAsync(RemoteSectionId).ConfigureAwait(false);
    }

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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCover))] public partial string? CoverImagePath { get; set; }

    private string _title = "";
    public string Title
    {
        get => _title;
        set
        {
            // A snapshot can refresh the tab concurrently with the first keystroke after joining.
            lock (_main.Workspace.Vault.SyncRoot)
            {
                if (!_loading && IsReadOnlyEffective) return;
                if (!SetProperty(ref _title, value)) return;
                OnTitleChanged(value);
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayIcon), nameof(HasIcon))] public partial string? Icon { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCover))] public partial string? Cover { get; set; }
    [ObservableProperty] public partial string Font { get; set; } = "sans";
    /// <summary>The page background: a preset key or #RRGGBB; null = the theme's page colour.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Palette), nameof(HasBackground))] public partial string? Background { get; set; }

    public bool HasBackground => Background is not null;

    /// <summary>The page colour adapted to the current theme (null for the default page colour); the tab uses it too.</summary>
    public Skalda.Core.Theming.PagePalette? Palette => Skalda.Core.Theming.PageColors.Adapt(Background, _main.IsDarkTheme);

    /// <summary>The theme changed: the adapted colours change.</summary>
    public void NotifyThemeChanged() => OnPropertyChanged(nameof(Palette));

    /// <summary>Sets the page background (a preset key, #RRGGBB, or null/"default" for the theme colour). One undo step.</summary>
    [RelayCommand]
    public void SetBackground(string? value)
    {
        if (IsReadOnlyEffective) return;
        var normalized = Skalda.Core.Theming.PageColors.Normalize(value);
        SetMeta(m => m with { Background = normalized }, "Page background");
        Background = normalized;
    }
    [ObservableProperty] public partial bool HasInlineDatabase { get; private set; }
    [ObservableProperty] public partial bool FullWidth { get; set; }
    [ObservableProperty] public partial bool SmallText { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsReadOnlyEffective))] public partial bool Locked { get; set; }
    [ObservableProperty] public partial bool IsFavorite { get; set; }
    [ObservableProperty] public partial bool IsDatabase { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }
    [ObservableProperty] public partial string Placeholder { get; set; } = "";

    public string DisplayTitle => Title.Length == 0 ? L.T("common.untitled") : Title;
    public bool HasIcon => Icon is { Length: > 0 };
    public bool HasCover => Cover is { Length: > 0 } && (!Cover.StartsWith("asset:", StringComparison.Ordinal) || IsValidCoverFile(CoverImagePath));

    private static bool IsValidCoverFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;
        try { return new System.IO.FileInfo(path).Length > 0; }
        catch { return false; }
    }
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
            var coverAsset = ws.Assets.Resolve(m.Cover);
            CoverImagePath = coverAsset is null ? null : ws.Assets.GetPath(coverAsset);
            // Apply remote/stored title updates even if TitleBox holds focus (unless the user has uncommitted keystrokes
            // or the normalized text already matches what's in the store, so live typing never eats a trailing space under the caret).
            if (!HasPendingTitleEdit && !(IsEditingTitle && string.Equals(NormalizeTitle(Title), m.Title, StringComparison.Ordinal)))
                Title = m.Title;
            Icon = m.Icon;
            Cover = m.Cover;
            CoverOffset = m.CoverOffset;
            Background = Skalda.Core.Theming.PageColors.Normalize(m.Background);
            Font = m.Font;
            FullWidth = m.FullWidth;
            SmallText = m.SmallText;
            Locked = m.Locked;
            IsFavorite = m.FavoriteKey is not null;

            // Breadcrumbs: the ancestors only ("Parent › Child"). The page's own name is already on its tab and in its title, so a root
            // page has no breadcrumbs at all, and the last ancestor carries no trailing separator.
            Breadcrumbs.Clear();
            var path = ws.Blocks.GetPagePath(PageId);
            var ancestors = path.Where(b => b.Id != PageId).ToList();
            for (var idx = 0; idx < ancestors.Count; idx++)
            {
                var b = ancestors[idx];
                var bm = ws.Blocks.GetPageMeta(b.Id) ?? PageMeta.Default;
                Breadcrumbs.Add(new BreadcrumbItem(b.Id, bm.Title.Length == 0 ? L.T("common.untitled") : bm.Title,
                    bm.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : b.Type == BlockTypes.Database ? "🗃️" : "📄",
                    idx < ancestors.Count - 1));
            }
            OnPropertyChanged(nameof(HasBreadcrumbs));
            HeadingSpacing = m.HeadingSpacing;
            Editor.HeadingSpacingMode = m.HeadingSpacing;
            RefreshBacklinks();

            SyncRemoteStatus();
            Editor.IsReadOnly = Locked || IsRemoteReadOnly;
            if (IsDatabase)
            {
                if (Database is null) Database = new Databases.DatabaseViewModel(_main, PageId); // queries once
                else if (Database.IsAffectedBy(_main.CurrentChange)) Database.Refresh();
                Database.IsReadOnly = Locked || IsRemoteReadOnly;
                Placeholder = "";
            }
            else
            {
                Editor.Refresh();
                Placeholder = "";
            }
            RefreshRowProperties();
            IsEmpty = Editor.IsEmpty;
            OnPropertyChanged(nameof(IsEmptyPage));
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
    public Databases.CellEditor CellEditor => _cellEditor ??= new Databases.CellEditor(_main, () => IsReadOnlyEffective);
    private Databases.CellEditor? _cellEditor;

    private void RefreshRowProperties()
    {
        var db = _main.Workspace.Databases;
        RowDatabaseId = db.GetDatabaseOfRow(PageId);
        RowProperties.Clear();
        if (RowDatabaseId is null) return;
        foreach (var p in db.GetProperties(RowDatabaseId).Where(p => p.Type != Skalda.Core.Databases.PropertyTypes.Title))
            RowProperties.Add(new Databases.CellViewModel(PageId, p, db.GetValue(PageId, p.Id)));
    }

    /// <summary>Adds a property to the row's database (from the row page).</summary>
    [RelayCommand]
    private void AddRowProperty()
    {
        if (IsReadOnlyEffective) return;
        if (RowDatabaseId is null) return;
        new Databases.DatabaseViewModel(_main, RowDatabaseId).AddProperty(Skalda.Core.Databases.PropertyTypes.Text);
    }

    /// <summary>Enter in the title moves the caret to the first block (creating one on an empty page).</summary>
    public void TitleEnter()
    {
        if (IsReadOnlyEffective) return;
        CommitTitle();
        if (!IsDatabase) Editor.FocusStart();
    }

    [RelayCommand]
    private async Task UploadCover()
    {
        if (IsReadOnlyEffective) return;
        var path = await _main.Dialogs.PickFileAsync(L.T("dialog.chooseCover"), BlockEditor.PageEditorViewModel.ImageExtensions);
        if (path is null || IsReadOnlyEffective) return;
        try
        {
            var asset = _main.Workspace.Assets.Import(path);
            SetMeta(m => m with { Cover = asset.Reference, CoverOffset = 0.5 }, "Change cover");
        }
        catch (IOException ex) { _main.ShowError(L.T("error.importImage", ex.Message)); }
    }

    private void SetMeta(Func<PageMeta, PageMeta> change, string label, bool unlocking = false)
    {
        if (IsRemoteReadOnly || (Locked && !unlocking)) return;
        if (_loading || _detached || _main.IsDisposed || !_main.Workspace.IsOpen) return;
        var before = Meta;
        var after = change(before);
        if (after == before) return;
        _main.Editor.Commit([new SetPageMeta(PageId, after)], label);
    }

    /// <summary>Commits the title typed in the title box (called on Enter / focus loss) as one undo step.</summary>
    [RelayCommand]
    public void CommitTitle()
    {
        if (IsReadOnlyEffective) return;
        if (_detached || _main.IsDisposed || !_main.Workspace.IsOpen) return;
        HasPendingTitleEdit = false;
        var title = (Title ?? "").ReplaceLineEndings(" ").Trim();
        if (title != Title) Title = title;
        SetMeta(m => m with { Title = title }, "Rename page");
    }

    [RelayCommand] private void SetIcon(string emoji) => SetMeta(m => m with { Icon = emoji }, "Change icon");
    [RelayCommand] private void RandomIcon() => SetMeta(m => m with { Icon = Emojis[Random.Shared.Next(Emojis.Count)] }, "Change icon");
    [RelayCommand] private void RemoveIcon() => SetMeta(m => m with { Icon = null }, "Remove icon");

    [RelayCommand] private void AddCover() => SetMeta(m => m with { Cover = Skalda.Core.Theming.ConceptACovers.All[Random.Shared.Next(Skalda.Core.Theming.ConceptACovers.All.Count)].Id, CoverOffset = 0.5 }, "Add cover");
    [RelayCommand]
    private void NextCover() => SetMeta(m =>
    {
        var all = Skalda.Core.Theming.ConceptACovers.All;
        var cur = -1;
        for (var i = 0; i < all.Count; i++)
            if (string.Equals(all[i].Id, m.Cover, StringComparison.OrdinalIgnoreCase)) { cur = i; break; }
        return m with { Cover = all[(cur + 1) % all.Count].Id };
    }, "Change cover");
    [RelayCommand] private void RemoveCover() => SetMeta(m => m with { Cover = null }, "Remove cover");

    /// <summary>Applies a cover from the picker: "cover:slug" or custom "color:#RRGGBB".</summary>
    [RelayCommand]
    private void SetCover(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var v = value.Trim();
        if (v.StartsWith("color:", StringComparison.Ordinal) && Skalda.Core.Theming.Rgb.TryParse(v[6..], out var rgb))
            v = "color:" + rgb.Hex;
        SetMeta(m => m with { Cover = v, CoverOffset = 0.5 }, "Change cover");
    }

    /// <summary>Vertical position of an image cover, 0 (top) … 1 (bottom).</summary>
    [ObservableProperty] public partial double CoverOffset { get; set; } = 0.5;

    public bool HasImageCover => CoverImagePath is not null;
    partial void OnCoverImagePathChanged(string? value) { OnPropertyChanged(nameof(HasImageCover)); OnPropertyChanged(nameof(HasCover)); }

    /// <summary>Moves an image cover; the drag previews, the release (<paramref name="commit"/>) saves one undo step.</summary>
    public void SetCoverOffset(double offset, bool commit)
    {
        if (IsReadOnlyEffective) return;
        var o = Math.Clamp(offset, 0, 1);
        if (!commit) { CoverOffset = o; return; }
        SetMeta(m => m with { CoverOffset = o }, "Reposition cover");
    }

    // ---- an empty page offers to become a database or a template (like a new Notion page)

    public bool IsEmptyPage => IsEmpty && !IsDatabase && !IsRow && !IsReadOnlyEffective;

    /// <summary>Turns this empty page into a full-page database showing <paramref name="viewType"/>.</summary>
    [RelayCommand]
    private void MakeDatabase(string viewType)
    {
        if (IsReadOnlyEffective) return;
        try { Skalda.Core.Content.DatabaseKit.Convert(_main.Workspace, _main.Editor, PageId, viewType); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { _main.ShowError(ex.Message); }
        _main.Sidebar.Refresh();
        Refresh();
    }

    /// <summary>
    /// Picks a template and creates it where this page is. An untitled, still empty page is then moved to the trash, so the
    /// template simply takes its place (Undo brings it back).
    /// </summary>
    [RelayCommand]
    private async Task UseTemplate()
    {
        if (IsReadOnlyEffective) return;
        var id = await _main.Dialogs.ChooseTemplateAsync(Skalda.Core.Content.StarterTemplates.All);
        if (id is null || IsReadOnlyEffective) return;
        var parent = _main.Workspace.Blocks.Get(PageId)?.ParentId;
        var created = _main.CreateFromTemplate(id, parent);
        if (created is not null && Title.Length == 0 && Editor.IsEmpty) _main.DeletePage(PageId);
    }

    // ---- links between pages

    /// <summary>True for a nested page (it has ancestors to show).</summary>
    public bool HasBreadcrumbs => Breadcrumbs.Count > 0;

    /// <summary>Pages that link here (through a mention or a link-to-page block), sorted by title.</summary>
    public ObservableCollection<BacklinkItem> Backlinks { get; } = [];
    public bool HasBacklinks => Backlinks.Count > 0;
    public string BacklinksLabel => L.T("link.backlinks", Backlinks.Count);
    [ObservableProperty] public partial bool BacklinksExpanded { get; set; }

    private void RefreshBacklinks()
    {
        var ws = _main.Workspace;
        var list = ws.Search.GetBacklinks(PageId).Select(l =>
        {
            var meta = ws.Blocks.GetPageMeta(l.SourcePageId) ?? PageMeta.Default;
            var icon = meta.Icon is { Length: > 0 } i && !i.StartsWith("asset:", StringComparison.Ordinal) ? i : "📄";
            return new BacklinkItem(l.SourcePageId, l.SourcePageTitle.Length == 0 ? L.T("common.untitled") : l.SourcePageTitle, icon);
        }).ToList();
        if (list.SequenceEqual(Backlinks)) return;
        Backlinks.Clear();
        foreach (var b in list) Backlinks.Add(b);
        OnPropertyChanged(nameof(HasBacklinks));
        OnPropertyChanged(nameof(BacklinksLabel));
    }

    [RelayCommand] private void ToggleBacklinks() => BacklinksExpanded = !BacklinksExpanded;

    /// <summary>Opens a page that links here (in this tab; Ctrl+click in the view opens a new tab).</summary>
    [RelayCommand] private void OpenBacklink(string pageId) => _main.OpenPage(pageId);

    [RelayCommand] private void CopyLink() => _main.CopyPageLink(PageId);

    /// <summary>"Space before headings": compact, standard or spacious (<see cref="Skalda.Core.Model.HeadingSpacing"/>).</summary>
    [ObservableProperty] public partial string HeadingSpacing { get; set; } = Skalda.Core.Model.HeadingSpacing.Standard;

    [RelayCommand]
    private void SetHeadingSpacing(string value)
    {
        var normalized = Skalda.Core.Model.HeadingSpacing.Normalize(value);
        SetMeta(m => m with { HeadingSpacing = normalized }, "Heading spacing");
    }

    [RelayCommand] private void ToggleFullWidth() => SetMeta(m => m with { FullWidth = !m.FullWidth }, "Full width");
    [RelayCommand] private void ToggleSmallText() => SetMeta(m => m with { SmallText = !m.SmallText }, "Small text");
    [RelayCommand]
    private void ToggleLock()
    {
        if (IsRemoteReadOnly) return;
        if (!Locked)
        {
            CommitTitleLive();
            Editor.FlushPending();
        }
        SetMeta(m => m with { Locked = !m.Locked }, "Lock page", unlocking: Locked);
    }
    [RelayCommand]
    private void SetFont(string font)
    {
        if (font is "sans" or "serif" or "mono") SetMeta(m => m with { Font = font }, "Change font");
    }

    /// <summary>Exports this page (with subpages) or database; <paramref name="format"/> is a <see cref="MainViewModel.ExportFormats"/> id.</summary>
    [RelayCommand] private Task Export(string format) => _main.ExportPageAsync(PageId, format);

    /// <summary>Page menu → "Export to Markdown (.md)".</summary>
    [RelayCommand] private Task ExportMarkdown() => _main.ExportPageMarkdownAsync(PageId);
    [RelayCommand] private void ShareSection() { if (!IsReadOnlyEffective) _main.RequestShareSection(PageId); }

    /// <summary>Database page menu → "Export database…".</summary>
    [RelayCommand] private Task ExportDatabase() => IsDatabase ? _main.ExportDatabaseAsync(PageId) : Task.CompletedTask;

    [RelayCommand] private void ToggleFavorite() { if (!IsReadOnlyEffective) _main.ToggleFavorite(PageId); }
    [RelayCommand] private void Delete() { if (!IsReadOnlyEffective) _main.DeletePage(PageId); }
    [RelayCommand] private void OpenBreadcrumb(string pageId) => _main.OpenPage(pageId);
    [RelayCommand] private void AddSubpage() { if (!IsReadOnlyEffective) _main.CreatePage(PageId); }
}
