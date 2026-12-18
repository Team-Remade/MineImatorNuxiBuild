using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

// Pipelines belong to the device; scene data and progressive outputs belong to each view.
internal sealed class VeldridNuxTPrograms : IDisposable
{
    internal readonly GraphicsDevice Device;
    internal readonly ResourceLayout[] Layouts;
    private readonly Dictionary<string, Shader> _shaders = [];
    private readonly Dictionary<(string, ulong), (Pipeline Pipeline, long LastUse)> _pipelines = [];
    private long _use;
    private readonly HashSet<VeldridNuxTCompute> _views = [];
    internal int SamplesDispatched { get; set; }

    private static readonly Lazy<string> SourceHash = new(() => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(ShaderSourceLoader.Load("nuxt.comp").ReplaceLineEndings("\n")))));

    internal VeldridNuxTPrograms(GraphicsDevice device)
    {
        Device = device;
        if (!device.Features.ComputeShader ||
            device.BackendType is not (GraphicsBackend.Vulkan or GraphicsBackend.Direct3D11))
            throw new NotSupportedException($"NuxT compute is unavailable on {device.BackendType}.");
        var factory = device.ResourceFactory;
        Layouts = new ResourceLayout[3];
        try
        {
            Layouts[0] = factory.CreateResourceLayout(new ResourceLayoutDescription(Enumerable.Range(0, 16)
                .Select(i => Element($"Scene{i}", ResourceKind.TextureReadOnly)).ToArray()));
            Layouts[1] =
                factory.CreateResourceLayout(
                    new ResourceLayoutDescription(Element("Parameters", ResourceKind.UniformBuffer)));
            Layouts[2] = factory.CreateResourceLayout(new ResourceLayoutDescription(
                Element("Accumulation", ResourceKind.StructuredBufferReadWrite),
                Element("OutputImage", ResourceKind.TextureReadWrite)));
        }
        catch
        {
            foreach (var layout in Layouts) layout?.Dispose();
            throw;
        }

        static ResourceLayoutElementDescription Element(string name, ResourceKind kind) =>
            new(name, kind, ShaderStages.Compute);
    }

    private static byte[] LoadBinary(string variant, GraphicsBackend backend)
    {
        bool vk = backend == GraphicsBackend.Vulkan;
        if (!vk && backend != GraphicsBackend.Direct3D11) throw new NotSupportedException(backend.ToString());
        string prefix = $"MineImatorSimplyRemade.assets.shaders.compiled.NuxT.{variant}.";

        Stream Open(string suffix) => typeof(VeldridNuxTPrograms).Assembly.GetManifestResourceStream(prefix + suffix)
                                      ?? throw new FileNotFoundException(
                                          $"Missing {prefix}{suffix}. Run BuildNuxTShaders.py.");

        using var manifest = new StreamReader(Open("sha256"));
        string? source = manifest.ReadLine(), spirv = manifest.ReadLine(), dxbc = manifest.ReadLine();
        using var stream = Open(vk ? "spv" : "dxbc");
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (source != SourceHash.Value || (vk ? spirv : dxbc) != Convert.ToHexStringLower(SHA256.HashData(bytes)))
            throw new InvalidDataException(
                $"Stale or corrupt NuxT {variant} {backend} shader; run BuildNuxTShaders.py.");
        return bytes;
    }

    internal Pipeline Get(string variant, ulong opcodes)
    {
        bool specialize = Device.BackendType == GraphicsBackend.Vulkan && variant is "SurfaceGraphs" or "Volumes";
        var key = (variant, specialize ? opcodes : 0UL);
        if (_pipelines.TryGetValue(key, out var cached))
        {
            _pipelines[key] = (cached.Pipeline, ++_use);
            return cached.Pipeline;
        }

        var timer = Stopwatch.StartNew();
        if (!_shaders.TryGetValue(variant, out var shader))
        {
            byte[] binary = LoadBinary(variant, Device.BackendType);
            shader = Device.ResourceFactory.CreateShader(new ShaderDescription(ShaderStages.Compute, binary, "main"));
            // D3D11 retains the shader object, not just its compiled instructions.
            _shaders.Add(variant, shader);
        }

        SpecializationConstant[] constants = specialize
            ? [new(0, (uint)opcodes), new(1, (uint)(opcodes >> 32))]
            : [];
        var description = new ComputePipelineDescription(shader, Layouts, 8, 8, 1) { Specializations = constants };
        var pipeline = Device.ResourceFactory.CreateComputePipeline(description);
        if (_pipelines.Count == 16)
        {
            var oldest = _pipelines.MinBy(pair => pair.Value.LastUse);
            oldest.Value.Pipeline.Dispose(); // Tile batches have completed their fence before a new request.
            _pipelines.Remove(oldest.Key);
        }

        _pipelines.Add(key, (pipeline, ++_use));
        Console.WriteLine(
            $"[NuxT] {Device.BackendType} {variant} (opcodes {key.Item2:X}): packaged pipeline ready in {timer.Elapsed.TotalMilliseconds:F1} ms.");
        return pipeline;
    }

    internal VeldridNuxTCompute CreateView()
    {
        var view = new VeldridNuxTCompute(this);
        _views.Add(view);
        return view;
    }

    internal void Forget(VeldridNuxTCompute view) => _views.Remove(view);

    public void Dispose()
    {
        foreach (var view in _views.ToArray()) view.Dispose();
        foreach (var program in _pipelines.Values) program.Pipeline.Dispose();
        foreach (var shader in _shaders.Values) shader.Dispose();
        foreach (var layout in Layouts) layout.Dispose();
    }
}

