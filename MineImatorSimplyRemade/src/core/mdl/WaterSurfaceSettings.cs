using MineImatorSimplyRemade.core.math;
using System.Numerics;

namespace MineImatorSimplyRemade.core.mdl;

internal readonly record struct WaterSurfaceSettings(bool Enabled, float Roughness, float Strength, float Speed, float Scale,
    int Detail, bool MimicRtx = false, int RtxStyle = 0)
{
    internal static WaterSurfaceSettings Default => new(true, 0f, 1f, 1f, 1f, 6);
    internal const float WaterIor = 1.333f;

    internal WaterSurfaceSettings Validated() => new(Enabled, Bounded(Roughness, 0f, 1f, 0f),
        Bounded(Strength, 0f, 1f, 1f), Bounded(Speed, 0f, 10f, 1f), Bounded(Scale, 0.01f, 10f, 1f),
        Math.Clamp(Detail, 1, 8), MimicRtx, Math.Clamp(RtxStyle, 0, 1));

    internal vec4 Waves(float seconds) => new(Strength, seconds * Speed, Scale, Detail);
    internal vec4 RtxOptics => !MimicRtx ? vec4.Zero : RtxStyle == 1
        ? new vec4(0.35f, 0.78f, 0.82f, 0.78f)
        : new vec4(0.94f, 0.99f, 1f, 0.98f);

    // CPU reference for water_waves.glsl.
    internal static Vector3 WaveNormal(Vector3 normal, Vector3 world, Vector4 waves)
    {
        float upward = Math.Clamp((normal.Y - 0.8f) / 0.1f, 0f, 1f);
        float blend = waves.X * upward * upward * (3f - 2f * upward);
        if (blend <= 0f) return normal;

        Vector2 position = new Vector2(world.X, world.Z) * (16f / Math.Max(waves.Z * 0.75f, 0.01f));
        Vector2 slope = Vector2.Zero;
        for (int i = 0; i < (int)waves.W && i < 8; i++)
        {
            (float sin, float cos) = MathF.SinCos(i * 0.82f);
            Vector2 axis = new(cos, sin);
            Vector2 across = new(-sin, cos);
            float frequency = 0.16f * MathF.Pow(1.45f, i);
            float offset = i * 2.4f;
            float warp = Vector2.Dot(position, across) * frequency * 0.37f + offset * 1.618f;
            float phase = Vector2.Dot(position, axis) * frequency + waves.Y * 1.8f * MathF.Pow(1.35f, i)
                          + offset + MathF.Sin(warp) * 0.55f;
            slope += (axis + across * (0.55f * 0.37f * MathF.Cos(warp))) *
                     (0.012f * MathF.Pow(0.76f, i) * MathF.Cos(phase));
        }
        return Vector3.Normalize(Vector3.Lerp(normal, Vector3.Normalize(new Vector3(-slope.X, 1f, -slope.Y)), blend));
    }

    private static float Bounded(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
