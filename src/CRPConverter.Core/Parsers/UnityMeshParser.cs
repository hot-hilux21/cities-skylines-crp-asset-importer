using System.IO;
using System.Text;
using CRPConverter.Core.Models;

namespace CRPConverter.Core.Parsers;

public class UnityMeshParser
{
    public ParsedMesh ParseMesh(byte[] data, string name)
    {
        var mesh = new ParsedMesh { Name = name };
        
        if (data == null || data.Length < 100)
            return mesh;

        try
        {
            if (data[0] == 0x00)
            {
                var className = ReadPascalString(data, 1);
                mesh.ClassName = className;
            }
            
            if (ParseUnityMeshFixedFormat(data, mesh))
            {
                return mesh;
            }
            
            if (ParseUnityMeshLegacy(data, mesh))
            {
                return mesh;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error parsing mesh '{name}': {ex.Message}");
        }

        if (mesh.Vertices.Count == 0)
        {
            GeneratePlaceholderMesh(mesh, data.Length);
        }

        return mesh;
    }

    private bool ParseUnityMeshFixedFormat(byte[] data, ParsedMesh mesh)
    {
        var headerStr = Encoding.UTF8.GetString(data.Take(Math.Min(100, data.Length)).ToArray());
        if (!headerStr.Contains("UnityEngine.Mesh"))
        {
            return false;
        }
        
        int vertexCount = 0;
        int vertexDataOffset = 0;
        
        for (int offset = 0x50; offset < Math.Min(0x80, data.Length - 4); offset++)
        {
            if (data[offset] != 0x00 || data[offset + 1] != 0x00 || data[offset + 2] != 0x00 || data[offset + 3] != 0x00)
            {
                var count = BitConverter.ToInt32(data, offset);
                if (count >= 3 && count <= 100000)
                {
                    var possibleDataOffset = offset + 4;
                    if (possibleDataOffset + 12 <= data.Length)
                    {
                        var x = BitConverter.ToSingle(data, possibleDataOffset);
                        var y = BitConverter.ToSingle(data, possibleDataOffset + 4);
                        var z = BitConverter.ToSingle(data, possibleDataOffset + 8);
                        
                        if (Math.Abs(x) < 10000 && Math.Abs(y) < 10000 && Math.Abs(z) < 10000)
                        {
                            vertexCount = count;
                            vertexDataOffset = possibleDataOffset;
                            break;
                        }
                    }
                }
            }
        }
        
        if (vertexCount == 0 || vertexDataOffset == 0)
        {
            return false;
        }
        
        var vertices = new List<Vector3>();
        for (int i = 0; i < vertexCount; i++)
        {
            var x = BitConverter.ToSingle(data, vertexDataOffset + i * 12);
            var y = BitConverter.ToSingle(data, vertexDataOffset + i * 12 + 4);
            var z = BitConverter.ToSingle(data, vertexDataOffset + i * 12 + 8);
            vertices.Add(new Vector3(x, y, z));
        }
        
        if (vertices.Count == 0)
        {
            return false;
        }
        
        mesh.Vertices = vertices;
        
        int normalCount = 0;
        int normalDataOffset = 0;
        
        var afterVertices = vertexDataOffset + vertexCount * 12;
        var normalSearchStart = afterVertices + 4;
        
        for (int offset = normalSearchStart; offset < Math.Min(normalSearchStart + 200, data.Length - 4); offset++)
        {
            if (data[offset] != 0x00 || data[offset + 1] != 0x00 || data[offset + 2] != 0x00 || data[offset + 3] != 0x00)
            {
                var count = BitConverter.ToInt32(data, offset);
                if (count == vertexCount || count == vertexCount * 3)
                {
                    var possibleDataOffset = offset + 4;
                    if (possibleDataOffset + 12 <= data.Length)
                    {
                        var x = BitConverter.ToSingle(data, possibleDataOffset);
                        var y = BitConverter.ToSingle(data, possibleDataOffset + 4);
                        var z = BitConverter.ToSingle(data, possibleDataOffset + 8);
                        
                        if (Math.Abs(x) <= 1.1f && Math.Abs(y) <= 1.1f && Math.Abs(z) <= 1.1f)
                        {
                            normalCount = count;
                            normalDataOffset = possibleDataOffset;
                            break;
                        }
                    }
                }
            }
        }
        
        var normals = new List<Vector3>();
        if (normalCount > 0 && normalDataOffset > 0)
        {
            for (int i = 0; i < normalCount; i++)
            {
                var x = BitConverter.ToSingle(data, normalDataOffset + i * 12);
                var y = BitConverter.ToSingle(data, normalDataOffset + i * 12 + 4);
                var z = BitConverter.ToSingle(data, normalDataOffset + i * 12 + 8);
                normals.Add(new Vector3(x, y, z));
            }
            mesh.Normals = normals;
        }
        else
        {
            mesh.Normals = CalculateNormals(vertices, new List<int>());
        }
        
        int uvCount = 0;
        int uvDataOffset = 0;
        
        var afterNormals = normalCount > 0 ? normalDataOffset + normalCount * 12 : afterVertices + 100;
        
        for (int offset = afterNormals; offset < Math.Min(afterNormals + 3000, data.Length - 4); offset++)
        {
            var count = BitConverter.ToInt32(data, offset);
            if (count >= 4 && count <= vertexCount && count < 20000)
            {
                var possibleDataOffset = offset + 4;
                if (possibleDataOffset + 8 <= data.Length)
                {
                    var u = BitConverter.ToSingle(data, possibleDataOffset);
                    var v = BitConverter.ToSingle(data, possibleDataOffset + 4);
                    
                    if (u >= 0 && u <= 1 && v >= 0 && v <= 1)
                    {
                        uvCount = count;
                        uvDataOffset = possibleDataOffset;
                        break;
                    }
                }
            }
        }
        
        var uvs = new List<Vector2>();
        if (uvCount > 0 && uvDataOffset > 0)
        {
            for (int i = 0; i < uvCount; i++)
            {
                var u = BitConverter.ToSingle(data, uvDataOffset + i * 8);
                var v = BitConverter.ToSingle(data, uvDataOffset + i * 8 + 4);
                uvs.Add(new Vector2(u, v));
            }
            mesh.UVs = uvs;
        }
        
        int triangleCount = 0;
        int triangleDataOffset = 0;
        
        var triangleSearchStart = Math.Max(afterNormals + 100, data.Length - 100000);
        
        for (int offset = triangleSearchStart; offset < Math.Min(data.Length - 4, offset + 1000); offset++)
        {
            if (offset % 4 != 0) continue;
            
            var count = BitConverter.ToInt32(data, offset);
            if (count >= 3 && count <= vertices.Count * 3 && count < 1000000)
            {
                var possibleDataOffset = offset + 4;
                if (possibleDataOffset + 12 <= data.Length)
                {
                    var i0 = BitConverter.ToInt32(data, possibleDataOffset);
                    var i1 = BitConverter.ToInt32(data, possibleDataOffset + 4);
                    var i2 = BitConverter.ToInt32(data, possibleDataOffset + 8);
                    
                    if (i0 >= 0 && i0 < vertices.Count && 
                        i1 >= 0 && i1 < vertices.Count && 
                        i2 >= 0 && i2 < vertices.Count)
                    {
                        triangleCount = count;
                        triangleDataOffset = possibleDataOffset;
                        break;
                    }
                }
            }
        }
        
        var triangles = new List<int>();
        if (triangleCount > 0 && triangleDataOffset > 0)
        {
            for (int i = 0; i < triangleCount; i++)
            {
                var idx = BitConverter.ToInt32(data, triangleDataOffset + i * 4);
                if (idx >= 0 && idx < vertices.Count)
                {
                    triangles.Add(idx);
                }
            }
            
            if (triangles.Count > 0)
            {
                mesh.SubMeshes.Add(new SubMesh { Index = 0, Triangles = triangles });
                return true;
            }
        }
        
        if (vertices.Count >= 3)
        {
            for (int i = 0; i < vertices.Count; i++)
            {
                triangles.Add(i);
            }
            mesh.SubMeshes.Add(new SubMesh { Index = 0, Triangles = triangles });
        }
        
        return true;
    }

    private bool ParseUnityMeshLegacy(byte[] data, ParsedMesh mesh)
    {
        for (int offset = 50; offset < Math.Min(data.Length - 100, 500); offset++)
        {
            if (data[offset] != 0x00) continue;
            
            var possibleCount = BitConverter.ToInt32(data, offset);
            if (possibleCount >= 8 && possibleCount <= 50000)
            {
                var dataOffset = offset + 4;
                if (dataOffset + possibleCount * 12 <= data.Length)
                {
                    bool allValid = true;
                    for (int i = 0; i < Math.Min(5, possibleCount); i++)
                    {
                        var x = BitConverter.ToSingle(data, dataOffset + i * 12);
                        var y = BitConverter.ToSingle(data, dataOffset + i * 12 + 4);
                        var z = BitConverter.ToSingle(data, dataOffset + i * 12 + 8);
                        
                        if (Math.Abs(x) > 100000 || Math.Abs(y) > 100000 || Math.Abs(z) > 100000)
                        {
                            allValid = false;
                            break;
                        }
                    }
                    
                    if (allValid)
                    {
                        var vertices = new List<Vector3>();
                        for (int i = 0; i < possibleCount; i++)
                        {
                            var x = BitConverter.ToSingle(data, dataOffset + i * 12);
                            var y = BitConverter.ToSingle(data, dataOffset + i * 12 + 4);
                            var z = BitConverter.ToSingle(data, dataOffset + i * 12 + 8);
                            vertices.Add(new Vector3(x, y, z));
                        }
                        
                        mesh.Vertices = vertices;
                        mesh.Normals = CalculateNormals(vertices, new List<int>());
                        
                        var triangles = new List<int>();
                        for (int i = 0; i < vertices.Count; i++)
                        {
                            triangles.Add(i);
                        }
                        mesh.SubMeshes.Add(new SubMesh { Index = 0, Triangles = triangles });
                        
                        return true;
                    }
                }
            }
        }
        
        return false;
    }

    private List<Vector3> CalculateNormals(List<Vector3> vertices, List<int> triangles)
    {
        var normals = new List<Vector3>();
        for (int i = 0; i < vertices.Count; i++)
        {
            normals.Add(new Vector3(0, 1, 0));
        }
        return normals;
    }

    private string ReadPascalString(byte[] data, int offset)
    {
        if (offset >= data.Length) return "";
        
        int length = data[offset];
        if (length > 127 || length < 1) return "";
        
        if (offset + 1 + length > data.Length)
            length = data.Length - offset - 1;
        
        var sb = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            var b = data[offset + 1 + i];
            if (b >= 32 && b < 127)
                sb.Append((char)b);
            else
                break;
        }
        return sb.ToString();
    }

