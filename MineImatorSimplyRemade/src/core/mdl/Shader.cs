using System.Runtime.CompilerServices;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl.material.materials;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.mdl;

public class Shader : IDisposable
{
    private GL _gl;

    public uint ShaderProgram { get; private set; }

    /// <summary>
    /// Cached uniform locations to avoid repeated glGetUniformLocation calls.
    /// </summary>
    private readonly Dictionary<string, int> _uniformLocations = new();

    /// <summary>
    /// Hash-free front cache keyed by string identity. Uniform names are almost always literals, so the
    /// same instance is passed on every call and the string hashing of the value-keyed table is skipped.
    /// Only interned strings are admitted, which keeps dynamically built names out of this table.
    /// </summary>
    private readonly Dictionary<string, int> _literalLocations = new(StringReferenceComparer.Instance);

    private sealed class StringReferenceComparer : IEqualityComparer<string>
    {
        internal static readonly StringReferenceComparer Instance = new();
        public bool Equals(string? x, string? y) => ReferenceEquals(x, y);
        public int GetHashCode(string value) => RuntimeHelpers.GetHashCode(value);
    }

    public Shader(GL gl)
    {
        _gl = gl;
    }

    internal static string LoadShaderSource(string shaderName) => ShaderSourceLoader.Load(shaderName);

    /// <summary>
    /// Gets a built-in OpenGL program from the shared cache, or compiles it from the embedded source.
    /// </summary>
    public unsafe void CompileShader(string vertShader, string fragShader, bool excludeShaderGraphs = false)
    {
        ShaderProgram = ShaderProgramCompiler.CreateBuiltInRasterProgram(_gl,
            new BuiltInRasterShader(vertShader, fragShader, excludeShaderGraphs));
        _uniformLocations.Clear();
        _literalLocations.Clear();
    }

    /// <summary>
    /// Gets the uniform location from cache or queries the GL driver.
    /// </summary>
    public int GetUniformLocation(string name)
    {
        if (_literalLocations.TryGetValue(name, out int loc))
            return loc;
        return ResolveUniformLocation(name);
    }

    private int ResolveUniformLocation(string name)
    {
        if (!_uniformLocations.TryGetValue(name, out int loc))
        {
            loc = _gl.GetUniformLocation(ShaderProgram, name);
            _uniformLocations[name] = loc;
        }
        if (ReferenceEquals(string.IsInterned(name), name))
            _literalLocations[name] = loc;
        return loc;
    }

    public void SetColorAdjustments(MaterialColorAdjustments value)
    {
        _gl.Uniform3(GetUniformLocation("uMultiplyHsv"), value.MultiplyHsv.x, value.MultiplyHsv.y, value.MultiplyHsv.z);
        _gl.Uniform3(GetUniformLocation("uAddRgb"), value.AddRgb.x, value.AddRgb.y, value.AddRgb.z);
        _gl.Uniform3(GetUniformLocation("uAddHsv"), value.AddHsv.x, value.AddHsv.y, value.AddHsv.z);
        _gl.Uniform3(GetUniformLocation("uSubtractRgb"), value.SubtractRgb.x, value.SubtractRgb.y, value.SubtractRgb.z);
        _gl.Uniform3(GetUniformLocation("uSubtractHsv"), value.SubtractHsv.x, value.SubtractHsv.y, value.SubtractHsv.z);
    }

    public void Dispose()
    {
        // Built-in programs are shared and retained for the lifetime of the OpenGL context.
    }
}
