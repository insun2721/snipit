using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Microsoft.Win32;
using SkiaSharp;

namespace SnipIt.Desktop;

internal enum CaptureMode
{
    Region,
    Desktop,
    Window,
    Gif,
    LastSilent,
    Scrolling
}

internal sealed record DesktopSnapshot(PixelRect Bounds, byte[] Png)
{
    internal byte[] Crop(PixelRect screenRect)
    {
        var selected = Bounds.Intersect(screenRect);
        if (selected.Width <= 0 || selected.Height <= 0)
            throw new InvalidOperationException("The selection is outside the captured desktop.");
        if (selected == Bounds)
            return Png;

        using var source = SKBitmap.Decode(Png) ?? throw new InvalidDataException("Could not read the desktop capture.");
        using var result = new SKBitmap();
        if (!source.ExtractSubset(result, new SKRectI(selected.X - Bounds.X, selected.Y - Bounds.Y,
            selected.Right - Bounds.X, selected.Bottom - Bounds.Y)))
            throw new InvalidOperationException("Could not extract the capture area.");
        using var encoded = result.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}

[SupportedOSPlatform("windows")]
internal static class WindowsCapture
{
    internal static void PlaySound() => MessageBeep(0);

    internal static void ExcludeWindowFromCapture(nint hwnd) => SetWindowDisplayAffinity(hwnd, 0x11);

    internal static void FocusScrollArea(PixelRect area)
    {
        var point = new NativePoint { X = area.X + area.Width / 2, Y = area.Y + area.Height / 2 };
        SetCursorPos(point.X, point.Y);
        var window = GetAncestor(WindowFromPoint(point), 2);
        if (window != 0)
            SetForegroundWindow(window);
    }

    internal static bool ScrollDown(PixelRect area)
    {
        if (!GetCursorPos(out var mouse) || !area.Contains(new PixelPoint(mouse.X, mouse.Y)))
            return false;
        mouse_event(0x0800, 0, 0, unchecked((uint)-120), 0);
        return true;
    }

    internal static void ApplyLoginSetting(bool enabled)
    {
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using var startup = enabled ? Registry.CurrentUser.CreateSubKey(key)
            : Registry.CurrentUser.OpenSubKey(key, writable: true);
        if (startup is null)
            return;
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The app executable was not found.");
        SetLoginEntry(startup, executable, enabled);
    }

    internal static void SetLoginEntry(RegistryKey startup, string executable, bool enabled)
    {
        const string name = "SnipIt.Avalonia";
        if (enabled)
            startup.SetValue(name, $"\"{executable}\"", RegistryValueKind.String);
        else
            startup.DeleteValue(name, throwOnMissingValue: false);
    }
    internal static Task<DesktopSnapshot> SnapshotAsync(CancellationToken cancellationToken, bool cursor = false) =>
        Task.Run(() => Snapshot(null, cursor), cancellationToken);

    internal static nint GetCaptureWindow(nint editor)
    {
        var hwnd = GetForegroundWindow();
        const uint rootOwner = 3;
        if (hwnd != editor && GetAncestor(hwnd, rootOwner) != editor)
            return hwnd;

        const uint nextInZOrder = 2;
        for (hwnd = GetWindow(editor, nextInZOrder); hwnd != 0; hwnd = GetWindow(hwnd, nextInZOrder))
        {
            if (IsWindowVisible(hwnd) && !IsIconic(hwnd) && GetWindowTextLength(hwnd) > 0 &&
                (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0))
                return hwnd;
        }
        return 0;
    }

