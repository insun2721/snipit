using KGySoft.Drawing.Imaging;
using KGySoft.Drawing.SkiaSharp;
using SkiaSharp;

namespace SnipIt.Desktop;

internal static class ImageExport
{
    internal static byte[] Encode(byte[] png, string name)
    {
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".bmp" or ".gif"))
            return png;

        using var image = SKBitmap.Decode(png) ?? throw new InvalidDataException("Could not read the edited image.");
        if (extension is ".jpg" or ".jpeg")
        {
            using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 92);
            return jpeg.ToArray();
        }
        if (extension == ".bmp")
            return EncodeBmp(image);
        using var stream = new MemoryStream();
        using var data = image.GetReadableBitmapData();
        GifEncoder.EncodeImage(data, stream);
        return stream.ToArray();
    }

    private static byte[] EncodeBmp(SKBitmap source)
    {
        const int headerSize = 54;
        var stride = checked((source.Width * 3 + 3) & ~3);
        var length = checked(stride * source.Height);
        using var image = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(image))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(source, 0, 0);
        }
        var pixels = image.Bytes;
        using var stream = new MemoryStream(headerSize + length);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0x4D42);
        writer.Write(headerSize + length);
        writer.Write(0);
        writer.Write(headerSize);
        writer.Write(40);
        writer.Write(image.Width);
        writer.Write(image.Height);
        writer.Write((ushort)1);
        writer.Write((ushort)24);
        writer.Write(0);
        writer.Write(length);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        var row = new byte[stride];
        for (var y = image.Height - 1; y >= 0; y--)
        {
            var offset = y * image.RowBytes;
            for (var x = 0; x < image.Width; x++)
                pixels.AsSpan(offset + 4 * x, 3).CopyTo(row.AsSpan(3 * x, 3));
            writer.Write(row);
        }
        return stream.ToArray();
    }

    // Frame delays are hundredths of a second, the unit the encoder takes too. progress gets the number of frames done.
    internal static byte[] EncodeGif(IReadOnlyList<GifFrame> frames, int width, int height,
        Action<int>? progress = null, CancellationToken cancellation = default)
    {
        using var stream = new MemoryStream();
        using (var encoder = new GifEncoder(stream, new System.Drawing.Size(width, height)) { RepeatCount = 0 })
        {
            var done = 0;
            foreach (var frame in frames)
            {
                cancellation.ThrowIfCancellationRequested();
                using var image = SKBitmap.Decode(frame.Png) ?? throw new InvalidDataException("Could not read the recorded frame.");
                using var data = image.GetReadableBitmapData();
                encoder.AddImage(data, delay: frame.Delay);
                progress?.Invoke(++done);
            }
        }
        cancellation.ThrowIfCancellationRequested();
        return stream.ToArray();
    }
}
