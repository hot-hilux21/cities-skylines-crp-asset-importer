using System.IO;
using System.Text;
using CRPConverter.Core.Models;
using CRPConverter.Core.Parsers;
using CRPConverter.Core.Exporters;

namespace CRPConverter.Core;

public class CRPConverter
{
    private readonly CRPParser _crpParser = new();
    private readonly UnityMeshParser _meshParser = new();
    private readonly TextureExporter _textureExporter = new();

    public event EventHandler<ConverterProgressEventArgs>? ProgressChanged;
    public event EventHandler<string>? StatusChanged;

    public ConversionResult Convert(string crpPath, string outputPath, IProgress<ConverterProgressEventArgs>? progress = null)
    {
        var result = new ConversionResult();

        try
        {
            StatusChanged?.Invoke(this, $"Loading CRP file: {Path.GetFileName(crpPath)}");
            progress?.Report(new ConverterProgressEventArgs { Status = "Loading CRP file...", Progress = 0 });

            var crpFile = _crpParser.Parse(crpPath);
            result.CRPFile = crpFile;

            var outputDir = Path.Combine(outputPath, crpFile.FileName);
            Directory.CreateDirectory(outputDir);

            StatusChanged?.Invoke(this, $"File count: {crpFile.Header.FileCount}");
            StatusChanged?.Invoke(this, $"Data offset: {crpFile.Header.DataOffset}");
            
            var totalAssets = crpFile.Header.Assets.Count;
            var assetsWithData = _crpParser.GetAllWithRawData(crpFile).ToList();
            
            StatusChanged?.Invoke(this, $"Assets with data: {assetsWithData.Count}");

            var meshes = _crpParser.GetMeshes(crpFile).ToList();
            var textures = _crpParser.GetTextures(crpFile).ToList();
            var materials = _crpParser.GetMaterials(crpFile).ToList();

            StatusChanged?.Invoke(this, $"Meshes: {meshes.Count}, Textures: {textures.Count}, Materials: {materials.Count}");
            
            var crpFileName = Path.GetFileNameWithoutExtension(crpPath);
            var textureNames = new Dictionary<string, string>();
            
            progress?.Report(new ConverterProgressEventArgs 
            { 
                Status = $"Processing {textures.Count} textures...", 
                Progress = 5 
            });
            
            var texIndex = 0;
            foreach (var texAsset in textures)
            {
                if (texAsset.RawData == null || texAsset.RawData.Length == 0)
                    continue;

                try
                {
                    StatusChanged?.Invoke(this, $"Converting texture: {texAsset.Name}");
                    progress?.Report(new ConverterProgressEventArgs 
                    { 
                        Status = $"Converting texture {texIndex + 1}/{textures.Count}: {texAsset.Name}", 
                        Progress = 5 + (texIndex * 20 / Math.Max(1, textures.Count))
                    });

                    var textureType = GetTextureType(texAsset.Name);
                    var baseName = $"{textureType}_{SanitizeName(texAsset.Name)}";
                    _textureExporter.ExportTexture(texAsset, outputDir);
                    
                    var pngPath = Path.Combine(outputDir, $"{baseName}.png");
                    var rawPath = Path.Combine(outputDir, $"{baseName}.raw");
                    
                    if (File.Exists(pngPath))
                    {
                        textureNames[texAsset.Name] = $"{baseName}.png";
                        result.ExportedTextures.Add(new ExportedFile 
                        { 
                            OriginalName = texAsset.Name, 
                            OutputPath = pngPath,
                            ContentType = texAsset.ContentType
                        });
                        StatusChanged?.Invoke(this, $"Exported: {baseName}.png");
                    }
                    else if (File.Exists(rawPath))
                    {
                        StatusChanged?.Invoke(this, $"Exported raw: {baseName}.raw");
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"Error processing texture '{texAsset.Name}': {ex.Message}");
                    StatusChanged?.Invoke(this, $"Error: {texAsset.Name} - {ex.Message}");
                }

                texIndex++;
            }
            
            progress?.Report(new ConverterProgressEventArgs 
            { 
                Status = $"Processing {meshes.Count} meshes...", 
                Progress = 30 
            });

            var meshIndex = 0;
            foreach (var meshAsset in meshes)
            {
                if (meshAsset.RawData == null || meshAsset.RawData.Length == 0)
                    continue;

                try
                {
                    StatusChanged?.Invoke(this, $"Converting mesh: {meshAsset.Name}");
                    progress?.Report(new ConverterProgressEventArgs 
                    { 
                        Status = $"Converting mesh {meshIndex + 1}/{meshes.Count}: {meshAsset.Name}", 
                        Progress = 30 + (meshIndex * 60 / Math.Max(1, meshes.Count))
                    });

                    var parsedMesh = _meshParser.ParseMesh(meshAsset.RawData, meshAsset.Name);
                    
                    if (parsedMesh.Vertices.Count > 0)
                    {
                        var baseName = $"{crpFileName}_mesh_{meshIndex:D3}_{SanitizeName(meshAsset.Name)}";
                        
                        string? matchedTexture = FindMatchedTexture(meshAsset.Name, textureNames);
                        
                        var objExporter = new OBJExporter();
                        var objPath = objExporter.ExportMesh(parsedMesh, outputDir, baseName, matchedTexture);
                        result.ExportedMeshes.Add(new ExportedFile 
                        { 
                            OriginalName = meshAsset.Name, 
                            OutputPath = objPath,
                            ContentType = meshAsset.ContentType
                        });
                        StatusChanged?.Invoke(this, $"Exported: {Path.GetFileName(objPath)}");
                    }
                    else
                    {
                        StatusChanged?.Invoke(this, $"Skipping mesh (no vertices): {meshAsset.Name}");
                        var rawPath = Path.Combine(outputDir, $"{crpFileName}_mesh_raw_{meshIndex}_{SanitizeName(meshAsset.Name)}.bin");
                        File.WriteAllBytes(rawPath, meshAsset.RawData);
                    }
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"Error processing mesh '{meshAsset.Name}': {ex.Message}");
                    StatusChanged?.Invoke(this, $"Error: {meshAsset.Name} - {ex.Message}");
                    
                    var rawPath = Path.Combine(outputDir, $"{crpFileName}_mesh_raw_{meshIndex}_{SanitizeName(meshAsset.Name)}.bin");
                    try { File.WriteAllBytes(rawPath, meshAsset.RawData); } catch { }
                }

                meshIndex++;
            }

            progress?.Report(new ConverterProgressEventArgs 
            { 
                Status = "Conversion complete!", 
                Progress = 100 
            });

            StatusChanged?.Invoke(this, $"Conversion complete!");
            StatusChanged?.Invoke(this, $"Exported {result.ExportedMeshes.Count} meshes and {result.ExportedTextures.Count} textures");
            StatusChanged?.Invoke(this, $"Output: {outputDir}");
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Errors.Add($"Fatal error: {ex.Message}");
            StatusChanged?.Invoke(this, $"Error: {ex.Message}");
        }

