namespace CRPConverter.Core.Models;

public class ParsedTexture
{
    public string Name { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public TextureFormat Format { get; set; }
    public byte[]? ImageData { get; set; }
    public byte[]? AlphaData { get; set; }
    public bool HasAlpha => AlphaData != null && AlphaData.Length > 0;
}

public enum TextureFormat
{
    Unknown,
    DDS_DXT1,
    DDS_DXT5,
    PNG,
    TGA,
    RGB24,
    RGBA32
}

public class ParsedMaterial
{
    public string Name { get; set; } = "";
    public string? MainTextureName { get; set; }
    public string? NormalMapName { get; set; }
    public string? DecalTextureName { get; set; }
    public float[]? Color { get; set; }
}
