using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// <c>h:TextTrimmingToolTip.IsEnabled="True"</c> on a TextBlock: it ends in an ellipsis when it does not fit, and only then
/// shows its full text in a tooltip. Text that fits gets no tooltip, so nothing pops up for no reason. Follows text
/// changes and resizes (the sidebar splitter, the window) through <see cref="TextBlock.IsTextTrimmedChanged"/>.
/// </summary>
public static class TextTrimmingToolTip
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TextTrimmingToolTip), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    /// <summary>Code-built text: the same as setting the attached property.</summary>
    public static TextBlock Enable(TextBlock tb)
    {
        SetIsEnabled(tb, true);
        return tb;
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.IsTextTrimmedChanged -= Tb_IsTextTrimmedChanged;
        if (e.NewValue is not true) { ToolTipService.SetToolTip(tb, null); return; }
        if (tb.TextTrimming == TextTrimming.None) tb.TextTrimming = TextTrimming.CharacterEllipsis;
        if (tb.TextWrapping != TextWrapping.NoWrap && tb.MaxLines == 0) tb.TextWrapping = TextWrapping.NoWrap;
        tb.IsTextTrimmedChanged += Tb_IsTextTrimmedChanged;
        if (tb.GetValue(WatchingTextProperty) is not true)
        {
            // A new text that is still trimmed does not raise IsTextTrimmedChanged: refresh the tooltip text too.
            tb.SetValue(WatchingTextProperty, true);
            tb.RegisterPropertyChangedCallback(TextBlock.TextProperty, (s, _) => { if (GetIsEnabled(s)) Update((TextBlock)s); });
        }
        Update(tb);
    }

    private static readonly DependencyProperty WatchingTextProperty = DependencyProperty.RegisterAttached(
        "WatchingText", typeof(bool), typeof(TextTrimmingToolTip), new PropertyMetadata(false));

    private static void Tb_IsTextTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args) => Update(sender);

    private static void Update(TextBlock tb) => ToolTipService.SetToolTip(tb, tb.IsTextTrimmed && !string.IsNullOrEmpty(tb.Text) ? tb.Text : null);
}