    private void GeneratePlaceholderMesh(ParsedMesh mesh, int dataSize)
    {
        mesh.Vertices = new List<Vector3>
        {
            new Vector3(0, 0, 0),
            new Vector3(1, 0, 0),
            new Vector3(1, 1, 0),
            new Vector3(0, 1, 0),
            new Vector3(0, 0, 1),
            new Vector3(1, 0, 1),
            new Vector3(1, 1, 1),
            new Vector3(0, 1, 1)
        };
        
        mesh.Normals = new List<Vector3>
        {
            new Vector3(0, 0, -1),
            new Vector3(0, 0, -1),
            new Vector3(0, 0, -1),
            new Vector3(0, 0, -1),
            new Vector3(0, 0, 1),
            new Vector3(0, 0, 1),
            new Vector3(0, 0, 1),
            new Vector3(0, 0, 1)
        };
        
        var triangles = new List<int>
        {
            0, 1, 2, 0, 2, 3,
            4, 5, 6, 4, 6, 7,
            0, 4, 7, 0, 7, 3,
            1, 5, 6, 1, 6, 2,
            0, 1, 5, 0, 5, 4,
            3, 2, 6, 3, 6, 7
        };
        
        mesh.SubMeshes.Add(new SubMesh { Index = 0, Triangles = triangles });
    }
}
