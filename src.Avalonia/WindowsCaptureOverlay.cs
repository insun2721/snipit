using System.Globalization;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
internal sealed class WindowsCaptureOverlay : Window
{
    internal readonly record struct Selection(PixelRect? Bounds, bool OpenEditor = false, nint Window = 0, PixelPoint? Point = null);
    private readonly TaskCompletionSource<Selection> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SelectionSurface surface;
    private readonly bool editOnEscape;
    private readonly CaptureMode mode;

    private WindowsCaptureOverlay(DesktopSnapshot snapshot, Bitmap preview, bool editOnEscape, DesktopPreferences preferences,
        CaptureMode mode, IReadOnlyList<CaptureWindow>? windows)
    {
        this.editOnEscape = editOnEscape;
        this.mode = mode;
        Title = mode switch
        {
            CaptureMode.Window => "SnipIt — Select window",
            CaptureMode.Scrolling => "SnipIt — Select scrolling page",
            _ => "SnipIt — Select area"
        };
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        Background = Brushes.Black;
        var scale = Screens.ScreenFromPoint(snapshot.Bounds.TopLeft)?.Scaling ?? 1;
        Position = snapshot.Bounds.TopLeft;
        Width = snapshot.Bounds.Width / scale;
        Height = snapshot.Bounds.Height / scale;
        Content = surface = new SelectionSurface(this, snapshot.Bounds, preview, preferences, windows);
        Closed += (_, _) => result.TrySetResult(default);
    }

