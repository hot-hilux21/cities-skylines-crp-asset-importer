using System.IO.Compression;
using System.Text;

namespace CRPConverter.Core.Textures;

/// <summary>Minimal PNG (RGBA8) encoder and PNG helpers.</summary>
public static class PngEncoder
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(byte[] rgba, int width, int height)
    {
        if (rgba.Length < width * height * 4)
            throw new ArgumentException("RGBA buffer is smaller than width*height*4", nameof(rgba));

        using var output = new MemoryStream();
        output.Write(Signature);

        var ihdr = new byte[13];
        WriteUInt32BigEndian(ihdr, 0, (uint)width);
        WriteUInt32BigEndian(ihdr, 4, (uint)height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // color type RGBA
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(output, "IHDR", ihdr);

        var raw = new byte[(width * 4 + 1) * height];
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * (width * 4 + 1);
            raw[rowStart] = 0; // no filter
            Buffer.BlockCopy(rgba, y * width * 4, raw, rowStart + 1, width * 4);
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw, 0, raw.Length);

        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", Array.Empty<byte>());
        return output.ToArray();
    }

    public static (int Width, int Height)? TryReadPngSize(byte[] data, int offset = 0)
    {
        if (data.Length - offset < 24) return null;
        if (data[offset] != 0x89 || data[offset + 1] != 0x50 || data[offset + 2] != 0x4E || data[offset + 3] != 0x47)
            return null;
        if (data[offset + 12] != 'I' || data[offset + 13] != 'H' || data[offset + 14] != 'D' || data[offset + 15] != 'R')
            return null;

        var width = (data[offset + 16] << 24) | (data[offset + 17] << 16) | (data[offset + 18] << 8) | data[offset + 19];
        var height = (data[offset + 20] << 24) | (data[offset + 21] << 16) | (data[offset + 22] << 8) | data[offset + 23];
        return (width, height);
    }

    /// <summary>Trims trailing data after IEND so embedded PNGs stay valid in every importer.</summary>
    public static byte[] TrimToIend(byte[] data, int offset)
    {
        var pos = offset;
        if (data.Length - offset < 8) return data[offset..];
        pos += 8; // signature
        while (pos + 8 <= data.Length)
        {
            var length = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
            if (length < 0 || pos + 12 + length > data.Length) break;
            var type = Encoding.ASCII.GetString(data, pos + 4, 4);
            pos += 12 + length;
            if (type == "IEND") return data[offset..pos];
        }
        return data[offset..];
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        WriteUInt32BigEndian(stream, (uint)data.Length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        var crc = 0xFFFFFFFFu;
        foreach (var b in typeBytes) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        WriteUInt32BigEndian(stream, crc ^ 0xFFFFFFFF);
    }

    private static void WriteUInt32BigEndian(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private static void WriteUInt32BigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
