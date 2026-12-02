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
        GifEncoder.EncodeImage(data, stream, OptimizedPaletteQuantizer.Wu());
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

    // Each frame gets its own 256 colours chosen from its pixels; without a quantizer the encoder falls back to
    // the fixed web-safe palette, which bands gradients and blurs text. Only the part of a frame that changed is
    // stored, so a still screen with a moving pointer stays small and keeps its colours.
    internal static byte[] EncodeGif(IReadOnlyList<(byte[] Png, int Delay)> frames, int width, int height) =>
        EncodeGif(frames.Count, index => frames[index].Png, index => frames[index].Delay, width, height);

    // Frames are read one at a time, and the GIF is built in a temporary file, so a long recording never needs
    // all its frames, or a growing copy of the result, in memory at once.
    internal static byte[] EncodeGif(int count, Func<int, byte[]> png, Func<int, int> delay, int width, int height)
    {
        using var stream = new FileStream(Path.Combine(Path.GetTempPath(), $"SnipIt-gif-{Guid.NewGuid():N}.gif"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        var animation = new AnimatedGifConfiguration(Decode(), Enumerable.Range(0, count).Select(index => TimeSpan.FromMilliseconds(delay(index) * 10)))
        {
            Size = new System.Drawing.Size(width, height),
            AnimationMode = AnimationMode.Repeat,
            Quantizer = OptimizedPaletteQuantizer.Wu(),
            AllowDeltaFrames = true
        };
        GifEncoder.EncodeAnimation(animation, stream);
        if (stream.Length > Array.MaxLength)
            throw new InvalidOperationException("The recording is too large to open as a GIF. Record a smaller area or a shorter time.");
        var gif = new byte[stream.Length];
        stream.Position = 0;
        stream.ReadExactly(gif);
        return gif;

        // The encoder reads one frame at a time; each is released when the next one is requested.
        IEnumerable<IReadableBitmapData> Decode()
        {
            for (var index = 0; index < count; index++)
            {
                using var image = SKBitmap.Decode(png(index)) ?? throw new InvalidDataException("Could not read a recorded frame.");
                using var data = image.GetReadableBitmapData();
                yield return data;
            }
        }
    }
}
