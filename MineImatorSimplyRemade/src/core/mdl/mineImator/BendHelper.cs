using MineImatorSimplyRemade.core.math;
using System;
using System.Collections.Generic;

namespace MineImatorSimplyRemade.core.mdl.mineImator;

/// <summary>
/// Identifies which directional half of a part is bent.
/// Matches Modelbench's e_part enum.
/// </summary>
public enum BendPart
{
    Right,
    Left,
    Front,
    Back,
    Upper,
    Lower
}

/// <summary>
/// Bend style setting for character models.
/// </summary>
public enum BendStyle
{
    Realistic,
    Blocky,
    ProjectDefault
}

/// <summary>
/// Holds all bend parameters for a part, derived from MiBend JSON data.
/// All size/offset values are in Minecraft pixels (not world units).
/// </summary>
public struct BendParams
{
    /// <summary>Bend angle in degrees (X, Y, Z axes)</summary>
    public vec3 Angle;

    /// <summary>Bend pivot offset in pixels along the bend axis</summary>
    public float BendOffset;

    /// <summary>Authored distance from the bend joint to its endpoint, in pixels; model/part scale is not baked into this value.</summary>
    public float? EndOffset;

    /// <summary>Legacy IK eligibility before model scale is baked into the distances.</summary>
    public bool SupportsLegacyIk;

    /// <summary>Bend region size in pixels (default 4)</summary>
    public float BendSize;

    /// <summary>Whether BendSize was explicitly set in the JSON (vs defaulting to 4)</summary>
    public bool ExplicitBendSize;

    /// <summary>Number of bend segments (default auto-calculated)</summary>
    public float? Detail;

    /// <summary>Which directional half of the part is bent</summary>
    public BendPart Part;

    /// <summary>Which axes are active for bending</summary>
    public bool AxisX, AxisY, AxisZ;

    /// <summary>Whether to invert the bend angle per axis</summary>
    public bool InvertX, InvertY, InvertZ;

    /// <summary>Minimum allowed bend angle per axis (degrees)</summary>
    public vec3 DirectionMin;

    /// <summary>Maximum allowed bend angle per axis (degrees)</summary>
    public vec3 DirectionMax;

    /// <summary>
    /// When true, this part adds its parent's bend angle to its own.
    /// Matches Modelbench's inherit_bend / INHERIT_BEND.
    /// </summary>
    public bool InheritBend;
}

/// <summary>
/// Provides bend math utilities matching Modelbench's GML implementation.
/// Ported from the Godot version in simply-remade-nuxi, adapted to use the
/// project-owned vec3 and mat4 types instead of Godot Vector3/Transform3D.
/// </summary>
public static class BendHelper
{
    /// <summary>
    /// Parses a MiBend JSON object into a BendParams struct.
    /// </summary>
    public static BendParams? ParseBend(MiBend bend, float[] partScale, BendStyle bendStyle = BendStyle.ProjectDefault)
    {
        if (bend == null) return null;

        // Parse part direction
        BendPart part = BendPart.Upper;
        if (!string.IsNullOrEmpty(bend.Part))
        {
            switch (bend.Part.ToLowerInvariant())
            {
                case "right":  part = BendPart.Right;  break;
                case "left":   part = BendPart.Left;   break;
                case "front":  part = BendPart.Front;  break;
                case "back":   part = BendPart.Back;   break;
                case "upper":  part = BendPart.Upper;  break;
                case "lower":  part = BendPart.Lower;  break;
            }
        }

        // Parse axes
        bool axisX = false, axisY = false, axisZ = false;
        var axisIndices = new List<int>();

        switch (bend.Axis)
        {
            case System.Text.Json.JsonElement axisElem when axisElem.ValueKind == System.Text.Json.JsonValueKind.String:
                ParseAxisString(axisElem.GetString(), ref axisX, ref axisY, ref axisZ, axisIndices);
                break;
            case System.Text.Json.JsonElement axisElem:
            {
                if (axisElem.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var item in axisElem.EnumerateArray())
                    {
                        if (item.ValueKind == System.Text.Json.JsonValueKind.String)
                            ParseAxisString(item.GetString(), ref axisX, ref axisY, ref axisZ, axisIndices);
                    }
                }

                break;
            }
            case string axisStr:
                ParseAxisString(axisStr, ref axisX, ref axisY, ref axisZ, axisIndices);
                break;
        }

