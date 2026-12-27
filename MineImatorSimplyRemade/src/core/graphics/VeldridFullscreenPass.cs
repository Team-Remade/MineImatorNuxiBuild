using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.diagnostics;
using Veldrid;
using Sampler = Veldrid.Sampler;
using Shader = Veldrid.Shader;

namespace MineImatorSimplyRemade.core.graphics;

/// <summary>
/// Runs one of the project's fragment shaders over a whole render target on a Veldrid device.
/// The GLSL comes from the same embedded resource the OpenGL renderer compiles, converted by
/// <see cref="VeldridGlslAdapter"/>, so uniforms and samplers keep their original names:
/// <c>pass.Set("uSize", 4f)</c> and <c>pass.SetTexture("uScene", view, sampler)</c>.
/// Targets use OpenGL row order (see <see cref="VeldridGlslAdapter"/>), so shaders that read
/// <c>gl_FragCoord</c> or call <c>texelFetch</c> match the OpenGL output pixel for pixel.
/// Each <see cref="Draw"/> preserves its uniform snapshot until GPU completion. Call
/// <see cref="ReleaseFrame"/> once the submitted commands have finished.
/// Passes without vertex inputs draw one oversized triangle from <c>gl_VertexID</c>; passes constructed
/// with a <see cref="VertexLayoutDescription"/> draw from the vertex buffer given to <see cref="Draw"/>.
/// </summary>
public sealed class VeldridFullscreenPass : IDisposable
{
    private sealed class DynamicUniformChunk(DeviceBuffer buffer, uint uniformSize)
    {
        public DeviceBuffer Buffer { get; } = buffer;
        public BindableResource Range { get; } = new DeviceBufferRange(buffer, 0, uniformSize);
    }

    private sealed class ResourceSetSlot(BindableResource[] resources, ResourceSet set)
    {
        public BindableResource[] Resources { get; } = resources;
        public ResourceSet? Set { get; set; } = set;
        public bool Used { get; set; }
    }

    private sealed class ResourceArrayComparer : IEqualityComparer<BindableResource[]>
    {
        public bool Equals(BindableResource[]? x, BindableResource[]? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x == null || y == null || x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++)
                if (!ReferenceEquals(x[i], y[i])) return false;
            return true;
        }

