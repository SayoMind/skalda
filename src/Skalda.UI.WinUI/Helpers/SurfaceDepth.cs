using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using System.Numerics;

namespace Skalda.UI.WinUI.Helpers;

internal static class SurfaceDepth
{
    // Only the Z axis casts a shadow. Never translate hit targets in X or Y.
    internal static void Raise(UIElement surface, float depth)
    {
        surface.Shadow ??= new ThemeShadow();
        surface.Translation = new Vector3(0, 0, depth);
    }
}
