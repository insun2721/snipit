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

// What a scrolling capture follows: the top-level window, where it stood, the part of it that scrolls and
// the point the wheel is turned over. On macOS the window is its number and Owner the app's process.
internal readonly record struct ScrollView(nint Root, PixelRect Frame, PixelRect Area, PixelPoint Point, int Owner = 0);

[SupportedOSPlatform("windows")]
internal static class WindowsCapture
{
    internal static void PlaySound() => MessageBeep(0);

    internal static void ExcludeWindowFromCapture(nint hwnd) => SetWindowDisplayAffinity(hwnd, 0x11);

    internal static PixelPoint? PointerPosition() =>
        GetPhysicalCursorPos(out var point) ? new PixelPoint(point.X, point.Y) : null;

    internal static bool IsOwnWindowAt(PixelPoint point)
    {
        GetWindowThreadProcessId(WindowFromPhysicalPoint(new NativePoint { X = point.X, Y = point.Y }), out var process);
        return process == Environment.ProcessId;
    }

    // The content a wheel turned at this point would move: the nearest scrolling element the app describes
    // through UI Automation, or else the whole window under the point. Null when nothing there can be captured.
    internal static ScrollView? ScrollViewAt(PixelPoint point)
    {
        var at = new NativePoint { X = point.X, Y = point.Y };
        var window = WindowFromPhysicalPoint(at);
        var root = GetAncestor(window, 2);
        if (!IsCaptureWindow(root, requireTitle: false) || TryWindowBounds(root) is not { } frame)
            return null;

        // A child window can reach beyond what its parents show of it.
        var area = frame.Intersect(VirtualScreen());
        for (var inner = window; inner != 0; inner = inner == root ? 0 : GetAncestor(inner, 1))
        {
            var origin = default(NativePoint);
            if (!GetClientRect(inner, out var client) || !ClientToScreen(inner, ref origin))
                return null;
            area = area.Intersect(new PixelRect(origin.X, origin.Y, client.Right, client.Bottom));
        }
        // Another process answers this, so it gets its own thread and a deadline.
        var described = Task.Run(() => AutomationScrollArea(at));
        try
        {
            if (described.Wait(1200) && described.Result is { } element && element.Contains(point) &&
                element.Intersect(area) is { Width: >= 32, Height: >= 48 } visible)
                area = visible;
        }
        catch (AggregateException) { }
        return area is { Width: >= 32, Height: >= 48 } && area.Contains(point) ? new ScrollView(root, frame, area, point) : null;
    }

    internal static void BringToFront(ScrollView view)
    {
        if (GetForegroundWindow() != view.Root)
            SetForegroundWindow(view.Root);
    }

    // True while the same window still stands at the same place under the view's point.
    internal static bool IsStillThere(ScrollView view) =>
        GetAncestor(WindowFromPhysicalPoint(new NativePoint { X = view.Point.X, Y = view.Point.Y }), 2) == view.Root &&
        IsCaptureWindow(view.Root, requireTitle: false) && TryWindowBounds(view.Root) == view.Frame;

    // Turns the wheel over the view. Each turn checks the target first, so a closed, moved or covered window
    // never passes the input on to something else.
    internal static bool ScrollDown(ScrollView view, int notches, bool throughPointer)
    {
        if (!IsStillThere(view))
            return false;
        var at = new NativePoint { X = view.Point.X, Y = view.Point.Y };
        var target = WindowFromPhysicalPoint(at);

        const uint mouseWheel = 0x020A;
        var turn = -120 * notches;
        if (!throughPointer)
            return PostMessage(target, mouseWheel, (uint)(turn << 16), (nint)((at.Y & 0xffff) << 16 | (at.X & 0xffff)));

        // Apps that ignore posted wheel messages still follow the real wheel, which goes to the window under the pointer.
        if (!GetPhysicalCursorPos(out var cursor) || !view.Area.Contains(new PixelPoint(cursor.X, cursor.Y)) ||
            GetAncestor(WindowFromPhysicalPoint(cursor), 2) != view.Root)
            return false;
        const uint wheel = 0x0800;
        mouse_event(wheel, 0, 0, unchecked((uint)turn), 0);
        return true;
    }

    internal static bool EscapeDown() => GetAsyncKeyState(0x1B) < 0;

    // Ctrl, Shift, Alt or Win held with the wheel zooms or scrolls sideways in most apps.
    internal static bool ModifierDown() =>
        GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0 ||
        GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    private static PixelRect VirtualScreen() =>
        new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

    private static PixelRect? AutomationScrollArea(NativePoint point)
    {
        const int boundingRectangle = 30001;
        const int verticallyScrollable = 30058;
        try
        {
            if (Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e")) is not { } type ||
                Activator.CreateInstance(type) is not IUIAutomation automation ||
                automation.ElementFromPoint(point, out var element) != 0 || automation.ControlViewWalker(out var walker) != 0)
                return null;
            for (var depth = 0; element is not null && walker is not null && depth < 64; depth++)
            {
                if (element.GetCurrentPropertyValue(verticallyScrollable, out var scrolls) == 0 && scrolls is true &&
                    element.GetCurrentPropertyValue(boundingRectangle, out var bounds) == 0 && bounds is double[] { Length: 4 } box)
                {
                    var left = (int)Math.Ceiling(box[0]);
                    var top = (int)Math.Ceiling(box[1]);
                    return new PixelRect(left, top, (int)Math.Floor(box[0] + box[2]) - left, (int)Math.Floor(box[1] + box[3]) - top);
                }
                if (walker.GetParentElement(element, out element) != 0)
                    return null;
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException or InvalidOperationException or
            NotSupportedException or UnauthorizedAccessException or TimeoutException)
        {
        }
        return null;
    }

    // Only the members used here are named; the others keep the remaining slots of each interface in order.
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        void ElementFromHandle();
        [PreserveSig] int ElementFromPoint(NativePoint point, out IUIAutomationElement? element);
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        [PreserveSig] int ControlViewWalker(out IUIAutomationTreeWalker? walker);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [PreserveSig] int GetCurrentPropertyValue(int property, out object? value);
    }

    [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTreeWalker
    {
        [PreserveSig] int GetParentElement(IUIAutomationElement element, out IUIAutomationElement? parent);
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

    internal static CaptureWindow? ForegroundClient()
    {
        var window = GetForegroundWindow();
        var origin = default(NativePoint);
        if (!IsCaptureWindow(window, requireTitle: false) || !GetClientRect(window, out var client) ||
            !ClientToScreen(window, ref origin))
            return null;

        return new CaptureWindow(window, new PixelRect(origin.X, origin.Y, client.Right, client.Bottom));
    }

    internal static bool IsForeground(nint window) => GetForegroundWindow() == window;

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
    private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);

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