        if (!axisX && !axisY && !axisZ) return null;

        // Parse direction min/max
        vec3 dirMin = new vec3(-180, -180, -180);
        vec3 dirMax = new vec3(180, 180, 180);

        if (bend.DirectionMin != null)
        {
            if (bend.DirectionMin.Length == 1 && axisIndices.Count == 1)
                SetVec3Component(ref dirMin, axisIndices[0], bend.DirectionMin[0]);
            else
                for (int i = 0; i < Math.Min(bend.DirectionMin.Length, axisIndices.Count); i++)
                    SetVec3Component(ref dirMin, axisIndices[i], bend.DirectionMin[i]);
        }

        if (bend.DirectionMax != null)
        {
            if (bend.DirectionMax.Length == 1 && axisIndices.Count == 1)
                SetVec3Component(ref dirMax, axisIndices[0], bend.DirectionMax[0]);
            else
                for (int i = 0; i < Math.Min(bend.DirectionMax.Length, axisIndices.Count); i++)
                    SetVec3Component(ref dirMax, axisIndices[i], bend.DirectionMax[i]);
        }

        // Parse invert
        bool invertX = false, invertY = false, invertZ = false;
        if (bend.Invert != null)
        {
            if (bend.Invert.Length == 1 && axisIndices.Count == 1)
                SetBoolComponent(ref invertX, ref invertY, ref invertZ, axisIndices[0], bend.Invert[0]);
            else
                for (int i = 0; i < Math.Min(bend.Invert.Length, axisIndices.Count); i++)
                    SetBoolComponent(ref invertX, ref invertY, ref invertZ, axisIndices[i], bend.Invert[i]);
        }

        // Legacy direction support from model_file_load_part.gml.
        // direction: forward/backward/both (single or array), mapped onto active axes.
        if (bend.Direction != null && bend.Direction.Length > 0)
        {
            int count = Math.Min(bend.Direction.Length, Math.Max(1, axisIndices.Count));
            for (int i = 0; i < count; i++)
            {
                int axis = axisIndices.Count == 1 ? axisIndices[0] : axisIndices[Math.Min(i, axisIndices.Count - 1)];
                string d = bend.Direction[i]?.ToLowerInvariant() ?? string.Empty;

                if (d == "both")
                {
                    SetVec3Component(ref dirMin, axis, -180f);
                    SetVec3Component(ref dirMax, axis, 180f);
                }
                else if (d == "forward")
                {
                    SetVec3Component(ref dirMin, axis, 0f);
                    SetVec3Component(ref dirMax, axis, 180f);
                    // In Mine-imator legacy, forward flips invert.
                    ToggleBoolComponent(ref invertX, ref invertY, ref invertZ, axis);
                }
                else if (d == "backward")
                {
                    SetVec3Component(ref dirMin, axis, 0f);
                    SetVec3Component(ref dirMax, axis, 180f);
                }
            }
        }

        // Parse default angle
        vec3 angle = vec3.Zero;
        if (bend.Angle != null)
        {
            if (bend.Angle.Length == 1 && axisIndices.Count == 1)
                SetVec3Component(ref angle, axisIndices[0], bend.Angle[0]);
            else
                for (int i = 0; i < Math.Min(bend.Angle.Length, axisIndices.Count); i++)
                    SetVec3Component(ref angle, axisIndices[i], bend.Angle[i]);
        }

        // Clamp angle to direction limits and apply invert
        angle = ClampAndInvertAngle(angle, dirMin, dirMax, invertX, invertY, invertZ, axisX, axisY, axisZ);

        // Parse offset/size/detail (in pixels)
        float offset = bend.Offset ?? 0.0f;
        float? endOffset = bend.EndOffset;
        bool explicitBendSize = bend.Size.HasValue;
        float? detail = bend.Detail;

