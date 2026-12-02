using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;

namespace SnipIt.Desktop;

internal sealed class GifPlayback : IDisposable
{
    private readonly SKCodec codec;
    private readonly SKCodecFrameInfo[] frames;
    private readonly SKImageInfo pixelInfo;
    private readonly DispatcherTimer timer = new();
    private readonly EditorSurface surface;
    private int currentFrame = -1;
    internal byte[] Data { get; }
    internal WriteableBitmap? Bitmap { get; }

    private GifPlayback(byte[] data, SKCodec codec, EditorSurface surface)
    {
        Data = data;
        this.codec = codec;
        this.surface = surface;
        frames = codec.FrameInfo;
        pixelInfo = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (frames.Length <= 1)
            return;

        Bitmap = new WriteableBitmap(new PixelSize(pixelInfo.Width, pixelInfo.Height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        if (!ReadFrame(0))
        {
            Bitmap.Dispose();
            Bitmap = null;
        }
        timer.Tick += (_, _) =>
        {
            if (ReadFrame((currentFrame + 1) % frames.Length))
                surface.InvalidateVisual();
            else
                timer.Stop();
        };
    }

    internal static GifPlayback? Open(byte[] data, EditorSurface surface, bool preserveGif)
    {
        if (!data.AsSpan().StartsWith("GIF87a"u8) && !data.AsSpan().StartsWith("GIF89a"u8))
            return null;
        var codec = SKCodec.Create(new MemoryStream(data, writable: false));
        if (codec is null)
            return null;
        try
        {
            if (preserveGif || codec.FrameCount > 1)
                return new GifPlayback(data, codec, surface);
        }
        catch
        {
            codec.Dispose();
            throw;
        }
        codec.Dispose();
        return null;
    }

    private bool ReadFrame(int index)
    {
        using var pixels = Bitmap!.Lock();
        var required = frames[index].RequiredFrame;
        var prior = required >= 0 && required == currentFrame ? currentFrame : -1;
        if (codec.GetPixels(pixelInfo, pixels.Address, pixels.RowBytes, new SKCodecOptions(index, prior)) != SKCodecResult.Success &&
            (prior < 0 || codec.GetPixels(pixelInfo, pixels.Address, pixels.RowBytes, new SKCodecOptions(index)) != SKCodecResult.Success))
            return false;
        currentFrame = index;
        var duration = frames[index].Duration;
        timer.Interval = TimeSpan.FromMilliseconds(duration <= 0 ? 100 : Math.Max(16, duration));
        return true;
    }

    internal void SetPlaying(bool playing)
    {
        if (playing && Bitmap is not null)
            timer.Start();
        else
            timer.Stop();
    }

    public void Dispose()
    {
        timer.Stop();
        Bitmap?.Dispose();
        codec.Dispose();
    }
}
