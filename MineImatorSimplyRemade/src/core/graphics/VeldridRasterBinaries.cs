using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Veldrid;
using Veldrid.SPIRV;

namespace MineImatorSimplyRemade.core.graphics;

internal static class VeldridRasterBinaries
{
    private const string ResourceName = "MineImatorSimplyRemade.assets.shaders.compiled.raster-shaders.zip";

    private static string Fingerprint(string vertex, string fragment) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            vertex.ReplaceLineEndings("\n") + "\0" + fragment.ReplaceLineEndings("\n"))));

    internal static (byte[] Vertex, byte[] Fragment) Load(string vertex, string fragment)
    {
        string key = Fingerprint(vertex, fragment);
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
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var (name, vertex, fragment) in Sources())
                {
                    Console.WriteLine($"Baking {name}");
                    BakeProgram(archive, vertex, fragment);
                }
            }
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static IEnumerable<(string Name, string Vertex, string Fragment)> Sources()
    {
        var imgui = VeldridImGuiRenderer.RasterSources();
        yield return ("ImGui", imgui.Vertex, imgui.Fragment);
        var scene = VeldridSceneRenderer.RasterSources();
        yield return ("Scene", scene.Vertex, scene.Fragment);
        foreach (BuiltInRasterShader shader in BuiltInShaderCatalog.RasterShaders)
        {
            string vertexName = shader.VertexShader;
            string fragmentName = shader.FragmentShader;
            bool remapClipZ = vertexName is "billboard.vert" or "gizmo.vert" or "lightring.vert" or "pick.vert" or
                "simple.vert" or "shadow_depth.vert" or "point_shadow_depth.vert";
            foreach (bool flipClipY in new[] { false, true })
            {
                string vertexSource = ShaderSourceLoader.Load(vertexName);
                string fragmentSource = ShaderSourceLoader.Load(fragmentName);
                var program = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                    disableShaderGraphs: vertexName == "simple.vert");
                yield return ($"{vertexName}/{fragmentName} (flip Y: {flipClipY})", program.VertexSource, program.FragmentSource);
                if (vertexName == "simple.vert" && fragmentName == "simple.frag")
                {
                    var fastPreview = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ,
                        disableShaderGraphs: true, defines: ["NX_VELDRID_FAST_PREVIEW"]);
                    yield return ($"{vertexName}/{fragmentName} fast preview (flip Y: {flipClipY})",
                        fastPreview.VertexSource, fastPreview.FragmentSource);
                }
            }
        }
        foreach (var (vertexName, fragmentName) in NativeOnlyPrograms())
        {
            foreach (bool flipClipY in new[] { false, true })
            {
                string vertexSource = ShaderSourceLoader.Load(vertexName);
                string fragmentSource = ShaderSourceLoader.Load(fragmentName);
                var program = VeldridGlslAdapter.Adapt(vertexSource, fragmentSource, flipClipY, remapClipZ: false);
                yield return ($"{vertexName}/{fragmentName} (flip Y: {flipClipY})", program.VertexSource, program.FragmentSource);
            }
        }
    }

    private static IEnumerable<(string Vertex, string Fragment)> NativeOnlyPrograms()
    {
        yield return ("edge.vert", "focus_depth.frag");
        yield return ("edge.vert", "optics_snapshot.frag");
    }

    private static void BakeProgram(ZipArchive archive, string vertex, string fragment)
    {
        string key = Fingerprint(vertex, fragment);
        var options = new GlslCompileOptions(false);
        byte[] vs = SpirvCompilation.CompileGlslToSpirv(vertex, "raster.vert", ShaderStages.Vertex, options).SpirvBytes;
        byte[] fs = SpirvCompilation.CompileGlslToSpirv(fragment, "raster.frag", ShaderStages.Fragment, options).SpirvBytes;
        Write(archive, $"{key}.vert.spv", vs);
        Write(archive, $"{key}.frag.spv", fs);
    }

    private static void Write(ZipArchive archive, string name, byte[] bytecode)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using Stream stream = entry.Open();
        stream.Write(bytecode);
    }

}