        result.Success = result.Errors.Count == 0 || result.ExportedMeshes.Count > 0 || result.ExportedTextures.Count > 0;
        return result;
    }

    private string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "unnamed";
        
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }
        
        var result = sb.ToString().Replace(" ", "_");
        return result.Length > 50 ? result.Substring(0, 50) : result;
    }

    private string? FindMatchedTexture(string meshName, Dictionary<string, string> textureNames)
    {
        if (textureNames.Count == 0) return null;
        
        var meshLower = meshName.ToLowerInvariant();
        
        foreach (var kvp in textureNames)
        {
            var texLower = kvp.Key.ToLowerInvariant();
            
            if (meshLower.Contains("lod0") && texLower.Contains("_lod0"))
                return kvp.Value;
            if (meshLower.Contains("lod1") && texLower.Contains("_lod1"))
                return kvp.Value;
            if (meshLower.Contains("lod2") && texLower.Contains("_lod2"))
                return kvp.Value;
            
            if (kvp.Value.Contains("DIFFUSE"))
                return kvp.Value;
            if (kvp.Value.Contains("_MainTex") || kvp.Value.Contains("_maintex"))
                return kvp.Value;
        }
        
        return textureNames.Values.FirstOrDefault();
    }

    private string GetTextureType(string texName)
    {
        var nameLower = texName.ToLowerInvariant();
        
        if (nameLower.Contains("xys") || nameLower.Contains("_xys"))
            return "NORMAL";
        
        if (nameLower.Contains("normal") && !nameLower.Contains("xys"))
            return "NORMAL";
        
        if (nameLower.Contains("specular") || nameLower.Contains("_spec"))
            return "SPECULAR";
        
        if (nameLower.Contains("metallic") || nameLower.Contains("_metal"))
            return "METALLIC";
        
        if (nameLower.Contains("emission") || nameLower.Contains("emissive") || nameLower.Contains("_emi"))
            return "EMISSION";
        
        if (nameLower.Contains("height") || nameLower.Contains("_height") || nameLower.Contains("displacement"))
            return "HEIGHT";
        
        if (nameLower.Contains("occlusion") || nameLower.Contains("_ao"))
            return "AO";
        
        if (nameLower.Contains("roughness") || nameLower.Contains("_rough"))
            return "ROUGHNESS";
        
        if (nameLower.Contains("maintex") || nameLower.Contains("_main") || nameLower.Contains("diffuse") || nameLower.Contains("albedo"))
            return "DIFFUSE";
        
        return "UNKNOWN";
    }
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
    public List<ExportedFile> ExportedMeshes { get; set; } = new();
    public List<ExportedFile> ExportedTextures { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}

public class ExportedFile
{
    public string OriginalName { get; set; } = "";
    public string OutputPath { get; set; } = "";
    public string? ContentType { get; set; }
}