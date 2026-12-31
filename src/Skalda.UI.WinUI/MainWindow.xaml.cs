using System.ComponentModel;
using Skalda.Core.Localization;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels.Layout;
using Skalda.UI.WinUI.Services;
using Skalda.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;

namespace Skalda.UI.WinUI;

/// <summary>The shell window. All logic lives in <see cref="MainViewModel"/>; this class wires input and visuals.</summary>
public sealed partial class MainWindow : Window
{
    private const string DragFormatPrefix = "skalda-page:";
    private bool _resizing;
    private double _resizeStartX, _resizeStartWidth;
    private bool _syncingTabs;
    private (string SectionId, string SectionTitle)? _pendingShareAfterSignIn;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _autoBackupTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _prewarmTimer;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _toastAutoHideTimer;
    private Action<string, string>? _onShareDialogRequested;
    private Action? _onNetworkPanelRequested;
    private EventHandler? _onIdentityReloaded;
    private Action? _onOpenAccountSwitcherRequested;
    private Action<string>? _onCopyTextRequested;
    private Action<string, string>? _onShareNearbyRequested;
    private Action<string, string>? _onOpenRemotePageRequested;
    private Action<string, string>? _onSaveRemoteCopyRequested;
    private Action<Skalda.Core.P2P.IncomingShareInvite>? _onShareInviteReceived;
    private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _onIncomingInvitesChanged;
    private Action<Skalda.Core.P2P.PendingAccessRequest>? _onAccessRequested;
    private EventHandler? _onAnimationConfigChanged;

    private async Task ShowShareDialogAsync(string? sectionId = null, string? sectionTitle = null)
    {
        if (_windowClosed || RootGrid.XamlRoot is null) return;
        var targetId = sectionId ?? ViewModel.SelectedTab?.PageId;
        var targetTitle = sectionTitle;
        if (string.IsNullOrWhiteSpace(targetTitle) && !string.IsNullOrEmpty(targetId))
        {
            var metaTitle = ViewModel.Workspace.Blocks.GetPageMeta(targetId)?.Title;
            targetTitle = !string.IsNullOrWhiteSpace(metaTitle)
                ? metaTitle
                : ViewModel.Tabs.FirstOrDefault(t => t.PageId == targetId)?.Title;
        }
        try
        {
            await Services.DialogService.RunExclusiveAsync(RootGrid.XamlRoot, async () =>
            {
                if (_windowClosed || RootGrid.XamlRoot is null) return false;
                var dlg = new Views.ShareDialog(
                    ViewModel.P2P,
                    targetId,
                    targetTitle,
                    RootGrid.XamlRoot,
                    ResolvedElementTheme,
                    main: ViewModel);
                await dlg.ShowAsync();
                if (dlg.SignInClicked && !ViewModel.P2P.IsAuthenticated && !string.IsNullOrEmpty(targetId))
                    _pendingShareAfterSignIn = (targetId, targetTitle ?? L.T("common.untitled"));
                return true;
            }, false);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Unified network panel failed", ex);
        }
    }

    private void RailP2P_Click(object sender, RoutedEventArgs e)
    {
        if (_windowClosed) return;
        _ = ShowShareDialogAsync(ViewModel.SelectedTab?.PageId, ViewModel.SelectedTab?.Title);
    }

