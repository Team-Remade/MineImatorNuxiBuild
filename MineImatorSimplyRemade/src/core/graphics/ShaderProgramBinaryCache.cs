using System.Diagnostics;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Silk.NET.Core.Native;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.graphics;

public sealed record ShaderProgramBinary(string Key, string SourceFingerprint, uint Format, byte[] Bytes);

public sealed class ShaderProgramBinaryCache
{
    private const int FileVersion = 1;
    private const int MaxEntries = 512;
    private const int MaxStringBytes = 16 * 1024;
    private const int MaxBinaryBytes = 128 * 1024 * 1024;
    private static readonly byte[] Magic = "NXGL"u8.ToArray();
    private readonly Dictionary<string, ShaderProgramBinary> _entries;

    public string DriverFingerprint { get; }
    public IReadOnlyCollection<ShaderProgramBinary> Entries => _entries.Values;
    public const string PackagedFileName = "shader-program-cache.bin";

    public ShaderProgramBinaryCache(string driverFingerprint, IEnumerable<ShaderProgramBinary> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driverFingerprint);
        DriverFingerprint = driverFingerprint;
        _entries = new Dictionary<string, ShaderProgramBinary>(StringComparer.Ordinal);
        foreach (ShaderProgramBinary entry in entries)
        {
            if (entry.Bytes.Length == 0 || entry.Bytes.Length > MaxBinaryBytes)
                throw new ArgumentOutOfRangeException(nameof(entries), "Program binary has an invalid size.");
            _entries[entry.Key] = entry;
        }
        if (_entries.Count > MaxEntries)
            throw new ArgumentOutOfRangeException(nameof(entries), "Too many program binaries.");
    }

    public bool TryGet(string key, string driverFingerprint, string sourceFingerprint, out ShaderProgramBinary? binary)
    {
        binary = null;
        if (!string.Equals(DriverFingerprint, driverFingerprint, StringComparison.Ordinal) ||
            !_entries.TryGetValue(key, out ShaderProgramBinary? value) ||
            !string.Equals(value.SourceFingerprint, sourceFingerprint, StringComparison.Ordinal))
            return false;
        binary = value;
        return true;
    }

    public bool HasSameEntry(ShaderProgramBinary binary) =>
        _entries.TryGetValue(binary.Key, out ShaderProgramBinary? existing) &&
        string.Equals(existing.SourceFingerprint, binary.SourceFingerprint, StringComparison.Ordinal) &&
        existing.Format == binary.Format && existing.Bytes.AsSpan().SequenceEqual(binary.Bytes);

    public ShaderProgramBinaryCache WithEntry(ShaderProgramBinary binary)
    {
        var entries = new Dictionary<string, ShaderProgramBinary>(_entries, StringComparer.Ordinal)
        {
            [binary.Key] = binary
        };
        return new ShaderProgramBinaryCache(DriverFingerprint, entries.Values);
    }

    public static string FingerprintSources(string key, IReadOnlyList<ShaderStageSource> sources)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(key);
        foreach (ShaderStageSource source in sources)
        {
            Append(((uint)source.Stage).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Append(source.Name);
            Append(source.Source);
        }
        return Convert.ToHexString(hash.GetHashAndReset());

        void Append(string value)
        {
            byte[] data = Encoding.UTF8.GetBytes(value);
            hash.AppendData(BitConverter.GetBytes(data.Length));
            hash.AppendData(data);
        }
    }

    public static bool TryRead(string path, string expectedDriverFingerprint, out ShaderProgramBinaryCache? cache)
    {
        cache = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            if (stream.Length < Magic.Length + sizeof(int))
                return false;
            if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic) || reader.ReadInt32() != FileVersion)
                return false;
            string driver = ReadString(reader, stream);
            if (!string.Equals(driver, expectedDriverFingerprint, StringComparison.Ordinal))
                return false;
            int count = reader.ReadInt32();
            if (count < 0 || count > MaxEntries)
                return false;
            var entries = new List<ShaderProgramBinary>(count);
            for (int i = 0; i < count; i++)
            {
                string key = ReadString(reader, stream);
                string fingerprint = ReadString(reader, stream);
                uint format = reader.ReadUInt32();
                int length = reader.ReadInt32();
                if (length <= 0 || length > MaxBinaryBytes || length > stream.Length - stream.Position)
                    return false;
                byte[] bytes = reader.ReadBytes(length);
                if (bytes.Length != length)
                    return false;
                entries.Add(new ShaderProgramBinary(key, fingerprint, format, bytes));
            }
            if (stream.Position != stream.Length)
                return false;
            cache = new ShaderProgramBinaryCache(driver, entries);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException or
                                           ArgumentException or InvalidDataException or DecoderFallbackException)
        {
            return false;
        }
    }

    public bool TryWriteAtomic(string path)
    {
        string? temporaryPath = null;
        try
        {
            string fullPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(directory))
                return false;
            Directory.CreateDirectory(directory);
            temporaryPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: false))
            {
                writer.Write(Magic);
                writer.Write(FileVersion);
                WriteString(writer, DriverFingerprint);
                writer.Write(_entries.Count);
                foreach (ShaderProgramBinary entry in _entries.Values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                {
                    WriteString(writer, entry.Key);
                    WriteString(writer, entry.SourceFingerprint);
                    writer.Write(entry.Format);
                    writer.Write(entry.Bytes.Length);
                    writer.Write(entry.Bytes);
                }
            }
            File.Move(temporaryPath, fullPath, overwrite: true);
            temporaryPath = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException or
                                           ArgumentException or NotSupportedException)
        {
            return false;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try { File.Delete(temporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (SecurityException) { }
            }
        }
    }

    private static string ReadString(BinaryReader reader, Stream stream)
    {
        int length = reader.ReadInt32();
        if (length < 0 || length > MaxStringBytes || length > stream.Length - stream.Position)
            throw new InvalidDataException("Invalid shader-cache string length.");
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
            throw new EndOfStreamException();
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > MaxStringBytes)
            throw new InvalidDataException("Shader-cache string is too long.");
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }
}

