using Kerno.Core.Assets;
using Kerno.Core.Editing;
using Kerno.Core.History;
using Kerno.Core.Search;
using Kerno.Core.Storage;

namespace Kerno.Core;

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
    public BlockStore Blocks { get; }
    public SearchService Search { get; }
    public TrashService Trash { get; }
    public SnapshotService Snapshots { get; }
    public AssetStore Assets { get; }
    public Databases.DatabaseService Databases { get; }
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
        Databases = new Databases.DatabaseService(this) { FormulaEngine = new Formulas.FormulaEngine() };
    }

    public static Workspace Create(string root, string name, IClock? clock = null) => new(Vault.Create(root, name, clock));
    public static Workspace Open(string root, IClock? clock = null) => new(Vault.Open(root, clock));
    public static Workspace OpenOrCreate(string root, string name, IClock? clock = null) => new(Vault.OpenOrCreate(root, name, clock));

    /// <summary>A new editor with its own undo history (one per window).</summary>
    public Editor CreateEditor(int maxUndoDepth = 500)
    {
        var e = new Editor(this, maxUndoDepth);
        _editors.RemoveAll(w => !w.TryGetTarget(out _));
        _editors.Add(new WeakReference<Editor>(e));
        return e;
    }

    /// <summary>
    /// Applies operations in one transaction, refreshes the indexes and returns the inverse operations
    /// (already in the order they must be applied to undo).
    /// </summary>
    internal IReadOnlyList<Operation> Apply(IReadOnlyList<Operation> ops)
    {
        OpContext? ctx = null;
        var inverse = Vault.InTransaction(() =>
        {
            ctx = new OpContext(this, Vault.Clock.NowMs);
            var inv = new List<Operation>(ops.Count);
            foreach (var op in ops) inv.Add(op.Apply(ctx));
            Indexer.Reindex(ctx.TouchedBlocks);
            inv.Reverse();
            return inv;
        });
        Changed?.Invoke(this, new ChangeSet(ctx!.TouchedBlocks, ctx.TouchedPages));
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

    public void Dispose() => Vault.Dispose();
}
