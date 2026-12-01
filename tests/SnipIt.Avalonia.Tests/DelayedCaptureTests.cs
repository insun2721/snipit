using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Delayed capture: the countdown window (time moved by hand), the capture button's menu, the tray menu, and the flow in the
// editor with an injected countdown and capture. No real screen capture starts and no overlay opens.
internal static class DelayedCaptureTests
{
    internal static void Run()
    {
        Rules();
        CountdownWindowBehaviour();
        Menus();
        Flow();
        FlowPerPlatform();
        Results();
        ReviewFixes();
    }

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static string Json(CaptureMode last, int after = 0) =>
        $$"""{"CheckUpdates":false,"AfterCapture":{{after}},"LastCaptureMode":{{(int)last}}}""";

    private static readonly ShellPlatform Windows = new(true, false);

    private static void Rules()
    {
        CaptureMode[] taken = [CaptureMode.Region, CaptureMode.Desktop, CaptureMode.Window];
        foreach (var mode in taken)
            Check.Equal(mode, DelayedCapture.TargetMode(mode), $"Delayed capture: {mode} is delayed as it is");
        foreach (var mode in new[] { CaptureMode.Gif, CaptureMode.Scrolling, CaptureMode.LastSilent })
            Check.Equal(CaptureMode.Region, DelayedCapture.TargetMode(mode), $"Delayed capture: {mode} falls back to the area");
        Check.That(DelayedCapture.Seconds.SequenceEqual([3, 5, 10]), "Delayed capture: three, five and ten seconds");
        Check.Equal("Capture in 5 seconds", DelayedCapture.MenuText(5), "Delayed capture: button menu text");
        Check.Equal("10 seconds", DelayedCapture.TrayText(10), "Delayed capture: tray menu text");
    }

    private static void CountdownWindowBehaviour()
    {
        using var clock = new FakeClock();
        var window = new CountdownWindow(3);
        window.Show();
        Dispatcher();
        Check.That(window.Remaining == 3 && window.NumberText == "3" && !window.Completion.IsCompleted, "Countdown: starts at the chosen seconds");
        Check.That(window.Topmost && !window.ShowInTaskbar && !window.ShowActivated, "Countdown: on top, out of the taskbar, and it does not take the focus");
        clock.Advance(0.9);
        Check.That(window.NumberText == "3", "Countdown: nothing changes before a second has passed");
        clock.Advance(0.2);
        Check.That(window.Remaining == 2 && window.NumberText == "2", "Countdown: one second later it shows 2");
        clock.Advance(1);
        Check.That(window.NumberText == "1" && !window.Completion.IsCompleted, "Countdown: then 1");
        clock.Advance(1);
        Check.That(window.NumberText == "0" && window.Completion.IsCompleted && window.Completion.Result, "Countdown: at zero it completes with true");
        Check.Equal(0, clock.Pending, "Countdown: no timer is left running");
        window.Cancel();
        Check.That(window.Completion.Result, "Countdown: cancelling after it ended changes nothing");
        window.Close();
        Check.That(window.Completion.Result, "Countdown: closing after it ended keeps the result");

        var cancelled = new CountdownWindow(5);
        cancelled.Show();
        Dispatcher();
        clock.Advance(2);
        cancelled.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(cancelled.Completion.IsCompleted && !cancelled.Completion.Result, "Countdown: the Cancel button ends it with false");
        Check.Equal(0, clock.Pending, "Countdown: cancelling stops the timer");
        clock.Advance(10);
        Check.Equal(3, cancelled.Remaining, "Countdown: after cancelling the time stays where it was");
        cancelled.Close();

        var escaped = new CountdownWindow(5);
        escaped.Show();
        Dispatcher();
        escaped.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        Check.That(escaped.Completion.IsCompleted && !escaped.Completion.Result, "Countdown: Esc ends it with false");
        escaped.Close();

        var closed = new CountdownWindow(5);
        closed.Show();
        Dispatcher();
        closed.Close();
        Check.That(closed.Completion.IsCompleted && !closed.Completion.Result && clock.Pending == 0, "Countdown: closing the window early cancels it");

        foreach (var (scale, label) in new[] { (1.25, "125%"), (1.5, "150%"), (1.75, "175%") })
        {
            var placed = new CountdownWindow(3);
            placed.Show();
            Dispatcher();
            var area = new ScreenArea(new PixelRect(-1920, 0, 1920, 1040), scale);
            placed.PlaceOn(area);
            placed.UpdateLayout();
            var size = placed.ClientSize;
            var expected = OverlayGeometry.CountdownOrigin(area, size, CountdownWindow.TopGap - CountdownWindow.ShadowMargin);
            Check.That(placed.Position == expected && placed.Position.X >= -1920 && placed.Position.X + size.Width * scale <= 0 + 1,
                $"Countdown: placed at the top center of a monitor at negative coordinates ({label})");
            placed.Close();
        }
    }

