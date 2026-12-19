using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Veldrid;
using Veldrid.SPIRV;

namespace MineImatorSimplyRemade.core.graphics;

internal static class VeldridRasterShaderBaker
{
    private const string Recipe = "raster-spirv-v1; options=false; target=vulkan1.0";

    internal static string Fingerprint(string vertex, string fragment) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            vertex.ReplaceLineEndings("\n") + "\0" + fragment.ReplaceLineEndings("\n"))));

    internal static void Bake(string output, string cacheDirectory, Func<string, string> load)
    {
        output = Path.GetFullPath(output);
        cacheDirectory = Path.GetFullPath(cacheDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        Directory.CreateDirectory(cacheDirectory);

        var programs = new Dictionary<string, (byte[] Vertex, byte[] Fragment)>(StringComparer.Ordinal);
        int compiledModules = 0;
        int reusedModules = 0;
        foreach (var (name, vertex, fragment) in VeldridRasterShaderSources.Sources(load))
        {
            string key = Fingerprint(vertex, fragment);
            if (programs.ContainsKey(key))
                continue;
            byte[] vertexBytes = GetModule(vertex, "raster.vert", ShaderStages.Vertex, cacheDirectory,
                ref compiledModules, ref reusedModules);
            byte[] fragmentBytes = GetModule(fragment, "raster.frag", ShaderStages.Fragment, cacheDirectory,
                ref compiledModules, ref reusedModules);
            programs.Add(key, (vertexBytes, fragmentBytes));
        }

        bool unchanged = ArchiveMatches(output, programs);
        if (!unchanged)
            WriteArchive(output, programs);
        Console.WriteLine($"Raster shaders: reused {reusedModules} modules, compiled {compiledModules}; " +
                          (unchanged ? "archive unchanged." : "archive updated."));
    }

    private static byte[] GetModule(string source, string stageName, ShaderStages stage, string cacheDirectory,
        ref int compiledModules, ref int reusedModules)
    {
        string compilerVersion = typeof(SpirvCompilation).Assembly.GetName().Version?.ToString() ?? "unknown";
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Recipe}\0{compilerVersion}\0{stage}\0{source.ReplaceLineEndings("\n")}")));
        string binaryPath = Path.Combine(cacheDirectory, key + ".spv");
        string manifestPath = Path.Combine(cacheDirectory, key + ".sha256");
        if (TryReadCache(binaryPath, manifestPath, key, out byte[] cached))
        {
            reusedModules++;
            return cached;
        }

        byte[] binary = SpirvCompilation.CompileGlslToSpirv(source, stageName, stage,
            new GlslCompileOptions(false)).SpirvBytes;
        ValidateModule(binary, stageName);
        AtomicWrite(binaryPath, binary);
        AtomicWrite(manifestPath,
            Encoding.ASCII.GetBytes(key + "\n" + Convert.ToHexStringLower(SHA256.HashData(binary)) + "\n"));
        compiledModules++;
        return binary;
    }

    private static bool TryReadCache(string binaryPath, string manifestPath, string key, out byte[] binary)
    {
        binary = [];
        try
        {
            byte[] bytes = File.ReadAllBytes(binaryPath);
            string[] manifest = File.ReadAllLines(manifestPath, Encoding.ASCII);
            if (manifest.Length != 2 || manifest[0] != key ||
                manifest[1] != Convert.ToHexStringLower(SHA256.HashData(bytes)))
                return false;
            ValidateModule(bytes, Path.GetFileName(binaryPath));
            binary = bytes;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static void ValidateModule(byte[] binary, string name)
    {
        if (binary.Length < 20 || binary.Length % 4 != 0 ||
            binary[0] != 3 || binary[1] != 2 || binary[2] != 35 || binary[3] != 7)
            throw new InvalidDataException($"Invalid SPIR-V module in {name}.");
    }

    private static bool ArchiveMatches(string output, IReadOnlyDictionary<string, (byte[] Vertex, byte[] Fragment)> programs)
    {
        if (!File.Exists(output))
            return false;
        try
        {
            using var stream = File.OpenRead(output);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            if (archive.Entries.Count != programs.Count * 2)
                return false;
            foreach (var (key, modules) in programs)
            {
                if (!EntryMatches(archive, key + ".vert.spv", modules.Vertex) ||
                    !EntryMatches(archive, key + ".frag.spv", modules.Fragment))
                    return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static bool EntryMatches(ZipArchive archive, string name, byte[] expected)
    {
        ZipArchiveEntry? entry = archive.GetEntry(name);
        if (entry == null || entry.Length != expected.Length)
            return false;
        using Stream stream = entry.Open();
        using var content = new MemoryStream();
        stream.CopyTo(content);
        return content.GetBuffer().AsSpan(0, checked((int)content.Length)).SequenceEqual(expected);
    }

    private static void WriteArchive(string output, IReadOnlyDictionary<string, (byte[] Vertex, byte[] Fragment)> programs)
    {
        string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temporary))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var (key, modules) in programs)
                {
                    WriteEntry(archive, key + ".vert.spv", modules.Vertex);
                    WriteEntry(archive, key + ".frag.spv", modules.Fragment);
                }
            }
            File.Move(temporary, output, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void WriteEntry(ZipArchive archive, string name, byte[] binary)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using Stream stream = entry.Open();
        stream.Write(binary);
    }

    private static void AtomicWrite(string path, byte[] data)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}