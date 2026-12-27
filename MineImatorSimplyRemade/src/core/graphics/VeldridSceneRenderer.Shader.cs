using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemadeNuxi.core.objs;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

public sealed partial class VeldridSceneRenderer
{
    private const int NativePointLightCount = 32;
    private VeldridFullscreenPass? _nativeScenePass;
    private VeldridFullscreenPass? _nativeFastPreviewPass;
    private VeldridFullscreenPass? _nativeStaticScenePass;
    private VeldridFullscreenPass? _nativeStaticFastPreviewPass;
    private VeldridFullscreenPass? _nativeInstancedScenePass;
    private VeldridFullscreenPass? _nativeInstancedFastPreviewPass;
    private DeviceBuffer? _nativeSceneDataBuffer;
    private Texture? _nativeEmptyCube;
    private TextureView? _nativeEmptyCubeView;
    private readonly float[] _nativePointLightPositions = new float[NativePointLightCount * 3];
    private readonly float[] _nativePointLightColors = new float[NativePointLightCount * 3];
    private readonly float[] _nativePointLightRanges = new float[NativePointLightCount];
    private readonly float[] _nativePointLightEnergies = new float[NativePointLightCount];
    private readonly float[] _nativePointLightIndirectEnergies = new float[NativePointLightCount];
    private readonly float[] _nativePointLightSpeculars = new float[NativePointLightCount];
    private readonly int[] _nativePointLightRealisticFalloffs = new int[NativePointLightCount];
    private readonly int[] _nativePointLightShadowIndices = CreateEmptyShadowIndices();
    private readonly float[] _nativePointLightDirections = new float[NativePointLightCount * 3];
    private readonly float[] _nativePointLightOuterAngles = new float[NativePointLightCount];
    private readonly float[] _nativePointLightInnerAngles = new float[NativePointLightCount];
    private Mesh? _lastMaterialUniformMesh;
    private VeldridFullscreenPass? _lastMaterialUniformPass;
    private bool _lastMaterialUniformHasUvs;
    private bool _lastMaterialBlurTexture;

    private static int[] CreateEmptyShadowIndices()
    {
        var indices = new int[NativePointLightCount];
        Array.Fill(indices, -1);
        return indices;
    }

