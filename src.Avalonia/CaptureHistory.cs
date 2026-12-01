namespace SnipIt.Desktop;

// One entry is a flat png (the edited result, used for thumbnails and other programs). An entry that was edited also has a
// .snip.json with the annotations and crop, and a .orig.png with the untouched image, so it can be edited again. The json is
// written last: without it (or with a damaged one) the entry simply opens as the flat png.
internal static class CaptureHistory
{
    internal const int DefaultLimit = 100;
    internal const int MaximumLimit = 10000;

    internal sealed record Entry(string Path, DateTime Created)
    {
        public override string ToString() => Created.ToLocalTime().ToString("G");
    }

    // What opening an entry gives: the image to edit, the edits to restore on it (when the entry has valid ones), and the
    // flat png to fall back to.
    internal sealed record Content(byte[] Image, HistoryEdits? Edits, byte[] Flat);

    internal enum ReplaceResult { Saved, EntryMissing, OriginalMissing }

    // How many entries are kept (0 = all), and the entries that must stay whatever the limit: the open one and the one that
    // is being opened. The editor writes these paths whenever they change; a trim reads them when it deletes, on its worker
    // thread, so they are plain values and never objects of the editor.
    private static volatile string? openPath;
    private static volatile string? loadingPath;
    internal static int Limit { get; set; } = DefaultLimit;
    internal static string? OpenPath { get => openPath; set => openPath = value; }
    internal static string? LoadingPath { get => loadingPath; set => loadingPath = value; }

    // Raised on a worker thread after a background trim removed entries, so the lists can be refreshed.
    internal static event Action<int>? Trimmed;

    // Tests hook in here to hold a trim back; it runs on the worker, inside the queue.
    internal static Action? BeforeTrim { get; set; }

    // Tests hook in here to do something in the middle of a Replace, while it holds the file lock.
    internal static Action? DuringReplace { get; set; }

    private static readonly object Gate = new();

    // Every change to the history files (Add, Replace, Delete, and each step of a trim or sweep) happens under this lock, so a
    // trim on the worker thread never sees a save half way. Encoding is done by the callers, outside of it.
    private static readonly object FileGate = new();
    private static Task queue = Task.CompletedTask;

    private static string Folder => Path.Combine(DesktopPreferences.Storage, "History");

    internal static Entry[] List() => Directory.Exists(Folder)
        ? Directory.EnumerateFiles(Folder, "*.png").Where(path => !path.EndsWith(HistorySidecar.OriginalExtension, StringComparison.OrdinalIgnoreCase))
            .Select(path => new Entry(path, File.GetCreationTimeUtc(path)))
            .OrderByDescending(entry => entry.Created).ToArray()
        : [];

    internal static Entry Add(byte[] png)
    {
        var now = DateTime.UtcNow;
        var entry = new Entry(Path.Combine(Folder, $"{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}.png"), now);
        lock (FileGate)
        {
            Directory.CreateDirectory(Folder);
            Write(entry.Path, png, entry.Created);
        }
        _ = TrimAsync(Limit, OpenPath, LoadingPath, entry.Path);
        return entry;
    }

    // The last queued trim; tests wait on it.
    internal static Task Pending
    {
        get
        {
            lock (Gate)
                return queue;
        }
    }