    internal static PixelRect WindowBounds(nint hwnd)
    {
        if (hwnd == 0 ||
            (DwmGetWindowAttribute(hwnd, 9, out NativeRect rect, Marshal.SizeOf<NativeRect>()) != 0 &&
            !GetWindowRect(hwnd, out rect)) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            throw new InvalidOperationException("No active window is available to capture.");
        return new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    internal static void MoveCursor(PixelPoint point) => SetCursorPos(point.X, point.Y);

    // Visible, titled top-level windows in z-order (top first) with their frames without the shadow, for the overlay's
    // window detection. Windows that are cloaked, minimized, click-through or the desktop itself are left out.
    internal static IReadOnlyList<DetectedWindow> EnumerateWindows()
    {
        var previous = SetThreadDpiAwarenessContext(new nint(-4));
        var found = new List<DetectedWindow>();
        var className = new System.Text.StringBuilder(64);
        try
        {
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                    (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
                    return true;
                const int extendedStyle = -20;
                const int transparent = 0x20;
                const int layered = 0x80000;
                var style = GetWindowLong(hwnd, extendedStyle);
                if ((style & (transparent | layered)) == (transparent | layered))
                    return true;
                var length = GetWindowTextLength(hwnd);
                if (length <= 0)
                    return true;
                className.Clear();
                GetClassName(hwnd, className, className.Capacity);
                if (className.ToString() is "Progman" or "WorkerW")
                    return true;
                if (DwmGetWindowAttribute(hwnd, 9, out NativeRect rect, Marshal.SizeOf<NativeRect>()) != 0 && !GetWindowRect(hwnd, out rect))
                    return true;
                if (rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                    return true;
                var title = new System.Text.StringBuilder(length + 1);
                GetWindowText(hwnd, title, title.Capacity);
                GetWindowThreadProcessId(hwnd, out var process);
                found.Add(new DetectedWindow(hwnd, new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top),
                    title.ToString(), (int)process));
                return true;
            }, 0);
        }
        finally
        {
            if (previous != 0)
                SetThreadDpiAwarenessContext(previous);
        }
        return found;
    }

    internal static void MoveOverlay(nint hwnd, PixelRect bounds)
    {
        if (!SetWindowPos(hwnd, new nint(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0010))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not position the capture overlay.");
    }

    internal static bool PrepareOverlay(nint hwnd)
    {
        int enabled = 1;
        DwmSetWindowAttribute(hwnd, 3, ref enabled, sizeof(int));
        return DwmSetWindowAttribute(hwnd, 13, ref enabled, sizeof(int)) == 0;
    }

    internal static void RevealOverlay(nint hwnd)
    {
        DwmFlush();
        int disabled = 0;
        DwmSetWindowAttribute(hwnd, 13, ref disabled, sizeof(int));
    }

    internal static DesktopSnapshot Snapshot(PixelRect? area, bool includeCursor)
    {
        var previous = SetThreadDpiAwarenessContext(new nint(-4));
        try
        {
            const int xVirtualScreen = 76;
            const int yVirtualScreen = 77;
            const int virtualScreenWidth = 78;
            const int virtualScreenHeight = 79;
            var bounds = area ?? new PixelRect(GetSystemMetrics(xVirtualScreen), GetSystemMetrics(yVirtualScreen),
                GetSystemMetrics(virtualScreenWidth), GetSystemMetrics(virtualScreenHeight));
            using var bitmap = new System.Drawing.Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0,
                    new System.Drawing.Size(bounds.Width, bounds.Height), System.Drawing.CopyPixelOperation.SourceCopy);
                if (includeCursor)
                    DrawCursor(graphics, bounds);
            }

            using var stream = new MemoryStream();
            bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return new DesktopSnapshot(bounds, stream.ToArray());
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("Windows could not capture the desktop.", exception);
        }
        finally
        {
            if (previous != 0)
                SetThreadDpiAwarenessContext(previous);
        }
    }

    private static void DrawCursor(System.Drawing.Graphics graphics, PixelRect bounds)
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref cursor) || (cursor.Flags & 1) == 0 || !GetIconInfo(cursor.Cursor, out var icon))
            return;
        var dc = graphics.GetHdc();
        try
        {
            DrawIconEx(dc, cursor.X - bounds.X - icon.HotspotX, cursor.Y - bounds.Y - icon.HotspotY,
                cursor.Cursor, 0, 0, 0, 0, 3);
        }
        finally
        {
            graphics.ReleaseHdc(dc);
            if (icon.Mask != 0) DeleteObject(icon.Mask);
            if (icon.Color != 0) DeleteObject(icon.Color);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        internal int Size, Flags;
        internal nint Cursor;
        internal int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        internal int IsIcon, HotspotX, HotspotY;
        internal nint Mask, Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { internal int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    private delegate bool EnumWindowsProc(nint hwnd, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, System.Text.StringBuilder text, int capacity);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extra);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint command);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeRect value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo cursor);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint cursor, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint value);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);
}
