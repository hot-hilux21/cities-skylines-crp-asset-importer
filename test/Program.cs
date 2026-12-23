using System;
using System.IO;
using System.Linq;
using System.Text;
using CRPConverter.Core.Parsers;

// Quick CRP inspector: dotnet run --project test -- <file.crp> [--dump <dir>]
var path = args.Length > 0 ? args[0] : throw new ArgumentException("usage: <file.crp> [--dump <dir>]");
var dumpDir = args.Length > 2 && args[1] == "--dump" ? args[2] : null;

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
    Console.WriteLine($"{i,3} {a.Type,-10} {Trunc(a.Name, 48),-48} {d.Length,8} ct={Trunc(a.ContentType ?? "-", 28),-28} png@{png,7} dds@{dds,7} head={Hex(d, 12)}");
    if (dumpDir != null && d.Length > 0)
        File.WriteAllBytes(Path.Combine(dumpDir, $"{i:D3}_{Sanitize(a.Name)}.bin"), d);
    i++;
}

static int FindSequence(byte[] data, byte[] pattern)
{
    for (var i = 0; i <= data.Length - pattern.Length; i++)
    {
        var found = true;
        for (var j = 0; j < pattern.Length; j++)
            if (data[i + j] != pattern[j]) { found = false; break; }
        if (found) return i;
    }
    return -1;
}

static string Hex(byte[] data, int count) => Convert.ToHexString(data.Take(Math.Min(count, data.Length)).ToArray());
static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];
static string Sanitize(string name)
{
    var invalid = Path.GetInvalidFileNameChars();
    return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
}
