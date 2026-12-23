using System.Text;
using CRPConverter.Core.Models;

namespace CRPConverter.Core.Parsers;

/// <summary>
/// Parses the Unity-serialized mesh blob stored in a Cities Skylines CRP:
/// [class string][name string][positionCount][positions][arrayCount + array]...
/// [indexCount][indices], where arrays are UV (vec2), normals (vec3) and tangents (vec4).
/// </summary>
public class UnityMeshParser
{
    public ParsedMesh ParseMesh(byte[] data, string name)
    {
        var mesh = new ParsedMesh { Name = name };
        if (data == null || data.Length < 16) return mesh;

        try
        {
            var p = 0;
            if (data[0] == 0)
            {
                p = 1;
                mesh.ClassName = ReadPascalString(data, ref p);
            }

            var embeddedName = ReadPascalString(data, ref p);
            if (!string.IsNullOrEmpty(embeddedName)) mesh.Name = embeddedName;

            if (p + 4 > data.Length) return mesh;
            var vertexCount = BitConverter.ToInt32(data, p);
            p += 4;
            if (!IsValidCount(vertexCount, p, 12, data.Length)) return mesh;

            var vertices = new List<Vector3>(vertexCount);
            for (var i = 0; i < vertexCount; i++, p += 12)
                vertices.Add(new Vector3(
                    BitConverter.ToSingle(data, p),
                    BitConverter.ToSingle(data, p + 4),
                    BitConverter.ToSingle(data, p + 8)));
            mesh.Vertices = vertices;

            var indexCountOffset = FindIndexCountOffset(data, p, vertexCount);
            var arraysEnd = indexCountOffset >= 0 ? indexCountOffset : data.Length;

            var uvs = new List<Vector2>();
            var normals = new List<Vector3>();

            ParseArrays(data, p, arraysEnd, uvs, normals);

            mesh.UVs = uvs;
            mesh.Normals = normals;

            var indices = new List<int>();
            if (indexCountOffset >= 0)
            {
                var indexCount = BitConverter.ToInt32(data, indexCountOffset);
                var offset = indexCountOffset + 4;
                for (var i = 0; i + 2 < indexCount && offset + 11 < data.Length; i += 3, offset += 12)
                {
                    var a = BitConverter.ToInt32(data, offset);
                    var b = BitConverter.ToInt32(data, offset + 4);
                    var c = BitConverter.ToInt32(data, offset + 8);
                    if (a < 0 || b < 0 || c < 0 || a >= vertexCount || b >= vertexCount || c >= vertexCount) continue;
                    indices.Add(a);
                    indices.Add(b);
                    indices.Add(c);
                }
            }

            if (indices.Count >= 3)
            {
                mesh.SubMeshes.Add(new SubMesh { Index = 0, Triangles = indices });
            }
            else if (vertexCount >= 3)
            {
                var fan = new List<int>();
                for (var i = 0; i < vertexCount; i++) fan.Add(i);
                mesh.SubMeshes.Add(new SubMesh { Index = 0, Triangles = fan });
            }

            if (mesh.Normals.Count != mesh.Vertices.Count)
                mesh.Normals = CalculateNormals(mesh.Vertices, mesh.SubMeshes.FirstOrDefault()?.Triangles ?? new List<int>());
        }
        catch
        {
            // Leave whatever was parsed; the caller dumps raw data when the mesh is empty.
        }

        return mesh;
    }

    private static int FindIndexCountOffset(byte[] data, int start, int vertexCount)
    {
        for (var offset = start; offset + 4 <= data.Length; offset++)
        {
            var count = BitConverter.ToInt32(data, offset);
            if (count < 3 || count > 3_000_000 || count % 3 != 0) continue;
            if ((long)offset + 4 + (long)count * 4 != data.Length) continue;

            var valid = true;
            for (var i = 0; i < Math.Min(count, 12); i++)
            {
                var index = BitConverter.ToInt32(data, offset + 4 + i * 4);
                if (index < 0 || index >= vertexCount) { valid = false; break; }
            }
            if (valid) return offset;
        }
        return -1;
    }

