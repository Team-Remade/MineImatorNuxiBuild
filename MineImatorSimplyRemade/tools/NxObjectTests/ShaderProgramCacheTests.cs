using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using MineImatorSimplyRemade.core.graphics;
using Silk.NET.GLFW;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static void ShaderProgramCacheCpu()
    {
        string[] keys = BuiltInShaderCatalog.RasterShaders.Select(shader => shader.Key).ToArray();
        Check(keys.Length > 20 && keys.Distinct(StringComparer.Ordinal).Count() == keys.Length,
            "Built-in shader catalog contains every raster program exactly once");
        foreach (BuiltInRasterShader shader in BuiltInShaderCatalog.RasterShaders)
        {
            IReadOnlyList<ShaderStageSource> sources = BuiltInShaderCatalog.GetRasterSources(shader);
            Check(sources.Count == 2 && sources.All(source => !string.IsNullOrWhiteSpace(source.Source)),
                $"Built-in shader source loads: {shader.Key}");
            Check(sources.All(source => !source.Source.Contains("#include", StringComparison.Ordinal)),
                $"Built-in includes are expanded: {shader.Key}");
        }
        ShaderStageSource computeSource = BuiltInShaderCatalog.GetComputeSource();
        Check(BuiltInShaderCatalog.ComputeProgramKey == "compute:nuxt.comp" &&
              !computeSource.Source.Contains("#include", StringComparison.Ordinal),
            "NuxT compute source has a stable cache key and expanded includes");

        ShaderStageSource[] original = [new(GLEnum.VertexShader, "test.vert", "#version 330 core\nvoid main(){}")];
        ShaderStageSource[] changed = [new(GLEnum.VertexShader, "test.vert", "#version 330 core\nvoid main(){gl_Position=vec4(0.0);}")];
        string originalFingerprint = ShaderProgramBinaryCache.FingerprintSources("test", original);
        string changedFingerprint = ShaderProgramBinaryCache.FingerprintSources("test", changed);
        Check(originalFingerprint != changedFingerprint, "Expanded source edits change the fingerprint");

        string folder = Path.Combine(Path.GetTempPath(), "SimplyRemadeShaderCacheTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            const string driver = "test vendor\ntest renderer\n4.6 test\nGLSL 4.60";
            var binary = new ShaderProgramBinary("test", originalFingerprint, 42, [1, 2, 3, 4]);
            var cache = new ShaderProgramBinaryCache(driver, [binary]);
            Check(cache.TryGet("test", driver, originalFingerprint, out ShaderProgramBinary? retrieved) &&
                  retrieved!.Bytes.SequenceEqual(binary.Bytes), "Matching driver and source retrieve the binary");
            Check(!cache.TryGet("test", "different driver", originalFingerprint, out _), "Driver mismatch rejects the binary");
            Check(!cache.TryGet("test", driver, changedFingerprint, out _), "Source mismatch rejects the binary");

            string path = Path.Combine(folder, "programs.bin");
            Check(cache.TryWriteAtomic(path), "Cache writes atomically");
            Check(ShaderProgramBinaryCache.TryRead(path, driver, out ShaderProgramBinaryCache? loaded) && loaded is not null,
                "Written cache can be read");
            Check(loaded!.TryGet("test", driver, originalFingerprint, out _), "Round-tripped cache preserves its entry");
            Check(!ShaderProgramBinaryCache.TryRead(path, "different driver", out _), "File-level driver mismatch rejects the cache");

            byte[] written = File.ReadAllBytes(path);
            File.WriteAllBytes(path, written[..^1]);
            Check(!ShaderProgramBinaryCache.TryRead(path, driver, out _), "Truncated cache is rejected");
            File.WriteAllBytes(path, [0x4e, 0x58, 0x47, 0x4c]);
            Check(!ShaderProgramBinaryCache.TryRead(path, driver, out _), "Malformed cache header is rejected");

            string blocker = Path.Combine(folder, "not-a-directory");
            File.WriteAllText(blocker, "block");
            Check(!cache.TryWriteAtomic(Path.Combine(blocker, "cache.bin")), "Cache write failure is non-fatal");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static unsafe void ShaderProgramCacheGraphics(string? packagedCachePath = null)
    {
        using Glfw glfw = Glfw.GetApi();
        Check(glfw.Init(), "GLFW initialization");
        glfw.WindowHint(WindowHintBool.Visible, false);
        glfw.WindowHint(WindowHintInt.ContextVersionMajor, 4);
        glfw.WindowHint(WindowHintInt.ContextVersionMinor, 3);
        glfw.WindowHint(WindowHintOpenGlProfile.OpenGlProfile, OpenGlProfile.Core);
        WindowHandle* window = glfw.CreateWindow(64, 64, "Shader cache regression", null, null);
        if (window == null)
        {
            glfw.WindowHint(WindowHintInt.ContextVersionMajor, 3);
            glfw.WindowHint(WindowHintInt.ContextVersionMinor, 3);
            window = glfw.CreateWindow(64, 64, "Shader cache regression", null, null);
        }
        Check(window != null, "Hidden OpenGL context");

        try
        {
            glfw.MakeContextCurrent(window);
            using GL gl = GL.GetApi(glfw.GetProcAddress);
            var pair = new BuiltInRasterShader("edge.vert", "pixelate.frag");
            IReadOnlyList<ShaderStageSource> sources = BuiltInShaderCatalog.GetRasterSources(pair);
            string driver = ShaderProgramCompiler.GetDriverFingerprint(gl);
            string sourceFingerprint = ShaderProgramBinaryCache.FingerprintSources(pair.Key, sources);
            bool supportsBinaries = ShaderProgramCompiler.SupportsProgramBinaries(gl);

            uint compiled = ShaderProgramCompiler.CompileFromSource(gl, pair.Key, sources, supportsBinaries,
                out ShaderProgramBinary? binary);
            uint reloaded = 0;
            uint inputTexture = 0;
            uint outputTexture = 0;
            uint framebuffer = 0;
            uint vertexArray = 0;
            try
            {
                Check(compiled != 0, "Raster shader source compiles and links");
                CheckShaderCacheGlError(gl, "Source compilation");
                bool failedCompilation = false;
                try
                {
                    ShaderProgramCompiler.CompileFromSource(gl, "invalid-test-program",
                        [new(GLEnum.VertexShader, "invalid.vert", "#version 330 core\nnot valid GLSL")], false, out _);
                }
                catch (InvalidOperationException)
                {
                    failedCompilation = true;
                }
                Check(failedCompilation, "Invalid shader source fails cleanly");
                CheckShaderCacheGlError(gl, "Expected shader compile failure");

                uint retry = ShaderProgramCompiler.CompileFromSource(gl, pair.Key, sources, false, out _);
                try
                {
                    Check(retry != 0, "Shader compiles successfully after a failed compile");
                }
                finally
                {
                    gl.DeleteProgram(retry);
                }
                CheckShaderCacheGlError(gl, "Compile retry");

                if (binary is not null)
                {
                    Check(ShaderProgramCompiler.TryLoadProgramBinary(gl, binary, driver, sourceFingerprint, out reloaded),
                        "Driver-matched program binary reloads and links");
                    const int width = 8;
                    const int height = 8;
                    byte[] input = new byte[width * height * 4];
                    for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int offset = (y * width + x) * 4;
                        input[offset] = (byte)(x * 29);
                        input[offset + 1] = (byte)(y * 31);
                        input[offset + 2] = (byte)((x + y) * 17);
                        input[offset + 3] = 255;
                    }

                    inputTexture = CreateTexture(gl, width, height, input);
                    outputTexture = CreateTexture(gl, width, height, null);
                    framebuffer = gl.GenFramebuffer();
                    gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
                    gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, outputTexture, 0);
                    Check(gl.CheckFramebufferStatus(GLEnum.Framebuffer) == GLEnum.FramebufferComplete,
                        "Shader binary comparison framebuffer is complete");
                    vertexArray = gl.GenVertexArray();
                    byte[] sourcePixels = DrawPixelate(gl, compiled, inputTexture, framebuffer, vertexArray, width, height);
                    byte[] binaryPixels = DrawPixelate(gl, reloaded, inputTexture, framebuffer, vertexArray, width, height);
                    Check(sourcePixels.SequenceEqual(binaryPixels), "Program binary renders identical pixels to GLSL compilation");
                    CheckShaderCacheGlError(gl, "Program binary pixel comparison");
                }
                else
                {
                    Console.WriteLine("INFO Driver does not support OpenGL program binaries; binary reload pixel parity skipped.");
                }

                int progressCount = 0;
                BuiltInShaderCatalog.PrepareRasterPrograms(gl, (current, total, _) =>
                {
                    Equal(progressCount + 1, current, "Raster warmup reports ordered progress");
                    Equal(BuiltInShaderCatalog.RasterShaders.Count, total, "Raster warmup reports total programs");
                    progressCount++;
                }, useBinaryCache: false);
                Equal(BuiltInShaderCatalog.RasterShaders.Count, progressCount, "Every catalogued raster program is warmed");
                CheckShaderCacheGlError(gl, "Raster warmup");
                uint warmedProgram = ShaderProgramCompiler.CreateBuiltInRasterProgram(gl,
                    new BuiltInRasterShader("simple.vert", "simple.frag"));
                using var warmedShader = new MineImatorSimplyRemade.core.mdl.Shader(gl);
                warmedShader.CompileShader("simple.vert", "simple.frag");
                Equal(warmedProgram, warmedShader.ShaderProgram, "Warmup and later shader use share the same program");

                ShaderStageSource compute = BuiltInShaderCatalog.GetComputeSource();
                int major = gl.GetInteger(GLEnum.MajorVersion);
                int minor = gl.GetInteger(GLEnum.MinorVersion);
                if (major > 4 || major == 4 && minor >= 3)
                {
                    string computeFingerprint = ShaderProgramBinaryCache.FingerprintSources(
                        BuiltInShaderCatalog.ComputeProgramKey, [compute]);
                    if (packagedCachePath is not null)
                    {
                        Check(ShaderProgramBinaryCache.TryRead(packagedCachePath, driver,
                                out ShaderProgramBinaryCache? packaged) && packaged is not null,
                            "Supplied shader cache is readable and matches the active driver");
                        Check(packaged!.TryGet(BuiltInShaderCatalog.ComputeProgramKey, driver, computeFingerprint,
                                out _),
                            "Supplied shader cache contains the current NuxT compute source fingerprint");
                        Console.WriteLine($"INFO Supplied shader cache matches NuxT compute source and driver: {packagedCachePath}");
                    }

                    if (packagedCachePath is not null && supportsBinaries)
                    {
                        gl.BindTexture(GLEnum.Texture2D, uint.MaxValue);
                        Check(gl.GetError() != GLEnum.NoError, "Test queues a stale OpenGL error before cache load");
                    }
                    if (packagedCachePath is null)
                    {
                        uint computeProgram = ShaderProgramCompiler.CompileFromSource(gl,
                            BuiltInShaderCatalog.ComputeProgramKey, [compute], supportsBinaries, out _);
                        try
                        {
                            Check(computeProgram != 0, "NuxT compute source compiles and links");
                            ShaderProgramCompiler.WarmUpComputeProgram(gl, computeProgram);
                            ShaderProgramBinary? computeBinary = ShaderProgramCompiler.CaptureProgramBinary(gl,
                                BuiltInShaderCatalog.ComputeProgramKey, [compute], computeProgram);
                            if (computeBinary is not null)
                            {
                                bool loaded = ShaderProgramCompiler.TryLoadProgramBinary(gl, computeBinary, driver,
                                    computeFingerprint, out uint loadedCompute);
                                try
                                {
                                    Check(loaded, "Warmed NuxT compute binary reloads");
                                    if (loaded)
                                        ShaderProgramCompiler.WarmUpComputeProgram(gl, loadedCompute);
                                }
                                finally
                                {
                                    if (loadedCompute != 0)
                                        gl.DeleteProgram(loadedCompute);
                                }
                            }
                        }
                        finally
                        {
                            gl.DeleteProgram(computeProgram);
                        }
                    }

                    ShaderProgramBinary? startupBinary = BuiltInShaderCatalog.PrepareComputeProgram(gl,
                        packagedCachePath: packagedCachePath, saveLocalCache: false);
                    if (supportsBinaries)
                        Check(startupBinary is not null, "Startup captures a compute binary after warmup");
                    Check(gl.GetError() == GLEnum.NoError, "Stale OpenGL errors do not reject a valid packaged binary");

                    var scene = new NuxTScene([], Vector3.Zero);
                    var camera = new NuxTCamera(new Vector3(0f, 0f, 1f), -Vector3.UnitZ, Vector3.UnitY, 1f);
                    var settings = new NuxTSettings(Samples: 1, MaxBounces: 0);
                    using var firstRenderer = new NuxTComputeRenderer(gl, packagedCachePath);
                    uint sharedProgram = GetNuxTComputeProgram(firstRenderer);
                    Stopwatch dispatchTimer = Stopwatch.StartNew();
                    Check(firstRenderer.Render(scene, camera, 1, 1, settings, completeImmediately: true),
                        $"NuxT renderer dispatches after binary warmup: {firstRenderer.Status}");
                    Console.WriteLine($"INFO NuxT first 1x1 renderer sample after startup warmup took {dispatchTimer.Elapsed.TotalMilliseconds:F1} ms.");

                    firstRenderer.Dispose();
                    using var secondRenderer = new NuxTComputeRenderer(gl, packagedCachePath);
                    Equal(sharedProgram, GetNuxTComputeProgram(secondRenderer),
                        "NuxT renderer reuses the shared compute program after disposal");
                    Check(secondRenderer.Render(scene, camera, 1, 1, settings, completeImmediately: true),
                        $"NuxT renderer remains usable after the first renderer is disposed: {secondRenderer.Status}");
                    CheckShaderCacheGlError(gl, "NuxT compute warmup and renderer reuse");
                }
                CheckShaderCacheGlError(gl, "Shader cache graphics checks");
            }
            finally
            {
                gl.DeleteProgram(compiled);
                if (reloaded != 0)
                    gl.DeleteProgram(reloaded);
                if (vertexArray != 0)
                    gl.DeleteVertexArray(vertexArray);
                if (framebuffer != 0)
                    gl.DeleteFramebuffer(framebuffer);
                if (outputTexture != 0)
                    gl.DeleteTexture(outputTexture);
                if (inputTexture != 0)
                    gl.DeleteTexture(inputTexture);
            }
        }
        finally
        {
            glfw.DestroyWindow(window);
            glfw.Terminate();
        }
    }

    private static uint GetNuxTComputeProgram(NuxTComputeRenderer renderer)
    {
        PropertyInfo property = typeof(NuxTComputeRenderer).GetProperty("ComputeProgram",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMemberException(nameof(NuxTComputeRenderer), "ComputeProgram");
        return (uint)(property.GetValue(renderer) ?? throw new InvalidOperationException("Compute program is unavailable."));
    }

    private static unsafe uint CreateTexture(GL gl, int width, int height, byte[]? pixels)
    {
        uint texture = gl.GenTexture();
        gl.BindTexture(GLEnum.Texture2D, texture);
        fixed (byte* data = pixels)
            gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0,
                GLEnum.Rgba, GLEnum.UnsignedByte, data);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
        return texture;
    }

    private static unsafe byte[] DrawPixelate(GL gl, uint program, uint inputTexture, uint framebuffer,
        uint vertexArray, int width, int height)
    {
        gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.UseProgram(program);
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, inputTexture);
        gl.Uniform1(gl.GetUniformLocation(program, "uScene"), 0);
        gl.Uniform1(gl.GetUniformLocation(program, "uSize"), 2f);
        gl.BindVertexArray(vertexArray);
        gl.DrawArrays(GLEnum.Triangles, 0, 3);
        byte[] pixels = new byte[width * height * 4];
        fixed (byte* destination = pixels)
            gl.ReadPixels(0, 0, (uint)width, (uint)height, GLEnum.Rgba, GLEnum.UnsignedByte, destination);
        return pixels;
    }

    private static void CheckShaderCacheGlError(GL gl, string stage)
    {
        GLEnum error = gl.GetError();
        Check(error == GLEnum.NoError, $"{stage} leaves OpenGL error-free (0x{(uint)error:X})");
    }
}