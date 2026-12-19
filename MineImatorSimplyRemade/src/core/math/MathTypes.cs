using System.Numerics;
using System.Runtime.InteropServices;

namespace MineImatorSimplyRemade.core.math;

[StructLayout(LayoutKind.Sequential)]
public struct vec2 : IEquatable<vec2>
{
    public float x;
    public float y;

    public vec2(float x, float y) => (this.x, this.y) = (x, y);
    public vec2(float value) : this(value, value) { }
    public vec2(Vector2 value) : this(value.X, value.Y) { }

    public static vec2 Zero => new(0f);
    public static vec2 Ones => new(1f);
    public static vec2 UnitX => new(1f, 0f);
    public static vec2 UnitY => new(0f, 1f);
    public float LengthSqr => x * x + y * y;
    public float Length => MathF.Sqrt(LengthSqr);
    public vec2 Normalized => this / Length;
    public vec2 NormalizedSafe => LengthSqr > 0f ? Normalized : Zero;
    public float MinElement => MathF.Min(x, y);
    public float MaxElement => MathF.Max(x, y);
    public float Sum => x + y;
    public vec2 xy { readonly get => this; set => this = value; }
    public vec2 yx { readonly get => new(y, x); set => (x, y) = (value.y, value.x); }
    public vec2 rg { readonly get => this; set => this = value; }
    public float r { readonly get => x; set => x = value; }
    public float g { readonly get => y; set => y = value; }

    public float this[int index]
    {
        readonly get => index switch { 0 => x, 1 => y, _ => throw new IndexOutOfRangeException() };
        set { if (index == 0) x = value; else if (index == 1) y = value; else throw new IndexOutOfRangeException(); }
    }

    public static float Dot(vec2 a, vec2 b) => a.x * b.x + a.y * b.y;
    public static float Cross(vec2 a, vec2 b) => a.x * b.y - a.y * b.x;
    public static vec2 Min(vec2 a, vec2 b) => new(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y));
    public static vec2 Max(vec2 a, vec2 b) => new(MathF.Max(a.x, b.x), MathF.Max(a.y, b.y));
    public static vec2 Abs(vec2 value) => new(MathF.Abs(value.x), MathF.Abs(value.y));
    public static vec2 Lerp(vec2 a, vec2 b, float amount) => a + (b - a) * amount;

    public static vec2 operator +(vec2 a, vec2 b) => new(a.x + b.x, a.y + b.y);
    public static vec2 operator -(vec2 a, vec2 b) => new(a.x - b.x, a.y - b.y);
    public static vec2 operator -(vec2 value) => new(-value.x, -value.y);
    public static vec2 operator *(vec2 a, vec2 b) => new(a.x * b.x, a.y * b.y);
    public static vec2 operator *(vec2 value, float scale) => new(value.x * scale, value.y * scale);
    public static vec2 operator *(float scale, vec2 value) => value * scale;
    public static vec2 operator /(vec2 a, vec2 b) => new(a.x / b.x, a.y / b.y);
    public static vec2 operator /(vec2 value, float scale) => new(value.x / scale, value.y / scale);
    public static bool operator ==(vec2 a, vec2 b) => a.x == b.x && a.y == b.y;
    public static bool operator !=(vec2 a, vec2 b) => !(a == b);
    public static implicit operator Vector2(vec2 value) => new(value.x, value.y);
    public static implicit operator vec2(Vector2 value) => new(value);
    public readonly bool Equals(vec2 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is vec2 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y);
    public override readonly string ToString() => $"({x}, {y})";
}

[StructLayout(LayoutKind.Sequential)]
public struct vec3 : IEquatable<vec3>
{
    public float x;
    public float y;
    public float z;

    public vec3(float x, float y, float z) => (this.x, this.y, this.z) = (x, y, z);
    public vec3(float value) : this(value, value, value) { }
    public vec3(vec2 xy, float z) : this(xy.x, xy.y, z) { }
    public vec3(float x, vec2 yz) : this(x, yz.x, yz.y) { }
    public vec3(vec4 value) : this(value.x, value.y, value.z) { }
    public vec3(Vector3 value) : this(value.X, value.Y, value.Z) { }

