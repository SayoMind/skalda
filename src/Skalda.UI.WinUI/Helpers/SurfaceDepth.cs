using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Numerics;

namespace Skalda.UI.WinUI.Helpers;

internal static class SurfaceDepth
{
    // Keep the adaptive palette's alpha and tint. The top edge catches light.
    internal static Brush Plate(Brush fill)
    {
        if (fill is not SolidColorBrush solid) return fill;
        var c = solid.Color;
        Windows.UI.Color Shift(int delta)
        {
            byte Channel(byte value) => (byte)Math.Clamp(value + delta, 0, 255);
            return Windows.UI.Color.FromArgb(c.A, Channel(c.R), Channel(c.G), Channel(c.B));
        }
        return new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(0, 1),
            GradientStops =
            {
                new GradientStop { Color = Shift(c.R < 100 ? 14 : 10), Offset = 0 },
                new GradientStop { Color = c, Offset = 0.58 },
                new GradientStop { Color = Shift(-7), Offset = 1 }
            }
        };
    }

    // Only the Z axis casts a shadow. Never translate hit targets in X or Y.
    internal static void Raise(UIElement surface, float depth)
    {
        surface.Shadow ??= new ThemeShadow();
        surface.Translation = new Vector3(0, 0, depth);
    }
}
