using System;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.mdl.material.materials;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.mdl;

/// <summary>
/// A GPU-resident triangle mesh.  Each vertex stores a position (vec3), a
/// normal (vec3), and an optional UV coordinate (vec2), interleaved as
/// [ px, py, pz, nx, ny, nz, u, v … ].
///
/// Usage:
///   1. Populate <see cref="Vertices"/> (positions) and <see cref="Normals"/>
///      (one normal per vertex, or leave empty for auto-generation).
///   2. Optionally populate <see cref="TexCoords"/> (one UV per vertex).
///      Leave empty for untextured meshes (UV defaults to 0,0).
///   3. Optionally set <see cref="Indices"/> for indexed drawing; leave null
///      for non-indexed mode.
///   4. Call <see cref="Upload"/> to push data to the GPU.
///   5. Call <see cref="Render"/> each frame.
///   6. Optionally set <see cref="TextureId"/> to a GL texture handle to
///      render with a texture instead of the flat <see cref="Albedo"/> colour.
/// </summary>
public partial class Mesh : IDisposable
{
    private readonly GL _gl;

    private uint _vbo, _ebo, _vao, _skinVbo;
    private Shader _shader;
    private Shader? _graphShader, _noGraphShader;
    public static bool ShaderSpecializationEnabled = true;
    private int _shadowGeometryVersion;
    private BevelSourceGeometry? _bevelSourceGeometry;
    private BevelGeometryData? _bevelGeneratedGeometry;
    private (float Width, int Segments)? _bevelSettings;
    private bool _updatingBevelGeometry;

    private sealed record BevelSourceGeometry(vec3[] Vertices, vec3[] Normals, vec2[] TexCoords, uint[]? Indices);

    internal string? BevelStatus { get; private set; }
    internal bool BevelWidthClamped { get; private set; }

    internal void SetBevelGeometry(float? width, int segments, string? unsupportedReason = null)
    {
        if (width is null || unsupportedReason != null)
        {
            ClearBevelGeometry();
            BevelStatus = unsupportedReason;
            return;
        }
        if (_bevelSettings == (width.Value, segments)) return;
        _bevelSourceGeometry ??= new BevelSourceGeometry(Vertices.ToArray(), Normals.ToArray(), TexCoords.ToArray(),
            Indices == null ? null : (uint[])Indices.Clone());

        if (!BevelGeometry.TryBuild(_bevelSourceGeometry.Vertices, _bevelSourceGeometry.TexCoords,
                _bevelSourceGeometry.Indices, width.Value, segments, out var geometry, out string reason))
        {
            ClearBevelGeometry();
            BevelStatus = reason;
            return;
        }

        Vertices.Clear();
        Vertices.AddRange(geometry!.Vertices);
        Normals.Clear();
        Normals.AddRange(geometry.Normals);
        TexCoords.Clear();
        TexCoords.AddRange(geometry.TexCoords);
        Indices = null;
        _bevelGeneratedGeometry = geometry;
        _updatingBevelGeometry = true;
        try { Upload(); }
        finally { _updatingBevelGeometry = false; }
        _bevelSettings = (width.Value, segments);
        BevelWidthClamped = width.Value > geometry.Width + Math.Max(geometry.Width * 1e-4f, 1e-6f);
        BevelStatus = null;
    }

    private bool MatchesBevelGeneratedGeometry()
    {
        if (_bevelGeneratedGeometry is not { } generated || Indices != null ||
            Vertices.Count != generated.Vertices.Length || Normals.Count != generated.Normals.Length ||
            TexCoords.Count != generated.TexCoords.Length)
            return false;
        return Vertices.SequenceEqual(generated.Vertices) && Normals.SequenceEqual(generated.Normals) &&
            TexCoords.SequenceEqual(generated.TexCoords);
    }

    private void ClearBevelGeometry()
    {
        if (_bevelSourceGeometry is not { } source)
        {
            _bevelSettings = null;
            _bevelGeneratedGeometry = null;
            BevelWidthClamped = false;
            return;
        }
        Vertices.Clear();
        Vertices.AddRange(source.Vertices);
        Normals.Clear();
        Normals.AddRange(source.Normals);
        TexCoords.Clear();
        TexCoords.AddRange(source.TexCoords);
        Indices = source.Indices == null ? null : (uint[])source.Indices.Clone();
        _bevelSourceGeometry = null;
        _bevelGeneratedGeometry = null;
        _bevelSettings = null;
        BevelWidthClamped = false;
        _updatingBevelGeometry = true;
        try { Upload(); }
        finally { _updatingBevelGeometry = false; }
    }

    // ── CPU-side geometry ─────────────────────────────────────────────────────

    /// <summary>Vertex positions (XYZ). Must have Count % 3 == 0 for non-indexed meshes.</summary>
    public readonly List<vec3> Vertices = new();
    private vec3[]? _clothVertices;
    private vec3[]? _clothNormals;
    internal bool HasClothGeometry => _clothVertices != null;
    internal int GeometryVersion => _shadowGeometryVersion;
    public IReadOnlyList<vec3> RenderVertices => _clothVertices ?? (IReadOnlyList<vec3>)Vertices;
    public IReadOnlyList<vec3> RenderNormals => _clothNormals ?? (IReadOnlyList<vec3>)Normals;

