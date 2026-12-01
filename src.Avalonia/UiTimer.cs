using Avalonia.Threading;

namespace SnipIt.Desktop;

// One-shot timers for toasts and the quick card. Tests replace Schedule to move time by hand.
internal static class UiTimer
{
    internal static Func<TimeSpan, Action, IDisposable> Schedule { get; set; } = StartDispatcherTimer;

    private static IDisposable StartDispatcherTimer(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
        return new Handle(timer.Stop);
    }

    private sealed class Handle(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}
