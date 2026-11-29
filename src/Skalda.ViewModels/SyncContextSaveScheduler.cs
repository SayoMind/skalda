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
        p.Timer = new Timer(_ =>
        {
            if (p.Cancelled) return;
            context.Post(_ => { if (!p.Cancelled) action(); }, null);
        }, null, delay, Timeout.InfiniteTimeSpan);
        return p;
    }

    /// <summary>The UI thread's scheduler, or a manual one (only explicit flushes) where there is no UI thread (tests).</summary>
    public static ISaveScheduler ForCurrentThread() =>
        SynchronizationContext.Current is { } ctx ? new SyncContextSaveScheduler(ctx) : new ManualSaveScheduler();
}