    // Trims one after another on a worker thread. The entries named here stay, and so do the open and the loading entry as
    // they are when the worker deletes (something opened while the trim waited in the queue is safe too).
    internal static Task<int> TrimAsync(int limit, params string?[] keep)
    {
        var kept = keep.ToArray();
        lock (Gate)
        {
            var task = queue.ContinueWith(_ => RunTrim(limit, kept), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            queue = task;
            return task;
        }
    }

    private static int RunTrim(int limit, string?[] keep)
    {
        try
        {
            BeforeTrim?.Invoke();
            var removed = Trim(limit, keep);
            if (removed > 0)
                Trimmed?.Invoke(removed);
            return removed;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ErrorLog.Write("history limit", exception);
            return 0;
        }
    }

    // Reads an entry for editing. Damaged or incomplete edit data is logged and the entry opens as its flat png.
    internal static Content Read(Entry entry)
    {
        var flat = File.ReadAllBytes(entry.Path);
        var sidecar = HistorySidecar.SidecarPath(entry.Path);
        if (!File.Exists(sidecar))
            return new Content(flat, null, flat);
        try
        {
            if (new FileInfo(sidecar).Length > HistorySidecar.MaxBytes)
                throw new InvalidDataException("The edit data is too large.");
            var parsed = HistorySidecar.Parse(File.ReadAllBytes(sidecar));
            var original = Path.Combine(Path.GetDirectoryName(entry.Path) ?? "", parsed.Original);
            if (!File.Exists(original))
                throw new InvalidDataException("The original image of the edit data is missing.");
            if (parsed.Skipped > 0)
                ErrorLog.Write("history edits", $"{parsed.Skipped} annotation(s) could not be restored for {Path.GetFileName(entry.Path)}.");
            return new Content(File.ReadAllBytes(original), parsed.Edits, flat);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ErrorLog.Write("history edits", exception);
            return new Content(flat, null, flat);
        }
    }

    // Overwrites the flat png. With edits (and the untouched image they apply to) the entry stays editable; without, any
    // earlier edit data goes away so it cannot be restored over a result it no longer matches. originalKept says the
    // .orig.png on disk is still the right one, so original need not be given and is not written again; if that file is gone
    // the result is OriginalMissing and nothing was changed. An entry that no longer exists is not brought back: the result
    // is EntryMissing and the caller decides what to do with the edits.
    internal static ReplaceResult Replace(Entry entry, byte[] png, HistoryEdits? edits = null, byte[]? original = null, bool originalKept = false)
    {
        lock (FileGate)
            return ReplaceLocked(entry, png, edits, original, originalKept);
    }

    private static ReplaceResult ReplaceLocked(Entry entry, byte[] png, HistoryEdits? edits, byte[]? original, bool originalKept)
    {
        if (!File.Exists(entry.Path))
            return ReplaceResult.EntryMissing;
        var sidecar = HistorySidecar.SidecarPath(entry.Path);
        var originalPath = HistorySidecar.OriginalPath(entry.Path);
        var keepOriginal = edits is not null && original is null && originalKept;
        if (keepOriginal && !File.Exists(originalPath))
            return ReplaceResult.OriginalMissing;
        BackUpNewerSidecar(entry.Path, sidecar);
        // With the original kept the sidecar is replaced in one move at the end and is never missing in between.
        if (!keepOriginal)
            File.Delete(sidecar);
        DuringReplace?.Invoke();
        if (edits is null || (original is null && !keepOriginal))
        {
            Write(entry.Path, png, entry.Created);
            DeleteQuietly(originalPath);
            return ReplaceResult.Saved;
        }
        if (original is not null)
            Write(originalPath, original, null);
        Write(entry.Path, png, entry.Created);
        Write(sidecar, HistorySidecar.Serialize(edits, Path.GetFileName(originalPath)), null);
        return ReplaceResult.Saved;
    }

    // Edit data of a version this SnipIt does not know is about to be overwritten; keep a copy next to it.
    private static void BackUpNewerSidecar(string pngPath, string sidecar)
    {
        if (!File.Exists(sidecar) || new FileInfo(sidecar).Length > HistorySidecar.MaxBytes)
            return;
        if (HistorySidecar.PeekVersion(File.ReadAllBytes(sidecar)) is > HistorySidecar.Version and var version)
            File.Copy(sidecar, HistorySidecar.BackupPath(pngPath, version), overwrite: true);
    }

    private static void Write(string path, byte[] bytes, DateTime? created)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            if (created is { } time)
                File.SetCreationTimeUtc(temporary, time);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // The png goes first: if it cannot be removed the entry stays whole. Leftovers of the other two are swept by Trim.
    internal static void Delete(Entry entry)
    {
        lock (FileGate)
            DeleteLocked(entry);
    }

    private static void DeleteLocked(Entry entry)
    {
        File.Delete(entry.Path);
        DeleteQuietly(HistorySidecar.SidecarPath(entry.Path));
        DeleteQuietly(HistorySidecar.OriginalPath(entry.Path));
        var folder = Path.GetDirectoryName(entry.Path);
        if (folder is not null && Directory.Exists(folder))
            foreach (var backup in Directory.EnumerateFiles(folder, HistorySidecar.BackupPattern(entry.Path)))
                DeleteQuietly(backup);
    }

    private static void DeleteQuietly(string path)
    {
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("history delete", exception);
        }
    }

    private static bool Same(string left, string? right) =>
        right is not null && string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    // Deletes the oldest entries beyond the limit (0 = keep all), never the ones in keep. A file that cannot be deleted is
    // logged and skipped; the next trim tries again. Returns how many entries were removed. Never throws for file problems.
    internal static int Trim(int limit, params string?[] keep)
    {
        var removed = 0;
        try
        {
            if (limit > 0)
            {
                var entries = List();
                var excess = entries.Length - limit;
                foreach (var entry in entries.Reverse().Where(entry => !keep.Any(path => Same(entry.Path, path))))
                {
                    if (excess <= 0)
                        break;
                    try
                    {
                        // The open and the loading entry are looked at again right before each deletion; one of them
                        // does not count against the excess, the next oldest goes instead.
                        lock (FileGate)
                        {
                            if (Same(entry.Path, openPath) || Same(entry.Path, loadingPath))
                                continue;
                            excess--;
                            DeleteLocked(entry);
                        }
                        removed++;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        ErrorLog.Write("history limit", exception);
                    }
                }
            }
            SweepLeftovers();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("history limit", exception);
        }
        return removed;
    }

    // How long an original without edit data may lie around: a save in progress writes it before the edit data.
    internal static TimeSpan LeftoverGrace { get; set; } = TimeSpan.FromMinutes(2);

    // Edit data (and backups of it) whose png is gone, and an original image without its edit data, are of no use.
    private static void SweepLeftovers()
    {
        if (!Directory.Exists(Folder))
            return;
        // The listing is taken freely; each decision is made again under the lock, so it sees a save either before or after.
        foreach (var path in Directory.EnumerateFiles(Folder, "*" + HistorySidecar.Extension).ToArray())
            lock (FileGate)
                if (!File.Exists(path[..^HistorySidecar.Extension.Length] + ".png"))
                    DeleteQuietly(path);
        foreach (var path in Directory.EnumerateFiles(Folder, "*.snip.v*.json.bak").ToArray())
        {
            var marker = path.LastIndexOf(".snip.v", StringComparison.Ordinal);
            lock (FileGate)
                if (marker > 0 && !File.Exists(path[..marker] + ".png"))
                    DeleteQuietly(path);
        }
        foreach (var path in Directory.EnumerateFiles(Folder, "*" + HistorySidecar.OriginalExtension).ToArray())
        {
            var stem = path[..^HistorySidecar.OriginalExtension.Length];
            lock (FileGate)
                if (!File.Exists(stem + ".png") ||
                    (!File.Exists(stem + HistorySidecar.Extension) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > LeftoverGrace))
                    DeleteQuietly(path);
        }
    }
}
