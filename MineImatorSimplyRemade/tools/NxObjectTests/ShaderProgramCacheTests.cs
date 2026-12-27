using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.window;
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
        var graphCapableShader = new BuiltInRasterShader("simple.vert", "simple.frag");
        var graphFreeShader = graphCapableShader with { ExcludeShaderGraphs = true };
        Check(graphCapableShader.Key != graphFreeShader.Key &&
              ShaderProgramBinaryCache.FingerprintSources(graphCapableShader.Key, BuiltInShaderCatalog.GetRasterSources(graphCapableShader)) !=
              ShaderProgramBinaryCache.FingerprintSources(graphFreeShader.Key, BuiltInShaderCatalog.GetRasterSources(graphFreeShader)),
            "Graph-free raster programs have independent binary cache keys and source fingerprints");
        ShaderStageSource computeSource = BuiltInShaderCatalog.GetComputeSource();
        Check(BuiltInShaderCatalog.ComputeProgramKey == "compute:nuxt.comp" &&
              !computeSource.Source.Contains("#include", StringComparison.Ordinal),
            "NuxT compute source has a stable cache key and expanded includes");
        NuxTShaderVariant[] variants = BuiltInShaderCatalog.ComputeVariants.ToArray();
        Check(variants.Length == 3 && variants.Distinct().Count() == 3 &&
              variants.Select(BuiltInShaderCatalog.GetComputeProgramKey).Distinct().Count() == 3,
            "NuxT variants have independent stable cache keys");
        string[] fingerprints = variants.Select(variant => ShaderProgramBinaryCache.FingerprintSources(
            BuiltInShaderCatalog.GetComputeProgramKey(variant), [BuiltInShaderCatalog.GetComputeSource(variant)])).ToArray();
        Check(fingerprints.Distinct().Count() == 3, "Each NuxT feature variant has a distinct source fingerprint");
        for (int i = 0; i < variants.Length; i++)
        {
            string key = BuiltInShaderCatalog.GetComputeProgramKey(variants[i]);
            var variantCache = new ShaderProgramBinaryCache("variant driver",
                [new ShaderProgramBinary(key, fingerprints[i], 1, [1])]);
            for (int j = 0; j < variants.Length; j++)
                Check(variantCache.TryGet(BuiltInShaderCatalog.GetComputeProgramKey(variants[j]), "variant driver",
                          fingerprints[j], out _) == (i == j),
                    "NuxT variant binaries cannot be reused for a different feature set");
        }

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

            string aggregatePath = Path.Combine(folder, "local", ShaderProgramBinaryCache.PackagedFileName);
            var additionalBinary = new ShaderProgramBinary("additional", changedFingerprint, 43, [5, 6, 7]);
            Check(ShaderProgramCompiler.StoreProgramBinaryLocally(driver, binary, aggregatePath),
                "Local cache is created after source compilation");
            Check(ShaderProgramCompiler.StoreProgramBinaryLocally(driver, additionalBinary, aggregatePath),
                "New local entries merge without dropping existing programs");
            Check(ShaderProgramBinaryCache.TryRead(aggregatePath, driver, out ShaderProgramBinaryCache? aggregate) &&
                  aggregate is not null && aggregate.Entries.Count == 2 &&
                  aggregate.TryGet("test", driver, originalFingerprint, out _) &&
                  aggregate.TryGet("additional", driver, changedFingerprint, out _),
                "Merged local cache retains binaries for multiple shaders");
            byte[] unchangedCache = File.ReadAllBytes(aggregatePath);
            Check(ShaderProgramCompiler.StoreProgramBinaryLocally(driver, additionalBinary, aggregatePath) &&
                  File.ReadAllBytes(aggregatePath).SequenceEqual(unchangedCache),
                "Re-saving an unchanged entry preserves the cache file");

            var replacementBinary = new ShaderProgramBinary("test", changedFingerprint, 44, [8, 9]);
            Check(ShaderProgramCompiler.StoreProgramBinaryLocally(driver, replacementBinary, aggregatePath) &&
                  ShaderProgramBinaryCache.TryRead(aggregatePath, driver, out aggregate) && aggregate is not null &&
                  aggregate.TryGet("test", driver, changedFingerprint, out ShaderProgramBinary? replaced) &&
                  replaced!.Bytes.SequenceEqual(replacementBinary.Bytes) && aggregate.Entries.Count == 2,
                "Source changes replace only the stale local entry");

            string corruptAggregatePath = Path.Combine(folder, "corrupt", ShaderProgramBinaryCache.PackagedFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(corruptAggregatePath)!);
            File.WriteAllBytes(corruptAggregatePath, [0x4e, 0x58, 0x47, 0x4c]);
            Check(ShaderProgramCompiler.StoreProgramBinaryLocally(driver, binary, corruptAggregatePath) &&
                  ShaderProgramBinaryCache.TryRead(corruptAggregatePath, driver, out ShaderProgramBinaryCache? recovered) &&
                  recovered is not null && recovered.TryGet("test", driver, originalFingerprint, out _),
                "Corrupt local cache is regenerated safely");

            string blocker = Path.Combine(folder, "not-a-directory");
            File.WriteAllText(blocker, "block");
            Check(!cache.TryWriteAtomic(Path.Combine(blocker, "cache.bin")), "Cache write failure is non-fatal");
            Check(!ShaderProgramCompiler.StoreProgramBinaryLocally(driver, binary,
                    Path.Combine(blocker, ShaderProgramBinaryCache.PackagedFileName)),
                "Local cache write failure is non-fatal");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static unsafe void ShaderProgramCacheGraphics(string? packagedCachePath = null, string? outputCachePath = null,
        NuxTShaderVariant variant = NuxTShaderVariant.Basic)
    {
        if (outputCachePath is not null)
        {
            outputCachePath = Path.GetFullPath(outputCachePath);
            if (File.Exists(outputCachePath))
                throw new IOException($"Refusing to overwrite the shader-cache output '{outputCachePath}'.");
        }

        SdlGlContext? glContext = SdlGlContext.TryCreate("Shader cache regression", 64, 64, 4, 3) ??
                                  SdlGlContext.TryCreate("Shader cache regression", 64, 64, 3, 3);
        Check(glContext != null, "Hidden OpenGL context");

        try
        {
            using GL gl = glContext!.CreateGL();
            var pair = new BuiltInRasterShader("edge.vert", "pixelate.frag");
            IReadOnlyList<ShaderStageSource> sources = BuiltInShaderCatalog.GetRasterSources(pair);
            string driver = ShaderProgramCompiler.GetDriverFingerprint(gl);
            string sourceFingerprint = ShaderProgramBinaryCache.FingerprintSources(pair.Key, sources);
            bool supportsBinaries = ShaderProgramCompiler.SupportsProgramBinaries(gl);
            string localCachePath = outputCachePath ?? Path.Combine(Path.GetTempPath(), "SimplyRemadeShaderCacheGraphics",
                Guid.NewGuid().ToString("N"), ShaderProgramBinaryCache.PackagedFileName);
            string missingPackagedCachePath = Path.Combine(Path.GetDirectoryName(localCachePath)!, "missing-packaged-cache.bin");

            uint compiled = ShaderProgramCompiler.CompileFromSource(gl, pair.Key, sources, supportsBinaries,
                out ShaderProgramBinary? binary);
            uint reloaded = 0;
            uint inputTexture = 0;
            uint outputTexture = 0;
            uint framebuffer = 0;
            uint vertexArray = 0;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(localCachePath)!);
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

                    uint generatedProgram = ShaderProgramCompiler.CreateProgram(gl, pair.Key, sources,
                        packagedCachePath: missingPackagedCachePath, localCachePath: localCachePath);
                    try
                    {
                        Check(generatedProgram != 0, "Missing compatible caches compile the raster program from GLSL");
                        Check(ShaderProgramBinaryCache.TryRead(localCachePath, driver,
                                out ShaderProgramBinaryCache? generatedCache) && generatedCache is not null &&
                              generatedCache.TryGet(pair.Key, driver, sourceFingerprint, out _),
                            "GLSL fallback writes a driver-matched local aggregate cache");
                        Check(sourcePixels.SequenceEqual(DrawPixelate(gl, generatedProgram, inputTexture, framebuffer,
                                vertexArray, width, height)),
                            "Generated local-cache program matches the source-compiled pixels");
                    }
                    finally
                    {
                        if (generatedProgram != 0)
                        {
                            gl.UseProgram(0);
                            gl.DeleteProgram(generatedProgram);
                        }
                    }

                    TextWriter originalOutput = Console.Out;
                    using var cacheHitOutput = new StringWriter();
                    uint cachedProgram = 0;
                    try
                    {
                        Console.SetOut(cacheHitOutput);
                        cachedProgram = ShaderProgramCompiler.CreateProgram(gl, pair.Key, sources,
                            packagedCachePath: missingPackagedCachePath, localCachePath: localCachePath);
                    }
                    finally
                    {
                        Console.SetOut(originalOutput);
                    }
                    try
                    {
                        Check(cachedProgram != 0 && cacheHitOutput.ToString().Contains(
                                "loaded from local binary cache", StringComparison.Ordinal),
                            "A later shader request loads the generated local binary");
                        Check(sourcePixels.SequenceEqual(DrawPixelate(gl, cachedProgram, inputTexture, framebuffer,
                                vertexArray, width, height)),
                            "Reloaded local-cache program preserves rendered pixels");
                    }
                    finally
                    {
                        if (cachedProgram != 0)
                        {
                            gl.UseProgram(0);
                            gl.DeleteProgram(cachedProgram);
                        }
                    }
                    CheckShaderCacheGlError(gl, "Program binary pixel comparison");
                }
                else
                {
                    Console.WriteLine("INFO Driver does not support OpenGL program binaries; binary reload pixel parity skipped.");
                }

                int progressCount = 0;
                TextWriter originalRasterOutput = Console.Out;
                using var rasterOutput = new StringWriter();
                try
                {
                    Console.SetOut(rasterOutput);
                    BuiltInShaderCatalog.PrepareRasterPrograms(gl, (current, total, _) =>
                    {
                        Equal(progressCount + 1, current, "Raster warmup reports ordered progress");
                        Equal(BuiltInShaderCatalog.RasterShaders.Count, total, "Raster warmup reports total programs");
                        progressCount++;
                    }, useBinaryCache: false);
                }
                finally
                {
                    Console.SetOut(originalRasterOutput);
                }
                Equal(BuiltInShaderCatalog.RasterShaders.Count, progressCount, "Every catalogued raster program is warmed");
                Check(!rasterOutput.ToString().Contains("compute:nuxt.comp", StringComparison.Ordinal),
                    "Raster preparation does not compile or prepare the NuxT compute shader");
                CheckShaderCacheGlError(gl, "Raster warmup");
                uint warmedProgram = ShaderProgramCompiler.CreateBuiltInRasterProgram(gl,
                    new BuiltInRasterShader("simple.vert", "simple.frag"));
                using var warmedShader = new MineImatorSimplyRemade.core.mdl.Shader(gl);
                warmedShader.CompileShader("simple.vert", "simple.frag");
                Equal(warmedProgram, warmedShader.ShaderProgram, "Warmup and later shader use share the same program");

                ShaderStageSource compute = BuiltInShaderCatalog.GetComputeSource(variant);
                string computeKey = BuiltInShaderCatalog.GetComputeProgramKey(variant);
                int major = gl.GetInteger(GLEnum.MajorVersion);
                int minor = gl.GetInteger(GLEnum.MinorVersion);
                if (major > 4 || major == 4 && minor >= 3)
                {
                    string computeFingerprint = ShaderProgramBinaryCache.FingerprintSources(computeKey, [compute]);
                    if (packagedCachePath is not null)
                    {
                        Check(ShaderProgramBinaryCache.TryRead(packagedCachePath, driver,
                                out ShaderProgramBinaryCache? packaged) && packaged is not null,
                            "Supplied shader cache is readable and matches the active driver");
                        Check(packaged!.TryGet(computeKey, driver, computeFingerprint,
                                out _),
                            "Supplied shader cache contains the current NuxT compute source fingerprint");
                        Console.WriteLine($"INFO Supplied shader cache matches NuxT compute source and driver: {packagedCachePath}");
                    }

                    if (packagedCachePath is not null && supportsBinaries)
                    {
                        gl.BindTexture(GLEnum.Texture2D, uint.MaxValue);
                        Check(gl.GetError() != GLEnum.NoError, "Test queues a stale OpenGL error before cache load");
                    }

                    string computeCachePath = packagedCachePath ?? localCachePath;
                    TextWriter originalComputeOutput = Console.Out;
                    using var computePreparationOutput = new StringWriter();
                    ShaderProgramBinary? startupBinary;
                    uint preparedComputeProgram;
                    try
                    {
                        Console.SetOut(computePreparationOutput);
                        preparedComputeProgram = BuiltInShaderCatalog.PrepareComputeProgram(gl, variant,
                            out startupBinary, packagedCachePath: packagedCachePath, localCachePath: localCachePath);
                    }
                    finally
                    {
                        Console.SetOut(originalComputeOutput);
                    }
                    Check(preparedComputeProgram != 0, "NuxT compute preparation returns a usable shared program");
                    string preparationLog = computePreparationOutput.ToString();
                    Console.WriteLine(preparationLog.TrimEnd());
                    if (supportsBinaries)
                    {
                        Check(startupBinary is not null, "Compute preparation returns its captured or cached binary");
                        if (packagedCachePath is null)
                        {
                            Check(preparationLog.Contains("used GLSL fallback", StringComparison.Ordinal) &&
                                  preparationLog.Contains("Dispatching a safe 1x1 NuxT warmup", StringComparison.Ordinal),
                                "Missing compute cache uses source compilation and one safe warmup");
                            Check(ShaderProgramBinaryCache.TryRead(localCachePath, driver,
                                    out ShaderProgramBinaryCache? startupCache) && startupCache is not null &&
                                  startupCache.TryGet(computeKey, driver,
                                      computeFingerprint, out _) && startupCache.Entries.Count >= 2,
                                "Warmed NuxT compute binary joins raster entries in the local cache");
                        }
                        else
                        {
                            Check(preparationLog.Contains("loaded from packaged binary cache", StringComparison.Ordinal) &&
                                  !preparationLog.Contains("Dispatching a safe 1x1 NuxT warmup", StringComparison.Ordinal),
                                "Compatible packaged compute binary skips synthetic warmup and recapture");
                        }

                        byte[] cacheBeforeReuse = File.ReadAllBytes(computeCachePath);
                        DateTime cacheWriteTimeBeforeReuse = File.GetLastWriteTimeUtc(computeCachePath);
                        ShaderProgramCompiler.InvalidateBuiltInComputeProgram(gl, preparedComputeProgram);
                        TextWriter originalReuseOutput = Console.Out;
                        using var computeReuseOutput = new StringWriter();
                        uint reusedComputeProgram;
                        try
                        {
                            Console.SetOut(computeReuseOutput);
                            reusedComputeProgram = BuiltInShaderCatalog.PrepareComputeProgram(gl, variant,
                                out ShaderProgramBinary? reusedBinary, packagedCachePath: packagedCachePath,
                                localCachePath: localCachePath);
                            Check(reusedBinary is not null, "Cached compute preparation returns the reused binary");
                        }
                        finally
                        {
                            Console.SetOut(originalReuseOutput);
                        }
                        string reuseLog = computeReuseOutput.ToString();
                        Console.WriteLine(reuseLog.TrimEnd());
                        Check(reusedComputeProgram != 0 &&
                              (reuseLog.Contains("loaded from local binary cache", StringComparison.Ordinal) ||
                               reuseLog.Contains("loaded from packaged binary cache", StringComparison.Ordinal)) &&
                              !reuseLog.Contains("Dispatching a safe 1x1 NuxT warmup", StringComparison.Ordinal) &&
                              !reuseLog.Contains("Saved shader program", StringComparison.Ordinal),
                            "A later compute-cache hit loads the binary without warmup, recapture or save");
                        Check(File.ReadAllBytes(computeCachePath).SequenceEqual(cacheBeforeReuse) &&
                              File.GetLastWriteTimeUtc(computeCachePath) == cacheWriteTimeBeforeReuse,
                            "Reusing a compute binary leaves the existing cache contents and timestamp unchanged");
                        preparedComputeProgram = reusedComputeProgram;
                    }
                    else
                    {
                        Check(startupBinary is null, "Unsupported drivers do not report a persisted compute binary");
                        Check(preparationLog.Contains("Dispatching a safe 1x1 NuxT warmup", StringComparison.Ordinal),
                            "Source-built compute program is warmed on first use without binary support");
                        TextWriter originalReuseOutput = Console.Out;
                        using var computeReuseOutput = new StringWriter();
                        try
                        {
                            Console.SetOut(computeReuseOutput);
                            uint reusedComputeProgram = BuiltInShaderCatalog.PrepareComputeProgram(gl, variant,
                                out _, packagedCachePath: packagedCachePath, localCachePath: localCachePath);
                            Equal(preparedComputeProgram, reusedComputeProgram,
                                "Shared compute preparation reuses a warmed program without binary support");
                        }
                        finally
                        {
                            Console.SetOut(originalReuseOutput);
                        }
                        Check(!computeReuseOutput.ToString().Contains("Dispatching a safe 1x1 NuxT warmup", StringComparison.Ordinal),
                            "Unsupported binary capture still warms the shared program only once");
                    }
                    Check(gl.GetError() == GLEnum.NoError, "Stale OpenGL errors do not reject a valid packaged binary");

                    var scene = new NuxTScene([], Vector3.Zero);
                    var camera = new NuxTCamera(new Vector3(0f, 0f, 1f), -Vector3.UnitZ, Vector3.UnitY, 1f);
                    var settings = new NuxTSettings(Samples: 1, MaxBounces: 0);
                    using var firstRenderer = new NuxTComputeRenderer(gl, packagedCachePath);
                    Equal(0u, GetNuxTComputeProgram(firstRenderer), "Renderer construction waits for the scene's shader variant");
                    Stopwatch dispatchTimer = Stopwatch.StartNew();
                    Check(firstRenderer.Render(scene, camera, 1, 1, settings, completeImmediately: true),
                        $"NuxT renderer dispatches after on-demand compute preparation: {firstRenderer.Status}");
                    uint sharedProgram = GetNuxTComputeProgram(firstRenderer);
                    Console.WriteLine($"INFO NuxT first 1x1 renderer sample after on-demand preparation took {dispatchTimer.Elapsed.TotalMilliseconds:F1} ms.");
                    byte[] sample = new byte[4];
                    gl.BindTexture(GLEnum.Texture2D, firstRenderer.OutputTexture);
                    fixed (byte* pixel = sample)
                        gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.UnsignedByte, pixel);
                    Check(sample.SequenceEqual(new byte[] { 0, 0, 0, 255 }),
                        "Cached NuxT program produces the exact opaque black environment pixel");

                    firstRenderer.Dispose();
                    using var secondRenderer = new NuxTComputeRenderer(gl, packagedCachePath);
                    Check(secondRenderer.Render(scene, camera, 1, 1, settings, completeImmediately: true),
                        $"NuxT renderer remains usable after the first renderer is disposed: {secondRenderer.Status}");
                    Equal(sharedProgram, GetNuxTComputeProgram(secondRenderer),
                        "NuxT renderer reuses the shared compute program after disposal");
                    CheckShaderCacheGlError(gl, "NuxT compute preparation and renderer reuse");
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
                if (outputCachePath is null)
                {
                    string? localCacheDirectory = Path.GetDirectoryName(localCachePath);
                    if (localCacheDirectory is not null && Directory.Exists(localCacheDirectory))
                        Directory.Delete(localCacheDirectory, recursive: true);
                }
                else if (File.Exists(localCachePath))
                    Console.WriteLine($"INFO Retained shader cache for fresh-process reload: {localCachePath}");
            }
        }
        finally
        {
            glContext!.Dispose();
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