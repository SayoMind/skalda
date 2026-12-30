using Microsoft.UI.Composition;
using System.Numerics;
using Windows.Foundation;

namespace Skalda.UI.WinUI.Helpers;

// One off-screen silhouette for the spine and header. Both shadow passes share it.
// The mask has no page pixels, is only 1/4 scale and never samples the live editor.
internal sealed class HeaderShadow
{
    private readonly ShapeVisual _shape;
    private readonly CompositionRoundedRectangleGeometry _header, _tab;
    private readonly CompositionVisualSurface _surface;
    internal CompositionSurfaceBrush Mask { get; }
    internal Vector3 Offset { get; private set; }
    internal Vector2 Size { get; private set; }

    internal HeaderShadow(Compositor c)
    {
        _shape = c.CreateShapeVisual();
        _header = c.CreateRoundedRectangleGeometry();
        _tab = c.CreateRoundedRectangleGeometry();
        var white = c.CreateColorBrush(Microsoft.UI.Colors.White);
        foreach (var rect in new[] { _header, _tab })
        {
            rect.CornerRadius = new Vector2(2.5f);
            var shape = c.CreateSpriteShape(rect);
            shape.FillBrush = white;
            _shape.Shapes.Add(shape);
        }
        _surface = c.CreateVisualSurface();
        _surface.SourceVisual = _shape;
        Mask = c.CreateSurfaceBrush(_surface);
        Mask.Stretch = CompositionStretch.Fill;
    }

    internal void Update(Rect sheet, Rect spine, bool covered)
    {
        const float reach = 52;
        Offset = new Vector3((float)sheet.Left + 10, (float)sheet.Top - reach, 0);
        Size = new Vector2(Math.Max(1, (float)sheet.Width - 20), reach + (covered ? 296 : 68));
        _shape.Size = _surface.SourceSize = Size / 4;
        _header.Offset = new Vector2(0, reach / 4);
        _header.Size = new Vector2(Size.X, Size.Y - reach) / 4;
        if (spine.IsEmpty) { _tab.Size = Vector2.Zero; return; }
        _tab.Offset = new Vector2((float)spine.Left - Offset.X, 0) / 4;
        _tab.Size = new Vector2((float)spine.Width, reach + 12) / 4;
    }
}
