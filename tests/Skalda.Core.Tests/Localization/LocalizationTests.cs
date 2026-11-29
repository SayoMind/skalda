using System.Globalization;
using System.Text.RegularExpressions;
using Skalda.Core.Localization;

namespace Skalda.Core.Tests.Localization;

/// <summary>Every dictionary must be complete: same keys as en-US in all 12 languages, no empty values, correct plural forms.</summary>
public class DictionaryTests
{
    private static readonly string[] Tags = LocalizationService.SupportedLanguages.Select(l => l.Tag).ToArray();

    public static IEnumerable<object[]> AllTags() => Tags.Select(t => new object[] { t });

    [Fact]
    public void TwelveLanguagesAreSupported()
    {
        Assert.Equal(12, Tags.Length);
        foreach (var expected in new[] { "ru-RU", "en-US", "zh-CN", "es-ES", "de-DE", "fr-FR", "ja-JP", "ko-KR", "pt-BR", "ar-SA", "tr-TR", "it-IT" })
            Assert.Contains(expected, Tags);
    }

    [Theory, MemberData(nameof(AllTags))]
    public void Dictionary_HasExactlyTheKeysOfEnglish(string tag)
    {
        var (enPlain, enPlurals) = LocalizationService.Inspect("en-US");
        var (plain, plurals) = LocalizationService.Inspect(tag);

        Assert.Empty(enPlain.Keys.Except(plain.Keys));
        Assert.Empty(plain.Keys.Except(enPlain.Keys));
        Assert.Empty(enPlurals.Keys.Except(plurals.Keys));
        Assert.Empty(plurals.Keys.Except(enPlurals.Keys));
    }

    [Theory, MemberData(nameof(AllTags))]
    public void Dictionary_HasNoEmptyKeysOrValues(string tag)
    {
        var (plain, plurals) = LocalizationService.Inspect(tag);
        Assert.All(plain, kv =>
        {
            Assert.False(string.IsNullOrWhiteSpace(kv.Key), "empty key");
            Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"{tag}: '{kv.Key}' is empty");
        });
        Assert.All(plurals, kv =>
        {
            Assert.False(string.IsNullOrWhiteSpace(kv.Key), "empty plural key");
            Assert.All(kv.Value, f => Assert.False(string.IsNullOrWhiteSpace(f.Value), $"{tag}: '{kv.Key}.{f.Key}' is empty"));
        });
    }

    [Theory, MemberData(nameof(AllTags))]
    public void Placeholders_MatchEnglish(string tag)
    {
        var (enPlain, _) = LocalizationService.Inspect("en-US");
        var (plain, _) = LocalizationService.Inspect(tag);
        var rx = new Regex(@"\{\d+\}");
        foreach (var (key, en) in enPlain)
        {
            var expected = rx.Matches(en).Select(m => m.Value).OrderBy(x => x).ToArray();
            var actual = rx.Matches(plain[key]).Select(m => m.Value).OrderBy(x => x).ToArray();
            Assert.True(expected.SequenceEqual(actual), $"{tag}: '{key}' placeholders {string.Join(",", actual)} != {string.Join(",", expected)}");
        }
    }

    [Theory, MemberData(nameof(AllTags))]
    public void PluralEntries_HaveTheCategoriesOfTheLanguage(string tag)
    {
        var (_, plurals) = LocalizationService.Inspect(tag);
        var required = PluralRules.RequiredCategories(tag).Select(PluralRules.Name).OrderBy(x => x).ToArray();
        foreach (var (key, forms) in plurals)
            Assert.True(required.SequenceEqual(forms.Keys.OrderBy(x => x)), $"{tag}: '{key}' has {string.Join(",", forms.Keys)}, needs {string.Join(",", required)}");
    }

    [Theory, MemberData(nameof(AllTags))]
    public void EveryLanguage_LoadsAndFormatsPlurals(string tag)
    {
        var svc = new LocalizationService(tag);
        Assert.Equal(tag, svc.LanguageTag);
        foreach (var n in new long[] { 0, 1, 2, 3, 5, 11, 21, 22, 100 })
        {
            var s = svc.Plural("count.pages", n);
            Assert.False(string.IsNullOrWhiteSpace(s));
            Assert.DoesNotContain("count.pages", s);
        }
    }
}

