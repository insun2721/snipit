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
                ? await WindowsCaptureOverlay.SelectAsync(snapshot, editOnEscape && mode == CaptureMode.Region, cancellationToken, preferences)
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
