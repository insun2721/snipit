using Avalonia.Threading;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The debounce behind the automatic clipboard update. A short delay keeps the tests fast; the real window uses 300 ms.
internal static class AutoCopyTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(80);

    internal static void Run()
    {
        DelayIsConfigured();
        BurstRunsOnce();
        CancelPreventsRun();
        NewerEditCancelsRunningWork();
        DisabledNeverRuns();
        FailureAndDispose();
    }

    // The test thread is the UI thread: continuations of awaits that started here only run while the dispatcher is pumped.
    private static void Pause(int milliseconds)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static bool WaitFor(Func<bool> condition, int milliseconds = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        return true;
    }

    private static void DelayIsConfigured() =>
        Check.Equal(300.0, EditorWindow.AutoCopyDelay.TotalMilliseconds, "AutoCopy: the window waits 300 ms after the last edit");

    private static void BurstRunsOnce()
    {
        var runs = 0;
        var phases = new List<AutoCopyPhase>();
        using var scheduler = new AutoCopyScheduler(Delay, () => true, _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult(true);
        });
        scheduler.PhaseChanged += phase => { lock (phases) phases.Add(phase); };

        for (var index = 0; index < 5; index++)
        {
            scheduler.Notify();
            Pause(25);
        }
        Check.That(scheduler.IsPending, "AutoCopy: a pending copy is reported while edits keep coming");
        Check.That(WaitFor(() => { lock (phases) return phases.Contains(AutoCopyPhase.Done); }), "AutoCopy: the copy finishes after the edits stop");
        Pause(2 * (int)Delay.TotalMilliseconds);
        Check.Equal(1, runs, "AutoCopy: five edits in a burst run the work once");
        lock (phases)
            Check.That(phases.Count(phase => phase == AutoCopyPhase.Pending) == 5 && phases[^1] == AutoCopyPhase.Done &&
                phases.Count(phase => phase == AutoCopyPhase.Done) == 1, "AutoCopy: five Pending notices, then one Done");
        Check.That(!scheduler.IsPending, "AutoCopy: nothing is pending afterwards");

        scheduler.Notify();
        Check.That(WaitFor(() => runs == 2), "AutoCopy: a later edit starts a new copy");
    }

    private static void CancelPreventsRun()
    {
        var runs = 0;
        var phases = new List<AutoCopyPhase>();
        using var scheduler = new AutoCopyScheduler(Delay, () => true, _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult(true);
        });
        scheduler.PhaseChanged += phase => { lock (phases) phases.Add(phase); };
        scheduler.Notify();
        scheduler.Cancel();
        Pause(4 * (int)Delay.TotalMilliseconds);
        Check.Equal(0, runs, "AutoCopy: Cancel before the delay runs nothing");
        lock (phases)
            Check.That(phases.SequenceEqual([AutoCopyPhase.Pending, AutoCopyPhase.Idle]) && !scheduler.IsPending,
                "AutoCopy: Cancel reports Idle and no later phase follows");
    }

    private static void NewerEditCancelsRunningWork()
    {
        var started = 0;
        var cancelled = 0;
        var completed = 0;
        var release = new TaskCompletionSource();
        using var scheduler = new AutoCopyScheduler(Delay, () => true, async token =>
        {
            Interlocked.Increment(ref started);
            try
            {
                await release.Task.WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref cancelled);
                throw;
            }
            Interlocked.Increment(ref completed);
            return true;
        });
        var phases = new List<AutoCopyPhase>();
        scheduler.PhaseChanged += phase => { lock (phases) phases.Add(phase); };

        scheduler.Notify();
        Check.That(WaitFor(() => started == 1), "AutoCopy: the first copy starts after the delay");
        scheduler.Notify();
        Check.That(WaitFor(() => cancelled == 1), "AutoCopy: a newer edit cancels the copy that is still running");
        Check.That(WaitFor(() => started == 2), "AutoCopy: the newer edit starts its own copy");
        release.SetResult();
        Check.That(WaitFor(() => completed == 1), "AutoCopy: only the newest copy completes");
        Check.That(WaitFor(() => { lock (phases) return phases.Contains(AutoCopyPhase.Done); }), "AutoCopy: the newest copy reports Done");
        Pause(50);
        lock (phases)
            Check.That(phases.Count(phase => phase == AutoCopyPhase.Done) == 1 && phases[^1] == AutoCopyPhase.Done && !phases.Contains(AutoCopyPhase.Failed),
                "AutoCopy: the cancelled copy reports nothing (no Done or Failed after the newer Pending)");
    }

    private static void DisabledNeverRuns()
    {
        var enabled = false;
        var runs = 0;
        var phases = new List<AutoCopyPhase>();
        using var scheduler = new AutoCopyScheduler(Delay, () => enabled, _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult(true);
        });
        scheduler.PhaseChanged += phase => { lock (phases) phases.Add(phase); };
        scheduler.Notify();
        Pause(4 * (int)Delay.TotalMilliseconds);
        Check.That(runs == 0 && !scheduler.IsPending, "AutoCopy: with the setting off an edit starts nothing");
        lock (phases)
            Check.That(phases.SequenceEqual([AutoCopyPhase.Idle]), "AutoCopy: with the setting off only Idle is reported (the indicator stays hidden)");

        enabled = true;
        scheduler.Notify();
        enabled = false;
        Pause(4 * (int)Delay.TotalMilliseconds);
        Check.Equal(0, runs, "AutoCopy: turning the setting off while waiting cancels the copy");
        lock (phases)
            Check.That(phases[^1] == AutoCopyPhase.Idle, "AutoCopy: the indicator is released when the setting turned off while waiting");

        enabled = true;
        scheduler.Notify();
        Check.That(WaitFor(() => runs == 1), "AutoCopy: with the setting on again the work runs");
    }

    private static void FailureAndDispose()
    {
        var phases = new List<AutoCopyPhase>();
        using (var failing = new AutoCopyScheduler(Delay, () => true, _ => Task.FromResult(false)))
        {
            failing.PhaseChanged += phase => { lock (phases) phases.Add(phase); };
            failing.Notify();
            Check.That(WaitFor(() => { lock (phases) return phases.Contains(AutoCopyPhase.Failed); }), "AutoCopy: work that returns false reports Failed");
        }

        phases.Clear();
        using (var throwing = new AutoCopyScheduler(Delay, () => true, _ => throw new InvalidOperationException("clipboard busy")))
        {
            throwing.PhaseChanged += phase => { lock (phases) phases.Add(phase); };
            throwing.Notify();
            Check.That(WaitFor(() => { lock (phases) return phases.Contains(AutoCopyPhase.Failed); }), "AutoCopy: work that throws reports Failed instead of crashing");
        }

        var runs = 0;
        var disposed = new AutoCopyScheduler(Delay, () => true, _ =>
        {
            Interlocked.Increment(ref runs);
            return Task.FromResult(true);
        });
        disposed.Notify();
        disposed.Dispose();
        disposed.Notify();
        Pause(4 * (int)Delay.TotalMilliseconds);
        Check.Equal(0, runs, "AutoCopy: a disposed scheduler runs nothing, also for later edits");
    }
}
