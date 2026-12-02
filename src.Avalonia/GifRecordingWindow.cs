using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
internal sealed class GifRecordingWindow : Window
{
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource<byte[]?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Button stopButton = new() { Content = UiLanguage.Get("Stop"), Classes = { "dialogAction", "primary" } };
    private readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private RecordingFrame? frame;
    private bool closed;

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
        Opened += async (_, _) =>
        {
            try
            {
                if (TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle)
                {
                    WindowsCapture.ExcludeWindowFromCapture(handle.Handle);
                    frame = new RecordingFrame(area);
                    frame.ShowFrame();
                }
                await Task.Delay(200, closing);
                var fps = preferences.GifFramesPerSecond is 15 or 30 or 60 ? preferences.GifFramesPerSecond : 30;
                status.Text = UiLanguage.Get("Recording");
                var duration = Math.Clamp(preferences.GifMaxSeconds, 1, 180);
                var animation = await Task.Run(() => Record(area, fps, preferences.IncludeCursor, duration,
                    preferences.SkipDuplicateGifFrames, stop.Token, closing), closing);
                CloseFrame();
                stopButton.IsEnabled = false;
                if (closed)
                    return;
                if (animation.Count == 0)
                {
                    Close();
                    return;
                }
                status.Text = UiLanguage.Get("Preparing GIF…");
                var gif = await Task.Run(() => ImageExport.EncodeGif(animation, area.Width, area.Height), closing);
                if (completion.TrySetResult(gif))
                    Close();
            }
            catch (OperationCanceledException) { if (!closed) Close(); }
            catch (Exception exception) { if (!closed) status.Text = UiLanguage.Get(exception.Message); }
            finally
            {
                CloseFrame();
                stopButton.IsEnabled = false;
                stop.Dispose();
            }
        };
        Closed += (_, _) =>
        {
            closed = true;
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
            stop.Cancel();
            status.Text = UiLanguage.Get("Preparing GIF…");
        }
    }

    internal static IReadOnlyList<(byte[] Png, int Delay)> Record(PixelRect area, int fps, bool cursor,
        int seconds, bool skipDuplicates, CancellationToken stop, CancellationToken closing)
    {
        var interval = TimeSpan.FromSeconds(1d / fps);
        var maxFrames = Math.Max(1, Math.Min(fps * seconds, (int)(160L * 1024 * 1024 / (4L * area.Width * area.Height))));
        var time = Stopwatch.StartNew();
        var frames = new List<(byte[] Png, int Delay)>();
        var defaultDelay = Math.Max(1, (int)Math.Round(interval.TotalMilliseconds / 10));
        var lastFrame = TimeSpan.Zero;
        while (!stop.IsCancellationRequested && time.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            closing.ThrowIfCancellationRequested();
            var frameTime = time.Elapsed;
            var frame = WindowsCapture.Snapshot(area, cursor).Png;
            if (frames.Count > 0)
            {
                var previous = frames[^1];
                frames[^1] = (previous.Png, previous.Delay + Math.Max(1, (int)Math.Round((frameTime - lastFrame).TotalMilliseconds / 10)));
            }
            if (frames.Count == 0 || !skipDuplicates || !frame.AsSpan().SequenceEqual(frames[^1].Png))
                frames.Add((frame, 0));
            lastFrame = frameTime;
            if (frames.Count >= maxFrames)
                break;
            var delay = interval - (time.Elapsed - frameTime);
            if (delay > TimeSpan.Zero)
                stop.WaitHandle.WaitOne(delay);
        }
        if (frames.Count > 0)
            frames[^1] = (frames[^1].Png, frames[^1].Delay + defaultDelay);
        return frames;
    }
}