public static class ShaderProgramCompiler
{
    private static readonly Dictionary<string, ShaderProgramBinaryCache?> PackagedCaches = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (string Fingerprint, uint Program)> SharedPrograms = new(StringComparer.Ordinal);
    private static readonly Dictionary<uint, ShaderProgramBinary> LoadedComputePrograms = new();
    private static readonly Dictionary<uint, ShaderProgramBinary?> PreparedComputePrograms = new();
    private static readonly object CacheLock = new();

    public static string GetDriverFingerprint(GL gl)
    {
        string vendor = GetString(gl, StringName.Vendor);
        string renderer = GetString(gl, StringName.Renderer);
        string version = GetString(gl, StringName.Version);
        string shadingLanguage = GetString(gl, StringName.ShadingLanguageVersion);
        return $"{vendor}\n{renderer}\n{version}\n{shadingLanguage}";
    }

    public static bool SupportsProgramBinaries(GL gl)
    {
        int major = gl.GetInteger(GLEnum.MajorVersion);
        int minor = gl.GetInteger(GLEnum.MinorVersion);
        bool coreSupport = major > 4 || major == 4 && minor >= 1;
        bool extensionSupport = gl.IsExtensionPresent("GL_ARB_get_program_binary");
        if (!coreSupport && !extensionSupport)
            return false;
        return gl.GetInteger(GLEnum.NumProgramBinaryFormats) > 0;
    }

