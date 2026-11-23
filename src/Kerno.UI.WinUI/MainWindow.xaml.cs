using System.ComponentModel;
using Kerno.UI.WinUI.Services;
using Kerno.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI;

namespace Kerno.UI.WinUI;

/// <summary>The shell window. All logic lives in <see cref="MainViewModel"/>; this class wires input and visuals.</summary>
public sealed partial class MainWindow : Window
{
    private const string DragFormatPrefix = "kerno-page:";
    private bool _resizing;
    private double _resizeStartX, _resizeStartWidth;
    private bool _syncingTabs;

    internal MainWindow(MainViewModel viewModel, DialogService dialogs)
    {
        ViewModel = viewModel;
        InitializeComponent();
        dialogs.Attach(this);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleDragArea);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Kerno.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 820));

        // Ctrl+\ toggles the sidebar. VK_OEM_5 (220) has no VirtualKey name and KeyboardAccelerator does not
        // match it reliably, so it is handled as a raw key press (even if a child already handled it).
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), handledEventsToo: true);

        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        ViewModel.Search.PropertyChanged += Search_PropertyChanged;
        RootGrid.ActualThemeChanged += (_, _) => UpdateCaptionButtons();
        ApplyTheme();
        SyncSelectedTab();
        Closed += (_, _) => ViewModel.Dispose();
    }

    public MainViewModel ViewModel { get; }

    // ------------------------------------------------------------------ theme

    private void ApplyTheme()
    {
        RootGrid.RequestedTheme = ViewModel.Theme switch
        {
            AppSettings.ThemeLight => ElementTheme.Light,
            AppSettings.ThemeDark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        UpdateCaptionButtons();
    }

    private void UpdateCaptionButtons()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        tb.ButtonHoverBackgroundColor = dark ? Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x20, 0, 0, 0);
        tb.ButtonHoverForegroundColor = tb.ButtonForegroundColor;
    }

    private void SettingsMenu_Opening(object sender, object e)
    {
        ThemeSystemItem.IsChecked = ViewModel.Theme == AppSettings.ThemeSystem;
        ThemeLightItem.IsChecked = ViewModel.Theme == AppSettings.ThemeLight;
        ThemeDarkItem.IsChecked = ViewModel.Theme == AppSettings.ThemeDark;
        RecentVaultsMenu.Items.Clear();
        foreach (var path in ViewModel.RecentVaults)
        {
            var item = new MenuFlyoutItem { Text = path, Command = ViewModel.SwitchVaultCommand, CommandParameter = path };
            if (string.Equals(path, ViewModel.VaultPath, StringComparison.OrdinalIgnoreCase)) item.Icon = new FontIcon { Glyph = "" };
            RecentVaultsMenu.Items.Add(item);
        }
        RecentVaultsMenu.IsEnabled = RecentVaultsMenu.Items.Count > 0;
    }

    // ------------------------------------------------------------------ view model sync

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SelectedTab): SyncSelectedTab(); break;
            case nameof(MainViewModel.Theme): ApplyTheme(); break;
        }
    }

    private void SyncSelectedTab()
    {
        _syncingTabs = true;
        try { PageTabs.SelectedItem = ViewModel.SelectedTab; }
        finally { _syncingTabs = false; }
    }

    private void PageTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTabs) return;
        if (PageTabs.SelectedItem is PageTabViewModel tab) ViewModel.SelectedTab = tab;
    }

    private void PageTabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) =>
        ViewModel.CloseTab(args.Item as PageTabViewModel);

    private void PageTabs_AddTabButtonClick(TabView sender, object args) => ViewModel.NewPageCommand.Execute(null);

    private void Search_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchViewModel.IsOpen) && ViewModel.Search.IsOpen)
            DispatcherQueue.TryEnqueue(() => SearchBox.Focus(FocusState.Programmatic));
        if (e.PropertyName == nameof(SearchViewModel.SelectedIndex) && ViewModel.Search.SelectedIndex >= 0)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ViewModel.Search.SelectedIndex < SearchResults.Items.Count)
                    SearchResults.ScrollIntoView(SearchResults.Items[ViewModel.Search.SelectedIndex]);
            });
    }

    private void ErrorBar_CloseButtonClick(InfoBar sender, object args) => ViewModel.DismissErrorCommand.Execute(null);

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
            e.DragUIOverride.Caption = pos switch { DropPosition.Before => "Move above", DropPosition.After => "Move below", _ => "Move inside" };
            item.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            item.BorderThickness = pos switch { DropPosition.Before => new Thickness(0, 2, 0, 0), DropPosition.After => new Thickness(0, 0, 0, 2), _ => new Thickness(2) };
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
        e.Handled = true;
        var text = await e.DataView.GetTextAsync();
        if (!text.StartsWith(DragFormatPrefix, StringComparison.Ordinal)) return;
        ViewModel.Sidebar.Move(text[DragFormatPrefix.Length..], target.Id, PositionFor(item, e));
    }

    private void Splitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _resizing = true;
        _resizeStartX = e.GetCurrentPoint(RootGrid).Position.X;
        _resizeStartWidth = ViewModel.SidebarWidth;
        Splitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Splitter_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_resizing) return;
        ViewModel.SidebarWidth = _resizeStartWidth + e.GetCurrentPoint(RootGrid).Position.X - _resizeStartX;
    }

    private void Splitter_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _resizing = false;
        Splitter.ReleasePointerCapture(e.Pointer);
        ViewModel.SaveSettings();
    }

    private void Splitter_PointerCaptureLost(object sender, PointerRoutedEventArgs e) => _resizing = false;

    // ------------------------------------------------------------------ overlays

    private void Search_Click(object sender, RoutedEventArgs e) => ViewModel.Search.Open();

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
        ViewModel.Search.Close();
        ViewModel.Trash.IsOpen = false;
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
    private void Accel_CloseTab(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.CloseTab(null); e.Handled = true; }
    private void Accel_NextTab(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.SelectTabByOffset(1); e.Handled = true; }
    private void Accel_PrevTab(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.SelectTabByOffset(-1); e.Handled = true; }
    private void Accel_ToggleSidebar(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { ViewModel.ToggleSidebarCommand.Execute(null); e.Handled = true; }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if ((int)e.Key != 220) return;
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!ctrl) return;
        ViewModel.ToggleSidebarCommand.Execute(null);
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
        if (!ViewModel.Search.IsOpen && !ViewModel.Trash.IsOpen) return;
        ViewModel.Search.Close();
        ViewModel.Trash.IsOpen = false;
        e.Handled = true;
    }
}
