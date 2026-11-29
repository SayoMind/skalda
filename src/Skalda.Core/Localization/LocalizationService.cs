using System.Globalization;
using System.Text.Json;

namespace Skalda.Core.Localization;

/// <summary>
/// Dictionary-backed <see cref="ILocalizationService"/>. Dictionaries are embedded JSON files
/// (<c>Localization/Strings/&lt;tag&gt;.json</c>): plain keys map to strings, plural keys map to an object
/// with CLDR categories (<c>one</c>, <c>few</c>, <c>many</c>, <c>other</c> …). en-US is the fallback for missing keys.
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    public const string FallbackTag = "en-US";
    public const string Auto = "auto";

    public static readonly IReadOnlyList<LanguageInfo> SupportedLanguages =
    [
        new("en-US", "English", "English"),
        new("ru-RU", "Русский", "Russian"),
        new("zh-CN", "简体中文", "Chinese (Simplified)"),
        new("es-ES", "Español", "Spanish"),
        new("de-DE", "Deutsch", "German"),
        new("fr-FR", "Français", "French"),
        new("ja-JP", "日本語", "Japanese"),
        new("ko-KR", "한국어", "Korean"),
        new("pt-BR", "Português (Brasil)", "Portuguese (Brazil)"),
        new("ar-SA", "العربية", "Arabic", IsRightToLeft: true),
        new("tr-TR", "Türkçe", "Turkish"),
        new("it-IT", "Italiano", "Italian"),
    ];

    private sealed record Strings(Dictionary<string, string> Plain, Dictionary<string, Dictionary<string, string>> Plurals);

    private static readonly Dictionary<string, Strings> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    private readonly Strings _fallback;
    private Strings _current;
    private CultureInfo _culture = CultureInfo.GetCultureInfo("en-US");
    private LanguageInfo _language = SupportedLanguages[0];

    public LocalizationService(string? tagOrAuto = FallbackTag)
    {
        _fallback = Load(FallbackTag);
        _current = _fallback;
        SetLanguage(tagOrAuto);
    }

    public event EventHandler? LanguageChanged;

    public string LanguageTag => _language.Tag;
    public CultureInfo Culture => _culture;
    public bool IsRightToLeft => _language.IsRightToLeft;
    public IReadOnlyList<LanguageInfo> Languages => SupportedLanguages;

    public void SetLanguage(string? tagOrAuto)
    {
        var tag = string.IsNullOrWhiteSpace(tagOrAuto) || tagOrAuto.Equals(Auto, StringComparison.OrdinalIgnoreCase)
            ? DetectSystemLanguage()
            : Resolve(tagOrAuto);
        var next = SupportedLanguages.First(l => l.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase));
        var changed = !ReferenceEquals(next, _language);
        _language = next;
        _current = Load(next.Tag);
        _culture = CreateCulture(next.Tag);
        if (changed) RaiseLanguageChanged();
    }

    /// <summary>
    /// Every listener is called on its own: one that throws is logged and the others still run, so a broken view can never
    /// leave the interface half translated (or take the app down from inside a click handler).
    /// </summary>
    private void RaiseLanguageChanged()
    {
        if (LanguageChanged is not { } handlers) return;
        foreach (EventHandler h in handlers.GetInvocationList())
        {
            try { h(this, EventArgs.Empty); }
            catch (Exception ex)
            {
                Diagnostics.Log.Error($"A language-change listener failed ({h.Method.DeclaringType?.Name}.{h.Method.Name}) while switching to {_language.Tag}", ex);
            }
        }
    }

    public string DetectSystemLanguage(CultureInfo? culture = null) => Resolve((culture ?? CultureInfo.CurrentUICulture).Name);

    /// <summary>Maps any culture name to a supported tag: exact match, then same language (zh-TW → zh-CN, pt-PT → pt-BR), else en-US.</summary>
    public static string Resolve(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName)) return FallbackTag;
        var exact = SupportedLanguages.FirstOrDefault(l => l.Tag.Equals(cultureName, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact.Tag;
        var lang = cultureName.Split('-', '_')[0];
        return SupportedLanguages.FirstOrDefault(l => l.Tag.StartsWith(lang + "-", StringComparison.OrdinalIgnoreCase))?.Tag ?? FallbackTag;
    }

    public string this[string key] =>
        _current.Plain.TryGetValue(key, out var s) ? s
        : _fallback.Plain.TryGetValue(key, out s) ? s
        : key;

    public string Get(string key, params object?[] args)
    {
        var template = this[key];
        if (args.Length == 0) return template;
        try { return string.Format(_culture, template, args); }
        catch (FormatException) { return template; }
    }

    public string Plural(string key, long count)
    {
        var forms = _current.Plurals.GetValueOrDefault(key) ?? _fallback.Plurals.GetValueOrDefault(key);
        if (forms is null) return key;
        var category = PluralRules.Name(PluralRules.Select(_language.Tag, count));
        var template = forms.GetValueOrDefault(category) ?? forms.GetValueOrDefault("other") ?? forms.Values.First();
        try { return string.Format(_culture, template, count.ToString("N0", _culture)); }
        catch (FormatException) { return template; }
    }

    public string FormatNumber(double value, string? format = null) => value.ToString(format ?? "N0", _culture);

    public string FormatDate(DateTime value, DateStyle style = DateStyle.Short)
    {
        var f = _culture.DateTimeFormat;
        return style switch
        {
            DateStyle.Short => value.ToString(f.ShortDatePattern, _culture),
            DateStyle.Long => value.ToString(f.LongDatePattern, _culture),
            DateStyle.LongNoWeekday => value.ToString(WithoutWeekday(f.LongDatePattern), _culture),
            DateStyle.Medium => value.ToString(Abbreviate(WithoutWeekday(f.LongDatePattern)), _culture),
            DateStyle.MediumDateTime => value.ToString(Abbreviate(WithoutWeekday(f.LongDatePattern)) + " " + f.ShortTimePattern, _culture),
            DateStyle.MonthYear => value.ToString(f.YearMonthPattern, _culture),
            DateStyle.DayMonth => value.ToString(f.MonthDayPattern, _culture),
            DateStyle.DayMonthShort => value.ToString(Abbreviate(f.MonthDayPattern), _culture),
            DateStyle.Time => value.ToString(f.ShortTimePattern, _culture),
            _ => value.ToString(f.ShortDatePattern + " " + f.ShortTimePattern, _culture),
        };
    }

    private static string WithoutWeekday(string pattern)
    {
        // "dddd, MMMM d, yyyy" -> "MMMM d, yyyy"; "yyyy年M月d日dddd" -> "yyyy年M月d日"; "dddd، d MMMM yyyy" -> "d MMMM yyyy"
        var rx = System.Text.RegularExpressions.Regex.Replace(pattern, @"^d{3,4}[\s,،.]*", "");
        if (rx != pattern) return rx.Trim();
        rx = System.Text.RegularExpressions.Regex.Replace(pattern, @"[\s,،.]*d{3,4}$", "");
        if (rx != pattern) return rx.Trim();
        return System.Text.RegularExpressions.Regex.Replace(pattern, @"[\s,،]*d{3,4}[\s,،]*", " ").Trim();
    }

    private static string Abbreviate(string pattern) => pattern.Replace("MMMM", "MMM");

    public string FormatFileSize(long bytes)
    {
        string[] units = ["unit.kb", "unit.mb", "unit.gb", "unit.tb"];
        if (bytes < 1024) return Get("unit.bytes", bytes);
        double v = bytes; var i = -1;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return v.ToString("0.#", _culture) + " " + this[units[i]];
    }

    private static CultureInfo CreateCulture(string tag)
    {
        var c = (CultureInfo)CultureInfo.GetCultureInfo(tag).Clone();
        // Hijri is the default calendar of ar-SA; the Gregorian one is what people expect in a notes app.
        if (c.DateTimeFormat.Calendar is not GregorianCalendar)
        {
            var greg = c.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() ?? new GregorianCalendar();
            c.DateTimeFormat.Calendar = greg;
        }
        return CultureInfo.ReadOnly(c);
    }

    private static Strings Load(string tag)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(tag, out var cached)) return cached;
            var d = Parse(ReadResource(tag), tag);
            Cache[tag] = d;
            return d;
        }
    }

    private static string ReadResource(string tag)
    {
        var asm = typeof(LocalizationService).Assembly;
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith($".{tag}.json", StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidOperationException($"Missing language dictionary '{tag}'.");
        using var s = asm.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    private static Strings Parse(string json, string tag)
    {
        var plain = new Dictionary<string, string>(StringComparer.Ordinal);
        var plurals = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.String) plain[p.Name] = p.Value.GetString() ?? "";
            else if (p.Value.ValueKind == JsonValueKind.Object)
                plurals[p.Name] = p.Value.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetString() ?? "", StringComparer.Ordinal);
            else throw new InvalidOperationException($"{tag}: key '{p.Name}' must be a string or a plural object.");
        }
        return new Strings(plain, plurals);
    }

    /// <summary>Raw dictionary of a language (plain keys and plural forms). Used by the dictionary consistency test.</summary>
    public static (IReadOnlyDictionary<string, string> Plain, IReadOnlyDictionary<string, Dictionary<string, string>> Plurals) Inspect(string tag)
    {
        var d = Load(tag);
        return (d.Plain, d.Plurals);
    }
}

/// <summary>
/// Ambient access for code that has no service instance at hand (view-model helpers, static catalogs).
/// The app sets <see cref="Service"/> once at startup; before that (and in tests) it is an en-US service.
/// </summary>
public static class L
{
    private static ILocalizationService _service = new LocalizationService(LocalizationService.FallbackTag);
    public static ILocalizationService Service { get => _service; set => _service = value ?? throw new ArgumentNullException(nameof(value)); }
    public static string T(string key) => _service[key];
    public static string T(string key, params object?[] args) => _service.Get(key, args);
    public static string Plural(string key, long count) => _service.Plural(key, count);
}
