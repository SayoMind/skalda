using System.ComponentModel;
using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.ViewModels.BlockEditor;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI.Core;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Hosts the block tree of a page: flush timer (typing → one undo step per pause), focus requests, the
/// slash/mention popup, block-selection keys and file drops.
/// </summary>
public sealed partial class PageEditorView : UserControl
{
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(
        nameof(Editor), typeof(PageEditorViewModel), typeof(PageEditorView), new PropertyMetadata(null, (d, e) => ((PageEditorView)d).OnEditorChanged(e.OldValue as PageEditorViewModel)));

    // several views can show the same block for a moment (ItemsRepeater re-creates elements); focus goes to a loaded one
    private readonly Dictionary<string, List<BlockView>> _views = new(StringComparer.Ordinal);
    private BlockView? _active;
    private BlockView? _hoveredRow;
    private BlockFocusRequest? _pendingFocus;
    private DispatcherQueueTimer? _liveFlushTimer;

    private void StopLiveTimer()
    {
        if (_liveFlushTimer is not { } timer) return;
        timer.Stop();
        timer.Tick -= LiveTick;
        _liveFlushTimer = null;
    }

    private void LiveTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        if (Editor is { HasPending: true } current)
            current.Main.AutoSave.FlushNow("editor-live-debounce");
    }

    public PageEditorView()
    {
        InitializeComponent();
        Unloaded += (_, _) => StopLiveTimer();
        BlocksList.ItemTemplate = new BlockElementFactory();
        // Enforce instant single-row hover: leaving editor area clears hovered handles immediately without timers
        Root.AddHandler(PointerExitedEvent, new PointerEventHandler((_, e) =>
        {
            if (ActualWidth <= 0 || ActualHeight <= 0) return;
            var pt = e.GetCurrentPoint(Root).Position;
            if (pt.X < 0 || pt.Y < 0 || pt.X >= ActualWidth || pt.Y >= ActualHeight) SetHoveredRow(null);
        }), handledEventsToo: true);
        Root.AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) => SetHoveredRow(null)), handledEventsToo: true);
        // typing is written by AutoSaveCoordinator + short live debounce timer in Editor_PendingChanged
        Unloaded += (_, _) => { SetHoveredRow(null); Editor?.FlushPending(); };
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

    /// <summary>Maintains strictly one hovered block row at a time with zero delay timers.</summary>
    internal void SetHoveredRow(BlockView? row)
    {
        if (ReferenceEquals(_hoveredRow, row)) return;
        var previous = _hoveredRow;
        _hoveredRow = row;
        previous?.ForceClearHover();
    }

    internal void RefreshTheme(Skalda.Core.Theming.PagePalette? palette = null)
    {
        var dark = Helpers.ThemeResolver.IsEffectiveDark(this);
        Foreground = palette is not null
            ? Helpers.ThemeResolver.ToBrush(palette.Text)
            : Helpers.ThemeResolver.Brush("TextFillColorPrimaryBrush", dark);
        foreach (var list in _views.Values)
            foreach (var v in list)
                v.RefreshTheme(palette);
    }

    public PageEditorViewModel? Editor
    {
        get => (PageEditorViewModel?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    private void OnEditorChanged(PageEditorViewModel? old)
    {
        _liveFlushTimer?.Stop();
        if (old is not null)
        {
            old.FocusRequested -= Editor_FocusRequested;
            old.PendingChanged -= Editor_PendingChanged;
            old.Slash.PropertyChanged -= Picker_PropertyChanged;
            old.Mention.PropertyChanged -= Picker_PropertyChanged;
        }
        Bindings.Update();
        if (Editor is null) return;
        Editor.FocusRequested += Editor_FocusRequested;
        Editor.PendingChanged += Editor_PendingChanged;
        Editor.Slash.PropertyChanged += Picker_PropertyChanged;
        Editor.Mention.PropertyChanged += Picker_PropertyChanged;
    }

    // ------------------------------------------------------------------ block view registry and focus

    internal void Register(BlockView view)
    {
        if (view.Block is null) return;
        if (!_views.TryGetValue(view.Block.Id, out var list)) _views[view.Block.Id] = list = [];
        if (!list.Contains(view)) list.Add(view);
        if (_pendingFocus is { } f && f.BlockId == view.Block.Id)
        {
            Helpers.Motion.ContentSwitch(view);
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ApplyFocus(f));
        }
        if (Editor is { Slash.IsOpen: true } && Editor.Slash.Block?.Id == view.Block.Id)
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => UpdatePickerPosition(view));
    }

    internal void Unregister(BlockView view)
    {
        foreach (var (id, list) in _views)
            if (list.Remove(view) && list.Count == 0) _views.Remove(id);
    }

    internal void SetActive(BlockView view) => _active = view;

    /// <summary>Drops a pending caret request for the block (its text moved on since the request was made).</summary>
    internal void CancelFocus(string blockId)
    {
        if (_pendingFocus?.BlockId == blockId) _pendingFocus = null;
        _cancelledFocus = blockId;
    }

    private string? _cancelledFocus;

    internal void ClearCancelledFocus() => _cancelledFocus = null;

    /// <summary>Applies a waiting caret request for this block now (right after its text was reloaded).</summary>
    internal void ApplyPendingFocusFor(string blockId)
    {
        if (_pendingFocus is { } f && f.BlockId == blockId) ApplyFocus(f);
    }

    private void Editor_PendingChanged(object? sender, EventArgs e)
    {
        if (Editor is not { HasPending: true } ed) return;
        if (_liveFlushTimer is null && DispatcherQueue is not null)
        {
            _liveFlushTimer = DispatcherQueue.CreateTimer();
            _liveFlushTimer.IsRepeating = false;
            _liveFlushTimer.Tick += LiveTick;
        }
        if (_liveFlushTimer is null) return;
        // Shorter debounce (250 ms) while collaborating over P2P so live text syncs immediately without LostFocus
        var isLiveP2P = ed.Main.P2P.Coordinator.IsSectionSharedOrRemote(ed.PageId, out _);
        _liveFlushTimer.Interval = TimeSpan.FromMilliseconds(isLiveP2P ? 250 : 350);
        _liveFlushTimer.Stop();
        _liveFlushTimer.Start();
    }

    private void Editor_FocusRequested(object? sender, BlockFocusRequest request)
    {
        if (_cancelledFocus == request.BlockId) { _cancelledFocus = null; return; }
        _pendingFocus = request;
        // Arrange a newly appended paragraph before asking the repeater for an element.
        // Bringing an unarranged element into view scrolls to the origin and recycles the target.
        UpdateLayout();
        Realize(request.BlockId);
        ApplyFocus(request);
        if (ReferenceEquals(_pendingFocus, request))
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ApplyFocus(request));
    }

    private void ApplyFocus(BlockFocusRequest request)
    {
        if (!ReferenceEquals(_pendingFocus, request)) return;
        var view = (_views.TryGetValue(request.BlockId, out var list)
            ? list.LastOrDefault(v => v.Block?.Id == request.BlockId && v.XamlRoot is not null)
            : null) ?? FindInTree(Root, request.BlockId); // a just-created view is in the tree before it registers
        if (view is null) return; // not created yet; Register() applies the pending request when it loads
        if (view.IsReloadPending) return; // the reload applies the request itself afterwards
        if (_active?.IsReportingText == true)
        {
            // e.g. "```" turned a text block into code while its editor was reporting the edit: move focus right after
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.High, () => ApplyFocus(request));
            return;
        }
        _pendingFocus = null;
        view.FocusAt(request.Caret);
        // otherwise the view is not created yet; Register() applies the pending request when it loads
    }

    /// <summary>
    /// Makes sure the top-level block holding <paramref name="blockId"/> has a view (blocks far from the viewport
    /// are virtualized away) and scrolls it into view, so a caret can be placed in it.
    /// </summary>
    internal BlockView? FindBlock(string blockId)
    {
        Realize(blockId);
        return FindInTree(BlocksList, blockId);
    }

    private void Realize(string blockId)
    {
        if (Editor is null) return;
        var top = Editor.Find(blockId);
        while (top?.Parent is not null) top = top.Parent;
        var index = top is null ? -1 : Editor.Blocks.IndexOf(top);
        if (index < 0 || BlocksList.TryGetElement(index) is not null) return;
        var target = BlocksList.GetOrCreateElement(index);
        UpdateLayout();
        target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    private static BlockView? FindInTree(DependencyObject node, string blockId)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i);
            if (child is BlockView bv && bv.Block?.Id == blockId) return bv;
            if (FindInTree(child, blockId) is { } found) return found;
        }
        return null;
    }

    private void ClickBelow_Tapped(object sender, TappedRoutedEventArgs e) => Editor?.FocusEnd();

    // ------------------------------------------------------------------ picker popup

    private void Picker_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Editor is null || sender is not InlinePickerViewModel picker) return;
        switch (e.PropertyName)
        {
            case nameof(InlinePickerViewModel.IsOpen):
                if (picker.IsOpen)
                {
                    var effTheme = Helpers.ThemeResolver.EffectiveElementTheme;
                    PickerBorder.RequestedTheme = effTheme;
                    PickerBorder.Background = Helpers.ThemeResolver.Brush("SkaldaPopupBackground", effTheme == ElementTheme.Dark);
                    PickerList.ItemsSource = picker.Items;
                    PickerList.SelectedIndex = picker.SelectedIndex;
                    var anchorView = picker.Block is { } pb ? (FindBlock(pb.Id) ?? _active) : _active;
                    if (anchorView is not null) UpdatePickerPosition(anchorView);
                    var wasOpen = PickerPopup.IsOpen;
                    PickerPopup.IsOpen = true;
                    if (!wasOpen && PickerPopup.Child is FrameworkElement menu) Helpers.Motion.Pop(menu);
                    if (anchorView is not null)
                        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => UpdatePickerPosition(anchorView));
                }
                else if (!Editor.Slash.IsOpen && !Editor.Mention.IsOpen)
                {
                    PickerPopup.IsOpen = false;
                }
                break;
            case nameof(InlinePickerViewModel.SelectedIndex):
                PickerList.SelectedIndex = picker.SelectedIndex;
                if (picker.SelectedIndex >= 0 && picker.SelectedIndex < picker.Items.Count) PickerList.ScrollIntoView(picker.Items[picker.SelectedIndex]);
                break;
        }
    }

    internal void UpdatePickerPosition(BlockView view)
    {
        if (!PickerPopup.IsOpen && Editor is not { Slash.IsOpen: true } and not { Mention.IsOpen: true }) return;
        var p = view.CaretPosition(Root);
        var popupW = PickerBorder.ActualWidth > 0 ? PickerBorder.ActualWidth : 340.0;
        var estimatedItemsH = PickerList.Items.Count > 0 ? Math.Min(ConceptATokens.PickerMaxHeight, Math.Max(64.0, PickerList.Items.Count * ConceptATokens.PickerRowHeight + 10)) : 260.0;
        var popupH = PickerBorder.ActualHeight > 0 ? PickerBorder.ActualHeight : estimatedItemsH;

        if (Root.XamlRoot is { Content: UIElement windowRoot } xamlRoot && xamlRoot.Size.Width > 0 && xamlRoot.Size.Height > 0)
        {
            try
            {
                var toWindow = Root.TransformToVisual(windowRoot);
                var caretInWin = toWindow.TransformPoint(p);
                var rootOriginInWin = toWindow.TransformPoint(new Windows.Foundation.Point(0, 0));
                var placement = ComputePopupPlacement(caretInWin.X, caretInWin.Y, popupW, popupH, xamlRoot.Size.Width, xamlRoot.Size.Height);
                PickerBorder.MaxHeight = placement.MaxHeight;
                PickerPopup.HorizontalOffset = placement.WinX - rootOriginInWin.X;
                PickerPopup.VerticalOffset = placement.WinY - rootOriginInWin.Y;
                return;
            }
            catch (ArgumentException) { }
        }

        var maxX = Root.ActualWidth > popupW + 8 ? Root.ActualWidth - popupW - 8 : 0;
        PickerPopup.HorizontalOffset = Math.Clamp(p.X, 0, Math.Max(0, maxX));
        PickerPopup.VerticalOffset = p.Y;
    }

    internal readonly record struct PopupPlacement(double WinX, double WinY, double MaxHeight, bool FlippedAbove);

    internal static PopupPlacement ComputePopupPlacement(
        double caretWinX,
        double caretWinY,
        double popupWidth,
        double popupHeight,
        double viewportWidth,
        double viewportHeight,
        double lineHeight = 28.0,
        double margin = 12.0,
        double defaultMaxHeight = ConceptATokens.PickerMaxHeight)
    {
        var clampedX = Math.Clamp(caretWinX, margin, Math.Max(margin, viewportWidth - margin - popupWidth));
        var spaceBelow = Math.Max(0, viewportHeight - margin - caretWinY);
        var spaceAbove = Math.Max(0, caretWinY - lineHeight - margin);
        var desiredH = Math.Min(Math.Max(64.0, popupHeight), defaultMaxHeight);

        if (spaceBelow >= desiredH)
        {
            var maxH = Math.Min(defaultMaxHeight, Math.Max(120.0, spaceBelow));
            return new PopupPlacement(clampedX, Math.Clamp(caretWinY, margin, Math.Max(margin, viewportHeight - margin - desiredH)), maxH, FlippedAbove: false);
        }

        if (spaceAbove >= desiredH || spaceAbove > spaceBelow)
        {
            var maxH = Math.Min(defaultMaxHeight, Math.Max(120.0, spaceAbove));
            var effH = Math.Min(desiredH, maxH);
            var yAbove = Math.Clamp(caretWinY - lineHeight - effH, margin, Math.Max(margin, viewportHeight - margin - effH));
            return new PopupPlacement(clampedX, yAbove, maxH, FlippedAbove: true);
        }

        var belowMaxH = Math.Min(defaultMaxHeight, Math.Max(120.0, spaceBelow));
        var belowEffH = Math.Min(desiredH, belowMaxH);
        var yBelow = Math.Clamp(caretWinY, margin, Math.Max(margin, viewportHeight - margin - belowEffH));
        return new PopupPlacement(clampedX, yBelow, belowMaxH, FlippedAbove: false);
    }

    private void PickerBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!PickerPopup.IsOpen || Editor is null) return;
        var activePicker = Editor.Slash.IsOpen ? Editor.Slash : (Editor.Mention.IsOpen ? Editor.Mention : null);
        var anchorView = activePicker?.Block is { } pb ? (FindBlock(pb.Id) ?? _active) : _active;
        if (anchorView is not null) UpdatePickerPosition(anchorView);
    }

    private void PickerList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PickerItem item) Editor?.AcceptPicker(item);
    }

    private void PickerPopup_Closed(object? sender, object e) => DismissPickerIfOpen();

    internal void DismissPickerIfOpen()
    {
        if (PickerPopup.IsOpen) PickerPopup.IsOpen = false;
        Editor?.DismissPickers();
    }

    internal void DismissPickerIfPointerOutside(PointerRoutedEventArgs e)
    {
        if (!PickerPopup.IsOpen) return;
        if (PickerPopup.Child is FrameworkElement panel && panel.ActualWidth > 0 && panel.ActualHeight > 0 && panel.XamlRoot is not null)
        {
            try
            {
                var p = e.GetCurrentPoint(panel).Position;
                if (p.X >= 0 && p.Y >= 0 && p.X <= panel.ActualWidth && p.Y <= panel.ActualHeight)
                    return;
            }
            catch (ArgumentException) { }
        }
        DismissPickerIfOpen();
    }

    // ------------------------------------------------------------------ block selection mode

    internal void FocusSelectionMode() => SelectionSink.Focus(FocusState.Programmatic);

    private static bool Down(VirtualKey k) => InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(CoreVirtualKeyStates.Down);

    private void SelectionSink_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Editor is not { } ed || ed.SelectedIds.Count == 0) return;
        var ctrl = Down(VirtualKey.Control);
        var shift = Down(VirtualKey.Shift);
        var first = ed.FlatVisible().FirstOrDefault(b => ed.SelectedIds.Contains(b.Id));
        if (first is null) return;
        e.Handled = true;
        switch (e.Key)
        {
            case VirtualKey.Up when shift: ed.ExtendSelection(-1); break;
            case VirtualKey.Down when shift: ed.ExtendSelection(1); break;
            case VirtualKey.Up:
            case VirtualKey.Down:
            {
                var flat = ed.FlatVisible();
                var idx = flat.IndexOf(first) + (e.Key == VirtualKey.Up ? -1 : 1);
                if (idx >= 0 && idx < flat.Count) ed.Select(flat[idx]);
                break;
            }
            case VirtualKey.Delete:
            case VirtualKey.Back: ed.Delete(first); break;
            case VirtualKey.Enter: ed.ClearSelection(); ed.Focus(first.Id, -1); break;
            case VirtualKey.Escape: ed.ClearSelection(); break;
            case VirtualKey.Tab: if (shift) ed.Outdent(first, 0); else ed.Indent(first, 0); break;
            case VirtualKey.D when ctrl: ed.Duplicate(first); break;
            case VirtualKey.C when ctrl: SetClipboard(ed.CopySelection()); break;
            case VirtualKey.X when ctrl: SetClipboard(ed.CutSelection()); break;
            case VirtualKey.A when ctrl: ed.SelectAll(); break;
            case VirtualKey.Z when ctrl && !shift: ed.Undo(); break;
            case VirtualKey.Y when ctrl: ed.Redo(); break;
            default: e.Handled = false; break;
        }
    }

    private static void SetClipboard(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);
    }

    // ------------------------------------------------------------------ prompts / clipboard helpers for blocks

    internal async Task<string?> PromptLinkAsync()
    {
        if (XamlRoot is null) return null;
        var theme = Helpers.ThemeResolver.IsEffectiveDark(this) ? ElementTheme.Dark : ElementTheme.Light;
        var box = new Microsoft.UI.Xaml.Controls.TextBox { PlaceholderText = "https://…" };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = theme,
            Title = L.T("link.title"),
            Content = box,
            PrimaryButtonText = L.T("common.apply"),
            SecondaryButtonText = L.T("link.remove"),
            CloseButtonText = L.T("common.cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await Services.DialogService.ShowExclusiveAsync(dialog);
        return result switch
        {
            ContentDialogResult.Primary => box.Text.Trim(),
            ContentDialogResult.Secondary => "",
            _ => null,
        };
    }

    /// <summary>Saves a bitmap from the clipboard to a temp PNG (then imported as an image block).</summary>
    internal async Task<string?> SaveClipboardBitmapAsync(DataPackageView content)
    {
        try
        {
            var reference = await content.GetBitmapAsync();
            using var stream = await reference.OpenReadAsync();
            var path = Path.Combine(Path.GetTempPath(), $"skalda-paste-{Guid.NewGuid():N}.png");
            using (var file = File.Create(path))
            using (var input = stream.AsStreamForRead())
                await input.CopyToAsync(file);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ dropping files below the content

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (Editor is { IsReadOnly: true }) { e.Handled = true; e.AcceptedOperation = DataPackageOperation.None; return; }
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.Handled = true; // the window's own Markdown drop target must not take it a second time
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (Editor is not { } ed || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        if (ed.IsReadOnly) return;
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (!IsLoaded) return;
            ed.DropFiles(null, items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList());
        }
        catch (Exception ex)
        {
            Skalda.Core.Diagnostics.Log.Warning("Editor file drop failed", ex);
        }
        finally
        {
            deferral.Complete();
        }
    }
}

/// <summary>
/// Creates a fresh <see cref="BlockView"/> per block and never reuses one for another block: a block view keeps
/// per-block editing state (text not reported yet, pending caret), which must not leak into a different block.
/// </summary>
internal sealed partial class BlockElementFactory : IElementFactory
{
    public UIElement GetElement(ElementFactoryGetArgs args) => new BlockView { Block = (Skalda.ViewModels.BlockEditor.BlockViewModel)args.Data };

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        if (args.Element is BlockView bv) bv.Block = null;
        if (args.Parent is Panel panel) panel.Children.Remove(args.Element);
    }
}