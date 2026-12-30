using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using SnipIt.Utils;

namespace SnipIt.Desktop;

// What one display showed: where it stands, in screen points, its picture in pixels and the profile of its colors.
internal sealed record StillDisplay(PixelRect Bounds, SKBitmap Picture, byte[]? Profile)
{
    // The part of a place on screen that this display shows, in the picture's pixels.
    internal PixelRect ToPixels(PixelRect place)
    {
        var scale = Picture.Width / (double)Bounds.Width;
        return place.Intersect(Bounds) is { Width: > 0, Height: > 0 } seen
            ? PixelRect.FromRect(new Rect(seen.X - Bounds.X, seen.Y - Bounds.Y, seen.Width, seen.Height), scale).Intersect(new PixelRect(0, 0, Picture.Width, Picture.Height))
            : default;
    }

    internal byte[] Crop(PixelRect part)
    {
        using var subset = new SKBitmap();
        if (!Picture.ExtractSubset(subset, new SKRectI(part.X, part.Y, part.Right, part.Bottom)))
            throw new InvalidOperationException("Could not extract the capture area.");
        using var encoded = subset.Encode(SKEncodedImageFormat.Png, 100);
        return PngMetadata.Add(encoded.ToArray(), Profile, Picture.Width / (double)Bounds.Width);
    }
}

// Choosing an area on a Mac as on Windows: every display is covered with a still picture of itself, and the area is
// dragged out beside a magnifier. A Mac window stays on one display, so each display gets its own and an area does
// not reach across two.
internal static class MacAreaPicker
{
    [SupportedOSPlatform("macos")]
    internal static async Task<byte[]?> PickAsync(DesktopPreferences preferences, CancellationToken token)
    {
        var (displays, windows) = await Task.Run(() => (MacScreen.CaptureDisplays(preferences.IncludeCursor),
            MacScreen.CaptureWindows()), CancellationToken.None);
        var picked = await PickAsync(displays, windows, MacScreen.PointerPosition(), preferences, MacScreen.CoverDisplay,
            MacCaptureShortcuts.TakeEscape, token);
        // A window is taken by itself, as in window capture, so what covers it is not in the way.
        return picked is { Window: not 0 } ? await PlatformCapture.CaptureMacWindowAsync(picked.Window, token) : picked?.Image;
    }

    // What was chosen: a part of the still picture as a PNG, or a window by its number.
    internal sealed record Picked(byte[]? Image, nint Window = 0);

