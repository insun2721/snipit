using Avalonia;

namespace SnipIt.Desktop;

internal readonly record struct ScreenArea(PixelRect WorkingArea, double Scaling);

// Position is null when the window should be centered on the primary screen.
internal readonly record struct WindowPlacementResult(Size Size, PixelPoint? Position);

internal static class WindowPlacement
{
    private const int TitleStripHeight = 40;
    private const int MinVisibleWidth = 96;
    private const int MinVisibleHeight = 24;
    // Windows reports about (-32000, -32000) for a minimized window.
    private const int MinimizedCoordinate = -30000;

    internal static bool IsPersistable(PixelPoint position) =>
        position.X > MinimizedCoordinate && position.Y > MinimizedCoordinate;

    // Returns null when there is no usable saved size, so the XAML defaults apply.
    internal static WindowPlacementResult? Resolve(IReadOnlyList<ScreenArea> screens, ScreenArea? primary,
        int? x, int? y, double? width, double? height, Size minimum)
    {
        if (width is not { } savedWidth || height is not { } savedHeight ||
            !double.IsFinite(savedWidth) || !double.IsFinite(savedHeight) || savedWidth < 1 || savedHeight < 1)
            return null;

        var size = new Size(Math.Max(minimum.Width, savedWidth), Math.Max(minimum.Height, savedHeight));
        if (x is { } left && y is { } top && FindVisibleScreen(screens, new PixelPoint(left, top), size.Width) is { } screen)
            return new WindowPlacementResult(FitToScreen(size, screen, minimum), new PixelPoint(left, top));
        return new WindowPlacementResult(primary is { } main ? FitToScreen(size, main, minimum) : size, null);
    }

    // The title strip must be reachable on some screen so the window can always be dragged back.
    internal static ScreenArea? FindVisibleScreen(IReadOnlyList<ScreenArea> screens, PixelPoint position, double width)
    {
        foreach (var screen in screens)
        {
            var scale = screen.Scaling;
            var strip = new PixelRect(position.X, position.Y, (int)(width * scale), (int)(TitleStripHeight * scale));
            var visible = strip.Intersect(screen.WorkingArea);
            if (visible.Width >= MinVisibleWidth * scale && visible.Height >= MinVisibleHeight * scale)
                return screen;
        }
        return null;
    }

    internal static Size FitToScreen(Size size, ScreenArea screen, Size minimum) => new(
        Math.Max(minimum.Width, Math.Min(size.Width, screen.WorkingArea.Width / screen.Scaling)),
        Math.Max(minimum.Height, Math.Min(size.Height, screen.WorkingArea.Height / screen.Scaling)));
}
