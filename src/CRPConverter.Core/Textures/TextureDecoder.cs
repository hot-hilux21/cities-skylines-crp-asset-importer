using System.Text;

namespace CRPConverter.Core.Textures;

public sealed class ExtractedTexture
{
    public string Name { get; init; } = "";
    public byte[] PngBytes { get; init; } = Array.Empty<byte>();
    public int Width { get; init; }
    public int Height { get; init; }
    public string SourceFormat { get; init; } = "";
    public DecodedImage? Image { get; init; }
}

/// <summary>Pulls the embedded DDS/PNG image out of a Unity-serialized CRP asset and converts it to PNG.</summary>
public static class TextureDecoder
{
    private static readonly byte[] PngMagic = { 0x89, 0x50, 0x4E, 0x47 };
    private static readonly byte[] DdsMagic = Encoding.ASCII.GetBytes("DDS ");

    public static ExtractedTexture? Extract(byte[] raw, string name)
    {
        if (raw.Length < 8) return null;

        var pngOffset = FindSequence(raw, PngMagic, 0);
        var ddsOffset = FindSequence(raw, DdsMagic, 0);

        // Prefer a decodable DDS, otherwise fall back to an embedded PNG.
        if (ddsOffset >= 0)
        {
            var image = DdsDecoder.Decode(raw, ddsOffset);
            if (image != null)
            {
                return new ExtractedTexture
                {
                    Name = name,
                    Width = image.Width,
                    Height = image.Height,
                    SourceFormat = image.SourceFormat,
                    Image = image,
                    PngBytes = PngEncoder.Encode(image.Rgba, image.Width, image.Height)
                };
            }
        }

        if (pngOffset >= 0)
        {
            var png = PngEncoder.TrimToIend(raw, pngOffset);
            var size = PngEncoder.TryReadPngSize(png);
            if (size != null)
            {
                return new ExtractedTexture
                {
                    Name = name,
                    Width = size.Value.Width,
                    Height = size.Value.Height,
                    SourceFormat = "PNG",
                    PngBytes = png
                };
            }
        }

        return null;
    }

    public static int FindSequence(byte[] data, byte[] pattern, int start)
    {
        if (pattern.Length == 0 || data.Length < pattern.Length) return -1;
        for (var i = Math.Max(0, start); i <= data.Length - pattern.Length; i++)
        {
            var found = true;
            for (var j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] == pattern[j]) continue;
                found = false;
                break;
            }
            if (found) return i;
        }
        return -1;
    }
}
