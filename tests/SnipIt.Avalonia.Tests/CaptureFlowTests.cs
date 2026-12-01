using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Third step: the flow after a capture (quick card, drag out, pins, instant save, toasts). One entry for the runner.
internal static class CaptureFlowTests
{
    internal static void Run()
    {
        FileNameTemplateTests.Run();
        OverlayPlacementTests.Run();
        DragExportTests.Run();
        CaptureSettingsTests.Run();
        ToastTests.Run();
        QuickCardTests.Run();
        AfterCaptureTests.Run();
        InstantSaveTests.Run();
        PinTests.Run();
        ReviewFixTests.Run();
        OverlayScreenshots.Run();
    }
}

// Moves the one-shot timers of toasts and the quick card by hand.
internal sealed class FakeClock : IDisposable
{
    private readonly Func<TimeSpan, Action, IDisposable> previous = UiTimer.Schedule;
    private readonly List<Entry> entries = [];
    private TimeSpan now;

    internal FakeClock() => UiTimer.Schedule = Schedule;

    internal int Pending => entries.Count(entry => !entry.Cancelled);

    private IDisposable Schedule(TimeSpan delay, Action action)
    {
        var entry = new Entry(now + delay, action);
        entries.Add(entry);
        return entry;
    }

    internal void Advance(TimeSpan span)
    {
        var target = now + span;
        while (entries.Where(entry => !entry.Cancelled && entry.Due <= target).OrderBy(entry => entry.Due).FirstOrDefault() is { } next)
        {
            now = next.Due;
            entries.Remove(next);
            next.Action();
        }
        now = target;
    }

    internal void Advance(double seconds) => Advance(TimeSpan.FromSeconds(seconds));

    public void Dispose() => UiTimer.Schedule = previous;

    private sealed class Entry(TimeSpan due, Action action) : IDisposable
    {
        internal TimeSpan Due { get; } = due;
        internal Action Action { get; } = action;
        internal bool Cancelled { get; private set; }

        public void Dispose() => Cancelled = true;
    }
}
