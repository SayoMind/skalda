using System.Text.Json;
using System.Text.RegularExpressions;
using Skalda.Core.Localization;

namespace Skalda.Core.Tests.Localization;

/// <summary>
/// Every language is complete: besides having every key (LocalizationTests), no non-English dictionary keeps an English
/// phrase by accident. A text identical to en-US counts as untranslated unless it only has international terms (Skalda, OK,
/// SQLite, SID, PIN, Email, URL, Windows…), acronyms (KB, FAQ, WCAG) or no letters, or it is listed in
/// <c>identical-by-design.json</c> (words that are the same in that language, formula keywords, a sample host name).
/// </summary>
public partial class LocalizationCompletenessTests
{
    private static readonly HashSet<string> International = new(StringComparer.OrdinalIgnoreCase)
    {
        "skalda", "ok", "sqlite", "sid", "pin", "email", "e-mail", "url", "windows", "upn", "fts5", "html", "markdown", "notion",
        "csv", "json", "pdf", "zip", "mica", "mica alt", "acrylic", "ldap", "kerberos", "ntlm", "dpapi", "ed25519", "samba",
        "active directory", "oklch", "tex", "id", "api", "ai", "lan", "utc", "wal", "gif", "png", "jpg", "webp", "telegram",
    };

    public static IEnumerable<object[]> Languages() =>
        LocalizationService.SupportedLanguages.Where(l => l.Tag != LocalizationService.FallbackTag).Select(l => new object[] { l.Tag });

    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Placeholder();
    [GeneratedRegex("[^A-Za-z]+")] private static partial Regex NonLatin();

    /// <summary>The same rule as tools/untranslated.py.</summary>
    internal static bool LooksUntranslated(string english, string? translated)
    {
        if (translated != english) return false;
        var letters = NonLatin().Replace(Placeholder().Replace(english, " "), " ").Trim();
        if (letters.Length == 0 || International.Contains(letters)) return false;
        return letters.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(w => !w.All(char.IsUpper) && !International.Contains(w));
    }

    private static Dictionary<string, HashSet<string>> IdenticalByDesign()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Localization", "identical-by-design.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("languages").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(e => e.GetString()!).ToHashSet());
    }

    [Theory, MemberData(nameof(Languages))]
    public void NoEnglishPhraseIsLeftUntranslated(string tag)
    {
        var (en, _) = LocalizationService.Inspect("en-US");
        var (dict, _) = LocalizationService.Inspect(tag);
        var allowed = IdenticalByDesign().GetValueOrDefault(tag) ?? [];
        var leftovers = en.Where(kv => LooksUntranslated(kv.Value, dict.GetValueOrDefault(kv.Key)) && !allowed.Contains(kv.Key))
            .Select(kv => $"{kv.Key} = {kv.Value}").ToList();
        Assert.True(leftovers.Count == 0, $"{tag}: {leftovers.Count} English text(s) left:\n" + string.Join("\n", leftovers.Take(40)));
    }

    [Theory, MemberData(nameof(Languages))]
    public void TheIdenticalByDesignList_HasNoStaleEntries(string tag)
    {
        var (en, _) = LocalizationService.Inspect("en-US");
        var (dict, _) = LocalizationService.Inspect(tag);
        foreach (var key in IdenticalByDesign().GetValueOrDefault(tag) ?? [])
        {
            Assert.True(en.ContainsKey(key), $"{tag}: {key} is not a key any more");
            Assert.True(dict.GetValueOrDefault(key) == en[key], $"{tag}: {key} is translated now; remove it from identical-by-design.json");
        }
    }

    [Theory, MemberData(nameof(Languages))]
    public void PlaceholdersAreKept(string tag)
    {
        var (en, _) = LocalizationService.Inspect("en-US");
        var (dict, _) = LocalizationService.Inspect(tag);
        var broken = en.Where(kv => dict.TryGetValue(kv.Key, out var t) &&
                Placeholder().Matches(kv.Value).Select(m => m.Value).Order().SequenceEqual(Placeholder().Matches(t).Select(m => m.Value).Order()) is false)
            .Select(kv => kv.Key).ToList();
        Assert.True(broken.Count == 0, $"{tag}: placeholders differ in {string.Join(", ", broken)}");
    }

    [Theory]
    [InlineData("Search", "Search", true)]
    [InlineData("Search", "Поиск", false)]
    [InlineData("OK", "OK", false)]
    [InlineData("{0} KB", "{0} KB", false)]
    [InlineData("SQLite {0} · FTS5", "SQLite {0} · FTS5", false)]
    [InlineData("Open Windows settings", "Open Windows settings", true)]
    public void TheRuleItself(string en, string translated, bool untranslated) =>
        Assert.Equal(untranslated, LooksUntranslated(en, translated));
}
