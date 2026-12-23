using System;
using System.IO;
using System.Linq;
using System.Text;
using CRPConverter.Core;
using CRPConverter.Core.Exporters;
using CRPConverter.Core.Models;
using CRPConverter.Core.Parsers;
using CRPConverter.Core.Textures;

// CLI harness for the CRP Converter core.
//   inspect <file.crp> [--dump <dir>]
//   convert <file.crp> <outputDir> [glb|obj|both]
//   textures <file.crp> <outputDir>

var command = args.Length > 0 ? args[0] : "help";

switch (command)
{
    case "inspect":
        Inspect(args[1], args.Length > 3 && args[2] == "--dump" ? args[3] : null);
        break;

    case "convert":
    {
        var format = args.Length > 3
            ? args[3] switch
            {
                "obj" => ModelFormat.Obj,
                "both" => ModelFormat.Both,
                _ => ModelFormat.Glb
            }
            : ModelFormat.Glb;
        var converter = new CRPConverter.Core.CRPConverter();
        converter.StatusChanged += (_, status) => Console.WriteLine(status);
        var result = converter.Convert(args[1], args[2], new ConversionOptions { Format = format });
        Console.WriteLine();
        Console.WriteLine($"Output: {result.OutputDirectory}");
        Console.WriteLine($"Models: {result.Models.Count}  Textures: {result.Textures.Count}  Raw: {result.RawAssets.Count}");
        foreach (var error in result.Errors) Console.WriteLine($"ERROR: {error}");
        foreach (var warning in result.Warnings) Console.WriteLine($"WARN: {warning}");
        break;
    }

    case "textures":
    {
        var parser = new CRPParser();
        var crp = parser.Parse(args[1]);
        var graph = new CrpAssetGraph(crp, parser);
        Directory.CreateDirectory(args[2]);
        foreach (var asset in graph.Textures)
        {
            if (asset.RawData == null) continue;
            var texture = TextureDecoder.Extract(asset.RawData, asset.Name);
            if (texture == null)
            {
                Console.WriteLine($"{asset.Name}: no image");
                continue;
            }

            var path = Path.Combine(args[2], Sanitize(asset.Name) + ".png");
            File.WriteAllBytes(path, texture.PngBytes);
            var stats = texture.Image != null ? FormatStats(TextureProcessing.ChannelStats(texture.Image)) : "";
            Console.WriteLine($"{asset.Name}: {texture.Width}x{texture.Height} {texture.SourceFormat} {stats} -> {Path.GetFileName(path)}");
        }
        break;
    }

    case "selftest":
        SelfTest();
        break;

    default:
        Console.WriteLine("usage: inspect|convert|textures|selftest ...");
        break;
}

static void Inspect(string path, string? dumpDir)
{
    var parser = new CRPParser();
    var crp = parser.Parse(path);
    Console.WriteLine($"{Path.GetFileName(path)}  version={crp.Header.Version}  mod={crp.Header.NameOfMod}  assets={crp.Header.Assets.Count}  dataOffset={crp.Header.DataOffset}");
    Console.WriteLine($"meshes={parser.GetMeshes(crp).Count()} textures={parser.GetTextures(crp).Count()} materials={parser.GetMaterials(crp).Count()} objects={parser.GetObjects(crp).Count()}");

    if (dumpDir != null) Directory.CreateDirectory(dumpDir);

    var i = 0;
    foreach (var a in crp.Header.Assets)
    {
        var d = a.RawData ?? Array.Empty<byte>();
        var png = FindSequence(d, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        var dds = FindSequence(d, Encoding.ASCII.GetBytes("DDS "));
        Console.WriteLine($"{i,3} {a.Type,-10} {Trunc(a.Name, 48),-48} {d.Length,8} sum={Trunc(a.Checksum, 32),-32} png@{png,7} dds@{dds,7}");
        if (dumpDir != null && d.Length > 0)
            File.WriteAllBytes(Path.Combine(dumpDir, $"{i:D3}_{Sanitize(a.Name)}.bin"), d);
        i++;
    }
}

static string FormatStats((int Min, double Mean, int Max)[] stats) =>
    "RGBA[" + string.Join(" ", stats.Select(s => $"{s.Min}-{s.Mean:F0}-{s.Max}")) + "]";

static int FindSequence(byte[] data, byte[] pattern) => TextureDecoder.FindSequence(data, pattern, 0);

static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];

