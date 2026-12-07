using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Skalda.Core.Localization;
using Skalda.Core.P2P;
using Skalda.Core.Theming;
using Skalda.UI.WinUI.Helpers;

namespace Skalda.UI.WinUI.Views;

/// <summary>
/// Renders a crisp single-Path vector QR code matrix with an ISO 4-module light quiet zone
/// and AdaptiveContrastEngine contrast (> 18:1) for reliable scanning in Light and Dark themes.
/// </summary>
internal static class QrCodeView
{
    public static FrameworkElement Create(string payload, double targetSize = 156)
    {
        var matrix = QrCodeEncoder.Encode(payload);
        var n = matrix.GetLength(0);
        const int quiet = 4;
        var total = n + quiet * 2;
        var cell = Math.Max(2.0, Math.Floor(targetSize / total));
        var px = total * cell;

        var plateRgb = new Rgb(250, 250, 252);
        var inkRgb = AdaptiveContrastEngine.SelectBestInk([plateRgb], 7.0);
        var plateBrush = ThemeResolver.ToBrush(plateRgb);
        var inkBrush = ThemeResolver.ToBrush(inkRgb);

        var geom = new PathGeometry();
        for (var y = 0; y < n; y++)
        {
            var x = 0;
            while (x < n)
            {
                if (!matrix[y, x])
                {
                    x++;
                    continue;
                }
                var startX = x;
                while (x < n && matrix[y, x]) x++;
                var rx = (startX + quiet) * cell;
                var ry = (y + quiet) * cell;
                var rw = (x - startX) * cell;

                var fig = new PathFigure { StartPoint = new Windows.Foundation.Point(rx, ry), IsClosed = true, IsFilled = true };
                fig.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(rx + rw, ry) });
                fig.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(rx + rw, ry + cell) });
                fig.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(rx, ry + cell) });
                geom.Figures.Add(fig);
            }
        }

        var path = new Microsoft.UI.Xaml.Shapes.Path
        {
            Width = px,
            Height = px,
            Fill = inkBrush,
            Data = geom,
            IsHitTestVisible = false
        };

        var border = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4),
            Background = plateBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = path
        };
        AutomationProperties.SetAutomationId(border, "P2PQrCodeView");
        AutomationProperties.SetName(border, L.T("p2p.qrTitle"));
        return border;
    }
}