public class PluralTests
{
    [Theory]
    [InlineData(1, "1 page"), InlineData(2, "2 pages"), InlineData(5, "5 pages"), InlineData(0, "0 pages")]
    public void English(long n, string expected) => Assert.Equal(expected, new LocalizationService("en-US").Plural("count.pages", n));

    [Theory]
    [InlineData(1, "1 страница"), InlineData(2, "2 страницы"), InlineData(5, "5 страниц"), InlineData(11, "11 страниц"),
     InlineData(21, "21 страница"), InlineData(22, "22 страницы"), InlineData(25, "25 страниц"), InlineData(112, "112 страниц")]
    public void Russian(long n, string expected) => Assert.Equal(expected, new LocalizationService("ru-RU").Plural("count.pages", n));

    [Theory]
    [InlineData(1, PluralCategory.One), InlineData(2, PluralCategory.Few), InlineData(4, PluralCategory.Few), InlineData(5, PluralCategory.Many),
     InlineData(11, PluralCategory.Many), InlineData(12, PluralCategory.Many), InlineData(21, PluralCategory.One), InlineData(24, PluralCategory.Few), InlineData(100, PluralCategory.Many)]
    public void RussianCategories(long n, PluralCategory expected) => Assert.Equal(expected, PluralRules.Select("ru-RU", n));

    [Theory]
    [InlineData(0, PluralCategory.Zero), InlineData(1, PluralCategory.One), InlineData(2, PluralCategory.Two), InlineData(3, PluralCategory.Few),
     InlineData(10, PluralCategory.Few), InlineData(11, PluralCategory.Many), InlineData(99, PluralCategory.Many), InlineData(100, PluralCategory.Other), InlineData(102, PluralCategory.Other)]
    public void ArabicCategories(long n, PluralCategory expected) => Assert.Equal(expected, PluralRules.Select("ar-SA", n));

    [Theory]
    [InlineData("ja-JP"), InlineData("zh-CN"), InlineData("ko-KR")]
    public void AsianLanguagesHaveASingleForm(string tag)
    {
        foreach (var n in new long[] { 0, 1, 2, 5, 100 }) Assert.Equal(PluralCategory.Other, PluralRules.Select(tag, n));
    }

    [Theory]
    [InlineData("fr-FR", 0, PluralCategory.One), InlineData("fr-FR", 1, PluralCategory.One), InlineData("fr-FR", 2, PluralCategory.Other),
     InlineData("pt-BR", 0, PluralCategory.One), InlineData("de-DE", 0, PluralCategory.Other), InlineData("de-DE", 1, PluralCategory.One)]
    public void FrenchPortugueseGermanic(string tag, long n, PluralCategory expected) => Assert.Equal(expected, PluralRules.Select(tag, n));

    [Fact]
    public void FormatsTheCountWithTheCulture()
    {
        Assert.Equal("1,234 pages", new LocalizationService("en-US").Plural("count.pages", 1234));
    }
}

public class ServiceTests
{
    [Fact]
    public void SetLanguage_RaisesEventOnlyOnChange_AndSwitchesText()
    {
        var svc = new LocalizationService("en-US");
        var raised = 0;
        svc.LanguageChanged += (_, _) => raised++;

        svc.SetLanguage("en-US");
        Assert.Equal(0, raised);
        Assert.Equal("Settings", svc["common.settings"]);

        svc.SetLanguage("ru-RU");
        Assert.Equal(1, raised);
        Assert.Equal("Настройки", svc["common.settings"]);
        Assert.Equal("ru-RU", svc.LanguageTag);
    }

    [Theory]
    [InlineData("ru", "ru-RU"), InlineData("ru-RU", "ru-RU"), InlineData("zh-TW", "zh-CN"), InlineData("zh-Hans-CN", "zh-CN"),
     InlineData("pt-PT", "pt-BR"), InlineData("es-MX", "es-ES"), InlineData("de-AT", "de-DE"), InlineData("ar-EG", "ar-SA"),
     InlineData("en-GB", "en-US"), InlineData("sv-SE", "en-US"), InlineData("", "en-US"), InlineData(null, "en-US")]
    public void SystemLanguage_IsMappedToTheClosestSupportedOne(string? culture, string expected) =>
        Assert.Equal(expected, LocalizationService.Resolve(culture));

