using System.Text;
using System.Text.RegularExpressions;
using CRPConverter.Core.Models;

namespace CRPConverter.Core.Parsers;

public sealed class ParsedMaterial
{
    public string Name { get; init; } = "";
    public string Shader { get; init; } = "";
    public string Checksum { get; init; } = "";
    public Dictionary<string, string> TextureReferences { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Reads texture references out of the Unity-serialized material blob. Texture properties are
/// stored as: "_PropertyName" 0x00 0x20 [32 ascii hex checksum] [4 bytes].
/// </summary>
public class UnityMaterialParser
{
    private static readonly Regex TextureRef = new(
        @"(?<prop>_[A-Za-z0-9_]+)\x00\x20(?<hash>[0-9a-f]{32})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public ParsedMaterial Parse(byte[] data, string name, string checksum)
    {
        var material = new ParsedMaterial { Name = name, Checksum = checksum };
        if (data == null || data.Length < 8) return material;

        try
        {
            var latin1 = Encoding.Latin1.GetString(data);
            var p = 0;
            if (data[0] == 0) p = 1;
            var objectName = ReadPascalString(data, ref p);
            var shader = ReadPascalString(data, ref p);

            var parsed = new ParsedMaterial
            {
                Name = string.IsNullOrEmpty(objectName) ? name : objectName,
                Shader = shader,
                Checksum = checksum
            };

            foreach (Match match in TextureRef.Matches(latin1))
                parsed.TextureReferences[match.Groups["prop"].Value] = match.Groups["hash"].Value;

            return parsed;
        }
        catch
        {
            return material;
        }
    }

    private static string ReadPascalString(byte[] data, ref int offset)
    {
        if (offset >= data.Length) return "";
        var length = data[offset++];
        if (length == 0 || offset + length > data.Length) return "";
        var result = Encoding.UTF8.GetString(data, offset, length);
        offset += length;
        return result;
    }
}
