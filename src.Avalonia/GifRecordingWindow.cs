using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("linux")]
internal sealed class GifRecordingWindow : Window
{
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource<byte[]?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Button stopButton = new() { Content = UiLanguage.Get("Stop"), Classes = { "dialogAction", "primary" } };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private RecordingFrame? frame;
    private bool closed;

    // Set when the recording ended because the disk was about to run out of space before the time limit.
    internal bool StoppedForDiskSpace { get; private set; }

    internal static string Clock(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    // How long a recording can run before its frames use up `space` when they arrive at bytesPerSecond, never
    // longer than the time limit. Frames that do not change take no space.
    internal static TimeSpan LongestRecording(double bytesPerSecond, int maxSeconds, long space) =>
        TimeSpan.FromSeconds(Math.Min(maxSeconds, space / Math.Max(1, bytesPerSecond)));

    private long recordedBytes;

    internal GifRecordingWindow(PixelRect area, DesktopPreferences preferences, CancellationToken closing)
    {
        Title = "SnipIt GIF recording";
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 385;
        SizeToContent = SizeToContent.Height;

        var monitor = Screens.ScreenFromPoint(new PixelPoint(area.X + area.Width / 2, area.Y + area.Height / 2)) ?? Screens.Primary;
        var work = monitor?.WorkingArea ?? area;
        var scale = monitor?.Scaling ?? 1;
        var right = Math.Max(work.X, work.Right - (int)Math.Ceiling(Width * scale));
        var controlHeight = (int)Math.Ceiling(60 * scale);
        var bottom = Math.Max(work.Y, work.Bottom - controlHeight);
        var above = area.Y - controlHeight - 8;
        Position = new PixelPoint(Math.Clamp(area.X, work.X, right),
            above >= work.Y ? above : Math.Min(bottom, Math.Max(work.Y, area.Bottom + 8)));

        Classes.Add("secondary");
        var cancel = new Button { Content = UiLanguage.Get("Cancel"), Classes = { "dialogAction" } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { stopButton, cancel } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8,
            Children = { status, actions } };
        Grid.SetColumn(actions, 1);
        Content = new Border
        {
            Classes = { "secondaryPanel" }, Padding = new Thickness(9), Child = row
        };
        stopButton.Click += (_, _) => Stop();
        cancel.Click += (_, _) => Close();
        GifFrameFile? recorded = null;
        Opened += async (_, _) =>
        {
            try
            {
                if (TryGetPlatformHandle() is not null)
                {
                    ScreenAccess.ExcludeFromCapture(this);
                    frame = new RecordingFrame(area);
                    frame.ShowFrame();
                }
                await Task.Delay(200, closing);
                var fps = preferences.GifFramesPerSecond is 15 or 30 or 60 ? preferences.GifFramesPerSecond : 30;
                var duration = Math.Clamp(preferences.GifMaxSeconds, 1, 180);
                // Elapsed time against the limit, so it is clear how long the recording has run and may still run.
                var limit = Clock(TimeSpan.FromSeconds(duration));
                var space = GifFrameFile.FreeSpace();
                var elapsed = Stopwatch.StartNew();
                void ShowElapsed()
                {
                    // Once the rate at which frames fill the disk is known, the end it points to replaces the time
                    // limit if it comes sooner.
                    var seconds = elapsed.Elapsed.TotalSeconds;
                    var bytes = Interlocked.Read(ref recordedBytes);
                    var end = seconds >= 1.5 && bytes > 0 ? LongestRecording(bytes / seconds, duration, space) : TimeSpan.FromSeconds(duration);
                    status.Text = end.TotalSeconds < duration
                        ? UiLanguage.Format("Recording {0} / about {1}", Clock(elapsed.Elapsed), Clock(end < elapsed.Elapsed ? elapsed.Elapsed : end))
                        : UiLanguage.Format("Recording {0} / {1}", Clock(elapsed.Elapsed), limit);
                }
                clock.Tick += (_, _) => ShowElapsed();
                ShowElapsed();
                clock.Start();
                (recorded, var diskFull) = await Task.Run(() => RecordFrames(area, fps, preferences.IncludeCursor, duration,
                    preferences.SkipDuplicateGifFrames, stop.Token, closing, bytes => Interlocked.Exchange(ref recordedBytes, bytes)), closing);
                clock.Stop();
                StoppedForDiskSpace = diskFull;
                CloseFrame();
                stopButton.IsEnabled = false;
                if (closed)
                    return;
                if (recorded.Count == 0)
                {
                    Close();
                    return;
                }
                status.Text = UiLanguage.Get("Preparing GIF…");
                var frames = recorded;
                var gif = await Task.Run(() =>
                {
                    // Frames are at the display's resolution, which on a Mac is more pixels than the area has points.
                    var size = ScreenAccess.PngSize(frames.Read(0));
                    return ImageExport.EncodeGif(frames.Count, frames.Read, frames.Delay, size.Width, size.Height);
                }, closing);
                if (completion.TrySetResult(gif))
                    Close();
            }
            catch (OperationCanceledException) { if (!closed) Close(); }
            catch (Exception exception) { if (!closed) status.Text = UiLanguage.Get(exception.Message); }
            finally
            {
                clock.Stop();
                CloseFrame();
                stopButton.IsEnabled = false;
                stop.Dispose();
                recorded?.Dispose();
            }
        };
        Closed += (_, _) =>
        {
            closed = true;
            clock.Stop();
            CloseFrame();
            if (stopButton.IsEnabled)
                stop.Cancel();
            completion.TrySetResult(null);
        };
    }

    internal Task<byte[]?> Completion => completion.Task;

    private void CloseFrame()
    {
        frame?.Close();
        frame = null;
    }
    internal void Stop()
    {
        if (stopButton.IsEnabled)
        {
            clock.Stop();
            stop.Cancel();
            status.Text = UiLanguage.Get("Preparing GIF…");
        }
    }

    internal static IReadOnlyList<(byte[] Png, int Delay)> Record(PixelRect area, int fps, bool cursor,
        int seconds, bool skipDuplicates, CancellationToken stop, CancellationToken closing)
    {
        using var frames = RecordFrames(area, fps, cursor, seconds, skipDuplicates, stop, closing).Frames;
        return Enumerable.Range(0, frames.Count).Select(index => (frames.Read(index), frames.Delay(index))).ToList();
    }

    // Records until stopped, the time limit, or the disk being about to fill. Frames go to a temporary file as
    // they are captured, so a long recording does not build up in memory.
    private static (GifFrameFile Frames, bool DiskFull) RecordFrames(PixelRect area, int fps, bool cursor, int seconds,
        bool skipDuplicates, CancellationToken stop, CancellationToken closing, Action<long>? storedBytes = null)
    {
        // GIF delays are whole hundredths of a second, and browsers slow a delay below 2 down to 10.
        const int shortestDelay = 2;
        var interval = TimeSpan.FromSeconds(1d / fps);
        var maxFrames = fps * seconds;
        var space = GifFrameFile.FreeSpace();
        var diskFull = false;
        var time = Stopwatch.StartNew();
        var frames = new GifFrameFile();
        // Each frame is read and compressed on a worker thread. On a Mac two may be under way at once, so an area
        // that takes longer than the frame interval to read and compress still keeps up with the frame rate.
        var underWay = OperatingSystem.IsMacOS() ? 3 : 1;
        var pending = new Queue<(int At, Task<byte[]> Png)>();
        try
        {
            byte[]? last = null;
            // When each kept frame appeared, in hundredths. Delays come from these times rather than from rounded
            // intervals, so the animation plays back as long as the recording took.
            var shown = new List<int>();
            static int Hundredths(TimeSpan elapsed) => (int)Math.Round(elapsed.TotalMilliseconds / 10);
            // Stores the oldest frame under way. False once the recording has to end.
            bool Keep()
            {
                var (at, capture) = pending.Dequeue();
                var frame = capture.GetAwaiter().GetResult();
                // A change that comes sooner than the shortest delay waits for the next capture.
                if (last is null || at - shown[^1] >= shortestDelay && (!skipDuplicates || !frame.AsSpan().SequenceEqual(last)))
                {
                    // Other programs use the disk too, so its free space is read again now and then.
                    if (frames.Count % 30 == 29)
                        space = Math.Min(space, frames.Bytes + GifFrameFile.FreeSpace());
                    if (last is not null && frames.Bytes + frame.Length > space)
                    {
                        diskFull = true;
                        return false;
                    }
                    frames.Add(frame);
                    shown.Add(at);
                    last = frame;
                    storedBytes?.Invoke(frames.Bytes);
                }
                return frames.Count < maxFrames;
            }
            var ended = false;
            while (!ended && !stop.IsCancellationRequested && time.Elapsed < TimeSpan.FromSeconds(seconds))
            {
                closing.ThrowIfCancellationRequested();
                var frameTime = time.Elapsed;
                pending.Enqueue((Hundredths(frameTime), Task.Run(() => ScreenAccess.Snapshot(area, cursor))));
                while (!ended && pending.Count > 0 && (pending.Count >= underWay || pending.Peek().Png.IsCompleted))
                    ended = !Keep();
                var delay = interval - (time.Elapsed - frameTime);
                if (!ended && delay > TimeSpan.Zero)
                    stop.WaitHandle.WaitOne(delay);
            }
            // Frames still under way when the recording stopped belong to it.
            while (!ended && pending.Count > 0)
            {
                closing.ThrowIfCancellationRequested();
                ended = !Keep();
            }
            var end = Math.Max(Hundredths(time.Elapsed), (shown.Count > 0 ? shown[^1] : 0) + shortestDelay);
            for (var i = 0; i < frames.Count; i++)
                frames.SetDelay(i, (i + 1 < shown.Count ? shown[i + 1] : end) - shown[i]);
            return (frames, diskFull);
        }
        catch
        {
            frames.Dispose();
            throw;
        }
    }
}
