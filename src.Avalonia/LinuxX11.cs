using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using SkiaSharp;

namespace SnipIt.Desktop;

// Which kind of Linux desktop SnipIt runs on. A Wayland session runs SnipIt through XWayland, which cannot see
// or drive other apps' windows, so it goes through the desktop portals instead.
[SupportedOSPlatform("linux")]
internal static class LinuxSession
{
    internal static bool IsWayland =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ||
        string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);

    internal static bool IsX11 => !IsWayland && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
}

// Screen and input access on an X11 desktop: reading the screen, the pointer and the windows on it, scrolling
// another app as the mouse wheel does, and keys taken from the whole desktop. Coordinates are root window pixels,
// the ones Avalonia uses for windows on X11.
[SupportedOSPlatform("linux")]
internal static class LinuxX11
{
    private const string X11 = "libX11.so.6";
    private const string Xtst = "libXtst.so.6";
    private const string Xfixes = "libXfixes.so.3";
    private const string Xext = "libXext.so.6";
    private static readonly object Gate = new();
    private static IntPtr display;
    private static XErrorHandler? errorHandler;
    private static IntPtr previousHandler;
    private static readonly HashSet<IntPtr> ownConnections = [];
    [ThreadStatic] private static int lastError;

    // Xlib calls through one connection, one caller at a time.
    private static IntPtr Display
    {
        get
        {
            if (display != 0)
                return display;
            InstallErrorHandler();
            display = XOpenDisplay(null);
            if (display == 0)
                throw new InvalidOperationException("Could not connect to the X server.");
            lock (ownConnections)
                ownConnections.Add(display);
            return display;
        }
    }

    private static nuint Root => XDefaultRootWindow(Display);

    internal readonly record struct ClientWindow(nuint Handle, int Owner, PixelRect Bounds);

    // X errors such as a key another app has already taken are noted instead of ending SnipIt, which Xlib's
    // default handler would do.
    private static void InstallErrorHandler()
    {
        if (errorHandler is not null)
            return;
        errorHandler = (connection, error) =>
        {
            bool own;
            lock (ownConnections)
                own = ownConnections.Contains(connection);
            if (!own)
                return Chain(connection, error);
            lastError = Marshal.ReadByte(error, 32); // XErrorEvent.error_code
            return 0;
        };
        previousHandler = XSetErrorHandler(errorHandler);
    }

    // Errors on Avalonia's own connection go on to the handler that was there before.
    private static unsafe int Chain(IntPtr connection, IntPtr error) =>
        previousHandler == 0 ? 0 : ((delegate* unmanaged<IntPtr, IntPtr, int>)previousHandler)(connection, error);

    internal static PixelPoint PointerPosition()
    {
        lock (Gate)
            return XQueryPointer(Display, Root, out _, out _, out var x, out var y, out _, out _, out _)
                ? new PixelPoint(x, y) : default;
    }

    // Shift, Control, Alt or Super held: most apps zoom or scroll sideways with the wheel then.
    internal static bool ModifierDown()
    {
        lock (Gate)
            return XQueryPointer(Display, Root, out _, out _, out _, out _, out _, out _, out var mask) &&
                (mask & (1 | 4 | 8 | 0x40)) != 0;
    }

    internal static bool EscapeDown()
    {
        lock (Gate)
        {
            var keys = new byte[32];
            XQueryKeymap(Display, keys);
            var code = XKeysymToKeycode(Display, 0xff1b);
            return code != 0 && (keys[code / 8] & (1 << (code % 8))) != 0;
        }
    }

    internal static PixelRect DesktopBounds()
    {
        lock (Gate)
        {
            var screen = XDefaultScreen(Display);
            return new PixelRect(0, 0, XDisplayWidth(Display, screen), XDisplayHeight(Display, screen));
        }
    }

