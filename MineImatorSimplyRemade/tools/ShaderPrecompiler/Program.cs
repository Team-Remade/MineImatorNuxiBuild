using System.Diagnostics;
using MineImatorSimplyRemade.core.graphics;
using Silk.NET.GLFW;
using Silk.NET.OpenGL;

internal static class Program
{
    private static unsafe int Main(string[] args)
    {
        string? outputPath = ReadOption(args, "--output");
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            Console.Error.WriteLine("Usage: ShaderPrecompiler --output <shader-program-cache.bin>");
            return 2;
        }

        try
        {
            Compile(outputPath);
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

    private static unsafe void Compile(string outputPath)
    {
        using Glfw glfw = Glfw.GetApi();
        if (!glfw.Init())
            throw new InvalidOperationException("GLFW could not initialize; publishing shader binaries requires an interactive desktop OpenGL driver. Use -p:SkipShaderPrecompile=true to publish without this optional cache.");

        WindowHandle* window = null;
        try
        {
            glfw.WindowHint(WindowHintBool.Visible, false);
            glfw.WindowHint(WindowHintInt.ContextVersionMajor, 4);
            glfw.WindowHint(WindowHintInt.ContextVersionMinor, 3);
            glfw.WindowHint(WindowHintOpenGlProfile.OpenGlProfile, OpenGlProfile.Core);
            window = glfw.CreateWindow(32, 32, "Simply Remade shader precompiler", null, null);
            if (window == null)
            {
                glfw.WindowHint(WindowHintInt.ContextVersionMajor, 3);
                glfw.WindowHint(WindowHintInt.ContextVersionMinor, 3);
                window = glfw.CreateWindow(32, 32, "Simply Remade shader precompiler", null, null);
            }
            if (window == null)
                throw new InvalidOperationException("GLFW could not create a hidden OpenGL 4.3 or 3.3 context; install a graphics driver or use -p:SkipShaderPrecompile=true.");

            glfw.MakeContextCurrent(window);
            using GL gl = GL.GetApi(glfw.GetProcAddress);
            string driver = ShaderProgramCompiler.GetDriverFingerprint(gl);
            bool supportsProgramBinaries = ShaderProgramCompiler.SupportsProgramBinaries(gl);
            var binaries = new List<ShaderProgramBinary>();

            IReadOnlyList<BuiltInRasterShader> shaders = BuiltInShaderCatalog.RasterShaders;
            for (int i = 0; i < shaders.Count; i++)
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
                ShaderStageSource compute = BuiltInShaderCatalog.GetComputeSource();
                Stopwatch timer = Stopwatch.StartNew();
                uint program = ShaderProgramCompiler.CompileFromSource(gl, BuiltInShaderCatalog.ComputeProgramKey,
                    [compute], supportsProgramBinaries, out _);
                try
                {
                    ShaderProgramCompiler.WarmUpComputeProgram(gl, program);
                    ShaderProgramBinary? warmedBinary = ShaderProgramCompiler.CaptureProgramBinary(gl,
                        BuiltInShaderCatalog.ComputeProgramKey, [compute], program);
                    if (warmedBinary is not null)
                        binaries.Add(warmedBinary);
                    Console.WriteLine($"Compiled and dispatched NuxT compute shader in {timer.Elapsed.TotalMilliseconds:F1} ms." +
                                      (warmedBinary is null ? " A program binary could not be captured." : " Captured the binary after dispatch."));
                }
                finally
                {
                    gl.DeleteProgram(program);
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
            if (window != null)
                glfw.DestroyWindow(window);
            glfw.Terminate();
        }
    }
}