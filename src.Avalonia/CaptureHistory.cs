namespace SnipIt.Desktop;

internal static class CaptureHistory
{
    internal sealed record Entry(string Path, DateTime Created)
    {
        internal bool IsGif => string.Equals(System.IO.Path.GetExtension(Path), ".gif", StringComparison.OrdinalIgnoreCase);
        public override string ToString() => Created.ToLocalTime().ToString("G");
    }

    internal static string Folder => Path.Combine(DesktopPreferences.Storage, "History");

    internal static Entry[] List() => Directory.Exists(Folder)
        ? Directory.EnumerateFiles(Folder).Where(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".gif")
            .Select(path => new Entry(path, File.GetCreationTimeUtc(path)))
            .OrderByDescending(entry => entry.Created).ToArray()
        : [];

    internal static Entry Add(byte[] bytes, bool gif = false)
    {
        Directory.CreateDirectory(Folder);
        var now = DateTime.UtcNow;
        var extension = gif ? "gif" : "png";
        var entry = new Entry(Path.Combine(Folder, $"{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}.{extension}"), now);
        Write(entry, bytes);
        return entry;
    }

    internal static void Trim(int limit)
    {
        if (limit <= 0)
            return;

        foreach (var entry in List().Skip(limit).Reverse())
            Delete(entry);
    }

    internal static void Replace(Entry entry, byte[] png)
    {
        if (!entry.IsGif && File.Exists(entry.Path))
            Write(entry, png);
    }

    private static void Write(Entry entry, byte[] bytes)
    {
        var temporary = entry.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.SetCreationTimeUtc(temporary, entry.Created);
            File.Move(temporary, entry.Path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static void Delete(Entry entry) => File.Delete(entry.Path);
}
