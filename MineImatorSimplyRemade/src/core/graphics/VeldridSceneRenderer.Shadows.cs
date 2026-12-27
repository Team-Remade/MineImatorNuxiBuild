using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.mdl;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

public sealed partial class VeldridSceneRenderer
{
    private readonly Sampler _shadowSampler;
    private VeldridFullscreenPass? _directionalCasters, _pointCasters;
    private ShadowTarget? _directionalShadow, _fillShadow;
    private readonly mat4[] _fillShadowMatrices = new mat4[FillLightUniforms.ShadowCapacity];
    private readonly ShadowTarget?[] _pointShadows = new ShadowTarget?[8];
    private readonly List<List<(Mesh Mesh, mat4 Model, bool CullFrontFaces)>> _shadowCastersByTile = new();
    private bool _hasDirectionalShadow, _hasFillShadow;
    private int _pointShadowCount;
    private bool _usedDirectional, _usedFill;
    private int _usedPointSlots;

    private sealed class ShadowTarget : IDisposable
    {
        private readonly Texture _depth;
        private readonly Texture? _color;
        public readonly Framebuffer[] Faces;
        public readonly TextureView View;
        public readonly uint Size;
        public readonly bool Transparent;
        public int? Signature;
        public mat4 Matrix;

        public ShadowTarget(ResourceFactory factory, uint size, bool cube, bool transparent, uint tiles)
        {
            Size = size;
            Transparent = transparent;
            Faces = new Framebuffer[cube ? 6 : 1];
            // Store radial distances in a color cube, reusing one depth buffer across its faces.
            bool colorOutput = cube || transparent;
            _depth = factory.CreateTexture(TextureDescription.Texture2D(size * tiles, size, 1, 1, PixelFormat.R32_Float,
                colorOutput ? TextureUsage.DepthStencil : TextureUsage.DepthStencil | TextureUsage.Sampled));
            try
            {
                if (colorOutput)
                {
                    var usage = TextureUsage.RenderTarget | TextureUsage.Sampled;
                    if (cube) usage |= TextureUsage.Cubemap;
                    _color = factory.CreateTexture(TextureDescription.Texture2D(size * tiles, size, 1, 1,
                        transparent ? PixelFormat.R16_G16_B16_A16_Float : PixelFormat.R32_Float, usage));
                }
                View = factory.CreateTextureView(_color ?? _depth);
                for (int face = 0; face < Faces.Length; face++)
                    Faces[face] = factory.CreateFramebuffer(new FramebufferDescription(new FramebufferAttachmentDescription(_depth, 0),
                        _color == null ? [] : [new FramebufferAttachmentDescription(_color, (uint)face)]));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            foreach (var face in Faces) face?.Dispose();
            View?.Dispose();
            _color?.Dispose();
            _depth.Dispose();
        }
    }

    private bool PrepareShadowTarget(ref ShadowTarget? target, uint size, bool cube, bool transparent, int? signature, uint tiles = 1)
    {
        if (target == null || target.Size != size || target.Transparent != transparent)
        {
            var replacement = new ShadowTarget(_device.ResourceFactory, size, cube, transparent, tiles);
            target?.Dispose();
            target = replacement;
        }
        if (signature == null || target.Signature != signature) return true;
        FrameProfiler.Shared.Count(ProfileCounter.ShadowCacheHits);
        return false;
    }

    internal void RecordDirectionalShadow(uint size, bool transparent, int? signature, Func<mat4> lightMatrix,
        Action<mat4, Action<Mesh, mat4>> visitCasters)
    {
        _hasDirectionalShadow = true;
        if (!PrepareShadowTarget(ref _directionalShadow, size, false, transparent, signature)) return;
        var target = _directionalShadow!;
        target.Matrix = lightMatrix();
        RecordShadowFace(DirectionalCasterPass, target, 0, [target.Matrix], null, 0, visitCasters);
        target.Signature = signature;
    }

    private VeldridFullscreenPass DirectionalCasterPass => _directionalCasters ??= new VeldridFullscreenPass(_device,
        "shadow_depth.frag", "shadow_depth.vert", VeldridVertex.LayoutDescription, remapClipZ: true);

    internal void RecordFillShadows(uint size, bool transparent, int? signature, int count,
        Action<mat4[]> computeMatrices, Action<mat4, Action<Mesh, mat4>> visitCasters)
    {
        _hasFillShadow = true;
        if (!PrepareShadowTarget(ref _fillShadow, size, false, transparent, signature, FillLightUniforms.ShadowCapacity)) return;
        computeMatrices(_fillShadowMatrices);
        RecordShadowFace(DirectionalCasterPass, _fillShadow!, 0, _fillShadowMatrices.AsSpan(0, count), null, 0, visitCasters);
        _fillShadow!.Signature = signature;
    }

