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

    public static uint CreateBuiltInRasterProgram(GL gl, BuiltInRasterShader shader, bool useBinaryCache = true)
    {
        IReadOnlyList<ShaderStageSource> sources = BuiltInShaderCatalog.GetRasterSources(shader);
        string fingerprint = ShaderProgramBinaryCache.FingerprintSources(shader.Key, sources);
        lock (CacheLock)
        {
            if (SharedPrograms.TryGetValue(shader.Key, out (string Fingerprint, uint Program) cached) &&
                cached.Fingerprint == fingerprint)
                return cached.Program;
            uint program = CreateProgram(gl, shader.Key, sources, useBinaryCache);
            SharedPrograms[shader.Key] = (fingerprint, program);
            return program;
        }
    }

    public static uint CreateProgram(GL gl, string key, IReadOnlyList<ShaderStageSource> sources,
        bool useBinaryCache = true)
    {
        ArgumentNullException.ThrowIfNull(gl);
        string fingerprint = ShaderProgramBinaryCache.FingerprintSources(key, sources);
        bool supportsBinaries = useBinaryCache && SupportsProgramBinaries(gl);
        string driver = GetDriverFingerprint(gl);
        if (supportsBinaries)
        {
            ShaderProgramBinaryCache? packaged = LoadPackagedCache(driver);
            if (packaged is not null && packaged.TryGet(key, driver, fingerprint, out ShaderProgramBinary? packagedBinary) &&
                TryLoadProgramBinary(gl, packagedBinary!, driver, fingerprint, out uint packagedProgram))
                return packagedProgram;

            string localPath = GetLocalCachePath(driver, key);
            if (ShaderProgramBinaryCache.TryRead(localPath, driver, out ShaderProgramBinaryCache? local) &&
                local is not null && local.TryGet(key, driver, fingerprint, out ShaderProgramBinary? localBinary) &&
                TryLoadProgramBinary(gl, localBinary!, driver, fingerprint, out uint localProgram))
                return localProgram;
        }

        uint program = CompileFromSource(gl, key, sources, supportsBinaries, out ShaderProgramBinary? compiledBinary);
        if (useBinaryCache && compiledBinary is not null)
            new ShaderProgramBinaryCache(driver, [compiledBinary]).TryWriteAtomic(GetLocalCachePath(driver, key));
        return program;
    }

    public static unsafe uint CompileFromSource(GL gl, string key, IReadOnlyList<ShaderStageSource> sources,
        bool retrieveBinary, out ShaderProgramBinary? binary)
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
            if (retrieveBinary)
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
            fixed (byte* bytes = binary.Bytes)
                gl.ProgramBinary(candidate, (GLEnum)binary.Format, bytes, (uint)binary.Bytes.Length);
            if (gl.GetError() != GLEnum.NoError)
            {
                gl.DeleteProgram(candidate);
                return false;
            }
            gl.GetProgram(candidate, GLEnum.LinkStatus, out int linked);
            if (linked == 0 || gl.GetError() != GLEnum.NoError)
            {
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

    public static string GetLocalCachePath(string driverFingerprint, string key)
    {
        string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string driverHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(driverFingerprint)));
        string keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(localData, "SimplyRemadeNuxi", "shader-cache", driverHash, keyHash + ".bin");
    }

    private static ShaderProgramBinaryCache? LoadPackagedCache(string driver)
    {
        string path = Path.Combine(AppContext.BaseDirectory, ShaderProgramBinaryCache.PackagedFileName);
        lock (CacheLock)
        {
            if (PackagedCaches.TryGetValue(path, out ShaderProgramBinaryCache? cached))
                return cached is not null && cached.DriverFingerprint == driver ? cached : null;
            ShaderProgramBinaryCache? cache = ShaderProgramBinaryCache.TryRead(path, driver, out ShaderProgramBinaryCache? loaded)
                ? loaded
                : null;
            PackagedCaches[path] = cache;
            return cache;
        }
    }

    private static unsafe string GetString(GL gl, StringName name) =>
        SilkMarshal.PtrToString((IntPtr)gl.GetString(name)) ?? string.Empty;
}