using System;
using System.Drawing;
namespace SnipIt.Utils;
internal static class SquareDrag
{
    // The longer side of the drag sets both sides, up to the edge of the image.
    internal static PointF End(PointF start, PointF end, RectangleF image)
    {
        var left = end.X < start.X;
        var up = end.Y < start.Y;
        var side = Math.Max(Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));
        side = Math.Min(side, left ? start.X - image.Left : image.Right - start.X);
        side = Math.Min(side, up ? start.Y - image.Top : image.Bottom - start.Y);
        return new PointF(start.X + (left ? -side : side), start.Y + (up ? -side : side));
    }
}
