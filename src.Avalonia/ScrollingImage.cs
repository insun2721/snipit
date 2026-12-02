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

    private static SKBitmap Decode(byte[] bytes) =>
        SKBitmap.Decode(bytes) ?? throw new InvalidDataException("Could not read the scrolling capture.");

    public void Dispose()
    {
        foreach (var strip in strips)
            strip.Dispose();
        lastEdge?.Dispose();
    }
}
