using Skalda.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Skalda.UI.WinUI.Helpers;

/// <summary>
/// Localized text for XAML: <c>h:Loc.Text="shell.pages"</c>, <c>h:Loc.Content</c>, <c>h:Loc.Header</c>, <c>h:Loc.Placeholder</c>,
/// <c>h:Loc.Tooltip</c>, <c>h:Loc.AutomationName</c>. Each property holds a dictionary key. Elements are tracked weakly and
/// re-translated by <see cref="Refresh"/> when the language changes, so no restart is needed and no tab is touched.
/// </summary>
public static class Loc
{
    private enum Kind { Text, Content, Header, Placeholder, Tooltip, AutomationName }

    private static readonly List<(WeakReference<DependencyObject> Target, Kind Kind)> Registry = [];

    public static readonly DependencyProperty TextProperty = Register("Text", Kind.Text);
    public static readonly DependencyProperty ContentProperty = Register("Content", Kind.Content);
    public static readonly DependencyProperty HeaderProperty = Register("Header", Kind.Header);
    public static readonly DependencyProperty PlaceholderProperty = Register("Placeholder", Kind.Placeholder);
    public static readonly DependencyProperty TooltipProperty = Register("Tooltip", Kind.Tooltip);
    public static readonly DependencyProperty AutomationNameProperty = Register("AutomationName", Kind.AutomationName);

    public static string GetText(DependencyObject o) => (string)o.GetValue(TextProperty);
    public static void SetText(DependencyObject o, string v) => o.SetValue(TextProperty, v);
    public static string GetContent(DependencyObject o) => (string)o.GetValue(ContentProperty);
    public static void SetContent(DependencyObject o, string v) => o.SetValue(ContentProperty, v);
    public static string GetHeader(DependencyObject o) => (string)o.GetValue(HeaderProperty);
    public static void SetHeader(DependencyObject o, string v) => o.SetValue(HeaderProperty, v);
    public static string GetPlaceholder(DependencyObject o) => (string)o.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject o, string v) => o.SetValue(PlaceholderProperty, v);
    public static string GetTooltip(DependencyObject o) => (string)o.GetValue(TooltipProperty);
    public static void SetTooltip(DependencyObject o, string v) => o.SetValue(TooltipProperty, v);
    public static string GetAutomationName(DependencyObject o) => (string)o.GetValue(AutomationNameProperty);
    public static void SetAutomationName(DependencyObject o, string v) => o.SetValue(AutomationNameProperty, v);

    private static DependencyProperty Register(string name, Kind kind) =>
        DependencyProperty.RegisterAttached(name, typeof(string), typeof(Loc),
            new PropertyMetadata("", (d, e) => OnChanged(d, kind, (string)e.NewValue)));

    private static void OnChanged(DependencyObject d, Kind kind, string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        Apply(d, kind, key);
        lock (Registry) Registry.Add((new WeakReference<DependencyObject>(d), kind));
    }

    /// <summary>Re-applies every tracked key with the current language. Call on the UI thread.</summary>
    public static void Refresh()
    {
        List<(DependencyObject, Kind)> live = [];
        lock (Registry)
        {
            Registry.RemoveAll(r => !r.Target.TryGetTarget(out _));
            foreach (var (t, k) in Registry)
                if (t.TryGetTarget(out var d)) live.Add((d, k));
        }
        foreach (var (d, k) in live)
        {
            var key = (string)d.GetValue(PropertyFor(k));
            if (!string.IsNullOrEmpty(key)) Apply(d, k, key);
        }
    }

    private static DependencyProperty PropertyFor(Kind k) => k switch
    {
        Kind.Text => TextProperty, Kind.Content => ContentProperty, Kind.Header => HeaderProperty,
        Kind.Placeholder => PlaceholderProperty, Kind.Tooltip => TooltipProperty, _ => AutomationNameProperty,
    };

    private static void Apply(DependencyObject d, Kind kind, string key)
    {
        var text = L.T(key);
        switch (kind)
        {
            case Kind.Text:
                switch (d)
                {
                    case TextBlock tb: tb.Text = text; break;
                    case Run run: run.Text = text; break;
                    case MenuFlyoutItem mi: mi.Text = text; break;
                    case MenuFlyoutSubItem si: si.Text = text; break;
                    case TextBox box: box.Text = text; break;
                }
                break;
            case Kind.Content:
                if (d is ContentControl cc) cc.Content = text;
                break;
            case Kind.Header:
                switch (d)
                {
                    case TextBox tb: tb.Header = text; break;
                    case ToggleSwitch ts: ts.Header = text; break;
                    case ComboBox cb: cb.Header = text; break;
                    case NumberBox nb: nb.Header = text; break;
                    case Slider sl: sl.Header = text; break;
                    case Expander ex: ex.Header = text; break;
                }
                break;
            case Kind.Placeholder:
                switch (d)
                {
                    case TextBox tb: tb.PlaceholderText = text; break;
                    case AutoSuggestBox ab: ab.PlaceholderText = text; break;
                    case ComboBox cb: cb.PlaceholderText = text; break;
                }
                break;
            case Kind.Tooltip:
                ToolTipService.SetToolTip(d, text);
                break;
            case Kind.AutomationName:
                AutomationProperties.SetName(d, text);
                break;
        }
    }
}
