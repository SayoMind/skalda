using System.ComponentModel;
using Skalda.Core.Localization;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.UI.WinUI.Helpers;
using Skalda.ViewModels;
using Skalda.ViewModels.BlockEditor;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Renders one block (and, recursively, its children). Text editing goes through <see cref="RichTextBridge"/>;
/// every gesture is forwarded to <see cref="PageEditorViewModel"/>.
/// </summary>
public sealed partial class BlockView : UserControl
{
    public const string DragPrefix = "skalda-block:";

    public static readonly DependencyProperty BlockProperty = DependencyProperty.Register(
        nameof(Block), typeof(object), typeof(BlockView), new PropertyMetadata(null, (d, e) => ((BlockView)d).OnBlockChanged(e.OldValue as BlockViewModel)));

    private DocMap _map = DocMap.Identity;
    // last text this view reported to the model; if the document has moved past it, a model reload would drop keystrokes
    private RichText? _lastSent;
    private bool _loading;
    private bool _codeLoading;
    private string _lastCodeSent = "";
    private PageEditorView? _host;

    public BlockView()
    {
        _subscriptions = new BlockEditorSubscriptions(Main_PropertyChanged, Main_AppearanceChanged,
            Comments_Reloaded, Slash_PropertyChanged);
        InitializeComponent();
        // Continuous Row-0 pointer tracking across gutter, padding and block content (zero timers, single active row).
        var pointerTrack = new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => HandleRowPointer(e));
        Root.AddHandler(PointerEnteredEvent, pointerTrack, handledEventsToo: true);
        Root.AddHandler(PointerMovedEvent, pointerTrack, handledEventsToo: true);
        Root.AddHandler(PointerExitedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => HandleRowExited(e)), handledEventsToo: true);
        Root.AddHandler(PointerCanceledEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { _pointerInRow = false; UpdateRowHoverVisuals(); }), handledEventsToo: true);
        HookGutterFocus();
        // page links: a middle click on a link-to-page block opens it in a new tab
        Root.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(Root_PointerPressedLinks), handledEventsToo: true);
        // a click on a page mention in the text opens that page (Ctrl+click or a middle click: in a new tab)
        TextEditor.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(TextEditor_PointerPressed), handledEventsToo: true);
        TextEditor.AddHandler(PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(TextEditor_PointerReleased), handledEventsToo: true);
        // RichEditBox / TextBox swallow pointer moves natively; observe them directly on Row 0 too.
        HookTextPointer(TextEditor);
        HookTextPointer(ContentGrid);
        HookTextPointer(Gutter);
        HookTextPointer(RowHitSurface);
        Loaded += (_, _) =>
        {
            _host = FindHost();
            _host?.Register(this);
            if (Block is { } blk)
            {
                blk.PropertyChanged -= Block_PropertyChanged;
                blk.PropertyChanged += Block_PropertyChanged;
                blk.Children.CollectionChanged -= Children_CollectionChanged;
                blk.Children.CollectionChanged += Children_CollectionChanged;
                Bindings.Update();
                ReloadAll();
            }
            ApplyColor();
            SubscribeEditor(Editor);
        };
        ActualThemeChanged += (_, _) => ApplyColor();
        Unloaded += (_, _) =>
        {
            CleanupCodeExecution();
            _host?.Unregister(this);
            _host?.SetHoveredRow(null);
            if (Block is { } blk)
            {
                blk.PropertyChanged -= Block_PropertyChanged;
                blk.Children.CollectionChanged -= Children_CollectionChanged;
            }
            SubscribeEditor(null);
        };
    }

    private readonly BlockEditorSubscriptions _subscriptions;

    private void SubscribeEditor(PageEditorViewModel? editor)
    {
        _subscriptions.Bind(editor);
        if (editor is not null) _stacked = editor.Main.Metrics.StackColumns;
    }

    private void Main_AppearanceChanged(object? sender, EventArgs e) =>
        DispatcherQueue?.TryEnqueue(() => ApplyColor());

    public BlockViewModel? Block
    {
        // typed as object: a {Binding} template briefly passes the inherited DataContext before the item arrives
        get => GetValue(BlockProperty) as BlockViewModel;
        set => SetValue(BlockProperty, value);
    }

    public IReadOnlyList<string> Languages => BlockCatalog.CodeLanguages;
    private PageEditorViewModel? Editor => Block?.Editor;

    private void OnBlockChanged(BlockViewModel? old)
    {
        if (old is not null)
        {
            old.PropertyChanged -= Block_PropertyChanged;
            old.Children.CollectionChanged -= Children_CollectionChanged;
        }
        SubscribeEditor(IsLoaded ? Editor : null);
        Bindings.Update();
        if (Block is null)
        {
            _host?.Unregister(this);
            if (TextEditor is not null)
            {
                _loading = true;
                try { TextEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, ""); }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Failed clearing RichEditBox document", ex); }
                finally { _loading = false; }
            }
            return;
        }
        Block.PropertyChanged += Block_PropertyChanged;
        Block.Children.CollectionChanged += Children_CollectionChanged;
        _host ??= FindHost();
        _host?.Register(this);
        ReloadAll();
    }

    /// <summary>Attaches the child template lazily (see the XAML comment) and points the list at the children.</summary>
    private void EnsureChildren()
    {
        if (Block is null) return;
        if (ChildrenList.ItemTemplate is null)
        {
            if (Block.Children.Count == 0 || Block.IsColumnList || Block.IsTable) return;
            ChildrenList.ItemTemplate = (DataTemplate)Application.Current.Resources["SkaldaBlockTemplate"];
        }
        if (!ReferenceEquals(ChildrenList.ItemsSource, Block.Children)) ChildrenList.ItemsSource = Block.IsColumnList || Block.IsTable ? null : Block.Children;
    }

    internal void RefreshTheme(Skalda.Core.Theming.PagePalette? palette) => ApplyColor(palette);

    private Skalda.Core.Theming.PagePalette? ResolvePagePalette()
    {
        for (DependencyObject? p = this; p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is PageView pv) return pv.Tab?.Palette;
        return null;
    }

    /// <summary>
    /// Updates block text, placeholder, divider, and accent colors for the active Light/Dark theme and page color.
    /// Guarantees WCAG AA contrast for both default and tinted pages without mutating stored rich-text spans.
    /// </summary>
    private void ApplyColor(Skalda.Core.Theming.PagePalette? pagePaletteOverride = null)
    {
        if (Block is null) return;
        var dark = ThemeResolver.IsEffectiveDark(this);
        var palette = pagePaletteOverride ?? ResolvePagePalette();
        var ladder = Skalda.Core.Theming.ConceptATokens.ForTheme(dark);
        var baseSurfaceRgb = palette is not null ? palette.Background : ladder.Sheet;
        var effectiveBg = Bind.BlockEffectiveBackground(Block.Color, baseSurfaceRgb);
        var hasCustomBg = palette is not null || Block.Color.EndsWith("_background", StringComparison.Ordinal);
        var adaptive = hasCustomBg
            ? Skalda.Core.Theming.Wcag.ComputeAdaptivePalette(effectiveBg)
            : null;
        var primaryBrush = adaptive is not null ? ThemeResolver.ToBrush(adaptive.PrimaryText) : ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        var secondaryBrush = adaptive is not null ? ThemeResolver.ToBrush(adaptive.SecondaryText) : ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var placeholderBrush = adaptive is not null ? ThemeResolver.ToBrush(adaptive.PlaceholderText) : ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
        var dividerBrush = adaptive is not null ? ThemeResolver.ToBrush(adaptive.Border) : ThemeResolver.Brush("DividerStrokeColorDefaultBrush", dark);

        Foreground = primaryBrush;
        if (Bullet is not null) Bullet.Foreground = primaryBrush;
        if (NumberText is not null) NumberText.Foreground = primaryBrush;
        var rawAccent = ThemeResolver.ActiveAccentFill(dark);
        double? pageHue = palette is not null ? Skalda.Core.Theming.ColorSpace.ToOklch(palette.Background).H : null;
        var harmonizedAccent = Skalda.Core.Theming.AdaptiveContrastEngine.HarmonizePageAccent(rawAccent, effectiveBg, pageHue, dark);
        if (QuoteBar is not null)
        {
            QuoteBar.Fill = ThemeResolver.ToBrush(harmonizedAccent);
        }
        if (TodoBox is not null)
        {
            var checkFill = ThemeResolver.ToBrush(harmonizedAccent);
            var checkHover = ThemeResolver.ToBrush(dark
                ? Skalda.Core.Theming.ColorSpace.Mix(harmonizedAccent, new Skalda.Core.Theming.Rgb(255, 255, 255), 0.10)
                : Skalda.Core.Theming.ColorSpace.Mix(harmonizedAccent, new Skalda.Core.Theming.Rgb(0, 0, 0), 0.11));
            var checkInk = ThemeResolver.ToBrush(Skalda.Core.Theming.AdaptiveContrastEngine.SelectBestInk([harmonizedAccent], Skalda.Core.Theming.Wcag.AaNormalText));
            TodoBox.Resources["CheckBoxCheckBackgroundFillChecked"] = checkFill;
            TodoBox.Resources["CheckBoxCheckBackgroundFillCheckedPointerOver"] = checkHover;
            TodoBox.Resources["CheckBoxCheckBackgroundFillCheckedPressed"] = checkHover;
            TodoBox.Resources["CheckBoxCheckBackgroundStrokeChecked"] = ThemeResolver.CloneBrush(checkFill);
            TodoBox.Resources["CheckBoxCheckBackgroundStrokeCheckedPointerOver"] = ThemeResolver.CloneBrush(checkHover);
            TodoBox.Resources["CheckBoxCheckBackgroundStrokeCheckedPressed"] = ThemeResolver.CloneBrush(checkHover);
            TodoBox.Resources["CheckBoxCheckGlyphForegroundChecked"] = checkInk;
            TodoBox.Resources["CheckBoxCheckGlyphForegroundCheckedPointerOver"] = ThemeResolver.CloneBrush(checkInk);
            TodoBox.Resources["CheckBoxCheckGlyphForegroundCheckedPressed"] = ThemeResolver.CloneBrush(checkInk);
        }
        if (CodePanel is not null)
        {
            var codeBg = palette is not null ? palette.CodeWell : ladder.RecessedWell;
            var codeBorder = palette is not null ? palette.BorderTint : ladder.BorderBase;
            CodePanel.Background = ThemeResolver.ToBrush(codeBg);
            CodePanel.BorderBrush = ThemeResolver.ToBrush(codeBorder, 28);
            CodePanel.BorderThickness = new Thickness(1);
        }
        if (BlockCardBacking is not null)
        {
            var cardRgb = palette is not null ? palette.ElevatedCard : ladder.ElevatedCard;
            var rimRgb = palette is not null ? palette.BorderTint : ladder.BorderBase;
            if (Block.IsCallout)
            {
                BlockCardBacking.Visibility = Visibility.Visible;
                BlockCardBacking.Background = ThemeResolver.ToBrush(cardRgb, dark ? (byte)238 : (byte)242);
                BlockCardBacking.BorderBrush = ThemeResolver.ToBrush(rimRgb, dark ? (byte)26 : (byte)24);
                ContentGrid.Padding = new Thickness(8, 12, 12, 12);
            }
            else if (Block.IsToggle)
            {
                BlockCardBacking.Visibility = Visibility.Visible;
                BlockCardBacking.Background = ThemeResolver.ToBrush(cardRgb, dark ? (byte)165 : (byte)175);
                BlockCardBacking.BorderBrush = ThemeResolver.ToBrush(rimRgb, dark ? (byte)20 : (byte)18);
                ContentGrid.Padding = new Thickness(6, 8, 12, 8);
                if (ToggleButton is not null)
                    ToggleButton.Foreground = secondaryBrush;
            }
            else
            {
                BlockCardBacking.Visibility = Visibility.Collapsed;
                if (ContentGrid.Padding != default) ContentGrid.Padding = new Thickness(0);
            }
        }
        if (DividerLine is not null) DividerLine.Fill = dividerBrush;
        if (CodeBox is not null) CodeBox.Foreground = primaryBrush;
        if (EquationBox is not null) EquationBox.Foreground = primaryBrush;
        if (BookmarkBox is not null) BookmarkBox.Foreground = primaryBrush;
        if (TableGrid is not null && Block.IsTable) RebuildTable();

        if (TextEditor is null) return;
        var color = Block.Color;
        var isCustomFg = color is not "default" && !color.EndsWith("_background", StringComparison.Ordinal);
        var targetFg = isCustomFg ? Bind.BlockForeground(color, effectiveBg) ?? primaryBrush : primaryBrush;
        TextEditor.Foreground = targetFg;
        TextEditor.Resources["TextControlForeground"] = Helpers.ThemeResolver.CloneBrush(targetFg);
        TextEditor.Resources["TextControlForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(targetFg);
        TextEditor.Resources["TextControlForegroundFocused"] = Helpers.ThemeResolver.CloneBrush(targetFg);
        TextEditor.Resources["TextControlPlaceholderForeground"] = Helpers.ThemeResolver.CloneBrush(placeholderBrush);
        TextEditor.Resources["TextControlPlaceholderForegroundPointerOver"] = Helpers.ThemeResolver.CloneBrush(placeholderBrush);
        TextEditor.Resources["TextControlPlaceholderForegroundFocused"] = Helpers.ThemeResolver.CloneBrush(placeholderBrush);

        var wasLoading = _loading;
        _loading = true;
        try
        {
            var doc = TextEditor.Document;
            if (!isCustomFg && targetFg is SolidColorBrush scb)
            {
                var def = doc.GetDefaultCharacterFormat();
                if (def.ForegroundColor != scb.Color)
                {
                    def.ForegroundColor = scb.Color;
                    doc.SetDefaultCharacterFormat(def);
                }
                if (Block.IsText)
                {
                    var end = doc.GetRange(0, int.MaxValue).EndPosition;
                    if (end > 0)
                    {
                        var r = doc.GetRange(0, 0);
                        var pos = 0;
                        while (pos < end)
                        {
                            r.SetRange(pos, pos + 1);
                            r.Expand(Microsoft.UI.Text.TextRangeUnit.CharacterFormat);
                            var segEnd = Math.Min(Math.Max(r.EndPosition, pos + 1), end);
                            var seg = doc.GetRange(pos, segEnd);
                            var cf = seg.CharacterFormat;
                            if (!RichTextBridge.HasExplicitColor(TextEditor, cf.ForegroundColor) && string.IsNullOrEmpty(seg.Link))
                                cf.ForegroundColor = scb.Color;
                            pos = segEnd;
                        }
                    }
                }
            }
            if (Block.IsText)
                RichTextBridge.RefreshContrast(TextEditor, effectiveBg);
        }
        finally { _loading = wasLoading; }
    }

    private void ReloadAll()
    {
        EnsureChildren();
        ApplyColor();
        ReloadText();
        ReloadCode();
        ReloadImage();
        RebuildColumns();
        RebuildTable();
    }

    private void Block_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BlockViewModel.ContentVersion): ReloadText(); ReloadCode(); break;
            case nameof(BlockViewModel.Type):
                if (!Block!.IsText && TextEditor is not null)
                {
                    // the hidden rich editor must not keep the old text (it would be forwarded as typing)
                    TextEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var stale);
                    _staleText = stale.TrimEnd('\r');
                    if (!_inTextChanging) { _loading = true; TextEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, ""); _loading = false; _staleText = ""; }
                    // inside TextChanging the document cannot be replaced; ForwardToCode strips the stale text later
                }
                DispatcherQueue.TryEnqueue(ReloadAll);
                break;
            case nameof(BlockViewModel.AssetPath): ReloadImage(); break;
            case nameof(BlockViewModel.Columns): RebuildTable(); break;
            case nameof(BlockViewModel.Color): ApplyColor(); break;
        }
    }

    private void Children_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        EnsureChildren();
        RebuildColumns();
        RebuildTable();
    }

    // ------------------------------------------------------------------ helpers for x:Bind

    /// <summary>The gutter column: the 24 DIP + button, the 28×30 drag handle and an 8 DIP gap before the content.</summary>
    public const double GutterColumnWidth = 24 + Helpers.GripButton.GrabWidth + 8;
    public GridLength GutterWidth(bool isColumn) => new(isColumn ? 0 : GutterColumnWidth);
    public Thickness ChildIndent(bool isColumn, bool isSynced) => new(isColumn || isSynced ? 0 : 24, 0, 0, 0);
    public string PlaceholderFor(bool focused, string placeholder, bool heading) => focused || heading ? placeholder : "";
    public string DatabaseHint(bool db) => db ? L.T("db.openToSeeRows") : "";
    public string FileLabel(string name, bool has) => has ? name : L.T("block.noFile");
    public string FileButtonText(bool has) => has ? L.T("common.open") : L.T("block.upload");
    public string BookmarkHost(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;

    private PageEditorView? FindHost()
    {
        DependencyObject? p = this;
        while (p is not null)
        {
            p = VisualTreeHelper.GetParent(p);
            if (p is PageEditorView host) return host;
        }
        return null;
    }

    // ------------------------------------------------------------------ text

    private void TextBox_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyColor();
        ReloadText();
    }

    private void ReloadText()
    {
        if (Block is not { IsText: true } || TextEditor is null) return;
        if (_inTextChanging)
        {
            // the document cannot be replaced while it is reporting a change: do it right after
            if (!_reloadAfterChanging)
            {
                _reloadAfterChanging = true;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () => { _reloadAfterChanging = false; ForceReload(); });
            }
            return;
        }
        _loading = true;
        try
        {
            var focused = TextEditor.FocusState != FocusState.Unfocused;
            if (focused && _lastSent is not null && Editor is not null)
            {
                var now = RichTextBridge.Read(TextEditor, out var nowMap);
                if (!now.Equals(_lastSent) && !now.Equals(Block.Content))
                {
                    // The user typed on while the model was transforming older text: keep what is on screen. Deferred,
                    // because we are inside the model's own change notification; the model's caret request is dropped.
                    _map = nowMap;
                    _lastSent = now;
                    var block = Block;
                    _host?.CancelFocus(block.Id);
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (!ReferenceEquals(Block, block) || TextEditor is null) return;
                        var latest = RichTextBridge.Read(TextEditor, out _map);
                        _lastSent = latest;
                        _host?.ClearCancelledFocus(); // the model's stale request (if any) has been dropped by now
                        Editor?.TextChanged(block, latest, RichTextBridge.Selection(TextEditor, _map).Start);
                    });
                    return;
                }
            }
            var caret = focused ? RichTextBridge.Selection(TextEditor, _map).Start : 0;
            var dark = ThemeResolver.IsEffectiveDark(this);
            var baseSurface = ResolvePagePalette()?.Background
                ?? Skalda.Core.Theming.ConceptATokens.ForTheme(dark).Sheet;
            var effBg = Bind.BlockEffectiveBackground(Block.Color, baseSurface);
            RichTextBridge.Load(TextEditor, Block.Content, effBg);
            RichTextBridge.Read(TextEditor, out _map);
            _lastSent = Block.Content; // the screen now matches the model (otherwise redo looked like typing)
            if (focused) RichTextBridge.SetCaret(TextEditor, _map, Math.Min(caret, _map.VisibleLength));
            ApplyCommentMarkers();
        }
        finally
        {
            _loading = false;
        }
    }

    // ------------------------------------------------------------------ comments

    private void Comments_Reloaded(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
    {
        if (Block is null) return;
        _loading = true;
        try { ApplyCommentMarkers(); }
        finally { _loading = false; }
    });

    /// <summary>
    /// Soft marker behind the commented fragments and the badge with the number of open threads. The marker is a
    /// background colour only: <see cref="RichTextBridge.Read"/> ignores it, so it never reaches the stored text.
    /// </summary>
    private void ApplyCommentMarkers()
    {
        if (Block is null || Editor is null) return;
        var threads = Editor.Comments.OpenOn(Block.Id);
        CommentBadge.Visibility = threads.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CommentBadgeText.Text = threads.Count > 0 ? threads.Count.ToString() : "";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CommentBadge, L.T("cmt.badgeTip", threads.Count));
        ToolTipService.SetToolTip(CommentBadge, L.T("cmt.badgeTip", threads.Count));

        if (!Block.IsText || TextEditor is null) return;
        var doc = TextEditor.Document;
        var fragments = threads.Where(t => t.IsFragment && !t.IsDetached).ToList();
        if (fragments.Count == 0 && !_hasMarkers) return;
        var dark = Helpers.ThemeResolver.IsEffectiveDark(TextEditor);
        var marker = dark ? Windows.UI.Color.FromArgb(255, 92, 78, 16) : Windows.UI.Color.FromArgb(255, 255, 238, 170);
        var length = _map.VisibleLength;
        doc.GetRange(0, int.MaxValue).CharacterFormat.BackgroundColor = Microsoft.UI.Colors.Transparent;
        foreach (var t in fragments)
        {
            var start = Math.Clamp(t.StartOffset!.Value, 0, length);
            var end = Math.Clamp(t.EndOffset!.Value, start, length);
            if (end > start) doc.GetRange(_map.ToDocument(start), _map.ToDocument(end)).CharacterFormat.BackgroundColor = marker;
        }
        _hasMarkers = fragments.Count > 0;
    }

    private bool _hasMarkers;

    private void CommentBadge_Click(object sender, RoutedEventArgs e) => ShowComments(CommentBadge, null, null);

    /// <summary>The pop-over card: open threads of this block and a box for a new one (on the whole block or on [start, end)).</summary>
    private void ShowComments(FrameworkElement anchor, int? start, int? end)
    {
        if (Block is null || Editor is null) return;
        var vm = Editor.Comments;
        var blockId = Block.Id;
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
        var panel = new StackPanel { Spacing = 8, Width = 340 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(panel, "CommentPopover");
        flyout.Content = new ScrollViewer { Content = panel, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        void Rebuild()
        {
            panel.Children.Clear();
            foreach (var t in vm.OpenOn(blockId)) panel.Children.Add(CommentCards.Thread(vm, t));
            if (vm.IsReadOnly) return;
            var header = start is not null ? L.T("cmt.addToSelection") : L.T("cmt.addToBlock");
            panel.Children.Add(new TextBlock { Text = header, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 13 });
            panel.Children.Add(CommentCards.Composer(vm, L.T("cmt.placeholder"), text =>
            {
                var ok = vm.AddThread(blockId, text, start, end);
                if (ok) { start = null; end = null; }
                return ok;
            }, "CommentInput"));
        }

        EventHandler reloaded = (_, _) => DispatcherQueue.TryEnqueue(Rebuild);
        vm.Reloaded += reloaded;
        flyout.Closed += (_, _) => vm.Reloaded -= reloaded;
        Rebuild();
        Helpers.ThemeResolver.SyncFlyoutTheme(flyout, anchor);
        flyout.ShowAt(anchor);
    }

    /// <summary>Menu entry "Comment on selection": the selection is read now, before the menu steals focus.</summary>
    private void CommentOnSelection()
    {
        if (Block is not { IsText: true } || TextEditor is null) { ShowComments(Handle, null, null); return; }
        RichTextBridge.Read(TextEditor, out _map);
        var (s, e) = RichTextBridge.Selection(TextEditor, _map);
        if (e > s) ShowComments(Handle, s, e);
        else Editor?.Main.ShowError(L.T("cmt.selectFirst"));
    }

    /// <summary>
    /// Synchronous, per-edit report to the model (TextChanged is coalesced and arrives late, which made shortcuts
    /// act on stale text). A model change (e.g. a shortcut) is applied to the document right after this edit.
    /// </summary>
    private void TextBox_TextChanging(RichEditBox sender, RichEditBoxTextChangingEventArgs args)
    {
        if (!args.IsContentChanging) return;
        _inTextChanging = true;
        try { ReportText(); }
        finally { _inTextChanging = false; }
    }

    private bool _inTextChanging;
    private string _staleText = "";
    private bool _reloadAfterChanging;

    /// <summary>The document is about to be replaced; caret requests must wait for that.</summary>
    internal bool IsReloadPending => (_reloadAfterChanging || _inTextChanging) && Block is { IsText: true };

    /// <summary>Inside this view's TextChanging handler focus must not move yet.</summary>
    internal bool IsReportingText => _inTextChanging;

    // Fallback for changes TextChanging did not report (e.g. formatting)
    private void TextBox_TextChanged(object sender, RoutedEventArgs e) => ReportText();

    private void ReportText()
    {
        if (_loading || Block is null || Editor is null) return;
        if (!Block.IsText)
        {
            ForwardToCode();
            return;
        }
        var content = RichTextBridge.Read(TextEditor, out _map);
        if (content.Equals(Block.Content)) return;
        var (caret, _) = RichTextBridge.Selection(TextEditor, _map);
        _lastSent = content;
        Editor.TextChanged(Block, content, caret);
        _host?.UpdatePickerPosition(this);
    }

    private void TextBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (Block is null) return;
        Editor?.BlockFocused(Block);
        _host?.SetActive(this);
    }

    private void Editor_GotFocus(object sender, RoutedEventArgs e)
    {
        if (Block is null) return;
        Editor?.BlockFocused(Block);
        _host?.SetActive(this);
    }

    private void TextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var ed = Editor;
        if (Block is not null) Block.IsFocused = false;
        ed?.FlushPending();
        if (ed is not null)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (IsLoaded && ReferenceEquals(Editor, ed))
                    ed.ClearFocusIfUnfocused();
            });
        }
    }

    private static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);

    private async void TextBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Editor is not { IsReadOnly: false }) return;
        if (Block is null || Editor is not { } ed) return;
        if (!Block.IsText) return; // stray keys in the hidden editor of a converted block go to ForwardToCode
        var ctrl = Down(VirtualKey.Control);
        var shift = Down(VirtualKey.Shift);

        // TextChanged events are coalesced, so a fast typist (or a test) can press Enter before the model has seen
        // the last characters: sync the document into the model before acting on structural keys.
        var current = RichTextBridge.Read(TextEditor, out _map);
        var (start, end) = RichTextBridge.Selection(TextEditor, _map);
        if (!current.Equals(Block.Content) && e.Key is VirtualKey.Enter or VirtualKey.Back or VirtualKey.Delete or VirtualKey.Tab or VirtualKey.Up or VirtualKey.Down or VirtualKey.Escape or VirtualKey.Space)
        {
            _lastSent = current;
            ed.TextChanged(Block, current, start);
            start = Math.Min(start, Block.Content.Length());
            end = Math.Min(end, Block.Content.Length());
        }

        // Block shortcuts ("# ", "- ", "[] "…) also fire on the space key itself, independent of TextChanged timing.
        if (e.Key == VirtualKey.Space && !ctrl && start == end && Block.IsText
            && MarkdownShortcuts.MatchBlock(current.PlainText[..Math.Min(start, current.PlainText.Length)] + " ") is not null)
        {
            e.Handled = true;
            ed.TextChanged(Block, current.InsertText(start, " "), start + 1);
            return;
        }
        var pickerOpen = ed.Slash.IsOpen || ed.Mention.IsOpen;
        var picker = ed.Slash.IsOpen ? ed.Slash : ed.Mention;

        switch (e.Key)
        {
            case VirtualKey.Enter when !shift:
                e.Handled = true;
                if (pickerOpen) ed.AcceptPicker(); else ed.Enter(Block, start);
                return;
            case VirtualKey.Escape:
                e.Handled = true;
                if (pickerOpen) ed.ClosePickers();
                else { ed.Select(Block); _host?.FocusSelectionMode(); }
                return;
            case VirtualKey.Up when pickerOpen: e.Handled = true; picker.MoveSelection(-1); return;
            case VirtualKey.Down when pickerOpen: e.Handled = true; picker.MoveSelection(1); return;
            case VirtualKey.Up when ctrl && shift: e.Handled = true; ed.MoveBlock(Block, -1, start); return;
            case VirtualKey.Down when ctrl && shift: e.Handled = true; ed.MoveBlock(Block, 1, start); return;
            case VirtualKey.Up when !shift && OnFirstLine(): e.Handled = ed.MoveFocus(Block, -1); return;
            case VirtualKey.Down when !shift && OnLastLine(): e.Handled = ed.MoveFocus(Block, 1); return;
            case VirtualKey.Back when start == 0 && end == 0:
                e.Handled = ed.BackspaceAtStart(Block);
                return;
            case VirtualKey.Delete when start == end && start >= _map.VisibleLength:
                e.Handled = ed.DeleteAtEnd(Block);
                return;
            case VirtualKey.Tab:
                e.Handled = true;
                if (shift) ed.Outdent(Block, start); else ed.Indent(Block, start);
                return;
        }

        if (!ctrl) return;
        switch (e.Key)
        {
            case VirtualKey.Z when !shift: e.Handled = true; ed.Undo(); return;
            case VirtualKey.Y:
            case VirtualKey.Z when shift: e.Handled = true; ed.Redo(); return;
            case VirtualKey.B or VirtualKey.I or VirtualKey.U when start == end:
                // The native insertion format follows the caret and applies to subsequent typing.
                e.Handled = true;
                var format = TextEditor.Document.Selection.CharacterFormat;
                if (e.Key == VirtualKey.B) format.Bold = Microsoft.UI.Text.FormatEffect.Toggle;
                else if (e.Key == VirtualKey.I) format.Italic = Microsoft.UI.Text.FormatEffect.Toggle;
                else format.Underline = format.Underline == Microsoft.UI.Text.UnderlineType.None
                    ? Microsoft.UI.Text.UnderlineType.Single : Microsoft.UI.Text.UnderlineType.None;
                return;
            case VirtualKey.B: e.Handled = true; ed.ToggleMark(Block, start, end, MarkKind.Bold); Restore(start, end); return;
            case VirtualKey.I: e.Handled = true; ed.ToggleMark(Block, start, end, MarkKind.Italic); Restore(start, end); return;
            case VirtualKey.U: e.Handled = true; ed.ToggleMark(Block, start, end, MarkKind.Underline); Restore(start, end); return;
            case VirtualKey.E: e.Handled = true; ed.ToggleMark(Block, start, end, MarkKind.Code); Restore(start, end); return;
            case VirtualKey.S when shift: e.Handled = true; ed.ToggleMark(Block, start, end, MarkKind.Strike); Restore(start, end); return;
            case VirtualKey.D: e.Handled = true; ed.Duplicate(Block); return;
            case VirtualKey.A when start == 0 && end >= _map.VisibleLength:
                e.Handled = true;
                ed.SelectAll();
                _host?.FocusSelectionMode();
                return;
            case VirtualKey.K when end > start:
            {
                e.Handled = true;
                var targetBlock = Block;
                if (_host is null) return;
                try
                {
                    var url = await _host.PromptLinkAsync();
                    if (url is not null && ReferenceEquals(Block, targetBlock) && !ed.IsReadOnly)
                    {
                        ed.SetLink(targetBlock, start, end, url.Length == 0 ? null : url);
                        Restore(start, end);
                    }
                }
                catch (Exception ex)
                {
                    Skalda.Core.Diagnostics.Log.Warning("Ctrl+K link prompt failed", ex);
                }
                return;
            }
        }
    }

    private void Restore(int start, int end)
    {
        if (TextEditor is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            RichTextBridge.Read(TextEditor, out _map);
            RichTextBridge.Select(TextEditor, _map, start, end);
        });
    }

    private bool OnFirstLine()
    {
        var sel = TextEditor.Document.Selection;
        return sel.GetIndex(Microsoft.UI.Text.TextRangeUnit.Line) <= 1;
    }

    private bool OnLastLine()
    {
        var doc = TextEditor.Document;
        var last = doc.GetRange(int.MaxValue, int.MaxValue).GetIndex(Microsoft.UI.Text.TextRangeUnit.Line);
        return doc.Selection.GetIndex(Microsoft.UI.Text.TextRangeUnit.Line) >= last;
    }

    private async void TextBox_Paste(object sender, TextControlPasteEventArgs e)
    {
        if (Block is not { } targetBlock || Editor is not { } ed || ed.IsReadOnly) return;
        e.Handled = true;
        try
        {
            // Sync any buffered keystrokes from RichEditBox into Block.Content before reading selection & pasting
            var live = RichTextBridge.Read(TextEditor, out _map);
            var (start, end) = RichTextBridge.Selection(TextEditor, _map);
            if (!live.Equals(targetBlock.Content))
            {
                _lastSent = live;
                ed.TextChanged(targetBlock, live, start);
                start = Math.Min(start, targetBlock.Content.Length());
                end = Math.Min(end, targetBlock.Content.Length());
            }

            var content = DataTransferManagerContent();
            if (content.Contains(StandardDataFormats.StorageItems))
            {
                var items = await content.GetStorageItemsAsync();
                if (ReferenceEquals(Block, targetBlock) && !ed.IsReadOnly)
                    ed.DropFiles(targetBlock, items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList());
                return;
            }
            if (content.Contains(StandardDataFormats.Bitmap) && _host is not null)
            {
                var path = await _host.SaveClipboardBitmapAsync(content);
                if (path is not null && ReferenceEquals(Block, targetBlock) && !ed.IsReadOnly)
                    ed.DropFiles(targetBlock, [path]);
                return;
            }

            string? html = null;
            string? plainText = null;
            if (content.Contains(StandardDataFormats.Html))
            {
                try { html = await content.GetHtmlFormatAsync(); }
                catch (Exception) { html = null; }
            }
            if (content.Contains(StandardDataFormats.Text))
            {
                try { plainText = await content.GetTextAsync(); }
                catch (Exception) { plainText = null; }
            }
            if (string.IsNullOrEmpty(html) && string.IsNullOrEmpty(plainText)) return;
            if (!ReferenceEquals(Block, targetBlock) || ed.IsReadOnly) return;

            if (end > start)
            {
                var cut = targetBlock.Content.Delete(start, end);
                ed.TextChanged(targetBlock, cut, start);
            }
            ed.Paste(ed.Find(targetBlock.Id) ?? targetBlock, start, plainText, html);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Clipboard paste failed", ex);
        }
    }

    private static DataPackageView DataTransferManagerContent() => Clipboard.GetContent();

    /// <summary>
    /// Puts the caret at a visible position (−1 = end). A freshly created block may not be able to take focus
    /// yet (x:Load content not realized or not arranged), so this retries for a short while.
    /// </summary>
    public void FocusAt(int caret, int attempt = 0)
    {
        if (Block is null) return;
        bool Retry()
        {
            // High priority: keys the user types meanwhile must not overtake the focus change
            if (attempt < 30) DispatcherQueue.TryEnqueue(attempt < 10 ? Microsoft.UI.Dispatching.DispatcherQueuePriority.High : Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => FocusAt(caret, attempt + 1));
            return true;
        }
        if (Block.IsText)
        {
            if (TextEditor is null || TextEditor.XamlRoot is null) { Retry(); return; }
            if (!TextEditor.Focus(FocusState.Programmatic)) { Retry(); return; }
            RichTextBridge.Read(TextEditor, out _map);
            RichTextBridge.SetCaret(TextEditor, _map, caret < 0 ? _map.VisibleLength : Math.Min(caret, _map.VisibleLength));
            if (Block.ConsumeTypingReset()) RichTextBridge.ClearTypingMarks(TextEditor);
        }
        else if (Block.IsCode)
        {
            if (CodeBox is not null && CodeBox.XamlRoot is null) UpdateLayout();
            if (CodeBox is null || CodeBox.XamlRoot is null || !CodeBox.Focus(FocusState.Programmatic)) { Retry(); return; }
            CodeBox.SelectionStart = caret < 0 ? CodeBox.Text.Length : Math.Min(caret, CodeBox.Text.Length);
        }
        else if (Block.IsEquation && EquationBox is not null)
        {
            EquationBox.Focus(FocusState.Programmatic);
        }
        StartBringIntoView();
    }

    /// <summary>Caret position relative to <paramref name="relativeTo"/> (for placing the slash menu).</summary>
    public Point CaretPosition(UIElement relativeTo)
    {
        if (Block is not { IsText: true } || TextEditor is null) return TransformToVisual(relativeTo).TransformPoint(new Point(GutterColumnWidth, ActualHeight));
        TextEditor.Document.Selection.GetRect(Microsoft.UI.Text.PointOptions.ClientCoordinates, out var rect, out _);
        return TextEditor.TransformToVisual(relativeTo).TransformPoint(new Point(rect.X, rect.Bottom + 4));
    }

    /// <summary>
    /// After "```" the block becomes code, but keys typed before the code box has focus still land in the (now
    /// hidden) rich editor. Move that text into the code block and hand the caret over.
    /// </summary>
    private void ForwardToCode()
    {
        if (Block is not { IsCode: true } block || TextEditor is null) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
        {
            if (!ReferenceEquals(Block, block) || TextEditor is null) return;
            TextEditor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var raw);
            var text = raw.TrimEnd('\r');
            if (_staleText.Length > 0 && text.StartsWith(_staleText, StringComparison.Ordinal)) text = text[_staleText.Length..];
            _staleText = "";
            var typed = text.Replace('\r', '\n').Replace('\v', '\n');
            if (raw.Length > 0) // always empty the hidden editor so nothing is forwarded twice
            {
                _loading = true;
                try { TextEditor.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, ""); }
                catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Failed clearing forwarded code text", ex); }
                finally { _loading = false; }
            }
            if (typed.Length == 0) { FocusAt(-1); return; }
            Editor?.TextChanged(block, RichText.Plain(block.Content.PlainText + typed), -1);
            ReloadCode();
            FocusAt(-1);
        });
    }

    /// <summary>Replaces the document with the model text and applies a pending caret request.</summary>
    private void ForceReload()
    {
        if (Block is not { IsText: true } || TextEditor is null) return;
        _loading = true;
        try
        {
            RichTextBridge.Load(TextEditor, Block.Content);
            RichTextBridge.Read(TextEditor, out _map);
            _lastSent = Block.Content;
        }
        finally { _loading = false; }
        _host?.ApplyPendingFocusFor(Block.Id);
    }

    // ------------------------------------------------------------------ code / equation

    private bool _codePointerHooked;

    private void CodeBox_Loaded(object sender, RoutedEventArgs e)
    {
        ReloadCode();
        UpdateRunAvailability();
        if (!_codePointerHooked) { _codePointerHooked = true; HookTextPointer(CodeBox); }
    }

    private void ReloadCode()
    {
        if (Block is not { IsCode: true } || CodeBox is null) return;
        var text = Block.Content.PlainText;
        var onScreen = CodeBox.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (onScreen == text) { _lastCodeSent = text; return; }
        if (onScreen != _lastCodeSent && CodeBox.FocusState != FocusState.Unfocused)
        {
            // typed but not reported yet (this reload was queued behind the keys): keep it and report it
            _lastCodeSent = onScreen;
            Editor?.TextChanged(Block, RichText.Plain(onScreen), -1);
            return;
        }
        _codeLoading = true;
        try { CodeBox.Text = text; }
        finally { _codeLoading = false; }
        _lastCodeSent = text;
    }

    private void CodeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_codeLoading || Block is null) return;
        _lastCodeSent = CodeBox.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        Editor?.TextChanged(Block, RichText.Plain(_lastCodeSent), -1);
    }

    private void CodeBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Editor is not { IsReadOnly: false }) return;
        if (Block is null || Editor is not { } ed) return;
        var ctrl = Down(VirtualKey.Control);
        if (e.Key == VirtualKey.Tab && !Down(VirtualKey.Shift))
        {
            e.Handled = true;
            var pos = CodeBox.SelectionStart;
            CodeBox.Text = CodeBox.Text.Insert(pos, "    ");
            CodeBox.SelectionStart = pos + 4;
        }
        else if (ctrl && e.Key == VirtualKey.Z) { e.Handled = true; ed.Undo(); }
        else if (ctrl && e.Key == VirtualKey.Y) { e.Handled = true; ed.Redo(); }
        else if (e.Key == VirtualKey.Escape) { e.Handled = true; ed.Select(Block); _host?.FocusSelectionMode(); }
        else if (e.Key == VirtualKey.Back && CodeBox.Text.Length == 0) { e.Handled = true; ed.TurnInto(Block, BlockTypes.Paragraph); }
    }

    private void Language_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Block is not null && LanguageBox.SelectedItem is string lang && lang != Block.Language) Editor?.SetLanguage(Block, lang);
        UpdateRunAvailability(LanguageBox.SelectedItem as string);
    }


    // ------------------------------------------------------------------ markers and widgets

    private void Todo_Click(object sender, RoutedEventArgs e) { if (Block is not null) Editor?.ToggleChecked(Block); }
    /// <summary>A toggle opens with its children fading in and rising; it closes after they fade out (instant with animations off).</summary>
    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (Block is null) return;
        var block = Block;
        if (block.ShowChildren && block.HasChildren && Services.AnimationConfigService.IsEnabled)
        {
            Helpers.Motion.FadeOutThen(ChildrenList, 90, () => Editor?.ToggleOpen(block));
            return;
        }
        Editor?.ToggleOpen(block);
        if (block.ShowChildren) DispatcherQueue.TryEnqueue(() => Helpers.Motion.Enter(ChildrenList, 6));
    }

    private void CalloutFlyout_Opening(object sender, object e)
    {
        if (Editor is null) return;
        var picker = new EmojiPicker(Editor.Main);
        picker.Picked += (_, emoji) => { if (Block is not null) Editor?.SetCalloutIcon(Block, emoji); CalloutFlyout.Hide(); };
        CalloutPickerHost.Child = picker;
    }

    private void Link_Click(object sender, RoutedEventArgs e) { if (Block is not null) Editor?.OpenLinked(Block, newTab: Down(VirtualKey.Control)); }

    private void Root_PointerPressedLinks(object sender, PointerRoutedEventArgs e)
    {
        if (Block is not { IsLink: true } b || LinkButton is null || !e.GetCurrentPoint(LinkButton).Properties.IsMiddleButtonPressed) return;
        var p = e.GetCurrentPoint(LinkButton).Position;
        if (p.X < 0 || p.Y < 0 || p.X > LinkButton.ActualWidth || p.Y > LinkButton.ActualHeight) return;
        e.Handled = true;
        Editor?.OpenLinked(b, newTab: true);
    }

    // ------------------------------------------------------------------ page mentions in the text

    private Point? _pressAt;

    /// <summary>The page-link target under a point of the text editor (a mention or a skalda://page link), else null.</summary>
    private string? PageLinkAt(Point p)
    {
        if (TextEditor is null) return null;
        try
        {
            var pad = TextEditor.Padding;
            var border = TextEditor.BorderThickness;
            var range = TextEditor.Document.GetRangeFromPoint(new Point(p.X - pad.Left - border.Left, p.Y - pad.Top - border.Top), Microsoft.UI.Text.PointOptions.ClientCoordinates);
            if (range is null) return null;
            range.Expand(Microsoft.UI.Text.TextRangeUnit.Character);
            var link = range.Link;
            if (string.IsNullOrEmpty(link)) return null;
            link = link.Trim('"');
            if (link.StartsWith(RichTextBridge.MentionLinkPrefix, StringComparison.Ordinal)) return link[RichTextBridge.MentionLinkPrefix.Length..];
            return PageLinks.TryParse(link, out var id) ? id : null;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException) { return null; }
    }

    private void TextEditor_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(TextEditor);
        _pressAt = pt.Properties.IsLeftButtonPressed ? pt.Position : null;
        if (!pt.Properties.IsMiddleButtonPressed || PageLinkAt(pt.Position) is not { } target) return;
        e.Handled = true;
        Editor?.OpenPageLink(target, newTab: true);
    }

    /// <summary>A plain click (no drag, no selection) on a mention opens the page in this tab; with Ctrl in a new tab.</summary>
    private void TextEditor_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_pressAt is not { } down || Block is not { IsText: true }) return;
        _pressAt = null;
        var up = e.GetCurrentPoint(TextEditor).Position;
        if (Math.Abs(up.X - down.X) > 4 || Math.Abs(up.Y - down.Y) > 4) return; // a drag selects text
        if (TextEditor.Document.Selection.Length != 0 || PageLinkAt(up) is not { } target) return;
        var newTab = Down(VirtualKey.Control);
        DispatcherQueue.TryEnqueue(() => Editor?.OpenPageLink(target, newTab));
    }
    private async void Upload_Click(object sender, RoutedEventArgs e)
    {
        if (Block is not { } blk || Editor is not { } ed) return;
        try { await ed.UploadAsset(blk); }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("UploadAsset failed", ex); }
    }

    private async void File_Click(object sender, RoutedEventArgs e)
    {
        if (Block is not { } blk || Editor is not { } ed) return;
        try
        {
            if (blk.AssetPath is { } path) await Helpers.SafeOpen.OpenAsync(path);
            else await ed.UploadAsset(blk);
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("File action failed", ex); }
    }


    private void FieldChanging(Microsoft.UI.Xaml.Controls.TextBox input, TextBoxTextChangingEventArgs args)
    {
        if (input.FocusState == FocusState.Unfocused || input.IsReadOnly || Block is not { } block) return;
        var editor = block.Editor;
        var value = input.Text;
        if (input == BookmarkBox) block.EditingBookmark = true;
        Action save = input.Tag is TableCellViewModel cell ? () => editor.SetCell(cell, value)
            : input == EquationBox ? () => editor.SetExpression(block, value)
            : input == BookmarkBox ? () => editor.SetUrl(block, value)
            : () => editor.SetCaption(block, value);
        editor.Main.AutoSave.QueueInput(input, save);
    }

    private void FieldLostFocus(object sender, RoutedEventArgs args)
    {
        Editor?.Main.AutoSave.FlushNow("block field");
        if (ReferenceEquals(sender, BookmarkBox) && Block != null) Block.EditingBookmark = false;
    }

    private void BookmarkBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || Block is null) return;
        e.Handled = true;
        Editor?.Main.AutoSave.FlushNow("bookmark");
        Block.EditingBookmark = false;
    }

    private async void Bookmark_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Block is not null && Uri.TryCreate(Block.Url, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https"))
                await Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Warning("Launching bookmark failed", ex); }
    }

    private void Toc_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) Editor?.Focus(id, 0);
    }

    private void ReloadImage()
    {
        if (Block is { IsImage: true } && ImageView is not null)
            ImageView.Source = Block.AssetPath is { } p && File.Exists(p) ? new BitmapImage(new Uri(p)) : null;
        if (Block is { IsInk: true } && InkImageView is not null)
            InkImageView.Source = Block.AssetPath is { } ip && File.Exists(ip) ? new BitmapImage(new Uri(ip)) : null;
    }

    // ------------------------------------------------------------------ columns and tables (built in code)

    private bool _stacked;

    /// <summary>Narrow windows stack the columns of a column block vertically instead of squeezing them side by side.</summary>
    private void Main_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Skalda.ViewModels.MainViewModel.Metrics) || Editor is not { } ed) return;
        var stack = ed.Main.Metrics.StackColumns;
        if (stack == _stacked) return;
        _stacked = stack;
        RebuildColumns();
    }

    private void RebuildColumns()
    {
        if (Block is not { IsColumnList: true } || ColumnsGrid is null) return;
        var stack = Editor?.Main.Metrics.StackColumns == true;
        _stacked = stack;
        ColumnsGrid.Children.Clear();
        ColumnsGrid.ColumnDefinitions.Clear();
        ColumnsGrid.RowDefinitions.Clear();
        for (var i = 0; i < Block.Children.Count; i++)
        {
            var col = new BlockView { Block = Block.Children[i] };
            if (stack)
            {
                ColumnsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(col, i);
            }
            else
            {
                ColumnsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(col, i);
            }
            ColumnsGrid.Children.Add(col);
        }
    }

    private void RebuildTable()
    {
        if (Block is not { IsTable: true } || TableGrid is null) return;
        TableGrid.Children.Clear();
        TableGrid.RowDefinitions.Clear();
        TableGrid.ColumnDefinitions.Clear();
        for (var c = 0; c < Block.Columns; c++) TableGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        var dark = ThemeResolver.IsEffectiveDark(this);
        var divider = ThemeResolver.Brush("DividerStrokeColorDefaultBrush", dark);
        for (var r = 0; r < Block.Children.Count; r++)
        {
            TableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = Block.Children[r];
            foreach (var cell in row.Cells)
            {
                if (cell.Index >= Block.Columns) continue;
                var box = new Microsoft.UI.Xaml.Controls.TextBox
                {
                    Text = cell.Text, BorderThickness = new Thickness(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    TextWrapping = TextWrapping.Wrap, Padding = new Thickness(8, 6, 8, 6), Tag = cell,
                };
                box.SetBinding(Microsoft.UI.Xaml.Controls.TextBox.IsReadOnlyProperty, new Microsoft.UI.Xaml.Data.Binding
                {
                    Source = Block.Editor, Path = new PropertyPath(nameof(PageEditorViewModel.IsReadOnly)),
                    Mode = Microsoft.UI.Xaml.Data.BindingMode.OneWay
                });
                box.TextChanging += FieldChanging;
                box.LostFocus += FieldLostFocus;
                var border = new Border { BorderBrush = divider, BorderThickness = new Thickness(0, 0, 1, 1), Child = box };
                Grid.SetRow(border, r);
                Grid.SetColumn(border, cell.Index);
                TableGrid.Children.Add(border);
            }
        }
    }

    private void AddRow_Click(object sender, RoutedEventArgs e) { if (Block is not null) Editor?.AddTableRow(Block); }
    private void AddColumn_Click(object sender, RoutedEventArgs e) { if (Block is not null) Editor?.AddTableColumn(Block); }

    // ------------------------------------------------------------------ gutter, menu, drag & drop (strict cursor-bounds, zero timers)

    private bool _gutterShown;
    private bool _pointerInRow;
    private bool _gutterMenuOpen;
    private bool _gutterFocus;
    private bool _slashMenuTriggered;
    private bool _hovered;

    private bool IsInOwnRow(PointerRoutedEventArgs e)
    {
        if (Root.ActualWidth <= 0 || Root.ActualHeight <= 0) return false;
        var p = e.GetCurrentPoint(Root).Position;
        var rowBottom = Root.RowDefinitions.Count >= 2
            ? Root.RowDefinitions[0].ActualHeight + Root.RowDefinitions[1].ActualHeight
            : Root.ActualHeight;
        return p.X >= 0 && p.X < Root.ActualWidth && p.Y >= 0 && p.Y < rowBottom;
    }

    private void HandleRowPointer(PointerRoutedEventArgs e)
    {
        if (IsInOwnRow(e))
        {
            _pointerInRow = true;
            _host?.SetHoveredRow(this);
            UpdateRowHoverVisuals();
        }
        else
        {
            _pointerInRow = false;
            UpdateRowHoverVisuals();
        }
    }

    private void HandleRowExited(PointerRoutedEventArgs e)
    {
        if (IsInOwnRow(e)) return;
        _pointerInRow = false;
        UpdateRowHoverVisuals();
    }

    /// <summary>Called synchronously by <see cref="PageEditorView"/> when cursor moves to a different row or leaves the editor.</summary>
    internal void ForceClearHover()
    {
        _pointerInRow = false;
        UpdateRowHoverVisuals();
    }

    private void HookGutterFocus()
    {
        foreach (var btn in new FrameworkElement[] { PlusButton, Handle })
        {
            btn.GotFocus += (_, _) => { _gutterFocus = true; UpdateRowHoverVisuals(); };
            btn.LostFocus += (_, _) =>
            {
                _gutterFocus = PlusButton.FocusState != FocusState.Unfocused || Handle.FocusState != FocusState.Unfocused;
                UpdateRowHoverVisuals();
            };
        }
    }

    private bool ShouldKeepGutter() =>
        _pointerInRow
        || _gutterMenuOpen
        || _gutterFocus
        || PlusButton.IsPressed
        || Handle.IsPressed
        || (_slashMenuTriggered && Editor?.Slash.IsOpen == true);

    private void UpdateRowHoverVisuals()
    {
        var showGutter = ShouldKeepGutter();
        SetGutter(showGutter);
        SetHover(_pointerInRow && Block is { IsColumnList: false });
    }

    private void Slash_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InlinePickerViewModel.IsOpen)) return;
        if (Editor?.Slash.IsOpen != true)
        {
            _slashMenuTriggered = false;
            UpdateRowHoverVisuals();
        }
    }

    /// <summary>Zero-timer SkaldaMotion gutter reveal/hide strictly bound to the single active row under cursor or open menu.</summary>
    private void SetGutter(bool show)
    {
        if (_gutterShown == show) return;
        _gutterShown = show;
        // Interactive controls must never shift via composition-only Translation so XAML hit-test bounds stay 1:1 with pixels.
        Helpers.Motion.HoverReveal(Gutter, show, System.Numerics.Vector2.Zero, keepHitTestableWhenHidden: true);
    }

    /// <summary>For the UI tests: whether the + / drag handles are shown.</summary>
    internal bool IsGutterShown => _gutterShown;

    private void HookTextPointer(UIElement? target)
    {
        if (target is null) return;
        var onEnterOrMove = new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => HandleRowPointer(e));
        target.AddHandler(PointerEnteredEvent, onEnterOrMove, handledEventsToo: true);
        target.AddHandler(PointerMovedEvent, onEnterOrMove, handledEventsToo: true);
        target.AddHandler(PointerExitedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => HandleRowExited(e)), handledEventsToo: true);
    }

    /// <summary>Smooth zero-timer row background highlight (decorative only, never hit-testable).</summary>
    private void SetHover(bool on)
    {
        if (_hovered == on) return;
        _hovered = on;
        Helpers.Motion.HoverReveal(HoverPlate, on, System.Numerics.Vector2.Zero, enterMs: 130, exitMs: 110, isInteractive: false);
    }

    /// <summary>For the UI tests: whether this block's row is lit.</summary>
    internal bool IsHoverLit => _hovered;

    private void Plus_Click(object sender, RoutedEventArgs e)
    {
        if (Block is null || Editor is null || Editor.IsReadOnly) return;
        _slashMenuTriggered = true;
        _host?.SetHoveredRow(this);
        UpdateRowHoverVisuals();
        Editor.InsertBelowWithMenu(Block);
    }

    private void Handle_Click(object sender, RoutedEventArgs e)
    {
        if (Editor is not { IsReadOnly: false }) return;
        if (Block is null || Editor is null) return;
        if (Down(VirtualKey.Shift)) { Editor.Select(Block, extend: true); _host?.FocusSelectionMode(); return; }
        _gutterMenuOpen = true;
        _host?.SetHoveredRow(this);
        UpdateRowHoverVisuals();
        BlockMenu.ShowAt(Handle);
    }

    private void BlockMenu_Opening(object sender, object e)
    {
        _gutterMenuOpen = true;
        UpdateRowHoverVisuals();
        BlockMenu.Items.Clear();
        if (Editor is not { IsReadOnly: false }) return;
        if (Block is null || Editor is not { } ed) return;
        var b = Block;
        MenuFlyoutItem Item(string text, string glyph, Action action)
        {
            var i = new MenuFlyoutItem { Text = text, Icon = Skalda.UI.WinUI.Helpers.Icons.FromGlyph(glyph) };
            i.Click += (_, _) => action();
            return i;
        }
        BlockMenu.Items.Add(Item(L.T("common.delete"), "", () => ed.Delete(b)));
        BlockMenu.Items.Add(Item(L.T("block.duplicate"), "", () => ed.Duplicate(b)));
        BlockMenu.Items.Add(Item(L.T("cmt.addToBlock"), "", () => ShowComments(Handle, null, null)));
        if (b.IsText) BlockMenu.Items.Add(Item(L.T("cmt.addToSelection"), "", CommentOnSelection));
        if (b.IsText)
        {
            var turn = new MenuFlyoutSubItem { Text = L.T("block.turnInto"), Icon = Skalda.UI.WinUI.Helpers.Icons.FromGlyph("") };
            foreach (var k in BlockCatalog.TurnInto)
            {
                var item = new MenuFlyoutItem { Text = k.Label };
                item.Click += (_, _) => ed.TurnInto(b, k.Id);
                turn.Items.Add(item);
            }
            BlockMenu.Items.Add(turn);
        }
        var color = new MenuFlyoutSubItem { Text = L.T("block.color"), Icon = Skalda.UI.WinUI.Helpers.Icons.FromGlyph("") };
        foreach (var c in BlockCatalog.Colors)
        {
            foreach (var variant in c == "default" ? [c] : new[] { c, c + "_background" })
            {
                var item = new MenuFlyoutItem { Text = ColorLabel(variant), Background = Bind.BlockBackground(variant, false) };
                if (Bind.BlockForeground(variant) is { } fg) item.Foreground = fg;
                item.Click += (_, _) => ed.SetColor(b, variant);
                color.Items.Add(item);
            }
        }
        BlockMenu.Items.Add(color);
        BlockMenu.Items.Add(new MenuFlyoutSeparator());
        BlockMenu.Items.Add(Item(L.T("block.moveUp"), "", () => ed.MoveBlock(b, -1, 0)));
        BlockMenu.Items.Add(Item(L.T("block.moveDown"), "", () => ed.MoveBlock(b, 1, 0)));
    }

    private void BlockMenu_Closed(object sender, object e)
    {
        _gutterMenuOpen = false;
        UpdateRowHoverVisuals();
    }

    private static string ColorLabel(string variant) =>
        variant.EndsWith("_background", StringComparison.Ordinal)
            ? L.T("color.background", L.T("color." + variant[..^"_background".Length]))
            : L.T("color." + variant);

    private void Handle_DragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if (Block is null || Editor is not { IsReadOnly: false }) { args.Cancel = true; return; }
        args.Data.SetText(DragPrefix + Block.Id);
        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private Placement PlacementFor(DragEventArgs e) =>
        e.GetPosition(Root).Y < Root.ActualHeight / 2 ? Placement.Before : Placement.After;

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (Editor is not { IsReadOnly: false }) return;
        if (e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = e.DataView.Contains(StandardDataFormats.StorageItems) ? DataPackageOperation.Copy : DataPackageOperation.Move;
            DropLine.VerticalAlignment = PlacementFor(e) == Placement.Before ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            DropLine.Visibility = Visibility.Visible;
            e.Handled = true;
        }
    }

    private void Root_DragLeave(object sender, DragEventArgs e) => DropLine.Visibility = Visibility.Collapsed;

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (Editor is not { IsReadOnly: false }) return;
        DropLine.Visibility = Visibility.Collapsed;
        if (Block is not { } blk || Editor is not { } ed) return;
        var placement = PlacementFor(e);
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                if (!IsLoaded) return;
                ed.DropFiles(blk, items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList());
                return;
            }
            if (!e.DataView.Contains(StandardDataFormats.Text)) return;
            var text = await e.DataView.GetTextAsync();
            if (IsLoaded && text.StartsWith(DragPrefix, StringComparison.Ordinal))
                ed.MoveBlocks(text[DragPrefix.Length..], blk.Id, placement);
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Block drop failed", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }
}
