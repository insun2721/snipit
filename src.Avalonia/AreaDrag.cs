using Avalonia;

namespace SnipIt.Desktop;

// An area dragged out from where the button went down to a corner that follows the pointer. While Space is held
// the pointer carries the whole area along instead, as far as the edges of the screen.
internal sealed class AreaDrag(PixelPoint start, PixelRect limits)
{
    private PixelPoint anchor = start;
    private PixelPoint pointer = start;
    // How far the corner is from the pointer: carrying the area against an edge leaves the pointer ahead of it.
    private PixelVector lead;
    private (PixelPoint Pointer, PixelPoint Anchor, PixelPoint Corner)? carried;

    internal PixelPoint Corner { get; private set; } = start;

    internal PixelRect Area => Between(anchor, Corner);

    internal void Move(PixelPoint to)
    {
        pointer = to;
        if (carried is { } from)
        {
            var area = Between(from.Anchor, from.Corner);
            var by = new PixelVector(Math.Clamp(to.X - from.Pointer.X, limits.X - area.X, limits.Right - area.Right),
                Math.Clamp(to.Y - from.Pointer.Y, limits.Y - area.Y, limits.Bottom - area.Bottom));
            anchor = from.Anchor + by;
            Corner = from.Corner + by;
        }
        else
        {
            Corner = new PixelPoint(Math.Clamp(to.X + lead.X, limits.X, limits.Right),
                Math.Clamp(to.Y + lead.Y, limits.Y, limits.Bottom));
        }
    }

    internal void Carry(bool held)
    {
        if (held == carried is not null)
            return;
        carried = held ? (pointer, anchor, Corner) : null;
        if (!held)
            lead = new PixelVector(Corner.X - pointer.X, Corner.Y - pointer.Y);
    }

    private static PixelRect Between(PixelPoint first, PixelPoint last) =>
        new(Math.Min(first.X, last.X), Math.Min(first.Y, last.Y), Math.Abs(first.X - last.X), Math.Abs(first.Y - last.Y));
}
