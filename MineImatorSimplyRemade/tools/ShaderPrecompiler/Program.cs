using System.Diagnostics;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.window;
using Silk.NET.OpenGL;

internal static class Program
{
    private static unsafe int Main(string[] args)
    {
        return 0;

        string? outputPath = ReadOption(args, "--output");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            Console.Error.WriteLine("Usage: ShaderPrecompiler --output <shader-program-cache.bin> [--compute-only] [--compute-variant Basic|SurfaceGraphs|Volumes]");
            return 2;
        }

        try
        {
            NuxTShaderVariant? selectedVariant = null;
            if (args.Contains("--compute-variant", StringComparer.Ordinal))
            {
                if (!Enum.TryParse(ReadOption(args, "--compute-variant"), true, out NuxTShaderVariant variant) ||
                    !Enum.IsDefined(variant))
                    throw new ArgumentException("--compute-variant requires Basic, SurfaceGraphs or Volumes.");
                selectedVariant = variant;
            }
            Compile(outputPath, selectedVariant, args.Contains("--compute-only", StringComparer.Ordinal));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Built-in shader precompile failed: {exception.Message}");
            return 1;
        }
    }

    private static string? ReadOption(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static unsafe void Compile(string outputPath, NuxTShaderVariant? selectedVariant, bool computeOnly)
    {
        try
        {
            SdlPlatform.Initialize();
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidOperationException($"{exception.Message}; publishing shader binaries requires an interactive desktop OpenGL driver. Use -p:SkipShaderPrecompile=true to publish without this optional cache.", exception);
        }

        SdlGlContext? glContext = null;
        try
        {
            glContext = SdlGlContext.TryCreate("Simply Remade shader precompiler", 32, 32, 4, 3) ??
                        SdlGlContext.TryCreate("Simply Remade shader precompiler", 32, 32, 3, 3);
            if (glContext == null)
                throw new InvalidOperationException("SDL could not create a hidden OpenGL 4.3 or 3.3 context; install a graphics driver or use -p:SkipShaderPrecompile=true.");

            using GL gl = glContext.CreateGL();
            string driver = ShaderProgramCompiler.GetDriverFingerprint(gl);
            bool supportsProgramBinaries = ShaderProgramCompiler.SupportsProgramBinaries(gl);
            var binaries = new List<ShaderProgramBinary>();

            IReadOnlyList<BuiltInRasterShader> shaders = BuiltInShaderCatalog.RasterShaders;
            for (int i = 0; i < shaders.Count && !computeOnly; i++)
            {
                BuiltInRasterShader shader = shaders[i];
                IReadOnlyList<ShaderStageSource> sources = BuiltInShaderCatalog.GetRasterSources(shader);
                uint program = ShaderProgramCompiler.CompileFromSource(gl, shader.Key, sources,
                    supportsProgramBinaries, out ShaderProgramBinary? binary);
                gl.DeleteProgram(program);
                if (binary is not null)
                    binaries.Add(binary);
                Console.WriteLine($"Compiled raster shader {i + 1}/{shaders.Count}: {shader.Key}");
            }

            int major = gl.GetInteger(GLEnum.MajorVersion);
            int minor = gl.GetInteger(GLEnum.MinorVersion);
            if (major > 4 || major == 4 && minor >= 3)
            {
                IReadOnlyList<NuxTShaderVariant> variants = selectedVariant is { } selected
                    ? [selected]
                    : BuiltInShaderCatalog.ComputeVariants;
                foreach (NuxTShaderVariant variant in variants)
                {
                    ShaderStageSource compute = BuiltInShaderCatalog.GetComputeSource(variant);
                    string key = BuiltInShaderCatalog.GetComputeProgramKey(variant);
                    Stopwatch timer = Stopwatch.StartNew();
                    uint program = ShaderProgramCompiler.CompileFromSource(gl, key,
                        [compute], false, out _, makeBinaryRetrievable: supportsProgramBinaries);
                    Console.WriteLine($"NuxT {variant} compile/link took {timer.Elapsed.TotalMilliseconds:F1} ms.");
                    try
                    {
                        timer.Restart();
                        ShaderProgramCompiler.WarmUpComputeProgram(gl, program);
                        ShaderProgramBinary? warmedBinary = ShaderProgramCompiler.CaptureProgramBinary(gl,
                            key, [compute], program);
                        if (warmedBinary is not null)
                            binaries.Add(warmedBinary);
                        Console.WriteLine($"NuxT {variant} dispatch and capture took {timer.Elapsed.TotalMilliseconds:F1} ms." +
                                          (warmedBinary is null ? " A program binary could not be captured." : " Captured the binary after dispatch."));
                    }
                    finally
                    {
                        gl.DeleteProgram(program);
                    }
                }
            }
            else
            {
                Console.WriteLine($"NuxT compute shader was not validated: publish driver provides OpenGL {major}.{minor}, not 4.3.");
            }

            if (!supportsProgramBinaries)
                Console.WriteLine("OpenGL program binaries are unavailable; shaders were compile/link validated, but the packaged cache will be empty and runtime source fallback remains enabled.");

            var cache = new ShaderProgramBinaryCache(driver, binaries);
            if (!cache.TryWriteAtomic(outputPath))
                throw new IOException($"Could not write shader cache to '{outputPath}'.");
            Console.WriteLine($"Wrote {binaries.Count} driver-specific shader program binaries to '{outputPath}'.");
        }
        finally
        {
            glContext?.Dispose();
            SdlPlatform.Shutdown();
        }
    }
}