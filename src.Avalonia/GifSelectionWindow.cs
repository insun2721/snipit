using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("linux")]
internal sealed class GifSelectionWindow : Window
{
    private readonly TaskCompletionSource<PixelRect?> selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Border region;

    // The time limit and frame rate come from Settings and are shown before recording starts.
    internal GifSelectionWindow(int maxSeconds, int framesPerSecond)
    {
        Title = UiLanguage.Get("GIF recording area");
        Classes.Add("secondary");
        ShowInTaskbar = false;
        Topmost = true;
        MinWidth = 330;
        MinHeight = 190;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var screen = ScreenAccess.PointerPosition() is { } point ? Screens.ScreenFromPoint(point) : Screens.Primary;
        if (screen is not null)
        {
            var work = screen.WorkingArea;
            Width = Math.Min(640, work.Width / screen.Scaling * .8);
            Height = Math.Min(460, work.Height / screen.Scaling * .8);
            Position = new PixelPoint(work.X + (work.Width - (int)(Width * screen.Scaling)) / 2,
                work.Y + (work.Height - (int)(Height * screen.Scaling)) / 2);
        }
        else
        {
            Width = 640;
            Height = 460;
        }

        var dimensions = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var limit = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis };
        var setting = GifRecordingWindow.Clock(TimeSpan.FromSeconds(maxSeconds));
        void ShowLimit(TimeSpan longest)
        {
            if (longest.TotalSeconds >= maxSeconds)
            {
                limit.Text = UiLanguage.Format("Up to {0} · {1} fps", setting, framesPerSecond);
                ToolTip.SetTip(limit, UiLanguage.Get("Change the time limit and frame rate in Settings."));
                return;
            }
            var about = GifRecordingWindow.Clock(TimeSpan.FromSeconds(Math.Floor(longest.TotalSeconds)));
            limit.Text = UiLanguage.Format("Up to about {0} · {1} fps", about, framesPerSecond);
            ToolTip.SetTip(limit, UiLanguage.Format(
                "If the whole area keeps changing, the free disk space runs out in about {0}. With less movement it records longer, up to {1}.",
                about, setting));
        }
        ShowLimit(TimeSpan.FromSeconds(maxSeconds));

