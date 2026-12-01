using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The fixes carried over from the review of the capture flow step.
internal static class CarryOverTests
{
    internal static void Run()
    {
        PinSettlesAfterTheMove();
        PinPointerEventsDuringTheMove();
        PinCopyWhileClosing();
        DragFilesAtExit();
        TimeoutSentences();
        ClipboardBitmapRelease();
    }

    private static PinWindow OpenPin()
    {
        var pin = new PinWindow(TestImages.Png(400, 300, SKColors.Coral), new PixelPoint(300, 200), null);
        pin.Show();
        Dispatcher.UIThread.RunJobs();
        pin.UpdateLayout();
        return pin;
    }

    private static bool Reachable(PinWindow pin)
    {
        var area = pin.Screens.All.Select(screen => screen.WorkingArea).First();
        var size = new PixelSize((int)(pin.Width * pin.RenderScaling), (int)(pin.Height * pin.RenderScaling));
        var visible = new PixelRect(pin.Position, size).Intersect(area);
        return visible.Width >= 48 && visible.Height >= 48;
    }

    // The move of the system keeps the window under the pointer; settling in the middle of it pulled the window away.
    private static void PinSettlesAfterTheMove()
    {
        using var clock = new FakeClock();
        var pin = OpenPin();
        var area = pin.Screens.All.Select(screen => screen.WorkingArea).First();
        var far = new PixelPoint(area.X - 50000, area.Y - 50000);
        var positions = new List<PixelPoint>();
        pin.PositionChanged += (_, e) => positions.Add(e.Point);
        PixelPoint? during = null;
        PixelPoint? afterRescale = null;
        var inside = 0;
        pin.MoveStarter = _ =>
        {
            inside++;
            pin.Position = far;
            clock.Advance(1.0);
            during = pin.Position;
            pin.Rescale();
            clock.Advance(1.0);
            afterRescale = pin.Position;
        };
        pin.MouseDown(new Point(60, 60), MouseButton.Left);
        pin.MouseMove(new Point(110, 90));
        Check.That(inside == 1 && during == far, "Pin move: while the system moves the window, the pin is not settled even after the usual quiet time");
        Check.That(afterRescale == far, "Pin move: a scale change in the middle of the move waits as well");
        Check.That(Reachable(pin), "Pin move: once the move has ended the pin is brought back to a place where it can be grabbed");
        var settled = positions.SkipWhile(point => point != far).Skip(1).ToList();
        Check.That(settled.Count == 1 && positions.Count(point => point == far) == 1, "Pin move: the pin is settled once, not repeatedly");
        pin.MouseUp(new Point(110, 90), MouseButton.Left);
        var rest = pin.Position;
        clock.Advance(2.0);
        Check.That(pin.Position == rest, "Pin move: nothing is left over to settle afterwards");
        pin.Close();

        // A system that starts the move and returns at once (macOS) still settles once the window has been quiet.
        pin = OpenPin();
        pin.MoveStarter = _ => { };
        pin.MouseDown(new Point(60, 60), MouseButton.Left);
        pin.MouseMove(new Point(110, 90));
        pin.MouseUp(new Point(110, 90), MouseButton.Left);
        pin.Position = far;
        Check.That(pin.Position == far, "Pin move (no blocking loop): the pin stays where it was dropped for the moment");
        clock.Advance(0.3);
        Check.That(Reachable(pin), "Pin move (no blocking loop): after a quiet moment it is settled as before");
        pin.Close();

        pin = OpenPin();
        pin.Position = far;
        pin.Rescale();
        Check.That(Reachable(pin), "Pin scale: a scale change outside a move still settles at once");
        pin.Close();
    }

