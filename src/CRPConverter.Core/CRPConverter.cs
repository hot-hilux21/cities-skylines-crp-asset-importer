using System.IO;
using System.Text;
using CRPConverter.Core.Exporters;
using CRPConverter.Core.Models;
using CRPConverter.Core.Parsers;
using CRPConverter.Core.Textures;

namespace CRPConverter.Core;

[Flags]
public enum ExportContent
{
    None = 0,
    Meshes = 1,
    Textures = 2,
    Materials = 4,
    OtherAssets = 8,
    All = Meshes | Textures | Materials | OtherAssets
}

public enum ModelFormat
{
    Glb,
    Obj,
    Both
}

public sealed class ConversionOptions
{
    public ExportContent Content { get; set; } = ExportContent.Meshes | ExportContent.Textures | ExportContent.Materials;
    public ModelFormat Format { get; set; } = ModelFormat.Glb;
    public bool ExportPreviewTextures { get; set; } = true;
    public ISet<string>? ExcludedChecksums { get; set; }
}

public class CRPConverter
{
    private readonly CRPParser _crpParser = new();
    private readonly UnityMeshParser _meshParser = new();
    private readonly OBJExporter _objExporter = new();

    public event EventHandler<string>? StatusChanged;

    public ConversionResult Convert(string crpPath, string outputPath, ConversionOptions? options = null,
        IProgress<ConverterProgressEventArgs>? progress = null)
    {
        options ??= new ConversionOptions();
        var result = new ConversionResult();

        try
        {
            Report(progress, result, "Loading CRP file...", 0);
            var crpFile = _crpParser.Parse(crpPath);
            result.CRPFile = crpFile;

            var graph = new CrpAssetGraph(crpFile, _crpParser);
            var projectName = SanitizeName(crpFile.FileName);
            var assetRoot = Path.Combine(outputPath, projectName);
            var texturesDir = Path.Combine(assetRoot, "textures");
            var modelsDir = Path.Combine(assetRoot, "models");
            var rawDir = Path.Combine(assetRoot, "raw");
            result.OutputDirectory = assetRoot;
            Directory.CreateDirectory(assetRoot);

            Report(progress, result,
                $"Found {graph.Meshes.Count} meshes, {graph.Textures.Count} textures, {graph.Materials.Count} materials", 3);

            var textureCache = new Dictionary<string, ExtractedTexture?>(StringComparer.OrdinalIgnoreCase);
            var usedTextureNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (options.Content.HasFlag(ExportContent.Textures))
            {
                Directory.CreateDirectory(texturesDir);
                var index = 0;
                foreach (var textureAsset in graph.Textures)
                {
                    index++;
                    if (IsExcluded(options, textureAsset)) continue;
                    if (!options.ExportPreviewTextures && IsPreviewTexture(textureAsset)) continue;

                    var extracted = DecodeTexture(textureAsset, textureCache);
                    var usage = CrpAssetGraph.Classify(textureAsset.Name);
                    var fileNameBase = UniqueName($"{usage}_{SanitizeName(textureAsset.Name)}", textureAsset.Checksum, usedTextureNames);

                    if (extracted == null)
                    {
                        var ddsOffset = textureAsset.RawData == null
                            ? -1
                            : TextureDecoder.FindSequence(textureAsset.RawData, Encoding.ASCII.GetBytes("DDS "), 0);
                        if (ddsOffset >= 0)
                        {
                            var ddsPath = Path.Combine(texturesDir, fileNameBase + ".dds");
                            File.WriteAllBytes(ddsPath, textureAsset.RawData![ddsOffset..]);
                            result.Warnings.Add($"Texture '{textureAsset.Name}' uses an unsupported DDS format; saved as .dds");
                        }
                        else
                        {
                            result.Warnings.Add($"Texture '{textureAsset.Name}' has no decodable image data.");
                        }
                        continue;
                    }

                    var path = Path.Combine(texturesDir, fileNameBase + ".png");
                    File.WriteAllBytes(path, extracted.PngBytes);
                    result.Textures.Add(new ExportedFile
                    {
                        OriginalName = textureAsset.Name,
                        OutputPath = path,
                        ContentType = extracted.SourceFormat
                    });

                    Report(progress, result,
                        $"Texture {index}/{graph.Textures.Count}: {textureAsset.Name}",
                        4 + index * 26 / Math.Max(1, graph.Textures.Count));
                }
            }

            if (options.Content.HasFlag(ExportContent.Meshes))
            {
                Directory.CreateDirectory(modelsDir);
                var index = 0;
                foreach (var meshAsset in graph.Meshes)
                {
                    if (meshAsset.RawData == null || meshAsset.RawData.Length == 0) continue;
                    if (IsExcluded(options, meshAsset)) continue;

                    var parsedMesh = _meshParser.ParseMesh(meshAsset.RawData, meshAsset.Name);
                    if (parsedMesh.Vertices.Count == 0)
                    {
                        Directory.CreateDirectory(rawDir);
                        DumpRaw(rawDir, meshAsset, result, "mesh");
                        result.Warnings.Add($"Mesh '{meshAsset.Name}' could not be parsed; raw data saved.");
                        continue;
                    }

                    var material = options.Content.HasFlag(ExportContent.Materials)
                        ? graph.GetMaterialForMesh(meshAsset)
                        : null;
                    var maps = ResolveTextureMaps(graph, meshAsset, material, options);

                    var baseName = BuildModelName(projectName, index, parsedMesh, meshAsset);
                    try
                    {
                        if (options.Format is ModelFormat.Glb or ModelFormat.Both)
                        {
                            var materialData = BuildGlbMaterial(graph, maps, textureCache, material);
                            var glbPath = GltfExporter.Export(modelsDir, baseName, parsedMesh, materialData);
                            result.Models.Add(new ExportedFile
                            {
                                OriginalName = meshAsset.Name,
                                OutputPath = glbPath,
                                ContentType = "model/gltf-binary"
                            });
                        }

                        if (options.Format is ModelFormat.Obj or ModelFormat.Both)
                        {
                            var objMaterial = SaveObjTextures(modelsDir, baseName, maps, textureCache);
                            var objPath = _objExporter.ExportMesh(parsedMesh, modelsDir, baseName, objMaterial);
                            result.Models.Add(new ExportedFile
                            {
                                OriginalName = meshAsset.Name,
                                OutputPath = objPath,
                                ContentType = "model/obj"
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add($"Mesh '{meshAsset.Name}': {ex.Message}");
                    }

                    index++;
                    Report(progress, result,
                        $"Mesh {index}/{graph.Meshes.Count}: {meshAsset.Name}",
                        30 + index * 60 / Math.Max(1, graph.Meshes.Count));
                }
            }

            if (options.Content.HasFlag(ExportContent.OtherAssets))
            {
                Directory.CreateDirectory(rawDir);
                foreach (var asset in crpFile.Header.Assets)
                {
                    if (asset.RawData == null || asset.RawData.Length == 0) continue;
                    if (IsExcluded(options, asset)) continue;
                    if (asset.Type is AssetType.StaticMesh or AssetType.Texture or AssetType.Material) continue;
                    DumpRaw(rawDir, asset, result, asset.Type.ToString());
                }
            }

            Report(progress, result, "Conversion complete", 100);
            result.Success = result.Models.Count > 0 || result.Textures.Count > 0 || result.RawAssets.Count > 0;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Errors.Add($"Fatal error: {ex.Message}");
            StatusChanged?.Invoke(this, $"Error: {ex.Message}");
        }

        return result;
    }

    private List<TextureMap> ResolveTextureMaps(CrpAssetGraph graph, AssetEntry mesh, ParsedMaterial? material,
        ConversionOptions options)
    {
        var maps = new List<TextureMap>();

        if (material != null)
        {
            foreach (var (property, asset) in graph.GetTextureMaps(material))
            {
                if (IsExcluded(options, asset)) continue;
                maps.Add(new TextureMap(property, CrpAssetGraph.Classify(property + " " + asset.Name), asset));
            }
        }

        if (maps.Count == 0)
        {
            foreach (var asset in graph.GetFallbackTextures(mesh))
            {
                if (IsExcluded(options, asset)) continue;
                maps.Add(new TextureMap("", CrpAssetGraph.Classify(asset.Name), asset));
            }
        }

        return maps;
    }

    private static bool IsExcluded(ConversionOptions options, AssetEntry asset) =>
        !string.IsNullOrEmpty(asset.Checksum) &&
        options.ExcludedChecksums?.Contains(asset.Checksum) == true;

    private GltfExporter.MaterialData? BuildGlbMaterial(CrpAssetGraph graph, List<TextureMap> maps,
        Dictionary<string, ExtractedTexture?> cache, ParsedMaterial? material)
    {
        var hasColor = material?.Colors.TryGetValue("_Color", out var parsedColor) == true;
        if (maps.Count == 0 && !hasColor) return null;
        var baseColorFactor = hasColor && material != null ? material.Colors["_Color"] : null;

        ExtractedTexture? diffuse = null, normalSource = null, specular = null, emissive = null, occlusion = null, alpha = null;
        foreach (var map in maps)
        {
            var texture = DecodeTexture(map.Asset, cache);
            if (texture == null) continue;
            switch (map.Usage)
            {
                case TextureUsage.Diffuse: diffuse ??= texture; break;
                case TextureUsage.Normal: normalSource ??= texture; break;
                case TextureUsage.Specular: specular ??= texture; break;
                case TextureUsage.Emissive: emissive ??= texture; break;
                case TextureUsage.Occlusion: occlusion ??= texture; break;
                case TextureUsage.Alpha: alpha ??= texture; break;
            }
        }

        if (diffuse == null && normalSource == null && emissive == null && occlusion == null) return null;

        byte[]? basePng = diffuse?.PngBytes;
        var alphaBlend = false;

        if (diffuse?.Image != null && alpha?.Image != null)
        {
            var merged = TextureProcessing.MergeAlpha(diffuse.Image, alpha.Image);
            basePng = PngEncoder.Encode(merged.Rgba, merged.Width, merged.Height);
            alphaBlend = true;
        }
        else if (diffuse?.Image != null)
        {
            alphaBlend = diffuse.Image.HasAlpha;
        }
        else if (alpha != null)
        {
            alphaBlend = true;
        }

        byte[]? normalPng = null;
        byte[]? metallicRoughnessPng = null;
        if (normalSource?.Image != null)
        {
            var normal = TextureProcessing.NormalFromXys(normalSource.Image);
            normalPng = PngEncoder.Encode(normal.Rgba, normal.Width, normal.Height);
            if (TextureProcessing.HasVariation(normalSource.Image, 2))
            {
                var mr = TextureProcessing.MetallicRoughnessFromSpecular(normalSource.Image, specularInBlue: true);
                metallicRoughnessPng = PngEncoder.Encode(mr.Rgba, mr.Width, mr.Height);
            }
        }
        else if (normalSource != null)
        {
            normalPng = normalSource.PngBytes;
        }

        if (specular?.Image != null)
        {
            var mr = TextureProcessing.MetallicRoughnessFromSpecular(specular.Image, specularInBlue: false);
            metallicRoughnessPng = PngEncoder.Encode(mr.Rgba, mr.Width, mr.Height);
        }

        var emissivePng = emissive?.PngBytes;
        if (emissive?.Image != null && TextureProcessing.IsUniformBlack(emissive.Image))
            emissivePng = null;

        var materialName = maps.Count > 0 ? maps[0].Asset.Name : material?.Name ?? "material";
        return new GltfExporter.MaterialData
        {
            Name = materialName,
            BaseColorFactor = baseColorFactor,
            BaseColorPng = basePng,
            NormalPng = normalPng,
            MetallicRoughnessPng = metallicRoughnessPng,
            EmissivePng = emissivePng,
            OcclusionPng = occlusion?.PngBytes,
            AlphaBlend = alphaBlend
        };
    }

    private ObjMaterial? SaveObjTextures(string modelsDir, string baseName, List<TextureMap> maps,
        Dictionary<string, ExtractedTexture?> cache)
    {
        if (maps.Count == 0) return null;

        var material = new ObjMaterial { Name = maps[0].Asset.Name };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? diffuse = null, normal = null, specular = null, emissive = null, occlusion = null, alpha = null;

        foreach (var map in maps)
        {
            var texture = DecodeTexture(map.Asset, cache);
            if (texture == null) continue;

            var suffix = map.Usage == TextureUsage.Unknown ? SanitizeName(map.Property) : map.Usage.ToString();
            if (string.IsNullOrEmpty(suffix)) suffix = "map";

            byte[] png = texture.PngBytes;
            if (map.Usage == TextureUsage.Normal && texture.Image != null)
            {
                var normalImage = TextureProcessing.NormalFromXys(texture.Image);
                png = PngEncoder.Encode(normalImage.Rgba, normalImage.Width, normalImage.Height);
            }

            var fileName = UniqueName($"{baseName}_{suffix}", map.Asset.Checksum, used) + ".png";
            File.WriteAllBytes(Path.Combine(modelsDir, fileName), png);

            switch (map.Usage)
            {
                case TextureUsage.Diffuse: diffuse ??= fileName; break;
                case TextureUsage.Normal: normal ??= fileName; break;
                case TextureUsage.Specular: specular ??= fileName; break;
                case TextureUsage.Emissive: emissive ??= fileName; break;
                case TextureUsage.Occlusion: occlusion ??= fileName; break;
                case TextureUsage.Alpha: alpha ??= fileName; break;
            }
        }

        return new ObjMaterial
        {
            Name = material.Name,
            DiffuseFile = diffuse,
            NormalFile = normal,
            SpecularFile = specular,
            EmissiveFile = emissive,
            OcclusionFile = occlusion,
            AlphaFile = alpha
        };
    }

    private ExtractedTexture? DecodeTexture(AssetEntry texture, Dictionary<string, ExtractedTexture?> cache)
    {
        var key = string.IsNullOrEmpty(texture.Checksum) ? texture.Name : texture.Checksum;
        if (cache.TryGetValue(key, out var cached)) return cached;

        ExtractedTexture? result = null;
        if (texture.RawData != null && texture.RawData.Length > 0)
            result = TextureDecoder.Extract(texture.RawData, texture.Name);

        cache[key] = result;
        return result;
    }

    private static bool IsPreviewTexture(AssetEntry texture) =>
        texture.Name.Contains("SteamPreview", StringComparison.OrdinalIgnoreCase) ||
        texture.Name.Contains("Snapshot", StringComparison.OrdinalIgnoreCase) ||
        texture.Name.Contains("Preview", StringComparison.OrdinalIgnoreCase);

    private static string BuildModelName(string project, int index, ParsedMesh mesh, AssetEntry asset)
    {
        var meshName = SanitizeName(string.IsNullOrEmpty(mesh.Name) ? "mesh" : mesh.Name);
        var checksum = string.IsNullOrEmpty(asset.Checksum) ? "" : "_" + asset.Checksum[..8];
        return $"{project}_mesh_{index:D3}_{meshName}{checksum}";
    }

    private static string UniqueName(string baseName, string checksum, HashSet<string> used)
    {
        var name = baseName;
        if (used.Contains(name) && !string.IsNullOrEmpty(checksum))
            name = $"{baseName}_{checksum[..8]}";

        var counter = 2;
        var candidate = name;
        while (used.Contains(candidate))
            candidate = $"{name}_{counter++}";

        used.Add(candidate);
        return candidate;
    }

    private static void DumpRaw(string rawDir, AssetEntry asset, ConversionResult result, string kind)
    {
        var name = $"{kind}_{SanitizeName(asset.Name)}";
        if (string.IsNullOrEmpty(asset.Name)) name = kind;

        if (!string.IsNullOrEmpty(asset.Checksum))
            name += "_" + asset.Checksum[..Math.Min(8, asset.Checksum.Length)];

        var path = Path.Combine(rawDir, name + ".bin");
        File.WriteAllBytes(path, asset.RawData!);
        result.RawAssets.Add(new ExportedFile
        {
            OriginalName = asset.Name,
            OutputPath = path,
            ContentType = asset.ContentType
        });
    }

    private void Report(IProgress<ConverterProgressEventArgs>? progress, ConversionResult result, string status, int percent)
    {
        StatusChanged?.Invoke(this, status);
        progress?.Report(new ConverterProgressEventArgs { Status = status, Progress = Math.Clamp(percent, 0, 100) });
    }

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "unnamed";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(invalid.Contains(c) ? '_' : c);
        var result = sb.ToString().Replace(" ", "_").Replace("(", "").Replace(")", "");
        return result.Length > 64 ? result[..64] : result;
    }

    private sealed record TextureMap(string Property, TextureUsage Usage, AssetEntry Asset);
}

public class ConverterProgressEventArgs : EventArgs
{
    public string Status { get; set; } = "";
    public int Progress { get; set; }
}

public class ConversionResult
{
    public bool Success { get; set; } = true;
    public CRPFile? CRPFile { get; set; }
    public string OutputDirectory { get; set; } = "";
    public List<ExportedFile> Models { get; set; } = new();
    public List<ExportedFile> Textures { get; set; } = new();
    public List<ExportedFile> RawAssets { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public class ExportedFile
{
    public string OriginalName { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public string? ContentType { get; set; }
}
