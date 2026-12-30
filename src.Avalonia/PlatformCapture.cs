using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SnipIt.Desktop;

internal static class PlatformCapture
{
    internal static async Task<byte[]?> CaptureAsync(CancellationToken cancellationToken) =>
        await CaptureAsync(CaptureMode.Region, false, cancellationToken);

    // macOS captures with its own screenshot tool: a clicked window, the whole display under the pointer, or an area
    // when Settings asks for macOS's selection instead of MacAreaPicker. Linux always lets the desktop's portal ask what to capture.
    internal static async Task<byte[]?> CaptureAsync(CaptureMode mode, bool cursor, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux())
            return await LinuxPortal.CaptureAsync(mode != CaptureMode.Desktop, cancellationToken);
        if (OperatingSystem.IsMacOS())
            return await CaptureMacAsync(mode switch
            {
                // -w only lets a window be picked; -o leaves out its shadow.
                CaptureMode.Window => ["-i", "-w", "-o"],
                CaptureMode.Desktop => cursor ? ["-C", "-D", PointerDisplay().ToString()] : ["-D", PointerDisplay().ToString()],
                _ => ["-i"]
            }, cancellationToken);
        if (OperatingSystem.IsWindows())
            return (await WindowsCapture.SnapshotAsync(cancellationToken)).Png;

        throw new PlatformNotSupportedException("Screen capture is available on Windows, macOS and Linux.");
    }

    // One window by its number, without its shadow, whatever covers it.
    [SupportedOSPlatform("macos")]
    internal static async Task<byte[]> CaptureMacWindowAsync(nint window, CancellationToken cancellationToken) =>
        await CaptureMacAsync([$"-l{window}", "-o"], cancellationToken)
        ?? throw new InvalidOperationException("No window is at that place to capture.");

    [SupportedOSPlatform("macos")]
    internal static bool RequestMacScreenCaptureAccess()
    {
        if (CGPreflightScreenCaptureAccess())
            return true;
        CGRequestScreenCaptureAccess();
        return CGPreflightScreenCaptureAccess();
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGPreflightScreenCaptureAccess();

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CGRequestScreenCaptureAccess();

    // The number screencapture -D gives the display under the pointer: its place in the active display list, from 1.
    [SupportedOSPlatform("macos")]
    private static int PointerDisplay()
    {
        var pointerEvent = CGEventCreate(IntPtr.Zero);
        if (pointerEvent == IntPtr.Zero)
            return 1;
        try
        {
            var location = CGEventGetLocation(pointerEvent);
            var displays = new uint[1];
            if (CGGetDisplaysWithPoint(location, 1, displays, out var found) != 0 || found == 0)
                return 1;
            var active = new uint[16];
            if (CGGetActiveDisplayList((uint)active.Length, active, out var count) != 0)
                return 1;
            var index = Array.IndexOf(active, displays[0], 0, (int)count);
            return index < 0 ? 1 : index + 1;
        }
        finally
        {
            CFRelease(pointerEvent);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CGPoint
    {
        internal double X;
        internal double Y;
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern IntPtr CGEventCreate(IntPtr source);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern CGPoint CGEventGetLocation(IntPtr pointerEvent);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern int CGGetDisplaysWithPoint(CGPoint point, uint maxDisplays, [Out] uint[] displays, out uint matching);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static extern int CGGetActiveDisplayList(uint maxDisplays, [Out] uint[] displays, out uint count);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr value);

    private static async Task<byte[]?> CaptureMacAsync(string[] mode, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"snipit-{Guid.NewGuid():N}.png");
        var start = new ProcessStartInfo("/usr/sbin/screencapture")
        {
            UseShellExecute = false,
            RedirectStandardError = true
        };
        foreach (var argument in mode.Concat(["-x", "-t", "png", path]))
            start.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start macOS screenshot capture.");
            var errorTask = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                    await process.WaitForExitAsync();
                }
                throw;
            }

            var error = (await errorTask).Trim();
            if (File.Exists(path) && new FileInfo(path).Length > 0)
                return await File.ReadAllBytesAsync(path, cancellationToken);
            if (error.Length > 0)
                throw new InvalidOperationException($"macOS screenshot capture failed. {error}");
            return null;
        }
        finally
        {
            File.Delete(path);
        }
    }

}
