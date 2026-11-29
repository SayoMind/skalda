using Skalda.Core.Diagnostics;
using Skalda.Core.Localization;
using Skalda.ViewModels.Identity;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// The round photo crop: the picked image (PNG, JPG or WebP) under a circular mask, a zoom slider (1–4×) and drag to move
/// it. "Use photo" encodes the square under the circle as 256×256 and 64×64 PNG (EXIF orientation respected).
/// </summary>
internal static class PhotoCropDialog
{
    private const double Viewport = 280;

    public static async Task<(byte[] Large, byte[] Small)?> CropAsync(XamlRoot root, ElementTheme theme, string path)
    {
        BitmapDecoder decoder;
        IRandomAccessStream stream;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            stream = await file.OpenReadAsync();
            decoder = await BitmapDecoder.CreateAsync(stream);
        }
        catch (Exception ex)
        {
            Log.Warning($"The photo {path} could not be read", ex);
            throw new InvalidOperationException(L.T("prof.photoUnreadable"), ex);
        }
        double w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
        double zoom = 1, ox = 0, oy = 0;

        var bmp = new BitmapImage();
        stream.Seek(0);
        await bmp.SetSourceAsync(stream);
        var image = new Image { Source = bmp, Stretch = Stretch.Fill };
        var canvas = new Canvas { Width = Viewport, Height = Viewport, Background = new SolidColorBrush(Colors.Black), Clip = new RectangleGeometry { Rect = new(0, 0, Viewport, Viewport) } };
        canvas.Children.Add(image);
        // the mask: everything outside the circle is dimmed
        var mask = new Microsoft.UI.Xaml.Shapes.Path
        {
            Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(150, 0, 0, 0)), IsHitTestVisible = false,
            Data = new GeometryGroup
            {
                FillRule = FillRule.EvenOdd,
                Children = { new RectangleGeometry { Rect = new(0, 0, Viewport, Viewport) }, new EllipseGeometry { Center = new(Viewport / 2, Viewport / 2), RadiusX = Viewport / 2 - 2, RadiusY = Viewport / 2 - 2 } },
            },
        };
        canvas.Children.Add(mask);
        canvas.Children.Add(new Ellipse { Width = Viewport - 4, Height = Viewport - 4, Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 2, IsHitTestVisible = false, Margin = new Thickness(2) });
        AutomationProperties.SetAutomationId(canvas, "PhotoCropArea");

        void Place()
        {
            (ox, oy) = PhotoCropMath.ClampOffset(w, h, Viewport, zoom, ox, oy);
            var (left, top, width, height) = PhotoCropMath.Placement(w, h, Viewport, zoom, ox, oy);
            image.Width = width;
            image.Height = height;
            Canvas.SetLeft(image, left);
            Canvas.SetTop(image, top);
        }
        Place();

        Windows.Foundation.Point? last = null;
        canvas.PointerPressed += (_, e) => { last = e.GetCurrentPoint(canvas).Position; canvas.CapturePointer(e.Pointer); };
        canvas.PointerMoved += (_, e) =>
        {
            if (last is not { } p) return;
            var now = e.GetCurrentPoint(canvas).Position;
            ox += now.X - p.X;
            oy += now.Y - p.Y;
            last = now;
            Place();
        };
        canvas.PointerReleased += (_, e) => { last = null; canvas.ReleasePointerCapture(e.Pointer); };

        var slider = new Slider { Minimum = PhotoCropMath.MinZoom, Maximum = PhotoCropMath.MaxZoom, StepFrequency = 0.01, Value = 1, Width = Viewport, Header = L.T("prof.zoom") };
        AutomationProperties.SetAutomationId(slider, "PhotoZoom");
        slider.ValueChanged += (_, e) => { zoom = e.NewValue; Place(); };
        canvas.PointerWheelChanged += (_, e) => { slider.Value = Math.Clamp(slider.Value + e.GetCurrentPoint(canvas).Properties.MouseWheelDelta / 1200.0, slider.Minimum, slider.Maximum); };

        var hint = new TextBlock { Text = L.T("prof.cropHint"), FontSize = 12, Foreground = Helpers.ThemeResolver.Brush("TextFillColorSecondaryBrush", theme == ElementTheme.Dark), TextWrapping = TextWrapping.Wrap, Width = Viewport };
        var dialog = new ContentDialog
        {
            XamlRoot = root, RequestedTheme = theme, Title = L.T("prof.cropTitle"),
            FlowDirection = L.Service.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            Content = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Children = { canvas, slider, hint } },
            PrimaryButtonText = L.T("prof.usePhoto"), CloseButtonText = L.T("common.cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Opened += (_, _) => Helpers.Motion.Pop((FrameworkElement)dialog.Content);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) { stream.Dispose(); return null; }

        try
        {
            var crop = PhotoCropMath.Source(w, h, Viewport, zoom, ox, oy);
            var large = await Encode(decoder, crop, 256);
            var small = await Encode(decoder, crop, 64);
            return (large, small);
        }
        finally { stream.Dispose(); }
    }

    /// <summary>The crop square scaled to <paramref name="size"/>×<paramref name="size"/>, as PNG.</summary>
    private static async Task<byte[]> Encode(BitmapDecoder decoder, CropRect crop, uint size)
    {
        var k = size / crop.Size;
        var transform = new BitmapTransform
        {
            ScaledWidth = (uint)Math.Max(size, Math.Round(decoder.OrientedPixelWidth * k)),
            ScaledHeight = (uint)Math.Max(size, Math.Round(decoder.OrientedPixelHeight * k)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var x = (uint)Math.Clamp(Math.Round(crop.X * k), 0, transform.ScaledWidth - size);
        var y = (uint)Math.Clamp(Math.Round(crop.Y * k), 0, transform.ScaledHeight - size);
        transform.Bounds = new BitmapBounds { X = x, Y = y, Width = size, Height = size };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, size, size, 96, 96, pixels.DetachPixelData());
        await encoder.FlushAsync();
        var bytes = new byte[output.Size];
        output.Seek(0);
        using var reader = new DataReader(output);
        await reader.LoadAsync((uint)output.Size);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
