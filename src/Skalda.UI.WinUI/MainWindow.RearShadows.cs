using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using System.Numerics;
using Windows.Foundation;

namespace Skalda.UI.WinUI;

public sealed partial class MainWindow
{
    // Pool by visible slot, not document count. Ignore tabs outside the scroller.
    private readonly List<(SpriteVisual Host, DropShadow Shadow)> _rearShadows = [];

    private void UpdateRearShadows(bool dark)
    {
        if (_shadowRoot == null || _tabScroller == null) return;
        FrameworkElement viewport = _tabScrollContent ?? (FrameworkElement)_tabScroller;
        var clip = viewport.TransformToVisual(ShadowReceiver).TransformBounds(new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight));
        var count = 0;
        foreach (var item in _tabItems.Keys)
        {
            if (!item.IsLoaded || item.IsSelected || item.ActualWidth < 1) continue;
            var bounds = item.TransformToVisual(ShadowReceiver).TransformBounds(new Rect(0, 0, item.ActualWidth, item.ActualHeight));
            var left = Math.Max(bounds.Left, clip.Left);
            var right = Math.Min(bounds.Right, clip.Right);
            if (right - left <= 10) continue;
            if (count == _rearShadows.Count)
            {
                var c = _shadowRoot.Compositor;
                var host = c.CreateSpriteVisual();
                host.Brush = c.CreateColorBrush(Microsoft.UI.Colors.Transparent);
                var shadow = c.CreateDropShadow();
                shadow.BlurRadius = 9;
                shadow.Color = Microsoft.UI.Colors.Black;
                host.Shadow = shadow;
                _shadowRoot.Children.InsertAtBottom(host);
                _rearShadows.Add((host, shadow));
            }
            var (visual, shade) = _rearShadows[count++];
            var origin = new Vector3((float)left + 4, (float)bounds.Top + 8, 0);
            var size = new Vector2((float)(right - left - 8), 38);
            var opacity = dark ? 0.39f : 0.19f;
            if (visual.Offset != origin) visual.Offset = origin;
            if (visual.Size != size) visual.Size = size;
            if (shade.Opacity != opacity) shade.Opacity = opacity;
        }
        for (; count < _rearShadows.Count; count++)
            _rearShadows[count].Host.Size = Vector2.Zero;
    }
}
