using System;
using System.Buffers;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.math;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

[StructLayout(LayoutKind.Sequential)]
public struct VeldridVertex
{
    public vec3 Position;
    public vec3 Normal;
    public vec2 TexCoord;
    public ivec4 BoneIndices;
    public vec4 BoneWeights;
    public vec4 InstanceM0;
    public vec4 InstanceM1;
    public vec4 InstanceM2;
    public vec4 InstanceM3;
    public float BendSourceSegmentPosition;

    public static readonly VertexLayoutDescription LayoutDescription = new(
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3),
        new VertexElementDescription("Normal", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3),
        new VertexElementDescription("TexCoord", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2),
        new VertexElementDescription("BoneIndices", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Int4),
        new VertexElementDescription("BoneWeights", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
        new VertexElementDescription("InstanceM0", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
        new VertexElementDescription("InstanceM1", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
        new VertexElementDescription("InstanceM2", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
        new VertexElementDescription("InstanceM3", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4),
        new VertexElementDescription("BendSourceSegmentPosition", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float1)
    );

    private static readonly uint VertexStride = (uint)Marshal.SizeOf<VeldridVertex>();

    internal static readonly VertexLayoutDescription InstancedBaseLayoutDescription = new(VertexStride, 0,
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3, 0),
        new VertexElementDescription("Normal", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3, 12),
        new VertexElementDescription("TexCoord", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2, 24),
        new VertexElementDescription("BoneIndices", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Int4, 32),
        new VertexElementDescription("BoneWeights", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 48));

    internal static readonly VertexLayoutDescription InstancedBendLayoutDescription = new(VertexStride, 0,
        new VertexElementDescription("BendSourceSegmentPosition", VertexElementSemantic.TextureCoordinate,
            VertexElementFormat.Float1, 128));
}

[StructLayout(LayoutKind.Sequential)]
internal struct VeldridStaticSceneVertex
{
    public vec3 Position;
    public vec3 Normal;
    public vec2 TexCoord;

    internal static readonly VertexLayoutDescription LayoutDescription = new(
        (uint)Marshal.SizeOf<VeldridStaticSceneVertex>(), 0,
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3, 0),
        new VertexElementDescription("Normal", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3, 12),
        new VertexElementDescription("TexCoord", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2, 24));
}

[StructLayout(LayoutKind.Sequential)]
internal struct VeldridInstanceTransform
{
    public vec4 Model0, Model1, Model2, Model3;
    public vec4 Mvp0, Mvp1, Mvp2, Mvp3;

    public static readonly VertexLayoutDescription LayoutDescription = new(
        (uint)Marshal.SizeOf<VeldridInstanceTransform>(), 1,
        new VertexElementDescription("InstanceModel0", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 0),
        new VertexElementDescription("InstanceModel1", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 16),
        new VertexElementDescription("InstanceModel2", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 32),
        new VertexElementDescription("InstanceModel3", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 48),
        new VertexElementDescription("InstanceMvp0", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 64),
        new VertexElementDescription("InstanceMvp1", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 80),
        new VertexElementDescription("InstanceMvp2", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 96),
        new VertexElementDescription("InstanceMvp3", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4, 112));

    public static VeldridInstanceTransform FromMatrices(mat4 model, mat4 mvp) => new()
    {
        Model0 = new vec4(model.m00, model.m01, model.m02, model.m03),
        Model1 = new vec4(model.m10, model.m11, model.m12, model.m13),
        Model2 = new vec4(model.m20, model.m21, model.m22, model.m23),
        Model3 = new vec4(model.m30, model.m31, model.m32, model.m33),
        Mvp0 = new vec4(mvp.m00, mvp.m01, mvp.m02, mvp.m03),
        Mvp1 = new vec4(mvp.m10, mvp.m11, mvp.m12, mvp.m13),
        Mvp2 = new vec4(mvp.m20, mvp.m21, mvp.m22, mvp.m23),
        Mvp3 = new vec4(mvp.m30, mvp.m31, mvp.m32, mvp.m33)
    };
}

[StructLayout(LayoutKind.Sequential)]
public struct VeldridSkinningData
{
    public ivec4 BoneIndices;
    public vec4 BoneWeights;

    public static readonly VertexLayoutDescription LayoutDescription = new(
        new VertexElementDescription("BoneIndices", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Int4),
        new VertexElementDescription("BoneWeights", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float4)
    );
}

public class VeldridMesh : IDisposable
{
    public DeviceBuffer? VertexBuffer { get; private set; }
    public DeviceBuffer? IndexBuffer { get; private set; }
    public DeviceBuffer? SkinningBuffer { get; private set; }

