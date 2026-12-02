using GlmSharp;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

internal readonly record struct PickSamples(int Id, float Depth, float Left = 1f, float Right = 1f, float Down = 1f, float Up = 1f)
{
    internal static PickSamples Miss => new(0, 1f);
}

internal delegate void DrawPickMesh(Mesh mesh, mat4 model, SceneObject owner, bool blur);

public sealed partial class VeldridSceneRenderer
{
    private VeldridFramebuffer? _pickTile;
    private Texture? _pickStaging;
    private VeldridFullscreenPass? _pickPass;
    private VeldridFullscreenPass? _focusPass;
    private bool _nativePickFailed;
    internal long PickTexelsRead { get; private set; }
    internal int FocusDepthReads { get; private set; }

    private Texture PickStaging => _pickStaging ??= _device.ResourceFactory.CreateTexture(
        TextureDescription.Texture2D(3, 3, 1, 1, PixelFormat.R32_Float, TextureUsage.Staging));

    // Focus uses the rendered depth, not the ID pass: helpers are not surfaces
    // and depth-write-disabled geometry must not hide a focus target.
    internal unsafe float ReadFocusDepth(DepthOfFieldFocusTarget target, ivec2 point)
    {
        if (!_recording || _target?.DepthTextureView is not { } depth)
            throw new InvalidOperationException("Focus picking requires a scene frame with depth.");
        EnsureSceneCleared();
        _focusPass ??= new VeldridFullscreenPass(_device, "focus_depth.frag");
        _focusPass.ClearUniforms();
        bool pointOnly = target == DepthOfFieldFocusTarget.PickPoint;
        _focusPass.Set("uPointOnly", pointOnly);
        _focusPass.Set("uNearest", target == DepthOfFieldFocusTarget.Foreground);
        _focusPass.Set("uPoint", point);
        uint w = _target.Width, h = _target.Height;
        VeldridFramebuffer reduced;
        do
        {
            w = pointOnly ? 1u : (w + 3) / 4;
            h = pointOnly ? 1u : (h + 3) / 4;
            reduced = new VeldridFramebuffer(_device, w, h, hasDepth: false, colorFormat: PixelFormat.R32_Float);
            _frameResources.Add(reduced);
            _focusPass.SetTexture("uDepth", depth, _pointSampler);
            _focusPass.Draw(_commands, reduced.Framebuffer);
            depth = reduced.ColorTextureView;
        } while (w > 1 || h > 1);
        var staging = PickStaging;
        _commands.CopyTexture(reduced.ColorTexture, 0, 0, 0, 0, 0, staging, 0, 0, 0, 0, 0, 1, 1, 1, 1);
        _commands.End();
        _recording = false;
        SubmitPickAndWait();
        var mapped = _device.Map(staging, MapMode.Read);
        float result;
        try { result = *(float*)mapped.Data; }
        finally { _device.Unmap(staging); }
        _focusPass.ReleaseFrame();
        // The camera effects that consume the new focus distance still belong to this frame.
        _commands.Begin();
        _recording = true;
        FocusDepthReads++;
        return result;
    }

    private void SubmitPickAndWait()
    {
        _device.SubmitCommands(_commands, _frameFence);
        _device.WaitForFence(_frameFence);
        _device.ResetFence(_frameFence);
    }

    private VeldridMesh PreparePickGeometry(VeldridFullscreenPass pass, Mesh mesh, mat4 model, mat4 viewProj, bool blur)
    {
        SetGeometryUniforms(pass, mesh, model);
        pass.Set("uMVP", viewProj * model);
        pass.Set("uAlpha", mesh.Alpha);
        pass.Set("uBlendColor", mesh.BlendColor);
        pass.Set("uForceOpaque", mesh.PickOnly);
        pass.Set("uAlphaClipEnabled", mesh.AlphaMode is MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);
        pass.Set("uAlphaHashed", mesh.AlphaMode == MaterialAlphaMode.Hashed);
        pass.Set("uAlphaClipThreshold", mesh.AlphaClipThreshold);
        bool uv = mesh.TexCoords.Count == mesh.Vertices.Count;
        bool useTexture = !mesh.PickOnly && uv && mesh.TextureId != 0;
        bool useMask = !mesh.PickOnly && uv && mesh.AlphaMaskTextureId != 0 && mesh.AlphaMaskTextureId != mesh.TextureId;
        pass.Set("uUseTexture", useTexture);
        pass.Set("uUseAlphaMask", useMask);
        pass.SetTexture("uTexture", ImportTexture(useTexture ? mesh.TextureId : 0).TextureView, blur ? _linearSampler : _pointSampler);
        var mask = ImportTexture(useMask ? mesh.AlphaMaskTextureId : 0, out bool linear);
        pass.SetTexture("uAlphaMask", mask.TextureView, linear ? _linearSampler : _pointSampler);
        return GetDrawGeometry(mesh);
    }

