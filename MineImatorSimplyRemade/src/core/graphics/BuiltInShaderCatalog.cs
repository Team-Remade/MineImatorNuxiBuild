using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.graphics;

public readonly record struct BuiltInRasterShader(string VertexShader, string FragmentShader)
{
    public string Key => $"{VertexShader}:{FragmentShader}";
}

public enum NuxTShaderVariant
{
    Basic,
    SurfaceGraphs,
    Volumes
}

public static class BuiltInShaderCatalog
{
    private static readonly BuiltInRasterShader[] RasterShaderArray =
    [
        new("simple.vert", "simple.frag"),
        new("gizmo.vert", "gizmo.frag"),
        new("edge.vert", "alpha_resolve.frag"),
        new("edge.vert", "ambient_occlusion.frag"),
        new("background.vert", "background.frag"),
        new("billboard.vert", "billboard.frag"),
        new("lightring.vert", "lightring.frag"),
        new("edge.vert", "bloom.frag"),
        new("edge.vert", "chromatic_aberration.frag"),
        new("edge.vert", "cinematic_bars.frag"),
        new("edge.vert", "color_correction.frag"),
        new("edge.vert", "color_management.frag"),
        new("edge.vert", "depth_of_field.frag"),
        new("edge.vert", "distort.frag"),
        new("edge.vert", "edge.frag"),
        new("edge.vert", "film_grain.frag"),
        new("edge.vert", "fxaa.frag"),
        new("edge.vert", "glow.frag"),
        new("edge.vert", "heat_distort.frag"),
        new("edge.vert", "motion_blur.frag"),
        new("edge.vert", "vhs.frag"),
        new("edge.vert", "indirect_denoise.frag"),
        new("edge.vert", "indirect_lighting.frag"),
        new("edge.vert", "lens_dirt.frag"),
        new("edge.vert", "nuxt_composite.frag"),
        new("edge.vert", "outline.frag"),
        new("pick.vert", "pick.frag"),
        new("edge.vert", "pixelate.frag"),
        new("point_shadow_depth.vert", "point_shadow_depth.frag"),
        new("shadow_depth.vert", "shadow_depth.frag"),
        new("pick.vert", "silhouette.frag"),
        new("sky.vert", "sky.frag"),
        new("edge.vert", "vignette.frag"),
        new("edge.vert", "watermark.frag")
    ];

    public static IReadOnlyList<BuiltInRasterShader> RasterShaders { get; } =
        RasterShaderArray;

    public const string ComputeShader = "nuxt.comp";
    public const string ComputeProgramKey = "compute:nuxt.comp";
    private const string BasicComputeProgramKey = ComputeProgramKey + ":basic";
    private const string SurfaceGraphComputeProgramKey = ComputeProgramKey + ":surface-graphs";

    public static IReadOnlyList<NuxTShaderVariant> ComputeVariants { get; } =
        new[] { NuxTShaderVariant.Basic, NuxTShaderVariant.SurfaceGraphs, NuxTShaderVariant.Volumes };

