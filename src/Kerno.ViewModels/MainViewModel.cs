using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kerno.Core;
using Kerno.Core.Editing;
using Kerno.Core.Model;
using Kerno.Core.Ordering;
using Kerno.Core.Storage;

namespace Kerno.ViewModels;

/// <summary>The window: sidebar, tabs of open pages, search, trash, undo/redo, theme and vault switching.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxRecentPages = 20;
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly VaultUiState _state;
    private readonly List<string> _recent;
    private bool _initializing = true; // property setters in the constructor must not save half-built state

    public MainViewModel(Workspace workspace, AppSettings settings, SettingsStore store, IDialogService dialogs)
    {
        Workspace = workspace;
        _settings = settings;
        _store = store;
        Dialogs = dialogs;
        Editor = workspace.CreateEditor();
        _state = settings.StateFor(workspace.Vault.Info.Id);
        _recent = [.. _state.RecentPages];

        Sidebar = new SidebarViewModel(this, _state.Expanded);
        Search = new SearchViewModel(this);
        Trash = new TrashViewModel(this);
        Theme = settings.Theme;
        SidebarWidth = Math.Clamp(settings.SidebarWidth, MinSidebarWidth, MaxSidebarWidth);
        IsSidebarOpen = !settings.SidebarCollapsed;
        var caps = SqliteCapabilities.Probe();
        StorageStatus = caps.IsSupported
            ? $"Local storage ready · SQLite {caps.SqliteVersion} · FTS5 {(caps.HasFts5 ? "on" : "off")}"
            : $"Local storage unavailable: {caps.Error}";

        Workspace.Changed += OnWorkspaceChanged;
        Editor.HistoryChanged += (_, _) => { UndoCommand.NotifyCanExecuteChanged(); RedoCommand.NotifyCanExecuteChanged(); };
        Sidebar.Refresh();

        foreach (var id in _state.OpenTabs.Where(id => Workspace.Blocks.Get(id) is { IsPageLike: true }))
            Tabs.Add(new PageTabViewModel(this, id));
        SelectedTab = Tabs.FirstOrDefault(t => t.PageId == _state.ActiveTab) ?? Tabs.FirstOrDefault();
        if (Tabs.Count == 0 && Workspace.Blocks.GetChildren(null).FirstOrDefault(b => b.IsPageLike) is { } first)
            OpenPage(first.Id);
        _initializing = false;
        SaveSettings();
    }

    public const double MinSidebarWidth = 180, MaxSidebarWidth = 480;

    public Workspace Workspace { get; }
    public Editor Editor { get; }
    public IDialogService Dialogs { get; }
    public SidebarViewModel Sidebar { get; }
    public SearchViewModel Search { get; }
    public TrashViewModel Trash { get; }
    public ObservableCollection<PageTabViewModel> Tabs { get; } = [];
    public IReadOnlyList<string> RecentVaults => _settings.RecentVaults;
    public IReadOnlyList<string> RecentPages => _recent;
    public string VaultName => Workspace.Vault.Info.Name;
    public string VaultPath => Workspace.Vault.Root;
    public string StorageStatus { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoTabs))] public partial PageTabViewModel? SelectedTab { get; set; }
    [ObservableProperty] public partial string Theme { get; set; }
    [ObservableProperty] public partial bool IsSidebarOpen { get; set; }
    [ObservableProperty] public partial double SidebarWidth { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] public partial string? ErrorMessage { get; set; }

    public bool HasNoTabs => Tabs.Count == 0;
    public bool HasError => ErrorMessage is not null;

    /// <summary>Raised when the user picks another vault; the app reopens the window on that folder.</summary>
    public event EventHandler<string>? VaultSwitchRequested;

    partial void OnSelectedTabChanged(PageTabViewModel? value)
    {
        if (value is not null) Touch(value.PageId);
        Sidebar.UpdateActive();
    }

    partial void OnThemeChanged(string value) { _settings.Theme = value; SaveSettings(); }
    partial void OnIsSidebarOpenChanged(bool value) { _settings.SidebarCollapsed = !value; SaveSettings(); }

    partial void OnSidebarWidthChanged(double value)
    {
        var clamped = Math.Clamp(value, MinSidebarWidth, MaxSidebarWidth);
        if (clamped != value) { SidebarWidth = clamped; return; }
        _settings.SidebarWidth = value;
    }

    // ------------------------------------------------------------------ pages

    /// <summary>Opens a page in a tab (or focuses its tab) and reveals it in the sidebar.</summary>
    [RelayCommand]
    public void OpenPage(string pageId)
    {
        if (Workspace.Blocks.Get(pageId) is not { IsPageLike: true }) return;
        var tab = Tabs.FirstOrDefault(t => t.PageId == pageId);
        if (tab is null)
        {
            tab = new PageTabViewModel(this, pageId);
            var at = SelectedTab is null ? Tabs.Count : Tabs.IndexOf(SelectedTab) + 1;
            Tabs.Insert(at, tab);
            OnPropertyChanged(nameof(HasNoTabs));
        }
        SelectedTab = tab;
        Sidebar.Reveal(pageId);
        SaveSettings();
    }

    /// <summary>Creates an untitled page (at the root, or as the last subpage of <paramref name="parentId"/>) and opens it.</summary>
    public string CreatePage(string? parentId = null)
    {
        var op = Ops.CreatePage(parentId, Workspace.Blocks.KeyAtEnd(parentId));
        Editor.Commit([op], "New page");
        if (parentId is not null) Sidebar.Reveal(op.Block.Id);
        Sidebar.Refresh();
        OpenPage(op.Block.Id);
        return op.Block.Id;
    }

    [RelayCommand] private void NewPage() => CreatePage();

    public void DeletePage(string pageId)
    {
        if (Workspace.Blocks.Get(pageId) is null) return;
        Editor.Commit([new DeleteBlock(pageId)], "Delete page");
    }

    public void ToggleFavorite(string pageId)
    {
        var meta = Workspace.Blocks.GetPageMeta(pageId);
        if (meta is null) return;
        string? key = null;
        if (meta.FavoriteKey is null)
        {
            var last = Workspace.Blocks.GetFavorites().Select(b => Workspace.Blocks.GetPageMeta(b.Id)!.FavoriteKey).LastOrDefault();
            key = FractionalIndex.Between(last, null);
        }
        Editor.Commit([new SetPageMeta(pageId, meta with { FavoriteKey = key })], key is null ? "Remove from favorites" : "Add to favorites");
    }

    public async Task RenamePageAsync(string pageId)
    {
        var meta = Workspace.Blocks.GetPageMeta(pageId);
        if (meta is null) return;
        var name = await Dialogs.PromptAsync("Rename page", meta.Title);
        if (name is null) return;
        name = name.Trim();
        if (name != meta.Title) Editor.Commit([new SetPageMeta(pageId, meta with { Title = name })], "Rename page");
    }

    [RelayCommand]
    public void CloseTab(PageTabViewModel? tab)
    {
        tab ??= SelectedTab;
        if (tab is null) return;
        var idx = Tabs.IndexOf(tab);
        if (idx < 0) return;
        tab.Editor.FlushPending();
        Tabs.RemoveAt(idx);
        if (SelectedTab == tab || SelectedTab is null)
            SelectedTab = Tabs.Count == 0 ? null : Tabs[Math.Min(idx, Tabs.Count - 1)];
        OnPropertyChanged(nameof(HasNoTabs));
        SaveSettings();
    }

    public void SelectTabByOffset(int delta)
    {
        if (Tabs.Count == 0) return;
        var idx = SelectedTab is null ? 0 : Tabs.IndexOf(SelectedTab);
        SelectedTab = Tabs[((idx + delta) % Tabs.Count + Tabs.Count) % Tabs.Count];
    }

    private void Touch(string pageId)
    {
        _recent.Remove(pageId);
        _recent.Insert(0, pageId);
        if (_recent.Count > MaxRecentPages) _recent.RemoveRange(MaxRecentPages, _recent.Count - MaxRecentPages);
    }

    // ------------------------------------------------------------------ undo / redo

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo() => RunHistory(Editor.Undo);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo() => RunHistory(Editor.Redo);

    private bool CanUndo() => Editor.CanUndo || Tabs.Any(t => t.Editor.HasPending);
    private bool CanRedo() => Editor.CanRedo;

    private void RunHistory(Func<bool> action)
    {
        FlushAllEditors(); // typing not yet committed becomes its own undo step first
        try { action(); }
        catch (InvalidOperationException ex) { ShowError($"Could not undo/redo: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ misc

    [RelayCommand] private void ToggleSidebar() => IsSidebarOpen = !IsSidebarOpen;

    [RelayCommand]
    private void SetTheme(string theme)
    {
        if (theme is AppSettings.ThemeSystem or AppSettings.ThemeLight or AppSettings.ThemeDark) Theme = theme;
    }

    [RelayCommand] private void DismissError() => ErrorMessage = null;

    public void ShowError(string message) => ErrorMessage = message;

    [RelayCommand]
    private async Task OpenVault()
    {
        var path = await Dialogs.PickFolderAsync("Open or create a vault folder");
        if (path is null) return;
        if (!Vault.Exists(path) && Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
        {
            ShowError("That folder is not a Kerno vault and is not empty. Choose an existing vault or an empty folder.");
            return;
        }
        SwitchVault(path);
    }

    [RelayCommand]
    private void SwitchVault(string path)
    {
        if (string.Equals(Path.GetFullPath(path), VaultPath, StringComparison.OrdinalIgnoreCase)) return;
        SaveSettings();
        VaultSwitchRequested?.Invoke(this, path);
    }

    private void OnWorkspaceChanged(object? sender, ChangeSet change)
    {
        Sidebar.Refresh();
        foreach (var tab in Tabs.ToList())
        {
            if (!tab.Refresh()) CloseTab(tab); // trashed or purged
        }
        if (Trash.IsOpen) Trash.Refresh();
    }

    public void SaveSettings()
    {
        if (_initializing) return;
        SaveSettingsCore();
    }

    private void SaveSettingsCore()
    {
        _state.OpenTabs = Tabs.Select(t => t.PageId).ToList();
        _state.ActiveTab = SelectedTab?.PageId;
        _state.Expanded = Sidebar.ExpandedIds.ToList();
        _state.RecentPages = [.. _recent];
        try { _store.Save(_settings); }
        catch (IOException) { /* settings are a convenience; never fail the UI over them */ }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Commits buffered typing in every open page.</summary>
    public void FlushAllEditors()
    {
        foreach (var t in Tabs.ToList()) t.Editor.FlushPending();
    }

    public void Dispose()
    {
        FlushAllEditors();
        SaveSettings();
        Workspace.Changed -= OnWorkspaceChanged;
        Workspace.Dispose();
    }
}
