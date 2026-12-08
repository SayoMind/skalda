using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Lightweight responsive wrapping panel for action strips and form rows so controls wrap cleanly across lines
/// on narrow windows and high DPI scales (150%–250%+) instead of clipping or overflowing off-screen.
/// </summary>
public sealed partial class WrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 8;
    public double VerticalSpacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxLineW = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : Math.Max(0, availableSize.Width);
        double x = 0, y = 0, rowH = 0, usedW = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                child.Measure(availableSize);
                continue;
            }
            child.Measure(new Size(maxLineW, availableSize.Height));
            var d = child.DesiredSize;
            if (d.Width <= 0 && d.Height <= 0) continue;

            if (x > 0 && x + d.Width > maxLineW + 0.5)
            {
                usedW = Math.Max(usedW, x - HorizontalSpacing);
                y += rowH + VerticalSpacing;
                x = 0;
                rowH = 0;
            }
            x += d.Width + HorizontalSpacing;
            rowH = Math.Max(rowH, d.Height);
        }
        if (x > 0) usedW = Math.Max(usedW, x - HorizontalSpacing);
        var totalH = y + rowH;
        return new Size(double.IsInfinity(availableSize.Width) ? usedW : Math.Min(usedW, availableSize.Width), totalH);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var maxLineW = Math.Max(0, finalSize.Width);
        double x = 0, y = 0, rowH = 0;

        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var d = child.DesiredSize;
            if (d.Width <= 0 && d.Height <= 0)
            {
                child.Arrange(new Rect(x, y, 0, 0));
                continue;
            }
            if (x > 0 && x + d.Width > maxLineW + 0.5)
            {
                y += rowH + VerticalSpacing;
                x = 0;
                rowH = 0;
            }
            var w = Math.Min(d.Width, maxLineW);
            child.Arrange(new Rect(x, y, w, d.Height));
            x += w + HorizontalSpacing;
            rowH = Math.Max(rowH, d.Height);
        }
        return finalSize;
    }
}
