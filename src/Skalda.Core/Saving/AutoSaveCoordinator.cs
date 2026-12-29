using Skalda.Core.Diagnostics;

namespace Skalda.Core.Saving;

public enum SaveState { Idle, Pending, Saving, Saved, Failed }

/// <summary>Runs an action later on the thread that owns the edited state (the UI thread in the app).</summary>
public interface ISaveScheduler
{
    IDisposable Schedule(TimeSpan delay, Action action);
}

/// <summary>A scheduler that never fires by itself: only <see cref="AutoSaveCoordinator.FlushNow"/> writes (and tests can <see cref="RunDue"/>).</summary>
public sealed class ManualSaveScheduler : ISaveScheduler
{
    private readonly List<(DateTimeOffset Due, Action Action, Handle Handle)> _items = [];
    private readonly Func<DateTimeOffset> _now;

    public ManualSaveScheduler(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    private sealed class Handle : IDisposable
    {
        public bool Cancelled;
        public void Dispose() => Cancelled = true;
    }

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var h = new Handle();
        _items.Add((_now() + delay, action, h));
        return h;
    }

    public int Pending => _items.Count(i => !i.Handle.Cancelled);

    /// <summary>Runs every action whose time has come (in due order).</summary>
    public int RunDue()
    {
        var due = _items.Where(i => !i.Handle.Cancelled && i.Due <= _now()).OrderBy(i => i.Due).ToList();
        _items.RemoveAll(i => i.Handle.Cancelled || due.Contains(i));
        foreach (var d in due) d.Action();
        return due.Count;
    }
}

/// <summary>
/// Saves everything as you go, like Notion: no Save button anywhere. Sources (each page editor's typing buffer, a title
/// being typed, the profile card…) register a "has pending changes" check and a flush. <see cref="MarkDirty"/> after an
/// edit writes <see cref="Debounce"/> (350 ms) after the last change, and never later than <see cref="MaxWait"/> (2 s)
/// after the first unsaved change, so long continuous typing is written too. <see cref="FlushNow"/> writes everything at
/// once: on a tab or page switch, a user switch, when the window is minimized or closed and when the process exits.
/// Edits that are committed at once (cells, drag and drop, covers…) are reported with <see cref="ReportSaved"/> so the
/// indicator shows them as well.
/// </summary>
public sealed class AutoSaveCoordinator : IDisposable
{
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(350);
    public static readonly TimeSpan DefaultMaxWait = TimeSpan.FromMilliseconds(2000);

    private sealed class Source(string name, Func<bool> hasPending, Action flush)
    {
        public string Name { get; } = name;
        public Func<bool> HasPending { get; } = hasPending;
        public Action Flush { get; } = flush;
    }

    private sealed class Registration(AutoSaveCoordinator owner, Source source) : IDisposable
    {
        public void Dispose() => owner._sources.Remove(source);
    }

    private readonly List<Source> _sources = [];
    private readonly ISaveScheduler _scheduler;
    private readonly Func<DateTimeOffset> _now;
    private IDisposable? _timer;
    private DateTimeOffset? _firstDirty;
    private bool _flushing;
    private bool _disposed;

    public AutoSaveCoordinator(ISaveScheduler scheduler, Func<DateTimeOffset>? now = null, TimeSpan? debounce = null, TimeSpan? maxWait = null)
    {
        _scheduler = scheduler;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        Debounce = debounce ?? DefaultDebounce;
        MaxWait = maxWait ?? DefaultMaxWait;
    }

    public TimeSpan Debounce { get; }
    public TimeSpan MaxWait { get; }
    public SaveState State { get; private set; } = SaveState.Idle;
    public DateTimeOffset? LastSavedUtc { get; private set; }
    /// <summary>How many times something was written (for diagnostics and tests).</summary>
    public int WriteCount { get; private set; }

    /// <summary>Raised on every state change (Pending → Saving → Saved, or Failed).</summary>
    public event EventHandler<SaveState>? StateChanged;

    public bool IsDisposed => _disposed;