internal sealed unsafe class VeldridNuxTCompute : IDisposable
{
    // std140 layout of the loose uniforms in nuxt.comp, packed by BuildNuxTShaders.py.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    internal struct Parameters
    {
        [FieldOffset(0)] public int Width;
        [FieldOffset(4)] public int Height;
        [FieldOffset(8)] public int TileX;
        [FieldOffset(12)] public int TileY;
        [FieldOffset(16)] public int Sample;
        [FieldOffset(20)] public int Seed;
        [FieldOffset(24)] public int Bounces;
        [FieldOffset(28)] public int Transparent;
        [FieldOffset(32)] public int Nodes;
        [FieldOffset(36)] public int Triangles;
        [FieldOffset(40)] public int TlasNodes;
        [FieldOffset(44)] public int Instances;
        [FieldOffset(48)] public int Points;
        [FieldOffset(52)] public int Directions;
        [FieldOffset(56)] public fixed int TextureWidths[15];
        [FieldOffset(116)] public float Exposure;
        [FieldOffset(120)] public float Fov;
        [FieldOffset(128)] public Vector3 Position;
        [FieldOffset(144)] public Vector3 Forward;
        [FieldOffset(160)] public Vector3 Right;
        [FieldOffset(176)] public Vector3 Up;
        [FieldOffset(188)] public float Far;
        [FieldOffset(192)] public Vector3 Environment;
        [FieldOffset(208)] public Vector3 Ambient;
        [FieldOffset(220)] public int HasVolumes;
        [FieldOffset(224)] public int MaxSteps;
        [FieldOffset(228)] public int LightSamples;
        [FieldOffset(232)] public int VolumeShadows;
        [FieldOffset(236)] public float StepSize;
        [FieldOffset(240)] public int EmitterCount;
        [FieldOffset(244)] public int EmitterRow;
        [FieldOffset(248)] public float EmitterWeight;
        [FieldOffset(252)] public int HdrOutput;
    }

    private readonly VeldridNuxTPrograms _programs;
    private readonly GraphicsDevice _device;
    private readonly CommandList _commands;
    private readonly Fence _fence;
    private readonly VeldridTexture?[] _textures = new VeldridTexture?[16];
    private ResourceSet? _scene, _images;
    private readonly List<(DeviceBuffer Buffer, ResourceSet Set)> _tiles = [];
    private DeviceBuffer? _accumulation;
    private VeldridTexture? _output;
    private bool _disposed;
    internal TextureView? Output => _output?.TextureView;
    internal int MaxSize { get; }
    internal string Backend => _device.BackendType.ToString();

    internal VeldridNuxTCompute(VeldridNuxTPrograms programs)
    {
        _programs = programs;
        _device = programs.Device;
        int limit = int.MaxValue;
        foreach (var (format, usage) in new[]
                 {
                     (PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Storage | TextureUsage.Sampled),
                     (PixelFormat.R32_G32_B32_A32_Float, TextureUsage.Storage | TextureUsage.Sampled),
                     (PixelFormat.R32_G32_B32_A32_Float, TextureUsage.Sampled),
                     (PixelFormat.R32_G32_B32_A32_SInt, TextureUsage.Sampled),
                     (PixelFormat.R32_SInt, TextureUsage.Sampled)
                 })
        {
            // Veldrid's D3D11 Sampled probe requires filterable sampling. Integer SRVs
            // only need ShaderLoad here (texelFetch); CreateTexture/View checks the real capability.
            if (_device.BackendType == GraphicsBackend.Direct3D11 &&
                format is PixelFormat.R32_G32_B32_A32_SInt or PixelFormat.R32_SInt) continue;
            if (!_device.GetPixelFormatSupport(format, TextureType.Texture2D, usage, out var props))
                throw new NotSupportedException($"{Backend} does not support NuxT {format} ({usage}).");
            limit = Math.Min(limit, checked((int)Math.Min(props.MaxWidth, props.MaxHeight)));
        }

        MaxSize = limit;
        _commands = _device.ResourceFactory.CreateCommandList();
        try
        {
            _fence = _device.ResourceFactory.CreateFence(false);
        }
        catch
        {
            _commands.Dispose();
            throw;
        }
    }

    internal void Allocate(int slot, int width, int height, PixelFormat format)
    {
        Release(slot);
        _textures[slot] = MakeTexture(width, height, format, TextureUsage.Sampled);
    }

