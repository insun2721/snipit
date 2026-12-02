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
internal sealed class GifSelectionWindow : Window
{
    private readonly TaskCompletionSource<PixelRect?> selection = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Border region;

    internal GifSelectionWindow()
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

        var screen = WindowsCapture.PointerPosition() is { } point ? Screens.ScreenFromPoint(point) : Screens.Primary;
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

        var dimensions = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var start = new Button { Content = "Start recording", Classes = { "dialogAction", "primary" }, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Classes = { "dialogAction" }, IsCancel = true };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { dimensions, start, cancel } };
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
            dimensions.Text = $"{bounds.Width} × {bounds.Height} px";
            start.IsEnabled = bounds.Width > 0 && bounds.Height > 0;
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
        Background = new SolidColorBrush(Color.FromRgb(254, 43, 55));
        Position = bounds.TopLeft;
        var scale = Screens.ScreenFromPoint(region.Center)?.Scaling ?? 1;
        Width = bounds.Width / scale;
        Height = bounds.Height / scale;

        var hwnd = TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Could not show the recording frame.");
        // The hole in the native window matches the recorded pixels, so the frame does not block mouse input or enter the GIF.
        WindowsCapture.SetCaptureFrame(hwnd, region.Size, Stroke);
    }

    internal void ShowFrame()
    {
        Show();
        if (TryGetPlatformHandle() is { } handle)
            WindowsCapture.MoveOverlay(handle.Handle, bounds);
    }
}
