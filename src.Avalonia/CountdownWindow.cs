using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SnipIt.Desktop;

// What a delayed capture offers and which mode it takes.
internal static class DelayedCapture
{
    internal static readonly int[] Seconds = [3, 5, 10];

    // The delay applies to the last chosen mode; GIF and scrolling capture need a selection first, so they fall back to the area.
    internal static CaptureMode TargetMode(CaptureMode last) => last is CaptureMode.Desktop or CaptureMode.Window ? last : CaptureMode.Region;

    internal static string MenuText(int seconds) => string.Format(UiLanguage.Get("Capture in {0} seconds"), seconds);

    // No global Esc: it would cancel when the user closes a menu in the app being captured. Esc works once the window has focus.
    internal const string MenuCancelNote = "Cancel: the countdown's button, or Esc after clicking it";
    internal const string CancelHint = "Press Cancel, or click this window and then Esc";

    internal static string TrayText(int seconds) => string.Format(UiLanguage.Get("{0} seconds"), seconds);
}

// A small always-on-top window that counts down the seconds before a delayed capture. It never takes the focus when it
// appears, so the user can keep a menu open in another app; Esc works once it has been clicked, the button always.
internal sealed class CountdownWindow : Window
{
    internal const double CardWidth = 200;
    internal const double ShadowMargin = 12;
    internal const double TopGap = 24;

    private readonly TextBlock number = new() { FontSize = 56, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IDisposable? timer;
    private ScreenArea? screen;
    private bool started;

    internal int Remaining { get; private set; }
    internal Button CancelButton { get; } = new() { Classes = { "quick" }, HorizontalAlignment = HorizontalAlignment.Stretch,
        Content = new TextBlock { Text = UiLanguage.Get("Cancel"), FontSize = 12, FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center } };
    // True when the countdown ran out, false when it was cancelled or the window closed first.
    internal Task<bool> Completion => completion.Task;
    internal string NumberText => number.Text ?? "";

    internal CountdownWindow(int seconds)
    {
        Remaining = Math.Max(1, seconds);
        Title = "SnipIt";
        Classes.Add("themed");
        Width = CardWidth + 2 * ShadowMargin;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        number.Themed(TextBlock.ForegroundProperty, "AccentBrush");
        var hint = new TextBlock { Text = UiLanguage.Get("Capturing soon"), Classes = { "hint" }, HorizontalAlignment = HorizontalAlignment.Center };
        var keyHint = new TextBlock { Text = UiLanguage.Get(DelayedCapture.CancelHint), Classes = { "hint" }, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Content = new Border
        {
            Classes = { "overlayCard" }, Margin = new Thickness(ShadowMargin), Padding = new Thickness(14, 10, 14, 14),
            Child = new StackPanel { Spacing = 4, Children = { number, hint, keyHint, new Border { Height = 4 }, CancelButton } }
        };
        AutomationProperties.SetName(this, UiLanguage.Get("Capturing soon"));
        AutomationProperties.SetName(CancelButton, UiLanguage.Get("Cancel"));
        ToolTip.SetTip(CancelButton, UiLanguage.Get(DelayedCapture.CancelHint));
        Refresh();

        CancelButton.Click += (_, _) => Cancel();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        SizeChanged += (_, _) => Reposition();
        Opened += (_, _) => Start();
        Closed += (_, _) =>
        {
            StopTimer();
            completion.TrySetResult(false);
        };
    }

    internal void PlaceOn(ScreenArea area)
    {
        screen = area;
        Reposition();
    }

    private void Reposition()
    {
        if (screen is not { } area)
            return;
        var size = ClientSize.Height > 0 ? ClientSize : new Size(Width, Bounds.Height);
        Position = OverlayGeometry.CountdownOrigin(area, size, TopGap - ShadowMargin);
    }

    // The first second starts when the window is on screen, not when it is created.
    private void Start()
    {
        if (started || completion.Task.IsCompleted)
            return;
        started = true;
        Schedule();
    }

    private void Schedule() => timer = UiTimer.Schedule(TimeSpan.FromSeconds(1), Tick);

    private void Tick()
    {
        timer = null;
        Remaining--;
        Refresh();
        if (Remaining <= 0)
            completion.TrySetResult(true);
        else
            Schedule();
    }

    private void Refresh()
    {
        number.Text = Remaining.ToString();
        AutomationProperties.SetName(number, number.Text);
    }

    internal void Cancel()
    {
        StopTimer();
        completion.TrySetResult(false);
    }

    private void StopTimer()
    {
        timer?.Dispose();
        timer = null;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        Cancel();
    }

    // Shows the countdown and returns true when it ran out. The window is gone, and a moment has passed for the
    // screen to drop it, before the caller captures. Cancelling (button, Esc or the token) returns false.
    internal static async Task<bool> RunAsync(int seconds, CancellationToken cancellationToken)
    {
        var window = new CountdownWindow(seconds);
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(window.Cancel));
        var cursor = CursorLocator.Current();
        var areas = window.Screens.All.Select(item => new ScreenArea(item.WorkingArea, item.Scaling)).ToArray();
        var primary = window.Screens.Primary is { } main ? new ScreenArea(main.WorkingArea, main.Scaling) : (ScreenArea?)null;
        if (OverlayPlacement.PickScreen(areas, cursor, primary) is { } target)
            window.PlaceOn(target);
        window.Show();
        // The picture of a capture started while this is still up must not contain it.
        if (OperatingSystem.IsWindows() && window.TryGetPlatformHandle() is { Handle: not 0 } handle)
            WindowsCapture.ExcludeWindowFromCapture(handle.Handle);
        bool counted;
        try
        {
            counted = await window.Completion;
        }
        finally
        {
            window.Close();
        }
        if (counted)
            await Task.Delay(160, CancellationToken.None);
        return counted && !cancellationToken.IsCancellationRequested;
    }
}