    public static uint CreateBuiltInRasterProgram(GL gl, BuiltInRasterShader shader, bool useBinaryCache = true,
        string? localCachePath = null)
    {
        IReadOnlyList<ShaderStageSource> sources = BuiltInShaderCatalog.GetRasterSources(shader);
        string fingerprint = ShaderProgramBinaryCache.FingerprintSources(shader.Key, sources);
        lock (CacheLock)
        {
            if (SharedPrograms.TryGetValue(shader.Key, out (string Fingerprint, uint Program) cached) &&
                cached.Fingerprint == fingerprint)
                return cached.Program;
            uint program = CreateProgram(gl, shader.Key, sources, useBinaryCache, localCachePath: localCachePath);
            SharedPrograms[shader.Key] = (fingerprint, program);
            return program;
        }
    }

    public static uint CreateBuiltInComputeProgram(GL gl, bool useBinaryCache = true,
        string? packagedCachePath = null, string? localCachePath = null)
        => CreateBuiltInComputeProgram(gl, NuxTShaderVariant.Volumes, useBinaryCache, packagedCachePath, localCachePath);

    public static uint CreateBuiltInComputeProgram(GL gl, NuxTShaderVariant variant, bool useBinaryCache = true,
        string? packagedCachePath = null, string? localCachePath = null)
    {
        ShaderStageSource source = BuiltInShaderCatalog.GetComputeSource(variant);
        string key = BuiltInShaderCatalog.GetComputeProgramKey(variant);
        string fingerprint = ShaderProgramBinaryCache.FingerprintSources(key, [source]);
        lock (CacheLock)
        {
            if (SharedPrograms.TryGetValue(key, out (string Fingerprint, uint Program) cached) &&
                cached.Fingerprint == fingerprint)
                return cached.Program;
            uint program = CreateProgram(gl, key, [source], useBinaryCache, packagedCachePath, localCachePath);
            SharedPrograms[key] = (fingerprint, program);
            return program;
        }
    }

    public static uint CreateProgram(GL gl, string key, IReadOnlyList<ShaderStageSource> sources,
        bool useBinaryCache = true, string? packagedCachePath = null, string? localCachePath = null)
    {
        ArgumentNullException.ThrowIfNull(gl);
        string fingerprint = ShaderProgramBinaryCache.FingerprintSources(key, sources);
        bool driverSupportsBinaries = SupportsProgramBinaries(gl);
        bool supportsBinaries = useBinaryCache && driverSupportsBinaries;
        string driver = GetDriverFingerprint(gl);
        string missReason = !useBinaryCache
            ? "binary-cache use disabled for this compilation"
            : driverSupportsBinaries
                ? "local and packaged caches unavailable"
                : "OpenGL program binaries are unsupported";
        if (supportsBinaries)
        {
            string activeLocalPath = localCachePath ?? GetLocalCachePath(driver);
            if (ShaderProgramBinaryCache.TryRead(activeLocalPath, driver, out ShaderProgramBinaryCache? local) && local is not null)
            {
                if (local.TryGet(key, driver, fingerprint, out ShaderProgramBinary? localBinary))
                {
                    Stopwatch loadTimer = Stopwatch.StartNew();
                    if (TryLoadProgramBinary(gl, localBinary!, driver, fingerprint, out uint localProgram))
                    {
                        RememberLoadedComputeProgram(key, localProgram, localBinary!);
                        Console.WriteLine($"Shader program '{key}' loaded from local binary cache in {loadTimer.Elapsed.TotalMilliseconds:F1} ms.");
                        return localProgram;
                    }
                    missReason = "local binary was rejected by the OpenGL driver";
                }
                else
                    missReason = DescribeEntryMismatch(local, key, fingerprint, "local");
            }
            else if (File.Exists(activeLocalPath))
                missReason = "local cache is malformed or incompatible with the active driver";

            // Read the older per-program cache layout so upgrades retain existing local binaries.
            string? legacyLocalPath = localCachePath is null ? GetLocalCachePath(driver, key) : null;
            if (legacyLocalPath is not null &&
                ShaderProgramBinaryCache.TryRead(legacyLocalPath, driver, out ShaderProgramBinaryCache? legacy) && legacy is not null)
            {
                if (legacy.TryGet(key, driver, fingerprint, out ShaderProgramBinary? legacyBinary))
                {
                    Stopwatch loadTimer = Stopwatch.StartNew();
                    if (TryLoadProgramBinary(gl, legacyBinary!, driver, fingerprint, out uint legacyProgram))
                    {
                        RememberLoadedComputeProgram(key, legacyProgram, legacyBinary!);
                        Console.WriteLine($"Shader program '{key}' loaded from legacy local binary cache in {loadTimer.Elapsed.TotalMilliseconds:F1} ms.");
                        return legacyProgram;
                    }
                    missReason = "legacy local binary was rejected by the OpenGL driver";
                }
                else
                    missReason = DescribeEntryMismatch(legacy, key, fingerprint, "legacy local");
            }

            ShaderProgramBinaryCache? packaged = LoadPackagedCache(driver, packagedCachePath);
            if (packaged is not null)
            {
                if (packaged.TryGet(key, driver, fingerprint, out ShaderProgramBinary? packagedBinary))
                {
                    Stopwatch loadTimer = Stopwatch.StartNew();
                    if (TryLoadProgramBinary(gl, packagedBinary!, driver, fingerprint, out uint packagedProgram))
                    {
                        RememberLoadedComputeProgram(key, packagedProgram, packagedBinary!);
                        Console.WriteLine($"Shader program '{key}' loaded from packaged binary cache in {loadTimer.Elapsed.TotalMilliseconds:F1} ms.");
                        return packagedProgram;
                    }
                    missReason = "packaged binary was rejected by the OpenGL driver";
                }
                else
                    missReason = DescribeEntryMismatch(packaged, key, fingerprint, "packaged");
            }
        }

        Stopwatch compileTimer = Stopwatch.StartNew();
        bool isCompute = BuiltInShaderCatalog.IsComputeProgram(key);
        bool retrieveBinary = supportsBinaries && !isCompute;
        uint program = CompileFromSource(gl, key, sources, retrieveBinary, out ShaderProgramBinary? compiledBinary,
            makeBinaryRetrievable: supportsBinaries);
        if (useBinaryCache && compiledBinary is not null && !isCompute)
            StoreProgramBinaryLocally(driver, compiledBinary, localCachePath);
        Console.WriteLine($"Shader program '{key}' used GLSL fallback ({missReason}); compile/link took {compileTimer.Elapsed.TotalMilliseconds:F1} ms.");
        return program;
    }

