using System.Text;
using System.Text.RegularExpressions;
using CRPConverter.Core.Models;
using CRPConverter.Core.Parsers;

namespace CRPConverter.Core;

public enum TextureUsage
{
    Unknown,
    Diffuse,
    Normal,
    Specular,
    Metallic,
    Roughness,
    Emissive,
    Occlusion,
    Alpha,
    Height
}

/// <summary>
/// Resolves the object graph inside a CRP: GameObject -> MeshFilter/MeshRenderer -> mesh + material,
/// and material -> texture checksums.
/// </summary>
public sealed class CrpAssetGraph
{
    private static readonly Regex MeshFilterRef = new(@"MeshFilter[\s\S]{0,400}?([0-9a-f]{32})", RegexOptions.Compiled);
    private static readonly Regex MeshRendererRef = new(@"MeshRenderer[\s\S]{0,400}?([0-9a-f]{32})", RegexOptions.Compiled);

    public CRPFile File { get; }
    public Dictionary<string, AssetEntry> ByChecksum { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ParsedMaterial> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> MeshToMaterial { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<AssetEntry>> TexturesByChecksum { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<AssetEntry> Meshes { get; } = new();
    public List<AssetEntry> Textures { get; } = new();

    private readonly CRPParser _parser;

    public CrpAssetGraph(CRPFile file, CRPParser parser)
    {
        File = file;
        _parser = parser;

        foreach (var asset in file.Header.Assets)
        {
            if (!string.IsNullOrEmpty(asset.Checksum)) ByChecksum[asset.Checksum] = asset;
        }

        Meshes.AddRange(parser.GetMeshes(file));
        Textures.AddRange(parser.GetTextures(file));

        foreach (var texture in Textures)
        {
            if (string.IsNullOrEmpty(texture.Checksum)) continue;
            if (!TexturesByChecksum.TryGetValue(texture.Checksum, out var list))
                TexturesByChecksum[texture.Checksum] = list = new List<AssetEntry>();
            list.Add(texture);
        }

        var materialParser = new UnityMaterialParser();
        foreach (var asset in parser.GetMaterials(file))
        {
            if (asset.RawData == null || string.IsNullOrEmpty(asset.Checksum)) continue;
            Materials[asset.Checksum] = materialParser.Parse(asset.RawData, asset.Name, asset.Checksum);
        }

        LinkObjects();
        LinkOrphanMeshes();
    }

    private void LinkObjects()
    {
        foreach (var asset in File.Header.Assets)
        {
            if (asset.RawData == null || asset.RawData.Length == 0) continue;
            if (asset.ContentType != "UnityEngine.GameObject") continue;

            var text = Encoding.Latin1.GetString(asset.RawData);
            var mesh = MeshFilterRef.Match(text);
            var material = MeshRendererRef.Match(text);
            if (mesh.Success && material.Success)
                MeshToMaterial[mesh.Groups[1].Value] = material.Groups[1].Value;
        }
    }

    private void LinkOrphanMeshes()
    {
        var assets = File.Header.Assets;
        foreach (var mesh in Meshes)
        {
            if (string.IsNullOrEmpty(mesh.Checksum) || MeshToMaterial.ContainsKey(mesh.Checksum)) continue;

            var meshIndex = assets.IndexOf(mesh);
            var bestIndex = -1;
            var bestDistance = int.MaxValue;
            for (var i = 0; i < assets.Count; i++)
            {
                if (assets[i].Type != AssetType.Material) continue;
                var distance = Math.Abs(i - meshIndex);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                bestIndex = i;
            }

            if (bestIndex >= 0 && !string.IsNullOrEmpty(assets[bestIndex].Checksum))
                MeshToMaterial[mesh.Checksum] = assets[bestIndex].Checksum;
        }
    }

    public ParsedMaterial? GetMaterialForMesh(AssetEntry mesh)
    {
        if (string.IsNullOrEmpty(mesh.Checksum)) return null;
        return MeshToMaterial.TryGetValue(mesh.Checksum, out var materialChecksum) &&
               Materials.TryGetValue(materialChecksum, out var material)
            ? material
            : null;
    }

    public AssetEntry? GetTexture(string? checksum)
    {
        if (string.IsNullOrEmpty(checksum)) return null;
        return TexturesByChecksum.TryGetValue(checksum, out var list) ? list.FirstOrDefault() : null;
    }

    /// <summary>Texture maps referenced by a material, keyed by their material property name.</summary>
    public Dictionary<string, AssetEntry> GetTextureMaps(ParsedMaterial material)
    {
        var result = new Dictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var (property, checksum) in material.TextureReferences)
        {
            var texture = GetTexture(checksum);
            if (texture != null) result[property] = texture;
        }
        return result;
    }

    /// <summary>Fallback: pair standalone textures with a mesh by LOD/name similarity when no material link exists.</summary>
    public List<AssetEntry> GetFallbackTextures(AssetEntry mesh)
    {
        var meshName = mesh.Name.ToLowerInvariant();
        var lod = Regex.Match(meshName, @"lod\d").Value;
        var matches = Textures.Where(t =>
        {
            var n = t.Name.ToLowerInvariant();
            return (lod.Length == 0 || n.Contains(lod)) &&
                   (n.Contains("diffuse") || n.Contains("maintex") || n.Contains("xys") || n.Contains("aci"));
        }).ToList();
        return matches.Count > 0 ? matches : Textures.Where(t =>
            t.Name.Contains("Diffuse", StringComparison.OrdinalIgnoreCase) ||
            t.Name.Contains("MainTex", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static TextureUsage Classify(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("xys") || n.Contains("normal") || n.Contains("bump") || n.Contains("_nrm")) return TextureUsage.Normal;
        if (n.Contains("maintex") || n.Contains("diffuse") || n.Contains("albedo") || n.Contains("basecolor")) return TextureUsage.Diffuse;
        if (n.Contains("emission") || n.Contains("emissive") || n.Contains("_emi") || n.Contains("illum")) return TextureUsage.Emissive;
        if (n.Contains("acimap") || n.Contains("_aci")) return TextureUsage.Emissive;
        if (n.Contains("apmap") || n.Contains("alpha")) return TextureUsage.Alpha;
        if (n.Contains("occlusion") || n.Contains("_ao") || n.Contains("aomap")) return TextureUsage.Occlusion;
        if (n.Contains("rough")) return TextureUsage.Roughness;
        if (n.Contains("metal")) return TextureUsage.Metallic;
        if (n.Contains("spec")) return TextureUsage.Specular;
        if (n.Contains("height") || n.Contains("displace")) return TextureUsage.Height;
        return TextureUsage.Unknown;
    }
}
