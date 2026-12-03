using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;

namespace SnipIt.Desktop;

// Choosing what to capture on Linux: the screen is read once and shown still on every display, so it works with
// or without a compositor. An area is dragged out; on X11 a click picks the window under it instead. For a point
// (the page a scrolling capture follows) a click is enough. On Wayland, where other apps' windows are out of
// sight, the part of a window that scrolls is dragged out on a frame of the screen cast.
[SupportedOSPlatform("linux")]
internal static class LinuxScreenPicker
{
    internal enum Choice { Area, Window, Point, ScrollArea }

    // Area: the dragged part of the still screen as a PNG, or for a click the window under it, with where it was.
    // ScrollArea: where the dragged part is. Window and Point: the point clicked. Null when Esc was pressed.
    internal sealed record Picked(PixelPoint Point, byte[]? Image, PixelRect? Area);

    internal static async Task<Picked?> PickAsync(IReadOnlyList<Screen> screens, Choice choice, bool cursor, CancellationToken token)
    {
        var desktop = screens.Select(screen => screen.Bounds).Aggregate((PixelRect?)null,
            (all, bounds) => all?.Union(bounds) ?? bounds) ?? LinuxX11.DesktopBounds();
        using var still = await Task.Run(() => LinuxSession.IsX11 ? LinuxX11.Capture(desktop, cursor) : LinuxScreenCast.Capture(desktop), token);
        var drags = choice is Choice.Area or Choice.ScrollArea;
        var result = new TaskCompletionSource<Picked?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var windows = new List<Window>();
        var hintText = UiLanguage.Get(choice switch
        {
            Choice.Area => "Drag over the area to capture, or click a window · Esc cancels",
            Choice.Window => "Click the window to capture · Esc cancels",
            Choice.ScrollArea => "Drag over the part of the window that scrolls · Esc cancels",
            _ => "Click the page or list to capture while it scrolls · Esc cancels"
        });
        foreach (var screen in screens)
        {
            var bounds = screen.Bounds.Intersect(desktop);
            if (bounds.Width <= 0 || bounds.Height <= 0)
                continue;
            var background = ToBitmap(still, new PixelRect(bounds.X - desktop.X, bounds.Y - desktop.Y, bounds.Width, bounds.Height));
            var shade = new Avalonia.Controls.Shapes.Path { Fill = new SolidColorBrush(Color.FromArgb(drags ? (byte)90 : (byte)60, 0, 0, 0)) };
            var outline = new Rectangle { Stroke = new SolidColorBrush(Color.FromRgb(254, 43, 55)), StrokeThickness = 2, IsVisible = false };
            var size = new TextBlock { Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)),
                Padding = new Thickness(6, 2), IsVisible = false, FontSize = 12 };
            var canvas = new Canvas { Children = { shade, outline, size } };
            var hint = new Border
            {
                Classes = { "secondaryPanel" }, Padding = new Thickness(14, 10), Margin = new Thickness(0, 48, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                Child = new TextBlock { Text = hintText }
            };
            var scale = screen.Scaling;
            var window = new Window
            {
                Title = "SnipIt — Capture", Classes = { "secondary" }, WindowDecorations = WindowDecorations.None,
                ShowInTaskbar = false, Topmost = true, CanResize = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Position = bounds.TopLeft, Width = bounds.Width / scale, Height = bounds.Height / scale,
                Background = Brushes.Black, Cursor = new Cursor(StandardCursorType.Cross),
                Content = new Grid { Children = { new Image { Source = background, Stretch = Stretch.Fill }, canvas, hint } }
            };
            window.Closed += (_, _) => background.Dispose();
            void Shade(Rect? hole)
            {
                var all = new RectangleGeometry(new Rect(0, 0, window.Width, window.Height));
                shade.Data = hole is { } cut
                    ? new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { all, new RectangleGeometry(cut) } }
                    : all;
            }
            window.Opened += (_, _) => Shade(null);
            Point? start = null;
            window.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(window).Properties.IsRightButtonPressed)
                {
                    result.TrySetResult(null);
                    return;
                }
                start = e.GetPosition(window);
            };
            window.PointerMoved += (_, e) =>
            {
                if (!drags || start is not { } from)
                    return;
                var rect = new Rect(from, e.GetPosition(window)).Normalize();
                Canvas.SetLeft(outline, rect.X);
                Canvas.SetTop(outline, rect.Y);
                outline.Width = rect.Width;
                outline.Height = rect.Height;
                outline.IsVisible = true;
                size.Text = $"{(int)Math.Round(rect.Width * scale)} × {(int)Math.Round(rect.Height * scale)}";
                size.IsVisible = true;
                Canvas.SetLeft(size, rect.X);
                Canvas.SetTop(size, Math.Max(0, rect.Y - 24));
                Shade(rect);
            };
            window.PointerReleased += (_, e) =>
            {
                if (start is not { } from)
                    return;
                start = null;
                var to = e.GetPosition(window);
                PixelPoint ToScreen(Point point) => new(bounds.X + (int)Math.Round(point.X * scale), bounds.Y + (int)Math.Round(point.Y * scale));
                var point = ToScreen(to);
                var dragged = new PixelRect(ToScreen(new Point(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y))),
                    ToScreen(new Point(Math.Max(from.X, to.X), Math.Max(from.Y, to.Y))));
                if (choice == Choice.ScrollArea)
                {
                    if (dragged.Width >= 32 && dragged.Height >= 48)
                        result.TrySetResult(new Picked(point, null, dragged));
                    return;
                }
                if (choice == Choice.Area && dragged.Width >= 4 && dragged.Height >= 4)
                {
                    var crop = new PixelRect(dragged.X - desktop.X, dragged.Y - desktop.Y, dragged.Width, dragged.Height);
                    result.TrySetResult(new Picked(point, Encode(still, crop), dragged));
                    return;
                }
                if (choice != Choice.Area)
                {
                    result.TrySetResult(new Picked(point, null, null));
                    return;
                }
                if (!LinuxSession.IsX11)
                    return;
                // A click in area mode takes the window under it, with its title bar, from the still screen.
                if (LinuxX11.WindowAt(point, skipOwn: true) is { } clicked &&
                    LinuxX11.FrameBounds(clicked).Intersect(desktop) is { Width: > 0, Height: > 0 } frame)
                    result.TrySetResult(new Picked(point,
                        Encode(still, new PixelRect(frame.X - desktop.X, frame.Y - desktop.Y, frame.Width, frame.Height)), frame));
            };
            window.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                    result.TrySetResult(null);
            };
            window.Closed += (_, _) => result.TrySetResult(null);
            windows.Add(window);
        }
        using var cancellation = token.Register(() => result.TrySetResult(null));
        IDisposable? escape = null;
        try
        {
            foreach (var window in windows)
                window.Show();
            var pointer = ScreenAccess.PointerPosition();
            (windows.FirstOrDefault(window => pointer is { } at && new PixelRect(window.Position,
                PixelSize.FromSize(window.ClientSize, window.RenderScaling)).Contains(at)) ?? windows.FirstOrDefault())?.Activate();
            // Esc still cancels if the window manager gives the keyboard to another window.
            escape = ScreenAccess.TakeEscape(windows[0], () => result.TrySetResult(null));
            return await result.Task;
        }
        finally
        {
            escape?.Dispose();
            foreach (var window in windows)
                window.Close();
            // The windows are gone from the screen before anything is read from it again.
            await Task.Delay(120, CancellationToken.None);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        }
    }

    private static Bitmap ToBitmap(SKBitmap source, PixelRect part)
    {
        using var stream = new MemoryStream(Encode(source, part));
        return new Bitmap(stream);
    }

    private static byte[] Encode(SKBitmap source, PixelRect part)
    {
        using var subset = new SKBitmap();
        if (!source.ExtractSubset(subset, new SKRectI(part.X, part.Y, part.Right, part.Bottom)))
            throw new InvalidOperationException("Could not read the screen.");
        using var image = SKImage.FromBitmap(subset);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
