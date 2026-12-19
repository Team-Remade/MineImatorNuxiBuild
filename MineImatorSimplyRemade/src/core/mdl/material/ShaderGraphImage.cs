using System.Runtime.CompilerServices;
using ImageMagick;
using MineImatorSimplyRemade.core.graphics;
using StbImageSharp;

namespace MineImatorSimplyRemade.core.mdl.material;

public sealed record ShaderGraphImage(string Name, string Png)
{
    internal const int MaxPixels = 4 * 1024 * 1024;
    private const int MaxEncodedBytes = 17 * 1024 * 1024;
    private static readonly ConditionalWeakTable<ShaderGraphImage, NuxTTexture> Decoded = new();

    internal static ShaderGraphImage Import(string path)
    {
        if (new FileInfo(path).Length > MaxEncodedBytes)
            throw new InvalidDataException("The image file exceeds 17 MiB.");
        var info = new MagickImageInfo(path);
        ValidateSize((long)info.Width, (long)info.Height);
        using var image = new MagickImage(path);
        image.Strip();
        byte[] png = image.ToByteArray(MagickFormat.Png32);
        return new ShaderGraphImage(Path.GetFileName(path), Convert.ToBase64String(png));
    }

    internal NuxTTexture Texture => Decoded.GetValue(this, static image => image.Decode());

    private NuxTTexture Decode()
    {
        if (string.IsNullOrEmpty(Png) || Png.Length > (MaxEncodedBytes + 2) / 3 * 4)
            throw new InvalidDataException("The embedded image is empty or too large.");
        byte[] bytes = Convert.FromBase64String(Png);
        using var stream = new MemoryStream(bytes, writable: false);
        var info = ImageInfo.FromStream(stream) ?? throw new InvalidDataException("The embedded image is unreadable.");
        ValidateSize(info.Width, info.Height);
        stream.Position = 0;
        var decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        return new NuxTTexture(decoded.Data, decoded.Width, decoded.Height);
    }

    private static void ValidateSize(long width, long height)
    {
        if (width <= 0 || height <= 0 || width > 2048 || height > 2048)
            throw new InvalidDataException("A shader image can be at most 2048 by 2048 pixels.");
    }
}
