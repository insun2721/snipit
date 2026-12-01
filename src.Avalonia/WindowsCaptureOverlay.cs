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
    internal readonly record struct Selection(PixelRect? Bounds, bool OpenEditor = false);
    private readonly TaskCompletionSource<Selection> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SelectionSurface surface;
    private readonly bool editOnEscape;

    private WindowsCaptureOverlay(DesktopSnapshot snapshot, Bitmap preview, bool editOnEscape, DesktopPreferences preferences)
    {
        this.editOnEscape = editOnEscape;
        Title = "SnipIt — Select area";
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
        Content = surface = new SelectionSurface(this, snapshot.Bounds, preview, preferences);
        Closed += (_, _) => result.TrySetResult(default);
    }

    internal static async Task<Selection> SelectAsync(DesktopSnapshot snapshot, bool editOnEscape,
        CancellationToken cancellationToken, DesktopPreferences preferences)
    {
        using var stream = new MemoryStream(snapshot.Png);
        using var preview = new Bitmap(stream);
        var overlay = new WindowsCaptureOverlay(snapshot, preview, editOnEscape, preferences);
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
    }

    private void Finish(PixelRect? selection, bool openEditor = false)
    {
        if (result.TrySetResult(new Selection(selection, openEditor)))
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
        private PixelPoint? pointer;
        private PixelPoint? start;

        internal PixelRect Desktop { get; }

        internal SelectionSurface(WindowsCaptureOverlay owner, PixelRect desktop, Bitmap preview, DesktopPreferences preferences)
        {
            this.owner = owner;
            Desktop = desktop;
            this.preview = preview;
            shade = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(preferences.OverlayShade, 0, 100) * 255 / 100), 0, 0, 0));
            magnifierPosition = preferences.MagnifierPosition;
            hint = new FormattedText(UiLanguage.Get(owner.editOnEscape ? "Drag to select · Esc opens editor" : "Drag to select · Esc cancels"),
                CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.White);
            Focusable = true;
            Cursor = new Cursor(StandardCursorType.None);
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        }

        public override void Render(DrawingContext context)
        {
            var canvas = new Rect(Bounds.Size);
            context.DrawImage(preview, ToView(Desktop));
            context.FillRectangle(shade, canvas);
            if (start is null)
            {
                var monitor = pointer is { } location ? owner.Screens.ScreenFromPoint(location) : owner.Screens.Primary;
                var area = ToView(monitor?.Bounds ?? Desktop);
                var label = new Rect(area.X + (area.Width - hint.Width) / 2 - 12, area.Y + 12, hint.Width + 24, hint.Height + 12);
                context.DrawRectangle(HintBackground, null, label, 8, 8);
                context.DrawText(hint, new Point(label.X + 12, label.Y + 6));
            }
            if (pointer is not { } current)
                return;

            if (start is { } anchor && Region(anchor, current) is { Width: > 0, Height: > 0 } selection)
            {
                var rect = ToView(selection);
                context.DrawImage(preview, ToSource(selection), rect);
                context.DrawRectangle(null, SelectionBorder, rect);
            }

            var marker = ToView(new PixelRect(current.X - 1, current.Y - 1, 2, 2));
            context.FillRectangle(Marker, marker);
            DrawMagnifier(context, current);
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
                start = pointer = ToDesktop(point.Position);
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
            if (start is not { } anchor || e.InitialPressMouseButton != MouseButton.Left)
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
