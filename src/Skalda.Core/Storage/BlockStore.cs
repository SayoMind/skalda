using Skalda.Core.Model;
using Skalda.Core.Ordering;
using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

/// <summary>
/// Reads blocks and pages, and performs the raw row writes that operations are built from.
/// Writes do not maintain the search/link indexes; <see cref="Workspace"/> does that per transaction.
/// </summary>
public sealed class BlockStore
{
    private const string Cols = "id, type, parent_id, page_id, sort_key, content, props, created_at, updated_at, deleted_at, deleted_root";
    private readonly Vault _vault;
    private SqliteConnection C => _vault.Connection;

    internal BlockStore(Vault vault) => _vault = vault;

    // ------------------------------------------------------------------ reads

    public Block? Get(string id, bool includeDeleted = false)
    {
        var rows = C.Query($"SELECT {Cols} FROM blocks WHERE id=@id", Map, ("@id", id));
        var b = rows.Count == 0 ? null : rows[0];
        return b is null || (!includeDeleted && b.IsDeleted) ? null : b;
    }

    public bool Exists(string id) => C.Scalar("SELECT 1 FROM blocks WHERE id=@id", ("@id", id)) is not null;

    /// <summary>Alive children in display order. <paramref name="parentId"/> null = workspace root pages.</summary>
    public IReadOnlyList<Block> GetChildren(string? parentId) => parentId is null
        ? C.Query($"SELECT {Cols} FROM blocks WHERE parent_id IS NULL AND deleted_at IS NULL ORDER BY sort_key, id", Map)
        : C.Query($"SELECT {Cols} FROM blocks WHERE parent_id=@p AND deleted_at IS NULL ORDER BY sort_key, id", Map, ("@p", parentId));

    /// <summary>All alive blocks shown on a page (its content tree, including child-page link blocks).</summary>
    public IReadOnlyList<Block> GetPageContent(string pageId) =>
        C.Query($"SELECT {Cols} FROM blocks WHERE page_id=@p AND deleted_at IS NULL ORDER BY parent_id, sort_key, id", Map, ("@p", pageId));

    /// <summary>The subtree rooted at <paramref name="id"/> in parent-before-child order (alive and deleted rows).</summary>
    public IReadOnlyList<Block> GetSubtree(string id) => C.Query(
        $"""
        WITH RECURSIVE t(id, depth) AS (
          SELECT @id, 0
          UNION ALL
          SELECT b.id, t.depth + 1 FROM blocks b JOIN t ON b.parent_id = t.id
        )
        SELECT {string.Join(", ", Cols.Split(", ").Select(c => "b." + c))}
        FROM t JOIN blocks b ON b.id = t.id ORDER BY t.depth, b.sort_key, b.id
        """, Map, ("@id", id));

    public IReadOnlyList<string> GetSubtreeIds(string id) => C.Query(
        """
        WITH RECURSIVE t(id) AS (SELECT @id UNION ALL SELECT b.id FROM blocks b JOIN t ON b.parent_id = t.id)
        SELECT id FROM t
        """, r => r.GetString(0), ("@id", id));

    public PageMeta? GetPageMeta(string id)
    {
        var rows = C.Query(
            "SELECT title, icon, cover, cover_offset, font, small_text, full_width, locked, favorite_key, background, heading_spacing FROM pages WHERE id=@id",
            r => new PageMeta(r.GetString(0), r.StringOrNull(1), r.StringOrNull(2), r.GetDouble(3), r.GetString(4),
                r.GetInt64(5) != 0, r.GetInt64(6) != 0, r.GetInt64(7) != 0, r.StringOrNull(8), r.StringOrNull(9), HeadingSpacing.Normalize(r.StringOrNull(10))),
            ("@id", id));
        return rows.Count == 0 ? null : rows[0];
    }

    public string GetTitle(string pageId) => C.Scalar("SELECT title FROM pages WHERE id=@id", ("@id", pageId)) as string ?? "";

