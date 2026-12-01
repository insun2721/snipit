using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Checks added after the review of the capture flow.
internal static class ReviewFixTests
{
    internal static void Run()
    {
        using var clock = new FakeClock();
        ErrorSentences();
        ErrorLogging(clock);
        TemplateNames();
        CardVisibility(clock);
        CardAfterOtherResults();
        QuietCancel(clock);
        BusyCard();
        PinCopyThroughEditor();
        PinScaleAndSettle(clock);
        FilmstripClicksAndDrags();
        FilmstripDeleteFailure();
        SettingsFields();
        ClipboardPolicy();
    }

    private static byte[] Png(int width) => TestImages.Png(width, 200, SKColors.SlateBlue);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void ErrorSentences()
    {
        string[] authored =
        [
            "Capture window unavailable.", "The app executable was not found.", "The build version is unavailable.",
            "Screen capture is available on Windows, macOS and Linux.", "Unexpected bitmap pixel format.", "Could not render the preview.",
            "The shortcut portal did not create a session.", "The desktop portal returned an unexpected request path.",
            "The desktop portal could not complete the request.", "No active window is available to capture.", "Could not crop the image."
        ];
        foreach (var message in authored)
        {
            Exception exception = message.StartsWith("Screen capture") ? new PlatformNotSupportedException(message)
                : message.StartsWith("Unexpected") ? new NotSupportedException(message) : new InvalidOperationException(message);
            Check.Equal(message, ErrorText.General(exception), "Error text: the app's own sentence is shown - " + message);
        }
        Check.Equal("Could not recognize text.", ErrorText.General(new InvalidOperationException("Could not recognize text. tesseract: error 42 at C:\\tmp\\x")),
            "Error text: OCR shows only its fixed sentence");
        Check.Equal("macOS screenshot capture failed.", ErrorText.General(new InvalidOperationException("macOS screenshot capture failed. screencapture: bad flag")),
            "Error text: the macOS capture shows only its fixed sentence");
        Check.That(ErrorText.General(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout", new TimeoutException())).StartsWith("Could not reach the server"),
            "Error text: an HttpClient time-out reads as a network problem");
        Check.That(ErrorText.General(new TimeoutException()).StartsWith("Could not reach the server"), "Error text: a time-out reads as a network problem");
        Check.That(ErrorText.General(new InvalidOperationException("some new message nobody listed")) == "Something went wrong. Please try again.",
            "Error text: an unlisted message is never shown");
        Check.That(ErrorText.DeletingCaptures() != ErrorText.ShowingCapture() && ErrorText.DeletingCaptures().Contains("delete") &&
            ErrorText.ShowingCapture().Contains("folder"), "Error text: deleting and showing a capture have their own sentences");
        UiLanguage.Korean = true;
        try
        {
            Check.Equal("캡처 창을 사용할 수 없습니다.", ErrorText.General(new InvalidOperationException("Capture window unavailable.")), "Error text: translated");
            Check.Equal("텍스트를 인식하지 못했습니다.", ErrorText.General(new InvalidOperationException("Could not recognize text. x")), "Error text: the OCR sentence is translated");
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    private static void ErrorLogging(FakeClock clock)
    {
        _ = clock;
        Check.That(ErrorLog.Folder == Path.Combine(DesktopPreferences.Storage, "logs") && ErrorLog.FilePath.EndsWith("errors.log"),
            "Error log: errors.log in the logs folder of the data directory");
        if (Directory.Exists(ErrorLog.Folder))
            Directory.Delete(ErrorLog.Folder, recursive: true);

        ErrorLog.Write("unit test", new IOException("secret detail 123"));
        var text = File.ReadAllText(ErrorLog.FilePath);
        Check.That(text.Contains("[unit test]") && text.Contains("secret detail 123") && text.Contains("IOException"),
            "Error log: the context and the raw exception are written");
        Check.That(!ErrorText.General(new IOException("secret detail 123")).Contains("secret"), "Error log: the same exception stays out of the sentence");

        File.WriteAllText(ErrorLog.FilePath, new string('x', (int)ErrorLog.MaxBytes + 10));
        ErrorLog.Write("after rotation", "fresh entry");
        Check.That(File.Exists(ErrorLog.FilePath + ".1") && new FileInfo(ErrorLog.FilePath + ".1").Length > ErrorLog.MaxBytes &&
            File.ReadAllText(ErrorLog.FilePath).Contains("fresh entry") && new FileInfo(ErrorLog.FilePath).Length < 2000,
            "Error log: above 1 MB the log rotates to errors.log.1 and a new one starts");
        File.WriteAllText(ErrorLog.FilePath, new string('y', (int)ErrorLog.MaxBytes + 10));
        ErrorLog.Write("again", "second rotation");
        Check.That(File.ReadAllText(ErrorLog.FilePath + ".1").StartsWith("yyyy") && Directory.GetFiles(ErrorLog.Folder).Length == 2,
            "Error log: rotating again replaces errors.log.1 - two files at most");

        Directory.Delete(ErrorLog.Folder, recursive: true);
        File.WriteAllText(ErrorLog.Folder, "a file where the folder should be");
        ErrorLog.Write("unwritable", "ignored");
        Check.That(File.ReadAllText(ErrorLog.Folder).StartsWith("a file"), "Error log: a log that cannot be written is ignored without an error");
        File.Delete(ErrorLog.Folder);

        using var shell = new ShellTests.Shell(json: AfterCaptureTests.Json(1));
        shell.Window.CaptureSource = _ => throw new InvalidOperationException("raw secret xyz");
        var run = shell.Window.RunCaptureAsync(CaptureMode.Region);
        ShellTests.WaitUntil(() => run.IsCompleted && shell.Window.ToastArea.Toasts.Count > 0);
        Check.That(shell.Window.ToastArea.Toasts.Single().Message == "Something went wrong. Please try again." &&
            File.ReadAllText(ErrorLog.FilePath).Contains("raw secret xyz"), "Error log: a failed action shows a sentence and logs the raw exception");
    }

    private static void TemplateNames()
    {
        foreach (var pattern in new[] { "..", ".", "CONIN$", "conout$", "CONOUT$.txt", "{yyyy}.." })
            Check.That(!FileNameTemplate.IsValid(pattern), "File name: " + pattern + " is not a usable pattern");
        Check.That(FileNameTemplate.IsValid("CONIN$x") && FileNameTemplate.IsValid("a..b"), "File name: names that only contain them are fine");
    }

    private static void CardVisibility(FakeClock clock)
    {
        var card = new QuickCardWindow();
        card.SetCapture(Png(300), copied: true);
        card.Show();
        card.SetHovered(true);
        Check.That(card.Hovered && !card.TimerRunning, "Quick card hide: setup - the pointer is on the card");
        card.Hide();
        Check.That(!card.Hovered, "Quick card hide: hiding forgets that the pointer was on the card");
        card.Show();
        Check.That(!card.Hovered && card.TimerRunning, "Quick card hide: shown again, the six seconds run");
        clock.Advance(6.1);
        Check.That(!card.IsVisible, "Quick card hide: and the card times out instead of staying for good");

        var errored = new QuickCardWindow();
        errored.SetCapture(Png(300), copied: true);
        errored.Show();
        errored.ShowResult("It failed.", error: true);
        errored.Hide();
        errored.Show();
        Check.That(!errored.TimerRunning, "Quick card hide: a card with an error stays after being shown again");
        errored.Close();

        // The thumbnail is read from the bytes the card was given, whatever their size.
        var wide = new QuickCardWindow();
        wide.SetCapture(TestImages.Png(1600, 40, SKColors.Orange), copied: false);
        Check.That(wide.ThumbnailImage.Source is not null, "Quick card: a wide thumbnail decodes without copying the data");
        wide.Close();
    }

    private static void CardAfterOtherResults()
    {
        AfterCaptureTests.ClearHistory();
        foreach (var (after, label) in new[] { (1, "the editor"), (2, "copy only") })
        {
            using var shell = new ShellTests.Shell(json: AfterCaptureTests.Json(0));
            AfterCaptureTests.Capture(shell, Png(111));
            var card = shell.Window.QuickCard!;
            Check.That(card.IsVisible, "Quick card result: setup - a card is showing (" + label + ")");
            shell.Window.Preferences.AfterCapture = (AfterCaptureAction)after;
            AfterCaptureTests.Capture(shell, Png(222));
            Check.That(shell.Window.QuickCard is null && !card.IsVisible, "Quick card result: when the capture goes to " + label + " the hidden card is closed, not left behind");
            if (after == 1)
                Check.That(shell.Surface.Document!.Region.Width == 222, "Quick card result: the editor shows the new capture");
        }
        AfterCaptureTests.ClearHistory();
    }

    private static void QuietCancel(FakeClock clock)
    {
        AfterCaptureTests.ClearHistory();
        using var shell = new ShellTests.Shell(json: AfterCaptureTests.Json(1));
        var window = shell.Window;
        window.CaptureSource = _ => Task.FromResult<byte[]?>(null);
        var run = window.RunCaptureAsync(CaptureMode.Region);
        ShellTests.WaitUntil(() => run.IsCompleted);
        shell.Pump();
        Check.That(window.ToastArea.Toasts.Any(toast => toast.Message == "Capture cancelled." && toast.Kind == ToastKind.Info),
            "Cancelled capture: a visible editor says so");
        window.ToastArea.Clear();

        window.Hide();
        run = window.RunCaptureAsync(CaptureMode.Region);
        ShellTests.WaitUntil(() => run.IsCompleted);
        Check.That(window.NoticeArea is null && window.ToastArea.Toasts.Count == 0, "Cancelled capture: a hidden editor shows nothing, not even a notice window");

        window.Notify(ToastKind.Info, "Working…", keep: true);
        clock.Advance(120);
        Check.That(window.NoticeArea!.Host.Toasts.Count == 1, "Notice window: a notice that is kept does not time out");
        window.NoticeArea.Host.Clear();
        window.Show();
    }

    private static void BusyCard()
    {
        AfterCaptureTests.ClearHistory();
        using var shell = new ShellTests.Shell(json: AfterCaptureTests.Json(0));
        AfterCaptureTests.Capture(shell, Png(111));
        var card = shell.Window.QuickCard!;
        var release = new TaskCompletionSource<byte[]?>();
        shell.Window.CaptureSource = _ => release.Task;
        var run = shell.Window.RunCaptureAsync(CaptureMode.Region);
        Check.That(shell.Window.IsBusy, "Quick card busy: setup - the editor is busy");
        card.Show();
        Click(card.EditButton);
        shell.Pump();
        Check.That(shell.Window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Info && toast.Message == "SnipIt is busy. Try again in a moment.") &&
            shell.Window.Surface.Document is null, "Quick card busy: Edit while busy says so instead of doing nothing");
        release.SetResult(null);
        ShellTests.WaitUntil(() => run.IsCompleted);
        AfterCaptureTests.ClearHistory();
    }

    private static void PinCopyThroughEditor()
    {
        using var shell = new ShellTests.Shell(image: true);
        var window = shell.Window;
        var pin = window.PinBytes(Png(100), null);
        shell.Surface.InsertText(new System.Drawing.PointF(40, 40), "pending", global::Avalonia.Media.Colors.Red, 24, null, false, false);
        Check.That(window.ClipboardStatus == ClipboardState.Copying, "Pin copy: setup - an automatic copy of the open image is waiting");
        pin.CopyItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ShellTests.Pause(900);
        shell.Pump();
        lock (shell.Clipboard)
            Check.That(shell.Clipboard.Count == 1 && shell.Clipboard[0].SequenceEqual(pin.Png), "Pin copy: the waiting automatic copy is cancelled and cannot replace the pin's copy");
        Check.That(window.ClipboardStatus == ClipboardState.Hidden, "Pin copy: the clipboard no longer holds the open image, so no up-to-date mark");

        var slow = new TaskCompletionSource();
        var writes = 0;
        window.ClipboardWriter = async _ =>
        {
            if (Interlocked.Increment(ref writes) == 1)
                await slow.Task;
        };
        shell.Press(window.CopyButton);
        ShellTests.WaitUntil(() => writes == 1);
        pin.CopyItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        ShellTests.Pause(150);
        Check.Equal(1, writes, "Pin copy: it waits for the clipboard like every other copy");
        slow.SetResult();
        Check.That(ShellTests.WaitUntil(() => writes == 2), "Pin copy: and goes through once the clipboard is free");
        pin.Close();
    }

    private static void PinScaleAndSettle(FakeClock clock)
    {
        var pin = new PinWindow(Png(400), new PixelPoint(300, 200), null);
        pin.Show();
        Dispatcher.UIThread.RunJobs();
        var before = pin.Width;
        pin.ScaleOverride = 2;
        pin.Rescale();
        Check.That(Math.Abs(pin.Width - (400 / 2.0 + 2 * PinWindow.ShadowMargin)) < 0.5 && pin.Width < before,
            "Pin scale: on a screen with twice the scale 100 % is still one image pixel per screen pixel");
        pin.ScaleOverride = 1;
        pin.Rescale();
        Check.That(Math.Abs(pin.Width - before) < 0.5, "Pin scale: back on the first screen the size returns");

        var area = pin.Screens.All.Select(screen => screen.WorkingArea).First();
        pin.Position = new PixelPoint(area.X - 50000, area.Y - 50000);
        clock.Advance(0.3);
        var size = new PixelSize((int)(pin.Width * pin.RenderScaling), (int)(pin.Height * pin.RenderScaling));
        var visible = new PixelRect(pin.Position, size).Intersect(area);
        Check.That(visible.Width >= 48 && visible.Height >= 48, "Pin move: a pin left where it cannot be grabbed is brought back once it rests");
        pin.Close();
    }

    private static CaptureHistory.Entry[] History(int count)
    {
        AfterCaptureTests.ClearHistory();
        var entries = Enumerable.Range(0, count).Select(index =>
        {
            var entry = CaptureHistory.Add(Png(300 + index));
            File.SetCreationTimeUtc(entry.Path, DateTime.UtcNow.AddSeconds(-index * 10));
            return entry;
        }).ToArray();
        return entries;
    }

    private static Point CenterOf(Visual visual, Visual window) =>
        visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), window)!.Value;

