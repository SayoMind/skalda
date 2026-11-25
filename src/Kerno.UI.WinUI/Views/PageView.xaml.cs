using Kerno.ViewModels;
using Kerno.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Kerno.UI.WinUI.Views;

/// <summary>One open page: cover, icon, title, page options and (until Stage 4) a read-only content preview.</summary>
public sealed partial class PageView : UserControl
{
    public static readonly DependencyProperty TabProperty = DependencyProperty.Register(
        nameof(Tab), typeof(PageTabViewModel), typeof(PageView), new PropertyMetadata(null, (d, _) => ((PageView)d).OnTabChanged()));

    public PageView()
    {
        InitializeComponent();
        Loaded += (_, _) => L.Service.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => L.Service.LanguageChanged -= OnLanguageChanged;
        Loaded += (_, _) => FocusTitleIfNew();
        Loaded += (_, _) => Helpers.Motion.Enter(Scroller);
        // continue where you left off: the scroll position comes back once the blocks are laid out, and is reported while scrolling
        Loaded += (_, _) => BeginScrollRestore();
        Unloaded += (_, _) => StopScrollRestore();
        Scroller.ViewChanged += Scroller_ViewChanged;
        _colorFlyout = PageColorPicker.Create(() => Tab);
        // the cover drifts up while scrolling: it must stay inside the body and never draw over the top bar
        PageBody.SizeChanged += (_, e) => PageBody.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        PageColorButton.Flyout = _colorFlyout;
        Loaded += (_, _) => { StartCoverParallax(); ApplyPaper(); if (Tab is not null) { Tab.Main.AppearanceChanged -= Main_AppearanceChanged; Tab.Main.AppearanceChanged += Main_AppearanceChanged; } };
        Unloaded += (_, _) => { if (Tab is not null) Tab.Main.AppearanceChanged -= Main_AppearanceChanged; };
        Loaded += (_, _) => { if (Tab is not null) { Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged; Tab.Main.AutoSave.StateChanged += AutoSave_StateChanged; } };
        Unloaded += (_, _) => { if (Tab is not null) Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged; _saveFade?.Stop(); };
        Loaded += (_, _) => { Helpers.ShellGrid.Changed -= ShellGrid_Changed; Helpers.ShellGrid.Changed += ShellGrid_Changed; AlignToShellGrid(); };
        Unloaded += (_, _) => Helpers.ShellGrid.Changed -= ShellGrid_Changed;
        HookHeaderReveal();
    }

    // ------------------------------------------------------------------ the right-hand grid

    private void ShellGrid_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(AlignToShellGrid);
    private void PageTopBar_SizeChanged(object sender, SizeChangedEventArgs e) => AlignToShellGrid();

    /// <summary>
    /// Puts the page actions on the window's right-hand grid: each sits centred in a slot one caption button wide, and the right
    /// padding makes the last slot (⋯) end where the Maximize button ends. With a side panel open the bar is narrower than the
    /// window, so the padding falls back to the usual 8 DIP.
    /// </summary>
    private void AlignToShellGrid()
    {
        if (XamlRoot is null || PageTopBar.ActualWidth <= 0) return;
        var slot = Helpers.ShellGrid.Slot;
        for (var c = 2; c <= 5; c++)
            if (Math.Abs(PageTopBar.ColumnDefinitions[c].Width.Value - slot) > 0.25) PageTopBar.ColumnDefinitions[c].Width = new GridLength(slot);
        try
        {
            var t = PageTopBar.TransformToVisual(null);
            var left = t.TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            var right = t.TransformPoint(new Windows.Foundation.Point(PageTopBar.ActualWidth, 0)).X;
            var zoom = Math.Max(0.01, (right - left) / PageTopBar.ActualWidth);
            var gap = (XamlRoot.Size.Width - right) / zoom;
            var pad = Helpers.ShellGrid.RightPadding(gap, 1);
            if (pad < 4 || pad > slot * 2) pad = 8; // a side panel or an unusual layout: no shared grid to follow
            var p = PageTopBar.Padding;
            if (Math.Abs(p.Right - pad) > 0.25) PageTopBar.Padding = new Thickness(p.Left, p.Top, pad, p.Bottom);
        }
        catch (ArgumentException) { }
    }