    public uint VertexCount { get; private set; }
    public uint IndexCount { get; private set; }
    public IndexFormat IndexElementFormat { get; private set; } = IndexFormat.UInt32;
    public bool IsIndexed => IndexBuffer != null && IndexCount > 0;
    public bool IsSkinned => SkinningBuffer != null;

    public void UploadVertices(GraphicsDevice gd, VeldridVertex[] vertices)
        => UploadVertices(gd, vertices.AsSpan());

    public void UploadVertices(GraphicsDevice gd, ReadOnlySpan<VeldridVertex> vertices)
        => UploadVertexData(gd, vertices);

    internal void UploadStaticSceneVertices(GraphicsDevice gd, ReadOnlySpan<VeldridStaticSceneVertex> vertices)
        => UploadVertexData(gd, vertices);

    private void UploadVertexData<T>(GraphicsDevice gd, ReadOnlySpan<T> vertices) where T : unmanaged
    {
        VertexBuffer?.Dispose();
        VertexCount = (uint)vertices.Length;
        if (VertexCount == 0) return;

        uint sizeInBytes = checked(VertexCount * (uint)Marshal.SizeOf<T>());
        VertexBuffer = gd.ResourceFactory.CreateBuffer(new BufferDescription(
            sizeInBytes,
            BufferUsage.VertexBuffer));

        gd.UpdateBuffer(VertexBuffer, 0, vertices);
    }

    public void UploadIndices(GraphicsDevice gd, uint[] indices)
        => UploadIndices(gd, indices.AsSpan());

    public void UploadIndices(GraphicsDevice gd, ReadOnlySpan<uint> indices)
    {
        IndexBuffer?.Dispose();
        IndexBuffer = null;
        IndexCount = (uint)indices.Length;
        if (IndexCount == 0) return;

        bool useUInt16 = FitsUInt16(indices);
        uint elementSize = useUInt16 ? (uint)sizeof(ushort) : (uint)sizeof(uint);
        uint sizeInBytes = checked(IndexCount * elementSize);
        IndexBuffer = gd.ResourceFactory.CreateBuffer(new BufferDescription(
            sizeInBytes,
            BufferUsage.IndexBuffer));

        if (useUInt16)
        {
            ushort[] packed = ArrayPool<ushort>.Shared.Rent(indices.Length);
            try
            {
                for (int i = 0; i < indices.Length; i++)
                    packed[i] = checked((ushort)indices[i]);
                gd.UpdateBuffer(IndexBuffer, 0, packed.AsSpan(0, indices.Length));
            }
            finally
            {
                ArrayPool<ushort>.Shared.Return(packed);
            }
            IndexElementFormat = IndexFormat.UInt16;
        }
        else
        {
            gd.UpdateBuffer(IndexBuffer, 0, indices);
            IndexElementFormat = IndexFormat.UInt32;
        }
    }

    internal void UpdateDynamic(GraphicsDevice gd, ReadOnlySpan<VeldridVertex> vertices, ReadOnlySpan<uint> indices)
    {
        VertexCount = checked((uint)vertices.Length);
        IndexCount = checked((uint)indices.Length);
        uint vertexBytes = checked(VertexCount * (uint)Marshal.SizeOf<VeldridVertex>());
        bool useUInt16 = FitsUInt16(indices);
        IndexFormat elementFormat = useUInt16 ? IndexFormat.UInt16 : IndexFormat.UInt32;
        uint indexElementSize = useUInt16 ? (uint)sizeof(ushort) : (uint)sizeof(uint);
        uint indexBytes = checked(IndexCount * indexElementSize);
        if (vertexBytes > 0)
        {
            if (VertexBuffer == null || VertexBuffer.SizeInBytes < vertexBytes)
            {
                VertexBuffer?.Dispose();
                VertexBuffer = gd.ResourceFactory.CreateBuffer(new BufferDescription(vertexBytes,
                    BufferUsage.VertexBuffer | BufferUsage.Dynamic));
            }
            gd.UpdateBuffer(VertexBuffer, 0, vertices);
        }
        if (indexBytes > 0)
        {
            if (IndexBuffer == null || IndexBuffer.SizeInBytes < indexBytes ||
                IndexElementFormat != elementFormat)
            {
                IndexBuffer?.Dispose();
                IndexBuffer = gd.ResourceFactory.CreateBuffer(new BufferDescription(indexBytes,
                    BufferUsage.IndexBuffer | BufferUsage.Dynamic));
            }
            if (useUInt16)
            {
                ushort[] packed = ArrayPool<ushort>.Shared.Rent(indices.Length);
                try
                {
                    for (int i = 0; i < indices.Length; i++)
                        packed[i] = checked((ushort)indices[i]);
                    gd.UpdateBuffer(IndexBuffer, 0, packed.AsSpan(0, indices.Length));
                }
                finally
                {
                    ArrayPool<ushort>.Shared.Return(packed);
                }
            }
            else
            {
                gd.UpdateBuffer(IndexBuffer, 0, indices);
            }
            IndexElementFormat = elementFormat;
        }
    }

