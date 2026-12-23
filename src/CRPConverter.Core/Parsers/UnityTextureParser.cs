using System.IO;
using System.Text;
using CRPConverter.Core.Models;

namespace CRPConverter.Core.Parsers;

public class UnityTextureParser
{
    public ParsedTexture ParseTexture(byte[] data, string name)
    {
        var texture = new ParsedTexture { Name = name };

        if (data.Length < 4)
            return texture;

        var header = Encoding.ASCII.GetString(data.Take(4).ToArray());
        
        if (header == "DDS ")
        {
            return ParseDDS(data, name);
        }
        else if (data[0] == 0x89 && data[1] == 0x50)
        {
            return ParsePNG(data, name);
        }
        else if (IsUnitySerialized(data))
        {
            return ParseUnityTexture(data, name);
        }
        else
        {
            texture.ImageData = data;
            texture.Width = (int)Math.Sqrt(data.Length);
            texture.Height = texture.Width;
            texture.Format = Models.TextureFormat.RGBA32;
        }

        return texture;
    }

    private ParsedTexture ParseDDS(byte[] data, string name)
    {
        var texture = new ParsedTexture { Name = name, Format = Models.TextureFormat.DDS_DXT5 };

        if (data.Length < 128)
            return texture;

        using var stream = new MemoryStream(data);
        using var reader = new BinaryReader(stream);

        reader.ReadBytes(4);
        var dwFlags = reader.ReadUInt32();
        var dwHeight = reader.ReadUInt32();
        var dwWidth = reader.ReadUInt32();
        var dwPitchOrLinearSize = reader.ReadUInt32();
        var dwDepth = reader.ReadUInt32();
        var dwMipMapCount = reader.ReadUInt32();
        
        reader.ReadBytes(44);
        var dwFourCC = reader.ReadUInt32();

        texture.Height = (int)dwHeight;
        texture.Width = (int)dwWidth;

        if (dwFourCC == 0x31545844)
        {
            texture.Format = Models.TextureFormat.DDS_DXT1;
            texture.ImageData = data.Skip(128).ToArray();
        }
        else if (dwFourCC == 0x35545844)
        {
            texture.Format = Models.TextureFormat.DDS_DXT5;
            texture.ImageData = data.Skip(128).ToArray();
        }
        else
        {
            texture.ImageData = data.Skip(128).ToArray();
        }

        return texture;
    }

    private ParsedTexture ParsePNG(byte[] data, string name)
    {
        return new ParsedTexture
        {
            Name = name,
            Format = Models.TextureFormat.PNG,
            ImageData = data,
            Width = 0,
            Height = 0
        };
    }

    private ParsedTexture ParseUnityTexture(byte[] data, string name)
    {
        var texture = new ParsedTexture { Name = name };

        try
        {
            var str = Encoding.UTF8.GetString(data);
            
            var widthMatch = System.Text.RegularExpressions.Regex.Match(str, @"m_Width\s*=\s*(\d+)");
            var heightMatch = System.Text.RegularExpressions.Regex.Match(str, @"m_Height\s*=\s*(\d+)");
            
            if (widthMatch.Success)
                texture.Width = int.Parse(widthMatch.Groups[1].Value);
            if (heightMatch.Success)
                texture.Height = int.Parse(heightMatch.Groups[1].Value);

            var formatMatch = System.Text.RegularExpressions.Regex.Match(str, @"m_TextureFormat\s*=\s*(\d+)");
            if (formatMatch.Success)
            {
                var format = int.Parse(formatMatch.Groups[1].Value);
                texture.Format = format switch
                {
                    0 or 1 or 2 or 3 => Models.TextureFormat.RGBA32,
                    10 or 12 => Models.TextureFormat.DDS_DXT1,
                    13 or 28 => Models.TextureFormat.DDS_DXT5,
                    _ => Models.TextureFormat.RGBA32
                };
            }

            var imageDataMatch = System.Text.RegularExpressions.Regex.Match(str, @"image data\s*=\s*\{([^}]+)\}");
            if (imageDataMatch.Success)
            {
                var hexData = imageDataMatch.Groups[1].Value.Replace(" ", "").Replace("\n", "").Replace("\r", "");
                texture.ImageData = ConvertHexToBytes(hexData);
            }
        }
        catch
        {
            texture.ImageData = data;
        }

        return texture;
    }

    private bool IsUnitySerialized(byte[] data)
    {
        if (data.Length < 20) return false;
        
        var str = Encoding.ASCII.GetString(data.Take(100).ToArray());
        return str.Contains("Unity") || 
               str.Contains("Texture2D") || 
               str.Contains("m_Width") ||
               str.Contains("m_Height");
    }

    private byte[] ConvertHexToBytes(string hex)
    {
        if (string.IsNullOrEmpty(hex)) return Array.Empty<byte>();
        
        var result = new List<byte>();
        for (int i = 0; i < hex.Length; i += 2)
        {
            if (i + 2 <= hex.Length)
            {
                result.Add(Convert.ToByte(hex.Substring(i, 2), 16));
            }
        }
        return result.ToArray();
    }
}