    /// <summary>
    /// Consumes the array section by backtracking: each "count" may be a UV (vec2), normal (vec3),
    /// tangent (vec4) or color array. The first assignment that reaches the index buffer wins.
    /// </summary>
    private static bool ParseArrays(byte[] data, int p, int end, List<Vector2> uvs, List<Vector3> normals)
    {
        if (p >= end - 16) return true; // trailing submesh metadata
        if (p + 4 > end) return false;

        var count = BitConverter.ToInt32(data, p);
        p += 4;
        if (count < 0 || count > 1_000_000) return false;
        if (count == 0) return ParseArrays(data, p, end, uvs, normals);

        var order = uvs.Count == 0
            ? new[] { 8, 12, 16, 4 }
            : normals.Count == 0
                ? new[] { 12, 16, 8, 4 }
                : new[] { 16, 12, 8, 4 };

        foreach (var stride in order)
        {
            if ((long)p + (long)stride * count > end) continue;
            if (ScoreStride(data, p, count, stride) < Math.Min(count, 8) * 0.75) continue;

            var next = p + stride * count;
            if (stride == 8 && uvs.Count == 0)
            {
                for (var i = 0; i < count; i++)
                    uvs.Add(new Vector2(BitConverter.ToSingle(data, p + i * 8), BitConverter.ToSingle(data, p + i * 8 + 4)));
                if (ParseArrays(data, next, end, uvs, normals)) return true;
                uvs.Clear();
            }
            else if (stride == 12 && normals.Count == 0)
            {
                for (var i = 0; i < count; i++)
                    normals.Add(new Vector3(
                        BitConverter.ToSingle(data, p + i * 12),
                        BitConverter.ToSingle(data, p + i * 12 + 4),
                        BitConverter.ToSingle(data, p + i * 12 + 8)));
                if (ParseArrays(data, next, end, uvs, normals)) return true;
                normals.Clear();
            }
            else if (ParseArrays(data, next, end, uvs, normals))
            {
                return true;
            }
        }

        return false;
    }

    private static double ScoreStride(byte[] data, int offset, int count, int stride)
    {
        var samples = Math.Min(count, 8);
        var score = 0.0;

        for (var i = 0; i < samples; i++)
        {
            var p = offset + i * stride;
            switch (stride)
            {
                case 8:
                {
                    var u = BitConverter.ToSingle(data, p);
                    var v = BitConverter.ToSingle(data, p + 4);
                    if (IsFinite(u) && IsFinite(v) && u >= -16f && u <= 16f && v >= -16f && v <= 16f) score += 1.0;
                    break;
                }
                case 12:
                {
                    var x = BitConverter.ToSingle(data, p);
                    var y = BitConverter.ToSingle(data, p + 4);
                    var z = BitConverter.ToSingle(data, p + 8);
                    var length = MathF.Sqrt(x * x + y * y + z * z);
                    if (IsFinite(x) && IsFinite(y) && IsFinite(z) && length > 0.5f && length < 1.5f) score += 1.0;
                    break;
                }
                case 16:
                {
                    var x = BitConverter.ToSingle(data, p);
                    var y = BitConverter.ToSingle(data, p + 4);
                    var z = BitConverter.ToSingle(data, p + 8);
                    var w = BitConverter.ToSingle(data, p + 12);
                    var length = MathF.Sqrt(x * x + y * y + z * z);
                    if (IsFinite(x) && IsFinite(y) && IsFinite(z) && IsFinite(w) &&
                        length > 0.5f && length < 1.5f && Math.Abs(w) < 2f) score += 1.0;
                    break;
                }
                case 4:
                    score += 0.25; // colors are always "valid"; only use as a last resort
                    break;
            }
        }

        return score;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static bool IsValidCount(int count, int offset, int stride, int length) =>
        count > 0 && count < 4_000_000 && (long)offset + (long)count * stride <= length;

    private List<Vector3> CalculateNormals(List<Vector3> vertices, List<int> triangles)
    {
        var normals = Enumerable.Repeat(new Vector3(0, 0, 0), vertices.Count).ToList();
        for (var i = 0; i + 2 < triangles.Count; i += 3)
        {
            var a = vertices[triangles[i]];
            var b = vertices[triangles[i + 1]];
            var c = vertices[triangles[i + 2]];
            var nx = (b.Y - a.Y) * (c.Z - a.Z) - (b.Z - a.Z) * (c.Y - a.Y);
            var ny = (b.Z - a.Z) * (c.X - a.X) - (b.X - a.X) * (c.Z - a.Z);
            var nz = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            normals[triangles[i]] = Add(normals[triangles[i]], nx, ny, nz);
            normals[triangles[i + 1]] = Add(normals[triangles[i + 1]], nx, ny, nz);
            normals[triangles[i + 2]] = Add(normals[triangles[i + 2]], nx, ny, nz);
        }

        for (var i = 0; i < normals.Count; i++)
        {
            var n = normals[i];
            var length = MathF.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
            normals[i] = length > 1e-6f ? new Vector3(n.X / length, n.Y / length, n.Z / length) : new Vector3(0, 0, 1);
        }
        return normals;
    }

    private static Vector3 Add(Vector3 v, float x, float y, float z) => new(v.X + x, v.Y + y, v.Z + z);

    private string ReadPascalString(byte[] data, ref int offset)
    {
        if (offset >= data.Length) return "";
        var length = data[offset++];
        if (length == 0 || offset + length > data.Length) return "";
        var result = Encoding.UTF8.GetString(data, offset, length);
        offset += length;
        return result;
    }
}
