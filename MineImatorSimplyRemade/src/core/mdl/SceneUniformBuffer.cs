using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.math;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.mdl;

[StructLayout(LayoutKind.Explicit, Size = ByteSize)]
public struct FillLightUniforms
{
    public const int Capacity = 8;
    internal const int ShadowCapacity = 2;
    private const int LightStride = 5;
    private const int MatrixOffset = 16 + Capacity * LightStride * 16;
    internal const int ByteSize = MatrixOffset + ShadowCapacity * 64;

    [InlineArray(Capacity * LightStride)]
    private struct LightVectors { private vec4 _first; }

    [InlineArray(ShadowCapacity)]
    private struct ShadowMatrices { private mat4 _first; }

    [FieldOffset(0)] private int _count;
    [FieldOffset(4)] private int _shadowCount;
    [FieldOffset(16)] private LightVectors _vectors;
    [FieldOffset(MatrixOffset)] private ShadowMatrices _matrices;

    internal readonly bool IsFull => _count == Capacity;
    internal readonly int Count => _count;
    internal readonly int ShadowCount => _shadowCount;

    internal void Add(vec3 directionToLight, vec3 radiance, bool castsShadows = false,
        vec3 areaPosition = default, vec3 areaRight = default, float halfWidth = 0f,
        vec3 areaUp = default, float halfHeight = 0f, float areaRange = 0f, bool isArea = false)
    {
        float slot = castsShadows && _shadowCount < ShadowCapacity ? ++_shadowCount : 0f;
        int offset = _count * LightStride;
        _vectors[offset] = new vec4(directionToLight, slot);
        _vectors[offset + 1] = new vec4(radiance, isArea ? 1f : 0f);
        _vectors[offset + 2] = new vec4(areaPosition, halfWidth);
        _vectors[offset + 3] = new vec4(areaRight, halfHeight);
        _vectors[offset + 4] = new vec4(areaUp, areaRange);
        _count++;
    }

    internal readonly vec4 DirectionAndShadowSlot(int index) => _vectors[index * LightStride];
    internal readonly vec4 LightValue(int index, int field) => _vectors[index * LightStride + field];
    internal void SetShadowMatrix(int slot, mat4 matrix) => _matrices[slot - 1] = matrix;
}

/// <summary>
/// Manages a single shared GL uniform buffer object (UBO) for scene-constant
/// lighting data.  Uploaded once per frame by the Viewport and shared by all
/// meshes, eliminating ~12 per-mesh <c>glUniform</c> calls.
///
/// All colour/light values are pre-baked on the CPU side (strength multipliers
/// baked in) before upload, so the shader reads them directly as-is — matching
/// the original per-mesh uniform behaviour exactly.
///
/// The std140 block stores the matrix and built-in lighting in the first
/// 192 bytes, followed by custom fill counts, five vec4 light records and shadow matrices.
/// </summary>
public sealed class SceneUniformBuffer : IDisposable
{
    private readonly GL _gl;
    private uint _ubo;
    private const uint BindingPoint = 0;

    private const int FillLightsOffset = 192;
    private readonly byte[] _data = new byte[FillLightsOffset + FillLightUniforms.ByteSize];
    private int _lastHash;
    private readonly HashSet<uint> _linkedPrograms = new();

    public SceneUniformBuffer(GL gl)
    {
        _gl = gl;
        EnsureBufferCreated();
    }

    private unsafe void EnsureBufferCreated()
    {
        if (_ubo != 0) return;
        _gl.GenBuffers(1, out _ubo);
        _gl.BindBuffer(GLEnum.UniformBuffer, _ubo);
        fixed (byte* p = _data)
            _gl.BufferData(GLEnum.UniformBuffer, (uint)_data.Length, p, GLEnum.DynamicDraw);
        _gl.BindBuffer(GLEnum.UniformBuffer, 0);
    }

