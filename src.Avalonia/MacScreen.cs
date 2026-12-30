using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using SkiaSharp;

namespace SnipIt.Desktop;

// Screen and input access on macOS for area selection, GIF recording and scrolling capture: reading the screen, the
// pointer, the windows under a point, and scrolling another app. Coordinates are screen points with the origin at
// the top left of the main display, the same ones Avalonia uses for windows on a Mac.
[SupportedOSPlatform("macos")]
internal static class MacScreen
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    // One turn of the wheel, in points; about what a mouse wheel notch moves a page.
    private const int PointsPerNotch = 80;

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint
    {
        internal double X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CGSize
    {
        internal double Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CGRect
    {
        internal CGPoint Origin;
        internal CGSize Size;

        internal CGRect(double x, double y, double width, double height)
        {
            Origin = new CGPoint { X = x, Y = y };
            Size = new CGSize { Width = width, Height = height };
        }

        internal PixelRect ToPixelRect()
        {
            var left = (int)Math.Floor(Origin.X);
            var top = (int)Math.Floor(Origin.Y);
            return new PixelRect(left, top, (int)Math.Ceiling(Origin.X + Size.Width) - left, (int)Math.Ceiling(Origin.Y + Size.Height) - top);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CFRange
    {
        internal nint Location, Length;
    }

    // A window on screen: its number, the process that owns it and where it stands.
    private readonly record struct ScreenWindow(int Number, int Owner, PixelRect Bounds);

    internal static PixelPoint PointerPosition()
    {
        var pointerEvent = CGEventCreate(0);
        try
        {
            var point = CGEventGetLocation(pointerEvent);
            return new PixelPoint((int)Math.Floor(point.X), (int)Math.Floor(point.Y));
        }
        finally { CFRelease(pointerEvent); }
    }

    // Part of the screen as a PNG at the display's own resolution (twice the points on a Retina display). Windows set
    // to stay out of captures, such as SnipIt's recording controls, are not in it. The PNG is compressed lightly:
    // GIF recording takes many of these a second, and they are only kept until the GIF or scrolling image is made.
    internal static byte[] Snapshot(PixelRect area, bool cursor)
    {
        using var bitmap = Capture(area, cursor, out _);
        using var pixels = bitmap.PeekPixels() ?? throw new InvalidOperationException("macOS could not capture the screen.");
        using var encoded = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1))
            ?? throw new InvalidOperationException("macOS could not capture the screen.");
        return encoded.ToArray();
    }

    // Every display as it looks now, to choose an area on.
    internal static List<StillDisplay> CaptureDisplays(bool cursor)
    {
        var displays = new uint[16];
        if (CGGetActiveDisplayList((uint)displays.Length, displays, out var count) != 0 || count == 0)
            throw new InvalidOperationException("macOS could not capture the screen.");
        var stills = new List<StillDisplay>();
        try
        {
            foreach (var display in displays.Take((int)count))
            {
                var bounds = CGDisplayBounds(display).ToPixelRect();
                var picture = Capture(bounds, cursor, out var profile);
                stills.Add(new StillDisplay(bounds, picture, profile));
            }
            return stills;
        }
        catch
        {
            foreach (var still in stills)
                still.Picture.Dispose();
            throw;
        }
    }

    // profile: the color profile the pixels are in, when macOS gives one with them.
    private static SKBitmap Capture(PixelRect area, bool cursor, out byte[]? profile)
    {
        profile = null;
        var image = CGWindowListCreateImage(new CGRect(area.X, area.Y, area.Width, area.Height), 1 /* on screen only */, 0, 0);
        if (image == 0)
            throw new InvalidOperationException("macOS could not capture the screen.");
        try
        {
            var width = (int)CGImageGetWidth(image);
            var height = (int)CGImageGetHeight(image);
            if (width <= 0 || height <= 0)
                throw new InvalidOperationException("macOS could not capture the screen.");
            var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            try
            {
                // The screen comes as 32-bit BGRA, which is copied as it is; another layout is drawn into the bitmap.
                var info = CGImageGetBitmapInfo(image);
                var copied = CGImageGetBitsPerPixel(image) == 32 && (info & 0x7000) == 0x2000 && (info & 0x1F) is 2 or 4 or 6 &&
                    CopyPixels(image, bitmap);
                if (!copied || cursor)
                    Draw(bitmap, copied ? 0 : image, cursor ? area : null);
                if (copied)
                    profile = ColorProfile(image);
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
        finally { CFRelease(image); }
    }

    private static byte[]? ColorProfile(IntPtr image)
    {
        var space = CGImageGetColorSpace(image);
        var data = space == 0 ? 0 : CGColorSpaceCopyICCData(space);
        if (data == 0)
            return null;
        try
        {
            var profile = new byte[CFDataGetLength(data)];
            Marshal.Copy(CFDataGetBytePtr(data), profile, 0, profile.Length);
            return profile.Length == 0 ? null : profile;
        }
        finally { CFRelease(data); }
    }

    private static bool CopyPixels(IntPtr image, SKBitmap bitmap)
    {
        var data = CGDataProviderCopyData(CGImageGetDataProvider(image));
        if (data == 0)
            return false;
        try
        {
            var stride = (int)CGImageGetBytesPerRow(image);
            var source = CFDataGetBytePtr(data);
            var target = bitmap.GetPixels();
            var row = new byte[bitmap.Width * 4];
            if ((long)stride * (bitmap.Height - 1) + row.Length > CFDataGetLength(data))
                return false;
            for (var y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(source + (nint)y * stride, row, 0, row.Length);
                Marshal.Copy(row, 0, target + (nint)y * bitmap.RowBytes, row.Length);
            }
            return true;
        }
        finally { CFRelease(data); }
    }

    // Draws the screen image, the pointer, or both into the bitmap.
    private static void Draw(SKBitmap bitmap, IntPtr screen, PixelRect? pointerArea)
    {
        var space = CGColorSpaceCreateDeviceRGB();
        // Premultiplied first, little endian: the BGRA layout of the bitmap.
        var context = CGBitmapContextCreate(bitmap.GetPixels(), (nuint)bitmap.Width, (nuint)bitmap.Height, 8, (nuint)bitmap.RowBytes, space, 2 | 2 << 12);
        CGColorSpaceRelease(space);
        if (context == 0)
            throw new InvalidOperationException("macOS could not capture the screen.");
        try
        {
            if (screen != 0)
                CGContextDrawImage(context, new CGRect(0, 0, bitmap.Width, bitmap.Height), screen);
            if (pointerArea is { } area)
                DrawCursor(context, area, bitmap.Width / (double)area.Width, bitmap.Height);
        }
        finally { CGContextRelease(context); }
    }

    // Draws the pointer as macOS shows it now, at its place in the area. A context's origin is its bottom left.
    private static void DrawCursor(IntPtr context, PixelRect area, double scale, int height)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var cursor = objc_msgSend(objc_getClass("NSCursor"), Selector("currentSystemCursor"));
            if (cursor == 0)
                return;
            var image = objc_msgSend(cursor, Selector("image"));
            if (image == 0)
                return;
            var size = objc_msgSend_size(image, Selector("size"));
            var hotSpot = objc_msgSend_point(cursor, Selector("hotSpot"));
            var cgImage = objc_msgSend(image, Selector("CGImageForProposedRect:context:hints:"), 0, 0, 0);
            if (cgImage == 0)
                return;
            var pointer = CGEventLocation();
            var left = (pointer.X - hotSpot.X - area.X) * scale;
            var top = (pointer.Y - hotSpot.Y - area.Y) * scale;
            CGContextDrawImage(context, new CGRect(left, height - top - size.Height * scale, size.Width * scale, size.Height * scale), cgImage);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    private static CGPoint CGEventLocation()
    {
        var pointerEvent = CGEventCreate(0);
        try { return CGEventGetLocation(pointerEvent); }
        finally { CFRelease(pointerEvent); }
    }

    // NSWindowSharingNone: the window is left out of screenshots and screen recordings, as on Windows.
    internal static void ExcludeFromCapture(TopLevel window) => Send(window, "setSharingType:", 0);

    // The outline around a recording lets clicks through to what is under it and casts no shadow.
    internal static void MakeOutline(TopLevel window)
    {
        Send(window, "setIgnoresMouseEvents:", 1);
        Send(window, "setHasShadow:", 0);
    }

    // A window that covers a whole display: above the menu bar, the Dock and full-screen apps, on every Space, and
    // without a shadow or an opening animation.
    internal static void CoverDisplay(TopLevel window)
    {
        Send(window, "setLevel:", 1000); // NSScreenSaverWindowLevel
        Send(window, "setCollectionBehavior:", 1 | 1 << 4 | 1 << 6 | 1 << 8); // all Spaces, stationary, no window cycling, beside full screen
        Send(window, "setAnimationBehavior:", 2); // none
        Send(window, "setHasShadow:", 0);
    }

    private static void Send(TopLevel window, string selector, nint value)
    {
        if (window.TryGetPlatformHandle() is not { } handle || handle.Handle == 0)
            return;
        var target = handle.Handle;
        if (handle.HandleDescriptor == "NSView")
            target = objc_msgSend(target, Selector("window"));
        if (target != 0)
            objc_msgSend(target, Selector(selector), value);
    }

    // Whether SnipIt may read other apps' controls and scroll them: the Accessibility permission. With prompt, macOS
    // offers to open its settings and lists SnipIt there.
    internal static bool AccessibilityTrusted(bool prompt)
    {
        var trusted = AXIsProcessTrusted();
        if (trusted || !prompt)
            return trusted;
        var key = CFString("AXTrustedCheckOptionPrompt");
        var yes = Marshal.ReadIntPtr(NativeLibrary.GetExport(CoreFoundationLibrary.Value, "kCFBooleanTrue"));
        var options = CFDictionaryCreate(0, [key], [yes], 1,
            NativeLibrary.GetExport(CoreFoundationLibrary.Value, "kCFTypeDictionaryKeyCallBacks"),
            NativeLibrary.GetExport(CoreFoundationLibrary.Value, "kCFTypeDictionaryValueCallBacks"));
        try { return AXIsProcessTrustedWithOptions(options); }
        finally
        {
            CFRelease(options);
            CFRelease(key);
        }
    }

    internal static bool IsOwnWindowAt(PixelPoint point) =>
        WindowAt(point, skipOwn: false) is { } window && window.Owner == Environment.ProcessId;

    // The content a scroll at this point would move: the innermost scroll area the app describes through
    // Accessibility, or else the whole window under the point. Null when nothing there can be captured.
    internal static ScrollView? ScrollViewAt(PixelPoint point)
    {
        if (WindowAt(point, skipOwn: true) is not { } window)
            return null;
        var area = window.Bounds.Intersect(DisplayBounds(window.Bounds));
        // Another process answers this, so it gets its own thread and a deadline.
        var described = Task.Run(() => ScrollAreaAt(point, window.Owner));
        try
        {
            if (described.Wait(1500) && described.Result is { } element && element.Contains(point) &&
                element.Intersect(area) is { Width: >= 32, Height: >= 48 } visible)
                area = visible;
        }
        catch (AggregateException) { }
        return area is { Width: >= 32, Height: >= 48 } && area.Contains(point)
            ? new ScrollView(window.Number, window.Bounds, area, point, window.Owner) : null;
    }

    // The process in front, or 0 when that is SnipIt itself or cannot be told.
    internal static int FrontProcess()
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var application = objc_msgSend(objc_msgSend(objc_getClass("NSWorkspace"), Selector("sharedWorkspace")), Selector("frontmostApplication"));
            var process = application == 0 ? 0 : (int)objc_msgSend(application, Selector("processIdentifier"));
            return process <= 0 || process == Environment.ProcessId ? 0 : process;
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    // Gives the keyboard back to an app that SnipIt's selection took it from.
    internal static void BringToFront(int process)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var application = objc_msgSend_object(objc_getClass("NSRunningApplication"), Selector("runningApplicationWithProcessIdentifier:"), process);
            if (application != 0)
                objc_msgSend(application, Selector("activateWithOptions:"), 2 /* even though another app is active */);
        }
        finally { objc_autoreleasePoolPop(pool); }
    }

    internal static void BringToFront(ScrollView view)
    {
        var application = AXUIElementCreateApplication(view.Owner);
        if (application == 0)
            return;
        var attribute = CFString("AXFrontmost");
        try
        {
            AXUIElementSetAttributeValue(application, attribute,
                Marshal.ReadIntPtr(NativeLibrary.GetExport(CoreFoundationLibrary.Value, "kCFBooleanTrue")));
        }
        finally
        {
            CFRelease(attribute);
            CFRelease(application);
        }
    }

    // True while the same window still stands at the same place under the view's point.
    internal static bool IsStillThere(ScrollView view) =>
        WindowAt(view.Point, skipOwn: true) is { } window && window.Number == view.Root && window.Bounds == view.Frame;

    // Scrolls the view down as the mouse wheel would, at the pointer: apps on a Mac take scrolling only from there.
    // The pointer has to rest on the view, and each turn checks the target first, so a closed, moved or covered
    // window, or a pointer moved away, never passes the scroll on to something else.
    internal static bool ScrollDown(ScrollView view, int notches)
    {
        var pointer = PointerPosition();
        if (!IsStillThere(view) || !view.Area.Contains(pointer) || !IsStillThere(view with { Point = pointer }))
            return false;
        var scroll = CGEventCreateScrollWheelEvent2(0, 0 /* pixels */, 1, -PointsPerNotch * notches, 0, 0);
        if (scroll == 0)
            return false;
        try
        {
            CGEventPost(0 /* HID */, scroll);
            return true;
        }
        finally { CFRelease(scroll); }
    }

    internal static bool EscapeDown() => CGEventSourceKeyState(0, 0x35);

    // Command, Shift, Option or Control held with a scroll zooms or scrolls sideways in many apps.
    internal static bool ModifierDown() => (CGEventSourceFlagsState(0) & (0x20000 | 0x40000 | 0x80000 | 0x100000)) != 0;

    // macOS's own screenshot sound.
    internal static void PlaySound()
    {
        const string sound = "/System/Library/Components/CoreAudio.component/Contents/SharedSupport/SystemSounds/system/Screen Capture.aif";
        try
        {
            using var player = Process.Start(new ProcessStartInfo("/usr/bin/afplay")
            {
                ArgumentList = { File.Exists(sound) ? sound : "/System/Library/Sounds/Tink.aiff" },
                UseShellExecute = false
            });
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    // The windows of other apps that an area selection can turn to, the front one first.
    internal static List<CaptureWindow> CaptureWindows() =>
        [.. ScreenWindows().Where(window => window.Owner != Environment.ProcessId).Select(window => new CaptureWindow(window.Number, window.Bounds))];

    // The front-most ordinary window that contains the point.
    private static ScreenWindow? WindowAt(PixelPoint point, bool skipOwn)
    {
        foreach (var window in ScreenWindows())
            if (window.Bounds.Contains(point) && !(skipOwn && window.Owner == Environment.ProcessId))
                return window;
        return null;
    }

    // The ordinary windows on screen from front to back. Menu bar, Dock and other system layers do not count.
    private static List<ScreenWindow> ScreenWindows()
    {
        var windows = new List<ScreenWindow>();
        var list = CGWindowListCopyWindowInfo(1 | 16 /* on screen, without desktop elements */, 0);
        if (list == 0)
            return windows;
        var numberKey = CFString("kCGWindowNumber");
        var ownerKey = CFString("kCGWindowOwnerPID");
        var layerKey = CFString("kCGWindowLayer");
        var boundsKey = CFString("kCGWindowBounds");
        var alphaKey = CFString("kCGWindowAlpha");
        try
        {
            var count = CFArrayGetCount(list);
            for (nint index = 0; index < count; index++)
            {
                var info = CFArrayGetValueAtIndex(list, index);
                if (!Number(info, layerKey, out var layer) || layer is < 0 or >= 20 ||
                    !Number(info, ownerKey, out var owner) || !Number(info, numberKey, out var number))
                    continue;
                var alpha = CFDictionaryGetValue(info, alphaKey);
                if (alpha != 0 && CFNumberGetValue(alpha, 13 /* double */, out double opacity) && opacity <= 0)
                    continue;
                var boundsInfo = CFDictionaryGetValue(info, boundsKey);
                if (boundsInfo == 0 || !CGRectMakeWithDictionaryRepresentation(boundsInfo, out var rect))
                    continue;
                windows.Add(new ScreenWindow(number, owner, rect.ToPixelRect()));
            }
            return windows;
        }
        finally
        {
            foreach (var key in new[] { numberKey, ownerKey, layerKey, boundsKey, alphaKey })
                CFRelease(key);
            CFRelease(list);
        }

        static bool Number(IntPtr info, IntPtr key, out int value)
        {
            value = 0;
            var number = CFDictionaryGetValue(info, key);
            return number != 0 && CFNumberGetValue(number, 9 /* int */, out value);
        }
    }

    // The displays a window stands on, so the parts of it off screen are left out.
    private static PixelRect DisplayBounds(PixelRect window)
    {
        var displays = new uint[16];
        if (CGGetActiveDisplayList((uint)displays.Length, displays, out var count) != 0)
            return window;
        PixelRect? union = null;
        foreach (var display in displays.Take((int)count))
        {
            var bounds = CGDisplayBounds(display).ToPixelRect();
            if (bounds.Intersects(window))
                union = union?.Union(bounds) ?? bounds;
        }
        return union ?? window;
    }

    private static PixelRect? ScrollAreaAt(PixelPoint point, int owner)
    {
        // Asked of the app itself: the system-wide element does not answer for every app.
        var system = AXUIElementCreateApplication(owner);
        if (system == 0)
            return null;
        var roleKey = CFString("AXRole");
        var parentKey = CFString("AXParent");
        var positionKey = CFString("AXPosition");
        var sizeKey = CFString("AXSize");
        var element = IntPtr.Zero;
        try
        {
            AXUIElementSetMessagingTimeout(system, 1f);
            if (AXUIElementCopyElementAtPosition(system, point.X + .5f, point.Y + .5f, out element) != 0 || element == 0)
                return null;
            for (var depth = 0; depth < 40 && element != 0; depth++)
            {
                if (Attribute(element, roleKey) is var role && role != 0)
                {
                    var isScrollArea = Text(role) == "AXScrollArea";
                    CFRelease(role);
                    if (isScrollArea && Frame(element) is { } frame)
                        return frame;
                }
                var parent = Attribute(element, parentKey);
                CFRelease(element);
                element = parent;
            }
            return null;
        }
        finally
        {
            if (element != 0)
                CFRelease(element);
            foreach (var key in new[] { roleKey, parentKey, positionKey, sizeKey })
                CFRelease(key);
            CFRelease(system);
        }

        PixelRect? Frame(IntPtr target)
        {
            var position = Attribute(target, positionKey);
            var size = Attribute(target, sizeKey);
            try
            {
                if (position == 0 || size == 0 || !AXValueGetValue(position, 1, out CGPoint origin) || !AXValueGetValue(size, 2, out CGSize extent))
                    return null;
                return new CGRect(origin.X, origin.Y, extent.Width, extent.Height).ToPixelRect();
            }
            finally
            {
                if (position != 0)
                    CFRelease(position);
                if (size != 0)
                    CFRelease(size);
            }
        }
    }

    private static IntPtr Attribute(IntPtr element, IntPtr name) =>
        AXUIElementCopyAttributeValue(element, name, out var value) == 0 ? value : 0;

    private static string Text(IntPtr value)
    {
        if (CFGetTypeID(value) != CFStringGetTypeID())
            return "";
        var length = CFStringGetLength(value);
        var characters = new char[length];
        CFStringGetCharacters(value, new CFRange { Location = 0, Length = length }, characters);
        return new string(characters);
    }

    private static IntPtr CFString(string text) => CFStringCreateWithCharacters(0, text, text.Length);

    private static IntPtr Selector(string name) => sel_registerName(name);

    private static readonly Lazy<IntPtr> CoreGraphicsLibrary = new(() => NativeLibrary.Load(CoreGraphics));
    private static readonly Lazy<IntPtr> CoreFoundationLibrary = new(() => NativeLibrary.Load(CoreFoundation));

    [DllImport(CoreGraphics)] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(CoreGraphics)] private static extern CGPoint CGEventGetLocation(IntPtr pointerEvent);
    [DllImport(CoreGraphics)] private static extern IntPtr CGEventCreateScrollWheelEvent2(IntPtr source, int units, uint wheelCount, int wheel1, int wheel2, int wheel3);
    [DllImport(CoreGraphics)] private static extern void CGEventPost(int tap, IntPtr inputEvent);
    [DllImport(CoreGraphics)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CGEventSourceKeyState(int state, ushort key);
    [DllImport(CoreGraphics)] private static extern ulong CGEventSourceFlagsState(int state);
    [DllImport(CoreGraphics)] private static extern IntPtr CGWindowListCreateImage(CGRect bounds, uint listOption, uint windowId, uint imageOption);
    [DllImport(CoreGraphics)] private static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);
    [DllImport(CoreGraphics)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CGRectMakeWithDictionaryRepresentation(IntPtr dictionary, out CGRect rect);
    [DllImport(CoreGraphics)] private static extern int CGGetActiveDisplayList(uint maxDisplays, [Out] uint[] displays, out uint count);
    [DllImport(CoreGraphics)] private static extern CGRect CGDisplayBounds(uint display);
    [DllImport(CoreGraphics)] private static extern nuint CGImageGetWidth(IntPtr image);
    [DllImport(CoreGraphics)] private static extern nuint CGImageGetHeight(IntPtr image);
    [DllImport(CoreGraphics)] private static extern nuint CGImageGetBitsPerPixel(IntPtr image);
    [DllImport(CoreGraphics)] private static extern uint CGImageGetBitmapInfo(IntPtr image);
    [DllImport(CoreGraphics)] private static extern nuint CGImageGetBytesPerRow(IntPtr image);
    [DllImport(CoreGraphics)] private static extern IntPtr CGImageGetDataProvider(IntPtr image);
    [DllImport(CoreGraphics)] private static extern IntPtr CGImageGetColorSpace(IntPtr image);
    [DllImport(CoreGraphics)] private static extern IntPtr CGColorSpaceCopyICCData(IntPtr space);
    [DllImport(CoreGraphics)] private static extern IntPtr CGDataProviderCopyData(IntPtr provider);
    [DllImport(CoreGraphics)] private static extern IntPtr CGColorSpaceCreateDeviceRGB();
    [DllImport(CoreGraphics)] private static extern void CGColorSpaceRelease(IntPtr space);
    [DllImport(CoreGraphics)] private static extern IntPtr CGBitmapContextCreate(IntPtr data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, IntPtr space, uint bitmapInfo);
    [DllImport(CoreGraphics)] private static extern void CGContextDrawImage(IntPtr context, CGRect rect, IntPtr image);
    [DllImport(CoreGraphics)] private static extern void CGContextRelease(IntPtr context);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
    [DllImport(CoreFoundation)] private static extern IntPtr CFDataGetBytePtr(IntPtr data);
    [DllImport(CoreFoundation)] private static extern nint CFDataGetLength(IntPtr data);
    [DllImport(CoreFoundation)] private static extern nint CFArrayGetCount(IntPtr array);
    [DllImport(CoreFoundation)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);
    [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
    [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallBacks, IntPtr valueCallBacks);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CFNumberGetValue(IntPtr number, int type, out int value);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool CFNumberGetValue(IntPtr number, int type, out double value);
    [DllImport(CoreFoundation, CharSet = CharSet.Unicode)] private static extern IntPtr CFStringCreateWithCharacters(IntPtr allocator, string characters, nint length);
    [DllImport(CoreFoundation)] private static extern nint CFStringGetLength(IntPtr text);
    [DllImport(CoreFoundation, CharSet = CharSet.Unicode)] private static extern void CFStringGetCharacters(IntPtr text, CFRange range, [Out] char[] buffer);
    [DllImport(CoreFoundation)] private static extern nuint CFGetTypeID(IntPtr value);
    [DllImport(CoreFoundation)] private static extern nuint CFStringGetTypeID();
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool AXIsProcessTrusted();
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool AXIsProcessTrustedWithOptions(IntPtr options);
    [DllImport(ApplicationServices)] private static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(ApplicationServices)] private static extern int AXUIElementSetMessagingTimeout(IntPtr element, float seconds);
    [DllImport(ApplicationServices)] private static extern int AXUIElementCopyElementAtPosition(IntPtr application, float x, float y, out IntPtr element);
    [DllImport(ApplicationServices)] private static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);
    [DllImport(ApplicationServices)] private static extern int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool AXValueGetValue(IntPtr value, int type, out CGPoint point);
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.U1)] private static extern bool AXValueGetValue(IntPtr value, int type, out CGSize size);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(ObjC)] private static extern IntPtr objc_msgSend(IntPtr target, IntPtr selector);
    [DllImport(ObjC)] private static extern void objc_msgSend(IntPtr target, IntPtr selector, nint value);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr objc_msgSend_object(IntPtr target, IntPtr selector, nint value);
    [DllImport(ObjC)] private static extern IntPtr objc_msgSend(IntPtr target, IntPtr selector, IntPtr first, IntPtr second, IntPtr third);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern CGSize objc_msgSend_size(IntPtr target, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern CGPoint objc_msgSend_point(IntPtr target, IntPtr selector);
}
