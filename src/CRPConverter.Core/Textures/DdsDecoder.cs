namespace CRPConverter.Core.Textures;

/// <summary>Decoded RGBA32 image.</summary>
public sealed class DecodedImage
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Rgba { get; init; } = Array.Empty<byte>();
    public string SourceFormat { get; init; } = "";

    public bool HasAlpha
    {
        get
        {
            for (var i = 3; i < Rgba.Length; i += 4)
                if (Rgba[i] != 255) return true;
            return false;
        }
    }
}

/// <summary>Decodes DDS (BC1/BC2/BC3/BC5 and uncompressed RGB(A)) to RGBA32. Only mip 0 is decoded.</summary>
public static class DdsDecoder
{
    private const uint DdsMagic = 0x20534444; // "DDS "
    private const uint DdpfFourCc = 0x4;
    private const uint DdpfRgb = 0x40;
    private const uint DdpfAlphaPixels = 0x1;

    public static bool IsDds(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && BitConverter.ToUInt32(data[..4]) == DdsMagic;

    public static DecodedImage? Decode(byte[] data, int start = 0)
    {
        if (data.Length - start < 128 || !IsDds(data.AsSpan(start, 4)))
            return null;

        try
        {
            var height = BitConverter.ToInt32(data, start + 12);
            var width = BitConverter.ToInt32(data, start + 16);
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
                return null;

            var fourCc = BitConverter.ToUInt32(data, start + 84);
            var pfFlags = BitConverter.ToUInt32(data, start + 80);
            var rgbBits = BitConverter.ToUInt32(data, start + 88);
            var rMask = BitConverter.ToUInt32(data, start + 92);
            var gMask = BitConverter.ToUInt32(data, start + 96);
            var bMask = BitConverter.ToUInt32(data, start + 100);
            var aMask = BitConverter.ToUInt32(data, start + 104);

            var dataOffset = start + 128;
            var codec = fourCc;

            if (fourCc == 0x30315844) // "DX10"
            {
                if (data.Length - dataOffset < 20) return null;
                var dxgi = BitConverter.ToInt32(data, dataOffset);
                dataOffset += 20;
                codec = dxgi switch
                {
                    71 or 72 => 0x31545844, // BC1
                    74 or 75 => 0x33545844, // BC2
                    77 or 78 => 0x35545844, // BC3
                    83 => 0x35495441,      // BC5
                    _ => 0
                };
                if (codec == 0) return null;
            }

            var rgba = new byte[width * height * 4];
            var formatName = "";

            if ((pfFlags & DdpfFourCc) != 0)
            {
                switch (codec)
                {
                    case 0x31545844: // DXT1
                        DecodeBc1(data, dataOffset, width, height, rgba, allowAlpha: true);
                        formatName = "DDS BC1/DXT1";
                        break;
                    case 0x33545844: // DXT3
                        DecodeBc2(data, dataOffset, width, height, rgba);
                        formatName = "DDS BC2/DXT3";
                        break;
                    case 0x35545844: // DXT5
                        DecodeBc3(data, dataOffset, width, height, rgba);
                        formatName = "DDS BC3/DXT5";
                        break;
                    case 0x35495441: // ATI2 / BC5
                        DecodeBc5(data, dataOffset, width, height, rgba);
                        formatName = "DDS BC5/ATI2";
                        break;
                    default:
                        return null;
                }
            }
            else if ((pfFlags & DdpfRgb) != 0 && rgbBits is 24 or 32)
            {
                DecodeUncompressed(data, dataOffset, width, height, rgba, rgbBits, rMask, gMask, bMask,
                    (pfFlags & DdpfAlphaPixels) != 0 ? aMask : 0);
                formatName = $"DDS RGB{rgbBits}";
            }
            else
            {
                return null;
            }

            FlipVertically(rgba, width, height);

            return new DecodedImage { Width = width, Height = height, Rgba = rgba, SourceFormat = formatName };
        }
        catch
        {
            return null;
        }
    }

    private static int Mip0Blocks(int width, int height, int blockBytes) =>
        Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * blockBytes;

    private static void DecodeBc1(byte[] src, int offset, int width, int height, byte[] dst, bool allowAlpha)
    {
        var blockBytes = 8;
        var needed = Mip0Blocks(width, height, blockBytes);
        if (src.Length - offset < needed) return;

        var bw = Math.Max(1, (width + 3) / 4);
        var bh = Math.Max(1, (height + 3) / 4);
        for (var by = 0; by < bh; by++)
        for (var bx = 0; bx < bw; bx++)
        {
            var colors = DecodeColorEndpoints(src, offset, allowAlpha, out var indices);
            offset += blockBytes;
            BlitBlock(dst, width, height, bx * 4, by * 4, colors, indices);
        }
    }

    private static void DecodeBc2(byte[] src, int offset, int width, int height, byte[] dst)
    {
        const int blockBytes = 16;
        if (src.Length - offset < Mip0Blocks(width, height, blockBytes)) return;

        var bw = Math.Max(1, (width + 3) / 4);
        var bh = Math.Max(1, (height + 3) / 4);
        for (var by = 0; by < bh; by++)
        for (var bx = 0; bx < bw; bx++)
        {
            var alphaBits = (ulong)BitConverter.ToUInt64(src, offset);
            var colors = DecodeColorEndpoints(src, offset + 8, allowAlpha: false, out var indices);
            var alphas = new byte[16];
            for (var i = 0; i < 16; i++) alphas[i] = (byte)(((alphaBits >> (i * 4)) & 0xF) * 17);
            BlitBlock(dst, width, height, bx * 4, by * 4, colors, indices, alphas);
            offset += blockBytes;
        }
    }

    private static void DecodeBc3(byte[] src, int offset, int width, int height, byte[] dst)
    {
        const int blockBytes = 16;
        if (src.Length - offset < Mip0Blocks(width, height, blockBytes)) return;

        var bw = Math.Max(1, (width + 3) / 4);
        var bh = Math.Max(1, (height + 3) / 4);
        for (var by = 0; by < bh; by++)
        for (var bx = 0; bx < bw; bx++)
        {
            var alphas = DecodeAlphaBlock(src, offset);
            var colors = DecodeColorEndpoints(src, offset + 8, allowAlpha: false, out var indices);
            BlitBlock(dst, width, height, bx * 4, by * 4, colors, indices, alphas);
            offset += blockBytes;
        }
    }

    private static void DecodeBc5(byte[] src, int offset, int width, int height, byte[] dst)
    {
        const int blockBytes = 16;
        if (src.Length - offset < Mip0Blocks(width, height, blockBytes)) return;

        var bw = Math.Max(1, (width + 3) / 4);
        var bh = Math.Max(1, (height + 3) / 4);
        for (var by = 0; by < bh; by++)
        for (var bx = 0; bx < bw; bx++)
        {
            var red = DecodeAlphaBlock(src, offset);
            var green = DecodeAlphaBlock(src, offset + 8);
            for (var py = 0; py < 4; py++)
            for (var px = 0; px < 4; px++)
            {
                var x = bx * 4 + px;
                var y = by * 4 + py;
                if (x >= width || y >= height) continue;
                var i = py * 4 + px;
                var nx = red[i] / 255f * 2f - 1f;
                var ny = green[i] / 255f * 2f - 1f;
                var nz = MathF.Sqrt(Math.Clamp(1f - nx * nx - ny * ny, 0f, 1f));
                var di = (y * width + x) * 4;
                dst[di] = red[i];
                dst[di + 1] = green[i];
                dst[di + 2] = (byte)Math.Clamp((int)((nz * 0.5f + 0.5f) * 255f), 0, 255);
                dst[di + 3] = 255;
            }
            offset += blockBytes;
        }
    }

    private static byte[] DecodeAlphaBlock(byte[] src, int offset)
    {
        var result = new byte[16];
        var a0 = src[offset];
        var a1 = src[offset + 1];
        var bits = 0UL;
        for (var i = 0; i < 6; i++) bits |= (ulong)src[offset + 2 + i] << (8 * i);

        var table = new int[8];
        table[0] = a0;
        table[1] = a1;
        if (a0 > a1)
            for (var i = 1; i <= 6; i++) table[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        else
        {
            for (var i = 1; i <= 4; i++) table[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            table[6] = 0;
            table[7] = 255;
        }

        for (var i = 0; i < 16; i++) result[i] = (byte)table[(bits >> (3 * i)) & 7];
        return result;
    }

    private static byte[,] DecodeColorEndpoints(byte[] src, int offset, bool allowAlpha, out byte[] indices)
    {
        var c0 = (ushort)(src[offset] | (src[offset + 1] << 8));
        var c1 = (ushort)(src[offset + 2] | (src[offset + 3] << 8));
        var colors = new byte[4, 4];

        SetColor(colors, 0, c0);
        SetColor(colors, 1, c1);

        if (c0 > c1 || !allowAlpha)
        {
            for (var ch = 0; ch < 3; ch++)
            {
                colors[2, ch] = (byte)((2 * colors[0, ch] + colors[1, ch]) / 3);
                colors[3, ch] = (byte)((colors[0, ch] + 2 * colors[1, ch]) / 3);
            }
            colors[2, 3] = 255;
            colors[3, 3] = 255;
        }
        else
        {
            for (var ch = 0; ch < 3; ch++)
                colors[2, ch] = (byte)((colors[0, ch] + colors[1, ch]) / 2);
            colors[2, 3] = 255;
            colors[3, 3] = 0;
        }

        var bits = BitConverter.ToUInt32(src, offset + 4);
        indices = new byte[16];
        for (var i = 0; i < 16; i++) indices[i] = (byte)((bits >> (2 * i)) & 3);
        return colors;
    }

    private static void SetColor(byte[,] colors, int index, ushort c)
    {
        colors[index, 0] = (byte)(((c >> 11) & 0x1F) * 255 / 31);
        colors[index, 1] = (byte)(((c >> 5) & 0x3F) * 255 / 63);
        colors[index, 2] = (byte)((c & 0x1F) * 255 / 31);
        colors[index, 3] = 255;
    }

    private static void BlitBlock(byte[] dst, int width, int height, int x0, int y0, byte[,] colors, byte[] indices, byte[]? alphas = null)
    {
        for (var py = 0; py < 4; py++)
        for (var px = 0; px < 4; px++)
        {
            var x = x0 + px;
            var y = y0 + py;
            if (x >= width || y >= height) continue;
            var ci = indices[py * 4 + px];
            var di = (y * width + x) * 4;
            dst[di] = colors[ci, 0];
            dst[di + 1] = colors[ci, 1];
            dst[di + 2] = colors[ci, 2];
            dst[di + 3] = alphas != null ? alphas[py * 4 + px] : colors[ci, 3];
        }
    }

    private static void DecodeUncompressed(byte[] src, int offset, int width, int height, byte[] dst,
        uint bits, uint rMask, uint gMask, uint bMask, uint aMask)
    {
        var bytesPerPixel = (int)(bits / 8);
        if (src.Length - offset < width * height * bytesPerPixel) return;

        for (var i = 0; i < width * height; i++)
        {
            var p = offset + i * bytesPerPixel;
            uint value = bytesPerPixel == 4
                ? BitConverter.ToUInt32(src, p)
                : (uint)(src[p] | (src[p + 1] << 8) | (src[p + 2] << 16));

            dst[i * 4] = ExtractChannel(value, rMask);
            dst[i * 4 + 1] = ExtractChannel(value, gMask);
            dst[i * 4 + 2] = ExtractChannel(value, bMask);
            dst[i * 4 + 3] = aMask != 0 ? ExtractChannel(value, aMask) : (byte)255;
        }
    }

    private static byte ExtractChannel(uint value, uint mask)
    {
        if (mask == 0) return 255;
        var shift = 0;
        while (((mask >> shift) & 1) == 0) shift++;
        var max = mask >> shift;
        var v = (value & mask) >> shift;
        return (byte)(v * 255 / max);
    }

    /// <summary>Unity stores DDS data bottom-up; flip to the top-down orientation PNG/glTF expect.</summary>
    private static void FlipVertically(byte[] rgba, int width, int height)
    {
        var stride = width * 4;
        var row = new byte[stride];
        for (var y = 0; y < height / 2; y++)
        {
            var top = y * stride;
            var bottom = (height - 1 - y) * stride;
            Buffer.BlockCopy(rgba, top, row, 0, stride);
            Buffer.BlockCopy(rgba, bottom, rgba, top, stride);
            Buffer.BlockCopy(row, 0, rgba, bottom, stride);
        }
    }
}