    // Starting the system move releases the pointer capture; the events that follow must not end the deferral.
    private static void PinPointerEventsDuringTheMove()
    {
        using var clock = new FakeClock();
        var pin = OpenPin();
        var area = pin.Screens.All.Select(screen => screen.WorkingArea).First();
        var far = new PixelPoint(area.X - 50000, area.Y - 50000);
        var positions = new List<PixelPoint>();
        pin.PositionChanged += (_, e) => positions.Add(e.Point);
        PixelPoint? afterLost = null;
        PixelPoint? afterReleased = null;
        pin.MoveStarter = _ =>
        {
            pin.Position = far;
            pin.RaiseEvent(new PointerCaptureLostEventArgs(pin, new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true)));
            clock.Advance(1.0);
            afterLost = pin.Position;
            pin.MouseUp(new Point(110, 90), MouseButton.Left);
            pin.Position = new PixelPoint(far.X - 10, far.Y);
            clock.Advance(1.0);
            afterReleased = pin.Position;
            pin.Rescale();
        };
        pin.MouseDown(new Point(60, 60), MouseButton.Left);
        pin.MouseMove(new Point(110, 90));
        Check.That(afterLost == far, "Pin move: the pointer capture lost at the start of the system move does not end the deferral");
        Check.That(afterReleased == new PixelPoint(far.X - 10, far.Y), "Pin move: a release reported during the move does not end it either");
        Check.That(Reachable(pin), "Pin move: the pin is settled when the move loop returns");
        var settledAt = pin.Position;
        clock.Advance(2.0);
        Check.That(pin.Position == settledAt, "Pin move: and only once");
        pin.Close();
    }

    private static void PinCopyWhileClosing()
    {
        var pin = OpenPin();
        var failed = 0;
        var copied = 0;
        pin.Failed += (_, _) => failed++;
        pin.Copied += _ => copied++;
        pin.CopyHandler = _ => throw new OperationCanceledException();
        pin.CopyAsync().GetAwaiter().GetResult();
        Check.That(failed == 0 && copied == 0, "Pin copy: a copy cancelled because the editor closes ends quietly");
        pin.CopyHandler = _ => Task.FromCanceled(new CancellationToken(true));
        pin.CopyAsync().GetAwaiter().GetResult();
        Check.That(failed == 0 && copied == 0, "Pin copy: so does one that is cancelled while it waits");

        pin.CopyHandler = _ => throw new TaskCanceledException();
        pin.CopyItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.That(failed == 0 && pin.IsVisible, "Pin copy: the menu entry does not crash the app while the editor closes");

        pin.CopyHandler = _ => throw new IOException("clipboard busy");
        pin.CopyAsync().GetAwaiter().GetResult();
        Check.That(failed == 1 && copied == 0, "Pin copy: a real failure is still reported");
        pin.CopyHandler = _ => Task.CompletedTask;
        pin.CopyAsync().GetAwaiter().GetResult();
        Check.That(copied == 1, "Pin copy: and a copy that works still says so");
        pin.Close();
    }

    private static void DragFilesAtExit()
    {
        var previous = DragExport.Folder;
        var folder = Path.Combine(Path.GetTempPath(), "snipit-drag-exit-" + Guid.NewGuid().ToString("N"), "drag");
        DragExport.Folder = folder;
        try
        {
            var now = new DateTime(2026, 12, 1, 12, 0, 0);
            Check.That(DragExport.ExitMaxAge == TimeSpan.FromHours(1) && DragExport.MaxAge == TimeSpan.FromDays(1), "Drag files: one hour at exit, one day at start-up");
            DragExport.CleanupAtExit(now);
            Check.That(!Directory.Exists(folder), "Drag files at exit: a missing folder is fine");

            string Make(string name, TimeSpan age)
            {
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, name);
                File.WriteAllBytes(path, [1, 2, 3]);
                File.SetLastWriteTime(path, now - age);
                return path;
            }
            var fresh = Make("SnipIt_fresh.png", TimeSpan.FromMinutes(30));
            var edge = Make("SnipIt_edge.png", TimeSpan.FromHours(1));
            var hours = Make("SnipIt_hours.png", TimeSpan.FromHours(2));
            var days = Make("SnipIt_days.png", TimeSpan.FromDays(3));
            var other = Make("notes.txt", TimeSpan.FromDays(9));
            DragExport.CleanupAtExit(now);
            Check.That(File.Exists(fresh) && File.Exists(edge) && !File.Exists(hours) && !File.Exists(days) && File.Exists(other),
                "Drag files at exit: files over an hour old go, younger ones stay for an app that reads them lazily, other files are left alone");

            hours = Make("SnipIt_hours.png", TimeSpan.FromHours(2));
            days = Make("SnipIt_days.png", TimeSpan.FromDays(3));
            DragExport.Cleanup(now);
            Check.That(File.Exists(hours) && File.Exists(fresh) && !File.Exists(days), "Drag files at start-up: only files over a day old go, as before");

            if (OperatingSystem.IsWindows())
            {
                using var held = new FileStream(hours, FileMode.Open, FileAccess.Read, FileShare.Read);
                DragExport.CleanupAtExit(now);
                Check.That(File.Exists(hours), "Drag files at exit: a file another app still holds is left alone");
            }

            // The editor does this when it closes.
            var stale = Make("SnipIt_stale.png", TimeSpan.Zero);
            File.SetLastWriteTime(stale, DateTime.Now - TimeSpan.FromHours(2));
            var recent = Make("SnipIt_recent.png", TimeSpan.Zero);
            File.SetLastWriteTime(recent, DateTime.Now - TimeSpan.FromMinutes(5));
            using (var shell = new ShellTests.Shell())
                Check.That(File.Exists(stale) && File.Exists(recent), "Drag files at exit: setup - an editor is open and the files are there");
            Check.That(!File.Exists(stale) && File.Exists(recent), "Drag files at exit: closing the editor removes what is over an hour old");
        }
        finally
        {
            DragExport.Folder = previous;
            try { Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void TimeoutSentences()
    {
        const string network = "Could not reach the server. Check your connection and try again.";
        const string generic = "Something went wrong. Please try again.";
        Check.Equal(network, ErrorText.General(new TaskCanceledException("timeout", new TimeoutException())), "Error text: an HttpClient time-out (a cancellation wrapping a TimeoutException) is a network problem");
        Check.Equal(network, ErrorText.General(new TimeoutException()), "Error text: a TimeoutException is a network problem");
        Check.Equal(network, ErrorText.General(new HttpRequestException("no route")), "Error text: a failed request is a network problem");
        Check.Equal(generic, ErrorText.General(new TaskCanceledException()), "Error text: a plain cancellation says nothing about the network");
        Check.Equal(generic, ErrorText.General(new TaskCanceledException("closing", new InvalidOperationException())), "Error text: neither does a cancellation for another reason");
        Check.Equal(generic, ErrorText.General(new OperationCanceledException()), "Error text: an operation cancelled by the user is no network problem");
        UiLanguage.Korean = true;
        try
        {
            Check.Equal("서버에 연결할 수 없습니다. 네트워크를 확인한 뒤 다시 시도하세요.", ErrorText.General(new TaskCanceledException("t", new TimeoutException())),
                "Error text (Korean): the network sentence is translated");
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    // The decoded bitmap is released after the flush only where the system clipboard renders it then; elsewhere it stays.
    private static void ClipboardBitmapRelease()
    {
        try
        {
            using var shell = new ShellTests.Shell(image: true);
            var window = shell.Window;
            var sets = 0;
            var flushes = 0;
            Exception? flushFailure = null;
            window.ClipboardWriter = null;
            window.ClipboardBitmapSetter = _ =>
            {
                sets++;
                return Task.CompletedTask;
            };
            window.ClipboardFlusher = () =>
            {
                flushes++;
                return flushFailure is null ? Task.CompletedTask : Task.FromException(flushFailure);
            };

            EditorWindow.RendersClipboardOnFlushOverride = true;
            Check.That(EditorWindow.RendersClipboardOnFlush && !window.HoldsClipboardBitmap, "Clipboard release: setup - the system renders on flush, nothing is held");
            shell.Press(window.CopyButton);
            Check.That(ShellTests.WaitUntil(() => flushes == 1), "Clipboard release: the copy goes through the test seams, not the system clipboard");
            shell.Pump();
            Check.That(sets == 1 && !window.HoldsClipboardBitmap, "Clipboard release: after the flush the decoded bitmap is released");

            EditorWindow.RendersClipboardOnFlushOverride = false;
            Check.That(!EditorWindow.RendersClipboardOnFlush, "Clipboard release: the override can pretend a system that fetches the data later");
            shell.Press(window.CopyButton);
            Check.That(ShellTests.WaitUntil(() => flushes == 2), "Clipboard release: a second copy");
            shell.Pump();
            Check.That(window.HoldsClipboardBitmap, "Clipboard release: where the data is fetched later the bitmap stays alive");
            shell.Press(window.CopyButton);
            Check.That(ShellTests.WaitUntil(() => flushes == 3), "Clipboard release: a third copy");
            shell.Pump();
            Check.That(window.HoldsClipboardBitmap && sets == 3, "Clipboard release: the next copy replaces the held bitmap");

            EditorWindow.RendersClipboardOnFlushOverride = true;
            shell.Press(window.CopyButton);
            Check.That(ShellTests.WaitUntil(() => flushes == 4), "Clipboard release: a copy on a rendering system again");
            shell.Pump();
            Check.That(!window.HoldsClipboardBitmap, "Clipboard release: it lets go of the bitmap that was held before");

            flushFailure = new IOException("flush failed");
            shell.Press(window.CopyButton);
            Check.That(ShellTests.WaitUntil(() => flushes == 5), "Clipboard release: a copy whose flush fails");
            shell.Pump();
            Check.That(window.HoldsClipboardBitmap && window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error),
                "Clipboard release: when the flush throws the bitmap stays and the failure is reported");
        }
        finally
        {
            EditorWindow.RendersClipboardOnFlushOverride = null;
        }
        Check.That(EditorWindow.RendersClipboardOnFlush == OperatingSystem.IsWindows(), "Clipboard release: without an override it follows the system");
    }
}
