using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Hexa.NET.ImGui;
using Silk.NET.GLFW;
using Veldrid;
using Veldrid.SPIRV;
using GL = Silk.NET.OpenGL.GL;

namespace MineImatorSimplyRemade.core.graphics;

internal sealed unsafe class VeldridImGuiRenderer : IDisposable
{
    // The lower 32 bits of the ID space belong to compatibility OpenGL texture names.
    internal const ulong SceneImage = 1UL << 32;
    internal const ulong PreviewImage = SceneImage + 1;
    internal const ulong ExportImage = PreviewImage + 1;
    internal TextureView? SceneView { get; set; }
    internal TextureView? PreviewView { get; set; }
    internal TextureView? ExportView { get; set; }
    internal int LegacyImageReads { get; private set; }
    internal int PresentedWindows { get; private set; }

    private readonly GraphicsDevice _device;
    private readonly GL _gl;
    private readonly Sampler _linear, _nearest;
    private readonly VeldridTexture _unbound;
    private readonly VeldridTextureAssets _assets;
    private readonly CommandList _commands;
    private readonly Fence _fence;
    private readonly ResourceLayout _layout;
    private readonly Shader[] _shaders;
    private readonly DeviceBuffer _transform;
    private readonly VeldridDynamicBuffer<ImDrawVert> _vertices;
    private readonly VeldridDynamicBuffer<ushort> _indices;
    private ImDrawVert[] _vertexData = [];
    private ushort[] _indexData = [];
    private readonly Dictionary<OutputDescription, Pipeline> _pipelines = [];
    private readonly Dictionary<ulong, VeldridTexture> _atlas = [];
    private readonly Dictionary<uint, (VeldridTexture Texture, bool Linear)> _legacyImages = [];
    private readonly Dictionary<uint, Swapchain> _windows = [];
    private readonly Dictionary<ulong, ResourceSet> _sets = [];
    private ulong _nextAtlas = ExportImage + 1;
    private ImGuiContextPtr _ownerContext;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyViewport(ImGuiViewport* viewport);
    private readonly DestroyViewport _destroyViewport;

