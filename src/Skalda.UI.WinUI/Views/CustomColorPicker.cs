using System.Globalization;
using Skalda.Core.Localization;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Compact, WinUI 3 native custom color picker combining an interactive 2D Saturation/Value canvas,
/// horizontal Hue slider bar, live preview swatch, and bidirectionally synced HEX (#RRGGBB) + R/G/B (0–255) fields.
/// Shared by both Page Background and Page Cover color menus without duplicated logic.
/// </summary>
internal static class CustomColorPicker
{
    public static FrameworkElement Create(
        Rgb initial,
        Action<Rgb> onApply,
        Action<Rgb>? onPreview = null,
        string hexAutomationId = "CustomHexInput",
        string applyAutomationId = "CustomColorApply")
    {
        var dark = PageSurface.IsDark;
        RgbToHsv(initial, out var hue, out var sat, out var val);
        var current = initial;
        var syncing = false;

        // 2D Saturation/Value interactive canvas (196x112 -> comfortable spectrum without bloating flyout)
        var hueBackdrop = new Border { CornerRadius = new CornerRadius(6) };
        var whiteWash = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 0),
                GradientStops =
                {
                    new GradientStop { Offset = 0, Color = Colors.White },
                    new GradientStop { Offset = 1, Color = Color.FromArgb(0, 255, 255, 255) },
                },
            },
        };
        var blackWash = new Border
        {
            CornerRadius = new CornerRadius(6),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops =
                {
                    new GradientStop { Offset = 0, Color = Color.FromArgb(0, 0, 0, 0) },
                    new GradientStop { Offset = 1, Color = Colors.Black },
                },
            },
        };
        var cursorDot = new Ellipse
        {
            Width = 12,
            Height = 12,
            StrokeThickness = 2,
            Stroke = new SolidColorBrush(Colors.White),
            Fill = new SolidColorBrush(Color.FromArgb(64, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        var spectrumCanvas = new Grid
        {
            Height = 112,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = PageSurface.ThemeBrush("CardStrokeColorDefaultBrush", dark),
            Children = { hueBackdrop, whiteWash, blackWash, cursorDot },
        };
        AutomationProperties.SetName(spectrumCanvas, L.T("color.spectrum"));
        AutomationProperties.SetAutomationId(spectrumCanvas, "CustomColorSpectrum");

        // Horizontal Hue bar (0..360 deg)
        var hueGradient = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5),
        };
        foreach (var (off, col) in new[]
        {
            (0.0, Color.FromArgb(255, 255, 0, 0)),
            (1.0 / 6, Color.FromArgb(255, 255, 255, 0)),
            (2.0 / 6, Color.FromArgb(255, 0, 255, 0)),
            (3.0 / 6, Color.FromArgb(255, 0, 255, 255)),
            (4.0 / 6, Color.FromArgb(255, 0, 0, 255)),
            (5.0 / 6, Color.FromArgb(255, 255, 0, 255)),
            (1.0, Color.FromArgb(255, 255, 0, 0)),
        }) hueGradient.GradientStops.Add(new GradientStop { Offset = off, Color = col });

        var hueThumb = new Border
        {
            Width = 10,
            Height = 16,
            CornerRadius = new CornerRadius(5),
            Background = new SolidColorBrush(Colors.White),
            BorderBrush = new SolidColorBrush(Color.FromArgb(180, 0, 0, 0)),
            BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var hueBar = new Grid
        {
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = hueGradient,
            BorderThickness = new Thickness(1),
            BorderBrush = PageSurface.ThemeBrush("CardStrokeColorDefaultBrush", dark),
            Children = { hueThumb },
        };
        AutomationProperties.SetName(hueBar, L.T("color.hue"));
        AutomationProperties.SetAutomationId(hueBar, "CustomHueBar");

        var preview = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = PageSurface.ThemeBrush("CardStrokeColorDefaultBrush", dark),
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        AutomationProperties.SetName(preview, L.T("cover.previewSwatch"));

        var hexBox = new TextBox
        {
            Header = L.T("color.hex"),
            PlaceholderText = "#RRGGBB",
            MaxLength = 9,
            MinHeight = 32,
            Width = 96,
        };
        AutomationProperties.SetAutomationId(hexBox, hexAutomationId);

        TextBox ChannelBox(string key, string id)
        {
            var tb = new TextBox
            {
                Header = L.T(key),
                MaxLength = 3,
                MinHeight = 32,
                Width = 60,
            };
            AutomationProperties.SetAutomationId(tb, id);
            return tb;
        }

        var rBox = ChannelBox("color.rgbR", "CustomRedInput");
        var gBox = ChannelBox("color.rgbG", "CustomGreenInput");
        var bBox = ChannelBox("color.rgbB", "CustomBlueInput");

        void SyncUi(bool updateText)
        {
            syncing = true;
            try
            {
                var pureHue = HsvToRgb(hue, 1, 1);
                hueBackdrop.Background = new SolidColorBrush(Color.FromArgb(255, pureHue.R, pureHue.G, pureHue.B));
                preview.Background = new SolidColorBrush(Color.FromArgb(255, current.R, current.G, current.B));

                if (spectrumCanvas.ActualWidth > 0 && spectrumCanvas.ActualHeight > 0)
                {
                    var x = Math.Clamp(sat * spectrumCanvas.ActualWidth - 6, 0, Math.Max(0, spectrumCanvas.ActualWidth - 12));
                    var y = Math.Clamp((1 - val) * spectrumCanvas.ActualHeight - 6, 0, Math.Max(0, spectrumCanvas.ActualHeight - 12));
                    cursorDot.Margin = new Thickness(x, y, 0, 0);
                    cursorDot.Stroke = new SolidColorBrush(Wcag.RelativeLuminance(current) > 0.35 ? Colors.Black : Colors.White);
                }
                if (hueBar.ActualWidth > 0)
                {
                    var hx = Math.Clamp((hue / 360.0) * hueBar.ActualWidth - 5, 0, Math.Max(0, hueBar.ActualWidth - 10));
                    hueThumb.Margin = new Thickness(hx, 0, 0, 0);
                }
                if (updateText)
                {
                    if (hexBox.Text != current.Hex) hexBox.Text = current.Hex;
                    var rs = current.R.ToString(CultureInfo.InvariantCulture);
                    var gs = current.G.ToString(CultureInfo.InvariantCulture);
                    var bs = current.B.ToString(CultureInfo.InvariantCulture);
                    if (rBox.Text != rs) rBox.Text = rs;
                    if (gBox.Text != gs) gBox.Text = gs;
                    if (bBox.Text != bs) bBox.Text = bs;
                }
            }
            finally { syncing = false; }
        }

        void CommitColor(Rgb rgb, bool updateText)
        {
            current = rgb;
            SyncUi(updateText);
            onPreview?.Invoke(current);
        }

        spectrumCanvas.SizeChanged += (_, _) => SyncUi(updateText: false);
        hueBar.SizeChanged += (_, _) => SyncUi(updateText: false);

        var draggingSpectrum = false;
        void UpdateFromSpectrum(PointerRoutedEventArgs e)
        {
            if (spectrumCanvas.ActualWidth <= 0 || spectrumCanvas.ActualHeight <= 0) return;
            var pt = e.GetCurrentPoint(spectrumCanvas).Position;
            sat = Math.Clamp(pt.X / spectrumCanvas.ActualWidth, 0, 1);
            val = Math.Clamp(1.0 - pt.Y / spectrumCanvas.ActualHeight, 0, 1);
            CommitColor(HsvToRgb(hue, sat, val), updateText: true);
        }
        spectrumCanvas.PointerPressed += (_, e) => { draggingSpectrum = true; spectrumCanvas.CapturePointer(e.Pointer); UpdateFromSpectrum(e); };
        spectrumCanvas.PointerMoved += (_, e) => { if (draggingSpectrum) UpdateFromSpectrum(e); };
        spectrumCanvas.PointerReleased += (_, e) => { draggingSpectrum = false; spectrumCanvas.ReleasePointerCapture(e.Pointer); };
        spectrumCanvas.PointerCaptureLost += (_, _) => draggingSpectrum = false;

        var draggingHue = false;
        void UpdateFromHue(PointerRoutedEventArgs e)
        {
            if (hueBar.ActualWidth <= 0) return;
            var pt = e.GetCurrentPoint(hueBar).Position;
            hue = Math.Clamp(pt.X / hueBar.ActualWidth, 0, 1) * 360.0;
            CommitColor(HsvToRgb(hue, sat, val), updateText: true);
        }
        hueBar.PointerPressed += (_, e) => { draggingHue = true; hueBar.CapturePointer(e.Pointer); UpdateFromHue(e); };
        hueBar.PointerMoved += (_, e) => { if (draggingHue) UpdateFromHue(e); };
        hueBar.PointerReleased += (_, e) => { draggingHue = false; hueBar.ReleasePointerCapture(e.Pointer); };
        hueBar.PointerCaptureLost += (_, _) => draggingHue = false;

        hexBox.TextChanged += (_, _) =>
        {
            if (syncing) return;
            if (Rgb.TryParse(hexBox.Text, out var parsed))
            {
                RgbToHsv(parsed, out hue, out sat, out val);
                current = parsed;
                SyncUi(updateText: false);
                syncing = true;
                try
                {
                    rBox.Text = parsed.R.ToString(CultureInfo.InvariantCulture);
                    gBox.Text = parsed.G.ToString(CultureInfo.InvariantCulture);
                    bBox.Text = parsed.B.ToString(CultureInfo.InvariantCulture);
                }
                finally { syncing = false; }
                onPreview?.Invoke(current);
            }
        };

        void OnChannelChanged(object s, TextChangedEventArgs e)
        {
            if (syncing) return;
            if (byte.TryParse(rBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)
                && byte.TryParse(gBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)
                && byte.TryParse(bBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
            {
                var rgb = new Rgb(r, g, b);
                RgbToHsv(rgb, out hue, out sat, out val);
                current = rgb;
                SyncUi(updateText: false);
                syncing = true;
                try { hexBox.Text = rgb.Hex; }
                finally { syncing = false; }
                onPreview?.Invoke(current);
            }
        }
        rBox.TextChanged += OnChannelChanged;
        gBox.TextChanged += OnChannelChanged;
        bBox.TextChanged += OnChannelChanged;

        var inputsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { preview, hexBox, rBox, gBox, bBox },
        };

        var apply = Toolbar.Accent(new Button { Content = L.T("pagecolor.apply"), HorizontalAlignment = HorizontalAlignment.Left });
        AutomationProperties.SetAutomationId(apply, applyAutomationId);
        apply.Click += (_, _) => onApply(current);

        SyncUi(updateText: true);

        return new StackPanel
        {
            Spacing = 8,
            Children = { spectrumCanvas, hueBar, inputsRow, apply },
        };
    }

    private static void RgbToHsv(Rgb c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        v = max;
        s = max <= 1e-6 ? 0 : delta / max;
        if (delta <= 1e-6) { h = 0; return; }
        if (Math.Abs(max - r) < 1e-9) h = 60 * (((g - b) / delta) % 6);
        else if (Math.Abs(max - g) < 1e-9) h = 60 * (((b - r) / delta) + 2);
        else h = 60 * (((r - g) / delta) + 4);
        if (h < 0) h += 360;
    }

    private static Rgb HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        var m = v - c;
        var (r1, g1, b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new Rgb(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255), 0, 255));
    }
}
