using System.Text.Json.Nodes;
using Skalda.Core.Model;
using Skalda.Core.Ordering;

namespace Skalda.Core.Editing;

public enum Placement { Before, After, Inside }

/// <summary>A block to create (with optional children), e.g. from a paste or a template.</summary>
public sealed record NewBlock(string Type, RichText Content, string PropsJson = "{}", IReadOnlyList<NewBlock>? Children = null);

/// <summary>
/// Builds the operation lists for editor gestures (split, merge, indent, turn into, duplicate, move…)
/// from the current vault state. Commit the result with an <see cref="Editor"/> as one undo step.
/// Methods return null when a gesture does not apply (e.g. indenting the first block).
/// </summary>
public sealed class BlockCommands(Workspace ws)
{
    private static readonly HashSet<string> TextTypes = new(StringComparer.Ordinal)
    {
        BlockTypes.Paragraph, BlockTypes.Heading1, BlockTypes.Heading2, BlockTypes.Heading3,
        BlockTypes.Bulleted, BlockTypes.Numbered, BlockTypes.Todo, BlockTypes.Toggle,
        BlockTypes.ToggleHeading1, BlockTypes.ToggleHeading2, BlockTypes.ToggleHeading3,
        BlockTypes.Quote, BlockTypes.Callout,
    };

    /// <summary>Blocks whose content is edited as rich text in the editor.</summary>
    public static bool IsTextType(string type) => TextTypes.Contains(type);

    /// <summary>List-like blocks: Enter creates another one; Enter on an empty one ends the list.</summary>
    public static bool ContinuesOnEnter(string type) => type is BlockTypes.Bulleted or BlockTypes.Numbered or BlockTypes.Todo;

    public static bool IsToggle(string type) => type is BlockTypes.Toggle or BlockTypes.ToggleHeading1 or BlockTypes.ToggleHeading2 or BlockTypes.ToggleHeading3;

    /// <summary>Blocks that may contain nested blocks.</summary>
    public static bool CanHaveChildren(string type) =>
        IsTextType(type) || type is BlockTypes.Column or BlockTypes.SyncedSource or BlockTypes.Page;

    private Storage.BlockStore Store => ws.Blocks;

    private Block Require(string id) => Store.Get(id) ?? throw new InvalidOperationException($"Block {id} does not exist.");

    /// <summary>Props for a block that becomes <paramref name="type"/>: keeps color, adds type defaults, drops the rest.</summary>
    public static JsonObject PropsFor(string type, JsonObject? old = null)
    {
        var p = new JsonObject();
        if (old?["color"] is JsonNode color) p["color"] = color.DeepClone();
        switch (type)
        {
            case BlockTypes.Todo: p["checked"] = old?["checked"]?.DeepClone() ?? false; break;
            case BlockTypes.Code: p["language"] = old?["language"]?.DeepClone() ?? "plain"; break;
            case BlockTypes.Callout: p["icon"] = old?["icon"]?.DeepClone() ?? "💡"; break;
            case BlockTypes.Table: p["columns"] = 2; p["header_row"] = false; break;
        }
        return p;
    }

    // ------------------------------------------------------------------ Enter / Backspace

    /// <summary>
    /// Enter at <paramref name="caret"/>: splits the block. At the start of a non-empty block an empty block is
    /// inserted above instead. Returns the ops and the block that should get the caret (at position 0).
    /// </summary>
    public (List<Operation> Ops, string FocusId) Split(string id, RichText content, int caret, bool toggleOpen = false)
    {
        var b = Require(id);
        var len = content.Length();
        var newId = Ids.New();
        var listType = ContinuesOnEnter(b.Type) ? b.Type : BlockTypes.Paragraph;
        var newProps = PropsFor(listType, b.Type == listType ? b.Props : null);
        if (listType == BlockTypes.Todo) newProps["checked"] = false;

        if (caret == 0 && len > 0)
        {
            var above = new Block { Id = newId, Type = listType, ParentId = b.ParentId, SortKey = Store.KeyBefore(id), PropsJson = newProps.ToJsonString() };
            return ([new UpdateBlock(id, content), new InsertBlock(above)], id);
        }

        var left = content.Slice(0, caret);
        var right = content.Slice(caret, len);
        string parent;
        string key;
        if (IsToggle(b.Type) && toggleOpen)
        {
            parent = id; // a new first child of an open toggle
            key = Store.KeyAtStart(id);
            listType = BlockTypes.Paragraph;
            newProps = new JsonObject();
        }
        else
        {
            parent = b.ParentId!;
            key = Store.KeyAfter(id);
        }
        var block = new Block { Id = newId, Type = listType, ParentId = parent, SortKey = key, Content = right, PropsJson = newProps.ToJsonString() };
        return ([new UpdateBlock(id, left), new InsertBlock(block)], newId);
    }

