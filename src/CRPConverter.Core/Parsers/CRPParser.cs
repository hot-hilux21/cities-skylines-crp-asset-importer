using System.Text;
using CRPConverter.Core.Models;

namespace CRPConverter.Core.Parsers;

public class CRPParser
{
    private static readonly byte[] CRP_SIGNATURE = Encoding.ASCII.GetBytes("CRAP");

    public CRPFile Parse(string filePath)
    {
        var crpFile = new CRPFile { FilePath = filePath };
        using var stream = File.OpenRead(filePath);
        using var reader = new BinaryReader(stream);

        crpFile.Header = ReadHeader(reader);
        
        var dataOffset = crpFile.Header.DataOffset;
        
        foreach (var asset in crpFile.Header.Assets)
        {
            var absoluteOffset = (long)(asset.Offset + dataOffset);
            if (absoluteOffset >= 0 && absoluteOffset < stream.Length)
            {
                stream.Seek(absoluteOffset, SeekOrigin.Begin);
                var bytesToRead = (int)Math.Min((long)asset.Size, stream.Length - stream.Position);
                if (bytesToRead > 0)
                {
                    asset.RawData = reader.ReadBytes(bytesToRead);
                    
                    DetectAssetContentType(asset);
                }
            }
        }

        return crpFile;
    }

    private CRPHeader ReadHeader(BinaryReader reader)
    {
        var header = new CRPHeader();

        var signature = reader.ReadBytes(4);
        if (!signature.Take(4).SequenceEqual(CRP_SIGNATURE))
        {
            var actualSig = Encoding.ASCII.GetString(signature);
            throw new InvalidDataException($"Invalid CRP signature: {actualSig}");
        }
        header.Signature = "CRAP";

        header.Version = reader.ReadUInt16();

        header.SteamId = ReadPascalString(reader);
        
        header.Unknown1 = ReadPascalString(reader);
        
        header.Unknown2 = reader.ReadUInt32();
        
        header.NameOfMod = ReadPascalString(reader);
        
        header.FileCount = reader.ReadUInt32();
        
        header.DataOffset = reader.ReadUInt64();

        for (int i = 0; i < header.FileCount; i++)
        {
            var asset = new AssetEntry
            {
                Name = ReadPascalString(reader),
                Checksum = ReadPascalString(reader),
                Type = (AssetType)reader.ReadUInt32(),
                Offset = reader.ReadUInt64(),
                Size = reader.ReadUInt64()
            };
            header.Assets.Add(asset);
        }

        return header;
    }

    private string ReadPascalString(BinaryReader reader)
    {
        var length = reader.ReadByte();
        if (length == 0) return string.Empty;
        var bytes = reader.ReadBytes(length);
        return Encoding.UTF8.GetString(bytes);
    }

    private void DetectAssetContentType(AssetEntry asset)
    {
        if (asset.RawData == null || asset.RawData.Length < 2)
            return;

        var firstByte = asset.RawData[0];
        
        switch (firstByte)
        {
            case 0x54:
                asset.ContentType = "UnityEngine.Mesh";
                break;
            case 0x59:
                asset.ContentType = "UnityEngine.Texture2D";
                break;
            case 0x69:
                asset.ContentType = "ColossalFramework.Importers.Image";
                break;
            case 0x58:
                asset.ContentType = "UnityEngine.Material";
                break;
            case 0x5A:
                asset.ContentType = "UnityEngine.GameObject";
                break;
            case 0x53:
                asset.ContentType = "Assembly-CSharp";
                break;
            case 0x57:
                asset.ContentType = "BuildingInfoGen";
                break;
            case 0x5B:
                asset.ContentType = "CustomAssetMetaData";
                break;
        }

        if (asset.RawData.Length > 1)
        {
            var secondByte = asset.RawData[1];
            if (secondByte == 0x44 && asset.RawData.Length > 4)
            {
                if (asset.RawData[1] == 0x44 && asset.RawData[2] == 0x53 && asset.RawData[3] == 0x20)
                {
                    asset.HasEmbeddedDDS = true;
                }
            }
            
            if (asset.RawData[1] == 0x89 && asset.RawData.Length > 8)
            {
                if (asset.RawData[1] == 0x89 && asset.RawData[2] == 0x50 && asset.RawData[3] == 0x4E && asset.RawData[4] == 0x47)
                {
                    asset.HasEmbeddedPNG = true;
                }
            }
        }
        
        var dataStr = Encoding.UTF8.GetString(asset.RawData.Take(Math.Min(100, asset.RawData.Length)).ToArray());
        if (dataStr.Contains("UnityEngine.Texture2D"))
            asset.ContentType = "UnityEngine.Texture2D";
        else if (dataStr.Contains("UnityEngine.Mesh"))
            asset.ContentType = "UnityEngine.Mesh";
        else if (dataStr.Contains("UnityEngine.Material"))
            asset.ContentType = "UnityEngine.Material";
        else if (dataStr.Contains("UnityEngine.GameObject"))
            asset.ContentType = "UnityEngine.GameObject";
        else if (dataStr.Contains("ColossalFramework.Importers.Image"))
            asset.ContentType = "ColossalFramework.Importers.Image";
    }

    public IEnumerable<AssetEntry> GetMeshes(CRPFile crpFile)
    {
        return crpFile.Header.Assets.Where(a => 
            a.Type == AssetType.StaticMesh || 
            a.ContentType == "UnityEngine.Mesh");
    }

    public IEnumerable<AssetEntry> GetTextures(CRPFile crpFile)
    {
        return crpFile.Header.Assets.Where(a => 
            a.Type == AssetType.Texture || 
            a.ContentType == "UnityEngine.Texture2D" ||
            a.ContentType == "ColossalFramework.Importers.Image");
    }

    public IEnumerable<AssetEntry> GetMaterials(CRPFile crpFile)
    {
        return crpFile.Header.Assets.Where(a => 
            a.Type == AssetType.Material || 
            a.ContentType == "UnityEngine.Material");
    }

    public IEnumerable<AssetEntry> GetObjects(CRPFile crpFile)
    {
        return crpFile.Header.Assets.Where(a => 
            a.Type == AssetType.Object || 
            a.ContentType == "UnityEngine.GameObject");
    }
    
    public IEnumerable<AssetEntry> GetAllWithRawData(CRPFile crpFile)
    {
        return crpFile.Header.Assets.Where(a => a.RawData != null && a.RawData.Length > 0);
    }
}