    /// <summary>Alive favorite pages in favorites order.</summary>
    public IReadOnlyList<Block> GetFavorites() => C.Query(
        $"SELECT {string.Join(", ", Cols.Split(", ").Select(c => "b." + c))} FROM pages p JOIN blocks b ON b.id = p.id " +
        "WHERE p.favorite_key IS NOT NULL AND b.deleted_at IS NULL ORDER BY p.favorite_key", Map);

    /// <summary>
    /// Every alive page and database for the sidebar tree, in one query. <see cref="PageTreeEntry.ParentPageId"/>
    /// is the page that shows it (null = root). Database rows are excluded.
    /// </summary>
    public IReadOnlyList<PageTreeEntry> GetPageTree() => C.Query(
        """
        SELECT b.id, b.type, b.page_id, b.sort_key, COALESCE(p.title, ''), p.icon, p.favorite_key
        FROM blocks b
        LEFT JOIN pages p ON p.id = b.id
        LEFT JOIN blocks parent ON parent.id = b.parent_id
        WHERE b.type IN ('page', 'database') AND b.deleted_at IS NULL
          AND (parent.id IS NULL OR parent.type <> 'database')
        ORDER BY b.sort_key, b.id
        """,
        r => new PageTreeEntry(r.GetString(0), r.GetString(1), r.StringOrNull(2), r.GetString(3), r.GetString(4), r.StringOrNull(5), r.StringOrNull(6)));

    /// <summary>Path from the root page down to <paramref name="id"/> (breadcrumbs), page-like blocks only.</summary>
    public IReadOnlyList<Block> GetPagePath(string id)
    {
        var path = new List<Block>();
        var cur = Get(id, includeDeleted: true);
        while (cur is not null)
        {
            if (cur.IsPageLike) path.Add(cur);
            cur = cur.ParentId is null ? null : Get(cur.ParentId, includeDeleted: true);
        }
        path.Reverse();
        return path;
    }

    // ------------------------------------------------------------------ sort keys

    public string KeyAtEnd(string? parentId)
    {
        var last = parentId is null
            ? C.Scalar("SELECT MAX(sort_key) FROM blocks WHERE parent_id IS NULL AND deleted_at IS NULL") as string
            : C.Scalar("SELECT MAX(sort_key) FROM blocks WHERE parent_id=@p AND deleted_at IS NULL", ("@p", parentId)) as string;
        return FractionalIndex.Between(last, null);
    }

    public string KeyAtStart(string? parentId)
    {
        var first = parentId is null
            ? C.Scalar("SELECT MIN(sort_key) FROM blocks WHERE parent_id IS NULL AND deleted_at IS NULL") as string
            : C.Scalar("SELECT MIN(sort_key) FROM blocks WHERE parent_id=@p AND deleted_at IS NULL", ("@p", parentId)) as string;
        return FractionalIndex.Between(null, first);
    }

    /// <summary>A key placing a block right after sibling <paramref name="siblingId"/> (under the sibling's parent).</summary>
    public string KeyAfter(string siblingId)
    {
        var s = Get(siblingId) ?? throw new KeyNotFoundException($"Block {siblingId} not found.");
        var next = C.Scalar(
            "SELECT MIN(sort_key) FROM blocks WHERE parent_id IS @p AND deleted_at IS NULL AND sort_key > @k",
            ("@p", s.ParentId), ("@k", s.SortKey)) as string;
        return FractionalIndex.Between(s.SortKey, next);
    }

    /// <summary>A key placing a block right before sibling <paramref name="siblingId"/>.</summary>
    public string KeyBefore(string siblingId)
    {
        var s = Get(siblingId) ?? throw new KeyNotFoundException($"Block {siblingId} not found.");
        var prev = C.Scalar(
            "SELECT MAX(sort_key) FROM blocks WHERE parent_id IS @p AND deleted_at IS NULL AND sort_key < @k",
            ("@p", s.ParentId), ("@k", s.SortKey)) as string;
        return FractionalIndex.Between(prev, s.SortKey);
    }

    // ------------------------------------------------------------------ raw writes (used by operations)

