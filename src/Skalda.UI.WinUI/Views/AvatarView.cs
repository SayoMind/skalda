using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Skalda.UI.WinUI.Views;

/// <summary>A round avatar: the profile photo (uploaded or from the directory) when there is one, else the emoji.</summary>
internal static class AvatarView
{
    public static Border Create(string emoji, string? imagePath, double size)
    {
        var dark = Helpers.ThemeResolver.IsDark;
        var circle = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
            Background = Helpers.ThemeResolver.Brush("ControlAltFillColorSecondaryBrush", dark),
            BorderBrush = Helpers.ThemeResolver.Brush("CardStrokeColorDefaultBrush", dark), BorderThickness = new Thickness(1),
        };
        if (imagePath is not null && File.Exists(imagePath))
        {
            try
            {
                // a fresh URI each time: a replaced photo with the same file name must not come from the image cache
                var bmp = new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache, DecodePixelWidth = (int)Math.Ceiling(size * 2) };
                bmp.UriSource = new Uri(imagePath);
                circle.Background = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
                return circle;
            }
            catch (Exception) { /* unreadable file: fall back to the emoji */ }
        }
        circle.Child = new TextBlock
        {
            Text = string.IsNullOrEmpty(emoji) ? "👤" : emoji, FontSize = size * 0.5,
            FontFamily = (FontFamily)Application.Current.Resources["SkaldaEmojiFont"],
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        return circle;
    }
}
