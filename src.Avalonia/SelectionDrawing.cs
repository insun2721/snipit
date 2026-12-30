using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SnipIt.Desktop;

// What the area selection draws over the still screen on Windows and macOS: the hint, the chosen part and the
// magnifier beside the pointer.
internal static class SelectionDrawing
{
    private static readonly IBrush Guide = new SolidColorBrush(Color.FromArgb(108, 96, 96, 96));
    private static readonly IBrush HintBackground = new SolidColorBrush(Color.FromArgb(214, 25, 31, 40));
    private static readonly Pen SelectionBorder = new(Brushes.White, 1);
    private static readonly Pen LoupeBorder = new(Brushes.White, 2);
    internal static readonly IBrush Marker = new SolidColorBrush(Color.FromRgb(254, 43, 55));

    internal const string AreaHint = "Drag to select · Space picks a window, or moves the area while dragging · Esc cancels";
    internal const string WindowHint = "Point at a window and click to capture it · Space goes back to the area · Esc cancels";

    internal static IBrush Shade(DesktopPreferences preferences) =>
        new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(preferences.OverlayShade, 0, 100) * 255 / 100), 0, 0, 0));

    internal static FormattedText HintText(string instruction) => new(UiLanguage.Get(instruction),
        CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.White);

    // The hint stands in the middle of the screen, this far below its top.
    internal static void Hint(DrawingContext context, FormattedText hint, Rect screen, double top)
    {
        var label = new Rect(screen.X + (screen.Width - hint.Width) / 2 - 12, screen.Y + top, hint.Width + 24, hint.Height + 12);
        context.DrawRectangle(HintBackground, null, label, 8, 8);
        context.DrawText(hint, new Point(label.X + 12, label.Y + 6));
    }

    // The chosen part shows the still screen without the shade. source is its place in the picture, in pixels.
    internal static void Selection(DrawingContext context, Bitmap still, PixelRect source, Rect target)
    {
        context.DrawImage(still, source.ToRect(1), target);
        context.DrawRectangle(null, SelectionBorder, target);
    }

    // The pixels around the pointer, enlarged. pixel is the pointer's place in the picture and point its place on
    // the control; the loupe keeps to the screen and to the side chosen in Settings.
    internal static void Magnifier(DrawingContext context, Bitmap still, PixelPoint pixel, Point point, Rect screen, int position)
    {
        const int sampleSize = 15;
        const int radius = sampleSize / 2;
        const double zoom = 7;
        const double side = sampleSize * zoom;
        const double gap = 18;
        var sample = new PixelRect(pixel.X - radius, pixel.Y - radius, sampleSize, sampleSize);
        var visibleSample = sample.Intersect(new PixelRect(still.PixelSize));
        var x = position switch
        {
            1 or 7 or 8 => point.X - side - gap,
            2 or 6 => point.X - side / 2,
            3 or 4 or 5 => point.X + gap,
            _ => point.X + side + gap <= screen.Right ? point.X + gap : point.X - side - gap
        };
        var y = position switch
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
        context.DrawImage(still, visibleSample.ToRect(1),
            new Rect(x + (visibleSample.X - sample.X) * zoom, y + (visibleSample.Y - sample.Y) * zoom,
                visibleSample.Width * zoom, visibleSample.Height * zoom));
        var center = radius * zoom;
        context.FillRectangle(Guide, new Rect(x + center, y, zoom, side));
        context.FillRectangle(Guide, new Rect(x, y + center, side, zoom));
        context.FillRectangle(Marker, new Rect(x + center, y + center, zoom, zoom));
        context.DrawRectangle(null, LoupeBorder, loupe);
    }
}