    private void InitializeNativeScenePass()
    {
        _nativeScenePass = new VeldridFullscreenPass(_device, "simple.frag", "simple.vert",
            VeldridVertex.LayoutDescription, disableShaderGraphs: true, remapClipZ: true);
        try
        {
            _nativeFastPreviewPass = new VeldridFullscreenPass(_device, "simple.frag", "simple.vert",
                VeldridVertex.LayoutDescription, disableShaderGraphs: true, remapClipZ: true,
                defines: ["NX_VELDRID_FAST_PREVIEW"]);
            _nativeStaticScenePass = new VeldridFullscreenPass(_device, "simple.frag", "simple.vert",
                VeldridStaticSceneVertex.LayoutDescription, disableShaderGraphs: true, remapClipZ: true,
                defines: ["NX_VELDRID_STATIC_GEOMETRY"]);
            _nativeStaticFastPreviewPass = new VeldridFullscreenPass(_device, "simple.frag", "simple.vert",
                VeldridStaticSceneVertex.LayoutDescription, disableShaderGraphs: true, remapClipZ: true,
                defines: ["NX_VELDRID_FAST_PREVIEW", "NX_VELDRID_STATIC_GEOMETRY"]);
            var instanceLayouts = new[]
            {
                VeldridInstanceTransform.LayoutDescription,
                VeldridVertex.InstancedBendLayoutDescription
            };
            _nativeInstancedScenePass = new VeldridFullscreenPass(_device, "simple.frag", "simple.vert",
                VeldridVertex.InstancedBaseLayoutDescription, disableShaderGraphs: true, remapClipZ: true,
                defines: ["NX_VELDRID_INSTANCED"], additionalVertexLayouts: instanceLayouts);
            _nativeInstancedFastPreviewPass = new VeldridFullscreenPass(_device, "simple.frag", "simple.vert",
                VeldridVertex.InstancedBaseLayoutDescription, disableShaderGraphs: true, remapClipZ: true,
                defines: ["NX_VELDRID_INSTANCED", "NX_VELDRID_FAST_PREVIEW"],
                additionalVertexLayouts: instanceLayouts);
            _nativeSceneDataBuffer = _device.ResourceFactory.CreateBuffer(new BufferDescription(
                (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<SceneUniformData>(),
                BufferUsage.UniformBuffer | BufferUsage.Dynamic));
            _nativeEmptyCube = _device.ResourceFactory.CreateTexture(new TextureDescription(
                1, 1, 1, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm,
                TextureUsage.Sampled | TextureUsage.Cubemap, TextureType.Texture2D));
            _nativeEmptyCubeView = _device.ResourceFactory.CreateTextureView(_nativeEmptyCube);
        }
        catch
        {
            _nativeStaticFastPreviewPass?.Dispose();
            _nativeStaticFastPreviewPass = null;
            _nativeStaticScenePass?.Dispose();
            _nativeStaticScenePass = null;
            _nativeInstancedFastPreviewPass?.Dispose();
            _nativeInstancedFastPreviewPass = null;
            _nativeInstancedScenePass?.Dispose();
            _nativeInstancedScenePass = null;
            _nativeFastPreviewPass?.Dispose();
            _nativeFastPreviewPass = null;
            _nativeEmptyCubeView?.Dispose();
            _nativeEmptyCube?.Dispose();
            _nativeSceneDataBuffer?.Dispose();
            _nativeScenePass.Dispose();
            _nativeScenePass = null;
            throw;
        }
    }

    private void UpdateNativeSceneData(in FillLightUniforms fillLights)
    {
        static vec3 ClampColor(vec3 color) => new(
            Math.Clamp(color.x, 0f, 1f), Math.Clamp(color.y, 0f, 1f), Math.Clamp(color.z, 0f, 1f));
        var data = new SceneUniformData
        {
            LightSpaceMatrix = _directionalShadow?.Matrix ?? mat4.Identity,
            Ambient = ClampColor(Mesh.GlobalAmbientColor) * Math.Clamp(Mesh.GlobalAmbientStrength, 0f, 5f),
            LightDir = new vec3(1f, 1f, 1f).Normalized,
            LightColor = ClampColor(Mesh.GlobalFillLightColor) * Math.Clamp(Mesh.GlobalFillLightStrength, 0f, 5f),
            SunFillLightDir = Mesh.GlobalSunFillLightDirection,
            SunFillLightColor = ClampColor(Mesh.GlobalSunFillLightColor) * Math.Clamp(Mesh.GlobalSunFillLightStrength, 0f, 5f),
            MoonFillLightDir = Mesh.GlobalMoonFillLightDirection,
            MoonFillLightColor = ClampColor(Mesh.GlobalMoonFillLightColor) * Math.Clamp(Mesh.GlobalMoonFillLightStrength, 0f, 5f),
            ShadowDebugMode = Mesh.ShadowDebugMode,
            MainLightCastsShadows = Mesh.MainFillLightCastsShadows && !Mesh.SunFillLightCastsShadows && !Mesh.MoonFillLightCastsShadows ? 1 : 0,
            SunFillLightCastsShadows = Mesh.SunFillLightCastsShadows && !Mesh.MoonFillLightCastsShadows ? 1 : 0,
            MoonFillLightCastsShadows = Mesh.MoonFillLightCastsShadows ? 1 : 0,
            FillLights = fillLights
        };
        if (_hasFillShadow)
            for (int slot = 1; slot <= fillLights.ShadowCount; slot++)
                data.FillLights.SetShadowMatrix(slot, _fillShadowMatrices[slot - 1]);
        _device.UpdateBuffer(_nativeSceneDataBuffer!, 0, ref data);
    }

    private VeldridMesh GetDrawGeometry(Mesh mesh)
    {
        _seenStaticGeometry.Add(mesh);
        bool cacheGeometry = CanCacheGeometry(mesh);
        VeldridMesh gpuMesh;
        if (cacheGeometry)
        {
            var bendKey = GetBendGeometryKey(mesh);
            bool bendKeyChanged = bendKey is null
                ? _staticGeometryBendKeys.ContainsKey(mesh)
                : !_staticGeometryBendKeys.TryGetValue(mesh, out var cachedBendKey) || cachedBendKey != bendKey;
            if (!_staticGeometry.TryGetValue(mesh, out var cached) || cached.Version != mesh.GeometryVersion ||
                bendKeyChanged)
            {
                if (cached.Mesh != null) _frameResources.Add(cached.Mesh);
                gpuMesh = CreateGpuMesh(mesh, BuildVertices(mesh));
                _staticGeometry[mesh] = (mesh.GeometryVersion, gpuMesh);
                if (bendKey is { } activeBendKey) _staticGeometryBendKeys[mesh] = activeBendKey;
                else _staticGeometryBendKeys.Remove(mesh);
            }
            else gpuMesh = cached.Mesh;
        }
        else
        {
            gpuMesh = GetDynamicGpuMesh(mesh);
        }
        return gpuMesh;
    }

    private void DrawNativeScene(Mesh mesh, mat4 model, bool forceUnshaded, Framebuffer? target = null)
    {
        bool staticGeometry = CanUseStaticVertexLayout(mesh);
        var gpuMesh = staticGeometry ? GetStaticSceneGeometry(mesh) : GetDrawGeometry(mesh);
        var pass = staticGeometry
            ? _fastPreview ? _nativeStaticFastPreviewPass! : _nativeStaticScenePass!
            : _fastPreview ? _nativeFastPreviewPass! : _nativeScenePass!;
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMaterialBinding))
            BindSceneMaterial(pass, mesh, model, forceUnshaded, frameStateBound: true);
        pass.Draw(_commands, target ?? _target!.Framebuffer, MaterialBlend(mesh), gpuMesh.VertexBuffer, gpuMesh.VertexCount,
            depthTest: !mesh.DepthTestDisabled,
            depthWrite: !mesh.DepthTestDisabled && !mesh.DepthWriteDisabled && !mesh.RequiresTranslucentPass,
            cull: FaceCulling(mesh), fill: _wireframe ? PolygonFillMode.Wireframe : PolygonFillMode.Solid,
            writeAuxiliaryAttachments: _writeAuxiliaryAttachments && !mesh.RequiresTranslucentPass, issueDraw: false);
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMeshDraw))
            gpuMesh.Draw(_commands);
        if (staticGeometry)
            FrameProfiler.Shared.Count(ProfileCounter.VeldridStaticVertexDrawCalls);
        _hasDraws = true;
    }

    private void BindSceneFrameState(VeldridFullscreenPass pass, bool useInstancing = false)
    {
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridSceneFrameBinding))
        {
            pass.SetUniformBlock("SceneData", _nativeSceneDataBuffer!);
            pass.Set("uViewProj", _viewProjection);
            pass.Set("uUseInstancing", useInstancing);
            pass.Set("uBendSharp", false);
            pass.Set("uSSSEnabled", Mesh.SssEnabled);
            pass.Set("uSSSBlurSamples", Mesh.SssBlurSamples);
            pass.Set("uSSSStrength", Mesh.SssStrength);
            pass.Set("uSSSDesaturation", Mesh.SssDesaturation);
            pass.Set("uSSSColorThreshold", Mesh.SssColorThreshold);
            pass.Set("uSSSGlobalRadius", Mesh.SssRadius);
            pass.Set("uSSSHighlightSize", Mesh.SssHighlightSize);
            pass.Set("uSSSGlobalHighlightStrength", Mesh.SssHighlightStrength);
            pass.Set("uSSSHighlightSharpness", Mesh.SssHighlightSharpness);
            pass.Set("uSSSHighlightDesaturation", Mesh.SssHighlightDesaturation);
            pass.Set("uSSSHighlightColorThreshold", Mesh.SssHighlightColorThreshold);
            pass.Set("uSSSAbsorption", Mesh.SssAbsorption);
            pass.Set("uTransparentShadows", (_hasDirectionalShadow && _directionalShadow!.Transparent) ||
                (_pointShadowCount > 0 && _pointShadows[0]!.Transparent) || (_hasFillShadow && _fillShadow!.Transparent));
            pass.Set("uShadowBlurStrength", Mesh.ShadowBlurStrength);
            pass.Set("uEffectTime", Mesh.EffectTime);
            pass.Set("uCameraPosition", _cameraPosition);
            pass.Set("uFogColor", Mesh.FogColor);
            pass.Set("uHeightFogColor", Mesh.HeightFogColor);
            pass.Set("uHeightFogEnabled", Mesh.HeightFogEnabled);
            pass.Set("uFogDistance", Mesh.FogDistance);
            pass.Set("uFogFadeSize", Mesh.FogFadeSize);
            pass.Set("uFogHeight", Mesh.FogHeight);
            pass.Set("uHeightFogSize", Mesh.HeightFogSize);
            pass.Set("uHeightFogOffset", Mesh.HeightFogOffset);
            pass.Set("uIndirectWorldStrength", Mesh.IndirectWorldStrength);
            pass.Set("uShaderGraphSceneColorAvailable", false);
            pass.Set("uFogVolumeRangePass", false);
            pass.Set("uFogVolumeMarch", false);
            pass.Set("uFogInvertFaces", false);
            pass.Set("uFogOrigin", vec2.Zero);
            pass.Set("uFogInverseViewProj", mat4.Identity);
            pass.SetTexture("uShadowMap", _directionalShadow?.View ?? _white.TextureView, _shadowSampler);
            pass.SetTexture("uCustomFillShadowMap", _fillShadow?.View ?? _white.TextureView, _shadowSampler);
            pass.SetTexture("uFogRange", _white.TextureView, _pointSampler);
            pass.SetTexture("uFogSceneDepth", _white.TextureView, _pointSampler);
            for (int i = 0; i < _pointShadows.Length; i++)
                pass.SetTexture("uPointShadowMaps", i, _pointShadows[i]?.View ?? _nativeEmptyCubeView!, _pointSampler);
        }
    }

    /// <summary>Uniforms and textures every <c>simple.*</c> variant reads; graph and optics inputs keep their defaults.</summary>
    private void BindSceneMaterial(VeldridFullscreenPass pass, Mesh mesh, mat4 model, bool forceUnshaded,
        bool frameStateBound = false)
    {
        bool hasUvs = mesh.TexCoords.Count == mesh.Vertices.Count;
        bool reuseMaterialUniforms = frameStateBound && ReferenceEquals(_lastMaterialUniformPass, pass) &&
            _lastMaterialUniformMesh is { } previous &&
            previous.MaterialStateEquals(mesh) && _lastMaterialUniformHasUvs == hasUvs;
        bool reuseMaterialTextures = reuseMaterialUniforms && _lastMaterialBlurTexture == mesh.BlurTexture;
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridTextureBinding))
        {
            if (!reuseMaterialTextures)
            {
                var texture = hasUvs ? ImportTexture(mesh.TextureId) : _white;
                var alphaMask = hasUvs ? ImportTexture(mesh.AlphaMaskTextureId) : _white;
                var normalTexture = hasUvs && mesh.NormalEnabled && mesh.NormalTexture != 0
                    ? ImportTexture(mesh.NormalTexture) : _white;
                var surfaceTexture = hasUvs && mesh.PbrEnabled && mesh.SurfaceTexture != 0
                    ? ImportTexture(mesh.SurfaceTexture) : _white;
                var emissionTexture = hasUvs && mesh.EmissionTexture != 0 ? ImportTexture(mesh.EmissionTexture) : _white;
                var glintTexture = hasUvs && mesh.GlintTexture != 0 ? ImportTexture(mesh.GlintTexture) : _white;
                var sampler = mesh.BlurTexture ? _linearSampler : _pointSampler;
                pass.SetTexture("uTexture", texture.TextureView, sampler);
                pass.SetTexture("uNormalTexture", normalTexture.TextureView, _linearSampler);
                pass.SetTexture("uEmissionTexture", emissionTexture.TextureView, _linearSampler);
                pass.SetTexture("uSurfaceTexture", surfaceTexture.TextureView, _linearSampler);
                pass.SetTexture("uAlphaMask", alphaMask.TextureView, sampler);
                pass.SetTexture("uGlintTexture", glintTexture.TextureView, _linearSampler);
            }
            if (!frameStateBound)
            {
                pass.SetTexture("uShadowMap", _directionalShadow?.View ?? _white.TextureView, _shadowSampler);
                pass.SetTexture("uCustomFillShadowMap", _fillShadow?.View ?? _white.TextureView, _shadowSampler);
                pass.SetTexture("uFogRange", _white.TextureView, _pointSampler);
                pass.SetTexture("uFogSceneDepth", _white.TextureView, _pointSampler);
                for (int i = 0; i < _pointShadows.Length; i++)
                    pass.SetTexture("uPointShadowMaps", i, _pointShadows[i]?.View ?? _nativeEmptyCubeView!, _pointSampler);
            }
        }
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridGeometryUniforms))
        {
            SetGeometryUniforms(pass, mesh, model, reuseMaterialUniforms);
            pass.Set("uMVP", _viewProjection * model);
            pass.Set("uModel", model);
            if (ReferenceEquals(pass, _nativeStaticScenePass) ||
                ReferenceEquals(pass, _nativeStaticFastPreviewPass))
                pass.Set("uNormalMatrix", MathF.Abs(model.Determinant) > 1e-12f
                    ? model.Inverse.Transposed : mat4.Identity);
            if (!frameStateBound)
            {
                pass.Set("uBendSharp", false);
                pass.SetUniformBlock("SceneData", _nativeSceneDataBuffer!);
                pass.Set("uViewProj", _viewProjection);
                pass.Set("uUseInstancing", false);
            }
        }
        if (!reuseMaterialUniforms)
        {
            using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMaterialUniforms))
                SetMaterialColorUniforms(pass, mesh);
        }
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridSurfaceUniforms))
            SetSurfaceUniforms(pass, mesh, forceUnshaded, frameStateBound, reuseMaterialUniforms);
        if (frameStateBound)
        {
            _lastMaterialUniformPass = pass;
            _lastMaterialUniformMesh = mesh;
            _lastMaterialUniformHasUvs = hasUvs;
            _lastMaterialBlurTexture = mesh.BlurTexture;
            if (reuseMaterialUniforms)
                FrameProfiler.Shared.Count(ProfileCounter.VeldridMaterialUniformCacheHits);
        }

    }

    private static VeldridFullscreenPass.BlendMode MaterialBlend(Mesh mesh) => mesh.BlendMode switch
    {
        MaterialBlendMode.Add => VeldridFullscreenPass.BlendMode.AdditiveAlpha,
        MaterialBlendMode.Subtract => VeldridFullscreenPass.BlendMode.Subtract,
        MaterialBlendMode.Multiply => VeldridFullscreenPass.BlendMode.Multiply,
        MaterialBlendMode.Screen => VeldridFullscreenPass.BlendMode.Screen,
        _ => VeldridFullscreenPass.BlendMode.Alpha
    };

    private static FaceCullMode FaceCulling(Mesh mesh) =>
        mesh.DoubleSided ? FaceCullMode.None : mesh.CullFrontFaces ? FaceCullMode.Front : FaceCullMode.Back;

    // Skin and bend are already in GetDrawGeometry; their shader switches stay at the cleared defaults.
    private void SetGeometryUniforms(VeldridFullscreenPass pass, Mesh mesh, mat4 model, bool reuseMaterialCoordinates = false)
    {
        float scaleV = 1f, offsetV = 0f;
        if (!string.IsNullOrEmpty(mesh.AnimationKey) &&
            TerrainAtlas.AnimatedTextures.TryGetValue(mesh.AnimationKey, out var animation) &&
            animation.Frames.Length > 0 && animation.TotalFrames > 0 && animation.FrameTime > 0)
        {
            double animationTime = Mesh.AnimatedTextureTimelineTimeSeconds is { } timelineTime
                ? timelineTime * Mesh.AnimatedTextureSpeedScale
                : _animationTime;
            scaleV = 1f / animation.TotalFrames;
            offsetV = Mesh.GetAnimatedTextureFrameIndex(animation, animationTime) * scaleV;
        }

        if (!reuseMaterialCoordinates)
        {
            pass.Set("uTexOffset", new vec2(0, offsetV));
            pass.Set("uTexScaleV", scaleV);
            pass.Set("uTexUvOffset", mesh.TextureOffset);
            pass.Set("uTexUvRepeat", mesh.TextureRepeat);
            pass.Set("uTexUvMirror", new vec2(mesh.TextureMirror.x ? 1 : 0, mesh.TextureMirror.y ? 1 : 0));
        }
        pass.Set("uWindEnabled", mesh.WindActive);
        if (mesh.WindActive)
        {
            pass.Set("uWindKind", mesh.WindKind);
            pass.Set("uWindParameters", Mesh.Wind.Parameters);
            pass.Set("uWindDirection", Mesh.Wind.Heading);
            pass.Set("uWindModel", model);
            pass.Set("uWindInverseModel", MathF.Abs(model.Determinant) > 1e-12f ? model.Inverse : mat4.Identity);
        }
    }

    private static void SetMaterialColorUniforms(VeldridFullscreenPass pass, Mesh mesh)
    {
        pass.Set("uAlbedo", mesh.RenderAlbedo);
        pass.Set("uBlendColor", mesh.BlendColor);
        pass.Set("uMixColor", mesh.MixColor);
        pass.Set("uMultiplyHsv", mesh.ColorAdjustments.MultiplyHsv);
        pass.Set("uAddRgb", mesh.ColorAdjustments.AddRgb);
        pass.Set("uAddHsv", mesh.ColorAdjustments.AddHsv);
        pass.Set("uSubtractRgb", mesh.ColorAdjustments.SubtractRgb);
        pass.Set("uSubtractHsv", mesh.ColorAdjustments.SubtractHsv);
        pass.Set("uAlpha", mesh.Alpha);
        pass.Set("uAlphaClipEnabled", mesh.AlphaMode is MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);
        pass.Set("uAlphaClipThreshold", mesh.AlphaClipThreshold);
        pass.Set("uAlphaHashed", mesh.AlphaMode == MaterialAlphaMode.Hashed);
        bool hasUvs = mesh.TexCoords.Count == mesh.Vertices.Count;
        pass.Set("uUseTexture", mesh.TextureId != 0 && hasUvs);
        pass.Set("uUseAlphaMask", mesh.AlphaMaskTextureId != 0 && hasUvs);
        pass.Set("uIsTextAlphaMask", mesh.IsTextAlphaMask);
        pass.Set("uTextOutlineColor", mesh.TextMaskOutlineColor);
        pass.Set("uPbrEnabled", mesh.PbrEnabled);
        pass.Set("uTransmission", Math.Clamp(mesh.Transmission, 0f, 1f));
    }

    private void SetSurfaceUniforms(VeldridFullscreenPass pass, Mesh mesh, bool forceUnshaded, bool frameStateBound,
        bool reuseMaterialUniforms)
    {
        bool hasUvs = mesh.TexCoords.Count == mesh.Vertices.Count;
        if (!reuseMaterialUniforms)
        {
            pass.Set("uPremultiplyBlend", mesh.BlendMode is MaterialBlendMode.Multiply or MaterialBlendMode.Screen);
            pass.Set("uEmissionEnabled", mesh.EmissionEnabled);
            pass.Set("uEmissionColor", mesh.EmissionColor);
            pass.Set("uEmissionEnergy", mesh.EmissionEnergy);
            pass.Set("uEmissionIndirectOnly", mesh.EmissionIndirectOnly);
            pass.Set("uMetallic", mesh.Metallic);
            pass.Set("uRoughness", mesh.UsesDefaultWaterMaterial ? Mesh.WaterSurface.Roughness : mesh.Roughness);
            pass.Set("uReflection", Math.Clamp(mesh.Reflection, 0f, 1f));
            pass.Set("uIor", mesh.UsesDefaultWaterMaterial && Mesh.WaterSurface.MimicRtx
                ? WaterSurfaceSettings.WaterIor : Math.Clamp(mesh.Ior, 1f, 4f));
            pass.Set("uSpecular", Math.Clamp(mesh.Specular, 0f, 1f));
            pass.Set("uRefractionDepth", Math.Clamp(mesh.RefractionDepth, 0f, 16f));
            pass.Set("uDefaultWaterMaterial", mesh.UsesDefaultWaterMaterial);
            if (mesh.UsesDefaultWaterMaterial)
                pass.Set("uWaterWaves", Mesh.WaterSurface.Waves(Mesh.EffectTime));
            pass.Set("uNormalStrength", mesh.NormalStrength);
            pass.Set("uOcclusionStrength", mesh.OcclusionStrength);
            pass.Set("uHeightScale", mesh.HeightScale);
            pass.Set("uSSS", mesh.Subsurface);
            pass.Set("uSSSRadius", mesh.SubsurfaceRadius);
            pass.Set("uSSSColor", mesh.SubsurfaceColor);
            pass.Set("uSSSHighlight", mesh.SubsurfaceHighlight);
            pass.Set("uSSSHighlightStrength", mesh.SubsurfaceHighlightStrength);
            pass.Set("uEndPortalSurface", mesh.EndPortalSurface);
            pass.Set("uUseEnchantmentGlint", mesh.GlintMode != MaterialGlintMode.None);
            pass.Set("uGlintScale", mesh.GlintScale);
            pass.Set("uGlintSpeed", mesh.GlintSpeed);
            pass.Set("uGlintStrength", mesh.GlintStrength);
            pass.Set("uUseNormalTexture", mesh.NormalEnabled && mesh.NormalTexture != 0 && hasUvs);
            pass.Set("uUseEmissionTexture", mesh.EmissionTexture != 0 && hasUvs);
            pass.Set("uUseSurfaceTexture", mesh.PbrEnabled && mesh.SurfaceTexture != 0 && hasUvs);
        }
        if (!frameStateBound)
        {
            pass.Set("uSSSEnabled", Mesh.SssEnabled);
            pass.Set("uSSSBlurSamples", Mesh.SssBlurSamples);
            pass.Set("uSSSStrength", Mesh.SssStrength);
            pass.Set("uSSSDesaturation", Mesh.SssDesaturation);
            pass.Set("uSSSColorThreshold", Mesh.SssColorThreshold);
            pass.Set("uSSSGlobalRadius", Mesh.SssRadius);
            pass.Set("uSSSHighlightSize", Mesh.SssHighlightSize);
            pass.Set("uSSSGlobalHighlightStrength", Mesh.SssHighlightStrength);
            pass.Set("uSSSHighlightSharpness", Mesh.SssHighlightSharpness);
            pass.Set("uSSSHighlightDesaturation", Mesh.SssHighlightDesaturation);
            pass.Set("uSSSHighlightColorThreshold", Mesh.SssHighlightColorThreshold);
            pass.Set("uSSSAbsorption", Mesh.SssAbsorption);
        }
        pass.Set("uUseShadowMap", _hasDirectionalShadow && !forceUnshaded && !mesh.Unlit);
        pass.Set("uUseCustomFillShadows", _hasFillShadow && !forceUnshaded && !mesh.Unlit);
        pass.Set("uIsUnlit", forceUnshaded || mesh.Unlit);
        pass.Set("uFogEnabled", Mesh.FogEnabled && mesh.IncludeInFog);
        if (!frameStateBound)
        {
            pass.Set("uTransparentShadows", (_hasDirectionalShadow && _directionalShadow!.Transparent) ||
                (_pointShadowCount > 0 && _pointShadows[0]!.Transparent) || (_hasFillShadow && _fillShadow!.Transparent));
            pass.Set("uShadowBlurStrength", Mesh.ShadowBlurStrength);
            pass.Set("uEffectTime", Mesh.EffectTime);
            pass.Set("uCameraPosition", _cameraPosition);
            pass.Set("uFogColor", Mesh.FogColor);
            pass.Set("uHeightFogColor", Mesh.HeightFogColor);
            pass.Set("uHeightFogEnabled", Mesh.HeightFogEnabled);
            pass.Set("uFogDistance", Mesh.FogDistance);
            pass.Set("uFogFadeSize", Mesh.FogFadeSize);
            pass.Set("uFogHeight", Mesh.FogHeight);
            pass.Set("uHeightFogSize", Mesh.HeightFogSize);
            pass.Set("uHeightFogOffset", Mesh.HeightFogOffset);
        }
        const int pointCount = NativePointLightCount;
        int lightCount = forceUnshaded || mesh.Unlit ? 0 : Math.Min(Mesh.PointLights.Count, pointCount);
        for (int i = 0; i < lightCount; i++)
        {
            var light = Mesh.PointLights[i];
            _nativePointLightPositions[i * 3] = light.pos.x; _nativePointLightPositions[i * 3 + 1] = light.pos.y; _nativePointLightPositions[i * 3 + 2] = light.pos.z;
            _nativePointLightColors[i * 3] = light.color.x; _nativePointLightColors[i * 3 + 1] = light.color.y; _nativePointLightColors[i * 3 + 2] = light.color.z;
            _nativePointLightRanges[i] = light.range; _nativePointLightEnergies[i] = light.energy;
            _nativePointLightIndirectEnergies[i] = light.indirectEnergy; _nativePointLightSpeculars[i] = light.specular;
            _nativePointLightRealisticFalloffs[i] = light.realisticFalloff ? 1 : 0;
            _nativePointLightShadowIndices[i] = (uint)light.shadowIndex < _pointShadowCount
                ? light.shadowIndex : -1;
            _nativePointLightDirections[i * 3] = light.direction.x; _nativePointLightDirections[i * 3 + 1] = light.direction.y; _nativePointLightDirections[i * 3 + 2] = light.direction.z;
            _nativePointLightOuterAngles[i] = light.spotCosOuterAngle; _nativePointLightInnerAngles[i] = light.spotCosInnerAngle;
        }
        pass.Set("uPointLightCount", lightCount);
        if (lightCount > 0)
        {
            pass.SetFloats("uPointLightPos", _nativePointLightPositions, "vec3");
            pass.SetFloats("uPointLightColor", _nativePointLightColors, "vec3");
            pass.SetFloats("uPointLightRange", _nativePointLightRanges, "float");
            pass.SetFloats("uPointLightEnergy", _nativePointLightEnergies, "float");
            pass.SetFloats("uPointLightIndirectEnergy", _nativePointLightIndirectEnergies, "float");
            pass.SetFloats("uPointLightSpecular", _nativePointLightSpeculars, "float");
            pass.SetInts("uPointLightRealisticFalloff", _nativePointLightRealisticFalloffs);
            pass.SetInts("uPointLightShadowIndices", _nativePointLightShadowIndices);
            pass.SetFloats("uPointLightDir", _nativePointLightDirections, "vec3");
            pass.SetFloats("uPointLightSpotCosOuter", _nativePointLightOuterAngles, "float");
            pass.SetFloats("uPointLightSpotCosInner", _nativePointLightInnerAngles, "float");
        }
        pass.Set("uIndirectWorldEnabled", Mesh.IndirectWorldEnabled && !(forceUnshaded || mesh.Unlit));
        if (!frameStateBound)
        {
            pass.Set("uIndirectWorldStrength", Mesh.IndirectWorldStrength);
            pass.Set("uShaderGraphSceneColorAvailable", false);
            pass.Set("uFogVolumeRangePass", false);
            pass.Set("uFogVolumeMarch", false);
            pass.Set("uFogInvertFaces", false);
            pass.Set("uFogOrigin", vec2.Zero);
            pass.Set("uFogInverseViewProj", mat4.Identity);
        }

        FrameProfiler.Shared.Count(ProfileCounter.PointLightsUploaded, lightCount);
    }

    private void DisposeNativeScenePass()
    {
        _nativeScenePass?.Dispose();
        _nativeScenePass = null;
        _nativeFastPreviewPass?.Dispose();
        _nativeFastPreviewPass = null;
        _nativeStaticFastPreviewPass?.Dispose();
        _nativeStaticFastPreviewPass = null;
        _nativeStaticScenePass?.Dispose();
        _nativeStaticScenePass = null;
        _nativeInstancedScenePass?.Dispose();
        _nativeInstancedScenePass = null;
        _nativeInstancedFastPreviewPass?.Dispose();
        _nativeInstancedFastPreviewPass = null;
        _nativeEmptyCubeView?.Dispose();
        _nativeEmptyCubeView = null;
        _nativeEmptyCube?.Dispose();
        _nativeEmptyCube = null;
        _nativeSceneDataBuffer?.Dispose();
        _nativeSceneDataBuffer = null;
    }
}