    public unsafe void SetClothGeometry(vec3[]? positions)
    {
        if (positions == null && _clothVertices == null) return;
        if (positions != null && positions.Length != Vertices.Count)
            throw new InvalidDataException("Cloth topology no longer matches the source mesh.");
        _clothVertices = positions;
        _clothNormals = positions == null ? null : new vec3[positions.Length];
        if (positions != null)
        {
            int count = Indices is { Length: > 0 } ? Indices.Length : positions.Length;
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = Indices is { Length: > 0 } ? checked((int)Indices[i]) : i;
                int b = Indices is { Length: > 0 } ? checked((int)Indices[i + 1]) : i + 1;
                int c = Indices is { Length: > 0 } ? checked((int)Indices[i + 2]) : i + 2;
                vec3 normal = vec3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                _clothNormals![a] += normal;
                _clothNormals[b] += normal;
                _clothNormals[c] += normal;
            }
            for (int i = 0; i < positions.Length; i++)
                _clothNormals![i] = _clothNormals[i].LengthSqr > 1e-16f ? _clothNormals[i].Normalized : vec3.UnitY;
        }
        _shadowGeometryVersion++;
        ComputeBoundingSphere();
        if (_baseVertexData == null || _vbo == 0) return;
        float[] data = (float[])_baseVertexData.Clone();
        for (int i = 0; i < Vertices.Count; i++)
        {
            vec3 p = RenderVertices[i], n = RenderNormals[i];
            int offset = i * _vertexFloats;
            data[offset] = p.x; data[offset + 1] = p.y; data[offset + 2] = p.z;
            data[offset + 3] = n.x; data[offset + 4] = n.y; data[offset + 5] = n.z;
        }
        _gl.BindBuffer(GLEnum.ArrayBuffer, _vbo);
        _gl.BufferSubData(GLEnum.ArrayBuffer, 0, (nuint)(data.Length * sizeof(float)), data);
        _gl.BindBuffer(GLEnum.ArrayBuffer, 0);
    }

    /// <summary>
    /// Local voxel centers for auto-emissive terrain merged into this mesh.
    /// Empty for ordinary meshes, which use their bounding sphere as the light source.
    /// </summary>
    public readonly List<vec3> AutoEmissionCenters = new();

    /// <summary>
    /// Per-vertex normals, parallel to <see cref="Vertices"/>.
    /// Leave empty to auto-generate flat normals from triangles during <see cref="Upload"/>.
    /// </summary>
    public readonly List<vec3> Normals = new();

    /// <summary>
    /// Per-vertex texture coordinates (UV), parallel to <see cref="Vertices"/>.
    /// Leave empty for untextured meshes — the shader will use <see cref="Albedo"/> instead.
    /// </summary>
    public readonly List<vec2> TexCoords = new();

    // ── Skinning ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Per-vertex bone indices (up to 4 per vertex), parallel to <see cref="Vertices"/>.
    /// Only used when <see cref="IsSkinned"/> is true.
    /// </summary>
    public readonly List<ivec4> BoneIndices = new();

    /// <summary>
    /// Per-vertex bone weights (up to 4 per vertex), parallel to <see cref="Vertices"/>.
    /// Only used when <see cref="IsSkinned"/> is true.
    /// </summary>
    public readonly List<vec4> BoneWeights = new();

    /// <summary>
    /// Bone names used by this mesh, indexed by the bone indices in <see cref="BoneIndices"/>.
    /// </summary>
    public readonly List<string> BoneNames = new();

    /// <summary>
    /// Inverse bind matrices for each bone in <see cref="BoneNames"/>.
    /// These transform from mesh space to bone space in the bind pose.
    /// </summary>
    public readonly List<mat4> BoneInverseBindMatrices = new();

    /// <summary>
    /// Current bone matrices, uploaded to the shader each frame.
    /// Computed as <c>meshWorldInverse * boneWorld * inverseBindMatrix * meshWorld</c>
    /// so the shader can deform vertices in the mesh's local space.
    /// </summary>
    public List<mat4>? BoneMatrices { get; set; }

    /// <summary>Optional GPU bend state shared by all meshes on a Mine-imator bone.</summary>
    public GpuBendState? GpuBend { get; set; }

    /// <summary>
    /// Original undeformed segment distances from the bend's AxisStart, parallel to
    /// <see cref="Vertices"/>. Optional; populate before <see cref="Upload"/> so
    /// vertex edits do not change bend weights.
    /// </summary>
    public readonly List<float> BendSourceSegmentPositions = new();

    /// <summary>True when this mesh has skinning data and should be GPU-deformed.</summary>
    public bool IsSkinned => BoneIndices.Count > 0 && BoneIndices.Count == Vertices.Count;

    /// <summary>
    /// Local-space bounding sphere center (computed from vertices during Upload).
    /// </summary>
    public vec3 BoundingSphereCenter;
    /// <summary>Local axis-aligned bounds, for the shader graph's Generated coordinates.</summary>
    public vec3 BoundsMin = new(-0.5f), BoundsMax = new(0.5f);

    /// <summary>
    /// Local-space bounding sphere radius (computed from vertices during Upload).
    /// </summary>
    public float BoundingSphereRadius;

    /// <summary>
    /// Optional index buffer (uint32).  Leave null for plain <c>DrawArrays</c>.
    /// </summary>
    public uint[]? Indices;

    // ── Animation ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Key into <see cref="TerrainAtlas.AnimatedTextures"/>.
    /// Samples the spritesheet at scene timeline time, or advances in real time
    /// for standalone previews.
    /// Leave empty (default) for static textures.
    /// </summary>
    public string AnimationKey = "";
    public bool EndPortalSurface;
    public static float EffectTime;

    /// <summary>Logical atlas key used to resolve independently selected Minecraft material maps.</summary>
    public string MinecraftTextureKey = "";

    public static WindSettings Wind;
    public bool AffectedByWind;
    public bool TerrainAffectedByWind;
    public bool WaterAffectedByWind = true;
    public int TerrainWindKind;
    private string? _windTextureKey;
    private int _textureWindKind;
    public int EffectiveWindKind
    {
        get
        {
            if (TerrainWindKind != 0) return TerrainWindKind;
            if (_windTextureKey != MinecraftTextureKey)
            {
                _windTextureKey = MinecraftTextureKey;
                _textureWindKind = WindSettings.ClassifyTexture(MinecraftTextureKey);
            }
            return _textureWindKind;
        }
    }
    internal bool IsTerrainWater => !MinecraftItemTexture && EffectiveWindKind == WindSettings.WaterKind;
    internal static WaterSurfaceSettings WaterSurface = WaterSurfaceSettings.Default;
    internal bool UsesDefaultWaterMaterial => WaterSurface.Enabled && IsTerrainWater && !PbrEnabled &&
        Reflection <= 0f && Transmission <= 0f && CustomShader is not { Enabled: true };

    public bool WindActive => Wind.Enabled && !PickOnly && !DepthTestDisabled &&
        (!IsTerrainWater || WaterAffectedByWind) &&
        (AffectedByWind || (TerrainAffectedByWind && EffectiveWindKind != 0));
    public int WindKind => AffectedByWind ? 0 : EffectiveWindKind;
    public float WindBoundsPadding => WindActive ? Wind.MaximumDisplacement * (WindKind == 4 ? 2f : 1f) : 0f;

    /// <summary>Whether the logical texture key belongs to ItemsAtlas rather than TerrainAtlas.</summary>
    public bool MinecraftItemTexture = false;

    /// <summary>Accumulated real-time seconds since the animation started.</summary>
    private double _animTime = 0.0;

    /// <summary>Minecraft runs at 20 ticks/s; each frametime unit = 1 tick.</summary>
    private const double SecondsPerTick = 1.0 / 20.0;

    // ── Overlay / unlit flags ─────────────────────────────────────────────────

    /// <summary>
    /// When true, the mesh is rendered without lighting: ambient, diffuse, and
    /// point-light contributions are all bypassed and the raw albedo/texture colour
    /// is used directly.  Intended for editor overlays such as the camera icon.
    /// </summary>
    public bool Unlit = false;

    /// <summary>
    /// When true, depth testing is disabled while drawing this mesh so it always
    /// renders on top of all other geometry in the scene.  The depth buffer is
    /// also left unmodified (depth writes off) so the overlay does not occlude
    /// objects rendered after it.  Intended for editor overlays such as the camera icon.
    /// </summary>
    public bool DepthTestDisabled = false;

    /// <summary>
    /// Keeps depth testing enabled while preventing this mesh from affecting
    /// depth-dependent rendering passes.
    /// </summary>
    public bool DepthWriteDisabled = false;

    /// <summary>
    /// When true, this mesh is genuinely alpha-*blended* (e.g. water, whose texture
    /// is a uniform ~70% opacity) rather than merely alpha-*cutout* (e.g. leaves,
    /// glass panes — pixels are either fully opaque or fully transparent). The
    /// viewport routes translucent meshes through the depth-tested,
    /// depth-write-off blend pass after depth-writing geometry. Writing full depth
    /// for partially transparent pixels would otherwise make water wrongly hide
    /// opaque geometry behind it. See <see cref="TerrainAtlas.IsTextureTranslucent"/>.
    /// </summary>
    public bool IsTranslucent = false;

    internal bool RequiresTranslucentPass => (IsTranslucent || ShaderGraphTranslucent || DefaultMaterial.Transmission > 0f) &&
        AlphaMode is not (MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);

    internal (bool ignoresDepth, bool translucent, float depth, float distance, int index) GetRenderSortKey(
        mat4 model, vec3 cameraPosition, float depth, int index)
    {
        bool translucent = RequiresTranslucentPass;
        float distance = translucent ? -((model * new vec4(BoundingSphereCenter, 1f)).xyz - cameraPosition).LengthSqr : 0f;
        return (DepthWriteDisabled, translucent, depth, distance, index);
    }

    internal (vec3 center, float radius) GetShadowBounds()
    {
        GpuBendState? bend = HasClothGeometry ? null : GpuBend;
        if (bend == null || bend.Angle == vec3.Zero)
            return (BoundingSphereCenter, BoundingSphereRadius);

        vec3 center = bend.ShapePosition + bend.Pivot;
        const float maximumBendScale = 1.405f;
        float radius = (vec3.Distance(BoundingSphereCenter, center) + BoundingSphereRadius) * maximumBendScale;
        return (center, radius);
    }

    /// <summary>
    /// Optional render ordering hint used by the viewport for coplanar layered
    /// meshes (e.g. Mine-imator facial rigs). Lower values render first.
    /// </summary>
    public float SortDepth = 0f;

    /// <summary>
    /// When true, this mesh is excluded from normal scene rendering and is
    /// intended only for editor helper passes such as colour picking and
    /// silhouette masking.
    /// </summary>
    public bool PickOnly = false;

    /// <summary>
    /// When false this mesh is excluded from fog even when global fog is enabled.
    /// </summary>
    public bool IncludeInFog = true;

    /// <summary>
    /// When true this mesh uses linear texture filtering; when false nearest filtering.
    /// </summary>
    public bool BlurTexture = false;

    /// <summary>
    /// When true this mesh samples with mipmap minification filters.
    /// </summary>
    public bool TextureMipmaps = false;

    // ── Shape keys (blend shapes / morph targets) ─────────────────────────────

    /// <summary>
    /// One shape key imported from a model file (e.g. a glTF morph target such
    /// as a facial expression).  <see cref="Deltas"/> stores the per-vertex
    /// offset from the base mesh — the final position is
    /// <c>basePosition + Weight * Deltas[v]</c>.  Normals are recomputed from
    /// the deformed positions (see <see cref="RecomputeShapeKeyNormals"/>) so
    /// lighting follows the morphed surface instead of the stale base pose.
    /// </summary>
    public class ShapeKey
    {
        public string Name = "";
        public float[] Deltas = Array.Empty<float>(); // length == Vertices.Count * 3 (x,y,z per vertex)
        public float Weight = 0f;                     // user-controlled, typically -1..1
    }

    /// <summary>
    /// All shape keys defined for this mesh.  Empty for meshes without morph
    /// data.  Order is the display / animation order.
    /// </summary>
    public readonly List<ShapeKey> ShapeKeys = new();

    /// <summary>True if this mesh has any morph-target data.</summary>
    public bool HasShapeKeys => ShapeKeys.Count > 0;

    /// <summary>True when at least one shape key weight is non-zero.</summary>
    public bool HasActiveShapeKey =>
        _shapeKeyDirty || ShapeKeys.Any(sk => sk.Weight != 0f);

    /// <summary>
    /// CPU-side copy of the interleaved base vertex data (positions, normals,
    /// UVs) created by <see cref="Upload"/>.  Used as the source for re-
    /// generating the VBO when a shape-key weight changes.
    /// </summary>
    private float[]? _baseVertexData;
    private int _vertexFloats = 8;

    /// <summary>
    /// CPU-side copy of the deformed interleaved vertex data, rebuilt from
    /// <see cref="_baseVertexData"/> plus the current shape-key weights on
    /// demand.  Allocated lazily and reused between refreshes.
    /// </summary>
    private float[]? _deformedVertexData;

    /// <summary>Set whenever a shape-key weight changes so the VBO is refreshed.</summary>
    private bool _shapeKeyDirty = false;

    /// <summary>
    /// Sets a shape key's weight in the range [-1, 1] and marks the mesh for a
    /// VBO re-upload on the next render.  Out-of-range values are clamped.
    /// </summary>
    public void SetShapeKeyWeight(int index, float weight)
    {
        if (index < 0 || index >= ShapeKeys.Count) return;
        float clamped = Math.Clamp(weight, -1f, 1f);
        if (ShapeKeys[index].Weight == clamped) return;
        ShapeKeys[index].Weight = clamped;
        _shapeKeyDirty = true;
    }

    /// <summary>
    /// Sets every shape key weight to 0 (effectively reverts to the base mesh).
    /// </summary>
    public void ResetShapeKeys()
    {
        bool anyNonZero = false;
        foreach (var sk in ShapeKeys.Where(sk => sk.Weight != 0f))
        {
            sk.Weight = 0f; anyNonZero = true;
        }
        if (anyNonZero) _shapeKeyDirty = true;
    }

    /// <summary>
    /// Adds a shape key to the mesh.  The deltas array length must match
    /// <see cref="Vertices"/>.Count * 3.
    /// </summary>
    public void AddShapeKey(string name, float[] deltas)
    {
        if (deltas == null || deltas.Length != Vertices.Count * 3) return;
        ShapeKeys.Add(new ShapeKey { Name = name, Deltas = deltas });
        _shapeKeyDirty = true;
    }

    /// <summary>
    /// Recomputes the deformed vertex positions by applying every shape key's
    /// weight to its delta buffer, then re-uploads the full interleaved VBO
    /// (<c>[px py pz nx ny nz u v]</c> × vertexCount) via
    /// <c>glBufferSubData</c>.  The whole buffer is rewritten because the
    /// positions are interleaved with the normal and UV streams; uploading
    /// only the position bytes would leave the rest of each vertex slot
    /// pointing at stale memory and collapse the mesh into a triangle.
    /// This is a cheap, per-vertex CPU pass that runs only when a weight
    /// changes (typically once per user slider drag), not on every frame.
    /// </summary>
    public unsafe void RefreshShapeKeyGeometry()
    {
        if (_vao == 0 || _vbo == 0) return;
        if (_baseVertexData == null) return; // Upload() not yet called
        if (!_shapeKeyDirty) return;
        if (ShapeKeys.Count == 0) { _shapeKeyDirty = false; return; }

        int vertexCount = Vertices.Count;
        if (vertexCount == 0) { _shapeKeyDirty = false; return; }

        int floatsPerVertex = _vertexFloats;
        int totalFloats = vertexCount * floatsPerVertex;
        int totalBytes  = totalFloats * sizeof(float);
        _shadowGeometryVersion++;

        bool anyActive = false;
        foreach (var sk in ShapeKeys)
        {
            if (sk.Weight != 0f && sk.Deltas != null && sk.Deltas.Length >= vertexCount * 3)
            {
                anyActive = true;
                break;
            }
        }

        if (!anyActive)
        {
            // All weights are 0 — restore the original interleaved data so
            // the VBO matches what Upload() produced.
            _gl.BindBuffer(GLEnum.ArrayBuffer, _vbo);
            fixed (float* p = _baseVertexData)
                _gl.BufferSubData(GLEnum.ArrayBuffer, 0, (uint)totalBytes, p);
            _gl.BindBuffer(GLEnum.ArrayBuffer, 0);
            _shapeKeyDirty = false;
            return;
        }

        // Build the deformed interleaved data from the cached base data plus
        // the weighted shape-key deltas.  Allocating once and reusing on
        // subsequent refreshes keeps the GC happy during slider drags.
        if (_deformedVertexData == null || _deformedVertexData.Length != totalFloats)
            _deformedVertexData = new float[totalFloats];
        Array.Copy(_baseVertexData, 0, _deformedVertexData, 0, totalFloats);

        foreach (var sk in ShapeKeys)
        {
            if (sk.Weight == 0f || sk.Deltas == null || sk.Deltas.Length < vertexCount * 3) continue;
            float w = sk.Weight;
            var d  = sk.Deltas;
            var p  = _deformedVertexData;
            for (int v = 0; v < vertexCount; v++)
            {
                int di = v * 3;
                int vi = v * floatsPerVertex;
                p[vi + 0] += w * d[di + 0];
                p[vi + 1] += w * d[di + 1];
                p[vi + 2] += w * d[di + 2];
            }
        }

        // Positions moved but the normal slots above still hold the base
        // mesh's normals — left unmodified, shading on displaced regions
        // looks flat/inside-out and reinforces the "deforming in weird
        // ways" appearance, especially for shape keys with large deltas.
        // Recompute per-vertex smooth normals from the deformed positions
        // so lighting follows the morphed surface.
        RecomputeShapeKeyNormals(_deformedVertexData, vertexCount, floatsPerVertex);

        _gl.BindBuffer(GLEnum.ArrayBuffer, _vbo);
        fixed (float* p = _deformedVertexData)
            _gl.BufferSubData(GLEnum.ArrayBuffer, 0, (uint)totalBytes, p);
        _gl.BindBuffer(GLEnum.ArrayBuffer, 0);

        _shapeKeyDirty = false;
    }

    /// <summary>
    /// Recomputes area-weighted smooth per-vertex normals from
    /// <paramref name="interleavedData"/>'s current (shape-key-deformed)
    /// positions and writes them back into the same buffer's normal slots.
    /// Vertices that aren't referenced by any triangle (degenerate/unused)
    /// keep whatever normal they already had. Uses <see cref="Indices"/>
    /// when present, otherwise treats every three consecutive vertices as
    /// a triangle, mirroring <see cref="GenerateNormals"/>'s topology
    /// handling but accumulating (rather than overwriting) per-vertex
    /// contributions for smooth shading.
    /// </summary>
    private void RecomputeShapeKeyNormals(float[] interleavedData, int vertexCount, int floatsPerVertex)
    {
        var accum = new vec3[vertexCount];

        void Accumulate(int i0, int i1, int i2)
        {
            int b0 = i0 * floatsPerVertex;
            int b1 = i1 * floatsPerVertex;
            int b2 = i2 * floatsPerVertex;

            var p0 = new vec3(interleavedData[b0],     interleavedData[b0 + 1], interleavedData[b0 + 2]);
            var p1 = new vec3(interleavedData[b1],     interleavedData[b1 + 1], interleavedData[b1 + 2]);
            var p2 = new vec3(interleavedData[b2],     interleavedData[b2 + 1], interleavedData[b2 + 2]);

            // Un-normalized face normal: magnitude is proportional to triangle
            // area, giving a standard area-weighted contribution to each of
            // its vertices' accumulated normal.
            vec3 faceNormal = vec3.Cross(p1 - p0, p2 - p0);

            accum[i0] += faceNormal;
            accum[i1] += faceNormal;
            accum[i2] += faceNormal;
        }

        if (Indices != null && Indices.Length >= 3)
        {
            for (int i = 0; i + 2 < Indices.Length; i += 3)
                Accumulate((int)Indices[i], (int)Indices[i + 1], (int)Indices[i + 2]);
        }
        else
        {
            for (int i = 0; i + 2 < vertexCount; i += 3)
                Accumulate(i, i + 1, i + 2);
        }

        for (int v = 0; v < vertexCount; v++)
        {
            vec3 n = accum[v];
            float lenSq = n.x * n.x + n.y * n.y + n.z * n.z;
            if (lenSq <= 1e-12f) continue; // unreferenced/degenerate — keep existing normal

            vec3 norm = n.Normalized;
            int vi = v * floatsPerVertex;
            interleavedData[vi + 3] = norm.x;
            interleavedData[vi + 4] = norm.y;
            interleavedData[vi + 5] = norm.z;
        }
    }

    // ── Material ──────────────────────────────────────────────────────────────
    //
    // A mesh owns one Material per surface (currently always exactly one — multi
    // -surface support is scaffolded via the surface accessors below but every
    // caller in this codebase renders single-material meshes). All shading
    // properties (base colour/alpha, texture, emission, double-sidedness, …)
    // live on that Material and are exposed below as simple properties so
    // existing call sites (loaders, UI panels, viewport) keep working exactly
    // as before while the actual storage/source-of-truth is the Material
    // object itself instead of duplicate loose fields on the mesh.

    private readonly List<Material> _surfaces = new() { new StandardMaterial() };

    public int GetSurfaceCount() => _surfaces.Count;
    public Material SurfaceGetMaterial(int index) => _surfaces[index];
    public void SurfaceSetMaterial(int index, Material mat) => _surfaces[index] = mat;

    /// <summary>
    /// The <see cref="StandardMaterial"/> driving this mesh's appearance
    /// (surface 0). If surface 0 has been replaced with a non-<see cref="StandardMaterial"/>
    /// via <see cref="SurfaceSetMaterial"/>, a fresh <see cref="StandardMaterial"/> is
    /// substituted so rendering always has valid shading data to read from.
    /// </summary>
    private StandardMaterial DefaultMaterial
    {
        get
        {
            if (_surfaces.Count == 0)
                _surfaces.Add(new StandardMaterial());

            if (_surfaces[0] is not StandardMaterial std)
            {
                std = new StandardMaterial();
                _surfaces[0] = std;
            }

            return std;
        }
    }

    /// <summary>
    /// OpenGL texture handle to bind when rendering this mesh.
    /// Set to 0 (default) to render with the flat <see cref="Albedo"/> colour.
    /// Backed by <see cref="StandardMaterial.AlbedoTexture"/>.
    /// </summary>
    public uint TextureId
    {
        get => DefaultMaterial.AlbedoTexture;
        set => DefaultMaterial.AlbedoTexture = value;
    }

    public uint NormalTexture
    {
        get => DefaultMaterial.NormalTexture;
        set => DefaultMaterial.NormalTexture = value;
    }

    public uint SurfaceTexture
    {
        get => DefaultMaterial.SurfaceTexture;
        set => DefaultMaterial.SurfaceTexture = value;
    }

    public bool PbrEnabled
    {
        get => DefaultMaterial.PbrEnabled;
        set => DefaultMaterial.PbrEnabled = value;
    }

    public float Metallic
    {
        get => DefaultMaterial.Metallic;
        set => DefaultMaterial.Metallic = Math.Clamp(value, 0f, 1f);
    }

    public float Roughness
    {
        get => DefaultMaterial.Roughness;
        set => DefaultMaterial.Roughness = Math.Clamp(value, 0f, 1f);
    }

    public float Reflection
    {
        get => DefaultMaterial.Reflection;
        set => DefaultMaterial.Reflection = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    public float Ior
    {
        get => DefaultMaterial.Ior;
        set => DefaultMaterial.Ior = Math.Clamp(float.IsFinite(value) ? value : 1.45f, 1f, 4f);
    }

    public float Transmission
    {
        get => DefaultMaterial.Transmission;
        set => DefaultMaterial.Transmission = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    public float Specular
    {
        get => DefaultMaterial.Specular;
        set => DefaultMaterial.Specular = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0.5f;
    }

    public float RefractionDepth
    {
        get => DefaultMaterial.RefractionDepth;
        set => DefaultMaterial.RefractionDepth = Math.Clamp(float.IsFinite(value) ? value : 0.2f, 0f, 16f);
    }

    public float NormalStrength
    {
        get => DefaultMaterial.NormalStrength;
        set => DefaultMaterial.NormalStrength = Math.Max(value, 0f);
    }

    public float OcclusionStrength
    {
        get => DefaultMaterial.OcclusionStrength;
        set => DefaultMaterial.OcclusionStrength = Math.Clamp(value, 0f, 1f);
    }

    public float HeightScale
    {
        get => DefaultMaterial.HeightScale;
        set => DefaultMaterial.HeightScale = Math.Clamp(value, -0.1f, 0.1f);
    }

    public bool NormalEnabled
    {
        get => DefaultMaterial.NormalEnabled;
        set => DefaultMaterial.NormalEnabled = value;
    }

    public uint EmissionTexture
    {
        get => DefaultMaterial.EmissionTexture;
        set => DefaultMaterial.EmissionTexture = value;
    }

    public MaterialGlintMode GlintMode
    {
        get => DefaultMaterial.GlintMode;
        set => DefaultMaterial.GlintMode = value;
    }

    public uint GlintTexture
    {
        get => DefaultMaterial.GlintTexture;
        set => DefaultMaterial.GlintTexture = value;
    }

    public float GlintScale
    {
        get => DefaultMaterial.GlintScale;
        set => DefaultMaterial.GlintScale = Math.Clamp(value, 0.001f, 1000f);
    }

    public float GlintSpeed
    {
        get => DefaultMaterial.GlintSpeed;
        set => DefaultMaterial.GlintSpeed = float.IsFinite(value) ? value : 1f;
    }

    public float GlintStrength
    {
        get => DefaultMaterial.GlintStrength;
        set => DefaultMaterial.GlintStrength = Math.Max(0f, value);
    }

    /// <summary>Optional independent alpha mask (used by textured flat text).</summary>
    public uint AlphaMaskTextureId { get; set; }
    public bool IsTextAlphaMask { get; set; }
    public vec4 TextMaskOutlineColor { get; set; } = new vec4(0f, 0f, 0f, 1f);

    /// <summary>
    /// When true, back-face culling is disabled for this mesh so both sides are
    /// visible.  When false (default), only front faces (CCW winding) are drawn.
    /// Backed by <see cref="StandardMaterial.DoubleSided"/>.
    /// </summary>
    public bool DoubleSided
    {
        get => DefaultMaterial.DoubleSided;
        set => DefaultMaterial.DoubleSided = value;
    }

    /// <summary>
    /// When true, culls front faces so only backfaces render.
    /// Useful for "inside-out" rendering on selected objects.
    /// </summary>
    public bool CullFrontFaces { get; set; } = false;

    /// <summary>
    /// Intrinsic mesh colour multiplied by the scene object's material colour.
    /// </summary>
    public vec3 BaseTint { get; set; } = new vec3(1f);
    public bool BaseDoubleSided { get; set; }
    public BiomeTintKind BiomeTint { get; set; }
    public vec3 RenderAlbedo => Albedo * BiomeEnvironment.GetTint(BiomeTint);

    /// <summary>Authored geometry opacity multiplied by the scene material opacity.</summary>
    public float BaseAlpha { get; set; } = 1f;

    // Model/shape colors remain separate from editable timeline material channels.
    public vec4 BaseBlendColor { get; set; } = vec4.Ones;
    public vec4 BaseMixColor { get; set; } = vec4.Zero;

    /// <summary>
    /// Base colour passed to the fragment shader as <c>uAlbedo</c>.
    /// Backed by the RGB channels of <see cref="StandardMaterial.AlbedoColor"/>.
    /// </summary>
    public vec3 Albedo
    {
        get => DefaultMaterial.AlbedoColor.xyz;
        set
        {
            var mat = DefaultMaterial;
            mat.AlbedoColor = new vec4(value, mat.AlbedoColor.w);
        }
    }

    /// <summary>
    /// Overall opacity of this mesh [0 = fully transparent, 1 = fully opaque].
    /// Combined with the texture alpha (if any) in the fragment shader.
    /// Backed by the alpha channel of <see cref="StandardMaterial.AlbedoColor"/>.
    /// </summary>
    public float Alpha
    {
        get => DefaultMaterial.AlbedoColor.w;
        set
        {
            var mat = DefaultMaterial;
            mat.AlbedoColor = new vec4(mat.AlbedoColor.xyz, value);
        }
    }

    public MaterialAlphaMode AlphaMode
    {
        get => DefaultMaterial.AlphaMode;
        set => DefaultMaterial.AlphaMode = value;
    }

    public float AlphaClipThreshold
    {
        get => DefaultMaterial.AlphaClipThreshold;
        set => DefaultMaterial.AlphaClipThreshold = Math.Clamp(value, 0f, 1f);
    }

    public MaterialBlendMode BlendMode
    {
        get => DefaultMaterial.BlendMode;
        set => DefaultMaterial.BlendMode = value;
    }

    internal static void ApplyBlendMode(GL gl, MaterialBlendMode mode)
    {
        var source = mode switch
        {
            MaterialBlendMode.Multiply => GLEnum.DstColor,
            MaterialBlendMode.Screen => GLEnum.OneMinusDstColor,
            _ => GLEnum.SrcAlpha
        };
        var destination = mode is MaterialBlendMode.Add or MaterialBlendMode.Subtract or MaterialBlendMode.Screen
            ? GLEnum.One : GLEnum.OneMinusSrcAlpha;
        gl.BlendEquationSeparate(mode == MaterialBlendMode.Subtract ? GLEnum.FuncReverseSubtract : GLEnum.FuncAdd,
            GLEnum.FuncAdd);
        gl.BlendFuncSeparate(source, destination,
            GLEnum.One, GLEnum.OneMinusSrcAlpha);
    }

    public vec4 BlendColor
    {
        get => DefaultMaterial.BlendColor;
        set => DefaultMaterial.BlendColor = value;
    }

    public vec4 MixColor
    {
        get => DefaultMaterial.MixColor;
        set => DefaultMaterial.MixColor = value;
    }

    public MaterialColorAdjustments ColorAdjustments
    {
        get => DefaultMaterial.ColorAdjustments;
        set => DefaultMaterial.ColorAdjustments = value;
    }

    public ShaderGraph? CustomShader { get; set; }

    public vec2 TextureOffset
    {
        get => DefaultMaterial.TextureOffset;
        set => DefaultMaterial.TextureOffset = value;
    }

    public vec2 TextureRepeat
    {
        get => DefaultMaterial.TextureRepeat;
        set => DefaultMaterial.TextureRepeat = new vec2(Math.Max(0.0001f, value.x), Math.Max(0.0001f, value.y));
    }

    public bvec2 TextureMirror
    {
        get => DefaultMaterial.TextureMirror;
        set => DefaultMaterial.TextureMirror = value;
    }

    /// <summary>
    /// When true, adds emissive lighting to the final shaded result.
    /// Backed by <see cref="StandardMaterial.EmissionEnabled"/>.
    /// </summary>
    public bool EmissionEnabled
    {
        get => DefaultMaterial.EmissionEnabled;
        set => DefaultMaterial.EmissionEnabled = value;
    }

    /// <summary>
    /// Emissive RGB colour added in the fragment shader when
    /// <see cref="EmissionEnabled"/> is true.
    /// Backed by the RGB channels of <see cref="StandardMaterial.Emission"/>.
    /// </summary>
    public vec3 EmissionColor
    {
        get => DefaultMaterial.Emission.xyz;
        set
        {
            var mat = DefaultMaterial;
            mat.Emission = new vec4(value, mat.Emission.w);
        }
    }

    /// <summary>
    /// Scalar multiplier for <see cref="EmissionColor"/>.
    /// Backed by <see cref="StandardMaterial.EmissionEnergyMultiplier"/>.
    /// </summary>
    public float EmissionEnergy
    {
        get => DefaultMaterial.EmissionEnergyMultiplier;
        set => DefaultMaterial.EmissionEnergyMultiplier = value;
    }

    /// <summary>
    /// Subsurface scattering distance in Mine-imator pixels, 16 per block (0 = disabled).
    /// </summary>
    public float Subsurface
    {
        get => DefaultMaterial.Subsurface;
        set => DefaultMaterial.Subsurface = Math.Max(value, 0f);
    }

    /// <summary>
    /// Per-channel subsurface scattering radius.
    /// </summary>
    public vec3 SubsurfaceRadius
    {
        get => DefaultMaterial.SubsurfaceRadius;
        set => DefaultMaterial.SubsurfaceRadius = new vec3(
            Math.Max(0f, value.x),
            Math.Max(0f, value.y),
            Math.Max(0f, value.z));
    }

    /// <summary>
    /// Subsurface tint colour.
    /// </summary>
    public vec3 SubsurfaceColor
    {
        get => DefaultMaterial.SubsurfaceColor.xyz;
        set
        {
            var mat = DefaultMaterial;
            mat.SubsurfaceColor = new vec4(value, mat.SubsurfaceColor.w);
        }
    }

    /// <summary>
    /// Anisotropy-like phase value used by the highlight scatter term.
    /// </summary>
    public float SubsurfaceHighlight
    {
        get => DefaultMaterial.SubsurfaceHighlight;
        set => DefaultMaterial.SubsurfaceHighlight = Math.Clamp(value, -0.95f, 0.95f);
    }

    /// <summary>
    /// Strength of the highlight scatter term.
    /// </summary>
    public float SubsurfaceHighlightStrength
    {
        get => DefaultMaterial.SubsurfaceHighlightStrength;
        set => DefaultMaterial.SubsurfaceHighlightStrength = Math.Max(0f, value);
    }

    /// <summary>
    /// When true, emissive lighting from this mesh is treated as indirect-only.
    /// </summary>
    public bool EmissionIndirectOnly
    {
        get => DefaultMaterial.EmissionIndirectOnly;
        set => DefaultMaterial.EmissionIndirectOnly = value;
    }

    /// <summary>
    /// Per-mesh auto-emission level (0..15) inferred from Minecraft block data.
    /// </summary>
    public byte AutoEmissionLevel
    {
        get => DefaultMaterial.AutoEmissionLevel;
        set => DefaultMaterial.AutoEmissionLevel = value;
    }

    // ── Construction ──────────────────────────────────────────────────────────

    /// <summary>
    /// Creates a <see cref="Mesh"/> and populates it with a default unit cube
    /// centred at the origin so the viewport always has something to show.
    /// Call <see cref="Upload"/> after construction (or after filling custom geometry).
    /// </summary>
    public Mesh(GL gl)
    {
        _gl = gl;
        //BuildDefaultCube();
        //Upload();
    }

    internal bool HasGreedyExtrusion { get; set; }

    /// <summary>
    /// Creates a <see cref="Mesh"/> with caller-supplied geometry.
    /// <paramref name="vertices"/> and <paramref name="normals"/> must be the
    /// same length; pass an empty/null normals list to auto-generate flat normals.
    /// </summary>
    public Mesh(GL gl, IEnumerable<vec3> vertices, IEnumerable<vec3>? normals = null, uint[]? indices = null)
    {
        _gl = gl;
        Vertices.AddRange(vertices);
        if (normals != null) Normals.AddRange(normals);
        Indices = indices;
        Upload();
    }

    /// <summary>
    /// Creates an independent deep copy of this mesh: geometry, skinning data,
    /// shape keys, animation state, and material are all copied so edits made
    /// to the clone (material colour, shape-key weights, texture, …) never
    /// affect the original instance and vice versa. The clone gets its own
    /// GPU buffers via <see cref="Upload"/>.
    /// </summary>
    public Mesh Clone()
    {
        var clone = CreateCloneGeometry(_gl);
        clone.HasGreedyExtrusion = HasGreedyExtrusion;
        BevelSourceGeometry? bevelSource = _bevelSourceGeometry;

        clone.Vertices.AddRange(bevelSource?.Vertices ?? Vertices.ToArray());
        clone.AutoEmissionCenters.AddRange(AutoEmissionCenters);
        clone.Normals.AddRange(bevelSource?.Normals ?? Normals.ToArray());
        clone.TexCoords.AddRange(bevelSource?.TexCoords ?? TexCoords.ToArray());
        clone.BoneIndices.AddRange(BoneIndices);
        clone.BoneWeights.AddRange(BoneWeights);
        clone.BoneNames.AddRange(BoneNames);
        clone.BoneInverseBindMatrices.AddRange(BoneInverseBindMatrices);
        clone.GpuBend = GpuBend;
        clone.BendSourceSegmentPositions.AddRange(BendSourceSegmentPositions);
        uint[]? sourceIndices = bevelSource?.Indices ?? Indices;
        clone.Indices = sourceIndices != null ? (uint[])sourceIndices.Clone() : null;

        clone.AnimationKey        = AnimationKey;
        clone.EndPortalSurface = EndPortalSurface;
        clone.MinecraftTextureKey = MinecraftTextureKey;
        clone.TerrainWindKind = TerrainWindKind;
        clone.AffectedByWind = AffectedByWind;
        clone.TerrainAffectedByWind = TerrainAffectedByWind;
        clone.WaterAffectedByWind = WaterAffectedByWind;
        clone.MinecraftItemTexture = MinecraftItemTexture;
        clone.BaseTint            = BaseTint;
        clone.BaseDoubleSided     = BaseDoubleSided;
        clone.BiomeTint           = BiomeTint;
        clone.BaseAlpha           = BaseAlpha;
        clone.BaseBlendColor      = BaseBlendColor;
        clone.BaseMixColor        = BaseMixColor;
        clone.Unlit                = Unlit;
        clone.DepthTestDisabled    = DepthTestDisabled;
        clone.DepthWriteDisabled   = DepthWriteDisabled;
        clone.IsTranslucent        = IsTranslucent;
        clone.SortDepth            = SortDepth;
        clone.PickOnly             = PickOnly;
        clone.CullFrontFaces       = CullFrontFaces;
        clone.IncludeInFog         = IncludeInFog;
        clone.BlurTexture          = BlurTexture;
        clone.TextureMipmaps       = TextureMipmaps;

        foreach (var sk in ShapeKeys)
        {
            clone.ShapeKeys.Add(new ShapeKey
            {
                Name   = sk.Name,
                Deltas = (float[])sk.Deltas.Clone(),
                Weight = sk.Weight
            });
        }

        // Deep-copy surface 0's material so palette/colour edits on the clone
        // never write through to the source mesh's shared StandardMaterial.
        var srcMat = DefaultMaterial;
        var dstMat = clone.DefaultMaterial;
        clone.CustomShader = CustomShader;
        dstMat.AlbedoColor              = srcMat.AlbedoColor;
        dstMat.BlendColor               = srcMat.BlendColor;
        dstMat.MixColor                 = srcMat.MixColor;
        dstMat.ColorAdjustments         = srcMat.ColorAdjustments;
        dstMat.AlbedoTexture            = srcMat.AlbedoTexture;
        dstMat.Metallic                 = srcMat.Metallic;
        dstMat.Roughness                = srcMat.Roughness;
        dstMat.PbrEnabled               = srcMat.PbrEnabled;
        dstMat.Reflection               = srcMat.Reflection;
        dstMat.Ior                      = srcMat.Ior;
        dstMat.Transmission             = srcMat.Transmission;
        dstMat.Specular                 = srcMat.Specular;
        dstMat.RefractionDepth          = srcMat.RefractionDepth;
        dstMat.SurfaceTexture           = srcMat.SurfaceTexture;
        dstMat.NormalStrength           = srcMat.NormalStrength;
        dstMat.OcclusionStrength        = srcMat.OcclusionStrength;
        dstMat.HeightScale              = srcMat.HeightScale;
        dstMat.NormalEnabled             = srcMat.NormalEnabled;
        dstMat.NormalTexture             = srcMat.NormalTexture;
        dstMat.Transparency              = srcMat.Transparency;
        dstMat.BlendMode                 = srcMat.BlendMode;
        dstMat.EmissionEnabled           = srcMat.EmissionEnabled;
        dstMat.EmissionTexture           = srcMat.EmissionTexture;
        dstMat.Emission                  = srcMat.Emission;
        dstMat.EmissionEnergyMultiplier  = srcMat.EmissionEnergyMultiplier;
        dstMat.Subsurface                = srcMat.Subsurface;
        dstMat.SubsurfaceRadius          = srcMat.SubsurfaceRadius;
        dstMat.SubsurfaceColor           = srcMat.SubsurfaceColor;
        dstMat.SubsurfaceHighlight       = srcMat.SubsurfaceHighlight;
        dstMat.SubsurfaceHighlightStrength = srcMat.SubsurfaceHighlightStrength;
        dstMat.EmissionIndirectOnly      = srcMat.EmissionIndirectOnly;
        dstMat.AutoEmissionLevel         = srcMat.AutoEmissionLevel;
        dstMat.GlintMode                 = srcMat.GlintMode;
        dstMat.GlintTexture              = srcMat.GlintTexture;
        dstMat.GlintScale                = srcMat.GlintScale;
        dstMat.GlintSpeed                = srcMat.GlintSpeed;
        dstMat.GlintStrength             = srcMat.GlintStrength;
        dstMat.DoubleSided               = srcMat.DoubleSided;
        dstMat.TextureOffset              = srcMat.TextureOffset;
        dstMat.TextureRepeat              = srcMat.TextureRepeat;
        dstMat.TextureMirror              = srcMat.TextureMirror;

        if (Vertices.Count > 0)
            clone.Upload();

        return clone;
    }

    /// <summary>Creates an empty clone retaining derived geometry settings, without uploading.</summary>
    protected virtual Mesh CreateCloneGeometry(GL gl) => new Mesh(gl);

    protected virtual void GenerateVertices()
    {
        
    }

    /// <summary>
    /// Generates flat per-vertex normals from the current <see cref="Vertices"/> and
    /// <see cref="Indices"/> (or sequential triangles when no index buffer is set).
    /// Each triangle contributes the same face normal to all three of its vertices;
    /// shared vertices keep the normal of the last triangle that referenced them.
    /// Call this after populating <see cref="Vertices"/> (and optionally <see cref="Indices"/>)
    /// but before <see cref="Upload"/>.
    /// </summary>
    protected void GenerateNormals()
    {
        Normals.Clear();

        // Initialise one normal slot per vertex.
        for (int i = 0; i < Vertices.Count; i++)
            Normals.Add(vec3.Zero);

        if (Indices != null && Indices.Length >= 3)
        {
            // Index-aware: iterate over every triangle defined by the EBO.
            for (int i = 0; i + 2 < Indices.Length; i += 3)
            {
                uint i0 = Indices[i];
                uint i1 = Indices[i + 1];
                uint i2 = Indices[i + 2];

                vec3 edge1 = Vertices[(int)i1] - Vertices[(int)i0];
                vec3 edge2 = Vertices[(int)i2] - Vertices[(int)i0];
                vec3 n = vec3.Cross(edge1, edge2).Normalized;

                Normals[(int)i0] = n;
                Normals[(int)i1] = n;
                Normals[(int)i2] = n;
            }
        }
        else
        {
            // Non-indexed: every three consecutive vertices form a triangle.
            for (int i = 0; i + 2 < Vertices.Count; i += 3)
            {
                vec3 edge1 = Vertices[i + 1] - Vertices[i];
                vec3 edge2 = Vertices[i + 2] - Vertices[i];
                vec3 n = vec3.Cross(edge1, edge2).Normalized;

                Normals[i]     = n;
                Normals[i + 1] = n;
                Normals[i + 2] = n;
            }
        }

        // Ensure any leftover slots are not zero (shouldn't happen, but guard anyway).
        for (int i = 0; i < Normals.Count; i++)
            if (Normals[i] == vec3.Zero) Normals[i] = vec3.UnitY;
    }

    // ── Default geometry ──────────────────────────────────────────────────────

    protected void BuildDefaultCube()
    {
        // A unit cube (side 1) centred at origin, with per-face flat normals.
        // 6 faces × 2 triangles × 3 vertices = 36 vertices (no index buffer).
        var faces = new (vec3 normal, vec3[] quad)[]
        {
            // +Z front
            (new vec3(0,0,1),  new[]{ new vec3(-0.5f,-0.5f, 0.5f), new vec3( 0.5f,-0.5f, 0.5f), new vec3( 0.5f, 0.5f, 0.5f), new vec3(-0.5f, 0.5f, 0.5f) }),
            // -Z back
            (new vec3(0,0,-1), new[]{ new vec3( 0.5f,-0.5f,-0.5f), new vec3(-0.5f,-0.5f,-0.5f), new vec3(-0.5f, 0.5f,-0.5f), new vec3( 0.5f, 0.5f,-0.5f) }),
            // +Y top
            (new vec3(0,1,0),  new[]{ new vec3(-0.5f, 0.5f, 0.5f), new vec3( 0.5f, 0.5f, 0.5f), new vec3( 0.5f, 0.5f,-0.5f), new vec3(-0.5f, 0.5f,-0.5f) }),
            // -Y bottom
            (new vec3(0,-1,0), new[]{ new vec3(-0.5f,-0.5f,-0.5f), new vec3( 0.5f,-0.5f,-0.5f), new vec3( 0.5f,-0.5f, 0.5f), new vec3(-0.5f,-0.5f, 0.5f) }),
            // +X right
            (new vec3(1,0,0),  new[]{ new vec3( 0.5f,-0.5f, 0.5f), new vec3( 0.5f,-0.5f,-0.5f), new vec3( 0.5f, 0.5f,-0.5f), new vec3( 0.5f, 0.5f, 0.5f) }),
            // -X left
            (new vec3(-1,0,0), new[]{ new vec3(-0.5f,-0.5f,-0.5f), new vec3(-0.5f,-0.5f, 0.5f), new vec3(-0.5f, 0.5f, 0.5f), new vec3(-0.5f, 0.5f,-0.5f) }),
        };

        foreach (var (normal, quad) in faces)
        {
            // Two triangles per quad: (0,1,2) and (0,2,3)
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 })
            {
                Vertices.Add(quad[i]);
                Normals.Add(normal);
            }
        }
    }

    // ── GPU upload ────────────────────────────────────────────────────────────

    /// <summary>
    /// Uploads <see cref="Vertices"/> + <see cref="Normals"/> (or auto-generated
    /// flat normals) to a VAO/VBO.  Safe to call again after geometry changes —
    /// old GPU resources are deleted first.
    /// </summary>
    public unsafe void Upload()
    {
        if (!_updatingBevelGeometry)
        {
            if (_bevelSourceGeometry != null && !MatchesBevelGeneratedGeometry())
            {
                _bevelSourceGeometry = null;
                _bevelGeneratedGeometry = null;
                _bevelSettings = null;
                BevelStatus = null;
                BevelWidthClamped = false;
            }
        }
        _clothVertices = _clothNormals = null;
        _shadowGeometryVersion++;
        // Clean up previous GPU resources.
        if (_vao != 0)
        {
            _gl.DeleteVertexArrays(1, in _vao);
            _gl.DeleteBuffers(1, in _vbo);
            if (_ebo != 0) _gl.DeleteBuffers(1, in _ebo);
            if (_skinVbo != 0) _gl.DeleteBuffers(1, in _skinVbo);
            _vao = _vbo = _ebo = _skinVbo = 0;
        }

        if (Vertices.Count == 0) return;

        // Auto-generate flat normals if none were supplied by the subclass.
        if (Normals.Count != Vertices.Count)
            GenerateNormals();

        // Pad TexCoords to match vertex count with (0,0) if not provided.
        bool hasUVs = TexCoords.Count == Vertices.Count;

        bool isSkinned = IsSkinned;

        bool hasSourceSegments = BendSourceSegmentPositions.Count == Vertices.Count;
        // Append the original segment distance only for meshes that supply it.
        int floatsPerVertex = _vertexFloats = hasSourceSegments ? 9 : 8;
        float[] data = new float[Vertices.Count * floatsPerVertex];
        for (int i = 0; i < Vertices.Count; i++)
        {
            data[i * floatsPerVertex + 0] = Vertices[i].x;
            data[i * floatsPerVertex + 1] = Vertices[i].y;
            data[i * floatsPerVertex + 2] = Vertices[i].z;
            data[i * floatsPerVertex + 3] = Normals[i].x;
            data[i * floatsPerVertex + 4] = Normals[i].y;
            data[i * floatsPerVertex + 5] = Normals[i].z;
            data[i * floatsPerVertex + 6] = hasUVs ? TexCoords[i].x : 0f;
            data[i * floatsPerVertex + 7] = hasUVs ? TexCoords[i].y : 0f;
            if (hasSourceSegments)
                data[i * floatsPerVertex + 8] = BendSourceSegmentPositions[i];
        }

        _gl.GenVertexArrays(1, out _vao);
        _gl.GenBuffers(1, out _vbo);

        _gl.BindVertexArray(_vao);

        _gl.BindBuffer(GLEnum.ArrayBuffer, _vbo);
        _gl.BufferData(GLEnum.ArrayBuffer, (uint)(data.Length * sizeof(float)), data, GLEnum.StaticDraw);

        uint stride = (uint)(floatsPerVertex * sizeof(float));
        // location 0: position
        _gl.VertexAttribPointer(0, 3, GLEnum.Float, false, stride, 0);
        _gl.EnableVertexAttribArray(0);
        // location 1: normal
        _gl.VertexAttribPointer(1, 3, GLEnum.Float, false, stride, 3 * sizeof(float));
        _gl.EnableVertexAttribArray(1);
        // location 2: texcoord
        _gl.VertexAttribPointer(2, 2, GLEnum.Float, false, stride, 6 * sizeof(float));
        _gl.EnableVertexAttribArray(2);

        // Locations 5..8 are reserved for the instance model matrix.
        if (hasSourceSegments)
        {
            _gl.VertexAttribPointer(9, 1, GLEnum.Float, false, stride, 8 * sizeof(float));
            _gl.EnableVertexAttribArray(9);
        }

        // Skinning attributes
        if (isSkinned)
        {
            const int boneIndicesPerVertex = 4;
            const int boneWeightsPerVertex = 4;
            const int skinStride = boneIndicesPerVertex * sizeof(int) + boneWeightsPerVertex * sizeof(float);
            byte[] skinData = new byte[Vertices.Count * skinStride];

            for (int i = 0; i < Vertices.Count; i++)
            {
                int offset = i * skinStride;
                // Bone indices (int)
                BitConverter.GetBytes(BoneIndices[i].x).CopyTo(skinData, offset + 0);
                BitConverter.GetBytes(BoneIndices[i].y).CopyTo(skinData, offset + 4);
                BitConverter.GetBytes(BoneIndices[i].z).CopyTo(skinData, offset + 8);
                BitConverter.GetBytes(BoneIndices[i].w).CopyTo(skinData, offset + 12);
                // Weights
                BitConverter.GetBytes(BoneWeights[i].x).CopyTo(skinData, offset + 16);
                BitConverter.GetBytes(BoneWeights[i].y).CopyTo(skinData, offset + 20);
                BitConverter.GetBytes(BoneWeights[i].z).CopyTo(skinData, offset + 24);
                BitConverter.GetBytes(BoneWeights[i].w).CopyTo(skinData, offset + 28);
            }

            _gl.GenBuffers(1, out _skinVbo);
            _gl.BindBuffer(GLEnum.ArrayBuffer, _skinVbo);
            fixed (byte* p = skinData)
                _gl.BufferData(GLEnum.ArrayBuffer, (uint)skinData.Length, p, GLEnum.StaticDraw);

            uint skinStrideU = (uint)skinStride;
            // location 3: bone indices
            _gl.VertexAttribIPointer(3, 4, GLEnum.Int, skinStrideU, 0);
            _gl.EnableVertexAttribArray(3);
            // location 4: bone weights
            _gl.VertexAttribPointer(4, 4, GLEnum.Float, false, skinStrideU, boneIndicesPerVertex * sizeof(int));
            _gl.EnableVertexAttribArray(4);
        }

        // Index buffer
        if (Indices is { Length: > 0 })
        {
            _gl.GenBuffers(1, out _ebo);
            _gl.BindBuffer(GLEnum.ElementArrayBuffer, _ebo);
            _gl.BufferData(GLEnum.ElementArrayBuffer, (uint)(Indices.Length * sizeof(uint)), Indices, GLEnum.StaticDraw);
        }

        _gl.BindBuffer(GLEnum.ArrayBuffer, 0);
        _gl.BindVertexArray(0);

        // Compute local-space bounding sphere from the vertex positions.
        ComputeBoundingSphere();

        // Cache the freshly-built interleaved base data so the shape-key
        // refresh path can rebuild the VBO from it without re-interleaving
        // every time.  Any previous deformed buffer is invalidated.
        _baseVertexData    = data;
        _deformedVertexData = null;
        // Only mark dirty if the model already declares shape keys with
        // non-zero weights (rare on initial load — most start at 0).  When
        // shape keys are added later via AddShapeKey the dirty flag is set
        // there directly.
        if (ShapeKeys.Count > 0)
        {
            foreach (var t in ShapeKeys)
            {
                if (t.Weight != 0f) { _shapeKeyDirty = true; break; }
            }
        }
    }

    private void ComputeBoundingSphere()
    {
        if (Vertices.Count == 0)
        {
            BoundingSphereCenter = vec3.Zero;
            (BoundsMin, BoundsMax) = (new vec3(-0.5f), new vec3(0.5f));
            BoundingSphereRadius = 0.5f;
            return;
        }

        vec3 min = new(float.MaxValue);
        vec3 max = new(float.MinValue);
        foreach (var v in RenderVertices)
        {
            min = vec3.Min(min, v);
            max = vec3.Max(max, v);
        }

        BoundingSphereCenter = (min + max) * 0.5f;
        (BoundsMin, BoundsMax) = (min, max);
        BoundingSphereRadius = MathF.Sqrt(
            vec3.DistanceSqr(min, max)) * 0.5f;

        if (BoundingSphereRadius < 0.001f)
            BoundingSphereRadius = 0.5f;
    }

    // ── Point light data (set by Viewport before each draw call) ─────────────

    /// <summary>
    /// The lights this specific draw call should use. Repopulated by
    /// <c>Viewport.SelectPointLightsForMesh</c> immediately before every
    /// individual mesh's <see cref="Render"/> call — it is <b>not</b> the full
    /// list of every light in the scene. Each mesh gets only its own
    /// nearest/brightest/longest-range lights (mirroring how Godot's Forward
    /// Mobile / Compatibility renderers pick lights per mesh instance), so a
    /// mesh's lighting never depends on how many other lights exist elsewhere
    /// in the scene. Each entry:
    ///   pos               – world position of the light
    ///   color             – RGB colour
    ///   range             – maximum influence distance
    ///   energy            – overall brightness multiplier
    ///   shadowIndex       – which point-shadow cubemap to sample (-1 = none)
    ///   direction         – unit forward direction in world space (only used by spot lights;
    ///                       (0,0,0) for point lights)
    ///   indirectEnergy    – scalar for non-screen-space bounce contribution
    ///   spotCosOuterAngle – cosine of the outer (full-intensity) spot-cone half-angle;
    ///                       0 for point lights (disables the cone test in the shader)
    ///   spotCosInnerAngle – cosine of the inner (zero-intensity) spot-cone half-angle;
    ///                       0 for point lights
    ///   specular          – highlight strength (0 disables, 0.5 is the default)
    ///   realisticFalloff  – use inverse-square falloff windowed at the range instead of the default curve
    /// </summary>
    public static readonly List<(
        vec3 pos,
        vec3 color,
        float range,
        float energy,
        int   shadowIndex,
        vec3  direction,
        float indirectEnergy,
        float spotCosOuterAngle,
        float spotCosInnerAngle,
        float specular,
        bool  realisticFalloff)> PointLights = new();

    /// <summary>
    /// Global ambient light colour for lit meshes.
    /// Set by project settings UI; defaults to neutral white.
    /// </summary>
    public static vec3 GlobalAmbientColor = vec3.Ones;

    /// <summary>
    /// Global ambient light strength multiplier for lit meshes.
    /// </summary>
    public static float GlobalAmbientStrength = 0.35f;

    /// <summary>
    /// Global fill light (directional) colour for lit meshes.
    /// Set by project settings UI; defaults to light gray (0.85, 0.85, 0.85).
    /// </summary>
    public static vec3 GlobalFillLightColor = new vec3(0.85f, 0.85f, 0.85f);

    /// <summary>
    /// Global fill light strength multiplier for lit meshes.
    /// </summary>
    public static float GlobalFillLightStrength = 1f;

    public static vec3 GlobalSunFillLightColor = new(1f, 0.96862745f, 0.89411765f);
    public static float GlobalSunFillLightStrength = 0.25f;
    public static vec3 GlobalSunFillLightDirection = vec3.UnitY;
    public static bool SunFillLightCastsShadows = true;
    public static vec3 GlobalMoonFillLightColor = new(0.6f, 0.65f, 1f);
    public static float GlobalMoonFillLightStrength = 0.1f;
    public static vec3 GlobalMoonFillLightDirection = vec3.UnitY;
    public static bool MoonFillLightCastsShadows = false;
    public static bool MainFillLightCastsShadows = true;
    public static vec3 GlobalCameraPosition;
    public static bool FogEnabled;
    public static vec3 FogColor = new(0.5764706f, 0.5764706f, 1f);
    public static float FogDistance = 10000f;
    public static float FogFadeSize = 2000f;
    public static float FogHeight = 1250f;
    public static bool HeightFogEnabled;
    public static vec3 HeightFogColor = new(0.5764706f, 0.5764706f, 1f);
    public static float HeightFogSize = 4000f;
    public static float HeightFogOffset = -3850f;
    public static bool IndirectWorldEnabled;
    public static float IndirectWorldStrength = 1f;

    /// <summary>
    /// Export-only shadow state configured by <see cref="CameraViewport"/> when
    /// high-quality rendered capture is enabled.
    /// </summary>
    public static bool ShadowsEnabled = false;
    public static bool TransparentShadowsEnabled;
    public static int TransparentShadowChannel = -1;
    public static uint ShadowMapTexture = 0;
    public static mat4 ShadowLightSpaceMatrix = mat4.Identity;
    public static int ShadowDebugMode = 0;
    public static bool DirectionalShadowEnabled = true;
    internal const int CustomFillShadowUnit = 18;
    internal static bool CustomFillShadowMapBound;
    public static float ShadowBlurStrength = 1f;
    public static bool SssEnabled = false;
    public static int SssBlurSamples = 8;
    public static float SssStrength = 1f;
    public static float SssDesaturation = 0f;
    public static float SssColorThreshold = 0f;
    public static vec3 SssRadius = vec3.Ones;
    public static float SssHighlightSize = 1f;
    public static float SssHighlightStrength = 1f;
    public static float SssHighlightSharpness = 2f;
    public static float SssHighlightDesaturation = 0f;
    public static float SssHighlightColorThreshold = 0f;
    public static float SssAbsorption = 0.35f;

    /// <summary>
    /// Must match <c>MAX_POINT_SHADOWS</c> in simple.frag.
    /// </summary>
    public static readonly uint[] PointShadowCubeTextures = new uint[8];
    // Interned so Shader.GetUniformLocation resolves them through its identity-keyed fast path.
    private static readonly string[] PointShadowSamplerNames = Enumerable.Range(0, 8)
        .Select(i => string.Intern($"uPointShadowMaps[{i}]")).ToArray();

    /// <summary>
    /// Elapsed seconds since the last frame.  Set by the Viewport once per frame
    /// before any meshes are rendered so animated textures advance correctly.
    /// </summary>
    public static double DeltaTime = 0.0;

    /// <summary>
    /// Global gate for real-time animated texture progression when no timeline time is set.
    /// </summary>
    public static bool AdvanceAnimatedTextures = true;

    /// <summary>Absolute scene time in seconds for deterministic timeline sampling; null uses real-time animation.</summary>
    public static double? AnimatedTextureTimelineTimeSeconds;

    /// <summary>
    /// Shared scene-uniform buffer set by Viewport once per frame.
    /// When non-null, Mesh.Render binds it to the current shader program and
    /// skips uploading the scene-constant lighting uniforms that it contains.
    /// </summary>
    public static SceneUniformBuffer? SceneUBO;

    /// <summary>
    /// Global playback speed multiplier for animated textures.
    /// A value of 1.0 reproduces vanilla 20 FPS timing.
    /// </summary>
    public static double AnimatedTextureSpeedScale = 1.0;

    private double GetAnimatedTextureTimeSeconds(bool advance)
    {
        if (AnimatedTextureTimelineTimeSeconds is { } timelineTime)
            return timelineTime * AnimatedTextureSpeedScale;

        if (advance && AdvanceAnimatedTextures)
            _animTime += DeltaTime * AnimatedTextureSpeedScale;
        return _animTime;
    }

    internal static int GetAnimatedTextureFrameIndex(AnimatedTextureInfo animation, double timeSeconds)
    {
        // Avoid selecting the previous frame at exact tick boundaries due to floating-point rounding.
        double frame = Math.Floor(timeSeconds / SecondsPerTick / animation.FrameTime + 1e-9);
        int sequenceIndex = (int)(frame % animation.Frames.Length);
        if (sequenceIndex < 0) sequenceIndex += animation.Frames.Length;
        return animation.Frames[sequenceIndex];
    }

    // ── Custom shader graphs ──────────────────────────────────────────────────

    private const int ShaderGraphDataUnit = 12, ShaderGraphSceneColorUnit = 14;
    /// <summary>Texture units of the fog volume inputs; the viewport only provides them when the GPU has 18 units.</summary>
    internal const int FogVolumeRangeUnit = 16, FogVolumeSceneDepthUnit = 17;

    /// <summary>Current timeline frame for the shader graph Time node; see <see cref="EffectTime"/>.</summary>
    public static float EffectFrame;

    /// <summary>
    /// Copy of the scene colour drawn so far, captured by the viewport before a transmissive custom
    /// shader draws. Zero makes transmission fall back to alpha transparency.
    /// </summary>
    public static uint ShaderGraphSceneColorTexture;
    internal static vec2 OpticsViewportOrigin;
    internal static uint ReflectionDepthTexture, ReflectionNormalTexture;
    internal static vec4 ReflectionTraceSettings;
    internal static mat4 ReflectionInverseViewProj;

    /// <summary>
    /// Per-pixel RGBA32F ranges of the fog volume about to draw: R is the distance from the camera to the
    /// farthest inward-facing surface and A the distance to the nearest outward-facing one. The viewport
    /// renders it right before each fog volume; zero makes volumes fall back to a translucent shell.
    /// </summary>
    public static uint FogVolumeRangeTexture;

    /// <summary>Copy of the scene depth drawn so far, which ends the ray march of a fog volume.</summary>
    public static uint FogVolumeSceneDepthTexture;

    /// <summary>True while the viewport draws fog volume meshes into <see cref="FogVolumeRangeTexture"/>.</summary>
    public static bool FogVolumeRangePass;

    /// <summary>Window position of the viewport's lower-left pixel, which the fog textures start at.</summary>
    public static vec2 FogVolumeOrigin;

    /// <summary>Inverse of the projection-view matrix, used to turn the scene depth into a distance.</summary>
    public static mat4 FogVolumeInverseViewProj = mat4.Identity;

    private uint _graphTexture;
    private ShaderGraphProgram? _graphTextureProgram;

    /// <summary>The mesh's custom shader ends in a Fog Volume Output.</summary>
    internal bool IsFogVolume =>
        CustomShader is { Enabled: true } graph && graph.Program is { Error: null, Volume: true };

    /// <summary>
    /// This draw ray marches the volume (or records its range): both faces draw and nothing depth tests,
    /// because the shader clips the march against the scene depth itself.
    /// </summary>
    private bool FogVolumeDraw =>
        (FogVolumeRangePass || FogVolumeRangeTexture != 0 && FogVolumeSceneDepthTexture != 0) && IsFogVolume;

    internal bool UsesShaderGraphTransmission =>
        CustomShader is { Enabled: true } graph && graph.Program is { Error: null, Transmissive: true };

    internal bool UsesScreenSpaceReflections => DefaultMaterial.Reflection > 0f || (!Unlit && UsesDefaultWaterMaterial) ||
        CustomShader is { Enabled: true } graph && graph.Program is { Error: null, Reflective: true };

    internal bool UsesScreenSpaceOptics => UsesShaderGraphTransmission || UsesScreenSpaceReflections ||
        DefaultMaterial.Transmission > 0f || IsFogVolume;

    private bool ShaderGraphTranslucent =>
        CustomShader is { Enabled: true } graph && graph.Program is { Error: null, Translucent: true };

    private unsafe void ApplyShaderGraphUniforms(ShaderGraphProgram graph, mat4 view, mat4 proj)
    {
        _gl.ActiveTexture(GLEnum.Texture0 + ShaderGraphDataUnit);
        if (_graphTexture == 0) _graphTexture = _gl.GenTexture();
        _gl.BindTexture(GLEnum.Texture2D, _graphTexture);
        if (!ReferenceEquals(_graphTextureProgram, graph))
        {
            float[] texels = graph.CreateDataTexels(out int width, out int height);
            fixed (float* data = texels)
                _gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba32f, (uint)width, (uint)height, 0,
                    PixelFormat.Rgba, PixelType.Float, data);
            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMaxLevel, 0);
            _graphTextureProgram = graph;
        }
        SetUniformInt("uShaderGraphData", ShaderGraphDataUnit);
        bool fogInputs = graph.Volume && FogVolumeDraw;
        SetUniformBool("uFogVolumeRangePass", fogInputs && FogVolumeRangePass);
        SetUniformBool("uFogVolumeMarch", fogInputs && !FogVolumeRangePass);
        if (fogInputs)
        {
            // The range pass renders into the range texture, so it must not be bound while drawing.
            _gl.ActiveTexture(GLEnum.Texture0 + FogVolumeRangeUnit);
            _gl.BindTexture(GLEnum.Texture2D, FogVolumeRangePass ? 0 : FogVolumeRangeTexture);
            _gl.ActiveTexture(GLEnum.Texture0 + FogVolumeSceneDepthUnit);
            _gl.BindTexture(GLEnum.Texture2D, FogVolumeSceneDepthTexture);
            _gl.ActiveTexture(GLEnum.Texture0);
            SetUniformInt("uFogRange", FogVolumeRangeUnit);
            SetUniformInt("uFogSceneDepth", FogVolumeSceneDepthUnit);
            SetUniformVec2("uFogOrigin", FogVolumeOrigin);
            SetUniformMat4("uFogInverseViewProj", FogVolumeInverseViewProj);
            SetUniformBool("uFogInvertFaces", CullFrontFaces);
        }
        SetUniformInt("uShaderGraphCount", graph.Count);
        SetUniformInt("uShaderGraphOutputStart", graph.OutputStart);
        SetUniformInt("uShaderGraphFlags", graph.Flags);
        SetUniformFloat("uShaderGraphFrame", EffectFrame);
        SetUniformMat4("uShaderGraphView", view);
        SetUniformMat4("uShaderGraphViewProj", proj * view);
        SetUniformVec3("uShaderGraphBoundsMin", BoundsMin);
        SetUniformVec3("uShaderGraphBoundsSize", BoundsMax - BoundsMin);
    }

    private void ApplyShaderGraphSceneColor()
    {
        bool available = ShaderGraphSceneColorTexture != 0 && UsesScreenSpaceOptics;
        _gl.ActiveTexture(GLEnum.Texture0 + ShaderGraphSceneColorUnit);
        _gl.BindTexture(GLEnum.Texture2D, available ? ShaderGraphSceneColorTexture : 0);
        _gl.ActiveTexture(GLEnum.Texture0);
        SetUniformInt("uShaderGraphSceneColor", ShaderGraphSceneColorUnit);
        SetUniformBool("uShaderGraphSceneColorAvailable", available);
        if (!available || IsFogVolume) return;
        SetUniformVec2("uOpticsViewportOrigin", OpticsViewportOrigin);
        if (!UsesScreenSpaceReflections) return;
        SetUniformVec4("uReflectionTraceSettings", ReflectionTraceSettings);
        if (ReflectionDepthTexture == 0) return;
        // Fog marching and reflection tracing are mutually exclusive and share texture units.
        _gl.ActiveTexture(GLEnum.Texture0 + FogVolumeRangeUnit);
        _gl.BindTexture(GLEnum.Texture2D, ReflectionNormalTexture);
        _gl.ActiveTexture(GLEnum.Texture0 + FogVolumeSceneDepthUnit);
        _gl.BindTexture(GLEnum.Texture2D, ReflectionDepthTexture);
        _gl.ActiveTexture(GLEnum.Texture0);
        SetUniformInt("uFogRange", FogVolumeRangeUnit);
        SetUniformInt("uFogSceneDepth", FogVolumeSceneDepthUnit);
        SetUniformMat4("uFogInverseViewProj", ReflectionInverseViewProj);
    }

    // ── Rendering ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Draws the mesh using the supplied MVP matrices.
    /// The shader must already be loaded; call <see cref="Upload"/> before the
    /// first frame.
    /// </summary>
    public unsafe void Render(mat4 model, mat4 view, mat4 proj, HashSet<uint>? preparedMipmaps = null,
        bool useSceneLighting = true)
    {
        var instances = _pendingInstances;
        _pendingInstances = null;
        var combinedGeometry = _pendingCombinedGeometry;
        _pendingCombinedGeometry = null;
        if (Vertices.Count == 0) return;
        if (_vao == 0)
        {
            Console.Error.WriteLine("Render skipped: mesh has no uploaded VAO.");
            return;
        }
        // Veldrid also uploads compatibility geometry; only a GL scene draw needs this driver program.
        bool needsGraphShader = !ShaderSpecializationEnabled || CustomShader is { Enabled: true } || UsesScreenSpaceOptics;
        var selectedShader = needsGraphShader ? _graphShader : _noGraphShader;
        if (selectedShader == null)
        {
            var shader = new Shader(_gl);
            shader.CompileShader("simple.vert", "simple.frag", excludeShaderGraphs: !needsGraphShader);
            if (needsGraphShader) _graphShader = shader;
            else _noGraphShader = shader;
            selectedShader = shader;
        }
        _shader = selectedShader;

        // Apply any pending shape-key weight changes to the GPU VBO before drawing.
        if (HasShapeKeys)
            RefreshShapeKeyGeometry();

        // Inside a render batch only Mesh.Render selects programs, binds the scene buffer and changes
        // culling, so those states are tracked instead of re-sent for every mesh.
        bool inBatch = _renderBatchGl == _gl;
        bool reuse = inBatch && BatchStateReuse;
        uint program = _shader.ShaderProgram;
        if (!reuse || _batchProgram != program)
        {
            _gl.UseProgram(program);
            _batchProgram = reuse ? program : 0;
        }
        var graph = CustomShader is { Enabled: true } custom ? custom.Program : null;
        bool useGraph = graph is { Error: null };
        SetUniformInt("uShaderGraphEnabled", useGraph ? 1 : 0);
        SetUniformInt("uShaderGraphFlags", useGraph && graph != null ? graph.Flags : 0);
        if (useGraph && graph != null)
            ApplyShaderGraphUniforms(graph, view, proj);
        ApplyShaderGraphSceneColor();
        ApplyWindUniforms(_shader, model);
        ApplyBendUniforms(_shader);

        // Bind the shared scene UBO (initializes link on first use).
        BatchProgramState? programState = reuse ? GetBatchProgramState(program) : null;
        if (SceneUBO is { } sceneUbo)
        {
            if (programState == null)
                sceneUbo.EnsureInitialized(program);
            else if (programState.SceneUboGeneration != _uniformGeneration ||
                     !ReferenceEquals(programState.SceneUbo, sceneUbo))
            {
                sceneUbo.EnsureInitialized(program);
                programState.SceneUbo = sceneUbo;
                programState.SceneUboGeneration = _uniformGeneration;
            }
        }

        // Combine into single MVP matrix exactly as the opengl-tutorial.org tutorial does:
        //   glm::mat4 mvp = Projection * View * Model;
        //   glUniformMatrix4fv(id, 1, GL_FALSE, &mvp[0][0]);
        // mat4*mat4 and mat4*vec4 use column-vector convention.
        mat4 mvp = proj * view * model;
        SetUniformMat4("uMVP",   mvp);
        SetUniformMat4("uViewProj", proj * view);
        SetUniformMat4("uModel", model);
        if (instances != null)
        {
            SetUniformBool("uUseInstancing", true);
        }

        ApplySkinningUniforms(_shader);

        // Also drives the glint texture binding below, so it is evaluated outside the reusable block.
        bool useGlintTexture = !UsesScreenSpaceOptics && GlintMode != MaterialGlintMode.None && GlintTexture != 0 &&
                               TexCoords.Count == Vertices.Count;
        // Every uniform in ApplyMaterialUniforms is a function of the mesh's material state (compared by
        // MaterialStateEquals), the render-call inputs recorded below, or scene-wide statics that do not change
        // inside a batch. A mesh matching the last one drawn with this program therefore re-sends none of them.
        bool reuseMaterial = programState != null && programState.MaterialGeneration == _uniformGeneration &&
                             GlintMode == MaterialGlintMode.None && programState.MaterialLighting == useSceneLighting &&
                             programState.MaterialIncludeFog == IncludeInFog && programState.MaterialUnlit == Unlit &&
                             programState.MaterialMesh is { } appliedMesh && appliedMesh.MaterialStateEquals(this);
        if (!reuseMaterial)
        {
            ApplyMaterialUniforms(useSceneLighting, useGlintTexture);
            if (programState != null)
            {
                programState.MaterialMesh = this;
                programState.MaterialGeneration = _uniformGeneration;
                programState.MaterialLighting = useSceneLighting;
                programState.MaterialIncludeFog = IncludeInFog;
                programState.MaterialUnlit = Unlit;
            }
        }
        // Reset to false after every draw below, so it cannot be part of the reusable block.
        SetUniformBool("uPbrEnabled", PbrEnabled);

        if (useSceneLighting)
            UploadPointLights();
        else
            SetUniformInt("uPointLightCount", 0);

        // ── Animation UV offset ───────────────────────────────────────────────
        float texOffsetV = 0f;
        float texScaleV  = 1f;

        if (!string.IsNullOrEmpty(AnimationKey) &&
            TerrainAtlas.AnimatedTextures.TryGetValue(AnimationKey, out var animInfo))
        {
            int frameIndex = GetAnimatedTextureFrameIndex(animInfo, GetAnimatedTextureTimeSeconds(advance: true));

            // Each frame occupies (frameH / totalH) of the texture in V
            texScaleV  = (float)animInfo.FrameHeight / (animInfo.FrameHeight * animInfo.TotalFrames);
            texOffsetV = frameIndex * texScaleV;
        }

        SetUniformVec2("uTexOffset",  new vec2(0f, texOffsetV));
        SetUniformFloat("uTexScaleV", texScaleV);
        SetUniformVec2("uTexUvOffset", TextureOffset);
        SetUniformVec2("uTexUvRepeat", TextureRepeat);
        SetUniformVec2("uTexUvMirror", new vec2(TextureMirror.x ? 1f : 0f, TextureMirror.y ? 1f : 0f));

        // Texture binding
        bool useTexture = TextureId != 0 && TexCoords.Count == Vertices.Count;
        bool useAlphaMask = AlphaMaskTextureId != 0 && TexCoords.Count == Vertices.Count;
        bool useNormalTexture = NormalEnabled && NormalTexture != 0 && TexCoords.Count == Vertices.Count;
        bool useEmissionTexture = EmissionTexture != 0 && TexCoords.Count == Vertices.Count;
        bool useSurfaceTexture = PbrEnabled && !Unlit && !IsTextAlphaMask && SurfaceTexture != 0 && TexCoords.Count == Vertices.Count;
        SetUniformBool("uUseTexture", useTexture);
        SetUniformBool("uUseAlphaMask", useAlphaMask);
        SetUniformBool("uUseNormalTexture", useNormalTexture);
        SetUniformBool("uUseEmissionTexture", useEmissionTexture);
        SetUniformBool("uUseSurfaceTexture", useSurfaceTexture);
        SetUniformInt("uNormalTexture", 10);
        SetUniformInt("uEmissionTexture", 11);
        SetUniformInt("uSurfaceTexture", 13);
        SetUniformBool("uIsTextAlphaMask", IsTextAlphaMask);
        SetUniformVec4("uTextOutlineColor", TextMaskOutlineColor);
        if (useTexture)
        {
            // Consecutive meshes sharing a texture and filter state keep it bound within a render batch.
            var key = (TextureId, TextureMipmaps, BlurTexture);
            if (!inBatch || _batchTexture0 != key)
            {
                BindSurfaceTexture(TextureId, GLEnum.Texture0);
                _batchTexture0 = inBatch ? key : default;
            }
            SetUniformInt("uTexture", 0);
        }
        if (useNormalTexture)
            BindSurfaceTexture(NormalTexture, GLEnum.Texture10);
        if (useEmissionTexture)
            BindSurfaceTexture(EmissionTexture, GLEnum.Texture11);
        // Unit 13 is left unbound after every draw, so inside a batch it only needs clearing once.
        if (!reuse || !_batchSurfaceUnitClean)
        {
            _gl.ActiveTexture(GLEnum.Texture13);
            _gl.BindTexture(GLEnum.Texture2D, 0);
            _gl.BindSampler(13, 0);
            _batchSurfaceUnitClean = reuse;
        }
        if (useSurfaceTexture)
        {
            BindSurfaceTexture(SurfaceTexture, GLEnum.Texture13);
            _batchSurfaceUnitClean = false;
        }
        if (useGlintTexture)
        {
            BindSurfaceTexture(GlintTexture, GLEnum.Texture14, blur: true);
            SetUniformInt("uGlintTexture", 14);
        }
        _gl.ActiveTexture(GLEnum.Texture0);

        void BindSurfaceTexture(uint texture, GLEnum unit, bool? blur = null)
        {
            _gl.ActiveTexture(unit);
            _gl.BindTexture(GLEnum.Texture2D, texture);
            bool useBlur = blur ?? BlurTexture;
            if (TextureMipmaps)
            {
                // The batch owns this set and clears it before the next pass, so
                // shared textures generate once without retaining stale dynamic content.
                if (preparedMipmaps == null || preparedMipmaps.Add(texture))
                    _gl.GenerateMipmap(GLEnum.Texture2D);
                _gl.TexParameter(
                    GLEnum.Texture2D,
                    GLEnum.TextureMinFilter,
                    (int)(useBlur ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.NearestMipmapNearest));
            }
            else
            {
                _gl.TexParameter(
                    GLEnum.Texture2D,
                    GLEnum.TextureMinFilter,
                    (int)(useBlur ? TextureMinFilter.Linear : TextureMinFilter.Nearest));
            }

            _gl.TexParameter(
                GLEnum.Texture2D,
                GLEnum.TextureMagFilter,
                (int)(useBlur ? TextureMagFilter.Linear : TextureMagFilter.Nearest));
        }
        if (useAlphaMask)
        {
            _gl.ActiveTexture(GLEnum.Texture15);
            _gl.BindTexture(GLEnum.Texture2D, AlphaMaskTextureId);
            SetUniformInt("uAlphaMask", 15);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        if (ShadowsEnabled && !Unlit && ShadowMapTexture != 0)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, ShadowMapTexture);
            SetUniformInt("uShadowMap", 1);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        if (!Unlit)
        {
            for (int i = 0; i < PointShadowCubeTextures.Length; i++)
            {
                uint cubeTex = PointShadowCubeTextures[i];
                if (cubeTex == 0)
                    continue;

                _gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + 2 + i));
                _gl.BindTexture(GLEnum.TextureCubeMap, cubeTex);
                SetUniformInt(PointShadowSamplerNames[i], 2 + i);
            }
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        bool fogVolumeDraw = useGraph && FogVolumeDraw;
        if (reuse)
            ApplyBatchFaceCulling();
        else
            ApplyFaceCulling();

        // Overlay meshes render on top of all geometry: depth test off, depth writes off.
        if (DepthTestDisabled || fogVolumeDraw)
        {
            _gl.Disable(GLEnum.DepthTest);
            _gl.DepthMask(false);
        }
        else if (DepthWriteDisabled)
        {
            _gl.DepthMask(false);
        }

        // Shape keys rewrite buffers through the bound vertex array, so they never reuse the tracked binding.
        uint drawVao = combinedGeometry?.Vao ?? _vao;
        if (!reuse || _batchVao != drawVao || HasShapeKeys)
        {
            _gl.BindVertexArray(drawVao);
            _batchVao = reuse ? drawVao : 0;
        }

        if (combinedGeometry != null)
            combinedGeometry.Draw();
        else if (instances != null)
        {
            DrawInstanced(instances);
            SetUniformBool("uUseInstancing", false);
        }
        else if (Indices != null && _ebo != 0)
            _gl.DrawElements(GLEnum.Triangles, (uint)Indices.Length, GLEnum.UnsignedInt, (void*)0);
        else
            _gl.DrawArrays(GLEnum.Triangles, 0, (uint)Vertices.Count);

        if (!reuse)
            _gl.BindVertexArray(0);

        // Restore depth state after overlay draw.
        if (DepthTestDisabled || fogVolumeDraw)
        {
            _gl.Enable(GLEnum.DepthTest);
            _gl.DepthFunc(GLEnum.Less);
            _gl.DepthMask(true);
        }
        else if (DepthWriteDisabled)
        {
            _gl.DepthMask(true);
        }

        if (!reuse)
            RestoreFaceCulling();

        // Inside a render batch the remaining texture units are unbound once when the batch ends.
        if (useNormalTexture && !inBatch)
        {
            _gl.ActiveTexture(GLEnum.Texture10);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
        if (useEmissionTexture && !inBatch)
        {
            _gl.ActiveTexture(GLEnum.Texture11);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
        if (useGlintTexture && !inBatch)
        {
            _gl.ActiveTexture(GLEnum.Texture14);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
        if (!reuse || !_batchSurfaceUnitClean)
        {
            _gl.ActiveTexture(GLEnum.Texture13);
            _gl.BindTexture(GLEnum.Texture2D, 0);
            _gl.BindSampler(13, 0);
            _batchSurfaceUnitClean = reuse;
        }
        SetUniformBool("uUseSurfaceTexture", false);
        SetUniformBool("uPbrEnabled", false);
        if (useGraph || UsesScreenSpaceOptics)
        {
            if (useGraph)
            {
                _gl.ActiveTexture(GLEnum.Texture0 + ShaderGraphDataUnit);
                _gl.BindTexture(GLEnum.Texture2D, 0);
            }
            _gl.ActiveTexture(GLEnum.Texture0 + ShaderGraphSceneColorUnit);
            _gl.BindTexture(GLEnum.Texture2D, 0);
            if (fogVolumeDraw || ShaderGraphSceneColorTexture != 0 && UsesScreenSpaceReflections && ReflectionDepthTexture != 0)
            {
                _gl.ActiveTexture(GLEnum.Texture0 + FogVolumeRangeUnit);
                _gl.BindTexture(GLEnum.Texture2D, 0);
                _gl.ActiveTexture(GLEnum.Texture0 + FogVolumeSceneDepthUnit);
                _gl.BindTexture(GLEnum.Texture2D, 0);
            }
        }
        if (useAlphaMask && !inBatch)
        {
            _gl.ActiveTexture(GLEnum.Texture15);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
        _gl.ActiveTexture(GLEnum.Texture0);

        if (useTexture && !inBatch)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }

        if (ShadowsEnabled && !Unlit && ShadowMapTexture != 0 && !inBatch)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, 0);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        if (!Unlit && !inBatch)
        {
            for (int i = 0; i < PointShadowCubeTextures.Length; i++)
            {
                if (PointShadowCubeTextures[i] == 0)
                    continue;

                _gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + 2 + i));
                _gl.BindTexture(GLEnum.TextureCubeMap, 0);
            }
            _gl.ActiveTexture(GLEnum.Texture0);
        }
    }

    private void ApplyMaterialUniforms(bool useSceneLighting, bool useGlintTexture)
    {
        SetUniformVec3("uAlbedo", RenderAlbedo);
        SetUniformBool("uTransparentShadows", TransparentShadowsEnabled);
        SetUniformVec4("uBlendColor", BlendColor);
        SetUniformVec4("uMixColor", MixColor);
        var colorAdjustments = ColorAdjustments;
        SetUniformVec3("uMultiplyHsv", colorAdjustments.MultiplyHsv);
        SetUniformVec3("uAddRgb", colorAdjustments.AddRgb);
        SetUniformVec3("uAddHsv", colorAdjustments.AddHsv);
        SetUniformVec3("uSubtractRgb", colorAdjustments.SubtractRgb);
        SetUniformVec3("uSubtractHsv", colorAdjustments.SubtractHsv);
        SetUniformFloat("uAlpha", Alpha);
        SetUniformBool("uPremultiplyBlend", BlendMode is MaterialBlendMode.Multiply or MaterialBlendMode.Screen);
        SetUniformBool("uAlphaClipEnabled", AlphaMode is MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);
        SetUniformBool("uAlphaHashed", AlphaMode == MaterialAlphaMode.Hashed);
        SetUniformFloat("uAlphaClipThreshold", AlphaClipThreshold);
        SetUniformBool("uEmissionEnabled", EmissionEnabled);
        SetUniformBool("uEndPortalSurface", EndPortalSurface);
        SetUniformFloat("uEffectTime", EffectTime);
        SetUniformBool("uDefaultWaterMaterial", UsesDefaultWaterMaterial);
        if (UsesDefaultWaterMaterial)
        {
            SetUniformVec4("uWaterWaves", WaterSurface.Waves(EffectTime));
            SetUniformVec4("uRtxWaterOptics", WaterSurface.RtxOptics);
        }
        SetUniformBool("uUseEnchantmentGlint", useGlintTexture);
        SetUniformFloat("uGlintScale", GlintScale);
        SetUniformFloat("uGlintSpeed", GlintSpeed);
        SetUniformFloat("uGlintStrength", GlintStrength);
        SetUniformVec3("uEmissionColor", EmissionColor);
        SetUniformFloat("uEmissionEnergy", EmissionEnergy);
        SetUniformBool("uEmissionIndirectOnly", EmissionIndirectOnly);
        SetUniformFloat("uMetallic", Math.Clamp(DefaultMaterial.Metallic, 0f, 1f));
        SetUniformFloat("uRoughness", UsesDefaultWaterMaterial ? WaterSurface.Roughness : Math.Clamp(Roughness, 0f, 1f));
        SetUniformFloat("uReflection", Math.Clamp(DefaultMaterial.Reflection, 0f, 1f));
        SetUniformFloat("uTransmission", Math.Clamp(DefaultMaterial.Transmission, 0f, 1f));
        SetUniformFloat("uIor", UsesDefaultWaterMaterial && WaterSurface.MimicRtx
            ? WaterSurfaceSettings.WaterIor : Math.Clamp(DefaultMaterial.Ior, 1f, 4f));
        SetUniformFloat("uSpecular", Math.Clamp(DefaultMaterial.Specular, 0f, 1f));
        SetUniformFloat("uRefractionDepth", Math.Clamp(DefaultMaterial.RefractionDepth, 0f, 16f));
        SetUniformFloat("uNormalStrength", Math.Max(NormalStrength, 0f));
        SetUniformFloat("uOcclusionStrength", Math.Clamp(OcclusionStrength, 0f, 1f));
        SetUniformFloat("uHeightScale", Math.Clamp(HeightScale, -0.1f, 0.1f));
        SetUniformFloat("uSSS", Subsurface);
        SetUniformVec3("uSSSRadius", SubsurfaceRadius);
        SetUniformVec3("uSSSColor", SubsurfaceColor);
        SetUniformFloat("uSSSHighlight", SubsurfaceHighlight);
        SetUniformFloat("uSSSHighlightStrength", SubsurfaceHighlightStrength);
        SetUniformBool("uSSSEnabled", useSceneLighting && SssEnabled);
        SetUniformInt("uSSSBlurSamples", Math.Clamp(SssBlurSamples, 0, 32));
        SetUniformFloat("uSSSStrength", Math.Max(SssStrength, 0f));
        SetUniformFloat("uSSSDesaturation", Math.Clamp(SssDesaturation, 0f, 1f));
        SetUniformFloat("uSSSColorThreshold", Math.Clamp(SssColorThreshold, 0f, 1f));
        SetUniformVec3("uSSSGlobalRadius", new vec3(
            Math.Max(SssRadius.x, 0f),
            Math.Max(SssRadius.y, 0f),
            Math.Max(SssRadius.z, 0f)));
        SetUniformFloat("uSSSHighlightSize", Math.Max(SssHighlightSize, 0f));
        SetUniformFloat("uSSSGlobalHighlightStrength", Math.Max(SssHighlightStrength, 0f));
        SetUniformFloat("uSSSHighlightSharpness", Math.Max(SssHighlightSharpness, 0.01f));
        SetUniformFloat("uSSSHighlightDesaturation", Math.Clamp(SssHighlightDesaturation, 0f, 1f));
        SetUniformFloat("uSSSHighlightColorThreshold", Math.Clamp(SssHighlightColorThreshold, 0f, 1f));
        SetUniformFloat("uSSSAbsorption", Math.Clamp(SssAbsorption, -0.95f, 0.95f));
        SetUniformBool("uUseShadowMap", useSceneLighting && DirectionalShadowEnabled && ShadowsEnabled && !Unlit && ShadowMapTexture != 0);
        bool useFillShadows = useSceneLighting && !Unlit && CustomFillShadowMapBound;
        SetUniformBool("uUseCustomFillShadows", useFillShadows);
        if (useFillShadows)
            SetUniformInt("uCustomFillShadowMap", CustomFillShadowUnit);
        SetUniformFloat("uShadowBlurStrength", ShadowBlurStrength);
        SetUniformInt("uShadowDebugMode", ShadowDebugMode);

        // The rest of the lighting data (uLightDir, uLightColor, uAmbient, fill
        // lights, shadow flags, uLightSpaceMatrix, uShadowDebugMode) comes from
        // the shared SceneData UBO uploaded once per frame by the Viewport.
        SetUniformBool("uIsUnlit", Unlit);
        SetUniformVec3("uCameraPosition", GlobalCameraPosition);
        SetUniformBool("uFogEnabled", useSceneLighting && FogEnabled && IncludeInFog);
        SetUniformVec3("uFogColor", FogColor);
        SetUniformFloat("uFogDistance", FogDistance);
        SetUniformFloat("uFogFadeSize", FogFadeSize);
        SetUniformFloat("uFogHeight", FogHeight);
        SetUniformBool("uHeightFogEnabled", useSceneLighting && HeightFogEnabled);
        SetUniformVec3("uHeightFogColor", HeightFogColor);
        SetUniformFloat("uHeightFogSize", HeightFogSize);
        SetUniformFloat("uHeightFogOffset", HeightFogOffset);
        SetUniformBool("uIndirectWorldEnabled", useSceneLighting && IndirectWorldEnabled && !Unlit);
        SetUniformFloat("uIndirectWorldStrength", Math.Max(IndirectWorldStrength, 0f));
    }


    private void ApplyFaceCulling()
    {
        // Double-sided is a material property and therefore takes precedence:
        // inversion only selects which single side is visible when culling is on.
        // A fog volume needs both faces: the march starts at the near one and ends at the far one.
        if (DoubleSided || FogVolumeDraw)
        {
            _gl.Disable(GLEnum.CullFace);
            return;
        }

        _gl.Enable(GLEnum.CullFace);
        _gl.CullFace(CullFrontFaces ? GLEnum.Front : GLEnum.Back);
    }

    /// <summary>
    /// <see cref="ApplyFaceCulling"/> for render batches: only sends the state when it differs from what the
    /// previous mesh left behind. The batch restores the default culling once when it ends.
    /// </summary>
    private void ApplyBatchFaceCulling()
    {
        int mode = DoubleSided || FogVolumeDraw ? 0 : CullFrontFaces ? 1 : 2;
        if (_batchCull == mode) return;
        if (mode == 0)
        {
            _gl.Disable(GLEnum.CullFace);
        }
        else
        {
            if (_batchCull is -1 or 0) _gl.Enable(GLEnum.CullFace);
            _gl.CullFace(mode == 1 ? GLEnum.Front : GLEnum.Back);
        }
        _batchCull = mode;
    }

    private void RestoreFaceCulling()
    {
        _gl.Enable(GLEnum.CullFace);
        _gl.CullFace(GLEnum.Back);
    }

    internal void AddBendStateHash(ref HashCode hash)
    {
        var bend = GpuBend;
        hash.Add(bend != null);
        if (bend == null) return;
        hash.Add(bend.Angle);
        hash.Add(bend.Pivot);
        hash.Add(bend.ShapePosition);
        hash.Add(bend.InverseShapeTransform);
        hash.Add(bend.SegmentAxis);
        hash.Add(bend.ScaleCorrectionAxis);
        hash.Add(bend.AxisStart);
        hash.Add(bend.BendStart);
        hash.Add(bend.BendEnd);
        hash.Add(bend.BendSize);
        hash.Add(bend.InvertWeight);
        hash.Add(bend.Sharp);
        hash.Add(bend.Plane);
        hash.Add(bend.ExtrudedPlane);
    }

    internal void AddShadowCacheState(ref HashCode hash)
    {
        if (HasShapeKeys)
            RefreshShapeKeyGeometry();
        hash.Add(this);
        hash.Add(WindActive);
        if (WindActive)
        {
            hash.Add(Wind);
            hash.Add(WindKind);
        }
        hash.Add(_vao);
        hash.Add(_shadowGeometryVersion);
        hash.Add(PickOnly);
        hash.Add(DepthTestDisabled);
        hash.Add(DepthWriteDisabled);
        hash.Add(Vertices.Count);
        hash.Add(TexCoords.Count);
        hash.Add(Indices?.Length ?? 0);
        hash.Add(BoundingSphereCenter);
        hash.Add(BoundingSphereRadius);
        hash.Add(DoubleSided);
        hash.Add(Alpha);
        hash.Add(PbrEnabled);
        hash.Add(Transmission);
        hash.Add(RenderAlbedo);
        hash.Add(BlendColor);
        hash.Add(MixColor);
        hash.Add(IsTextAlphaMask);
        hash.Add(TextMaskOutlineColor);
        hash.Add(ColorAdjustments.MultiplyHsv);
        hash.Add(ColorAdjustments.AddRgb);
        hash.Add(ColorAdjustments.AddHsv);
        hash.Add(ColorAdjustments.SubtractRgb);
        hash.Add(ColorAdjustments.SubtractHsv);
        hash.Add(AlphaMode);
        hash.Add(AlphaClipThreshold);
        hash.Add(TextureId);
        hash.Add(AlphaMaskTextureId);
        hash.Add(TextureOffset);
        hash.Add(TextureRepeat);
        hash.Add(TextureMirror);
        hash.Add(AnimationKey);
        if (!string.IsNullOrEmpty(AnimationKey))
            hash.Add(GetAnimatedTextureTimeSeconds(advance: false));
        hash.Add(IsSkinned);
        foreach (var name in BoneNames) hash.Add(name);
        foreach (var inverseBind in BoneInverseBindMatrices) hash.Add(inverseBind);

        AddBendStateHash(ref hash);
    }

    public unsafe void RenderShadow(Shader shader, mat4 lightViewProj, mat4 model)
    {
        if (_vao == 0 || shader == null)
            return;

        _gl.UseProgram(shader.ShaderProgram);
        ApplyWindUniforms(shader, model);
        ApplyBendUniforms(shader);
        SetUniformMat4(shader, "uMVP", lightViewProj * model);

        ApplySkinningUniforms(shader);

        float texOffsetV = 0f;
        float texScaleV  = 1f;
        if (!string.IsNullOrEmpty(AnimationKey) &&
            TerrainAtlas.AnimatedTextures.TryGetValue(AnimationKey, out var animInfo))
        {
            int frameIndex = GetAnimatedTextureFrameIndex(animInfo, GetAnimatedTextureTimeSeconds(advance: false));
            texScaleV  = (float)animInfo.FrameHeight / (animInfo.FrameHeight * animInfo.TotalFrames);
            texOffsetV = frameIndex * texScaleV;
        }

        bool useTexture = TextureId != 0 && TexCoords.Count == Vertices.Count;
        bool useAlphaMask = AlphaMaskTextureId != 0 && TexCoords.Count == Vertices.Count;
        SetShadowMaterialUniforms(shader, useTexture, useAlphaMask);
        SetUniformVec2(shader, "uTexOffset", new vec2(0f, texOffsetV));
        SetUniformFloat(shader, "uTexScaleV", texScaleV);
        SetUniformVec2(shader, "uTexUvOffset", TextureOffset);
        SetUniformVec2(shader, "uTexUvRepeat", TextureRepeat);
        SetUniformVec2(shader, "uTexUvMirror", new vec2(TextureMirror.x ? 1f : 0f, TextureMirror.y ? 1f : 0f));

        if (useTexture)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, TextureId);
            SetUniformInt(shader, "uTexture", 0);
        }
        if (useAlphaMask)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, AlphaMaskTextureId);
            SetUniformInt(shader, "uAlphaMask", 1);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        ApplyFaceCulling();

        _gl.BindVertexArray(_vao);

        if (Indices != null && _ebo != 0)
            _gl.DrawElements(GLEnum.Triangles, (uint)Indices.Length, GLEnum.UnsignedInt, (void*)0);
        else
            _gl.DrawArrays(GLEnum.Triangles, 0, (uint)Vertices.Count);

        _gl.BindVertexArray(0);

        if (useTexture)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
        if (useAlphaMask)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, 0);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        RestoreFaceCulling();
    }

    public unsafe void RenderPointShadow(Shader shader, mat4 lightViewProj, mat4 model, vec3 lightPos, float farPlane)
    {
        if (_vao == 0 || shader == null)
            return;

        _gl.UseProgram(shader.ShaderProgram);
        ApplyWindUniforms(shader, model);
        ApplyBendUniforms(shader);
        SetUniformMat4(shader, "uLightViewProj", lightViewProj);
        SetUniformMat4(shader, "uModel", model);
        SetUniformVec3(shader, "uLightPos", lightPos);
        SetUniformFloat(shader, "uFarPlane", farPlane);

        ApplySkinningUniforms(shader);

        float texOffsetV = 0f;
        float texScaleV = 1f;
        if (!string.IsNullOrEmpty(AnimationKey) &&
            TerrainAtlas.AnimatedTextures.TryGetValue(AnimationKey, out var animInfo))
        {
            int frameIndex = GetAnimatedTextureFrameIndex(animInfo, GetAnimatedTextureTimeSeconds(advance: false));
            texScaleV = (float)animInfo.FrameHeight / (animInfo.FrameHeight * animInfo.TotalFrames);
            texOffsetV = frameIndex * texScaleV;
        }

        bool useTexture = TextureId != 0 && TexCoords.Count == Vertices.Count;
        bool useAlphaMask = AlphaMaskTextureId != 0 && TexCoords.Count == Vertices.Count;
        SetShadowMaterialUniforms(shader, useTexture, useAlphaMask);
        SetUniformVec2(shader, "uTexOffset", new vec2(0f, texOffsetV));
        SetUniformFloat(shader, "uTexScaleV", texScaleV);
        SetUniformVec2(shader, "uTexUvOffset", TextureOffset);
        SetUniformVec2(shader, "uTexUvRepeat", TextureRepeat);
        SetUniformVec2(shader, "uTexUvMirror", new vec2(TextureMirror.x ? 1f : 0f, TextureMirror.y ? 1f : 0f));

        if (useTexture)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, TextureId);
            SetUniformInt(shader, "uTexture", 0);
        }
        if (useAlphaMask)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, AlphaMaskTextureId);
            SetUniformInt(shader, "uAlphaMask", 1);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        ApplyFaceCulling();

        _gl.BindVertexArray(_vao);

        if (Indices != null && _ebo != 0)
            _gl.DrawElements(GLEnum.Triangles, (uint)Indices.Length, GLEnum.UnsignedInt, (void*)0);
        else
            _gl.DrawArrays(GLEnum.Triangles, 0, (uint)Vertices.Count);

        _gl.BindVertexArray(0);

        if (useTexture)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
        if (useAlphaMask)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, 0);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        RestoreFaceCulling();
    }

    private void SetShadowMaterialUniforms(Shader shader, bool useTexture, bool useAlphaMask)
    {
        SetUniformFloat(shader, "uAlpha", Alpha);
        SetUniformBool(shader, "uAlphaClipEnabled", AlphaMode is MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);
        SetUniformBool(shader, "uAlphaHashed", AlphaMode == MaterialAlphaMode.Hashed);
        SetUniformFloat(shader, "uAlphaClipThreshold", AlphaClipThreshold);
        SetUniformBool(shader, "uUseTexture", useTexture);
        SetUniformBool(shader, "uUseAlphaMask", useAlphaMask);
        SetUniformBool(shader, "uTransparentShadows", TransparentShadowsEnabled);
        SetUniformInt(shader, "uShadowChannel", TransparentShadowChannel);
        SetUniformFloat(shader, "uShadowNoiseSeed", GetHashCode() & 65535);
        SetUniformVec3(shader, "uAlbedo", RenderAlbedo);
        SetUniformVec4(shader, "uBlendColor", BlendColor);
        SetUniformVec4(shader, "uMixColor", MixColor);
        SetUniformBool(shader, "uPbrEnabled", PbrEnabled);
        SetUniformFloat(shader, "uTransmission", Transmission);
        SetUniformBool(shader, "uIsTextAlphaMask", IsTextAlphaMask);
        SetUniformVec4(shader, "uTextOutlineColor", TextMaskOutlineColor);
        var adjustments = ColorAdjustments;
        SetUniformVec3(shader, "uMultiplyHsv", adjustments.MultiplyHsv);
        SetUniformVec3(shader, "uAddRgb", adjustments.AddRgb);
        SetUniformVec3(shader, "uAddHsv", adjustments.AddHsv);
        SetUniformVec3(shader, "uSubtractRgb", adjustments.SubtractRgb);
        SetUniformVec3(shader, "uSubtractHsv", adjustments.SubtractHsv);
    }

    // ── Uniform helpers (cached locations via Shader) ─────────────────────────

    private static GL? _renderBatchGl;
    private static GL? _uniformCacheGl;
    private static long _uniformGeneration;
    private static readonly Dictionary<uint, BatchProgramState> BatchUniforms = new();
    private static BatchProgramState? _currentBatchUniforms;

    /// <summary>
    /// Lets render batches skip GL state and material uniforms that the previous mesh already left in place.
    /// Turn off to compare against sending everything for every mesh.
    /// </summary>
    public static bool BatchStateReuse = true;

    // Render state that Mesh.Render owns inside a batch. Reset by BeginRenderBatch, so the first mesh of
    // every batch re-establishes it, and by InvalidateBatchTextureCache for outside code that changes GL state.
    private static uint _batchProgram;
    private static uint _batchVao;
    private static int _batchCull = -1; // -1 unknown, 0 double-sided, 1 cull front faces, 2 cull back faces
    private static bool _batchSurfaceUnitClean;

    private sealed class BatchProgramState(uint program)
    {
        internal readonly uint Program = program;
        internal vec4[] Vectors = [];
        internal int[] Integers = [];
        internal long[] Generations = [];

        // Scene uniform buffer link, once per program and batch.
        internal long SceneUboGeneration;
        internal SceneUniformBuffer? SceneUbo;

        // The mesh whose material uniforms this program currently holds, with the render-call inputs
        // that are not part of the mesh's own state.
        internal long MaterialGeneration;
        internal Mesh? MaterialMesh;
        internal bool MaterialLighting, MaterialIncludeFog, MaterialUnlit;

        internal void EnsureCapacity(int location)
        {
            if (location < Generations.Length) return;
            int capacity = Math.Max(location + 1, Math.Max(64, Generations.Length * 2));
            Array.Resize(ref Vectors, capacity);
            Array.Resize(ref Integers, capacity);
            Array.Resize(ref Generations, capacity);
        }
    }

    /// <summary>
    /// Reuses unchanged mesh uniforms across draws sharing a program. Only Mesh render
    /// calls may write uniforms inside this scope; other passes must run outside it.
    /// </summary>
    public static RenderBatchScope BeginRenderBatch(GL gl)
    {
        ArgumentNullException.ThrowIfNull(gl);
        if (_renderBatchGl != null)
            throw new InvalidOperationException("Mesh render batches cannot be nested.");
        if (_uniformCacheGl != gl)
        {
            BatchUniforms.Clear();
            _uniformCacheGl = gl;
        }
        _uniformGeneration++;
        _currentBatchUniforms = null;
        _batchTexture0 = default;
        ResetBatchRenderState();
        _renderBatchGl = gl;
        return new RenderBatchScope(_uniformGeneration);
    }

    private static void ResetBatchRenderState()
    {
        _batchProgram = 0;
        _batchVao = 0;
        _batchCull = -1;
        _batchSurfaceUnitClean = false;
        // Forces the scene buffer link and material uniforms to be re-sent by the next mesh.
        foreach (var state in BatchUniforms.Values)
        {
            state.SceneUboGeneration = 0;
            state.SceneUbo = null;
            state.MaterialGeneration = 0;
            state.MaterialMesh = null;
        }
    }

    private static (uint, bool, bool) _batchTexture0;

    /// <summary>Forgets cached texture bindings after code outside Mesh.Render rebinds texture units mid-batch.</summary>
    public static void InvalidateBatchTextureCache()
    {
        _batchTexture0 = default;
        if (_renderBatchGl != null) ResetBatchRenderState();
    }

    private static unsafe void UnbindBatchTextures(GL gl)
    {
        foreach (int unit in new[] { 0, 1, 10, 11, 14, 15 })
        {
            gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + unit));
            gl.BindTexture(GLEnum.Texture2D, 0);
        }
        for (int i = 0; i < PointShadowCubeTextures.Length; i++)
        {
            gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + 2 + i));
            gl.BindTexture(GLEnum.TextureCubeMap, 0);
        }
        gl.ActiveTexture(GLEnum.Texture0);
        _batchTexture0 = default;
    }

    public readonly struct RenderBatchScope : IDisposable
    {
        private readonly long _generation;
        internal RenderBatchScope(long generation) => _generation = generation;
        public void Dispose()
        {
            if (_generation != _uniformGeneration || _renderBatchGl == null) return;
            var gl = _renderBatchGl;
            _renderBatchGl = null;
            UnbindBatchTextures(gl);
            // Render skips these per-mesh resets inside a batch; do them once here.
            gl.BindVertexArray(0);
            gl.Enable(GLEnum.CullFace);
            gl.CullFace(GLEnum.Back);
            ResetBatchRenderState();
        }
    }

    private static BatchProgramState GetBatchProgramState(uint program)
    {
        var state = _currentBatchUniforms;
        if (state != null && state.Program == program) return state;
        if (!BatchUniforms.TryGetValue(program, out state))
            BatchUniforms[program] = state = new BatchProgramState(program);
        _currentBatchUniforms = state;
        return state;
    }

    private static BatchProgramState GetBatchUniforms(uint program, int location)
    {
        var state = GetBatchProgramState(program);
        state.EnsureCapacity(location);
        return state;
    }

    private bool ShouldUploadUniform(Shader shader, int location, vec4 value)
    {
        if (_renderBatchGl != _gl) return true;
        var state = GetBatchUniforms(shader.ShaderProgram, location);
        if (state.Generations[location] == _uniformGeneration && state.Vectors[location] == value)
            return false;
        state.Generations[location] = _uniformGeneration;
        state.Vectors[location] = value;
        return true;
    }

    private bool ShouldUploadUniform(Shader shader, int location, int value)
    {
        if (_renderBatchGl != _gl) return true;
        var state = GetBatchUniforms(shader.ShaderProgram, location);
        if (state.Generations[location] == _uniformGeneration && state.Integers[location] == value)
            return false;
        state.Generations[location] = _uniformGeneration;
        state.Integers[location] = value;
        return true;
    }

    private void SetUniformMat4(string name, mat4 m) => SetUniformMat4(_shader, name, m);

    private unsafe void SetUniformMat4(Shader shader, string name, mat4 m)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc < 0) return;

        // mat4 is sequential: four columns of four floats, matching GL.
        _gl.UniformMatrix4(loc, 1, false, (float*)&m);
    }

    private void SetUniformVec2(string name, vec2 v)
    {
        int loc = _shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(_shader, loc, new vec4(v.x, v.y, 0f, 0f)))
            _gl.Uniform2(loc, v.x, v.y);
    }

    private void SetUniformVec2(Shader shader, string name, vec2 v)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(shader, loc, new vec4(v.x, v.y, 0f, 0f)))
            _gl.Uniform2(loc, v.x, v.y);
    }

    private void SetUniformVec3(string name, vec3 v)
    {
        int loc = _shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(_shader, loc, new vec4(v, 0f)))
            _gl.Uniform3(loc, v.x, v.y, v.z);
    }

    private void SetUniformVec4(string name, vec4 v)
    {
        int loc = _shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(_shader, loc, v))
            _gl.Uniform4(loc, v.x, v.y, v.z, v.w);
    }

    private void SetUniformVec4(Shader shader, string name, vec4 v)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(shader, loc, v))
            _gl.Uniform4(loc, v.x, v.y, v.z, v.w);
    }

    private void SetUniformVec3(Shader shader, string name, vec3 v)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(shader, loc, new vec4(v, 0f)))
            _gl.Uniform3(loc, v.x, v.y, v.z);
    }

    private void SetUniformBool(string name, bool value)
    {
        int loc = _shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(_shader, loc, value ? 1 : 0))
            _gl.Uniform1(loc, value ? 1 : 0);
    }

    private void SetUniformBool(Shader shader, string name, bool value)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(shader, loc, value ? 1 : 0))
            _gl.Uniform1(loc, value ? 1 : 0);
    }

    private void SetUniformInt(string name, int value)
    {
        int loc = _shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(_shader, loc, value)) _gl.Uniform1(loc, value);
    }

    private void SetUniformInt(Shader shader, string name, int value)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(shader, loc, value)) _gl.Uniform1(loc, value);
    }

    private void SetUniformFloat(string name, float value)
    {
        int loc = _shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(_shader, loc, new vec4(value, 0f, 0f, 0f)))
            _gl.Uniform1(loc, value);
    }

    private void SetUniformFloat(Shader shader, string name, float value)
    {
        int loc = shader.GetUniformLocation(name);
        if (loc >= 0 && ShouldUploadUniform(shader, loc, new vec4(value, 0f, 0f, 0f)))
            _gl.Uniform1(loc, value);
    }

    // ── Pick pass ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Uploads the skinning uniforms (<c>uIsSkinned</c> and <c>uBoneMatrices</c>)
    /// to the supplied shader.  Callers such as the pick and silhouette passes
    /// use this after computing the current bone palette so skinned meshes are
    /// drawn in their deformed pose.
    /// </summary>
    public unsafe void ApplySkinningUniforms(Shader shader)
    {
        if (shader == null) return;

        SetUniformBool(shader, "uIsSkinned", IsSkinned);
        if (!IsSkinned || BoneMatrices == null) return;

        const int maxBones = 64;
        int count = Math.Min(BoneMatrices.Count, maxBones);
        if (count == 0) return;
        int loc = shader.GetUniformLocation("uBoneMatrices[0]");
        if (loc < 0) return;
        fixed (mat4* matrices = CollectionsMarshal.AsSpan(BoneMatrices))
            _gl.UniformMatrix4(loc, (uint)count, false, (float*)matrices);
    }

    private unsafe void UploadPointLights()
    {
        // Must match MAX_POINT_LIGHTS in simple.frag. Upload arrays rather than
        // rebuilding indexed names and issuing driver calls for every light.
        const int maxLights = 32;
        int count = Math.Min(PointLights.Count, maxLights);
        FrameProfiler.Shared.Count(ProfileCounter.PointLightsUploaded, count);
        SetUniformInt("uPointLightCount", count);
        if (count == 0) return;

        float* positions = stackalloc float[count * 3];
        float* colors = stackalloc float[count * 3];
        float* directions = stackalloc float[count * 3];
        float* ranges = stackalloc float[count];
        float* energies = stackalloc float[count];
        float* indirectEnergies = stackalloc float[count];
        float* speculars = stackalloc float[count];
        int* realisticFalloffs = stackalloc int[count];
        float* spotOuter = stackalloc float[count];
        float* spotInner = stackalloc float[count];
        int* shadowIndices = stackalloc int[maxLights];
        new Span<int>(shadowIndices, maxLights).Fill(-1);
        for (int i = 0; i < count; i++)
        {
            var light = PointLights[i];
            positions[i * 3] = light.pos.x;
            positions[i * 3 + 1] = light.pos.y;
            positions[i * 3 + 2] = light.pos.z;
            colors[i * 3] = light.color.x;
            colors[i * 3 + 1] = light.color.y;
            colors[i * 3 + 2] = light.color.z;
            directions[i * 3] = light.direction.x;
            directions[i * 3 + 1] = light.direction.y;
            directions[i * 3 + 2] = light.direction.z;
            ranges[i] = light.range;
            energies[i] = light.energy;
            indirectEnergies[i] = light.indirectEnergy;
            speculars[i] = Math.Clamp(light.specular, 0f, 1f);
            realisticFalloffs[i] = light.realisticFalloff ? 1 : 0;
            spotOuter[i] = light.spotCosOuterAngle;
            spotInner[i] = light.spotCosInnerAngle;
            shadowIndices[i] = light.shadowIndex;
        }

        int loc = _shader.GetUniformLocation("uPointLightPos[0]");
        if (loc >= 0) _gl.Uniform3(loc, (uint)count, positions);
        loc = _shader.GetUniformLocation("uPointLightColor[0]");
        if (loc >= 0) _gl.Uniform3(loc, (uint)count, colors);
        loc = _shader.GetUniformLocation("uPointLightDir[0]");
        if (loc >= 0) _gl.Uniform3(loc, (uint)count, directions);
        loc = _shader.GetUniformLocation("uPointLightRange[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, ranges);
        loc = _shader.GetUniformLocation("uPointLightEnergy[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, energies);
        loc = _shader.GetUniformLocation("uPointLightIndirectEnergy[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, indirectEnergies);
        loc = _shader.GetUniformLocation("uPointLightSpecular[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, speculars);
        loc = _shader.GetUniformLocation("uPointLightRealisticFalloff[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, realisticFalloffs);
        loc = _shader.GetUniformLocation("uPointLightSpotCosOuter[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, spotOuter);
        loc = _shader.GetUniformLocation("uPointLightSpotCosInner[0]");
        if (loc >= 0) _gl.Uniform1(loc, (uint)count, spotInner);
        loc = _shader.GetUniformLocation("uPointLightShadowIndices[0]");
        if (loc >= 0) _gl.Uniform4(loc, maxLights / 4, shadowIndices);
    }

    public void ApplyWindUniforms(Shader shader, mat4 model)
    {
        SetUniformBool(shader, "uWindEnabled", WindActive);
        if (!WindActive) return;
        SetUniformInt(shader, "uWindKind", WindKind);
        SetUniformVec4(shader, "uWindParameters", Wind.Parameters);
        SetUniformVec2(shader, "uWindDirection", Wind.Heading);
        SetUniformMat4(shader, "uWindModel", model);
        SetUniformMat4(shader, "uWindInverseModel", model.Inverse);
    }

    public void ApplyBendUniforms(Shader shader)
    {
        GpuBendState? bend = HasClothGeometry ? null : GpuBend;
        SetUniformBool(shader, "uBendEnabled", bend != null);
        SetUniformBool(shader, "uBendHasSourceSegments",
            BendSourceSegmentPositions.Count > 0 && BendSourceSegmentPositions.Count == Vertices.Count);
        if (bend == null) return;

        SetUniformVec3(shader, "uBendAngle", bend.Angle);
        SetUniformVec3(shader, "uBendPivot", bend.Pivot);
        SetUniformVec3(shader, "uBendShapePosition", bend.ShapePosition);
        SetUniformMat4(shader, "uBendInverseShape", bend.InverseShapeTransform);
        SetUniformInt(shader, "uBendSegmentAxis", bend.SegmentAxis);
        SetUniformInt(shader, "uBendScaleAxis", bend.ScaleCorrectionAxis);
        SetUniformFloat(shader, "uBendAxisStart", bend.AxisStart);
        SetUniformFloat(shader, "uBendStart", bend.BendStart);
        SetUniformFloat(shader, "uBendEnd", bend.BendEnd);
        SetUniformFloat(shader, "uBendSize", bend.BendSize);
        SetUniformBool(shader, "uBendInvert", bend.InvertWeight);
        SetUniformBool(shader, "uBendSharp", bend.Sharp);
        SetUniformBool(shader, "uBendPlane", bend.Plane);
        SetUniformBool(shader, "uBendExtrudedPlane", bend.ExtrudedPlane);
    }

    /// <summary>
    /// Draws the mesh geometry using whatever shader program is currently bound.
    /// Used by the colour-pick pass in <c>Viewport</c>, which sets up the flat
    /// pick shader and per-object uniforms (MVP, pick colour) before calling this.
    /// Only the position attribute (location 0) is needed; the pick shader ignores
    /// normals and UVs.
    /// </summary>
    public unsafe void RenderPickPass(GL gl)
    {
        if (_vao == 0) return;

        gl.BindVertexArray(_vao);

        if (Indices != null && _ebo != 0)
            gl.DrawElements(GLEnum.Triangles, (uint)Indices.Length, GLEnum.UnsignedInt, (void*)0);
        else
            gl.DrawArrays(GLEnum.Triangles, 0, (uint)Vertices.Count);

        gl.BindVertexArray(0);
    }

    /// <summary>
    /// Draws the mesh for the pick and silhouette passes using the supplied
    /// shader.  This mirrors the main material path just enough to discard fully
    /// transparent texels before writing the helper-pass output.
    /// </summary>
    public unsafe void RenderPickPass(Shader shader, mat4? model = null)
    {
        if (_vao == 0 || shader == null) return;

        ApplyWindUniforms(shader, model ?? mat4.Identity);
        ApplyBendUniforms(shader);

        float texOffsetV = 0f;
        float texScaleV = 1f;
        if (!string.IsNullOrEmpty(AnimationKey) &&
            TerrainAtlas.AnimatedTextures.TryGetValue(AnimationKey, out var animInfo))
        {
            int frameIndex = GetAnimatedTextureFrameIndex(animInfo, GetAnimatedTextureTimeSeconds(advance: false));
            texScaleV = (float)animInfo.FrameHeight / (animInfo.FrameHeight * animInfo.TotalFrames);
            texOffsetV = frameIndex * texScaleV;
        }

        bool useTexture = TextureId != 0 && TexCoords.Count == Vertices.Count;
        // Pick-only helper meshes (for example light/camera selection proxies)
        // are often fully transparent in the normal render path.
        // Force them opaque in helper passes so they remain selectable.
        bool forceOpaque = PickOnly;
        SetUniformFloat(shader, "uAlpha", Alpha);
        SetUniformVec4(shader, "uBlendColor", BlendColor);
        SetUniformBool(shader, "uAlphaClipEnabled", AlphaMode is MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);
        SetUniformBool(shader, "uAlphaHashed", AlphaMode == MaterialAlphaMode.Hashed);
        SetUniformFloat(shader, "uAlphaClipThreshold", AlphaClipThreshold);
        SetUniformBool(shader, "uUseTexture", useTexture);
        bool useAlphaMask = AlphaMaskTextureId != 0 && AlphaMaskTextureId != TextureId &&
                            TexCoords.Count == Vertices.Count;
        SetUniformBool(shader, "uUseAlphaMask", useAlphaMask);
        SetUniformBool(shader, "uForceOpaque", forceOpaque);
        SetUniformVec2(shader, "uTexOffset", new vec2(0f, texOffsetV));
        SetUniformFloat(shader, "uTexScaleV", texScaleV);
        SetUniformVec2(shader, "uTexUvOffset", TextureOffset);
        SetUniformVec2(shader, "uTexUvRepeat", TextureRepeat);
        SetUniformVec2(shader, "uTexUvMirror", new vec2(TextureMirror.x ? 1f : 0f, TextureMirror.y ? 1f : 0f));

        if (useTexture)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, TextureId);
            SetUniformInt(shader, "uTexture", 0);
        }
        if (useAlphaMask)
        {
            _gl.ActiveTexture(GLEnum.Texture1);
            _gl.BindTexture(GLEnum.Texture2D, AlphaMaskTextureId);
            SetUniformInt(shader, "uAlphaMask", 1);
            _gl.ActiveTexture(GLEnum.Texture0);
        }

        _gl.BindVertexArray(_vao);

        if (Indices != null && _ebo != 0)
            _gl.DrawElements(GLEnum.Triangles, (uint)Indices.Length, GLEnum.UnsignedInt, (void*)0);
        else
            _gl.DrawArrays(GLEnum.Triangles, 0, (uint)Vertices.Count);

        _gl.BindVertexArray(0);

        if (useTexture)
        {
            _gl.ActiveTexture(GLEnum.Texture0);
            _gl.BindTexture(GLEnum.Texture2D, 0);
        }
    }

    // ── IDisposable ───────────────────────────────────────────────────────────

    public void Dispose()
    {
        _combinedGeometry?.Dispose();
        _combinedGeometry = null;
        if (_vao != 0) _gl.DeleteVertexArrays(1, in _vao);
        if (_vbo != 0) _gl.DeleteBuffers(1, in _vbo);
        if (_ebo != 0) _gl.DeleteBuffers(1, in _ebo);
        if (_skinVbo != 0) _gl.DeleteBuffers(1, in _skinVbo);
        if (_graphTexture != 0) _gl.DeleteTexture(_graphTexture);
        _graphTexture = 0;
        _graphTextureProgram = null;
        _shader?.Dispose();
        _vao = _vbo = _ebo = _skinVbo = 0;
    }
}