    private static void FilmstripClicksAndDrags()
    {
        var entries = History(3);
        try
        {
            using var shell = new ShellTests.Shell(image: true, json: AfterCaptureTests.Json(1));
            var window = shell.Window;
            var dragged = new List<string>();
            window.FileDragStarter = (_, path, _) =>
            {
                dragged.Add(path);
                return Task.CompletedTask;
            };
            shell.Pump();
            ShellTests.Pause(200);
            var tiles = window.Strip.GetVisualDescendants().OfType<FilmstripTile>().ToArray();
            Check.That(tiles.Length == 3 && window.DocumentTitle.Text == "Untitled", "Film strip click: setup - three tiles and an unsaved document");
            var target = tiles[1];
            var center = CenterOf(target, window);

            window.MouseDown(center, MouseButton.Left);
            shell.Pump();
            Check.That(window.DocumentTitle.Text == "Untitled" && window.Strip.OpenPath is null, "Film strip click: pressing a tile opens nothing yet");
            window.MouseUp(center, MouseButton.Left);
            Check.That(ShellTests.WaitUntil(() => window.DocumentTitle.Text == Path.GetFileName(target.Entry!.Path)), "Film strip click: releasing it opens the capture");
            Check.That(dragged.Count == 0, "Film strip click: a click is not a drag");

            var other = tiles[2];
            var from = CenterOf(other, window);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Vector(3, 1));
            window.MouseUp(from + new Vector(3, 1), MouseButton.Left);
            Check.That(ShellTests.WaitUntil(() => window.DocumentTitle.Text == Path.GetFileName(other.Entry!.Path)) && dragged.Count == 0,
                "Film strip click: a small wobble still counts as a click");

            var third = tiles[0];
            var start = CenterOf(third, window);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(10, 0));
            window.MouseMove(start + new Vector(40, 10));
            window.MouseUp(start + new Vector(40, 10), MouseButton.Left);
            shell.Pump();
            ShellTests.Pause(150);
            Check.That(dragged.SequenceEqual([third.Entry!.Path]), "Film strip drag: dragging a tile hands over the saved file itself, not a copy");
            Check.That(window.DocumentTitle.Text == Path.GetFileName(other.Entry!.Path), "Film strip drag: and does not open that capture");
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(30, 0));
            window.MouseMove(start);
            window.MouseUp(start, MouseButton.Left);
            ShellTests.Pause(150);
            Check.That(window.DocumentTitle.Text == Path.GetFileName(other.Entry!.Path), "Film strip drag: coming back to the start point after a drag still does not open it");

            var marked = tiles[1];
            window.MouseDown(CenterOf(marked, window), MouseButton.Left, RawInputModifiers.Control);
            shell.Pump();
            Check.That(window.Strip.Selection.Count == 1 && window.Strip.Selection.IsMarked(marked.Entry!.Path), "Film strip click: Ctrl+click still marks at once");
            window.MouseUp(CenterOf(marked, window), MouseButton.Left, RawInputModifiers.Control);

            // The file is gone by the time of the drag.
            window.FileDragStarter = (_, path, _) => throw new FileNotFoundException("gone", path);
            var again = CenterOf(tiles[0], window);
            window.MouseDown(again, MouseButton.Left);
            window.MouseMove(again + new Vector(30, 0));
            ShellTests.WaitUntil(() => window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error));
            Check.That(window.ToastArea.Toasts.Any(toast => toast.Message == "That capture file no longer exists."),
                "Film strip drag: a capture file that has disappeared is reported in a sentence");
            window.MouseUp(again + new Vector(30, 0), MouseButton.Left);
        }
        finally
        {
            AfterCaptureTests.ClearHistory();
        }

        var missing = Path.Combine(Path.GetTempPath(), "snipit-missing-" + Guid.NewGuid().ToString("N") + ".png");
        using var host = new ShellTests.Shell();
        Check.Throws<FileNotFoundException>(() => DragExport.StartFileAsync(host.Window, missing, null!).GetAwaiter().GetResult(),
            "Drag export: a file that no longer exists fails with FileNotFoundException before anything starts");
        _ = entries;
    }

    private static void FilmstripDeleteFailure()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var entries = History(1);
        try
        {
            using var shell = new ShellTests.Shell(image: true, json: AfterCaptureTests.Json(1));
            var window = shell.Window;
            shell.Pump();
            var tile = window.Strip.GetVisualDescendants().OfType<FilmstripTile>().Single();
            window.Strip.TilePressed(tile.Entry!, KeyModifiers.Control);
            using (new FileStream(entries[0].Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                window.Strip.DeleteMarked();
            shell.Pump();
            Check.That(window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error && toast.Message == "Could not delete the capture file."),
                "Film strip: a failed delete has its own sentence");
            Check.That(File.ReadAllText(ErrorLog.FilePath).Contains("[filmstrip Delete]"), "Film strip: the reason for the failed delete is logged");
        }
        finally
        {
            AfterCaptureTests.ClearHistory();
        }
    }

    private static void SettingsFields()
    {
        var window = new SettingsWindow(new DesktopPreferences()) { Saver = _ => { } };
        Check.That(AutomationProperties.GetName(window.AfterCaptureBox) == "After capture" && AutomationProperties.GetName(window.FileNameBox) == "File name pattern" &&
            AutomationProperties.GetName(window.ThemePicker) == "Theme", "Settings: combo boxes and inputs carry the name of their label for screen readers");
        window.SelectSection(SettingsSection.Save);
        var order = window.ShownRows.Select(row => row.Id).ToList();
        Check.That(order.SequenceEqual(["saveFolder", "saveFormat", "fileName"]), "Settings: the save section lists folder, format and file name pattern");
        var row = window.Row("fileName");
        Check.That(row.View.Child is Grid grid && grid.Children.Contains(row.MessageBlock) && Grid.GetRow(row.MessageBlock) == 1,
            "Settings: the file name message sits right below the input, in the same row");
        window.Close();
        UiLanguage.Korean = true;
        try
        {
            window = new SettingsWindow(new DesktopPreferences()) { Saver = _ => { } };
            Check.Equal("파일 이름 형식", AutomationProperties.GetName(window.FileNameBox), "Settings: the field names are translated");
            window.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    private static void ClipboardPolicy()
    {
        Check.Equal(OperatingSystem.IsWindows(), EditorWindow.RendersClipboardOnFlush,
            "Clipboard: the decoded bitmap is released after the flush only on Windows, which renders it into the system clipboard then");
        Check.That(ErrorText.General(new InvalidOperationException("Clipboard unavailable.")).Contains("clipboard"), "Clipboard: unavailable clipboard has its sentence");
    }
}
