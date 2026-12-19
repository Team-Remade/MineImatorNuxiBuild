using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl.mineImator;

namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static class BendIkSolver
{
    private const float DegreesToRadians = MathF.PI / 180f;
    private const float RadiansToDegrees = 180f / MathF.PI;
    private const float FullTurn = 2f * MathF.PI;

    internal static vec3 Solve(MiBoneSceneObject owner, CopyConstraint constraint, mat4 world, mat4 target)
    {
        if (owner.BendParameters is not { } parameters) return owner.GetEvaluatedEditableBendAngle();

        vec3 current = owner.GetEvaluatedEditableBendAngle();
        bool[] enabled =
        [
            parameters.AxisX && constraint.AxisX,
            parameters.AxisY && constraint.AxisY,
            parameters.AxisZ && constraint.AxisZ
        ];
        if (!enabled.Any(active => active)) return current;

        mat4 desired = CopyConstraintSolver.Rotation(world).Transposed * CopyConstraintSolver.Rotation(target);
        return SolveRotation(parameters, current, desired, enabled);
    }

    internal static vec3 SolveRotation(BendParams parameters, vec3 current, mat4 desired, bool[] enabled)
    {
        vec3 lower = new(
            Math.Min(parameters.DirectionMin.x, parameters.DirectionMax.x),
            Math.Min(parameters.DirectionMin.y, parameters.DirectionMax.y),
            Math.Min(parameters.DirectionMin.z, parameters.DirectionMax.z));
        vec3 upper = new(
            Math.Max(parameters.DirectionMin.x, parameters.DirectionMax.x),
            Math.Max(parameters.DirectionMin.y, parameters.DirectionMax.y),
            Math.Max(parameters.DirectionMin.z, parameters.DirectionMax.z));
        for (int axis = 0; axis < 3; axis++)
        {
            if (!enabled[axis]) continue;
            if (!float.IsFinite(lower[axis]) || !float.IsFinite(upper[axis]))
            {
                lower[axis] = -180f;
                upper[axis] = 180f;
            }
        }

        vec3 constrainedCurrent = current;
        for (int axis = 0; axis < 3; axis++)
            if (enabled[axis])
                constrainedCurrent[axis] = Math.Clamp(current[axis], lower[axis], upper[axis]);
        vec3 best = constrainedCurrent;
        float bestScore = Score(Rotation(constrainedCurrent, parameters), desired);
        float bestDistance = DistanceSquared(constrainedCurrent, current);
        vec3 principalStored = EulerYXZ(desired) * RadiansToDegrees;
        vec3 alternateStored = new(
            principalStored.x >= 0f ? 180f - principalStored.x : -180f - principalStored.x,
            principalStored.y + 180f,
            principalStored.z + 180f);
        vec3 principal = MiBoneSceneObject.StoredToEditable(principalStored, parameters);
        vec3 alternate = MiBoneSceneObject.StoredToEditable(alternateStored, parameters);

        foreach (vec3 seed in new[] { principal, alternate, current })
        {
            vec3 candidate = current;
            for (int axis = 0; axis < 3; axis++)
                if (enabled[axis])
                    candidate[axis] = EquivalentWithin(seed[axis], current[axis], lower[axis], upper[axis]);

            for (int iteration = 0; iteration < 24; iteration++)
            {
                float largestChange = 0f;
                for (int axis = 0; axis < 3; axis++)
                {
                    if (!enabled[axis]) continue;
                    float previous = candidate[axis];
                    candidate[axis] = MaximizeAxis(candidate, axis, desired, parameters,
                        lower[axis], upper[axis], current[axis]);
                    largestChange = MathF.Max(largestChange, MathF.Abs(candidate[axis] - previous));
                }
                if (largestChange < 0.0001f) break;
            }

            float score = Score(Rotation(candidate, parameters), desired);
            float distance = DistanceSquared(candidate, current);
            if (score > bestScore + 1e-6f || MathF.Abs(score - bestScore) <= 1e-6f && distance < bestDistance)
            {
                best = candidate;
                bestScore = score;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static float MaximizeAxis(vec3 angles, int axis, mat4 desired, BendParams parameters,
        float minimum, float maximum, float tieReference)
    {
        float At(float value)
        {
            vec3 sample = angles;
            sample[axis] = value * RadiansToDegrees;
            return Score(Rotation(sample, parameters), desired);
        }

        float atZero = At(0f), atPi = At(MathF.PI);
        float atHalfPi = At(MathF.PI / 2f), atNegativeHalfPi = At(-MathF.PI / 2f);
        float cosine = (atZero - atPi) * 0.5f;
        float sine = (atHalfPi - atNegativeHalfPi) * 0.5f;
        float low = minimum * DegreesToRadians, high = maximum * DegreesToRadians;
        float best = Math.Clamp(angles[axis] * DegreesToRadians, low, high);
        float bestScore = At(best);

        void Consider(float value)
        {
            if (value < low || value > high) return;
            float score = At(value);
            if (score > bestScore + 1e-7f || MathF.Abs(score - bestScore) <= 1e-7f &&
                MathF.Abs(value - tieReference * DegreesToRadians) < MathF.Abs(best - tieReference * DegreesToRadians))
            {
                best = value;
                bestScore = score;
            }
        }

        Consider(low);
        Consider(high);
        if (MathF.Abs(cosine) + MathF.Abs(sine) > 1e-8f)
        {
            float phase = MathF.Atan2(sine, cosine);
            double first = Math.Ceiling((low - phase) / FullTurn);
            double last = Math.Floor((high - phase) / FullTurn);
            if (first <= last)
            {
                double nearest = Math.Round((tieReference * DegreesToRadians - phase) / FullTurn);
                Consider(phase + (float)Math.Clamp(nearest, first, last) * FullTurn);
                Consider(phase + (float)first * FullTurn);
                Consider(phase + (float)last * FullTurn);
            }
        }
        else
            Consider(Math.Clamp(tieReference * DegreesToRadians, low, high));

        return best * RadiansToDegrees;
    }

    private static float EquivalentWithin(float angle, float reference, float minimum, float maximum)
    {
        double nearest = Math.Round((reference - angle) / 360.0);
        double first = Math.Ceiling((minimum - angle) / 360.0);
        double last = Math.Floor((maximum - angle) / 360.0);
        if (first <= last)
            return (float)(angle + Math.Clamp(nearest, first, last) * 360.0);
        return Math.Clamp((float)(angle + nearest * 360.0), minimum, maximum);
    }

    private static vec3 EulerYXZ(mat4 rotation)
    {
        float sineX = Math.Clamp(-rotation.m21, -1f, 1f);
        float cosineX = MathF.Sqrt(MathF.Max(0f, 1f - sineX * sineX));
        float x = MathF.Atan2(sineX, cosineX);
        if (cosineX > 1e-5f)
            return new vec3(x, MathF.Atan2(rotation.m20, rotation.m22), MathF.Atan2(rotation.m01, rotation.m11));

        // At gimbal lock only the difference/sum of Y and Z remains observable.
        return new vec3(x, MathF.Atan2(-rotation.m02, rotation.m00), 0f);
    }

    private static mat4 Rotation(vec3 editableDegrees, BendParams parameters)
    {
        vec3 storedDegrees = MiBoneSceneObject.EditableToStored(editableDegrees, parameters);
        return mat4.RotateY(storedDegrees.y * DegreesToRadians) * mat4.RotateX(storedDegrees.x * DegreesToRadians) *
            mat4.RotateZ(storedDegrees.z * DegreesToRadians);
    }

    private static float Score(mat4 bend, mat4 desired)
    {
        mat4 difference = bend.Transposed * desired;
        return difference.m00 + difference.m11 + difference.m22;
    }

    private static float DistanceSquared(vec3 left, vec3 right) =>
        (left.x - right.x) * (left.x - right.x) + (left.y - right.y) * (left.y - right.y) +
        (left.z - right.z) * (left.z - right.z);
}