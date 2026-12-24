using Microsoft.UI.Dispatching;
using Skalda.Core.Saving;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// WinUI 3 <see cref="ISaveScheduler"/> backed directly by <see cref="DispatcherQueue"/> so auto-save and
/// live P2P CRDT sync debounce timers always run on the UI thread even when
/// <see cref="SynchronizationContext.Current"/> is <c>null</c> during <c>App.OnLaunched</c>.
/// </summary>
public sealed class DispatcherQueueSaveScheduler(DispatcherQueue queue) : ISaveScheduler
{
    private readonly DispatcherQueue _queue = queue ?? throw new ArgumentNullException(nameof(queue));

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
            _queue.TryEnqueue(() => { if (!p.Cancelled) action(); });
        }, null, safeDelay, Timeout.InfiniteTimeSpan);
        return p;
    }
}