    private static void Dispatcher() => global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    private static void Menus()
    {
        using (var shell = new ShellTests.Shell(platform: Windows, json: Json(CaptureMode.Region)))
        {
            var window = shell.Window;
            Check.That(window.DelayedCaptureAvailable && window.CaptureButton.ContextMenu is { } menu, "Delayed capture menu: the capture button has a context menu (right-click, long press)");
            Check.That(window.DelayItems.Select(item => item.Header as string).SequenceEqual(["Capture in 3 seconds", "Capture in 5 seconds", "Capture in 10 seconds"]),
                "Delayed capture menu: 3, 5 and 10 seconds");
            Check.Equal("Delayed capture: Select area", window.DelayTargetText, "Delayed capture menu: names the mode it will capture");
            Check.That(window.ToolTipOf(window.CaptureButton)?.Contains("Right-click or hold for a delayed capture") == true, "Delayed capture menu: the button's tooltip points to it");
            window.RememberCaptureMode(CaptureMode.Desktop);
            Check.Equal("Delayed capture: Full screen", window.DelayTargetText, "Delayed capture menu: the target follows the last mode");
            window.RememberCaptureMode(CaptureMode.Gif);
            Check.Equal("Delayed capture: Select area", window.DelayTargetText, "Delayed capture menu: GIF falls back to the area, and the menu says so");
            Check.Equal(CaptureMode.Gif, window.LastCaptureMode, "Delayed capture menu: the last mode itself is untouched");

            var tray = Program.DelayedCaptureMenu(window);
            Check.That(tray is not null && tray.Header == "Delayed capture" && tray.Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header).SequenceEqual(["3 seconds", "5 seconds", "10 seconds"]),
                "Delayed capture tray: a submenu with 3, 5 and 10 seconds");
        }
        using (var shell = new ShellTests.Shell(platform: Windows, json: """{"CheckUpdates":false,"KoreanInterface":true}"""))
        {
            Check.That(shell.Window.DelayItems.Select(item => item.Header as string).SequenceEqual(["3초 후 캡처", "5초 후 캡처", "10초 후 캡처"]) &&
                shell.Window.DelayTargetText == "지연 캡처: 영역 선택", "Delayed capture menu: translated into Korean");
            Check.Equal("지연 캡처", Program.DelayedCaptureMenu(shell.Window)!.Header, "Delayed capture tray: translated into Korean");
            UiLanguage.Korean = false;
        }
        using (var shell = new ShellTests.Shell(platform: new ShellPlatform(false, true)))
            Check.That(shell.Window.DelayedCaptureAvailable && shell.Window.DelayItems.Count == 3 && Program.DelayedCaptureMenu(shell.Window) is not null,
                "Delayed capture menu: macOS offers it too (area capture)");
        using (var shell = new ShellTests.Shell(platform: new ShellPlatform(false, false)))
        {
            var window = shell.Window;
            Check.That(!window.DelayedCaptureAvailable && window.DelayItems.Count == 0 && window.CaptureButton.ContextMenu is null && Program.DelayedCaptureMenu(window) is null,
                "Delayed capture menu: Linux has no menu and no tray entry");
            Check.That(window.ToolTipOf(window.CaptureButton)?.Contains("delayed") != true, "Delayed capture menu: and no tooltip about it");
            var started = false;
            window.Countdown = (_, _) =>
            {
                started = true;
                return Task.FromResult(true);
            };
            Check.That(window.RunDelayedCaptureAsync(3).IsCompleted && !started, "Delayed capture: ignored where it is not offered");
        }
    }

    private sealed class Probe
    {
        internal List<int> Counts { get; } = [];
        internal List<CaptureMode> Captured { get; } = [];
        internal TaskCompletionSource<bool> Countdown { get; private set; } = new();
        internal WindowState StateDuringCountdown { get; private set; }
        internal bool VisibleDuringCountdown { get; private set; }
        internal bool BusyDuringCountdown { get; private set; }
        internal CancellationToken Token { get; private set; }

        internal Probe(EditorWindow window, byte[] png)
        {
            window.Countdown = (seconds, token) =>
            {
                Counts.Add(seconds);
                Token = token;
                StateDuringCountdown = window.WindowState;
                VisibleDuringCountdown = window.IsVisible;
                BusyDuringCountdown = window.IsBusy;
                Countdown = new TaskCompletionSource<bool>();
                return Countdown.Task;
            };
            window.CaptureSource = mode =>
            {
                Captured.Add(mode);
                return Task.FromResult<byte[]?>(png);
            };
        }
    }

    // Review round: cancel wording, holding the capture button, and an editor that closes during the countdown.
    private static void ReviewFixes()
    {
        var window = new CountdownWindow(3);
        window.Show();
        Dispatcher();
        var text = window.GetVisualText();
        Check.That(text.Contains("Press Cancel, or click this window and then Esc") && !text.Contains("Esc to cancel"),
            "Countdown: the hint says how to cancel (button, or Esc after clicking the window)");
        Check.Equal(DelayedCapture.CancelHint, ToolTip.GetTip(window.CancelButton) as string, "Countdown: the Cancel button's tooltip says the same");
        window.Close();
        UiLanguage.Korean = true;
        var korean = new CountdownWindow(3);
        korean.Show();
        Dispatcher();
        Check.That(korean.GetVisualText().Contains("[취소]를 누르거나 창을 클릭한 뒤 Esc"), "Countdown: the cancel hint is translated into Korean");
        korean.Close();
        UiLanguage.Korean = false;

        using (var shell = new ShellTests.Shell(platform: Windows, json: Json(CaptureMode.Region)))
        {
            var button = shell.Window.CaptureButton;
            var menu = button.ContextMenu!;
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Check.That(items.Length == 5 && items[^1].Header as string == "Cancel: the countdown's button, or Esc after clicking it" && !items[^1].IsEnabled,
                "Delayed capture menu: ends with a note on how to cancel");
            Check.That(shell.Window.ToolTipOf(button)?.Contains("Right-click or hold for a delayed capture") == true, "Delayed capture menu: the tooltip names right-click and hold");
            // Hold the mouse button on the capture button: the menu opens and the release does not start a capture.
            using var clock = new FakeClock();
            var captured = 0;
            shell.Window.CaptureSource = _ =>
            {
                captured++;
                return Task.FromResult<byte[]?>(Png(40));
            };
            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), shell.Window)!.Value;
            shell.Window.MouseDown(center, MouseButton.Left);
            clock.Advance(EditorWindow.HoldDelay - TimeSpan.FromMilliseconds(100));
            Check.That(!menu.IsOpen, "Delayed capture menu: before the hold time the menu is not open");
            clock.Advance(0.2);
            shell.Pump();
            Check.That(menu.IsOpen, "Delayed capture menu: holding the mouse button on the capture button opens the menu");
            shell.Window.MouseUp(center, MouseButton.Left);
            shell.Pump();
            Check.That(captured == 0 && !shell.Window.IsBusy, "Delayed capture menu: letting go after the hold does not capture");
            menu.Close();
            shell.Pump();

            // A short click still captures and starts no hold; moving away cancels the hold; a pending hold leaves nothing behind.
            var baseline = clock.Pending;
            shell.Window.MouseDown(center, MouseButton.Left);
            Check.Equal(baseline + 1, clock.Pending, "Delayed capture menu: pressing starts the hold timer");
            shell.Window.MouseUp(center, MouseButton.Left);
            Check.That(ShellTests.WaitUntil(() => captured == 1 && !shell.Window.IsBusy) && !menu.IsOpen, "Delayed capture menu: a short click captures and the menu stays closed");
            clock.Advance(2);
            Check.That(!menu.IsOpen, "Delayed capture menu: a short click never opens the menu later");

            baseline = clock.Pending;
            shell.Window.MouseDown(center, MouseButton.Left);
            shell.Window.MouseMove(new Point(center.X + 40, center.Y));
            Check.Equal(baseline, clock.Pending, "Delayed capture menu: moving the pointer away during the press cancels the hold");
            shell.Window.MouseUp(new Point(center.X + 40, center.Y), MouseButton.Left);
            shell.Pump();
            Check.That(!menu.IsOpen, "Delayed capture menu: and the menu stays closed");

            // Right-click is the other way in: the press of another button starts no hold.
            baseline = clock.Pending;
            shell.Window.MouseDown(center, MouseButton.Right);
            Check.Equal(baseline, clock.Pending, "Delayed capture menu: a right press starts no hold");
            shell.Window.MouseUp(center, MouseButton.Right);
            shell.Pump();
            menu.Close();
        }
        AfterCaptureTests.ClearHistory();

        // The editor closes during the countdown: no capture, nothing brought back, no error.
        foreach (var ran in new[] { true, false })
        {
            var shell = new ShellTests.Shell(platform: Windows, json: AfterCaptureTests.Json(0));
            var probe = new Probe(shell.Window, Png(100));
            var run = shell.Window.RunDelayedCaptureAsync(3);
            Check.That(probe.Counts.Count == 1 && !probe.Token.IsCancellationRequested, $"Delayed capture (closing, {ran}): setup - counting, token alive");
            shell.Window.Close();
            Check.That(probe.Token.IsCancellationRequested, $"Delayed capture (closing, {ran}): closing the editor cancels the countdown's token");
            probe.Countdown.SetResult(ran);
            Check.That(ShellTests.WaitUntil(() => run.IsCompleted), $"Delayed capture (closing, {ran}): the run ends");
            Check.That(!run.IsFaulted && probe.Captured.Count == 0 && shell.Window.QuickCard is null,
                $"Delayed capture (closing, {ran}): nothing is captured, nothing touches the closed editor, no exception");
            File.Delete(ShellTests.SettingsFile);
        }
        AfterCaptureTests.ClearHistory();
    }

    private static byte[] Png(int width) => TestImages.Png(width, 200, SKColors.Orange);

    private static void Flow()
    {
        AfterCaptureTests.ClearHistory();
        using var shell = new ShellTests.Shell(platform: Windows, json: AfterCaptureTests.Json(0));
        var window = shell.Window;
        var probe = new Probe(window, Png(321));

        // The full run: countdown, then the capture, then the quick card; the editor is away only while it counts down.
        var item = window.DelayItems[1];
        Click(item);
        shell.Pump();
        Check.That(probe.Counts.SequenceEqual([5]) && probe.Captured.Count == 0, "Delayed capture: the menu item starts a countdown of its seconds, no capture yet");
        Check.That(probe.StateDuringCountdown == WindowState.Minimized && window.WindowState == WindowState.Minimized,
            "Delayed capture: the editor steps aside (minimized) while counting down");
        Check.That(window.IsBusy && probe.BusyDuringCountdown && !window.CaptureButton.IsEnabled, "Delayed capture: the editor is busy during the countdown");

        var other = window.RunCaptureAsync(CaptureMode.Region);
        var again = window.RunDelayedCaptureAsync(3);
        Check.That(other.IsCompleted && again.IsCompleted && probe.Counts.Count == 1 && probe.Captured.Count == 0,
            "Delayed capture: a capture or another delayed capture while counting is ignored");

        probe.Countdown.SetResult(true);
        Check.That(ShellTests.WaitUntil(() => !window.IsBusy), "Delayed capture: the capture finishes");
        shell.Pump();
        Check.That(probe.Captured.SequenceEqual([CaptureMode.Region]), "Delayed capture: it captures once, in the last mode (area)");
        Check.That(window.WindowState == WindowState.Normal && window.IsVisible, "Delayed capture: the editor is back afterwards");
        Check.That(window.QuickCard is { IsVisible: true } card && card.Png.SequenceEqual(Png(321)), "Delayed capture: the result follows the after-capture setting (quick card)");
        lock (shell.Clipboard)
            Check.Equal(1, shell.Clipboard.Count, "Delayed capture: the capture is copied once, like any capture");
        Check.Equal(1, CaptureHistory.List().Length, "Delayed capture: the capture goes into the history");
        Check.Equal(CaptureMode.Region, window.LastCaptureMode, "Delayed capture: the last mode is unchanged");

        // Cancel: nothing is captured and the editor comes back.
        var cancelled = window.RunDelayedCaptureAsync(3);
        Check.That(window.WindowState == WindowState.Minimized, "Delayed capture (cancel): setup - the editor stepped aside");
        probe.Countdown.SetResult(false);
        Check.That(ShellTests.WaitUntil(() => cancelled.IsCompleted && !window.IsBusy), "Delayed capture (cancel): the run ends");
        shell.Pump();
        Check.That(probe.Captured.Count == 1, "Delayed capture (cancel): nothing is captured");
        Check.That(window.WindowState == WindowState.Normal && window.IsVisible && window.CaptureButton.IsEnabled, "Delayed capture (cancel): the editor is restored and usable");
        Check.That(window.ToastArea.Toasts.Any(toast => toast.Message == "Capture cancelled."), "Delayed capture (cancel): the editor says it was cancelled");
        lock (shell.Clipboard)
            Check.Equal(1, shell.Clipboard.Count, "Delayed capture (cancel): the clipboard is untouched");
        Check.Equal(1, CaptureHistory.List().Length, "Delayed capture (cancel): the history is untouched");
        Check.That(window.QuickCard is { IsVisible: true } && window.QuickCard.Png.SequenceEqual(Png(321)), "Delayed capture (cancel): the earlier card is untouched");

        // A failing capture still brings the editor back.
        window.CaptureSource = _ => throw new InvalidOperationException("boom");
        var failing = window.RunDelayedCaptureAsync(3);
        probe.Countdown.SetResult(true);
        Check.That(ShellTests.WaitUntil(() => failing.IsCompleted && !window.IsBusy), "Delayed capture (failure): the run ends");
        shell.Pump();
        Check.That(window.WindowState == WindowState.Normal && window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error),
            "Delayed capture (failure): the editor is restored and shows the error");

        // After a countdown the editor works for a normal capture again.
        window.CaptureSource = _ => Task.FromResult<byte[]?>(Png(222));
        AfterCaptureTests.Capture(shell, Png(222));
        Check.That(window.QuickCard!.Png.SequenceEqual(Png(222)), "Delayed capture: afterwards a normal capture works");
        AfterCaptureTests.ClearHistory();
    }

    private static void FlowPerPlatform()
    {
        // Screen and window captures wait too and use their own mode.
        foreach (var (last, expected) in new[]
        {
            (CaptureMode.Desktop, CaptureMode.Desktop), (CaptureMode.Window, CaptureMode.Window),
            (CaptureMode.Gif, CaptureMode.Region), (CaptureMode.Scrolling, CaptureMode.Region)
        })
        {
            AfterCaptureTests.ClearHistory();
            using var shell = new ShellTests.Shell(platform: Windows, json: Json(last));
            var probe = new Probe(shell.Window, Png(100));
            var run = shell.Window.RunDelayedCaptureAsync(3);
            probe.Countdown.SetResult(true);
            Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), $"Delayed capture ({last}): the run ends");
            Check.That(probe.Captured.SequenceEqual([expected]) && shell.Window.LastCaptureMode == last,
                $"Delayed capture ({last}): captures {expected} and does not change the remembered mode");
            AfterCaptureTests.ClearHistory();
        }

        // macOS: hidden rather than minimized, and shown again.
        AfterCaptureTests.ClearHistory();
        using (var shell = new ShellTests.Shell(platform: new ShellPlatform(false, true), json: AfterCaptureTests.Json(0)))
        {
            var probe = new Probe(shell.Window, Png(100));
            var cancelled = shell.Window.RunDelayedCaptureAsync(10);
            Check.That(!shell.Window.IsVisible && probe.Counts.SequenceEqual([10]), "Delayed capture (macOS): the editor is hidden during the countdown");
            probe.Countdown.SetResult(false);
            Check.That(ShellTests.WaitUntil(() => cancelled.IsCompleted && !shell.Window.IsBusy), "Delayed capture (macOS, cancel): the run ends");
            shell.Pump();
            Check.That(shell.Window.IsVisible && probe.Captured.Count == 0, "Delayed capture (macOS, cancel): the editor is shown again and nothing was captured");

            var run = shell.Window.RunDelayedCaptureAsync(3);
            probe.Countdown.SetResult(true);
            Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), "Delayed capture (macOS): the run ends");
            shell.Pump();
            Check.That(shell.Window.IsVisible && probe.Captured.SequenceEqual([CaptureMode.Region]) && shell.Window.QuickCard is not null,
                "Delayed capture (macOS): captures the area, shows the card and brings the editor back");
        }
        AfterCaptureTests.ClearHistory();

        // An editor that is already hidden (in the tray) stays hidden; the card shows.
        using (var shell = new ShellTests.Shell(platform: Windows, json: AfterCaptureTests.Json(0)))
        {
            shell.Window.Hide();
            var probe = new Probe(shell.Window, Png(100));
            var run = shell.Window.RunDelayedCaptureAsync(3);
            Check.That(!probe.VisibleDuringCountdown, "Delayed capture (tray): setup - the editor was hidden");
            probe.Countdown.SetResult(true);
            Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), "Delayed capture (tray): the run ends");
            shell.Pump();
            Check.That(!shell.Window.IsVisible && shell.Window.QuickCard is { IsVisible: true }, "Delayed capture (tray): the editor stays in the tray and the card appears");
        }
        AfterCaptureTests.ClearHistory();

        // An editor that was maximized comes back maximized.
        using (var shell = new ShellTests.Shell(platform: Windows, json: AfterCaptureTests.Json(0)))
        {
            shell.Window.WindowState = WindowState.Maximized;
            shell.Pump();
            var probe = new Probe(shell.Window, Png(100));
            var run = shell.Window.RunDelayedCaptureAsync(3);
            probe.Countdown.SetResult(false);
            ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy);
            shell.Pump();
            Check.Equal(WindowState.Maximized, shell.Window.WindowState, "Delayed capture (cancel): a maximized editor is maximized again");
        }
    }

    private static void Results()
    {
        // The result follows AfterCapture exactly like any other capture.
        AfterCaptureTests.ClearHistory();
        using (var shell = new ShellTests.Shell(platform: Windows, json: AfterCaptureTests.Json(1)))
        {
            var probe = new Probe(shell.Window, Png(260));
            var run = shell.Window.RunDelayedCaptureAsync(3);
            probe.Countdown.SetResult(true);
            Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), "Delayed capture (editor): the run ends");
            shell.Pump();
            Check.That(shell.Window.QuickCard is null && shell.Surface.Document is { } document && document.Region.Width == 260,
                "Delayed capture (editor): the capture opens in the editor");
            lock (shell.Clipboard)
                Check.Equal(1, shell.Clipboard.Count, "Delayed capture (editor): copied once");
        }
        AfterCaptureTests.ClearHistory();
        using (var shell = new ShellTests.Shell(platform: Windows, json: AfterCaptureTests.Json(2)))
        {
            var probe = new Probe(shell.Window, Png(150));
            var run = shell.Window.RunDelayedCaptureAsync(3);
            probe.Countdown.SetResult(true);
            Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), "Delayed capture (copy only): the run ends");
            shell.Pump();
            lock (shell.Clipboard)
                Check.That(shell.Clipboard.Count == 1 && shell.Window.QuickCard is null && shell.Surface.Document is null,
                    "Delayed capture (copy only): copied, no card, editor does not open it");
        }
        AfterCaptureTests.ClearHistory();
    }
}
