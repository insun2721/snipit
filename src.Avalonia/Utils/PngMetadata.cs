using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace SnipIt.Utils;

internal static class PngMetadata
{
    // The PNG with the screen's color profile and its pixels per point written after the header, as macOS's own
    // screenshots have them: colors stay true on other screens, and a Retina capture opens at the size it was seen.
    internal static byte[] Add(byte[] png, byte[]? profile, double scale)
    {
        const int header = 8 + 25; // the signature and the IHDR chunk
        using var result = new MemoryStream(png.Length + (profile?.Length ?? 0) + 64);
        result.Write(png, 0, header);
        if (profile is not null)
        {
            using var data = new MemoryStream();
            data.Write(Encoding.ASCII.GetBytes("ICC Profile\0\0")); // its name, and compression method 0
            using (var zlib = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true))
                zlib.Write(profile);
            WriteChunk(result, "iCCP", data.ToArray());
        }
        var density = new byte[9];
        var perMetre = (uint)Math.Round(72 * scale / 0.0254);
        BinaryPrimitives.WriteUInt32BigEndian(density, perMetre);
        BinaryPrimitives.WriteUInt32BigEndian(density.AsSpan(4), perMetre);
        density[8] = 1; // the unit is the metre
        WriteChunk(result, "pHYs", density);
        result.Write(png, header, png.Length - header);
        return result.ToArray();
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
        output.Write(body);
        var crc = uint.MaxValue;
        foreach (var value in body)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? 0xEDB88320 ^ crc >> 1 : crc >> 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        output.Write(number);
    }
}
