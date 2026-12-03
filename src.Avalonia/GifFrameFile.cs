namespace SnipIt.Desktop;

// Recorded GIF frames, kept in a temporary file rather than in memory so that a recording is bounded by its time
// limit and the free disk space only. On Windows the file is opened delete-on-close, so it goes when it is disposed
// and also when SnipIt ends without disposing it. Elsewhere its name is removed at once and the open file lives on
// until it is closed.
internal sealed class GifFrameFile : IDisposable
{
    // Left free on the disk for the finished GIF, the capture history and everything else on the computer.
    internal const long DiskReserve = 1024L * 1024 * 1024;
    private readonly FileStream file;
    private readonly List<(long Offset, int Length)> frames = [];
    private readonly List<int> delays = [];

    internal GifFrameFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"SnipIt-gif-{Guid.NewGuid():N}.frames");
        file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16,
            (OperatingSystem.IsWindows() ? FileOptions.DeleteOnClose : FileOptions.None) | FileOptions.SequentialScan);
        if (!OperatingSystem.IsWindows())
            File.Delete(path);
    }

    internal int Count => frames.Count;
    internal long Bytes { get; private set; }

    // Bytes a recording may still write before the disk would drop below DiskReserve.
    internal static long FreeSpace()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()));
            return root is null ? long.MaxValue : Math.Max(0, new DriveInfo(root).AvailableFreeSpace - DiskReserve);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return long.MaxValue;
        }
    }

    internal void Add(byte[] png)
    {
        file.Seek(0, SeekOrigin.End);
        frames.Add((file.Position, png.Length));
        file.Write(png);
        delays.Add(0);
        Bytes += png.Length;
    }

    internal void SetDelay(int index, int delay) => delays[index] = delay;

    internal int Delay(int index) => delays[index];

    internal byte[] Read(int index)
    {
        var (offset, length) = frames[index];
        var png = new byte[length];
        file.Seek(offset, SeekOrigin.Begin);
        file.ReadExactly(png);
        return png;
    }

    public void Dispose() => file.Dispose();
}
