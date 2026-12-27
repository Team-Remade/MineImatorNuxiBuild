using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;
using Shader = MineImatorSimplyRemade.core.mdl.Shader;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport
{
    private Shader? _customFillShadowShader;
    private uint _customFillShadowFbo, _customFillShadowDepth, _customFillShadowColor;
    private int _customFillShadowSize;
    private bool _customFillShadowTransparent;
    private bool _customFillShadowReady;
    private bool _reportedUnsupportedFillShadows;
    private int? _customFillShadowSignature;
    private readonly mat4[] _customFillShadowMatrices = new mat4[FillLightUniforms.ShadowCapacity];

    private FillShadowBinding BindCustomFillShadowMap(IEnumerable<SceneObject> objects, ref FillLightUniforms lights)
    {
        uint texture = lights.ShadowCount > 0 ? RenderCustomFillShadows(objects, ref lights) : 0;
        return new FillShadowBinding(Gl!, texture);
    }

    private unsafe uint RenderCustomFillShadows(IEnumerable<SceneObject> objects, ref FillLightUniforms lights)
    {
        if (Gl is not { } gl || !HasAnyShadowCasters(objects, SceneRenderMode.Rendered))
            return 0;
        if (gl.GetInteger(GLEnum.MaxTextureImageUnits) <= Mesh.CustomFillShadowUnit)
        {
            if (!_reportedUnsupportedFillShadows)
            {
                Console.Error.WriteLine("Custom fill shadows require at least 19 fragment texture units.");
                _reportedUnsupportedFillShadows = true;
            }
            return 0;
        }

        using var profile = FrameProfiler.Shared.Measure(ProfileStage.ShadowPass);
        var properties = (IsPreviewViewport ? MainViewport?.PropertiesPanel : null) ?? PropertiesPanel;
        int size = Math.Clamp(properties?.SunShadowBufferSize ?? 2048, 256, 2048);
        size = Math.Min(size, gl.GetInteger(GLEnum.MaxTextureSize) / FillLightUniforms.ShadowCapacity);
        bool transparent = Mesh.TransparentShadowsEnabled;
        bool reuse = CanReuseShadowMaps();
        int? signature = null;
        if (reuse)
        {
            var hash = new HashCode();
            hash.Add(ComputeShadowCacheSignature(objects, includePointLights: false));
            hash.Add(size);
            hash.Add(transparent);
            for (int i = 0; i < lights.Count; i++)
            {
                vec4 direction = lights.DirectionAndShadowSlot(i);
                if (direction.w > 0)
                    for (int field = 0; field < 5; field++)
                        hash.Add(lights.LightValue(i, field));
            }
            signature = hash.ToHashCode();
        }

        if (reuse && _customFillShadowSignature == signature)
        {
            FrameProfiler.Shared.Count(ProfileCounter.ShadowCacheHits);
        }
        else
        {
            int drawFbo = gl.GetInteger(GLEnum.DrawFramebufferBinding);
            int readFbo = gl.GetInteger(GLEnum.ReadFramebufferBinding);
            int* viewport = stackalloc int[4];
            int* scissor = stackalloc int[4];
            gl.GetInteger(GLEnum.Viewport, viewport);
            gl.GetInteger(GLEnum.ScissorBox, scissor);
            bool scissorEnabled = gl.IsEnabled(GLEnum.ScissorTest);
            bool cullEnabled = gl.IsEnabled(GLEnum.CullFace);
            var cullMode = (GLEnum)gl.GetInteger(GLEnum.CullFaceMode);
            bool depthEnabled = gl.IsEnabled(GLEnum.DepthTest);
            bool depthWrite = gl.GetInteger(GLEnum.DepthWritemask) != 0;
            try
            {
                if (!EnsureCustomFillShadowTargets(gl, size, transparent))
                    return 0;
                Shader? shader = IsPreviewViewport ? _previewShadowShader : _shadowShader;
                if (shader == null)
                {
                    if (_customFillShadowShader == null)
                    {
                        _customFillShadowShader = new Shader(gl);
                        _customFillShadowShader.CompileShader("shadow_depth.vert", "shadow_depth.frag");
                    }
                    shader = _customFillShadowShader;
                }

                ComputeFillShadowMatrices(objects, lights, _customFillShadowMatrices);
                gl.Enable(GLEnum.DepthTest);
                gl.Enable(GLEnum.ScissorTest);
                gl.Disable(GLEnum.CullFace);
                var casters = CollectShadowCasters(objects, SceneRenderMode.Rendered);
                for (int i = 0; i < lights.Count; i++)
                {
                    vec4 direction = lights.DirectionAndShadowSlot(i);
                    int slot = (int)direction.w;
                    if (slot == 0) continue;

                    int x = (slot - 1) * size;
                    gl.Viewport(x, 0, (uint)size, (uint)size);
                    gl.Scissor(x, 0, (uint)size, (uint)size);
                    mat4 matrix = _customFillShadowMatrices[slot - 1];
                    var visibleCasters = casters.Select(matrix);
                    RenderShadowPassWithOptionalTransparency(_customFillShadowFbo, GLEnum.Texture2D,
                        _customFillShadowColor, transparent, () =>
                        {
                            using var batch = Mesh.BeginRenderBatch(gl);
                            DrawShadowCasters(visibleCasters, matrix, shader, casters);
                        });
                }

                _customFillShadowSignature = signature;
            }
            finally
            {
                gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
                gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFbo);
                gl.Viewport(viewport[0], viewport[1], (uint)viewport[2], (uint)viewport[3]);
                gl.Scissor(scissor[0], scissor[1], (uint)scissor[2], (uint)scissor[3]);
                if (!scissorEnabled) gl.Disable(GLEnum.ScissorTest);
                if (!depthEnabled) gl.Disable(GLEnum.DepthTest);
                gl.DepthMask(depthWrite);
                if (cullEnabled) gl.Enable(GLEnum.CullFace);
                else gl.Disable(GLEnum.CullFace);
                gl.CullFace(cullMode);
            }
        }

        for (int slot = 1; slot <= lights.ShadowCount; slot++)
            lights.SetShadowMatrix(slot, _customFillShadowMatrices[slot - 1]);
        return transparent ? _customFillShadowColor : _customFillShadowDepth;
    }

    private void ComputeFillShadowMatrices(IEnumerable<SceneObject> objects, in FillLightUniforms lights, mat4[] matrices)
    {
        var bounds = CollectDirectionalShadowBounds(objects, includeReceivers: true);
        for (int i = 0; i < lights.Count; i++)
        {
            vec4 direction = lights.DirectionAndShadowSlot(i);
            if (direction.w > 0)
            {
                vec4 area = lights.LightValue(i, 1);
                matrices[(int)direction.w - 1] = area.w > 0.5f
                    ? BuildAreaShadowMatrix(lights, i)
                    : BuildDirectionalShadowMatrix(bounds, direction.xyz);
            }
        }
    }

    private static mat4 BuildAreaShadowMatrix(in FillLightUniforms lights, int index)
    {
        vec4 positionWidth = lights.LightValue(index, 2);
        vec4 rightHeight = lights.LightValue(index, 3);
        vec4 upRange = lights.LightValue(index, 4);
        vec3 direction = -lights.DirectionAndShadowSlot(index).xyz;
        vec3 position = positionWidth.xyz;
        vec3 eye = position - direction * 0.1f;
        mat4 view = mat4.LookAt(eye, eye + direction, upRange.xyz);
        mat4 projection = mat4.Ortho(-Math.Max(positionWidth.w, 0.0001f), Math.Max(positionWidth.w, 0.0001f),
            -Math.Max(rightHeight.w, 0.0001f), Math.Max(rightHeight.w, 0.0001f), 0.01f,
            Math.Max(0.02f, upRange.w + 0.2f));
        return projection * view;
    }

    private unsafe bool EnsureCustomFillShadowTargets(GL gl, int size, bool transparent)
    {
        if (_customFillShadowSize == size && _customFillShadowTransparent == transparent)
            return _customFillShadowReady;

        uint width = (uint)(size * FillLightUniforms.ShadowCapacity);
        if (_customFillShadowFbo == 0)
            _customFillShadowFbo = gl.GenFramebuffer();
        if (_customFillShadowDepth == 0)
            _customFillShadowDepth = gl.GenTexture();
        gl.BindFramebuffer(GLEnum.Framebuffer, _customFillShadowFbo);
        gl.BindTexture(GLEnum.Texture2D, _customFillShadowDepth);
        gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent32f, width, (uint)size, 0,
            PixelFormat.DepthComponent, PixelType.Float, null);
        ConfigureTransparentShadowTexture2D();
        gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _customFillShadowDepth, 0);

        if (transparent)
        {
            if (_customFillShadowColor == 0)
                _customFillShadowColor = gl.GenTexture();
            gl.BindTexture(GLEnum.Texture2D, _customFillShadowColor);
            gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgb16f, width, (uint)size, 0,
                PixelFormat.Rgb, PixelType.HalfFloat, null);
            ConfigureTransparentShadowTexture2D();
        }
        else if (_customFillShadowColor != 0)
        {
            gl.DeleteTexture(_customFillShadowColor);
            _customFillShadowColor = 0;
        }

        gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, _customFillShadowColor, 0);
        gl.DrawBuffer(transparent ? GLEnum.ColorAttachment0 : GLEnum.None);
        gl.ReadBuffer(transparent ? GLEnum.ColorAttachment0 : GLEnum.None);
        gl.BindTexture(GLEnum.Texture2D, 0);
        _customFillShadowSize = size;
        _customFillShadowTransparent = transparent;
        _customFillShadowSignature = null;
        var status = gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        _customFillShadowReady = status == GLEnum.FramebufferComplete;
        if (!_customFillShadowReady)
            Console.Error.WriteLine($"Custom fill shadow framebuffer is incomplete ({status}).");
        return _customFillShadowReady;
    }

    private void DisposeCustomFillShadowTargets()
    {
        if (Gl is not { } gl) return;
        _customFillShadowShader?.Dispose();
        _customFillShadowShader = null;
        if (_customFillShadowFbo != 0) gl.DeleteFramebuffer(_customFillShadowFbo);
        if (_customFillShadowDepth != 0) gl.DeleteTexture(_customFillShadowDepth);
        if (_customFillShadowColor != 0) gl.DeleteTexture(_customFillShadowColor);
        _customFillShadowFbo = _customFillShadowDepth = _customFillShadowColor = 0;
        _customFillShadowSize = 0;
        _customFillShadowReady = false;
        _customFillShadowSignature = null;
    }

    private readonly struct FillShadowBinding : IDisposable
    {
        private readonly GL _gl;
        private readonly bool _previousBound;
        private readonly bool _changedTexture;
        private readonly uint _previousTexture;

        public FillShadowBinding(GL gl, uint texture)
        {
            _gl = gl;
            _previousBound = Mesh.CustomFillShadowMapBound;
            _changedTexture = texture != 0;
            _previousTexture = 0;
            if (_changedTexture)
            {
                gl.ActiveTexture(GLEnum.Texture0 + Mesh.CustomFillShadowUnit);
                _previousTexture = (uint)gl.GetInteger(GLEnum.TextureBinding2D);
                gl.BindTexture(GLEnum.Texture2D, texture);
                gl.ActiveTexture(GLEnum.Texture0);
            }
            Mesh.CustomFillShadowMapBound = texture != 0;
        }

        public void Dispose()
        {
            Mesh.CustomFillShadowMapBound = _previousBound;
            if (!_changedTexture) return;
            _gl.ActiveTexture(GLEnum.Texture0 + Mesh.CustomFillShadowUnit);
            _gl.BindTexture(GLEnum.Texture2D, _previousTexture);
            _gl.ActiveTexture(GLEnum.Texture0);
        }
    }
}