    public IDisposable Register(string name, Func<bool> hasPending, Action flush)
    {
        if (_disposed) return new Registration(this, new Source(name, () => false, static () => { }));
        var source = new Source(name, hasPending, flush);
        _sources.Add(source);
        return new Registration(this, source);
    }

    private readonly Dictionary<object, (IDisposable Registration, Action Save)> _inputs = [];

    public void QueueInput(object key, Action save)
    {
        if (_disposed) return;
        if (!_inputs.TryGetValue(key, out var current))
            current = (Register("input", () => _inputs.ContainsKey(key), () =>
            {
                if (!_inputs.TryGetValue(key, out var input)) return;
                input.Save();
                if (_inputs.TryGetValue(key, out var latest) && ReferenceEquals(input.Save, latest.Save))
                    CancelInput(key);
            }), save);
        _inputs[key] = (current.Registration, save);
        MarkDirty();
    }

    public void CancelInput(object key)
    {
        if (_inputs.Remove(key, out var input)) input.Registration.Dispose();
    }

    public bool HasPending => !_disposed && _sources.Any(s => SafePending(s));

    /// <summary>Something changed and is not written yet: write it after the pause (or at the latest after <see cref="MaxWait"/>).</summary>
    public void MarkDirty()
    {
        if (_disposed) return;
        var now = _now();
        _firstDirty ??= now;
        var latest = _firstDirty.Value + MaxWait - now;
        var delay = latest < Debounce ? latest : Debounce;
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        _timer?.Dispose();
        _timer = _scheduler.Schedule(delay, () => FlushNow("auto"));
        SetState(SaveState.Pending);
    }

    /// <summary>Writes every pending change now. Returns true when something was written.</summary>
    public bool FlushNow(string reason)
    {
        if (_disposed || _flushing) return false;
        _timer?.Dispose();
        _timer = null;
        _firstDirty = null;
        var pending = _sources.Where(SafePending).ToList();
        if (pending.Count == 0)
        {
            if (State == SaveState.Pending) SetState(SaveState.Saved);
            return false;
        }
        _flushing = true;
        SetState(SaveState.Saving);
        var failed = false;
        try
        {
            foreach (var s in pending)
            {
                if (_disposed) break;
                try { s.Flush(); }
                catch (Exception ex)
                {
                    failed = true;
                    Log.Error($"Saving '{s.Name}' failed ({reason})", ex);
                }
            }
        }
        finally { _flushing = false; }
        WriteCount++;
        if (failed) { SetState(SaveState.Failed); return true; }
        LastSavedUtc = _now();
        SetState(SaveState.Saved);
        return true;
    }

    /// <summary>
    /// Synchronously flushes all registered editors while the underlying database is still open,
    /// then cancels pending timers and detaches all sources so late UI events cannot fire against a closed connection.
    /// </summary>
    public bool Shutdown(string reason)
    {
        if (_disposed) return false;
        var wrote = FlushNow(reason);
        _timer?.Dispose();
        _timer = null;
        _firstDirty = null;
        _disposed = true;
        _inputs.Clear();
        _sources.Clear();
        return wrote;
    }

    public void Dispose() => Shutdown("dispose");

    /// <summary>
    /// The save button: writes every pending change now (on the calling thread, like <see cref="FlushNow"/>) and confirms it. With
    /// nothing pending the state still becomes <see cref="SaveState.Saved"/> (everything is on disk), so the click always answers.
    /// </summary>
    public Task<bool> FlushAsync(string reason = "manual")
    {
        var wrote = FlushNow(reason);
        if (!wrote && !_flushing && State != SaveState.Saved)
        {
            LastSavedUtc ??= _now();
            SetState(SaveState.Saved);
        }
        return Task.FromResult(wrote);
    }

    /// <summary>An edit was written straight away (not through a buffer): show it as saved.</summary>
    public void ReportSaved()
    {
        if (_disposed || _flushing || State == SaveState.Pending) return;
        LastSavedUtc = _now();
        SetState(SaveState.Saved);
    }

    private static bool SafePending(Source s)
    {
        try { return s.HasPending(); }
        catch (Exception ex) { Log.Warning($"Checking '{s.Name}' for unsaved changes failed", ex); return false; }
    }

    private void SetState(SaveState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }
}
