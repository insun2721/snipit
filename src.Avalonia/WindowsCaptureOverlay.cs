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
    internal readonly record struct Selection(PixelRect? Bounds, nint Window = 0, PixelPoint? Point = null);
    private readonly TaskCompletionSource<Selection> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SelectionSurface surface;
    private readonly CaptureMode mode;
    // A held key repeats; only its first press counts.
    private bool spaceHeld;

    private WindowsCaptureOverlay(DesktopSnapshot snapshot, Bitmap preview, DesktopPreferences preferences,
        CaptureMode mode, IReadOnlyList<CaptureWindow> windows)
    {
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

    internal static async Task<Selection> SelectAsync(DesktopSnapshot snapshot,
        CancellationToken cancellationToken, DesktopPreferences preferences, CaptureMode mode = CaptureMode.Region)
    {
        // A scrolling capture is aimed like a window capture; the clicked point then says which part of the window scrolls.
        // An area selection turns to the windows with Space.
        var windows = WindowsCapture.CaptureWindows(snapshot.Bounds);
        if (windows.Count == 0 && mode is CaptureMode.Window or CaptureMode.Scrolling)
            throw new InvalidOperationException("No active window is available to capture.");
        using var stream = new MemoryStream(snapshot.Png);
        using var preview = new Bitmap(stream);
        var overlay = new WindowsCaptureOverlay(snapshot, preview, preferences, mode, windows);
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
            // Esc always cancels, however the selection was opened.
            Finish(null);
        }
        else if (e.Key == Key.Enter && surface.HoveredWindow.Handle != 0)
        {
            e.Handled = true;
            PickWindow(surface.HoveredWindow, surface.Pointer);
        }
        else if (e.Key == Key.Space && mode == CaptureMode.Region)
        {
            e.Handled = true;
            if (!spaceHeld)
                surface.PressSpace();
            spaceHeld = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key != Key.Space || !spaceHeld)
            return;
        e.Handled = true;
        spaceHeld = false;
        surface.ReleaseSpace();
    }

    private void PickWindow(CaptureWindow window, PixelPoint? point)
    {
        // Request focus while the overlay still owns the user's click.
        WindowsCapture.ActivateCaptureWindow(window.Handle);
        Finish(window.Bounds, window: window.Handle, point: point);
    }

    private void Finish(PixelRect? selection, nint window = 0, PixelPoint? point = null)
    {
        if (result.TrySetResult(new Selection(selection, window, point)))
            Close();
    }

    private sealed class SelectionSurface : Control
    {
        private readonly WindowsCaptureOverlay owner;
        private readonly Bitmap preview;
        private readonly IBrush shade;
        private readonly int magnifierPosition;
        private readonly IReadOnlyList<CaptureWindow> windows;
        private FormattedText hint;
        private bool picksWindow;
        private PixelPoint? pointer;
        private AreaDrag? drag;

        internal PixelRect Desktop { get; }
        internal PixelPoint? Pointer => pointer;
        internal CaptureWindow HoveredWindow => pointer is { } point && picksWindow
            ? windows.FirstOrDefault(window => window.Bounds.Contains(point))
            : default;

        internal SelectionSurface(WindowsCaptureOverlay owner, PixelRect desktop, Bitmap preview, DesktopPreferences preferences,
            IReadOnlyList<CaptureWindow> windows)
        {
            this.owner = owner;
            Desktop = desktop;
            this.preview = preview;
            this.windows = windows;
            picksWindow = owner.mode != CaptureMode.Region;
            pointer = picksWindow ? WindowsCapture.PointerPosition() : null;
            shade = SelectionDrawing.Shade(preferences);
            magnifierPosition = preferences.MagnifierPosition;
            var instruction = owner.mode switch
            {
                CaptureMode.Window => "Point at a window and click to capture it · Esc cancels",
                CaptureMode.Scrolling => "Click the page to capture while it scrolls · Esc cancels",
                _ => SelectionDrawing.AreaHint
            };
            hint = SelectionDrawing.HintText(instruction);
            Focusable = true;
            Cursor = new Cursor(picksWindow ? StandardCursorType.Hand : StandardCursorType.None);
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        }

        // Space carries the area while it is dragged out; before that it turns between an area and a whole window.
        internal void PressSpace()
        {
            if (drag is not null)
                drag.Carry(true);
            else if (windows.Count > 0)
            {
                picksWindow = !picksWindow;
                pointer ??= WindowsCapture.PointerPosition();
                hint = SelectionDrawing.HintText(picksWindow ? SelectionDrawing.WindowHint : SelectionDrawing.AreaHint);
                Cursor = new Cursor(picksWindow ? StandardCursorType.Hand : StandardCursorType.None);
                InvalidateVisual();
            }
        }

        internal void ReleaseSpace() => drag?.Carry(false);

        public override void Render(DrawingContext context)
        {
            var canvas = new Rect(Bounds.Size);
            context.DrawImage(preview, ToView(Desktop));
            context.FillRectangle(shade, canvas);
            if (HoveredWindow is { Handle: not 0 } window)
                DrawSelection(context, window.Bounds);
            if (drag is null)
            {
                var monitor = pointer is { } location ? owner.Screens.ScreenFromPoint(location) : owner.Screens.Primary;
                SelectionDrawing.Hint(context, hint, ToView(monitor?.Bounds ?? Desktop), 12);
            }
            if (picksWindow || pointer is not { } at)
                return;

            var current = drag?.Corner ?? at;
            if (drag?.Area is { Width: > 0, Height: > 0 } selection)
                DrawSelection(context, selection);

            var marker = ToView(new PixelRect(current.X - 1, current.Y - 1, 2, 2));
            context.FillRectangle(SelectionDrawing.Marker, marker);
            SelectionDrawing.Magnifier(context, preview, new PixelPoint(current.X - Desktop.X, current.Y - Desktop.Y),
                ToView(new PixelRect(current.X, current.Y, 1, 1)).Position,
                ToView(owner.Screens.ScreenFromPoint(current)?.Bounds ?? Desktop), magnifierPosition);
        }

        private void DrawSelection(DrawingContext context, PixelRect selection) =>
            SelectionDrawing.Selection(context, preview, selection.Translate(new PixelVector(-Desktop.X, -Desktop.Y)), ToView(selection));

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed)
                owner.Finish(null);
            else if (point.Properties.IsLeftButtonPressed)
            {
                var at = ToDesktop(point.Position);
                pointer = at;
                if (!picksWindow)
                    drag = new AreaDrag(at, Desktop);
                e.Pointer.Capture(this);
                InvalidateVisual();
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var at = ToDesktop(e.GetPosition(this));
            pointer = at;
            drag?.Move(at);
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;

            if (picksWindow)
            {
                if (e.Pointer.Captured != this)
                    return;
                pointer = ToDesktop(e.GetPosition(this));
                e.Pointer.Capture(null);
                if (HoveredWindow is { Handle: not 0 } window)
                    owner.PickWindow(window, pointer);
                return;
            }
            if (drag is null)
                return;
            drag.Move(ToDesktop(e.GetPosition(this)));
            var selection = drag.Area;
            drag = null;
            e.Pointer.Capture(null);
            if (selection is { Width: > 0, Height: > 0 })
                owner.Finish(selection);
            else
                InvalidateVisual();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            drag = null;
            InvalidateVisual();
        }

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
    }
}
