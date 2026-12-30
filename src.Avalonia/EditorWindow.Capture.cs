using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    // atPointer: started by a global shortcut, so a scrolling capture begins on the content under the pointer.
    internal Task RunCaptureAsync(CaptureMode mode, bool pin = false, bool atPointer = false)
    {
        if (mode == CaptureMode.LastSilent)
        {
            OpenLastSilentCapture();
            return Task.CompletedTask;
        }
        if (mode == CaptureMode.Gif)
        {
            if ((OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && recording is not null)
            {
                recording.Stop();
                return Task.CompletedTask;
            }
            return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()
                ? RunAsync(RecordGifAsync) : Task.CompletedTask;
        }
        if (OperatingSystem.IsWindows() && atPointer && (mode is CaptureMode.Region or CaptureMode.Desktop or CaptureMode.Window) &&
            WindowsCapture.ForegroundClient() is { } foreground &&
            Screens.All.FirstOrDefault(screen => foreground.Bounds.Intersect(screen.Bounds) == screen.Bounds) is { } screen)
        {
            // Full-screen apps can minimize when an editor or selection overlay takes the foreground.
            return CaptureFullscreenAsync(foreground.Handle, screen.Bounds, mode);
        }
        return RunAsync(() => CaptureAsync(mode, pin, atPointer));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private Task CaptureFullscreenAsync(nint window, PixelRect screen, CaptureMode mode) => RunAsync(async () =>
    {
        var token = closing.Token;
        var bounds = mode == CaptureMode.Desktop ? (PixelRect?)null : screen;
        var snapshot = await Task.Run(() => WindowsCapture.IsForeground(window)
            ? WindowsCapture.Snapshot(bounds, preferences.IncludeCursor) : null, token);
        token.ThrowIfCancellationRequested();
        if (snapshot is null || !WindowsCapture.IsForeground(window))
            return;
        if (preferences.PlayCaptureSound)
            WindowsCapture.PlaySound();
        await FinishStillCaptureAsync(snapshot.Png, mode, forceEditor: false, pin: false, keepForeground: true);
    });

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private async Task RecordGifAsync()
    {
        if (OperatingSystem.IsMacOS() && !PlatformCapture.RequestMacScreenCaptureAccess())
        {
            ShowEditor();
            SetStatus("Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt.");
            return;
        }
        var token = closing.Token;
        await DismissCaptureNotificationsAsync(token);
        var prior = WindowState;
        // A Mac and Linux hide the editor rather than minimize it, which takes longer and stays in the way.
        var hide = (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && IsVisible;
        var minimize = !hide && IsVisible && prior != WindowState.Minimized;
        byte[]? gif;
        var diskFull = false;
        if (minimize)
            WindowState = WindowState.Minimized;
        if (hide)
            Hide();
        try
        {
            if (minimize || hide)
                await Task.Delay(hide ? 200 : 350, token);
            var fps = preferences.GifFramesPerSecond is 15 or 30 or 60 ? preferences.GifFramesPerSecond : 30;
            var selection = await new GifSelectionWindow(Math.Clamp(preferences.GifMaxSeconds, 1, 180), fps) { Icon = Icon }
                .SelectAsync(token);
            if (selection is not { } area)
                return;
            // On Wayland the desktop asks which screen to share; the recording reads the area from that cast.
            using var cast = OperatingSystem.IsLinux() && !LinuxSession.IsX11
                ? await LinuxScreenCast.StartAsync(preferences.IncludeCursor, scroll: false, token) : null;
            if (OperatingSystem.IsLinux() && !LinuxSession.IsX11 && cast is null)
                return;

            recording = new GifRecordingWindow(area, preferences, token);
            recording.Show();
            gif = await recording.Completion.WaitAsync(token);
            diskFull = recording.StoppedForDiskSpace;
        }
        finally
        {
            recording = null;
            if (minimize && !token.IsCancellationRequested)
                WindowState = prior;
            if (hide && !token.IsCancellationRequested)
                Show();
        }
        if (gif is not null)
        {
            await FinishStillCaptureAsync(gif, CaptureMode.Gif, forceEditor: true, pin: false);
            if (diskFull)
                SetStatus("The recording stopped early because the disk is almost full.", keep: true);
        }
    }

    private void CloseCaptureNotifications()
    {
        captureToast?.Close();
        quickCaptureCard?.Close();
    }

    private async Task DismissCaptureNotificationsAsync(CancellationToken token)
    {
        var visible = captureToast?.IsVisible == true || quickCaptureCard?.IsVisible == true;
        CloseCaptureNotifications();
        if (visible)
            await Task.Delay(180, token);
    }

    private void ShowCaptureToast()
    {
        captureToast?.Close();
        var screen = Screens.Primary;
        if (screen is null)
            return;

        var open = new Button { Content = "Edit", Classes = { "dialogAction", "primary" } };
        var save = new Button { Content = "Save", Classes = { "dialogAction" } };
        var toast = new Window
        {
            Title = "SnipIt capture copied", Classes = { "secondary" }, Width = 375, Height = 63,
            WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(screen.WorkingArea.Right - (int)(391 * screen.Scaling),
                screen.WorkingArea.Bottom - (int)(79 * screen.Scaling)),
            Content = new Border { Padding = new Thickness(12), Classes = { "secondaryPanel" },
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new TextBlock { Text = UiLanguage.Get("Capture copied to clipboard"),
                        VerticalAlignment = VerticalAlignment.Center }, open, save } } }
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) => toast.Close();
        open.Click += (_, _) => { toast.Close(); OpenLastSilentCapture(); };
        save.Click += async (_, _) =>
        {
            toast.Close();
            if (lastSilentCapture is not { } bytes)
                return;
            if (!preferences.SilentSaveToFolder)
                ShowEditor();
            await RunAsync(() => SaveImageAsync(bytes, preferences.SilentSaveToFolder));
        };
        toast.Closed += (_, _) =>
        {
            timer.Stop();
            if (captureToast == toast) captureToast = null;
        };
        captureToast = toast;
        UiLanguage.Apply(toast);
        toast.Show();
        timer.Start();
    }

    private async Task ShowCaptureQuickCardAsync(byte[] bytes, Screen screen)
    {
        var message = "Capture ready";
        var copyFailed = false;
        if (preferences.CopyOnCapture)
        {
            try
            {
                await CopyImageAsync(bytes);
                message = "Capture copied to clipboard";
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                message = "Could not copy the capture.";
                copyFailed = true;
            }
        }
        closing.Token.ThrowIfCancellationRequested();
        var card = new CaptureQuickCard(bytes, screen, message, copyFailed, OpenLastSilentCapture,
            () => SaveImageAsync(bytes, directly: true), () => ShowPinnedImage(bytes)) { Icon = Icon };
        card.Closed += (_, _) =>
        {
            if (ReferenceEquals(quickCaptureCard, card))
                quickCaptureCard = null;
        };
        quickCaptureCard = card;
        try { card.Show(); }
        catch
        {
            card.Close();
            throw;
        }
    }

    private async Task CaptureAsync(CaptureMode mode, bool pin, bool atPointer)
    {
        var cancellationToken = closing.Token;
        if (OperatingSystem.IsMacOS() && !PlatformCapture.RequestMacScreenCaptureAccess())
        {
            ShowEditor();
            SetStatus("Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt.");
            return;
        }
        if (OperatingSystem.IsMacOS() && mode == CaptureMode.Scrolling && !MacScreen.AccessibilityTrusted(prompt: true))
        {
            ShowEditor();
            SetStatus("Allow SnipIt under System Settings → Privacy & Security → Accessibility so it can scroll other apps, then try again.");
            return;
        }

        await DismissCaptureNotificationsAsync(cancellationToken);
        var (bytes, forceEditor) = OperatingSystem.IsWindows()
            ? await CaptureWindowsAsync(mode, atPointer, cancellationToken)
            : OperatingSystem.IsMacOS() && mode == CaptureMode.Scrolling
            ? (await CaptureMacScrollingAsync(atPointer, cancellationToken), true)
            : OperatingSystem.IsMacOS() && mode == CaptureMode.Region && !preferences.UsesMacSystemSelection
            ? (await CaptureMacAreaAsync(pin, cancellationToken), false)
            : OperatingSystem.IsLinux()
            ? await CaptureLinuxAsync(mode, atPointer, cancellationToken)
            : (OperatingSystem.IsMacOS() || pin || preferences.PinNewCaptures
                ? await CaptureWithEditorHiddenAsync(token => PlatformCapture.CaptureAsync(mode, preferences.IncludeCursor, token),
                    cancellationToken)
                : await PlatformCapture.CaptureAsync(mode, preferences.IncludeCursor, cancellationToken), false);

        if (bytes is null)
        {
            // Cancelling a capture, such as with Esc in the area selection, comes back to the editor even when it was
            // closed to the tray before.
            ShowEditor();
            SetStatus("Capture cancelled.");
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if ((OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && preferences.PlayCaptureSound)
            ScreenAccess.PlaySound();
        await FinishStillCaptureAsync(bytes, mode, forceEditor, pin);
    }

    private async Task FinishStillCaptureAsync(byte[] bytes, CaptureMode mode, bool forceEditor, bool pin,
        bool keepForeground = false)
    {
        CaptureHistory.Entry? saved = null;
        string? historyError = null;
        if (preferences.CaptureHistory)
        {
            try
            {
                saved = CaptureHistory.Add(bytes, gif: mode == CaptureMode.Gif);
                CaptureHistory.Trim(preferences.HistoryLimit);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                historyError = exception.Message;
            }
        }
        var pinCapture = (pin || preferences.PinNewCaptures) && (!forceEditor || mode == CaptureMode.Scrolling);
        var silentCapture = !forceEditor && SilentCapture;
        var cardScreen = !forceEditor && !pinCapture && !silentCapture && preferences.ShowCaptureQuickCard
            ? (IsVisible ? Screens.ScreenFromWindow(this) : null) ?? Screens.Primary
            : null;
        if (keepForeground)
        {
            lastSilentCapture = bytes;
            lastSilentHistory = saved;
        }
        else if (pinCapture || silentCapture || cardScreen is not null)
        {
            if (silentCapture || cardScreen is not null)
            {
                lastSilentCapture = bytes;
                lastSilentHistory = saved;
            }
            if (pinCapture)
                ShowPinnedImage(bytes);
            if (cardScreen is not null)
                await ShowCaptureQuickCardAsync(bytes, cardScreen);
            else
            {
                if (silentCapture || preferences.CopyOnCapture)
                    await CopyImageAsync(bytes);
                if (!pinCapture)
                    ShowCaptureToast();
            }
            if (HistoryRail.IsVisible && IsVisible)
                HistoryPanel.Reload(saved);
            if (historyError is not null)
                SetStatus(historyError);
            return;
        }
        ShowImage(bytes, preserveGif: mode == CaptureMode.Gif);
        historyEntry = saved;
        if (!keepForeground)
            ShowEditor();
        if (HistoryRail.IsVisible)
            HistoryPanel.Reload(saved);
        if (preferences.CopyOnCapture || (keepForeground && silentCapture))
        {
            await CopyImageAsync(bytes);
            SetStatus("Capture copied to clipboard.");
        }
        if (historyError is not null)
            SetStatus(historyError);
    }

    private async Task<byte[]?> CaptureWithEditorHiddenAsync(
        Func<CancellationToken, Task<byte[]?>> capture, CancellationToken cancellationToken, int hideDelay = 180)
    {
        var restoreEditor = IsVisible;
        if (restoreEditor)
            Hide();

        try
        {
            if (restoreEditor)
                await Task.Delay(hideDelay, cancellationToken);
            return await capture(cancellationToken);
        }
        finally
        {
            if (restoreEditor && !cancellationToken.IsCancellationRequested)
                Show();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task<(byte[]? Bytes, bool ForceEditor)> CaptureWindowsAsync(CaptureMode mode, bool atPointer,
        CancellationToken cancellationToken)
    {
        var previousState = WindowState;
        var shouldMinimize = IsVisible && previousState != WindowState.Minimized;
        // Read before the editor moves away: a pointer resting on SnipIt itself names no page to scroll.
        var scrollPoint = mode == CaptureMode.Scrolling && atPointer && WindowsCapture.PointerPosition() is { } pointer &&
            !WindowsCapture.IsOwnWindowAt(pointer) ? pointer : (PixelPoint?)null;
        if (shouldMinimize)
            WindowState = WindowState.Minimized;
        try
        {
            if (shouldMinimize)
                await Task.Delay(350, cancellationToken);
            if (scrollPoint is { } underPointer)
                return (await CaptureScrollingAsync(underPointer, !shouldMinimize, cancellationToken), true);
            var snapshot = await WindowsCapture.SnapshotAsync(cancellationToken,
                preferences.IncludeCursor && mode is CaptureMode.Region or CaptureMode.Desktop);
            var selection = mode is CaptureMode.Region or CaptureMode.Scrolling or CaptureMode.Window
                ? await WindowsCaptureOverlay.SelectAsync(snapshot,
                    cancellationToken, preferences, mode)
                : new WindowsCaptureOverlay.Selection(snapshot.Bounds);
            if (mode == CaptureMode.Scrolling)
            {
                if (selection.Point is not { } picked)
                    return (null, false);
                // The overlay is gone and the clicked window has come forward by the time the page is looked up.
                await Task.Delay(180, cancellationToken);
                return (await CaptureScrollingAsync(picked, !shouldMinimize, cancellationToken), true);
            }
            if (selection.Window != 0)
            {
                if (!WindowsCapture.ActivateCaptureWindow(selection.Window))
                    throw new InvalidOperationException("Could not bring the selected window to the front.");
                await Task.Delay(180, cancellationToken);
                var area = WindowsCapture.ForegroundWindowBounds(selection.Window).Intersect(snapshot.Bounds);
                if (area.Width <= 0 || area.Height <= 0)
                    throw new InvalidOperationException("No active window is available to capture.");
                return (await Task.Run(() => WindowsCapture.Snapshot(area, preferences.IncludeCursor).Png, cancellationToken), false);
            }
            return selection.Bounds is { } region
                ? (await Task.Run(() => snapshot.Crop(region), cancellationToken), false)
                : (null, false);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested && shouldMinimize)
                WindowState = previousState;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private async Task<byte[]?> CaptureMacAreaAsync(bool pin, CancellationToken cancellationToken)
    {
        var front = IsVisible ? 0 : MacScreen.FrontProcess();
        // The editor has to be off the screen before the still picture of it is taken.
        var bytes = await CaptureWithEditorHiddenAsync(
            [System.Runtime.Versioning.SupportedOSPlatform("macos")] (token) => MacAreaPicker.PickAsync(preferences, token),
            cancellationToken, hideDelay: 260);
        // The selection took the keyboard. When no editor comes up after it, the app in use gets it back.
        if (bytes is not null && front != 0 && (pin || preferences.PinNewCaptures || SilentCapture || preferences.ShowCaptureQuickCard))
            MacScreen.BringToFront(front);
        return bytes;
    }

    // From a shortcut the page under the pointer scrolls; otherwise, or when the pointer rests on SnipIt, the page
    // to scroll is clicked first.
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private async Task<byte[]?> CaptureMacScrollingAsync(bool atPointer, CancellationToken cancellationToken)
    {
        var pointer = ScreenAccess.PointerPosition();
        var start = atPointer && pointer is { } at && !ScreenAccess.IsOwnWindowAt(at) ? pointer : null;
        var restoreEditor = IsVisible;
        if (restoreEditor)
            Hide();
        try
        {
            if (restoreEditor)
                await Task.Delay(200, cancellationToken);
            if (start is null)
            {
                start = await ScrollingCaptureWindow.PickPointAsync(Screens.All, pointer, cancellationToken);
                if (start is null)
                    return null;
                // The shade is gone and the clicked window is in front by the time the page is looked up.
                await Task.Delay(180, cancellationToken);
            }
            return await CaptureScrollingAsync(start.Value, !restoreEditor, cancellationToken);
        }
        finally
        {
            if (restoreEditor && !cancellationToken.IsCancellationRequested)
                Show();
        }
    }

    // X11 reads the screen and windows itself: the area is dragged on a still copy of the screen, a window is
    // clicked, and full screen is the display under the pointer. Wayland lets the desktop's screenshot dialog
    // choose an area or window, and takes the whole screen without asking.
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private async Task<(byte[]? Bytes, bool ForceEditor)> CaptureLinuxAsync(CaptureMode mode, bool atPointer, CancellationToken cancellationToken)
    {
        if (mode == CaptureMode.Scrolling)
            return (await CaptureLinuxScrollingAsync(atPointer, cancellationToken), true);
        if (!LinuxSession.IsX11)
            return (await CaptureWithEditorHiddenAsync(token => LinuxPortal.CaptureAsync(mode != CaptureMode.Desktop, token),
                cancellationToken), false);
        var cursor = preferences.IncludeCursor;
        return (await CaptureWithEditorHiddenAsync(async token =>
        {
            if (mode == CaptureMode.Desktop)
            {
                var pointer = LinuxX11.PointerPosition();
                var bounds = (Screens.ScreenFromPoint(pointer) ?? Screens.Primary)?.Bounds ?? LinuxX11.DesktopBounds();
                return await Task.Run(() => LinuxX11.Snapshot(bounds, cursor), token);
            }
            var picked = await LinuxScreenPicker.PickAsync(Screens.All,
                mode == CaptureMode.Window ? LinuxScreenPicker.Choice.Window : LinuxScreenPicker.Choice.Area, cursor, token);
            if (picked is null)
                return null;
            if (picked.Image is { } image)
                return image;
            if (LinuxX11.WindowAt(picked.Point, skipOwn: true) is not { } window)
                throw new InvalidOperationException("No window is at that place to capture.");
            LinuxX11.BringToFront(window.Handle);
            await Task.Delay(200, token);
            var frame = LinuxX11.FrameBounds(window).Intersect(LinuxX11.DesktopBounds());
            return await Task.Run(() => LinuxX11.Snapshot(frame, cursor), token);
        }, cancellationToken), false);
    }

    // X11 scrolls the page under the pointer, or a clicked one. Wayland cannot see other apps' windows: after the
    // desktop has allowed the screen cast, the part that scrolls is dragged out on a still copy of the screen.
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private async Task<byte[]?> CaptureLinuxScrollingAsync(bool atPointer, CancellationToken cancellationToken)
    {
        var start = atPointer && LinuxSession.IsX11 && LinuxX11.PointerPosition() is var at && !LinuxX11.IsOwnWindowAt(at)
            ? at : (PixelPoint?)null;
        var restoreEditor = IsVisible;
        if (restoreEditor)
            Hide();
        LinuxScreenCast? cast = null;
        try
        {
            if (restoreEditor)
                await Task.Delay(200, cancellationToken);
            if (!LinuxSession.IsX11)
            {
                cast = await LinuxScreenCast.StartAsync(cursor: false, scroll: true, cancellationToken);
                if (cast is null)
                    return null;
                var area = await LinuxScreenPicker.PickAsync(Screens.All, LinuxScreenPicker.Choice.ScrollArea, false, cancellationToken);
                if (area?.Area is not { } dragged)
                    return null;
                cast.ScrollArea = dragged;
                start = dragged.Center;
            }
            else if (start is null)
            {
                start = (await LinuxScreenPicker.PickAsync(Screens.All, LinuxScreenPicker.Choice.Point, false, cancellationToken))?.Point;
                if (start is null)
                    return null;
                await Task.Delay(180, cancellationToken);
            }
            return await CaptureScrollingAsync(start.Value, !restoreEditor, cancellationToken);
        }
        finally
        {
            cast?.Dispose();
            if (restoreEditor && !cancellationToken.IsCancellationRequested)
                Show();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private async Task<byte[]?> CaptureScrollingAsync(PixelPoint point, bool editorOutOfSight, CancellationToken cancellationToken)
    {
        try
        {
            return await ScrollingCaptureWindow.CaptureAsync(point, cancellationToken);
        }
        catch (InvalidOperationException problem) when (editorOutOfSight)
        {
            // The editor's status line is not on screen to give the reason, so it is shown beside the tray.
            ScrollingCaptureWindow.ShowNotice(problem.Message, Screens.ScreenFromPoint(point) ?? Screens.Primary);
            throw;
        }
    }
}