    public static vec3 Zero => new(0f);
    public static vec3 Ones => new(1f);
    public static vec3 UnitX => new(1f, 0f, 0f);
    public static vec3 UnitY => new(0f, 1f, 0f);
    public static vec3 UnitZ => new(0f, 0f, 1f);
    public float LengthSqr => x * x + y * y + z * z;
    public float Length => MathF.Sqrt(LengthSqr);
    public vec3 Normalized => this / Length;
    public vec3 NormalizedSafe => LengthSqr > 0f ? Normalized : Zero;
    public float MinElement => MathF.Min(x, MathF.Min(y, z));
    public float MaxElement => MathF.Max(x, MathF.Max(y, z));
    public float Sum => x + y + z;
    public vec2 xy { readonly get => new(x, y); set => (x, y) = (value.x, value.y); }
    public vec2 xz { readonly get => new(x, z); set => (x, z) = (value.x, value.y); }
    public vec2 yz { readonly get => new(y, z); set => (y, z) = (value.x, value.y); }
    public vec3 xyz { readonly get => this; set => this = value; }
    public vec2 rg { readonly get => xy; set => xy = value; }
    public vec2 rb { readonly get => xz; set => xz = value; }
    public vec2 gb { readonly get => yz; set => yz = value; }
    public vec3 rgb { readonly get => this; set => this = value; }
    public float r { readonly get => x; set => x = value; }
    public float g { readonly get => y; set => y = value; }
    public float b { readonly get => z; set => z = value; }

    public float this[int index]
    {
        readonly get => index switch { 0 => x, 1 => y, 2 => z, _ => throw new IndexOutOfRangeException() };
        set { if (index == 0) x = value; else if (index == 1) y = value; else if (index == 2) z = value; else throw new IndexOutOfRangeException(); }
    }

    public static float Dot(vec3 a, vec3 b) => Vector3.Dot(a, b);
    public static vec3 Cross(vec3 a, vec3 b) => Vector3.Cross(a, b);
    public static float Distance(vec3 a, vec3 b) => Vector3.Distance(a, b);
    public static float DistanceSqr(vec3 a, vec3 b) => Vector3.DistanceSquared(a, b);
    public static vec3 Min(vec3 a, vec3 b) => Vector3.Min(a, b);
    public static vec3 Max(vec3 a, vec3 b) => Vector3.Max(a, b);
    public static vec3 Clamp(vec3 value, vec3 min, vec3 max) => Vector3.Clamp(value, min, max);
    public static vec3 Abs(vec3 value) => new(MathF.Abs(value.x), MathF.Abs(value.y), MathF.Abs(value.z));
    public static vec3 Lerp(vec3 a, vec3 b, float amount) => a + (b - a) * amount;