        public int GetHashCode(BindableResource[] resources)
        {
            int hash = 17;
            foreach (var resource in resources)
                hash = unchecked(hash * 31 + RuntimeHelpers.GetHashCode(resource));
            return hash;
        }
    }

    public enum BlendMode
    {
        /// <summary>The pass output replaces the target.</summary>
        Opaque,
        /// <summary>Straight alpha over the target: SrcAlpha/InvSrcAlpha colour, One/InvSrcAlpha alpha.</summary>
        Alpha,
        /// <summary>Premultiplied alpha over the target.</summary>
        Premultiplied,
        /// <summary>Additive colour accumulation without changing the target alpha.</summary>
        Additive,
        /// <summary>Source-alpha weighted additive colour, used by scene materials.</summary>
        AdditiveAlpha,
        /// <summary>Source-alpha weighted subtractive colour, used by scene materials.</summary>
        Subtract,
        /// <summary>Destination-colour multiply blend, used by scene materials.</summary>
        Multiply,
        /// <summary>Inverse-destination-colour screen blend, used by scene materials.</summary>
        Screen,
        AlphaPreserveDestinationAlpha,
        /// <summary>GL overlay blending uses SrcAlpha/InvSrcAlpha on all four channels.</summary>
        OverlayAlpha,
        /// <summary>Fog volume range pass: the maximum of each colour channel and the minimum of alpha.</summary>
        FogRange
    }

    private readonly GraphicsDevice _device;
    private readonly bool _remapClipZ;
    private readonly VertexLayoutDescription[] _vertexLayouts;
    private readonly VeldridGlslAdapter.Program _program;
    private readonly Shader[] _shaders;
    private readonly ResourceLayout _layout;
    private readonly byte[] _uniformData;
    private readonly bool _useDynamicUniformBuffer;
    private readonly uint _dynamicUniformStride;
    private readonly List<DynamicUniformChunk> _dynamicUniformChunks = new();
    private readonly uint[] _dynamicUniformOffsets = new uint[1];
    private readonly Dictionary<string, VeldridGlslAdapter.UniformMember> _uniforms = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VeldridGlslAdapter.SamplerMember> _samplerMembers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DeviceBuffer?> _uniformBlockBuffers = new(StringComparer.Ordinal);
    private readonly TextureView?[] _textures;
    private readonly Sampler?[] _samplers;
    private readonly BindableResource[] _resourceScratch;
    private readonly Dictionary<(OutputDescription Output, BlendMode Blend, bool DepthTest, bool DepthWrite,
        FaceCullMode Cull, PolygonFillMode Fill, bool WriteAuxiliaryAttachments, ColorWriteMask Mask, PrimitiveTopology Topology), Pipeline> _pipelines = new();
    private readonly List<DeviceBuffer> _uniformBuffers = new();
    private readonly List<byte[]?> _uniformSnapshots = new();
    private readonly List<ResourceSetSlot> _resourceSetSlots = new();
    private readonly Dictionary<BindableResource[], ResourceSetSlot> _cachedResourceSets = new(new ResourceArrayComparer());
    private readonly List<ResourceSetSlot> _cachedResourceSetSlots = new();
    private int _uniformBuffersUsed;
    private int _resourceSetsUsed;
    private int _dynamicUniformSlotsUsed;
    private byte[]? _lastDynamicUniformSnapshot;
    private DynamicUniformChunk? _lastDynamicUniformChunk;
    private uint _lastDynamicUniformOffset;
    private bool _hasLastDynamicUniformSnapshot;
    private bool _disposed;

    public string Name { get; }

    /// <summary>Disable to use the original per-draw upload and ordinal resource-set reuse for A/B checks.</summary>
    internal static bool DefaultReuseResources { get; set; } = true;
    internal bool ReuseResources { get; set; } = DefaultReuseResources;

    /// <summary>Whether render targets must be stored bottom row first for this device (always true today).</summary>
    public static bool FlipClipY(GraphicsDevice device) => device.IsClipSpaceYInverted != device.IsUvOriginTopLeft;

    public VeldridFullscreenPass(GraphicsDevice device, string fragmentShader, string vertexShader = "edge.vert",
        VertexLayoutDescription? vertexLayout = null, bool disableShaderGraphs = false, bool remapClipZ = false,
        IEnumerable<string>? defines = null, Func<string, string>? transform = null,
        VertexLayoutDescription[]? additionalVertexLayouts = null)
        : this(device, fragmentShader, VeldridGlslAdapter.Adapt(
                MineImatorSimplyRemade.core.mdl.Shader.LoadShaderSource(vertexShader),
                MineImatorSimplyRemade.core.mdl.Shader.LoadShaderSource(fragmentShader),
                FlipClipY(device ?? throw new ArgumentNullException(nameof(device))), remapClipZ, disableShaderGraphs, defines, transform),
            null, null, vertexLayout, remapClipZ, additionalVertexLayouts)
    {
    }

    /// <summary>
    /// Wraps an adapted program. With SPIR-V bytecode the stages are created from it; otherwise the embedded binaries
    /// are loaded using the adapted source fingerprint.
    /// </summary>
    internal VeldridFullscreenPass(GraphicsDevice device, string name, VeldridGlslAdapter.Program program,
        byte[]? vertexBytecode, byte[]? fragmentBytecode, VertexLayoutDescription? vertexLayout, bool remapClipZ,
        VertexLayoutDescription[]? additionalVertexLayouts = null)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _vertexLayouts = (vertexLayout.HasValue ? new[] { vertexLayout.Value } : [])
            .Concat(additionalVertexLayouts ?? []).ToArray();
        _remapClipZ = remapClipZ;
        Name = name;
        _program = program;
        _useDynamicUniformBuffer = ReuseResources && device.BackendType == GraphicsBackend.Vulkan &&
            program.HasUniforms;
        if (vertexBytecode == null || fragmentBytecode == null)
            (vertexBytecode, fragmentBytecode) = VeldridRasterBinaries.Load(program.VertexSource, program.FragmentSource);
        _shaders = CreateShaders(device, vertexBytecode, fragmentBytecode);
        try
        {
            _layout = device.ResourceFactory.CreateResourceLayout(
                _program.CreateLayoutDescription(_useDynamicUniformBuffer));
        }
        catch
        {
            foreach (var shader in _shaders) shader.Dispose();
            throw;
        }
        _uniformData = new byte[Math.Max(16, _program.UniformSize)];
        if (_useDynamicUniformBuffer)
        {
            uint alignment = Math.Max(1u, device.UniformBufferMinOffsetAlignment);
            uint size = checked((uint)_uniformData.Length);
            _dynamicUniformStride = checked((size + alignment - 1) / alignment * alignment);
        }
        foreach (var member in _program.Uniforms) _uniforms[member.Name] = member;
        ApplyDefaults();
        foreach (var block in _program.UniformBlocks)
            if (!_uniformBlockBuffers.ContainsKey(block.Name)) _uniformBlockBuffers.Add(block.Name, null);
        _textures = new TextureView?[_program.Samplers.Sum(sampler => sampler.ArrayLength)];
        _samplers = new Sampler?[_program.Samplers.Count];
        _resourceScratch = new BindableResource[
            (_program.HasUniforms ? 1 : 0) +
            _program.UniformBlocks.Count +
            _textures.Length +
            _samplers.Length];
        for (int i = 0; i < _program.Samplers.Count; i++) _samplerMembers[_program.Samplers[i].Name] = _program.Samplers[i];
    }

    internal static Shader[] CreateShaders(GraphicsDevice device, byte[] vertexBytecode, byte[] fragmentBytecode)
    {
        var vertex = device.ResourceFactory.CreateShader(new ShaderDescription(ShaderStages.Vertex, vertexBytecode, "main"));
        try
        {
            return [vertex, device.ResourceFactory.CreateShader(new ShaderDescription(ShaderStages.Fragment, fragmentBytecode, "main"))];
        }
        catch
        {
            vertex.Dispose();
            throw;
        }
    }

    internal static string Numbered(string source)
    {
        var lines = source.Split('\n');
        var text = new StringBuilder();
        for (int i = 0; i < lines.Length; i++) text.Append($"{i + 1,4}: {lines[i]}\n");
        return text.ToString();
    }

    public bool HasUniform(string name) => _uniforms.ContainsKey(name);

    public bool HasTexture(string name) => _samplerMembers.ContainsKey(name);

    /// <summary>
    /// Resets every uniform to its GLSL initializer (zero when it has none), so a reused pass never
    /// leaks values from an earlier draw and unset uniforms behave as they do in OpenGL.
    /// </summary>
    public void ClearUniforms()
    {
        Array.Clear(_uniformData);
        ApplyDefaults();
    }

    private void ApplyDefaults()
    {
        foreach (var member in _program.Uniforms)
        {
            if (member.Default is not { } values) continue;
            for (int component = 0; component < values.Length; component++)
            {
                if (member.IsInteger || member.IsUnsigned || member.IsBool)
                    WriteInt(member, 0, component, (int)values[component]);
                else
                    WriteFloat(member, 0, component, (float)values[component]);
            }
        }
    }

    private VeldridGlslAdapter.UniformMember Require(string name)
    {
        if (!_uniforms.TryGetValue(name, out var member))
            throw new ArgumentException($"Shader '{Name}' declares no uniform '{name}'.", nameof(name));
        return member;
    }

    private VeldridGlslAdapter.UniformMember Require(string name, string type)
    {
        var member = Require(name);
        if (member.GlslType != type)
            throw new ArgumentException($"Uniform '{name}' of shader '{Name}' is {member.GlslType}, not {type}.", nameof(name));
        return member;
    }

    private VeldridGlslAdapter.UniformMember Require(string name, string type1, string type2, string type3)
    {
        var member = Require(name);
        if (member.GlslType != type1 && member.GlslType != type2 && member.GlslType != type3)
            throw new ArgumentException($"Uniform '{name}' of shader '{Name}' is {member.GlslType}, not one of {type1}/{type2}/{type3}.", nameof(name));
        return member;
    }

    private VeldridGlslAdapter.UniformMember RequireAny(string name, ReadOnlySpan<string> types)
    {
        var member = Require(name);
        if (types.Length == 0) return member;
        for (int i = 0; i < types.Length; i++)
            if (member.GlslType == types[i]) return member;
        if (types.Length == 1)
            throw new ArgumentException($"Uniform '{name}' of shader '{Name}' is {member.GlslType}, not {types[0]}.", nameof(name));
        throw new ArgumentException(
            $"Uniform '{name}' of shader '{Name}' is {member.GlslType}, not one of {string.Join("/", types.ToArray())}.", nameof(name));
    }

    private void WriteFloat(VeldridGlslAdapter.UniformMember member, int element, int component, float value)
        => Unsafe.WriteUnaligned(ref _uniformData[member.Offset + element * member.Stride + component * 4], value);

    private void WriteInt(VeldridGlslAdapter.UniformMember member, int element, int component, int value)
        => Unsafe.WriteUnaligned(ref _uniformData[member.Offset + element * member.Stride + component * 4], value);

    public void Set(string name, float value)
        => WriteFloat(Require(name, "float"), 0, 0, value);

    public void Set(string name, int value)
    {
        var member = Require(name, "int", "uint", "bool");
        WriteInt(member, 0, 0, member.IsBool ? (value != 0 ? 1 : 0) : value);
    }

    public void Set(string name, bool value)
        => WriteInt(Require(name, "bool", "int", "uint"), 0, 0, value ? 1 : 0);

    public void Set(string name, Vector2 value) => SetFloats(name, [value.X, value.Y], "vec2");
    public void Set(string name, Vector3 value) => SetFloats(name, [value.X, value.Y, value.Z], "vec3");
    public void Set(string name, Vector4 value) => SetFloats(name, [value.X, value.Y, value.Z, value.W], "vec4");
    public void Set(string name, vec2 value) => SetFloats(name, [value.x, value.y], "vec2");
    public void Set(string name, vec3 value) => SetFloats(name, [value.x, value.y, value.z], "vec3");
    public void Set(string name, vec4 value) => SetFloats(name, [value.x, value.y, value.z, value.w], "vec4");
    public void Set(string name, mat4 value)
    {
        Span<float> values = stackalloc float[16]
        {
            value.m00, value.m01, value.m02, value.m03,
            value.m10, value.m11, value.m12, value.m13,
            value.m20, value.m21, value.m22, value.m23,
            value.m30, value.m31, value.m32, value.m33
        };
        SetFloats(name, values, "mat4");
    }

    public void Set(string name, ivec2 value)
    {
        var member = Require(name, "ivec2");
        WriteInt(member, 0, 0, value.x);
        WriteInt(member, 0, 1, value.y);
    }

    /// <summary>
    /// Writes a float, vecN or matrix uniform from flat components. Arrays take every element in order;
    /// each element's components are contiguous in <paramref name="values"/>.
    /// </summary>
    public void SetFloats(string name, ReadOnlySpan<float> values, string expectedType)
        => SetFloatsCore(Require(name, expectedType), values);

    public void SetFloats(string name, ReadOnlySpan<float> values, params string[] expectedTypes)
        => SetFloatsCore(RequireAny(name, expectedTypes), values);

    private void SetFloatsCore(VeldridGlslAdapter.UniformMember member, ReadOnlySpan<float> values)
    {
        if (member.IsInteger || member.IsUnsigned || member.IsBool)
            throw new ArgumentException($"Uniform '{member.Name}' of shader '{Name}' holds integers.", nameof(values));
        int components = member.Components;
        int elements = Math.Max(1, member.ArrayLength);
        if (values.Length != components * elements)
            throw new ArgumentException(
                $"Uniform '{member.Name}' of shader '{Name}' needs {components * elements} floats, got {values.Length}.", nameof(values));
        for (int element = 0; element < elements; element++)
            for (int component = 0; component < components; component++)
                WriteMatrixAwareFloat(member, element, component, values[element * components + component]);
    }

    private void WriteMatrixAwareFloat(VeldridGlslAdapter.UniformMember member, int element, int component, float value)
    {
        // std140 matrices are columns padded to vec4, so a 3x3 matrix skips one float per column.
        if (member.GlslType is "mat3" or "mat2")
        {
            int rows = member.GlslType == "mat3" ? 3 : 2;
            int column = component / rows, row = component % rows;
            Unsafe.WriteUnaligned(ref _uniformData[member.Offset + element * member.Stride + column * 16 + row * 4], value);
            return;
        }
        WriteFloat(member, element, component, value);
    }

    /// <summary>Writes an int, uint or ivecN uniform (or array) from flat components.</summary>
    public void SetInts(string name, ReadOnlySpan<int> values)
    {
        var member = Require(name);
        if (!member.IsInteger && !member.IsUnsigned)
            throw new ArgumentException($"Uniform '{name}' of shader '{Name}' holds floats.", nameof(name));
        int components = member.Components;
        int elements = Math.Max(1, member.ArrayLength);
        if (values.Length != components * elements)
            throw new ArgumentException(
                $"Uniform '{name}' of shader '{Name}' needs {components * elements} ints, got {values.Length}.", nameof(values));
        for (int element = 0; element < elements; element++)
            for (int component = 0; component < components; component++)
                WriteInt(member, element, component, values[element * components + component]);
    }

    public void SetTexture(string name, TextureView view, Sampler sampler)
    {
        if (!_samplerMembers.TryGetValue(name, out var member))
            throw new ArgumentException($"Shader '{Name}' declares no sampler '{name}'.", nameof(name));
        if (member.ArrayLength != 1)
            throw new ArgumentException($"Sampler '{name}' of shader '{Name}' is an array; specify an element index.", nameof(name));
        SetTexture(name, 0, view, sampler);
    }

    public void SetTexture(string name, int element, TextureView view, Sampler sampler)
    {
        if (!_samplerMembers.TryGetValue(name, out var member))
            throw new ArgumentException($"Shader '{Name}' declares no sampler '{name}'.", nameof(name));
        if ((uint)element >= (uint)member.ArrayLength)
            throw new ArgumentOutOfRangeException(nameof(element), $"Sampler '{name}' has {member.ArrayLength} element(s).");
        if (member.ArrayLength > 1 && _samplers[member.SamplerSlot] is { } existing && !ReferenceEquals(existing, sampler))
            throw new ArgumentException($"Sampler array '{name}' shares one sampler across all elements.", nameof(sampler));
        _textures[member.TextureSlot + element] = view ?? throw new ArgumentNullException(nameof(view));
        _samplers[member.SamplerSlot] = sampler ?? throw new ArgumentNullException(nameof(sampler));
    }

    public void SetUniformBlock(string name, DeviceBuffer buffer)
    {
        if (!_uniformBlockBuffers.ContainsKey(name))
            throw new ArgumentException($"Shader '{Name}' declares no uniform block '{name}'.", nameof(name));
        _uniformBlockBuffers[name] = buffer ?? throw new ArgumentNullException(nameof(buffer));
    }

    /// <summary>
    /// Records one fullscreen triangle into <paramref name="target"/>, or <paramref name="vertexCount"/> vertices
    /// from <paramref name="vertexBuffer"/> when the pass was built with a vertex layout.
    /// </summary>
    public void Draw(CommandList commands, Framebuffer target, BlendMode blend = BlendMode.Opaque,
        DeviceBuffer? vertexBuffer = null, uint vertexCount = 3, bool depthTest = false, bool depthWrite = false,
        FaceCullMode cull = FaceCullMode.None, PolygonFillMode fill = PolygonFillMode.Solid,
        bool writeAuxiliaryAttachments = true, bool issueDraw = true, ColorWriteMask colorMask = ColorWriteMask.All,
        Viewport? region = null, PrimitiveTopology topology = PrimitiveTopology.TriangleList, uint vertexStart = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((_vertexLayouts.Length > 0) != (vertexBuffer != null))
            throw new InvalidOperationException($"Shader '{Name}' {(_vertexLayouts.Length > 0 ? "needs" : "takes no")} a vertex buffer.");
        int resourceCount = 0;
        uint dynamicUniformOffset = 0;
        if (_program.HasUniforms)
        {
            using (FrameProfiler.Shared.Measure(ProfileStage.VeldridUniformUpload))
            {
                _resourceScratch[resourceCount++] = GetUniformBinding(commands, out dynamicUniformOffset);
            }
        }
        foreach (var block in _program.UniformBlocks)
        {
            if (_uniformBlockBuffers[block.Name] == null)
                throw new InvalidOperationException($"Shader '{Name}' uniform block '{block.Name}' has no buffer bound.");
            _resourceScratch[resourceCount++] = _uniformBlockBuffers[block.Name]!;
        }
        foreach (var sampler in _program.Samplers)
        {
            for (int element = 0; element < sampler.ArrayLength; element++)
            {
                var texture = _textures[sampler.TextureSlot + element];
                if (texture == null)
                    throw new InvalidOperationException($"Shader '{Name}' sampler '{sampler.Name}' element {element} has no texture bound.");
                _resourceScratch[resourceCount++] = texture;
            }
            var boundSampler = _samplers[sampler.SamplerSlot];
            if (boundSampler == null)
                throw new InvalidOperationException($"Shader '{Name}' sampler '{sampler.Name}' has no sampler bound.");
            _resourceScratch[resourceCount++] = boundSampler;
        }
        if (resourceCount != _resourceScratch.Length)
            throw new InvalidOperationException($"Shader '{Name}' resource layout expected {_resourceScratch.Length} bindings, got {resourceCount}.");
        ResourceSet set;
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridResourceSet))
            set = GetResourceSet(resourceCount);
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridStateBind))
        {
            commands.SetFramebuffer(target);
            var viewport = region ?? new Viewport(0, 0, target.Width, target.Height, 0, 1);
            commands.SetViewport(0, viewport);
            commands.SetScissorRect(0, (uint)viewport.X, (uint)viewport.Y, (uint)viewport.Width, (uint)viewport.Height);
            commands.SetPipeline(GetPipeline(target.OutputDescription, blend, depthTest, depthWrite, cull, fill,
                writeAuxiliaryAttachments, colorMask, topology));
            if (vertexBuffer != null) commands.SetVertexBuffer(0, vertexBuffer);
            if (_useDynamicUniformBuffer)
            {
                _dynamicUniformOffsets[0] = dynamicUniformOffset;
                commands.SetGraphicsResourceSet(0, set, _dynamicUniformOffsets);
            }
            else
            {
                commands.SetGraphicsResourceSet(0, set);
            }
        }
        if (issueDraw) commands.Draw(vertexCount, 1, vertexStart, 0);
    }

    private BindableResource GetUniformBinding(CommandList commands, out uint dynamicOffset)
    {
        dynamicOffset = 0;
        if (_useDynamicUniformBuffer)
            return GetDynamicUniformBinding(out dynamicOffset);

        // Only the last snapshot may be shared; earlier buffers can still be read by recorded draws.
        if (ReuseResources && _uniformBuffersUsed > 0 &&
            _uniformSnapshots[_uniformBuffersUsed - 1] is { } previous &&
            _uniformData.AsSpan().SequenceEqual(previous))
            return _uniformBuffers[_uniformBuffersUsed - 1];

        if (_uniformBuffersUsed == _uniformBuffers.Count)
        {
            _uniformBuffers.Add(_device.ResourceFactory.CreateBuffer(
                new BufferDescription((uint)_uniformData.Length, BufferUsage.UniformBuffer |
                    (_device.BackendType == GraphicsBackend.Vulkan && ReuseResources ? BufferUsage.Dynamic : 0))));
            _uniformSnapshots.Add(null);
        }
        int index = _uniformBuffersUsed++;
        var buffer = _uniformBuffers[index];
        var snapshot = _uniformSnapshots[index];
        if (!ReuseResources || snapshot == null || !_uniformData.AsSpan().SequenceEqual(snapshot))
        {
            // Vulkan command-list updates end the active render pass. These snapshots are unique
            // within a submission and ReleaseFrame runs after its fence, so host writes are safe.
            if (_device.BackendType == GraphicsBackend.Vulkan && ReuseResources &&
                (buffer.Usage & BufferUsage.Dynamic) != 0)
                _device.UpdateBuffer(buffer, 0, _uniformData);
            else
                commands.UpdateBuffer(buffer, 0, _uniformData);
            if (ReuseResources)
            {
                snapshot ??= new byte[_uniformData.Length];
                _uniformData.CopyTo(snapshot, 0);
                _uniformSnapshots[index] = snapshot;
            }
            else
                _uniformSnapshots[index] = null;
        }
        return buffer;
    }

    private BindableResource GetDynamicUniformBinding(out uint dynamicOffset)
    {
        if (ReuseResources && _hasLastDynamicUniformSnapshot &&
            _uniformData.AsSpan().SequenceEqual(_lastDynamicUniformSnapshot))
        {
            dynamicOffset = _lastDynamicUniformOffset;
            return _lastDynamicUniformChunk!.Range;
        }

        const int slotsPerChunk = 256;
        int slot = _dynamicUniformSlotsUsed++;
        int chunkIndex = slot / slotsPerChunk;
        int slotInChunk = slot % slotsPerChunk;
        while (_dynamicUniformChunks.Count <= chunkIndex)
        {
            uint bufferSize = checked(_dynamicUniformStride * slotsPerChunk);
            var buffer = _device.ResourceFactory.CreateBuffer(new BufferDescription(
                bufferSize, BufferUsage.UniformBuffer | BufferUsage.Dynamic));
            _dynamicUniformChunks.Add(new DynamicUniformChunk(buffer, (uint)_uniformData.Length));
        }

        var chunk = _dynamicUniformChunks[chunkIndex];
        dynamicOffset = checked((uint)slotInChunk * _dynamicUniformStride);
        _device.UpdateBuffer(chunk.Buffer, dynamicOffset, _uniformData);
        if (ReuseResources)
        {
            _lastDynamicUniformSnapshot ??= new byte[_uniformData.Length];
            _uniformData.CopyTo(_lastDynamicUniformSnapshot, 0);
            _lastDynamicUniformChunk = chunk;
            _lastDynamicUniformOffset = dynamicOffset;
            _hasLastDynamicUniformSnapshot = true;
        }
        return chunk.Range;
    }

    private ResourceSet GetResourceSet(int resourceCount)
    {
        if (ReuseResources)
        {
            if (!_cachedResourceSets.TryGetValue(_resourceScratch, out var cached))
            {
                var resources = (BindableResource[])_resourceScratch.Clone();
                var set = _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(_layout, resources));
                cached = new ResourceSetSlot(resources, set);
                _cachedResourceSets.Add(resources, cached);
                _cachedResourceSetSlots.Add(cached);
            }
            cached.Used = true;
            return cached.Set!;
        }

        int slotIndex = _resourceSetsUsed;
        ResourceSetSlot slot;
        if (slotIndex == _resourceSetSlots.Count)
        {
            var resources = new BindableResource[resourceCount];
            Array.Copy(_resourceScratch, resources, resourceCount);
            var set = _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(_layout, resources));
            slot = new ResourceSetSlot(resources, set);
            _resourceSetSlots.Add(slot);
        }
        else
        {
            slot = _resourceSetSlots[slotIndex];
            bool matches = slot.Resources.Length == resourceCount;
            for (int i = 0; matches && i < resourceCount; i++)
                matches = ReferenceEquals(slot.Resources[i], _resourceScratch[i]);
            if (!matches || slot.Set == null)
            {
                slot.Set?.Dispose();
                Array.Copy(_resourceScratch, slot.Resources, resourceCount);
                slot.Set = _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(_layout, slot.Resources));
            }
        }
        _resourceSetsUsed++;
        return slot.Set!;
    }

    private Pipeline GetPipeline(OutputDescription output, BlendMode blend, bool depthTest, bool depthWrite,
        FaceCullMode cull, PolygonFillMode fill, bool writeAuxiliaryAttachments, ColorWriteMask colorMask, PrimitiveTopology topology)
    {
        var key = (output, blend, depthTest, depthWrite, cull, fill, writeAuxiliaryAttachments, colorMask, topology);
        if (_pipelines.TryGetValue(key, out var existing)) return existing;
        var attachment = blend switch
        {
            BlendMode.Alpha => new BlendAttachmentDescription(true, BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha,
                BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.OverlayAlpha => new BlendAttachmentDescription(true, BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha,
                BlendFunction.Add, BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.AlphaPreserveDestinationAlpha => new BlendAttachmentDescription(true, BlendFactor.SourceAlpha,
                BlendFactor.InverseSourceAlpha, BlendFunction.Add, BlendFactor.Zero, BlendFactor.One, BlendFunction.Add),
            BlendMode.Premultiplied => new BlendAttachmentDescription(true, BlendFactor.One, BlendFactor.InverseSourceAlpha,
                BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.Additive => new BlendAttachmentDescription(true, BlendFactor.One, BlendFactor.One,
                BlendFunction.Add, BlendFactor.Zero, BlendFactor.One, BlendFunction.Add),
            BlendMode.AdditiveAlpha => new BlendAttachmentDescription(true, BlendFactor.SourceAlpha, BlendFactor.One,
                BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.Subtract => new BlendAttachmentDescription(true, BlendFactor.SourceAlpha, BlendFactor.One,
                BlendFunction.ReverseSubtract, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.Multiply => new BlendAttachmentDescription(true, BlendFactor.DestinationColor,
                BlendFactor.InverseSourceAlpha, BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.Screen => new BlendAttachmentDescription(true, BlendFactor.InverseDestinationColor,
                BlendFactor.One, BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
            BlendMode.FogRange => new BlendAttachmentDescription(true, BlendFactor.One, BlendFactor.One,
                BlendFunction.Maximum, BlendFactor.One, BlendFactor.One, BlendFunction.Minimum),
            _ => BlendAttachmentDescription.OverrideBlend
        };
        var attachments = new BlendAttachmentDescription[output.ColorAttachments.Length];
        Array.Fill(attachments, BlendAttachmentDescription.OverrideBlend);
        attachment.ColorWriteMask = colorMask;
        if (attachments.Length > 0) attachments[0] = attachment;
        if (!writeAuxiliaryAttachments)
            for (int i = 1; i < attachments.Length; i++)
                attachments[i] = new BlendAttachmentDescription(false,
                    (ColorWriteMask)0, BlendFactor.One, BlendFactor.Zero, BlendFunction.Add,
                    BlendFactor.One, BlendFactor.Zero, BlendFunction.Add);
        var pipeline = _device.ResourceFactory.CreateGraphicsPipeline(new GraphicsPipelineDescription
        {
            BlendState = new BlendStateDescription(RgbaFloat.Black, attachments),
            DepthStencilState = new DepthStencilStateDescription(depthTest || depthWrite, depthWrite,
                depthTest ? ComparisonKind.Less : ComparisonKind.Always),
            RasterizerState = new RasterizerStateDescription(cull, fill,
                FlipClipY(_device) ? FrontFace.Clockwise : FrontFace.CounterClockwise,
                depthClipEnabled: _remapClipZ || depthTest || depthWrite, scissorTestEnabled: true),
            PrimitiveTopology = topology,
            ResourceLayouts = [_layout],
            ShaderSet = new ShaderSetDescription(_vertexLayouts, _shaders),
            Outputs = output
        });
        _pipelines.Add(key, pipeline);
        return pipeline;
    }

    /// <summary>Releases unused resource-set slots after the GPU finished the recorded commands.</summary>
    public void ReleaseFrame()
    {
        for (int i = _cachedResourceSetSlots.Count - 1; i >= 0; i--)
        {
            var slot = _cachedResourceSetSlots[i];
            if (slot.Used)
            {
                slot.Used = false;
                continue;
            }
            _cachedResourceSets.Remove(slot.Resources);
            slot.Set?.Dispose();
            _cachedResourceSetSlots.RemoveAt(i);
        }
        for (int i = _resourceSetSlots.Count - 1; i >= _resourceSetsUsed; i--)
        {
            _resourceSetSlots[i].Set?.Dispose();
            _resourceSetSlots.RemoveAt(i);
        }
        _dynamicUniformSlotsUsed = 0;
        _hasLastDynamicUniformSnapshot = false;
        _lastDynamicUniformChunk = null;
        _lastDynamicUniformOffset = 0;
        _uniformBuffersUsed = 0;
        _resourceSetsUsed = 0;
        Array.Clear(_textures);
        Array.Clear(_samplers);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseFrame();
        foreach (var slot in _cachedResourceSetSlots) slot.Set?.Dispose();
        _cachedResourceSetSlots.Clear();
        _cachedResourceSets.Clear();
        foreach (var slot in _resourceSetSlots) slot.Set?.Dispose();
        _resourceSetSlots.Clear();
        foreach (var pipeline in _pipelines.Values) pipeline.Dispose();
        _pipelines.Clear();
        foreach (var buffer in _uniformBuffers) buffer.Dispose();
        _uniformBuffers.Clear();
        _uniformSnapshots.Clear();
        foreach (var chunk in _dynamicUniformChunks) chunk.Buffer.Dispose();
        _dynamicUniformChunks.Clear();
        _layout.Dispose();
        foreach (var shader in _shaders) shader.Dispose();
    }
}
