using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.Search;

/// <summary>
/// Keeps the FTS5 <c>search</c> table and the <c>links</c> (backlinks) table in sync with blocks.
/// FTS rows use the block's SQLite rowid, so a block's index row is found without a scan.
/// Trashed blocks stay indexed with <c>deleted=1</c>.
/// </summary>
internal sealed class Indexer(Vault vault, BlockStore store)
{
    public void Reindex(IEnumerable<string> blockIds)
    {
        var c = vault.Connection;
        foreach (var id in blockIds)
        {
            var rowid = c.Scalar("SELECT rowid FROM blocks WHERE id=@id", ("@id", id));
            if (rowid is null) continue;
            c.Exec("DELETE FROM search WHERE rowid=@r", ("@r", rowid));
            c.Exec("DELETE FROM links WHERE source_block=@id", ("@id", id));

            var b = store.Get(id, includeDeleted: true)!;
            var deleted = b.IsDeleted ? 1 : 0;
            if (b.IsPageLike)
            {
                c.Exec("INSERT INTO search(rowid, page_id, block_id, title, body, deleted) VALUES (@r,@p,@b,@t,'',@d)",
                    ("@r", rowid), ("@p", b.Id), ("@b", b.Id), ("@t", store.GetTitle(b.Id)), ("@d", deleted));
                continue;
            }

            var text = b.Content.PlainText;
            if (text.Length > 0 && b.PageId is not null)
            {
                c.Exec("INSERT INTO search(rowid, page_id, block_id, title, body, deleted) VALUES (@r,@p,@b,'',@body,@d)",
                    ("@r", rowid), ("@p", b.PageId), ("@b", b.Id), ("@body", text), ("@d", deleted));
            }

            if (b.PageId is not null)
            {
                var targets = b.Content.MentionedPages;
                if (b.Type == BlockTypes.LinkToPage && PageLinks.TargetOf(b) is { } linked) targets = targets.Append(linked).Distinct();
                foreach (var target in targets)
                    c.Exec("INSERT OR IGNORE INTO links(source_block, source_page, target_page) VALUES (@s,@sp,@t)",
                        ("@s", b.Id), ("@sp", b.PageId), ("@t", target));
            }
        }
    }

    /// <summary>Drops index rows of blocks about to be physically deleted (must run before the delete).</summary>
    public void RemoveRows(IEnumerable<string> blockIds)
    {
        var c = vault.Connection;
        foreach (var id in blockIds)
            c.Exec("DELETE FROM search WHERE rowid=(SELECT rowid FROM blocks WHERE id=@id)", ("@id", id));
    }

    /// <summary>Rebuilds the whole index (used by maintenance and after imports).</summary>
    public void RebuildAll()
    {
        vault.Connection.Exec("DELETE FROM search");
        vault.Connection.Exec("DELETE FROM links");
        Reindex(vault.Connection.Query("SELECT id FROM blocks", r => r.GetString(0)));
    }
}