    /// <summary>page_id for a block placed under <paramref name="parentId"/>.</summary>
    internal string? ComputePageId(string? parentId)
    {
        if (parentId is null) return null;
        var p = Get(parentId, includeDeleted: true) ?? throw new KeyNotFoundException($"Parent {parentId} not found.");
        return p.IsPageLike ? p.Id : p.PageId;
    }

    internal void InsertRow(Block b) => C.Exec(
        $"INSERT INTO blocks ({Cols}) VALUES (@id,@type,@parent,@page,@sort,@content,@props,@created,@updated,@deleted,@root)",
        ("@id", b.Id), ("@type", b.Type), ("@parent", b.ParentId), ("@page", b.PageId), ("@sort", b.SortKey),
        ("@content", b.Content.ToJson()), ("@props", b.PropsJson), ("@created", b.CreatedAt), ("@updated", b.UpdatedAt),
        ("@deleted", b.DeletedAt), ("@root", b.DeletedRoot ? 1 : 0));

    internal void UpdateRow(Block b) => C.Exec(
        "UPDATE blocks SET type=@type, parent_id=@parent, page_id=@page, sort_key=@sort, content=@content, props=@props, " +
        "updated_at=@updated, deleted_at=@deleted, deleted_root=@root WHERE id=@id",
        ("@id", b.Id), ("@type", b.Type), ("@parent", b.ParentId), ("@page", b.PageId), ("@sort", b.SortKey),
        ("@content", b.Content.ToJson()), ("@props", b.PropsJson), ("@updated", b.UpdatedAt),
        ("@deleted", b.DeletedAt), ("@root", b.DeletedRoot ? 1 : 0));

    internal void UpsertPageMeta(string id, PageMeta m) => C.Exec(
        """
        INSERT INTO pages (id, title, icon, cover, cover_offset, font, small_text, full_width, locked, favorite_key, background, heading_spacing)
        VALUES (@id,@title,@icon,@cover,@off,@font,@small,@full,@locked,@fav,@bg,@hs)
        ON CONFLICT(id) DO UPDATE SET title=excluded.title, icon=excluded.icon, cover=excluded.cover,
          cover_offset=excluded.cover_offset, font=excluded.font, small_text=excluded.small_text,
          full_width=excluded.full_width, locked=excluded.locked, favorite_key=excluded.favorite_key, background=excluded.background,
          heading_spacing=excluded.heading_spacing
        """,
        ("@id", id), ("@title", m.Title), ("@icon", m.Icon), ("@cover", m.Cover), ("@off", m.CoverOffset), ("@font", m.Font),
        ("@small", m.SmallText ? 1 : 0), ("@full", m.FullWidth ? 1 : 0), ("@locked", m.Locked ? 1 : 0), ("@fav", m.FavoriteKey), ("@bg", m.Background),
        ("@hs", HeadingSpacing.Normalize(m.HeadingSpacing)));

    /// <summary>Sets page_id on a block and, for non-page blocks, on its descendants down to nested pages.</summary>
    internal void SetPageIdRecursive(string id, string? pageId)
    {
        C.Exec("UPDATE blocks SET page_id=@p WHERE id=@id", ("@p", pageId), ("@id", id));
        var b = Get(id, includeDeleted: true)!;
        if (b.IsPageLike) return;
        foreach (var child in C.Query("SELECT id FROM blocks WHERE parent_id=@id", r => r.GetString(0), ("@id", id)))
            SetPageIdRecursive(child, pageId);
    }

    internal static Block Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Type = r.GetString(1),
        ParentId = r.StringOrNull(2),
        PageId = r.StringOrNull(3),
        SortKey = r.GetString(4),
        Content = RichText.FromStorage(r.GetString(5), r.GetString(0)),
        PropsJson = r.GetString(6),
        CreatedAt = r.GetInt64(7),
        UpdatedAt = r.GetInt64(8),
        DeletedAt = r.Int64OrNull(9),
        DeletedRoot = r.GetInt64(10) != 0,
    };
}
