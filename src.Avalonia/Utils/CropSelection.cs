using System.Drawing;

namespace SnipIt.Utils;

[Flags]
internal enum CropEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8
}

internal sealed class CropSelection(Size imageSize)
{
    private Point? dragStart;
    private Rectangle originalBounds;

    internal static ReadOnlySpan<CropEdges> Handles =>
    [
        CropEdges.Left | CropEdges.Top, CropEdges.Right | CropEdges.Top,
        CropEdges.Left | CropEdges.Bottom, CropEdges.Right | CropEdges.Bottom,
        CropEdges.Left, CropEdges.Top, CropEdges.Right, CropEdges.Bottom
    ];

    internal const int OutsideRegionCount = 4;
    internal const byte OutsideShadeAlpha = 72;

    internal Rectangle Bounds { get; private set; } = new(Point.Empty, imageSize);
    internal bool IsDragging => dragStart.HasValue;
    internal CropEdges DraggedEdges { get; private set; }

    internal CropEdges HitTest(double x, double y, double scaleX, double scaleY, double toleranceX, double toleranceY)
    {
        var left = Bounds.Left * scaleX;
        var right = Bounds.Right * scaleX;
        var top = Bounds.Top * scaleY;
        var bottom = Bounds.Bottom * scaleY;
        if (x < left - toleranceX || x > right + toleranceX ||
            y < top - toleranceY || y > bottom + toleranceY)
            return CropEdges.None;

        var dxLeft = Math.Abs(x - left);
        var dxRight = Math.Abs(x - right);
        var dyTop = Math.Abs(y - top);
        var dyBottom = Math.Abs(y - bottom);
        var horizontal = Math.Min(dxLeft, dxRight) <= toleranceX
            ? (dxLeft <= dxRight ? CropEdges.Left : CropEdges.Right)
            : CropEdges.None;
        var vertical = Math.Min(dyTop, dyBottom) <= toleranceY
            ? (dyTop <= dyBottom ? CropEdges.Top : CropEdges.Bottom)
            : CropEdges.None;
        return horizontal | vertical;
    }

    internal (PointF Start, PointF Middle, PointF End) HandlePath(CropEdges edges, double scaleX, double scaleY,
        double unitsPerDipX, double unitsPerDipY)
    {
        var left = Bounds.Left * scaleX;
        var right = Bounds.Right * scaleX;
        var top = Bounds.Top * scaleY;
        var bottom = Bounds.Bottom * scaleY;
        var lengthX = Math.Min(14 * unitsPerDipX, (right - left) / 3);
        var lengthY = Math.Min(14 * unitsPerDipY, (bottom - top) / 3);

        // Keep the contrasting outline visible even when a handle is on the image boundary.
        var insetX = 2.5 * unitsPerDipX;
        var insetY = 2.5 * unitsPerDipY;
        var maxX = Math.Max(insetX, imageSize.Width * scaleX - insetX);
        var maxY = Math.Max(insetY, imageSize.Height * scaleY - insetY);
        PointF VisiblePoint(double x, double y) =>
            new((float)Math.Clamp(x, insetX, maxX), (float)Math.Clamp(y, insetY, maxY));

        var dx = edges.HasFlag(CropEdges.Left) ? 1 : edges.HasFlag(CropEdges.Right) ? -1 : 0;
        var dy = edges.HasFlag(CropEdges.Top) ? 1 : edges.HasFlag(CropEdges.Bottom) ? -1 : 0;
        var x = dx > 0 ? left : dx < 0 ? right : (left + right) / 2;
        var y = dy > 0 ? top : dy < 0 ? bottom : (top + bottom) / 2;
        var center = VisiblePoint(x, y);
        if (dx == 0) return (VisiblePoint(x - lengthX / 2, y), center, VisiblePoint(x + lengthX / 2, y));
        if (dy == 0) return (VisiblePoint(x, y - lengthY / 2), center, VisiblePoint(x, y + lengthY / 2));
        return (VisiblePoint(x + dx * lengthX, y), center, VisiblePoint(x, y + dy * lengthY));
    }

    internal void GetOutsideBounds(Span<Rectangle> regions)
    {
        var bounds = Bounds;
        regions[0] = new Rectangle(0, 0, imageSize.Width, bounds.Top);
        regions[1] = Rectangle.FromLTRB(0, bounds.Bottom, imageSize.Width, imageSize.Height);
        regions[2] = Rectangle.FromLTRB(0, bounds.Top, bounds.Left, bounds.Bottom);
        regions[3] = Rectangle.FromLTRB(bounds.Right, bounds.Top, imageSize.Width, bounds.Bottom);
    }

    internal void StartDrag(Point point, CropEdges edges)
    {
        dragStart = Clamp(point);
        originalBounds = Bounds;
        DraggedEdges = edges;
    }

    internal void Move(Point point)
    {
        if (dragStart is not { } start) return;
        point = Clamp(point);
        if (DraggedEdges == CropEdges.None)
        {
            Bounds = start.X == point.X || start.Y == point.Y
                ? originalBounds
                : Rectangle.FromLTRB(Math.Min(start.X, point.X), Math.Min(start.Y, point.Y),
                    Math.Max(start.X, point.X), Math.Max(start.Y, point.Y));
            return;
        }

        var left = originalBounds.Left;
        var top = originalBounds.Top;
        var right = originalBounds.Right;
        var bottom = originalBounds.Bottom;
        var dx = point.X - start.X;
        var dy = point.Y - start.Y;
        if (DraggedEdges.HasFlag(CropEdges.Left)) left = Math.Clamp(left + dx, 0, right - 1);
        if (DraggedEdges.HasFlag(CropEdges.Right)) right = Math.Clamp(right + dx, left + 1, imageSize.Width);
        if (DraggedEdges.HasFlag(CropEdges.Top)) top = Math.Clamp(top + dy, 0, bottom - 1);
        if (DraggedEdges.HasFlag(CropEdges.Bottom)) bottom = Math.Clamp(bottom + dy, top + 1, imageSize.Height);
        Bounds = Rectangle.FromLTRB(left, top, right, bottom);
    }

    internal void EndDrag()
    {
        dragStart = null;
        DraggedEdges = CropEdges.None;
    }

    private Point Clamp(Point point) => new(
        Math.Clamp(point.X, 0, imageSize.Width), Math.Clamp(point.Y, 0, imageSize.Height));
}
