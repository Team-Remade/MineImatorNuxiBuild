using System.IO.Compression;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

internal static class VeldridRasterBinaries
{
    private const string ResourceName = "MineImatorSimplyRemade.assets.shaders.compiled.raster-shaders.zip";

    internal static (byte[] Vertex, byte[] Fragment) Load(string vertex, string fragment)
    {
        string key = VeldridRasterShaderBaker.Fingerprint(vertex, fragment);
        using Stream resource = typeof(VeldridRasterBinaries).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Missing embedded raster shader archive.");
        using var archive = new ZipArchive(resource, ZipArchiveMode.Read);
        return (Read(archive, $"{key}.vert.spv"), Read(archive, $"{key}.frag.spv"));
    }

    internal static Shader[] CreateShaders(GraphicsDevice device, string vertex, string fragment)
    {
        if (device.BackendType != GraphicsBackend.Vulkan)
            throw new NotSupportedException($"Packaged raster shaders are unavailable for {device.BackendType}.");
        var binaries = Load(vertex, fragment);
        return VeldridFullscreenPass.CreateShaders(device, binaries.Vertex, binaries.Fragment);
    }

    private static byte[] Read(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name)
            ?? throw new InvalidOperationException($"Missing embedded raster shader {name}. Rebuild the raster shader binaries.");
        using Stream resource = entry.Open();
        using var bytes = new MemoryStream();
        resource.CopyTo(bytes);
        return bytes.ToArray();
    }

    internal static void Bake(string output)
    {
        output = Path.GetFullPath(output);
        VeldridRasterShaderBaker.Bake(output, output + ".cache", ShaderSourceLoader.Load);
    }

    internal static IEnumerable<(string Name, string Vertex, string Fragment)> Sources() =>
        VeldridRasterShaderSources.Sources(ShaderSourceLoader.Load);
}
