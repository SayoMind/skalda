using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// A <see cref="Grid"/> drawn as a card (background, 1 DIP stroke, rounded corners) that UI Automation can see: a plain panel has no
/// automation peer, so tests could not find or measure it. Used for the plate behind the sidebar's four footer buttons.
/// </summary>
public sealed partial class CardGrid : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new CardGridAutomationPeer(this);

    private sealed partial class CardGridAutomationPeer(CardGrid owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(CardGrid);
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => false;
    }
}
