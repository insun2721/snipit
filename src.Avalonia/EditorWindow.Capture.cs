using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Dictionary<CaptureMode, Button> modeButtons = [];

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
        RefreshCaptureBar();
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
        ToolTip.SetTip(CaptureButton, WithShortcut($"{UiLanguage.Get("Capture")}: {UiLanguage.Get(CaptureModeInfo.Label(last))}",
            CaptureShortcut(last)));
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
            if (OperatingSystem.IsWindows() && recording is not null)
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

    // Tests replace the screen capture so that no real capture starts.
    internal Func<CaptureMode, Task<byte[]?>>? CaptureSource { get; set; }

    private async Task RecordGifAsync()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var token = closing.Token;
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

    private void ShowCaptureToast()
    {
        captureToast?.Close();
        var screen = Screens.Primary;
        if (screen is null)
            return;

        var open = new Button { Content = "Edit" };
        var save = new Button { Content = "Save" };
        var toast = new Window
        {
            Title = "SnipIt capture copied", Classes = { "themed" }, Width = 375, Height = 63,
            WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(screen.WorkingArea.Right - (int)(391 * screen.Scaling),
                screen.WorkingArea.Bottom - (int)(79 * screen.Scaling)),
            Content = new Border { Classes = { "toast" }, Padding = new Thickness(12),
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

    // A waiting automatic copy must not land after the capture and overwrite what it puts on the clipboard.
    // If no capture results, the edit that was waiting is copied after all.
    private async Task CaptureAsync(CaptureMode mode, bool editOnEscape)
    {
        var resumeAutoCopy = autoCopy.IsPending;
        autoCopy.Cancel();
        var captured = false;
        try
        {
            captured = await CaptureCoreAsync(mode, editOnEscape);
        }
        finally
        {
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
            SetStatus("Allow SnipIt under System Settings → Privacy & Security → Screen & System Audio Recording, then quit and reopen SnipIt.");
            return false;
        }

        var (bytes, forceEditor) = CaptureSource is { } source
            ? (await source(mode), false)
            : OperatingSystem.IsWindows()
            ? await CaptureWindowsAsync(mode, editOnEscape, cancellationToken)
            : (OperatingSystem.IsMacOS()
                ? await CaptureWithEditorHiddenAsync(PlatformCapture.CaptureAsync, cancellationToken)
                : await PlatformCapture.CaptureAsync(cancellationToken), false);

        if (bytes is null)
        {
            SetStatus("Capture cancelled.");
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (OperatingSystem.IsWindows() && preferences.PlayCaptureSound)
            WindowsCapture.PlaySound();
        CaptureHistory.Entry? saved = null;
        if (preferences.CaptureHistory)
        {
            try { saved = CaptureHistory.Add(bytes); }
            catch (IOException exception) { SetStatus(exception.Message); }
            catch (UnauthorizedAccessException exception) { SetStatus(exception.Message); }
        }
        if (SilentCapture && !forceEditor)
        {
            lastSilentCapture = bytes;
            lastSilentHistory = saved;
            await CopyImageAsync(bytes);
            ShowCaptureToast();
            if (IsVisible)
                RefreshRecents();
            return true;
        }
        ShowImage(bytes);
        HistoryEntry = saved;
        ShowEditor();
        RefreshRecents();
        if (preferences.CopyOnCapture)
        {
            await CopyImageAsync(bytes);
            SetClipboardStatus(ClipboardState.UpToDate);
            SetStatus("Capture copied to clipboard.");
        }
        return true;
    }

    private async Task<byte[]?> CaptureWithEditorHiddenAsync(
        Func<CancellationToken, Task<byte[]?>> capture, CancellationToken cancellationToken)
    {
        var restoreEditor = IsVisible;
        var visibleToast = captureToast?.IsVisible == true;
        captureToast?.Close();
        if (restoreEditor)
            Hide();

        try
        {
            if (restoreEditor || visibleToast)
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