    internal static async Task<Selection> SelectAsync(DesktopSnapshot snapshot, bool editOnEscape,
        CancellationToken cancellationToken, DesktopPreferences preferences, CaptureMode mode = CaptureMode.Region)
    {
        // A scrolling capture is aimed like a window capture; the clicked point then says which part of the window scrolls.
        var windows = mode is CaptureMode.Window or CaptureMode.Scrolling ? WindowsCapture.CaptureWindows(snapshot.Bounds) : null;
        if (windows is { Count: 0 })
            throw new InvalidOperationException("No active window is available to capture.");
        using var stream = new MemoryStream(snapshot.Png);
        using var preview = new Bitmap(stream);
        var overlay = new WindowsCaptureOverlay(snapshot, preview, editOnEscape, preferences, mode, windows);
        using var cancel = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => overlay.Finish(null)));
        try
        {
            await overlay.ShowWhenReadyAsync(snapshot.Bounds);
            return await overlay.result.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            if (!overlay.result.Task.IsCompleted)
                overlay.Finish(null);
        }
    }

    private async Task ShowWhenReadyAsync(PixelRect desktop)
    {
        var hwnd = TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Capture window unavailable.");
        var cloaked = WindowsCapture.PrepareOverlay(hwnd);
        Show();
        WindowsCapture.MoveOverlay(hwnd, desktop);

        if (cloaked)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            RequestAnimationFrame(_ => RequestAnimationFrame(_ => ready.TrySetResult()));
            await Task.WhenAny(ready.Task, result.Task, Task.Delay(450));
            if (result.Task.IsCompleted)
                return;
            WindowsCapture.RevealOverlay(hwnd);
        }
        Activate();
        surface.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Finish(editOnEscape ? surface.Desktop : null, openEditor: editOnEscape);
        }
        else if (e.Key == Key.Enter && surface.HoveredWindow.Handle != 0)
        {
            e.Handled = true;
            PickWindow(surface.HoveredWindow, surface.Pointer);
        }
    }

    private void PickWindow(CaptureWindow window, PixelPoint? point)
    {
        // Request focus while the overlay still owns the user's click.
        WindowsCapture.ActivateCaptureWindow(window.Handle);
        Finish(window.Bounds, window: window.Handle, point: point);
    }

    private void Finish(PixelRect? selection, bool openEditor = false, nint window = 0, PixelPoint? point = null)
    {
        if (result.TrySetResult(new Selection(selection, openEditor, window, point)))
            Close();
    }

    private sealed class SelectionSurface : Control
    {
        private static readonly IBrush Guide = new SolidColorBrush(Color.FromArgb(108, 96, 96, 96));
        private static readonly IBrush Marker = new SolidColorBrush(Color.FromRgb(254, 43, 55));
        private static readonly IBrush HintBackground = new SolidColorBrush(Color.FromArgb(214, 25, 31, 40));
        private static readonly Pen SelectionBorder = new(Brushes.White, 1);
        private static readonly Pen LoupeBorder = new(Brushes.White, 2);
        private readonly WindowsCaptureOverlay owner;
        private readonly Bitmap preview;
        private readonly FormattedText hint;
        private readonly IBrush shade;
        private readonly int magnifierPosition;
        private readonly IReadOnlyList<CaptureWindow>? windows;
        private PixelPoint? pointer;
        private PixelPoint? start;

        internal PixelRect Desktop { get; }
        internal PixelPoint? Pointer => pointer;
        internal CaptureWindow HoveredWindow => pointer is { } point && windows is not null
            ? windows.FirstOrDefault(window => window.Bounds.Contains(point))
            : default;

        internal SelectionSurface(WindowsCaptureOverlay owner, PixelRect desktop, Bitmap preview, DesktopPreferences preferences,
            IReadOnlyList<CaptureWindow>? windows)
        {
            this.owner = owner;
            Desktop = desktop;
            this.preview = preview;
            this.windows = windows;
            pointer = windows is null ? null : WindowsCapture.PointerPosition();
            shade = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(preferences.OverlayShade, 0, 100) * 255 / 100), 0, 0, 0));
            magnifierPosition = preferences.MagnifierPosition;
            var instruction = owner.mode switch
            {
                CaptureMode.Window => "Point at a window and click to capture it · Esc cancels",
                CaptureMode.Scrolling => "Click the page to capture while it scrolls · Esc cancels",
                _ => owner.editOnEscape ? "Drag to select · Esc opens editor" : "Drag to select · Esc cancels"
            };
            hint = new FormattedText(UiLanguage.Get(instruction),
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.White);
            Focusable = true;
            Cursor = new Cursor(windows is null ? StandardCursorType.None : StandardCursorType.Hand);
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        }

        public override void Render(DrawingContext context)
        {
            var canvas = new Rect(Bounds.Size);
            context.DrawImage(preview, ToView(Desktop));
            context.FillRectangle(shade, canvas);
            if (HoveredWindow is { Handle: not 0 } window)
                DrawSelection(context, window.Bounds);
            if (start is null)
            {
                var monitor = pointer is { } location ? owner.Screens.ScreenFromPoint(location) : owner.Screens.Primary;
                var area = ToView(monitor?.Bounds ?? Desktop);
                var label = new Rect(area.X + (area.Width - hint.Width) / 2 - 12, area.Y + 12, hint.Width + 24, hint.Height + 12);
                context.DrawRectangle(HintBackground, null, label, 8, 8);
                context.DrawText(hint, new Point(label.X + 12, label.Y + 6));
            }
            if (windows is not null || pointer is not { } current)
                return;

            if (start is { } anchor && Region(anchor, current) is { Width: > 0, Height: > 0 } selection)
                DrawSelection(context, selection);

            var marker = ToView(new PixelRect(current.X - 1, current.Y - 1, 2, 2));
            context.FillRectangle(Marker, marker);
            DrawMagnifier(context, current);
        }

        private void DrawSelection(DrawingContext context, PixelRect selection)
        {
            var rect = ToView(selection);
            context.DrawImage(preview, ToSource(selection), rect);
            context.DrawRectangle(null, SelectionBorder, rect);
        }

        private void DrawMagnifier(DrawingContext context, PixelPoint current)
        {
            const int sampleSize = 15;
            const int radius = sampleSize / 2;
            const double zoom = 7;
            const double side = sampleSize * zoom;
            var sample = new PixelRect(current.X - radius, current.Y - radius, sampleSize, sampleSize);
            var visibleSample = sample.Intersect(Desktop);
            var monitor = owner.Screens.ScreenFromPoint(current)?.Bounds ?? Desktop;
            var screen = ToView(monitor);
            var point = ToView(new PixelRect(current.X, current.Y, 1, 1)).Position;
            const double gap = 18;
            var x = magnifierPosition switch
            {
                1 or 7 or 8 => point.X - side - gap,
                2 or 6 => point.X - side / 2,
                3 or 4 or 5 => point.X + gap,
                _ => point.X + side + gap <= screen.Right ? point.X + gap : point.X - side - gap
            };
            var y = magnifierPosition switch
            {
                1 or 2 or 3 => point.Y - side - gap,
                4 or 8 => point.Y - side / 2,
                5 or 6 or 7 => point.Y + gap,
                _ => point.Y + side + gap <= screen.Bottom ? point.Y + gap : point.Y - side - gap
            };
            x = Math.Clamp(x, screen.X, Math.Max(screen.X, screen.Right - side));
            y = Math.Clamp(y, screen.Y, Math.Max(screen.Y, screen.Bottom - side));
            var loupe = new Rect(x, y, side, side);
            context.FillRectangle(Brushes.Black, loupe);
            context.DrawImage(preview, ToSource(visibleSample),
                new Rect(x + (visibleSample.X - sample.X) * zoom, y + (visibleSample.Y - sample.Y) * zoom,
                    visibleSample.Width * zoom, visibleSample.Height * zoom));
            var center = radius * zoom;
            context.FillRectangle(Guide, new Rect(x + center, y, zoom, side));
            context.FillRectangle(Guide, new Rect(x, y + center, side, zoom));
            context.FillRectangle(Marker, new Rect(x + center, y + center, zoom, zoom));
            context.DrawRectangle(null, LoupeBorder, loupe);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed)
                owner.Finish(null);
            else if (point.Properties.IsLeftButtonPressed)
            {
                pointer = ToDesktop(point.Position);
                if (windows is null)
                    start = pointer;
                e.Pointer.Capture(this);
                InvalidateVisual();
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            pointer = ToDesktop(e.GetPosition(this));
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;

            if (windows is not null)
            {
                if (e.Pointer.Captured != this)
                    return;
                pointer = ToDesktop(e.GetPosition(this));
                e.Pointer.Capture(null);
                if (HoveredWindow is { Handle: not 0 } window)
                    owner.PickWindow(window, pointer);
                return;
            }
            if (start is not { } anchor)
                return;
            var selection = Region(anchor, ToDesktop(e.GetPosition(this)));
            start = null;
            e.Pointer.Capture(null);
            if (selection is { Width: > 0, Height: > 0 })
                owner.Finish(selection);
            else
                InvalidateVisual();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            start = null;
            InvalidateVisual();
        }

        private static PixelRect Region(PixelPoint first, PixelPoint last) =>
            new(Math.Min(first.X, last.X), Math.Min(first.Y, last.Y), Math.Abs(first.X - last.X), Math.Abs(first.Y - last.Y));

        private PixelPoint ToDesktop(Point point)
        {
            var screen = this.PointToScreen(point);
            return new PixelPoint(Math.Clamp(screen.X, Desktop.X, Desktop.Right),
                Math.Clamp(screen.Y, Desktop.Y, Desktop.Bottom));
        }

        private Rect ToView(PixelRect rect)
        {
            var viewOrigin = this.PointToScreen(default);
            var scale = owner.RenderScaling;
            return new Rect((rect.X - viewOrigin.X) / scale, (rect.Y - viewOrigin.Y) / scale,
                rect.Width / scale, rect.Height / scale);
        }

        private Rect ToSource(PixelRect rect) => new(rect.X - Desktop.X, rect.Y - Desktop.Y, rect.Width, rect.Height);
    }
}
