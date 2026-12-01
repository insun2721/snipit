using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
internal sealed class WindowsCaptureOverlay : Window
{
    internal readonly record struct Selection(PixelRect? Bounds, bool OpenEditor = false);

    // Everything that touches the system is replaceable so the overlay can run headless in tests.
    internal sealed class Seams
    {
        // Writes text to the clipboard (the C key copies the HEX color).
        internal Func<string, Task>? CopyText { get; init; }
        // Moves the system cursor to follow the arrow keys.
        internal Action<PixelPoint>? MoveCursor { get; init; }
        internal PixelPoint? InitialPointer { get; init; }
        // Windows of SnipIt itself that may still be selected (pins); the others are never detected.
        internal IReadOnlyCollection<nint>? KeepWindows { get; init; }
    }

    private readonly TaskCompletionSource<Selection> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SelectionSurface surface;
    private readonly bool editOnEscape;

    internal SelectionSurface Surface => surface;

    private WindowsCaptureOverlay(DesktopSnapshot snapshot, Bitmap preview, bool editOnEscape, DesktopPreferences preferences,
        IReadOnlyList<DetectedWindow> windows, Seams seams)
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
        Content = surface = new SelectionSurface(this, snapshot.Bounds, preview, preferences, windows, seams);
        Closed += (_, _) => result.TrySetResult(default);
    }

    internal static WindowsCaptureOverlay Create(DesktopSnapshot snapshot, Bitmap preview, bool editOnEscape,
        DesktopPreferences preferences, IReadOnlyList<DetectedWindow> windows, Seams seams) =>
        new(snapshot, preview, editOnEscape, preferences, windows, seams);

    internal Task<Selection> Result => result.Task;

    internal static async Task<Selection> SelectAsync(DesktopSnapshot snapshot, bool editOnEscape,
        CancellationToken cancellationToken, DesktopPreferences preferences, IReadOnlyCollection<nint>? pinHandles = null)
    {
        var windowsTask = Task.Run(WindowsCapture.EnumerateWindows);
        using var stream = new MemoryStream(snapshot.Png);
        using var preview = new Bitmap(stream);
        var seams = new Seams { MoveCursor = WindowsCapture.MoveCursor, InitialPointer = CursorLocator.Current(), KeepWindows = pinHandles };
        var overlay = Create(snapshot, preview, editOnEscape, preferences, await windowsTask, seams);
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
        if (!e.Handled && surface.HandleKey(e.Key, e.KeyModifiers))
            e.Handled = true;
    }

    internal void Finish(PixelRect? selection, bool openEditor = false)
    {
        if (result.TrySetResult(new Selection(selection, openEditor)))
            Close();
    }

    internal sealed class SelectionSurface : Control
    {
        private static readonly IBrush Guide = new SolidColorBrush(Color.FromArgb(108, 96, 96, 96));
        private static readonly IBrush Marker = new SolidColorBrush(Color.FromRgb(254, 43, 55));
        private static readonly IBrush HintBackground = new SolidColorBrush(Color.FromArgb(214, 25, 31, 40));
        private static readonly IBrush HandleFill = new SolidColorBrush(Color.FromRgb(255, 255, 255));
        private static readonly Pen SelectionBorder = new(Brushes.White, 1);
        private static readonly Pen HoverOutline = new(new SolidColorBrush(Color.FromRgb(91, 155, 255)), 3);
        private static readonly Pen HandleOutline = new(new SolidColorBrush(Color.FromRgb(27, 100, 218)), 1);
        private static readonly Pen LoupeBorder = new(Brushes.White, 2);
        private static readonly Dictionary<StandardCursorType, Cursor> Cursors = [];
        private const double CaptionHeight = 42;
        private const double HandleSize = 8;
        private readonly WindowsCaptureOverlay owner;
        private readonly Bitmap preview;
        private readonly OverlaySelection selection;
        private readonly Func<string, Task> copyText;
        private readonly Action<PixelPoint>? moveCursor;
        private readonly string idleHint;
        private readonly string adjustHint;
        private readonly IBrush shade;
        private readonly int magnifierPosition;
        // Positions the arrow keys put the system cursor on; the moves it raises in return are not the mouse.
        private readonly List<PixelPoint> placedByKeys = [];
        private string? notice;
        private IDisposable? noticeTimer;
        private StandardCursorType cursorType = StandardCursorType.None;

        internal PixelRect Desktop { get; }
        internal OverlaySelection State => selection;
        internal string? Notice => notice;
        internal bool AdjustBeforeConfirm { get; }

        internal SelectionSurface(WindowsCaptureOverlay owner, PixelRect desktop, Bitmap preview, DesktopPreferences preferences,
            IReadOnlyList<DetectedWindow> windows, Seams seams)
        {
            this.owner = owner;
            this.preview = preview;
            Desktop = desktop;
            AdjustBeforeConfirm = preferences.AdjustBeforeConfirm;
            copyText = seams.CopyText ?? CopyToClipboard;
            moveCursor = seams.MoveCursor;
            shade = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(preferences.OverlayShade, 0, 100) * 255 / 100), 0, 0, 0));
            magnifierPosition = preferences.MagnifierPosition;
            idleHint = UiLanguage.Get(owner.editOnEscape
                ? "Drag or click a window · Space selects · Arrows move · C copies color · Esc opens editor"
                : "Drag or click a window · Space selects · Arrows move · C copies color · Esc cancels");
            adjustHint = UiLanguage.Get(owner.editOnEscape
                ? "Drag a handle to adjust · Enter or double-click confirms · Esc opens editor"
                : "Drag a handle to adjust · Enter or double-click confirms · Esc cancels");

            selection = new OverlaySelection(desktop, AdjustBeforeConfirm, point => OverlayGeometry.WindowAt(windows, point, Environment.ProcessId, keepHandles: seams.KeepWindows));
            selection.Confirmed += area => owner.Finish(area);
            selection.Cancelled += () => owner.Finish(owner.editOnEscape ? Desktop : null, openEditor: owner.editOnEscape);
            if (seams.InitialPointer is { } initial)
                selection.Move(initial);

            Focusable = true;
            Cursor = CursorOf(StandardCursorType.None);
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        }

        // Flushed so the text stays on the clipboard after the overlay (its owner) closes.
        private async Task CopyToClipboard(string text)
        {
            if (owner.Clipboard is not { } clipboard)
                return;
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync();
        }

        private static Cursor CursorOf(StandardCursorType type)
        {
            if (!Cursors.TryGetValue(type, out var cursor))
                Cursors[type] = cursor = new Cursor(type);
            return cursor;
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            noticeTimer?.Dispose();
            noticeTimer = null;
        }

        private bool SystemCursor => cursorType != StandardCursorType.None;

        public override void Render(DrawingContext context)
        {
            var canvas = new Rect(Bounds.Size);
            var scale = owner.RenderScaling;
            context.DrawImage(preview, ToView(Desktop));
            context.FillRectangle(shade, canvas);

            var pointer = selection.Pointer;
            var monitor = pointer is { } location ? owner.Screens.ScreenFromPoint(location) : owner.Screens.Primary;
            // Limited to the captured desktop: a screen the overlay does not cover must not pull the hint off the visible part.
            var monitorArea = monitor is { } screen && Desktop.Intersect(screen.Bounds) is { Width: > 0, Height: > 0 } shared ? shared : Desktop;
            var monitorView = ToView(monitorArea);
            if (selection.Phase != OverlayPhase.Selecting)
                DrawHint(context, selection.Phase == OverlayPhase.Adjusting ? adjustHint : idleHint, monitorView);

            if (selection.Phase == OverlayPhase.Idle && selection.Hover is { } window && selection.HoverArea is { } hover)
            {
                var rect = OverlayGeometry.SnapToDevice(ToView(hover), scale);
                context.DrawImage(preview, ToSource(hover), rect);
                context.DrawRectangle(null, HoverOutline, rect);
                DrawLabel(context, $"{window.Title}  ·  {OverlayGeometry.SizeText(hover)}", rect, monitorView);
            }

            if (selection.Current is { Width: > 0, Height: > 0 } area)
            {
                var rect = OverlayGeometry.SnapToDevice(ToView(area), scale);
                context.DrawImage(preview, ToSource(area), rect);
                context.DrawRectangle(null, SelectionBorder, rect);
                DrawLabel(context, OverlayGeometry.SizeText(area), rect, monitorView);
                if (selection.Phase == OverlayPhase.Adjusting)
                    DrawHandles(context, rect);
            }

            if (pointer is not { } current)
                return;
            if (!SystemCursor)
                context.FillRectangle(Marker, ToView(new PixelRect(current.X - 1, current.Y - 1, 2, 2)));
            DrawMagnifier(context, current);
        }

        private void DrawHint(DrawingContext context, string text, Rect monitorView)
        {
            var hint = Text(text, 14);
            var label = new Rect(monitorView.X + (monitorView.Width - hint.Width) / 2 - 12, monitorView.Y + 12, hint.Width + 24, hint.Height + 12);
            context.DrawRectangle(HintBackground, null, label, 8, 8);
            context.DrawText(hint, new Point(label.X + 12, label.Y + 6));
        }

        // A dark pill above the target (inside it at the top when there is no room above).
        private void DrawLabel(DrawingContext context, string text, Rect target, Rect monitorView)
        {
            var label = Text(text, 12, Math.Max(80, Math.Min(480, monitorView.Width - 24)));
            var size = new Size(label.Width + 16, label.Height + 8);
            var origin = OverlayGeometry.LabelOrigin(target, size, monitorView);
            context.DrawRectangle(HintBackground, null, new Rect(origin, size), 6, 6);
            context.DrawText(label, new Point(origin.X + 8, origin.Y + 4));
        }

        private static FormattedText Text(string text, double size, double maxWidth = double.PositiveInfinity) =>
            new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, size, Brushes.White)
            {
                MaxTextWidth = maxWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
            };

        private static void DrawHandles(DrawingContext context, Rect rect)
        {
            var xs = new[] { rect.X, rect.X + rect.Width / 2, rect.Right };
            var ys = new[] { rect.Y, rect.Y + rect.Height / 2, rect.Bottom };
            for (var row = 0; row < 3; row++)
                for (var column = 0; column < 3; column++)
                    if (row != 1 || column != 1)
                        context.DrawRectangle(HandleFill, HandleOutline,
                            new Rect(xs[column] - HandleSize / 2, ys[row] - HandleSize / 2, HandleSize, HandleSize));
        }

        private void DrawMagnifier(DrawingContext context, PixelPoint current)
        {
            const int sampleSize = 15;
            const int radius = sampleSize / 2;
            const double zoom = 7;
            const double side = sampleSize * zoom;
            const double total = side + CaptionHeight;
            var pixelPoint = OverlayGeometry.ClampToPixel(current, Desktop);
            var sample = new PixelRect(pixelPoint.X - radius, pixelPoint.Y - radius, sampleSize, sampleSize);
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
                1 or 2 or 3 => point.Y - total - gap,
                4 or 8 => point.Y - total / 2,
                5 or 6 or 7 => point.Y + gap,
                _ => point.Y + total + gap <= screen.Bottom ? point.Y + gap : point.Y - total - gap
            };
            x = Math.Clamp(x, screen.X, Math.Max(screen.X, screen.Right - side));
            y = Math.Clamp(y, screen.Y, Math.Max(screen.Y, screen.Bottom - total));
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

            var caption = new Rect(x, y + side, side, CaptionHeight);
            context.DrawRectangle(HintBackground, null, caption, 0, 0);
            var coordinates = Text(OverlayGeometry.CoordinateText(pixelPoint), 12);
            context.DrawText(coordinates, new Point(caption.X + 8, caption.Y + 4));
            var pixel = ReadPixel(pixelPoint);
            var line = caption.Y + 22;
            if (notice is not null)
                context.DrawText(Text(notice, 12, side - 16), new Point(caption.X + 8, line));
            else if (pixel is { } color)
            {
                context.FillRectangle(new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue)), new Rect(caption.X + 8, line + 2, 12, 12));
                context.DrawRectangle(null, SelectionBorder, new Rect(caption.X + 8, line + 2, 12, 12));
                context.DrawText(Text(OverlayGeometry.Hex(color.Red, color.Green, color.Blue), 12), new Point(caption.X + 26, line));
            }
        }

        // The point the loupe shows: the pointer as an existing pixel (the last column and row on the far edge).
        internal int PendingKeyEchoes => placedByKeys.Count;
        internal PixelPoint? PixelUnderPointer => selection.Pointer is { } pointer ? OverlayGeometry.ClampToPixel(pointer, Desktop) : null;

        // The pixel of the snapshot under the point (the last column and row when the point is on the far edge).
        internal (byte Red, byte Green, byte Blue)? ReadPixel(PixelPoint point)
        {
            point = OverlayGeometry.ClampToPixel(point, Desktop);
            var x = Math.Clamp(point.X - Desktop.X, 0, preview.PixelSize.Width - 1);
            var y = Math.Clamp(point.Y - Desktop.Y, 0, preview.PixelSize.Height - 1);
            var bytes = new byte[4];
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                preview.CopyPixels(new PixelRect(x, y, 1, 1), handle.AddrOfPinnedObject(), bytes.Length, bytes.Length);
            }
            catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
            finally
            {
                handle.Free();
            }
            return preview.Format == PixelFormat.Rgba8888 ? (bytes[0], bytes[1], bytes[2]) : (bytes[2], bytes[1], bytes[0]);
        }

        // The key a user pressed: C copies the color under the pointer, everything else goes to the selection.
        internal bool HandleKey(Key key, KeyModifiers modifiers)
        {
            if (key == Key.C && modifiers == KeyModifiers.None)
            {
                CopyColor();
                return true;
            }
            var before = selection.Pointer;
            var handled = selection.HandleKey(key, modifiers);
            if (!handled)
                return false;
            if (OverlayGeometry.IsArrow(key) && selection.Pointer is { } after && after != before)
            {
                moveCursor?.Invoke(after);
                if (moveCursor is not null)
                {
                    if (placedByKeys.Count >= 16)
                        placedByKeys.RemoveAt(0);
                    placedByKeys.Add(after);
                }
            }
            UpdateCursor();
            InvalidateVisual();
            return true;
        }

        private async void CopyColor()
        {
            if (PixelUnderPointer is not { } point || ReadPixel(point) is not { } color)
                return;
            var hex = OverlayGeometry.Hex(color.Red, color.Green, color.Blue);
            try
            {
                await copyText(hex);
                ShowNotice(string.Format(UiLanguage.Get("Copied {0}"), hex));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                ErrorLog.Write("copy color", exception);
                ShowNotice(UiLanguage.Get("Could not copy the color."));
            }
        }

        private void ShowNotice(string text)
        {
            noticeTimer?.Dispose();
            notice = text;
            noticeTimer = UiTimer.Schedule(TimeSpan.FromMilliseconds(1600), () =>
            {
                notice = null;
                noticeTimer = null;
                InvalidateVisual();
            });
            InvalidateVisual();
        }

        // While adjusting, the system cursor shows what a drag would do; otherwise the overlay draws its own cross.
        private void UpdateCursor()
        {
            var type = StandardCursorType.None;
            if (selection.Phase == OverlayPhase.Adjusting && selection.Pointer is { } point)
                type = selection.HandleAt(point) switch
                {
                    OverlayHandle.TopLeft => StandardCursorType.TopLeftCorner,
                    OverlayHandle.BottomRight => StandardCursorType.BottomRightCorner,
                    OverlayHandle.TopRight => StandardCursorType.TopRightCorner,
                    OverlayHandle.BottomLeft => StandardCursorType.BottomLeftCorner,
                    OverlayHandle.Top or OverlayHandle.Bottom => StandardCursorType.SizeNorthSouth,
                    OverlayHandle.Left or OverlayHandle.Right => StandardCursorType.SizeWestEast,
                    OverlayHandle.Inside => StandardCursorType.SizeAll,
                    _ => StandardCursorType.Cross
                };
            if (type == cursorType)
                return;
            cursorType = type;
            Cursor = CursorOf(type);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            if (point.Properties.IsRightButtonPressed)
                owner.Finish(null);
            else if (point.Properties.IsLeftButtonPressed)
            {
                placedByKeys.Clear();
                selection.HandleSlop = Math.Max(1, (int)Math.Round(HandleSize * owner.RenderScaling));
                selection.Press(ToDesktop(point.Position), e.ClickCount);
                if (selection.Dragging)
                    e.Pointer.Capture(this);
                UpdateCursor();
                InvalidateVisual();
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var point = ToDesktop(e.GetPosition(this));
            // Moving the system cursor after an arrow key raises a move to (nearly) where the key put the pointer. Each such
            // move is swallowed once; anything else is the mouse, and the waiting entries are dropped.
            var echo = placedByKeys.FindIndex(placed => Math.Abs(point.X - placed.X) <= 1 && Math.Abs(point.Y - placed.Y) <= 1);
            if (echo >= 0)
            {
                placedByKeys.RemoveRange(0, echo + 1);
                return;
            }
            placedByKeys.Clear();
            selection.Move(point);
            UpdateCursor();
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (e.InitialPressMouseButton != MouseButton.Left)
                return;
            var dragging = selection.Dragging;
            selection.Release(ToDesktop(e.GetPosition(this)));
            if (dragging)
                e.Pointer.Capture(null);
            UpdateCursor();
            InvalidateVisual();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            selection.AbortDrag();
            InvalidateVisual();
        }

        private PixelPoint ViewOrigin => this.PointToScreen(default);

        private PixelPoint ToDesktop(Point point) =>
            OverlayGeometry.ClampToDesktop(OverlayGeometry.ToPixel(point, ViewOrigin, owner.RenderScaling), Desktop);

        private Rect ToView(PixelRect rect) => OverlayGeometry.ToView(rect, ViewOrigin, owner.RenderScaling);

        private Rect ToSource(PixelRect rect) => new(rect.X - Desktop.X, rect.Y - Desktop.Y, rect.Width, rect.Height);
    }
}
