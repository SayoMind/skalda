using Skalda.ViewModels;
using Skalda.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Skalda.UI.WinUI.Views;

/// <summary>One open page: cover, icon, title, page options and (until Stage 4) a read-only content preview.</summary>
public sealed partial class PageView : UserControl
{
    public static readonly DependencyProperty TabProperty = DependencyProperty.Register(
        nameof(Tab), typeof(PageTabViewModel), typeof(PageView), new PropertyMetadata(null, (d, _) => ((PageView)d).OnTabChanged()));

    private void StopLiveTimer()
    {
        if (_titleLiveTimer is not { } timer) return;
        timer.Stop();
        timer.Tick -= LiveTick;
        _titleLiveTimer = null;
    }

    private void LiveTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (Tab is { HasPendingTitleEdit: true } cur)
            cur.CommitTitleLive();
    }

    public PageView()
    {
        InitializeComponent();
        TrackResolution();
        Unloaded += (_, _) => StopLiveTimer();
        Loaded += (_, _) => L.Service.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => L.Service.LanguageChanged -= OnLanguageChanged;
        Loaded += (_, _) => FocusTitleIfNew();

        // continue where you left off: the scroll position comes back once the blocks are laid out, and is reported while scrolling
        Loaded += (_, _) => BeginScrollRestore();
        Unloaded += (_, _) => StopScrollRestore();
        Scroller.ViewChanged += Scroller_ViewChanged;
        _colorFlyout = PageColorPicker.Create(() => Tab, () =>
        {
            var focusCover = _focusCoverOnOpen;
            _focusCoverOnOpen = false;
            return focusCover;
        });
        _colorFlyout.Opened += (_, _) => { _colorFlyoutOpen = true; UpdateActionsVisibility(); };
        _colorFlyout.Closed += (_, _) => { _colorFlyoutOpen = false; UpdateActionsVisibility(); };
        // the cover drifts up while scrolling: it must stay inside the body and never draw over the top bar
        PageBody.SizeChanged += (_, e) =>
        {
            ClipPageBody(e.NewSize);
            UpdateContentSheetMinHeight();
        };
        PageRoot.SizeChanged += (_, e) => ClipPageRoot(e.NewSize);
        ContentStack.SizeChanged += (_, _) => AlignToShellGrid();
        Scroller.SizeChanged += (_, _) => UpdateContentSheetMinHeight();
        Loaded += (_, _) => { StartCoverParallax(); UpdateContentSheetMinHeight(); ApplyPaper(); if (Tab is not null) { Tab.Main.AppearanceChanged -= Main_AppearanceChanged; Tab.Main.AppearanceChanged += Main_AppearanceChanged; } };
        Unloaded += (_, _) => { if (Tab is not null) Tab.Main.AppearanceChanged -= Main_AppearanceChanged; };
        Loaded += (_, _) => { if (Tab is not null) { Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged; Tab.Main.AutoSave.StateChanged += AutoSave_StateChanged; ShowSaveState(Tab.Main.AutoSave.State); } };
        Unloaded += (_, _) => { if (Tab is not null) Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged; StopSavePulse(); };
        Loaded += (_, _) => { ApplyHeaderPlates(); UpdateCover(); AlignToShellGrid(); UpdateActionsVisibility(); };
        ActualThemeChanged += (_, _) => { ApplyHeaderPlates(); DispatcherQueue.TryEnqueue(ApplyHeaderPlates); };
        Breadcrumbs.ElementPrepared += (_, _) => DispatcherQueue.TryEnqueue(() => ApplyBreadcrumbStyle(ResolveEffectiveDark()));
        Loaded += (_, _) => { Helpers.ShellGrid.Changed -= ShellGrid_Changed; Helpers.ShellGrid.Changed += ShellGrid_Changed; AlignToShellGrid(); };
        Unloaded += (_, _) => Helpers.ShellGrid.Changed -= ShellGrid_Changed;
        HookHeaderReveal();
        Helpers.SurfaceDepth.Raise(PageActionsPlate, 12);
        Helpers.SurfaceDepth.Raise(SidePanelHost, 32);
        Helpers.SurfaceDepth.Raise(SheetSurface, 12);
        HookPageActionsHover();
    }

    // ------------------------------------------------------------------ the horizontal top-right page actions capsule

    private void ShellGrid_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(AlignToShellGrid);
    private void PageTopBar_SizeChanged(object sender, SizeChangedEventArgs e) => AlignToShellGrid();
    private void SheetHost_SizeChanged(object sender, SizeChangedEventArgs e) => AlignToShellGrid();

    /// <summary>
    /// Anchors the strictly horizontal 5-action <c>PageActionsPlate</c> capsule in the top-right corner of the
    /// cover / page (<c>PageTopBar</c> band, 44 DIP tall) so it never collapses into a vertical column and never
    /// overlaps page headers, database toolbars, or remote banners.
    /// </summary>
    private void AlignToShellGrid()
    {
        if (XamlRoot is null || PageRoot.ActualWidth <= 0) return;
        var slot = Helpers.ShellGrid.Slot;
        var spacing = Helpers.ShellGrid.ColumnSpacing;
        if (Math.Abs(PageActionsButtons.ColumnSpacing - spacing) > 0.25)
            PageActionsButtons.ColumnSpacing = spacing;
        foreach (var col in PageActionsButtons.ColumnDefinitions)
        {
            if (Math.Abs(col.Width.Value - slot) > 0.25)
                col.Width = new GridLength(slot);
        }
        var plateWidth = 8 + 5 * slot + 4 * spacing;
        var plateHeight = slot + 8;
        if (Math.Abs(PageActionsGrid.Width - plateWidth) > 0.25)
            PageActionsGrid.Width = plateWidth;
        if (Math.Abs(PageActionsGrid.Height - plateHeight) > 0.25)
            PageActionsGrid.Height = plateHeight;

        if (SidePanelHost.Visibility == Visibility.Visible && PageRoot.ActualWidth > 0)
        {
            var targetSideW = Math.Clamp(Math.Floor(PageRoot.ActualWidth * 0.38), 260, 380);
            if (Math.Abs(SidePanelHost.Width - targetSideW) > 0.5) SidePanelHost.Width = targetSideW;
        }

        const double rightMargin = 22;
        var topOffset = Math.Max(4, (PageTopBar.Height - plateHeight) / 2.0); // vertically centered inside 52 DIP top bar -> 4 DIP
        var targetMargin = new Thickness(0, topOffset, rightMargin, 0);
        if (PageActionsScrollAnchor.Margin != targetMargin) PageActionsScrollAnchor.Margin = targetMargin;
        if (PageActionsGrid.Margin != default) PageActionsGrid.Margin = new Thickness(0);

        // Keep Presence avatars + SMB badge strictly clear to the left of horizontal PageActionsPlate so they never collide
        var topBarRightClearance = Math.Max(0, rightMargin - PageTopBar.Margin.Right + plateWidth + 8 - PageTopBar.Padding.Right);
        var wantRightHostMargin = new Thickness(0, 0, topBarRightClearance, 0);
        if (PageTopBarRightHost.Margin != wantRightHostMargin)
            PageTopBarRightHost.Margin = wantRightHostMargin;

        SyncActionsScrollTransform();

        // Horizontal top-bar capsule never protrudes into ContentStack, so header/database/banner keep clean full alignment
        if (PageHeader.Margin != default) PageHeader.Margin = new Thickness(0);
        var dbMargin = new Thickness(0, 6, 0, 0);
        if (DatabaseHost.Margin != dbMargin) DatabaseHost.Margin = dbMargin;
        var bannerMargin = new Thickness(0, 0, 0, 12);
        if (RemotePageBanner.Margin != bannerMargin) RemotePageBanner.Margin = bannerMargin;
        UpdateActionsVisibility();
    }

    private void SyncActionsScrollTransform()
    {
        // Anchored cleanly in the fixed top-right PageTopBar band: never drifts over scrolled content or database toolbars
        if (PageActionsScrollAnchor.RenderTransform is Microsoft.UI.Xaml.Media.TranslateTransform tt && Math.Abs(tt.Y) > 0.01)
            tt.Y = 0;
    }

    // ------------------------------------------------------------------ hover reveal of action bar (strict cursor bounds, zero timers)

    private bool _colorFlyoutOpen, _pageMenuFlyoutOpen, _actionsShown, _actionsFocus;
    private Windows.Foundation.Point? _lastPointerInPageRoot;
    private Skalda.Core.Theming.AdaptiveControlPalette? _pageActionPalette;

    private void SyncPageActionButtonsForeground()
    {
        if (_pageActionPalette is not { } p) return;
        var brush = Helpers.ThemeResolver.ToBrush(p.Icon);
        foreach (var btn in new Button[] { PageColorButton, PageCommentsButton, PageHistoryButton, SaveButton, PageMenuButton })
        {
            btn.Foreground = Helpers.ThemeResolver.CloneBrush(brush);
            Helpers.ThemeResolver.PropagateIconForeground(btn, brush);
        }
    }

    private void HookPageActionsHover()
    {
        var onPointer = new PointerEventHandler((_, e) =>
        {
            _lastPointerInPageRoot = e.GetCurrentPoint(PageRoot).Position;
            UpdateActionsVisibility();
        });
        PageRoot.AddHandler(PointerEnteredEvent, onPointer, handledEventsToo: true);
        PageRoot.AddHandler(PointerMovedEvent, onPointer, handledEventsToo: true);
        PageRoot.AddHandler(PointerExitedEvent, new PointerEventHandler((_, e) =>
        {
            var pt = e.GetCurrentPoint(PageRoot).Position;
            if (pt.X < 0 || pt.Y < 0 || pt.X >= PageRoot.ActualWidth || pt.Y >= PageRoot.ActualHeight)
            {
                _lastPointerInPageRoot = null;
                UpdateActionsVisibility();
            }
        }), handledEventsToo: true);
        PageRoot.AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) =>
        {
            _lastPointerInPageRoot = null;
            UpdateActionsVisibility();
        }), handledEventsToo: true);

        foreach (var btn in new Button[] { PageColorButton, PageCommentsButton, PageHistoryButton, SaveButton, PageMenuButton })
        {
            btn.GotFocus += (_, _) => { _actionsFocus = true; UpdateActionsVisibility(); };
            btn.LostFocus += (_, _) =>
            {
                _actionsFocus = PageColorButton.FocusState != FocusState.Unfocused
                    || PageCommentsButton.FocusState != FocusState.Unfocused
                    || PageHistoryButton.FocusState != FocusState.Unfocused
                    || SaveButton.FocusState != FocusState.Unfocused
                    || PageMenuButton.FocusState != FocusState.Unfocused;
                UpdateActionsVisibility();
            };
        }
    }

    internal ScrollViewer PaperScroller => Scroller;

    internal void AnimateContents() => Helpers.Motion.ContentSwitch(ContentStack);

    private void UpdateActionsVisibility()
    {
        var show = Scroller.VerticalOffset <= 1 || _colorFlyoutOpen || _pageMenuFlyoutOpen || _actionsFocus;
        if (!show && _lastPointerInPageRoot is { } pt && PageRoot.ActualWidth > 0)
        {
            var col0Width = SidePanelHost.Visibility == Visibility.Visible
                ? Math.Max(1, PageRoot.ActualWidth - SidePanelHost.ActualWidth - SidePanelHost.Margin.Left)
                : PageRoot.ActualWidth;
            if (pt.X >= 0 && pt.X <= col0Width && pt.Y >= 0)
            {
                if (Tab is { HasCover: true })
                {
                    var visibleCoverBottom = Math.Max(PageTopBar.Height, PageTopBar.Height + CoverSpacer.Height - Scroller.VerticalOffset);
                    show = pt.Y <= visibleCoverBottom || IsPointOverElement(PageActionsGrid, pt);
                }
                else
                {
                    var headerBottom = PageTopBar.Height + 136;
                    if (TitleBox.ActualHeight > 0 && TitleBox.XamlRoot is not null)
                    {
                        try
                        {
                            var b = TitleBox.TransformToVisual(PageRoot).TransformPoint(new Windows.Foundation.Point(0, TitleBox.ActualHeight)).Y;
                            if (b > PageTopBar.Height) headerBottom = b;
                        }
                        catch (ArgumentException) { }
                    }
                    show = pt.Y <= Math.Max(PageTopBar.Height + 12, headerBottom) || IsPointOverElement(PageActionsGrid, pt);
                }
            }
        }
        if (_actionsShown == show) return;
        _actionsShown = show;
        if (show) SyncPageActionButtonsForeground();
        PageActionsGrid.Opacity = show ? 1 : 0;
    }

    private bool IsPointOverElement(FrameworkElement element, Windows.Foundation.Point pointInPageRoot)
    {
        if (element.ActualWidth <= 0 || element.ActualHeight <= 0 || element.Visibility != Visibility.Visible || element.XamlRoot is null) return false;
        try
        {
            var rect = element.TransformToVisual(PageRoot).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
            return pointInPageRoot.X >= rect.Left && pointInPageRoot.X <= rect.Right && pointInPageRoot.Y >= rect.Top && pointInPageRoot.Y <= rect.Bottom;
        }
        catch (ArgumentException) { return false; }
    }

    internal bool ActionsBarShown => _actionsShown;

    private static FrameworkElement? FindRootGrid(DependencyObject node)
    {
        FrameworkElement? top = null;
        for (var cur = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node); cur is not null; cur = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(cur))
            if (cur is FrameworkElement fe)
            {
                if (fe.Name == "RootGrid") return fe;
                top = fe;
            }
        return top;
    }

    // ------------------------------------------------------------------ header: "Add icon" / "Add cover" on hover

    private bool _headerHot, _headerFocus, _addIconHot, _addCoverHot;
    private Skalda.Core.Theming.AdaptiveControlPalette? _headerActionPalette;

    private void HookHeaderReveal()
    {
        PageHeader.AddHandler(PointerEnteredEvent, new PointerEventHandler((_, _) => { _headerHot = true; UpdateHeaderActions(); }), true);
        PageHeader.AddHandler(PointerExitedEvent, new PointerEventHandler((_, _) => { _headerHot = false; UpdateHeaderActions(); }), true);
        PageHeader.AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) => { _headerHot = false; UpdateHeaderActions(); }), true);
        HeaderActions.GotFocus += (_, _) => { _headerFocus = true; UpdateHeaderActions(); SyncHeaderActionButtonsForeground(); };
        HeaderActions.LostFocus += (_, _) => { _headerFocus = false; UpdateHeaderActions(); SyncHeaderActionButtonsForeground(); };

        AddIconButton.PointerEntered += (_, _) => { _addIconHot = true; SyncHeaderActionButtonsForeground(); };
        AddIconButton.PointerExited += (_, _) => { _addIconHot = false; SyncHeaderActionButtonsForeground(); };
        AddIconButton.PointerCanceled += (_, _) => { _addIconHot = false; SyncHeaderActionButtonsForeground(); };
        AddCoverButton.PointerEntered += (_, _) => { _addCoverHot = true; SyncHeaderActionButtonsForeground(); };
        AddCoverButton.PointerExited += (_, _) => { _addCoverHot = false; SyncHeaderActionButtonsForeground(); };
        AddCoverButton.PointerCanceled += (_, _) => { _addCoverHot = false; SyncHeaderActionButtonsForeground(); };
    }

    private void SyncHeaderActionButtonsForeground()
    {
        if (_headerActionPalette is not { } p) return;
        var iconHot = _addIconHot || AddIconButton.FocusState != FocusState.Unfocused;
        var coverHot = _addCoverHot || AddCoverButton.FocusState != FocusState.Unfocused;
        var iconBrush = Helpers.ThemeResolver.ToBrush(iconHot ? p.PrimaryText : p.SecondaryText);
        var coverBrush = Helpers.ThemeResolver.ToBrush(coverHot ? p.PrimaryText : p.SecondaryText);
        AddIconGlyph.Foreground = iconBrush;
        AddIconLabel.Foreground = iconBrush;
        AddIconButton.Foreground = iconBrush;
        AddCoverGlyph.Foreground = coverBrush;
        AddCoverLabel.Foreground = coverBrush;
        AddCoverButton.Foreground = coverBrush;
    }

    private bool _headerShown;

    /// <summary>
    /// The add buttons are hidden (transparent, not clickable) until the pointer is over the header or the keyboard reaches them,
    /// then fade in with a 4 DIP rise; they fade out again when the pointer leaves.
    /// </summary>
    private void UpdateHeaderActions()
    {
        var show = (_headerHot || _headerFocus) && Tab is not { IsReadOnlyEffective: true };
        if (show == _headerShown) return;
        _headerShown = show;
        Helpers.Motion.HoverReveal(HeaderActions, show, System.Numerics.Vector2.Zero);
    }

    /// <summary>For the UI tests: whether the add-icon / add-cover buttons are revealed.</summary>
    internal bool HeaderActionsShown => _headerShown;

    // ------------------------------------------------------------------ backlinks

    private void Backlink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id } || Tab is null) return;
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl) Tab.Main.OpenPage(id); else Tab.Main.NavigateCurrentTab(id);
    }

    private void UpdateBacklinksChevron()
    {
        if (Tab is null) return;
        BacklinksChevron.Data = Helpers.Icons.Geometry(Tab.BacklinksExpanded ? "chevron-down" : "chevron-right");
        if (Tab.BacklinksExpanded) Helpers.Motion.Enter(BacklinksList, 4);
    }

    public PageTabViewModel? Tab
    {
        get => (PageTabViewModel?)GetValue(TabProperty);
        set => SetValue(TabProperty, value);
    }

    private PageTabViewModel? _subscribed;

    private void OnLanguageChanged(object? sender, EventArgs e) => BuildQuickStart();

    private void OnTabChanged()
    {
        if (_subscribed is not null)
        {
            _subscribed.RowProperties.CollectionChanged -= RowProperties_CollectionChanged;
            _subscribed.PropertyChanged -= Tab_PropertyChanged;
            _subscribed.Comments.Reloaded -= Comments_Reloaded;
            _subscribed.Main.AppearanceChanged -= Main_AppearanceChanged;
            _subscribed.Main.AutoSave.StateChanged -= AutoSave_StateChanged;
            _subscribed.Main.P2P.Coordinator.PresenceChanged -= OnPresenceChanged;
            _subscribed.Main.P2P.Coordinator.StateChanged -= OnP2PStateChanged;
            _subscribed.Main.P2P.NavigateToBlockRequested -= OnNavigateToBlockRequested;
            _subscribed.Editor.FocusedBlockChanged -= Editor_FocusedBlockChanged;
            _subscribed.Editor.BlocksRefreshed -= Editor_BlocksRefreshed;
            _subscribed.Editor.PendingChanged -= Editor_PendingChangedForPresence;
        }
        _subscribed = Tab;
        if (Tab is not null)
        {
            Tab.RowProperties.CollectionChanged += RowProperties_CollectionChanged;
            Tab.PropertyChanged += Tab_PropertyChanged;
            Tab.Comments.Reloaded += Comments_Reloaded;
            Tab.Main.AppearanceChanged -= Main_AppearanceChanged;
            Tab.Main.AppearanceChanged += Main_AppearanceChanged;
            Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged;
            Tab.Main.AutoSave.StateChanged += AutoSave_StateChanged;
            Tab.Main.P2P.Coordinator.PresenceChanged -= OnPresenceChanged;
            Tab.Main.P2P.Coordinator.PresenceChanged += OnPresenceChanged;
            Tab.Main.P2P.Coordinator.StateChanged -= OnP2PStateChanged;
            Tab.Main.P2P.Coordinator.StateChanged += OnP2PStateChanged;
            Tab.Main.P2P.NavigateToBlockRequested -= OnNavigateToBlockRequested;
            Tab.Main.P2P.NavigateToBlockRequested += OnNavigateToBlockRequested;
            Tab.Editor.FocusedBlockChanged -= Editor_FocusedBlockChanged;
            Tab.Editor.FocusedBlockChanged += Editor_FocusedBlockChanged;
            Tab.Editor.BlocksRefreshed -= Editor_BlocksRefreshed;
            Tab.Editor.BlocksRefreshed += Editor_BlocksRefreshed;
            Tab.Editor.PendingChanged -= Editor_PendingChangedForPresence;
            Tab.Editor.PendingChanged += Editor_PendingChangedForPresence;
            ShowSaveState(Tab.Main.AutoSave.State);
        }
        else
        {
            StopScrollRestore();
            StopSavePulse();
        }
        StopScrollRestore();
        _titleLiveTimer?.Stop();
        // Reset scroll and hover flags when a pooled PageView is reassigned to a different Tab (>12 tabs LRU reuse)
        _lastPointerInPageRoot = null;
        _headerHot = false;
        _headerFocus = false;
        _actionsShown = false;
        _headerShown = false;
        DismissPopups();
        if (IsLoaded) Scroller.ChangeView(0, 0, null, disableAnimation: true);

        Bindings.Update();
        BuildSidePanel();
        UpdateCommentCount();
        UpdateContentSheetMinHeight();
        UpdateCover();
        ApplyPaper();
        ApplyHeaderPlates();
        BuildQuickStart();
        BuildRowProperties();
        UpdatePresenceStack();
        FocusTitleIfNew();
        if (IsLoaded) BeginScrollRestore();
    }

    /// <summary>Closes any open Flyouts/Pickers owned by this PageView when the tab is hidden or reassigned in the LRU pool.</summary>
    internal void DismissPopups()
    {
        try { _colorFlyout.Hide(); } catch { }
        try { IconFlyout?.Hide(); } catch { }
        try { PageMenuButton?.Flyout?.Hide(); } catch { }
        try { EditorView?.DismissPickerIfOpen(); } catch { }
    }

    private long _lastOutboundPresenceMs;

    private void OnPresenceChanged(IReadOnlyList<Skalda.Core.P2P.PeerPresenceState> _) =>
        DispatcherQueue.TryEnqueue(UpdatePresenceStack);

    private void OnP2PStateChanged() =>
        DispatcherQueue.TryEnqueue(UpdatePresenceStack);

    private void Editor_BlocksRefreshed(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(UpdatePresenceStack);

    private void Editor_FocusedBlockChanged(object? sender, string? blockId)
    {
        if (Tab is not { Main.P2P.IsAuthenticated: true } tab || tab.Main.IsDisposed) return;
        if (blockId is null && tab.IsEditingTitle) return;
        _lastOutboundPresenceMs = Environment.TickCount64;
        _ = tab.Main.P2P.Coordinator.BroadcastPresenceAsync(tab.PageId, blockId, 0);
    }

    private void Editor_PendingChangedForPresence(object? sender, EventArgs e)
    {
        if (Tab is not { Main.P2P.IsAuthenticated: true } tab) return;
        var now = Environment.TickCount64;
        if (now - _lastOutboundPresenceMs < 4000) return;
        var focusedBlockId = tab.FocusBlockId ?? tab.Editor.AllBlocks().FirstOrDefault(b => b.IsFocused)?.Id;
        if (string.IsNullOrEmpty(focusedBlockId)) return;
        _lastOutboundPresenceMs = now;
        _ = tab.Main.P2P.Coordinator.BroadcastPresenceAsync(tab.PageId, focusedBlockId, Math.Max(0, tab.FocusCaret));
    }

    private void OnNavigateToBlockRequested(string pageId, string? blockId)
    {
        if (Tab is null || Tab.PageId != pageId || string.IsNullOrEmpty(blockId)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded || XamlRoot is null || Tab is null) return;
            if (EditorView.FindBlock(blockId) is { } view)
                view.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true });
        });
    }

    private void PresenceAvatar_Click(object sender, RoutedEventArgs e)
    {
        if (Tab is null || sender is not FrameworkElement { Tag: string peerId }) return;
        if (PresenceAvatars.ItemsSource is IEnumerable<Skalda.ViewModels.Collaboration.PresenceBadgeItem> items &&
            items.FirstOrDefault(i => i.PeerId == peerId) is { } badge)
        {
            Tab.Main.P2P.JumpToPeerBlock(badge);
        }
    }

    private string _lastPresenceAvatarSignature = "";

    private void UpdatePresenceStack()
    {
        if (Tab is null)
        {
            PresenceStackHost.Visibility = Visibility.Collapsed;
            PresenceAvatars.ItemsSource = null;
            _lastPresenceAvatarSignature = "";
            ApplyTitlePresence(null);
            return;
        }
        var dark = ResolveEffectiveDark();
        var pageBodyBg = Helpers.ThemeResolver.ToRgb(Helpers.PageSurface.ColorFor(Tab.Palette, dark));
        var topBarBg = pageBodyBg;
        if (Tab.HasCover && Tab.Cover is { } cov)
        {
            if (cov.StartsWith("color:", StringComparison.Ordinal) && Skalda.Core.Theming.Rgb.TryParse(cov[6..], out var coverRgb))
                topBarBg = coverRgb;
            else if (Skalda.Core.Theming.ConceptACovers.ResolveOrFallback(cov) is { } artDef)
                topBarBg = artDef.Top;
            else
                topBarBg = Helpers.ThemeResolver.ToRgb(ComputeCoverBackingColor(Tab, dark));
        }

        var avatarBadges = Tab.Main.P2P.GetPresenceBadges(Tab.PageId, topBarBg);
        var blockBadges = topBarBg == pageBodyBg ? avatarBadges : Tab.Main.P2P.GetPresenceBadges(Tab.PageId, pageBodyBg);
        PresenceStackHost.Visibility = avatarBadges.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var sig = string.Join("|", avatarBadges.Select(b => $"{b.PeerId}:{b.Initials}:{b.BackgroundHex}:{b.ForegroundHex}:{b.BadgeLabel}"));
        if (!string.Equals(sig, _lastPresenceAvatarSignature, StringComparison.Ordinal))
        {
            _lastPresenceAvatarSignature = sig;
            PresenceAvatars.ItemsSource = avatarBadges;
        }

        // Keep Presence avatar rings harmonised with cover backing when a cover is active (no stark dark ring on light cover)
        var ringBrush = Tab.HasCover
            ? new Microsoft.UI.Xaml.Media.SolidColorBrush(ComputeCoverBackingColor(Tab, dark))
            : Helpers.PageSurface.Active;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            UpdatePresenceAvatarRings(PresenceAvatars, ringBrush);
        });

        var byBlock = blockBadges
            .Where(b => !string.IsNullOrEmpty(b.BlockId))
            .GroupBy(b => b.BlockId!)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        byBlock.TryGetValue(Skalda.Core.P2P.P2PConstants.TitlePresenceBlockId, out var titlePresence);
        ApplyTitlePresence(titlePresence);

        foreach (var b in Tab.Editor.AllBlocks())
        {
            if (byBlock.TryGetValue(b.Id, out var badge))
            {
                b.PresencePeerName = badge.DisplayName;
                b.PresenceDeviceName = badge.DeviceName;
                b.PresenceLabel = string.IsNullOrWhiteSpace(badge.BadgeLabel) ? badge.DisplayName : badge.BadgeLabel;
                b.PresenceBackgroundHex = badge.BackgroundHex;
                b.PresenceForegroundHex = badge.ForegroundHex;
            }
            else if (b.HasPresence)
            {
                b.PresencePeerName = null;
                b.PresenceDeviceName = null;
                b.PresenceLabel = null;
                b.PresenceBackgroundHex = null;
                b.PresenceForegroundHex = null;
            }
        }
    }

    private void ApplyTitlePresence(Skalda.ViewModels.Collaboration.PresenceBadgeItem? badge)
    {
        if (badge is null)
        {
            TitlePresenceBadge.Visibility = Visibility.Collapsed;
            TitlePresenceContour.Visibility = Visibility.Collapsed;
            TitlePresenceStripe.Visibility = Visibility.Collapsed;
            return;
        }
        var accent = Helpers.Bind.HexBrush(badge.BackgroundHex);
        var fg = Helpers.Bind.HexBrush(badge.ForegroundHex);
        var tint = Helpers.Bind.HexAlphaBrush(badge.BackgroundHex, 0.08);
        TitlePresenceBadge.Background = accent;
        TitlePresenceDot.Fill = fg;
        TitlePresenceLabel.Foreground = fg;
        TitlePresenceLabel.Text = string.IsNullOrWhiteSpace(badge.BadgeLabel) ? badge.DisplayName : badge.BadgeLabel;
        TitlePresenceContour.BorderBrush = accent;
        TitlePresenceContour.Background = tint;
        TitlePresenceStripe.Background = accent;
        TitlePresenceBadge.Visibility = Visibility.Visible;
        TitlePresenceContour.Visibility = Visibility.Visible;
        TitlePresenceStripe.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ scroll position (session restore)

    private double? _restoreY;
    private int _restoreTries;
    private bool _restoring;

    /// <summary>The most layout passes a restore waits for lazily loaded blocks before it settles for the furthest reachable point.</summary>
    private const int MaxRestorePasses = 240;

    /// <summary>
    /// Applies the tab's remembered scroll position (from the last session, or from before the tab was switched away) once the page's
    /// content is tall enough to reach it. The block list is virtualized, so its extent grows as blocks are realized: the restore waits
    /// for layout passes (stepping to the end of the current extent now and then so more blocks load) instead of scrolling once and being
    /// thrown back to the top. Scroll reports are ignored meanwhile, so the remembered position is never overwritten with 0.
    /// </summary>
    private void BeginScrollRestore()
    {
        if (Tab is null) return;
        StopScrollRestore();
        _restoreY = Tab.PendingScroll ?? (Tab.ScrollOffset > 0.5 && Scroller.VerticalOffset < 0.5 ? Tab.ScrollOffset : null);
        if (_restoreY is null)
        {
            Tab.ScrollRestored();
            RestoreFocus();
            return;
        }
        _restoring = true;
        _restoreTries = 0;
        Scroller.LayoutUpdated += Scroller_LayoutUpdated;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, TryRestoreScroll);
    }

    private void StopScrollRestore()
    {
        Scroller.LayoutUpdated -= Scroller_LayoutUpdated;
        _restoring = false;
    }

    private void Scroller_LayoutUpdated(object? sender, object e) => TryRestoreScroll();

    private void TryRestoreScroll()
    {
        if (!_restoring || _restoreY is not { } y || Tab is null || Scroller.ActualHeight <= 0) return;
        _restoreTries++;
        if (Scroller.ScrollableHeight >= y - 0.5 || _restoreTries > MaxRestorePasses)
        {
            var target = Math.Min(y, Scroller.ScrollableHeight);
            if (Math.Abs(Scroller.VerticalOffset - target) <= 0.5)
            {
                StopScrollRestore();
                Tab.ScrollRestored();
                Tab.ReportScroll(Scroller.VerticalOffset, Scroller.HorizontalOffset);
                RestoreFocus();
                return;
            }
            Scroller.ChangeView(null, target, null, disableAnimation: true);
        }
        else if (_restoreTries % 6 == 0 && Scroller.VerticalOffset < Scroller.ScrollableHeight - 0.5)
        {
            Scroller.ChangeView(null, Scroller.ScrollableHeight, null, disableAnimation: true); // realize more blocks
        }
    }

    private void Scroller_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        // The fixed header is still part of the picture while the sheet travels over it.
        var paperOffset = Scroller.VerticalOffset - (Tab is { HasCover: true } ? CoverSpacer.ActualHeight : 0);
        PageTopFade.Opacity = Math.Clamp(paperOffset / 10, 0, 1);
        PaperRim.Opacity = paperOffset >= 0 ? 1 : 0;
        SyncActionsScrollTransform();
        UpdateActionsVisibility();
        if (_restoring || Tab is null || !IsLoaded) return;
        Tab.ReportScroll(Scroller.VerticalOffset, Scroller.HorizontalOffset);
    }

    /// <summary>Puts the caret back into the block it was in when the session ended (only on the active tab).</summary>
    private void RestoreFocus()
    {
        if (Tab?.PendingFocusBlockId is not { } id || !ReferenceEquals(Tab.Main.SelectedTab, Tab)) return;
        Tab.FocusRestored();
        var caret = Tab.FocusCaret;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (Tab?.Editor.Find(id) is not null) Tab.Editor.Focus(id, caret);
        });
    }

    private void Tab_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PageTabViewModel.IsReadOnlyEffective): BuildRowProperties(); break;
            case nameof(PageTabViewModel.SidePanel): BuildSidePanel(); break;
            case nameof(PageTabViewModel.Cover):
            case nameof(PageTabViewModel.CoverImagePath): UpdateContentSheetMinHeight(); UpdateCover(); ApplyPaper(); AlignToShellGrid(); ApplyHeaderPlates(); break;
            case nameof(PageTabViewModel.Background):
            case nameof(PageTabViewModel.Palette): ApplyHeaderPlates(); break;
            case nameof(PageTabViewModel.CoverOffset): LayoutCover(); break;
            case nameof(PageTabViewModel.BacklinksExpanded): UpdateBacklinksChevron(); break;
            case nameof(PageTabViewModel.HasBreadcrumbs): DispatcherQueue.TryEnqueue(() => ApplyBreadcrumbStyle(ResolveEffectiveDark())); break;
        }
    }

    // ------------------------------------------------------------------ appearance & cover

    private bool _focusCoverOnOpen;

    private void PageColorButton_Click(object sender, RoutedEventArgs e)
    {
        _focusCoverOnOpen = false;
        _colorFlyout.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight;
        _colorFlyout.ShowAt(PageColorButton);
    }

    private void AddCover_Click(object sender, RoutedEventArgs e)
    {
        if (Tab is null) return;
        _focusCoverOnOpen = true;
        _colorFlyout.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom;
        _colorFlyout.ShowAt((FrameworkElement)sender);
    }

    // ------------------------------------------------------------------ cover painting

    /// <summary>The cover area's height: the 52 DIP top bar plus the 220 DIP visible cover + 24 DIP sheet overlap.</summary>
    public const double CoverHeight = 296;

    /// <summary>The cover box: the page's width and the cover area's height (page coordinates; the tab above uses the same layout).</summary>
    internal (double Width, double Height) CoverBox => (CoverArea.ActualWidth > 0 ? CoverArea.ActualWidth : PageRoot.ActualWidth, CoverArea.Height);

    /// <summary>The page's top-left (the cover's origin), for the tab that continues the cover.</summary>
    internal FrameworkElement CoverOrigin => CoverArea;

    /// <summary>Raised when the cover's layout changes (size, picture, position), so the tab above can follow.</summary>
    internal static event EventHandler<PageTabViewModel>? CoverLayoutChanged;

    private string? _coverSource;

    /// <summary>
    /// Paints the cover: a colour as a plain brush, a gradient as an absolute brush over the virtual cover box, a picture (uploaded or a
    /// procedural pattern) as an Image laid out like CSS "cover" over that box (Core <see cref="Skalda.Core.Theming.CoverGeometry"/>).
    /// </summary>
    private CornerRadius _outerCorners = new(0, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius, Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);

    internal void SyncOuterCorners(CornerRadius outerCorners)
    {
        _outerCorners = outerCorners;
        var hasCover = Tab is { HasCover: true };
        var topCorners = new CornerRadius(outerCorners.TopLeft, outerCorners.TopRight, 0, 0);
        PlainHeader.CornerRadius = topCorners;
        CoverTopCornerBacking.CornerRadius = topCorners;
        CoverArea.CornerRadius = topCorners;
        PageBodySurfaceBacking.CornerRadius = hasCover
            ? new CornerRadius(0, 0, outerCorners.BottomRight, outerCorners.BottomLeft)
            : outerCorners;
        ClipPageRoot(new Windows.Foundation.Size(PageRoot.ActualWidth, PageRoot.ActualHeight));
        ClipPageBody(new Windows.Foundation.Size(PageBody.ActualWidth, PageBody.ActualHeight));
        ClipCoverArea(CoverBox.Width, CoverBox.Height);
        ClipSheetPaper();
    }

    private void ClipPageRoot(Windows.Foundation.Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        MainWindow.ClipRoundedElement(PageRoot, size, _outerCorners);
    }

    private void ClipPageBody(Windows.Foundation.Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        MainWindow.ClipRoundedElement(PageBody, size, new CornerRadius(10, 10, _outerCorners.BottomRight, _outerCorners.BottomLeft));
    }

    private void ClipCoverArea(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        MainWindow.ClipRoundedElement(CoverArea, new Windows.Foundation.Size(width, height), new CornerRadius(_outerCorners.TopLeft, _outerCorners.TopRight, 0, 0));
    }

    private void UpdateCover()
    {
        var hasCover = Tab is { HasCover: true };
        var dark = ResolveEffectiveDark();
        // Keep top cover backing strictly inside the upper 296 DIP cover region (NEVER stretching down behind the bottom 10 DIP corners!)
        // and keep opaque white/page backing strictly below the visible cover window so neither top nor bottom corner arcs ever bleed!
        PlainHeader.Visibility = hasCover ? Visibility.Collapsed : Visibility.Visible;
        CoverTopCornerBacking.Visibility = hasCover ? Visibility.Visible : Visibility.Collapsed;
        CoverTopCornerBacking.Background = hasCover ? new Microsoft.UI.Xaml.Media.SolidColorBrush(ComputeCoverBackingColor(Tab, dark)) : null;
        CoverTopCornerBacking.CornerRadius = new CornerRadius(_outerCorners.TopLeft, _outerCorners.TopRight, 0, 0);
        if (hasCover) PageTopFade.Opacity = 0;
        PaperRim.Opacity = hasCover && Scroller.VerticalOffset < CoverSpacer.Height ? 0 : 1;
        NightTint.Background = Helpers.CoverPaint.Night(Tab?.Cover, dark);
        CoverArea.Visibility = hasCover ? Visibility.Visible : Visibility.Collapsed;
        CoverSpacer.Visibility = hasCover ? Visibility.Visible : Visibility.Collapsed;
        PageBodySurfaceBacking.Margin = hasCover ? new Thickness(0, 282, 0, 0) : new Thickness(0, 62, 0, 0);
        PageBodySurfaceBacking.CornerRadius = hasCover
            ? new CornerRadius(0, 0, _outerCorners.BottomRight, _outerCorners.BottomLeft)
            : _outerCorners;

        var kind = Helpers.CoverPaint.KindOf(Tab?.Cover, Tab?.CoverImagePath);
        if (kind == Helpers.CoverPaint.Kind.Picture)
        {
            var key = Tab!.CoverImagePath ?? Tab.Cover;
            if (_coverSource != key)
            {
                ReleaseDetail();
                CoverImage.Source = Helpers.CoverPaint.PictureSource(Tab.Cover, Tab.CoverImagePath, decodeWidth: 1280);
                _coverSource = key;
            }
            CoverImage.Visibility = Visibility.Visible;
            CoverArea.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ComputeCoverBackingColor(Tab, ResolveEffectiveDark()));
        }
        else
        {
            ReleaseDetail();
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
            _coverSource = null;
            CoverArea.Background = kind switch
            {
                Helpers.CoverPaint.Kind.Color => Helpers.Bind.CoverBrush(Tab!.Cover),
                _ => null,
            };
        }
        LayoutCover();
    }

    private static void UpdatePresenceAvatarRings(DependencyObject root, Microsoft.UI.Xaml.Media.Brush ringBrush)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Border { Name: "PresenceAvatarRing" } ring)
                ring.BorderBrush = ringBrush;
            else
                UpdatePresenceAvatarRings(child, ringBrush);
        }
    }

    private void CoverArea_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutCover();
    private void CoverImage_ImageOpened(object sender, RoutedEventArgs e)
    {
        LayoutCover();
        DispatcherQueue.TryEnqueue(() => { if (IsLoaded) ApplyBreadcrumbStyle(ResolveEffectiveDark()); });
    }

    private void CoverImage_ImageFailed(object sender, ExceptionRoutedEventArgs e)
    {
        // Corrupted or unreadable image asset: fall back cleanly to coverless page chrome
        CoverImage.Source = null;
        CoverImage.Visibility = Visibility.Collapsed;
        CoverTopCornerBacking.Visibility = Visibility.Collapsed;
        CoverArea.Visibility = Visibility.Collapsed;
        CoverSpacer.Visibility = Visibility.Collapsed;
        PlainHeader.Visibility = Visibility.Visible;
        PageBodySurfaceBacking.Margin = new Thickness(0, 62, 0, 0);
        PageBodySurfaceBacking.CornerRadius = _outerCorners;
        _coverSource = null;
        UpdateContentSheetMinHeight();
        ApplyPaper();
        ApplyHeaderPlates();
        AlignToShellGrid();
    }

    private void LayoutCover()
    {
        var (w, h) = CoverBox;
        if (w <= 0) return;
        ClipCoverArea(w, h);
        RequestDetail();
        if (CoverImage.Source is { } src && Helpers.CoverPaint.PixelSize(src) is { W: > 0, H: > 0 } px && Tab is not null)
        {
            var rect = Helpers.CoverPaint.PictureRect(w, h, px, Tab.HasImageCover ? Tab.CoverOffset : 0, (0, 0));
            CoverImage.Width = rect.Width;
            CoverImage.Height = rect.Height;
            Canvas.SetLeft(CoverImage, rect.X);
            Canvas.SetTop(CoverImage, rect.Y);
        }
        if (Tab is not null) CoverLayoutChanged?.Invoke(this, Tab);
    }

    // ------------------------------------------------------------------ the top bar's plates

    private bool ResolveEffectiveDark() => Tab?.Main is { } m ? m.IsDarkTheme : Helpers.ThemeResolver.IsDark;

    internal static Windows.UI.Color ComputeCoverBackingColor(PageTabViewModel? tab, bool dark)
    {
        if (tab is not { HasCover: true } || string.IsNullOrEmpty(tab.Cover))
            return Helpers.PageSurface.ColorFor(tab?.Palette, dark);

        var cov = tab.Cover;
        if (cov.StartsWith("color:", StringComparison.Ordinal) && Skalda.Core.Theming.Rgb.TryParse(cov[6..], out var rgb))
            return Windows.UI.Color.FromArgb(255, rgb.R, rgb.G, rgb.B);

        if (Skalda.Core.Theming.ConceptACovers.ResolveOrFallback(cov) is { } artDef)
            return Windows.UI.Color.FromArgb(255, artDef.Top.R, artDef.Top.G, artDef.Top.B);

        var tone = cov.StartsWith("asset:", StringComparison.Ordinal)
            ? Skalda.Core.Theming.CoverToneAnalyzer.Cached(cov[6..])
            : Skalda.Core.Theming.CoverToneAnalyzer.ForValue(cov);
        if (tone is { } t)
        {
            var v = (byte)Math.Clamp(Math.Round(Skalda.Core.Theming.ColorSpace.LinearToSrgb(Math.Clamp(t.Mean, 0.02, 0.85)) * 255.0), 18, 220);
            return Windows.UI.Color.FromArgb(255, v, v, v);
        }

        return dark ? Windows.UI.Color.FromArgb(255, 32, 35, 42) : Windows.UI.Color.FromArgb(255, 52, 58, 70);
    }

    /// <summary>
    /// Refreshes all page surface colors, page action buttons, breadcrumbs, title/editor foregrounds, and block colors on
    /// theme switches (Light ↔ Dark), page-color changes, or cover changes so nothing ever sticks in a prior theme.
    /// </summary>
    internal void ApplyHeaderPlates()
    {
        var dark = ResolveEffectiveDark();
        var targetTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (RequestedTheme != targetTheme) RequestedTheme = targetTheme;

        NightTint.Background = Helpers.CoverPaint.Night(Tab?.Cover, dark);
        var paper = Helpers.PageSurface.ColorFor(Tab?.Palette, dark);
        PaperFadeEnd.Color = Windows.UI.Color.FromArgb(0, paper.R, paper.G, paper.B);
        PaperRim.BorderBrush = dark ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(37, 255, 237, 211)) : null;
        var actionButtons = new Button[] { PageColorButton, PageCommentsButton, PageHistoryButton, SaveButton, PageMenuButton };
        Skalda.Core.Theming.AdaptiveControlPalette activeActionPalette;
        if (Tab?.HasCover == true)
        {
            var c = Skalda.Core.Theming.HeaderPlates.ScrimColor(dark);
            var alpha = Skalda.Core.Theming.HeaderPlates.ScrimOpacity(dark);
            PageActionsPlate.Background = Helpers.SurfaceDepth.Plate(new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B)));
            var (rimRgb, rimAlpha) = Skalda.Core.Theming.AdaptiveContrastEngine.ComputeTonalPlateBorder(c, dark);
            PageActionsPlate.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(rimAlpha, rimRgb.R, rimRgb.G, rimRgb.B));
            PageActionsPlate.BorderThickness = new Thickness(1);
            // Compute guaranteed WCAG AA ink against the semi-opaque scrim composited over black/white covers
            var overDark = Skalda.Core.Theming.Wcag.CompositeOver(c, alpha, new Skalda.Core.Theming.Rgb(0, 0, 0));
            var overLight = Skalda.Core.Theming.Wcag.CompositeOver(c, alpha, new Skalda.Core.Theming.Rgb(255, 255, 255));
            var bestInk = Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([overDark, overLight], Skalda.Core.Theming.Wcag.AaNormalText);
            activeActionPalette = Skalda.Core.Theming.Wcag.ComputeAdaptivePalette([overDark, overLight]) with
            {
                PrimaryText = bestInk,
                Icon = bestInk,
            };
        }
        else
        {
            var pageRgb = Helpers.ThemeResolver.ToRgb(Helpers.PageSurface.ColorFor(Tab?.Palette, dark));
            var disableTransparency = Tab?.Main.Appearance.DisableTransparency ?? false;
            var (plateRgb, plateAlpha, platePalette) = Skalda.Core.Theming.AdaptiveContrastEngine.ComputeTonalShellPlate([pageRgb], dark, disableTransparency);
            var (rimRgb, rimAlpha) = Skalda.Core.Theming.AdaptiveContrastEngine.ComputeTonalPlateBorder(plateRgb, dark);
            PageActionsPlate.Background = Helpers.SurfaceDepth.Plate(new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(plateAlpha, plateRgb.R, plateRgb.G, plateRgb.B)));
            PageActionsPlate.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(rimAlpha, rimRgb.R, rimRgb.G, rimRgb.B));
            PageActionsPlate.BorderThickness = new Thickness(1);
            activeActionPalette = platePalette;
        }
        _pageActionPalette = activeActionPalette;
        PageActionsGrid.RequestedTheme = activeActionPalette.IsDarkSurface ? ElementTheme.Dark : ElementTheme.Light;
        foreach (var b in actionButtons) Helpers.Toolbar.SetCustomSurface(b, activeActionPalette);
        SyncPageActionButtonsForeground();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(PageActionsPlate, Tab?.HasCover == true ? "plate=cover" : "plate=quiet");

        ApplyPageContentContrast(dark);
        ApplyBreadcrumbStyle(dark);
        UpdatePresenceStack();
        AlignToShellGrid();
    }

    private void ApplyPageContentContrast(bool dark)
    {
        var palette = Tab?.Palette;
        var adaptive = palette is not null ? Skalda.Core.Theming.Wcag.ComputeAdaptivePalette(palette.Background) : null;
        var primary = adaptive is not null ? Helpers.ThemeResolver.ToBrush(adaptive.PrimaryText) : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var secondary = adaptive is not null ? Helpers.ThemeResolver.ToBrush(adaptive.SecondaryText) : Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var placeholder = adaptive is not null ? Helpers.ThemeResolver.ToBrush(adaptive.PlaceholderText) : Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);

        Foreground = primary;
        TitleBox.Foreground = primary;
        TitleBox.Resources["TextControlForeground"] = Helpers.ThemeResolver.CloneBrush(primary);
        TitleBox.Resources["TextControlForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(primary);
        TitleBox.Resources["TextControlForegroundFocused"] = Helpers.ThemeResolver.CloneBrush(primary);
        TitleBox.Resources["TextControlPlaceholderForeground"] = Helpers.ThemeResolver.CloneBrush(placeholder);
        TitleBox.Resources["TextControlPlaceholderForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(placeholder);
        TitleBox.Resources["TextControlPlaceholderForegroundFocused"] = Helpers.ThemeResolver.CloneBrush(placeholder);

        var effectivePageRgb = Helpers.ThemeResolver.ToRgb(Helpers.PageSurface.ColorFor(palette, dark));
        var headerActionPalette = Skalda.Core.Theming.AdaptiveContrastEngine.ComputeHeaderActionControlPalette(effectivePageRgb);
        _headerActionPalette = headerActionPalette;
        Helpers.Toolbar.SetCustomSurface(AddIconButton, headerActionPalette, useSecondaryRest: true);
        Helpers.Toolbar.SetCustomSurface(AddCoverButton, headerActionPalette, useSecondaryRest: true);
        SyncHeaderActionButtonsForeground();

        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        var bannerBgRgb = palette is not null ? palette.ElevatedCard : ladder.ElevatedCard;
        var bannerBorderRgb = palette is not null ? palette.BorderTint : ladder.BorderBase;
        var bannerPalette = Skalda.Core.Theming.Wcag.ComputeAdaptivePalette(bannerBgRgb);
        var bannerPri = Helpers.ThemeResolver.ToBrush(palette is not null ? palette.Text : ladder.InkPrimary);
        var bannerSec = Helpers.ThemeResolver.ToBrush(palette is not null ? palette.SecondaryText : ladder.InkSecondary);
        RemotePageBanner.Background = Helpers.ThemeResolver.ToBrush(bannerBgRgb);
        RemotePageBanner.BorderBrush = Helpers.ThemeResolver.ToBrush(bannerBorderRgb, 28);
        RemotePageBanner.BorderThickness = new Thickness(1);
        RemotePageBannerIcon.Foreground = bannerPri;
        RemotePageBannerText.Foreground = bannerPri;
        RemotePageStatusText.Foreground = bannerSec;
        RemoteAccessBadge.Background = Helpers.ThemeResolver.ToBrush(bannerPalette.HoverFill, (byte)Math.Round(255 * Math.Max(0.12, bannerPalette.HoverFillAlpha)));
        RemoteAccessText.Foreground = bannerPri;
        Helpers.Toolbar.SetCustomSurface(DisconnectRemoteButton, bannerPalette);

        if (adaptive is not null)
        {
            Helpers.Toolbar.SetCustomSurface(BacklinksButton, adaptive);
        }
        else
        {
            Helpers.Toolbar.ClearCustomSurface(BacklinksButton, dark);
            BacklinksButton.Foreground = secondary;
        }
        if (QuickStartTitle is not null) QuickStartTitle.Foreground = secondary;
        if (CommentCountBadge is not null)
        {
            CommentCountBadge.Background = Helpers.ThemeResolver.Brush("AccentFillColorDefaultBrush", dark);
            CommentCountText.Foreground = Helpers.ThemeResolver.Brush("TextOnAccentFillColorPrimaryBrush", dark);
        }
        SidePanelHost.Background = Helpers.ThemeResolver.Brush("LayerFillColorDefaultBrush", dark);
        SidePanelHost.BorderBrush = Helpers.ThemeResolver.Brush("DividerStrokeColorDefaultBrush", dark);
        EditorView.RefreshTheme(palette);
    }

    private void ApplyBreadcrumbStyle(bool dark)
    {
        if (Tab is { HasCover: true } tab)
        {
            var tone = tab.Cover is { } cov
                ? (cov.StartsWith("asset:", StringComparison.Ordinal)
                    ? Skalda.Core.Theming.CoverToneAnalyzer.Cached(cov[6..])
                    : Skalda.Core.Theming.CoverToneAnalyzer.ForValue(cov))
                : null;
            var style = Skalda.Core.Theming.TabCoverStyles.Compute(dark ? Skalda.Core.Theming.CoverTone.Uniform(0.10) : tone ?? Skalda.Core.Theming.CoverTone.Uniform(dark ? 0.18 : 0.72));
            var fg = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, style.Text.R, style.Text.G, style.Text.B));
            var hoverFill = new Microsoft.UI.Xaml.Media.SolidColorBrush(style.LightText
                ? Windows.UI.Color.FromArgb(0x28, 255, 255, 255)
                : Windows.UI.Color.FromArgb(0x18, 0, 0, 0));

            BreadcrumbBar.Background = style.ScrimOpacity > 0
                ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(
                    (byte)Math.Round(255 * Math.Min(0.45, Math.Max(0.18, style.ScrimOpacity))),
                    style.Scrim.R, style.Scrim.G, style.Scrim.B))
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

            StyleBreadcrumbChildren(fg, hoverFill);
        }
        else
        {
            var pagePalette = Tab?.Palette;
            BreadcrumbBar.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            if (pagePalette is not null)
            {
                var adaptive = Skalda.Core.Theming.Wcag.ComputeAdaptivePalette(pagePalette.Background);
                var fg = Helpers.ThemeResolver.ToBrush(adaptive.SecondaryText);
                var hover = Helpers.ThemeResolver.ToBrush(adaptive.HoverFill, (byte)Math.Round(255 * adaptive.HoverFillAlpha));
                StyleBreadcrumbChildren(fg, hover);
                Helpers.Toolbar.SetCustomSurface(SmbStatusBadge, adaptive);
            }
            else
            {
                StyleBreadcrumbChildren(Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", dark), Helpers.ThemeResolver.Brush("SubtleFillColorSecondaryBrush", dark), clearOverride: true);
                Helpers.Toolbar.ClearCustomSurface(SmbStatusBadge, dark);
            }
        }
    }

    private void StyleBreadcrumbChildren(Microsoft.UI.Xaml.Media.Brush fg, Microsoft.UI.Xaml.Media.Brush hoverFill, bool clearOverride = false)
    {
        foreach (var child in BreadcrumbsDescendants(Breadcrumbs))
        {
            if (child is HyperlinkButton hb)
            {
                if (clearOverride)
                {
                    hb.ClearValue(Control.ForegroundProperty);
                    hb.Resources.Remove("HyperlinkButtonForeground");
                    hb.Resources.Remove("HyperlinkButtonForegroundPointerOver");
                    hb.Resources.Remove("HyperlinkButtonForegroundPressed");
                    hb.Resources.Remove("HyperlinkButtonBackgroundPointerOver");
                }
                else
                {
                    hb.Foreground = fg;
                    hb.Resources["HyperlinkButtonForeground"] = Helpers.ThemeResolver.CloneBrush(fg);
                    hb.Resources["HyperlinkButtonForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(fg);
                    hb.Resources["HyperlinkButtonForegroundPressed"] = Helpers.ThemeResolver.CloneBrush(fg);
                    hb.Resources["HyperlinkButtonBackgroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(hoverFill);
                }
            }
            else if (child is PathIcon icon)
            {
                if (clearOverride) icon.ClearValue(IconElement.ForegroundProperty);
                else icon.Foreground = fg;
            }
        }
    }

    private static IEnumerable<DependencyObject> BreadcrumbsDescendants(DependencyObject root)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in BreadcrumbsDescendants(child)) yield return nested;
        }
    }

    private static Microsoft.UI.Xaml.Media.Brush PlateBrush(string key, bool dark) =>
        Helpers.PageSurface.ThemeBrush(key, dark);
    // ------------------------------------------------------------------ empty page: database or template in one click

    private void BuildQuickStart()
    {
        QuickStartButtons.Children.Clear();
        if (Tab is not { } tab) return;
        foreach (var (type, glyph) in new[]
                 {
                     (Skalda.Core.Databases.ViewTypes.Table, "\uE80A"), (Skalda.Core.Databases.ViewTypes.Board, "\uF0E2"),
                     (Skalda.Core.Databases.ViewTypes.Calendar, "\uE787"), (Skalda.Core.Databases.ViewTypes.Gallery, "\uE8B9"),
                     (Skalda.Core.Databases.ViewTypes.List, "\uE8FD"), (Skalda.Core.Databases.ViewTypes.Timeline, "\uE9D2"),
                 })
        {
            var label = L.T("db.view." + type);
            var b = Database.DbUi.Button(Database.DbUi.Row(6, Database.DbUi.Glyph(glyph, 14), Database.DbUi.Text(label, 13, trim: false)),
                (_, _) => tab.MakeDatabaseCommand.Execute(type), label, "QuickStart_" + type);
            QuickStartButtons.Children.Add(b);
        }
        var template = L.T("quick.template");
        QuickStartButtons.Children.Add(Database.DbUi.Button(Database.DbUi.Row(6, Database.DbUi.Glyph("\uE8A5", 14), Database.DbUi.Text(template, 13, trim: false)),
            (_, _) => tab.UseTemplateCommand.Execute(null), template, "QuickStart_template"));
    }

    private void Comments_Reloaded(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(UpdateCommentCount);

    private void UpdateCommentCount()
    {
        var count = Tab?.Comments.OpenCount ?? 0;
        var hasCount = count > 0;
        CommentCountText.Text = hasCount ? (count > 99 ? "99+" : count.ToString()) : "";
        CommentCountBadge.Visibility = hasCount ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows the comments or history panel to the right of the page (or hides it).</summary>
    private void BuildSidePanel()
    {
        SidePanelHost.Child = Tab switch
        {
            { IsCommentsOpen: true } t => new CommentsPanel(t),
            { IsHistoryOpen: true } t => new HistoryPanel(t),
            _ => null,
        };
        SidePanelHost.CornerRadius = new CornerRadius(Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
        SidePanelHost.Visibility = SidePanelHost.Child is null ? Visibility.Collapsed : Visibility.Visible;
        if (SidePanelHost.Child is not null)
        {
            AlignToShellGrid();
            Helpers.Motion.Enter(SidePanelHost, 4);
        }
    }

    private bool _rowRebuildQueued;

    private void RowProperties_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_rowRebuildQueued) return;
        _rowRebuildQueued = true;
        DispatcherQueue.TryEnqueue(() => { _rowRebuildQueued = false; BuildRowProperties(); });
    }

    /// <summary>Name + editable value for every property of a database row page.</summary>
    private void BuildRowProperties()
    {
        RowPropertiesPanel.Children.Clear();
        if (Tab is not { IsRow: true } tab) return;
        foreach (var cell in tab.RowProperties)
        {
            var row = new Grid { ColumnSpacing = 8, MinHeight = 34 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = Database.DbUi.Row(8, Database.DbUi.Glyph(Skalda.ViewModels.Databases.DisplayFormat.TypeGlyph(cell.Type)), Database.DbUi.Text(cell.Property.Name, 14, Database.DbUi.Secondary));
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            var value = new Database.CellView(cell, tab.CellEditor, tab.Dialogs, tab.IsReadOnlyEffective, rowCard: true);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            RowPropertiesPanel.Children.Add(row);
        }
        if (!tab.IsReadOnlyEffective)
            RowPropertiesPanel.Children.Add(Database.DbUi.Button(Database.DbUi.Row(6, Helpers.Icons.Create("plus", 12), Database.DbUi.Text(L.T("page.addProperty"), 13, Database.DbUi.Secondary)),
                (_, _) => tab.AddRowPropertyCommand.Execute(null), L.T("page.addProperty"), "AddRowPropertyButton"));
    }

    /// <summary>A brand-new page starts with the cursor in its title.</summary>
    private void FocusTitleIfNew()
    {
        if (Tab is { Title.Length: 0, IsReadOnlyEffective: false } && IsLoaded)
            DispatcherQueue.TryEnqueue(() => TitleBox.Focus(FocusState.Programmatic));
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _titleLiveTimer;

    private void TitleBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (Tab is null) return;
        Tab.IsEditingTitle = true;
        foreach (var b in Tab.Editor.AllBlocks()) b.IsFocused = false;
        Tab.ReportFocus(null);
        if (Tab.Main.P2P.IsAuthenticated)
        {
            _lastOutboundPresenceMs = Environment.TickCount64;
            _ = Tab.Main.P2P.Coordinator.BroadcastPresenceAsync(Tab.PageId, Skalda.Core.P2P.P2PConstants.TitlePresenceBlockId, Math.Max(0, TitleBox.SelectionStart));
        }
    }

    private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Tab is not { IsLoadingFromStore: false } tab) return;
        if (_titleLiveTimer is null && DispatcherQueue is not null)
        {
            _titleLiveTimer = DispatcherQueue.CreateTimer();
            _titleLiveTimer.IsRepeating = false;
            _titleLiveTimer.Tick += LiveTick;
        }
        if (_titleLiveTimer is not null)
        {
            var isLiveP2P = tab.Main.P2P.Coordinator.IsSectionSharedOrRemote(tab.PageId, out _);
            _titleLiveTimer.Interval = TimeSpan.FromMilliseconds(isLiveP2P ? 250 : 350);
            _titleLiveTimer.Stop();
            _titleLiveTimer.Start();
        }
        if (tab.Main.P2P.IsAuthenticated && TitleBox.FocusState != FocusState.Unfocused)
        {
            var now = Environment.TickCount64;
            if (now - _lastOutboundPresenceMs >= 3500)
            {
                _lastOutboundPresenceMs = now;
                _ = tab.Main.P2P.Coordinator.BroadcastPresenceAsync(tab.PageId, Skalda.Core.P2P.P2PConstants.TitlePresenceBlockId, Math.Max(0, TitleBox.SelectionStart));
            }
        }
    }

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _titleLiveTimer?.Stop();
        if (Tab is null) return;
        var tab = Tab;
        tab.IsEditingTitle = false;
        tab.CommitTitle();
        if (tab.Main.P2P.IsAuthenticated && !tab.Main.IsDisposed)
        {
            // If focus moved outside blocks (not into a block which emits its own FocusedBlockChanged), clear __title__ presence
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!IsLoaded || tab.Main.IsDisposed) return;
                if (TitleBox.FocusState == FocusState.Unfocused && string.IsNullOrEmpty(tab.FocusBlockId))
                    _ = tab.Main.P2P.Coordinator.BroadcastPresenceAsync(tab.PageId, null, 0);
            });
        }
    }

    private void TitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || Tab is null) return;
        e.Handled = true;
        _titleLiveTimer?.Stop();
        Tab.IsEditingTitle = false;
        Tab.TitleEnter(); // commits and moves the caret into the first block
    }

    private void Breadcrumb_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) Tab?.OpenBreadcrumbCommand.Execute(id);
    }

    private void IconFlyout_Opening(object sender, object e)
    {
        if (Tab is null) return;
        var picker = new EmojiPicker(Tab.Main);
        picker.Picked += (_, emoji) => { Tab?.SetIconCommand.Execute(emoji); IconFlyout.Hide(); };
        IconPickerHost.Child = picker;
        Helpers.ThemeResolver.SyncFlyoutTheme(IconFlyout, this);
    }

    private void PageMenuFlyout_Opening(object sender, object e)
    {
        _pageMenuFlyoutOpen = true;
        UpdateActionsVisibility();
        if (sender is MenuFlyout mf) Helpers.ThemeResolver.SyncFlyoutTheme(mf, this);
    }

    private void PageMenuFlyout_Closed(object sender, object e)
    {
        _pageMenuFlyoutOpen = false;
        UpdateActionsVisibility();
    }

    private void IconAction_Click(object sender, RoutedEventArgs e) => IconFlyout.Hide();

    // ------------------------------------------------------------------ the save button

    /// <summary>The save button follows the auto-save state (icon and tooltip); it never moves anything around it.</summary>
    private void AutoSave_StateChanged(object? sender, Skalda.Core.Saving.SaveState state)
    {
        if (!DispatcherQueue.HasThreadAccess) { DispatcherQueue.TryEnqueue(() => AutoSave_StateChanged(sender, state)); return; }
        ShowSaveState(state);
    }

    private Skalda.Core.Saving.SaveState _shownSave = (Skalda.Core.Saving.SaveState)(-1);

    /// <summary>
    /// Saved (or nothing to save): a floppy with a check, "Saved at 08:59". Saving: the floppy with three dots, pulsing softly. Unsaved
    /// changes waiting for the pause: the floppy with a dot. Failed: the floppy with an exclamation mark. A click always writes at once.
    /// </summary>
    private void ShowSaveState(Skalda.Core.Saving.SaveState state)
    {
        if (Tab is null) return;
        var save = Tab.Main.AutoSave;
        var (icon, tip, status) = state switch
        {
            Skalda.Core.Saving.SaveState.Saving => ("save-sync", L.T("save.saving"), "saving"),
            Skalda.Core.Saving.SaveState.Pending => ("save-dot", L.T("save.pendingTip"), "pending"),
            Skalda.Core.Saving.SaveState.Failed => ("save-alert", L.T("save.failedTip"), "failed"),
            _ => ("save-check", save.LastSavedUtc is { } at ? L.T("save.savedAt", at.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)) : L.T("save.allSaved"), "saved"),
        };
        var full = state is Skalda.Core.Saving.SaveState.Saving ? tip : tip + "\n" + L.T("save.forceTip");
        ToolTipService.SetToolTip(SaveButton, full);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(SaveButton, $"state={status};" + tip);
        if (state == _shownSave) return;
        _shownSave = state;
        SaveIcon.Data = Helpers.Icons.Geometry(icon);
        if (state == Skalda.Core.Saving.SaveState.Saving) StartSavePulse(); else StopSavePulse();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (Tab is not { } tab) return;
        try
        {
            await tab.Main.AutoSave.FlushAsync("save button");
            if (IsLoaded && Tab is not null && !tab.Main.IsDisposed)
                ShowSaveState(tab.Main.AutoSave.State);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Saving from the save button failed", ex);
            if (IsLoaded && Tab is not null && !tab.Main.IsDisposed)
                ShowSaveState(tab.Main.AutoSave.State);
        }
    }

    /// <summary>While writing, the icon breathes (opacity 1 ↔ 0.45, composition thread); static with animations off.</summary>
    private void StartSavePulse()
    {
        if (!Services.AnimationConfigService.IsEnabled) return;
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(SaveIcon);
            var pulse = visual.Compositor.CreateScalarKeyFrameAnimation();
            pulse.InsertKeyFrame(0f, 1f);
            pulse.InsertKeyFrame(0.5f, 0.45f);
            pulse.InsertKeyFrame(1f, 1f);
            pulse.Duration = Services.AnimationConfigService.Duration(900);
            pulse.IterationBehavior = Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
            visual.StartAnimation("Opacity", pulse);
        }
        catch (Exception) { }
    }

    private void StopSavePulse()
    {
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(SaveIcon);
            visual.StopAnimation("Opacity");
            visual.Opacity = 1;
        }
        catch (Exception) { }
    }
    // ------------------------------------------------------------------ paper texture and cover layering

    private void Main_AppearanceChanged(object? sender, EventArgs e)
    {
        ApplyPaper();
        ApplyHeaderPlates();
    }

    /// <summary>
    /// The paper layer follows Settings → Appearance → "Paper effect on the page". When a page has a cover, paper stays on the
    /// content sheet only (clipped to its rounded top corners) so the cover itself remains untouched and matches the active tab.
    /// </summary>
    private void UpdateContentSheetMinHeight()
    {
        var viewportH = Scroller.ViewportHeight > 0 ? Scroller.ViewportHeight : PageBody.ActualHeight;
        if (viewportH <= 0) return;
        var coverH = Tab is { HasCover: true } ? CoverSpacer.Height : 0;
        var minH = Math.Floor(Math.Max(0, viewportH - coverH));
        if (Math.Abs(ContentSheet.MinHeight - minH) > 0.5)
            ContentSheet.MinHeight = minH;
    }

    private void ApplyPaper()
    {
        var on = Tab?.Main.Settings.PaperTexture ?? false;
        var hasCover = Tab is { HasCover: true };
        TopBarPaper.IsOn = on && !hasCover;
        Paper.IsOn = on;
        Paper.SetPhase(0, hasCover ? 0 : PageTopBar.Height);
        TopBarPaper.EnsureCoverage(PageTopBar.ActualWidth, PageTopBar.ActualHeight);
        Paper.EnsureCoverage(ContentSheet.ActualWidth, ContentSheet.ActualHeight);
        UpdatePaperAutomationInfo();
        ClipSheetPaper();
    }

    private void ContentSheet_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Paper.EnsureCoverage(e.NewSize.Width, e.NewSize.Height);
        UpdatePaperAutomationInfo();
        ClipSheetPaper();
    }

    private void UpdatePaperAutomationInfo()
    {
        var text = $"paper={(Paper.IsOn ? 1 : 0)};sheetW={Math.Round(ContentSheet.ActualWidth)};sheetH={Math.Round(ContentSheet.ActualHeight)};w={Math.Round(Paper.CoveredWidth)};h={Math.Round(Paper.CoveredHeight)};tiles={Paper.TileCount}";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(Scroller, text);
    }

    private void ClipSheetPaper()
    {
        if (ContentSheet.ActualWidth <= 0 || ContentSheet.ActualHeight <= 0) return;
        try
        {
            PaperClipHost.Clip = null;
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(PaperClipHost);
            var r = new System.Numerics.Vector2((float)Skalda.Core.Theming.CoverGeometry.ShellCornerRadius);
            var top = r;
            visual.Clip = visual.Compositor.CreateRectangleClip(0, 0, (float)ContentSheet.ActualWidth, (float)ContentSheet.ActualHeight,
                top, top, r, r);
        }
        catch (Exception) { }
    }

    /// <summary>
    /// The cover layer drifts up at 0.35× the scroll speed while the sheet moves at full speed, so the sheet slides over
    /// the cover and hides it (as in Notion); the drift stops before the top bar would lose the cover behind it. An expression animation on the composition thread reads the scroll offset:
    /// no work on the UI thread while scrolling. With animations off the cover simply stays where it is.
    /// </summary>
    private void StartCoverParallax()
    {
        try
        {
            var factor = Services.AnimationConfigService.IsEnabled ? 0.35f : 0f;
            var scroll = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetScrollViewerManipulationPropertySet(Scroller);
            var cover = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CoverArtwork);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(CoverArtwork, true);
            // never further up than the cover's height minus the top bar: the top bar always has cover behind it
            var expression = cover.Compositor.CreateExpressionAnimation("Vector3(0, Max(scroll.Translation.Y * factor, -limit), 0)");
            expression.SetReferenceParameter("scroll", scroll);
            expression.SetScalarParameter("factor", factor);
            expression.SetScalarParameter("limit", (float)Math.Max(0, CoverArea.Height - PageTopBar.Height));
            cover.StartAnimation("Translation", expression);
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Info($"Cover parallax not available: {ex.Message}"); }
    }

    private readonly Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase _colorFlyout;

    /// <summary>"Background &amp; cover…" in the page menu opens the same unified appearance picker under the palette button.</summary>
    private void PageColorMenu_Click(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!IsLoaded || XamlRoot is null) return;
        _focusCoverOnOpen = false;
        _colorFlyout.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight;
        _colorFlyout.ShowAt(PageColorButton);
    });

    private async void SmbStatusBadge_Click(object sender, RoutedEventArgs e)
    {
        if (Tab is not { } tab) return;
        try { await tab.Main.SyncSmbNowAsync(); }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Manual SMB sync failed", ex); }
    }
}
