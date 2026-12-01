using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace SnipIt.Desktop;

internal static class PlatformCapture
{
    internal static async Task<byte[]?> CaptureAsync(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux())
            return await LinuxPortal.CaptureAsync(cancellationToken);
        if (OperatingSystem.IsMacOS())
            return await CaptureMacAsync(cancellationToken);
        if (OperatingSystem.IsWindows())
            return (await WindowsCapture.SnapshotAsync(cancellationToken)).Png;

        throw new PlatformNotSupportedException("Screen capture is available on Windows, macOS and Linux.");
    }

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

    private static async Task<byte[]?> CaptureMacAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"snipit-{Guid.NewGuid():N}.png");
        var start = new ProcessStartInfo("/usr/sbin/screencapture")
        {
            UseShellExecute = false,
            RedirectStandardError = true
        };
        foreach (var argument in new[] { "-i", "-x", "-t", "png", path })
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