static string Sanitize(string name)
{
    var invalid = Path.GetInvalidFileNameChars();
    var result = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    return result.Length > 60 ? result[..60] : result;
}

static void SelfTest()
{
    var failures = 0;
    void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "PASS  " : "FAIL  ") + name);
        if (!condition) failures++;
    }

    // PNG encoder
    var rgba = new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255 };
    var png = PngEncoder.Encode(rgba, 2, 2);
    Check(png.Length > 20 && png[0] == 0x89 && png[1] == 0x50 && png[2] == 0x4E && png[3] == 0x47, "PNG signature");
    Check(PngEncoder.TryReadPngSize(png) == (2, 2), "PNG dimensions");

    // DDS BC1/DXT1 (4x4, red endpoints)
    var dds = new byte[128 + 8];
    BitConverter.GetBytes(0x20534444u).CopyTo(dds, 0);
    BitConverter.GetBytes(124u).CopyTo(dds, 4);
    BitConverter.GetBytes(0x00081007u).CopyTo(dds, 8);
    BitConverter.GetBytes(4).CopyTo(dds, 12);   // height
    BitConverter.GetBytes(4).CopyTo(dds, 16);   // width
    BitConverter.GetBytes(1u).CopyTo(dds, 28);  // mips
    BitConverter.GetBytes(32u).CopyTo(dds, 76); // pixel format size
    BitConverter.GetBytes(4u).CopyTo(dds, 80);  // DDPF_FOURCC
    BitConverter.GetBytes(0x31545844u).CopyTo(dds, 84); // "DXT1"
    dds[128] = 0x00; dds[129] = 0xF8; // color0 = red (565)
    dds[130] = 0x1F; dds[131] = 0x00; // color1 = blue (565)
    var decoded = DdsDecoder.Decode(dds);
    Check(decoded is { Width: 4, Height: 4 }, "DDS dimensions");
    Check(decoded != null && decoded.Rgba[0] == 255 && decoded.Rgba[1] == 0 && decoded.Rgba[2] == 0, "DDS BC1 decode");

    // Mesh layout: positions, empty array, UVs, normals, tangents, metadata, indices
    using var ms = new MemoryStream();
    using var writer = new BinaryWriter(ms);
    writer.Write((byte)0);
    WritePascal(writer, "UnityEngine.Mesh, test");
    WritePascal(writer, "Tri");
    writer.Write(3);
    for (var i = 0; i < 3; i++) { writer.Write((float)i); writer.Write((float)i); writer.Write(0f); }
    writer.Write(0);
    writer.Write(3);
    for (var i = 0; i < 3; i++) { writer.Write(i * 0.5f); writer.Write(i * 0.5f); }
    writer.Write(3);
    for (var i = 0; i < 3; i++) { writer.Write(0f); writer.Write(0f); writer.Write(1f); }
    writer.Write(0);
    writer.Write(0); writer.Write(0); writer.Write(1); // submesh metadata
    writer.Write(3); writer.Write(0); writer.Write(1); writer.Write(2);
    writer.Flush();

    var parsed = new UnityMeshParser().ParseMesh(ms.ToArray(), "Tri");
    Check(parsed.Vertices.Count == 3 && parsed.UVs.Count == 3 && parsed.Normals.Count == 3, "mesh arrays");
    Check(parsed.SubMeshes.Count == 1 && parsed.SubMeshes[0].Triangles.Count == 3, "mesh triangles");

    // GLB container
    var dir = Path.Combine(Path.GetTempPath(), "crp_selftest_" + Guid.NewGuid().ToString("N"));
    var glb = GltfExporter.Export(dir, "tri", parsed, null);
    var bytes = File.ReadAllBytes(glb);
    Check(bytes.Length > 20 && bytes[0] == (byte)'g' && bytes[1] == (byte)'l' && bytes[2] == (byte)'T' && bytes[3] == (byte)'F', "GLB magic");
    Directory.Delete(dir, true);

    if (failures > 0)
    {
        Console.WriteLine($"{failures} check(s) failed");
        Environment.Exit(1);
    }
    Console.WriteLine("All checks passed.");
}

static void WritePascal(BinaryWriter writer, string value)
{
    var bytes = Encoding.UTF8.GetBytes(value);
    writer.Write((byte)bytes.Length);
    writer.Write(bytes);
}
