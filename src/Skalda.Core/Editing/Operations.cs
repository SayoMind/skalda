using System.Text.Json.Nodes;
using Skalda.Core.Model;
using Skalda.Core.Storage;

namespace Skalda.Core.Editing;

/// <summary>
/// A reversible change. <see cref="Apply"/> mutates the vault inside the caller's transaction and returns
/// the operation that undoes it, computed from the state just before the change.
/// </summary>
public abstract record Operation
{
    internal abstract Operation Apply(OpContext ctx);
}

/// <summary>State shared by the operations of one transaction.</summary>
internal sealed class OpContext(Workspace ws, long now)
{
    public Workspace Workspace { get; } = ws;
    public BlockStore Store => Workspace.Blocks;
    public long Now { get; } = now;
    /// <summary>Blocks whose search/link index rows must be refreshed after the batch.</summary>
    public HashSet<string> TouchedBlocks { get; } = new(StringComparer.Ordinal);
    /// <summary>Pages whose content or metadata changed.</summary>
    public HashSet<string> TouchedPages { get; } = new(StringComparer.Ordinal);

    /// <summary>Call before changing anything shown on <paramref name="pageId"/> (takes an autosnapshot if due).</summary>
    public void BeforePageChange(string? pageId)
    {
        if (pageId is null) return;
        TouchedPages.Add(pageId);
        Workspace.Snapshots.MaybeAutoSnapshot(pageId);
    }

    public Block Require(string id, bool includeDeleted = false) =>
        Store.Get(id, includeDeleted) ?? throw new InvalidOperationException($"Block {id} does not exist{(includeDeleted ? "" : " or is in the trash")}.");
}

/// <summary>Inserts one new block (and its page row for page/database blocks). Timestamps/page_id are set by the store.</summary>
public sealed record InsertBlock(Block Block, PageMeta? Meta = null) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var b = Block;
        if (!BlockTypes.IsValid(b.Type)) throw new ArgumentException($"Unknown block type '{b.Type}'.");
        if (!Ordering.FractionalIndex.IsValid(b.SortKey)) throw new ArgumentException($"Invalid sort key '{b.SortKey}'.");
        if (ctx.Store.Exists(b.Id)) throw new InvalidOperationException($"Block {b.Id} already exists.");
        if (b.ParentId is null && !b.IsPageLike) throw new InvalidOperationException("Only pages and databases can live at the workspace root.");
        if (b.ParentId is not null) ctx.Require(b.ParentId);
        if (JsonNode.Parse(b.PropsJson) is not JsonObject) throw new ArgumentException("Block props must be a JSON object.");

        var pageId = ctx.Store.ComputePageId(b.ParentId);
        ctx.BeforePageChange(pageId);
        ctx.Store.InsertRow(b with
        {
            PageId = pageId,
            CreatedAt = b.CreatedAt == 0 ? ctx.Now : b.CreatedAt,
            UpdatedAt = ctx.Now,
            DeletedAt = null,
            DeletedRoot = false,
        });
        if (b.IsPageLike)
        {
            ctx.Store.UpsertPageMeta(b.Id, Meta ?? PageMeta.Default);
            ctx.TouchedPages.Add(b.Id);
        }
        ctx.TouchedBlocks.Add(b.Id);
        return new RemoveBlock(b.Id);
    }
}

/// <summary>
/// Physically removes a block and its whole subtree (the inverse of an insert). For user deletion use
/// <see cref="DeleteBlock"/>, which moves the subtree to the trash.
/// </summary>
public sealed record RemoveBlock(string Id) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var root = ctx.Require(Id, includeDeleted: true);
        ctx.BeforePageChange(root.PageId);
        var capture = SubtreeCapture.Take(ctx.Workspace, Id);
        ctx.Workspace.Indexer.RemoveRows(capture.Blocks.Select(b => b.Id));
        ctx.Workspace.Vault.Connection.Exec(
            "DELETE FROM blocks WHERE id IN (SELECT value FROM json_each(@ids))",
            ("@ids", System.Text.Json.JsonSerializer.Serialize(capture.Blocks.Select(b => b.Id))));
        foreach (var b in capture.Blocks) ctx.TouchedBlocks.Remove(b.Id);
        return new InsertSubtree(capture);
    }
}