        // Resolve bend style
        BendStyle effectiveStyle = (bendStyle == BendStyle.ProjectDefault)
            ? MineImatorLoader.ProjectBendStyle
            : bendStyle;

        float defaultBendSize = (effectiveStyle == BendStyle.Realistic) ? 4.0f : 1.0f;
        float size = bend.Size ?? defaultBendSize;

        // Mine-imator scales the pivot and custom size, but end_offset is
        // already an authored IK distance and must remain unscaled.
        // Scale offset and authored custom sizes by part scale (matching
        // Modelbench's el_update_part.gml). An omitted bend size stays an
        // implicit render-style default (1 sharp / 4 smooth) and must not be
        // treated like a custom size.
        float scaleX = partScale != null && partScale.Length > 0 ? partScale[0] : 1.0f;
        float scaleY = partScale != null && partScale.Length > 1 ? partScale[1] : 1.0f;
        float scaleZ = partScale != null && partScale.Length > 2 ? partScale[2] : 1.0f;

        switch (part)
        {
            case BendPart.Right: case BendPart.Left:
                offset *= scaleX;
                if (explicitBendSize) size *= scaleX;
                break;
            case BendPart.Upper: case BendPart.Lower:
                offset *= scaleY;
                if (explicitBendSize) size *= scaleY;
                break;
            case BendPart.Front: case BendPart.Back:
                offset *= scaleZ;
                if (explicitBendSize) size *= scaleZ;
                break;
        }

