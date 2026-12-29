using Skalda.Core.Assets;
using Skalda.Core.Editing;
using Skalda.Core.Comments;
using Skalda.Core.History;
using Skalda.Core.Identity;
using Skalda.Core.Revisions;
using Skalda.Core.Search;
using Skalda.Core.Storage;

namespace Skalda.Core;

/// <summary>What one committed transaction changed.</summary>
public sealed record ChangeSet(IReadOnlySet<string> Blocks, IReadOnlySet<string> Pages);

/// <summary>
/// An open vault with all Core services wired together. This is the entry point for the UI layer.
/// Not thread-safe: use it from one thread.
/// </summary>
public sealed class Workspace : IDisposable
{
    private readonly List<WeakReference<Editor>> _editors = [];

    public Vault Vault { get; }
    public bool IsDisposed => Vault.IsDisposed;
    public bool IsOpen => Vault.IsOpen;
    public BlockStore Blocks { get; }
    public SearchService Search { get; }
    public TrashService Trash { get; }
    public SnapshotService Snapshots { get; }
    public AssetStore Assets { get; }
    public Databases.DatabaseService Databases { get; }
    public RevisionService Revisions { get; }
    public CommentService Comments { get; }

    /// <summary>Who is editing now: stamped on every revision and comment. Set when the user signs in or switches profile.</summary>
    public AuthorInfo Author { get; set; } = AuthorInfo.Anonymous;
    internal Indexer Indexer { get; }

    /// <summary>Raised after every committed transaction (edits, undo, redo).</summary>
    public event EventHandler<ChangeSet>? Changed;

    private Workspace(Vault vault)
    {
        Vault = vault;
        Blocks = new BlockStore(vault);
        Indexer = new Indexer(vault, Blocks);
        Search = new SearchService(vault);
        Trash = new TrashService(this);
        Snapshots = new SnapshotService(this);
        Assets = new AssetStore(vault);
        Revisions = new RevisionService(this);
        Comments = new CommentService(this);
        Databases = new Databases.DatabaseService(this) { FormulaEngine = new Formulas.FormulaEngine() };
        Assets.EnsureAllChunksIndexed();
    }

    public static Workspace Create(string root, string name, IClock? clock = null) => new(Vault.Create(root, name, clock));
    public static Workspace Open(string root, IClock? clock = null) => new(Vault.Open(root, clock));
    public static Workspace OpenOrCreate(string root, string name, IClock? clock = null) => new(Vault.OpenOrCreate(root, name, clock));
    public static Workspace Create(IWorkspaceStorageProvider provider, string name, IClock? clock = null) => new(Vault.Create(provider, name, clock));
    public static Workspace Open(IWorkspaceStorageProvider provider, IClock? clock = null) => new(Vault.Open(provider, clock));
    public static Workspace OpenOrCreate(IWorkspaceStorageProvider provider, string name, IClock? clock = null) => new(Vault.OpenOrCreate(provider, name, clock));

    /// <summary>A new editor with its own undo history (one per window).</summary>
    public Editor CreateEditor(int maxUndoDepth = 500, long maxUndoBytes = 32L * 1024 * 1024)
    {
        var e = new Editor(this, maxUndoDepth, maxUndoBytes);
        _editors.RemoveAll(w => !w.TryGetTarget(out _));
        _editors.Add(new WeakReference<Editor>(e));
        return e;
    }

    /// <summary>
    /// Applies operations in one transaction, refreshes the indexes and returns the inverse operations
    /// (already in the order they must be applied to undo).
    /// </summary>
    internal IReadOnlyList<Operation> Apply(IReadOnlyList<Operation> ops, Action<ChangeSet>? collect = null)
    {
        OpContext? ctx = null;
        var inverse = Vault.InTransaction(() =>
        {
            ctx = new OpContext(this, Vault.Clock.NowMs);
            var inv = new List<Operation>(ops.Count);
            foreach (var op in ops) inv.Add(ApplyRecorded(op, ctx));
            Indexer.Reindex(ctx.TouchedBlocks);
            inv.Reverse();
            return inv;
        });
        var change = new ChangeSet(ctx!.TouchedBlocks, ctx.TouchedPages);
        if (collect is null) Publish(change);
        else collect(change);
        return inverse;
    }

    internal void Publish(ChangeSet change) => Changed?.Invoke(this, change);

    /// <summary>Applies one operation and writes its audit entry; composites are applied part by part.</summary>
    private Operation ApplyRecorded(Operation op, OpContext ctx)
    {
        if (op is CompositeOp co)
        {
            var parts = new List<Operation>(co.Operations.Count);
            foreach (var inner in co.Operations) parts.Add(ApplyRecorded(inner, ctx));
            parts.Reverse();
            return new CompositeOp(parts);
        }
        var draft = Revisions.Before(op, ctx);
        var inverse = op.Apply(ctx);
        if (draft is not null)
        {
            Revisions.After(draft, op, ctx);
            if (draft.TextChanged && draft.BlockId is not null && draft.OldText is not null && draft.NewText is not null)
                Comments.OnBlockTextChanged(draft.BlockId, draft.OldText, draft.NewText);
        }
        return inverse;
    }

    /// <summary>Rebuilds the full-text and backlink indexes from scratch.</summary>
    public void RebuildIndexes() => Vault.InTransaction(Indexer.RebuildAll);

    /// <summary>A purge cannot be undone and invalidates history that refers to purged rows.</summary>
    internal void OnPurged()
    {
        foreach (var w in _editors)
            if (w.TryGetTarget(out var e)) e.ClearHistory();
        Changed?.Invoke(this, new ChangeSet(new HashSet<string>(), new HashSet<string>()));
    }

    internal void InvalidateRemoteEdits(IReadOnlySet<string> blocks)
    {
        if (blocks.Count == 0) return;
        // An inverse RemoveBlock also removes all descendants, including a peer's newly edited text.
        var protectedIds = new HashSet<string>(blocks, StringComparer.Ordinal);
        foreach (var id in blocks)
        {
            var parent = Blocks.Get(id, includeDeleted: true)?.ParentId;
            while (parent is not null && protectedIds.Add(parent))
                parent = Blocks.Get(parent, includeDeleted: true)?.ParentId;
        }
        foreach (var weak in _editors.ToArray())
            if (weak.TryGetTarget(out var editor)) editor.InvalidateRemoteEdits(blocks, protectedIds);
    }

    public void NotifyExternalChange(IReadOnlySet<string> blocks, IReadOnlySet<string> pages)
    {
        Vault.InTransaction(() => Indexer.Reindex(blocks));
        Changed?.Invoke(this, new ChangeSet(blocks, pages));
    }

    public void Dispose() => Vault.Dispose();
}
