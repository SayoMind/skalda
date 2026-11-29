using System.Globalization;

namespace Skalda.Core.Localization;

/// <summary>One interface language: BCP-47 tag, native name (shown in the picker) and English name (searchable).</summary>
public sealed record LanguageInfo(string Tag, string NativeName, string EnglishName, bool IsRightToLeft = false)
{
    /// <summary>True if <paramref name="query"/> occurs in the tag, native name or English name (case-insensitive).</summary>
    public bool Matches(string query) =>
        string.IsNullOrWhiteSpace(query)
        || NativeName.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase)
        || EnglishName.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
        || Tag.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Short = numeric date; Long = with weekday; LongNoWeekday = "November 23, 2026"; Medium = abbreviated month, no weekday;
/// MediumDateTime = Medium plus time; MonthYear; DayMonth / DayMonthShort = "November 23" / "Nov 23"; Time; DateTime = Short plus time.
/// </summary>
public enum DateStyle { Short, Long, LongNoWeekday, Medium, MediumDateTime, MonthYear, DayMonth, DayMonthShort, Time, DateTime }

/// <summary>
/// All user-visible text, dates and number formats. Implemented in Core (no UI dependency); the UI layer binds to it
/// and re-applies text when <see cref="LanguageChanged"/> fires, so switching language needs no restart and keeps open tabs.
/// </summary>
public interface ILocalizationService
{
    /// <summary>Tag of the active language, always one of <see cref="Languages"/> (for example <c>ru-RU</c>).</summary>
    string LanguageTag { get; }
    CultureInfo Culture { get; }
    bool IsRightToLeft { get; }
    IReadOnlyList<LanguageInfo> Languages { get; }

    /// <summary>Raised after <see cref="SetLanguage"/> actually changed the language.</summary>
    event EventHandler? LanguageChanged;

    /// <summary>Activates <paramref name="tagOrAuto"/>; <c>auto</c> (or empty) follows the system language. Unknown tags fall back to the closest language.</summary>
    void SetLanguage(string? tagOrAuto);

    /// <summary>Picks the supported language closest to <paramref name="culture"/> (or the OS UI culture when null).</summary>
    string DetectSystemLanguage(CultureInfo? culture = null);

    /// <summary>The string for <paramref name="key"/>; a missing key returns the key itself (never throws).</summary>
    string this[string key] { get; }

    /// <summary>The string for <paramref name="key"/> with <c>string.Format</c> placeholders filled using the active culture.</summary>
    string Get(string key, params object?[] args);

    /// <summary>Plural form of <paramref name="key"/> chosen by the language's CLDR rule; <c>{0}</c> is the count.</summary>
    string Plural(string key, long count);

    string FormatNumber(double value, string? format = null);
    string FormatDate(DateTime value, DateStyle style = DateStyle.Short);
    string FormatFileSize(long bytes);
}
