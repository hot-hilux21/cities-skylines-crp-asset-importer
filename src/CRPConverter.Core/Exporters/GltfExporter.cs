using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CRPConverter.Core.Models;
using CRPConverter.Core.Textures;

namespace CRPConverter.Core.Exporters;

/// <summary>
/// Writes a self-contained binary glTF (.glb): mesh + PBR material + embedded PNG textures.
/// Imports directly into Blender, Unity, Unreal, Godot and any other glTF 2.0 consumer.
/// </summary>
public static class GltfExporter
{
    public sealed class MaterialData
    {
        public string Name { get; init; } = "material";
        public float[]? BaseColorFactor { get; init; }
        public byte[]? BaseColorPng { get; init; }
        public byte[]? NormalPng { get; init; }
        public byte[]? MetallicRoughnessPng { get; init; }
        public byte[]? OcclusionPng { get; init; }
        public byte[]? EmissivePng { get; init; }
        public bool AlphaBlend { get; init; }
    }

    public static string Export(string outputDirectory, string baseName, ParsedMesh mesh, MaterialData? material)
    {
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, baseName + ".glb");

        var bin = new MemoryStream();
        var bufferViews = new JsonArray();
        var accessors = new JsonArray();
        var images = new JsonArray();
        var textures = new JsonArray();
        var materials = new JsonArray();
        var primitives = new JsonArray();

        // POSITION / NORMAL / TEXCOORD_0 shared by every primitive.
        var vertexCount = mesh.Vertices.Count;
        var positions = new float[vertexCount * 3];
        var normals = new float[vertexCount * 3];
        var uvs = new float[vertexCount * 2];

        for (var i = 0; i < vertexCount; i++)
        {
            var v = mesh.Vertices[i];
            positions[i * 3] = v.X;
            positions[i * 3 + 1] = v.Y;
            positions[i * 3 + 2] = -v.Z; // Unity left-handed -> glTF right-handed

            var n = i < mesh.Normals.Count ? mesh.Normals[i] : new Vector3(0, 0, 1);
            normals[i * 3] = n.X;
            normals[i * 3 + 1] = n.Y;
            normals[i * 3 + 2] = -n.Z;

            var uv = i < mesh.UVs.Count ? mesh.UVs[i] : new Vector2(0, 0);
            uvs[i * 2] = uv.X;
            uvs[i * 2 + 1] = 1f - uv.Y; // Unity bottom-left -> glTF top-left
        }

        var positionAccessor = AddFloatAccessor(bin, bufferViews, accessors, positions, 3, "VEC3", withBounds: true);
        var normalAccessor = AddFloatAccessor(bin, bufferViews, accessors, normals, 3, "VEC3");
        var uvAccessor = AddFloatAccessor(bin, bufferViews, accessors, uvs, 2, "VEC2");

        var materialIndex = -1;
        if (material != null)
        {
            materialIndex = AddMaterial(bin, bufferViews, images, textures, materials, material);
        }

        foreach (var subMesh in mesh.SubMeshes)
        {
            var indices = new List<uint>();
            // Reverse winding because Z was flipped.
            for (var i = 0; i + 2 < subMesh.Triangles.Count; i += 3)
            {
                indices.Add((uint)subMesh.Triangles[i]);
                indices.Add((uint)subMesh.Triangles[i + 2]);
                indices.Add((uint)subMesh.Triangles[i + 1]);
            }
            if (indices.Count == 0) continue;

            var indexBytes = new byte[indices.Count * 4];
            Buffer.BlockCopy(indices.Select(x => (int)x).ToArray(), 0, indexBytes, 0, indexBytes.Length);
            var indexView = AddBufferView(bin, bufferViews, indexBytes, 34963);
            var indexAccessor = accessors.Count;
            accessors.Add(new JsonObject
            {
                ["bufferView"] = indexView,
                ["componentType"] = 5125,
                ["count"] = indices.Count,
                ["type"] = "SCALAR"
            });

            var primitive = new JsonObject
            {
                ["attributes"] = new JsonObject
                {
                    ["POSITION"] = positionAccessor,
                    ["NORMAL"] = normalAccessor,
                    ["TEXCOORD_0"] = uvAccessor
                },
                ["indices"] = indexAccessor,
                ["mode"] = 4
            };
            if (materialIndex >= 0) primitive["material"] = materialIndex;
            primitives.Add(primitive);
        }

