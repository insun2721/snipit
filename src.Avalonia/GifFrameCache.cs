using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace SnipIt.Desktop;

// Reduced frames for the GIF preview, decoded ahead on a worker and kept within a memory limit (least recently used go
// first). Everything is released with the window.
internal sealed class GifFrameCache
{
    // How many frames ahead of the shown one are decoded in the background.
    internal const int Ahead = 24;
    internal const int MinFrames = 3;

    // Tests lower this to see the limit work.
    internal static long LimitBytes { get; set; } = 64L * 1024 * 1024;

    private readonly GifClip clip;
    private readonly int width;
    private readonly Dictionary<int, (Bitmap Bitmap, long Stamp)> entries = [];
    private readonly HashSet<int> pending = [];
    private readonly CancellationTokenSource cancel = new();
    private long stamp;
    private int shown = -1;
    private bool released;

    internal GifFrameCache(GifClip clip, int maxWidth, long limitBytes)
    {
        this.clip = clip;
        width = Math.Min(maxWidth, clip.Width);
        var height = Math.Max(1, (int)Math.Round(clip.Height * (double)width / clip.Width));
        Capacity = (int)Math.Clamp(limitBytes / (4L * width * height), MinFrames, Math.Max(MinFrames, clip.Count));
    }

    internal int Capacity { get; }
    internal int Count => entries.Count;

    // Frames that had to be decoded on the UI thread because they were not ready (the first one, a jump of the slider).
    internal int UiThreadDecodes { get; private set; }

    // The reduced frame, from the cache or else decoded right here. Null when the frame cannot be decoded, or after release.
    // The frame on screen stays the same when this one fails, so the bitmap the view still draws is not the one to be dropped.
    internal Bitmap? Get(int index)
    {
        if (released)
            return null;
        if (entries.TryGetValue(index, out var entry))
        {
            shown = index;
            entries[index] = (entry.Bitmap, ++stamp);
            return entry.Bitmap;
        }
        UiThreadDecodes++;
        var bitmap = Decode(clip[index].Png, width);
        if (bitmap is null)
            return null;
        shown = index;
        Insert(index, bitmap);
        return bitmap;
    }

    // Starts decoding the frames that are neither cached nor already being decoded.
    internal void Prefetch(IEnumerable<int> indices)
    {
        if (released)
            return;
        var wanted = indices.Distinct().Where(index => !entries.ContainsKey(index) && pending.Add(index)).ToArray();
        if (wanted.Length == 0)
            return;
        var token = cancel.Token;
        _ = Task.Run(() =>
        {
            foreach (var index in wanted)
            {
                if (token.IsCancellationRequested)
                    return;
                var bitmap = Decode(clip[index].Png, width);
                Dispatcher.UIThread.Post(() => Arrived(index, bitmap));
            }
        });
    }

    private void Arrived(int index, Bitmap? bitmap)
    {
        pending.Remove(index);
        if (bitmap is null)
            return;
        if (released || entries.ContainsKey(index))
            bitmap.Dispose();
        else
            Insert(index, bitmap);
    }

    private void Insert(int index, Bitmap bitmap)
    {
        entries[index] = (bitmap, ++stamp);
        // The frame on screen is never the one to go.
        while (entries.Count > Capacity)
        {
            var oldest = entries.Where(pair => pair.Key != shown).OrderBy(pair => pair.Value.Stamp).First().Key;
            entries[oldest].Bitmap.Dispose();
            entries.Remove(oldest);
        }
    }

    internal void Release()
    {
        released = true;
        cancel.Cancel();
        foreach (var entry in entries.Values)
            entry.Bitmap.Dispose();
        entries.Clear();
        pending.Clear();
    }

    private static Bitmap? Decode(byte[] png, int width)
    {
        try
        {
            using var stream = new MemoryStream(png);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException
            or IOException or InvalidDataException)
        {
            return null;
        }
    }
}
