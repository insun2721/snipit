using SkiaSharp;

namespace SnipIt.Desktop;

internal enum ScrollFrame { Unchanged, Appended, LostOverlap, Limit }

internal sealed class ScrollingImage : IDisposable
{
    private sealed record Samples(byte[] Pixels, bool[] Detailed, int Columns);
    private readonly List<SKBitmap> strips = [];
    private readonly int width;
    private readonly int height;
    private readonly int maximumHeight;
    private readonly int edge;
    private SKBitmap? lastEdge;
    private Samples previous;
    internal int Height { get; private set; }

    // edge: bottom rows of the view that a window's rounded corners cut into. They are joined from above that
    // band and only the final frame supplies it, so the corners show once at the end instead of at every seam.
    internal ScrollingImage(byte[] first, int edge = 0)
    {
        using var bitmap = Decode(first);
        width = bitmap.Width;
        height = bitmap.Height;
        if (width < 32 || height < 48)
            throw new InvalidOperationException("Select a scrolling area at least 32 × 48 pixels.");
        maximumHeight = Math.Max(height, Math.Min(24000, 36_000_000 / width));
        this.edge = Math.Clamp(edge, 0, height / 4);
        previous = ReadSamples(bitmap);
        AppendStrip(bitmap, height - this.edge);
        KeepEdge(bitmap, height - this.edge);
    }

    internal ScrollFrame Add(byte[] data)
    {
        using var frame = Decode(data);
        if (frame.Width != width || frame.Height != height)
            return ScrollFrame.LostOverlap;

        var next = ReadSamples(frame);
        if (previous.Pixels.AsSpan().SequenceEqual(next.Pixels) || Score(next, 0) < 1.2)
            return ScrollFrame.Unchanged;

        var lastOffset = height - Math.Max(24, height / 4);
        var scores = new double[lastOffset + 1];
        var best = 0;
        var bestScore = double.PositiveInfinity;
        for (var offset = 1; offset <= lastOffset; offset++)
        {
            scores[offset] = Score(next, offset);
            if (scores[offset] >= bestScore)
                continue;
            bestScore = scores[offset];
            best = offset;
        }
        if (best == 0 || bestScore > 5)
            return ScrollFrame.LostOverlap;
        for (var offset = 1; offset <= lastOffset; offset++)
        {
            if (Math.Abs(offset - best) > 2 && scores[offset] <= bestScore + 0.25)
                return ScrollFrame.LostOverlap;
        }

        var added = Math.Min(best, maximumHeight - Height);
        if (added > 0)
        {
            AppendStrip(frame, added, height - edge - best);
            KeepEdge(frame, height - edge - best + added);
        }
        previous = next;
        return Height >= maximumHeight ? ScrollFrame.Limit : ScrollFrame.Appended;
    }

    private double Score(Samples next, int offset)
    {
        var overlap = height - offset;
        var step = Math.Max(1, overlap / 48);
        var columns = next.Columns;
        var rows = 0;
        var matched = 0;
        double error = 0;
        for (var y = 3; y < overlap - 3; y += step)
        {
            var oldY = y + offset;
            if (!next.Detailed[y] && !previous.Detailed[oldY])
                continue;
            var delta = 0;
            for (var column = 0; column < columns; column++)
                delta += Math.Abs(previous.Pixels[oldY * columns + column] - next.Pixels[y * columns + column]);

            var average = (double)delta / columns;
            if (average <= 4)
                matched++;
            error += Math.Min(average, 18);
            rows++;
        }

        return rows < 6 || matched * 10 < rows * 7 ? double.PositiveInfinity : error / rows;
    }

    private static Samples ReadSamples(SKBitmap bitmap)
    {
        var columns = Math.Min(bitmap.Width, 80);
        var pixels = new byte[bitmap.Height * columns];
        var detailed = new bool[bitmap.Height];
        for (var y = 0; y < bitmap.Height; y++)
        {
            var low = 255;
            var high = 0;
            for (var column = 0; column < columns; column++)
            {
                var x = (2 * column + 1) * bitmap.Width / (2 * columns);
                var color = bitmap.GetPixel(x, y);
                var intensity = (color.Red * 54 + color.Green * 183 + color.Blue * 19) >> 8;
                pixels[y * columns + column] = (byte)intensity;
                low = Math.Min(low, intensity);
                high = Math.Max(high, intensity);
            }
            detailed[y] = high - low >= 12;
        }
        return new Samples(pixels, detailed, columns);
    }