    /// <summary>
    /// Merges block <paramref name="id"/> into <paramref name="intoId"/> (Backspace at the start): texts are joined,
    /// children move to the target, the block is removed. Returns the caret position in the target.
    /// </summary>
    public (List<Operation> Ops, int Caret) Merge(string id, RichText content, string intoId, RichText intoContent)
    {
        var ops = new List<Operation> { new UpdateBlock(intoId, intoContent.Concat(content)) };
        var children = Store.GetChildren(id);
        if (children.Count > 0)
        {
            var keys = FractionalIndex.Sequence(LastChildKey(intoId), null, children.Count);
            ops.AddRange(children.Select((c, i) => (Operation)new MoveBlock(c.Id, intoId, keys[i])));
        }
        ops.Add(new RemoveBlock(id));
        return (ops, intoContent.Length());
    }

    private string? LastChildKey(string parentId) => Store.GetChildren(parentId).LastOrDefault()?.SortKey;

    // ------------------------------------------------------------------ structure

    /// <summary>Tab: the block becomes the last child of its previous sibling.</summary>
    public List<Operation>? Indent(string id)
    {
        var b = Require(id);
        var siblings = Store.GetChildren(b.ParentId);
        var idx = siblings.ToList().FindIndex(s => s.Id == id);
        if (idx <= 0) return null;
        var prev = siblings[idx - 1];
        if (!CanHaveChildren(prev.Type) || prev.IsPageLike) return null;
        return [new MoveBlock(id, prev.Id, FractionalIndex.Between(LastChildKey(prev.Id), null))];
    }

    /// <summary>Shift+Tab: the block moves out of its parent block, right after it.</summary>
    public List<Operation>? Outdent(string id)
    {
        var b = Require(id);
        if (b.ParentId is null) return null;
        var parent = Require(b.ParentId);
        if (parent.IsPageLike || parent.Type is BlockTypes.Column or BlockTypes.SyncedSource) return null;
        return [new MoveBlock(id, parent.ParentId, Store.KeyAfter(parent.Id))];
    }

    /// <summary>
    /// "Turn into": changes the block type keeping its text (and color). Turning into a page creates a
    /// subpage titled with the text that takes over the block's children. Returns the resulting block id.
    /// </summary>
    public (List<Operation> Ops, string Id) TurnInto(string id, string newType)
    {
        var b = Require(id);
        if (newType == b.Type) return ([], id);
        if (newType == BlockTypes.Page)
        {
            if (!IsTextType(b.Type)) throw new InvalidOperationException("Only text blocks can become pages.");
            var page = Ops.CreatePage(b.ParentId, Store.KeyAfter(id), b.Content.PlainText.ReplaceLineEndings(" ").Trim());
            var ops = new List<Operation> { page };
            var children = Store.GetChildren(id);
            var keys = FractionalIndex.Sequence(null, null, children.Count);
            ops.AddRange(children.Select((c, i) => (Operation)new MoveBlock(c.Id, page.Block.Id, keys[i])));
            ops.Add(new RemoveBlock(id));
            return (ops, page.Block.Id);
        }
        if (!IsTextType(b.Type) || !IsTextType(newType))
            throw new InvalidOperationException($"Cannot turn a {b.Type} block into {newType}.");
        return ([new UpdateBlock(id, PropsJson: PropsFor(newType, b.Props).ToJsonString(), Type: newType)], id);
    }

    /// <summary>Copies blocks (with their subtrees) right after the last of them. Databases are not duplicated.</summary>
    public (List<Operation> Ops, List<string> NewIds) Duplicate(IReadOnlyList<string> ids)
    {
        var roots = Roots(ids);
        if (roots.Count == 0) return ([], []);
        var last = roots[^1];
        var keys = FractionalIndex.Sequence(last.SortKey, NextSiblingKey(last), roots.Count);
        var ops = new List<Operation>();
        var newIds = new List<string>();
        for (var i = 0; i < roots.Count; i++)
            newIds.Add(CopySubtree(roots[i], roots[i].ParentId, keys[i], ops));
        return (ops, newIds);
    }

    private string CopySubtree(Block b, string? parentId, string key, List<Operation> ops)
    {
        if (b.Type == BlockTypes.Database) throw new InvalidOperationException("Databases cannot be duplicated yet.");
        var id = Ids.New();
        ops.Add(new InsertBlock(b with { Id = id, ParentId = parentId, SortKey = key, PageId = null, CreatedAt = 0 },
            b.IsPageLike ? (Store.GetPageMeta(b.Id) ?? PageMeta.Default) with { FavoriteKey = null } : null));
        foreach (var child in Store.GetChildren(b.Id))
            CopySubtree(child, id, child.SortKey, ops);
        return id;
    }

    private string? NextSiblingKey(Block b) =>
        Store.GetChildren(b.ParentId).Where(s => string.CompareOrdinal(s.SortKey, b.SortKey) > 0).Select(s => s.SortKey).FirstOrDefault();

