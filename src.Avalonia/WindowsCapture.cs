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

internal readonly record struct CaptureWindow(nint Handle, PixelRect Bounds);

[SupportedOSPlatform("windows")]
internal static class WindowsCapture
{
    internal static void PlaySound() => MessageBeep(0);

    internal static void ExcludeWindowFromCapture(nint hwnd) => SetWindowDisplayAffinity(hwnd, 0x11);

    internal static PixelPoint? PointerPosition() =>
        GetPhysicalCursorPos(out var point) ? new PixelPoint(point.X, point.Y) : null;

    internal static nint ScrollTarget(PixelRect area)
    {
        var point = new NativePoint { X = area.X + area.Width / 2, Y = area.Y + area.Height / 2 };
        var window = WindowFromPhysicalPoint(point);
        return IsCaptureWindow(GetAncestor(window, 2), requireTitle: false) ? window : 0;
    }

    internal static bool ScrollDown(nint target, PixelRect area)
    {
        // Resolve the point again so a moved or covered window cannot receive stray scrolling.
        if (target == 0 || ScrollTarget(area) != target)
            return false;
        var x = area.X + area.Width / 2;
        var y = area.Y + area.Height / 2;
        const uint mouseWheel = 0x020A;
        const uint wheelDown = (uint)unchecked((ushort)-120) << 16;
        return PostMessage(target, mouseWheel, wheelDown, (nint)((y & 0xffff) << 16 | (x & 0xffff)));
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

    internal static List<CaptureWindow> CaptureWindows(PixelRect desktop)
    {
        var windows = new List<CaptureWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (IsCaptureWindow(hwnd, requireTitle: true) && TryWindowBounds(hwnd) is { } bounds &&
                bounds.Intersect(desktop) is { Width: > 0, Height: > 0 } visible)
                windows.Add(new CaptureWindow(hwnd, visible));
            return true;
        }, 0);
        return windows;
    }

    internal static bool ActivateCaptureWindow(nint hwnd) =>
        IsCaptureWindow(hwnd, requireTitle: true) && (GetForegroundWindow() == hwnd || SetForegroundWindow(hwnd));

    internal static PixelRect ForegroundWindowBounds(nint hwnd) =>
        (GetForegroundWindow() == hwnd ? TryWindowBounds(hwnd) : null) ??
        throw new InvalidOperationException("No active window is available to capture.");

    private static bool IsCaptureWindow(nint hwnd, bool requireTitle)
    {
        GetWindowThreadProcessId(hwnd, out var process);
        return process != 0 && process != Environment.ProcessId && hwnd != GetShellWindow() &&
            IsWindowVisible(hwnd) && !IsIconic(hwnd) && (!requireTitle || GetWindowTextLength(hwnd) > 0) &&
            (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0);
    }

    private static PixelRect? TryWindowBounds(nint hwnd)
    {
        if (hwnd == 0 ||
            (DwmGetWindowAttribute(hwnd, 9, out NativeRect rect, Marshal.SizeOf<NativeRect>()) != 0 &&
            !GetWindowRect(hwnd, out rect)) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return null;
        return new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    internal static void SetCaptureFrame(nint hwnd, PixelSize size, int stroke)
    {
        var outer = CreateRectRgn(0, 0, size.Width + 2 * stroke, size.Height + 2 * stroke);
        var inner = CreateRectRgn(stroke, stroke, size.Width + stroke, size.Height + stroke);
        try
        {
            const int difference = 4;
            if (outer == 0 || inner == 0 || CombineRgn(outer, outer, inner, difference) == 0 ||
                SetWindowRgn(hwnd, outer, true) == 0)
                throw new InvalidOperationException("Could not show the recording frame.");
            outer = 0; // Windows owns the region after SetWindowRgn succeeds.
        }
        finally
        {
            if (outer != 0) DeleteObject(outer);
            if (inner != 0) DeleteObject(inner);
        }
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

    [DllImport("user32.dll")]
    private static extern bool GetPhysicalCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPhysicalPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    private delegate bool EnumWindow(nint hwnd, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindow callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);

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

    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(nint destination, nint first, nint second, int mode);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);
}
