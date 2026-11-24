using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Kerno.UI.WinUI.Helpers;

/// <summary>
/// A drag handle: a 28×30 DIP grab area with six grip dots (16 DIPs), the move cursor, and a soft rounded (6 DIP) fill on
/// hover. Used for blocks in the editor and rows of database tables.
/// </summary>
public sealed partial class GripButton : Button
{
    public const double GrabWidth = 28, GrabHeight = 30;

    public GripButton()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        Width = GrabWidth;
        Height = GrabHeight;
        MinWidth = 0;
        MinHeight = 0;
        Padding = new Thickness(0);
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(0);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Resources["ButtonBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Resources["ButtonBackgroundPointerOver"] = Application.Current.Resources["SubtleFillColorSecondaryBrush"];
        Resources["ButtonBackgroundPressed"] = Application.Current.Resources["SubtleFillColorTertiaryBrush"];
        Resources["ButtonForeground"] = Application.Current.Resources["TextFillColorSecondaryBrush"];
        Resources["ButtonForegroundPointerOver"] = Application.Current.Resources["TextFillColorPrimaryBrush"];
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            Resources["ButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Content = Bind.GripIcon();
    }
}
