using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using GlmSharp;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;
using Veldrid;
using PropertiesPanel = MineImatorSimplyRemade.core.ui.Panels.PropertiesPanel;
using Shader = Veldrid.Shader;
using Sampler = Veldrid.Sampler;

namespace MineImatorSimplyRemade.core.graphics;

/// <summary>
/// Native offscreen scene pass. The main presenter consumes the finished texture view;
/// legacy textures, editor overlays and explicit captures can still use the OpenGL bridge.
/// Call on the thread with the source/destination OpenGL context current.
/// Scene lighting uses the production <c>simple.*</c> shaders for ambient, directional,
/// point and spot illumination, PBR materials, emission, glint and distance/height fog.
/// Shadow casters and receivers share evaluated geometry, animated UVs and production shader sources.
/// Camera effects can run natively: pass a <see cref="VeldridPostProcessor"/> and an ordered
/// effect list to <see cref="EndFrame"/>, and they execute on the finished scene before readback.
/// The target is stored in OpenGL row order (row zero is the bottom of the picture), so
/// OpenGL-written shaders that read <c>gl_FragCoord</c> or call <c>texelFetch</c> behave identically.
/// The scene target supplies depth and, when needed, GI albedo/radiance and outline normals to screen-space passes.
/// Animated spritesheets sample scene timeline time, with a renderer-local clock as fallback.
/// </summary>
public sealed partial class VeldridSceneRenderer : IDisposable
{
    internal enum View { Main, Preview, Feed, Export }
    private View _view;
    private readonly VeldridFramebuffer?[] _targets = new VeldridFramebuffer?[4];
    private VeldridNuxTPrograms? _nuxt;
    internal VeldridNuxTPrograms NuxT => _nuxt ??= new(_device);
    internal int ExportReadbacks { get; private set; }
    internal int NuxTSamplesDispatched => _nuxt?.SamplesDispatched ?? 0;
    internal TextureView? ExportView { get; private set; }
    private const int MaxPointLights = 16;

    private readonly GraphicsDevice _device;
    private readonly GL _gl;
    private readonly VeldridTextureAssets? _assets;
    private VeldridFramebuffer? _completedMain;
    internal int CameraPreviewsRendered { get; private set; }
    internal int CameraFeedsRendered { get; private set; }
    internal int SceneReadbacks { get; private set; }
    internal int LegacyTextureImports { get; private set; }
    private readonly CommandList _commands;
    private readonly Fence _frameFence;
    private bool _submitted;
    private VeldridPostProcessor? _submittedProcessor;
    private readonly ResourceLayout _layout;
    private readonly Shader[] _shaders;
    private readonly VeldridTexture _white;
    private readonly VeldridTexture _black;
    private readonly Sampler _pointSampler;
    private readonly Sampler _linearSampler;
    private readonly Dictionary<(bool Wire, bool Overlay, bool NoDepthWrite, FaceCullMode Cull, bool AlphaClip, MaterialBlendMode BlendMode, bool Translucent), Pipeline> _pipelines = new();
    private readonly Dictionary<uint, (VeldridTexture Texture, bool Linear)> _textures = new();
    private readonly Dictionary<string, (uint GlTexture, int Revision, VeldridTexture Texture)> _persistentTextures = new();
    internal readonly record struct BendGeometryKey(
        vec3 Angle, vec3 Pivot, vec3 ShapePosition, mat4 InverseShapeTransform,
        int SegmentAxis, int ScaleCorrectionAxis, float AxisStart, float BendStart, float BendEnd, float BendSize,
        bool InvertWeight, bool Sharp, bool Plane, bool ExtrudedPlane)
    {
        internal static BendGeometryKey From(GpuBendState bend) => new(
            bend.Angle, bend.Pivot, bend.ShapePosition, bend.InverseShapeTransform, bend.SegmentAxis,
            bend.ScaleCorrectionAxis, bend.AxisStart, bend.BendStart, bend.BendEnd, bend.BendSize,
            bend.InvertWeight, bend.Sharp, bend.Plane, bend.ExtrudedPlane);
    }