    public void EnsureInitialized(uint shaderProgram)
    {
        EnsureBufferCreated();
        if (!_linkedPrograms.Contains(shaderProgram))
            BindToShader(shaderProgram);
        else
            _gl.BindBufferBase(GLEnum.UniformBuffer, BindingPoint, _ubo);
    }

    public void BindToShader(uint shaderProgram)
    {
        EnsureBufferCreated();
        if (_ubo == 0) return;
        uint idx = _gl.GetUniformBlockIndex(shaderProgram, "SceneData");
        if (idx != uint.MaxValue)
            _gl.UniformBlockBinding(shaderProgram, idx, BindingPoint);
        _gl.BindBufferBase(GLEnum.UniformBuffer, BindingPoint, _ubo);
        _linkedPrograms.Add(shaderProgram);
    }

    /// <summary>
    /// Upload all scene-constant lighting data.  Values should already be
    /// pre-baked (strength multipliers applied) — matching what the shader
    /// expects as-is.
    /// </summary>
    public unsafe void Upload(
        mat4 lightSpaceMatrix,
        vec3 ambient,               // already * ambientStrength
        vec3 lightDir,
        vec3 lightColor,            // already * lightIntensity
        vec3 sunFillLightDir,
        vec3 sunFillLightColor,     // already * sunFillStrength
        vec3 moonFillLightDir,
        vec3 moonFillLightColor,    // already * moonFillStrength
        int   shadowDebugMode,
        bool  mainLightCastsShadows,
        bool  sunFillLightCastsShadows,
        bool  moonFillLightCastsShadows,
        in FillLightUniforms fillLights = default)
    {
        EnsureBufferCreated();

        WriteMat4(0,   lightSpaceMatrix);
        WriteVec3(64,  ambient);
        WriteVec3(80,  lightDir);
        WriteVec3(96,  lightColor);
        WriteVec3(112, sunFillLightDir);
        WriteVec3(128, sunFillLightColor);
        WriteVec3(144, moonFillLightDir);
        WriteVec3(160, moonFillLightColor);
        WriteInt(176, shadowDebugMode);
        WriteInt(180, mainLightCastsShadows ? 1 : 0);
        WriteInt(184, sunFillLightCastsShadows ? 1 : 0);
        WriteInt(188, moonFillLightCastsShadows ? 1 : 0);
        MemoryMarshal.Write(_data.AsSpan(FillLightsOffset), in fillLights);

        int hash = HashData();
        if (hash != _lastHash)
        {
            _lastHash = hash;
            fixed (byte* p = _data)
            {
                _gl.BindBuffer(GLEnum.UniformBuffer, _ubo);
                _gl.BufferSubData(GLEnum.UniformBuffer, 0, (uint)_data.Length, p);
                _gl.BindBuffer(GLEnum.UniformBuffer, 0);
            }
        }

        _gl.BindBufferBase(GLEnum.UniformBuffer, BindingPoint, _ubo);
    }

    private void WriteFloat(int o, float v) { System.Buffer.BlockCopy(BitConverter.GetBytes(v), 0, _data, o, 4); }
    private void WriteInt(int o, int v)     { System.Buffer.BlockCopy(BitConverter.GetBytes(v), 0, _data, o, 4); }
    private void WriteVec3(int o, vec3 v)   { WriteFloat(o, v.x); WriteFloat(o + 4, v.y); WriteFloat(o + 8, v.z); }

    private unsafe void WriteMat4(int o, mat4 m)
    {
        float[] f =
        {
            m.m00, m.m01, m.m02, m.m03,
            m.m10, m.m11, m.m12, m.m13,
            m.m20, m.m21, m.m22, m.m23,
            m.m30, m.m31, m.m32, m.m33,
        };
        System.Buffer.BlockCopy(f, 0, _data, o, 64);
    }

    private int HashData()
    {
        int h = -2128831035;
        foreach (byte b in _data) { h ^= b; h *= 16777619; }
        return h;
    }

    public void Dispose()
    {
        if (_ubo != 0) _gl.DeleteBuffers(1, in _ubo);
    }
}