    // ------------------------------------------------------------------ header: "Add icon" / "Add cover" on hover

    private bool _headerHot, _headerFocus;

    private void HookHeaderReveal()
    {
        PageHeader.AddHandler(PointerEnteredEvent, new PointerEventHandler((_, _) => { _headerHot = true; UpdateHeaderActions(); }), true);
        PageHeader.AddHandler(PointerExitedEvent, new PointerEventHandler((_, _) => { _headerHot = false; UpdateHeaderActions(); }), true);
        PageHeader.AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) => { _headerHot = false; UpdateHeaderActions(); }), true);
        HeaderActions.GotFocus += (_, _) => { _headerFocus = true; UpdateHeaderActions(); };
        HeaderActions.LostFocus += (_, _) => { _headerFocus = false; UpdateHeaderActions(); };
    }

    private bool _headerShown;

    /// <summary>
    /// The add buttons are hidden (transparent, not clickable) until the pointer is over the header or the keyboard reaches them,
    /// then fade in with a 4 DIP rise; they fade out again when the pointer leaves.
    /// </summary>
    private void UpdateHeaderActions()
    {
        var show = _headerHot || _headerFocus;
        if (show == _headerShown) return;
        _headerShown = show;
        Helpers.Motion.FadeTo(HeaderActions, show, show ? 140 : 180, show ? 4 : 0);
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
        }
        _subscribed = Tab;
        if (Tab is not null)
        {
            Tab.RowProperties.CollectionChanged += RowProperties_CollectionChanged;
            Tab.PropertyChanged += Tab_PropertyChanged;
            Tab.Comments.Reloaded += Comments_Reloaded;
        }
        Bindings.Update();
        BuildSidePanel();
        UpdateCommentCount();
        UpdateCoverImage();
        BuildQuickStart();
        BuildRowProperties();
        FocusTitleIfNew();
        if (IsLoaded) BeginScrollRestore();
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
            case nameof(PageTabViewModel.SidePanel): BuildSidePanel(); break;
            case nameof(PageTabViewModel.CoverImagePath): UpdateCoverImage(); break;
            case nameof(PageTabViewModel.CoverOffset): LayoutCoverImage(); break;
            case nameof(PageTabViewModel.BacklinksExpanded): UpdateBacklinksChevron(); break;
        }
    }

    // ------------------------------------------------------------------ cover

    private void AddCover_Click(object sender, RoutedEventArgs e) { if (Tab is not null) CoverPicker.Build(Tab).ShowAt((FrameworkElement)sender); }
    private void ChangeCover_Click(object sender, RoutedEventArgs e) { if (Tab is not null) CoverPicker.Build(Tab).ShowAt((FrameworkElement)sender); }

    private string? _coverSource;

    /// <summary>An image cover is an Image (not a brush) so it can be moved up and down (<see cref="PageTabViewModel.CoverOffset"/>).</summary>
    private void UpdateCoverImage()
    {
        var path = Tab?.CoverImagePath;
        if (path is null || !File.Exists(path))
        {
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
            _coverSource = null;
            return;
        }
        if (_coverSource != path)
        {
            CoverImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path));
            _coverSource = path;
        }
        CoverImage.Visibility = Visibility.Visible;
        LayoutCoverImage();
    }

    private void CoverArea_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutCoverImage();
    private void CoverImage_ImageOpened(object sender, RoutedEventArgs e) => LayoutCoverImage();

    private void LayoutCoverImage()
    {
        var w = CoverArea.ActualWidth;
        var boxH = CoverArea.Height;
        if (w <= 0) return;
        CoverArea.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, w, boxH) };
        if (CoverImage.Source is not Microsoft.UI.Xaml.Media.Imaging.BitmapImage bmp || bmp.PixelWidth == 0 || bmp.PixelHeight == 0) return;
        // cover the box (like UniformToFill), then slide the overflow by the offset
        var scale = Math.Max(w / bmp.PixelWidth, boxH / bmp.PixelHeight);
        CoverImage.Width = bmp.PixelWidth * scale;
        CoverImage.Height = bmp.PixelHeight * scale;
        CoverImage.HorizontalAlignment = HorizontalAlignment.Center;
        var overflow = Math.Max(0, CoverImage.Height - boxH);
        CoverImage.RenderTransform = new Microsoft.UI.Xaml.Media.TranslateTransform { Y = -overflow * (Tab?.CoverOffset ?? 0.5) };
    }

    // ------------------------------------------------------------------ empty page: database or template in one click

    private void BuildQuickStart()
    {
        QuickStartButtons.Children.Clear();
        if (Tab is not { } tab) return;
        foreach (var (type, glyph) in new[]
                 {
                     (Kerno.Core.Databases.ViewTypes.Table, "\uE80A"), (Kerno.Core.Databases.ViewTypes.Board, "\uF0E2"),
                     (Kerno.Core.Databases.ViewTypes.Calendar, "\uE787"), (Kerno.Core.Databases.ViewTypes.Gallery, "\uE8B9"),
                     (Kerno.Core.Databases.ViewTypes.List, "\uE8FD"), (Kerno.Core.Databases.ViewTypes.Timeline, "\uE9D2"),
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

    private void UpdateCommentCount() => CommentCountText.Text = Tab is { Comments.OpenCount: > 0 } t ? t.Comments.OpenCount.ToString() : "";

    /// <summary>Shows the comments or history panel to the right of the page (or hides it).</summary>
    private void BuildSidePanel()
    {
        SidePanelHost.Child = Tab switch
        {
            { IsCommentsOpen: true } t => new CommentsPanel(t),
            { IsHistoryOpen: true } t => new HistoryPanel(t),
            _ => null,
        };
        SidePanelHost.Visibility = SidePanelHost.Child is null ? Visibility.Collapsed : Visibility.Visible;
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
            var label = Database.DbUi.Row(8, Database.DbUi.Glyph(Kerno.ViewModels.Databases.DisplayFormat.TypeGlyph(cell.Type)), Database.DbUi.Text(cell.Property.Name, 14, Database.DbUi.Secondary));
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            var value = new Database.CellView(cell, tab.CellEditor, tab.Dialogs, tab.Locked);
            Grid.SetColumn(value, 1);
            row.Children.Add(value);
            RowPropertiesPanel.Children.Add(row);
        }
        if (!tab.Locked)
            RowPropertiesPanel.Children.Add(Database.DbUi.Button(Database.DbUi.Row(6, Database.DbUi.Glyph("E710"), Database.DbUi.Text(L.T("page.addProperty"), 13, Database.DbUi.Secondary)),
                (_, _) => tab.AddRowPropertyCommand.Execute(null), L.T("page.addProperty"), "AddRowPropertyButton"));
    }

    /// <summary>A brand-new page starts with the cursor in its title.</summary>
    private void FocusTitleIfNew()
    {
        if (Tab is { Title.Length: 0, Locked: false } && IsLoaded)
            DispatcherQueue.TryEnqueue(() => TitleBox.Focus(FocusState.Programmatic));
    }

    private void TitleBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (Tab is not null) Tab.IsEditingTitle = true;
    }

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Tab is null) return;
        Tab.IsEditingTitle = false;
        Tab.CommitTitle();
    }

    private void TitleBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || Tab is null) return;
        e.Handled = true;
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
    }

    private void IconAction_Click(object sender, RoutedEventArgs e) => IconFlyout.Hide();

    // ------------------------------------------------------------------ auto-save indicator

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _saveFade;

    /// <summary>
    /// "Saving…" while edits wait or are written, "Saved" when done, then it fades out after 1.5 s. Only the opacity changes
    /// (the indicator has a fixed width), so the top bar never shifts.
    /// </summary>
    private void AutoSave_StateChanged(object? sender, Kerno.Core.Saving.SaveState state)
    {
        if (!DispatcherQueue.HasThreadAccess) { DispatcherQueue.TryEnqueue(() => AutoSave_StateChanged(sender, state)); return; }
        _saveFade?.Stop();
        switch (state)
        {
            case Kerno.Core.Saving.SaveState.Pending or Kerno.Core.Saving.SaveState.Saving:
                SaveIndicatorText.Text = L.T("save.saving");
                SaveIndicatorIcon.Data = Helpers.Icons.Geometry("refresh");
                break;
            case Kerno.Core.Saving.SaveState.Saved:
                SaveIndicatorText.Text = L.T("save.saved");
                SaveIndicatorIcon.Data = Helpers.Icons.Geometry("check");
                break;
            case Kerno.Core.Saving.SaveState.Failed:
                SaveIndicatorText.Text = L.T("save.failed");
                SaveIndicatorIcon.Data = Helpers.Icons.Geometry("alert");
                break;
            default: return;
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SaveIndicator, SaveIndicatorText.Text);
        FadeIndicator(1);
        if (state != Kerno.Core.Saving.SaveState.Saved) return;
        _saveFade ??= DispatcherQueue.CreateTimer();
        _saveFade.Interval = TimeSpan.FromSeconds(1.5);
        _saveFade.IsRepeating = false;
        _saveFade.Tick += SaveFade_Tick;
        _saveFade.Start();
    }

    private void SaveFade_Tick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        sender.Tick -= SaveFade_Tick;
        FadeIndicator(0);
    }

    private void FadeIndicator(double to)
    {
        var duration = Services.AnimationConfigService.Duration(to > 0 ? 120 : 320);
        if (duration == TimeSpan.Zero) { SaveIndicator.Opacity = to; return; }
        var anim = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation { To = to, Duration = duration };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, SaveIndicator);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, "Opacity");
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }

    // ------------------------------------------------------------------ paper texture and cover layering

    private void Main_AppearanceChanged(object? sender, EventArgs e) => ApplyPaper();

    /// <summary>The paper layer follows Settings → Appearance → "Paper effect on the page".</summary>
    private void ApplyPaper() => Paper.IsOn = Tab?.Main.Settings.PaperTexture ?? true;

    /// <summary>
    /// The cover layer drifts up at 0.35× the scroll speed while the sheet moves at full speed, so the sheet slides over
    /// the cover and hides it (as in Notion). An expression animation on the composition thread reads the scroll offset:
    /// no work on the UI thread while scrolling. With animations off the cover simply stays where it is.
    /// </summary>
    private void StartCoverParallax()
    {
        try
        {
            var factor = Services.AnimationConfigService.IsEnabled ? 0.35f : 0f;
            var scroll = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetScrollViewerManipulationPropertySet(Scroller);
            var cover = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CoverArea);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(CoverArea, true);
            var expression = cover.Compositor.CreateExpressionAnimation("Vector3(0, scroll.Translation.Y * factor, 0)");
            expression.SetReferenceParameter("scroll", scroll);
            expression.SetScalarParameter("factor", factor);
            cover.StartAnimation("Translation", expression);
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Info($"Cover parallax not available: {ex.Message}"); }
    }

    private readonly Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase _colorFlyout;

    /// <summary>"Page background…" in the page menu opens the same picker under the palette button.</summary>
    private void PageColorMenu_Click(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(() => _colorFlyout.ShowAt(PageColorButton));
}