    [Fact]
    public void Auto_FollowsTheSystemLanguage()
    {
        var svc = new LocalizationService("en-US");
        Assert.Equal("de-DE", svc.DetectSystemLanguage(new CultureInfo("de-AT")));
        svc.SetLanguage(LocalizationService.Auto);
        Assert.Equal(LocalizationService.Resolve(CultureInfo.CurrentUICulture.Name), svc.LanguageTag);
    }

    [Fact]
    public void Arabic_IsRightToLeft_OthersAreNot()
    {
        foreach (var l in LocalizationService.SupportedLanguages)
            Assert.Equal(l.Tag == "ar-SA", new LocalizationService(l.Tag).IsRightToLeft);
    }

    [Fact]
    public void MissingKey_ReturnsTheKey_AndNeverThrows()
    {
        var svc = new LocalizationService("ru-RU");
        Assert.Equal("no.such.key", svc["no.such.key"]);
        Assert.Equal("no.such.key", svc.Plural("no.such.key", 3));
    }

    [Fact]
    public void Get_FillsPlaceholders()
    {
        Assert.Equal("Could not undo/redo: boom", new LocalizationService("en-US").Get("error.undoRedo", "boom"));
        Assert.Equal("Не удалось отменить или повторить: бум", new LocalizationService("ru-RU").Get("error.undoRedo", "бум"));
    }

    [Fact]
    public void Dates_AndNumbers_FollowTheLanguage()
    {
        var d = new DateTime(2026, 11, 23, 14, 5, 0);
        Assert.Equal("November 23, 2026", new LocalizationService("en-US").FormatDate(d, DateStyle.LongNoWeekday));
        Assert.Equal("Nov 23, 2026", new LocalizationService("en-US").FormatDate(d, DateStyle.Medium));
        Assert.Equal("Nov 23, 2026 2:05 PM", new LocalizationService("en-US").FormatDate(d, DateStyle.MediumDateTime));
        Assert.Contains("2026", new LocalizationService("ru-RU").FormatDate(d, DateStyle.Long));
        Assert.Contains("ноября", new LocalizationService("ru-RU").FormatDate(d, DateStyle.LongNoWeekday));
        Assert.Equal("1,234,567", new LocalizationService("en-US").FormatNumber(1234567));
        Assert.Equal("1.234.567", new LocalizationService("de-DE").FormatNumber(1234567));
    }

    [Fact]
    public void ArabicDates_AreGregorian()
    {
        var s = new LocalizationService("ar-SA").FormatDate(new DateTime(2026, 11, 23), DateStyle.Short);
        Assert.Contains("2026", s);
    }

    [Fact]
    public void FileSizes_AreFormatted()
    {
        var en = new LocalizationService("en-US");
        Assert.Equal("512 B", en.FormatFileSize(512));
        Assert.Equal("1.5 KB", en.FormatFileSize(1536));
        Assert.Equal("2 MB", en.FormatFileSize(2 * 1024 * 1024));
        Assert.Equal("1,5 КБ", new LocalizationService("ru-RU").FormatFileSize(1536));
    }

    [Fact]
    public void LanguageSearch_FindsByNativeNameEnglishNameAndTag()
    {
        var langs = LocalizationService.SupportedLanguages;
        Assert.Contains(langs, l => l.Tag == "ru-RU" && l.Matches("рус"));
        Assert.Contains(langs, l => l.Tag == "ja-JP" && l.Matches("japan"));
        Assert.Contains(langs, l => l.Tag == "pt-BR" && l.Matches("pt-br"));
        Assert.Contains(langs, l => l.Tag == "zh-CN" && l.Matches("简体"));
        Assert.Equal(12, langs.Count(l => l.Matches("")));
        Assert.DoesNotContain(langs, l => l.Matches("klingon"));
    }
}
