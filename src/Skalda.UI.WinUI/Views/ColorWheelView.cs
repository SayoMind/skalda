using System.Runtime.InteropServices.WindowsRuntime;
using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.ViewModels.Settings;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;
using Windows.UI;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The interactive color disc of the theme editor, drawn natively (a bitmap from <see cref="ColorWheel.Render"/> and a Canvas of
/// draggable points, no third-party library). Click an empty spot to add a point (up to three), drag a point to move it, arrow keys
/// nudge the selected one; below the disc every point has a hex box. All decisions are made by <see cref="SettingsViewModel"/>.
/// </summary>
public sealed class ColorWheelView : UserControl
{
    private const double DiscSize = 260, ThumbSize = 24, HitRadius = 18;

    private readonly Grid _disc = new() { Width = DiscSize, Height = DiscSize, Background = new SolidColorBrush(Colors.Transparent), IsTabStop = true };
    private readonly Canvas _canvas = new() { Width = DiscSize, Height = DiscSize };
    private readonly StackPanel _hexRows = new() { Spacing = 6 };
    private readonly List<Ellipse> _thumbs = [];
    private SettingsViewModel? _vm;
    private int _selected, _dragging = -1;
    private (double X, double Y)? _dragPos;

    public ColorWheelView()
    {
        var pixels = ColorWheel.Render((int)DiscSize);
        var bmp = new WriteableBitmap((int)DiscSize, (int)DiscSize);
        using (var s = bmp.PixelBuffer.AsStream()) s.Write(pixels, 0, pixels.Length);
        _disc.Children.Add(new Image { Source = bmp, Width = DiscSize, Height = DiscSize, IsHitTestVisible = false });
        _disc.Children.Add(_canvas);
        AutomationProperties.SetAutomationId(_disc, "ColorWheel");
        AutomationProperties.SetName(_disc, L.T("thm.wheel"));
        _disc.PointerPressed += Disc_PointerPressed;
        _disc.PointerMoved += Disc_PointerMoved;
        _disc.PointerReleased += Disc_PointerReleased;
        _disc.PointerCaptureLost += (_, _) => EndDrag();
        _disc.KeyDown += Disc_KeyDown;
        _disc.GotFocus += (_, _) => Redraw();

        var panel = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(_disc);
        panel.Children.Add(_hexRows);
        Content = panel;
        Loaded += (_, _) => L.Service.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => L.Service.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        AutomationProperties.SetName(_disc, L.T("thm.wheel"));
        RebuildHexRows();
    }

    public static readonly DependencyProperty VmProperty = DependencyProperty.Register(
        nameof(Vm), typeof(SettingsViewModel), typeof(ColorWheelView), new PropertyMetadata(null, (d, e) => ((ColorWheelView)d).Attach(e.NewValue as SettingsViewModel)));

    public SettingsViewModel? Vm
    {
        get => (SettingsViewModel?)GetValue(VmProperty);
        set => SetValue(VmProperty, value);
    }

    private void Attach(SettingsViewModel? vm)
    {
        if (_vm is not null) _vm.SpecChanged -= OnSpecChanged;
        _vm = vm;
        if (vm is null) return;
        vm.SpecChanged += OnSpecChanged;
        RebuildHexRows();
        Redraw();
    }

    private void OnSpecChanged(object? sender, EventArgs e)
    {
        if (_vm is null) return;
        if (_hexRows.Children.Count != _vm.CurrentSpec.Colors.Count) RebuildHexRows(); else RefreshHexText();
        Redraw();
    }

    // ------------------------------------------------------------------ drawing

    private void Redraw()
    {
        if (_vm is null) return;
        var colors = _vm.CurrentSpec.Colors;
        _selected = Math.Clamp(_selected, 0, Math.Max(0, colors.Count - 1));
        while (_thumbs.Count < colors.Count)
        {
            var thumb = new Ellipse { Width = ThumbSize, Height = ThumbSize, IsHitTestVisible = false, StrokeThickness = 3 };
            _thumbs.Add(thumb);
            _canvas.Children.Add(thumb);
        }
        while (_thumbs.Count > colors.Count)
        {
            _canvas.Children.Remove(_thumbs[^1]);
            _thumbs.RemoveAt(_thumbs.Count - 1);
        }
        for (var i = 0; i < colors.Count; i++)
        {
            var rgb = Rgb.Parse(colors[i]);
            var (x, y) = i == _dragging && _dragPos is { } p ? p : ColorWheel.PositionOf(rgb);
            var radius = DiscSize / 2;
            Canvas.SetLeft(_thumbs[i], radius + x * radius - ThumbSize / 2);
            Canvas.SetTop(_thumbs[i], radius + y * radius - ThumbSize / 2);
            _thumbs[i].Fill = new SolidColorBrush(Color.FromArgb(255, rgb.R, rgb.G, rgb.B));
            _thumbs[i].Stroke = new SolidColorBrush(i == _selected ? Colors.White : Color.FromArgb(200, 40, 40, 40));
            Canvas.SetZIndex(_thumbs[i], i == _selected ? 2 : 1);
        }
    }

    // ------------------------------------------------------------------ pointer and keyboard

    private (double X, double Y) ToUnit(Windows.Foundation.Point p)
    {
        var r = DiscSize / 2;
        var x = (p.X - r) / r;
        var y = (p.Y - r) / r;
        var len = Math.Sqrt(x * x + y * y);
        return len > 1 ? (x / len, y / len) : (x, y);
    }

    private int HitTest(Windows.Foundation.Point p)
    {
        if (_vm is null) return -1;
        var colors = _vm.CurrentSpec.Colors;
        var best = -1;
        var bestDistance = HitRadius;
        for (var i = 0; i < colors.Count; i++)
        {
            var (ux, uy) = ColorWheel.PositionOf(Rgb.Parse(colors[i]));
            var r = DiscSize / 2;
            var d = Math.Sqrt(Math.Pow(r + ux * r - p.X, 2) + Math.Pow(r + uy * r - p.Y, 2));
            if (d <= bestDistance) { best = i; bestDistance = d; }
        }
        return best;
    }

    private void Disc_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_vm is null) return;
        _disc.Focus(FocusState.Pointer);
        var pos = e.GetCurrentPoint(_disc).Position;
        var hit = HitTest(pos);
        if (hit < 0)
        {
            // An empty spot: place a new point there, or (at three points) move the selected one.
            if (_vm.CanAddPoint) { _vm.AddPointCommand.Execute(null); hit = _vm.CurrentSpec.Colors.Count - 1; }
            else hit = _selected;
        }
        _selected = hit;
        _dragging = hit;
        _disc.CapturePointer(e.Pointer);
        MoveDragged(pos, commit: false);
        e.Handled = true;
    }

    private void Disc_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging < 0) return;
        MoveDragged(e.GetCurrentPoint(_disc).Position, commit: false);
    }

    private void Disc_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _disc.ReleasePointerCaptures();
        EndDrag();
    }

    private void MoveDragged(Windows.Foundation.Point p, bool commit)
    {
        if (_vm is null || _dragging < 0) return;
        _dragPos = ToUnit(p);
        _vm.MovePoint(_dragging, ColorWheel.ColorAt(_dragPos.Value.X, _dragPos.Value.Y), commit);
    }

    private void EndDrag()
    {
        if (_dragging < 0) return;
        _dragging = -1;
        _dragPos = null;
        _vm?.CommitTheme();
        Redraw();
    }

    private void Disc_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_vm is null) return;
        var step = 0.04;
        double dx = 0, dy = 0;
        switch (e.Key)
        {
            case VirtualKey.Left: dx = -step; break;
            case VirtualKey.Right: dx = step; break;
            case VirtualKey.Up: dy = -step; break;
            case VirtualKey.Down: dy = step; break;
            case VirtualKey.Tab when !InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
                                     && _selected < _vm.CurrentSpec.Colors.Count - 1:
                _selected++; Redraw(); e.Handled = true; return;
            case VirtualKey.Delete: _vm.RemovePointCommand.Execute(_selected); e.Handled = true; return;
            default: return;
        }
        var (x, y) = ColorWheel.PositionOf(Rgb.Parse(_vm.CurrentSpec.Colors[_selected]));
        var len = Math.Sqrt((x + dx) * (x + dx) + (y + dy) * (y + dy));
        var (nx, ny) = len > 1 ? ((x + dx) / len, (y + dy) / len) : (x + dx, y + dy);
        _vm.MovePoint(_selected, ColorWheel.ColorAt(nx, ny), commit: true);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ hex boxes and the + / - buttons

    private void RebuildHexRows()
    {
        _hexRows.Children.Clear();
        if (_vm is null) return;
        var colors = _vm.CurrentSpec.Colors;
        for (var i = 0; i < colors.Count; i++)
        {
            var index = i;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new Ellipse { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center, Tag = "dot" };
            var box = new TextBox { MaxLength = 7, Width = 130, HorizontalAlignment = HorizontalAlignment.Left, Tag = index };
            AutomationProperties.SetAutomationId(box, "HexBox" + (index + 1));
            AutomationProperties.SetName(box, L.T("thm.hexBox", index + 1));
            box.LostFocus += (_, _) => CommitHex(index, box);
            box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { CommitHex(index, box); e.Handled = true; } };
            box.GotFocus += (_, _) => { _selected = index; Redraw(); };
            Grid.SetColumn(box, 1);
            row.Children.Add(dot);
            row.Children.Add(box);
            _hexRows.Children.Add(row);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(IconButton("", "thm.addPoint", "AddColorButton", _vm.AddPointCommand, null));
        buttons.Children.Add(IconButton("", "thm.removePoint", "RemoveColorButton", _vm.RemovePointCommand, null));
        _hexRows.Children.Add(buttons);
        RefreshHexText();
    }

    private static Button IconButton(string glyph, string key, string id, System.Windows.Input.ICommand command, object? parameter)
    {
        var b = new Button { Content = Skalda.UI.WinUI.Helpers.Icons.FromGlyph(glyph, 14), Command = command, CommandParameter = parameter };
        AutomationProperties.SetAutomationId(b, id);
        AutomationProperties.SetName(b, L.T(key));
        ToolTipService.SetToolTip(b, L.T(key));
        return b;
    }

    private void RefreshHexText()
    {
        if (_vm is null) return;
        var colors = _vm.CurrentSpec.Colors;
        for (var i = 0; i < _hexRows.Children.Count && i < colors.Count; i++)
        {
            if (_hexRows.Children[i] is not Grid row) continue;
            var rgb = Rgb.Parse(colors[i]);
            foreach (var child in row.Children)
            {
                if (child is Ellipse dot) dot.Fill = new SolidColorBrush(Color.FromArgb(255, rgb.R, rgb.G, rgb.B));
                else if (child is TextBox box && box.FocusState == FocusState.Unfocused) box.Text = colors[i];
            }
        }
        if (_hexRows.Children.LastOrDefault() is StackPanel { Children: [Button add, Button remove] })
        {
            add.IsEnabled = _vm.CanAddPoint;
            remove.IsEnabled = _vm.CanRemovePoint;
        }
    }

    private void CommitHex(int index, TextBox box)
    {
        if (_vm is null) return;
        var text = box.Text.Trim();
        if (string.Equals(text, _vm.CurrentSpec.Colors.ElementAtOrDefault(index), StringComparison.OrdinalIgnoreCase)) return;
        if (!_vm.SetPointHex(index, text)) box.Text = _vm.CurrentSpec.Colors.ElementAtOrDefault(index) ?? "";
    }
}