    // Part of the screen as a PNG, optionally with the pointer drawn in.
    internal static byte[] Snapshot(PixelRect area, bool cursor)
    {
        using var bitmap = Capture(area, cursor);
        using var pixels = bitmap.PeekPixels() ?? throw new InvalidOperationException("Could not read the screen.");
        using var encoded = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1))
            ?? throw new InvalidOperationException("Could not read the screen.");
        return encoded.ToArray();
    }

    internal static SKBitmap Capture(PixelRect area, bool cursor)
    {
        lock (Gate)
        {
            var clipped = area.Intersect(DesktopBounds());
            if (clipped.Width <= 0 || clipped.Height <= 0)
                throw new InvalidOperationException("The area is not on the screen.");
            var image = XGetImage(Display, Root, clipped.X, clipped.Y, (uint)clipped.Width, (uint)clipped.Height, ~(nuint)0, 2 /* ZPixmap */);
            if (image == 0)
                throw new InvalidOperationException("Could not read the screen.");
            var bitmap = new SKBitmap(new SKImageInfo(area.Width, area.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            try
            {
                bitmap.Erase(SKColors.Black);
                var width = Marshal.ReadInt32(image, 0);
                var height = Marshal.ReadInt32(image, 4);
                var data = Marshal.ReadIntPtr(image, 16);
                var lsbFirst = Marshal.ReadInt32(image, 24) == 0;
                var stride = Marshal.ReadInt32(image, 44);
                var bitsPerPixel = Marshal.ReadInt32(image, 48);
                var redMask = Marshal.ReadInt64(image, 56);
                if (bitsPerPixel != 32 || !lsbFirst || redMask != 0xff0000)
                    throw new InvalidOperationException("SnipIt needs a 24-bit colour X display to read the screen.");
                var row = new byte[width * 4];
                var target = bitmap.GetPixels();
                var left = clipped.X - area.X;
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(data + (nint)y * stride, row, 0, row.Length);
                    for (var x = 3; x < row.Length; x += 4)
                        row[x] = 255;
                    Marshal.Copy(row, 0, target + (nint)(y + clipped.Y - area.Y) * bitmap.RowBytes + left * 4, row.Length);
                }
                if (cursor)
                    DrawCursor(bitmap, area);
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            finally
            {
                // XDestroyImage is a macro for the image's own destroy function.
                Marshal.GetDelegateForFunctionPointer<DestroyImage>(Marshal.ReadIntPtr(image, 96))(image);
            }
        }
    }

    // The pointer as the X server shows it, from the XFixes extension: premultiplied ARGB, one pixel per long.
    private static void DrawCursor(SKBitmap bitmap, PixelRect area)
    {
        var cursor = XFixesGetCursorImage(Display);
        if (cursor == 0)
            return;
        try
        {
            int x = Marshal.ReadInt16(cursor, 0), y = Marshal.ReadInt16(cursor, 2);
            int width = (ushort)Marshal.ReadInt16(cursor, 4), height = (ushort)Marshal.ReadInt16(cursor, 6);
            int hotX = (ushort)Marshal.ReadInt16(cursor, 8), hotY = (ushort)Marshal.ReadInt16(cursor, 10);
            var pixels = Marshal.ReadIntPtr(cursor, 24);
            var left = x - hotX - area.X;
            var top = y - hotY - area.Y;
            var row = new byte[bitmap.RowBytes];
            for (var cy = 0; cy < height; cy++)
            {
                var targetY = top + cy;
                if (targetY < 0 || targetY >= bitmap.Height)
                    continue;
                var line = bitmap.GetPixels() + (nint)targetY * bitmap.RowBytes;
                Marshal.Copy(line, row, 0, row.Length);
                for (var cx = 0; cx < width; cx++)
                {
                    var targetX = left + cx;
                    if (targetX < 0 || targetX >= bitmap.Width)
                        continue;
                    var argb = (uint)Marshal.ReadInt64(pixels, (cy * width + cx) * 8);
                    var alpha = argb >> 24;
                    if (alpha == 0)
                        continue;
                    var at = targetX * 4;
                    // Premultiplied source over the screen.
                    row[at] = (byte)((argb & 0xff) + row[at] * (255 - alpha) / 255);
                    row[at + 1] = (byte)((argb >> 8 & 0xff) + row[at + 1] * (255 - alpha) / 255);
                    row[at + 2] = (byte)((argb >> 16 & 0xff) + row[at + 2] * (255 - alpha) / 255);
                }
                Marshal.Copy(row, 0, line, row.Length);
            }
        }
        finally { XFree(cursor); }
    }

    internal static bool IsOwnWindowAt(PixelPoint point) =>
        WindowAt(point, skipOwn: false) is { } window && window.Owner == Environment.ProcessId;

    // The top-most visible app window whose content contains the point, from the window manager's stacking list.
    internal static ClientWindow? WindowAt(PixelPoint point, bool skipOwn)
    {
        lock (Gate)
        {
            var stacking = WindowList(Root, "_NET_CLIENT_LIST_STACKING");
            for (var index = stacking.Length - 1; index >= 0; index--)
            {
                if (ClientBounds(stacking[index]) is not { } bounds || !bounds.Contains(point))
                    continue;
                var owner = Cardinal(stacking[index], "_NET_WM_PID");
                if (skipOwn && owner == Environment.ProcessId)
                    continue;
                return new ClientWindow(stacking[index], owner, bounds);
            }
            return null;
        }
    }

    // The window with its title bar and borders.
    internal static PixelRect FrameBounds(ClientWindow window)
    {
        lock (Gate)
        {
            var extents = Cardinals(window.Handle, "_NET_FRAME_EXTENTS");
            return extents.Length < 4 ? window.Bounds : new PixelRect(window.Bounds.X - (int)extents[0], window.Bounds.Y - (int)extents[2],
                window.Bounds.Width + (int)(extents[0] + extents[1]), window.Bounds.Height + (int)(extents[2] + extents[3]));
        }
    }

    // The content a scroll at this point would move: the scrolling part the app describes through AT-SPI if it
    // answers in time, or else the window's content.
    internal static ScrollView? ScrollViewAt(PixelPoint point)
    {
        if (WindowAt(point, skipOwn: true) is not { } window)
            return null;
        var area = window.Bounds.Intersect(DesktopBounds());
        var described = LinuxAccessibility.ScrollAreaAt(point, window.Owner);
        try
        {
            if (described.Wait(1500) && described.Result is { } element && element.Contains(point) &&
                element.Intersect(area) is { Width: >= 32, Height: >= 48 } visible)
                area = visible;
        }
        catch (AggregateException) { }
        return area is { Width: >= 32, Height: >= 48 } && area.Contains(point)
            ? new ScrollView((nint)window.Handle, window.Bounds, area, point, window.Owner) : null;
    }

    // Asks the window manager to bring the window forward and give it the keyboard.
    internal static void BringToFront(nuint window)
    {
        lock (Gate)
        {
            var message = new byte[192];
            BitConverter.TryWriteBytes(message.AsSpan(0), 33); // ClientMessage
            BitConverter.TryWriteBytes(message.AsSpan(16), 1); // send_event
            BitConverter.TryWriteBytes(message.AsSpan(32), (ulong)window);
            BitConverter.TryWriteBytes(message.AsSpan(40), (ulong)XInternAtom(Display, "_NET_ACTIVE_WINDOW", false));
            BitConverter.TryWriteBytes(message.AsSpan(48), 32);
            BitConverter.TryWriteBytes(message.AsSpan(56), 2L); // from a pager or similar tool
            XSendEvent(Display, Root, false, 0x180000 /* substructure redirect and notify */, message);
            XFlush(Display);
        }
    }

    internal static bool IsStillThere(ScrollView view) =>
        WindowAt(view.Point, skipOwn: true) is { } window && (nint)window.Handle == view.Root && window.Bounds == view.Frame;

    // Turns the wheel down as the mouse would, at the pointer: the pointer has to rest on the view. Each turn checks
    // the target first, so a closed, moved or covered window, or a pointer moved away, never gets the scroll.
    internal static bool ScrollDown(ScrollView view, int notches)
    {
        var pointer = PointerPosition();
        if (!IsStillThere(view) || !view.Area.Contains(pointer) || !IsStillThere(view with { Point = pointer }))
            return false;
        lock (Gate)
        {
            for (var turn = 0; turn < notches; turn++)
            {
                XTestFakeButtonEvent(Display, 5, true, 0);
                XTestFakeButtonEvent(Display, 5, false, 0);
            }
            XFlush(Display);
        }
        return true;
    }

    // Leaves only a ring of the window, `stroke` pixels wide, and lets clicks through all of it: the outline drawn
    // around a GIF recording.
    internal static void MakeOutline(TopLevel window, PixelSize size, int stroke)
    {
        if (window.TryGetPlatformHandle() is not { } handle || handle.Handle == 0)
            return;
        lock (Gate)
        {
            var rectangles = new short[]
            {
                0, 0, (short)size.Width, (short)stroke,
                0, (short)(size.Height - stroke), (short)size.Width, (short)stroke,
                0, 0, (short)stroke, (short)size.Height,
                (short)(size.Width - stroke), 0, (short)stroke, (short)size.Height
            };
            XShapeCombineRectangles(Display, (nuint)handle.Handle, 0 /* bounding */, 0, 0, rectangles, 4, 0 /* set */, 0);
            XShapeCombineRectangles(Display, (nuint)handle.Handle, 2 /* input */, 0, 0, [], 0, 0, 0);
            XFlush(Display);
        }
    }

    private static nuint[] WindowList(nuint window, string property)
    {
        if (XGetWindowProperty(Display, window, XInternAtom(Display, property, false), 0, 4096, false, 0,
                out _, out var format, out var count, out _, out var data) != 0 || data == 0)
            return [];
        try
        {
            if (format != 32)
                return [];
            var windows = new nuint[(int)count];
            for (var index = 0; index < windows.Length; index++)
                windows[index] = (nuint)Marshal.ReadInt64(data, index * 8);
            return windows;
        }
        finally { XFree(data); }
    }

    private static long[] Cardinals(nuint window, string property)
    {
        if (XGetWindowProperty(Display, window, XInternAtom(Display, property, false), 0, 64, false, 0,
                out _, out var format, out var count, out _, out var data) != 0 || data == 0)
            return [];
        try
        {
            if (format != 32)
                return [];
            var values = new long[(int)count];
            for (var index = 0; index < values.Length; index++)
                values[index] = Marshal.ReadInt64(data, index * 8);
            return values;
        }
        finally { XFree(data); }
    }

    private static int Cardinal(nuint window, string property) =>
        Cardinals(window, property) is { Length: > 0 } values ? (int)values[0] : 0;

    // Where a mapped window's content is on the root window. Null for a window that is not shown.
    private static PixelRect? ClientBounds(nuint window)
    {
        var attributes = new byte[136];
        lastError = 0;
        if (XGetWindowAttributes(Display, window, attributes) == 0 || BitConverter.ToInt32(attributes, 92) != 2 /* viewable */)
            return null;
        if (!XTranslateCoordinates(Display, window, Root, 0, 0, out var x, out var y, out _))
            return null;
        return new PixelRect(x, y, BitConverter.ToInt32(attributes, 8), BitConverter.ToInt32(attributes, 12));
    }

    // Keys taken from the whole desktop while the grab lasts, on a connection and thread of their own. Each key
    // is a key symbol with the modifiers that must be held; Caps Lock and Num Lock do not matter.
    internal sealed class KeyGrab : IDisposable
    {
        private readonly IntPtr connection;
        private readonly Thread thread;
        private readonly List<(int Code, uint Modifiers, Action Pressed)> keys = [];
        private volatile bool stopping;

        internal List<(uint Symbol, uint Modifiers)> Failed { get; } = [];

        internal KeyGrab(IEnumerable<(uint Symbol, uint Modifiers, Action Pressed)> wanted)
        {
            InstallErrorHandler();
            connection = XOpenDisplay(null);
            if (connection == 0)
                throw new InvalidOperationException("Could not connect to the X server.");
            lock (ownConnections)
                ownConnections.Add(connection);
            var root = XDefaultRootWindow(connection);
            var codes = KeyCodes(connection);
            foreach (var (symbol, modifiers, pressed) in wanted)
            {
                // A key symbol can sit on more than one key, such as Print on a keyboard's own key and a media key.
                var taken = 0;
                foreach (var code in codes.Where(entry => entry.Symbol == symbol).Select(entry => entry.Code))
                {
                    lastError = 0;
                    foreach (var locks in new uint[] { 0, 2, 0x10, 0x12 })
                        XGrabKey(connection, code, modifiers == 0x8000 ? 0x8000 : modifiers | locks, root, true, 1 /* async */, 1);
                    XSync(connection, false);
                    if (lastError != 0)
                    {
                        foreach (var locks in new uint[] { 0, 2, 0x10, 0x12 })
                            XUngrabKey(connection, code, modifiers == 0x8000 ? 0x8000 : modifiers | locks, root);
                        continue;
                    }
                    keys.Add((code, modifiers, pressed));
                    taken++;
                }
                if (taken == 0)
                    Failed.Add((symbol, modifiers));
            }
            thread = new Thread(Listen) { IsBackground = true, Name = "SnipIt X11 keys" };
            thread.Start();
        }

        // Each key code with the symbol it types without modifiers.
        private static List<(int Code, uint Symbol)> KeyCodes(IntPtr connection)
        {
            XDisplayKeycodes(connection, out var first, out var last);
            var mapping = XGetKeyboardMapping(connection, (byte)first, last - first + 1, out var perCode);
            var codes = new List<(int, uint)>();
            if (mapping == 0)
                return codes;
            try
            {
                for (var code = first; code <= last; code++)
                    codes.Add((code, (uint)Marshal.ReadInt64(mapping, (code - first) * perCode * 8)));
            }
            finally { XFree(mapping); }
            return codes;
        }

        private void Listen()
        {
            var buffer = new byte[192];
            while (!stopping)
            {
                if (XPending(connection) == 0)
                {
                    Thread.Sleep(15);
                    continue;
                }
                XNextEvent(connection, buffer);
                if (BitConverter.ToInt32(buffer, 0) != 2 /* KeyPress */)
                    continue;
                var state = BitConverter.ToUInt32(buffer, 80) & (1 | 4 | 8 | 0x40);
                var code = (int)BitConverter.ToUInt32(buffer, 84);
                foreach (var key in keys)
                {
                    if (key.Code == code && (key.Modifiers == 0x8000 || key.Modifiers == state))
                        Dispatcher.UIThread.Post(key.Pressed);
                }
            }
        }

        public void Dispose()
        {
            if (stopping)
                return;
            stopping = true;
            thread.Join(500);
            lock (ownConnections)
                ownConnections.Remove(connection);
            XCloseDisplay(connection);
        }
    }

    // Esc while the scrolling capture runs, whichever window has the keyboard.
    internal static IDisposable? TakeEscape(Action pressed)
    {
        var grab = new KeyGrab([(0xff1b, 0x8000 /* any modifiers */, pressed)]);
        if (grab.Failed.Count == 0)
            return grab;
        grab.Dispose();
        return null;
    }

    // A binding such as Ctrl+Shift+C or PrintScreen as an X key symbol and modifier mask.
    internal static bool TryParse(string binding, out uint symbol, out uint modifiers, out KeyGesture? gesture)
    {
        symbol = modifiers = 0;
        gesture = null;
        var parts = binding.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;
        var keyModifiers = KeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= 4; keyModifiers |= KeyModifiers.Control; break;
                case "shift": modifiers |= 1; keyModifiers |= KeyModifiers.Shift; break;
                case "alt": modifiers |= 8; keyModifiers |= KeyModifiers.Alt; break;
                case "win" or "super" or "meta": modifiers |= 0x40; keyModifiers |= KeyModifiers.Meta; break;
                default: return false;
            }
        }
        var name = parts[^1];
        if (name.Equals("PrintScreen", StringComparison.OrdinalIgnoreCase) || name.Equals("Print", StringComparison.OrdinalIgnoreCase))
        {
            symbol = 0xff61;
            gesture = new KeyGesture(Key.PrintScreen, keyModifiers);
            return true;
        }
        if (!Enum.TryParse<Key>(name, ignoreCase: true, out var key))
            return false;
        symbol = key switch
        {
            >= Key.A and <= Key.Z => (uint)('a' + (key - Key.A)),
            >= Key.D0 and <= Key.D9 => (uint)('0' + (key - Key.D0)),
            >= Key.F1 and <= Key.F12 => 0xffbeu + (uint)(key - Key.F1),
            _ => 0
        };
        // A letter or digit alone would take that key from every app.
        if (symbol == 0 || key is < Key.F1 or > Key.F12 && (modifiers & (4 | 8 | 0x40)) == 0)
            return false;
        gesture = new KeyGesture(key, keyModifiers);
        return true;
    }

    private delegate int XErrorHandler(IntPtr display, IntPtr error);
    private delegate int DestroyImage(IntPtr image);

    [DllImport(X11)] private static extern IntPtr XOpenDisplay(string? name);
    [DllImport(X11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(X11)] private static extern IntPtr XSetErrorHandler(XErrorHandler handler);
    [DllImport(X11)] private static extern nuint XDefaultRootWindow(IntPtr display);
    [DllImport(X11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(X11)] private static extern int XDisplayWidth(IntPtr display, int screen);
    [DllImport(X11)] private static extern int XDisplayHeight(IntPtr display, int screen);
    [DllImport(X11)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool XQueryPointer(IntPtr display, nuint window, out nuint root, out nuint child, out int rootX, out int rootY, out int windowX, out int windowY, out uint mask);
    [DllImport(X11)] private static extern int XQueryKeymap(IntPtr display, [Out] byte[] keys);
    [DllImport(X11)] private static extern byte XKeysymToKeycode(IntPtr display, nuint symbol);
    [DllImport(X11)] private static extern IntPtr XGetImage(IntPtr display, nuint drawable, int x, int y, uint width, uint height, nuint planes, int format);
    [DllImport(X11)] private static extern int XFree(IntPtr data);
    [DllImport(X11)] private static extern int XFlush(IntPtr display);
    [DllImport(X11)] private static extern int XSync(IntPtr display, [MarshalAs(UnmanagedType.Bool)] bool discard);
    [DllImport(X11)] private static extern nuint XInternAtom(IntPtr display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);
    [DllImport(X11)] private static extern int XGetWindowProperty(IntPtr display, nuint window, nuint property, long offset, long length, [MarshalAs(UnmanagedType.Bool)] bool delete, nuint type, out nuint actualType, out int actualFormat, out nuint count, out nuint bytesAfter, out IntPtr data);
    [DllImport(X11)] private static extern int XGetWindowAttributes(IntPtr display, nuint window, [Out] byte[] attributes);
    [DllImport(X11)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool XTranslateCoordinates(IntPtr display, nuint source, nuint target, int x, int y, out int targetX, out int targetY, out nuint child);
    [DllImport(X11)] private static extern int XSendEvent(IntPtr display, nuint window, [MarshalAs(UnmanagedType.Bool)] bool propagate, long mask, byte[] message);
    [DllImport(X11)] private static extern int XGrabKey(IntPtr display, int code, uint modifiers, nuint window, [MarshalAs(UnmanagedType.Bool)] bool ownerEvents, int pointerMode, int keyboardMode);
    [DllImport(X11)] private static extern int XUngrabKey(IntPtr display, int code, uint modifiers, nuint window);
    [DllImport(X11)] private static extern int XPending(IntPtr display);
    [DllImport(X11)] private static extern int XDisplayKeycodes(IntPtr display, out int first, out int last);
    [DllImport(X11)] private static extern IntPtr XGetKeyboardMapping(IntPtr display, byte first, int count, out int symbolsPerCode);
    [DllImport(X11)] private static extern int XNextEvent(IntPtr display, [Out] byte[] xevent);
    [DllImport(Xtst)] private static extern int XTestFakeButtonEvent(IntPtr display, uint button, [MarshalAs(UnmanagedType.Bool)] bool press, nuint delay);
    [DllImport(Xfixes)] private static extern IntPtr XFixesGetCursorImage(IntPtr display);
    [DllImport(Xext)] private static extern void XShapeCombineRectangles(IntPtr display, nuint window, int kind, int x, int y, short[] rectangles, int count, int operation, int ordering);
}
