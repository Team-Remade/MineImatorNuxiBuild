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

    internal static (byte[] Vertex, byte[] Fragment) Load(GraphicsBackend backend, string vertex, string fragment)
    {
        string format = backend switch
        {
            GraphicsBackend.Direct3D11 => "dxbc",
            GraphicsBackend.Vulkan => "spv",
            _ => throw new NotSupportedException($"Raster binaries are unavailable for {backend}.")
        };
        string key = Fingerprint(vertex, fragment);
        using Stream resource = typeof(VeldridRasterBinaries).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Missing embedded raster shader archive.");
        using var archive = new ZipArchive(resource, ZipArchiveMode.Read);
        return (Read(archive, $"{key}.vert.{format}"), Read(archive, $"{key}.frag.{format}"));
    }

    internal static Shader[] CreateShaders(GraphicsDevice device, string vertex, string fragment)
    {
        var binaries = Load(device.BackendType, vertex, fragment);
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
        foreach (var (vertexName, fragmentName, remapClipZ) in Programs())
        {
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
    }

    private static IEnumerable<(string Vertex, string Fragment, bool RemapClipZ)> Programs()
    {
        foreach (string fragment in new[]
        {
            "alpha_resolve.frag", "ambient_occlusion.frag", "bloom.frag", "chromatic_aberration.frag",
            "cinematic_bars.frag", "color_correction.frag", "color_management.frag", "depth_of_field.frag",
            "distort.frag", "edge.frag", "film_grain.frag", "fxaa.frag", "glow.frag", "heat_distort.frag",
            "motion_blur.frag", "vhs.frag",
            "indirect_denoise.frag", "indirect_lighting.frag", "lens_dirt.frag", "nuxt_composite.frag",
            "outline.frag", "pixelate.frag", "vignette.frag", "watermark.frag", "focus_depth.frag", "optics_snapshot.frag"
        })
            yield return ("edge.vert", fragment, false);
        yield return ("sky.vert", "sky.frag", false);
        yield return ("background.vert", "background.frag", false);
        yield return ("billboard.vert", "billboard.frag", true);
        yield return ("gizmo.vert", "gizmo.frag", true);
        yield return ("pick.vert", "silhouette.frag", true);
        yield return ("pick.vert", "pick.frag", true);
        yield return ("simple.vert", "simple.frag", true);
        yield return ("shadow_depth.vert", "shadow_depth.frag", true);
        yield return ("point_shadow_depth.vert", "point_shadow_depth.frag", true);
    }

    private static void BakeProgram(ZipArchive archive, string vertex, string fragment)
    {
        string key = Fingerprint(vertex, fragment);
        var options = new GlslCompileOptions(false);
        byte[] vs = SpirvCompilation.CompileGlslToSpirv(vertex, "raster.vert", ShaderStages.Vertex, options).SpirvBytes;
        byte[] fs = SpirvCompilation.CompileGlslToSpirv(fragment, "raster.frag", ShaderStages.Fragment, options).SpirvBytes;
        var hlsl = SpirvCompilation.CompileVertexFragment(vs, fs, CrossCompileTarget.HLSL, new CrossCompileOptions());
        Write(archive, $"{key}.vert.spv", vs);
        Write(archive, $"{key}.frag.spv", fs);
        Write(archive, $"{key}.vert.dxbc", CompileHlsl(hlsl.VertexShader, "vs_5_0"));
        Write(archive, $"{key}.frag.dxbc", CompileHlsl(hlsl.FragmentShader, "ps_5_0"));
    }

    private static void Write(ZipArchive archive, string name, byte[] bytecode)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using Stream stream = entry.Open();
        stream.Write(bytecode);
    }

    private static byte[] CompileHlsl(string source, string profile)
    {
        Vortice.D3DCompiler.Compiler.Compile(Encoding.UTF8.GetBytes(source), null, null, "main", null, profile,
            Vortice.D3DCompiler.ShaderFlags.SkipOptimization, out Vortice.Direct3D.Blob? result, out Vortice.Direct3D.Blob? error);
        using (error)
        using (result)
        {
            if (result == null)
                throw new InvalidOperationException(error == null ? $"Failed to compile {profile}." : Encoding.ASCII.GetString(error.AsBytes()));
            return result.AsBytes();
        }
    }
}
