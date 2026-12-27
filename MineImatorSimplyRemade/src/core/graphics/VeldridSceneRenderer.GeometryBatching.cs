using System.Buffers;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

public sealed partial class VeldridSceneRenderer
{
    private sealed class CombinedGeometry
    {
        internal readonly Mesh[] Sources;
        internal readonly int[] Versions;
        internal VeldridMesh? FullGpuMesh;
        internal VeldridMesh? CompactGpuMesh;

        internal CombinedGeometry(IReadOnlyList<Mesh> sources)
        {
            Sources = new Mesh[sources.Count];
            Versions = new int[sources.Count];
            for (int i = 0; i < sources.Count; i++)
            {
                Sources[i] = sources[i];
                Versions[i] = sources[i].GeometryVersion;
            }
        }

        internal bool Matches(IReadOnlyList<Mesh> sources)
        {
            if (sources.Count != Sources.Length) return false;
            for (int i = 0; i < sources.Count; i++)
                if (!ReferenceEquals(sources[i], Sources[i]) || sources[i].GeometryVersion != Versions[i])
                    return false;
            return true;
        }
    }

    private readonly Dictionary<Mesh, CombinedGeometry> _combinedStaticGeometry =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Mesh, (int Version, VeldridMesh Mesh)> _staticSceneGeometry =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Mesh>[] _combinedGeometryByView =
        [new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance),
         new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)];
    private readonly HashSet<Mesh>[] _staticSceneGeometryByView =
        [new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance),
         new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)];
    private HashSet<Mesh> _seenCombinedGeometry => _combinedGeometryByView[(int)_view];
    private HashSet<Mesh> _seenStaticSceneGeometry => _staticSceneGeometryByView[(int)_view];

    internal int NativeCombinedDrawCalls { get; private set; }
    internal int NativeCombinedMeshes { get; private set; }

    internal bool CanCombineScene(Mesh mesh) =>
        _nativeScenePass != null && !UsesMaterialPass(mesh) && !mesh.IsFogVolume &&
        mesh.CanCombineGeometryWith(mesh);

    internal bool CanUseStaticVertexLayout(Mesh mesh) =>
        _nativeStaticScenePass != null && !UsesMaterialPass(mesh) &&
        !mesh.IsFogVolume && mesh.SupportsStaticVertexLayout;

    internal void DrawCombinedScene(Mesh mesh, IReadOnlyList<Mesh> meshes, mat4 model, bool forceUnshaded = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_recording) throw new InvalidOperationException("BeginFrame must be called before DrawCombinedScene.");
        if (meshes.Count < 2 || !ReferenceEquals(meshes[0], mesh))
            throw new ArgumentException("A combined draw requires at least two meshes led by the representative mesh.", nameof(meshes));

        for (int i = 0; i < meshes.Count; i++)
        {
            if (!CanCombineScene(meshes[i]) || (i > 0 && !mesh.CanCombineGeometryWith(meshes[i])))
                throw new ArgumentException("The meshes do not share compatible native scene state.", nameof(meshes));
        }

        bool staticGeometry = CanUseStaticVertexLayout(mesh);
        VeldridMesh gpuMesh = GetCombinedDrawGeometry(meshes, staticGeometry);
        var pass = staticGeometry
            ? _fastPreview ? _nativeStaticFastPreviewPass! : _nativeStaticScenePass!
            : _fastPreview ? _nativeFastPreviewPass! : _nativeScenePass!;
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMaterialBinding))
            BindSceneMaterial(pass, mesh, model, forceUnshaded, frameStateBound: true);
        pass.Draw(_commands, _target!.Framebuffer, MaterialBlend(mesh), gpuMesh.VertexBuffer, gpuMesh.VertexCount,
            depthTest: !mesh.DepthTestDisabled,
            depthWrite: !mesh.DepthTestDisabled && !mesh.DepthWriteDisabled && !mesh.RequiresTranslucentPass,
            cull: FaceCulling(mesh), fill: _wireframe ? PolygonFillMode.Wireframe : PolygonFillMode.Solid,
            writeAuxiliaryAttachments: _writeAuxiliaryAttachments && !mesh.RequiresTranslucentPass, issueDraw: false);
        using (FrameProfiler.Shared.Measure(ProfileStage.VeldridMeshDraw))
            gpuMesh.Draw(_commands);

        if (staticGeometry)
            FrameProfiler.Shared.Count(ProfileCounter.VeldridStaticVertexDrawCalls);
        _lastMaterialUniformMesh = mesh;
        _lastMaterialUniformHasUvs = mesh.TexCoords.Count == mesh.Vertices.Count;
        _lastMaterialBlurTexture = mesh.BlurTexture;
        _hasDraws = true;
        NativeCombinedDrawCalls++;
        NativeCombinedMeshes += meshes.Count;
        FrameProfiler.Shared.Count(ProfileCounter.CombinedGeometryDrawCalls);
        FrameProfiler.Shared.Count(ProfileCounter.CombinedGeometryMeshes, meshes.Count);
        FrameProfiler.Shared.Count(ProfileCounter.MeshesSubmitted, meshes.Count);
    }

    private VeldridMesh GetStaticSceneGeometry(Mesh mesh)
    {
        _seenStaticSceneGeometry.Add(mesh);
        if (_staticSceneGeometry.TryGetValue(mesh, out var cached) &&
            cached.Version == mesh.GeometryVersion)
            return cached.Mesh;

        VeldridStaticSceneVertex[] vertices =
            ArrayPool<VeldridStaticSceneVertex>.Shared.Rent(mesh.Vertices.Count);
        try
        {
            BuildStaticPreviewVertices(mesh, vertices.AsSpan(0, mesh.Vertices.Count));
            var gpuMesh = new VeldridMesh();
            try
            {
                gpuMesh.UploadStaticSceneVertices(_device, vertices.AsSpan(0, mesh.Vertices.Count));
                if (mesh.Indices is { Length: > 0 } indices)
                {
                    foreach (uint index in indices)
                        if (index >= mesh.Vertices.Count)
                            throw new ArgumentException("Mesh index exceeds vertex count.", nameof(mesh));
                    gpuMesh.UploadIndices(_device, indices);
                }
            }
            catch
            {
                gpuMesh.Dispose();
                throw;
            }

            if (cached.Mesh != null) _frameResources.Add(cached.Mesh);
            _staticSceneGeometry[mesh] = (mesh.GeometryVersion, gpuMesh);
            return gpuMesh;
        }
        finally
        {
            ArrayPool<VeldridStaticSceneVertex>.Shared.Return(vertices);
        }
    }

    private VeldridMesh GetCombinedDrawGeometry(IReadOnlyList<Mesh> meshes, bool compact)
    {
        Mesh key = meshes[0];
        _seenCombinedGeometry.Add(key);
        bool found = _combinedStaticGeometry.TryGetValue(key, out var cached);
        if (!found || !cached!.Matches(meshes))
        {
            if (cached != null)
            {
                if (cached.FullGpuMesh != null) _frameResources.Add(cached.FullGpuMesh);
                if (cached.CompactGpuMesh != null) _frameResources.Add(cached.CompactGpuMesh);
            }
            cached = new CombinedGeometry(meshes);
            _combinedStaticGeometry[key] = cached;
        }
        VeldridMesh? cachedMesh = compact ? cached.CompactGpuMesh : cached.FullGpuMesh;
        if (cachedMesh != null) return cachedMesh;

        int vertexCount = 0;
        int indexCount = 0;
        foreach (var source in meshes)
        {
            vertexCount = checked(vertexCount + source.Vertices.Count);
            indexCount = checked(indexCount +
                (source.Indices is { Length: > 0 } indices ? indices.Length : source.Vertices.Count));
        }

        uint[] indicesBuffer = ArrayPool<uint>.Shared.Rent(indexCount);
        try
        {
            VeldridVertex[]? fullVertices = compact ? null : ArrayPool<VeldridVertex>.Shared.Rent(vertexCount);
            VeldridStaticSceneVertex[]? compactVertices =
                compact ? ArrayPool<VeldridStaticSceneVertex>.Shared.Rent(vertexCount) : null;
            int vertexOffset = 0;
            int indexOffset = 0;
            try
            {
                foreach (var source in meshes)
                {
                    int sourceVertexCount = source.Vertices.Count;
                    if (compact)
                        BuildStaticPreviewVertices(source,
                            compactVertices!.AsSpan(vertexOffset, sourceVertexCount));
                    else
                        VeldridSceneRenderer.BuildVertices(source,
                            fullVertices!.AsSpan(vertexOffset, sourceVertexCount));
                    if (source.Indices is { Length: > 0 } sourceIndices)
                    {
                        foreach (uint index in sourceIndices)
                        {
                            if (index >= sourceVertexCount)
                                throw new ArgumentException("Mesh index exceeds vertex count.", nameof(meshes));
                            indicesBuffer[indexOffset++] = checked(index + (uint)vertexOffset);
                        }
                    }
                    else
                    {
                        for (uint index = 0; index < sourceVertexCount; index++)
                            indicesBuffer[indexOffset++] = index + (uint)vertexOffset;
                    }
                    vertexOffset += sourceVertexCount;
                }

                var combinedMesh = new VeldridMesh();
                if (compact)
                    combinedMesh.UploadStaticSceneVertices(_device, compactVertices!.AsSpan(0, vertexCount));
                else
                    combinedMesh.UploadVertices(_device, fullVertices!.AsSpan(0, vertexCount));
                combinedMesh.UploadIndices(_device, indicesBuffer.AsSpan(0, indexCount));
                if (compact) cached.CompactGpuMesh = combinedMesh;
                else cached.FullGpuMesh = combinedMesh;
                return combinedMesh;
            }
            finally
            {
                if (fullVertices != null) ArrayPool<VeldridVertex>.Shared.Return(fullVertices);
                if (compactVertices != null)
                    ArrayPool<VeldridStaticSceneVertex>.Shared.Return(compactVertices);
            }
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(indicesBuffer);
        }
    }

    private static void BuildStaticPreviewVertices(Mesh mesh, Span<VeldridStaticSceneVertex> vertices)
    {
        if (vertices.Length < mesh.Vertices.Count)
            throw new ArgumentException("Destination is smaller than the mesh vertex count.", nameof(vertices));
        for (int i = 0; i < mesh.Vertices.Count; i++)
        {
            vertices[i] = new VeldridStaticSceneVertex
            {
                Position = mesh.RenderVertices[i],
                Normal = mesh.RenderNormals.Count == mesh.Vertices.Count
                    ? mesh.RenderNormals[i]
                    : mesh.Normals.Count == mesh.Vertices.Count ? mesh.Normals[i] : vec3.UnitY,
                TexCoord = mesh.TexCoords.Count == mesh.Vertices.Count ? mesh.TexCoords[i] : vec2.Zero
            };
        }
    }
}
