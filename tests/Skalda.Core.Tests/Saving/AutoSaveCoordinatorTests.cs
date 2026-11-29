using Skalda.Core.Saving;

namespace Skalda.Core.Tests.Saving;

/// <summary>Debounce (350 ms after the last edit), max wait (2 s during continuous typing), flush now, failures.</summary>
public class AutoSaveCoordinatorTests
{
    private DateTimeOffset _now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
    private void Advance(int ms) => _now = _now.AddMilliseconds(ms);

    private (AutoSaveCoordinator Saver, ManualSaveScheduler Clock, List<int> Writes) Create()
    {
        var clock = new ManualSaveScheduler(() => _now);
        var saver = new AutoSaveCoordinator(clock, () => _now);
        var writes = new List<int>();
        var pending = 0;
        saver.Register("buffer", () => pending > 0, () => { writes.Add(pending); pending = 0; });
        _edit = () => { pending++; saver.MarkDirty(); };
        return (saver, clock, writes);
    }

    private Action _edit = () => { };

    [Fact]
    public void WritesOnce_350msAfterTheLastEdit()
    {
        var (saver, clock, writes) = Create();
        _edit();
        Advance(200); clock.RunDue();
        _edit(); // the pause restarts
        Advance(300); clock.RunDue();
        Assert.Empty(writes);
        Assert.Equal(SaveState.Pending, saver.State);
        Advance(60); clock.RunDue();
        Assert.Equal([2], writes);
        Assert.Equal(SaveState.Saved, saver.State);
        Assert.Equal(_now, saver.LastSavedUtc);
    }

    [Fact]
    public void ContinuousTyping_IsWrittenAtTheLatestEvery2Seconds()
    {
        var (_, clock, writes) = Create();
        // a key every 100 ms for 5 s: the 350 ms pause never comes
        for (var i = 0; i < 50; i++) { _edit(); Advance(100); clock.RunDue(); }
        Assert.InRange(writes.Count, 2, 3);
        Assert.All(writes, w => Assert.InRange(w, 1, 21)); // never more than ~2 s of keys in one write
    }

    [Fact]
    public void FlushNow_WritesEverythingImmediately_AndCancelsTheTimer()
    {
        var (saver, clock, writes) = Create();
        _edit(); _edit();
        Assert.True(saver.FlushNow("window closed"));
        Assert.Equal([2], writes);
        Assert.Equal(0, clock.Pending);
        Assert.False(saver.FlushNow("again")); // nothing left
        Advance(5000); Assert.Equal(0, clock.RunDue());
    }

    [Fact]
    public void AFailingSource_IsReported_AndDoesNotStopTheOthers()
    {
        var clock = new ManualSaveScheduler(() => _now);
        var saver = new AutoSaveCoordinator(clock, () => _now);
        var written = false;
        saver.Register("broken", () => true, () => throw new IOException("disk full"));
        saver.Register("good", () => !written, () => written = true);
        var states = new List<SaveState>();
        saver.StateChanged += (_, s) => states.Add(s);
        saver.FlushNow("test");
        Assert.True(written);
        Assert.Equal(SaveState.Failed, saver.State);
        Assert.Equal([SaveState.Saving, SaveState.Failed], states);
    }

    [Fact]
    public void ImmediateCommits_ShowAsSaved_UnregisteredSourcesAreIgnored()
    {
        var clock = new ManualSaveScheduler(() => _now);
        var saver = new AutoSaveCoordinator(clock, () => _now);
        saver.ReportSaved();
        Assert.Equal(SaveState.Saved, saver.State);
        var reg = saver.Register("tab", () => true, () => throw new InvalidOperationException("closed tab must not be flushed"));
        reg.Dispose();
        Assert.False(saver.FlushNow("after close"));
    }
    [Fact]
    public async Task TheSaveButton_WritesPendingEditsAtOnce_AndAlwaysConfirms()
    {
        var (saver, clock, writes) = Create();
        _edit();
        _edit();
        Assert.Equal(SaveState.Pending, saver.State);
        Assert.True(await saver.FlushAsync()); // no waiting for the 350 ms pause
        Assert.Equal([2], writes);
        Assert.Equal(SaveState.Saved, saver.State);
        Assert.Equal(_now, saver.LastSavedUtc);
        Advance(1000); clock.RunDue();
        Assert.Equal([2], writes); // the cancelled debounce does not write again

        // nothing pending: the click still answers "saved"
        var fresh = new AutoSaveCoordinator(new ManualSaveScheduler(() => _now), () => _now);
        var states = new List<SaveState>();
        fresh.StateChanged += (_, s) => states.Add(s);
        Assert.False(await fresh.FlushAsync());
        Assert.Equal(SaveState.Saved, fresh.State);
        Assert.Equal([SaveState.Saved], states);
        Assert.NotNull(fresh.LastSavedUtc);
    }
}