        // The limit that applies depends on how large the area is and what it shows, so it is worked out again
        // whenever the area changes: one frame of what is under the window, compressed as a recording stores it.
        var estimating = 0;
        var estimate = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Reestimate()
        {
            estimate.Stop();
            estimate.Start();
        }
        estimate.Tick += async (_, _) =>
        {
            estimate.Stop();
            var bounds = RecordingBounds();
            if (bounds.Width <= 0 || bounds.Height <= 0 || !IsVisible)
                return;
            var version = ++estimating;
            long frameBytes;
            double frameMilliseconds;
            try
            {
                (frameBytes, frameMilliseconds) = await Task.Run(() =>
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var length = ScreenAccess.Snapshot(bounds, false).Length;
                    return ((long)length, watch.Elapsed.TotalMilliseconds);
                });
            }
            catch (InvalidOperationException) { return; }
            // A large area takes longer to capture than the frame interval, so fewer frames a second are recorded.
            var rate = Math.Min(framesPerSecond, 1000 / Math.Max(1, frameMilliseconds));
            if (version == estimating && IsVisible)
                ShowLimit(GifRecordingWindow.LongestRecording(frameBytes * rate, maxSeconds, GifFrameFile.FreeSpace()));
        };
        refresh.Tick += (_, _) => Reestimate();
        Opened += (_, _) =>
        {
            // Left out of screen captures, so the estimate sees what is under the window, as the recording will.
            ScreenAccess.ExcludeFromCapture(this);
            Reestimate();
            refresh.Start();
        };
        Closed += (_, _) =>
        {
            estimate.Stop();
            refresh.Stop();
        };
        var start = new Button { Content = "Start recording", Classes = { "dialogAction", "primary" }, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Classes = { "dialogAction" }, IsCancel = true };
        // The buttons keep their own column, so a narrow window wraps or shortens the size and limit beside them
        // instead of pushing the buttons out of view.
        var details = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 10, LineSpacing = 2,
            VerticalAlignment = VerticalAlignment.Center, Children = { dimensions, limit } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
            Children = { start, cancel } };
        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10, Children = { details, buttons } };
        Grid.SetColumn(buttons, 1);
        region = new Border
        {
            BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Color.FromRgb(254, 43, 55)),
            Background = new SolidColorBrush(Color.FromArgb(16, 254, 43, 55))
        };
        ToolTip.SetTip(region, UiLanguage.Get("Move the window or resize its edges to set the recording area."));
        region.SizeChanged += (_, _) => UpdateDimensions();
        ScalingChanged += (_, _) => UpdateDimensions();
        PositionChanged += (_, _) => UpdateDimensions();
        var footer = new Border { Classes = { "secondaryFooter" }, Child = actions, Padding = new Thickness(12, 6) };
        Grid.SetRow(footer, 1);
        Content = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { region, footer } };
        UiLanguage.Apply(this);

        void UpdateDimensions()
        {
            if (TopLevel.GetTopLevel(region) != this)
                return;
            var bounds = RecordingBounds();
            // A Mac places windows in points and records at the display's resolution, twice as many pixels on Retina.
            var scale = OperatingSystem.IsMacOS() ? RenderScaling : 1;
            dimensions.Text = $"{(int)Math.Round(bounds.Width * scale)} × {(int)Math.Round(bounds.Height * scale)} px";
            start.IsEnabled = bounds.Width > 0 && bounds.Height > 0;
            Reestimate();
        }

        start.Click += (_, _) => StartRecording();
        cancel.Click += (_, _) => Close();
        Closed += (_, _) => selection.TrySetResult(null);
    }

    internal async Task<PixelRect?> SelectAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var cancellation = token.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible)
                Close();
        }));
        Show();
        try { return await selection.Task.WaitAsync(token); }
        finally
        {
            if (IsVisible)
                Close();
        }
    }

    private void StartRecording()
    {
        var bounds = RecordingBounds();
        if (bounds is { Width: > 0, Height: > 0 } && selection.TrySetResult(bounds))
            Close();
    }

    private PixelRect RecordingBounds()
    {
        var bounds = new PixelRect(region.PointToScreen(default),
            region.PointToScreen(new Point(region.Bounds.Width, region.Bounds.Height)));
        var desktop = Screens.All.Select(screen => screen.Bounds)
            .Aggregate((PixelRect?)null, (combined, screen) => combined?.Union(screen) ?? screen);
        return desktop is { } available ? bounds.Intersect(available) : bounds;
    }
}

[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("linux")]
internal sealed class RecordingFrame : Window
{
    private const int Stroke = 3;
    private readonly PixelRect bounds;

    internal RecordingFrame(PixelRect region)
    {
        bounds = new PixelRect(region.X - Stroke, region.Y - Stroke, region.Width + 2 * Stroke, region.Height + 2 * Stroke);
        Title = "SnipIt — Recording frame";
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        CanResize = false;
        Position = bounds.TopLeft;
        var scale = Screens.ScreenFromPoint(region.Center)?.Scaling ?? 1;
        Width = bounds.Width / scale;
        Height = bounds.Height / scale;
        var red = new SolidColorBrush(Color.FromRgb(254, 43, 55));

        if (OperatingSystem.IsWindows())
        {
            Background = red;
            var hwnd = TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Could not show the recording frame.");
            // The hole in the native window matches the recorded pixels, so the frame does not block mouse input or enter the GIF.
            WindowsCapture.SetCaptureFrame(hwnd, region.Size, Stroke);
        }
        else if (OperatingSystem.IsLinux())
            Background = red;
        else
        {
            // A clear window with a red edge; it lets clicks through and stays out of the capture once shown.
            TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            Background = Brushes.Transparent;
            Content = new Border { BorderThickness = new Thickness(Stroke), BorderBrush = red };
        }
    }

    internal void ShowFrame()
    {
        Show();
        if (OperatingSystem.IsWindows())
        {
            if (TryGetPlatformHandle() is { } handle)
                WindowsCapture.MoveOverlay(handle.Handle, bounds);
        }
        else if (OperatingSystem.IsMacOS())
        {
            MacScreen.MakeOutline(this);
            MacScreen.ExcludeFromCapture(this);
        }
        else if (OperatingSystem.IsLinux())
        {
            // Only a ring around the recorded pixels is left of the window, and clicks pass through it.
            LinuxX11.MakeOutline(this, bounds.Size, Stroke);
        }
    }
}
