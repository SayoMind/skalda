using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Skalda.UI.WinUI.Helpers;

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
        Resources["ControlElevationBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
            Resources["ButtonBorderBrush" + state] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var (theme, dark) in new[] { ("Light", false), ("Dark", true) })
        {
            var d = new ResourceDictionary
            {
                ["ButtonBackgroundPointerOver"] = ThemeResolver.Brush("SubtleFillColorSecondaryBrush", dark),
                ["ButtonBackgroundPressed"] = ThemeResolver.Brush("SubtleFillColorTertiaryBrush", dark),
                ["ButtonForeground"] = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark),
                ["ButtonForegroundPointerOver"] = ThemeResolver.Brush("TextFillColorPrimaryBrush", dark),
                ["ButtonForegroundPressed"] = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark),
            };
            Resources.ThemeDictionaries[theme] = d;
        }
        Content = Bind.GripIcon();
        ApplyTheme();
        Loaded += (_, _) => ApplyTheme();
        ActualThemeChanged += (_, _) => ApplyTheme();
    }

    private void ApplyTheme()
    {
        var dark = XamlRoot is not null ? ActualTheme == ElementTheme.Dark : ThemeResolver.IsDark;
        Foreground = ThemeResolver.Brush("TextFillColorSecondaryBrush", dark);
    }
}