/// <summary>Re-inserts a captured subtree exactly as it was (inverse of <see cref="RemoveBlock"/>).</summary>
public sealed record InsertSubtree(SubtreeCapture Capture) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var root = Capture.Blocks[0];
        if (root.ParentId is not null) ctx.Require(root.ParentId, includeDeleted: true);
        ctx.BeforePageChange(root.PageId);
        Capture.Restore(ctx.Workspace);
        foreach (var b in Capture.Blocks) ctx.TouchedBlocks.Add(b.Id);
        return new RemoveBlock(root.Id);
    }
}

/// <summary>Changes content, props and/or type. Null fields are left as they are.</summary>
public sealed record UpdateBlock(string Id, RichText? Content = null, string? PropsJson = null, string? Type = null) : Operation
{
    public static UpdateBlock Props(string id, JsonObject props) => new(id, PropsJson: props.ToJsonString());

    internal override Operation Apply(OpContext ctx)
    {
        var old = ctx.Require(Id);
        if (Type is not null)
        {
            if (!BlockTypes.IsValid(Type)) throw new ArgumentException($"Unknown block type '{Type}'.");
            if (BlockTypes.IsPageLike(Type) != old.IsPageLike)
                throw new NotSupportedException("Converting between page-like and content blocks is not supported by UpdateBlock.");
        }
        if (PropsJson is not null && JsonNode.Parse(PropsJson) is not JsonObject)
            throw new ArgumentException("Block props must be a JSON object.");

        ctx.BeforePageChange(old.PageId);
        ctx.Store.UpdateRow(old with
        {
            Content = Content ?? old.Content,
            PropsJson = PropsJson ?? old.PropsJson,
            Type = Type ?? old.Type,
            UpdatedAt = ctx.Now,
        });
        ctx.TouchedBlocks.Add(Id);
        return new UpdateBlock(Id,
            Content is null ? null : old.Content,
            PropsJson is null ? null : old.PropsJson,
            Type is null ? null : old.Type);
    }
}

/// <summary>Moves a block (with its subtree) under <paramref name="NewParentId"/> at <paramref name="SortKey"/>.</summary>
public sealed record MoveBlock(string Id, string? NewParentId, string SortKey) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var old = ctx.Require(Id);
        if (!Ordering.FractionalIndex.IsValid(SortKey)) throw new ArgumentException($"Invalid sort key '{SortKey}'.");
        if (NewParentId is null && !old.IsPageLike) throw new InvalidOperationException("Only pages and databases can live at the workspace root.");
        if (NewParentId is not null)
        {
            ctx.Require(NewParentId);
            if (ctx.Store.GetSubtreeIds(Id).Contains(NewParentId))
                throw new InvalidOperationException("A block cannot be moved into itself or its descendants.");
        }

        var newPageId = ctx.Store.ComputePageId(NewParentId);
        ctx.BeforePageChange(old.PageId);
        ctx.BeforePageChange(newPageId);
        ctx.Store.UpdateRow(old with { ParentId = NewParentId, SortKey = SortKey, UpdatedAt = ctx.Now });
        if (newPageId != old.PageId)
        {
            ctx.Store.SetPageIdRecursive(Id, newPageId);
            // search rows carry page_id: refresh the moved content
            foreach (var b in ctx.Store.GetSubtree(Id))
                if (b.Id == Id || b.PageId == newPageId) ctx.TouchedBlocks.Add(b.Id);
        }
        ctx.TouchedBlocks.Add(Id);
        return new MoveBlock(Id, old.ParentId, old.SortKey);
    }
}

/// <summary>Moves a block and its subtree to the trash (soft delete).</summary>
public sealed record DeleteBlock(string Id) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var b = ctx.Require(Id);
        ctx.BeforePageChange(b.PageId);
        var c = ctx.Workspace.Vault.Connection;
        var ids = ctx.Store.GetSubtreeIds(Id);
        var idsJson = System.Text.Json.JsonSerializer.Serialize(ids);
        // The timestamp identifies what this deletion trashed (RestoreBlock restores rows with this exact
        // value), so it must differ from rows of the subtree trashed earlier, even within the same millisecond.
        var latest = c.Scalar("SELECT MAX(deleted_at) FROM blocks WHERE id IN (SELECT value FROM json_each(@ids))", ("@ids", idsJson)) as long?;
        var ts = latest is { } l && l >= ctx.Now ? l + 1 : ctx.Now;
        c.Exec("UPDATE blocks SET deleted_at=@now WHERE deleted_at IS NULL AND id IN (SELECT value FROM json_each(@ids))",
            ("@now", ts), ("@ids", idsJson));
        c.Exec("UPDATE blocks SET deleted_root=1 WHERE id=@id", ("@id", Id));
        ctx.TouchedBlocks.UnionWith(ids);
        return new RestoreBlock(Id);
    }
}

