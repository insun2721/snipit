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

    internal static string Folder { get; set; } = DefaultFolder(Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY"));

    internal static bool ExceedsThreshold(Point start, Point current)
    {
        var dx = current.X - start.X;
        var dy = current.Y - start.Y;
        return dx * dx + dy * dy >= Threshold * Threshold;
    }

    internal static string FileName(DateTime now) => $"SnipIt_{now:yyyy-MM-dd_HHmmss}.png";

    // SnipIt_yyyy-MM-dd_HHmmss.png in the app's temporary folder; a second capture in the same second gets _2, _3 ...
    internal static string CreateFile(byte[] png, DateTime now)
    {
        Directory.CreateDirectory(Folder);
        var stem = Path.GetFileNameWithoutExtension(FileName(now));
        for (var attempt = 1; attempt < 1000; attempt++)
        {
            var path = Path.Combine(Folder, attempt == 1 ? stem + ".png" : $"{stem}_{attempt}.png");
            try
            {
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                output.Write(png);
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
        foreach (var path in Directory.EnumerateFiles(Folder, "SnipIt_*.png"))
        {
            try
            {
                if (now - File.GetLastWriteTime(path) > maxAge)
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

    private static async Task StartCoreAsync(Visual source, string path, byte[] png, PointerPressedEventArgs trigger)
    {
        var item = new DataTransferItem();
        if (TopLevel.GetTopLevel(source)?.StorageProvider is { } storage && await storage.TryGetFileFromPathAsync(path) is { } file)
            item.SetFile(file);
        using var stream = new MemoryStream(png);
        using var bitmap = new Bitmap(stream);
        item.SetBitmap(bitmap);
        using var data = new DataTransfer();
        data.Add(item);
        await DragDrop.DoDragDropAsync(trigger, data, DragDropEffects.Copy);
    }
}
