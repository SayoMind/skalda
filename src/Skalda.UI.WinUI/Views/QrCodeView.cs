using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Skalda.Core.P2P;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Renders a crisp vector QR code matrix with a 4-module white quiet zone for reliable scanning in Light and Dark themes.
/// </summary>
internal static class QrCodeView
{
    public static FrameworkElement Create(string payload, double targetSize = 156)
    {
        var matrix = QrCodeEncoder.Encode(payload);
        var n = matrix.GetLength(0);
        const int quiet = 2;
        var total = n + quiet * 2;
        var cell = Math.Max(2.0, Math.Floor(targetSize / total));
        var px = total * cell;

        var canvas = new Canvas
        {
            Width = px,
            Height = px,
            Background = new SolidColorBrush(Colors.White)
        };

        var darkBrush = new SolidColorBrush(Colors.Black);
        for (var y = 0; y < n; y++)
        {
            for (var x = 0; x < n; x++)
            {
                if (!matrix[y, x]) continue;
                var rect = new Rectangle
                {
                    Width = cell,
                    Height = cell,
                    Fill = darkBrush
                };
                Canvas.SetLeft(rect, (x + quiet) * cell);
                Canvas.SetTop(rect, (y + quiet) * cell);
                canvas.Children.Add(rect);
            }
        }

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
            Background = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = canvas
        };
    }
}
