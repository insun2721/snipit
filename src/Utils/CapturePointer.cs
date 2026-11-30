using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SnipIt.Utils;

internal sealed class CapturePointer : SafeHandleZeroOrMinusOneIsInvalid
{
    private CapturePointer(nint cursor) : base(ownsHandle: true)
    {
        SetHandle(cursor);
    }

    internal static unsafe CapturePointer Create()
    {
        const int size = 32;
        const int hotspot = size / 2;
        const int dotSize = 2;
        const int hotspotBytes = 4;
        const int bitmapHeaderBytes = 40;
        const int colorBytes = size * size * 4;
        const int maskStride = size / 8;
        var resource = new byte[hotspotBytes + bitmapHeaderBytes + colorBytes + maskStride * size];
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(), hotspot);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(2), hotspot);

        // Cursor resource: hotspot, DIB header, bottom-up BGRA pixels, then a 1-bit AND mask.
        var header = resource.AsSpan(hotspotBytes, bitmapHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(header, bitmapHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], size);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], 2 * size);
        BinaryPrimitives.WriteUInt16LittleEndian(header[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[14..], 32);
        var pixels = resource.AsSpan(hotspotBytes + bitmapHeaderBytes, colorBytes);
        var mask = resource.AsSpan(hotspotBytes + bitmapHeaderBytes + colorBytes);
        mask.Fill(byte.MaxValue);
        for (var y = hotspot; y < hotspot + dotSize; y++)
        {
            var row = size - 1 - y;
            for (var x = hotspot; x < hotspot + dotSize; x++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(pixels[((row * size + x) * 4)..], 0xFFFF3030);
                mask[row * maskStride + x / 8] &= (byte)(byte.MaxValue ^ (1 << (7 - x % 8)));
            }
        }

        fixed (byte* data = resource)
        {
            var handle = CreateIconFromResourceEx(data, (uint)resource.Length, false, 0x00030000, size, size, 0);
            if (handle == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return new CapturePointer(handle);
        }
    }

    protected override bool ReleaseHandle() => DestroyCursor(handle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern unsafe nint CreateIconFromResourceEx(byte* data, uint length,
        [MarshalAs(UnmanagedType.Bool)] bool icon, uint version, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyCursor(nint cursor);
}
