using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

// Dragging a capture out of SnipIt hands over a file (and, for a still image, the bitmap) that other apps such as
// Slack, Teams, mail or a chat window accept as an attachment. Adapted from the drag support of the UI redesign
// draft (pull request #1).
internal static class DragExport
{
    // Pointer distance in DIPs before a press becomes a drag, so a plain click stays a click.
    internal const double Threshold = 6;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);
    // At exit only files older than this go: an app that was handed a file may still read it a while later.
    private static readonly TimeSpan ExitMaxAge = TimeSpan.FromHours(1);
    // The most recent files handed out in this run stay at exit however old they look, for the same reason.
    private const int KeptFiles = 5;
    private static readonly List<string> inUse = [];

    // A profile given by SNIPIT_DATA_DIRECTORY (tests, side-by-side profiles) keeps its own drag files, so it never
    // touches those of the installed app in the system temporary folder.
    internal static string Folder { get; } = Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY") is { Length: > 0 } profile
        ? Path.Combine(Path.GetFullPath(profile), "drag")
        : Path.Combine(Path.GetTempPath(), "SnipIt", "drag");

    private static StringComparison PathComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    internal static bool ExceedsThreshold(Point start, Point current)
    {
        var dx = current.X - start.X;
        var dy = current.Y - start.Y;
        return dx * dx + dy * dy >= Threshold * Threshold;
    }

    // Starts a drag of an image that may only exist in memory. It is written as SnipIt_yyyy-MM-dd_HHmmss.png (or .gif),
    // named after when it was captured, because that is the name the receiving app shows.
    internal static async Task StartAsync(Visual source, byte[] data, DateTime captured, PointerPressedEventArgs trigger)
    {
        var animated = data.AsSpan().StartsWith("GIF8"u8);
        var path = await Task.Run(() => CreateFile(data, captured, animated ? ".gif" : ".png"));
        IStorageFile? file = null;
        if (TopLevel.GetTopLevel(source)?.StorageProvider is { } storage)
            file = await storage.TryGetFileFromPathAsync(path);
        MarkInUse(path);
        var item = new DataTransferItem();
        if (file is not null)
            item.SetFile(file);
        else if (animated)
            throw new IOException("The GIF file could not be handed over.");
        // A GIF goes as its file only: a bitmap beside it would be its first frame, and an app that prefers bitmaps
        // would take that instead of the animation.
        Bitmap? bitmap = null;
        if (!animated)
        {
            using var stream = new MemoryStream(data);
            bitmap = new Bitmap(stream);
            item.SetBitmap(bitmap);
        }
        using var transfer = new DataTransfer();
        transfer.Add(item);
        // The bitmap has to live until the drag ends.
        using (bitmap)
            await DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Copy);
    }

    private static string CreateFile(byte[] data, DateTime captured, string extension)
    {
        Directory.CreateDirectory(Folder);
        var stem = $"SnipIt_{captured.ToLocalTime():yyyy-MM-dd_HHmmss}";
        for (var attempt = 1; attempt < 1000; attempt++)
        {
            var path = Path.Combine(Folder, attempt == 1 ? stem + extension : $"{stem}_{attempt}{extension}");
            try
            {
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                output.Write(data);
                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
            }
        }
        throw new IOException("Too many drag files.");
    }

    private static void MarkInUse(string path)
    {
        var full = Path.GetFullPath(path);
        lock (inUse)
        {
            inUse.RemoveAll(known => string.Equals(known, full, PathComparison));
            inUse.Add(full);
            while (inUse.Count > KeptFiles)
                inUse.RemoveAt(0);
        }
    }

    private static bool IsInUse(string path)
    {
        var full = Path.GetFullPath(path);
        lock (inUse)
            return inUse.Any(known => string.Equals(known, full, PathComparison));
    }

    // Removes drag files older than a day; run at start-up.
    internal static void Cleanup() => Cleanup(MaxAge);

    // Removes drag files older than an hour that were not handed out recently; run at exit.
    internal static void CleanupAtExit() => Cleanup(ExitMaxAge);

    private static void Cleanup(TimeSpan maxAge)
    {
        if (!Directory.Exists(Folder))
            return;
        var now = DateTime.Now;
        foreach (var path in Directory.EnumerateFiles(Folder, "SnipIt_*.png").Concat(Directory.EnumerateFiles(Folder, "SnipIt_*.gif")))
        {
            try
            {
                // A file another app still holds is left for next time.
                if (now - File.GetLastWriteTime(path) > maxAge && !IsInUse(path))
                    File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
