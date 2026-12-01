namespace SnipIt.Desktop;

// The raw exception behind every sentence shown to the user goes to a local log, so the screen can stay readable.
// errors.log rotates to errors.log.1 above 1 MB (two files at most); a problem writing the log is ignored.
internal static class ErrorLog
{
    internal const long MaxBytes = 1024 * 1024;
    private static readonly object Gate = new();

    internal static string Folder => Path.Combine(DesktopPreferences.Storage, "logs");

    internal static string FilePath => Path.Combine(Folder, "errors.log");

    internal static void Write(string context, Exception exception) => Write(context, exception.ToString());

    internal static void Write(string context, string detail)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".1", overwrite: true);
                File.AppendAllText(FilePath, $"{DateTimeOffset.Now:O} [{context}] {detail}{Environment.NewLine}");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or NotSupportedException or ArgumentException)
        {
        }
    }
}