    // Null when the selection was cancelled. Disposes the pictures.
    internal static async Task<Picked?> PickAsync(IReadOnlyList<StillDisplay> displays, IReadOnlyList<CaptureWindow> targets,
        PixelPoint pointer, DesktopPreferences preferences, Action<Window> cover, Func<Action, IDisposable?> takeEscape,
        CancellationToken token)
    {
        var result = new TaskCompletionSource<(StillDisplay Display, PixelRect Part, nint Window)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = token.Register(() => result.TrySetResult(null));
        var windows = new List<(Window Window, Bitmap Still, SelectionSurface Surface)>();
        var spaceHeld = false;
        IDisposable? escape = null;

        // Space carries the area while it is dragged out; before that it turns between an area and a whole window.
        void PressSpace()
        {
            // A held key repeats; only its first press counts.
            if (spaceHeld)
                return;
            spaceHeld = true;
            if (windows.FirstOrDefault(item => item.Surface.Drag is not null).Surface?.Drag is { } drag)
                drag.Carry(true);
            else if (targets.Count > 0)
                foreach (var (_, _, surface) in windows)
                    surface.PicksWindow = !surface.PicksWindow;
        }

        void ReleaseSpace()
        {
            spaceHeld = false;
            foreach (var (_, _, surface) in windows)
                surface.Drag?.Carry(false);
        }

        try
        {
            Window? under = null;
            foreach (var display in displays)
            {
                var picture = display.Picture;
                var still = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, picture.GetPixels(),
                    new PixelSize(picture.Width, picture.Height), new Vector(96, 96), picture.RowBytes);
                var here = display.Bounds.Contains(pointer);
                var surface = new SelectionSurface(still, preferences,
                    [.. targets.Select(target => target with { Bounds = display.ToPixels(target.Bounds) }).Where(target => target.Bounds is { Width: > 0, Height: > 0 })],
                    here ? new Point(pointer.X - display.Bounds.X, pointer.Y - display.Bounds.Y) : null,
                    (part, target) => result.TrySetResult(part is { } chosen ? (display, chosen, target) : null));
                var window = new Window
                {
                    Title = "SnipIt — Select area", WindowDecorations = WindowDecorations.None, ShowInTaskbar = false,
                    Topmost = true, CanResize = false, WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = display.Bounds.TopLeft, Width = display.Bounds.Width, Height = display.Bounds.Height,
                    // Clear until the picture is drawn, so the screen does not flash.
                    TransparencyLevelHint = [WindowTransparencyLevel.Transparent], Background = Brushes.Transparent,
                    Content = surface
                };
                window.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Escape)
                        result.TrySetResult(null);
                    else if (e.Key == Key.Space)
                        PressSpace();
                };
                window.KeyUp += (_, e) =>
                {
                    if (e.Key == Key.Space)
                        ReleaseSpace();
                };
                window.Closed += (_, _) => result.TrySetResult(null);
                windows.Add((window, still, surface));
                if (here)
                    under = window;
            }
            foreach (var (window, _, _) in windows)
            {
                cover(window);
                window.Show();
                // Showing the window sets its level again.
                cover(window);
            }
            (under ?? windows[0].Window).Activate();
            // Esc still cancels when another app keeps the keyboard.
            escape = takeEscape(() => result.TrySetResult(null));
            var picked = await result.Task;
            foreach (var (window, _, _) in windows)
                window.Hide();
            return picked is not { } choice ? null
                : choice.Window != 0 ? new Picked(null, choice.Window)
                : new Picked(await Task.Run(() => choice.Display.Crop(choice.Part), CancellationToken.None));
        }
        finally
        {
            escape?.Dispose();
            foreach (var (window, still, _) in windows)
            {
                window.Close();
                still.Dispose();
            }
            foreach (var display in displays)
                display.Picture.Dispose();
        }
    }

    private sealed class SelectionSurface : Control
    {
        private readonly Bitmap still;
        private readonly IReadOnlyList<CaptureWindow> windows;
        private readonly Action<PixelRect?, nint> finish;
        private readonly IBrush shade;
        private readonly int magnifierPosition;
        private FormattedText hint = SelectionDrawing.HintText(SelectionDrawing.AreaHint);
        private bool picksWindow;
        private Point? pointer;

        internal AreaDrag? Drag { get; private set; }

        internal bool PicksWindow
        {
            get => picksWindow;
            set
            {
                picksWindow = value;
                hint = SelectionDrawing.HintText(value ? SelectionDrawing.WindowHint : SelectionDrawing.AreaHint);
                Cursor = new Cursor(value ? StandardCursorType.Hand : StandardCursorType.None);
                InvalidateVisual();
            }
        }

        private CaptureWindow HoveredWindow => picksWindow && pointer is { } point
            ? windows.FirstOrDefault(window => window.Bounds.Contains(ToPixel(point)))
            : default;

        // windows: where they stand on this display's picture, the front one first.
        internal SelectionSurface(Bitmap still, DesktopPreferences preferences, IReadOnlyList<CaptureWindow> windows, Point? pointer,
            Action<PixelRect?, nint> finish)
        {
            this.still = still;
            this.windows = windows;
            this.finish = finish;
            this.pointer = pointer;
            shade = SelectionDrawing.Shade(preferences);
            magnifierPosition = preferences.MagnifierPosition;
            Cursor = new Cursor(StandardCursorType.None);
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        }

        public override void Render(DrawingContext context)
        {
            var screen = new Rect(Bounds.Size);
            context.DrawImage(still, screen);
            context.FillRectangle(shade, screen);
            // Only the display under the pointer carries the hint and the magnifier.
            if (pointer is not { } point)
                return;
            if (HoveredWindow is { Handle: not 0 } window)
                SelectionDrawing.Selection(context, still, window.Bounds, ToView(window.Bounds));
            if (Drag is null)
                SelectionDrawing.Hint(context, hint, screen, 48); // below the menu bar and a MacBook's notch
            if (picksWindow)
                return;
            if (Drag?.Area is { Width: > 0, Height: > 0 } part)
                SelectionDrawing.Selection(context, still, part, ToView(part));
            var pixel = Drag?.Corner ?? ToPixel(point);
            var at = ToView(new PixelRect(pixel, new PixelSize(1, 1))).Position;
            context.FillRectangle(SelectionDrawing.Marker, new Rect(at.X - 1, at.Y - 1, 2, 2));
            SelectionDrawing.Magnifier(context, still, pixel, at, screen, magnifierPosition);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var properties = e.GetCurrentPoint(this).Properties;
            if (properties.IsRightButtonPressed)
                finish(null, 0);
            else if (properties.IsLeftButtonPressed)
            {
                var at = Follow(e);
                if (!picksWindow)
                    Drag = new AreaDrag(at, new PixelRect(still.PixelSize));
                e.Pointer.Capture(this);
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Follow(e);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            if (Drag is not null)
                return;
            pointer = null;
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton != MouseButton.Left || e.Pointer.Captured != this)
                return;
            Follow(e);
            var part = Drag?.Area ?? default;
            Drag = null;
            e.Pointer.Capture(null);
            if (picksWindow && HoveredWindow is { Handle: not 0 } window)
                finish(window.Bounds, window.Handle);
            else if (part is { Width: > 0, Height: > 0 })
                finish(part, 0);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            Drag = null;
            InvalidateVisual();
        }

        private PixelPoint Follow(PointerEventArgs e)
        {
            var point = e.GetPosition(this);
            pointer = point;
            var pixel = ToPixel(point);
            Drag?.Move(pixel);
            InvalidateVisual();
            return pixel;
        }

        // The picture fills the display, so a place on one is the same share of the other whatever the resolution.
        private PixelPoint ToPixel(Point point) => new(
            Math.Clamp((int)Math.Round(point.X * still.PixelSize.Width / Bounds.Width), 0, still.PixelSize.Width),
            Math.Clamp((int)Math.Round(point.Y * still.PixelSize.Height / Bounds.Height), 0, still.PixelSize.Height));

        private Rect ToView(PixelRect part)
        {
            var x = Bounds.Width / still.PixelSize.Width;
            var y = Bounds.Height / still.PixelSize.Height;
            return new Rect(part.X * x, part.Y * y, part.Width * x, part.Height * y);
        }
    }
}
