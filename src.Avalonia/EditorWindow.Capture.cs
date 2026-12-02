using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    internal Task RunCaptureAsync(CaptureMode mode, bool editOnEscape = false, bool pin = false)
    {
        if (mode == CaptureMode.LastSilent)
        {
            OpenLastSilentCapture();
            return Task.CompletedTask;
        }
        if (mode == CaptureMode.Gif)
        {
            if (OperatingSystem.IsWindows() && recording is not null)
            {
                recording.Stop();
                return Task.CompletedTask;
            }
            return RunAsync(RecordGifAsync);
        }
        return RunAsync(() => CaptureAsync(mode, editOnEscape, pin));
    }

    private async Task RecordGifAsync()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var token = closing.Token;
        await DismissCaptureNotificationsAsync(token);
        var prior = WindowState;
        var minimize = IsVisible && prior != WindowState.Minimized;
        if (minimize)
            WindowState = WindowState.Minimized;
        try
        {
            if (minimize)
                await Task.Delay(350, token);
            var snapshot = await WindowsCapture.SnapshotAsync(token);
            var selection = await WindowsCaptureOverlay.SelectAsync(snapshot, editOnEscape: false, token, preferences);
            if (selection.Bounds is not { } area)
                return;

            recording = new GifRecordingWindow(area, preferences, token);
            recording.Show();
            await recording.Completion.WaitAsync(token);
        }
        finally
        {
            recording = null;
            if (minimize && !token.IsCancellationRequested)
                WindowState = prior;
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

    private async Task CaptureAsync(CaptureMode mode, bool editOnEscape, bool pin)
    {
        var cancellationToken = closing.Token;
        if (OperatingSystem.IsMacOS() && !PlatformCapture.RequestMacScreenCaptureAccess())
        {
            ShowEditor();
            SetStatus("Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt.");
            return;
        }

        await DismissCaptureNotificationsAsync(cancellationToken);
        var (bytes, forceEditor) = OperatingSystem.IsWindows()
            ? await CaptureWindowsAsync(mode, editOnEscape, cancellationToken)
            : (OperatingSystem.IsMacOS() || pin || preferences.PinNewCaptures
                ? await CaptureWithEditorHiddenAsync(PlatformCapture.CaptureAsync, cancellationToken)
                : await PlatformCapture.CaptureAsync(cancellationToken), false);

        if (bytes is null)
        {
            SetStatus("Capture cancelled.");
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows() && preferences.PlayCaptureSound)
            WindowsCapture.PlaySound();
        await FinishStillCaptureAsync(bytes, mode, forceEditor, pin);
    }

    private async Task FinishStillCaptureAsync(byte[] bytes, CaptureMode mode, bool forceEditor, bool pin)
    {
        CaptureHistory.Entry? saved = null;
        string? historyError = null;
        if (preferences.CaptureHistory)
        {
            try
            {
                saved = CaptureHistory.Add(bytes);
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
        if (pinCapture || silentCapture || cardScreen is not null)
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
        ShowImage(bytes);
        historyEntry = saved;
        ShowEditor();
        if (HistoryRail.IsVisible)
            HistoryPanel.Reload(saved);
        if (preferences.CopyOnCapture)
        {
            await CopyImageAsync(bytes);
            SetStatus("Capture copied to clipboard.");
        }
        if (historyError is not null)
            SetStatus(historyError);
    }

    private async Task<byte[]?> CaptureWithEditorHiddenAsync(
        Func<CancellationToken, Task<byte[]?>> capture, CancellationToken cancellationToken)
    {
        var restoreEditor = IsVisible;
        if (restoreEditor)
            Hide();

        try
        {
            if (restoreEditor)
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
    private async Task<(byte[]? Bytes, bool ForceEditor)> CaptureWindowsAsync(CaptureMode mode, bool editOnEscape, CancellationToken cancellationToken)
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
            var snapshot = await WindowsCapture.SnapshotAsync(cancellationToken, preferences.IncludeCursor && mode != CaptureMode.Scrolling);
            var selection = mode is CaptureMode.Region or CaptureMode.Scrolling
                ? await WindowsCaptureOverlay.SelectAsync(snapshot, editOnEscape && mode == CaptureMode.Region, cancellationToken, preferences)
                : new WindowsCaptureOverlay.Selection(mode == CaptureMode.Window ? WindowsCapture.WindowBounds(target) : snapshot.Bounds);
            if (mode == CaptureMode.Scrolling && selection.Bounds is { } scrollingArea)
            {
                var first = await Task.Run(() => snapshot.Crop(scrollingArea), cancellationToken);
                return (await ScrollingCaptureWindow.CaptureAsync(scrollingArea, first, cancellationToken), true);
            }
            return selection.Bounds is { } region
                ? (await Task.Run(() => snapshot.Crop(region), cancellationToken), selection.OpenEditor)
                : (null, false);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested && shouldMinimize)
                WindowState = previousState;
        }
    }
}
