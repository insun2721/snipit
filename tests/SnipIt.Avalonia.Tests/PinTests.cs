using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class PinTests
{
    internal static void Run()
    {
        using var clock = new FakeClock();
        Window();
        Zooming();
        Opacity();
        ClosingAndMenu();
        Placement();
        Pointer();
        FromEditor();
    }

    private static byte[] Image(int width, int height) => TestImages.Png(width, height, SKColors.Coral);

    private static PinWindow Open(int width = 400, int height = 300, PixelPoint? origin = null, PixelPoint? cursor = null)
    {
        var pin = new PinWindow(Image(width, height), origin, cursor);
        pin.Show();
        Dispatcher.UIThread.RunJobs();
        pin.UpdateLayout();
        return pin;
    }

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static void Window()
    {
        var pin = Open(origin: new PixelPoint(300, 200));
        Check.That(pin.Topmost && !pin.ShowInTaskbar && pin.WindowDecorations == WindowDecorations.None && !pin.CanResize, "Pin: topmost, borderless and not in the taskbar");
        Check.That(pin.Zoom == 1 && pin.ImageSize == new PixelSize(400, 300), "Pin: a small image opens at 100 %");
        var scale = pin.RenderScaling;
        Check.That(Math.Abs(pin.Width - (400 / scale + 2 * PinWindow.ShadowMargin)) < 0.5 && Math.Abs(pin.Height - (300 / scale + 2 * PinWindow.ShadowMargin)) < 0.5,
            "Pin: the window is the image plus the shadow margin");
        Check.That(pin.Frame.Classes.Contains("pinFrame") && pin.Frame.BorderThickness == new Thickness(1), "Pin: a thin frame around the image");
        Check.That(pin.Frame.Margin == new Thickness(PinWindow.ShadowMargin), "Pin: room around the frame for the shadow");
        pin.Close();

        var big = Open(4000, 3000);
        var area = big.Screens.All.Select(screen => screen.WorkingArea).First();
        Check.That(big.Zoom < 1 && big.Zoom >= 0.1 && big.Width * big.RenderScaling <= area.Width && big.Height * big.RenderScaling <= area.Height,
            "Pin: an image larger than the screen opens reduced to fit");
        big.Close();
    }

    private static void Zooming()
    {
        var pin = Open(origin: new PixelPoint(300, 200));
        var anchor = new PixelPoint(400, 300);
        var before = pin.ImageOrigin;
        pin.ZoomBy(1, anchor);
        Check.That(Math.Abs(pin.Zoom - 1.1) < 1e-9, "Pin zoom: one wheel notch makes it 110 %");
        Check.That(Math.Abs(pin.Width - (440 / pin.RenderScaling + 24)) < 0.5, "Pin zoom: the window grows with the zoom");
        var expected = PinZoom.ZoomedOrigin(before, anchor, 1, 1.1);
        Check.That(Math.Abs(pin.ImageOrigin.X - expected.X) <= 1 && Math.Abs(pin.ImageOrigin.Y - expected.Y) <= 1, "Pin zoom: the point under the pointer stays put");

        pin.ZoomBy(100, anchor);
        Check.Equal(4.0, pin.Zoom, "Pin zoom: stops at 400 %");
        var width = pin.Width;
        pin.ZoomBy(1, anchor);
        Check.That(pin.Zoom == 4.0 && pin.Width == width, "Pin zoom: further zooming in changes nothing at 400 %");
        pin.ZoomBy(-1000, anchor);
        Check.Equal(0.1, pin.Zoom, "Pin zoom: stops at 10 %");
        Check.That(Math.Abs(pin.Width - (40 / pin.RenderScaling + 24)) < 0.5, "Pin zoom: the window shrinks to a tenth of the image");
        pin.ZoomBy(-1, anchor);
        Check.Equal(0.1, pin.Zoom, "Pin zoom: further zooming out changes nothing at 10 %");
        var screens = pin.Screens.All.Select(screen => screen.WorkingArea).ToArray();
        Check.That(screens.Any(area => area.Intersect(new PixelRect(pin.Position, new PixelSize((int)pin.Width, (int)pin.Height))).Width > 0),
            "Pin zoom: the window stays on a screen");
        pin.Close();
    }

    private static void Opacity()
    {
        var pin = Open();
        Check.That(pin.ImageOpacity == 1.0 && pin.Frame.Opacity == 1.0 && pin.OpacityItems.Select(item => item.Header as string).SequenceEqual(["100%", "80%", "60%"])
            && pin.OpacityItems[0].IsChecked, "Pin opacity: starts at 100 % with three choices");
        Click(pin.OpacityItems[1]);
        Check.That(pin.ImageOpacity == 0.8 && Math.Abs(pin.Frame.Opacity - 0.8) < 1e-9 && pin.OpacityItems[1].IsChecked && !pin.OpacityItems[0].IsChecked,
            "Pin opacity: the 80 % menu item sets 80 % and checks itself");
        Click(pin.OpacityItems[2]);
        Check.That(pin.ImageOpacity == 0.6 && pin.OpacityItems[2].IsChecked && !pin.OpacityItems[1].IsChecked, "Pin opacity: 60 %");
        pin.SetOpacity(0.1);
        Check.Equal(0.6, pin.ImageOpacity, "Pin opacity: never below 60 %");
        pin.SetOpacity(5);
        Check.That(pin.ImageOpacity == 1.0 && pin.OpacityItems[0].IsChecked, "Pin opacity: never above 100 %");
        pin.Close();
    }

    private static void ClosingAndMenu()
    {
        var pin = Open();
        pin.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Check.That(!pin.IsVisible, "Pin close: Esc closes the pin");

        pin = Open();
        Click(pin.CloseItem);
        Check.That(!pin.IsVisible, "Pin close: the menu item closes the pin");

        pin = Open();
        var point = new Point(100, 100);
        pin.MouseDown(point, MouseButton.Left);
        pin.MouseUp(point, MouseButton.Left);
        Check.That(pin.IsVisible, "Pin close: a single click does not close the pin");
        pin.MouseDown(point, MouseButton.Left);
        Check.That(!pin.IsVisible, "Pin close: the second press of a double-click closes the pin");

        pin = Open();
        var written = new List<byte[]>();
        PinWindow? copied = null;
        pin.CopyHandler = bytes =>
        {
            written.Add(bytes);
            return Task.CompletedTask;
        };
        pin.Copied += source => copied = source;
        Click(pin.CopyItem);
        ShellTests.WaitUntil(() => written.Count == 1);
        Check.That(written.Count == 1 && written[0].SequenceEqual(pin.Png) && copied == pin, "Pin menu: Copy puts the image on the clipboard and reports it");
        pin.KeyPress(Key.C, RawInputModifiers.Control, PhysicalKey.C, null);
        ShellTests.WaitUntil(() => written.Count == 2);
        Check.Equal(2, written.Count, "Pin menu: Ctrl+C copies too");
        Exception? failure = null;
        pin.CopyHandler = _ => throw new InvalidOperationException("Clipboard unavailable.");
        pin.Failed += (_, exception) => failure = exception;
        Click(pin.CopyItem);
        ShellTests.WaitUntil(() => failure is not null);
        Check.Equal("The clipboard is not available right now.", ErrorText.General(failure!), "Pin menu: a clipboard failure is handed to the owner as the exception");
        int saves = 0, edits = 0;
        pin.SaveRequested += _ => saves++;
        pin.EditRequested += _ => edits++;
        Click(pin.SaveItem);
        Click(pin.EditItem);
        Check.That(saves == 1 && edits == 1, "Pin menu: Save and Open in editor ask the owner");
        Check.That(pin.Menu.Items.OfType<MenuItem>().Select(item => item.Header as string).SequenceEqual(["Copy", "Save", "Open in editor", "Opacity", "Close"]),
            "Pin menu: copy, save, editor, opacity and close");
        pin.Close();
    }

    private static void Placement()
    {
        var pin = Open(origin: new PixelPoint(-5000, 99999));
        var area = pin.Screens.All.Select(screen => screen.WorkingArea).First();
        var size = new PixelPoint((int)Math.Round(pin.Width * pin.RenderScaling), (int)Math.Round(pin.Height * pin.RenderScaling));
        Check.That(pin.Position.X >= area.X && pin.Position.Y >= area.Y && pin.Position.X + size.X <= area.Right + 2 && pin.Position.Y + size.Y <= area.Bottom + 2,
            "Pin placement: a capture position outside every screen is pulled onto the screen");
        pin.Close();

        pin = Open(origin: new PixelPoint(300, 200));
        var margin = (int)Math.Round(PinWindow.ShadowMargin * pin.RenderScaling);
        Check.That(pin.Position == new PixelPoint(300 - margin, 200 - margin) && pin.ImageOrigin == new PixelPoint(300, 200),
            "Pin placement: the image appears where it was captured");
        pin.Close();

        pin = Open(cursor: new PixelPoint(900, 500));
        Check.That(Math.Abs(pin.ImageOrigin.X - (900 - 200)) <= 2 && Math.Abs(pin.ImageOrigin.Y - (500 - 150)) <= 2, "Pin placement: without a capture position the pin is centered on the cursor");
        pin.Close();
    }

    private static void Pointer()
    {
        var pin = Open(origin: new PixelPoint(300, 200));
        var start = pin.Position;
        var starts = 0;
        pin.MoveStarter = _ => starts++;
        var down = new Point(60, 60);
        pin.MouseDown(down, MouseButton.Left);
        pin.MouseMove(new Point(63, 62));
        Check.That(starts == 0, "Pin drag: a small movement is still a click");
        pin.MouseUp(new Point(63, 62), MouseButton.Left);
        pin.MouseMove(new Point(200, 200));
        Check.That(starts == 0, "Pin drag: moving without the button does nothing");
        // A second quick press at the same spot would be a double-click, so the drag runs on its own pin.
        pin.Close();
        pin = Open(origin: new PixelPoint(300, 200));
        start = pin.Position;
        starts = 0;
        pin.MoveStarter = _ => starts++;
        pin.MouseDown(down, MouseButton.Left);
        pin.MouseMove(new Point(110, 90));
        pin.MouseMove(new Point(150, 120));
        Check.That(starts == 1 && pin.IsVisible, "Pin drag: moving the pointer far enough hands the move to the system, once");
        pin.MouseUp(new Point(150, 120), MouseButton.Left);
        Check.That(pin.Position == start, "Pin drag: the pin itself is not moved by the pointer events");

        var before = pin.Zoom;
        pin.MouseWheel(new Point(100, 100), new Vector(0, 1));
        Check.That(pin.Zoom > before, "Pin wheel: scrolling up zooms in");
        pin.MouseWheel(new Point(100, 100), new Vector(0, -3));
        Check.That(pin.Zoom < before, "Pin wheel: scrolling down zooms out");
        pin.Close();
    }

    private static void FromEditor()
    {
        AfterCaptureTests.ClearHistory();
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            var shell = new ShellTests.Shell(image: true, json: AfterCaptureTests.Json(1, folder));
            var window = shell.Window;
            window.Clock = () => AfterCaptureTests.Moment;
            Check.That(window.PinItem.IsEnabled, "Pin menu item: enabled with an image");
            window.PinItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            shell.Pump();
            Check.That(window.Pins.Count == 1 && window.Pins[0].ImageSize == new PixelSize(640, 400) && window.Pins[0].IsVisible,
                "Pin from the editor: share, pin to screen pins the current image");
            window.PinItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            shell.Pump();
            Check.That(window.Pins.Count == 2 && !ReferenceEquals(window.Pins[0], window.Pins[1]), "Pin from the editor: several pins at once");
            Check.That(window.Pins.All(pin => pin.Topmost), "Pin from the editor: every pin stays on top");

            window.Surface.Document!.Add(Annotation.Create(EditorTool.Rectangle,
                [new System.Drawing.PointF(10, 10), new System.Drawing.PointF(100, 100)], global::Avalonia.Media.Colors.Red, 4, false)!);
            shell.Pump();
            window.PinItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            shell.Pump();
            Check.That(window.Pins.Count == 3 && !window.Pins[2].Png.SequenceEqual(window.Pins[0].Png), "Pin from the editor: the pin shows the current edit result");

            var pin = window.Pins[0];
            pin.Close();
            Check.That(window.Pins.Count == 2 && !window.Pins.Contains(pin), "Pin from the editor: closing a pin removes only that one");

            var second = window.Pins[0];
            lock (shell.Clipboard)
                shell.Clipboard.Clear();
            second.CopyItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 1; }) &&
                window.ToastArea.Toasts.Any(toast => toast.Message == "Copied to clipboard." && toast.Kind == ToastKind.Success), "Pin copy: uses the editor's clipboard and confirms with a toast");

            second.SaveItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder).Length == 1 &&
                window.ToastArea.Toasts.Any(toast => toast.Message.StartsWith("Saved: SnipIt_2026-12-01_103000"))), "Pin save: saves instantly into the save folder and confirms");
            Check.That(File.ReadAllBytes(Directory.GetFiles(folder)[0]).SequenceEqual(second.Png), "Pin save: the file holds the pinned image");

            var blocker = Path.Combine(folder, "blocker");
            File.WriteAllText(blocker, "x");
            window.Preferences.SaveDirectory = blocker;
            second.SaveItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check.That(ShellTests.WaitUntil(() => window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error && toast.Actions.Count == 1)),
                "Pin save: a failure shows an error toast with Try again");
            window.Preferences.SaveDirectory = folder;

            window.ShowImage(TestImages.Png(77, 66, SKColors.Black));
            second.EditItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check.That(ShellTests.WaitUntil(() => window.Surface.Document!.Region.Width == 640), "Pin edit: Open in editor shows the pinned image in the editor");

            var placed = window.PinBytes(Image(100, 80), new PixelPoint(500, 400));
            Check.That(placed.ImageOrigin == new PixelPoint(500, 400), "Pin from the editor: a known capture position is passed on");
            window.Close();
            Check.That(window.Pins.Count == 0 && window.Pins.All(item => !item.IsVisible) && !placed.IsVisible, "Pin from the editor: closing the editor closes every pin");
            File.Delete(ShellTests.SettingsFile);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
            AfterCaptureTests.ClearHistory();
        }
    }
}
