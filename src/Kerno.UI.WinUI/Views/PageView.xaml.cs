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
        _colorFlyout = PageColorPicker.Create(() => Tab, () =>
        {
            var focusCover = _focusCoverOnOpen;
            _focusCoverOnOpen = false;
            return focusCover;
        });
        // the cover drifts up while scrolling: it must stay inside the body and never draw over the top bar
        PageBody.SizeChanged += (_, e) =>
        {
            PageBody.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            UpdateContentSheetMinHeight();
        };
        Scroller.SizeChanged += (_, _) => UpdateContentSheetMinHeight();
        Loaded += (_, _) => { StartCoverParallax(); UpdateContentSheetMinHeight(); ApplyPaper(); if (Tab is not null) { Tab.Main.AppearanceChanged -= Main_AppearanceChanged; Tab.Main.AppearanceChanged += Main_AppearanceChanged; } };
        Unloaded += (_, _) => { if (Tab is not null) Tab.Main.AppearanceChanged -= Main_AppearanceChanged; };
        Loaded += (_, _) => { if (Tab is not null) { Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged; Tab.Main.AutoSave.StateChanged += AutoSave_StateChanged; ShowSaveState(Tab.Main.AutoSave.State); } };
        Unloaded += (_, _) => { if (Tab is not null) Tab.Main.AutoSave.StateChanged -= AutoSave_StateChanged; StopSavePulse(); };
        Loaded += (_, _) => { ApplyHeaderPlates(); UpdateCover(); };
        ActualThemeChanged += (_, _) => ApplyHeaderPlates();
        Breadcrumbs.ElementPrepared += (_, _) => DispatcherQueue.TryEnqueue(() => ApplyBreadcrumbStyle(ActualTheme == ElementTheme.Dark));
        Loaded += (_, _) => { Helpers.ShellGrid.Changed -= ShellGrid_Changed; Helpers.ShellGrid.Changed += ShellGrid_Changed; AlignToShellGrid(); };
        Unloaded += (_, _) => Helpers.ShellGrid.Changed -= ShellGrid_Changed;
        HookHeaderReveal();
    }

    // ------------------------------------------------------------------ the right-hand grid

    private void ShellGrid_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(AlignToShellGrid);
    private void PageTopBar_SizeChanged(object sender, SizeChangedEventArgs e) => AlignToShellGrid();

    /// <summary>
    /// Keeps every page-action slot at the uniform 36 DIP shell size and aligns the last button (⋯) strictly flush with
    /// the window Close button (×) edge above whenever no side panel narrows the page.
    /// </summary>
    private void AlignToShellGrid()
    {
        if (XamlRoot is null || PageTopBar.ActualWidth <= 0) return;
        var slot = Helpers.ShellGrid.Slot;
        var spacing = Helpers.ShellGrid.ColumnSpacing;
        if (Math.Abs(PageActionsGrid.ColumnSpacing - spacing) > 0.25)
            PageActionsGrid.ColumnSpacing = spacing;
        foreach (var colIndex in new[] { 0, 2, 3, 4 })
        {
            if (Math.Abs(PageActionsGrid.ColumnDefinitions[colIndex].Width.Value - slot) > 0.25)
                PageActionsGrid.ColumnDefinitions[colIndex].Width = new GridLength(slot);
        }
        try
        {
            if (FindRootGrid(this) is not { ActualWidth: > 0 } root) return;
            var right = PageTopBar.TransformToVisual(root).TransformPoint(new Windows.Foundation.Point(PageTopBar.ActualWidth, 0)).X;
            var gap = root.ActualWidth - right;
            var pad = gap > 64 ? 8 : Helpers.ShellGrid.RightPadding(gap);
            var p = PageTopBar.Padding;
            if (Math.Abs(p.Right - pad) > 0.25) PageTopBar.Padding = new Thickness(p.Left, p.Top, pad, p.Bottom);
        }
        catch (ArgumentException) { }
    }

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
        var preset = Kerno.Core.Theming.MotionTokens.RevealTransition;
        Helpers.Motion.FadeTo(HeaderActions, show, show ? preset.EnterMs : preset.ExitMs, show ? 4 : 0);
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
        UpdateContentSheetMinHeight();
        UpdateCover();
        ApplyPaper();
        ApplyHeaderPlates();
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
            case nameof(PageTabViewModel.Cover):
            case nameof(PageTabViewModel.CoverImagePath): UpdateContentSheetMinHeight(); UpdateCover(); ApplyPaper(); ApplyHeaderPlates(); break;
            case nameof(PageTabViewModel.CoverOffset): LayoutCover(); break;
            case nameof(PageTabViewModel.BacklinksExpanded): UpdateBacklinksChevron(); break;
            case nameof(PageTabViewModel.HasBreadcrumbs): DispatcherQueue.TryEnqueue(() => ApplyBreadcrumbStyle(ActualTheme == ElementTheme.Dark)); break;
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

    /// <summary>The cover area's height: the 52 DIP top bar plus the 200 DIP cover below it.</summary>
    public const double CoverHeight = 252;

    /// <summary>The cover box: the page's width and the cover area's height (page coordinates; the tab above uses the same layout).</summary>
    internal (double Width, double Height) CoverBox => (CoverArea.ActualWidth > 0 ? CoverArea.ActualWidth : PageRoot.ActualWidth, CoverArea.Height);

    /// <summary>The page's top-left (the cover's origin), for the tab that continues the cover.</summary>
    internal FrameworkElement CoverOrigin => PageRoot;

    /// <summary>Raised when the cover's layout changes (size, picture, position), so the tab above can follow.</summary>
    internal static event EventHandler<PageTabViewModel>? CoverLayoutChanged;

    private string? _coverSource;

    /// <summary>
    /// Paints the cover: a colour as a plain brush, a gradient as an absolute brush over the virtual cover box, a picture (uploaded or a
    /// procedural pattern) as an Image laid out like CSS "cover" over that box (Core <see cref="Kerno.Core.Theming.CoverGeometry"/>).
    /// </summary>
    private void UpdateCover()
    {
        var kind = Helpers.CoverPaint.KindOf(Tab?.Cover, Tab?.CoverImagePath);
        if (kind == Helpers.CoverPaint.Kind.Picture)
        {
            var key = Tab!.CoverImagePath ?? Tab.Cover;
            if (_coverSource != key)
            {
                CoverImage.Source = Helpers.CoverPaint.PictureSource(Tab.Cover, Tab.CoverImagePath);
                _coverSource = key;
            }
            CoverImage.Visibility = Visibility.Visible;
            CoverArea.Background = null;
        }
        else
        {
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
            _coverSource = null;
            CoverArea.Background = kind switch
            {
                Helpers.CoverPaint.Kind.Gradient => Helpers.CoverPaint.Gradient(Tab!.Cover!, CoverBox.Width, CoverBox.Height, (0, 0)),
                Helpers.CoverPaint.Kind.Color => Helpers.Bind.CoverBrush(Tab!.Cover),
                _ => null,
            };
        }
        LayoutCover();
    }

    private void CoverArea_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutCover();
    private void CoverImage_ImageOpened(object sender, RoutedEventArgs e)
    {
        LayoutCover();
        DispatcherQueue.TryEnqueue(() => ApplyBreadcrumbStyle(ActualTheme == ElementTheme.Dark));
    }

    private void LayoutCover()
    {
        var (w, h) = CoverBox;
        if (w <= 0) return;
        CoverArea.Clip = new Microsoft.UI.Xaml.Media.RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, w, h) };
        if (CoverArea.Background is Microsoft.UI.Xaml.Media.LinearGradientBrush g && g.MappingMode == Microsoft.UI.Xaml.Media.BrushMappingMode.Absolute)
            Helpers.CoverPaint.MoveGradient(g, w, h, (0, 0));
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

    /// <summary>
    /// Over a cover the plates are the theme's page colour at 78 % (dark) / 86 % (light) with a hairline (Core <see cref="Kerno.Core.Theming.HeaderPlates"/>:
    /// the weakest text on them reads at AA over black, white or grey pictures); without a cover they are the sidebar's quiet plates.
    /// </summary>
    private void ApplyHeaderPlates()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        Microsoft.UI.Xaml.Media.Brush fill, stroke;
        if (Tab?.HasCover == true)
        {
            var c = Kerno.Core.Theming.HeaderPlates.ScrimColor(dark);
            fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb((byte)Math.Round(255 * Kerno.Core.Theming.HeaderPlates.ScrimOpacity(dark)), c.R, c.G, c.B));
            stroke = new Microsoft.UI.Xaml.Media.SolidColorBrush(dark ? Windows.UI.Color.FromArgb(0x14, 255, 255, 255) : Windows.UI.Color.FromArgb(0x14, 0, 0, 0));
        }
        else
        {
            fill = PlateBrush("KernoPlateFill", dark);
            stroke = PlateBrush("KernoPlateStroke", dark);
        }
        PageActionsPlate.Background = fill;
        PageActionsPlate.BorderBrush = stroke;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(PageActionsPlate, Tab?.HasCover == true ? "plate=cover" : "plate=quiet");
        ApplyBreadcrumbStyle(dark);
    }

    private void ApplyBreadcrumbStyle(bool dark)
    {
        if (Tab is { HasCover: true } tab)
        {
            var tone = tab.Cover is { } cov
                ? (cov.StartsWith("asset:", StringComparison.Ordinal)
                    ? Kerno.Core.Theming.CoverToneAnalyzer.Cached(cov[6..])
                    : Kerno.Core.Theming.CoverToneAnalyzer.ForValue(cov))
                : null;
            var style = Kerno.Core.Theming.TabCoverStyles.Compute(tone ?? Kerno.Core.Theming.CoverTone.Uniform(dark ? 0.18 : 0.72));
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
            BreadcrumbBar.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            StyleBreadcrumbChildren(Helpers.PageSurface.ThemeBrush("TextFillColorSecondaryBrush", dark), Helpers.PageSurface.ThemeBrush("SubtleFillColorSecondaryBrush", dark), clearOverride: true);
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
                    hb.Resources["HyperlinkButtonForeground"] = fg;
                    hb.Resources["HyperlinkButtonForegroundPointerOver"] = fg;
                    hb.Resources["HyperlinkButtonForegroundPressed"] = fg;
                    hb.Resources["HyperlinkButtonBackgroundPointerOver"] = hoverFill;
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

    private void UpdateCommentCount()
    {
        var count = Tab?.Comments.OpenCount ?? 0;
        var hasCount = count > 0;
        CommentCountText.Text = hasCount ? count.ToString() : "";
        CommentCountText.Visibility = hasCount ? Visibility.Visible : Visibility.Collapsed;
        PageCommentsButton.Padding = hasCount ? new Thickness(10, 0, 10, 0) : new Thickness(0);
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

    // ------------------------------------------------------------------ the save button

    /// <summary>The save button follows the auto-save state (icon and tooltip); it never moves anything around it.</summary>
    private void AutoSave_StateChanged(object? sender, Kerno.Core.Saving.SaveState state)
    {
        if (!DispatcherQueue.HasThreadAccess) { DispatcherQueue.TryEnqueue(() => AutoSave_StateChanged(sender, state)); return; }
        ShowSaveState(state);
    }

    private Kerno.Core.Saving.SaveState _shownSave = (Kerno.Core.Saving.SaveState)(-1);

    /// <summary>
    /// Saved (or nothing to save): a floppy with a check, "Saved at 08:59". Saving: the floppy with three dots, pulsing softly. Unsaved
    /// changes waiting for the pause: the floppy with a dot. Failed: the floppy with an exclamation mark. A click always writes at once.
    /// </summary>
    private void ShowSaveState(Kerno.Core.Saving.SaveState state)
    {
        if (Tab is null) return;
        var save = Tab.Main.AutoSave;
        var (icon, tip, status) = state switch
        {
            Kerno.Core.Saving.SaveState.Saving => ("save-sync", L.T("save.saving"), "saving"),
            Kerno.Core.Saving.SaveState.Pending => ("save-dot", L.T("save.pendingTip"), "pending"),
            Kerno.Core.Saving.SaveState.Failed => ("save-alert", L.T("save.failedTip"), "failed"),
            _ => ("save-check", save.LastSavedUtc is { } at ? L.T("save.savedAt", at.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture)) : L.T("save.allSaved"), "saved"),
        };
        var full = state is Kerno.Core.Saving.SaveState.Saving ? tip : tip + "\n" + L.T("save.forceTip");
        ToolTipService.SetToolTip(SaveButton, full);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(SaveButton, $"state={status};" + tip);
        if (state == _shownSave) return;
        _shownSave = state;
        SaveIcon.Data = Helpers.Icons.Geometry(icon);
        if (state == Kerno.Core.Saving.SaveState.Saving) StartSavePulse(); else StopSavePulse();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (Tab is null) return;
        try { await Tab.Main.AutoSave.FlushAsync("save button"); }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Warning("Saving from the save button failed", ex); }
        ShowSaveState(Tab.Main.AutoSave.State);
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

    private void Main_AppearanceChanged(object? sender, EventArgs e) => ApplyPaper();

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
        var on = Tab?.Main.Settings.PaperTexture ?? true;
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
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(PaperClipHost);
            if (Tab is { HasCover: true })
            {
                var r = new System.Numerics.Vector2(12f);
                visual.Clip = visual.Compositor.CreateRectangleClip(0, 0, (float)ContentSheet.ActualWidth, (float)ContentSheet.ActualHeight,
                    r, r, System.Numerics.Vector2.Zero, System.Numerics.Vector2.Zero);
            }
            else visual.Clip = null;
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
            var cover = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(CoverArea);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(CoverArea, true);
            // never further up than the cover's height minus the top bar: the top bar always has cover behind it
            var expression = cover.Compositor.CreateExpressionAnimation("Vector3(0, Max(scroll.Translation.Y * factor, -limit), 0)");
            expression.SetReferenceParameter("scroll", scroll);
            expression.SetScalarParameter("factor", factor);
            expression.SetScalarParameter("limit", (float)Math.Max(0, CoverArea.Height - PageTopBar.Height));
            cover.StartAnimation("Translation", expression);
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Info($"Cover parallax not available: {ex.Message}"); }
    }

    private readonly Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase _colorFlyout;

    /// <summary>"Background &amp; cover…" in the page menu opens the same unified appearance picker under the palette button.</summary>
    private void PageColorMenu_Click(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        _focusCoverOnOpen = false;
        _colorFlyout.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight;
        _colorFlyout.ShowAt(PageColorButton);
    });

    private async void SmbStatusBadge_Click(object sender, RoutedEventArgs e)
    {
        if (Tab is null) return;
        await Tab.Main.SyncSmbNowAsync();
    }
}
