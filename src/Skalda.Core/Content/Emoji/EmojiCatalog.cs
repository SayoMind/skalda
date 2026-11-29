using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Skalda.Core.Content.Emoji;

/// <summary>One emoji: its default form, its category and (for people and gestures) the five skin-tone forms.</summary>
public sealed record EmojiEntry(string Char, string Category, IReadOnlyList<string>? Tones)
{
    public bool HasTones => Tones is { Count: 5 };

    /// <summary>The form for a skin tone (0 = default yellow, 1–5 = light … dark).</summary>
    public string WithTone(int tone) => tone is >= 1 and <= 5 && HasTones ? Tones![tone - 1] : Char;
}

/// <summary>
/// Every standard Unicode emoji that the Windows 11 emoji font shows (the RGI set up to Emoji 15.1, ~1,900), in the
/// order of the Unicode emoji list, grouped into nine categories, with skin tones and CLDR names/keywords in all 12
/// interface languages. Built from the official Unicode data by <c>tools/build-emoji.py</c>; loaded lazily.
/// </summary>
public static class EmojiCatalog
{
    /// <summary>Category ids in display order (Smileys, People, Animals, Food, Activities, Travel, Objects, Symbols, Flags).</summary>
    public static readonly IReadOnlyList<string> Categories = ["smileys", "people", "animals", "food", "activities", "travel", "objects", "symbols", "flags"];

    private static readonly Lazy<IReadOnlyList<EmojiEntry>> _all = new(LoadAll);
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> _keywords = [];
    private static readonly object _lock = new();

    public static IReadOnlyList<EmojiEntry> All => _all.Value;

    public static IEnumerable<EmojiEntry> InCategory(string category) => All.Where(e => e.Category == category);

    public static EmojiEntry? Find(string emoji)
    {
        var bare = emoji.Replace("️", "");
        return All.FirstOrDefault(e => e.Char == emoji || e.Char.Replace("️", "") == bare || (e.Tones?.Contains(emoji) ?? false));
    }

    /// <summary>The CLDR name of an emoji in a language (falls back to English).</summary>
    public static string NameOf(string emoji, string languageTag)
    {
        var e = Find(emoji);
        if (e is null) return "";
        var kw = Keywords(Lang(languageTag)).GetValueOrDefault(e.Char) ?? Keywords("en").GetValueOrDefault(e.Char) ?? "";
        return kw.Split('|')[0];
    }

    /// <summary>
    /// Emoji whose name or keywords match every word of the query, in the interface language and in English (so
    /// "кот", "cat" and "😺" all work). Names that start with the query come first.
    /// </summary>
    public static IReadOnlyList<EmojiEntry> Search(string query, string languageTag, int limit = 200)
    {
        var words = query.Trim().ToLower(CultureInfo.InvariantCulture).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        if (Find(query.Trim()) is { } exact) return [exact];
        var lang = Lang(languageTag);
        var local = Keywords(lang);
        var english = lang == "en" ? local : Keywords("en");
        var results = new List<(EmojiEntry Entry, int Score)>();
        foreach (var e in All)
        {
            var text = ((local.GetValueOrDefault(e.Char) ?? "") + "|" + (english.GetValueOrDefault(e.Char) ?? "")).ToLower(CultureInfo.InvariantCulture);
            if (!words.All(w => text.Contains(w, StringComparison.Ordinal))) continue;
            var parts = text.Split('|');
            var score = parts[0].StartsWith(words[0], StringComparison.Ordinal) ? 0
                : parts.Any(p => p.StartsWith(words[0], StringComparison.Ordinal)) ? 1 : 2;
            results.Add((e, score));
        }
        return results.OrderBy(r => r.Score).Take(limit).Select(r => r.Entry).ToList();
    }

    /// <summary>The CLDR language for an interface tag (ru-RU → ru, zh-CN → zh, pt-BR → pt).</summary>
    public static string Lang(string languageTag)
    {
        var two = languageTag.Split('-')[0].ToLowerInvariant();
        return two is "en" or "ru" or "zh" or "es" or "de" or "fr" or "ja" or "ko" or "pt" or "ar" or "tr" or "it" ? two : "en";
    }

    public static IReadOnlyDictionary<string, string> Keywords(string lang)
    {
        lock (_lock)
        {
            if (_keywords.TryGetValue(lang, out var cached)) return cached;
            var map = Read<Dictionary<string, string>>($"Skalda.Core.Emoji.emoji-kw.{lang}.json.gz") ?? [];
            _keywords[lang] = map;
            return map;
        }
    }

    private sealed class Data
    {
        public List<string> categories { get; set; } = [];
        public List<JsonElement> items { get; set; } = [];
    }

    private static IReadOnlyList<EmojiEntry> LoadAll()
    {
        var data = Read<Data>("Skalda.Core.Emoji.emoji.json.gz") ?? new Data();
        var list = new List<EmojiEntry>(data.items.Count);
        foreach (var item in data.items)
        {
            var ch = item[0].GetString()!;
            var cat = data.categories[item[1].GetInt32()];
            IReadOnlyList<string>? tones = item[2].ValueKind == JsonValueKind.Array ? item[2].EnumerateArray().Select(t => t.GetString()!).ToList() : null;
            list.Add(new EmojiEntry(ch, cat, tones));
        }
        return list;
    }

    private static T? Read<T>(string resource)
    {
        using var s = typeof(EmojiCatalog).Assembly.GetManifestResourceStream(resource);
        if (s is null) return default;
        using var gz = new GZipStream(s, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(gz);
    }
}
