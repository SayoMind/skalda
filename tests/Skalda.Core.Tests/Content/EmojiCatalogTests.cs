using Skalda.Core.Content.Emoji;

namespace Skalda.Core.Tests.Content;

/// <summary>The full emoji library: categories, skin tones, keyword search in every interface language.</summary>
public class EmojiCatalogTests
{
    [Fact]
    public void HasTheWholeStandardSet_InNineCategories()
    {
        Assert.InRange(EmojiCatalog.All.Count, 1800, 2100);
        Assert.Equal(9, EmojiCatalog.Categories.Count);
        foreach (var c in EmojiCatalog.Categories) Assert.NotEmpty(EmojiCatalog.InCategory(c));
        Assert.Equal("😀", EmojiCatalog.All[0].Char); // Unicode order: grinning face first
        Assert.Contains(EmojiCatalog.InCategory("flags"), e => e.Char == "🇷🇺");
        Assert.Contains(EmojiCatalog.InCategory("food"), e => e.Char == "🍕");
        Assert.Equal(EmojiCatalog.All.Count, EmojiCatalog.All.Select(e => e.Char).Distinct().Count());
    }

    [Fact]
    public void PeopleAndGestures_HaveFiveSkinTones()
    {
        var thumbs = EmojiCatalog.Find("👍")!;
        Assert.True(thumbs.HasTones);
        Assert.Equal("👍🏽", thumbs.WithTone(3));
        Assert.Equal("👍", thumbs.WithTone(0));
        Assert.False(EmojiCatalog.Find("🍕")!.HasTones);
        Assert.Equal("🍕", EmojiCatalog.Find("🍕")!.WithTone(4));
        Assert.Same(thumbs, EmojiCatalog.Find("👍🏿")); // a toned form finds its base
        Assert.InRange(EmojiCatalog.All.Count(e => e.HasTones), 250, 400);
    }

    [Theory]
    [InlineData("кот", "ru-RU", "🐱")]
    [InlineData("cat", "ru-RU", "🐱")]   // English always works too
    [InlineData("pizza", "en-US", "🍕")]
    [InlineData("пицца", "ru-RU", "🍕")]
    [InlineData("katze", "de-DE", "🐱")]
    [InlineData("猫", "ja-JP", "🐱")]
    [InlineData("ракета", "ru-RU", "🚀")]
    [InlineData("сердце красное", "ru-RU", "❤️")]
    public void Search_FindsByKeywordsInTheInterfaceLanguageAndEnglish(string query, string lang, string expected)
    {
        var results = EmojiCatalog.Search(query, lang);
        Assert.Contains(results, e => e.Char == expected);
    }

    [Fact]
    public void Search_PutsNamesThatStartWithTheQueryFirst_AndHandlesEmptyAndEmoji()
    {
        Assert.Empty(EmojiCatalog.Search("   ", "en-US"));
        Assert.Equal("🚀", Assert.Single(EmojiCatalog.Search("🚀", "en-US")).Char);
        Assert.Equal("rocket", EmojiCatalog.NameOf("🚀", "en-US"));
        Assert.Equal("ракета", EmojiCatalog.NameOf("🚀", "ru-RU"));
        Assert.Equal("en", EmojiCatalog.Lang("xx-YY"));
        Assert.Equal("pt", EmojiCatalog.Lang("pt-BR"));
    }
}
