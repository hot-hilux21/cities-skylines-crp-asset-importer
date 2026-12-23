using System.IO;
using System.Text;
using CRPConverter.Core.Models;

namespace CRPConverter.Core.Exporters;

public sealed class ObjMaterial
{
    public string Name { get; init; } = "material";
    public string? DiffuseFile { get; init; }
    public string? NormalFile { get; init; }
    public string? SpecularFile { get; init; }
    public string? EmissiveFile { get; init; }
    public string? OcclusionFile { get; init; }
    public string? AlphaFile { get; init; }
}

/// <summary>OBJ + MTL export with every extracted map wired into the material.</summary>
public class OBJExporter
{
    public string ExportMesh(ParsedMesh mesh, string outputPath, string baseName, ObjMaterial? material = null)
    {
        var objPath = Path.Combine(outputPath, $"{baseName}.obj");
        var mtlPath = Path.Combine(outputPath, $"{baseName}.mtl");
        var hasUv = mesh.UVs.Count == mesh.Vertices.Count && mesh.UVs.Count > 0;
        var hasNormals = mesh.Normals.Count == mesh.Vertices.Count && mesh.Normals.Count > 0;

        using (var writer = new StreamWriter(objPath, false, new UTF8Encoding(true)))
        {
            writer.WriteLine("# CRP Converter");
            writer.WriteLine($"# Mesh: {mesh.Name}");
            writer.WriteLine($"# Vertices: {mesh.Vertices.Count}  Triangles: {mesh.TriangleCount}");
            writer.WriteLine($"mtllib {baseName}.mtl");

            foreach (var v in mesh.Vertices)
                writer.WriteLine($"v {v.X:F6} {v.Y:F6} {v.Z:F6}");

            if (hasNormals)
                foreach (var n in mesh.Normals)
                    writer.WriteLine($"vn {n.X:F6} {n.Y:F6} {n.Z:F6}");

            if (hasUv)
                foreach (var uv in mesh.UVs)
                    writer.WriteLine($"vt {uv.X:F6} {uv.Y:F6}");

            for (var s = 0; s < Math.Max(1, mesh.SubMeshes.Count); s++)
            {
                var subMesh = s < mesh.SubMeshes.Count ? mesh.SubMeshes[s] : null;
                var materialName = material?.Name ?? "material";
                writer.WriteLine($"usemtl {SanitizeName(materialName)}_{s}");
                writer.WriteLine($"g {SanitizeName(mesh.Name)}_{s}");

                if (subMesh == null) continue;
                var triangles = subMesh.Triangles;
                for (var i = 0; i + 2 < triangles.Count; i += 3)
                {
                    var a = triangles[i] + 1;
                    var b = triangles[i + 1] + 1;
                    var c = triangles[i + 2] + 1;
                    writer.WriteLine(hasUv && hasNormals
                        ? $"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}"
                        : hasUv
                            ? $"f {a}/{a} {b}/{b} {c}/{c}"
                            : hasNormals
                                ? $"f {a}//{a} {b}//{b} {c}//{c}"
                                : $"f {a} {b} {c}");
                }
            }
        }

        ExportMtl(mtlPath, baseName, material, Math.Max(1, mesh.SubMeshes.Count));
        return objPath;
    }

    private static void ExportMtl(string mtlPath, string baseName, ObjMaterial? material, int subMeshCount)
    {
        using var writer = new StreamWriter(mtlPath, false, new UTF8Encoding(true));
        writer.WriteLine("# CRP Converter material");

        for (var i = 0; i < subMeshCount; i++)
        {
            writer.WriteLine($"newmtl {SanitizeName(material?.Name ?? baseName)}_{i}");
            writer.WriteLine("Ka 1.0 1.0 1.0");
            writer.WriteLine("Kd 1.0 1.0 1.0");
            writer.WriteLine("Ks 0.5 0.5 0.5");
            writer.WriteLine("Ns 100.0");
            writer.WriteLine("d 1.0");
            writer.WriteLine("illum 2");

            if (material?.DiffuseFile != null) writer.WriteLine($"map_Kd {material.DiffuseFile}");
            if (material?.NormalFile != null) writer.WriteLine($"map_Bump -bm 1.0 {material.NormalFile}");
            if (material?.SpecularFile != null) writer.WriteLine($"map_Ks {material.SpecularFile}");
            if (material?.EmissiveFile != null) writer.WriteLine($"map_Ke {material.EmissiveFile}");
            if (material?.OcclusionFile != null) writer.WriteLine($"map_Ka {material.OcclusionFile}");
            if (material?.AlphaFile != null) writer.WriteLine($"map_d {material.AlphaFile}");
            writer.WriteLine();
        }
    }

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "mesh";
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in name) sb.Append(invalid.Contains(c) ? '_' : c);
        var result = sb.ToString().Replace(" ", "_");
        return result.Length > 50 ? result[..50] : result;
    }
}
