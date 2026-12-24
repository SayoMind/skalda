using Skalda.Core.Saving;

namespace Skalda.ViewModels;

/// <summary>Runs auto-save on the thread that created it (the UI thread): a timer fires, the work is posted back.</summary>
public sealed class SyncContextSaveScheduler(SynchronizationContext context) : ISaveScheduler
{
    private sealed class Pending : IDisposable
    {
        public Timer? Timer;
        public volatile bool Cancelled;
        public void Dispose() { Cancelled = true; Timer?.Dispose(); }
    }

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var p = new Pending();
        var safeDelay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        p.Timer = new Timer(_ =>
        {
            if (p.Cancelled) return;
            context.Post(_ => { if (!p.Cancelled) action(); }, null);
        }, null, safeDelay, Timeout.InfiniteTimeSpan);
        return p;
    }

    /// <summary>
    /// Returns a real timer-backed scheduler: posts to <see cref="SynchronizationContext.Current"/> when available,
    /// otherwise uses <see cref="DispatchSaveScheduler"/> so live auto-save and P2P CRDT sync timers always fire
    /// even when constructed on a thread without an installed <see cref="SynchronizationContext"/>.
    /// </summary>
    public static ISaveScheduler ForCurrentThread(Action<Action>? fallbackDispatch = null) =>
        SynchronizationContext.Current is { } ctx
            ? new SyncContextSaveScheduler(ctx)
            : new DispatchSaveScheduler(fallbackDispatch ?? (static a => a()));
}

/// <summary>
/// Timer-backed <see cref="ISaveScheduler"/> that dispatches callbacks through a caller-supplied delegate
/// (e.g., WinUI <c>DispatcherQueue</c> or serialized workspace dispatcher) without depending on
/// <see cref="SynchronizationContext.Current"/>.
/// </summary>
public sealed class DispatchSaveScheduler(Action<Action> dispatch) : ISaveScheduler
{
    private readonly Action<Action> _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));

    private sealed class Pending : IDisposable
    {
        public Timer? Timer;
        public volatile bool Cancelled;
        public void Dispose() { Cancelled = true; Timer?.Dispose(); }
    }

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        var p = new Pending();
        var safeDelay = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        p.Timer = new Timer(_ =>
        {
            if (p.Cancelled) return;
            _dispatch(() => { if (!p.Cancelled) action(); });
        }, null, safeDelay, Timeout.InfiniteTimeSpan);
        return p;
    }
}
