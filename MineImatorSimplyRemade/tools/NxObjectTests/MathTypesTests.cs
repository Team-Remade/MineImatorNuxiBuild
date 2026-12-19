using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.math;

internal static partial class Program
{
    private static void MathTypesConventions(Fixture _)
    {
        mat4 transform = mat4.Translate(new vec3(3f, -2f, 5f)) *
                         mat4.RotateZ(MathF.PI / 2f) *
                         mat4.Scale(new vec3(2f, 3f, 4f));
        vec3 transformed = transform * new vec3(1f, 2f, -1f);
        Near(new vec3(-3f, 0f, 1f), transformed, "column-vector transform composition");
        Near(new vec3(1f, 2f, -1f), transform.Inverse * transformed, "matrix inverse round trip");

        mat4 projection = mat4.Perspective(MathF.PI / 2f, 1f, 0.1f, 100f);
        vec4 nearClip = projection * new vec4(0f, 0f, -0.1f, 1f);
        vec4 farClip = projection * new vec4(0f, 0f, -100f, 1f);
        Near(-1f, nearClip.z / nearClip.w, "OpenGL near-plane clip depth");
        Near(1f, farClip.z / farClip.w, "OpenGL far-plane clip depth");

        Equal(8, Marshal.SizeOf<vec2>(), "vec2 packed size");
        Equal(12, Marshal.SizeOf<vec3>(), "vec3 packed size");
        Equal(16, Marshal.SizeOf<vec4>(), "vec4 packed size");
        Equal(16, Marshal.SizeOf<ivec4>(), "ivec4 packed size");
        Equal(64, Marshal.SizeOf<mat4>(), "mat4 packed size");
        Equal(16, Marshal.OffsetOf<mat4>(nameof(mat4.m10)).ToInt32(), "mat4 second column offset");
        Equal(48, Marshal.OffsetOf<mat4>(nameof(mat4.m30)).ToInt32(), "mat4 translation column offset");
        Equal(132, Marshal.SizeOf<VeldridVertex>(), "native vertex packed size");
        Equal(32, Marshal.OffsetOf<VeldridVertex>(nameof(VeldridVertex.BoneIndices)).ToInt32(), "vertex bone-index offset");
        Equal(64, Marshal.OffsetOf<VeldridVertex>(nameof(VeldridVertex.InstanceM0)).ToInt32(), "vertex instance-matrix offset");
        Equal(128, Marshal.OffsetOf<VeldridVertex>(nameof(VeldridVertex.BendSourceSegmentPosition)).ToInt32(), "vertex bend offset");
    }
}