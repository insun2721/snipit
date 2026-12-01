using Avalonia;
using Avalonia.Input;

namespace SnipIt.Desktop;

// A top-level window found under the region overlay: its visible frame (without the shadow) in desktop pixels.
internal readonly record struct DetectedWindow(nint Handle, PixelRect Bounds, string Title, int ProcessId);

internal enum OverlayHandle { None, Inside, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left }

// Pure geometry of the region overlay (pixel math, key steps, label placement, window hit tests) so it can be tested
// without a screen. Pixel rectangles are in desktop pixels; view rectangles are in device-independent units.
internal static class OverlayGeometry
{
    internal const int SmallStep = 1;
    internal const int LargeStep = 10;
    internal const int MinWindowSize = 32;

    internal static string SizeText(PixelRect area) => $"{area.Width} × {area.Height}";

    internal static string CoordinateText(PixelPoint point) => $"{point.X}, {point.Y}";

    internal static string Hex(byte red, byte green, byte blue) => $"#{red:X2}{green:X2}{blue:X2}";

    // The label sits above the target, outside it; when there is no room above it goes inside at the top.
    // It is always kept inside the bounds (the screen the pointer is on).
    internal static Point LabelOrigin(Rect target, Size label, Rect bounds, double gap = 6)
    {
        var x = Math.Clamp(target.X, bounds.X, Math.Max(bounds.X, bounds.Right - label.Width));
        var y = target.Y - label.Height - gap;
        if (y < bounds.Y)
            y = target.Y + gap;
        y = Math.Clamp(y, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - label.Height));
        return new Point(x, y);
    }

    internal static PixelPoint ClampToDesktop(PixelPoint point, PixelRect desktop) =>
        new(Math.Clamp(point.X, desktop.X, desktop.Right), Math.Clamp(point.Y, desktop.Y, desktop.Bottom));

    // The same point as a pixel that exists: the far edge belongs to no pixel, so the last column and row stand in.
    // Selection corners may sit on the far edge (ClampToDesktop); coordinates shown and colors read may not.
    internal static PixelPoint ClampToPixel(PixelPoint point, PixelRect desktop) =>
        new(Math.Clamp(point.X, desktop.X, Math.Max(desktop.X, desktop.Right - 1)),
            Math.Clamp(point.Y, desktop.Y, Math.Max(desktop.Y, desktop.Bottom - 1)));

    internal static bool IsArrow(Key key) => key is Key.Left or Key.Right or Key.Up or Key.Down;

    private static (int X, int Y) Direction(Key key) => key switch
    {
        Key.Left => (-1, 0),
        Key.Right => (1, 0),
        Key.Up => (0, -1),
        Key.Down => (0, 1),
        _ => (0, 0)
    };

    private static int Step(bool shift) => shift ? LargeStep : SmallStep;

    // Arrow keys move the pointer by one pixel, Shift by ten, never off the desktop.
    internal static PixelPoint MovePointer(PixelPoint point, Key key, bool shift, PixelRect desktop)
    {
        var (dx, dy) = Direction(key);
        var step = Step(shift);
        return ClampToDesktop(new PixelPoint(point.X + dx * step, point.Y + dy * step), desktop);
    }

    // A rectangle moved by an offset keeps its size and stays inside the bounds.
    internal static PixelRect MoveRect(PixelRect area, int dx, int dy, PixelRect bounds)
    {
        var x = Math.Clamp(area.X + dx, bounds.X, Math.Max(bounds.X, bounds.Right - area.Width));
        var y = Math.Clamp(area.Y + dy, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - area.Height));
        return new PixelRect(x, y, area.Width, area.Height);
    }

    internal static PixelRect MoveRect(PixelRect area, Key key, bool shift, PixelRect bounds)
    {
        var (dx, dy) = Direction(key);
        var step = Step(shift);
        return MoveRect(area, dx * step, dy * step, bounds);
    }

    // Ctrl moves the right and bottom edges (Right/Down grow, Left/Up shrink); Alt moves the left and top edges
    // (Left/Up grow, Right/Down shrink). The size never drops below one pixel and the area stays inside the bounds.
    internal static PixelRect ResizeRect(PixelRect area, Key key, bool shift, bool topLeftEdges, PixelRect bounds)
    {
        var (dx, dy) = Direction(key);
        var step = Step(shift);
        int left = area.X, top = area.Y, right = area.Right, bottom = area.Bottom;
        if (topLeftEdges)
        {
            left = Math.Clamp(left + dx * step, bounds.X, right - 1);
            top = Math.Clamp(top + dy * step, bounds.Y, bottom - 1);
        }
        else
        {
            right = Math.Clamp(right + dx * step, left + 1, bounds.Right);
            bottom = Math.Clamp(bottom + dy * step, top + 1, bounds.Bottom);
        }
        return new PixelRect(left, top, right - left, bottom - top);
    }

    internal static PixelRect Region(PixelPoint first, PixelPoint last) =>
        new(Math.Min(first.X, last.X), Math.Min(first.Y, last.Y), Math.Abs(first.X - last.X), Math.Abs(first.Y - last.Y));

    // Which handle (or the inside) of an adjustable selection the point grabs; corners win over edges.
    internal static OverlayHandle HitHandle(PixelRect area, PixelPoint point, int slop)
    {
        var leftDistance = Math.Abs(point.X - area.X);
        var rightDistance = Math.Abs(point.X - area.Right);
        var topDistance = Math.Abs(point.Y - area.Y);
        var bottomDistance = Math.Abs(point.Y - area.Bottom);
        var nearLeft = leftDistance <= slop && leftDistance <= rightDistance;
        var nearRight = rightDistance <= slop && !nearLeft;
        var nearTop = topDistance <= slop && topDistance <= bottomDistance;
        var nearBottom = bottomDistance <= slop && !nearTop;
        var alongX = point.X >= area.X - slop && point.X <= area.Right + slop;
        var alongY = point.Y >= area.Y - slop && point.Y <= area.Bottom + slop;

        if (nearLeft && nearTop) return OverlayHandle.TopLeft;
        if (nearRight && nearTop) return OverlayHandle.TopRight;
        if (nearLeft && nearBottom) return OverlayHandle.BottomLeft;
        if (nearRight && nearBottom) return OverlayHandle.BottomRight;
        if (nearTop && alongX) return OverlayHandle.Top;
        if (nearBottom && alongX) return OverlayHandle.Bottom;
        if (nearLeft && alongY) return OverlayHandle.Left;
        if (nearRight && alongY) return OverlayHandle.Right;
        return point.X >= area.X && point.X <= area.Right && point.Y >= area.Y && point.Y <= area.Bottom
            ? OverlayHandle.Inside : OverlayHandle.None;
    }

    // The area after dragging a handle to the pointer. Dragging an edge past the opposite one flips the area.
    internal static PixelRect ResizeByHandle(PixelRect original, OverlayHandle handle, PixelPoint pointer, PixelRect bounds)
    {
        var point = ClampToDesktop(pointer, bounds);
        int left = original.X, top = original.Y, right = original.Right, bottom = original.Bottom;
        if (handle is OverlayHandle.TopLeft or OverlayHandle.Left or OverlayHandle.BottomLeft)
            left = point.X;
        if (handle is OverlayHandle.TopRight or OverlayHandle.Right or OverlayHandle.BottomRight)
            right = point.X;
        if (handle is OverlayHandle.TopLeft or OverlayHandle.Top or OverlayHandle.TopRight)
            top = point.Y;
        if (handle is OverlayHandle.BottomLeft or OverlayHandle.Bottom or OverlayHandle.BottomRight)
            bottom = point.Y;
        var area = Region(new PixelPoint(left, top), new PixelPoint(right, bottom));
        var width = Math.Max(1, area.Width);
        var height = Math.Max(1, area.Height);
        return new PixelRect(Math.Min(area.X, Math.Max(bounds.X, bounds.Right - width)),
            Math.Min(area.Y, Math.Max(bounds.Y, bounds.Bottom - height)), width, height);
    }

    // The topmost window under the point (the list is in z-order, top first). Windows of the excluded process
    // (SnipIt itself, except the handles in keepHandles such as pins) and windows below the minimum size are ignored,
    // so whatever lies under them is found instead.
    internal static DetectedWindow? WindowAt(IReadOnlyList<DetectedWindow> windows, PixelPoint point, int excludedProcessId,
        int minimumSize = MinWindowSize, IReadOnlyCollection<nint>? keepHandles = null)
    {
        foreach (var window in windows)
        {
            var bounds = window.Bounds;
            var excluded = window.ProcessId == excludedProcessId && keepHandles?.Contains(window.Handle) != true;
            if (excluded || bounds.Width < minimumSize || bounds.Height < minimumSize)
                continue;
            if (point.X >= bounds.X && point.X < bounds.Right && point.Y >= bounds.Y && point.Y < bounds.Bottom)
                return window;
        }
        return null;
    }

    // What a click on a window selects: its frame cut to the captured desktop; null when nothing of it is on the desktop.
    internal static PixelRect? SelectionFromWindow(PixelRect windowBounds, PixelRect desktop)
    {
        var visible = windowBounds.Intersect(desktop);
        return visible.Width >= 1 && visible.Height >= 1 ? visible : null;
    }

    // View (device-independent) position to desktop pixel. Rounding, not truncating, keeps fractional scales
    // such as 125 % exact: 3 px at 125 % is 2.4 units, and 2.4 * 1.25 can come out as 2.9999999999999996.
    internal static PixelPoint ToPixel(Point view, PixelPoint viewOrigin, double scale) =>
        new(viewOrigin.X + (int)Math.Round(view.X * scale, MidpointRounding.AwayFromZero),
            viewOrigin.Y + (int)Math.Round(view.Y * scale, MidpointRounding.AwayFromZero));

    internal static Rect ToView(PixelRect area, PixelPoint viewOrigin, double scale) =>
        new((area.X - viewOrigin.X) / scale, (area.Y - viewOrigin.Y) / scale, area.Width / scale, area.Height / scale);

    // Moves the edges of a view rectangle onto whole device pixels so lines and fills do not blur at fractional scales.
    internal static Rect SnapToDevice(Rect view, double scale)
    {
        var left = Math.Round(view.X * scale, MidpointRounding.AwayFromZero) / scale;
        var top = Math.Round(view.Y * scale, MidpointRounding.AwayFromZero) / scale;
        var right = Math.Round(view.Right * scale, MidpointRounding.AwayFromZero) / scale;
        var bottom = Math.Round(view.Bottom * scale, MidpointRounding.AwayFromZero) / scale;
        return new Rect(left, top, right - left, bottom - top);
    }

    // Top center of the work area, gap units below its top edge; never left of or above the area.
    internal static PixelPoint CountdownOrigin(ScreenArea screen, Size window, double gap)
    {
        var area = screen.WorkingArea;
        var x = area.X + (int)Math.Round((area.Width - window.Width * screen.Scaling) / 2);
        var y = area.Y + (int)Math.Round(gap * screen.Scaling);
        return new PixelPoint(Math.Max(area.X, x), Math.Max(area.Y, y));
    }
}
