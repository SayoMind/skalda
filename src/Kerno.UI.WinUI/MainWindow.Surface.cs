using System.ComponentModel;
using System.Numerics;
using Kerno.Core.Theming;
using Kerno.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.UI;

namespace Kerno.UI.WinUI;

/// <summary>
/// The floating work area (a raised sheet with Windows 11 corners, a soft shadow and a thin stroke) and the colours of the
/// page tabs (each tab shows its page's colour; the active one joins the sheet seamlessly).
/// </summary>
public sealed partial class MainWindow
{
    public const double WorkAreaRadius = 8;
    private ContentPresenter? _sheet;
    private readonly ThemeShadow _workAreaShadow = new();

    /// <summary>
    /// The content area of the tab view becomes the raised sheet: 8 DIP corners like the window, a 1 DIP card stroke,
    /// a ThemeShadow cast on the chrome behind it (translation Z 24) and a rounded composition clip for the page inside.
    /// </summary>
    private void SetUpWorkAreaSheet()
    {
        if (_sheet is not null) return;
        _sheet = Descendants(PageTabs).OfType<ContentPresenter>().FirstOrDefault(c => c.Name == "TabContentPresenter");
        if (_sheet is null) return;
        _sheet.CornerRadius = new CornerRadius(WorkAreaRadius);
        _sheet.BorderThickness = new Thickness(1);
        _sheet.BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
        _sheet.Background = (Brush)Application.Current.Resources["KernoPageBackground"];
        _workAreaShadow.Receivers.Clear();
        _workAreaShadow.Receivers.Add(ShadowReceiver);
        _sheet.Shadow = _workAreaShadow;
        _sheet.Translation = new Vector3(0, 0, 24);
        _sheet.SizeChanged += (_, e) => ClipSheet(e.NewSize);
        ClipSheet(new Windows.Foundation.Size(_sheet.ActualWidth, _sheet.ActualHeight));
    }

    /// <summary>The page inside follows the rounded corners (a geometric clip on the composition visual).</summary>
    private void ClipSheet(Windows.Foundation.Size size)
    {
        if (_sheet is null || size.Width <= 0 || size.Height <= 0) return;
        try
        {
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_sheet);
            var c = visual.Compositor;
            var geometry = c.CreateRoundedRectangleGeometry();
            geometry.Size = new Vector2((float)size.Width, (float)size.Height);
            geometry.CornerRadius = new Vector2((float)WorkAreaRadius, (float)WorkAreaRadius);
            visual.Clip = c.CreateGeometricClip(geometry);
        }
        catch (Exception ex) { Kerno.Core.Diagnostics.Log.Info($"Rounded clip not available: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ tab colours

    private readonly Dictionary<TabViewItem, PageTabViewModel> _tabItems = [];

    /// <summary>Hooks a tab item: its page colour is shown when it is inactive and keeps the selected state's fill in step.</summary>
    private void HookTabColour(TabViewItem item)
    {
        if (item.DataContext is not PageTabViewModel tab || _tabItems.ContainsKey(item)) return;
        _tabItems[item] = tab;
        PropertyChangedEventHandler onChange = (_, e) =>
        {
            if (e.PropertyName is nameof(PageTabViewModel.Palette) or nameof(PageTabViewModel.Background)) ApplyTabColour(item, tab);
        };
        tab.PropertyChanged += onChange;
        item.Unloaded += (_, _) => { tab.PropertyChanged -= onChange; _tabItems.Remove(item); };
        // The template's visual states set the selected fill from a theme resource: put the page colour back each time.
        if (Descendants(item).OfType<Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is { } path)
            path.RegisterPropertyChangedCallback(Shape.FillProperty, (_, _) => KeepSelectedFill(path, tab));
        ApplyTabColour(item, tab);
    }

    private static readonly string[] TabStates = ["", "PointerOver", "Pressed", "Selected"];

    /// <summary>
    /// A coloured page's tab: a soft tint of the page when inactive (a little stronger under the pointer), the page colour
    /// itself when selected, so it joins the sheet. The brushes go into the tab's own resources (the template's visual
    /// states read them) and a quick theme flip makes the states pick them up. Without transparency the tint is opaque.
    /// </summary>
    private void ApplyTabColour(TabViewItem item, PageTabViewModel tab)
    {
        var palette = tab.Palette;
        var opaque = ViewModel.Appearance.DisableTransparency;
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        foreach (var state in TabStates) item.Resources.Remove("TabViewItemHeaderBackground" + state);
        item.ClearValue(Control.BackgroundProperty);
        if (palette is not null)
        {
            var tint = palette.InactiveTab;
            var alpha = opaque ? (byte)255 : (byte)225;
            item.Resources["TabViewItemHeaderBackground"] = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
            var hover = Kerno.Core.Theming.ColorSpace.ToOklch(tint);
            var hoverRgb = Kerno.Core.Theming.ColorSpace.ToRgb(hover with { L = Math.Clamp(hover.L + (dark ? 0.04 : -0.03), 0, 1) });
            item.Resources["TabViewItemHeaderBackgroundPointerOver"] = new SolidColorBrush(Color.FromArgb(alpha, hoverRgb.R, hoverRgb.G, hoverRgb.B));
            item.Resources["TabViewItemHeaderBackgroundPressed"] = item.Resources["TabViewItemHeaderBackgroundPointerOver"];
            item.Resources["TabViewItemHeaderBackgroundSelected"] = new SolidColorBrush(Color.FromArgb(255, palette.Background.R, palette.Background.G, palette.Background.B));
            item.Background = (Brush)item.Resources["TabViewItemHeaderBackground"];
        }
        else if (opaque)
        {
            item.Resources["TabViewItemHeaderBackground"] = new SolidColorBrush(OpaqueInactiveTab(dark));
            item.Background = (Brush)item.Resources["TabViewItemHeaderBackground"];
        }
        // re-read the theme resources of the visual states (they were resolved when the template loaded)
        item.RequestedTheme = dark ? ElementTheme.Light : ElementTheme.Dark;
        item.RequestedTheme = ElementTheme.Default;
        if (Descendants(item).OfType<Path>().FirstOrDefault(p => p.Name == "SelectedBackgroundPath") is { } path) KeepSelectedFill(path, tab);
        if (ReferenceEquals(tab, ViewModel.SelectedTab)) ApplySheetColour();
    }

    private bool _settingFill;

    private void KeepSelectedFill(Path path, PageTabViewModel tab)
    {
        if (_settingFill) return;
        _settingFill = true;
        try
        {
            path.Fill = tab.Palette is { } p
                ? new SolidColorBrush(Color.FromArgb(255, p.Background.R, p.Background.G, p.Background.B))
                : (Brush)Application.Current.Resources["KernoPageBackground"];
        }
        finally { _settingFill = false; }
    }

    /// <summary>The selected page's colour also paints the sheet (its corners and the area around the page view).</summary>
    private void ApplySheetColour()
    {
        if (_sheet is null) return;
        _sheet.Background = ViewModel.SelectedTab?.Palette is { } p
            ? new SolidColorBrush(Color.FromArgb(255, p.Background.R, p.Background.G, p.Background.B))
            : (Brush)Application.Current.Resources["KernoPageBackground"];
    }

    private void RefreshAllTabColours()
    {
        foreach (var (item, tab) in _tabItems.ToList()) ApplyTabColour(item, tab);
        ApplySheetColour();
    }

    private static Color OpaqueInactiveTab(bool dark) => dark ? Color.FromArgb(255, 44, 44, 44) : Color.FromArgb(255, 233, 233, 233);
}
