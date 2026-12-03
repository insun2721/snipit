using System.Buffers.Binary;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;

namespace SnipIt.Desktop;

// What GIF recording and scrolling capture need from the system, on Windows and on macOS. Areas and points are in
// the screen coordinates Avalonia uses for windows: pixels on Windows, points on a Mac. Captured images are always
// at the display's own resolution.
[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
internal static class ScreenAccess
{
    internal static PixelPoint? PointerPosition()
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.PointerPosition();
        if (OperatingSystem.IsMacOS())
            return MacScreen.PointerPosition();
        throw new PlatformNotSupportedException();
    }

    internal static byte[] Snapshot(PixelRect area, bool cursor)
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.Snapshot(area, cursor).Png;
        if (OperatingSystem.IsMacOS())
            return MacScreen.Snapshot(area, cursor);
        throw new PlatformNotSupportedException();
    }

    // Leaves one of SnipIt's windows out of what is captured, so it can stand over the area it records.
    internal static void ExcludeFromCapture(TopLevel window)
    {
        if (OperatingSystem.IsWindows())
        {
            if (window.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle)
                WindowsCapture.ExcludeWindowFromCapture(handle.Handle);
        }
        else if (OperatingSystem.IsMacOS())
            MacScreen.ExcludeFromCapture(window);
    }

    internal static bool IsOwnWindowAt(PixelPoint point)
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.IsOwnWindowAt(point);
        if (OperatingSystem.IsMacOS())
            return MacScreen.IsOwnWindowAt(point);
        throw new PlatformNotSupportedException();
    }

    internal static ScrollView? ScrollViewAt(PixelPoint point)
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.ScrollViewAt(point);
        if (OperatingSystem.IsMacOS())
            return MacScreen.ScrollViewAt(point);
        throw new PlatformNotSupportedException();
    }

    internal static void BringToFront(ScrollView view)
    {
        if (OperatingSystem.IsWindows())
            WindowsCapture.BringToFront(view);
        else if (OperatingSystem.IsMacOS())
            MacScreen.BringToFront(view);
    }

    internal static bool IsStillThere(ScrollView view)
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.IsStillThere(view);
        if (OperatingSystem.IsMacOS())
            return MacScreen.IsStillThere(view);
        throw new PlatformNotSupportedException();
    }

    internal static bool ScrollDown(ScrollView view, int notches, bool throughPointer)
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.ScrollDown(view, notches, throughPointer);
        if (OperatingSystem.IsMacOS())
            return MacScreen.ScrollDown(view, notches); // always at the pointer on a Mac
        throw new PlatformNotSupportedException();
    }

    internal static bool EscapeDown()
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.EscapeDown();
        if (OperatingSystem.IsMacOS())
            return MacScreen.EscapeDown();
        throw new PlatformNotSupportedException();
    }

    internal static bool ModifierDown()
    {
        if (OperatingSystem.IsWindows())
            return WindowsCapture.ModifierDown();
        if (OperatingSystem.IsMacOS())
            return MacScreen.ModifierDown();
        throw new PlatformNotSupportedException();
    }

    // Esc, whichever app is in front, calls pressed until the result is disposed. Null when Esc could not be taken.
    internal static IDisposable? TakeEscape(Window owner, Action pressed)
    {
        if (OperatingSystem.IsWindows())
            return WindowsCaptureShortcuts.TakeEscape(owner, pressed);
        if (OperatingSystem.IsMacOS())
            return MacCaptureShortcuts.TakeEscape(pressed);
        throw new PlatformNotSupportedException();
    }

    internal static void PlaySound()
    {
        if (OperatingSystem.IsWindows())
            WindowsCapture.PlaySound();
        else if (OperatingSystem.IsMacOS())
            MacScreen.PlaySound();
    }

    // The size of a PNG in pixels, from its header.
    internal static PixelSize PngSize(byte[] png) =>
        new(BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
}
