using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

// Dragging a capture out of SnipIt hands over a PNG file (and the bitmap) that other apps can accept.
internal static class DragExport
{
    // Pointer distance in DIPs before a press becomes a drag, so a plain click stays a click.
    internal const double Threshold = 6;
    internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);
    // At exit only files older than this go: an app that was handed a file may still read it lazily for a while.
    internal static readonly TimeSpan ExitMaxAge = TimeSpan.FromHours(1);

    // A profile folder given by SNIPIT_DATA_DIRECTORY (tests, side-by-side profiles) keeps its own drag files, so it never
    // touches those of the installed app in the system temp folder.
    internal static string DefaultFolder(string? dataDirectory) => string.IsNullOrWhiteSpace(dataDirectory)
        ? Path.Combine(Path.GetTempPath(), "SnipIt", "drag")
        : Path.Combine(Path.GetFullPath(dataDirectory), "drag");

    // Files put on the clipboard or handed to a drag in this run: another app may read them long after, so the exit cleanup
    // keeps the most recent few however old their time stamp is.
    internal const int KeptFiles = 5;
    private static readonly List<string> inUse = [];

    internal static string Folder { get; set; } = DefaultFolder(Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY"));

    private static StringComparison PathComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    // Only the app's own temporary files count: a saved capture dragged out of the film strip is the user's file, so its time
    // stamp stays and it takes no place in the list.
    private static bool IsTemporary(string path)
    {
        var folder = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(folder, PathComparison);
    }

    // Marks a temporary file as handed out: its time stamp is renewed (a reused file would otherwise look old) and it is kept
    // at exit. Files outside the temporary folder are left alone.
    internal static void MarkInUse(string path)
    {
        if (!IsTemporary(path))
            return;
        var full = Path.GetFullPath(path);
        try { File.SetLastWriteTimeUtc(full, DateTime.UtcNow); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        lock (inUse)
        {
            inUse.RemoveAll(known => string.Equals(known, full, PathComparison));
            inUse.Add(full);
            while (inUse.Count > KeptFiles)
                inUse.RemoveAt(0);
        }
    }

    internal static bool IsInUse(string path)
    {
        var full = Path.GetFullPath(path);
        lock (inUse)
            return inUse.Any(known => string.Equals(known, full, PathComparison));
    }

    internal static bool ExceedsThreshold(Point start, Point current)
    {
        var dx = current.X - start.X;
        var dy = current.Y - start.Y;
        return dx * dx + dy * dy >= Threshold * Threshold;
    }

    internal static string FileName(DateTime now) => FileName(now, ".png");

    private static string FileName(DateTime now, string extension) => $"SnipIt_{now:yyyy-MM-dd_HHmmss}{extension}";

    // SnipIt_yyyy-MM-dd_HHmmss.png in the app's temporary folder; a second capture in the same second gets _2, _3 ...
    internal static string CreateFile(byte[] png, DateTime now) => CreateFile(png, now, ".png");

    // The same for other kinds of file (a recorded GIF is ".gif").
    internal static string CreateFile(byte[] data, DateTime now, string extension)
    {
        Directory.CreateDirectory(Folder);
        var stem = Path.GetFileNameWithoutExtension(FileName(now, extension));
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

    // Removes files older than MaxAge. A file another app still holds is left for next time.
    internal static void Cleanup(DateTime now) => Cleanup(now, MaxAge);

    internal static void CleanupAtExit(DateTime now) => Cleanup(now, ExitMaxAge);

    private static void Cleanup(DateTime now, TimeSpan maxAge)
    {
        if (!Directory.Exists(Folder))
            return;
        foreach (var path in Directory.EnumerateFiles(Folder, "SnipIt_*.png").Concat(Directory.EnumerateFiles(Folder, "SnipIt_*.gif")))
        {
            try
            {
                if (now - File.GetLastWriteTime(path) > maxAge && !IsInUse(path))
                    File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // A capture that only exists in memory is written to a temporary file first.
    internal static Task StartAsync(Visual source, byte[] png, PointerPressedEventArgs trigger) =>
        StartCoreAsync(source, CreateFile(png, DateTime.Now), png, trigger);

    // A saved capture is handed over as the file it already is. Only copying is allowed, so the target never moves it away.
    internal static async Task StartFileAsync(Visual source, string path, PointerPressedEventArgs trigger)
    {
        var png = await File.ReadAllBytesAsync(path);
        await StartCoreAsync(source, path, png, trigger);
    }

    // A file that already exists (a recorded GIF in the temporary folder) is handed over; the result says whether it was dropped.
    internal static async Task<DragDropEffects> StartFileForResultAsync(Visual source, string path, PointerPressedEventArgs trigger)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        return await StartCoreAsync(source, path, bytes, trigger);
    }

    private static async Task<DragDropEffects> StartCoreAsync(Visual source, string path, byte[] png, PointerPressedEventArgs trigger)
    {
        IStorageFile? file = null;
        if (TopLevel.GetTopLevel(source)?.StorageProvider is { } storage)
            file = await storage.TryGetFileFromPathAsync(path);
        MarkInUse(path);
        using var data = CreateData(file, path, png, out var bitmap);
        using var held = bitmap;
        return await DragDrop.DoDragDropAsync(trigger, data, DragDropEffects.Copy);
    }

    // A still capture goes as its file and its bitmap. A GIF goes as the file only: a bitmap beside it would be the first frame
    // only, and a target that prefers bitmaps would take that instead of the animation.
    // The bitmap (null for a GIF) has to stay alive for the whole drag; the caller disposes it afterwards.
    internal static DataTransfer CreateData(IStorageFile? file, string path, byte[] bytes, out Bitmap? bitmap)
    {
        bitmap = null;
        var item = new DataTransferItem();
        var animated = string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase);
        if (file is not null)
            item.SetFile(file);
        else if (animated)
            throw new IOException("The GIF file could not be handed over.");
        if (!animated)
        {
            using var stream = new MemoryStream(bytes);
            bitmap = new Bitmap(stream);
            item.SetBitmap(bitmap);
        }
        var data = new DataTransfer();
        data.Add(item);
        return data;
    }
}