/// <summary>
/// Restores a trashed block and the rows that were deleted together with it. Rows of the subtree that
/// were trashed separately, earlier, stay in the trash. The parent must be alive.
/// </summary>
public sealed record RestoreBlock(string Id) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var b = ctx.Require(Id, includeDeleted: true);
        if (!b.IsDeleted || !b.DeletedRoot) throw new InvalidOperationException($"Block {Id} is not a trash item.");
        if (b.ParentId is not null && ctx.Store.Get(b.ParentId) is null)
            throw new InvalidOperationException("The parent of this block is in the trash or was purged; restore it first.");

        ctx.BeforePageChange(b.PageId);
        var c = ctx.Workspace.Vault.Connection;
        var ids = ctx.Store.GetSubtreeIds(Id);
        c.Exec("UPDATE blocks SET deleted_at=NULL WHERE deleted_at=@ts AND id IN (SELECT value FROM json_each(@ids))",
            ("@ts", b.DeletedAt), ("@ids", System.Text.Json.JsonSerializer.Serialize(ids)));
        c.Exec("UPDATE blocks SET deleted_at=NULL, deleted_root=0 WHERE id=@id", ("@id", Id));
        ctx.TouchedBlocks.UnionWith(ids);
        return new DeleteBlock(Id);
    }
}

/// <summary>Replaces the metadata (title, icon, cover, font…) of a page or database.</summary>
public sealed record SetPageMeta(string Id, PageMeta Meta) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var b = ctx.Require(Id);
        if (!b.IsPageLike) throw new InvalidOperationException($"Block {Id} is not a page.");
        if (Meta.CoverOffset is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(Meta), "Cover offset must be within 0..1.");
        var old = ctx.Store.GetPageMeta(Id) ?? PageMeta.Default;
        ctx.BeforePageChange(Id);
        ctx.Store.UpsertPageMeta(Id, Meta);
        ctx.Workspace.Vault.Connection.Exec("UPDATE blocks SET updated_at=@now WHERE id=@id", ("@now", ctx.Now), ("@id", Id));
        ctx.TouchedBlocks.Add(Id);
        return new SetPageMeta(Id, old);
    }
}

/// <summary>Several operations applied in order as one; the inverse undoes them in reverse order.</summary>
public sealed record CompositeOp(IReadOnlyList<Operation> Operations) : Operation
{
    internal override Operation Apply(OpContext ctx)
    {
        var inverse = new List<Operation>(Operations.Count);
        foreach (var op in Operations) inverse.Add(op.Apply(ctx));
        inverse.Reverse();
        return new CompositeOp(inverse);
    }
}

/// <summary>Convenience constructors for common operations.</summary>
public static class Ops
{
    public static InsertBlock CreatePage(string? parentId, string sortKey, string title = "", string? icon = null, string? id = null) =>
        new(new Block { Id = id ?? Ids.New(), Type = BlockTypes.Page, ParentId = parentId, SortKey = sortKey },
            PageMeta.Default with { Title = title, Icon = icon });

    public static InsertBlock CreateBlock(string type, string parentId, string sortKey, RichText? content = null, JsonObject? props = null, string? id = null) =>
        new(new Block
        {
            Id = id ?? Ids.New(),
            Type = type,
            ParentId = parentId,
            SortKey = sortKey,
            Content = content ?? RichText.Empty,
            PropsJson = props?.ToJsonString() ?? "{}",
        });

    public static InsertBlock Paragraph(string parentId, string sortKey, string text, string? id = null) =>
        CreateBlock(BlockTypes.Paragraph, parentId, sortKey, RichText.Plain(text), id: id);

    public static UpdateBlock SetText(string id, RichText content) => new(id, content);
}
