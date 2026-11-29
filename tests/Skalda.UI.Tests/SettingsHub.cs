using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace Skalda.UI.Tests;

/// <summary>
/// Deterministic steps through the settings hub. The hub opens with a fade and a spring pop, and each category page slides in on a
/// spring (a XAML transform, so the bounds UI Automation reports move during ~0.3 s); the language list re-filters as the search text
/// arrives. The old tests clicked as soon as an element existed and sometimes hit it mid-move or while the list was still changing
/// (the three timing failures of the 0.4.0-alpha.1 run). These helpers wait for a state, never for a fixed time: the element exists,
/// is enabled, and its bounds (or the list's contents) read the same three times in a row.
/// </summary>
internal static class SettingsHub
{
    public static bool IsOpen(AppSession s) => s.Find("SettingsTitle") is not null;

    /// <summary>Bounds of an element as text (for <see cref="AppSession.WaitUntilStable"/>).</summary>
    private static string Bounds(AutomationElement e) => e.BoundingRectangle.ToString();

    /// <summary>Waits until an element exists, is enabled and has stopped moving; returns it.</summary>
    public static AutomationElement Settled(AppSession s, string automationId, double seconds = 10)
    {
        var e = s.ById(automationId, TimeSpan.FromSeconds(seconds));
        // enabled is enough: a control further down the page may be scrolled out of view (patterns work on it all the same)
        Assert.True(AppSession.WaitUntil(() => s.ById(automationId).IsEnabled, seconds), $"{automationId} is enabled");
        Assert.True(AppSession.WaitUntilStable(() => Bounds(s.ById(automationId)), seconds), $"{automationId} has settled");
        return s.ById(automationId);
    }

    /// <summary>Opens the hub with the sidebar button and waits until its menu stands still.</summary>
    public static void Open(AppSession s)
    {
        if (!IsOpen(s)) s.ById("SettingsButton").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => IsOpen(s)), "the settings hub opens");
        Settled(s, "SettingsNav");
    }

    /// <summary>
    /// Opens a category through the list's selection pattern (no pointer: nothing can be hit mid-animation) and waits until the page's
    /// <paramref name="marker"/> control has settled.
    /// </summary>
    public static void Category(AppSession s, string name, string marker)
    {
        Open(s);
        var nav = s.ById("SettingsNav");
        var item = Flaui.Retry(() => nav.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.ListItem))))
                   ?? Flaui.Retry(() => nav.FindFirstDescendant(cf => cf.ByName(name)));
        Assert.True(item is not null, $"category '{name}' is in the menu");
        var listItem = item!.ControlType == ControlType.ListItem ? item : item.Parent;
        if (listItem.Patterns.SelectionItem.IsSupported) listItem.Patterns.SelectionItem.Pattern.Select();
        else item.Click();
        Settled(s, marker);
    }

    /// <summary>
    /// Filters the language list through the text box's value pattern (the whole query at once, no keystrokes racing the filter), waits
    /// until the list shows the language and has stopped changing, then clicks it (its bounds no longer move).
    /// </summary>
    public static void PickLanguage(AppSession s, string query, string nativeName)
    {
        Open(s);
        var search = Settled(s, "LanguageSearch");
        search.Patterns.Value.Pattern.SetValue(query);
        Assert.True(AppSession.WaitUntil(() => s.ById("LanguageSearch").Patterns.Value.Pattern.Value.Value == query), "the query is in the box");
        string Items() => string.Join("|", s.ById("LanguageList").FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .Select(i => i.Name + "@" + i.BoundingRectangle));
        Assert.True(AppSession.WaitUntil(() => Items().Contains(nativeName, StringComparison.Ordinal)), $"{nativeName} is listed");
        Assert.True(AppSession.WaitUntilStable(Items), "the filtered list has settled");
        var item = s.ById("LanguageList").FindFirstDescendant(cf => cf.ByName(nativeName));
        Assert.NotNull(item);
        var row = item!.ControlType == ControlType.ListItem ? item : item.Parent;
        row.Click(); // the list raises ItemClick for a pointer click; its bounds were just read three times unchanged
    }

    /// <summary>Closes the hub with its close button and waits until it is gone.</summary>
    public static void Close(AppSession s)
    {
        s.ById("SettingsClose").AsButton().Invoke();
        Assert.True(AppSession.WaitUntil(() => !IsOpen(s)), "the hub closes");
    }
}