        return new BendParams
        {
            Angle           = angle,
            BendOffset      = offset,
            EndOffset       = endOffset,
            SupportsLegacyIk = bend.EndOffset > 0f && part == BendPart.Lower && axisX && !axisY && !axisZ,
            BendSize        = size,
            ExplicitBendSize = explicitBendSize,
            Detail          = detail,
            Part            = part,
            AxisX           = axisX,
            AxisY           = axisY,
            AxisZ           = axisZ,
            InvertX         = invertX,
            InvertY         = invertY,
            InvertZ         = invertZ,
            DirectionMin    = dirMin,
            DirectionMax    = dirMax,
            InheritBend     = (bend.InheritBend ?? 0f) > 0f
        };
    }

    /// <summary>
    /// Computes the bend vector for a given weight (0-1).
    /// With this loader's bend-axis mapping, authored Z-axis bends should use
    /// quint easing and authored Y-axis bends should remain linear to match
    /// Mine-imator behavior on imported models (for example Emily lower bends).
    /// </summary>
    public static vec3 GetBendVector(vec3 angle, float weight)
    {
        return new vec3(
            angle.x * EaseInOutQuint(weight),
            angle.y * weight,
            angle.z * EaseInOutQuint(weight)
        );
    }

    /// <summary>
    /// Builds the bend transformation matrix for a given bend vector.
    /// Matches Modelbench's model_part_get_bend_matrix() exactly.
    /// Returns a mat4 that performs: Translate(pivot) * RotateYXZ(bend) * Scale(matScale) * Translate(-pivot)
    /// </summary>
    public static mat4 GetBendMatrix(BendParams b, vec3 bendVec, vec3 shapePosition,
        vec3 shapeScale = default, vec3 matrixScale = default)
    {
        if (bendVec.x == 0 && bendVec.y == 0 && bendVec.z == 0 &&
            (matrixScale == default || matrixScale == vec3.Ones))
            return mat4.Identity;

        if (matrixScale == default || matrixScale == vec3.Zero)
            matrixScale = vec3.Ones;

        // Build rotation: RotateYXZ matching GML's matrix_build rotation order
        mat4 rotMat = mat4.Identity;
        rotMat = rotMat * mat4.RotateY(DegToRad(bendVec.y));
        rotMat = rotMat * mat4.RotateX(DegToRad(bendVec.x));
        rotMat = rotMat * mat4.RotateZ(DegToRad(bendVec.z));

        // Apply matrix scale
        mat4 scaleMat = mat4.Scale(matrixScale);
        mat4 rotScaleMat = rotMat * scaleMat;

        // Calculate the bend pivot position in part-local space.
        vec3 pivotPos = GetBendPivot(b, shapePosition);

        // Build: Translate(pivot) * RotScale * Translate(-pivot)
        // Which is equivalent to: v' = RotScale*(v - pivot) + pivot
        mat4 tPos  = mat4.Translate(pivotPos);
        mat4 tNeg  = mat4.Translate(-pivotPos);
        return tPos * rotScaleMat * tNeg;
    }

    /// <summary>
    /// Returns Modelbench's bent-half attachment matrix for a child part.
    /// Unlike shape vertices, child parts have already had the bend offset
    /// subtracted from their local position, so this is T(pivot) * R without
    /// the trailing T(-pivot). The endpoint mesh expansion is visual-only and
    /// must not move the child attachment frame.
    /// </summary>
    public static mat4 GetPartBendMatrix(BendParams b, vec3 bendVec)
    {
        mat4 rotation = mat4.RotateY(DegToRad(bendVec.y)) *
                        mat4.RotateX(DegToRad(bendVec.x)) *
                        mat4.RotateZ(DegToRad(bendVec.z));
        vec3 pivot = GetBendPivot(b, vec3.Zero);
        return mat4.Translate(pivot) * rotation;
    }

    /// <summary>Returns the bend pivot in the loader's Y-up model space.</summary>
    public static vec3 GetBendPivot(BendParams b, vec3 shapePosition)
    {
        vec3 pivotPos = vec3.Zero;
        switch (b.Part)
        {
            case BendPart.Right:
            case BendPart.Left:
                pivotPos.x = b.BendOffset / 16.0f - shapePosition.x;
                break;
            case BendPart.Upper:
            case BendPart.Lower:
                pivotPos.y = b.BendOffset / 16.0f - shapePosition.y;
                break;
            case BendPart.Front:
            case BendPart.Back:
                pivotPos.z = b.BendOffset / 16.0f - shapePosition.z;
                break;
        }
        return pivotPos;
    }

    public static vec3? GetEndOffset(BendParams bend)
    {
        if (bend.EndOffset is not { } distance || !float.IsFinite(distance)) return null;
        vec3 direction = bend.Part switch
        {
            BendPart.Upper => new vec3(0, 1, 0),
            BendPart.Lower => new vec3(0, -1, 0),
            BendPart.Right => new vec3(1, 0, 0),
            BendPart.Left => new vec3(-1, 0, 0),
            BendPart.Front => new vec3(0, 0, 1),
            _ => new vec3(0, 0, -1),
        };
        // end_offset starts at the bend joint, not at the part origin.
        return GetBendPivot(bend, vec3.Zero) + direction * (distance / 16f);
    }

    // ── Easing functions ──────────────────────────────────────────────────────

    public static float EaseInOutQuint(float t)
    {
        float xx2 = t * 2.0f;
        if (t <= 0.0f) return 0.0f;
        if (t >= 1.0f) return 1.0f;
        if (xx2 < 1.0f)
            return 0.5f * xx2 * xx2 * xx2 * xx2 * xx2;
        else
            return 0.5f * ((xx2 - 2.0f) * (xx2 - 2.0f) * (xx2 - 2.0f) * (xx2 - 2.0f) * (xx2 - 2.0f) + 2.0f);
    }

    public static float EaseInCubic(float t)
    {
        t = Math.Clamp(t, 0.0f, 1.0f);
        return t * t * t;
    }

    /// <summary>
    /// Calculates bend segmentation count following Mine-imator's runtime shape
    /// generators (model_shape_generate_block/plane): sharp bends use 2
    /// segments; smooth bends use max(bendSize, 2).
    /// </summary>
    public static float CalculateSegmentCount(float bendSize, bool sharpBend)
    {
        if (sharpBend) return 2;
        return Math.Max(bendSize, 2);
    }

    /// <summary>
    /// Calculates anti-pinching scale correction for blocky bending.
    /// </summary>
    public static vec3 GetBendScaleCorrection(float bendStart, float bendEnd, float weight,
        float bendPosition, vec3 bendAngle, BendParams bendParams)
    {
        if (bendPosition > bendStart && bendPosition < bendEnd)
        {
            vec3 bendScale;
            if (weight <= 0.5f)
                bendScale = new vec3(weight * 2, weight * 2, weight * 2);
            else
                bendScale = new vec3((1 - weight) * 2, (1 - weight) * 2, (1 - weight) * 2);

            int bendAxis = -1;
            if (bendParams.AxisX && !bendParams.AxisY && !bendParams.AxisZ)
                bendAxis = 0;
            else if (!bendParams.AxisX && !bendParams.AxisY && bendParams.AxisZ)
                bendAxis = 2;

            if (bendAxis == -1) return vec3.Zero;

            float bendAng = Math.Abs(bendAngle[bendAxis]);
            if (bendAng > 90) bendAng -= (bendAng - 90) * 2;
            float bendPerc = Math.Clamp(bendAng / 90.0f, 0, 1);
            bendScale *= bendPerc;

            bendScale.x = EaseInCubic(bendScale.x);
            bendScale.y = EaseInCubic(bendScale.y);
            bendScale.z = EaseInCubic(bendScale.z);
            bendScale /= 2.5f;
            bendScale[bendAxis] = 0;

            return bendScale;
        }
        return vec3.Zero;
    }

    // ── Math helpers ──────────────────────────────────────────────────────────

    public static float DegToRad(float deg) => deg * MathF.PI / 180f;

    /// <summary>Transforms a vec3 by a mat4 (treats vec3 as a position, w=1).</summary>
    public static vec3 TransformPoint(mat4 m, vec3 v)
    {
        vec4 r = m * new vec4(v, 1f);
        return new vec3(r.x, r.y, r.z);
    }

    /// <summary>Transforms a vec3 direction by a mat4 (w=0, no translation).</summary>
    public static vec3 TransformDirection(mat4 m, vec3 v)
    {
        vec4 r = m * new vec4(v, 0f);
        return new vec3(r.x, r.y, r.z).Normalized;
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private static void ParseAxisString(string axis, ref bool axisX, ref bool axisY, ref bool axisZ,
        List<int> indices)
    {
        switch (axis?.ToLowerInvariant())
        {
            case "x": axisX = true; indices.Add(0); break;
            case "y": axisY = true; indices.Add(1); break;
            case "z": axisZ = true; indices.Add(2); break;
        }
    }

    private static void SetVec3Component(ref vec3 v, int axis, float value)
    {
        switch (axis)
        {
            case 0: v.x = value; break;
            case 1: v.y = value; break;
            case 2: v.z = value; break;
        }
    }

    private static void SetBoolComponent(ref bool bx, ref bool by, ref bool bz, int axis, bool value)
    {
        switch (axis)
        {
            case 0: bx = value; break;
            case 1: by = value; break;
            case 2: bz = value; break;
        }
    }

    private static void ToggleBoolComponent(ref bool x, ref bool y, ref bool z, int axis)
    {
        switch (axis)
        {
            case 0: x = !x; break;
            case 1: y = !y; break;
            case 2: z = !z; break;
        }
    }

    private static vec3 ClampAndInvertAngle(vec3 angle, vec3 dirMin, vec3 dirMax,
        bool invertX, bool invertY, bool invertZ, bool axisX, bool axisY, bool axisZ)
    {
        angle.x = Math.Clamp(angle.x, dirMin.x, dirMax.x);
        angle.y = Math.Clamp(angle.y, dirMin.y, dirMax.y);
        angle.z = Math.Clamp(angle.z, dirMin.z, dirMax.z);

        if (invertX) angle.x *= -1;
        if (invertY) angle.y *= -1;
        if (invertZ) angle.z *= -1;

        if (!axisX) angle.x = 0;
        if (!axisY) angle.y = 0;
        if (!axisZ) angle.z = 0;

        return angle;
    }
}
