using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MineImatorSimplyRemade.core.mdl.material;
using Veldrid;
using Veldrid.SPIRV;

namespace MineImatorSimplyRemade.core.graphics;

/// <summary>
/// Builds the graph-capable <c>simple.*</c> variants that draw custom shader graphs, screen-space optics and fog
/// volumes on a Veldrid device. A variant is specialized to a graph's instruction set and leaves out the fog march and
/// per-vertex displacement when the material has none. Compilation is pure CPU work, so it can run off the UI thread;
/// results are cached on disk per Vulkan variant, keyed by the adapted sources.
/// <para>The GLSL is compiled to SPIR-V without the optimizer, which would inline the interpreter into every call site.</para>
/// </summary>
internal static class VeldridMaterialShaders
{
    private const string PipelineVersion = "nx-material-2";
    private const uint CacheMagic = 0x4D56584E; // "NXVM"

    /// <summary>Which optional parts a variant compiles: the interpreter's instruction kinds, the fog march and displacement.</summary>
    internal readonly record struct Key(ulong Opcodes, bool Volume, bool Displacement)
    {
        public static Key For(ShaderGraphProgram? graph) => new(graph?.Opcodes ?? 0, graph?.Volume == true,
            graph != null && (graph.Flags & ShaderGraphProgram.DisplacementLinked) != 0);

        public override string ToString() =>
            $"graph opcodes {Opcodes:X}{(Volume ? ", fog volume" : "")}{(Displacement ? ", displacement" : "")}";
    }

    internal sealed record Compiled(VeldridGlslAdapter.Program Program, byte[] Vertex, byte[] Fragment, bool FromCache, double Milliseconds);

    /// <summary>Where compiled variants are kept; null disables the disk cache. Tests redirect it.</summary>
    internal static string? CacheDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimplyRemadeNuxi", "shader-cache", "veldrid");

    /// <summary>Adapts and compiles one variant for <paramref name="backend"/>. Thread-safe.</summary>
    internal static Compiled Compile(Key key, GraphicsBackend backend, bool flipClipY)
    {
        var timer = Stopwatch.StartNew();
        var defines = new List<string>();
        if (!key.Volume) defines.Add("NX_VELDRID_NO_FOG_VOLUME");
        if (!key.Displacement) defines.Add("NX_VELDRID_NO_GRAPH_DISPLACEMENT");
        var program = VeldridGlslAdapter.Adapt(ShaderSourceLoader.Load("simple.vert"), ShaderSourceLoader.Load("simple.frag"),
            flipClipY, remapClipZ: true, defines: defines,
            transform: source => VeldridSceneRenderer.SpecializeShaderGraph(source, key.Opcodes));
        if (backend != GraphicsBackend.Vulkan)
            throw new NotSupportedException($"Native material shaders are unavailable on {backend}.");
        string hash = Hash(backend, program);
        if (TryLoad(hash, backend, out byte[] vertex, out byte[] fragment))
            return new Compiled(program, vertex, fragment, true, timer.Elapsed.TotalMilliseconds);

        byte[] vertexSpirv = StripDebugInformation(SpirvCompilation.CompileGlslToSpirv(program.VertexSource, "simple.vert",
            ShaderStages.Vertex, new GlslCompileOptions(true)).SpirvBytes);
        byte[] fragmentSpirv = StripDebugInformation(SpirvCompilation.CompileGlslToSpirv(program.FragmentSource, "simple.frag",
            ShaderStages.Fragment, new GlslCompileOptions(true)).SpirvBytes);
        (vertex, fragment) = (vertexSpirv, fragmentSpirv);
        Save(hash, backend, vertex, fragment);
        return new Compiled(program, vertex, fragment, false, timer.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Removes names, source text and line information to reduce cache size; decorations, not names, carry resource bindings.
    /// </summary>
    internal static byte[] StripDebugInformation(byte[] spirv)
    {
        if (spirv.Length < 20 || spirv.Length % 4 != 0 || BitConverter.ToUInt32(spirv, 0) != 0x07230203)
            throw new InvalidDataException("Not a SPIR-V module.");
        var output = new MemoryStream(spirv.Length);
        output.Write(spirv, 0, 20);
        for (int offset = 20; offset < spirv.Length;)
        {
            uint word = BitConverter.ToUInt32(spirv, offset);
            int length = (int)(word >> 16) * 4, opcode = (int)(word & 0xFFFF);
            if (length == 0 || offset + length > spirv.Length) throw new InvalidDataException("Truncated SPIR-V instruction.");
            // OpSourceContinued, OpSource, OpSourceExtension, OpName, OpMemberName, OpString, OpLine, OpNoLine, OpModuleProcessed.
            if (opcode is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 317 or 330))
                output.Write(spirv, offset, length);
            offset += length;
        }
        return output.ToArray();
    }

    private static string Hash(GraphicsBackend backend, VeldridGlslAdapter.Program program)
    {
        string tools = typeof(SpirvCompilation).Assembly.GetName().Version?.ToString() ?? "unknown";
        byte[] input = Encoding.UTF8.GetBytes($"{PipelineVersion}\n{backend}\n{tools}\n{program.VertexSource}\n\0\n{program.FragmentSource}");
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }

    private static string? CachePath(string hash, GraphicsBackend backend) =>
        CacheDirectory is { } root ? Path.Combine(root, backend.ToString(), hash + ".bin") : null;

    private static bool TryLoad(string hash, GraphicsBackend backend, out byte[] vertex, out byte[] fragment)
    {
        vertex = fragment = [];
        if (CachePath(hash, backend) is not { } path || !File.Exists(path)) return false;
        try
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 16 || BitConverter.ToUInt32(data, 0) != CacheMagic || BitConverter.ToInt32(data, 4) != (int)backend)
                return false;
            int vertexLength = BitConverter.ToInt32(data, 8), fragmentLength = BitConverter.ToInt32(data, 12);
            if (vertexLength <= 0 || fragmentLength <= 0 || 16L + vertexLength + fragmentLength != data.Length) return false;
            vertex = data.AsSpan(16, vertexLength).ToArray();
            fragment = data.AsSpan(16 + vertexLength, fragmentLength).ToArray();
            return IsBytecode(vertex, backend) && IsBytecode(fragment, backend);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Veldrid] Could not read material shader cache '{path}': {ex.Message}");
            return false;
        }
    }

    private static bool IsBytecode(byte[] bytes, GraphicsBackend backend) => backend == GraphicsBackend.Vulkan &&
        bytes.Length >= 4 && BitConverter.ToUInt32(bytes, 0) == 0x07230203;

    private static void Save(string hash, GraphicsBackend backend, byte[] vertex, byte[] fragment)
    {
        if (CachePath(hash, backend) is not { } path) return;
        string temporary = path + "." + Environment.ProcessId + "." + Environment.CurrentManagedThreadId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = File.Create(temporary))
            {
                stream.Write(BitConverter.GetBytes(CacheMagic));
                stream.Write(BitConverter.GetBytes((int)backend));
                stream.Write(BitConverter.GetBytes(vertex.Length));
                stream.Write(BitConverter.GetBytes(fragment.Length));
                stream.Write(vertex);
                stream.Write(fragment);
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The cache only saves time; an unwritable directory costs a recompile next session.
            Console.Error.WriteLine($"[Veldrid] Could not write material shader cache '{path}': {ex.Message}");
            try { File.Delete(temporary); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
