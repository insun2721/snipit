using Avalonia;

namespace SnipIt.Desktop;

// Where the quick card and pinned windows go. Pure functions of screen geometry so they can be tested.
internal static class OverlayPlacement
{
    // The screen under the point, else the nearest one, else the primary (or first) screen.
    internal static ScreenArea? PickScreen(IReadOnlyList<ScreenArea> screens, PixelPoint? point, ScreenArea? primary)
    {
        if (screens.Count == 0)
            return primary;
        if (point is not { } target)
            return primary ?? screens[0];
        var best = screens[0];
        var bestDistance = long.MaxValue;
        foreach (var screen in screens)
        {
            var area = screen.WorkingArea;
            var dx = Math.Max(Math.Max(area.X - target.X, target.X - (area.Right - 1)), 0);
            var dy = Math.Max(Math.Max(area.Y - target.Y, target.Y - (area.Bottom - 1)), 0);
            var distance = (long)dx * dx + (long)dy * dy;
            if (distance < bestDistance)
            {
                best = screen;
                bestDistance = distance;
            }
        }
        return best;
    }

    // Bottom right of the work area, edgeGap DIPs in from both edges; never above or left of the area.
    internal static PixelPoint CardTopLeft(ScreenArea screen, Size windowSize, double edgeGap)
    {
        var area = screen.WorkingArea;
        var x = area.Right - (int)Math.Round((windowSize.Width + edgeGap) * screen.Scaling);
        var y = area.Bottom - (int)Math.Round((windowSize.Height + edgeGap) * screen.Scaling);
        return new PixelPoint(Math.Max(area.X, x), Math.Max(area.Y, y));
    }

    // Keeps a whole window of the given pixel size inside the work area; one that is too large sticks to the top left.
    internal static PixelPoint ClampInside(ScreenArea screen, PixelPoint topLeft, PixelSize size)
    {
        var area = screen.WorkingArea;
        var x = Math.Min(topLeft.X, area.Right - size.Width);
        var y = Math.Min(topLeft.Y, area.Bottom - size.Height);
        return new PixelPoint(Math.Max(area.X, x), Math.Max(area.Y, y));
    }

    // First placement of a pin: at the original capture position when known, else centered on the cursor.
    internal static PixelPoint PinTopLeft(IReadOnlyList<ScreenArea> screens, ScreenArea? primary, PixelPoint? imageOrigin,
        PixelPoint? cursor, PixelSize windowSize, int marginPixels)
    {
        PixelPoint? preferred = imageOrigin is { } origin
            ? new PixelPoint(origin.X - marginPixels, origin.Y - marginPixels)
            : cursor is { } pointer
                ? new PixelPoint(pointer.X - windowSize.Width / 2, pointer.Y - windowSize.Height / 2)
                : null;
        if (PickScreen(screens, imageOrigin ?? cursor, primary) is not { } screen)
            return preferred ?? new PixelPoint(0, 0);
        var start = preferred ?? new PixelPoint(
            screen.WorkingArea.X + (screen.WorkingArea.Width - windowSize.Width) / 2,
            screen.WorkingArea.Y + (screen.WorkingArea.Height - windowSize.Height) / 2);
        return ClampInside(screen, start, windowSize);
    }

    // After a drag or zoom at least a corner of the window must stay on some screen, so it can always be grabbed.
    internal static PixelPoint KeepReachable(IReadOnlyList<ScreenArea> screens, PixelPoint topLeft, PixelSize size, int minimum)
    {
        if (screens.Count == 0)
            return topLeft;
        var keepWidth = Math.Min(minimum, size.Width);
        var keepHeight = Math.Min(minimum, size.Height);
        var window = new PixelRect(topLeft, size);
        foreach (var screen in screens)
        {
            var visible = window.Intersect(screen.WorkingArea);
            if (visible.Width >= keepWidth && visible.Height >= keepHeight)
                return topLeft;
        }
        var area = PickScreen(screens, new PixelPoint(topLeft.X + size.Width / 2, topLeft.Y + size.Height / 2), null)!.Value.WorkingArea;
        return new PixelPoint(
            Math.Clamp(topLeft.X, area.X + keepWidth - size.Width, area.Right - keepWidth),
            Math.Clamp(topLeft.Y, area.Y + keepHeight - size.Height, area.Bottom - keepHeight));
    }
}

internal static class PinZoom
{
    internal const double Min = 0.1;
    internal const double Max = 4.0;

    internal static double Clamp(double zoom) => double.IsFinite(zoom) ? Math.Clamp(zoom, Min, Max) : 1;

    // One wheel notch is 10 %.
    internal static double Step(double zoom, double notches) => Clamp(zoom * Math.Pow(1.1, notches));

    // 100 % unless the image would not fit on the screen; then the largest zoom that fits within 90 % of the work area.
    internal static double Initial(PixelSize image, PixelRect workArea, int marginPixels)
    {
        if (image.Width <= 0 || image.Height <= 0)
            return 1;
        var fitWidth = 0.9 * (workArea.Width - 2 * marginPixels) / image.Width;
        var fitHeight = 0.9 * (workArea.Height - 2 * marginPixels) / image.Height;
        return Clamp(Math.Min(1, Math.Min(fitWidth, fitHeight)));
    }

    // The image point under the pointer stays under the pointer when the zoom changes.
    internal static PixelPoint ZoomedOrigin(PixelPoint imageOrigin, PixelPoint pointer, double oldZoom, double newZoom)
    {
        var ratio = newZoom / oldZoom;
        return new PixelPoint(
            (int)Math.Round(pointer.X - (pointer.X - imageOrigin.X) * ratio),
            (int)Math.Round(pointer.Y - (pointer.Y - imageOrigin.Y) * ratio));
    }
}