    public static vec3 operator +(vec3 a, vec3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
    public static vec3 operator -(vec3 a, vec3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    public static vec3 operator -(vec3 value) => new(-value.x, -value.y, -value.z);
    public static vec3 operator *(vec3 a, vec3 b) => new(a.x * b.x, a.y * b.y, a.z * b.z);
    public static vec3 operator *(vec3 value, float scale) => new(value.x * scale, value.y * scale, value.z * scale);
    public static vec3 operator *(float scale, vec3 value) => value * scale;
    public static vec3 operator /(vec3 a, vec3 b) => new(a.x / b.x, a.y / b.y, a.z / b.z);
    public static vec3 operator /(vec3 value, float scale) => new(value.x / scale, value.y / scale, value.z / scale);
    public static bool operator ==(vec3 a, vec3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
    public static bool operator !=(vec3 a, vec3 b) => !(a == b);
    public static implicit operator Vector3(vec3 value) => new(value.x, value.y, value.z);
    public static implicit operator vec3(Vector3 value) => new(value);
    public readonly bool Equals(vec3 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is vec3 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y, z);
    public override readonly string ToString() => $"({x}, {y}, {z})";
}

[StructLayout(LayoutKind.Sequential)]
public struct vec4 : IEquatable<vec4>
{
    public float x;
    public float y;
    public float z;
    public float w;

    public vec4(float x, float y, float z, float w) => (this.x, this.y, this.z, this.w) = (x, y, z, w);
    public vec4(float value) : this(value, value, value, value) { }
    public vec4(vec2 xy, vec2 zw) : this(xy.x, xy.y, zw.x, zw.y) { }
    public vec4(vec2 xy, float z, float w) : this(xy.x, xy.y, z, w) { }
    public vec4(vec3 xyz, float w) : this(xyz.x, xyz.y, xyz.z, w) { }
    public vec4(float x, vec3 yzw) : this(x, yzw.x, yzw.y, yzw.z) { }
    public vec4(Vector4 value) : this(value.X, value.Y, value.Z, value.W) { }

    public static vec4 Zero => new(0f);
    public static vec4 Ones => new(1f);
    public float LengthSqr => x * x + y * y + z * z + w * w;
    public float Length => MathF.Sqrt(LengthSqr);
    public vec4 Normalized => this / Length;
    public vec4 NormalizedSafe => LengthSqr > 0f ? Normalized : Zero;
    public vec2 xy { readonly get => new(x, y); set => (x, y) = (value.x, value.y); }
    public vec3 xyz { readonly get => new(x, y, z); set => (x, y, z) = (value.x, value.y, value.z); }
    public vec3 rgb { readonly get => xyz; set => xyz = value; }
    public vec2 zw { readonly get => new(z, w); set => (z, w) = (value.x, value.y); }
    public float r { readonly get => x; set => x = value; }
    public float g { readonly get => y; set => y = value; }
    public float b { readonly get => z; set => z = value; }
    public float a { readonly get => w; set => w = value; }

    public float this[int index]
    {
        readonly get => index switch { 0 => x, 1 => y, 2 => z, 3 => w, _ => throw new IndexOutOfRangeException() };
        set { if (index == 0) x = value; else if (index == 1) y = value; else if (index == 2) z = value; else if (index == 3) w = value; else throw new IndexOutOfRangeException(); }
    }

    public static float Dot(vec4 a, vec4 b) => Vector4.Dot(a, b);
    public static vec4 Min(vec4 a, vec4 b) => Vector4.Min(a, b);
    public static vec4 Max(vec4 a, vec4 b) => Vector4.Max(a, b);
    public static vec4 Lerp(vec4 a, vec4 b, float amount) => a + (b - a) * amount;
    public static vec4 operator +(vec4 a, vec4 b) => new(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w);
    public static vec4 operator -(vec4 a, vec4 b) => new(a.x - b.x, a.y - b.y, a.z - b.z, a.w - b.w);
    public static vec4 operator -(vec4 value) => new(-value.x, -value.y, -value.z, -value.w);
    public static vec4 operator *(vec4 a, vec4 b) => new(a.x * b.x, a.y * b.y, a.z * b.z, a.w * b.w);
    public static vec4 operator *(vec4 value, float scale) => new(value.x * scale, value.y * scale, value.z * scale, value.w * scale);
    public static vec4 operator *(float scale, vec4 value) => value * scale;
    public static vec4 operator /(vec4 a, vec4 b) => new(a.x / b.x, a.y / b.y, a.z / b.z, a.w / b.w);
    public static vec4 operator /(vec4 value, float scale) => new(value.x / scale, value.y / scale, value.z / scale, value.w / scale);
    public static bool operator ==(vec4 a, vec4 b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;
    public static bool operator !=(vec4 a, vec4 b) => !(a == b);
    public static implicit operator Vector4(vec4 value) => new(value.x, value.y, value.z, value.w);
    public static implicit operator vec4(Vector4 value) => new(value);
    public readonly bool Equals(vec4 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is vec4 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y, z, w);
    public override readonly string ToString() => $"({x}, {y}, {z}, {w})";
}

[StructLayout(LayoutKind.Sequential)]
public struct ivec2 : IEquatable<ivec2>
{
    public int x;
    public int y;
    public ivec2(int x, int y) => (this.x, this.y) = (x, y);
    public ivec2(int value) : this(value, value) { }
    public static ivec2 Zero => new(0);
    public int this[int index] { readonly get => index switch { 0 => x, 1 => y, _ => throw new IndexOutOfRangeException() }; set { if (index == 0) x = value; else if (index == 1) y = value; else throw new IndexOutOfRangeException(); } }
    public static ivec2 operator +(ivec2 a, ivec2 b) => new(a.x + b.x, a.y + b.y);
    public static ivec2 operator -(ivec2 a, ivec2 b) => new(a.x - b.x, a.y - b.y);
    public static ivec2 operator -(ivec2 value) => new(-value.x, -value.y);
    public static bool operator ==(ivec2 a, ivec2 b) => a.x == b.x && a.y == b.y;
    public static bool operator !=(ivec2 a, ivec2 b) => !(a == b);
    public readonly bool Equals(ivec2 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is ivec2 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y);
}

[StructLayout(LayoutKind.Sequential)]
public struct ivec3 : IEquatable<ivec3>
{
    public int x;
    public int y;
    public int z;
    public ivec3(int x, int y, int z) => (this.x, this.y, this.z) = (x, y, z);
    public ivec3(int value) : this(value, value, value) { }
    public static ivec3 Zero => new(0);
    public int this[int index] { readonly get => index switch { 0 => x, 1 => y, 2 => z, _ => throw new IndexOutOfRangeException() }; set { if (index == 0) x = value; else if (index == 1) y = value; else if (index == 2) z = value; else throw new IndexOutOfRangeException(); } }
    public static ivec3 operator +(ivec3 a, ivec3 b) => new(a.x + b.x, a.y + b.y, a.z + b.z);
    public static ivec3 operator -(ivec3 a, ivec3 b) => new(a.x - b.x, a.y - b.y, a.z - b.z);
    public static ivec3 operator -(ivec3 value) => new(-value.x, -value.y, -value.z);
    public static bool operator ==(ivec3 a, ivec3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
    public static bool operator !=(ivec3 a, ivec3 b) => !(a == b);
    public readonly bool Equals(ivec3 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is ivec3 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y, z);
}

[StructLayout(LayoutKind.Sequential)]
public struct ivec4 : IEquatable<ivec4>
{
    public int x;
    public int y;
    public int z;
    public int w;
    public ivec4(int x, int y, int z, int w) => (this.x, this.y, this.z, this.w) = (x, y, z, w);
    public ivec4(int value) : this(value, value, value, value) { }
    public static ivec4 Zero => new(0);
    public int this[int index] { readonly get => index switch { 0 => x, 1 => y, 2 => z, 3 => w, _ => throw new IndexOutOfRangeException() }; set { if (index == 0) x = value; else if (index == 1) y = value; else if (index == 2) z = value; else if (index == 3) w = value; else throw new IndexOutOfRangeException(); } }
    public static ivec4 operator +(ivec4 a, ivec4 b) => new(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w);
    public static ivec4 operator -(ivec4 a, ivec4 b) => new(a.x - b.x, a.y - b.y, a.z - b.z, a.w - b.w);
    public static bool operator ==(ivec4 a, ivec4 b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;
    public static bool operator !=(ivec4 a, ivec4 b) => !(a == b);
    public readonly bool Equals(ivec4 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is ivec4 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y, z, w);
}

[StructLayout(LayoutKind.Sequential)]
public struct bvec2 : IEquatable<bvec2>
{
    public bool x;
    public bool y;
    public bvec2(bool x, bool y) => (this.x, this.y) = (x, y);
    public bvec2(bool value) : this(value, value) { }
    public static bvec2 False => new(false);
    public static bvec2 True => new(true);
    public static bool operator ==(bvec2 a, bvec2 b) => a.x == b.x && a.y == b.y;
    public static bool operator !=(bvec2 a, bvec2 b) => !(a == b);
    public readonly bool Equals(bvec2 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is bvec2 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(x, y);
}

/// <summary>Column-vector, column-major 3x3 matrix compatible with the renderer's GLSL convention.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct mat3 : IEquatable<mat3>
{
    public float m00, m01, m02;
    public float m10, m11, m12;
    public float m20, m21, m22;

    public mat3(float diagonal) : this(new vec3(diagonal, 0, 0), new vec3(0, diagonal, 0), new vec3(0, 0, diagonal)) { }
    public mat3(vec3 c0, vec3 c1, vec3 c2) => (m00, m01, m02, m10, m11, m12, m20, m21, m22) =
        (c0.x, c0.y, c0.z, c1.x, c1.y, c1.z, c2.x, c2.y, c2.z);
    public mat3(mat4 value) : this(new vec3(value.m00, value.m01, value.m02), new vec3(value.m10, value.m11, value.m12), new vec3(value.m20, value.m21, value.m22)) { }
    public static mat3 Identity => new(1f);
    public vec3 this[int column] { readonly get => column switch { 0 => new(m00, m01, m02), 1 => new(m10, m11, m12), 2 => new(m20, m21, m22), _ => throw new IndexOutOfRangeException() }; set { if (column == 0) (m00, m01, m02) = (value.x, value.y, value.z); else if (column == 1) (m10, m11, m12) = (value.x, value.y, value.z); else if (column == 2) (m20, m21, m22) = (value.x, value.y, value.z); else throw new IndexOutOfRangeException(); } }
    public static vec3 operator *(mat3 m, vec3 v) => new(m.m00 * v.x + m.m10 * v.y + m.m20 * v.z, m.m01 * v.x + m.m11 * v.y + m.m21 * v.z, m.m02 * v.x + m.m12 * v.y + m.m22 * v.z);
    public static mat3 operator *(mat3 a, mat3 b) => new(a * b[0], a * b[1], a * b[2]);
    public static bool operator ==(mat3 a, mat3 b) => a.m00 == b.m00 && a.m01 == b.m01 && a.m02 == b.m02 && a.m10 == b.m10 && a.m11 == b.m11 && a.m12 == b.m12 && a.m20 == b.m20 && a.m21 == b.m21 && a.m22 == b.m22;
    public static bool operator !=(mat3 a, mat3 b) => !(a == b);
    public readonly bool Equals(mat3 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is mat3 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(HashCode.Combine(m00, m01, m02, m10, m11), HashCode.Combine(m12, m20, m21, m22));
}

/// <summary>Column-vector, column-major 4x4 matrix with OpenGL clip-space depth.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct mat4 : IEquatable<mat4>
{
    public float m00, m01, m02, m03;
    public float m10, m11, m12, m13;
    public float m20, m21, m22, m23;
    public float m30, m31, m32, m33;

    public mat4(float diagonal) : this(new vec4(diagonal, 0, 0, 0), new vec4(0, diagonal, 0, 0), new vec4(0, 0, diagonal, 0), new vec4(0, 0, 0, diagonal)) { }
    public mat4(vec4 c0, vec4 c1, vec4 c2, vec4 c3) => (m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m30, m31, m32, m33) =
        (c0.x, c0.y, c0.z, c0.w, c1.x, c1.y, c1.z, c1.w, c2.x, c2.y, c2.z, c2.w, c3.x, c3.y, c3.z, c3.w);
    public mat4(float m00, float m01, float m02, float m03, float m10, float m11, float m12, float m13,
        float m20, float m21, float m22, float m23, float m30, float m31, float m32, float m33) =>
        (this.m00, this.m01, this.m02, this.m03, this.m10, this.m11, this.m12, this.m13, this.m20, this.m21, this.m22, this.m23, this.m30, this.m31, this.m32, this.m33) =
        (m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m30, m31, m32, m33);

    public static mat4 Identity => new(1f);
    public float this[int column, int row]
    {
        readonly get => this[column * 4 + row];
        set => this[column * 4 + row] = value;
    }
    public float this[int index]
    {
        readonly get => index switch
        {
            0 => m00, 1 => m01, 2 => m02, 3 => m03,
            4 => m10, 5 => m11, 6 => m12, 7 => m13,
            8 => m20, 9 => m21, 10 => m22, 11 => m23,
            12 => m30, 13 => m31, 14 => m32, 15 => m33,
            _ => throw new IndexOutOfRangeException()
        };
        set
        {
            switch (index)
            {
                case 0: m00 = value; break; case 1: m01 = value; break; case 2: m02 = value; break; case 3: m03 = value; break;
                case 4: m10 = value; break; case 5: m11 = value; break; case 6: m12 = value; break; case 7: m13 = value; break;
                case 8: m20 = value; break; case 9: m21 = value; break; case 10: m22 = value; break; case 11: m23 = value; break;
                case 12: m30 = value; break; case 13: m31 = value; break; case 14: m32 = value; break; case 15: m33 = value; break;
                default: throw new IndexOutOfRangeException();
            }
        }
    }

    private readonly Matrix4x4 ToNumerics() => new(
        m00, m01, m02, m03,
        m10, m11, m12, m13,
        m20, m21, m22, m23,
        m30, m31, m32, m33);

    private static mat4 FromNumerics(Matrix4x4 m) => new(
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44);

    public readonly mat4 Inversed
    {
        get
        {
            if (!Matrix4x4.Invert(ToNumerics(), out var inverse)) return new mat4(float.NaN);
            return FromNumerics(inverse);
        }
    }
    public readonly mat4 Inverse => Inversed;
    public readonly float Determinant => ToNumerics().GetDeterminant();
    public readonly float[] ToArray() =>
        [m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m30, m31, m32, m33];
    public readonly mat4 Transposed => new(
        new vec4(m00, m10, m20, m30), new vec4(m01, m11, m21, m31),
        new vec4(m02, m12, m22, m32), new vec4(m03, m13, m23, m33));

    public static mat4 Translate(vec3 value) => new(
        new vec4(1, 0, 0, 0), new vec4(0, 1, 0, 0), new vec4(0, 0, 1, 0), new vec4(value, 1));
    public static mat4 Translate(float x, float y, float z) => Translate(new vec3(x, y, z));
    public static mat4 Scale(float value) => Scale(new vec3(value));
    public static mat4 Scale(float x, float y, float z) => Scale(new vec3(x, y, z));
    public static mat4 Scale(vec3 value) => new(
        new vec4(value.x, 0, 0, 0), new vec4(0, value.y, 0, 0), new vec4(0, 0, value.z, 0), new vec4(0, 0, 0, 1));
    public static mat4 RotateX(float radians) => FromNumerics(Matrix4x4.CreateRotationX(radians));
    public static mat4 RotateY(float radians) => FromNumerics(Matrix4x4.CreateRotationY(radians));
    public static mat4 RotateZ(float radians) => FromNumerics(Matrix4x4.CreateRotationZ(radians));
    public static mat4 Rotate(float radians, vec3 axis) => FromNumerics(Matrix4x4.CreateFromAxisAngle(axis.Normalized, radians));

    public static mat4 Perspective(float fovY, float aspect, float near, float far)
    {
        float f = 1f / MathF.Tan(fovY * 0.5f);
        return new mat4(
            new vec4(f / aspect, 0, 0, 0), new vec4(0, f, 0, 0),
            new vec4(0, 0, -(far + near) / (far - near), -1),
            new vec4(0, 0, -(2f * far * near) / (far - near), 0));
    }

    public static mat4 Ortho(float left, float right, float bottom, float top) => Ortho(left, right, bottom, top, -1f, 1f);
    public static mat4 Ortho(float left, float right, float bottom, float top, float near, float far) => new(
        new vec4(2f / (right - left), 0, 0, 0), new vec4(0, 2f / (top - bottom), 0, 0),
        new vec4(0, 0, -2f / (far - near), 0), new vec4(-(right + left) / (right - left), -(top + bottom) / (top - bottom), -(far + near) / (far - near), 1));

    public static mat4 LookAt(vec3 eye, vec3 target, vec3 up)
    {
        vec3 forward = (target - eye).Normalized;
        vec3 side = vec3.Cross(forward, up).Normalized;
        vec3 correctedUp = vec3.Cross(side, forward);
        return new mat4(
            new vec4(side.x, correctedUp.x, -forward.x, 0),
            new vec4(side.y, correctedUp.y, -forward.y, 0),
            new vec4(side.z, correctedUp.z, -forward.z, 0),
            new vec4(-vec3.Dot(side, eye), -vec3.Dot(correctedUp, eye), vec3.Dot(forward, eye), 1));
    }

    public static mat4 operator *(mat4 a, mat4 b)
    {
        // System.Numerics uses row vectors; reversing operands preserves the column-vector API.
        return FromNumerics(Matrix4x4.Multiply(b.ToNumerics(), a.ToNumerics()));
    }

    public static vec4 operator *(mat4 m, vec4 v) => new(
        m.m00 * v.x + m.m10 * v.y + m.m20 * v.z + m.m30 * v.w,
        m.m01 * v.x + m.m11 * v.y + m.m21 * v.z + m.m31 * v.w,
        m.m02 * v.x + m.m12 * v.y + m.m22 * v.z + m.m32 * v.w,
        m.m03 * v.x + m.m13 * v.y + m.m23 * v.z + m.m33 * v.w);
    public static vec3 operator *(mat4 m, vec3 v) => (m * new vec4(v, 1f)).xyz;
    public static mat4 operator +(mat4 a, mat4 b) => FromNumerics(a.ToNumerics() + b.ToNumerics());
    public static mat4 operator -(mat4 a, mat4 b) => FromNumerics(a.ToNumerics() - b.ToNumerics());
    public static mat4 operator *(mat4 m, float scale) => FromNumerics(m.ToNumerics() * scale);
    public static bool operator ==(mat4 a, mat4 b) => a.ToNumerics() == b.ToNumerics();
    public static bool operator !=(mat4 a, mat4 b) => !(a == b);
    public readonly bool Equals(mat4 other) => this == other;
    public override readonly bool Equals(object? obj) => obj is mat4 other && Equals(other);
    public override readonly int GetHashCode() => HashCode.Combine(HashCode.Combine(m00, m01, m02, m03, m10, m11, m12, m13), HashCode.Combine(m20, m21, m22, m23, m30, m31, m32, m33));
}

public static class glm
{
    public static float Radians(float degrees) => degrees * (MathF.PI / 180f);
    public static float Degrees(float radians) => radians * (180f / MathF.PI);
    public static float Lerp(float start, float end, float amount) => start + (end - start) * amount;
}