    internal MainWindow(MainViewModel viewModel, DialogService dialogs, LaunchOptions? options = null)
    {
        ViewModel = viewModel;
        var initialDark = Services.SystemThemeService.ResolveIsDark(viewModel.Theme);
        Helpers.PageSurface.SetTheme(initialDark);
        Helpers.PageSurface.Register();
        InitializeComponent();
        dialogs.Attach(this);
        _options = options ?? new LaunchOptions(null, null);
        if (AdaptiveLayoutManager.TryParseViewport(_options.Viewport, out var vw, out var vh, out var vs)) _simulated = (vw, vh, vs);

        SetUpTitleBar();
        Services.AppIconService.ApplyToWindow(AppWindow, ViewModel.Appearance.AppIconTheme);
        SetInitialSize();

        // Ctrl+\ toggles the sidebar. VK_OEM_5 (220) has no VirtualKey name and KeyboardAccelerator does not
        // match it reliably, so it is handled as a raw key press (even if a child already handled it).
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), handledEventsToo: true);
        // Any click outside an open editor '+' / '/' picker (including chrome, sidebar, cover or blank sheet) dismisses it immediately.
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_DismissPickersOnOutsidePress), handledEventsToo: true);
        SyncSidebarColumnImmediate();

        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Search.PropertyChanged += Search_PropertyChanged;
        // overlays open with a fade + spring pop and fade out before they collapse; caption non-client regions update immediately
        void SettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ViewModel.Settings.IsOpen)) SyncSettingsOverlay();
        }
        void TrashChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ViewModel.Trash.IsOpen)) SyncTrashOverlay();
        }
        ViewModel.Settings.PropertyChanged += SettingsChanged;
        ViewModel.Trash.PropertyChanged += TrashChanged;
        SettingsOverlay.Visibility = ViewModel.Settings.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        TrashOverlay.Visibility = ViewModel.Trash.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        SearchOverlay.Visibility = ViewModel.Search.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        RootGrid.ActualThemeChanged += (_, _) =>
        {
            SyncThemeVisuals();
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!_windowClosed) SyncThemeVisuals();
            });
        };
        Services.SystemThemeService.SystemThemeChanged += OnSystemThemeChanged;
        void AppearanceChanged(object? sender, EventArgs e) => ApplyAppearance();
        ViewModel.AppearanceChanged += AppearanceChanged;
        ViewModel.AppIconThemeChanged += OnAppIconThemeChanged;
        L.Service.LanguageChanged += OnLanguageChanged;
        ApplyFlowDirection();
        ApplyTheme();
        PrepareTabStripBeforeFirstFrame();
        ApplyAppearance();
        SyncSelectedTab();
        InitPageHost();
        // The profile card opens the account switcher (Windows 11 Start menu style);
        // RailP2PButton opens the unified Concept A "Nearby / Network" panel via RailP2P_Click.
        ProfileButton.Flyout = Views.AccountSwitcher.Create(ViewModel.Identity);
        _onShareDialogRequested = (sectionId, sectionTitle) =>
        {
            DispatcherQueue.TryEnqueue(() => _ = ShowShareDialogAsync(sectionId, sectionTitle));
        };
        ViewModel.ShareDialogRequested += _onShareDialogRequested;
        _onNetworkPanelRequested = () =>
        {
            DispatcherQueue.TryEnqueue(() => _ = ShowShareDialogAsync(ViewModel.SelectedTab?.PageId, ViewModel.SelectedTab?.Title));
        };
        ViewModel.NetworkPanelRequested += _onNetworkPanelRequested;

        _onIdentityReloaded = (_, _) =>
        {
            if (_windowClosed) return;
            if (ViewModel.P2P.IsAuthenticated)
                ViewModel.P2P.EnsureAutoReady();
            if (_pendingShareAfterSignIn is { } pending && ViewModel.P2P.IsAuthenticated)
            {
                _pendingShareAfterSignIn = null;
                DispatcherQueue.TryEnqueue(() => _ = ShowShareDialogAsync(pending.SectionId, pending.SectionTitle));
            }
        };
        ViewModel.Identity.Reloaded += _onIdentityReloaded;

        _onOpenAccountSwitcherRequested = () =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed) return;
                ViewModel.Settings.IsOpen = false;
                ProfileButton.Flyout?.ShowAt(ProfileButton);
            });
        };
        ViewModel.P2P.OpenAccountSwitcherRequested += _onOpenAccountSwitcherRequested;

        _onCopyTextRequested = text =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed) return;
                try
                {
                    var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
                    pkg.SetText(text);
                    Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
                }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Clipboard copy failed", ex); }
            });
        };
        ViewModel.P2P.CopyTextRequested += _onCopyTextRequested;

        _onShareNearbyRequested = (sectionId, sectionTitle) =>
        {
            DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    if (_windowClosed) return;
                    ViewModel.FlushAllEditors();
                    var safeTitle = string.Concat((sectionTitle ?? "page").Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
                    if (string.IsNullOrWhiteSpace(safeTitle)) safeTitle = "page";
                    var tempDir = Path.Combine(Path.GetTempPath(), "SkaldaShare", Guid.NewGuid().ToString("N")[..8]);
                    Directory.CreateDirectory(tempDir);
                    var zipPath = Path.Combine(tempDir, $"{safeTitle}.skalda.zip");
                    await Task.Run(() => Skalda.Core.NotionCompat.SkaldaJson.Export(ViewModel.Workspace, [sectionId], zipPath));
                    if (_windowClosed) return;
                    var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
                    await Services.WindowsShareService.ShareFileAsync(hwnd, zipPath, sectionTitle ?? "Skalda", L.T("p2p.shareNearbyDesc"));
                }
                catch (Exception ex)
                {
                    if (!_windowClosed) ViewModel.ShowError(ex.Message);
                }
            });
        };
        ViewModel.P2P.ShareNearbyRequested += _onShareNearbyRequested;

        _onOpenRemotePageRequested = (secId, pageId) =>
        {
            DispatcherQueue.TryEnqueue(() => { if (!_windowClosed) ViewModel.OpenPage(pageId); });
        };
        ViewModel.P2P.OpenRemotePageRequested += _onOpenRemotePageRequested;

        _onSaveRemoteCopyRequested = (secId, pageId) =>
        {
            DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    if (_windowClosed || RootGrid.XamlRoot is null) return;
                    await Services.DialogService.RunExclusiveAsync(RootGrid.XamlRoot, async () =>
                    {
                        if (_windowClosed || RootGrid.XamlRoot is null) return false;
                        var dlg = new Views.SaveRemoteCopyDialog(ViewModel, secId, pageId, RootGrid.XamlRoot, ResolvedElementTheme);
                        await dlg.ShowAsync();
                        return true;
                    }, false);
                }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("SaveRemoteCopyDialog failed", ex); }
            });
        };
        ViewModel.P2P.SaveRemoteCopyRequested += _onSaveRemoteCopyRequested;

        _onShareInviteReceived = _ => DispatcherQueue.TryEnqueue(() => { if (!_windowClosed) SyncIncomingInviteBanner(); });
        ViewModel.P2P.Coordinator.ShareInviteReceived += _onShareInviteReceived;

        _onIncomingInvitesChanged = (_, _) => DispatcherQueue.TryEnqueue(() => { if (!_windowClosed) SyncIncomingInviteBanner(); });
        ViewModel.P2P.IncomingInvites.CollectionChanged += _onIncomingInvitesChanged;

        _onAccessRequested = req =>
        {
            DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    if (_windowClosed || RootGrid.XamlRoot is null) return;
                    if (!ViewModel.P2P.IsPendingRequestActive(req.RequestId)) return;
                    var res = await Services.DialogService.RunExclusiveAsync(RootGrid.XamlRoot, async () =>
                    {
                        if (_windowClosed || RootGrid.XamlRoot is null) return ContentDialogResult.None;
                        // Re-check inside the exclusive dialog gate: request may have been approved,
                        // declined, or expired while ShareDialog or another modal was open.
                        if (!ViewModel.P2P.IsPendingRequestActive(req.RequestId)) return ContentDialogResult.None;
                        var dark = IsResolvedDark;
                        var primaryBrush = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
                        var secondaryBrush = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
                        var contentStack = new StackPanel { Spacing = 6 };
                        contentStack.Children.Add(new TextBlock
                        {
                            Text = $"{req.Peer.DisplayName} ({req.Peer.DomainAccount ?? req.Peer.KeyFingerprint})",
                            Foreground = primaryBrush,
                            TextWrapping = TextWrapping.Wrap
                        });
                        contentStack.Children.Add(new TextBlock
                        {
                            Text = req.SectionTitle,
                            Foreground = secondaryBrush,
                            TextWrapping = TextWrapping.Wrap
                        });
                        if (req.Peer.Groups.Count > 0)
                        {
                            contentStack.Children.Add(new TextBlock
                            {
                                Text = string.Join(", ", req.Peer.Groups.Take(4)),
                                FontSize = 12,
                                Foreground = secondaryBrush,
                                TextWrapping = TextWrapping.Wrap
                            });
                        }
                        var dlg = new ContentDialog
                        {
                            XamlRoot = RootGrid.XamlRoot,
                            RequestedTheme = ResolvedElementTheme,
                            MinWidth = 480,
                            Title = L.T("p2p.incomingRequestTitle"),
                            Content = contentStack,
                            PrimaryButtonText = L.T("p2p.allowEdit"),
                            SecondaryButtonText = L.T("p2p.allowReadOnly"),
                            CloseButtonText = L.T("p2p.decline"),
                            DefaultButton = ContentDialogButton.Secondary
                        };
                        Helpers.ThemeResolver.ApplyDialogConceptA(dlg, dark);
                        dlg.Resources["ContentDialogMaxWidth"] = 580.0;
                        return await dlg.ShowAsync();
                    }, ContentDialogResult.None);
                    if (_windowClosed || !ViewModel.P2P.IsPendingRequestActive(req.RequestId)) return;
                    if (res == ContentDialogResult.Primary)
                        await ViewModel.P2P.Coordinator.ResolvePendingRequestAsync(req.RequestId, true, Skalda.Core.P2P.ShareAccessLevel.Edit);
                    else if (res == ContentDialogResult.Secondary)
                        await ViewModel.P2P.Coordinator.ResolvePendingRequestAsync(req.RequestId, true, Skalda.Core.P2P.ShareAccessLevel.ReadOnly);
                    else
                        await ViewModel.P2P.Coordinator.ResolvePendingRequestAsync(req.RequestId, false);
                }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Incoming P2P access dialog failed", ex); }
            });
        };
        ViewModel.P2P.Coordinator.AccessRequested += _onAccessRequested;
        UpdateSidebarToggleTip();
        ViewModel.Identity.PropertyChanged += Identity_PropertyChanged;
        UpdateProfileAvatar();
        Services.AnimationConfigService.Configure(ViewModel.Settings.AnimationsEnabled, ViewModel.Settings.AnimationSpeed);
        void AnimationChanged(object? sender, EventArgs e) =>
            Services.AnimationConfigService.Configure(ViewModel.Settings.AnimationsEnabled, ViewModel.Settings.AnimationSpeed);
        ViewModel.Settings.AnimationChanged += AnimationChanged;
        Views.PageView.CoverLayoutChanged += PageView_CoverLayoutChanged;
        SidebarRoot.SizeChanged += (_, e) => ClipSidebar(e.NewSize);
        AppWindow.Closing += (_, _) =>
        {
            if (_windowClosed || ViewModel.IsDisposed) return;
            ViewModel.AutoSave.FlushNow("window closing");
            ViewModel.FlushAllEditors();
        };
        Closed += (_, _) =>
        {
            ViewModel.Settings.AnimationChanged -= AnimationChanged;
            if (_autoBackupTimer is { } backup) { backup.Stop(); backup.Tick -= BackupTick; }
            if (_prewarmTimer is { } prewarm) { prewarm.Stop(); prewarm.Tick -= PrewarmTick; }
            if (_toastAutoHideTimer is { } toast) { toast.Stop(); toast.Tick -= ToastTick; }
            _autoBackupTimer = _prewarmTimer = _toastAutoHideTimer = null;
            PrepareForClose("close");
            StopSidebarWidthAnimation();
            CleanupTabScrollSubscriptions();
            DisposePageHost();
            CleanupSurfaceCaches();
            ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            ViewModel.Search.PropertyChanged -= Search_PropertyChanged;
            ViewModel.Settings.PropertyChanged -= SettingsChanged;
            ViewModel.Trash.PropertyChanged -= TrashChanged;
            ViewModel.AppearanceChanged -= AppearanceChanged;
            if (_onAnimationConfigChanged is not null) Services.AnimationConfigService.Changed -= _onAnimationConfigChanged;
            if (_onShareDialogRequested is not null) ViewModel.ShareDialogRequested -= _onShareDialogRequested;
            if (_onNetworkPanelRequested is not null) ViewModel.NetworkPanelRequested -= _onNetworkPanelRequested;
            if (_onIdentityReloaded is not null) ViewModel.Identity.Reloaded -= _onIdentityReloaded;
            if (_onOpenAccountSwitcherRequested is not null) ViewModel.P2P.OpenAccountSwitcherRequested -= _onOpenAccountSwitcherRequested;
            if (_onCopyTextRequested is not null) ViewModel.P2P.CopyTextRequested -= _onCopyTextRequested;
            if (_onShareNearbyRequested is not null) ViewModel.P2P.ShareNearbyRequested -= _onShareNearbyRequested;
            if (_onOpenRemotePageRequested is not null) ViewModel.P2P.OpenRemotePageRequested -= _onOpenRemotePageRequested;
            if (_onSaveRemoteCopyRequested is not null) ViewModel.P2P.SaveRemoteCopyRequested -= _onSaveRemoteCopyRequested;
            if (_onShareInviteReceived is not null) ViewModel.P2P.Coordinator.ShareInviteReceived -= _onShareInviteReceived;
            if (_onIncomingInvitesChanged is not null) ViewModel.P2P.IncomingInvites.CollectionChanged -= _onIncomingInvitesChanged;
            if (_onAccessRequested is not null) ViewModel.P2P.Coordinator.AccessRequested -= _onAccessRequested;
            Services.SystemThemeService.SystemThemeChanged -= OnSystemThemeChanged;
            ViewModel.AppIconThemeChanged -= OnAppIconThemeChanged;
            Views.PageView.CoverLayoutChanged -= PageView_CoverLayoutChanged;
            AppWindow.Changed -= AppWindow_Changed;
            L.Service.LanguageChanged -= OnLanguageChanged;
            ViewModel.Identity.PropertyChanged -= Identity_PropertyChanged;
            ViewModel.Dispose();
        };
        // Markdown notes and folders dragged in from Explorer (onto the sidebar or the work area) are imported as pages
        foreach (var target in new UIElement[] { SidebarRoot, WorkArea })
        {
            target.AllowDrop = true;
            target.DragOver += MarkdownDrop_DragOver;
            target.Drop += MarkdownDrop_Drop;
        }
        // minimized, or another window took the focus: write everything now (a crash or shutdown can follow)
        Activated += (_, e) =>
        {
            // (not after closing: the vault is closed by then and the flush would only log failures)
            if (e.WindowActivationState == WindowActivationState.Deactivated && !_windowClosed) ViewModel.AutoSave.FlushNow("window deactivated");
        };
        RootGrid.Loaded += (_, _) =>
        {
            // the sidebar button is the first control in the window and took the start-up focus (with a focus ring around it):
            // start in the open page instead, as before the title strip was merged
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (FocusManager.GetFocusedElement(RootGrid.XamlRoot) is not (null or Button)) return;
                var title = Descendants(PageHost).OfType<TextBox>().FirstOrDefault(t => t.Name == "TitleBox" && t.ActualWidth > 0);
                title?.Focus(FocusState.Programmatic);
            });
            if (_maximizeOnShow && AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter) presenter.Maximize();
            _maximizeOnShow = false;
            ApplyViewport();
            ApplyAppearance();
            ApplyTreeMotion();
            _onAnimationConfigChanged = (_, _) => DispatcherQueue.TryEnqueue(() => { if (!_windowClosed) ApplyTreeMotion(); });
            Services.AnimationConfigService.Changed += _onAnimationConfigChanged;
            if (ViewModel.P2P.IsAuthenticated)
                ViewModel.P2P.EnsureAutoReady();
            SyncIncomingInviteBanner();
            // A scheduled backup runs a few seconds after start so it never delays the first paint.
            _autoBackupTimer = DispatcherQueue.CreateTimer();
            _autoBackupTimer.Interval = TimeSpan.FromSeconds(5);
            _autoBackupTimer.IsRepeating = false;
            _autoBackupTimer.Tick += BackupTick;
            _autoBackupTimer.Start();
            // build the overlays' visual trees while the app is idle, so their first opening animates at once (no cold layout on frame 1)
            _prewarmTimer = DispatcherQueue.CreateTimer();
            _prewarmTimer.Interval = TimeSpan.FromMilliseconds(1200);
            _prewarmTimer.IsRepeating = false;
            _prewarmTimer.Tick += PrewarmTick;
            _prewarmTimer.Start();
            if (_options.AuditOut is not null) _ = new LayoutAuditRunner(this, ViewModel, _options.AuditOut, _simulated).RunAsync();
        };
    }

    private void BackupTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (!_windowClosed && !ViewModel.IsDisposed) ViewModel.RunAutoBackupIfDue();
    }

    private void PrewarmTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, PrewarmOverlays);

    private void ToastTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (!_windowClosed && ViewModel.HasError && (ViewModel.IsFirewallNotice || ViewModel.IsNoticeInfo))
            ViewModel.DismissErrorCommand.Execute(null);
    }

    private void OnAppIconThemeChanged(object? sender, string themeId)
    {
        if (_windowClosed) return;
        Services.AppIconService.ApplyToWindow(AppWindow, themeId);
        if (string.IsNullOrWhiteSpace(_options.SettingsDir))
            Services.AppIconService.TryUpdateShortcutsInBackground(themeId);
    }

    private bool _overlaysWarm;

    /// <summary>Settings, Trash and Search are laid out once, invisibly, while nothing else happens (see <see cref="Helpers.Motion.Prewarm"/>).</summary>
    private void PrewarmOverlays()
    {
        if (_overlaysWarm || _windowClosed) return;
        _overlaysWarm = true;
        if (!ViewModel.Settings.IsOpen) Helpers.Motion.Prewarm(SettingsOverlay);
        if (!ViewModel.Trash.IsOpen) Helpers.Motion.Prewarm(TrashOverlay);
        if (!ViewModel.Search.IsOpen) Helpers.Motion.Prewarm(SearchOverlay);
    }

    private void MarkdownDrop_DragOver(object sender, DragEventArgs e)
    {
        if (e.Handled || ViewModel.SelectedTab is { IsReadOnlyEffective: true } || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = L.T("md.dropHint");
        e.DragUIOverride.IsCaptionVisible = true;
        e.Handled = true;
    }

    private async void MarkdownDrop_Drop(object sender, DragEventArgs e)
    {
        if (e.Handled || ViewModel.SelectedTab is { IsReadOnlyEffective: true } || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (ViewModel.SelectedTab is not { IsReadOnlyEffective: true } && MainViewModel.CanImportMarkdown(paths))
                ViewModel.ImportMarkdown([.. paths.Where(p => Directory.Exists(p) || Skalda.Core.Markdown.MarkdownImportService.IsMarkdownFile(p))]);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("A dropped item could not be read", ex);
        }
        finally { deferral.Complete(); }
    }

    private readonly LaunchOptions _options;
    private readonly (double W, double H, double Scale)? _simulated;

    // ------------------------------------------------------------------ language and layout

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        App.ApplyWinUiLanguage(L.Service.LanguageTag);
        Loc.Refresh();
        UpdateSidebarToggleTip();
        UpdateCaptionTooltips();
        ApplyFlowDirection();
        SyncIncomingInviteBanner();
        foreach (var item in Descendants(PageTabs).OfType<TabViewItem>()) LocalizeTabChrome(item);
    }

    private string? _activeBannerInviteId;

    private void SyncIncomingInviteBanner()
    {
        if (_windowClosed) return;
        var topInvite = ViewModel.P2P.IncomingInvites.FirstOrDefault();
        if (topInvite is null)
        {
            _activeBannerInviteId = null;
            IncomingInviteCard.Visibility = Visibility.Collapsed;
            return;
        }

        var dark = IsResolvedDark;
        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        IncomingInviteCard.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        IncomingInviteCard.Background = Helpers.ThemeResolver.ToBrush(ladder.ElevatedCard);
        IncomingInviteCard.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        IncomingInviteHeadline.Foreground = Helpers.ThemeResolver.ToBrush(ladder.InkPrimary);
        IncomingInviteSubtitle.Foreground = Helpers.ThemeResolver.ToBrush(ladder.InkSecondary);
        UpdateFloatingOverlayBounds();

        IncomingInviteHeadline.Text = topInvite.CardHeadline;
        IncomingInviteSubtitle.Text = topInvite.AccessLabel;
        AcceptIncomingInviteButton.IsEnabled = true;
        DeclineIncomingInviteButton.IsEnabled = true;
        Helpers.Toolbar.RefreshTheme(AcceptIncomingInviteButton, dark);
        Helpers.Toolbar.RefreshTheme(DeclineIncomingInviteButton, dark);

        var isNewInvite = !string.Equals(_activeBannerInviteId, topInvite.InviteId, StringComparison.Ordinal);
        _activeBannerInviteId = topInvite.InviteId;
        IncomingInviteCard.Visibility = Visibility.Visible;
        if (isNewInvite)
            Helpers.Motion.Enter(IncomingInviteCard, 6);
    }

    private void UpdateFloatingOverlayBounds()
    {
        var hostW = ZoomHost.ActualWidth > 0 ? ZoomHost.ActualWidth : 1024;
        var maxCardW = Math.Max(260, Math.Min(396, hostW - 32));
        if (IncomingInviteCard is not null)
        {
            IncomingInviteCard.MaxWidth = maxCardW;
            // On narrow windows (< 1240 DIP) or when viewing a remote shared page (which renders RemotePageBanner at top),
            // dock IncomingInviteCard to Bottom-Right so it never overlaps RemotePageBanner or page top chrome.
            var dockBottom = hostW < 1240 || ViewModel.SelectedTab?.IsRemote == true;
            IncomingInviteCard.VerticalAlignment = dockBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            var bottomOffset = ViewModel.HasError ? 78 : 20;
            IncomingInviteCard.Margin = dockBottom
                ? new Thickness(16, 0, 16, bottomOffset)
                : new Thickness(16, 68, 16, 0);
        }
        if (ErrorBar is not null)
            ErrorBar.MaxWidth = Math.Max(280, Math.Min(540, hostW - 32));
    }

    private void SyncErrorBarTheme()
    {
        if (ErrorBar is null) return;
        var dark = IsResolvedDark;
        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        var sem = Skalda.Core.Theming.ConceptATokens.SemanticForTheme(dark);
        ErrorBar.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        ErrorBar.Background = Helpers.ThemeResolver.ToBrush(ladder.ElevatedCard);
        ErrorBar.BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark);
        ErrorBarMessage.Foreground = Helpers.ThemeResolver.ToBrush(ladder.InkPrimary);
        ErrorBarAccentStripe.Background = Helpers.ThemeResolver.ToBrush(
            ViewModel.IsFirewallNotice ? sem.Reconnecting : (ViewModel.IsNoticeInfo ? sem.Live : sem.Error));
        Helpers.Toolbar.RefreshTheme(ErrorBarCloseButton, dark);
        if (ErrorBarDontAskButton is not null)
            Helpers.Toolbar.RefreshTheme(ErrorBarDontAskButton, dark);
        UpdateFloatingOverlayBounds();
    }

    private void SyncToastAutoHideTimer()
    {
        if (_windowClosed) return;
        _toastAutoHideTimer?.Stop();
        if (!ViewModel.HasError || (!ViewModel.IsFirewallNotice && !ViewModel.IsNoticeInfo)) return;
        if (_toastAutoHideTimer is null)
        {
            _toastAutoHideTimer = DispatcherQueue.CreateTimer();
            _toastAutoHideTimer.Interval = TimeSpan.FromSeconds(7);
            _toastAutoHideTimer.IsRepeating = false;
            _toastAutoHideTimer.Tick += ToastTick;
        }
        _toastAutoHideTimer.Start();
    }

    private async void AcceptIncomingInvite_Click(object sender, RoutedEventArgs e)
    {
        var inviteId = _activeBannerInviteId ?? ViewModel.P2P.IncomingInvites.FirstOrDefault()?.InviteId;
        if (string.IsNullOrEmpty(inviteId)) return;
        AcceptIncomingInviteButton.IsEnabled = false;
        DeclineIncomingInviteButton.IsEnabled = false;
        try
        {
            await ViewModel.P2P.AcceptShareInviteAsync(inviteId);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Accepting incoming invite failed", ex);
        }
        if (!_windowClosed) SyncIncomingInviteBanner();
    }

    private void DeclineIncomingInvite_Click(object sender, RoutedEventArgs e)
    {
        var inviteId = _activeBannerInviteId ?? ViewModel.P2P.IncomingInvites.FirstOrDefault()?.InviteId;
        if (string.IsNullOrEmpty(inviteId)) return;
        ViewModel.P2P.DeclineShareInvite(inviteId);
        SyncIncomingInviteBanner();
    }

    /// <summary>
    /// The close button inside a tab comes from WinUI's own resources (it followed the language of Windows, not of Skalda):
    /// its name and tooltip are set from the dictionary instead.
    /// </summary>
    private void TabItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is TabViewItem item)
        {
            item.SizeChanged -= TabItem_SizeChanged;
            item.SizeChanged += TabItem_SizeChanged;
            LocalizeTabChrome(item);
            HookTabColour(item);
            UpdateTabAdaptiveBounds();
            if (item.IsSelected) ApplySheetColour();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed) return;
                if (TabSpineOf(item) is { } spine)
                    ClipTopRoundedElement(spine, new Windows.Foundation.Size(spine.ActualWidth, spine.ActualHeight), extraBottom: 0);
                UpdateTabAdaptiveBounds();
            });
        }
    }

    private void TabItem_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is TabViewItem item)
        {
            UpdateCompactTabHeader(item);
            QueueSheetShadow();
        }
    }

    private void PageTabs_Loading(FrameworkElement sender, object args) => PrepareTabStripBeforeFirstFrame();

    private void PageTabs_Loaded(object sender, RoutedEventArgs e)
    {
        PrepareTabStripBeforeFirstFrame();
        UpdateTabGeometry();
        ApplySheetColour();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!_windowClosed) _startupTabsSettled = true;
        });
    }

    private static void LocalizeTabChrome(DependencyObject item)
    {
        foreach (var b in Descendants(item).OfType<Button>().Where(b => b.Name == "CloseButton"))
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, L.T("tab.close"));
            ToolTipService.SetToolTip(b, L.T("tab.closeTip"));
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    /// <summary>Arabic mirrors the whole layout (sidebar on the right, text right-to-left); the title bar stays as it is.</summary>
    private void ApplyFlowDirection() =>
        RootGrid.FlowDirection = L.Service.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private void ZoomHost_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyViewport();

    /// <summary>Feeds the (real or simulated) window size to the layout manager and magnifies the app on huge windows.</summary>
    internal void ApplyViewport()
    {
        double w, h, scale;
        if (_simulated is { } sim) (w, h, scale) = sim;
        else
        {
            scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            (w, h) = (ZoomHost.ActualWidth, ZoomHost.ActualHeight);
        }
        if (w < 1 || h < 1) return;
        ViewModel.UpdateViewport(w, h, scale);
        var m = ViewModel.Metrics;
        if (m.UiZoom > 1.001 || _simulated is not null)
        {
            RootGrid.Width = w / m.UiZoom;
            RootGrid.Height = h / m.UiZoom;
            RootGrid.HorizontalAlignment = HorizontalAlignment.Left;
            RootGrid.VerticalAlignment = VerticalAlignment.Top;
            RootGrid.RenderTransformOrigin = new Windows.Foundation.Point(0, 0);
            RootGrid.RenderTransform = new Microsoft.UI.Xaml.Media.ScaleTransform { ScaleX = m.UiZoom, ScaleY = m.UiZoom };
        }
        else
        {
            RootGrid.ClearValue(FrameworkElement.WidthProperty);
            RootGrid.ClearValue(FrameworkElement.HeightProperty);
            RootGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
            RootGrid.VerticalAlignment = VerticalAlignment.Stretch;
            RootGrid.RenderTransform = null;
        }
        ApplyLayout();
        if (!_animatingSidebar) SyncSidebarColumnImmediate();
        UpdateFloatingOverlayBounds();
    }

    private bool _animatingSidebar;
    private int _sidebarAnimGeneration;

    private double TargetSidebarColumnWidth()
    {
        var m = ViewModel.Metrics;
        return ViewModel.IsSidebarOpen && !m.SidebarOverlay
            ? Math.Min(ViewModel.SidebarWidth, m.MaxSidebarWidth)
            : RailWidth;
    }

    private void SyncSidebarColumnImmediate()
    {
        StopSidebarWidthAnimation();
        SidebarColumn.Width = new GridLength(TargetSidebarColumnWidth());
        var open = ViewModel.IsSidebarOpen;
        WorkspaceTreePane.ClearValue(FrameworkElement.WidthProperty);
        WorkspaceTreePane.HorizontalAlignment = HorizontalAlignment.Stretch;
        WorkspaceTreePane.Opacity = 1;
        WorkspaceTreePane.IsHitTestVisible = open;
        WorkspaceTreeClipHost.IsHitTestVisible = open;
        if (WorkspaceTreePane.RenderTransform is Microsoft.UI.Xaml.Media.TranslateTransform tt) tt.X = 0;
        Helpers.Motion.ResetToRest(WorkspaceTreePane);

        CollapsedPagesRail.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        CollapsedPagesRail.IsHitTestVisible = !open;
        CollapsedPagesRail.Opacity = 1;
        Helpers.Motion.ResetToRest(CollapsedPagesRail);

        QueueSheetShadow();
        QueueTitleBarRegions(force: true);
    }

    private void StopSidebarWidthAnimation()
    {
        _sidebarAnimGeneration++;
        _animatingSidebar = false;
        Helpers.Motion.ResetToRest(WorkspaceTreePane);
        Helpers.Motion.ResetToRest(CollapsedPagesRail);
    }

    internal void DismissActiveEditorPickers()
    {
        foreach (var ed in Descendants(PageHost).OfType<Views.PageEditorView>())
            ed.DismissPickerIfOpen();
    }

    private void RootGrid_DismissPickersOnOutsidePress(object sender, PointerRoutedEventArgs e)
    {
        bool Inside(FrameworkElement element)
        {
            var p = e.GetCurrentPoint(element).Position;
            return p.X >= 0 && p.Y >= 0 && p.X < element.ActualWidth && p.Y < element.ActualHeight;
        }
        if (ViewModel.Search.IsOpen && !Inside(SearchPanelBorder) && !Inside(SidebarSearchButton)) ViewModel.Search.Close();
        if (ViewModel.Trash.IsOpen && !Inside(TrashPanelBorder) && !Inside(TrashButton)) ViewModel.Trash.IsOpen = false;
        foreach (var ed in Descendants(PageHost).OfType<Views.PageEditorView>())
            ed.DismissPickerIfPointerOutside(e);
    }

    /// <summary>
    /// Docked layout: SidebarRoot takes Column 0 inside Layer 1 (full panel when open, 52 DIP rail when closed).
    /// Compact layout: SidebarColumn stays at 52 DIP rail and when opened, SidebarRoot floats inside Layer 1 over SidebarScrim
    /// (strictly below Layer 2 OverlayHost / SettingsOverlay).
    /// </summary>
    private void ApplyLayout()
    {
        var m = ViewModel.Metrics;
        var floating = m.SidebarOverlay && ViewModel.IsSidebarOpen;
        if (floating)
        {
            Grid.SetColumnSpan(SidebarRoot, 3);
            SidebarRoot.HorizontalAlignment = HorizontalAlignment.Left;
            SidebarRoot.Width = Math.Min(ViewModel.SidebarWidth, Math.Max(244, m.WidthDip * 0.85));
            SidebarRoot.Background = FloatingSidebarBrush(ViewModel.Appearance, IsResolvedDark);
            Canvas.SetZIndex(SidebarScrim, 3);
            Canvas.SetZIndex(SidebarRoot, 4);
        }
        else
        {
            Grid.SetColumnSpan(SidebarRoot, 1);
            SidebarRoot.HorizontalAlignment = HorizontalAlignment.Stretch;
            SidebarRoot.ClearValue(FrameworkElement.WidthProperty);
            SidebarRoot.Background = SidebarBrush();
            Canvas.SetZIndex(SidebarScrim, 0);
            Canvas.SetZIndex(SidebarRoot, 4);
        }
        SidebarScrim.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = !m.SidebarOverlay && ViewModel.IsSidebarOpen ? Visibility.Visible : Visibility.Collapsed;
        ApplySidebarShape();
        QueueTitleBarRegions(force: true);
    }

    private double? WorkAreaX()
    {
        try { return WorkArea.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0)).X - ((WorkArea.RenderTransform as Microsoft.UI.Xaml.Media.TranslateTransform)?.X ?? 0); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// Layout-free pure GPU Composition expand/collapse for WorkspaceTreePane (145–155 ms QuinticEase-out):
    /// NEVER animates SidebarColumn.Width per frame (prevents Windows 10 text smearing / re-wrapping), keeps
    /// WorkspaceTreePane at its fixed expanded width clipped inside WorkspaceTreeClipHost, and leaves LeftActivityRail
    /// stationary and 100% hit-testable at Canvas.ZIndex=10 on every frame.
    /// </summary>
    private void AnimateSidebarToggle(double fromWidth, bool opening)
    {
        StopSidebarWidthAnimation();
        var toWidth = TargetSidebarColumnWidth();
        var baseMs = opening ? 155.0 : 140.0;
        var duration = Services.AnimationConfigService.Duration(baseMs);
        if (!Services.AnimationConfigService.IsEnabled || duration == TimeSpan.Zero || ViewModel.Metrics.SidebarOverlay || Math.Abs(fromWidth - toWidth) < 1)
        {
            _railState = null;
            ApplyLayout();
            SyncSidebarColumnImmediate();
            return;
        }

        _animatingSidebar = true;
        var gen = ++_sidebarAnimGeneration;
        var expandedWidth = Math.Max(fromWidth, toWidth);
        var fixedTreeWidth = Math.Max(160, expandedWidth - RailWidth - TreePaneLeadingGap);
        var dir = FlowDirectionSign();

        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(WorkspaceTreePane);
            var c = visual.Compositor;
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(WorkspaceTreePane, true);
            if (visual.Properties.TryGetVector3("Translation", out _) != Microsoft.UI.Composition.CompositionGetValueStatus.Succeeded)
                visual.Properties.InsertVector3("Translation", System.Numerics.Vector3.Zero);
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation");

            var railVisual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CollapsedPagesRail);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(CollapsedPagesRail, true);
            if (railVisual.Properties.TryGetVector3("Translation", out _) != Microsoft.UI.Composition.CompositionGetValueStatus.Succeeded)
                railVisual.Properties.InsertVector3("Translation", System.Numerics.Vector3.Zero);
            railVisual.StopAnimation("Opacity");
            railVisual.StopAnimation("Translation");

            // QuinticEase-out approximation: crisp fast launch with silky settle and zero dark ghosting
            var ease = c.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0.22f, 1.0f), new System.Numerics.Vector2(0.36f, 1.0f));
            var batch = c.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);

            if (opening)
            {
                SidebarColumn.Width = new GridLength(toWidth);
                _railState = null;
                ApplyLayout();
                CollapsedPagesRail.Visibility = Visibility.Collapsed;
                CollapsedPagesRail.IsHitTestVisible = false;
                WorkspaceTreePane.Visibility = Visibility.Visible;
                WorkspaceTreePane.IsHitTestVisible = true;
                WorkspaceTreeClipHost.IsHitTestVisible = true;
                WorkspaceTreePane.HorizontalAlignment = HorizontalAlignment.Left;
                WorkspaceTreePane.Width = fixedTreeWidth;
                WorkspaceTreePane.Opacity = 1.0;

                var slide = c.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0f, new System.Numerics.Vector3(-20f * dir, 0f, 0f));
                slide.InsertKeyFrame(1f, System.Numerics.Vector3.Zero, ease);
                slide.Duration = duration;
                visual.StartAnimation("Translation", slide);

                var fade = c.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0f, 0f);
                fade.InsertKeyFrame(1f, 1f, ease);
                fade.Duration = duration;
                visual.StartAnimation("Opacity", fade);
            }
            else
            {
                // Disable hit-testing immediately on tree while revealing the compact emoji rail smoothly inside LeftActivityRail
                WorkspaceTreePane.Visibility = Visibility.Visible;
                WorkspaceTreePane.IsHitTestVisible = false;
                WorkspaceTreeClipHost.IsHitTestVisible = false;
                WorkspaceTreePane.HorizontalAlignment = HorizontalAlignment.Left;
                WorkspaceTreePane.Width = fixedTreeWidth;
                WorkspaceTreePane.Opacity = 1.0;
                Splitter.Visibility = Visibility.Collapsed;

                CollapsedPagesRail.Visibility = Visibility.Visible;
                CollapsedPagesRail.IsHitTestVisible = true;
                CollapsedPagesRail.Opacity = 1.0;

                var slide = c.CreateVector3KeyFrameAnimation();
                slide.InsertKeyFrame(0f, System.Numerics.Vector3.Zero);
                slide.InsertKeyFrame(1f, new System.Numerics.Vector3(-18f * dir, 0f, 0f), ease);
                slide.Duration = duration;
                visual.StartAnimation("Translation", slide);

                var fade = c.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0f, 1f);
                fade.InsertKeyFrame(1f, 0f, ease);
                fade.Duration = duration;
                visual.StartAnimation("Opacity", fade);

                var railFade = c.CreateScalarKeyFrameAnimation();
                railFade.InsertKeyFrame(0f, 0f);
                railFade.InsertKeyFrame(1f, 1f, ease);
                railFade.Duration = duration;
                railVisual.StartAnimation("Opacity", railFade);

                var railSlide = c.CreateVector3KeyFrameAnimation();
                railSlide.InsertKeyFrame(0f, new System.Numerics.Vector3(0f, -6f, 0f));
                railSlide.InsertKeyFrame(1f, System.Numerics.Vector3.Zero, ease);
                railSlide.Duration = duration;
                railVisual.StartAnimation("Translation", railSlide);
            }

            batch.End();
            batch.Completed += (_, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (_windowClosed || _sidebarAnimGeneration != gen) return;
                _animatingSidebar = false;
                Helpers.Motion.ResetToRest(WorkspaceTreePane);
                _railState = null;
                ApplyLayout();
                SyncSidebarColumnImmediate();
            });
            QueueSheetShadow();
        }
        catch (Exception)
        {
            _animatingSidebar = false;
            _railState = null;
            ApplyLayout();
            SyncSidebarColumnImmediate();
        }
    }

    /// <summary>
    /// Deterministic TreeView container hygiene: NEVER overwrite WinUI TreeView's internal TreeViewList.ItemContainerTransitions
    /// with AddDeleteThemeTransition (which cancels mid-virtualization or mid-group-restyle and strands child TreeViewItems at Opacity = 0!).
    /// Instead, explicitly clear transitions on the internal list and enforce Opacity=1, Scale=1, Translation=0 on every realized container.
    /// </summary>
    private void ApplyTreeMotion()
    {
        if (Descendants(PagesTree).OfType<ListView>().FirstOrDefault() is { } list)
        {
            list.ItemContainerTransitions = null;
            list.Transitions = null;
            if (!_treeListHooked)
            {
                _treeListHooked = true;
                list.ContainerContentChanging += (_, args) =>
                {
                    if (args.ItemContainer is TreeViewItem tvi)
                        EnsureTreeContainerVisible(tvi, animateEntrance: false);
                };
            }
        }
        foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
            EnsureTreeContainerVisible(tvi, animateEntrance: false);
    }

    private bool _treeListHooked;
    private string? _expandingBranchId;
    private long _expandingBranchTimestamp;

    private void PagesTree_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (args.Item is PageNodeViewModel node)
        {
            _expandingBranchId = node.Id;
            _expandingBranchTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!node.IsExpanded) node.IsExpanded = true;
        }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            if (_windowClosed) return;
            foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
            {
                var isNewChild = _expandingBranchId is not null
                    && tvi.DataContext is PageNodeViewModel child
                    && ViewModel.Sidebar.IsDescendantOf(child.Id, _expandingBranchId);
                EnsureTreeContainerVisible(tvi, animateEntrance: isNewChild);
            }
            _expandingBranchId = null;
        });
    }

    private void PagesTree_Collapsed(TreeView sender, TreeViewCollapsedEventArgs args)
    {
        _expandingBranchId = null;
        if (args.Item is PageNodeViewModel node && node.IsExpanded)
            node.IsExpanded = false;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            if (_windowClosed) return;
            foreach (var tvi in Descendants(PagesTree).OfType<TreeViewItem>())
                EnsureTreeContainerVisible(tvi, animateEntrance: false);
        });
    }

    private void VaultSwitcher_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        foreach (var path in ViewModel.RecentVaults)
        {
            var item = new MenuFlyoutItem
            {
                Text = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)),
                Command = ViewModel.SwitchVaultCommand, CommandParameter = path,
                IsEnabled = !string.Equals(path, ViewModel.VaultPath, StringComparison.OrdinalIgnoreCase)
            };
            ToolTipService.SetToolTip(item, path);
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = L.T("sto.openVault"), Command = ViewModel.OpenVaultCommand });
        menu.ShowAt((Button)sender, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
        {
            Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft
        });
    }

    private void TreeRow_Entered(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            ShowTreeAction(sender, true);
    }

    private void TreeRow_Exited(object sender, PointerRoutedEventArgs e) => ShowTreeAction(sender, false);

    private static void ShowTreeAction(object sender, bool show)
    {
        if (sender is not Grid row || row.Children.FirstOrDefault() is not TextBlock icon ||
            row.Children.LastOrDefault() is not Button add) return;
        icon.Opacity = show ? 0 : 1;
        add.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private sealed class TreeInset : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type type, object parameter, string language) =>
            new Thickness(value is int depth ? Math.Min(6, Math.Max(0, depth)) * 10 : 0, 0, 0, 0);
        public object ConvertBack(object value, Type type, object parameter, string language) => throw new NotSupportedException();
    }

    private void TreeItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem tvi) return;
        Helpers.Toolbar.CalmFocus(tvi);
        // Keep the native expander and its input handling, but remove the stock 14 DIP side gutters.
        tvi.Padding = new Thickness(0);
        if (Descendants(tvi).OfType<Grid>().FirstOrDefault(g => g.Name == "MultiSelectGrid") is { } row)
            row.SetBinding(Grid.PaddingProperty, new Microsoft.UI.Xaml.Data.Binding
            {
                Path = new PropertyPath(nameof(PageNodeViewModel.Depth)),
                Mode = Microsoft.UI.Xaml.Data.BindingMode.OneWay, Converter = new TreeInset()
            });
        if (Descendants(tvi).OfType<Grid>().FirstOrDefault(g => g.Name == "ExpandCollapseChevron") is { } expander)
        {
            expander.Padding = new Thickness(0);
            expander.Width = 16;
        }
        var recentExpand = _expandingBranchId is not null
            && (System.Diagnostics.Stopwatch.GetTimestamp() - _expandingBranchTimestamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency < 250
            && tvi.DataContext is PageNodeViewModel child
            && ViewModel.Sidebar.IsDescendantOf(child.Id, _expandingBranchId);
        EnsureTreeContainerVisible(tvi, animateEntrance: recentExpand);
    }

    private static void EnsureTreeContainerVisible(TreeViewItem tvi, bool animateEntrance)
    {
        tvi.Visibility = Visibility.Visible;
        tvi.Opacity = 1.0;
        tvi.IsHitTestVisible = true;
        tvi.Clip = null;
        if (tvi.RenderTransform is Microsoft.UI.Xaml.Media.TranslateTransform tt) { tt.X = 0; tt.Y = 0; }
        else if (tvi.RenderTransform is Microsoft.UI.Xaml.Media.ScaleTransform st) { st.ScaleX = 1; st.ScaleY = 1; }
        Helpers.Motion.ResetToRest(tvi, clearClip: true);
        if (animateEntrance && Services.AnimationConfigService.IsEnabled)
            Helpers.Motion.TreeRowReveal(tvi);
    }

    private void SidebarScrim_Tapped(object sender, TappedRoutedEventArgs e) => ViewModel.IsSidebarOpen = false;

    /// <summary>The sidebar button says what it will do: hide the sidebar, or show it.</summary>
    private void UpdateSidebarToggleTip()
    {
        var text = L.T(ViewModel.IsSidebarOpen ? "shell.hideSidebar" : "shell.showSidebar");
        ToolTipService.SetToolTip(SidebarToggleButton, text + @" (Ctrl+\)");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SidebarToggleButton, text);
    }

    private float FlowDirectionSign() => RootGrid.FlowDirection == FlowDirection.RightToLeft ? -1f : 1f;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>
    /// 1440×900 DIPs (so the sidebar is docked) scaled to the display, but never larger than 95% of the work area:
    /// small screens get the compact layout instead of a window that does not fit.
    /// </summary>
    private bool _maximizeOnShow;

    /// <summary>
    /// Flushes all pending auto-save sources and detaches tabs/LRU PageViews while the SQLite vault is still open,
    /// before window teardown shifts focus or unloads controls.
    /// </summary>
    internal void PrepareForClose(string reason = "close")
    {
        _windowClosed = true;
        DetachOverlayTransitions();
        ViewModel.PrepareForCloseOrSwitch(reason);
        DisposePageHost();
    }

    /// <summary>
    /// "Continue where you left off": the window comes back with its last size, place and maximized state, fitted to the monitors that
    /// are connected now (a window left on an unplugged monitor comes back centred on the primary one, a too big one is shrunk).
    /// </summary>
    private bool RestoreWindowGeometry()
    {
        if (_simulated is not null || ViewModel.SavedWindowGeometry is not { } saved) return false;
        try
        {
            var areas = Services.MonitorWorkAreaProvider.GetConnectedWorkAreas();
            if (saved.FitInto(areas) is not { } g) return false;
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(g.X, g.Y, g.Width, g.Height));
            _maximizeOnShow = g.Maximized;
            return true;
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Info($"The window position was not restored: {ex.Message}");
            return false;
        }
    }

    /// <summary>Reports the window's normal bounds and maximized state to the session (written 600 ms after the last change).</summary>
    private void AppWindow_Changed(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange && !_windowClosed)
            UpdateMaximizeGlyph();
        if (_simulated is not null || _windowClosed || !(args.DidPositionChange || args.DidSizeChange || args.DidPresenterChange)) return;
        if (sender.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter p || p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized) return;
        var maximized = p.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized;
        var last = ViewModel.SavedWindowGeometry;
        var geometry = maximized && last is not null
            ? last with { Maximized = true } // keep the normal bounds to come back to
            : new Skalda.Core.Session.WindowGeometry { X = sender.Position.X, Y = sender.Position.Y, Width = sender.Size.Width, Height = sender.Size.Height, Maximized = maximized };
        ViewModel.ReportWindowGeometry(geometry);
    }

    private void SetInitialSize()
    {
        AppWindow.Changed += AppWindow_Changed;
        if (RestoreWindowGeometry()) return;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var scale = Math.Max(1.0, GetDpiForWindow(hwnd) / 96.0);
        var area = Services.MonitorWorkAreaProvider.GetPrimaryOrNearestWorkArea(hwnd);
        var width = (int)Math.Min(1440 * scale, area.Width * 0.95);
        var height = (int)Math.Min(900 * scale, area.Height * 0.95);
        var x = area.X + (area.Width - width) / 2;
        var y = area.Y + (area.Height - height) / 2;
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));
    }

    public MainViewModel ViewModel { get; }

    /// <summary>The app's visual root (for the layout audit).</summary>
    internal FrameworkElement AuditRoot => RootGrid;

    internal void DetachOverlayTransitions()
    {
        Helpers.Motion.DetachOverlay(SettingsOverlay);
        Helpers.Motion.DetachOverlay(SearchOverlay);
        Helpers.Motion.DetachOverlay(TrashOverlay);
    }

    // ------------------------------------------------------------------ theme

    /// <summary>Single source of truth for the window's effective theme (Light or Dark — never ambiguous ElementTheme.Default).</summary>
    internal bool IsResolvedDark => Services.SystemThemeService.ResolveIsDark(ViewModel.Theme);
    internal ElementTheme ResolvedElementTheme => IsResolvedDark ? ElementTheme.Dark : ElementTheme.Light;

    private void OnSystemThemeChanged(object? sender, EventArgs e)
    {
        if (_windowClosed) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_windowClosed || ViewModel.Theme != AppSettings.ThemeSystem) return;
            ApplyTheme();
        });
    }

    private void ApplyTheme()
    {
        var dark = IsResolvedDark;
        var target = dark ? ElementTheme.Dark : ElementTheme.Light;
        Helpers.PageSurface.SetTheme(dark);
        ZoomHost.RequestedTheme = target;
        RootGrid.RequestedTheme = target;
        SettingsOverlay.RequestedTheme = target;
        SearchOverlay.RequestedTheme = target;
        TrashOverlay.RequestedTheme = target;
        SyncThemeVisuals();
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!_windowClosed) SyncThemeVisuals();
        });
    }

    private void SyncThemeVisuals()
    {
        var dark = IsResolvedDark;
        var target = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (RootGrid.RequestedTheme != target) RootGrid.RequestedTheme = target;
        if (ZoomHost.RequestedTheme != target) ZoomHost.RequestedTheme = target;
        if (SettingsOverlay.RequestedTheme != target) SettingsOverlay.RequestedTheme = target;
        if (SearchOverlay.RequestedTheme != target) SearchOverlay.RequestedTheme = target;
        if (TrashOverlay.RequestedTheme != target) TrashOverlay.RequestedTheme = target;
        Helpers.PageSurface.SetTheme(dark);
        var primary = Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var secondary = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        NoTabsText.Foreground = primary;
        SearchOverlay.Background = null;
        SearchPanelBorder.BorderBrush = Helpers.ThemeResolver.Brush("SurfaceStrokeColorDefaultBrush", dark);
        SearchBox.Foreground = primary;
        SearchBox.Resources["TextControlForeground"] = Helpers.ThemeResolver.CloneBrush(primary);
        SearchBox.Resources["TextControlPlaceholderForeground"] = Helpers.ThemeResolver.CloneBrush(secondary);
        IncludeTrashBox.Foreground = primary;
        SearchResults.Foreground = primary;
        TrashOverlay.Background = null;
        TrashList.Foreground = primary;
        TrashPanelBorder.BorderBrush = Helpers.ThemeResolver.Brush("SurfaceStrokeColorDefaultBrush", dark);
        ProfileBadge.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(SolidBase(dark));
        P2PActiveDot.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(SolidBase(dark));
        LeftActivityRail.Background = Helpers.ThemeResolver.Brush("SkaldaShellPlateBackground", dark);
        LeftActivityRail.BorderBrush = Helpers.ThemeResolver.Brush("SkaldaPlateStroke", dark);
        TitleRightPlate.Background = Helpers.ThemeResolver.Brush("SkaldaShellPlateBackground", dark);
        TitleRightPlate.BorderBrush = Helpers.ThemeResolver.Brush("SkaldaPlateStroke", dark);
        SyncIncomingInviteBanner();
        SyncErrorBarTheme();
        UpdateProfileAvatar();
        ApplyAppearance();
        UpdateCaptionButtons();
        RefreshSearchAndTrashButtons(dark);
        SettingsOverlay.RefreshTheme(dark);
        QueueSheetShadow();
    }

    private void RefreshSearchAndTrashButtons(bool dark)
    {
        foreach (var d in Descendants(TrashOverlay))
        {
            if (d is Button b && Helpers.Toolbar.GetKind(b) is not null)
                Helpers.Toolbar.RefreshTheme(b, dark);
        }
    }

    private void RefreshRealizedPageViews()
    {
        foreach (var pv in Descendants(PageHost).OfType<Views.PageView>())
            pv.ApplyHeaderPlates();
    }

    private void UpdateCaptionButtons()
    {
        ConfigureCloseButtonPalette();
        UpdateCaptionButtonVisualStates();
    }

    private void SyncSettingsOverlay()
    {
        if (_windowClosed) return;
        var open = ViewModel.Settings.IsOpen;
        if (open)
        {
            if (ViewModel.Search.IsOpen) ViewModel.Search.Close();
            if (ViewModel.Trash.IsOpen) ViewModel.Trash.IsOpen = false;
            SettingsOverlay.RefreshTheme(IsResolvedDark);
        }
        Helpers.Motion.Overlay(SettingsOverlay, SettingsOverlay.PanelElement, open, onHidden: () =>
        {
            if (!_windowClosed) QueueTitleBarRegions(force: true);
        });
        QueueTitleBarRegions(force: true);
    }

    private void ToggleTrash_Click(object sender, RoutedEventArgs e) => ViewModel.Trash.IsOpen = !ViewModel.Trash.IsOpen;

    private void SyncTrashOverlay()
    {
        if (_windowClosed) return;
        var open = ViewModel.Trash.IsOpen;
        TrashButton.Background = open ? ThemeResolver.Brush("SubtleFillColorTertiaryBrush", IsResolvedDark) : ClearBrush;
        if (open)
        {
            if (ViewModel.Search.IsOpen) ViewModel.Search.Close();
            if (ViewModel.Settings.IsOpen) ViewModel.Settings.Close();
        }
        Helpers.Motion.Overlay(TrashOverlay, TrashPanelBorder, open, onHidden: () =>
        {
            if (!_windowClosed) QueueTitleBarRegions(force: true);
        });
        QueueTitleBarRegions(force: true);
    }

    private void SyncSearchOverlay()
    {
        if (_windowClosed) return;
        var open = ViewModel.Search.IsOpen;
        SidebarSearchButton.Background = open ? ThemeResolver.Brush("SubtleFillColorTertiaryBrush", IsResolvedDark) : ClearBrush;
        if (open)
        {
            if (ViewModel.Settings.IsOpen) ViewModel.Settings.Close();
            if (ViewModel.Trash.IsOpen) ViewModel.Trash.IsOpen = false;
        }
        Helpers.Motion.Overlay(SearchOverlay, SearchPanelBorder, open, onHidden: () =>
        {
            if (!_windowClosed) QueueTitleBarRegions(force: true);
        });
        QueueTitleBarRegions(force: true);
        if (open) DispatcherQueue.TryEnqueue(() => { if (!_windowClosed && ViewModel.Search.IsOpen) SearchBox.Focus(FocusState.Programmatic); });
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Search.IsOpen) ViewModel.Search.Close();
        if (ViewModel.Trash.IsOpen) ViewModel.Trash.IsOpen = false;
        if (ViewModel.Settings.IsOpen)
        {
            // Defensive recovery: if ViewModel stayed open while visual overlay was hidden, force-resync instead of swallowing the click.
            if (SettingsOverlay.Visibility != Visibility.Visible || !SettingsOverlay.IsHitTestVisible)
                SyncSettingsOverlay();
            else
                ViewModel.Settings.Close();
            return;
        }
        ViewModel.Settings.Open();
        if (SettingsOverlay.Visibility != Visibility.Visible)
            SyncSettingsOverlay();
    }
    private void Identity_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Skalda.ViewModels.Identity.IdentityViewModel.AvatarImage) or nameof(Skalda.ViewModels.Identity.IdentityViewModel.Avatar))
            UpdateProfileAvatar();
    }

    /// <summary>The round avatar of the sidebar card: the photo (uploaded or from the directory), else the emoji.</summary>
    private void UpdateProfileAvatar()
    {
        var path = ViewModel.Identity.AvatarImage;
        if (path is not null && File.Exists(path))
        {
            var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { CreateOptions = Microsoft.UI.Xaml.Media.Imaging.BitmapCreateOptions.IgnoreImageCache, DecodePixelWidth = 64, UriSource = new Uri(path) };
            ProfileAvatarCircle.Background = new Microsoft.UI.Xaml.Media.ImageBrush { ImageSource = bmp, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
            ProfileAvatarText.Visibility = Visibility.Collapsed;
        }
        else
        {
            ProfileAvatarCircle.Background = Helpers.ThemeResolver.Brush("ControlAltFillColorSecondaryBrush", IsResolvedDark);
            ProfileAvatarText.Visibility = Visibility.Visible;
        }
    }

    // ------------------------------------------------------------------ view model sync

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SelectedTab):
                SyncSelectedTab();
                UpdateFloatingOverlayBounds();
                if (ViewModel.Metrics.SidebarOverlay && ViewModel.IsSidebarOpen) ViewModel.IsSidebarOpen = false; // a choice closes the floating sidebar
                break;
            case nameof(MainViewModel.Theme): ApplyTheme(); break;
            case nameof(MainViewModel.Metrics):
                ApplyLayout();
                if (!_animatingSidebar) SyncSidebarColumnImmediate();
                UpdateSidebarToggleTip();
                if (ViewModel.IsSidebarOpen && ViewModel.Metrics.SidebarOverlay) Helpers.Motion.SlideInX(SidebarRoot, FlowDirectionSign() * -24);
                break;
            case nameof(MainViewModel.IsSidebarOpen):
                var fromWidth = SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : (ViewModel.IsSidebarOpen ? RailWidth : ViewModel.SidebarWidth);
                AnimateSidebarToggle(fromWidth, ViewModel.IsSidebarOpen);
                UpdateSidebarToggleTip();
                if (ViewModel.IsSidebarOpen && ViewModel.Metrics.SidebarOverlay) Helpers.Motion.SlideInX(SidebarRoot, FlowDirectionSign() * -24);
                break;
            case nameof(MainViewModel.SidebarWidth):
                StopSidebarWidthAnimation();
                ApplyLayout();
                SyncSidebarColumnImmediate();
                break;
            case nameof(MainViewModel.ErrorMessage):
            case nameof(MainViewModel.IsNoticeInfo):
            case nameof(MainViewModel.IsFirewallNotice):
                SyncErrorBarTheme();
                SyncToastAutoHideTimer();
                break;
        }
    }

    private void SyncSelectedTab()
    {
        _syncingTabs = true;
        try { PageTabs.SelectedItem = ViewModel.SelectedTab; }
        finally { _syncingTabs = false; }
        SyncPageHost();
    }

    private void PageTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // the view model first: the covers and colours below read ViewModel.SelectedTab (applied the other way round, a tab picked
        // with the mouse kept the inactive veil over its cover and the previous tab lost it)
        if (!_syncingTabs && PageTabs.SelectedItem is PageTabViewModel tab) ViewModel.SelectedTab = tab;
        SyncPageHost();
        QueueEnsureActiveTabInView();
        ApplySheetColour();
        if (ViewModel.SelectedTab is { } active && !_windowClosed)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (_windowClosed || !ReferenceEquals(ViewModel.SelectedTab, active)) return;
                if (PageTabs.ContainerFromItem(active) is TabViewItem item)
                {
                    item.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
                    QueueEnsureActiveTabInView();
                    ApplyTabCover(item, active);
                }
            });
    }

    private void PageTabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) => CloseTabAnimated(args.Item as PageTabViewModel);

    /// <summary>Fade the label while the spine stays connected to the header.</summary>
    private void CloseTabAnimated(PageTabViewModel? tab)
    {
        tab ??= ViewModel.SelectedTab;
        if (tab is null) return;
        if (PageTabs.ContainerFromItem(tab) is not TabViewItem item || !_closing.Add(tab)) { if (!_closing.Contains(tab)) ViewModel.CloseTab(tab); return; }
        var label = TabContainerOf(item);
        if (label is null) { _closing.Remove(tab); ViewModel.CloseTab(tab); return; }
        Helpers.Motion.ShrinkOut(label, () =>
        {
            _closing.Remove(tab);
            label.Opacity = 1;
            label.IsHitTestVisible = true;
            label.RenderTransform = null;
            ViewModel.CloseTab(tab);
        });
    }

    private readonly HashSet<PageTabViewModel> _closing = [];

    private void Search_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchViewModel.IsOpen))
            SyncSearchOverlay();
        if (e.PropertyName == nameof(SearchViewModel.SelectedIndex) && ViewModel.Search.SelectedIndex >= 0)
            DispatcherQueue.TryEnqueue(() =>
            {
                // Filtering or dismissing search can invalidate the selection before dispatch.
                if (_windowClosed || !ViewModel.Search.IsOpen) return;
                var index = ViewModel.Search.SelectedIndex;
                if (index >= 0 && index < SearchResults.Items.Count)
                    SearchResults.ScrollIntoView(SearchResults.Items[index]);
            });
    }

    private void ErrorBarClose_Click(object sender, RoutedEventArgs e)
    {
        _toastAutoHideTimer?.Stop();
        ViewModel.DismissErrorCommand.Execute(null);
    }

    private void ErrorBarDontAsk_Click(object sender, RoutedEventArgs e)
    {
        _toastAutoHideTimer?.Stop();
        ViewModel.P2P.DismissFirewallPromptCommand.Execute(null);
        ViewModel.DismissErrorCommand.Execute(null);
    }

    // ------------------------------------------------------------------ sidebar

    private void PagesTree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is PageNodeViewModel node) ViewModel.OpenPage(node.Id);
    }

    private void Favorite_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PageNodeViewModel node) ViewModel.OpenPage(node.Id);
    }

    private void PagesTree_DragItemsStarting(TreeView sender, TreeViewDragItemsStartingEventArgs args)
    {
        if (args.Items.FirstOrDefault() is not PageNodeViewModel node) { args.Cancel = true; return; }
        args.Data.SetText(DragFormatPrefix + node.Id);
        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private static DropPosition PositionFor(FrameworkElement item, DragEventArgs e)
    {
        var y = e.GetPosition(item).Y;
        var h = Math.Max(1, item.ActualHeight);
        return y < h * 0.25 ? DropPosition.Before : y > h * 0.75 ? DropPosition.After : DropPosition.Inside;
    }

    private async void Node_DragOver(object sender, DragEventArgs e)
    {
        if (sender is not TreeViewItem item || !e.DataView.Contains(StandardDataFormats.Text)) return;
        var deferral = e.GetDeferral();
        try
        {
            var text = await e.DataView.GetTextAsync();
            if (!text.StartsWith(DragFormatPrefix, StringComparison.Ordinal)) return;
            e.AcceptedOperation = DataPackageOperation.Move;
            var pos = PositionFor(item, e);
            e.DragUIOverride.Caption = pos switch { DropPosition.Before => L.T("shell.moveAbove"), DropPosition.After => L.T("shell.moveBelow"), _ => L.T("shell.moveInside") };
            item.BorderBrush = Helpers.ThemeResolver.Brush("AccentFillColorDefaultBrush", IsResolvedDark);
            item.BorderThickness = pos switch { DropPosition.Before => new Thickness(0, 2, 0, 0), DropPosition.After => new Thickness(0, 0, 0, 2), _ => new Thickness(2) };
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Tree node DragOver failed", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void Node_DragLeave(object sender, DragEventArgs e)
    {
        if (sender is TreeViewItem item) item.BorderThickness = new Thickness(0);
    }

    private async void Node_Drop(object sender, DragEventArgs e)
    {
        if (sender is not TreeViewItem { DataContext: PageNodeViewModel target } item) return;
        item.BorderThickness = new Thickness(0);
        var pos = PositionFor(item, e);
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            var text = await e.DataView.GetTextAsync();
            if (_windowClosed || !text.StartsWith(DragFormatPrefix, StringComparison.Ordinal)) return;
            ViewModel.Sidebar.Move(text[DragFormatPrefix.Length..], target.Id, pos);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Tree node drop failed", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void Splitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        StopSidebarWidthAnimation();
        _resizing = true;
        _resizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _resizeStartWidth = ViewModel.SidebarWidth;
        Splitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Splitter_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_resizing) return;
        var dx = e.GetCurrentPoint(RootGrid).Position.X - _resizeStartX;
        ViewModel.SidebarWidth = _resizeStartWidth + (RootGrid.FlowDirection == FlowDirection.RightToLeft ? -dx : dx);
    }

    private void Splitter_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _resizing = false;
        Splitter.ReleasePointerCapture(e.Pointer);
        ViewModel.SaveSettings();
    }

    private void Splitter_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => _resizing = false;

    /// <summary>Double-click the handle: back to the default sidebar width.</summary>
    private void Splitter_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        ViewModel.SidebarWidth = MainViewModel.DefaultSidebarWidth;
        ViewModel.SaveSettings();
        e.Handled = true;
    }

    // ------------------------------------------------------------------ overlays

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Settings.IsOpen) ViewModel.Settings.Close();
        if (ViewModel.Trash.IsOpen) ViewModel.Trash.IsOpen = false;
        if (ViewModel.Search.IsOpen)
        {
            if (SearchOverlay.Visibility != Visibility.Visible || !SearchOverlay.IsHitTestVisible)
                SyncSearchOverlay();
            else
                ViewModel.Search.Close();
            return;
        }
        ViewModel.Search.Open();
        if (SearchOverlay.Visibility != Visibility.Visible)
            SyncSearchOverlay();
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Down: ViewModel.Search.MoveSelection(1); e.Handled = true; break;
            case VirtualKey.Up: ViewModel.Search.MoveSelection(-1); e.Handled = true; break;
            case VirtualKey.Enter: ViewModel.Search.Accept(); e.Handled = true; break;
            case VirtualKey.Escape: ViewModel.Search.Close(); e.Handled = true; break;
        }
    }

    private void SearchResults_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SearchResultViewModel r) ViewModel.Search.Choose(r);
    }

    private void Overlay_Tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (ReferenceEquals(sender, SearchOverlay)) ViewModel.Search.Close();
        else if (ReferenceEquals(sender, TrashOverlay)) ViewModel.Trash.IsOpen = false;
    }

    private void Panel_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true; // clicks inside the panel don't close it

    private void TrashRestore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrashItemViewModel item }) ViewModel.Trash.RestoreCommand.Execute(item);
    }

    private void TrashDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrashItemViewModel item }) ViewModel.Trash.DeleteForeverCommand.Execute(item);
    }

    // ------------------------------------------------------------------ keyboard

    private bool TextInputHasFocus =>
        FocusManager.GetFocusedElement(RootGrid.XamlRoot) is TextBox or RichEditBox or PasswordBox or AutoSuggestBox;

    private void Accel_Search(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.Search.Open(); e.Handled = true; }
    private void Accel_NewPage(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.NewPageCommand.Execute(null); e.Handled = true; }
    private void Accel_CloseTab(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { CloseTabAnimated(null); e.Handled = true; }
    private void Accel_NextTab(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.SelectTabByOffset(1); e.Handled = true; }
    private void Accel_PrevTab(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.SelectTabByOffset(-1); e.Handled = true; }
    private void Accel_ToggleSidebar(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.ToggleSidebarCommand.Execute(null); e.Handled = true; }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // VK_OEM_5 (220) is "\\" and VK_OEM_COMMA (188) is ",": neither has a VirtualKey name, so both are raw key presses.
        if ((int)e.Key is not (220 or 188)) return;
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!ctrl) return;
        if ((int)e.Key == 188)
        {
            if (ViewModel.Settings.IsOpen) ViewModel.Settings.Close(); else ViewModel.Settings.Open();
        }
        else ViewModel.ToggleSidebarCommand.Execute(null);
        e.Handled = true;
    }

    // Text boxes keep their own Ctrl+Z/Ctrl+Y; elsewhere they undo/redo workspace edits.
    private void Accel_Undo(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e)
    {
        if (TextInputHasFocus) return;
        if (ViewModel.UndoCommand.CanExecute(null)) ViewModel.UndoCommand.Execute(null);
        e.Handled = true;
    }

    private void Accel_Redo(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e)
    {
        if (TextInputHasFocus) return;
        if (ViewModel.RedoCommand.CanExecute(null)) ViewModel.RedoCommand.Execute(null);
        e.Handled = true;
    }

    private void Accel_Escape(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e)
    {
        if (!ViewModel.Search.IsOpen && !ViewModel.Trash.IsOpen && !ViewModel.Settings.IsOpen) return;
        ViewModel.Search.Close();
        ViewModel.Trash.IsOpen = false;
        ViewModel.Settings.Close();
        e.Handled = true;
    }
}