    private readonly Dictionary<Mesh, (int Version, VeldridMesh Mesh)> _staticGeometry = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Mesh, BendGeometryKey?> _staticGeometryBendKeys = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Mesh, VeldridMesh> _dynamicGeometry = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Mesh> _updatedDynamicGeometry = new(ReferenceEqualityComparer.Instance);
    internal int DynamicGeometryUploads { get; private set; }
    private readonly HashSet<Mesh>[] _geometryByView = [new(ReferenceEqualityComparer.Instance),
        new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)];
    private HashSet<Mesh> _seenStaticGeometry => _geometryByView[(int)_view];
    private readonly List<IDisposable> _frameResources = new();
    // Targets of a given view can be resized; other views may already be queued for presentation.
    private VeldridFramebuffer? _target => _targets[(int)_view];
    private Veldrid.Texture? _staging;
    private byte[] _pixels = Array.Empty<byte>();
    private mat4 _viewProjection;
    private vec3 _cameraPosition;
    private bool _wireframe, _recording, _disposed, _hasDraws;
    private bool _writeAuxiliaryAttachments = true;
    private bool _fastPreview;
    private double _animationTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct DrawUniforms
    {
        public mat4 Mvp, NormalMatrix, Model;
        public vec4 Albedo, Blend, Mix, Emission, Ambient, LightColor, LightDirection, Options, MapOptions;
        public vec4 WindParameters, WindOptions;
        public vec4 UvTransform, UvAnimationMirror;
        public vec4 PortalOptions, PortalCamera;
        public vec4 MultiplyHsv, AddRgb, AddHsv, SubtractRgb, SubtractHsv;
        public vec4 SunLightColor, SunLightDirection, MoonLightColor, MoonLightDirection;
        public vec4 FogColorDistance, FogFadeHeight, HeightFogColorSize, HeightFogOffsetOptions;
        public vec4 CameraPositionPointLights;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointLightUniform
    {
        public vec4 PositionRange;
        public vec4 ColorEnergy;
        public vec4 DirectionOuterCos;
        public vec4 IndirectInnerSpecular;
    }

    public VeldridSceneRenderer(GraphicsDevice device, GL gl) : this(device, gl, null) { }

    internal VeldridSceneRenderer(GraphicsDevice device, GL gl, VeldridTextureAssets? assets)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _assets = assets;
        var factory = device.ResourceFactory;
        _commands = factory.CreateCommandList();
        _layout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            new ResourceLayoutElementDescription("DrawData", ResourceKind.UniformBuffer, ShaderStages.Vertex | ShaderStages.Fragment),
            new ResourceLayoutElementDescription("AlbedoTexture", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("AlphaTexture", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("NormalTexture", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("EmissionTexture", ResourceKind.TextureReadOnly, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("SurfaceSampler", ResourceKind.Sampler, ShaderStages.Fragment),
            new ResourceLayoutElementDescription("PointLights", ResourceKind.StructuredBufferReadOnly, ShaderStages.Fragment)));
        var (vertex, fragment) = RasterSources();
        // No automatic clip-space fixups: the shader handles the device conventions explicitly.
        try
        {
            _frameFence = factory.CreateFence(false);
            _shaders = VeldridRasterBinaries.CreateShaders(device, vertex, fragment);
            _white = VeldridTexture.CreateFromRgbaBytes(device, [255, 255, 255, 255], 1, 1);
            _black = VeldridTexture.CreateFromRgbaBytes(device, [0, 0, 0, 255], 1, 1);
            var sampler = SamplerDescription.Point;
            sampler.AddressModeU = sampler.AddressModeV = sampler.AddressModeW = SamplerAddressMode.Wrap;
            _pointSampler = factory.CreateSampler(sampler);
            sampler.Filter = SamplerFilter.MinLinear_MagLinear_MipPoint;
            _linearSampler = factory.CreateSampler(sampler);
            _shadowSampler = factory.CreateSampler(new SamplerDescription(
                SamplerAddressMode.Border, SamplerAddressMode.Border, SamplerAddressMode.Border,
                SamplerFilter.MinPoint_MagPoint_MipPoint, null, 0, 0, 0, 0, SamplerBorderColor.OpaqueWhite));
            InitializeNativeScenePass();
        }
        catch
        {
            _shadowSampler?.Dispose();
            _linearSampler?.Dispose();
            _pointSampler?.Dispose();
            _black?.Dispose();
            _white?.Dispose();
            if (_shaders != null)
                foreach (var shader in _shaders) shader.Dispose();
            _layout.Dispose();
            _frameFence?.Dispose();
            _commands.Dispose();
            throw;
        }
    }

    public void BeginFrame(uint width, uint height, mat4 view, mat4 projection, Vector4 clearColor, bool wireframe = false,
        in FillLightUniforms fillLights = default, Action? recordShadowMaps = null, bool hdr = false)
        => BeginFrame(View.Main, width, height, view, projection, clearColor, wireframe, fillLights, recordShadowMaps, hdr);

    internal void BeginFrame(View output, uint width, uint height, mat4 view, mat4 projection, Vector4 clearColor, bool wireframe,
        in FillLightUniforms fillLights, Action? recordShadowMaps, bool hdr, bool auxiliaryAttachments = true,
        bool fastPreview = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_recording) throw new InvalidOperationException("EndFrame must complete before BeginFrame.");
        CompleteSubmission();
        TrimMaterialResources();
        _view = output;
        _seenStaticGeometry.Clear();
        _updatedDynamicGeometry.Clear();
        if (output == View.Main) _completedMain = null;
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var colorFormat = hdr ? Veldrid.PixelFormat.R16_G16_B16_A16_Float : Veldrid.PixelFormat.R8_G8_B8_A8_UNorm;
        if (_target == null || _target.Width != width || _target.Height != height || _target.ColorFormat != colorFormat ||
            (_target.ColorTextures.Count > 1) != auxiliaryAttachments)
        {
            _target?.Dispose();
            _targets[(int)_view] = new VeldridFramebuffer(_device, width, height, colorFormat: colorFormat,
                depthFormat: Veldrid.PixelFormat.R32_Float,
                additionalColorFormats: auxiliaryAttachments ?
                [
                    Veldrid.PixelFormat.R16_G16_B16_A16_Float,
                    Veldrid.PixelFormat.R16_G16_B16_A16_Float,
                    Veldrid.PixelFormat.R16_G16_B16_A16_Float
                ] : []);
        }
        _viewProjection = projection * view;
        _viewMatrix = view;
        _cameraPosition = (view.Inverse * new vec4(0, 0, 0, 1)).xyz;
        _wireframe = wireframe;
        _writeAuxiliaryAttachments = auxiliaryAttachments;
        _fastPreview = fastPreview;
        _lastMaterialUniformMesh = null;
        _hasDraws = false;
        if (Mesh.AnimatedTextureTimelineTimeSeconds == null && Mesh.AdvanceAnimatedTextures)
            _animationTime += Mesh.DeltaTime * Mesh.AnimatedTextureSpeedScale;
        _commands.Begin();
        _recording = true;
        _nativeScenePass?.ClearUniforms();
        _nativeFastPreviewPass?.ClearUniforms();
        _hasDirectionalShadow = _hasFillShadow = false;
        _pointShadowCount = 0;
        recordShadowMaps?.Invoke();
        ReleaseInactiveShadowMaps();
        UpdateNativeSceneData(fillLights);
        if (_nativeScenePass is { } scenePass) BindSceneFrameState(scenePass);
        if (_nativeFastPreviewPass is { } fastPreviewPass) BindSceneFrameState(fastPreviewPass);
        _commands.SetFramebuffer(_target!.Framebuffer);
        _commands.SetFullViewports();
        _commands.SetFullScissorRects();
        _commands.ClearColorTarget(0, new RgbaFloat(clearColor.X, clearColor.Y, clearColor.Z, clearColor.W));
        for (int attachment = 1; attachment < _target.ColorTextures.Count; attachment++)
            _commands.ClearColorTarget((uint)attachment, RgbaFloat.Clear);
        _commands.ClearDepthStencil(1f);
    }

    /// <summary>Records triangles in caller order; translucent surfaces test depth without writing it.</summary>
    public void Draw(Mesh mesh, mat4 model, bool forceUnshaded = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_recording) throw new InvalidOperationException("BeginFrame must be called before Draw.");
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.PickOnly || mesh.Vertices.Count == 0 || mesh.Alpha <= 0) return;
        if (_nativeScenePass != null)
        {
            if (UsesMaterialPass(mesh)) DrawMaterialScene(mesh, model, forceUnshaded);
            else DrawNativeScene(mesh, model, forceUnshaded);
            return;
        }
        var gpuMesh = GetDrawGeometry(mesh);
        bool hasUvs = mesh.TexCoords.Count == mesh.Vertices.Count;
        var texture = hasUvs ? ImportTexture(mesh.TextureId) : _white;
        var mask = hasUvs ? ImportTexture(mesh.AlphaMaskTextureId) : _white;
        bool useNormalTexture = hasUvs && mesh.NormalEnabled && mesh.NormalTexture != 0;
        bool useEmissionTexture = hasUvs && mesh.EmissionTexture != 0;
        var normalTexture = useNormalTexture ? ImportTexture(mesh.NormalTexture) : _white;
        var emissionTexture = useEmissionTexture ? ImportTexture(mesh.EmissionTexture) : _white;
        float scaleV = 1, offsetV = 0;
        if (!string.IsNullOrEmpty(mesh.AnimationKey) &&
            TerrainAtlas.AnimatedTextures.TryGetValue(mesh.AnimationKey, out var animation) &&
            animation.Frames.Length > 0 && animation.TotalFrames > 0 && animation.FrameTime > 0)
        {
            double animationTime = Mesh.AnimatedTextureTimelineTimeSeconds is { } timelineTime
                ? timelineTime * Mesh.AnimatedTextureSpeedScale
                : _animationTime;
            int frameIndex = Mesh.GetAnimatedTextureFrameIndex(animation, animationTime);
            scaleV = 1f / animation.TotalFrames;
            offsetV = frameIndex * scaleV;
        }
        var data = new DrawUniforms
        {
            Mvp = _viewProjection * model,
            NormalMatrix = MathF.Abs(model.Determinant) > 1e-12f ? model.Inverse.Transposed : mat4.Identity,
            Model = model,
            Albedo = new vec4(mesh.RenderAlbedo, mesh.Alpha),
            Blend = mesh.BlendColor,
            Mix = mesh.MixColor,
            MultiplyHsv = new vec4(mesh.ColorAdjustments.MultiplyHsv, 0f),
            AddRgb = new vec4(mesh.ColorAdjustments.AddRgb, 0f),
            AddHsv = new vec4(mesh.ColorAdjustments.AddHsv, 0f),
            SubtractRgb = new vec4(mesh.ColorAdjustments.SubtractRgb, 0f),
            SubtractHsv = new vec4(mesh.ColorAdjustments.SubtractHsv, 0f),
            SunLightColor = new vec4(Mesh.GlobalSunFillLightColor * Mesh.GlobalSunFillLightStrength, 0f),
            SunLightDirection = new vec4(Mesh.GlobalSunFillLightDirection, 0f),
            MoonLightColor = new vec4(Mesh.GlobalMoonFillLightColor * Mesh.GlobalMoonFillLightStrength, 0f),
            MoonLightDirection = new vec4(Mesh.GlobalMoonFillLightDirection, 0f),
            FogColorDistance = new vec4(Mesh.FogColor, Mesh.FogDistance),
            FogFadeHeight = new vec4(Mesh.FogFadeSize, Mesh.FogHeight, 0f, 0f),
            HeightFogColorSize = new vec4(Mesh.HeightFogColor, Mesh.HeightFogSize),
            HeightFogOffsetOptions = new vec4(
                Mesh.HeightFogOffset,
                Mesh.HeightFogEnabled ? 1f : 0f,
                0f,
                Mesh.FogEnabled && mesh.IncludeInFog ? 1f : 0f),
            CameraPositionPointLights = new vec4(_cameraPosition,
                forceUnshaded || mesh.Unlit ? 0 : Math.Min(Mesh.PointLights.Count, MaxPointLights)),
            Emission = new vec4(mesh.EmissionEnabled && !mesh.EmissionIndirectOnly
                ? mesh.EmissionColor * Math.Max(mesh.EmissionEnergy, 0f) : vec3.Zero, 0),
            Ambient = new vec4(Mesh.GlobalAmbientColor * Mesh.GlobalAmbientStrength, 0),
            LightColor = new vec4(Mesh.GlobalFillLightColor * Mesh.GlobalFillLightStrength, 0),
            LightDirection = new vec4(1, 1, 1, 0),
            Options = new vec4(forceUnshaded || mesh.Unlit ? 1 : 0,
                _device.IsDepthRangeZeroToOne ? 1 : 0, VeldridFullscreenPass.FlipClipY(_device) ? -1 : 1,
                mesh.BlendMode is MaterialBlendMode.Multiply or MaterialBlendMode.Screen ? 1 : 0),
            MapOptions = new vec4(useNormalTexture ? 1 : 0, useEmissionTexture ? 1 : 0,
                mesh.AlphaMode == MaterialAlphaMode.Clip ? 1 : 0, mesh.AlphaClipThreshold),
            WindParameters = Mesh.Wind.Parameters,
            WindOptions = new vec4(Mesh.Wind.Heading, mesh.WindKind, mesh.WindActive ? 1f : 0f),
            PortalOptions = new vec4(mesh.EndPortalSurface ? 1 : 0, Mesh.EffectTime, 0, 0),
            PortalCamera = new vec4(_cameraPosition, 0),
            UvTransform = new vec4(mesh.TextureOffset.x, mesh.TextureOffset.y, mesh.TextureRepeat.x, mesh.TextureRepeat.y),
            UvAnimationMirror = new vec4(scaleV, offsetV, mesh.TextureMirror.x ? 1f : 0f, mesh.TextureMirror.y ? 1f : 0f)
        };
        var uniform = _device.ResourceFactory.CreateBuffer(new BufferDescription(
            (uint)Marshal.SizeOf<DrawUniforms>(), BufferUsage.UniformBuffer));
        _frameResources.Add(uniform);
        _device.UpdateBuffer(uniform, 0, ref data);
        var pointLights = new PointLightUniform[Math.Max(1, Math.Min(Mesh.PointLights.Count, MaxPointLights))];
        for (int i = 0; i < pointLights.Length && i < Mesh.PointLights.Count; i++)
        {
            var light = Mesh.PointLights[i];
            pointLights[i] = new PointLightUniform
            {
                PositionRange = new vec4(light.pos, light.range),
                ColorEnergy = new vec4(light.color, light.energy),
                DirectionOuterCos = new vec4(light.direction, light.spotCosOuterAngle),
                IndirectInnerSpecular = new vec4(light.indirectEnergy, light.spotCosInnerAngle, light.specular, 0f)
            };
        }
        var pointLightBuffer = _device.ResourceFactory.CreateBuffer(new BufferDescription(
            (uint)(pointLights.Length * Marshal.SizeOf<PointLightUniform>()),
            BufferUsage.StructuredBufferReadOnly | BufferUsage.Dynamic,
            (uint)Marshal.SizeOf<PointLightUniform>()));
        _frameResources.Add(pointLightBuffer);
        _device.UpdateBuffer(pointLightBuffer, 0, pointLights);
        var set = _device.ResourceFactory.CreateResourceSet(new ResourceSetDescription(
            _layout, uniform, texture.TextureView, mask.TextureView, normalTexture.TextureView,
            emissionTexture.TextureView, mesh.BlurTexture ? _linearSampler : _pointSampler, pointLightBuffer));
        _frameResources.Add(set);
        FrameProfiler.Shared.Count(ProfileCounter.PointLightsUploaded,
            forceUnshaded || mesh.Unlit ? 0 : Math.Min(Mesh.PointLights.Count, MaxPointLights));
        FaceCullMode cull = mesh.DoubleSided ? FaceCullMode.None : mesh.CullFrontFaces ? FaceCullMode.Front : FaceCullMode.Back;
        bool alphaClip = mesh.AlphaMode == MaterialAlphaMode.Clip;
        var key = (_wireframe, mesh.DepthTestDisabled, mesh.DepthWriteDisabled, cull, alphaClip,
            mesh.BlendMode, mesh.RequiresTranslucentPass);
        if (!_pipelines.TryGetValue(key, out var pipeline))
        {
            var (sourceColor, destinationColor, colorFunction) = mesh.BlendMode switch
            {
                MaterialBlendMode.Add => (BlendFactor.SourceAlpha, BlendFactor.One, BlendFunction.Add),
                MaterialBlendMode.Subtract => (BlendFactor.SourceAlpha, BlendFactor.One, BlendFunction.ReverseSubtract),
                // These modes receive premultiplied RGB from the fragment shader.
                MaterialBlendMode.Multiply => (BlendFactor.DestinationColor, BlendFactor.InverseSourceAlpha, BlendFunction.Add),
                MaterialBlendMode.Screen => (BlendFactor.InverseDestinationColor, BlendFactor.One, BlendFunction.Add),
                _ => (alphaClip ? BlendFactor.One : BlendFactor.SourceAlpha,
                    alphaClip ? BlendFactor.Zero : BlendFactor.InverseSourceAlpha, BlendFunction.Add)
            };
            var blend = new BlendAttachmentDescription(true,
                sourceColor, destinationColor, colorFunction,
                BlendFactor.One,
                alphaClip ? BlendFactor.Zero : BlendFactor.InverseSourceAlpha, BlendFunction.Add);
            var blendAttachments = new BlendAttachmentDescription[_target!.Framebuffer.OutputDescription.ColorAttachments.Length];
            Array.Fill(blendAttachments, BlendAttachmentDescription.OverrideBlend);
            blendAttachments[0] = blend;
            pipeline = _device.ResourceFactory.CreateGraphicsPipeline(new GraphicsPipelineDescription
            {
                BlendState = new BlendStateDescription(RgbaFloat.Black, blendAttachments),
                DepthStencilState = new DepthStencilStateDescription(!mesh.DepthTestDisabled,
                    !mesh.DepthTestDisabled && !mesh.DepthWriteDisabled && !mesh.RequiresTranslucentPass,
                    ComparisonKind.Less),
                RasterizerState = new RasterizerStateDescription(cull,
                    _wireframe ? PolygonFillMode.Wireframe : PolygonFillMode.Solid,
                    // Targets are stored bottom row first, which mirrors the rasterized picture on Direct3D/Vulkan.
                    VeldridFullscreenPass.FlipClipY(_device) ? FrontFace.Clockwise : FrontFace.CounterClockwise, true, false),
                PrimitiveTopology = PrimitiveTopology.TriangleList,
                ResourceLayouts = [_layout],
                ShaderSet = new ShaderSetDescription([VeldridVertex.LayoutDescription], _shaders),
                Outputs = _target!.Framebuffer.OutputDescription
            });
            _pipelines.Add(key, pipeline);
        }
        _commands.SetPipeline(pipeline);
        _commands.SetGraphicsResourceSet(0, set);
        gpuMesh.Draw(_commands);
        _hasDraws = true;
    }

    internal static bool CanCacheGeometry(Mesh mesh) =>
        mesh.Vertices.Count >= 3 && !mesh.HasClothGeometry && !mesh.IsSkinned &&
        mesh.ShapeKeys.All(key => key.Weight == 0);

    internal static BendGeometryKey? GetBendGeometryKey(Mesh mesh) =>
        mesh.GpuBend is { Angle.LengthSqr: > 0 } bend ? BendGeometryKey.From(bend) : null;

    private VeldridMesh GetDynamicGpuMesh(Mesh mesh)
    {
        if (!_dynamicGeometry.TryGetValue(mesh, out var gpuMesh))
            _dynamicGeometry.Add(mesh, gpuMesh = new VeldridMesh());
        if (!_updatedDynamicGeometry.Add(mesh)) return gpuMesh;
        // BeginFrame waited for the previous submission. Each evaluated mesh is uploaded once,
        // then shared by all shadow faces, the scene and overlays in this submission.
        int vertexCount = mesh.Vertices.Count;
        VeldridVertex[] vertices = ArrayPool<VeldridVertex>.Shared.Rent(vertexCount);
        try
        {
            var usedVertices = vertices.AsSpan(0, vertexCount);
            BuildVertices(mesh, usedVertices);
            if (mesh.Indices is { } indices)
                foreach (uint index in indices)
                    if (index >= vertexCount) throw new ArgumentException("Mesh index exceeds vertex count.", nameof(mesh));
            gpuMesh.UpdateDynamic(_device, usedVertices, mesh.Indices);
            DynamicGeometryUploads++;
            return gpuMesh;
        }
        finally
        {
            ArrayPool<VeldridVertex>.Shared.Return(vertices);
        }
    }

    private VeldridMesh CreateGpuMesh(Mesh mesh, ReadOnlySpan<VeldridVertex> vertices)
    {
        var gpuMesh = new VeldridMesh();
        gpuMesh.UploadVertices(_device, vertices);
        if (mesh.Indices is { Length: > 0 })
        {
            foreach (uint index in mesh.Indices)
                if (index >= vertices.Length) throw new ArgumentException("Mesh index exceeds vertex count.", nameof(mesh));
            gpuMesh.UploadIndices(_device, mesh.Indices);
        }
        return gpuMesh;
    }

    internal static VeldridVertex[] BuildVertices(Mesh mesh)
        => BuildVerticesCore(mesh, false);

    internal static void BuildVertices(Mesh mesh, Span<VeldridVertex> destination)
        => BuildVerticesCore(mesh, false, destination);

    internal static VeldridVertex[] BuildClothRestVertices(Mesh mesh)
        => BuildVerticesCore(mesh, true);

    private static VeldridVertex[] BuildVerticesCore(Mesh mesh, bool sourceGeometry)
    {
        var vertices = new VeldridVertex[mesh.Vertices.Count];
        BuildVerticesCore(mesh, sourceGeometry, vertices);
        return vertices;
    }

    private static void BuildVerticesCore(Mesh mesh, bool sourceGeometry, Span<VeldridVertex> vertices)
    {
        if (vertices.Length < mesh.Vertices.Count)
            throw new ArgumentException("Destination is smaller than the mesh vertex count.", nameof(vertices));
        vertices = vertices[..mesh.Vertices.Count];
        int vertexCount = vertices.Length;
        bool morph = mesh.ShapeKeys.Any(key => key.Weight != 0 && key.Deltas.Length >= vertexCount * 3);
        for (int i = 0; i < vertices.Length; i++)
        {
            vec3 position = sourceGeometry ? mesh.Vertices[i] : mesh.RenderVertices[i];
            if (morph)
                foreach (var key in mesh.ShapeKeys)
                    if (key.Weight != 0 && key.Deltas.Length >= vertices.Length * 3)
                        position += key.Weight * new vec3(key.Deltas[i * 3], key.Deltas[i * 3 + 1], key.Deltas[i * 3 + 2]);
            vec2 uv = mesh.TexCoords.Count == vertices.Length ? mesh.TexCoords[i] : vec2.Zero;
            vertices[i] = new VeldridVertex
            {
                Position = position,
                Normal = sourceGeometry
                    ? (mesh.Normals.Count == vertices.Length ? mesh.Normals[i] : vec3.UnitY)
                    : (mesh.RenderNormals.Count == vertices.Length ? mesh.RenderNormals[i] : vec3.UnitY),
                TexCoord = uv,
                BoneIndices = new ivec4(-1, -1, -1, -1),
                InstanceM0 = new vec4(1, 0, 0, 0),
                InstanceM1 = new vec4(0, 1, 0, 0),
                InstanceM2 = new vec4(0, 0, 1, 0),
                InstanceM3 = new vec4(0, 0, 0, 1),
                BendSourceSegmentPosition = mesh.BendSourceSegmentPositions.Count == vertices.Length
                    ? mesh.BendSourceSegmentPositions[i] : 0f
            };
        }
        if (morph || mesh.Normals.Count != vertices.Length)
        {
            var normals = new vec3[vertices.Length];
            int count = mesh.Indices is { Length: > 0 } ? mesh.Indices.Length : vertices.Length;
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = mesh.Indices is { Length: > 0 } ? checked((int)mesh.Indices[i]) : i;
                int b = mesh.Indices is { Length: > 0 } ? checked((int)mesh.Indices[i + 1]) : i + 1;
                int c = mesh.Indices is { Length: > 0 } ? checked((int)mesh.Indices[i + 2]) : i + 2;
                if ((uint)a >= vertices.Length || (uint)b >= vertices.Length || (uint)c >= vertices.Length)
                    throw new ArgumentException("Mesh index exceeds vertex count.", nameof(mesh));
                vec3 normal = vec3.Cross(vertices[b].Position - vertices[a].Position, vertices[c].Position - vertices[a].Position);
                normals[a] += normal; normals[b] += normal; normals[c] += normal;
            }
            for (int i = 0; i < vertices.Length; i++)
                if (normals[i].LengthSqr > 1e-12f) vertices[i].Normal = normals[i].Normalized;
        }
        for (int i = 0; i < vertices.Length; i++)
        {
            ref var vertex = ref vertices[i];
            if ((sourceGeometry || !mesh.HasClothGeometry) && mesh.GpuBend is { } bend && bend.Angle.LengthSqr > 0)
            {
                vec3 local = vertex.Position - bend.ShapePosition;
                vec3 source = (bend.InverseShapeTransform * new vec4(local, 1)).xyz;
                float segment = mesh.BendSourceSegmentPositions.Count == vertices.Length
                    ? mesh.BendSourceSegmentPositions[i]
                    : source[bend.SegmentAxis] - bend.AxisStart;
                float weight = segment < bend.BendStart ? 0 : segment >= bend.BendEnd ? 1 :
                    1 - (bend.BendEnd - segment) / bend.BendSize;
                if (bend.InvertWeight) weight = 1 - weight;
                vec3 angle = bend.Sharp ? bend.Angle * weight : BendHelper.GetBendVector(bend.Angle, weight);
                bool initial = MathF.Abs(segment) <= Math.Max(1e-7f, MathF.Abs(bend.AxisStart) * 1e-6f);
                vec3 scale = new(1 + (!bend.Plane && !initial ? weight * 0.005f : 0));
                if (bend.Sharp && (!bend.Plane || bend.ExtrudedPlane || initial) && bend.ScaleCorrectionAxis >= 0 && segment > bend.BendStart && segment < bend.BendEnd)
                {
                    float triangle = (weight <= 0.5f ? weight : 1 - weight) * 2;
                    float degrees = MathF.Abs(bend.Angle[bend.ScaleCorrectionAxis]);
                    if (degrees > 90) degrees = 180 - degrees;
                    float correction = MathF.Pow(triangle * Math.Clamp(degrees / 90, 0, 1), 3) / 2.5f;
                    for (int axis = 0; axis < 3; axis++)
                        if (axis != bend.ScaleCorrectionAxis) scale[axis] += correction;
                }
                mat4 rotation = mat4.RotateY(BendHelper.DegToRad(angle.y)) *
                    mat4.RotateX(BendHelper.DegToRad(angle.x)) * mat4.RotateZ(BendHelper.DegToRad(angle.z));
                vertex.Position = bend.Pivot + (rotation * new vec4(scale * (local - bend.Pivot), 0)).xyz + bend.ShapePosition;
                vertex.Normal = (rotation * new vec4(scale * vertex.Normal, 0)).xyz.Normalized;
            }
            if (mesh.IsSkinned && mesh.BoneWeights.Count == vertices.Length && mesh.BoneMatrices is { Count: > 0 } bones)
            {
                vec4 position = vec4.Zero, normal = vec4.Zero;
                float total = 0;
                for (int j = 0; j < 4; j++)
                {
                    int bone = mesh.BoneIndices[i][j];
                    float weight = mesh.BoneWeights[i][j];
                    if (bone < 0 || bone >= bones.Count || weight <= 0) continue;
                    position += weight * (bones[bone] * new vec4(vertex.Position, 1));
                    normal += weight * (bones[bone] * new vec4(vertex.Normal, 0));
                    total += weight;
                }
                if (total > 0) { vertex.Position = position.xyz / total; vertex.Normal = normal.xyz; }
            }
        }
    }

    /// <summary>A 1x1 opaque white texture.</summary>
    public VeldridTexture WhiteTexture => _white;

    /// <summary>A 1x1 opaque black texture: what OpenGL samples from texture zero or an incomplete texture.</summary>
    public VeldridTexture BlackTexture => _black;

    /// <summary>
    /// Imports an OpenGL texture once and keeps it across frames, for static images such as the sky and background.
    /// The cached copy is replaced when <paramref name="glTexture"/> or <paramref name="revision"/> changes, so the
    /// owner must bump the revision whenever it replaces the texture's pixels. Texture zero yields <see cref="BlackTexture"/>,
    /// matching what OpenGL samples from an unbound texture.
    /// </summary>
    public VeldridTexture ImportPersistentTexture(string slot, uint glTexture, int revision)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (glTexture == 0) return _black;
        if (_assets != null && _assets.TryResolve(glTexture, out var owned, out _)) return owned;
        if (_persistentTextures.TryGetValue(slot, out var cached))
        {
            if (cached.GlTexture == glTexture && cached.Revision == revision) return cached.Texture;
            cached.Texture.Dispose();
            _persistentTextures.Remove(slot);
        }
        var (pixels, width, height, _) = GlTextureBridge.Read(_gl, glTexture);
        LegacyTextureImports++;
        var texture = VeldridTexture.CreateFromRgbaBytes(_device, pixels, width, height);
        _persistentTextures[slot] = (glTexture, revision, texture);
        return texture;
    }

    /// <summary>
    /// Draws a full-target pass into the scene image ahead of any geometry (sky, background image). Depth is untouched,
    /// so the scene draws over the result exactly as it does over the OpenGL backdrop.
    /// </summary>
    public void DrawBackdrop(VeldridFullscreenPass pass, VeldridFullscreenPass.BlendMode blend, DeviceBuffer vertexBuffer, uint vertexCount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_recording) throw new InvalidOperationException("BeginFrame must be called before DrawBackdrop.");
        pass.Draw(_commands, _target!.Framebuffer, blend, vertexBuffer, vertexCount, writeAuxiliaryAttachments: false);
        _hasDraws = true;
    }

    internal void ApplyAmbientOcclusion(VeldridPostProcessor processor, PropertiesPanel? settings,
        float near, float far, bool occlusionOnly)
    {
        if (!_recording) throw new InvalidOperationException("Ambient occlusion requires an active scene frame.");
        EnsureSceneCleared();
        processor.ActiveView = _view;
        VeldridSceneEffects.DrawAmbientOcclusion(processor, _commands, _target!, settings, near, far, occlusionOnly);
    }

    private void EnsureSceneCleared()
    {
        if (_hasDraws) return;
        // Vulkan defers attachment clears until a render pass starts. An incomplete
        // triangle starts that pass without generating fragments or allocating GL resources.
        using var clearMesh = new Mesh(_gl) { DoubleSided = true, Unlit = true };
        clearMesh.Vertices.Add(vec3.Zero);
        Draw(clearMesh, mat4.Identity, forceUnshaded: true);
    }

    private VeldridTexture ImportTexture(uint id) => ImportTexture(id, out _);

    private VeldridTexture ImportTexture(uint id, out bool linear)
    {
        linear = false;
        if (id == 0) return _white;
        if (_assets != null && _assets.TryResolve(id, out var owned, out linear)) return owned;
        if (_textures.TryGetValue(id, out var existing))
        {
            linear = existing.Linear;
            return existing.Texture;
        }
        var (pixels, width, height, glLinear) = GlTextureBridge.Read(_gl, id);
        LegacyTextureImports++;
        var texture = VeldridTexture.CreateFromRgbaBytes(_device, pixels, width, height);
        linear = glLinear;
        _textures.Add(id, (texture, linear));
        _frameResources.Add(texture);
        return texture;
    }

    /// <summary>
    /// Finishes the frame, runs optional camera effects natively and copies the result into an existing
    /// OpenGL texture of the same size.
    /// </summary>
    /// <param name="destinationGlTexture">OpenGL texture that receives the final image.</param>
    /// <param name="postProcessor">Owner of the effect passes; required when <paramref name="effects"/> is not empty.</param>
    /// <param name="effects">Effects applied in order to the finished scene.</param>
    /// <param name="overlays">Depth-disabled editor meshes drawn after scene and camera effects.</param>
    public void EndFrame(uint destinationGlTexture, VeldridPostProcessor? postProcessor = null,
        IReadOnlyList<IVeldridPostEffect>? effects = null, IReadOnlyList<(mat4 Model, Mesh Mesh)>? overlays = null)
        => FinishFrame(destinationGlTexture, postProcessor, effects, overlays);

    /// <summary>The returned view is borrowed until this destination's next BeginFrame or renderer disposal.</summary>
    internal TextureView EndFrameNative(VeldridPostProcessor? postProcessor = null, IReadOnlyList<IVeldridPostEffect>? effects = null,
        IReadOnlyList<(mat4 Model, Mesh Mesh)>? overlays = null) => FinishFrame(null, postProcessor, effects, overlays).ColorTextureView;

    internal VeldridFramebuffer FinishFrame(uint? destinationGlTexture, VeldridPostProcessor? postProcessor,
        IReadOnlyList<IVeldridPostEffect>? effects, IReadOnlyList<(mat4 Model, Mesh Mesh)>? overlays,
        Action<VeldridFramebuffer>? drawEditor = null, VeldridTextureAssets.CameraFeed? feed = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_recording) throw new InvalidOperationException("BeginFrame must be called before EndFrame.");
        if (effects is { Count: > 0 } && postProcessor == null)
            throw new ArgumentException("A post processor is required to run effects.", nameof(postProcessor));
        VeldridFramebuffer final;
        try
        {
            EnsureSceneCleared();
            if (postProcessor != null) postProcessor.ActiveView = _view;
            final = effects is { Count: > 0 } ? postProcessor!.Run(_commands, _target!, effects) : _target!;
            if (overlays != null)
                foreach (var (model, mesh) in overlays)
                {
                    if (!mesh.DepthTestDisabled)
                        throw new ArgumentException("Editor overlays must have depth testing disabled.", nameof(overlays));
                    if (!mesh.PickOnly && mesh.Vertices.Count > 0 && mesh.Alpha > 0)
                        DrawNativeScene(mesh, model, true, final.ColorOnlyFramebuffer);
                }
            drawEditor?.Invoke(final);
            if (feed != null)
            {
                if (final.ColorFormat == feed.Image.DeviceTexture.Format)
                    _commands.CopyTexture(final.ColorTexture, feed.Image.DeviceTexture);
                else
                {
                    // Like the GL blit, convert the display-encoded HDR result to the stable RGBA8 screen texture.
                    var copy = postProcessor!.GetPass("nuxt_composite.frag");
                    copy.SetTexture("uNuxT", final.ColorTextureView, postProcessor.PointClamp);
                    copy.Set("uOutputSize", new vec2(final.Width, final.Height));
                    copy.Draw(_commands, feed.Framebuffer);
                }
            }
            if (_view == View.Export)
            {
                if (final.ColorFormat != Veldrid.PixelFormat.R8_G8_B8_A8_UNorm)
                {
                    var bytes = postProcessor!.GetScratchTarget(9, final.Width, final.Height, Veldrid.PixelFormat.R8_G8_B8_A8_UNorm);
                    var copy = postProcessor.GetPass("nuxt_composite.frag");
                    copy.SetTexture("uNuxT", final.ColorTextureView, postProcessor.PointClamp);
                    copy.Set("uOutputSize", new vec2(final.Width, final.Height));
                    copy.Draw(_commands, bytes.Framebuffer);
                    final = bytes;
                }
                Stage(_commands, final.ColorTexture);
            }
            else if (destinationGlTexture.HasValue) Stage(_commands, final.ColorTexture);
            _commands.End();
            _recording = false;
            _device.SubmitCommands(_commands, _frameFence);
            _submittedProcessor = postProcessor;
            _submitted = true;
            if (_view == View.Main) _completedMain = final;
            else if (_view == View.Preview) CameraPreviewsRendered++;
            else if (_view == View.Export) ExportView = final.ColorTextureView;
            if (feed != null)
            {
                feed.Latest = VeldridTextureAssets.CameraFeed.Writer.Veldrid;
                CameraFeedsRendered++;
            }
        }
        catch
        {
            if (_recording) { _commands.End(); _recording = false; }
            throw;
        }
        if (destinationGlTexture.HasValue)
        {
            CompleteSubmission();
            UploadStaged(destinationGlTexture.Value);
            SceneReadbacks++;
        }
        return final;
    }

    private void CompleteSubmission()
    {
        if (!_submitted) return;
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridFenceWait))
            _device.WaitForFence(_frameFence);
        _device.ResetFence(_frameFence);
        _submitted = false;
        _submittedProcessor?.ReleaseFrame();
        _submittedProcessor = null;
        _nativeScenePass?.ReleaseFrame();
        _nativeFastPreviewPass?.ReleaseFrame();
        ReleaseMaterialFrame();
        _directionalCasters?.ReleaseFrame();
        _pointCasters?.ReleaseFrame();
        ReleaseEditorOverlayFrame();
        ReleaseFrame();
        _assets?.ReleaseRetired();
    }

    internal void CopyCompletedFrameToGl(uint texture)
    {
        if (_completedMain == null) throw new InvalidOperationException("No completed main viewport to capture.");
        CopyTextureToGl(_completedMain.ColorTexture, texture);
        SceneReadbacks++;
    }

    internal unsafe byte[] ReadExport(bool rgba)
    {
        if (_view != View.Export || !_submitted || _staging == null)
            throw new InvalidOperationException("No completed Veldrid export frame.");
        CompleteSubmission();
        int width = checked((int)_staging.Width), height = checked((int)_staging.Height), channels = rgba ? 4 : 3;
        var result = new byte[checked(width * height * channels)];
        var mapped = _device.Map(_staging, MapMode.Read);
        try
        {
            for (int y = 0; y < height; y++)
            {
                var src = new ReadOnlySpan<byte>((byte*)mapped.Data + (height - 1 - y) * mapped.RowPitch, width * 4);
                var dst = result.AsSpan(y * width * channels, width * channels);
                if (rgba) src.CopyTo(dst);
                else for (int x = 0; x < width; x++) src.Slice(x * 4, 3).CopyTo(dst.Slice(x * 3, 3));
            }
        }
        finally { _device.Unmap(_staging); }
        ExportReadbacks++;
        return result;
    }

    internal void CopyTextureToGl(Veldrid.Texture source, uint texture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Also usable during error recovery when the scene command list cannot be reused.
        using var copy = _device.ResourceFactory.CreateCommandList();
        copy.Begin();
        Stage(copy, source);
        copy.End();
        _device.SubmitCommands(copy);
        _device.WaitForIdle();
        UploadStaged(texture);
    }

    private void Stage(CommandList commands, Veldrid.Texture source)
    {
        if (_staging == null || _staging.Width != source.Width || _staging.Height != source.Height || _staging.Format != source.Format)
        {
            _staging?.Dispose();
            _staging = _device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(source.Width, source.Height,
                1, 1, source.Format, TextureUsage.Staging));
        }
        commands.CopyTexture(source, _staging);
    }

    private void UploadStaged(uint destination)
    {
        var staging = _staging!;
        int size = checked((int)(staging.Width * staging.Height) *
            (staging.Format == Veldrid.PixelFormat.R16_G16_B16_A16_Float ? 8 : 4));
        if (_pixels.Length != size) _pixels = new byte[size];
        var mapped = _device.Map(staging, MapMode.Read);
        try
        {
            int rowBytes = _pixels.Length / (int)staging.Height;
            for (uint y = 0; y < staging.Height; y++)
                Marshal.Copy(IntPtr.Add(mapped.Data, checked((int)(y * mapped.RowPitch))),
                    _pixels, checked((int)y * rowBytes), rowBytes);
        }
        finally { _device.Unmap(staging); }
        GlTextureBridge.Write(_gl, destination, staging.Width, staging.Height, _pixels,
            staging.Format == Veldrid.PixelFormat.R16_G16_B16_A16_Float ? GLEnum.HalfFloat : GLEnum.UnsignedByte);
    }

    private void ReleaseTransientResources()
    {
        for (int i = _frameResources.Count - 1; i >= 0; i--) _frameResources[i].Dispose();
        _frameResources.Clear();
        _textures.Clear();
    }

    private void ReleaseFrame()
    {
        ReleaseTransientResources();
        foreach (var mesh in _staticGeometry.Keys.Where(mesh =>
            !_geometryByView[0].Contains(mesh) && !_geometryByView[1].Contains(mesh) &&
            !_geometryByView[2].Contains(mesh) && !_geometryByView[3].Contains(mesh)).ToArray())
        {
            _staticGeometry[mesh].Mesh.Dispose();
            _staticGeometry.Remove(mesh);
            _staticGeometryBendKeys.Remove(mesh);
        }
        foreach (var mesh in _dynamicGeometry.Keys.Where(mesh =>
            !_geometryByView[0].Contains(mesh) && !_geometryByView[1].Contains(mesh) &&
            !_geometryByView[2].Contains(mesh) && !_geometryByView[3].Contains(mesh)).ToArray())
        {
            _dynamicGeometry[mesh].Dispose();
            _dynamicGeometry.Remove(mesh);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_recording) { _commands.End(); _recording = false; }
        _device.WaitForIdle();
        CompleteSubmission();
        _nuxt?.Dispose();
        DisposeNativeScenePass();
        DisposeMaterialResources();
        DisposeEditorOverlays();
        _pickPass?.Dispose();
        _focusPass?.Dispose();
        _pickTile?.Dispose();
        _pickStaging?.Dispose();
        _directionalCasters?.Dispose();
        _pointCasters?.Dispose();
        _directionalShadow?.Dispose();
        _fillShadow?.Dispose();
        foreach (var shadow in _pointShadows) shadow?.Dispose();
        _shadowSampler.Dispose();
        _frameFence.Dispose();
        _commands.Dispose();
        ReleaseFrame();
        foreach (var cached in _staticGeometry.Values) cached.Mesh.Dispose();
        _staticGeometry.Clear();
        _staticGeometryBendKeys.Clear();
        foreach (var geometry in _dynamicGeometry.Values) geometry.Dispose();
        _dynamicGeometry.Clear();
        foreach (var pipeline in _pipelines.Values) pipeline.Dispose();
        foreach (var persistent in _persistentTextures.Values) persistent.Texture.Dispose();
        _persistentTextures.Clear();
        foreach (var shader in _shaders) shader.Dispose();
        _layout.Dispose();
        _black.Dispose();
        _white.Dispose();
        _pointSampler.Dispose();
        _linearSampler.Dispose();
        _staging?.Dispose();
        foreach (var target in _targets) target?.Dispose();
    }
    internal static (string Vertex, string Fragment) RasterSources()
    {
        const string uniforms = """
            layout(set = 0, binding = 0) uniform DrawData {
                mat4 Mvp;
                mat4 NormalMatrix;
                mat4 Model;
                vec4 Albedo;
                vec4 Blend;
                vec4 Mix;
                vec4 Emission;
                vec4 Ambient;
                vec4 LightColor;
                vec4 LightDirection;
                vec4 Options;
                vec4 MapOptions;
                vec4 WindParameters;
                vec4 WindOptions;
                vec4 UvTransform;
                vec4 UvAnimationMirror;
                vec4 PortalOptions;
                vec4 PortalCamera;
                vec4 MultiplyHsv;
                vec4 AddRgb;
                vec4 AddHsv;
                vec4 SubtractRgb;
                vec4 SubtractHsv;
                vec4 SunLightColor;
                vec4 SunLightDirection;
                vec4 MoonLightColor;
                vec4 MoonLightDirection;
                vec4 FogColorDistance;
                vec4 FogFadeHeight;
                vec4 HeightFogColorSize;
                vec4 HeightFogOffsetOptions;
                vec4 CameraPositionPointLights;
            };
            """;
        string wind = """
            #define WIND_CUSTOM_UNIFORMS
            #define uWindEnabled (WindOptions.w > 0.5)
            #define uWindKind int(WindOptions.z)
            #define uWindParameters WindParameters
            #define uWindDirection WindOptions.xy
            #define uWindModel Model
            #define uWindInverseModel inverse(Model)

            """ + MineImatorSimplyRemade.core.mdl.Shader.LoadShaderSource("wind.glsl");
        string vertex = "#version 450\n" + uniforms + "\n" + wind + "\n" + """
            layout(location = 0) in vec3 Position;
            layout(location = 1) in vec3 Normal;
            layout(location = 2) in vec2 TexCoord;
            layout(location = 0) out vec3 vNormal;
            layout(location = 1) out vec2 vUv;
            layout(location = 2) out vec3 vWorldPosition;
            void main() {
                vec4 position = vec4(Position, 1.0);
                vec3 normal = windNormal(position, Normal, TexCoord);
                position = windPosition(position, TexCoord);
                gl_Position = Mvp * position;
                if (Options.y > 0.5) gl_Position.z = (gl_Position.z + gl_Position.w) * 0.5;
                gl_Position.y *= Options.z;
                vNormal = mat3(NormalMatrix) * normal;
                vNormal = length(vNormal) > 0.00001 ? normalize(vNormal) : vec3(0, 1, 0);
                vec2 uv = vec2(TexCoord.x, TexCoord.y * UvAnimationMirror.x + UvAnimationMirror.y);
                uv *= UvTransform.zw;
                if (UvAnimationMirror.z > 0.5) uv.x = abs(fract(uv.x * 0.5) * 2.0 - 1.0);
                if (UvAnimationMirror.w > 0.5) uv.y = abs(fract(uv.y * 0.5) * 2.0 - 1.0);
                vUv = uv + UvTransform.xy;
                vWorldPosition = (Model * position).xyz;
            }
            """;
        string fragment = "#version 450\n" + uniforms +
            MineImatorSimplyRemade.core.mdl.Shader.LoadShaderSource("material_colors.glsl") + "\n" +
            MineImatorSimplyRemade.core.mdl.Shader.LoadShaderSource("end_portal.glsl") + "\n" + """
            layout(set = 0, binding = 1) uniform texture2D AlbedoTexture;
            layout(set = 0, binding = 2) uniform texture2D AlphaTexture;
            layout(set = 0, binding = 3) uniform texture2D NormalTexture;
            layout(set = 0, binding = 4) uniform texture2D EmissionTexture;
            layout(set = 0, binding = 5) uniform sampler SurfaceSampler;
            struct PointLight {
                vec4 PositionRange;
                vec4 ColorEnergy;
                vec4 DirectionOuterCos;
                vec4 IndirectInnerSpecular;
            };
            layout(set = 0, binding = 6, std430) readonly buffer PointLightBuffer {
                PointLight PointLights[];
            };
            layout(location = 0) in vec3 vNormal;
            layout(location = 1) in vec2 vUv;
            layout(location = 2) in vec3 vWorldPosition;
            layout(location = 0) out vec4 Color;
            vec3 safeDirection(vec3 direction, vec3 fallback) {
                float lengthSquared = dot(direction, direction);
                return lengthSquared > 0.00000001 ? direction * inversesqrt(lengthSquared) : fallback;
            }
            vec3 mappedNormal(vec3 normal) {
                if (MapOptions.x < 0.5) return normal;
                vec3 dpdx = dFdx(vWorldPosition);
                vec3 dpdy = dFdy(vWorldPosition);
                vec2 duvdx = dFdx(vUv);
                vec2 duvdy = dFdy(vUv);
                float determinant = duvdx.x * duvdy.y - duvdx.y * duvdy.x;
                float uvScale = sqrt(dot(duvdx, duvdx) * dot(duvdy, duvdy));
                if (abs(determinant) <= max(uvScale * 0.000001, 1e-20)) return normal;
                vec3 tangent = (dpdx * duvdy.y - dpdy * duvdx.y) / determinant;
                vec3 bitangent = (dpdy * duvdx.x - dpdx * duvdy.x) / determinant;
                tangent -= normal * dot(normal, tangent);
                if (dot(tangent, tangent) <= 1e-20 || dot(bitangent, bitangent) <= 1e-20) return normal;
                tangent = normalize(tangent);
                float handedness = dot(cross(normal, tangent), bitangent);
                if (abs(handedness) <= 1e-20) return normal;
                bitangent = cross(normal, tangent) * sign(handedness);
                vec3 sampleNormal = textureGrad(sampler2D(NormalTexture, SurfaceSampler), vUv, duvdx, duvdy).rgb * 2.0 - 1.0;
                vec3 mapped = mat3(tangent, bitangent, normal) * sampleNormal;
                return dot(mapped, mapped) > 1e-20 ? normalize(mapped) : normal;
            }
            void main() {
                vec4 texel = texture(sampler2D(AlbedoTexture, SurfaceSampler), vUv);
                if (PortalOptions.x > 0.5)
                    texel = vec4(endPortalColor(vWorldPosition, PortalCamera.xyz, vNormal, PortalOptions.y), 1.0);
                vec4 mask = texture(sampler2D(AlphaTexture, SurfaceSampler), vUv);
                vec3 base = texel.rgb * Albedo.rgb * Blend.rgb;
                base = applyMaterialColors(base, MultiplyHsv.xyz, AddRgb.xyz, AddHsv.xyz, SubtractRgb.xyz, SubtractHsv.xyz);
                base = mix(base, Mix.rgb, clamp(Mix.a, 0.0, 1.0));
                float alpha = texel.a * mask.a * Albedo.a * Blend.a;
                vec3 normal = length(vNormal) > 0.00001 ? normalize(vNormal) : vec3(0, 1, 0);
                normal = mappedNormal(normal);
                if (alpha <= (MapOptions.z > 0.5 ? MapOptions.w : 0.0)) discard;
                if (MapOptions.z > 0.5) alpha = 1.0;
                if (!gl_FrontFacing) normal = -normal;
                vec3 light = Ambient.rgb + LightColor.rgb
                    * max(dot(normal, safeDirection(LightDirection.xyz, normal)), 0.0);
                light += SunLightColor.rgb
                    * max(dot(normal, safeDirection(SunLightDirection.xyz, normal)), 0.0);
                light += MoonLightColor.rgb
                    * max(dot(normal, safeDirection(MoonLightDirection.xyz, normal)), 0.0);
                int pointLightCount = int(CameraPositionPointLights.w + 0.5);
                vec3 viewDirection = safeDirection(CameraPositionPointLights.xyz - vWorldPosition, normal);
                vec3 pointSpecular = vec3(0.0);
                for (int i = 0; i < pointLightCount; i++) {
                    PointLight point = PointLights[i];
                    vec3 toLight = point.PositionRange.xyz - vWorldPosition;
                    float distanceToLight = length(toLight);
                    float range = point.PositionRange.w;
                    if (distanceToLight >= range) continue;
                    vec3 lightDirection = toLight / max(distanceToLight, 0.0001);
                    float attenuation = 1.0 - distanceToLight / max(range, 0.0001);
                    attenuation *= attenuation;
                    float spot = 1.0;
                    if (point.DirectionOuterCos.w > 0.0) {
                        vec3 spotDirection = safeDirection(point.DirectionOuterCos.xyz, -lightDirection);
                        float cone = dot(-lightDirection, spotDirection);
                        if (cone <= point.IndirectInnerSpecular.y) continue;
                        if (cone < point.DirectionOuterCos.w) {
                            float t = (cone - point.IndirectInnerSpecular.y) /
                                max(point.DirectionOuterCos.w - point.IndirectInnerSpecular.y, 0.0001);
                            spot = smoothstep(0.0, 1.0, t);
                        }
                    }
                    float diffuse = max(dot(normal, lightDirection), 0.0);
                    vec3 radiance = point.ColorEnergy.rgb * point.ColorEnergy.w * attenuation * spot;
                    light += radiance * diffuse;
                    vec3 halfVector = safeDirection(viewDirection + lightDirection, normal);
                    float highlight = pow(max(dot(normal, halfVector), 0.0), 32.0)
                        * clamp(point.IndirectInnerSpecular.z, 0.0, 1.0);
                    pointSpecular += radiance * highlight;
                }
                vec3 emissionMask = MapOptions.y > 0.5
                    ? texture(sampler2D(EmissionTexture, SurfaceSampler), vUv).rgb : texel.rgb;
                vec3 result = Options.x > 0.5 || PortalOptions.x > 0.5
                    ? base : base * light + pointSpecular + Emission.rgb * emissionMask;
                if (PortalOptions.x > 0.5 && Options.x < 0.5) result += Emission.rgb * emissionMask;
                if (HeightFogOffsetOptions.w > 0.5) {
                    float distancePixels = distance(vWorldPosition, CameraPositionPointLights.xyz) * 64.0;
                    float distanceFog = smoothstep(
                        max(FogColorDistance.w - FogFadeHeight.x, 0.0),
                        max(FogColorDistance.w, 1.0), distancePixels);
                    result = mix(result, FogColorDistance.rgb, distanceFog);
                    if (HeightFogOffsetOptions.y > 0.5) {
                        float worldHeightPixels = vWorldPosition.y * 64.0;
                        float heightStart = FogFadeHeight.y + HeightFogOffsetOptions.x;
                        float heightFog = 1.0 - smoothstep(
                            heightStart, heightStart + max(HeightFogColorSize.w, 1.0), worldHeightPixels);
                        result = mix(result, HeightFogColorSize.rgb, heightFog);
                    }
                }
                if (Options.w > 0.5) result *= alpha;
                Color = vec4(result, alpha);
            }
            """;
        return (vertex, fragment);
    }

}
