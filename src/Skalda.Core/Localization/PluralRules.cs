namespace Skalda.Core.Localization;

public enum PluralCategory { Zero, One, Two, Few, Many, Other }

/// <summary>CLDR plural rules for the supported languages (integer counts).</summary>
public static class PluralRules
{
    public static PluralCategory Select(string languageTag, long n)
    {
        n = Math.Abs(n);
        var lang = languageTag.Split('-')[0].ToLowerInvariant();
        switch (lang)
        {
            case "ru":
            {
                var m10 = n % 10; var m100 = n % 100;
                if (m10 == 1 && m100 != 11) return PluralCategory.One;
                if (m10 is >= 2 and <= 4 && m100 is not (>= 12 and <= 14)) return PluralCategory.Few;
                return PluralCategory.Many;
            }
            case "ar":
            {
                if (n == 0) return PluralCategory.Zero;
                if (n == 1) return PluralCategory.One;
                if (n == 2) return PluralCategory.Two;
                var m100 = n % 100;
                if (m100 is >= 3 and <= 10) return PluralCategory.Few;
                if (m100 is >= 11 and <= 99) return PluralCategory.Many;
                return PluralCategory.Other;
            }
            case "fr" or "pt":
                return n <= 1 ? PluralCategory.One : PluralCategory.Other; // 0 and 1 are singular
            case "zh" or "ja" or "ko":
                return PluralCategory.Other;
            default: // en, de, es, it, tr
                return n == 1 ? PluralCategory.One : PluralCategory.Other;
        }
    }

    /// <summary>Categories a dictionary must provide for <paramref name="languageTag"/> (the dictionary test enforces this).</summary>
    public static IReadOnlyList<PluralCategory> RequiredCategories(string languageTag) =>
        languageTag.Split('-')[0].ToLowerInvariant() switch
        {
            "ru" => [PluralCategory.One, PluralCategory.Few, PluralCategory.Many, PluralCategory.Other],
            "ar" => [PluralCategory.Zero, PluralCategory.One, PluralCategory.Two, PluralCategory.Few, PluralCategory.Many, PluralCategory.Other],
            "zh" or "ja" or "ko" => [PluralCategory.Other],
            _ => [PluralCategory.One, PluralCategory.Other],
        };

    public static string Name(PluralCategory c) => c.ToString().ToLowerInvariant();
}
