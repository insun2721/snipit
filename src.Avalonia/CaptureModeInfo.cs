namespace SnipIt.Desktop;

internal static class CaptureModeInfo
{
    internal static string Label(CaptureMode mode) => mode switch
    {
        CaptureMode.Desktop => "Full screen",
        CaptureMode.Window => "Active window",
        CaptureMode.Gif => "Record GIF",
        CaptureMode.Scrolling => "Scrolling capture",
        _ => "Select area"
    };

    internal static string ShortLabel(CaptureMode mode) => mode switch
    {
        CaptureMode.Desktop => "Screen",
        CaptureMode.Window => "Window",
        CaptureMode.Gif => "GIF",
        CaptureMode.Scrolling => "Scroll",
        _ => "Area"
    };

    internal static string IconKey(CaptureMode mode) => mode switch
    {
        CaptureMode.Desktop => "DesktopIcon",
        CaptureMode.Window => "WindowIcon",
        CaptureMode.Gif => "GifIcon",
        CaptureMode.Scrolling => "ScrollIcon",
        _ => "CaptureIcon"
    };
}
