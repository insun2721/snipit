using System.Globalization;
using System.Text;

namespace SnipIt.Desktop;

// File name pattern for instant saves: text with {date format} parts, e.g. SnipIt_{yyyy-MM-dd_HHmmss}.
internal static class FileNameTemplate
{
    internal const string Default = "SnipIt_{yyyy-MM-dd_HHmmss}";
    private const int MaxLength = 120;
    private static readonly char[] Forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
    private static readonly string[] Reserved =
        ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", .. Enumerable.Range(1, 9).Select(n => "COM" + n), .. Enumerable.Range(1, 9).Select(n => "LPT" + n)];

    internal static bool TryRender(string? template, DateTime now, out string name)
    {
        name = "";
        if (string.IsNullOrWhiteSpace(template))
            return false;
        var builder = new StringBuilder();
        for (var index = 0; index < template.Length;)
        {
            var current = template[index];
            if (current == '}')
                return false;
            if (current != '{')
            {
                builder.Append(current);
                index++;
                continue;
            }
            var end = template.IndexOf('}', index + 1);
            if (end < 0)
                return false;
            var format = template[(index + 1)..end];
            if (format.Length == 0 || format.Contains('{'))
                return false;
            try { builder.Append(now.ToString(format, CultureInfo.InvariantCulture)); }
            catch (FormatException) { return false; }
            index = end + 1;
        }

        var text = builder.ToString().Trim();
        if (text.Length == 0 || text.Length > MaxLength || text.EndsWith('.') ||
            text.Any(character => char.IsControl(character) || Array.IndexOf(Forbidden, character) >= 0))
            return false;
        var stem = text.Split('.')[0].Trim();
        if (Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase))
            return false;
        name = text;
        return true;
    }

    internal static bool IsValid(string? template) => TryRender(template, DateTime.Now, out _);

    // An unusable pattern falls back to the default one.
    internal static string Render(string? template, DateTime now)
    {
        if (TryRender(template, now, out var name))
            return name;
        TryRender(Default, now, out name);
        return name;
    }

    internal static string Normalize(string? template) => IsValid(template) ? template!.Trim() : Default;
}

internal static class InstantSave
{
    private const int MaxAttempts = 999;

    internal static string FolderFor(DesktopPreferences preferences) => string.IsNullOrWhiteSpace(preferences.SaveDirectory)
        ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : preferences.SaveDirectory;

    internal static string FormatFor(DesktopPreferences preferences) =>
        preferences.SaveFormat is "png" or "jpg" or "bmp" or "gif" ? preferences.SaveFormat : "png";

    // Writes the image as <name>.<format>, or <name>_2.<format>, <name>_3 ... when the name is taken. Returns the path.
    internal static string Save(byte[] png, DesktopPreferences preferences, DateTime now)
    {
        var directory = FolderFor(preferences);
        var format = FormatFor(preferences);
        var name = FileNameTemplate.Render(preferences.FileNameTemplate, now);
        var bytes = ImageExport.Encode(png, "image." + format);
        Directory.CreateDirectory(directory);
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var path = Path.Combine(directory, attempt == 1 ? $"{name}.{format}" : $"{name}_{attempt}.{format}");
            FileStream output;
            try
            {
                output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (File.Exists(path))
            {
                continue;
            }
            try
            {
                using (output)
                    output.Write(bytes);
            }
            catch
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
            return path;
        }
        throw new IOException("Too many files with the same name.");
    }
}