    private static bool FitsUInt16(ReadOnlySpan<uint> indices)
    {
        foreach (uint index in indices)
            if (index > ushort.MaxValue)
                return false;
        return true;
    }

    public void UploadSkinning(GraphicsDevice gd, VeldridSkinningData[] skinning)
    {
        SkinningBuffer?.Dispose();
        if (skinning.Length == 0) return;

        uint sizeInBytes = (uint)(skinning.Length * Marshal.SizeOf<VeldridSkinningData>());
        SkinningBuffer = gd.ResourceFactory.CreateBuffer(new BufferDescription(
            sizeInBytes,
            BufferUsage.VertexBuffer));

        gd.UpdateBuffer(SkinningBuffer, 0, skinning);
    }

    public void Draw(CommandList cl, uint instanceCount = 1)
    {
        if (VertexBuffer == null || VertexCount == 0) return;

        cl.SetVertexBuffer(0, VertexBuffer);
        if (IsSkinned && SkinningBuffer != null)
        {
            cl.SetVertexBuffer(1, SkinningBuffer);
        }

        if (IsIndexed && IndexBuffer != null)
        {
            cl.SetIndexBuffer(IndexBuffer, IndexElementFormat);
            if (IndexElementFormat == IndexFormat.UInt16)
                FrameProfiler.Shared.Count(ProfileCounter.VeldridUInt16IndexDrawCalls);
            cl.DrawIndexed(IndexCount, instanceCount, 0, 0, 0);
        }
        else
        {
            cl.Draw(VertexCount, instanceCount, 0, 0);
        }
    }

    public void DrawInstanced(CommandList cl, DeviceBuffer instanceBuffer, uint instanceCount, uint instanceStart = 0)
    {
        if (VertexBuffer == null || VertexCount == 0 || instanceCount == 0) return;

        cl.SetVertexBuffer(0, VertexBuffer);
        uint instanceSlot = (uint)(IsSkinned && SkinningBuffer != null ? 2 : 1);
        if (IsSkinned && SkinningBuffer != null)
        {
            cl.SetVertexBuffer(1, SkinningBuffer);
        }
        cl.SetVertexBuffer(instanceSlot, instanceBuffer);

        if (IsIndexed && IndexBuffer != null)
        {
            cl.SetIndexBuffer(IndexBuffer, IndexElementFormat);
            if (IndexElementFormat == IndexFormat.UInt16)
                FrameProfiler.Shared.Count(ProfileCounter.VeldridUInt16IndexDrawCalls);
            cl.DrawIndexed(IndexCount, instanceCount, 0, 0, instanceStart);
        }
        else
        {
            cl.Draw(VertexCount, instanceCount, 0, instanceStart);
        }
    }

    internal void DrawInstancedScene(CommandList cl, DeviceBuffer instanceBuffer, uint instanceCount, uint instanceStart)
    {
        if (VertexBuffer == null || VertexCount == 0 || instanceCount == 0) return;

        cl.SetVertexBuffer(0, VertexBuffer);
        cl.SetVertexBuffer(1, instanceBuffer);
        // The last vertex-layout slot reads the bend coordinate from the regular vertex stream.
        cl.SetVertexBuffer(2, VertexBuffer);
        if (IsIndexed && IndexBuffer != null)
        {
            cl.SetIndexBuffer(IndexBuffer, IndexElementFormat);
            if (IndexElementFormat == IndexFormat.UInt16)
                FrameProfiler.Shared.Count(ProfileCounter.VeldridUInt16IndexDrawCalls);
            cl.DrawIndexed(IndexCount, instanceCount, 0, 0, instanceStart);
        }
        else
        {
            cl.Draw(VertexCount, instanceCount, 0, instanceStart);
        }
    }

    public void Dispose()
    {
        VertexBuffer?.Dispose();
        VertexBuffer = null;
        IndexBuffer?.Dispose();
        IndexBuffer = null;
        SkinningBuffer?.Dispose();
        SkinningBuffer = null;
    }
}
