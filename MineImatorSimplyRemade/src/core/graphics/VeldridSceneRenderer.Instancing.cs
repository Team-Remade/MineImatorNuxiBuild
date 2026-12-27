using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

public sealed partial class VeldridSceneRenderer
{
    private readonly List<VeldridInstanceTransform> _instanceTransforms = new();
    private DeviceBuffer? _instanceTransformBuffer;

    internal int NativeInstancedDrawCalls { get; private set; }
    internal int NativeInstancedMeshes { get; private set; }

    internal bool CanInstanceScene(Mesh mesh) => mesh.IsInstanceable && !UsesMaterialPass(mesh) && !mesh.IsFogVolume;

    internal void ReserveInstanceTransforms(int maximumTransforms)
    {
        if (maximumTransforms <= 0) return;
        uint transformSize = (uint)Marshal.SizeOf<VeldridInstanceTransform>();
        uint requiredBytes = checked((uint)maximumTransforms * transformSize);
        if (_instanceTransformBuffer != null && _instanceTransformBuffer.SizeInBytes >= requiredBytes) return;

        uint capacity = Math.Max(4096, requiredBytes);
        if (_instanceTransformBuffer != null)
        {
            capacity = Math.Max(capacity, checked(_instanceTransformBuffer.SizeInBytes * 2));
            _frameResources.Add(_instanceTransformBuffer);
        }
        _instanceTransformBuffer = _device.ResourceFactory.CreateBuffer(new BufferDescription(
            capacity, BufferUsage.VertexBuffer | BufferUsage.Dynamic));
    }

    internal void DrawInstanced(Mesh mesh, IReadOnlyList<mat4> models, bool forceUnshaded = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_recording) throw new InvalidOperationException("BeginFrame must be called before DrawInstanced.");
        if (models.Count < 2) throw new ArgumentException("An instanced draw requires at least two transforms.", nameof(models));
        if (!CanInstanceScene(mesh)) throw new ArgumentException("The mesh requires an individual native draw.", nameof(mesh));
        if (mesh.PickOnly || mesh.Vertices.Count == 0 || mesh.Alpha <= 0) return;

        int firstTransform = _instanceTransforms.Count;
        for (int i = 0; i < models.Count; i++)
            _instanceTransforms.Add(VeldridInstanceTransform.FromMatrices(models[i], _viewProjection * models[i]));

        uint transformSize = (uint)Marshal.SizeOf<VeldridInstanceTransform>();
        uint requiredBytes = checked((uint)_instanceTransforms.Count * transformSize);
        if (_instanceTransformBuffer == null || _instanceTransformBuffer.SizeInBytes < requiredBytes)
            throw new InvalidOperationException("Reserve instance transforms before recording scene draws.");

        VeldridMesh gpuMesh = GetDrawGeometry(mesh);
        var pass = _fastPreview ? _nativeInstancedFastPreviewPass! : _nativeInstancedScenePass!;
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMaterialBinding))
            BindSceneMaterial(pass, mesh, models[0], forceUnshaded, frameStateBound: true);
        pass.Draw(_commands, _target!.Framebuffer, MaterialBlend(mesh), gpuMesh.VertexBuffer, gpuMesh.VertexCount,
            depthTest: !mesh.DepthTestDisabled,
            depthWrite: !mesh.DepthTestDisabled && !mesh.DepthWriteDisabled && !mesh.RequiresTranslucentPass,
            cull: FaceCulling(mesh), fill: _wireframe ? PolygonFillMode.Wireframe : PolygonFillMode.Solid,
            writeAuxiliaryAttachments: _writeAuxiliaryAttachments && !mesh.RequiresTranslucentPass, issueDraw: false);
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMeshDraw))
            gpuMesh.DrawInstancedScene(_commands, _instanceTransformBuffer, (uint)models.Count, (uint)firstTransform);
        _lastMaterialUniformMesh = mesh;
        _lastMaterialUniformHasUvs = mesh.TexCoords.Count == mesh.Vertices.Count;
        _lastMaterialBlurTexture = mesh.BlurTexture;
        NativeInstancedDrawCalls++;
        NativeInstancedMeshes += models.Count;
        FrameProfiler.Shared.Count(ProfileCounter.InstancedDrawCalls);
        FrameProfiler.Shared.Count(ProfileCounter.InstancedMeshes, models.Count);
        FrameProfiler.Shared.Count(ProfileCounter.MeshesSubmitted, models.Count);
        _hasDraws = true;
    }

    private void UploadInstanceTransforms()
    {
        if (_instanceTransforms.Count == 0) return;
        if (_instanceTransformBuffer == null)
            throw new InvalidOperationException("Instance transform storage was not reserved.");
        _device.UpdateBuffer(_instanceTransformBuffer, 0, CollectionsMarshal.AsSpan(_instanceTransforms));
    }
}