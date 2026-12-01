using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Dictionary<CaptureMode, Button> modeButtons = [];
    private readonly List<MenuItem> delayItems = [];
    private MenuItem? delayTarget;
    // Set while a press that has already opened the delay menu is still down; that press must not end in a capture.
    private bool holdOpenedMenu;
    private IDisposable? holdTimer;
    private Point holdStart;
    internal static readonly TimeSpan HoldDelay = TimeSpan.FromMilliseconds(500);
    private const double HoldTolerance = 12;

    // Delayed capture counts down in front of the area capture (Windows, macOS); Linux has no such capture.
    internal bool DelayedCaptureAvailable => platform.Windows || platform.MacOS;
    internal IReadOnlyList<MenuItem> DelayItems => delayItems;
    internal string? DelayTargetText => delayTarget?.Header as string;

    // Tests replace the countdown window: it returns true when the time ran out, false when it was cancelled.
    internal Func<int, CancellationToken, Task<bool>> Countdown { get; set; } = CountdownWindow.RunAsync;

    internal CaptureMode LastCaptureMode => platform.CaptureModes.Contains(preferences.LastCaptureMode)
        ? preferences.LastCaptureMode : CaptureMode.Region;

    internal IReadOnlyList<CaptureMode> VisibleCaptureModes => ModeSegment.IsVisible ? [.. modeButtons.Keys] : [];

    private void InitializeCaptureBar()
    {
        var modes = platform.CaptureModes;
        ModeSegment.IsVisible = modes.Length > 1;
        if (modes.Length > 1)
            foreach (var mode in modes)
            {
                var label = new TextBlock { Text = UiLanguage.Get(CaptureModeInfo.ShortLabel(mode)), Classes = { "segLabel" },
                    VerticalAlignment = VerticalAlignment.Center };
                var button = new Button
                {
                    Classes = { "seg" },
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
                        Children = { UiParts.Icon(CaptureModeInfo.IconKey(mode)), label } }
                };
                AutomationProperties.SetName(button, UiLanguage.Get(CaptureModeInfo.Label(mode)));
                var chosen = mode;
                button.Click += async (_, _) => await RunCaptureAsync(chosen);
                modeButtons.Add(mode, button);
                ModeButtons.Children.Add(button);
            }
        CaptureButton.Click += async (_, _) => await RunCaptureAsync(LastCaptureMode);
        InitializeDelayMenu();
        RefreshCaptureBar();
    }

    // Right-click or holding the capture button (mouse or touch) offers the delayed captures.
    private void InitializeDelayMenu()
    {
        if (!DelayedCaptureAvailable)
            return;
        var menu = new ContextMenu();
        delayTarget = new MenuItem { IsEnabled = false };
        menu.Items.Add(delayTarget);
        menu.Items.Add(new Separator());
        foreach (var seconds in DelayedCapture.Seconds)
        {
            var item = new MenuItem { Header = DelayedCapture.MenuText(seconds) };
            var chosen = seconds;
            item.Click += async (_, _) => await RunDelayedCaptureAsync(chosen);
            menu.Items.Add(item);
            delayItems.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = UiLanguage.Get(DelayedCapture.MenuCancelNote), IsEnabled = false });
        CaptureButton.ContextMenu = menu;

        // Holding the button (mouse, touch or pen) opens the same menu. Avalonia's hold gesture does not run on a Button
        // (it handles the press itself), so the hold is timed here. The release that ends a hold is stopped before the button sees
        // it, so no click (and no capture) follows; nothing is left behind for a later keyboard or accessibility click.
        CaptureButton.AddHandler(PointerPressedEvent, (_, e) =>
        {
            holdOpenedMenu = false;
            StopHold();
            var point = e.GetCurrentPoint(CaptureButton);
            if (!point.Properties.IsLeftButtonPressed || !CaptureButton.IsEnabled)
                return;
            holdStart = point.Position;
            holdTimer = UiTimer.Schedule(HoldDelay, () =>
            {
                holdTimer = null;
                if (closing.IsCancellationRequested)
                    return;
                holdOpenedMenu = true;
                if (!menu.IsOpen)
                    menu.Open(CaptureButton);
            });
        }, RoutingStrategies.Tunnel);
        CaptureButton.AddHandler(PointerMovedEvent, (_, e) =>
        {
            var moved = e.GetPosition(CaptureButton) - holdStart;
            if (holdTimer is not null && Math.Abs(moved.X) + Math.Abs(moved.Y) > HoldTolerance)
                StopHold();
        }, RoutingStrategies.Tunnel);
        CaptureButton.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            StopHold();
            if (!holdOpenedMenu)
                return;
            holdOpenedMenu = false;
            e.Handled = true;
            // The button took the pointer when it was pressed and would release it (and its pressed look) in the release
            // handler that is now skipped.
            e.Pointer.Capture(null);
        }, RoutingStrategies.Tunnel);
        CaptureButton.PointerCaptureLost += (_, _) =>
        {
            StopHold();
            holdOpenedMenu = false;
        };
    }

    private void StopHold()
    {
        holdTimer?.Dispose();
        holdTimer = null;
    }

    private string CaptureShortcut(CaptureMode mode) => platform.Windows
        ? preferences.CaptureKeys.GetValueOrDefault(mode, "")
        : mode == CaptureMode.Region ? (platform.MacOS ? "⌘⇧C" : "Ctrl+Shift+C") : "";

    private static string WithShortcut(string text, string shortcut) => shortcut.Length == 0 ? text : $"{text} ({shortcut})";

    private void RefreshCaptureBar()
    {
        var last = LastCaptureMode;
        foreach (var (mode, button) in modeButtons)
        {
            button.Classes.Set("last", mode == last);
            ToolTip.SetTip(button, WithShortcut(UiLanguage.Get(CaptureModeInfo.Label(mode)), CaptureShortcut(mode)));
        }
        var tip = WithShortcut($"{UiLanguage.Get("Capture")}: {UiLanguage.Get(CaptureModeInfo.Label(last))}", CaptureShortcut(last));
        if (DelayedCaptureAvailable)
            tip += Environment.NewLine + UiLanguage.Get("Right-click or hold for a delayed capture");
        ToolTip.SetTip(CaptureButton, tip);
        if (delayTarget is not null)
            delayTarget.Header = string.Format(UiLanguage.Get("Delayed capture: {0}"),
                UiLanguage.Get(CaptureModeInfo.Label(DelayedCapture.TargetMode(last))));
    }

    internal void RememberCaptureMode(CaptureMode mode)
    {
        if (!platform.CaptureModes.Contains(mode) || preferences.LastCaptureMode == mode)
            return;
        preferences.LastCaptureMode = mode;
        SavePreferences();
        RefreshCaptureBar();
    }

    internal Task RunCaptureAsync(CaptureMode mode, bool editOnEscape = false)
    {
        if (mode == CaptureMode.LastSilent)
        {
            OpenLastSilentCapture();
            return Task.CompletedTask;
        }
        if (mode == CaptureMode.Gif)
        {
            if (recording is not null)
            {
                recording.Stop();
                return Task.CompletedTask;
            }
            return RunAsync(async () =>
            {
                RememberCaptureMode(mode);
                await RecordGifAsync();
            });
        }
        return RunAsync(async () =>
        {
            RememberCaptureMode(mode);
            await CaptureAsync(mode, editOnEscape);
        });
    }

    // Counts down with the editor out of the way, then captures the last chosen mode (area, screen or window) as usual,
    // so the result follows the after-capture setting. Cancelling the countdown brings the editor back and captures nothing.
    internal Task RunDelayedCaptureAsync(int seconds, bool editOnEscape = false)
    {
        if (!DelayedCaptureAvailable || !DelayedCapture.Seconds.Contains(seconds))
            return Task.CompletedTask;
        return RunAsync(() => DelayedCaptureAsync(seconds, editOnEscape));
    }

    private async Task DelayedCaptureAsync(int seconds, bool editOnEscape)
    {
        var mode = DelayedCapture.TargetMode(LastCaptureMode);
        var token = closing.Token;
        var restore = HideEditorForDelay();
        var restored = false;
        try
        {
            var counted = await Countdown(seconds, token);
            // The editor is closing: nothing to bring back and nothing to capture.
            if (token.IsCancellationRequested)
                return;
            if (!counted)
            {
                restore();
                restored = true;
                if (IsVisible && WindowState != WindowState.Minimized)
                    ShowInfo("Capture cancelled.");
                return;
            }
            await CaptureAsync(mode, editOnEscape);
        }
        finally
        {
            if (!restored)
                restore();
        }
    }

    // Pinned captures may be picked by the region overlay's window detection; SnipIt's other windows may not.
    private IReadOnlyCollection<nint> PinHandles() =>
        [.. pins.Select(pin => pin.TryGetPlatformHandle()?.Handle ?? 0).Where(handle => handle != 0)];

    // The editor steps aside for the countdown (minimized on Windows, hidden elsewhere); the returned action puts it back.
    private Action HideEditorForDelay()
    {
        if (!IsVisible)
            return () => { };
        var previous = WindowState;
        if (platform.Windows)
        {
            if (previous == WindowState.Minimized)
                return () => { };
            WindowState = WindowState.Minimized;
            return () =>
            {
                if (!closing.IsCancellationRequested)
                    WindowState = previous;
            };
        }
        Hide();
        return () =>
        {
            if (!closing.IsCancellationRequested)
                Show();
        };
    }

    // Tests replace the screen capture so that no real capture starts.
    internal Func<CaptureMode, Task<byte[]?>>? CaptureSource { get; set; }

    // Tests replace the area selection (null = cancelled) and the screen grab, so no overlay opens and no screen is recorded.
    internal Func<CancellationToken, Task<PixelRect?>>? GifAreaSource { get; set; }
    internal Func<PixelRect, bool, byte[]>? GifSnapshotSource { get; set; }
    internal GifRecordingWindow? Recording => recording;

    private readonly List<GifPreviewWindow> gifPreviews = [];
    internal IReadOnlyList<GifPreviewWindow> GifPreviews => gifPreviews;

    // Records the chosen area (Windows). When the recording is stopped, the preview opens; the editor is back by then and free
    // for other work, and the recording is not added to the capture history (history holds still images).
    private async Task RecordGifAsync()
    {
        if (GifAreaSource is null && !OperatingSystem.IsWindows())
            return;
        var token = closing.Token;
        var prior = WindowState;
        var minimize = IsVisible && prior != WindowState.Minimized;
        if (minimize)
            WindowState = WindowState.Minimized;
        GifRecordingResult? result = null;
        try
        {
            if (minimize)
                await Task.Delay(350, token);
            var area = GifAreaSource is { } source ? await source(token) : await SelectGifAreaAsync(token);
            if (area is not { } bounds)
                return;

            recording = new GifRecordingWindow(bounds, preferences, token, GifSnapshotSource);
            recording.Show();
            result = await recording.Completion.WaitAsync(token);
        }
        finally
        {
            recording = null;
            if (minimize && !token.IsCancellationRequested)
                WindowState = prior;
        }
        if (result is null || token.IsCancellationRequested)
            return;
        if (result.Frames.Count == 0)
        {
            ShowInfo("Nothing was recorded.");
            return;
        }
        var preview = new GifPreviewWindow(result.Frames, preferences, () => Clock(), token);
        gifPreviews.Add(preview);
        preview.Closed += (_, _) => gifPreviews.Remove(preview);
        preview.Show();
        preview.Activate();
    }

    private async Task<PixelRect?> SelectGifAreaAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        var snapshot = await WindowsCapture.SnapshotAsync(token);
        var selection = await WindowsCaptureOverlay.SelectAsync(snapshot, editOnEscape: false, token, preferences, PinHandles());
        return selection.Bounds;
    }

    // A waiting automatic copy must not land after the capture and overwrite what it puts on the clipboard.
    // If no capture results, the edit that was waiting is copied after all.
    private async Task CaptureAsync(CaptureMode mode, bool editOnEscape)
    {
        var resumeAutoCopy = autoCopy.IsPending;
        autoCopy.Cancel();
        // The card must not end up in the screenshot; it comes back if nothing is captured.
        var hidCard = HideCardForCapture();
        var captured = false;
        try
        {
            captured = await CaptureCoreAsync(mode, editOnEscape);
        }
        finally
        {
            cardHiddenForCapture = false;
            if (!captured)
                RestoreCardAfterCapture(hidCard);
            if (resumeAutoCopy && !captured)
                autoCopy.Notify();
        }
    }

    private async Task<bool> CaptureCoreAsync(CaptureMode mode, bool editOnEscape)
    {
        var cancellationToken = closing.Token;
        if (OperatingSystem.IsMacOS() && !PlatformCapture.RequestMacScreenCaptureAccess())
        {
            ShowEditor();
            ShowError("Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt.");
            return false;
        }

        var (bytes, forceEditor, origin) = CaptureSource is { } source
            ? (await source(mode), false, (PixelPoint?)null)
            : OperatingSystem.IsWindows()
            ? await CaptureWindowsAsync(mode, editOnEscape, cancellationToken)
            : (OperatingSystem.IsMacOS()
                ? await CaptureWithEditorHiddenAsync(PlatformCapture.CaptureAsync, cancellationToken)
                : await PlatformCapture.CaptureAsync(cancellationToken), false, (PixelPoint?)null);

        if (bytes is null)
        {
            if (IsVisible && WindowState != WindowState.Minimized)
                ShowInfo("Capture cancelled.");
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows() && preferences.PlayCaptureSound)
            WindowsCapture.PlaySound();
        CaptureHistory.Entry? saved = null;
        if (preferences.CaptureHistory)
        {
            try { saved = CaptureHistory.Add(bytes); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ErrorLog.Write("history add", exception);
                ShowError("Could not add the capture to the history.");
            }
        }
        await FinishCaptureAsync(bytes, saved, forceEditor, origin);
        return true;
    }

    private async Task<byte[]?> CaptureWithEditorHiddenAsync(
        Func<CancellationToken, Task<byte[]?>> capture, CancellationToken cancellationToken)
    {
        var restoreEditor = IsVisible;
        if (restoreEditor)
            Hide();

        try
        {
            if (restoreEditor || cardHiddenForCapture)
                await Task.Delay(180, cancellationToken);
            return await capture(cancellationToken);
        }
        finally
        {
            if (restoreEditor && !cancellationToken.IsCancellationRequested)
                Show();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task<(byte[]? Bytes, bool ForceEditor, PixelPoint? Origin)> CaptureWindowsAsync(CaptureMode mode, bool editOnEscape, CancellationToken cancellationToken)
    {
        var previousState = WindowState;
        var target = mode == CaptureMode.Window
            ? WindowsCapture.GetCaptureWindow(TryGetPlatformHandle()?.Handle ?? 0)
            : 0;
        var shouldMinimize = IsVisible && previousState != WindowState.Minimized;
        if (shouldMinimize)
            WindowState = WindowState.Minimized;
        try
        {
            if (shouldMinimize)
                await Task.Delay(350, cancellationToken);
            else if (cardHiddenForCapture)
                await Task.Delay(120, cancellationToken);
            var snapshot = await WindowsCapture.SnapshotAsync(cancellationToken, preferences.IncludeCursor && mode != CaptureMode.Scrolling);
            var selection = mode is CaptureMode.Region or CaptureMode.Scrolling
                ? await WindowsCaptureOverlay.SelectAsync(snapshot, editOnEscape && mode == CaptureMode.Region, cancellationToken, preferences, PinHandles())
                : new WindowsCaptureOverlay.Selection(mode == CaptureMode.Window ? WindowsCapture.WindowBounds(target) : snapshot.Bounds);
            if (mode == CaptureMode.Scrolling && selection.Bounds is { } scrollingArea)
            {
                var first = await Task.Run(() => snapshot.Crop(scrollingArea), cancellationToken);
                return (await ScrollingCaptureWindow.CaptureAsync(scrollingArea, first, cancellationToken), false,
                    new PixelPoint(scrollingArea.X, scrollingArea.Y));
            }
            return selection.Bounds is { } region
                ? (await Task.Run(() => snapshot.Crop(region), cancellationToken), selection.OpenEditor, new PixelPoint(region.X, region.Y))
                : (null, false, null);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested && shouldMinimize)
                WindowState = previousState;
        }
    }
}
