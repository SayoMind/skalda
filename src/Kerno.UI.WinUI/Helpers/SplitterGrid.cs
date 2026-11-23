using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>A thin grid that shows the horizontal-resize cursor (ProtectedCursor needs a subclass).</summary>
public sealed partial class SplitterGrid : Grid
{
    public SplitterGrid() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
}
