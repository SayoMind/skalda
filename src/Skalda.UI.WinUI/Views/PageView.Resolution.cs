using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Skalda.Core.Theming;

namespace Skalda.UI.WinUI.Views;

public sealed partial class PageView
{
    // One foreground page owns the large surface. Cached pages keep only the preview.
    private CancellationTokenSource? _resolutionJob;
    private (string? Key, int Width, int Height) _requested;
    private XamlRoot? _resolutionRoot;
    internal ImageSource? CoverSource => CoverImage.Source;
    private ImageSource? DetailedCover { get; set; }

    private void TrackResolution()
    {
        PageEmoji.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.Controls.TextBlock.TextProperty, (_, _) => RefreshEmoji());
        PageEmoji.SizeChanged += (_, _) => RefreshEmoji();
        Loaded += (_, _) =>
        {
            _resolutionRoot = XamlRoot;
            RefreshEmoji();
            if (_resolutionRoot != null) _resolutionRoot.Changed += OnDisplayChanged;
            RequestDetail();
        };
        Unloaded += (_, _) =>
        {
            if (_resolutionRoot != null) _resolutionRoot.Changed -= OnDisplayChanged;
            _resolutionRoot = null;
            _emojiKey = default;
            ReleaseDetail();
        };
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (Visibility == Visibility.Visible) RequestDetail();
            else ReleaseDetail();
        });
    }

    private void OnDisplayChanged(XamlRoot root, XamlRootChangedEventArgs args)
    {
        RequestDetail();
        RefreshEmoji();
    }

    private (string Text, int Width, int Height) _emojiKey;
    // Render just the large glyph at twice the device resolution. Linear reduction
    // averages four samples per pixel without a GPU readback or a per-frame effect.
    private async void RefreshEmoji()
    {
        if (_resolutionRoot == null || SmoothEmoji == null) return;
        var dpi = _resolutionRoot.RasterizationScale;
        var width = (int)Math.Round(PageEmoji.ActualWidth * dpi);
        var height = (int)Math.Round(PageEmoji.ActualHeight * dpi);
        var key = (PageEmoji.Text, width, height);
        if (_emojiKey == key) return;
        _emojiKey = key;
        PageEmoji.Opacity = 1;
        SmoothEmoji.ImageSource = null;
        if (width <= 0 || height <= 0 || width > 256 || height > 256 || string.IsNullOrEmpty(PageEmoji.Text)) return;
        try
        {
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(PageEmoji, width * 2, height * 2);
            if (_emojiKey != key || bitmap.PixelWidth == 0 || _resolutionRoot == null) return;
            SmoothEmoji.ImageSource = bitmap;
            PageEmoji.Opacity = 0;
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); } // Native glyph stays visible.
    }

    private void ReleaseDetail()
    {
        _resolutionJob?.Cancel();
        _requested = default;
        if (Visibility == Visibility.Collapsed) RestorePreview();
        else DetailedCover = null;
    }

    private void RestorePreview()
    {
        if (DetailedCover is null) return;
        DetailedCover = null;
        if (Tab != null && _coverSource != null)
        {
            CoverImage.Source = Helpers.CoverPaint.PictureSource(Tab.Cover, Tab.CoverImagePath, 1280);
            LayoutCover();
        }
    }

    private void RequestDetail()
    {
        if (_resolutionRoot == null || Visibility != Visibility.Visible || _coverSource == null ||
            Tab == null || CoverArea.ActualWidth <= 0) return;
        var dpi = _resolutionRoot.RasterizationScale;
        var width = (int)Math.Ceiling(CoverArea.ActualWidth * dpi / 512) * 512;
        var height = (int)Math.Ceiling((CoverHeight + CoverGeometry.TabReach) * dpi);
        if (_requested == (_coverSource, width, height)) return;
        _requested = (_coverSource, width, height);
        _resolutionJob?.Cancel();
        var job = _resolutionJob = new CancellationTokenSource();
        _ = RefineAsync(job, Tab.Cover, Tab.CoverImagePath, width, height);
    }

    private async Task RefineAsync(CancellationTokenSource job, string? cover, string? path, int width, int height)
    {
        var token = job.Token;
        try
        {
            await Task.Delay(220, token);
            ImageSource result;
            if (path != null && File.Exists(path))
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                using var input = await file.OpenReadAsync();
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(input);
                token.ThrowIfCancellationRequested();
                double w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
                var fit = Math.Max(width / w, height / h);
                var limit = Math.Min(16384 / Math.Max(w, h), Math.Sqrt(48_000_000 / (w * h)));
                var target = (int)Math.Ceiling(w * Math.Min(1, Math.Min(fit, limit)));
                if (target <= 1280) { RestorePreview(); return; }
                input.Seek(0);
                var photo = new BitmapImage { DecodePixelType = DecodePixelType.Physical, DecodePixelWidth = target };
                await photo.SetSourceAsync(input);
                result = photo;
            }
            else if (ConceptACovers.ResolveOrFallback(cover) is { } art)
            {
                var w = Math.Min(16384, Math.Max(width, (int)Math.Ceiling(height * 2560.0 / 440)));
                if (w <= 2560) { RestorePreview(); return; }
                var h = (int)Math.Round(w * 440.0 / 2560);
                var pixels = await Task.Run(() => ConceptACovers.Render(art, w, h, token), token);
                token.ThrowIfCancellationRequested();
                var bitmap = new WriteableBitmap(w, h);
                using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer))
                    stream.Write(pixels);
                bitmap.Invalidate();
                result = bitmap;
            }
            else return;
            token.ThrowIfCancellationRequested();
            DetailedCover = result;
            CoverImage.Source = result;
            LayoutCover();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Skalda.Core.Diagnostics.Log.Info($"Using cover preview: {ex.Message}"); }
        finally
        {
            if (ReferenceEquals(_resolutionJob, job)) _resolutionJob = null;
            job.Dispose();
        }
    }
}