    public static ShaderProgramBinary? CaptureProgramBinary(GL gl, string key,
        IReadOnlyList<ShaderStageSource> sources, uint program)
    {
        if (!SupportsProgramBinaries(gl) || program == 0)
            return null;
        if (!TryGetProgramBinary(gl, program, out uint format, out byte[]? bytes))
            return null;
        return new ShaderProgramBinary(key, ShaderProgramBinaryCache.FingerprintSources(key, sources), format, bytes!);
    }

    public static bool StoreProgramBinaryLocally(string driver, ShaderProgramBinary binary, string? localCachePath = null)
    {
        string path = localCachePath ?? GetLocalCachePath(driver);
        lock (CacheLock)
        {
            try
            {
                ShaderProgramBinaryCache? existing = ShaderProgramBinaryCache.TryRead(path, driver,
                    out ShaderProgramBinaryCache? loaded) ? loaded : null;
                if (existing?.HasSameEntry(binary) == true)
                    return true;

                ShaderProgramBinaryCache updated = existing is null
                    ? new ShaderProgramBinaryCache(driver, [binary])
                    : existing.WithEntry(binary);
                if (!updated.TryWriteAtomic(path))
                {
                    Console.WriteLine($"Could not write local shader binary cache '{path}'; GLSL compilation remains available.");
                    return false;
                }
                Console.WriteLine($"Saved shader program '{binary.Key}' to the local binary cache '{path}'.");
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException or
                                               ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"Could not update local shader binary cache '{path}': {exception.Message}");
                return false;
            }
        }
    }

    public static void InvalidateBuiltInComputeProgram(GL gl, uint program)
    {
        lock (CacheLock)
        {
            LoadedComputePrograms.Remove(program);
            PreparedComputePrograms.Remove(program);
            string? key = SharedPrograms.FirstOrDefault(entry => entry.Value.Program == program &&
                BuiltInShaderCatalog.IsComputeProgram(entry.Key)).Key;
            if (key is not null)
                SharedPrograms.Remove(key);
        }
        if (program != 0)
            gl.DeleteProgram(program);
    }

    public static bool TryGetPreparedComputeBinary(uint program, out ShaderProgramBinary? binary)
    {
        lock (CacheLock)
            return PreparedComputePrograms.TryGetValue(program, out binary);
    }

    public static bool TryGetLoadedComputeBinary(uint program, out ShaderProgramBinary? binary)
    {
        lock (CacheLock)
            return LoadedComputePrograms.TryGetValue(program, out binary);
    }

    public static void MarkComputeProgramPrepared(uint program, ShaderProgramBinary? binary)
    {
        lock (CacheLock)
        {
            LoadedComputePrograms.Remove(program);
            PreparedComputePrograms[program] = binary;
        }
    }

    private static void RememberLoadedComputeProgram(string key, uint program, ShaderProgramBinary binary)
    {
        if (!BuiltInShaderCatalog.IsComputeProgram(key))
            return;
        lock (CacheLock)
            LoadedComputePrograms[program] = binary;
    }

    public static void WarmUpComputeProgram(GL gl, uint program)
    {
        ArgumentNullException.ThrowIfNull(gl);
        if (program == 0)
            throw new ArgumentOutOfRangeException(nameof(program));

        for (int i = 0; i < 32; i++)
        {
            GLEnum staleError = gl.GetError();
            if (staleError == GLEnum.NoError)
                break;
            if (i == 0)
                Console.WriteLine($"Clearing a pre-existing OpenGL error before NuxT shader warmup: {staleError}.");
        }

        int previousProgram = gl.GetInteger(GLEnum.CurrentProgram);
        int previousActiveTexture = gl.GetInteger(GLEnum.ActiveTexture);
        var previousTextures = new int[16];
        uint floatTexture = 0;
        uint integerTexture = 0;
        uint accumulationTexture = 0;
        uint outputTexture = 0;
        try
        {
            for (int unit = 0; unit < previousTextures.Length; unit++)
            {
                gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + unit));
                previousTextures[unit] = gl.GetInteger(GLEnum.TextureBinding2D);
            }

            floatTexture = CreateWarmupTexture(gl, InternalFormat.Rgba32f, GLEnum.Rgba, GLEnum.Float);
            integerTexture = CreateWarmupTexture(gl, InternalFormat.Rgba32i, GLEnum.RgbaInteger, GLEnum.Int);
            accumulationTexture = CreateWarmupTexture(gl, InternalFormat.Rgba32f, GLEnum.Rgba, GLEnum.Float);
            outputTexture = CreateWarmupTexture(gl, InternalFormat.Rgba8, GLEnum.Rgba, GLEnum.UnsignedByte);

            string[] samplerNames =
            [
                "uNodeBounds", "uNodeData", "uTriangleIndices", "uGeometry", "uTriangleMaterials",
                "uMaterials", "uMaterialTextureRefs", "uPointLights", "uDirectionalLights", "uTexturePixels",
                "uTlasBounds", "uTlasData", "uTlasInstanceIndices", "uInstanceTransforms", "uInstanceInfo",
                "uShaderGraphData"
            ];
            int[] integerSamplerUnits = [1, 2, 4, 6, 11, 12, 14];
            gl.UseProgram(program);
            for (int unit = 0; unit < samplerNames.Length; unit++)
            {
                gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + unit));
                gl.BindTexture(GLEnum.Texture2D,
                    Array.IndexOf(integerSamplerUnits, unit) >= 0 ? integerTexture : floatTexture);
                gl.Uniform1(gl.GetUniformLocation(program, samplerNames[unit]), unit);
            }

            gl.BindImageTexture(0, accumulationTexture, 0, false, 0, GLEnum.ReadWrite, InternalFormat.Rgba32f);
            gl.BindImageTexture(1, outputTexture, 0, false, 0, GLEnum.WriteOnly, InternalFormat.Rgba8);
            SetInt("uWidth", 1);
            SetInt("uHeight", 1);
            SetInt2("uTileOrigin", 0, 0);
            SetInt("uSampleIndex", 0);
            SetInt("uSeed", 1);
            SetInt("uMaxBounces", 0);
            SetInt("uTransparentBackground", 1);
            SetInt("uNodeCount", 0);
            SetInt("uTriangleCount", 0);
            SetInt("uTlasNodeCount", 0);
            SetInt("uInstanceCount", 0);
            SetInt("uPointLightCount", 0);
            SetInt("uDirectionalLightCount", 0);
            foreach (string uniform in new[]
                     {
                         "uNodeBoundsWidth", "uNodeDataWidth", "uTriangleIndicesWidth", "uGeometryWidth",
                         "uTriangleMaterialsWidth", "uMaterialsWidth", "uMaterialTextureRefsWidth",
                         "uPointLightsWidth", "uDirectionalLightsWidth", "uTexturePixelsWidth", "uTlasBoundsWidth",
                         "uTlasDataWidth", "uTlasInstanceIndicesWidth", "uInstanceTransformsWidth", "uInstanceInfoWidth"
                     })
                SetInt(uniform, 1);
            gl.Uniform1(gl.GetUniformLocation(program, "uExposure"), 1f);
            gl.Uniform1(gl.GetUniformLocation(program, "uFov"), 1f);
            gl.Uniform3(gl.GetUniformLocation(program, "uCameraPosition"), 0f, 0f, 1f);
            gl.Uniform3(gl.GetUniformLocation(program, "uCameraForward"), 0f, 0f, -1f);
            gl.Uniform3(gl.GetUniformLocation(program, "uCameraRight"), 1f, 0f, 0f);
            gl.Uniform3(gl.GetUniformLocation(program, "uCameraUp"), 0f, 1f, 0f);
            gl.Uniform3(gl.GetUniformLocation(program, "uEnvironment"), 0f, 0f, 0f);
            gl.Uniform3(gl.GetUniformLocation(program, "uAmbient"), 0f, 0f, 0f);
            SetInt("uHasVolumes", 0);
            gl.Uniform1(gl.GetUniformLocation(program, "uVolumeStepSize"), 0.25f);
            SetInt("uVolumeMaxSteps", 1);
            SetInt("uVolumeLightSamples", 1);
            SetInt("uVolumeShadows", 0);

            gl.DispatchCompute(1, 1, 1);
            gl.MemoryBarrier((uint)(GLEnum.ShaderImageAccessBarrierBit | GLEnum.TextureFetchBarrierBit));
            gl.Finish();
            GLEnum error = gl.GetError();
            if (error != GLEnum.NoError)
                throw new InvalidOperationException($"NuxT compute shader warmup dispatch failed: {error}.");
        }
        finally
        {
            gl.BindImageTexture(0, 0, 0, false, 0, GLEnum.ReadOnly, InternalFormat.Rgba32f);
            gl.BindImageTexture(1, 0, 0, false, 0, GLEnum.ReadOnly, InternalFormat.Rgba8);
            for (int unit = 0; unit < previousTextures.Length; unit++)
            {
                gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + unit));
                gl.BindTexture(GLEnum.Texture2D, (uint)previousTextures[unit]);
            }
            gl.ActiveTexture((GLEnum)previousActiveTexture);
            gl.UseProgram((uint)previousProgram);
            if (floatTexture != 0)
                gl.DeleteTexture(floatTexture);
            if (integerTexture != 0)
                gl.DeleteTexture(integerTexture);
            if (accumulationTexture != 0)
                gl.DeleteTexture(accumulationTexture);
            if (outputTexture != 0)
                gl.DeleteTexture(outputTexture);
        }

        void SetInt(string name, int value) => gl.Uniform1(gl.GetUniformLocation(program, name), value);
        void SetInt2(string name, int x, int y) => gl.Uniform2(gl.GetUniformLocation(program, name), x, y);
    }

    private static unsafe uint CreateWarmupTexture(GL gl, InternalFormat internalFormat, GLEnum format, GLEnum type)
    {
        uint texture = gl.GenTexture();
        gl.BindTexture(GLEnum.Texture2D, texture);
        gl.TexImage2D(GLEnum.Texture2D, 0, internalFormat, 1, 1, 0, format, type, null);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
        return texture;
    }

    public static unsafe uint CompileFromSource(GL gl, string key, IReadOnlyList<ShaderStageSource> sources,
        bool retrieveBinary, out ShaderProgramBinary? binary, bool makeBinaryRetrievable = false)
    {
        binary = null;
        uint program = gl.CreateProgram();
        var shaders = new List<uint>(sources.Count);
        try
        {
            if (program == 0)
                throw new InvalidOperationException($"Could not create OpenGL program '{key}'.");
            foreach (ShaderStageSource source in sources)
            {
                uint shader = gl.CreateShader(source.Stage);
                if (shader == 0)
                    throw new InvalidOperationException($"Could not create OpenGL shader '{source.Name}'.");
                shaders.Add(shader);
                gl.ShaderSource(shader, 1, [source.Source], null);
                gl.CompileShader(shader);
                gl.GetShader(shader, GLEnum.CompileStatus, out int compiled);
                if (compiled == 0)
                    throw new InvalidOperationException($"Compile error in '{source.Name}':\n{gl.GetShaderInfoLog(shader)}");
                gl.AttachShader(program, shader);
            }
            if (retrieveBinary || makeBinaryRetrievable)
                gl.ProgramParameter(program, GLEnum.ProgramBinaryRetrievableHint, 1);
            gl.LinkProgram(program);
            gl.GetProgram(program, GLEnum.LinkStatus, out int linked);
            if (linked == 0)
                throw new InvalidOperationException($"Link error in '{key}':\n{gl.GetProgramInfoLog(program)}");
            if (retrieveBinary && TryGetProgramBinary(gl, program, out uint format, out byte[]? bytes))
                binary = new ShaderProgramBinary(key, ShaderProgramBinaryCache.FingerprintSources(key, sources), format, bytes!);
            return program;
        }
        catch
        {
            if (program != 0)
                gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            foreach (uint shader in shaders)
                gl.DeleteShader(shader);
        }
    }

    public static unsafe bool TryLoadProgramBinary(GL gl, ShaderProgramBinary binary, string driver,
        string sourceFingerprint, out uint program)
    {
        program = 0;
        if (!SupportsProgramBinaries(gl) || !string.Equals(GetDriverFingerprint(gl), driver, StringComparison.Ordinal) ||
            !string.Equals(binary.SourceFingerprint, sourceFingerprint, StringComparison.Ordinal) ||
            binary.Bytes.Length == 0 || binary.Bytes.Length > int.MaxValue)
            return false;
        uint candidate = gl.CreateProgram();
        if (candidate == 0)
            return false;
        try
        {
            ClearPendingGlErrors(gl, binary.Key);
            fixed (byte* bytes = binary.Bytes)
                gl.ProgramBinary(candidate, (GLEnum)binary.Format, bytes, (uint)binary.Bytes.Length);
            GLEnum binaryError = DrainGlErrors(gl);
            if (binaryError != GLEnum.NoError)
            {
                Console.WriteLine($"Program binary for '{binary.Key}' raised {binaryError}; falling back to GLSL.");
                gl.DeleteProgram(candidate);
                return false;
            }
            gl.GetProgram(candidate, GLEnum.LinkStatus, out int linked);
            GLEnum statusError = DrainGlErrors(gl);
            if (linked == 0 || statusError != GLEnum.NoError)
            {
                Console.WriteLine($"Program binary for '{binary.Key}' did not link (status {linked}, error {statusError}); falling back to GLSL.");
                gl.DeleteProgram(candidate);
                return false;
            }
            program = candidate;
            return true;
        }
        catch
        {
            gl.DeleteProgram(candidate);
            return false;
        }
    }

    private static string DescribeEntryMismatch(ShaderProgramBinaryCache cache, string key, string fingerprint,
        string origin)
    {
        ShaderProgramBinary? entry = cache.Entries.FirstOrDefault(value => value.Key == key);
        if (entry is null)
            return $"{origin} cache has no entry for this program";
        if (!string.Equals(entry.SourceFingerprint, fingerprint, StringComparison.Ordinal))
            return $"{origin} cache source fingerprint is stale";
        return $"{origin} cache entry is not compatible with this driver";
    }

    private static void ClearPendingGlErrors(GL gl, string key)
    {
        GLEnum firstError = DrainGlErrors(gl);
        if (firstError != GLEnum.NoError)
            Console.WriteLine($"Clearing pre-existing OpenGL error {firstError} before loading program binary '{key}'.");
    }

    private static GLEnum DrainGlErrors(GL gl)
    {
        GLEnum firstError = GLEnum.NoError;
        for (int i = 0; i < 32; i++)
        {
            GLEnum error = gl.GetError();
            if (error == GLEnum.NoError)
                break;
            if (firstError == GLEnum.NoError)
                firstError = error;
        }
        return firstError;
    }

    public static unsafe bool TryGetProgramBinary(GL gl, uint program, out uint format, out byte[]? bytes)
    {
        format = 0;
        bytes = null;
        gl.GetProgram(program, GLEnum.ProgramBinaryLength, out int length);
        if (length <= 0 || length > 128 * 1024 * 1024)
            return false;
        byte[] result = new byte[length];
        fixed (byte* destination = result)
        {
            gl.GetProgramBinary(program, (uint)result.Length, out uint written, out GLEnum binaryFormat, destination);
            if (written == 0 || written > result.Length)
                return false;
            format = (uint)binaryFormat;
            if (written != result.Length)
                Array.Resize(ref result, (int)written);
        }
        bytes = result;
        return true;
    }

    public static string GetLocalCachePath(string driverFingerprint)
    {
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string driverHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(driverFingerprint)));
        return Path.Combine(localData, "SimplyRemadeNuxi", "shader-cache", driverHash,
            ShaderProgramBinaryCache.PackagedFileName);
    }

    public static string GetLocalCachePath(string driverFingerprint, string key)
    {
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string driverHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(driverFingerprint)));
        string keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(localData, "SimplyRemadeNuxi", "shader-cache", driverHash, keyHash + ".bin");
    }

    private static ShaderProgramBinaryCache? LoadPackagedCache(string driver, string? overridePath = null)
    {
        string path = overridePath is null
            ? Path.Combine(AppContext.BaseDirectory, ShaderProgramBinaryCache.PackagedFileName)
            : Path.GetFullPath(overridePath);
        lock (CacheLock)
        {
            if (PackagedCaches.TryGetValue(path, out ShaderProgramBinaryCache? cached))
                return cached is not null && cached.DriverFingerprint == driver ? cached : null;
            ShaderProgramBinaryCache? cache = ShaderProgramBinaryCache.TryRead(path, driver, out ShaderProgramBinaryCache? loaded)
                ? loaded
                : null;
            PackagedCaches[path] = cache;
            if (cache is null)
                Console.WriteLine($"Packaged shader cache '{path}' is missing, malformed, or incompatible with the active OpenGL driver.");
            return cache;
        }
    }

    private static unsafe string GetString(GL gl, StringName name) =>
        SilkMarshal.PtrToString((IntPtr)gl.GetString(name)) ?? string.Empty;
}