    private VeldridTexture MakeTexture(int w, int h, PixelFormat format, TextureUsage usage)
    {
        var texture =
            _device.ResourceFactory.CreateTexture(TextureDescription.Texture2D((uint)w, (uint)h, 1, 1, format, usage));
        try
        {
            return new VeldridTexture(_device, texture);
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }

    internal void Upload<T>(int slot, int y, int width, int rows, T[] data) where T : unmanaged =>
        _device.UpdateTexture(_textures[slot]!.DeviceTexture, data, 0, (uint)y, 0, (uint)width, (uint)rows, 1, 0, 0);

    internal void Release(int slot)
    {
        _scene?.Dispose();
        _scene = null;
        _textures[slot]?.Dispose();
        _textures[slot] = null;
    }

    internal void Resize(int width, int height)
    {
        if (_output?.Width == width && _output.Height == height) return;
        _images?.Dispose();
        _images = null;
        _accumulation?.Dispose();
        _accumulation = null;
        _output?.Dispose();
        _output = null;
        _output = MakeTexture(width, height, PixelFormat.R32_G32_B32_A32_Float,
            TextureUsage.Sampled | TextureUsage.Storage);
        _accumulation = _device.ResourceFactory.CreateBuffer(new BufferDescription(checked((uint)(width * height * 16)),
            BufferUsage.StructuredBufferReadWrite, 4, rawBuffer: true));
        _images = _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(_programs.Layouts[2],
            _accumulation, _output.TextureView));
    }

    internal void Dispatch(string variant, ulong opcodes, Parameters parameters, int[] widths, int tileSize,
        int batchSize)
    {
        var pipeline = _programs.Get(variant, opcodes);
        for (int i = 0; i < 15; i++) parameters.TextureWidths[i] = widths[i];
        _scene ??= _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(_programs.Layouts[0],
            _textures.Select(t => (BindableResource)t!.TextureView).ToArray()));
        int queued = 0;
        for (int y = 0; y < parameters.Height; y += tileSize)
        for (int x = 0; x < parameters.Width; x += tileSize)
        {
            if (queued == _tiles.Count)
            {
                var buffer =
                    _device.ResourceFactory.CreateBuffer(new BufferDescription((uint)sizeof(Parameters),
                        BufferUsage.UniformBuffer));
                try
                {
                    _tiles.Add((buffer,
                        _device.ResourceFactory.CreateResourceSet(
                            new ResourceSetDescription(_programs.Layouts[1], buffer))));
                }
                catch
                {
                    buffer.Dispose();
                    throw;
                }
            }

            if (queued == 0)
            {
                _commands.Begin();
                _commands.SetPipeline(pipeline);
                _commands.SetComputeResourceSet(0, _scene);
                _commands.SetComputeResourceSet(2, _images!);
            }

            var tile = _tiles[queued++];
            parameters.TileX = x;
            parameters.TileY = y;
            _device.UpdateBuffer(tile.Buffer, 0, ref parameters);
            _commands.SetComputeResourceSet(1, tile.Set);
            _commands.Dispatch((uint)((Math.Min(tileSize, parameters.Width - x) + 7) / 8),
                (uint)((Math.Min(tileSize, parameters.Height - y) + 7) / 8), 1);
            if (queued == batchSize)
            {
                Submit();
                queued = 0;
            }
        }

        if (queued != 0) Submit();
        _programs.SamplesDispatched++;
    }

    private void Submit()
    {
        _commands.End();
        _device.SubmitCommands(_commands, _fence);
        _device.WaitForFence(_fence);
        _device.ResetFence(_fence);
    }

    internal float[] ReadAccumulation()
    {
        var buffer = _accumulation ?? throw new InvalidOperationException("No NuxT accumulation to denoise.");
        using var staging =
            _device.ResourceFactory.CreateBuffer(new BufferDescription(buffer.SizeInBytes, BufferUsage.Staging));
        _commands.Begin();
        _commands.CopyBuffer(buffer, 0, staging, 0, buffer.SizeInBytes);
        Submit();
        var values = new float[buffer.SizeInBytes / sizeof(float)];
        var mapped = _device.Map(staging, MapMode.Read);
        try
        {
            Marshal.Copy(mapped.Data, values, 0, values.Length);
        }
        finally
        {
            _device.Unmap(staging);
        }

        return values;
    }

    internal void WriteOutput(float[] rgba) =>
        _device.UpdateTexture(_output!.DeviceTexture, rgba, 0, 0, 0, _output.Width, _output.Height, 1, 0, 0);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _device.WaitForIdle();
        _images?.Dispose();
        _accumulation?.Dispose();
        _output?.Dispose();
        for (int i = 0; i < _textures.Length; i++) Release(i);
        foreach (var tile in _tiles)
        {
            tile.Set.Dispose();
            tile.Buffer.Dispose();
        }

        _commands.Dispose();
        _fence.Dispose();
        _programs.Forget(this);
    }
}