    private void AppendStrip(SKBitmap source, int count, int top = 0)
    {
        var strip = new SKBitmap(width, count, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(strip))
            canvas.DrawBitmap(source, SKRect.Create(0, top, width, count), SKRect.Create(0, 0, width, count));
        strips.Add(strip);
        Height += count;
    }

    private void KeepEdge(SKBitmap source, int top)
    {
        if (edge == 0)
            return;
        Height -= lastEdge?.Height ?? 0;
        lastEdge?.Dispose();
        lastEdge = new SKBitmap(width, edge, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(lastEdge))
            canvas.DrawBitmap(source, SKRect.Create(0, top, width, edge), SKRect.Create(0, 0, width, edge));
        Height += edge;
    }

    internal byte[] Export()
    {
        using var bitmap = new SKBitmap(width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            var top = 0;
            foreach (var strip in lastEdge is null ? strips : strips.Append(lastEdge))
            {
                canvas.DrawBitmap(strip, 0, top);
                top += strip.Height;
            }
        }
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    // What a scroll moved between two frames, in their pixels. Parts of the view that stay put while it scrolls,
    // such as a fixed bar or menu beside a panel that scrolls, a page's fixed header or sidebar, or a floating
    // button, would otherwise be joined again at every seam. Still parts with something on them are left out; still
    // margins that are blank stay, so the capture keeps its width. Overlay is how many rows at the bottom of the
    // part are covered by something that floats there: they come only from the last frame, like a window's rounded
    // corners. Null when no large enough part moved, as when only a few values on the page changed.
    internal static Moving? MovingPart(byte[] before, byte[] after)
    {
        using var first = Decode(before);
        using var second = Decode(after);
        if (first.Width != second.Width || first.Height != second.Height)
            return null;
        int width = first.Width, height = first.Height;
        var a = first.Bytes;
        var b = second.Bytes;
        var stride = first.RowBytes;
        var changed = new bool[width * height];
        var columns = new int[width];
        var rows = new int[height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = y * stride + x * 4;
                if (Math.Abs(a[at] - b[at]) + Math.Abs(a[at + 1] - b[at + 1]) + Math.Abs(a[at + 2] - b[at + 2]) <= 24)
                    continue;
                changed[y * width + x] = true;
                columns[x]++;
                rows[y]++;
            }
        }
        int Light(int x, int y)
        {
            var at = y * stride + x * 4;
            return (a[at] * 19 + a[at + 1] * 183 + a[at + 2] * 54) >> 8;
        }
        // A column that changed in more than a pixel or two moved with the content, even where it is sparse.
        bool Moved(int count) => count > 2;
        var left = Array.FindIndex(columns, Moved);
        var right = Array.FindLastIndex(columns, Moved);
        if (left < 0)
            return null;
        // A scroll bar at the right edge would repeat its thumb at every seam. It is a narrow band that changed,
        // parted from the content by a margin that did not: the band is left out and the margin kept.
        var bar = right;
        while (right - bar < 24 && bar > left && Moved(columns[bar]))
            bar--;
        var margin = bar;
        while (margin > left && !Moved(columns[margin]))
            margin--;
        var scrollBar = bar < right && bar - margin >= 4;
        if (scrollBar)
            right = bar;
        // Rows are judged between those columns, so a scroll bar's moving thumb does not count for a fixed bar
        // beside it.
        var rowChanges = new int[height];
        for (var y = 0; y < height; y++)
            for (var x = left; x <= right; x++)
                if (changed[y * width + x])
                    rowChanges[y]++;
        var top = Array.FindIndex(rowChanges, Moved);
        var bottom = Array.FindLastIndex(rowChanges, Moved);
        if (top < 0)
            return null;
        // The bands that stayed put at the sides are left out only where something is drawn that did not change at
        // all, such as a menu or a bar; blank margins and anything that changed even a little stay.
        // A blank column: one plain shade from top to bottom, given back as that shade, or -1.
        int BlankColumn(int x)
        {
            int low = 255, high = 0;
            for (var y = top; y <= bottom; y += 2)
            {
                var light = Light(x, y);
                low = Math.Min(low, light);
                high = Math.Max(high, light);
            }
            return high - low <= 10 ? (low + high) / 2 : -1;
        }
        bool BlankRow(int y, int from, int to)
        {
            int low = 255, high = 0;
            for (var x = from; x <= to; x += 2)
            {
                var light = Light(x, y);
                low = Math.Min(low, light);
                high = Math.Max(high, light);
            }
            return high - low <= 10;
        }
        int ColumnChanges(int x)
        {
            var count = 0;
            for (var y = top; y <= bottom; y++)
                if (changed[y * width + x])
                    count++;
            return count;
        }
        // A margin runs on while its shade does: a sidebar or a border beside it is another shade, and ends it.
        int Widen(int edge, int step, int limit)
        {
            var shade = -1;
            for (var x = edge + step; x != limit + step; x += step)
            {
                var blank = BlankColumn(x);
                if (blank < 0)
                {
                    if (ColumnChanges(x) == 0)
                        break;
                    shade = -1;
                }
                else if (shade >= 0 && Math.Abs(blank - shade) > 12)
                    break;
                else
                    shade = blank;
                edge = x;
            }
            return edge;
        }
        left = Widen(left, -1, 0);
        if (!scrollBar)
            right = Widen(right, 1, width - 1);
        int RowChanges(int y)
        {
            var count = 0;
            for (var x = left; x <= right; x++)
                if (changed[y * width + x])
                    count++;
            return count;
        }
        while (top > 0 && (BlankRow(top - 1, left, right) || RowChanges(top - 1) > 0))
            top--;
        while (bottom < height - 1 && (BlankRow(bottom + 1, left, right) || RowChanges(bottom + 1) > 0))
            bottom++;
        var part = new PixelBox(left, top, right - left + 1, bottom - top + 1);
        // Scrolling moves most of what is in its panel; a clock or a counter changes only a little of it.
        var movedRows = rows.Skip(top).Take(part.Height).Count(count => count > part.Width / 100);
        if (part.Width < Math.Max(32, width * 2 / 5) || part.Height < Math.Max(48, height * 2 / 5) || movedRows * 10 < part.Height * 3)
            return null;
        // Something that floats over the panel near its bottom, such as a button, stays put with detail in it while
        // the content around it moves. Upright lines, such as the sides of cards or a table's columns, stay put too
        // but run down the whole panel; columns that stay put that far are not taken for something floating.
        bool StillDetail(int x, int y) => !changed[y * width + x] && Math.Abs(Light(x, y) - Light(x - 1, y)) > 24;
        var upright = new bool[width];
        for (var x = left + 1; x < right; x++)
        {
            var count = 0;
            for (var y = top; y <= bottom; y++)
                if (StillDetail(x, y))
                    count++;
            upright[x] = count * 2 > part.Height;
        }
        var overlay = 0;
        for (var y = bottom; y >= bottom - part.Height * 2 / 5; y--)
        {
            var run = 0;
            var found = false;
            for (var x = left + 1; x < right && !found; x++)
            {
                run = StillDetail(x, y) && !upright[x] ? run + 1 : Math.Max(0, run - 1);
                found = run >= 4;
            }
            if (found)
                overlay = bottom - y + 1;
        }
        // Only the detail of what floats is found, not its plain body or shadow, so the band is made generous. The
        // band's rows come from the last frame only, so a wider one loses nothing.
        if (overlay > 0)
            overlay = Math.Min(part.Height / 4, overlay * 2 + 16);
        return new Moving(part, overlay);
    }

    internal readonly record struct Moving(PixelBox Part, int Overlay);

    internal readonly record struct PixelBox(int X, int Y, int Width, int Height);

    // A part of a frame as a PNG of its own.
    internal static byte[] Crop(byte[] png, PixelBox part)
    {
        using var source = Decode(png);
        using var subset = new SKBitmap();
        if (!source.ExtractSubset(subset, new SKRectI(part.X, part.Y, part.X + part.Width, part.Y + part.Height)))
            throw new InvalidDataException("Could not read the scrolling capture.");
        using var image = SKImage.FromBitmap(subset);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static SKBitmap Decode(byte[] bytes) =>
        SKBitmap.Decode(bytes) ?? throw new InvalidDataException("Could not read the scrolling capture.");

    public void Dispose()
    {
        foreach (var strip in strips)
            strip.Dispose();
        lastEdge?.Dispose();
    }
}