    // Null requests the legacy picker. A successful pick on empty space is a distinct result.
    internal PickSamples? ReadPick(uint width, uint height, int x, int y, mat4 viewProj,
        bool surfacesOnly, bool neighbors, Action<DrawPickMesh> visit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_recording) throw new InvalidOperationException("Picking must run between scene passes.");
        if ((uint)x >= width || (uint)y >= height) throw new ArgumentOutOfRangeException(nameof(x), "Pick is outside the viewport.");
        if (_nativePickFailed) return null;
        CompleteSubmission();
        try
        {
            return ReadTile(width, height, x, y, viewProj, surfacesOnly, neighbors, visit);
        }
        catch (Exception ex)
        {
            _nativePickFailed = true;
            Console.Error.WriteLine($"[Veldrid] Native picking failed; using OpenGL picking for this device: {ex}");
            return null;
        }
        finally
        {
            _pickPass?.ReleaseFrame();
            ReleaseTransientResources();
            // A pick visits only a subset. Don't evict geometry used by the last displayed frame.
            _seenStaticGeometry.Clear();
        }
    }

    private unsafe PickSamples ReadTile(uint width, uint height, int x, int y, mat4 viewProj,
        bool surfacesOnly, bool neighbors, Action<DrawPickMesh> visit)
    {
        const uint size = 3;
        const PixelFormat format = PixelFormat.R32_Float;
        int radius = neighbors ? 1 : 0;
        int left = Math.Max(0, x - radius), bottom = Math.Max(0, y - radius);
        uint cols = (uint)(Math.Min((int)width - 1, x + radius) - left + 1);
        uint rows = (uint)(Math.Min((int)height - 1, y + radius) - bottom + 1);
        var viewport = new Viewport(-left, -bottom, width, height, 0f, 1f);
        var crop = mat4.Identity;
        crop.m00 = (float)width / cols; crop.m30 = ((float)width - 2f * left) / cols - 1f;
        crop.m11 = (float)height / rows; crop.m31 = ((float)height - 2f * bottom) / rows - 1f;
        mat4 tileViewProj = crop * viewProj;
        bool started = false;
        try
        {
            visit((mesh, model, owner, blur) =>
            {
                if (mesh.Vertices.Count == 0) return;
                // Test in local space so parent shear and mirrored scale stay conservative.
                // Skinned/bent/cloth/wind geometry need not fit the authored sphere.
                if (CanCacheGeometry(mesh) && mesh.BoundingSphereRadius > 0 &&
                    !Frustum.FromViewProj(tileViewProj * model).TestSphere(mesh.BoundingSphereCenter, mesh.BoundingSphereRadius))
                    return;
                if (!started)
                {
                    _pickTile ??= new VeldridFramebuffer(_device, size, size, colorFormat: format, depthFormat: PixelFormat.R32_Float);
                    _pickPass ??= new VeldridFullscreenPass(_device, "pick.frag", "pick.vert", MeshPositionUvLayout, remapClipZ: true);
                    _commands.Begin();
                    started = true;
                    _commands.SetFramebuffer(_pickTile.Framebuffer);
                    _commands.ClearColorTarget(0, surfacesOnly ? RgbaFloat.White : RgbaFloat.Clear);
                    _commands.ClearDepthStencil(1f);
                }
                _pickPass!.ClearUniforms();
                _pickPass.Set("uPickOrigin", new vec2(left, bottom));
                _pickPass.Set("uPickId", owner.PickColorId & 0xFFFFFF);
                _pickPass.Set("uPickDepth", surfacesOnly);
                var geometry = PreparePickGeometry(_pickPass, mesh, model, viewProj, blur);
                _pickPass.Draw(_commands, _pickTile!.Framebuffer, vertexBuffer: geometry.VertexBuffer,
                    depthTest: true, depthWrite: true, cull: surfacesOnly ? FaceCulling(mesh) : FaceCullMode.None, issueDraw: false);
                // Preserve the original projection and raster sample locations; move the viewport,
                // not the camera. The scissor clips rasterization to the neighborhood we will read.
                _commands.SetViewport(0, viewport);
                _commands.SetScissorRect(0, 0, 0, cols, rows);
                geometry.Draw(_commands);
            });
            if (!started) return PickSamples.Miss;
            _commands.CopyTexture(_pickTile!.ColorTexture, 0, 0, 0, 0, 0, PickStaging, 0, 0, 0, 0, 0, cols, rows, 1, 1);
        }
        finally { if (started) _commands.End(); }
        SubmitPickAndWait();
        var mapped = _device.Map(PickStaging, MapMode.Read);
        try
        {
            int cx = x - left, cy = y - bottom;
            float At(int col, int row) => (uint)col < cols && (uint)row < rows
                ? ((float*)((byte*)mapped.Data + row * mapped.RowPitch))[col] : 1f;
            PickTexelsRead += cols * rows;
            return surfacesOnly
                ? new PickSamples(0, At(cx, cy), At(cx - 1, cy), At(cx + 1, cy), At(cx, cy - 1), At(cx, cy + 1))
                : new PickSamples((int)At(cx, cy), 1f);
        }
        finally { _device.Unmap(PickStaging); }
    }
}
