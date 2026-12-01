using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;

namespace SnipIt.Desktop;

// Avalonia has no global pointer position, so only Windows can say where the cursor is; elsewhere callers fall back.
internal static class CursorLocator
{
    internal static PixelPoint? Current() => OperatingSystem.IsWindows() ? WindowsPosition() : null;

    [SupportedOSPlatform("windows")]
    private static PixelPoint? WindowsPosition() => GetCursorPos(out var point) ? new PixelPoint(point.X, point.Y) : null;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { internal int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);
}
