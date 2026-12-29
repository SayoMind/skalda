namespace Skalda.Core.Editing;

/// <summary>One user gesture: operations applied in one transaction, and their inverse.</summary>
public sealed record UndoEntry(string? Label, IReadOnlyList<Operation> Forward, IReadOnlyList<Operation> Inverse);

/// <summary>
/// Applies user edits and keeps an Undo/Redo history. Create one per window
/// (<see cref="Workspace.CreateEditor"/>); all editors share the same workspace.
/// </summary>
public sealed class Editor
{
    private readonly Workspace _ws;
    private readonly LinkedList<UndoEntry> _undo = new();
    private readonly Stack<UndoEntry> _redo = new();

    public int MaxDepth { get; }

    internal Editor(Workspace ws, int maxDepth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDepth, 1);
        _ws = ws;
        MaxDepth = maxDepth;
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoLabel => _undo.Last?.Value.Label;
    public string? RedoLabel => _redo.TryPeek(out var e) ? e.Label : null;
    public event EventHandler? HistoryChanged;

    /// <summary>Applies the operations atomically and records them as one undo step.</summary>
    public void Commit(IEnumerable<Operation> operations, string? label = null)
    {
        var ops = operations.ToList();
        if (ops.Count == 0) return;
        // The inverse must be visible to remote invalidation before the workspace lock is released.
        lock (_ws.Vault.SyncRoot) CommitLocked(ops, label);
    }

    private void CommitLocked(List<Operation> ops, string? label)
    {
        var inverse = _ws.Apply(ops);
        if (_group is not null)
        {
            _group.Add(new UndoEntry(label, ops, inverse));
            return;
        }
        _undo.AddLast(new UndoEntry(label, ops, inverse));
        while (_undo.Count > MaxDepth) _undo.RemoveFirst();
        _redo.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<UndoEntry>? _group;

    /// <summary>
    /// Runs <paramref name="work"/> so that every commit inside it becomes one undo step (e.g. an import made of
    /// many service calls). If <paramref name="work"/> throws, the commits already made are undone and the
    /// exception is rethrown, so the vault is left as it was. Nested groups join the outer one.
    /// </summary>
    public T Group<T>(string label, Func<T> work)
    {
        lock (_ws.Vault.SyncRoot) return GroupLocked(label, work);
    }

    private T GroupLocked<T>(string label, Func<T> work)
    {
        if (_group is not null) return work();
        _group = [];
        var entries = _group;
        T result;
        try
        {
            result = work();
        }
        catch
        {
            _group = null;
            for (var i = entries.Count - 1; i >= 0; i--)
            {
                try { _ws.Apply(entries[i].Inverse); }
                catch (InvalidOperationException) { /* best effort: keep rolling back the rest */ }
            }
            throw;
        }
        _group = null;
        if (entries.Count == 0) return result;
        var forward = entries.SelectMany(e => e.Forward).ToList();
        var inverse = Enumerable.Reverse(entries).SelectMany(e => e.Inverse).ToList();
        _undo.AddLast(new UndoEntry(label, forward, inverse));
        while (_undo.Count > MaxDepth) _undo.RemoveFirst();
        _redo.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public void Group(string label, Action work) => Group(label, () => { work(); return 0; });

    public void Commit(params Operation[] operations) => Commit(operations, null);

    public bool Undo()
    {
        lock (_ws.Vault.SyncRoot)
        {
            if (_undo.Last is not { } node) return false;
            var entry = node.Value;
            var redoOps = Run(entry.Inverse); // the inverse of the inverse re-applies the change
            _undo.RemoveLast();
            _redo.Push(entry with { Forward = redoOps });
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
    }

    public bool Redo()
    {
        lock (_ws.Vault.SyncRoot)
        {
            if (!_redo.TryPop(out var entry)) return false;
            IReadOnlyList<Operation> inverse;
            try { inverse = Run(entry.Forward); }
            catch { _redo.Push(entry); throw; }
            _undo.AddLast(new UndoEntry(entry.Label, entry.Forward, inverse));
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
    }

    internal void InvalidateRemoteEdits(IReadOnlySet<string> ids, IReadOnlySet<string> protectedIds)
    {
        bool Conflicts(Operation op) => op switch
        {
            UpdateBlock update => ids.Contains(update.Id),
            InsertBlock insert => ids.Contains(insert.Block.Id),
            InsertSubtree tree => tree.Capture.Blocks.Any(b => ids.Contains(b.Id)),
            RemoveBlock remove => protectedIds.Contains(remove.Id),
            DeleteBlock delete => protectedIds.Contains(delete.Id),
            SetPageMeta meta => ids.Contains(meta.Id),
            CompositeOp group => group.Operations.Any(Conflicts),
            _ => false
        };
        bool Stale(UndoEntry entry) => entry.Forward.Any(Conflicts) || entry.Inverse.Any(Conflicts);

        var count = _undo.Count + _redo.Count;
        for (var node = _undo.First; node is not null;)
        {
            var next = node.Next;
            if (Stale(node.Value)) _undo.Remove(node);
            node = next;
        }
        if (_redo.Any(Stale))
        {
            var valid = _redo.Where(e => !Stale(e)).Reverse().ToArray();
            _redo.Clear();
            foreach (var entry in valid) _redo.Push(entry);
        }
        _group?.RemoveAll(Stale);
        if (count != _undo.Count + _redo.Count) HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearHistory()
    {
        _undo.Clear();
        _redo.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private IReadOnlyList<Operation> Run(IReadOnlyList<Operation> ops)
    {
        try
        {
            return _ws.Apply(ops);
        }
        catch (InvalidOperationException)
        {
            // History no longer matches the vault (e.g. something was purged); it cannot be replayed safely.
            ClearHistory();
            throw;
        }
    }
}
