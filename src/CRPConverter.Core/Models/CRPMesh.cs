namespace CRPConverter.Core.Models;

public class ParsedMesh
{
    public string Name { get; set; } = "";
    public string ClassName { get; set; } = "";
    public List<Vector3> Vertices { get; set; } = new();
    public List<Vector3> Normals { get; set; } = new();
    public List<Vector2> UVs { get; set; } = new();
    public List<List<int>> Triangles { get; set; } = new();
    public List<SubMesh> SubMeshes { get; set; } = new();
    public int VertexCount => Vertices.Count;
    public int TriangleCount => SubMeshes.Sum(sm => sm.Triangles.Count);
}

public class Vector3
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }

    public Vector3() { }
    public Vector3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public override string ToString() => $"{X:F6} {Y:F6} {Z:F6}";
}

public class Vector2
{
    public float X { get; set; }
    public float Y { get; set; }

    public Vector2() { }
    public Vector2(float x, float y)
    {
        X = x;
        Y = y;
    }

    public override string ToString() => $"{X:F6} {Y:F6}";
}

public class SubMesh
{
    public int Index { get; set; }
    public List<int> Triangles { get; set; } = new();
    public string? MaterialName { get; set; }
}
