using System.Collections.ObjectModel;
using Skalda.Core.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Skalda.Core;
using Skalda.Core.Databases.Transfer;
using Skalda.Core.Editing;
using Skalda.Core.Identity;
using Skalda.ViewModels.Databases;
using Skalda.ViewModels.Identity;
using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Skalda.Core.Storage;
using Skalda.ViewModels.Layout;
using Skalda.ViewModels.Settings;
using Skalda.ViewModels.Storage;

namespace Skalda.ViewModels;

/// <summary>The window: sidebar, tabs of open pages, search, trash, undo/redo, theme and vault switching.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxRecentPages = 20;
    private readonly AppSettings _settings;
    private SettingsStore _store;
    private readonly VaultUiState _state;
    private readonly List<string> _recent;
    private readonly ISmbSessionConnector _smbConnector;
    private readonly SynchronizationContext? _uiSyncContext;
    private readonly Action<Action>? _dispatchUi;
    private System.Threading.Timer? _smbHeartbeatTimer;
    private int _smbSyncInFlight;
    private int _smbSyncPending;
    private bool _initializing = true; // property setters in the constructor must not save half-built state

    private readonly ILocalizationService _loc;
    private SqliteCapabilities _caps;

    // where the person left off (tabs, scroll, focus, database views, window): its own file next to their settings
    private Skalda.Core.Session.SessionStateStore _sessionStore;
    private readonly Skalda.Core.Session.SessionState _session;
    private readonly Skalda.Core.Session.Debouncer _sessionSaver;
    /// <summary>The session is written this long after the last change (scroll, tab switch, view switch…).</summary>
    public static readonly TimeSpan SessionSaveDelay = TimeSpan.FromMilliseconds(600);

    public MainViewModel(Workspace workspace, AppSettings settings, SettingsStore store, IDialogService dialogs, ILocalizationService? loc = null, IIdentityService? identity = null,
        Skalda.Core.Saving.ISaveScheduler? saveScheduler = null, ISmbSessionConnector? smbConnector = null,
        Skalda.Core.P2P.Firewall.IWindowsFirewallCoordinator? firewall = null,
        Func<string, int, Task<bool>>? elevateFirewallAsync = null,
        Action<Action>? dispatchUi = null,
        Func<string, int, Task<Skalda.Core.P2P.Firewall.FirewallElevationResult>>? elevateFirewallDetailedAsync = null)
    {
        _loc = loc ?? L.Service;
        _smbConnector = smbConnector ?? NullSmbSessionConnector.Instance;
        _uiSyncContext = SynchronizationContext.Current;
        _dispatchUi = dispatchUi;
        var scheduler = saveScheduler
            ?? (dispatchUi is not null
                ? new DispatchSaveScheduler(dispatchUi)
                : SyncContextSaveScheduler.ForCurrentThread(DispatchOnWorkspace));
        AutoSave = new Skalda.Core.Saving.AutoSaveCoordinator(scheduler);
        _sessionStore = Skalda.Core.Session.SessionStateStore.NextTo(store.Path);
        _session = _sessionStore.Load();
        _sessionSaver = new Skalda.Core.Session.Debouncer(scheduler, SessionSaveDelay, SaveSessionNow);
        Workspace = workspace;
        _settings = settings;
        _store = store;
        Dialogs = dialogs;
        Editor = workspace.CreateEditor();
        _state = settings.StateFor(workspace.Vault.Info.Id);
        _recent = [.. _state.RecentPages];

        var idSvc = identity ?? new IdentityService(
            System.IO.Path.Combine(System.IO.Path.GetDirectoryName(store.Path)!, "profiles.json"), new PlainSecretProtector());
        Identity = new IdentityViewModel(this, idSvc);
        var p2pCoordinator = new Skalda.Core.P2P.P2PCoordinator(idSvc.Current?.Id ?? Guid.NewGuid().ToString("N"))
        {
            DeviceName = string.IsNullOrWhiteSpace(settings.Collaboration.DeviceName) ? Environment.MachineName : settings.Collaboration.DeviceName,
            ChunkSync = new Skalda.Core.P2P.P2PChunkSyncService(
                workspace.Assets,
                workspace.Vault.AssetsDir),
            LocalSectionForkProvider = (pageId, includeSub) => { lock (workspace.Vault.SyncRoot) return Skalda.Core.P2P.P2PForkService.BuildForkResponse(workspace, pageId, includeSub); }
        };
        p2pCoordinator.LocalSectionTreeProvider = secId =>
        {
            var includeSub = p2pCoordinator.GetSharedSections()
                .FirstOrDefault(s => s.SectionPageId == secId)?.IncludeSubpages ?? true;
            lock (workspace.Vault.SyncRoot)
                return Skalda.Core.P2P.P2PForkService.BuildSectionTree(workspace, secId, includeSub);
        };
        _crdtBridge = new Skalda.Core.P2P.CrdtWorkspaceBridge(workspace, p2pCoordinator, DispatchOnWorkspace);
        P2P = new Collaboration.P2PViewModel(
            p2pCoordinator,
            firewall,
            elevateFirewallAsync,
            dispatchUi: DispatchOnWorkspace,
            elevateFirewallDetailedAsync: elevateFirewallDetailedAsync,
            initialFirewallPromptDismissed: settings.Collaboration.FirewallPromptDismissed,
            onFirewallPromptDismissedChanged: dismissed =>
            {
                _settings.Collaboration.FirewallPromptDismissed = dismissed;
                SaveSettings();
                if (dismissed && IsFirewallNotice) DismissError();
            });
        P2P.SectionPublished += secId => { lock (workspace.Vault.SyncRoot) _crdtBridge.SeedSectionSnapshot(secId, emitInitialOps: true); };
        P2P.InviteActionFailed += err => DispatchOnWorkspace(() => ShowError(err));
        P2P.FirewallFeedbackRequested += (msg, isInfo) => DispatchOnWorkspace(() =>
        {
            if (isInfo) ShowInfo(msg);
            else ShowError(msg);
        });
        P2P.FirewallConfiguredSucceeded += () => DispatchOnWorkspace(() =>
        {
            if (IsFirewallNotice) DismissError();
        });
        P2P.FirewallPromptNeeded += () => DispatchOnWorkspace(() =>
        {
            if (!_firewallNoticeShown && !P2P.FirewallPromptDismissed && P2P.FirewallActionNeeded)
            {
                _firewallNoticeShown = true;
                ShowFirewallNotice(L.T("p2p.fw.bannerTitle"));
            }
        });
        P2P.AutoOpenReadyRequested += secId => DispatchOnWorkspace(() => TryAutoOpenPendingRemoteSection(secId));
        p2pCoordinator.StateChanged += () => DispatchOnWorkspace(() =>
        {
            foreach (var tab in Tabs.ToList())
                tab.SyncRemoteStatus();
        });
        p2pCoordinator.SectionTreeReceived += tree => DispatchOnWorkspace(() =>
        {
            TryAutoOpenPendingRemoteSection(tree.SectionPageId);
            foreach (var tab in Tabs.ToList())
                tab.SyncRemoteStatus();
        });
        p2pCoordinator.SectionDisconnected += secId => DispatchOnWorkspace(() =>
        {
            foreach (var tab in Tabs.Where(t => t.RemoteSectionId == secId).ToList())
                CloseTab(tab);
            Sidebar?.Refresh();
        });
        P2P.SetAuthor(Workspace.Author, idSvc.Current?.Groups);
        if (settings.Collaboration.Enabled && P2P.IsAuthenticated)
        {
            try { P2P.StartHost(settings.Collaboration.Port, settings.Collaboration.Discoverable); }
            catch { /* keep app resilient if port is busy */ }
        }
        Sidebar = new SidebarViewModel(this, _state.Expanded);
        Search = new SearchViewModel(this);
        Trash = new TrashViewModel(this);
        Settings = new SettingsViewModel(this, settings, _loc);
        Layout.Changed += (_, m) => { Metrics = m; Settings.NotifyLayoutChanged(); };
        Layout.Configure(settings.Appearance.LimitTextWidth, settings.Appearance.Density == AppearanceSettings.DensityCompact);
        Metrics = Layout.Current;
        Theme = settings.Theme;
        SidebarWidth = Math.Clamp(settings.SidebarWidth, MinSidebarWidth, MaxSidebarWidth);
        IsSidebarOpen = !settings.SidebarCollapsed;
        _caps = SqliteCapabilities.Probe();
        StorageStatus = StorageStatusText();
        Workspace.Vault.StorageProvider.StatusChanged += OnStorageProviderStatusChanged;
        if (IsSmbVault)
        {
            _smbHeartbeatTimer = new System.Threading.Timer(_ => RunSmbHeartbeat(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        }
        _loc.LanguageChanged += OnLanguageChanged;

        Workspace.Changed += OnWorkspaceChanged;
        Editor.HistoryChanged += (_, _) => { UndoCommand.NotifyCanExecuteChanged(); RedoCommand.NotifyCanExecuteChanged(); };
        Sidebar.Refresh();

        if (settings.RestoreSession) RestoreSession();
        if (Tabs.Count == 0 && Workspace.Blocks.GetChildren(null).FirstOrDefault(b => b.IsPageLike) is { } first)
            OpenPage(first.Id);
        _initializing = false;
        SaveSettings();
        SaveSessionNow();
    }

    public const double MinSidebarWidth = 244, DefaultSidebarWidth = 288, MaxSidebarWidth = 440;

    public Workspace Workspace { get; }
    /// <summary>Writes every edit without a Save button (see <see cref="Skalda.Core.Saving.AutoSaveCoordinator"/>).</summary>
    public Skalda.Core.Saving.AutoSaveCoordinator AutoSave { get; }
    private readonly Skalda.Core.P2P.CrdtWorkspaceBridge _crdtBridge;
    public Editor Editor { get; }
    public IDialogService Dialogs { get; }
    /// <summary>Who is signed in (local profile or domain user); stamps comments and the revision log.</summary>
    public IdentityViewModel Identity { get; }
    public Collaboration.P2PViewModel P2P { get; }

    public event Action<string, string>? ShareDialogRequested;
    public event Action? NetworkPanelRequested;

    [RelayCommand]
    public void RequestOpenNetworkPanel() => NetworkPanelRequested?.Invoke();

    [RelayCommand]
    public void RequestShareSection(string? pageId = null)
    {
        var targetId = pageId ?? SelectedTab?.PageId;
        if (string.IsNullOrEmpty(targetId)) return;
        var metaTitle = Workspace.Blocks.GetPageMeta(targetId)?.Title;
        var title = !string.IsNullOrWhiteSpace(metaTitle)
            ? metaTitle
            : Tabs.FirstOrDefault(t => t.PageId == targetId)?.Title;
        ShareDialogRequested?.Invoke(targetId, string.IsNullOrWhiteSpace(title) ? L.T("common.untitled") : title);
    }

    private readonly object _workspaceDispatchGate = new();

    internal void DispatchOnWorkspace(Action action)
    {
        if (_disposed) return;
        if (_dispatchUi is not null)
        {
            _dispatchUi(() =>
            {
                if (_disposed) return;
                lock (_workspaceDispatchGate)
                {
                    if (!_disposed) action();
                }
            });
        }
        else if (_uiSyncContext is not null && SynchronizationContext.Current != _uiSyncContext)
        {
            _uiSyncContext.Post(_ =>
            {
                if (_disposed) return;
                lock (_workspaceDispatchGate)
                {
                    if (!_disposed) action();
                }
            }, null);
        }
        else
        {
            lock (_workspaceDispatchGate)
            {
                if (!_disposed) action();
            }
        }
    }

    public Task RunOnWorkspaceAsync(Action action)
    {
        if (_dispatchUi is not null)
        {
            var dtcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _dispatchUi(() =>
            {
                try
                {
                    if (!_disposed)
                        lock (_workspaceDispatchGate) action();
                    dtcs.TrySetResult();
                }
                catch (Exception ex) { dtcs.TrySetException(ex); }
            });
            return dtcs.Task;
        }
        if (_uiSyncContext is null || SynchronizationContext.Current == _uiSyncContext)
        {
            lock (_workspaceDispatchGate) action();
            return Task.CompletedTask;
        }
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _uiSyncContext.Post(_ =>
        {
            try
            {
                lock (_workspaceDispatchGate) action();
                tcs.TrySetResult();
            }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }, null);
        return tcs.Task;
    }

    internal void SyncP2PAuthor()
    {
        if (P2P is null) return;
        P2P.SetAuthor(Workspace.Author, Identity?.Service.Current?.Groups);
        if (_settings.Collaboration.Enabled && P2P.IsAuthenticated && !P2P.HostRunning)
        {
            try { P2P.StartHost(_settings.Collaboration.Port, _settings.Collaboration.Discoverable); }
            catch { /* keep app resilient if port is busy */ }
        }
    }
    public SidebarViewModel Sidebar { get; }
    public SearchViewModel Search { get; }
    public TrashViewModel Trash { get; }
    public ObservableCollection<PageTabViewModel> Tabs { get; } = [];
    public IReadOnlyList<string> RecentVaults => _settings.RecentVaults;
    public IReadOnlyList<string> RecentPages => _recent;
    public string VaultName => Workspace.Vault.Info.Name;
    public string VaultPath => Workspace.Vault.Location;
    public SettingsViewModel Settings { get; }
    public AdaptiveLayoutManager Layout { get; } = new();

    public StorageStatusSnapshot StorageSnapshot => Workspace.Vault.StorageProvider.Status;
    public bool IsSmbVault => StorageSnapshot.Kind == StorageLocationKind.SmbNetwork;
    public bool IsOfflineCache => StorageSnapshot.SyncState == StorageSyncState.OfflineCache;
    public bool IsSyncConflict => StorageSnapshot.SyncState == StorageSyncState.Conflict;
    public bool CanTransferTableAttachments => Workspace.Vault.StorageProvider.SupportsTableAttachmentTransfer;
    public string StorageCachePath => IsSmbVault ? Workspace.Vault.Root : "";

    public string StorageIndicatorText => StorageSnapshot.SyncState switch
    {
        StorageSyncState.OfflineCache => L.T("smb.badge.offline"),
        StorageSyncState.Syncing => L.T("smb.badge.syncing"),
        StorageSyncState.Conflict => L.T("smb.badge.conflict"),
        StorageSyncState.Error => L.T("smb.badge.error"),
        StorageSyncState.Synced => L.T("smb.badge.synced"),
        _ => "",
    };

    public string StorageIndicatorTooltip
    {
        get
        {
            if (!IsSmbVault) return StorageStatus;
            var s = StorageSnapshot;
            var synced = s.LastSyncedUtc is { } t ? L.T("smb.lastSynced", _loc.FormatDate(t.ToLocalTime().DateTime, DateStyle.DateTime)) : L.T("smb.notSyncedYet");
            var detail = string.IsNullOrWhiteSpace(s.Detail) ? "" : $"\n{s.Detail}";
            return $"{StorageIndicatorText}\n{s.DisplayLocation}\n{synced}{detail}";
        }
    }

    /// <summary>The current layout (bound by views so they adapt to the window).</summary>
    [ObservableProperty] public partial LayoutMetrics Metrics { get; set; } = new AdaptiveLayoutManager().Current;

    [ObservableProperty] public partial string StorageStatus { get; set; }

    /// <summary>The effective theme is dark (reported by the window, which knows the system theme). Page colours adapt to it.</summary>
    [ObservableProperty] public partial bool IsDarkTheme { get; set; }

    partial void OnIsDarkThemeChanged(bool value)
    {
        foreach (var t in Tabs) t.NotifyThemeChanged();
    }

    private string StorageStatusText()
    {
        if (!_caps.IsSupported) return L.T("status.storageUnavailable", _caps.Error);
        var baseText = L.T("status.storageReady", _caps.SqliteVersion, _caps.HasFts5 ? L.T("common.on") : L.T("common.off"));
        if (IsSmbVault) return $"{baseText} · {StorageIndicatorText}";
        return baseText;
    }

    private void OnStorageProviderStatusChanged(object? sender, StorageStatusSnapshot snapshot)
    {
        void Notify()
        {
            if (_disposed) return;
            StorageStatus = StorageStatusText();
            OnPropertyChanged(nameof(StorageSnapshot));
            OnPropertyChanged(nameof(IsSmbVault));
            OnPropertyChanged(nameof(IsOfflineCache));
            OnPropertyChanged(nameof(IsSyncConflict));
            OnPropertyChanged(nameof(CanTransferTableAttachments));
            OnPropertyChanged(nameof(StorageIndicatorText));
            OnPropertyChanged(nameof(StorageIndicatorTooltip));
            Settings.NotifyStorageChanged();
        }

        if (_uiSyncContext is not null && SynchronizationContext.Current != _uiSyncContext)
            _uiSyncContext.Post(_ => Notify(), null);
        else
            Notify();
    }

    private void RunSmbHeartbeat()
    {
        if (_disposed || !IsSmbVault) return;
        try { Workspace.Vault.StorageProvider.Heartbeat(); }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("SMB heartbeat error", ex); }
    }

    private void QueueBackgroundSmbSync()
    {
        if (_disposed || !IsSmbVault) return;
        if (Interlocked.Exchange(ref _smbSyncInFlight, 1) == 1)
        {
            Interlocked.Exchange(ref _smbSyncPending, 1);
            return;
        }
        _ = RunQueuedSmbSyncAsync();
    }

    private async Task RunQueuedSmbSyncAsync()
    {
        try
        {
            while (!_disposed)
            {
                Interlocked.Exchange(ref _smbSyncPending, 0);
                await Workspace.Vault.SyncAsync();
                if (Interlocked.Exchange(ref _smbSyncPending, 0) == 0) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Skalda.Core.Diagnostics.Log.Warning("Background SMB sync error", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _smbSyncInFlight, 0);
            if (!_disposed && Interlocked.Exchange(ref _smbSyncPending, 0) == 1)
                QueueBackgroundSmbSync();
        }
    }

    [RelayCommand]
    public async Task SyncSmbNowAsync()
    {
        if (_disposed || !IsSmbVault) return;
        AutoSave.FlushNow("manual smb sync");
        FlushAllEditors();
        await Workspace.Vault.SyncAsync();
        OnStorageProviderStatusChanged(this, StorageSnapshot);
    }

    [RelayCommand]
    public async Task OpenStorageWizardAsync()
    {
        var wiz = new StorageWizardViewModel(this, _smbConnector);
        var result = await Dialogs.ShowStorageWizardAsync(wiz);
        if (result is null) return;

        AutoSave.FlushNow("storage wizard");
        FlushAllEditors();
        if (result.TargetKind == StorageLocationKind.SmbNetwork)
            _settings.RememberSmbVault(result.TargetPath, result.CredentialMode, result.Username);
        SaveSettings();
        SaveSessionNow();
        VaultSwitchRequested?.Invoke(this, result.TargetPath);
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoTabs))] public partial PageTabViewModel? SelectedTab { get; set; }
    [ObservableProperty] public partial string Theme { get; set; }
    [ObservableProperty] public partial bool IsSidebarOpen { get; set; }
    [ObservableProperty] public partial double SidebarWidth { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] public partial string? ErrorMessage { get; set; }

    public bool HasNoTabs => Tabs.Count == 0;
    public bool HasError => ErrorMessage is not null;

    /// <summary>Raised when the user picks another vault; the app reopens the window on that folder.</summary>
    public event EventHandler<string>? VaultSwitchRequested;

    /// <summary>
    /// Raised (on the UI thread) after another person signed in or the current one signed out. Every unsaved edit has
    /// been written by then; the app opens that person's own vault, tabs, language and theme.
    /// </summary>
    public event EventHandler? UserSwitchRequested;

    /// <summary>Called by <see cref="Identity"/> when the signed-in person changed.</summary>
    internal void OnSignedInUserChanged()
    {
        AutoSave.FlushNow("profile-switch");
        FlushAllEditors();
        SaveSettings();
        SaveSessionNow();
        UserSwitchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The settings file is now another person's (same vault, e.g. the first sign-in adopting the existing vault).</summary>
    public void UseSettingsStore(SettingsStore store)
    {
        _store = store;
        _sessionStore = Skalda.Core.Session.SessionStateStore.NextTo(store.Path);
        SaveSettings();
        SaveSessionNow();
    }

    public string SettingsPath => _store.Path;

    // ------------------------------------------------------------------ session (continue where you left off)

    private Skalda.Core.Session.VaultSession VaultSession => _session.For(Workspace.Vault.Info.Id);

    /// <summary>The session file of the signed-in person.</summary>
    public string SessionPath => _sessionStore.Path;

    /// <summary>Settings → General → "Continue where you left off" (on by default).</summary>
    public bool RestoreSessionEnabled => _settings.RestoreSession;

    /// <summary>
    /// Reopens the tabs of the last session in their order, with the active one selected and each tab's scroll position and caret
    /// block waiting for its view. Pages that were moved to the trash or purged since are skipped. A vault that has never had a
    /// session file falls back to the tab list kept in settings.json by older versions.
    /// </summary>
    private void RestoreSession()
    {
        var vs = VaultSession;
        var known = _sessionStore.Exists && vs.Tabs.Count > 0;
        var tabs = known ? vs.Tabs : [.. _state.OpenTabs.Select(id => new Skalda.Core.Session.TabSession { PageId = id })];
        foreach (var t in tabs)
        {
            if (Tabs.Any(x => x.PageId == t.PageId)) continue;
            if (Workspace.Blocks.Get(t.PageId) is not { IsPageLike: true }) continue; // trashed, purged or never existed
            var tab = new PageTabViewModel(this, t.PageId);
            tab.RestoreViewState(t.ScrollOffset, t.HorizontalOffset, t.FocusBlockId, t.Caret);
            Tabs.Add(tab);
        }
        var active = known ? vs.ActiveTab : _state.ActiveTab;
        SelectedTab = Tabs.FirstOrDefault(t => t.PageId == active) ?? Tabs.FirstOrDefault();
        if (SelectedTab is not null) Sidebar.Reveal(SelectedTab.PageId);
    }

    /// <summary>The window's last size and place (null the first time); the window fits it to the monitors it finds.</summary>
    public Skalda.Core.Session.WindowGeometry? SavedWindowGeometry => _settings.RestoreSession ? _session.Window : null;

    /// <summary>The window reports its size, place and maximized state (debounced like every session change).</summary>
    public void ReportWindowGeometry(Skalda.Core.Session.WindowGeometry geometry)
    {
        if (geometry.Width <= 0 || geometry.Height <= 0 || geometry == _session.Window) return;
        _session.Window = geometry;
        RequestSessionSave();
    }

    /// <summary>The view a database (or a linked view block) showed last, or null.</summary>
    public string? SavedDatabaseView(string key) =>
        _settings.RestoreSession && VaultSession.DatabaseViews.TryGetValue(key, out var id) ? id : null;

    public void ReportDatabaseView(string key, string viewId)
    {
        if (VaultSession.DatabaseViews.TryGetValue(key, out var old) && old == viewId) return;
        VaultSession.DatabaseViews[key] = viewId;
        RequestSessionSave();
    }

    /// <summary>Something that belongs to the session changed: it is written <see cref="SessionSaveDelay"/> after the last change.</summary>
    public void RequestSessionSave()
    {
        if (_initializing || _disposed) return;
        _sessionSaver.Request();
    }

    /// <summary>Writes a pending session change at once (closing, switching person or vault).</summary>
    public void FlushSession() => _sessionSaver.FlushNow();

    private void SaveSessionNow()
    {
        if (_initializing || _disposed || !Workspace.IsOpen) return;
        var vs = VaultSession;
        vs.Tabs = [.. Tabs.Select(t => new Skalda.Core.Session.TabSession
        {
            PageId = t.PageId, ScrollOffset = t.ScrollOffset, HorizontalOffset = t.HorizontalOffset, FocusBlockId = t.FocusBlockId, Caret = t.FocusCaret,
        })];
        vs.ActiveTab = SelectedTab?.PageId;
        vs.Expanded = [.. Sidebar.ExpandedIds];
        vs.SidebarWidth = SidebarWidth;
        vs.SidebarCollapsed = !IsSidebarOpen;
        // forget the views of databases that no longer exist
        foreach (var key in vs.DatabaseViews.Keys.Where(k => Workspace.Blocks.Get(k) is null).ToList()) vs.DatabaseViews.Remove(key);
        try { _sessionStore.Save(_session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skalda.Core.Diagnostics.Log.Warning("The session could not be saved", ex);
        }
    }

    // ------------------------------------------------------------------ emoji picker state (per person)

    public const int MaxRecentEmoji = 36;
    public IReadOnlyList<string> RecentEmoji => _settings.RecentEmoji;

    /// <summary>Skin tone of the emoji picker (0 = default, 1–5 = light … dark).</summary>
    public int EmojiSkinTone
    {
        get => _settings.EmojiSkinTone;
        set { _settings.EmojiSkinTone = Math.Clamp(value, 0, 5); SaveSettings(); }
    }

    /// <summary>Puts an emoji first in the "Recent" row.</summary>
    public void RememberEmoji(string emoji)
    {
        if (string.IsNullOrWhiteSpace(emoji)) return;
        _settings.RecentEmoji.Remove(emoji);
        _settings.RecentEmoji.Insert(0, emoji);
        if (_settings.RecentEmoji.Count > MaxRecentEmoji) _settings.RecentEmoji.RemoveRange(MaxRecentEmoji, _settings.RecentEmoji.Count - MaxRecentEmoji);
        SaveSettings();
    }

    partial void OnSelectedTabChanging(PageTabViewModel? value) => AutoSave.FlushNow("tab switch");

    partial void OnSelectedTabChanged(PageTabViewModel? value)
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        if (value is not null) Touch(value.PageId);
        Sidebar.UpdateActive();
        RequestSessionSave();
    }

    partial void OnThemeChanged(string value) { _settings.Theme = value; SaveSettings(); }
    // In the compact layout the sidebar floats over the page and closes after a choice; that transient state is not the user's preference.
    partial void OnIsSidebarOpenChanged(bool value)
    {
        if (!Metrics.SidebarOverlay) _settings.SidebarCollapsed = !value;
        SaveSettings();
        RequestSessionSave();
    }

    partial void OnMetricsChanged(LayoutMetrics oldValue, LayoutMetrics newValue)
    {
        if (_initializing || oldValue is null || oldValue.SidebarOverlay == newValue.SidebarOverlay) return;
        // Entering the overlay layout starts with the sidebar closed; leaving it restores the saved preference.
        IsSidebarOpen = !newValue.SidebarOverlay && !_settings.SidebarCollapsed;
    }

    partial void OnSidebarWidthChanged(double value)
    {
        var clamped = Math.Clamp(value, MinSidebarWidth, MaxSidebarWidth);
        if (clamped != value) { SidebarWidth = clamped; return; }
        _settings.SidebarWidth = value;
        RequestSessionSave();
    }

    // ------------------------------------------------------------------ pages

    /// <summary>Opens a page in a tab (or focuses its tab) and reveals it in the sidebar.</summary>
    [RelayCommand]
    public void OpenPage(string pageId)
    {
        AutoSave.FlushNow("page switch");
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
        if (parentId is not null && IsRemoteReadOnly(parentId)) return "";
        var op = Ops.CreatePage(parentId, Workspace.Blocks.KeyAtEnd(parentId));
        Editor.Commit([op], "New page");
        if (parentId is not null) Sidebar.Reveal(op.Block.Id);
        Sidebar.Refresh();
        OpenPage(op.Block.Id);
        return op.Block.Id;
    }

    [RelayCommand] private void NewPage() => CreatePage();

    /// <summary>Creates a full-page database whose first view is <paramref name="viewType"/> and opens it.</summary>
    public string? CreateDatabase(string? parentId, string viewType)
    {
        if (parentId is not null && IsRemoteReadOnly(parentId)) return null;
        try
        {
            var info = Skalda.Core.Content.DatabaseKit.Create(Workspace, Editor, parentId, Workspace.Blocks.KeyAtEnd(parentId), "", viewType);
            if (parentId is not null) Sidebar.Reveal(info.DatabaseId);
            Sidebar.Refresh();
            OpenPage(info.DatabaseId);
            return info.DatabaseId;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            ShowError(ex.Message);
            return null;
        }
    }

    [RelayCommand] private void NewDatabase(string viewType) => CreateDatabase(null, viewType);

    /// <summary>Shows the template gallery and creates the chosen template (under <paramref name="parentId"/>), then opens it.</summary>
    public async Task<string?> CreateFromTemplateAsync(string? parentId = null)
    {
        var id = await Dialogs.ChooseTemplateAsync(Skalda.Core.Content.StarterTemplates.All);
        if (id is null) return null;
        return CreateFromTemplate(id, parentId);
    }

    public string? CreateFromTemplate(string templateId, string? parentId = null)
    {
        if (parentId is not null && IsRemoteReadOnly(parentId)) return null;
        try
        {
            var page = Skalda.Core.Content.StarterTemplates.Create(Workspace, Editor, templateId, parentId);
            if (parentId is not null) Sidebar.Reveal(page);
            Sidebar.Refresh();
            OpenPage(page);
            return page;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            Skalda.Core.Diagnostics.Log.Error($"Creating template {templateId} failed", ex);
            ShowError(ex.Message);
            return null;
        }
    }

    [RelayCommand] private Task NewFromTemplate() => CreateFromTemplateAsync();

    /// <summary>Adds the "Skalda examples" section to this vault and opens its welcome page.</summary>
    public Skalda.Core.Content.DemoContent.Result? AddExamplePages()
    {
        try
        {
            var r = Skalda.Core.Content.DemoContent.Create(Workspace, Editor);
            Sidebar.Refresh();
            Sidebar.Reveal(r.WelcomeId);
            OpenPage(r.WelcomeId);
            return r;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            Skalda.Core.Diagnostics.Log.Error("Adding the example pages failed", ex);
            ShowError(ex.Message);
            return null;
        }
    }

    internal bool IsRemoteReadOnly(string pageId) =>
        Tabs.Any(t => t.PageId == pageId && t.IsRemoteReadOnly) ||
        P2P.GetRemoteInfoForPage(pageId) is { AccessLevel: Skalda.Core.P2P.ShareAccessLevel.ReadOnly };

    public void DeletePage(string pageId)
    {
        if (IsRemoteReadOnly(pageId)) return;
        if (Workspace.Blocks.Get(pageId) is null) return;
        Editor.Commit([new DeleteBlock(pageId)], "Delete page");
    }

    public void ToggleFavorite(string pageId)
    {
        if (IsRemoteReadOnly(pageId)) return;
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
        if (IsRemoteReadOnly(pageId)) return;
        var meta = Workspace.Blocks.GetPageMeta(pageId);
        if (meta is null) return;
        var name = await Dialogs.PromptAsync(L.T("dialog.renamePage"), meta.Title);
        if (name is null) return;
        name = name.Trim();
        if (!IsRemoteReadOnly(pageId) && name != meta.Title) Editor.Commit([new SetPageMeta(pageId, meta with { Title = name })], "Rename page");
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
        tab.Detach();
        if (SelectedTab == tab || SelectedTab is null)
            SelectedTab = Tabs.Count == 0 ? null : Tabs[Math.Min(idx, Tabs.Count - 1)];
        OnPropertyChanged(nameof(HasNoTabs));
        SaveSettings();
    }

    /// <summary>
    /// Opens a page in the current tab (a plain click on a page link): the tab now shows the target. When the target already has
    /// a tab, that tab is selected instead (one tab per page).
    /// </summary>
    public void NavigateCurrentTab(string pageId)
    {
        AutoSave.FlushNow("page switch");
        if (Workspace.Blocks.Get(pageId) is not { IsPageLike: true }) return;
        var current = SelectedTab;
        if (current is null || current.PageId == pageId || Tabs.Any(t => t.PageId == pageId)) { OpenPage(pageId); return; }
        var idx = Tabs.IndexOf(current);
        current.Editor.FlushPending();
        var tab = new PageTabViewModel(this, pageId);
        Tabs.Insert(idx + 1, tab);
        SelectedTab = tab;
        Tabs.Remove(current);
        current.Detach();
        Sidebar.Reveal(pageId);
        SaveSettings();
    }

    /// <summary>Puts the page's link (skalda://page/&lt;id&gt;) on the clipboard; pasted into a page it becomes a live mention.</summary>
    public void CopyPageLink(string pageId)
    {
        Dialogs.CopyText(Skalda.Core.Model.PageLinks.ToUri(pageId));
        ShowInfo(L.T("link.copied"));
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

    private bool CanUndo() => SelectedTab?.IsRemoteReadOnly != true && (Editor.CanUndo || Tabs.Any(t => t.Editor.HasPending));
    private bool CanRedo() => SelectedTab?.IsRemoteReadOnly != true && Editor.CanRedo;

    private void RunHistory(Func<bool> action)
    {
        if (SelectedTab?.IsRemoteReadOnly == true) return;
        FlushAllEditors(); // typing not yet committed becomes its own undo step first
        try { action(); }
        catch (InvalidOperationException ex) { ShowError(L.T("error.undoRedo", ex.Message)); }
    }

    // ------------------------------------------------------------------ misc

    [RelayCommand] private void ToggleSidebar() => IsSidebarOpen = !IsSidebarOpen;

    [RelayCommand]
    private void SetTheme(string theme)
    {
        if (theme is AppSettings.ThemeSystem or AppSettings.ThemeLight or AppSettings.ThemeDark) Theme = theme;
    }

    private bool _firewallNoticeShown;

    [RelayCommand]
    private void DismissError()
    {
        IsFirewallNotice = false;
        ErrorMessage = null;
    }

    public void ShowError(string message)
    {
        IsFirewallNotice = false;
        IsNoticeInfo = false;
        ErrorMessage = message;
    }

    /// <summary>A non-error notice (e.g. an import summary) in the same bar.</summary>
    public void ShowInfo(string message)
    {
        IsFirewallNotice = false;
        IsNoticeInfo = true;
        ErrorMessage = message;
    }

    /// <summary>A calm, auto-hiding Windows Firewall reminder with a persistent "Don't ask again" action.</summary>
    public void ShowFirewallNotice(string message)
    {
        IsNoticeInfo = true;
        IsFirewallNotice = true;
        ErrorMessage = message;
    }

    [ObservableProperty] public partial bool IsNoticeInfo { get; set; }
    [ObservableProperty] public partial bool IsFirewallNotice { get; set; }

    // ------------------------------------------------------------------ import / export

    public static readonly string[] ImportExtensions = [".zip", ".md", ".csv", ".html", ".json"];

    /// <summary>Asks for an export file (Notion .zip/.md/.csv/.html, Skalda .zip, Notion API .json) and imports it.</summary>
    [RelayCommand]
    private async Task Import()
    {
        var path = await Dialogs.PickFileAsync(L.T("dialog.import.title"), ImportExtensions);
        if (path is not null) ImportFrom(path);
    }

    [RelayCommand]
    private async Task ImportFolder()
    {
        var path = await Dialogs.PickFolderAsync(L.T("dialog.importFolder.title"));
        if (path is not null) ImportFrom(path);
    }

    /// <summary>
    /// Imports into the workspace root as one undoable step and opens the first imported page. The format is
    /// detected: a Skalda export (skalda.json), Notion API JSON, or a Notion Markdown/CSV/HTML export.
    /// </summary>
    public Skalda.Core.NotionCompat.ImportResult? ImportFrom(string path)
    {
        FlushAllEditors();
        try
        {
            Skalda.Core.NotionCompat.ImportResult result;
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                result = Skalda.Core.NotionCompat.NotionApi.Import(Workspace, Editor, File.ReadAllText(path));
            else if (IsSkaldaExport(path))
                result = Skalda.Core.NotionCompat.SkaldaJson.Import(Workspace, Editor, path);
            else
                result = new Skalda.Core.NotionCompat.NotionImporter(Workspace, Editor).Import(path);

            Sidebar.Refresh();
            if (result.RootIds.Count > 0) OpenPage(result.RootIds[0]);
            var summary = L.T("import.summary", L.Plural("count.pages", result.Pages), L.Plural("count.databases", result.Databases), L.Plural("count.rows", result.Rows), L.Plural("count.files", result.Files));
            if (result.Warnings.Count > 0) summary += " " + L.T("import.warnings", result.Warnings.Count, string.Join("; ", result.Warnings.Take(3)));
            ShowInfo(summary);
            return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException
                                       or InvalidOperationException or ArgumentException)
        {
            ShowError(L.T("error.importFailed", ex.Message));
            return null;
        }
    }

    private static bool IsSkaldaExport(string path)
    {
        if (Directory.Exists(path)) return File.Exists(Path.Combine(path, "skalda.json"));
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var zip = System.IO.Compression.ZipFile.OpenRead(path);
            return zip.GetEntry("skalda.json") is not null;
        }
        catch (InvalidDataException) { return false; }
    }

    // ------------------------------------------------------------------ Markdown (.md) import and export

    public static readonly string[] MarkdownExtensions = [".md", ".markdown"];

    /// <summary>Asks for one or more .md files and imports them into the workspace root.</summary>
    [RelayCommand]
    private async Task ImportMarkdownFiles()
    {
        var files = await Dialogs.PickFilesAsync(L.T("md.pickFiles"), MarkdownExtensions);
        if (files.Count > 0) ImportMarkdown(files);
    }

    /// <summary>Asks for a folder of Markdown notes and imports it with its sub-folders (the hierarchy is kept).</summary>
    [RelayCommand]
    private async Task ImportMarkdownFolder()
    {
        var folder = await Dialogs.PickFolderAsync(L.T("md.pickFolder"));
        if (folder is not null) ImportMarkdown([folder]);
    }

    /// <summary>True when a drop holds something the Markdown import takes (an .md file or a folder).</summary>
    public static bool CanImportMarkdown(IEnumerable<string> paths) =>
        paths.Any(p => Directory.Exists(p) || File.Exists(p) && Skalda.Core.Markdown.MarkdownImportService.IsMarkdownFile(p));

    /// <summary>
    /// Imports .md files and folders (picked, or dropped from Explorer) as one undoable step, under <paramref name="parentId"/>
    /// (the workspace root when null), then opens the first imported page and reports what was imported.
    /// </summary>
    public Skalda.Core.NotionCompat.ImportResult? ImportMarkdown(IReadOnlyList<string> paths, string? parentId = null)
    {
        if (parentId is not null && IsRemoteReadOnly(parentId)) return null;
        FlushAllEditors();
        try
        {
            var result = new Skalda.Core.Markdown.MarkdownImportService(Workspace, Editor).ImportPaths(paths, parentId);
            Sidebar.Refresh();
            if (parentId is not null) Sidebar.Reveal(result.RootIds[0]);
            OpenPage(result.RootIds[0]);
            var summary = L.T("md.imported", L.Plural("count.pages", result.Pages), L.Plural("count.files", result.Files));
            if (result.Warnings.Count > 0) summary += " " + L.T("md.warnings", result.Warnings.Count, string.Join("; ", result.Warnings.Take(3)));
            ShowInfo(summary);
            return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Skalda.Core.Diagnostics.Log.Warning("Markdown import failed", ex);
            ShowError(L.T("error.importFailed", ex.Message));
            return null;
        }
    }

    private string SuggestedName(string pageId) =>
        Skalda.Core.Markdown.MarkdownExportService.SafeFileName(Workspace.Blocks.GetTitle(pageId) is { Length: > 0 } t ? t : L.T("common.untitled"));

    /// <summary>
    /// "Export to Markdown (.md)" of one page: a page without pictures or files is saved as one .md file; for a page with some the
    /// user picks a .zip or a folder (the .md plus <c>assets/</c>), or a single .md without them.
    /// </summary>
    public async Task<string?> ExportPageMarkdownAsync(string pageId)
    {
        if (Workspace.Blocks.Get(pageId) is not { IsPageLike: true }) return null;
        FlushAllEditors();
        var name = SuggestedName(pageId);
        if (!new Skalda.Core.Markdown.MarkdownExportService(Workspace).UsesAssets(pageId, includeSubpages: false))
        {
            var file = await Dialogs.PickSaveFileAsync(L.T("md.exportTitle"), name, ".md");
            return file is null ? null : ExportMarkdown(pageId, file, includeSubpages: false);
        }
        var choice = await Dialogs.ChooseAsync(L.T("md.exportChooseAssets"),
            [("zip", L.T("md.asZip")), ("folder", L.T("md.asFolder")), ("md", L.T("md.asTextOnly"))]);
        switch (choice)
        {
            case "zip":
                var zip = await Dialogs.PickSaveFileAsync(L.T("md.exportTitle"), name, ".zip");
                return zip is null ? null : ExportMarkdown(pageId, zip, includeSubpages: false);
            case "folder":
                var folder = await Dialogs.PickFolderAsync(L.T("md.exportFolder"));
                return folder is null ? null : ExportMarkdown(pageId, Path.Combine(folder, name), includeSubpages: false);
            case "md":
                var md = await Dialogs.PickSaveFileAsync(L.T("md.exportTitle"), name, ".md");
                return md is null ? null : ExportMarkdown(pageId, md, includeSubpages: false, textOnly: true);
            default: return null;
        }
    }

    /// <summary>A page with all its subpages ("export section"): a .zip or a folder of .md files with <c>assets/</c>.</summary>
    public async Task<string?> ExportSectionMarkdownAsync(string pageId)
    {
        if (Workspace.Blocks.Get(pageId) is not { IsPageLike: true }) return null;
        FlushAllEditors();
        var output = await AskMarkdownTarget(SuggestedName(pageId));
        return output is null ? null : ExportMarkdown(pageId, output, includeSubpages: true);
    }

    /// <summary>Every page of the workspace as a tree of .md files (Settings → Storage).</summary>
    [RelayCommand]
    public async Task<string?> ExportWorkspaceMarkdown()
    {
        FlushAllEditors();
        var output = await AskMarkdownTarget(Skalda.Core.Markdown.MarkdownExportService.SafeFileName(VaultName.Length > 0 ? VaultName : "Skalda"));
        if (output is null) return null;
        try
        {
            var r = new Skalda.Core.Markdown.MarkdownExportService(Workspace).ExportWorkspace(output);
            ShowInfo(L.T("md.exported", r.Path, L.Plural("count.pages", r.Pages + r.Databases), L.Plural("count.files", r.Files)));
            return r.Path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Skalda.Core.Diagnostics.Log.Warning("Markdown export failed", ex);
            ShowError(L.T("error.exportFailed", ex.Message));
            return null;
        }
    }

    private async Task<string?> AskMarkdownTarget(string name)
    {
        var choice = await Dialogs.ChooseAsync(L.T("md.exportChoose"), [("zip", L.T("md.asZip")), ("folder", L.T("md.asFolder"))]);
        if (choice == "zip") return await Dialogs.PickSaveFileAsync(L.T("md.exportTitle"), name, ".zip");
        if (choice != "folder") return null;
        var folder = await Dialogs.PickFolderAsync(L.T("md.exportFolder"));
        return folder is null ? null : Path.Combine(folder, name);
    }

    /// <summary>Writes the Markdown export of a page (a .md file, a folder or a .zip) and reports where it went.</summary>
    public string? ExportMarkdown(string pageId, string output, bool includeSubpages, bool textOnly = false)
    {
        try
        {
            var r = new Skalda.Core.Markdown.MarkdownExportService(Workspace).ExportPage(pageId, output, includeSubpages, textOnly);
            ShowInfo(L.T("md.exported", r.Path, L.Plural("count.pages", r.Pages + r.Databases), L.Plural("count.files", r.Files)));
            return r.Path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Skalda.Core.Diagnostics.Log.Warning("Markdown export failed", ex);
            ShowError(L.T("error.exportFailed", ex.Message));
            return null;
        }
    }

    public static IReadOnlyList<(string Id, string Label, string Extension)> ExportFormats =>

    [
        ("markdown", L.T("export.markdown"), ".zip"),
        ("html", L.T("export.html"), ".zip"),
        ("skalda", L.T("export.skalda"), ".zip"),
        ("notion-api", L.T("export.notionApi"), ".json"),
    ];

    /// <summary>Asks where to save and exports a page (with its subpages) or a database.</summary>
    public async Task ExportPageAsync(string pageId, string format)
    {
        var fmt = ExportFormats.FirstOrDefault(f => f.Id == format);
        if (fmt.Id is null || Workspace.Blocks.Get(pageId) is null) return;
        FlushAllEditors();
        var title = Workspace.Blocks.GetTitle(pageId);
        var path = await Dialogs.PickSaveFileAsync(L.T("dialog.export.title"), (title.Length == 0 ? L.T("common.untitled") : title) + (format == "skalda" ? L.T("export.skaldaSuffix") : ""), fmt.Extension);
        if (path is not null) ExportPage(pageId, format, path);
    }

    public string? ExportPage(string pageId, string format, string path)
    {
        try
        {
            string written;
            switch (format)
            {
                case "markdown": written = new Skalda.Core.NotionCompat.MarkdownExporter(Workspace).Export([pageId], path).Path; break;
                case "html": written = new Skalda.Core.NotionCompat.HtmlExporter(Workspace).Export([pageId], path).Path; break;
                case "skalda": written = Skalda.Core.NotionCompat.SkaldaJson.Export(Workspace, [pageId], path).Path; break;
                case "notion-api":
                    var json = Workspace.Blocks.Get(pageId)?.Type == BlockTypes.Database
                        ? Skalda.Core.NotionCompat.NotionApi.ExportDatabase(Workspace, pageId)
                        : Skalda.Core.NotionCompat.NotionApi.ExportPage(Workspace, pageId);
                    File.WriteAllText(path, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    written = path;
                    break;
                default: return null;
            }
            ShowInfo(L.T("export.done", written));
            return written;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError(L.T("error.exportFailed", ex.Message));
            return null;
        }
    }

    public static readonly string[] DatabaseImportExtensions = [".zip", ".csv", ".json", ".xlsx"];

    /// <summary>Imports a standalone database (.skaldadb.zip, Notion .zip, CSV, JSON, .xlsx) with an interactive column mapping dialog.</summary>
    [RelayCommand]
    public async Task<string?> ImportDatabaseAsync(string? parentId = null)
    {
        var path = await Dialogs.PickFileAsync(L.T("dbx.pickImportTitle"), DatabaseImportExtensions);
        if (path is null) return null;
        return await ImportDatabaseFromFileAsync(path, parentId);
    }

    public async Task<string?> ImportDatabaseFromFileAsync(string path, string? parentId = null)
    {
        FlushAllEditors();
        DatabaseImportPreview preview;
        try
        {
            preview = DatabaseTransferService.InspectImport(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        {
            ShowError(L.T("error.importFailed", ex.Message));
            return null;
        }

        var existingDbs = AllDatabases();
        var mappingVm = new DatabaseImportMappingViewModel(preview, existingDbs, CanTransferTableAttachments);
        var options = await Dialogs.ShowDatabaseImportMappingAsync(mappingVm);
        if (options is null) return null;

        var res = ExecuteDatabaseImport(preview, options, parentId);
        return res?.DatabaseId;
    }

    public DatabaseImportResult? ExecuteDatabaseImport(DatabaseImportPreview preview, DatabaseImportOptions options, string? parentId = null)
    {
        FlushAllEditors();
        try
        {
            var result = DatabaseTransferService.ExecuteImport(Workspace, Editor, preview, options, parentId);
            Sidebar.Refresh();
            if (parentId is not null) Sidebar.Reveal(result.DatabaseId);
            OpenPage(result.DatabaseId);
            var summary = L.T("dbx.imported", result.DatabaseTitle, L.Plural("count.rows", result.Rows), L.Plural("count.files", result.Files));
            if (result.Warnings.Count > 0) summary += $" ({string.Join("; ", result.Warnings.Take(2))})";
            ShowInfo(summary);
            return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError(L.T("error.importFailed", ex.Message));
            return null;
        }
    }

    /// <summary>Exports one database (structure, rows and optionally attached table files) via the export options dialog.</summary>
    public async Task<string?> ExportDatabaseAsync(string databaseId)
    {
        if (Workspace.Blocks.Get(databaseId) is not { Type: BlockTypes.Database }) return null;
        FlushAllEditors();
        var title = Workspace.Blocks.GetTitle(databaseId);
        var displayTitle = title.Length == 0 ? L.T("common.untitled") : title;

        var options = await Dialogs.ShowDatabaseExportAsync(displayTitle, CanTransferTableAttachments);
        if (options is null) return null;

        var safeTitle = Skalda.Core.Markdown.MarkdownExportService.SafeFileName(displayTitle);
        var (suggested, ext) = options.Format switch
        {
            DatabaseExportFormat.SkaldaPackage => (safeTitle + ".skaldadb", ".zip"),
            DatabaseExportFormat.NotionZip => (safeTitle + "-notion", ".zip"),
            DatabaseExportFormat.Csv => (safeTitle, ".csv"),
            DatabaseExportFormat.Json => (safeTitle, ".json"),
            DatabaseExportFormat.Excel => (safeTitle, ".xlsx"),
            _ => (safeTitle, ".zip"),
        };

        var savePath = await Dialogs.PickSaveFileAsync(L.T("dbx.exportTitle"), suggested, ext);
        if (savePath is null) return null;
        if (options.Format == DatabaseExportFormat.SkaldaPackage && !savePath.EndsWith(".skaldadb.zip", StringComparison.OrdinalIgnoreCase))
        {
            savePath = savePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? savePath[..^4] + ".skaldadb.zip"
                : savePath + ".skaldadb.zip";
        }
        return ExportDatabase(databaseId, savePath, options)?.Path;
    }

    public DatabaseExportResult? ExportDatabase(string databaseId, string path, DatabaseExportOptions options)
    {
        FlushAllEditors();
        try
        {
            var res = DatabaseTransferService.Export(Workspace, databaseId, path, options);
            ShowInfo(L.T("dbx.exported", res.Path, L.Plural("count.rows", res.Rows), L.Plural("count.files", res.Files)));
            return res;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowError(L.T("error.exportFailed", ex.Message));
            return null;
        }
    }

    /// <summary>Settings → Storage: lets the user choose a database to export and opens the export dialog.</summary>
    [RelayCommand]
    public async Task ExportAnyDatabaseAsync()
    {
        var dbs = AllDatabases();
        if (dbs.Count == 0) { ShowInfo(L.T("dbx.noDatabases")); return; }
        var id = dbs.Count == 1 ? dbs[0].Id : await Dialogs.ChooseAsync(L.T("dbx.chooseDatabase"), dbs);
        if (id is not null) await ExportDatabaseAsync(id);
    }

    public IReadOnlyList<(string Id, string Label)> AllDatabases()
    {
        var list = new List<(string Id, string Label)>();
        void Walk(string? parentId)
        {
            foreach (var b in Workspace.Blocks.GetChildren(parentId))
            {
                if (b.Type == BlockTypes.Database)
                {
                    var t = Workspace.Blocks.GetTitle(b.Id);
                    list.Add((b.Id, t.Length == 0 ? L.T("common.untitled") : t));
                }
                else if (b.Type == BlockTypes.Page)
                {
                    Walk(b.Id);
                }
            }
        }
        Walk(null);
        return list;
    }

    [RelayCommand]
    private async Task OpenVault()
    {
        var path = await Dialogs.PickFolderAsync(L.T("dialog.openVault.title"));
        if (path is null) return;
        if (!Vault.Exists(path) && Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
        {
            ShowError(L.T("error.notVault"));
            return;
        }
        SwitchVault(path);
    }

    [RelayCommand]
    private void SwitchVault(string path)
    {
        if (string.Equals(StoragePathHelper.Normalize(path), StoragePathHelper.Normalize(VaultPath), StringComparison.OrdinalIgnoreCase)) return;
        SaveSettings();
        SaveSessionNow();
        VaultSwitchRequested?.Invoke(this, path);
    }

    /// <summary>The change being applied while views refresh after a commit (null for any other refresh).</summary>
    public ChangeSet? CurrentChange { get; private set; }

    private void TryAutoOpenPendingRemoteSection(string sectionPageId)
    {
        if (string.IsNullOrEmpty(sectionPageId) || _disposed || !Workspace.IsOpen) return;
        if (Workspace.Blocks.Get(sectionPageId) is { IsPageLike: true } && P2P.ConsumePendingAutoOpenSection(sectionPageId))
            OpenPage(sectionPageId);
    }

    // A table refresh replaces the active TextBox. Keep writing through the editor, but
    // defer rebuilding this window until the user finishes editing the cell.
    private bool _savingFocusedCell;
    private ChangeSet? _focusedCellChange;

    internal void SaveFocusedCell(Action write)
    {
        _savingFocusedCell = true;
        try { write(); }
        finally { _savingFocusedCell = false; }
    }

    internal void FinishFocusedCell()
    {
        if (_focusedCellChange is not { } change) return;
        _focusedCellChange = null;
        if (!_disposed && Workspace.IsOpen) OnWorkspaceChanged(Workspace, change);
    }

    private void OnWorkspaceChanged(object? sender, ChangeSet change)
    {
        if (_savingFocusedCell)
        {
            _focusedCellChange = change;
            return;
        }
        CurrentChange = change;
        AutoSave.ReportSaved(); // edits committed at once (cells, drag and drop, covers…) show up in the indicator too
        try
        {
            Sidebar.Refresh();
            foreach (var tab in Tabs.ToList())
            {
                if (!tab.Refresh()) CloseTab(tab); // trashed or purged
            }
            if (Trash.IsOpen) Trash.Refresh();
            foreach (var pid in change.Pages)
                TryAutoOpenPendingRemoteSection(pid);
        }
        finally
        {
            CurrentChange = null;
            if (IsSmbVault) QueueBackgroundSmbSync();
        }
    }

    /// <summary>The appearance preferences (window material, gradient theme); the window re-applies them on <see cref="AppearanceChanged"/>.</summary>
    public AppearanceSettings Appearance => _settings.Appearance;

    /// <summary>Raised after any change of the window material or the gradient theme (also while a color is being dragged: live preview).</summary>
    public event EventHandler? AppearanceChanged;

    public void NotifyAppearanceChanged() => AppearanceChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Raised when the user selects a new application icon color skin (paper, walnut, cranberry, ochre, moss, slate).</summary>
    public event EventHandler<string>? AppIconThemeChanged;

    public void NotifyAppIconThemeChanged(string themeId) => AppIconThemeChanged?.Invoke(this, Skalda.Core.Theming.AppIconThemes.Normalize(themeId));

    internal void RefreshOpenDatabasesCalendar()
    {
        foreach (var tab in Tabs)
        {
            tab.Database?.Refresh();
            foreach (var b in tab.Editor.AllBlocks())
                b.Database?.Refresh();
        }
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
        RequestSessionSave();
        try { _store.Save(_settings); }
        catch (IOException) { /* settings are a convenience; never fail the UI over them */ }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Commits buffered typing in every open page.</summary>
    public void FlushAllEditors()
    {
        if (_disposed || !Workspace.IsOpen) return;
        foreach (var t in Tabs.ToList())
        {
            if (t.HasPendingTitleEdit)
                t.CommitTitleLive();
            else if (t.IsEditingTitle)
                t.CommitTitle();
            t.Editor.FlushPending();
        }
    }

    // ------------------------------------------------------------------ language and layout

    /// <summary>Raised after every text that view models hold was re-translated (views that build text in code rebuild).</summary>
    public event EventHandler? LocalizationRefreshed;

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_initializing) return;
        FlushAllEditors();
        StorageStatus = StorageStatusText();
        OnPropertyChanged(nameof(StorageIndicatorText));
        OnPropertyChanged(nameof(StorageIndicatorTooltip));
        Settings.NotifyStorageChanged();
        Identity.Reload();
        Sidebar.Refresh();
        foreach (var tab in Tabs.ToList()) tab.RefreshLocalization();
        if (Trash.IsOpen) Trash.Refresh();
        if (Search.IsOpen) Search.Run();
        Settings.RefreshLocalized();
        LocalizationRefreshed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Feeds the window size (DIPs) and display scale to the layout manager.</summary>
    public void UpdateViewport(double widthDip, double heightDip, double dpiScale)
    {
        Layout.Update(widthDip, heightDip, dpiScale);
    }

    // ------------------------------------------------------------------ backups

    /// <summary>Writes a backup now and reports the result in the notice bar.</summary>
    public string? BackupNow()
    {
        FlushAllEditors();
        try
        {
            var path = BackupService.Run(Workspace, _settings.Backup, DateTime.UtcNow);
            SaveSettings();
            if (path is not null) ShowInfo(L.T("sto.backupDone", path));
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError(L.T("sto.backupFailed", ex.Message));
            return null;
        }
    }

    /// <summary>Runs the scheduled backup if it is due. The window calls this a few seconds after start.</summary>
    public bool RunAutoBackupIfDue()
    {
        if (!BackupService.IsDue(_settings.Backup, DateTime.UtcNow)) return false;
        return BackupNow() is not null;
    }

    private bool _disposed;
    private bool _preparedForClose;

    public bool IsDisposed => _disposed;

    /// <summary>
    /// Synchronously flushes all buffered edits and settings while SQLite is still open,
    /// then detaches every open tab, editor, and AutoSave source BEFORE UI teardown or Vault disposal.
    /// </summary>
    public void PrepareForCloseOrSwitch(string reason = "close")
    {
        if (_preparedForClose || _disposed) return;
        Identity.Stop();
        if (Workspace.IsOpen)
        {
            AutoSave.FlushNow(reason);
            FlushAllEditors();
            SaveSettings();
            _sessionSaver.Dispose();
            SaveSessionNow();
        }
        else
        {
            _sessionSaver.Dispose();
        }
        _focusedCellChange = null;
        AutoSave.Shutdown(reason);
        if (Workspace.IsOpen) Workspace.Vault.Checkpoint();
        // Stop P2P host, mDNS, and active sessions BEFORE Workspace.Dispose() so port 47820 is released
        // and no incoming P2P callbacks touch a disposed SQLite Vault.
        P2P.Coordinator.LocalSectionForkProvider = null;
        P2P.Coordinator.LocalSectionTreeProvider = null;
        _crdtBridge.Dispose();
        try { Task.Run(() => P2P.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(2)); } catch { }
        foreach (var tab in Tabs.ToList())
            tab.Detach();
        _preparedForClose = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        PrepareForCloseOrSwitch("close");
        _crdtBridge.Dispose();
        _smbHeartbeatTimer?.Dispose();
        _smbHeartbeatTimer = null;
        Workspace.Vault.StorageProvider.StatusChanged -= OnStorageProviderStatusChanged;
        _loc.LanguageChanged -= OnLanguageChanged;
        _disposed = true;

        Workspace.Changed -= OnWorkspaceChanged;
        Workspace.Dispose();
    }
}
