using Skalda.Core.Model;
using Skalda.Core.Databases;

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
    public long MaxUndoBytes { get; }
    public long HistoryBytes { get; private set; }

    private static long Estimate(Operation op) => 256L + (op switch
    {
        UpdateBlock b => TextBytes(b.Content) + 2L * (b.PropsJson?.Length ?? 0),
        InsertBlock b => TextBytes(b.Block.Content) + 2L * (b.Block.PropsJson.Length + (b.Meta?.Title.Length ?? 0)),
        InsertSubtree tree => tree.Capture.Blocks.Sum(b => 256L + TextBytes(b.Content) + 2L * b.PropsJson.Length)
            + tree.Capture.Tables(true).Sum(t => t.Rows.Sum(row => row.Values.Sum(v => v switch
                { byte[] bytes => bytes.LongLength, string text => 64L + text.Length * 2L, _ => 64L }))),
        CompositeOp composite => composite.Operations.Sum(Estimate),
        SetPageMeta m => 2L * m.Meta.Title.Length,
        SetValue v => 2L * (v.ValueJson?.Length ?? 0),
        SetPageMetaTitle m => 2L * m.Title.Length,
        AddProperty p => 2L * (p.Property.Name.Length + p.Property.ConfigJson.Length),
        RestoreProperty p => 2L * (p.Property.Name.Length + p.Property.ConfigJson.Length) + ValueBytes(p.Values),
        UpdateProperty p => 2L * ((p.Name?.Length ?? 0) + (p.ConfigJson?.Length ?? 0)),
        ReplaceValues v => ValueBytes(v.Values),
        AddView v => 2L * (v.View.Name.Length + v.View.ConfigJson.Length),
        UpdateView v => 2L * ((v.Name?.Length ?? 0) + (v.ConfigJson?.Length ?? 0)),
        AddTemplate t => 2L * (t.Template.Name.Length + t.Template.PayloadJson.Length),
        UpdateTemplate t => 2L * ((t.Name?.Length ?? 0) + (t.PayloadJson?.Length ?? 0)),
        _ => 0
    });

    private static long ValueBytes(IReadOnlyList<KeyValuePair<string, string>> values) =>
        values.Sum(v => 64L + 2L * (v.Key.Length + v.Value.Length));

    private static long TextBytes(RichText? text) => text?.Spans.Sum(s =>
        160L + 2L * (s.Text.Length + (s.Marks?.Link?.Length ?? 0) + (s.Equation?.Length ?? 0))) ?? 0;

    private static long Size(UndoEntry e) => e.Forward.Sum(Estimate) + e.Inverse.Sum(Estimate);

    private void Append(UndoEntry entry)
    {
        if (_redo.Count > 0) HistoryBytes -= _redo.Sum(Size);
        _redo.Clear();
        _undo.AddLast(entry);
        HistoryBytes += Size(entry);
        Trim();
    }

    private void Trim()
    {
        while (_undo.Count > MaxDepth || HistoryBytes > MaxUndoBytes && _undo.Count > 1)
        {
            HistoryBytes -= Size(_undo.First!.Value);
            _undo.RemoveFirst();
        }
    }

    internal Editor(Workspace ws, int maxDepth, long maxUndoBytes = 32L * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDepth, 1);
        _ws = ws;
        ArgumentOutOfRangeException.ThrowIfLessThan(maxUndoBytes, 1);
        MaxUndoBytes = maxUndoBytes;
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
        var inverse = _ws.Apply(ops, _group is null ? null : Collect);
        if (_group is not null)
        {
            _group.Add(new UndoEntry(label, ops, inverse));
            return;
        }
        Append(new UndoEntry(label, ops, inverse));
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<UndoEntry>? _group;
    private readonly HashSet<string> _blocks = [];
    private readonly HashSet<string> _pages = [];

    private void Collect(ChangeSet change)
    {
        _blocks.UnionWith(change.Blocks);
        _pages.UnionWith(change.Pages);
    }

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
        _blocks.Clear();
        _pages.Clear();
        try { result = _ws.Vault.InTransaction(work); }
        finally { _group = null; }
        if (entries.Count == 0) return result;
        var forward = entries.SelectMany(e => e.Forward).ToList();
        var inverse = Enumerable.Reverse(entries).SelectMany(e => e.Inverse).ToList();
        Append(new UndoEntry(label, forward, inverse));
        _ws.Publish(new ChangeSet(new HashSet<string>(_blocks), new HashSet<string>(_pages)));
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
            var redo = entry with { Forward = redoOps };
            _redo.Push(redo);
            HistoryBytes += Size(redo) - Size(entry);
            Trim();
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
            var undo = new UndoEntry(entry.Label, entry.Forward, inverse);
            _undo.AddLast(undo);
            HistoryBytes += Size(undo) - Size(entry);
            Trim();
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
        if (count != _undo.Count + _redo.Count)
        {
            HistoryBytes = _undo.Sum(Size) + _redo.Sum(Size);
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ClearHistory()
    {
        HistoryBytes = 0;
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
