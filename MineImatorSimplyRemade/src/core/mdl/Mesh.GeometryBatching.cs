using System.Buffers;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.mdl;

public partial class Mesh
{
    public static bool GeometryBatchingEnabled = true;

    private CombinedGeometry? _combinedGeometry;
    private static CombinedGeometry? _pendingCombinedGeometry;

    internal bool CanCombineGeometryWith(Mesh other) =>
        HasCompatibleCombinationGeometry(other) && InstanceStateEquals(other);

    internal bool HasCombinationGeometry =>
        GeometryBatchingEnabled && HasBatchableGeometry && !UsesScreenSpaceOptics &&
        GpuBend == null && _vertexFloats == 8 && (Indices?.Length ?? Vertices.Count) % 3 == 0;

    // Both meshes have already passed HasCombinationGeometry.
    internal bool CanCombineValidatedGeometryWithInDrawOrder(Mesh other) =>
        HasMatchingCombinationGeometry(other) && Unlit == other.Unlit && MaterialStateEquals(other);

    private bool HasCompatibleCombinationGeometry(Mesh other) =>
        HasCombinationGeometry && other.HasCombinationGeometry && HasMatchingCombinationGeometry(other);

    private bool HasMatchingCombinationGeometry(Mesh other) =>
        _gl == other._gl &&
        (TexCoords.Count == Vertices.Count) == (other.TexCoords.Count == other.Vertices.Count);

    internal void PrepareCombinedGeometry(List<Mesh> meshes)
    {
        if (_combinedGeometry == null || !_combinedGeometry.Matches(meshes))
        {
            _combinedGeometry?.Dispose();
            _combinedGeometry = null;
            _combinedGeometry = new CombinedGeometry(_gl, meshes);
        }
        _pendingCombinedGeometry = _combinedGeometry;
    }

    internal static void ClearPendingCombinedGeometry() => _pendingCombinedGeometry = null;

    // The source meshes remain editable and pickable. Only their consecutive colour draws are joined.
    private sealed class CombinedGeometry : IDisposable
    {
        private readonly GL _gl;
        private readonly Mesh[] _sources;
        private readonly int[] _versions;
        internal uint Vao;
        private uint _vbo, _ebo;
        private readonly uint _indexCount;

        internal bool Matches(List<Mesh> meshes)
        {
            if (meshes.Count != _sources.Length) return false;
            for (int i = 0; i < meshes.Count; i++)
                if (!ReferenceEquals(meshes[i], _sources[i]) || meshes[i].GeometryVersion != _versions[i])
                    return false;
            return true;
        }

        internal unsafe CombinedGeometry(GL gl, List<Mesh> meshes)
        {
            _gl = gl;
            _sources = meshes.ToArray();
            _versions = new int[meshes.Count];
            int floatCount = 0, indexCount = 0;
            for (int i = 0; i < meshes.Count; i++)
            {
                var mesh = meshes[i];
                _versions[i] = mesh.GeometryVersion;
                floatCount = checked(floatCount + mesh._baseVertexData!.Length);
                indexCount = checked(indexCount + (mesh.Indices?.Length ?? mesh.Vertices.Count));
            }
            _indexCount = checked((uint)indexCount);
            float[] vertices = ArrayPool<float>.Shared.Rent(floatCount);
            uint[] indices = ArrayPool<uint>.Shared.Rent(indexCount);
            try
            {
                int floatOffset = 0, indexOffset = 0;
                uint vertexOffset = 0;
                foreach (var mesh in meshes)
                {
                    mesh._baseVertexData!.CopyTo(vertices, floatOffset);
                    if (mesh.Indices is { } sourceIndices)
                        foreach (uint index in sourceIndices)
                            indices[indexOffset++] = checked(index + vertexOffset);
                    else
                        for (uint index = 0; index < mesh.Vertices.Count; index++)
                            indices[indexOffset++] = index + vertexOffset;
                    floatOffset += mesh._baseVertexData.Length;
                    vertexOffset += (uint)mesh.Vertices.Count;
                }

                gl.GetInteger(GLEnum.VertexArrayBinding, out int previousVao);
                gl.GetInteger(GLEnum.ArrayBufferBinding, out int previousBuffer);
                try
                {
                    Vao = gl.GenVertexArray();
                    _vbo = gl.GenBuffer();
                    _ebo = gl.GenBuffer();
                    gl.BindVertexArray(Vao);
                    gl.BindBuffer(GLEnum.ArrayBuffer, _vbo);
                    fixed (float* data = vertices)
                        gl.BufferData(GLEnum.ArrayBuffer, checked((nuint)floatCount * sizeof(float)), data, GLEnum.StaticDraw);
                    gl.BindBuffer(GLEnum.ElementArrayBuffer, _ebo);
                    fixed (uint* data = indices)
                        gl.BufferData(GLEnum.ElementArrayBuffer, checked((nuint)indexCount * sizeof(uint)), data, GLEnum.StaticDraw);
                    gl.VertexAttribPointer(0, 3, GLEnum.Float, false, 8 * sizeof(float), (void*)0);
                    gl.VertexAttribPointer(1, 3, GLEnum.Float, false, 8 * sizeof(float), (void*)(3 * sizeof(float)));
                    gl.VertexAttribPointer(2, 2, GLEnum.Float, false, 8 * sizeof(float), (void*)(6 * sizeof(float)));
                    for (uint attribute = 0; attribute < 3; attribute++)
                        gl.EnableVertexAttribArray(attribute);
                }
                finally
                {
                    gl.BindVertexArray((uint)previousVao);
                    gl.BindBuffer(GLEnum.ArrayBuffer, (uint)previousBuffer);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(vertices);
                ArrayPool<uint>.Shared.Return(indices);
            }
        }

        internal unsafe void Draw() =>
            _gl.DrawElements(GLEnum.Triangles, _indexCount, GLEnum.UnsignedInt, (void*)0);

        public void Dispose()
        {
            if (_renderBatchGl == _gl && _batchVao == Vao) _batchVao = 0;
            if (Vao != 0) _gl.DeleteVertexArray(Vao);
            if (_vbo != 0) _gl.DeleteBuffer(_vbo);
            if (_ebo != 0) _gl.DeleteBuffer(_ebo);
            Vao = _vbo = _ebo = 0;
        }
    }
}
