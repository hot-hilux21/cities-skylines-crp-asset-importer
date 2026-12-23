using System;
using System.IO;
using System.Linq;
using System.Text;
using CRPConverter.Core;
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

    default:
        Console.WriteLine("usage: inspect|convert|textures ...");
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