    /// <summary>Moves blocks (in document order) before/after/inside the target. Null if the move is impossible.</summary>
    public List<Operation>? Move(IReadOnlyList<string> ids, string targetId, Placement placement)
    {
        var roots = Roots(ids);
        var target = Require(targetId);
        if (roots.Count == 0 || roots.Any(r => r.Id == targetId)) return null;
        foreach (var r in roots)
            if (Store.GetSubtreeIds(r.Id).Contains(targetId)) return null;

        string? parent;
        string? lo, hi;
        var moving = roots.Select(r => r.Id).ToHashSet();
        if (placement == Placement.Inside)
        {
            if (!CanHaveChildren(target.Type)) return null;
            parent = targetId;
            lo = Store.GetChildren(targetId).Where(c => !moving.Contains(c.Id)).LastOrDefault()?.SortKey;
            hi = null;
        }
        else
        {
            parent = target.ParentId;
            var siblings = Store.GetChildren(parent).Where(s => !moving.Contains(s.Id)).ToList();
            var idx = siblings.FindIndex(s => s.Id == targetId);
            lo = placement == Placement.Before ? (idx > 0 ? siblings[idx - 1].SortKey : null) : target.SortKey;
            hi = placement == Placement.Before ? target.SortKey : (idx + 1 < siblings.Count ? siblings[idx + 1].SortKey : null);
            if (lo is not null && hi is not null && string.CompareOrdinal(lo, hi) >= 0) hi = null;
        }
        if (parent is null && roots.Any(r => !r.IsPageLike)) return null;
        var keys = FractionalIndex.Sequence(lo, hi, roots.Count);
        return roots.Select((r, i) => (Operation)new MoveBlock(r.Id, parent, keys[i])).ToList();
    }

    /// <summary>Moves a block one position up or down among its siblings.</summary>
    public List<Operation>? MoveByOne(string id, int direction)
    {
        var b = Require(id);
        var siblings = Store.GetChildren(b.ParentId).ToList();
        var idx = siblings.FindIndex(s => s.Id == id);
        var target = idx + Math.Sign(direction);
        if (target < 0 || target >= siblings.Count) return null;
        return Move([id], siblings[target].Id, direction < 0 ? Placement.Before : Placement.After);
    }

    /// <summary>Moves the given blocks (and their subtrees) to the trash.</summary>
    public List<Operation> Delete(IReadOnlyList<string> ids) => Roots(ids).Select(b => (Operation)new DeleteBlock(b.Id)).ToList();

    /// <summary>Inserts new blocks after <paramref name="afterId"/> (or at the end of <paramref name="parentId"/>).</summary>
    public (List<Operation> Ops, List<string> NewIds) InsertAfter(string parentId, string? afterId, IReadOnlyList<NewBlock> blocks)
    {
        var lo = afterId is null ? LastChildKey(parentId) : Require(afterId).SortKey;
        var hi = afterId is null ? null : NextSiblingKey(Require(afterId));
        var keys = FractionalIndex.Sequence(lo, hi, blocks.Count);
        var ops = new List<Operation>();
        var ids = new List<string>();
        for (var i = 0; i < blocks.Count; i++) ids.Add(AddNew(blocks[i], parentId, keys[i], ops));
        return (ops, ids);
    }

    private static string AddNew(NewBlock nb, string parentId, string key, List<Operation> ops)
    {
        var id = Ids.New();
        ops.Add(new InsertBlock(new Block { Id = id, Type = nb.Type, ParentId = parentId, SortKey = key, Content = nb.Content, PropsJson = nb.PropsJson }));
        if (nb.Children is { Count: > 0 } kids)
        {
            var keys = FractionalIndex.Sequence(null, null, kids.Count);
            for (var i = 0; i < kids.Count; i++) AddNew(kids[i], id, keys[i], ops);
        }
        return id;
    }

    /// <summary>The given blocks without those nested inside other given blocks, in document order.</summary>
    private List<Block> Roots(IReadOnlyList<string> ids)
    {
        var set = ids.ToHashSet();
        var blocks = ids.Distinct().Select(i => Store.Get(i)).OfType<Block>().ToList();
        var roots = blocks.Where(b =>
        {
            for (var p = b.ParentId; p is not null; p = Store.Get(p, includeDeleted: true)?.ParentId)
                if (set.Contains(p)) return false;
            return true;
        }).ToList();
        var order = DocumentOrder(roots.Select(r => r.PageId).FirstOrDefault(p => p is not null));
        return roots.OrderBy(r => order.GetValueOrDefault(r.Id, int.MaxValue)).ToList();
    }

    private Dictionary<string, int> DocumentOrder(string? pageId)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        if (pageId is null) return order;
        void Walk(string parent)
        {
            foreach (var c in Store.GetChildren(parent))
            {
                order[c.Id] = order.Count;
                if (!c.IsPageLike) Walk(c.Id);
            }
        }
        Walk(pageId);
        return order;
    }
}
