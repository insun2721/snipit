namespace SnipIt.Desktop;

// Turns exceptions into sentences a person can act on; the raw exception text never reaches the screen.
internal static class ErrorText
{
    private const int DiskFull = 112;
    private const int HandleDiskFull = 39;
    private const int NoSpaceOnDevice = 28;

    // Messages the app writes itself; other messages may carry tool output and are not shown.
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "Could not open this image.", "Could not crop the image.", "OCR requires Tesseract on this system.", "Could not start OCR.",
        "No active window is available to capture.", "The selection is outside the captured desktop.",
        "Windows could not capture the desktop.", "Could not extract the capture area.", "Could not read the desktop capture.",
        "Select a scrolling area at least 32 × 48 pixels.", "Could not read the edited image.",
        "Could not read the scrolling capture.", "The screenshot portal did not provide a local image.",
        "Could not start macOS screenshot capture.", "Could not render the preview.", "Unexpected bitmap pixel format.",
        "The build version is unavailable.", "The app executable was not found.", "Capture window unavailable.",
        "The shortcut portal did not create a session.", "The desktop portal returned an unexpected request path.",
        "The desktop portal could not complete the request.", "Screen capture is available on Windows, macOS and Linux."
    };

    // These sentences are followed by the output of an outside tool; only the sentence is shown.
    private static readonly string[] Leading = ["Could not recognize text.", "macOS screenshot capture failed."];

    internal static string Save(Exception exception, string folder) => exception switch
    {
        UnauthorizedAccessException => string.Format(UiLanguage.Get("SnipIt has no permission to save in {0}."), folder),
        DirectoryNotFoundException or PathTooLongException =>
            string.Format(UiLanguage.Get("The save folder is not available: {0}"), folder),
        IOException io when IsDiskFull(io) => UiLanguage.Get("The disk is full. Free some space and try again."),
        IOException => string.Format(UiLanguage.Get("Could not save the file in {0}."), folder),
        InvalidDataException => UiLanguage.Get("Could not convert the image to the chosen format."),
        _ => UiLanguage.Get("Could not save the image.")
    };

    internal static string General(Exception exception) => exception switch
    {
        InvalidOperationException { Message: "Clipboard unavailable." } => UiLanguage.Get("The clipboard is not available right now."),
        InvalidOperationException or InvalidDataException or PlatformNotSupportedException or NotSupportedException
            when Known.Contains(exception.Message) => UiLanguage.Get(exception.Message),
        InvalidOperationException when LeadingSentence(exception.Message) is { } sentence => UiLanguage.Get(sentence),
        // HttpClient reports its own timeout as a TaskCanceledException that wraps a TimeoutException; any other cancellation
        // (the user, a closing window) says nothing about the network.
        TaskCanceledException { InnerException: TimeoutException } or TimeoutException or HttpRequestException =>
            UiLanguage.Get("Could not reach the server. Check your connection and try again."),
        UnauthorizedAccessException => UiLanguage.Get("SnipIt does not have permission to do that."),
        IOException io when IsDiskFull(io) => UiLanguage.Get("The disk is full. Free some space and try again."),
        IOException => UiLanguage.Get("A file operation failed. Check the file and its folder, then try again."),
        _ => UiLanguage.Get("Something went wrong. Please try again.")
    };

    internal static string DeletingCaptures() => UiLanguage.Get("Could not delete the capture file.");

    internal static string ShowingCapture() => UiLanguage.Get("Could not show the capture in its folder.");

    private static string? LeadingSentence(string message) => Leading.FirstOrDefault(sentence => message.StartsWith(sentence, StringComparison.Ordinal));

    private static bool IsDiskFull(IOException exception)
    {
        var code = exception.HResult & 0xFFFF;
        return code is DiskFull or HandleDiskFull or NoSpaceOnDevice;
    }

}
