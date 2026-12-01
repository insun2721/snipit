namespace SnipIt.Desktop;

internal enum AutoCopyPhase
{
    Idle,
    Pending,
    Done,
    Failed
}

// Debounces edit notifications: only the last Notify in a quiet period runs the work, and a newer Notify cancels
// work that is still running. PhaseChanged is raised under a lock so a stale phase never follows a newer one.
internal sealed class AutoCopyScheduler : IDisposable
{
    private readonly TimeSpan delay;
    private readonly Func<bool> isEnabled;
    private readonly Func<CancellationToken, Task<bool>> work;
    private readonly object gate = new();
    private CancellationTokenSource? current;
    private int generation;
    private bool disposed;

    internal AutoCopyScheduler(TimeSpan delay, Func<bool> isEnabled, Func<CancellationToken, Task<bool>> work)
    {
        this.delay = delay;
        this.isEnabled = isEnabled;
        this.work = work;
    }

    internal event Action<AutoCopyPhase>? PhaseChanged;

    internal bool IsPending { get; private set; }

    internal void Notify()
    {
        CancellationToken token;
        int mine;
        lock (gate)
        {
            if (disposed)
                return;
            Stop();
            mine = ++generation;
            if (!isEnabled())
            {
                Raise(AutoCopyPhase.Idle);
                return;
            }
            current = new CancellationTokenSource();
            token = current.Token;
            Raise(AutoCopyPhase.Pending);
        }
        _ = RunAsync(token, mine);
    }

    internal void Cancel()
    {
        lock (gate)
        {
            Stop();
            generation++;
            Raise(AutoCopyPhase.Idle);
        }
    }

    private void Stop()
    {
        current?.Cancel();
        current?.Dispose();
        current = null;
    }

    private async Task RunAsync(CancellationToken token, int mine)
    {
        AutoCopyPhase phase;
        try
        {
            await Task.Delay(delay, token);
            phase = !isEnabled() ? AutoCopyPhase.Idle : await work(token) ? AutoCopyPhase.Done : AutoCopyPhase.Failed;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            phase = AutoCopyPhase.Failed;
        }
        lock (gate)
        {
            if (mine == generation && !disposed)
                Raise(phase);
        }
    }

    private void Raise(AutoCopyPhase phase)
    {
        IsPending = phase == AutoCopyPhase.Pending;
        PhaseChanged?.Invoke(phase);
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Stop();
        }
    }
}
