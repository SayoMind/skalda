using System.Text;
using Skalda.Core.Storage;

namespace Skalda.Core.Search;

public sealed record SearchOptions(int Limit = 50, bool IncludeTrash = false, bool OnePerPage = true);

/// <summary>
/// A search result. <see cref="Snippet"/> marks matched terms with <see cref="SearchService.MatchStart"/>
/// and <see cref="SearchService.MatchEnd"/>.
/// </summary>
public sealed record SearchHit(string PageId, string BlockId, string PageTitle, string Snippet, bool IsTitleMatch, bool IsDeleted, double Rank);

public sealed record Backlink(string SourcePageId, string SourcePageTitle, string SourceBlockId);

/// <summary>Full-text search (FTS5, prefix matching, diacritics-insensitive) and backlinks.</summary>
public sealed class SearchService
{
    public const string MatchStart = "\u0002";
    public const string MatchEnd = "\u0003";
    private readonly Vault _vault;

    internal SearchService(Vault vault) => _vault = vault;

    /// <summary>
    /// Turns user input into an FTS5 query: every word must match as a prefix. Quotes and FTS syntax are
    /// neutralised, so any input is safe.
    /// </summary>
    public static string? BuildQuery(string text)
    {
        var terms = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in text + " ")
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0)
            {
                terms.Add(sb.ToString());
                sb.Clear();
            }
        }
        return terms.Count == 0 ? null : string.Join(" ", terms.Select(t => $"\"{t}\"*"));
    }

    public IReadOnlyList<SearchHit> Search(string text, SearchOptions? options = null)
    {
        options ??= new SearchOptions();
        var q = BuildQuery(text);
        if (q is null) return [];

        var hits = _vault.Connection.Query(
            $"""
            SELECT h.page_id, h.block_id, COALESCE(p.title, ''), h.snip, h.title_hit, h.deleted, h.r
            FROM (
              SELECT page_id, block_id, deleted,
                     CASE WHEN title <> '' THEN highlight(search, 2, @s, @e) ELSE snippet(search, 3, @s, @e, '…', 12) END AS snip,
                     title <> '' AS title_hit,
                     bm25(search, 0.0, 0.0, 8.0, 1.0, 0.0) AS r
              FROM search
              WHERE search MATCH @q {(options.IncludeTrash ? "" : "AND deleted = 0")}
              ORDER BY r
              LIMIT @lim
            ) h
            LEFT JOIN pages p ON p.id = h.page_id
            JOIN blocks pb ON pb.id = h.page_id {(options.IncludeTrash ? "" : "AND pb.deleted_at IS NULL")}
            ORDER BY h.r
            """,
            r => new SearchHit(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.GetInt64(5) != 0, r.GetDouble(6)),
            ("@q", q), ("@s", MatchStart), ("@e", MatchEnd), ("@lim", options.OnePerPage ? options.Limit * 4 : options.Limit));

        if (options.OnePerPage)
            hits = hits.GroupBy(h => h.PageId).Select(g => g.First()).ToList();
        return hits.Take(options.Limit).ToList();
    }

    /// <summary>Pages that mention <paramref name="pageId"/> (alive sources only).</summary>
    public IReadOnlyList<Backlink> GetBacklinks(string pageId) => _vault.Connection.Query(
        """
        SELECT l.source_page, COALESCE(p.title, ''), MIN(l.source_block)
        FROM links l
        JOIN blocks sb ON sb.id = l.source_block AND sb.deleted_at IS NULL
        JOIN blocks sp ON sp.id = l.source_page AND sp.deleted_at IS NULL
        LEFT JOIN pages p ON p.id = l.source_page
        WHERE l.target_page = @p AND l.source_page <> @p
        GROUP BY l.source_page
        ORDER BY 2
        """,
        r => new Backlink(r.GetString(0), r.GetString(1), r.GetString(2)), ("@p", pageId));
}