    private static readonly VertexLayoutDescription VertexLayout = new(
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
        new VertexElementDescription("UV", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
        new VertexElementDescription("Color", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Byte4_Norm));

    internal VeldridImGuiRenderer(GraphicsDevice device, GL gl, VeldridTextureAssets assets)
    {
        _device = device;
        _gl = gl;
        _assets = assets;
        _destroyViewport = viewport =>
        {
            if (_windows.Remove(viewport->ID, out var swapchain))
            {
                _device.WaitForIdle();
                swapchain.Dispose();
            }
        };
        var factory = device.ResourceFactory;
        const string vertex = """
            #version 450
            layout(set=0,binding=0) uniform Transform { vec4 scaleOffset; };
            layout(location=0) in vec2 Position;
            layout(location=1) in vec2 UV;
            layout(location=2) in vec4 Color;
            layout(location=0) out vec2 uv;
            layout(location=1) out vec4 color;
            void main() {
                gl_Position = vec4(Position * scaleOffset.xy + scaleOffset.zw, 0, 1);
                uv = UV; color = Color;
            }
            """;
        const string fragment = """
            #version 450
            layout(set=0,binding=1) uniform texture2D Image;
            layout(set=0,binding=2) uniform sampler Filter;
            layout(location=0) in vec2 uv;
            layout(location=1) in vec4 color;
            layout(location=0) out vec4 result;
            void main() { result = color * texture(sampler2D(Image, Filter), uv); }
            """;
        try
        {
            _shaders = factory.CreateFromSpirv(
                new ShaderDescription(ShaderStages.Vertex, Encoding.UTF8.GetBytes(vertex), "main"),
                new ShaderDescription(ShaderStages.Fragment, Encoding.UTF8.GetBytes(fragment), "main"), new CrossCompileOptions());
            _layout = factory.CreateResourceLayout(new ResourceLayoutDescription(
                new ResourceLayoutElementDescription("Transform", ResourceKind.UniformBuffer, ShaderStages.Vertex),
                new ResourceLayoutElementDescription("Image", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
                new ResourceLayoutElementDescription("Filter", ResourceKind.Sampler, ShaderStages.Fragment)));
            _transform = factory.CreateBuffer(new BufferDescription(16, BufferUsage.UniformBuffer));
            var sampler = SamplerDescription.Point;
            sampler.AddressModeU = sampler.AddressModeV = sampler.AddressModeW = SamplerAddressMode.Clamp;
            _nearest = factory.CreateSampler(sampler);
            sampler.Filter = SamplerFilter.MinLinear_MagLinear_MipPoint;
            _linear = factory.CreateSampler(sampler);
            _unbound = VeldridTexture.CreateFromRgbaBytes(device, [0,0,0,255], 1, 1);
            _vertices = new(device, BufferUsage.VertexBuffer);
            _indices = new(device, BufferUsage.IndexBuffer);
            _commands = factory.CreateCommandList();
            _fence = factory.CreateFence(false);
            GetPipeline(device.MainSwapchain.Framebuffer.OutputDescription);
        }
        catch { Dispose(); throw; }
    }

    internal void Attach()
    {
        if (_ownerContext.Handle != null) throw new InvalidOperationException("The Veldrid UI backend is already attached.");
        var io = ImGui.GetIO();
        io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures | ImGuiBackendFlags.RendererHasVtxOffset |
            ImGuiBackendFlags.RendererHasViewports;
        var platform = ImGui.GetPlatformIO();
        platform.RendererDestroyWindow = (void*)Marshal.GetFunctionPointerForDelegate(_destroyViewport);
        _ownerContext = ImGui.GetCurrentContext();
    }

    internal void Detach()
    {
        if (_ownerContext.Handle == null) return;
        var previous = ImGui.GetCurrentContext();
        ImGui.SetCurrentContext(_ownerContext);
        Hexa.NET.ImGui.Backends.GLFW.ImGuiImplGLFW.SetCurrentContext(_ownerContext);
        ImGui.DestroyPlatformWindows();
        var platform = ImGui.GetPlatformIO();
        platform.RendererDestroyWindow = null;
        for (int i = 0; i < platform.Textures.Size; i++)
        {
            var data = platform.Textures[i];
            if (_atlas.Remove(data.TexID, out var image))
            {
                image.Dispose();
                data.SetTexID(0UL);
                data.SetStatus(ImTextureStatus.Destroyed);
            }
        }
        ImGui.GetIO().BackendFlags &= ~(ImGuiBackendFlags.RendererHasTextures | ImGuiBackendFlags.RendererHasVtxOffset |
            ImGuiBackendFlags.RendererHasViewports);
        _ownerContext = default;
        ImGui.SetCurrentContext(previous);
        Hexa.NET.ImGui.Backends.GLFW.ImGuiImplGLFW.SetCurrentContext(previous);
    }

    internal void Present(Glfw glfw, RgbaFloat clear)
    {
        var platform = ImGui.GetPlatformIO();
        try
        {
            for (int i = 0; i < platform.Textures.Size; i++) UpdateAtlas(platform.Textures[i]);
            for (int i = 0; i < platform.Viewports.Size; i++)
            {
                var vp = platform.Viewports[i];
                var window = (WindowHandle*)vp.PlatformHandle;
                if (window == null || vp.DrawData.Handle == null || (vp.Flags & ImGuiViewportFlags.IsMinimized) != 0) continue;
                glfw.GetFramebufferSize(window, out int width, out int height);
                if (width <= 0 || height <= 0) continue;
                Swapchain chain;
                if (i == 0) chain = _device.MainSwapchain;
                else if (!_windows.TryGetValue(vp.ID, out chain!))
                {
                    chain = _device.ResourceFactory.CreateSwapchain(new SwapchainDescription(
                        VeldridContext.CreateSwapchainSource(glfw, window), (uint)width, (uint)height, null, false));
                    _windows.Add(vp.ID, chain);
                }
                if (chain.Framebuffer.Width != width || chain.Framebuffer.Height != height) chain.Resize((uint)width, (uint)height);
                Draw(vp.DrawData, chain.Framebuffer, clear);
                _device.SwapBuffers(chain);
                PresentedWindows++;
            }
        }
        finally { ReleaseImages(); }
    }

    internal void UpdateAtlas(ImTextureDataPtr data)
    {
        if (data.Status == ImTextureStatus.WantDestroy && data.UnusedFrames > 0)
        {
            if (_atlas.Remove(data.TexID, out var old)) old.Dispose();
            data.SetTexID(0UL);
            data.SetStatus(ImTextureStatus.Destroyed);
            return;
        }
        bool create = data.Status == ImTextureStatus.WantCreate;
        if (!create && data.Status != ImTextureStatus.WantUpdates) return;
        var rect = data.UpdateRect;
        int x = create ? 0 : rect.X, y = create ? 0 : rect.Y;
        int w = create ? data.Width : rect.W, h = create ? data.Height : rect.H;
        int bpp = data.BytesPerPixel;
        if (bpp is not (1 or 4) || w <= 0 || h <= 0 || x + w > data.Width || y + h > data.Height || data.Pixels == null)
            throw new InvalidDataException("ImGui supplied invalid atlas pixels or an invalid update region.");
        byte[] rgba = new byte[checked(w * h * 4)];
        for (int row = 0; row < h; row++)
        {
            var source = new ReadOnlySpan<byte>(data.Pixels + ((y + row) * data.Width + x) * bpp, w * bpp);
            var dest = rgba.AsSpan(row * w * 4, w * 4);
            if (bpp == 4) source.CopyTo(dest);
            else
            {
                dest.Fill(255);
                for (int col = 0; col < w; col++) dest[col * 4 + 3] = source[col];
            }
        }
        if (create)
        {
            ulong id = _nextAtlas++;
            _atlas.Add(id, VeldridTexture.CreateFromRgbaBytes(_device, rgba, (uint)w, (uint)h));
            data.SetTexID(id);
        }
        else _device.UpdateTexture(_atlas[data.TexID].DeviceTexture, rgba, (uint)x, (uint)y, 0, (uint)w, (uint)h, 1, 0, 0);
        data.SetStatus(ImTextureStatus.Ok);
    }

    internal void Draw(ImDrawDataPtr data, Framebuffer target, RgbaFloat clear)
    {
        if (_vertexData.Length < data.TotalVtxCount) Array.Resize(ref _vertexData, checked(data.TotalVtxCount + 1024));
        if (_indexData.Length < data.TotalIdxCount) Array.Resize(ref _indexData, checked(data.TotalIdxCount + 2048));
        int v = 0, ix = 0;
        for (int i = 0; i < data.CmdListsCount; i++)
        {
            var list = data.CmdLists[i];
            new ReadOnlySpan<ImDrawVert>(list.VtxBuffer.Data, list.VtxBuffer.Size).CopyTo(_vertexData.AsSpan(v));
            new ReadOnlySpan<ushort>(list.IdxBuffer.Data, list.IdxBuffer.Size).CopyTo(_indexData.AsSpan(ix));
            v += list.VtxBuffer.Size;
            ix += list.IdxBuffer.Size;
        }
        _vertices.UpdateData(_vertexData.AsSpan(0, v));
        _indices.UpdateData(_indexData.AsSpan(0, ix));
        var pos = data.DisplayPos;
        var size = data.DisplaySize;
        if (size.X <= 0 || size.Y <= 0) return;
        var scale = new Vector2(2f / size.X, (_device.IsClipSpaceYInverted ? 2f : -2f) / size.Y);
        var transform = new Vector4(scale.X, scale.Y, -1 - pos.X * scale.X, -Math.Sign(scale.Y) - pos.Y * scale.Y);
        _device.UpdateBuffer(_transform, 0, ref transform);
        var pixelScale = new Vector2(target.Width / size.X, target.Height / size.Y);
        var pipeline = GetPipeline(target.OutputDescription);
        _commands.Begin();
        try
        {
            void SetState()
            {
                _commands.SetFramebuffer(target);
                _commands.SetFullViewports();
                _commands.SetPipeline(pipeline);
                _commands.SetVertexBuffer(0, _vertices.DeviceBuffer);
                _commands.SetIndexBuffer(_indices.DeviceBuffer, IndexFormat.UInt16);
            }
            SetState();
            _commands.ClearColorTarget(0, clear);
            v = ix = 0;
            for (int i = 0; i < data.CmdListsCount; i++)
            {
                var list = data.CmdLists[i];
                for (int j = 0; j < list.CmdBuffer.Size; j++)
                {
                    var cmd = list.CmdBuffer.Data + j;
                    if (cmd->UserCallback != null)
                    {
                        if ((nint)cmd->UserCallback != -8)
                            ((delegate* unmanaged[Cdecl]<ImDrawList*, ImDrawCmd*, void>)cmd->UserCallback)(list.Handle, cmd);
                        SetState();
                        continue;
                    }
                    var clip = cmd->ClipRect;
                    int x = Math.Clamp((int)((clip.X - pos.X) * pixelScale.X), 0, (int)target.Width);
                    int y = Math.Clamp((int)((clip.Y - pos.Y) * pixelScale.Y), 0, (int)target.Height);
                    int right = Math.Clamp((int)((clip.Z - pos.X) * pixelScale.X), 0, (int)target.Width);
                    int bottom = Math.Clamp((int)((clip.W - pos.Y) * pixelScale.Y), 0, (int)target.Height);
                    if (right <= x || bottom <= y || cmd->ElemCount == 0) continue;
                    _commands.SetScissorRect(0, (uint)x, (uint)y, (uint)(right - x), (uint)(bottom - y));
                    _commands.SetGraphicsResourceSet(0, GetSet(cmd->GetTexID()));
                    _commands.DrawIndexed(cmd->ElemCount, 1, (uint)ix + cmd->IdxOffset, v + (int)cmd->VtxOffset, 0);
                }
                v += list.VtxBuffer.Size;
                ix += list.IdxBuffer.Size;
            }
        }
        finally { _commands.End(); }
        _device.SubmitCommands(_commands, _fence);
        _device.WaitForFence(_fence);
        _device.ResetFence(_fence);
    }

    private ResourceSet GetSet(ulong id)
    {
        if (_sets.TryGetValue(id, out var set)) return set;
        TextureView view;
        bool linear = true;
        if (id == 0) view = _unbound.TextureView;
        else if (id == SceneImage) view = SceneView ?? throw new InvalidOperationException("No native viewport image for this frame.");
        else if (id == PreviewImage) view = PreviewView ?? throw new InvalidOperationException("No native camera preview for this frame.");
        else if (id == ExportImage) view = ExportView ?? throw new InvalidOperationException("No native export image for this frame.");
        else if (_atlas.TryGetValue(id, out var atlas)) view = atlas.TextureView;
        else if (id > uint.MaxValue) throw new InvalidOperationException($"Unknown native ImGui texture ID {id}.");
        else if (_assets.TryResolve((uint)id, out var asset, out linear)) view = asset.TextureView;
        else
        {
            if (!_legacyImages.TryGetValue((uint)id, out var entry))
            {
                var (pixels, width, height, glLinear) = GlTextureBridge.Read(_gl, (uint)id);
                entry = (VeldridTexture.CreateFromRgbaBytes(_device, pixels, width, height), glLinear);
                _legacyImages.Add((uint)id, entry);
                LegacyImageReads++;
            }
            view = entry.Texture.TextureView;
            linear = entry.Linear;
        }
        return _sets[id] = _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(_layout, _transform,
            view, linear ? _linear : _nearest));
    }

    private Pipeline GetPipeline(OutputDescription output)
    {
        if (_pipelines.TryGetValue(output, out var pipeline)) return pipeline;
        var blend = new BlendAttachmentDescription(true, BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha,
            BlendFunction.Add, BlendFactor.One, BlendFactor.InverseSourceAlpha, BlendFunction.Add);
        return _pipelines[output] = _device.ResourceFactory.CreateGraphicsPipeline(new GraphicsPipelineDescription(
            new BlendStateDescription(RgbaFloat.Black, blend), DepthStencilStateDescription.Disabled,
            new RasterizerStateDescription(FaceCullMode.None, PolygonFillMode.Solid, FrontFace.Clockwise, false, true),
            PrimitiveTopology.TriangleList, new ShaderSetDescription([VertexLayout], _shaders), _layout, output));
    }

    internal void ReleaseImages()
    {
        foreach (var set in _sets.Values) set.Dispose();
        _sets.Clear();
        foreach (var entry in _legacyImages.Values) entry.Texture.Dispose();
        _legacyImages.Clear();
        _assets.EndUiFrame();
    }

    public void Dispose()
    {
        _device.WaitForIdle();
        Detach();
        ReleaseImages();
        foreach (var window in _windows.Values) window.Dispose();
        foreach (var atlas in _atlas.Values) atlas.Dispose();
        foreach (var pipeline in _pipelines.Values) pipeline.Dispose();
        _fence?.Dispose();
        _commands?.Dispose();
        _indices?.Dispose();
        _vertices?.Dispose();
        _unbound?.Dispose();
        _linear?.Dispose();
        _nearest?.Dispose();
        _transform?.Dispose();
        _layout?.Dispose();
        if (_shaders != null) foreach (var shader in _shaders) shader.Dispose();
    }
}
