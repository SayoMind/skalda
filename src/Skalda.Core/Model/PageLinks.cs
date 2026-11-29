using System.Text.RegularExpressions;

namespace Skalda.Core.Model;

/// <summary>
/// Links between pages: the <c>skalda://page/&lt;pageId&gt;</c> URI ("Copy link to page" puts it on the clipboard; pasting it into
/// a text block turns it into a live page mention) and the target of a <see cref="BlockTypes.LinkToPage"/> block.
/// </summary>
public static partial class PageLinks
{
    public const string UriPrefix = "skalda://page/";

    /// <summary>The URI of a page: <c>skalda://page/&lt;id&gt;</c>.</summary>
    public static string ToUri(string pageId) => UriPrefix + pageId;

    /// <summary>
    /// Reads a page id from a <c>skalda://page/…</c> URI (whitespace around it, a trailing slash or a query are ignored).
    /// Ids are the vault's own (letters, digits, '-' and '_').
    /// </summary>
    public static bool TryParse(string? text, out string pageId)
    {
        pageId = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = UriPattern().Match(text.Trim());
        if (!m.Success) return false;
        pageId = m.Groups[1].Value;
        return true;
    }

    /// <summary>The target page of a link-to-page block (null for any other block or a block without a target).</summary>
    public static string? TargetOf(Block b) =>
        b.Type == BlockTypes.LinkToPage && b.Props["page"]?.GetValue<string>() is { Length: > 0 } id ? id : null;

    [GeneratedRegex(@"^skalda://page/([A-Za-z0-9_\-]+)/?(?:[?#].*)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UriPattern();
}

/// <summary>
/// The room above headings (H1, H2, H3 and their toggle versions) when another block precedes them. The first block of a list
/// never gets it. A page setting (page menu → "Space before headings"), standard by default.
/// </summary>
public static class HeadingSpacing
{
    public const string Compact = "compact", Standard = "standard", Spacious = "spacious";
    public static readonly IReadOnlyList<string> All = [Compact, Standard, Spacious];

    public static string Normalize(string? value) => value is Compact or Spacious ? value : Standard;

    /// <summary>Extra top margin in DIPs for a heading of <paramref name="level"/> (1–3); 0 for other levels.</summary>
    public static double Gap(string? spacing, int level)
    {
        var (h1, h2, h3) = Normalize(spacing) switch
        {
            Compact => (12d, 8d, 6d),
            Spacious => (32d, 24d, 16d),
            _ => (24d, 18d, 12d),
        };
        return level switch { 1 => h1, 2 => h2, 3 => h3, _ => 0 };
    }
}
