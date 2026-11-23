namespace Kerno.Core.Editing;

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
        var inverse = _ws.Apply(ops);
        _undo.AddLast(new UndoEntry(label, ops, inverse));
        while (_undo.Count > MaxDepth) _undo.RemoveFirst();
        _redo.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Commit(params Operation[] operations) => Commit(operations, null);

    public bool Undo()
    {
        if (_undo.Last is not { } node) return false;
        var entry = node.Value;
        var redoOps = Run(entry.Inverse); // the inverse of the inverse re-applies the change
        _undo.RemoveLast();
        _redo.Push(entry with { Forward = redoOps });
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var entry)) return false;
        IReadOnlyList<Operation> inverse;
        try { inverse = Run(entry.Forward); }
        catch { _redo.Push(entry); throw; }
        _undo.AddLast(new UndoEntry(entry.Label, entry.Forward, inverse));
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        return true;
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
