using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// The invisible resize band in the gap between the sidebar and the sheet: shows the horizontal-resize cursor (ProtectedCursor
/// needs a subclass) and is a real automation element ("Resize sidebar"), so screen readers and the geometry tests can find it.
/// </summary>
public sealed partial class SplitterGrid : Grid
{
    public SplitterGrid() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

    protected override AutomationPeer OnCreateAutomationPeer() => new SplitterPeer(this);

    private sealed partial class SplitterPeer(SplitterGrid owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Thumb;
        protected override string GetClassNameCore() => nameof(SplitterGrid);
    }
}