    internal void RecordPointShadow(int slot, uint size, bool transparent, int? signature,
        vec3 position, float far, Func<int, mat4> faceMatrix, Action<mat4, Action<Mesh, mat4>> visitCasters)
    {
        if (slot != _pointShadowCount || (uint)slot >= _pointShadows.Length)
            throw new ArgumentOutOfRangeException(nameof(slot), "Shadow cubes must be recorded in light selection order.");
        _pointShadowCount++;
        if (!PrepareShadowTarget(ref _pointShadows[slot], size, true, transparent, signature)) return;
        var target = _pointShadows[slot]!;
        _pointCasters ??= new VeldridFullscreenPass(_device, "point_shadow_depth.frag", "point_shadow_depth.vert",
            VeldridVertex.LayoutDescription, remapClipZ: true);
        for (int face = 0; face < target.Faces.Length; face++)
            RecordShadowFace(_pointCasters, target, face, [faceMatrix(face)], position, far, visitCasters);
        target.Signature = signature;
    }

    private void RecordShadowFace(VeldridFullscreenPass pass, ShadowTarget target, int face, ReadOnlySpan<mat4> tiles,
        vec3? position, float far, Action<mat4, Action<Mesh, mat4>> visitCasters)
    {
        var framebuffer = target.Faces[face];
        _commands.SetFramebuffer(framebuffer);
        if (framebuffer.ColorTargets.Count > 0) _commands.ClearColorTarget(0, RgbaFloat.White);
        if (target.Transparent)
        {
            while (_shadowCastersByTile.Count < tiles.Length)
                _shadowCastersByTile.Add(new List<(Mesh Mesh, mat4 Model, bool CullFrontFaces)>());
            for (int tile = 0; tile < tiles.Length; tile++)
            {
                var selected = _shadowCastersByTile[tile];
                selected.Clear();
                mat4 matrix = tiles[tile];
                visitCasters(matrix, (mesh, model) => selected.Add((mesh, model, mesh.CullFrontFaces)));
            }
        }

        for (int channel = 0; channel < (target.Transparent ? 3 : 1); channel++)
        {
            _commands.ClearDepthStencil(1f);
            for (int tile = 0; tile < tiles.Length; tile++)
            {
                mat4 matrix = tiles[tile];
                var region = new Viewport(tile * target.Size, 0, target.Size, target.Size, 0, 1);
                if (target.Transparent)
                {
                    foreach (var (mesh, model, cullFrontFaces) in _shadowCastersByTile[tile])
                    {
                        mesh.CullFrontFaces = cullFrontFaces;
                        DrawShadowCaster(pass, framebuffer, region, matrix, position, far, true, channel, mesh, model);
                    }
                }
                else
                    visitCasters(matrix, (mesh, model) => DrawShadowCaster(pass, framebuffer, region, matrix, position,
                        far, false, channel, mesh, model));
            }
        }
    }

    private void DrawShadowCaster(VeldridFullscreenPass pass, Framebuffer framebuffer, Viewport region, mat4 matrix,
        vec3? position, float far, bool transparent, int channel, Mesh mesh, mat4 model)
    {
        if (mesh.Vertices.Count == 0 || mesh.Alpha <= 0f) return;
        var geometry = GetDrawGeometry(mesh);
        pass.ClearUniforms();
        SetGeometryUniforms(pass, mesh, model);
        SetMaterialColorUniforms(pass, mesh);
        if (position is { } lightPosition)
        {
            pass.Set("uLightViewProj", matrix);
            pass.Set("uModel", model);
            pass.Set("uLightPos", lightPosition);
            pass.Set("uFarPlane", far);
        }
        else pass.Set("uMVP", matrix * model);
        pass.Set("uTransparentShadows", transparent);
        pass.Set("uShadowChannel", channel);
        pass.Set("uShadowNoiseSeed", (float)(mesh.GetHashCode() & 65535));
        var sampler = mesh.BlurTexture ? _linearSampler : _pointSampler;
        pass.SetTexture("uTexture", ImportTexture(mesh.TextureId).TextureView, sampler);
        pass.SetTexture("uAlphaMask", ImportTexture(mesh.AlphaMaskTextureId).TextureView, sampler);
        var mask = transparent ? (ColorWriteMask)(1 << channel) : ColorWriteMask.All;
        pass.Draw(_commands, framebuffer, vertexBuffer: geometry.VertexBuffer, depthTest: true, depthWrite: true,
            cull: FaceCulling(mesh), colorMask: mask, issueDraw: false, region: region);
        geometry.Draw(_commands);
    }

    private void ReleaseInactiveShadowMaps()
    {
        // A shaded preview must not evict the rendered viewport's maps (or vice versa).
        _usedDirectional |= _hasDirectionalShadow;
        _usedFill |= _hasFillShadow;
        _usedPointSlots = Math.Max(_usedPointSlots, _pointShadowCount);
        if (_view != View.Main) return;
        if (!_usedDirectional)
        {
            _directionalShadow?.Dispose();
            _directionalShadow = null;
        }
        if (!_usedFill)
        {
            _fillShadow?.Dispose();
            _fillShadow = null;
        }
        for (int i = _usedPointSlots; i < _pointShadows.Length; i++)
        {
            _pointShadows[i]?.Dispose();
            _pointShadows[i] = null;
        }
        _usedDirectional = _usedFill = false;
        _usedPointSlots = 0;
    }
}