        var root = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "CRP Converter" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0) }),
            ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0, ["name"] = string.IsNullOrEmpty(mesh.Name) ? baseName : mesh.Name }),
            ["meshes"] = new JsonArray(new JsonObject { ["name"] = baseName, ["primitives"] = primitives }),
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
            ["bufferViews"] = bufferViews,
            ["accessors"] = accessors
        };

        if (images.Count > 0) root["images"] = images;
        if (textures.Count > 0)
        {
            root["textures"] = textures;
            root["samplers"] = new JsonArray(new JsonObject
            {
                ["magFilter"] = 9729,
                ["minFilter"] = 9987,
                ["wrapS"] = 10497,
                ["wrapT"] = 10497
            });
        }
        if (materials.Count > 0) root["materials"] = materials;

        var json = Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
        WriteGlb(path, json, bin.ToArray());
        return path;
    }

    private static int AddMaterial(MemoryStream bin, JsonArray bufferViews, JsonArray images, JsonArray textures,
        JsonArray materials, MaterialData material)
    {
        var pbr = new JsonObject { ["metallicFactor"] = 0.0, ["roughnessFactor"] = 1.0 };
        var result = new JsonObject { ["name"] = material.Name, ["doubleSided"] = true };

        if (material.BaseColorFactor is { Length: >= 3 } color)
        {
            pbr["baseColorFactor"] = new JsonArray(
                Math.Clamp(color[0], 0f, 1f),
                Math.Clamp(color[1], 0f, 1f),
                Math.Clamp(color[2], 0f, 1f),
                color.Length > 3 ? Math.Clamp(color[3], 0f, 1f) : 1f);
        }

        if (material.BaseColorPng != null)
        {
            var tex = AddTexture(bin, bufferViews, images, textures, material.BaseColorPng, "baseColor");
            pbr["baseColorTexture"] = new JsonObject { ["index"] = tex };
        }
        if (material.MetallicRoughnessPng != null)
        {
            var tex = AddTexture(bin, bufferViews, images, textures, material.MetallicRoughnessPng, "metallicRoughness");
            pbr["metallicRoughnessTexture"] = new JsonObject { ["index"] = tex };
        }
        result["pbrMetallicRoughness"] = pbr;

        if (material.NormalPng != null)
        {
            var tex = AddTexture(bin, bufferViews, images, textures, material.NormalPng, "normal");
            result["normalTexture"] = new JsonObject { ["index"] = tex };
        }
        if (material.OcclusionPng != null)
        {
            var tex = AddTexture(bin, bufferViews, images, textures, material.OcclusionPng, "occlusion");
            result["occlusionTexture"] = new JsonObject { ["index"] = tex };
        }
        if (material.EmissivePng != null)
        {
            var tex = AddTexture(bin, bufferViews, images, textures, material.EmissivePng, "emissive");
            result["emissiveTexture"] = new JsonObject { ["index"] = tex };
            result["emissiveFactor"] = new JsonArray(1.0, 1.0, 1.0);
        }
        if (material.AlphaBlend)
        {
            result["alphaMode"] = "BLEND";
        }

        var index = materials.Count;
        materials.Add(result);
        return index;
    }

    private static int AddTexture(MemoryStream bin, JsonArray bufferViews, JsonArray images, JsonArray textures,
        byte[] png, string name)
    {
        var view = AddBufferView(bin, bufferViews, png, null);
        var imageIndex = images.Count;
        images.Add(new JsonObject { ["bufferView"] = view, ["mimeType"] = "image/png", ["name"] = name });
        var textureIndex = textures.Count;
        textures.Add(new JsonObject { ["sampler"] = 0, ["source"] = imageIndex });
        return textureIndex;
    }

    private static int AddFloatAccessor(MemoryStream bin, JsonArray bufferViews, JsonArray accessors,
        float[] values, int components, string type, bool withBounds = false)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        var view = AddBufferView(bin, bufferViews, bytes, 34962);

        var accessor = new JsonObject
        {
            ["bufferView"] = view,
            ["componentType"] = 5126,
            ["count"] = values.Length / components,
            ["type"] = type
        };

        if (withBounds)
        {
            var min = new float[components];
            var max = new float[components];
            for (var c = 0; c < components; c++)
            {
                min[c] = float.MaxValue;
                max[c] = float.MinValue;
            }
            for (var i = 0; i < values.Length; i += components)
                for (var c = 0; c < components; c++)
                {
                    min[c] = Math.Min(min[c], values[i + c]);
                    max[c] = Math.Max(max[c], values[i + c]);
                }
            accessor["min"] = new JsonArray(min.Select(x => (JsonNode)JsonValue.Create(x)).ToArray());
            accessor["max"] = new JsonArray(max.Select(x => (JsonNode)JsonValue.Create(x)).ToArray());
        }

        var index = accessors.Count;
        accessors.Add(accessor);
        return index;
    }

    private static int AddBufferView(MemoryStream bin, JsonArray bufferViews, byte[] data, int? target)
    {
        while (bin.Length % 4 != 0) bin.WriteByte(0);
        var offset = (int)bin.Length;
        bin.Write(data);

        var view = new JsonObject
        {
            ["buffer"] = 0,
            ["byteOffset"] = offset,
            ["byteLength"] = data.Length
        };
        if (target != null) view["target"] = target;

        var index = bufferViews.Count;
        bufferViews.Add(view);
        return index;
    }

    private static void WriteGlb(string path, byte[] json, byte[] bin)
    {
        var jsonPadded = Pad(json, 0x20);
        var binPadded = Pad(bin, 0x00);
        var total = 12 + 8 + jsonPadded.Length + 8 + binPadded.Length;

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write(0x46546C67); // glTF
        writer.Write(2);
        writer.Write(total);

        writer.Write(jsonPadded.Length);
        writer.Write(0x4E4F534A); // JSON
        writer.Write(jsonPadded);

        writer.Write(binPadded.Length);
        writer.Write(0x004E4942); // BIN
        writer.Write(binPadded);
    }

    private static byte[] Pad(byte[] data, byte value)
    {
        var remainder = data.Length % 4;
        if (remainder == 0) return data;
        var result = new byte[data.Length + 4 - remainder];
        Buffer.BlockCopy(data, 0, result, 0, data.Length);
        for (var i = data.Length; i < result.Length; i++) result[i] = value;
        return result;
    }
}
