namespace CRPConverter.Core.Models;

public enum AssetType : uint
{
    Object = 1,
    Material = 2,
    Texture = 3,
    StaticMesh = 4,
    Text = 50,
    Assembly = 51,
    Data = 52,
    Package = 53,
    Locale = 80,
    User = 100,
    SaveGame = 101,
    CustomMap = 102,
    CustomAsset = 103,
    ColorCorrection = 104,
    DistrictStyle = 105,
    MapTheme = 106,
    MapThemeMap = 107,
    Scenario = 108
}

public class CRPHeader
{
    public string Signature { get; set; } = "";
    public ushort Version { get; set; }
    public string SteamId { get; set; } = "";
    public string Unknown1 { get; set; } = "";
    public uint Unknown2 { get; set; }
    public string NameOfMod { get; set; } = "";
    public uint FileCount { get; set; }
    public ulong DataOffset { get; set; }
    public List<AssetEntry> Assets { get; set; } = new();
}

public class AssetEntry
{
    public string Name { get; set; } = "";
    public string Checksum { get; set; } = "";
    public AssetType Type { get; set; }
    public ulong Offset { get; set; }
    public ulong Size { get; set; }
    public byte[]? RawData { get; set; }
    
    public string? ContentType { get; set; }
    public bool HasEmbeddedDDS { get; set; }
    public bool HasEmbeddedPNG { get; set; }
}

public class CRPFile
{
    public CRPHeader Header { get; set; } = new();
    public string FilePath { get; set; } = "";
    public string FileName => Path.GetFileNameWithoutExtension(FilePath);
}
