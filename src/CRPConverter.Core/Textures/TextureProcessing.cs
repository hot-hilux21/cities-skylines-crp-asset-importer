namespace CRPConverter.Core.Textures;

/// <summary>Turns the Cities Skylines packed maps into textures a PBR importer understands.</summary>
public static class TextureProcessing
{
    /// <summary>_XYSMap stores normal XY in R/G (and specular in B); rebuild Z into a tangent-space normal map.</summary>
    public static DecodedImage NormalFromXys(DecodedImage source)
    {
        var rgba = new byte[source.Rgba.Length];
        for (var i = 0; i < source.Rgba.Length; i += 4)
        {
            var x = source.Rgba[i] / 255f * 2f - 1f;
            var y = source.Rgba[i + 1] / 255f * 2f - 1f;
            var z = MathF.Sqrt(Math.Clamp(1f - x * x - y * y, 0f, 1f));
            rgba[i] = (byte)Math.Clamp((int)((x * 0.5f + 0.5f) * 255f), 0, 255);
            rgba[i + 1] = (byte)Math.Clamp((int)((y * 0.5f + 0.5f) * 255f), 0, 255);
            rgba[i + 2] = (byte)Math.Clamp((int)((z * 0.5f + 0.5f) * 255f), 0, 255);
            rgba[i + 3] = 255;
        }
        return new DecodedImage { Width = source.Width, Height = source.Height, Rgba = rgba, SourceFormat = "normal-from-XYS" };
    }

    /// <summary>Builds a glTF metallic-roughness map from the specular channel (B of XYS, or a specular map).</summary>
    public static DecodedImage MetallicRoughnessFromSpecular(DecodedImage source, bool specularInBlue)
    {
        var rgba = new byte[source.Rgba.Length];
        for (var i = 0; i < source.Rgba.Length; i += 4)
        {
            var specular = specularInBlue
                ? source.Rgba[i + 2]
                : (byte)((source.Rgba[i] + source.Rgba[i + 1] + source.Rgba[i + 2]) / 3);
            var roughness = (byte)(255 - specular);
            rgba[i] = 255;          // occlusion channel, unused
            rgba[i + 1] = roughness; // roughness
            rgba[i + 2] = 0;         // metallic (Skylines props are dielectric)
            rgba[i + 3] = 255;
        }
        return new DecodedImage { Width = source.Width, Height = source.Height, Rgba = rgba, SourceFormat = "metallic-roughness" };
    }

    /// <summary>Applies a separate alpha map (first channel) to the base color texture.</summary>
    public static DecodedImage MergeAlpha(DecodedImage baseColor, DecodedImage alpha)
    {
        if (baseColor.Width != alpha.Width || baseColor.Height != alpha.Height)
            return baseColor;

        var rgba = (byte[])baseColor.Rgba.Clone();
        for (var i = 0; i < rgba.Length; i += 4)
            rgba[i + 3] = alpha.Rgba[i];
        return new DecodedImage { Width = baseColor.Width, Height = baseColor.Height, Rgba = rgba, SourceFormat = "basecolor+alpha" };
    }

    public static (int Min, double Mean, int Max)[] ChannelStats(DecodedImage image)
    {
        var stats = new (int Min, double Mean, int Max)[4];
        for (var c = 0; c < 4; c++)
        {
            int min = 255, max = 0;
            long sum = 0;
            var count = 0;
            for (var i = c; i < image.Rgba.Length; i += 4)
            {
                var v = image.Rgba[i];
                if (v < min) min = v;
                if (v > max) max = v;
                sum += v;
                count++;
            }
            stats[c] = (count == 0 ? 0 : min, count == 0 ? 0 : (double)sum / count, count == 0 ? 0 : max);
        }
        return stats;
    }

    public static bool IsUniformBlack(DecodedImage image)
    {
        for (var i = 0; i < image.Rgba.Length; i += 4)
            if (image.Rgba[i] != 0 || image.Rgba[i + 1] != 0 || image.Rgba[i + 2] != 0)
                return false;
        return true;
    }

    public static bool HasVariation(DecodedImage image, int channel)
    {
        if (image.Rgba.Length <= channel) return false;
        var first = image.Rgba[channel];
        for (var i = channel; i < image.Rgba.Length; i += 4)
            if (image.Rgba[i] != first) return true;
        return false;
    }
}
