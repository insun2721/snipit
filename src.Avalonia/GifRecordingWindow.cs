using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

// The bar beside the recorded area: elapsed and maximum time, frames so far, Stop and Cancel. Stopping (also by the
// capture shortcut again) hands the frames on through Completion; cancelling or closing gives null.
internal sealed class GifRecordingWindow : Window
{
    internal static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);
    private const double BarWidth = 470;

    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource<GifRecordingResult?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch watch = new();
    private readonly TimeSpan limit;
    private readonly Ellipse dot = new() { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock label = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock timeText = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 78 };
    private readonly TextBlock framesText = new() { Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center };
    private IDisposable? tick;
    private int ticks;
    private volatile int frameCount;
    private bool stopping;
    private bool closed;
    private bool failed;

    internal Button StopButton { get; } = new() { Content = "Stop", Classes = { "quick", "primary" }, MinWidth = 64 };
    internal Button CancelButton { get; } = new() { Content = "Cancel", Classes = { "quick" }, MinWidth = 64 };

    // Time the bar shows as elapsed; tests replace it to move time by hand.
    internal Func<TimeSpan> Elapsed { get; set; }

    internal string TimeLabel => timeText.Text ?? "";
    internal string FramesLabel => framesText.Text ?? "";
    internal string StateLabel => label.Text ?? "";
    internal bool DotVisible => dot.IsVisible;
    internal bool IsRecording => watch.IsRunning && !stopping && !closed && !failed;
    internal int FrameCount => frameCount;
    internal TimeSpan Limit => limit;

    // Frames of a finished recording, or null when it was cancelled or closed.
    internal Task<GifRecordingResult?> Completion => completion.Task;

    internal GifRecordingWindow(PixelRect area, DesktopPreferences preferences, CancellationToken closing,
        Func<PixelRect, bool, byte[]>? snapshot = null)
    {
        Elapsed = () => watch.Elapsed;
        limit = TimeSpan.FromSeconds(Math.Clamp(preferences.GifMaxSeconds, 1, 180));
        var fps = preferences.GifFramesPerSecond is 15 or 30 or 60 ? preferences.GifFramesPerSecond : 30;
        var source = snapshot ?? DesktopSnapshot;

        Title = UiLanguage.Get("GIF recording");
        Classes.Add("themed");
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        CanResize = false;
        Width = BarWidth;
        SizeToContent = SizeToContent.Height;
        Place(area);

        dot.Themed(Shape.FillProperty, "DangerBrush");
        label.Themed(TextBlock.ForegroundProperty, "DangerBrush");
        label.Text = UiLanguage.Get("Recording");
        UpdateTexts();
        StopButton.Content = UiLanguage.Get("Stop");
        CancelButton.Content = UiLanguage.Get("Cancel");
        var stopKey = preferences.CaptureKeys.GetValueOrDefault(CaptureMode.Gif, "");
        ToolTip.SetTip(StopButton, stopKey.Length == 0 ? UiLanguage.Get("Stop") : string.Format(UiLanguage.Get("Stop ({0})"), stopKey));
        AutomationProperties.SetName(StopButton, UiLanguage.Get("Stop"));
        AutomationProperties.SetName(CancelButton, UiLanguage.Get("Cancel"));
        AutomationProperties.SetName(this, UiLanguage.Get("GIF recording"));

        var spacer = new Border();
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,*,Auto,Auto"), ColumnSpacing = 8,
            Children = { dot, label, timeText, framesText, spacer, StopButton, CancelButton } };
        for (var column = 0; column < row.Children.Count; column++)
            Grid.SetColumn(row.Children[column], column);
        Content = new Border { Padding = new Thickness(12, 10), BorderThickness = new Thickness(1), Child = row }
            .Themed(Border.BorderBrushProperty, "DividerBrush").Themed(Border.BackgroundProperty, "SurfaceRaisedBrush");

        StopButton.Click += (_, _) => Stop();
        CancelButton.Click += (_, _) => Close();
        Opened += async (_, _) => await RunAsync(area, fps, preferences, source, closing);
        Closed += (_, _) =>
        {
            closed = true;
            tick?.Dispose();
            tick = null;
            // The recording thread polls the token's wait handle, so the source is left to the collector rather than disposed.
            stop.Cancel();
            completion.TrySetResult(null);
        };
        UiLanguage.Apply(this);
    }

    private static byte[] DesktopSnapshot(PixelRect area, bool cursor) => OperatingSystem.IsWindows()
        ? WindowsCapture.Snapshot(area, cursor).Png
        : throw new PlatformNotSupportedException();

    // Beside the area: above it when there is room, else below, kept inside the screen's working area.
    private void Place(PixelRect area)
    {
        var monitor = Screens.ScreenFromPoint(new PixelPoint(area.X + area.Width / 2, area.Y + area.Height / 2)) ?? Screens.Primary;
        var work = monitor?.WorkingArea ?? area;
        var scale = monitor?.Scaling ?? 1;
        var right = Math.Max(work.X, work.Right - (int)Math.Ceiling(Width * scale));
        var controlHeight = (int)Math.Ceiling(56 * scale);
        var bottom = Math.Max(work.Y, work.Bottom - controlHeight);
        var above = area.Y - controlHeight - 8;
        Position = new PixelPoint(Math.Clamp(area.X, work.X, right),
            above >= work.Y ? above : Math.Min(bottom, Math.Max(work.Y, area.Bottom + 8)));
    }

    private async Task RunAsync(PixelRect area, int fps, DesktopPreferences preferences, Func<PixelRect, bool, byte[]> source,
        CancellationToken closing)
    {
        try
        {
            // The bar has to be on screen and out of the picture before the first frame.
            await Task.Delay(200, closing);
            if (closed)
                return;
            var cursor = preferences.IncludeCursor;
            var maxFrames = Math.Max(1, Math.Min((int)(fps * limit.TotalSeconds), (int)(160L * 1024 * 1024 / (4L * area.Width * area.Height))));
            watch.Restart();
            ScheduleTick();
            var frames = await Task.Run(() => Record(() => source(area, cursor), fps, limit, maxFrames,
                preferences.SkipDuplicateGifFrames, watch, count => frameCount = count, stop.Token, closing), closing);
            if (closed)
                return;
            watch.Stop();
            UpdateTexts();
            completion.TrySetResult(new GifRecordingResult(frames));
            Close();
        }
        catch (OperationCanceledException)
        {
            if (!closed)
                Close();
        }
        catch (Exception exception)
        {
            ErrorLog.Write("gif recording", exception);
            if (closed)
                return;
            failed = true;
            watch.Stop();
            dot.IsVisible = false;
            label.Text = UiLanguage.Get("Could not record the GIF.");
            StopButton.IsEnabled = false;
        }
    }

    internal void Stop()
    {
        if (stopping || closed || failed)
            return;
        stopping = true;
        StopButton.IsEnabled = false;
        label.Text = UiLanguage.Get("Preparing GIF…");
        stop.Cancel();
    }

    private void ScheduleTick()
    {
        tick?.Dispose();
        tick = UiTimer.Schedule(TickInterval, () =>
        {
            tick = null;
            if (closed || !watch.IsRunning)
                return;
            ticks++;
            UpdateTexts();
            ScheduleTick();
        });
    }

    private void UpdateTexts()
    {
        var elapsed = Elapsed();
        if (elapsed > limit)
            elapsed = limit;
        timeText.Text = $"{GifClip.FormatTime(elapsed)} / {GifClip.FormatTime(limit)}";
        framesText.Text = string.Format(UiLanguage.Get("{0} frames"), frameCount);
        // The dot blinks twice a second while recording; it stays lit before the first frame.
        dot.Opacity = stopping || ticks / 2 % 2 == 0 ? 1 : 0.3;
        AutomationProperties.SetName(timeText, timeText.Text);
    }

    // The loop that grabs frames, on a worker thread. It ends at the time limit, at the memory limit or when stop is raised.
    internal static IReadOnlyList<GifFrame> Record(Func<byte[]> snapshot, int fps, TimeSpan limit, int maxFrames, bool skipDuplicates,
        Stopwatch time, Action<int>? progress, CancellationToken stop, CancellationToken closing)
    {
        var interval = TimeSpan.FromSeconds(1d / fps);
        var collector = new GifFrameCollector(skipDuplicates, (int)Math.Round(interval.TotalMilliseconds / 10));
        while (!stop.IsCancellationRequested && time.Elapsed < limit)
        {
            closing.ThrowIfCancellationRequested();
            var frameTime = time.Elapsed;
            collector.Add(snapshot(), frameTime);
            progress?.Invoke(collector.Count);
            if (collector.Count >= maxFrames)
                break;
            var delay = interval - (time.Elapsed - frameTime);
            if (delay > TimeSpan.Zero)
                stop.WaitHandle.WaitOne(delay);
        }
        return collector.Finish();
    }
}
