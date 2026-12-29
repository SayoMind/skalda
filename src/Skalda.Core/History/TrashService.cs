using System.Text.Json;
using Skalda.Core.Editing;
using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.History;

/// <summary>A trash entry: a block the user deleted (its subtree went with it).</summary>
public sealed record TrashItem(string Id, string Type, string Title, string? ParentPageId, string ParentPageTitle, long DeletedAt);

/// <summary>Trash: list, restore (undoable, through an <see cref="Editor"/>), and purge (permanent).</summary>
public sealed class TrashService
{
    private readonly Workspace _ws;

    internal TrashService(Workspace ws) => _ws = ws;

    public IReadOnlyList<TrashItem> List(string? filter = null)
    {
        var items = _ws.Vault.Connection.Query(
            """
            SELECT b.id, b.type, b.content, p.title, b.page_id, COALESCE(pp.title, ''), b.deleted_at
            FROM blocks b
            LEFT JOIN pages p ON p.id = b.id
            LEFT JOIN pages pp ON pp.id = b.page_id
            WHERE b.deleted_root = 1 AND b.deleted_at IS NOT NULL
            ORDER BY b.deleted_at DESC, b.id
            """,
            r =>
            {
                var title = r.StringOrNull(3) ?? RichText.FromStorage(r.GetString(2), r.GetString(0)).PlainText;
                return new TrashItem(r.GetString(0), r.GetString(1), title, r.StringOrNull(4), r.GetString(5), r.GetInt64(6));
            });
        if (string.IsNullOrWhiteSpace(filter)) return items;
        return items.Where(i => i.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    /// <summary>
    /// Restores a trash item as one undoable edit. A page whose parent is gone is restored to the
    /// workspace root; a content block whose parent is gone cannot be restored.
    /// </summary>
    public void Restore(Editor editor, string id)
    {
        var b = _ws.Blocks.Get(id, includeDeleted: true) ?? throw new KeyNotFoundException($"Block {id} not found.");
        var ops = new List<Operation>();
        if (b.ParentId is not null && _ws.Blocks.Get(b.ParentId) is null)
        {
            if (!b.IsPageLike) throw new InvalidOperationException("The page this block belonged to is in the trash; restore the page instead.");
            // Move first (MoveBlock needs an alive block), so restore, then move to root.
            ops.Add(new RestoreBlockToRoot(id, _ws.Blocks.KeyAtEnd(null)));
        }
        else
        {
            ops.Add(new RestoreBlock(id));
        }
        editor.Commit(ops, "Restore from trash");
    }

    /// <summary>Permanently deletes a trash item and its subtree. Not undoable; clears editors' history.</summary>
    public void Purge(string id)
    {
        var b = _ws.Blocks.Get(id, includeDeleted: true);
        if (b is null) return;
        if (!b.IsDeleted) throw new InvalidOperationException("Only items in the trash can be purged.");
        PurgeMany([id]);
    }

    public int PurgeOlderThan(TimeSpan age)
    {
        var cutoff = _ws.Vault.Clock.NowMs - (long)age.TotalMilliseconds;
        var ids = _ws.Vault.Connection.Query(
            "SELECT id FROM blocks WHERE deleted_root=1 AND deleted_at IS NOT NULL AND deleted_at <= @c",
            r => r.GetString(0), ("@c", cutoff));
        PurgeMany(ids);
        return ids.Count;
    }

    public int Empty()
    {
        var ids = _ws.Vault.Connection.Query("SELECT id FROM blocks WHERE deleted_root=1 AND deleted_at IS NOT NULL", r => r.GetString(0));
        PurgeMany(ids);
        return ids.Count;
    }

    private void PurgeMany(IReadOnlyCollection<string> roots)
    {
        if (roots.Count == 0) return;
        _ws.Vault.InTransaction(() =>
        {
            foreach (var root in roots)
            {
                if (!_ws.Blocks.Exists(root)) continue; // already purged as part of another root
                var ids = _ws.Blocks.GetSubtreeIds(root);
                _ws.Indexer.RemoveRows(ids);
                _ws.Vault.Connection.Exec("DELETE FROM blocks WHERE id IN (SELECT value FROM json_each(@ids))",
                    ("@ids", JsonSerializer.Serialize(ids)));
            }
        });
        _ws.OnPurged();
        _ws.Assets.CollectGarbage();
    }
}

/// <summary>Restores a trashed page whose parent is gone, placing it at the workspace root.</summary>
public sealed record RestoreBlockToRoot(string Id, string SortKey) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var b = ctx.Require(Id, includeDeleted: true);
        if (!b.IsPageLike) throw new InvalidOperationException("Only pages can be restored to the workspace root.");
        var oldParent = b.ParentId;
        var oldKey = b.SortKey;
        ctx.Store.UpdateRow(b with { ParentId = null, SortKey = SortKey });
        ctx.Store.SetPageIdRecursive(Id, null);
        new RestoreBlock(Id).Apply(ctx);
        return new TrashToParent(Id, oldParent, oldKey);
    }
}

/// <summary>Inverse of <see cref="RestoreBlockToRoot"/>: trash the page again under its former parent.</summary>
public sealed record TrashToParent(string Id, string? ParentId, string SortKey) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var b = ctx.Require(Id);
        var rootKey = b.SortKey;
        new DeleteBlock(Id).Apply(ctx);
        if (ParentId is null || ctx.Store.Exists(ParentId)) // a purged parent cannot be referenced: stay at root
        {
            var deleted = ctx.Require(Id, includeDeleted: true);
            ctx.Store.UpdateRow(deleted with { ParentId = ParentId, SortKey = SortKey });
            ctx.Store.SetPageIdRecursive(Id, ctx.Store.ComputePageId(ParentId));
        }
        return new RestoreBlockToRoot(Id, rootKey);
    }
}
