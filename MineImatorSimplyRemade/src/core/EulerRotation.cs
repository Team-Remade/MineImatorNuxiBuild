using MineImatorSimplyRemade.core.math;

namespace MineImatorSimplyRemade.core;

internal static class EulerRotation
{
    // Scene transforms use Rz * Ry * Rx. A reference selects the equivalent
    // Euler branch and winding without changing the underlying orientation.
    public static vec3 FromMatrix(mat4 matrix, vec3? reference = null)
    {
        float cosY = MathF.Sqrt(matrix.m00 * matrix.m00 + matrix.m01 * matrix.m01);
        float y = MathF.Atan2(-matrix.m02, cosY);
        if (cosY <= 1e-6f)
        {
            float coupled = MathF.Atan2(-matrix.m21, matrix.m11);
            if (reference is not { } pole) return new vec3(coupled, y, 0f);

            // At the pole only x - sign(y) * z is observable. Split the
            // correction between the two axes instead of resetting either.
            float sign = MathF.CopySign(1f, y);
            float previous = pole.x - sign * pole.z;
            float halfDelta = MathF.IEEERemainder(coupled - previous, MathF.Tau) * 0.5f;
            return new vec3(pole.x + halfDelta, Unwrap(y, pole.y), pole.z - sign * halfDelta);
        }

        vec3 primary = new(MathF.Atan2(matrix.m12, matrix.m22), y, MathF.Atan2(matrix.m01, matrix.m00));
        if (reference is not { } near) return primary;

        vec3 alternate = Near(new vec3(primary.x + MathF.PI, MathF.PI - y, primary.z + MathF.PI), near);
        primary = Near(primary, near);
        return (alternate - near).LengthSqr < (primary - near).LengthSqr ? alternate : primary;
    }

    private static vec3 Near(vec3 angle, vec3 reference) =>
        new(Unwrap(angle.x, reference.x), Unwrap(angle.y, reference.y), Unwrap(angle.z, reference.z));

    private static float Unwrap(float angle, float reference) =>
        reference + MathF.IEEERemainder(angle - reference, MathF.Tau);
}