    public static string GetComputeProgramKey(NuxTShaderVariant variant) => variant switch
    {
        NuxTShaderVariant.Basic => BasicComputeProgramKey,
        NuxTShaderVariant.SurfaceGraphs => SurfaceGraphComputeProgramKey,
        NuxTShaderVariant.Volumes => ComputeProgramKey,
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    public static bool IsComputeProgram(string key) =>
        key is ComputeProgramKey or BasicComputeProgramKey or SurfaceGraphComputeProgramKey;

    public static IReadOnlyList<ShaderStageSource> GetRasterSources(BuiltInRasterShader shader) =>
    [
        new(GLEnum.VertexShader, shader.VertexShader, ShaderSourceLoader.Load(shader.VertexShader)),
        new(GLEnum.FragmentShader, shader.FragmentShader, ShaderSourceLoader.Load(shader.FragmentShader))
    ];

    public static ShaderStageSource GetComputeSource() =>
        new(GLEnum.ComputeShader, ComputeShader, ShaderSourceLoader.Load(ComputeShader));

    public static ShaderStageSource GetComputeSource(NuxTShaderVariant variant)
    {
        _ = GetComputeProgramKey(variant);
        ShaderStageSource source = GetComputeSource();
        if (variant == NuxTShaderVariant.Volumes)
            return source;
        string defines = variant == NuxTShaderVariant.Basic
            ? "#define NUXT_SURFACE_GRAPHS 0\n#define NUXT_VOLUMES 0\n"
            : "#define NUXT_SURFACE_GRAPHS 1\n#define NUXT_VOLUMES 0\n";
        return source with { Source = source.Source.Insert(source.Source.IndexOf('\n') + 1, defines) };
    }

    public static void PrepareRasterPrograms(GL gl, Action<int, int, string>? progress = null,
        bool useBinaryCache = true, string? localCachePath = null)
    {
        for (int i = 0; i < RasterShaders.Count; i++)
        {
            BuiltInRasterShader shader = RasterShaders[i];
            uint program = ShaderProgramCompiler.CreateBuiltInRasterProgram(gl, shader, useBinaryCache, localCachePath);
            if (program == 0)
                throw new InvalidOperationException($"Could not prepare built-in shader program '{shader.Key}'.");
            progress?.Invoke(i + 1, RasterShaders.Count, shader.Key);
        }
    }

    public static ShaderProgramBinary? PrepareComputeProgram(GL gl, bool useBinaryCache = true,
        string? packagedCachePath = null, bool saveLocalCache = true, string? localCachePath = null)
    {
        PrepareComputeProgram(gl, out ShaderProgramBinary? binary, useBinaryCache, packagedCachePath, saveLocalCache,
            localCachePath);
        return binary;
    }

    public static uint PrepareComputeProgram(GL gl, out ShaderProgramBinary? binary, bool useBinaryCache = true,
        string? packagedCachePath = null, bool saveLocalCache = true, string? localCachePath = null)
        => PrepareComputeProgram(gl, NuxTShaderVariant.Volumes, out binary, useBinaryCache, packagedCachePath,
            saveLocalCache, localCachePath);

    public static uint PrepareComputeProgram(GL gl, NuxTShaderVariant variant, out ShaderProgramBinary? binary,
        bool useBinaryCache = true, string? packagedCachePath = null, bool saveLocalCache = true,
        string? localCachePath = null)
    {
        int major = gl.GetInteger(GLEnum.MajorVersion);
        int minor = gl.GetInteger(GLEnum.MinorVersion);
        if (major < 4 || major == 4 && minor < 3)
            throw new NotSupportedException($"NuxT compute warmup requires OpenGL 4.3; this context is {major}.{minor}.");

        ShaderStageSource source = GetComputeSource(variant);
        string key = GetComputeProgramKey(variant);
        uint program = ShaderProgramCompiler.CreateBuiltInComputeProgram(gl, variant, useBinaryCache, packagedCachePath,
            localCachePath);
        if (ShaderProgramCompiler.TryGetPreparedComputeBinary(program, out binary))
        {
            Console.WriteLine($"NuxT compute program ({variant}) is already prepared; reusing the shared program.");
            return program;
        }
        if (ShaderProgramCompiler.TryGetLoadedComputeBinary(program, out binary))
        {
            ShaderProgramCompiler.MarkComputeProgramPrepared(program, binary);
            Console.WriteLine($"NuxT compute program ({variant}) was loaded from a compatible binary; skipping synthetic warmup and recapture.");
            return program;
        }

        Stopwatch timer = Stopwatch.StartNew();
        Console.WriteLine($"Preparing the NuxT compute program ({variant}) from GLSL; a safe warmup is required before capturing its binary.");
        Console.Out.Flush();
        try
        {
            Console.WriteLine("Dispatching a safe 1x1 NuxT warmup to finish deferred driver compilation.");
            Console.Out.Flush();
            ShaderProgramCompiler.WarmUpComputeProgram(gl, program);
            binary = ShaderProgramCompiler.CaptureProgramBinary(gl, key, [source], program);
            if (saveLocalCache && binary is not null)
                ShaderProgramCompiler.StoreProgramBinaryLocally(ShaderProgramCompiler.GetDriverFingerprint(gl), binary,
                    localCachePath);
            ShaderProgramCompiler.MarkComputeProgramPrepared(program, binary);
        }
        catch
        {
            ShaderProgramCompiler.InvalidateBuiltInComputeProgram(gl, program);
            throw;
        }
        Console.WriteLine($"NuxT compute program ({variant}) prepared with a real 1x1 dispatch in {timer.Elapsed.TotalMilliseconds:F1} ms; " +
                          (binary is null ? "program binary capture is unavailable." : $"captured {binary.Bytes.Length:N0} bytes after warmup."));
        return program;
    }
}

public readonly record struct ShaderStageSource(GLEnum Stage, string Name, string Source);

public static class ShaderSourceLoader
{
    private static readonly ConcurrentDictionary<string, string> Sources = new(StringComparer.Ordinal);
    private static readonly string[] Includes = ["wind.glsl", "end_portal.glsl", "material_colors.glsl", "shader_graph.glsl", "water_waves.glsl"];

    public static string Load(string shaderName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shaderName);
        return Sources.GetOrAdd(shaderName, LoadUncached);
    }

    private static string LoadUncached(string shaderName)
    {
        Assembly assembly = typeof(ShaderSourceLoader).Assembly;
        string resourcePath = $"MineImatorSimplyRemade.assets.shaders.{shaderName}";
        using Stream stream = assembly.GetManifestResourceStream(resourcePath)
                              ?? throw new FileNotFoundException($"Shader not found: {shaderName}");
        using var reader = new StreamReader(stream);
        string source = reader.ReadToEnd();
        foreach (string include in Includes)
        {
            string directive = $"#include \"{include}\"";
            if (source.Contains(directive, StringComparison.Ordinal))
                source = source.Replace(directive, Load(include), StringComparison.Ordinal);
        }
        return source;
    }
}