using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;
using StbImageSharp;

namespace MineImatorSimplyRemade.core.mdl.meshes;

/// <summary>
/// A <see cref="Mesh"/> that renders a fully-resolved Minecraft block model
/// (<see cref="ResolvedBlockModel"/>) as a set of textured cuboid elements.
///
/// Because Minecraft block models can reference different textures per face,
/// this mesh is split into one sub-mesh per unique texture used.  Each sub-mesh
/// is stored as an independent <see cref="Mesh"/> instance in <see cref="SubMeshes"/>;
/// the owner <see cref="SceneObject"/> should add each one to its Visuals list.
///
/// Usage:
/// <code>
/// var meshes = MinecraftModelMesh.Build(gl, resolvedModel);
/// foreach (var m in meshes) sceneObject.AddMesh(m);
/// </code>
/// </summary>
public static class MinecraftModelMesh
{
    // Preserve Minecraft's model origin, scaling 0..16 to 0..1 block units.
    private const float Scale = 1f / 16f;
    private const float TileBoundaryEpsilon = 0.0001f;

    // ── Default block tints ───────────────────────────────────────────────────
    //
    // Legacy project colors. Biome-enabled meshes retain a category and resolve
    // the selected palette at render time instead of baking colors into geometry.
    private static readonly Dictionary<string, vec3> DefaultBlockTints =
        new(StringComparer.OrdinalIgnoreCase)
        {
            { "water", new vec3(63f / 255f, 118f / 255f, 228f / 255f) },
        };

    private static readonly HashSet<string> NoBiomeTintBlocks =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "cherry_leaves",
            "pale_oak_leaves",
        };

    private static readonly Lazy<vec3> DefaultGrassTint = new(() =>
        LoadDefaultColormapTint("grass.png", new vec3(145f / 255f, 189f / 255f, 89f / 255f)));

    private static readonly Lazy<vec3> DefaultFoliageTint = new(() =>
        LoadDefaultColormapTint("foliage.png", new vec3(72f / 255f, 181f / 255f, 24f / 255f)));

    private static readonly Dictionary<string, bool> GrayscaleTextureCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly (string Name, BiomeTintKind Kind)[] LeafTints =
    [
        ("dark_oak", BiomeTintKind.DarkOak), ("mangrove", BiomeTintKind.Mangrove),
        ("spruce", BiomeTintKind.Spruce), ("birch", BiomeTintKind.Birch),
        ("jungle", BiomeTintKind.Jungle), ("acacia", BiomeTintKind.Acacia), ("oak", BiomeTintKind.Oak)
    ];

    /// <summary>
    /// Marks block-wide water tinting independently of model tint indices.
    /// </summary>
    private static void ApplyDefaultBlockTint(List<Mesh> meshes, string blockName)
    {
        if (string.IsNullOrEmpty(blockName)) return;
        if (!DefaultBlockTints.ContainsKey(blockName)) return;

        foreach (var mesh in meshes)
        {
            mesh.BiomeTint = BiomeTintKind.Water;
        }
    }

    /// <summary>
    /// Public lookup into <see cref="DefaultBlockTints"/> for callers that build
    /// their own meshes for a block outside <see cref="Build"/> (e.g. the schematic
    /// importer's per-voxel liquid mesher in <c>SpawnMenu</c>, which merges geometry
    /// directly into shared accumulators instead of going through this class).
    /// </summary>
    public static bool TryGetDefaultBlockTint(string blockName, out vec3 tint) =>
        DefaultBlockTints.TryGetValue(blockName, out tint);

    internal static vec3 GetFaceTint(string blockName, BlockModelFace face, string baseTextureKey, string resolvedTextureKey) =>
        TryGetFaceBiomeTint(blockName, face, baseTextureKey, resolvedTextureKey, out _, out var tint)
            ? tint : new vec3(1f);

    private static vec3 LoadDefaultColormapTint(string colormapFileName, vec3 fallback)
    {
        // Vanilla-style fallback uses the default climate sample (temp=0.8, downfall=0.4)
        // when colormap data is unavailable.
        try
        {
            string versionRoot = MinecraftDataLoader.GetVersionRoot();
            string colormapPath = Path.Combine(versionRoot, "textures", "colormap", colormapFileName);
            if (!File.Exists(colormapPath))
                return fallback;

            using var stream = File.OpenRead(colormapPath);
            ImageResult img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (img.Width <= 0 || img.Height <= 0 || img.Data.Length < 4)
                return fallback;

            const float temperature = 0.8f;
            const float downfall = 0.4f;

            int x = (int)MathF.Round((1f - Math.Clamp(temperature, 0f, 1f)) * (img.Width - 1));
            int y = (int)MathF.Round((1f - Math.Clamp(downfall * temperature, 0f, 1f)) * (img.Height - 1));

            x = Math.Clamp(x, 0, img.Width - 1);
            y = Math.Clamp(y, 0, img.Height - 1);

            int i = (y * img.Width + x) * 4;
            byte[] p = img.Data;
            return new vec3(p[i] / 255f, p[i + 1] / 255f, p[i + 2] / 255f);
        }
        catch
        {
            return fallback;
        }
    }

    internal static vec3 LoadColormapTint(string fileName, float temperature, float downfall)
    {
        string path = Path.Combine(MinecraftDataLoader.GetVersionRoot(), "textures", "colormap", fileName);
        using var stream = File.OpenRead(path);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        float t = Math.Clamp(temperature, 0f, 1f);
        float humidity = Math.Clamp(downfall, 0f, 1f) * t;
        int x = (int)((1f - t) * (image.Width - 1));
        int y = (int)((1f - humidity) * (image.Height - 1));
        int i = (y * image.Width + x) * 4;
        return new vec3(image.Data[i], image.Data[i + 1], image.Data[i + 2]) / 255f;
    }

    internal static vec3 GetLegacyTint(BiomeTintKind kind)
    {
        return kind switch
        {
            BiomeTintKind.Grass => DefaultGrassTint.Value,
            BiomeTintKind.Water => DefaultBlockTints["water"],
            BiomeTintKind.None => new vec3(1f),
            _ => DefaultFoliageTint.Value,
        };
    }

    private static bool TryGetFaceBiomeTint(string blockName, BlockModelFace face, string baseTextureKey, string resolvedTextureKey,
                                            out BiomeTintKind tintKind, out vec3 tint)
    {
        tintKind = BiomeTintKind.None;
        tint = new vec3(1f, 1f, 1f);

        if (face.TintIndex < 0)
            return false;

        if (!string.IsNullOrWhiteSpace(blockName) && NoBiomeTintBlocks.Contains(blockName))
            return false;

        // If a face declares tintindex, trust the model metadata and tint it.
        // Name inference decides grass vs foliage when possible; tintindex then
        // provides a deterministic fallback for unknown naming patterns.
        tintKind = InferBiomeTintKind(blockName, baseTextureKey, resolvedTextureKey, face.TintIndex);
        if (tintKind == BiomeTintKind.None)
            return false;

        tint = BiomeEnvironment.GetTint(tintKind);
        return true;
    }

    private static bool IsTextureGrayscale(string primaryKey, string secondaryKey)
    {
        if (!string.IsNullOrWhiteSpace(primaryKey) && GrayscaleTextureCache.TryGetValue(primaryKey, out bool cached))
            return cached;
        if (!string.IsNullOrWhiteSpace(secondaryKey) && GrayscaleTextureCache.TryGetValue(secondaryKey, out cached))
            return cached;

        byte[]? pixels = null;
        string cacheKey = !string.IsNullOrWhiteSpace(primaryKey) ? primaryKey : secondaryKey;

        if (!string.IsNullOrWhiteSpace(primaryKey) && TerrainAtlas.TilePixels.TryGetValue(primaryKey, out byte[]? primaryPixels))
            pixels = primaryPixels;
        else if (!string.IsNullOrWhiteSpace(secondaryKey) && TerrainAtlas.TilePixels.TryGetValue(secondaryKey, out byte[]? secondaryPixels))
            pixels = secondaryPixels;

        if (pixels == null)
        {
            if (!string.IsNullOrWhiteSpace(cacheKey))
                GrayscaleTextureCache[cacheKey] = false;
            return false;
        }

        bool sawVisible = false;
        bool grayscale = true;
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            byte a = pixels[i + 3];
            if (a <= 8) continue;

            sawVisible = true;
            int r = pixels[i];
            int g = pixels[i + 1];
            int b = pixels[i + 2];
            if (Math.Abs(r - g) > 6 || Math.Abs(g - b) > 6 || Math.Abs(r - b) > 6)
            {
                grayscale = false;
                break;
            }
        }

        bool result = sawVisible && grayscale;
        if (!string.IsNullOrWhiteSpace(cacheKey))
            GrayscaleTextureCache[cacheKey] = result;

        return result;
    }

    private static BiomeTintKind InferBiomeTintKind(string blockName, string baseTextureKey, string resolvedTextureKey, int tintIndex = -1)
    {
        string[] parts =
        {
            blockName ?? string.Empty,
            baseTextureKey ?? string.Empty,
            resolvedTextureKey ?? string.Empty
        };

        foreach (string part in parts)
        {
            if (string.IsNullOrWhiteSpace(part)) continue;

            if (part.Contains("pale_oak_leaves", StringComparison.OrdinalIgnoreCase))
                return BiomeTintKind.None;

            if (part.Contains("grass", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("fern", StringComparison.OrdinalIgnoreCase))
                return BiomeTintKind.Grass;

            foreach (var (name, kind) in LeafTints)
                if (part.Contains(name, StringComparison.OrdinalIgnoreCase) &&
                    (part.Contains("leaves", StringComparison.OrdinalIgnoreCase) || part.Contains("leaf", StringComparison.OrdinalIgnoreCase)))
                    return kind;

            if (part.Contains("leaves", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("leaf", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("vine", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("foliage", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("ivy", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("hedge", StringComparison.OrdinalIgnoreCase) ||
                part.Contains("canopy", StringComparison.OrdinalIgnoreCase))
                return BiomeTintKind.Foliage;
        }

        return InferBiomeTintKindFromTintIndex(tintIndex);
    }

    private static BiomeTintKind InferBiomeTintKindFromTintIndex(int tintIndex)
    {
        return tintIndex switch
        {
            1 => BiomeTintKind.Grass,
            2 => BiomeTintKind.Foliage,
            < 0 => BiomeTintKind.None,
            _ => BiomeTintKind.Foliage,
        };
    }

    /// <summary>
    /// Infers and returns a biome tint for a standalone texture key (for example
    /// floor/ground plane tiles) when that texture is grayscale and its name
    /// matches known grass/foliage patterns.
    /// </summary>
    public static bool TryGetBiomeTintForTextureKey(string textureKey, out vec3 tint)
    {
        tint = new vec3(1f, 1f, 1f);
        if (string.IsNullOrWhiteSpace(textureKey))
            return false;

        if (IsWaterTextureKey(textureKey))
        {
            tint = BiomeEnvironment.GetTint(BiomeTintKind.Water);
            return true;
        }

        if (textureKey.Contains("pale_oak_leaves", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!IsTextureGrayscale(textureKey, textureKey))
            return false;

        BiomeTintKind kind = InferBiomeTintKind(textureKey, textureKey, textureKey);
        if (kind == BiomeTintKind.None)
            return false;

        tint = BiomeEnvironment.GetTint(kind);
        return true;
    }

    internal static BiomeTintKind GetFaceTintKind(string blockName, BlockModelFace face, string baseTextureKey, string resolvedTextureKey) =>
        TryGetFaceBiomeTint(blockName, face, baseTextureKey, resolvedTextureKey, out var kind, out _) ? kind : BiomeTintKind.None;

    private static bool IsWaterTextureKey(string textureKey) =>
        Path.GetFileName(textureKey[(textureKey.LastIndexOf(':') + 1)..]) is "water_still" or "water_flow";

    public static BiomeTintKind GetTextureTintKind(string textureKey) =>
        IsWaterTextureKey(textureKey) ? BiomeTintKind.Water :
        TryGetBiomeTintForTextureKey(textureKey, out _) ? InferBiomeTintKind(textureKey, textureKey, textureKey) : BiomeTintKind.None;

    /// <summary>
    /// Builds one or more <see cref="Mesh"/> objects from a fully-resolved
    /// Minecraft block model. Returns an empty list when the model has no
    /// renderable geometry.
    /// </summary>
    /// <param name="gl">Active OpenGL context.</param>
    /// <param name="model">The resolved model (from <see cref="BlockRegistry.ResolveModel"/>).</param>
    /// <param name="variantRotX">Blockstate-level X rotation (degrees, 0/90/180/270).</param>
    /// <param name="variantRotY">Blockstate-level Y rotation (degrees, 0/90/180/270).</param>
    /// <param name="tileX">Number of times to repeat the block along +X (≥1).</param>
    /// <param name="tileY">Number of times to repeat the block along +Y (≥1).</param>
    /// <param name="tileZ">Number of times to repeat the block along +Z (≥1).</param>
    public static List<Mesh> Build(GL gl, ResolvedBlockModel model,
                                   int variantRotX = 0, int variantRotY = 0,
                                   string resourcePackId = "",
                                   string blockName = "",
                                   int tileX = 1, int tileY = 1, int tileZ = 1,
                                   Func<string, uint>? textureLoader = null) =>
        Build(gl, model, variantRotX, variantRotY, resourcePackId, blockName, tileX, tileY, tileZ, textureLoader, null);

    internal readonly record struct ModelFace((vec3, vec3, vec3, vec3) Quad, vec3 Normal, vec2[] Uv,
        string TextureKey, string ResolvedTextureKey, uint Texture, BiomeTintKind BiomeTint, bool IsTranslucent);

    internal static List<Mesh> Build(GL gl, ResolvedBlockModel model, int variantRotX, int variantRotY,
        string resourcePackId, string blockName, int tileX, int tileY, int tileZ, Func<string, uint>? textureLoader,
        Func<ModelFace, bool>? terrainFace)
    {
        tileX = ClampTileCount(tileX);
        tileY = ClampTileCount(tileY);
        tileZ = ClampTileCount(tileZ);

        if (IsEndPortalBlock(blockName))
            return [BuildEndPortal(gl, blockName, tileX, tileY, tileZ, variantRotX, variantRotY)];

        if (model.Elements.Count == 0)
        {
            // Model has no geometry elements (e.g. only references a builtin parent).
            // Try to produce a textured cube from whatever textures the model exposes.
            var fallbackMeshes = new List<Mesh>
            {
                BuildTiledFallbackCube(gl, model, blockNameHint: blockName,
                    resourcePackId: resourcePackId,
                    tileX: tileX, tileY: tileY, tileZ: tileZ)
            };
            ApplyDefaultBlockTint(fallbackMeshes, blockName);
            return fallbackMeshes;
        }

        // Group faces by texture key so each texture gets one draw call
        // key → (vertices, normals, texCoords)
        var groups = new Dictionary<string, (List<vec3> verts, List<vec3> norms, List<vec2> uvs, uint texId, string textureKey, BiomeTintKind tintKind, vec3 tint)>();

        // Blockstate variant rotation matrix (applied on top of element geometry)
        mat4 variantTransform = BuildVariantTransform(variantRotX, variantRotY);
        bool capturedTerrainFace = false;

        // Generate geometry per tile, culling internal faces between adjacent tiles.
        for (int tz = 0; tz < tileZ; tz++)
        for (int ty = 0; ty < tileY; ty++)
        for (int tx = 0; tx < tileX; tx++)
        {
            vec3 tileOffset = new vec3(tx, ty, tz);
            foreach (var element in model.Elements)
            {
                AppendElement(element, model, groups, variantTransform, resourcePackId,
                              blockName, tileOffset, tx, ty, tz, tileX, tileY, tileZ, textureLoader, terrainFace,
                              ref capturedTerrainFace);
            }
        }

        var result = new List<Mesh>();
        foreach (var kvp in groups)
        {
            var (verts, norms, uvs, texId, texKey, tintKind, tint) = kvp.Value;
            if (verts.Count == 0) continue;

            var mesh = new Mesh(gl);
            mesh.Vertices.AddRange(verts);
            mesh.Normals.AddRange(norms);
            mesh.TexCoords.AddRange(uvs);
            mesh.TextureId   = texId;
            mesh.MinecraftTextureKey = textureLoader == null ? CtmAtlas.GetTextureKey(texId) ?? texKey : "";
            mesh.TerrainWindKind = WindSettings.ClassifyBlock(blockName, texKey);
            mesh.DoubleSided = false;
            if (tintKind != BiomeTintKind.None)
            {
                mesh.BiomeTint = tintKind;
            }

            mesh.AnimationKey = TerrainAtlas.GetAnimationKey(texId);

            // Route alpha-blend textures and models that explicitly request it
            // through the depth-tested, depth-write-off blend pass.
            mesh.IsTranslucent = model.ForceTranslucent || TerrainAtlas.IsTextureTranslucent(texKey) ||
                textureLoader == null && CtmAtlas.IsTranslucent(texId);

            mesh.Upload();
            result.Add(mesh);
        }

        if (result.Count == 0 && !capturedTerrainFace)
        {
            var fallbackMeshes = new List<Mesh>
            {
                BuildTiledFallbackCube(gl, model, blockNameHint: blockName,
                    resourcePackId: resourcePackId,
                    tileX: tileX, tileY: tileY, tileZ: tileZ)
            };
            ApplyDefaultBlockTint(fallbackMeshes, blockName);
            return fallbackMeshes;
        }

        ApplyDefaultBlockTint(result, blockName);
        return result;
    }

    private static int ClampTileCount(int value)
    {
        return value switch
        {
            < 1 => 1,
            > SceneObject.MaxTilesPerAxis => SceneObject.MaxTilesPerAxis,
            _ => value
        };
    }

    /// <summary>
    /// Returns true when a face is on the boundary between this tile and an
    /// adjacent tile (i.e. it's an internal face and should be culled).
    /// Only non-element-rotated elements that span the full block extent along
    /// the face normal are culled. Blockstate rotation is accounted for when
    /// checking the face's tile boundary.
    /// </summary>
    private static bool IsInternalFace(string faceName, BlockModelElement element, mat4 variantTransform,
                                       int tx, int ty, int tz,
                                       int tileX, int tileY, int tileZ)
    {
        if (element.Rotation != null) return false;

        bool spansBlockAxis = faceName switch
        {
            "down" or "up" => MathF.Abs(element.From[1]) < TileBoundaryEpsilon &&
                               MathF.Abs(element.To[1] - 16f) < TileBoundaryEpsilon,
            "north" or "south" => MathF.Abs(element.From[2]) < TileBoundaryEpsilon &&
                                   MathF.Abs(element.To[2] - 16f) < TileBoundaryEpsilon,
            "west" or "east" => MathF.Abs(element.From[0]) < TileBoundaryEpsilon &&
                                 MathF.Abs(element.To[0] - 16f) < TileBoundaryEpsilon,
            _       => false
        };
        if (!spansBlockAxis) return false;

        vec3 normal = TransformNormal(variantTransform, NormalForFace(faceName));
        int axis = MathF.Abs(normal.x) > 0.999f ? 0 :
                   MathF.Abs(normal.y) > 0.999f ? 1 :
                   MathF.Abs(normal.z) > 0.999f ? 2 : -1;
        if (axis < 0) return false;

        int tileIndex = axis switch { 0 => tx, 1 => ty, _ => tz };
        int tileCount = axis switch { 0 => tileX, 1 => tileY, _ => tileZ };
        bool positive = normal[axis] > 0f;
        if (positive ? tileIndex + 1 >= tileCount : tileIndex <= 0)
            return false;

        float x0 = element.From[0] * Scale;
        float y0 = element.From[1] * Scale;
        float z0 = element.From[2] * Scale;
        float x1 = element.To[0] * Scale;
        float y1 = element.To[1] * Scale;
        float z1 = element.To[2] * Scale;
        var (v0, v1, v2, v3) = QuadForFace(faceName, x0, y0, z0, x1, y1, z1);
        float boundary = positive ? 1f : 0f;
        return IsOnTileBoundary(v0) && IsOnTileBoundary(v1) &&
               IsOnTileBoundary(v2) && IsOnTileBoundary(v3);

        bool IsOnTileBoundary(vec3 vertex) =>
            MathF.Abs(TransformPoint(variantTransform, vertex)[axis] - boundary) < TileBoundaryEpsilon;
    }

    /// <summary>
    /// Builds a textured fallback unit cube when a model has no elements or is null.
    /// Picks the first resolvable texture from the model's texture map, trying
    /// common slot names in order.  If <paramref name="blockNameHint"/> is provided,
    /// also tries direct TerrainAtlas key lookups by the block name.
    /// Falls back to an untextured white cube if nothing is found.
    /// </summary>
    public static Mesh BuildTexturedFallbackCube(GL gl, ResolvedBlockModel? model,
                                                 string? blockNameHint = null,
                                                 string resourcePackId = "",
                                                 int tileX = 1, int tileY = 1, int tileZ = 1)
    {
        if (IsEndPortalBlock(blockNameHint))
            return BuildEndPortal(gl, blockNameHint!, tileX, tileY, tileZ);
        return BuildTiledFallbackCube(gl, model, blockNameHint, resourcePackId, tileX, tileY, tileZ);
    }

    public static bool IsEndPortalBlock(string? blockName) =>
        string.Equals(blockName, "end_portal", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(blockName, "end_gateway", StringComparison.OrdinalIgnoreCase);

    private static Mesh BuildEndPortal(GL gl, string blockName, int tileX, int tileY, int tileZ,
        int rotationX = 0, int rotationY = 0)
    {
        tileX = ClampTileCount(tileX);
        tileY = ClampTileCount(tileY);
        tileZ = ClampTileCount(tileZ);
        Mesh mesh;
        if (string.Equals(blockName, "end_gateway", StringComparison.OrdinalIgnoreCase))
            mesh = BuildTiledUntexturedCube(gl, tileX, tileY, tileZ);
        else
        {
            mesh = new Mesh(gl);
            vec2[] uvs = FullFaceUv;
            for (int z = 0; z < tileZ; z++)
            for (int y = 0; y < tileY; y++)
            for (int x = 0; x < tileX; x++)
                AppendCubeFaceIfExternal(mesh, "up", new vec3(x, y - 0.25f, z), false, uvs);
        }
        mesh.EndPortalSurface = true;
        mesh.AutoEmissionLevel = 15;
        var transform = BuildVariantTransform(rotationX, rotationY);
        for (int i = 0; i < mesh.Vertices.Count; i++)
        {
            mesh.Vertices[i] = (transform * new vec4(mesh.Vertices[i], 1)).xyz;
            mesh.Normals[i] = (transform * new vec4(mesh.Normals[i], 0)).xyz;
        }
        mesh.Upload();
        return mesh;
    }

    /// <summary>
    /// Tiled fallback cube generator. Emits only the externally-visible faces
    /// of the tile group, so a 100×100×100 fallback only contains the ~6N²
    /// shell faces instead of 6N³ interior faces.
    /// </summary>
    private static Mesh BuildTiledFallbackCube(GL gl, ResolvedBlockModel? model,
                                               string? blockNameHint,
                                               string resourcePackId,
                                               int tileX, int tileY, int tileZ)
    {
        tileX = ClampTileCount(tileX);
        tileY = ClampTileCount(tileY);
        tileZ = ClampTileCount(tileZ);

        uint texId = PickFallbackTexture(model, blockNameHint, resourcePackId, out string textureKey);
        if (texId == 0)
        {
            var untextured = BuildTiledUntexturedCube(gl, tileX, tileY, tileZ);
            untextured.MinecraftTextureKey = textureKey;
            return untextured;
        }

        var mesh = new Mesh(gl);
        mesh.TextureId = texId;
        mesh.MinecraftTextureKey = textureKey;
        mesh.AnimationKey = TerrainAtlas.GetAnimationKey(texId);
        mesh.DoubleSided = false;

        mesh.IsTranslucent = model?.ForceTranslucent == true || TerrainAtlas.IsTextureTranslucent(textureKey);

        var uvCorners = FullFaceUv;

        for (int tz = 0; tz < tileZ; tz++)
        for (int ty = 0; ty < tileY; ty++)
        for (int tx = 0; tx < tileX; tx++)
        {
            vec3 offset = new vec3(tx, ty, tz);

            AppendCubeFaceIfExternal(mesh, "down",  offset, ty > 0,         uvCorners);
            AppendCubeFaceIfExternal(mesh, "up",    offset, ty + 1 < tileY, uvCorners);
            AppendCubeFaceIfExternal(mesh, "north", offset, tz > 0,         uvCorners);
            AppendCubeFaceIfExternal(mesh, "south", offset, tz + 1 < tileZ, uvCorners);
            AppendCubeFaceIfExternal(mesh, "west",  offset, tx > 0,         uvCorners);
            AppendCubeFaceIfExternal(mesh, "east",  offset, tx + 1 < tileX, uvCorners);
        }

        mesh.Upload();
        return mesh;
    }

    private static void AppendCubeFaceIfExternal(Mesh mesh, string faceName, vec3 offset,
                                                 bool hasNeighbor, vec2[] uvCorners)
    {
        if (hasNeighbor) return;

        var quad = QuadForFace(faceName, offset.x, offset.y, offset.z, offset.x + 1, offset.y + 1, offset.z + 1);
        AppendFace(mesh.Vertices, mesh.Normals, mesh.TexCoords, quad, NormalForFace(faceName), uvCorners);
    }

    private static uint PickFallbackTexture(ResolvedBlockModel? model, string? blockNameHint, string resourcePackId,
                                            out string textureKey)
    {
        uint texId = 0;
        textureKey = "";

        if (model != null)
        {
            // Priority order for common all-sides texture slots
            string[] preferredSlots = { "all", "side", "texture", "north", "top", "bottom", "east", "west", "south", "down", "up" };
            foreach (string slot in preferredSlots)
            {
                if (model.Textures.ContainsKey(slot))
                {
                    string? key = BlockRegistry.ResolveTextureKey(model, "#" + slot);
                    if (key != null)
                    {
                        string resolvedKey = TerrainAtlas.ResolveTextureKey(key, resourcePackId, blockNameHint ?? "");
                        if (textureKey.Length == 0) textureKey = resolvedKey;
                        if (TerrainAtlas.Textures.TryGetValue(resolvedKey, out uint t))
                        {
                            texId = t;
                            textureKey = resolvedKey;
                            break;
                        }
                    }
                }
            }

            // Last resort: use whatever the first resolvable texture is
            if (texId == 0)
            {
                foreach (var resolvedKey in model.Textures.Select(kvp => BlockRegistry.ResolveTextureKey(model, "#" + kvp.Key)).OfType<string>().Select(key => TerrainAtlas.ResolveTextureKey(key, resourcePackId, blockNameHint ?? "")))
                {
                    if (textureKey.Length == 0) textureKey = resolvedKey;
                    if (TerrainAtlas.Textures.TryGetValue(resolvedKey, out uint t))
                    {
                        texId = t;
                        textureKey = resolvedKey;
                        break;
                    }
                }
            }
        }

        // If still no texture and we have a block name hint, try direct atlas lookups
        if (texId == 0 && !string.IsNullOrEmpty(blockNameHint))
        {
            // Try exact match, then common suffixes
            string[] candidates = {
                blockNameHint,
                blockNameHint + "_side",
                blockNameHint + "_top",
                blockNameHint + "_front"
            };
            foreach (string candidate in candidates)
            {
                string resolvedCandidate = TerrainAtlas.ResolveTextureKey(candidate, resourcePackId, blockNameHint);
                if (textureKey.Length == 0) textureKey = resolvedCandidate;
                if (TerrainAtlas.Textures.TryGetValue(resolvedCandidate, out uint t))
                {
                    texId = t;
                    textureKey = resolvedCandidate;
                    break;
                }
                if (TerrainAtlas.Textures.TryGetValue(candidate, out t))
                {
                    texId = t;
                    textureKey = candidate;
                    break;
                }
            }
        }

        return texId;
    }

    /// <summary>
    /// Builds a tiled untextured cube (white material) with internal face culling.
    /// Used when no texture is available for a fallback.
    /// </summary>
    private static Mesh BuildTiledUntexturedCube(GL gl, int tileX, int tileY, int tileZ)
    {
        var mesh = new Mesh(gl);
        mesh.DoubleSided = false;
        vec2[] uvs = [vec2.Zero, vec2.Zero, vec2.Zero, vec2.Zero];

        for (int tz = 0; tz < tileZ; tz++)
        for (int ty = 0; ty < tileY; ty++)
        for (int tx = 0; tx < tileX; tx++)
        {
            vec3 offset = new vec3(tx, ty, tz);
            AppendCubeFaceIfExternal(mesh, "down", offset, ty > 0, uvs);
            AppendCubeFaceIfExternal(mesh, "up", offset, ty + 1 < tileY, uvs);
            AppendCubeFaceIfExternal(mesh, "north", offset, tz > 0, uvs);
            AppendCubeFaceIfExternal(mesh, "south", offset, tz + 1 < tileZ, uvs);
            AppendCubeFaceIfExternal(mesh, "west", offset, tx > 0, uvs);
            AppendCubeFaceIfExternal(mesh, "east", offset, tx + 1 < tileX, uvs);
        }

        mesh.Upload();
        return mesh;
    }

    private static readonly vec2[] FullFaceUv = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];

    // ── Element geometry builder ──────────────────────────────────────────────

    private static void AppendElement(
        BlockModelElement element,
        ResolvedBlockModel model,
        Dictionary<string, (List<vec3>, List<vec3>, List<vec2>, uint, string, BiomeTintKind, vec3)> groups,
        mat4 variantTransform,
        string resourcePackId,
        string blockName,
        vec3 tileOffset,
        int tx, int ty, int tz,
        int tileX, int tileY, int tileZ,
        Func<string, uint>? textureLoader,
        Func<ModelFace, bool>? terrainFace, ref bool capturedTerrainFace)
    {
        float x0 = element.From[0] * Scale;
        float y0 = element.From[1] * Scale;
        float z0 = element.From[2] * Scale;
        float x1 = element.To[0]   * Scale;
        float y1 = element.To[1]   * Scale;
        float z1 = element.To[2]   * Scale;

        // Optional element-level rotation
        mat4 elementTransform = mat4.Identity;
        if (element.Rotation != null)
            elementTransform = BuildElementRotation(element.Rotation);

        // Combined transform: element rotation first, then variant rotation
        mat4 transform = variantTransform * elementTransform;

        Span<uint> ctmTextures = stackalloc uint[4];
        foreach (var (faceName, face) in element.Faces)
        {
            // Skip internal faces between adjacent tiles
            if (IsInternalFace(faceName, element, variantTransform, tx, ty, tz, tileX, tileY, tileZ))
                continue;

            // Resolve texture
            string? texKey = textureLoader == null
                ? BlockRegistry.ResolveTextureKey(model, face.Texture)
                : BlockRegistry.ResolveTextureReference(model, face.Texture) ?? "__missing_texture";
            if (texKey == null)
            {
            // texture ref missing — skip this face
                continue;
            }

            string resolvedTexKey = textureLoader == null
                ? TerrainAtlas.ResolveTextureKey(texKey, resourcePackId, blockName) : texKey;
            bool hasFaceTint = TryGetFaceBiomeTint(blockName, face, texKey, resolvedTexKey, out BiomeTintKind tintKind, out vec3 faceTint);
            string groupKey = $"{resolvedTexKey}:{(hasFaceTint ? tintKind.ToString() : "none")}";
            var uv = GetFaceUv(faceName, element, face);
            (vec3 v0, vec3 v1, vec3 v2, vec3 v3) = QuadForFace(faceName, x0, y0, z0, x1, y1, z1);
            v1 = TransformPoint(transform, v1);
            v3 = TransformPoint(transform, v3);
            v0 = TransformPoint(transform, v0);
            var localQuad = (v0, v1, TransformPoint(transform, v2), v3);
            v1 += tileOffset;
            v3 += tileOffset;
            v0 += tileOffset;
            v2 = localQuad.Item3 + tileOffset;
            vec3 normal = TransformNormal(transform, NormalForFace(faceName));
            var quad = (v0, v1, v2, v3);
            uint texId = textureLoader != null ? textureLoader(texKey) :
                TerrainAtlas.Textures.TryGetValue(resolvedTexKey, out uint t) ? t :
                TerrainAtlas.Textures.GetValueOrDefault(texKey);

            if (terrainFace == null && textureLoader == null &&
                CtmResolver.TryResolve(blockName, texKey, faceName, FaceNameForNormal(normal),
                    new ivec3(tx, ty, tz), new ivec3(tileX, tileY, tileZ),
                    TextureStep(localQuad, uv, uAxis: true), TextureStep(localQuad, uv, uAxis: false),
                    resourcePackId, texId, ctmTextures))
            {
                EmitCtmQuads<uint>(quad, uv, ctmTextures, (q, coords, texture) => Emit(q, coords, texture, connected: texture != texId));
            }
            else
            {
                if (terrainFace != null && terrainFace(new ModelFace(quad, normal, uv, texKey, resolvedTexKey,
                    texId, tintKind, model.ForceTranslucent || TerrainAtlas.IsTextureTranslucent(resolvedTexKey))))
                    capturedTerrainFace = true;
                else
                    Emit(quad, uv, texId, connected: false);
            }

            void Emit((vec3, vec3, vec3, vec3) quad, vec2[] coords, uint texture, bool connected)
            {
                string key = connected ? $"ctm:{texture}:{groupKey}" : groupKey;
                if (!groups.TryGetValue(key, out var group))
                {
                    group = ([], [], [], texture, resolvedTexKey, tintKind, faceTint);
                    groups[key] = group;
                }
                var (vertices, normals, texCoords, _, _, _, _) = group;
                AppendFace(vertices, normals, texCoords, quad, normal, coords);
            }
        }
    }

    internal static ivec3 TextureStep((vec3 v0, vec3 v1, vec3 v2, vec3 v3) quad, vec2[] uv, bool uAxis)
    {
        vec2 acrossUv = uv[1] - uv[0], downUv = uv[3] - uv[0];
        float across = uAxis ? acrossUv.x : acrossUv.y, down = uAxis ? downUv.x : downUv.y;
        var tangent = across != 0f ? (quad.v1 - quad.v0) * MathF.Sign(across) :
            (quad.v3 - quad.v0) * MathF.Sign(down);
        var step = new ivec3((int)MathF.Round(tangent.x), (int)MathF.Round(tangent.y), (int)MathF.Round(tangent.z));
        return Math.Abs(step.x) + Math.Abs(step.y) + Math.Abs(step.z) == 1 &&
            (tangent - new vec3(step.x, step.y, step.z)).LengthSqr < TileBoundaryEpsilon * TileBoundaryEpsilon
            ? step : ivec3.Zero;
    }

    internal static void EmitCtmQuads<T>((vec3 v0, vec3 v1, vec3 v2, vec3 v3) quad, vec2[] uv,
        ReadOnlySpan<T> tiles, Action<(vec3, vec3, vec3, vec3), vec2[], T> emit) where T : IEquatable<T>
    {
        if (tiles[0].Equals(tiles[1]) && tiles[0].Equals(tiles[2]) && tiles[0].Equals(tiles[3]))
        {
            emit(quad, uv, tiles[0]);
            return;
        }

        vec3 horizontal = quad.v1 - quad.v0, vertical = quad.v3 - quad.v0;
        vec2 acrossUv = uv[1] - uv[0], downUv = uv[3] - uv[0];
        // Split at the tile's UV midpoint, not the midpoint of a cropped face.
        float splitX = SplitAtTextureMidpoint(uv[0], acrossUv);
        float splitY = SplitAtTextureMidpoint(uv[0], downUv);
        for (int y = 0; y < (splitY < 1f ? 2 : 1); y++)
        for (int x = 0; x < (splitX < 1f ? 2 : 1); x++)
        {
            float sx = x == 0 ? 0f : splitX, ex = x == 0 ? splitX : 1f;
            float sy = y == 0 ? 0f : splitY, ey = y == 0 ? splitY : 1f;
            vec2 center = AtUv((sx + ex) * 0.5f, (sy + ey) * 0.5f);
            int corner = center.y < 0.5f ? (center.x < 0.5f ? 0 : 1) : (center.x < 0.5f ? 3 : 2);
            emit((At(sx, sy), At(ex, sy), At(ex, ey), At(sx, ey)),
                [AtUv(sx, sy), AtUv(ex, sy), AtUv(ex, ey), AtUv(sx, ey)], tiles[corner]);
        }

        vec3 At(float x, float y) => quad.v0 + horizontal * x + vertical * y;
        vec2 AtUv(float x, float y) => uv[0] + acrossUv * x + downUv * y;
    }

    private static float SplitAtTextureMidpoint(vec2 start, vec2 delta)
    {
        float split = delta.x != 0f ? (0.5f - start.x) / delta.x :
                      delta.y != 0f ? (0.5f - start.y) / delta.y : 1f;
        return split is > 0f and < 1f ? split : 1f;
    }

    // ── Face geometry helpers ─────────────────────────────────────────────────

    internal static void AppendFace(List<vec3> vertices, List<vec3> normals, List<vec2> texCoords,
        (vec3 v0, vec3 v1, vec3 v2, vec3 v3) quad, vec3 normal, vec2[] uv)
    {
        var (v0, v1, v2, v3) = quad;
        // Reverse the exterior image corner order for counterclockwise triangles.
        vertices.Add(v0); normals.Add(normal); texCoords.Add(uv[0]);
        vertices.Add(v3); normals.Add(normal); texCoords.Add(uv[3]);
        vertices.Add(v2); normals.Add(normal); texCoords.Add(uv[2]);
        vertices.Add(v0); normals.Add(normal); texCoords.Add(uv[0]);
        vertices.Add(v2); normals.Add(normal); texCoords.Add(uv[2]);
        vertices.Add(v1); normals.Add(normal); texCoords.Add(uv[1]);
    }

    internal static (vec3, vec3, vec3, vec3) QuadForFace(
        string face, float x0, float y0, float z0, float x1, float y1, float z1)
    {
        // Minecraft image corners: top-left, top-right, bottom-right, bottom-left from outside.
        return face switch
        {
            "down"  => (new vec3(x0, y0, z1), new vec3(x1, y0, z1), new vec3(x1, y0, z0), new vec3(x0, y0, z0)),
            "up"    => (new vec3(x0, y1, z0), new vec3(x1, y1, z0), new vec3(x1, y1, z1), new vec3(x0, y1, z1)),
            "north" => (new vec3(x1, y1, z0), new vec3(x0, y1, z0), new vec3(x0, y0, z0), new vec3(x1, y0, z0)),
            "south" => (new vec3(x0, y1, z1), new vec3(x1, y1, z1), new vec3(x1, y0, z1), new vec3(x0, y0, z1)),
            "west"  => (new vec3(x0, y1, z0), new vec3(x0, y1, z1), new vec3(x0, y0, z1), new vec3(x0, y0, z0)),
            "east"  => (new vec3(x1, y1, z1), new vec3(x1, y1, z0), new vec3(x1, y0, z0), new vec3(x1, y0, z1)),
            _       => (vec3.Zero, vec3.Zero, vec3.Zero, vec3.Zero)
        };
    }

    internal static vec3 NormalForFace(string face)
    {
        return face switch
        {
            "down"  => new vec3( 0, -1,  0),
            "up"    => new vec3( 0,  1,  0),
            "north" => new vec3( 0,  0, -1),
            "south" => new vec3( 0,  0,  1),
            "west"  => new vec3(-1,  0,  0),
            "east"  => new vec3( 1,  0,  0),
            _       => vec3.UnitY
        };
    }

    internal static string FaceNameForNormal(vec3 normal) =>
        normal.x > 0.9999f ? "east" : normal.x < -0.9999f ? "west" :
        normal.y > 0.9999f ? "up" : normal.y < -0.9999f ? "down" :
        normal.z > 0.9999f ? "south" : normal.z < -0.9999f ? "north" : "";

    /// <summary>
    /// Derives default UV coordinates from the element extents when the face
    /// JSON does not supply explicit UV values.
    /// </summary>
    private static (float uMin, float vMin, float uMax, float vMax) DefaultUvForFace(
        string face, BlockModelElement el)
    {
        float x0 = el.From[0]; float x1 = el.To[0];
        float y0 = el.From[1]; float y1 = el.To[1];
        float z0 = el.From[2]; float z1 = el.To[2];

        return face switch
        {
            "down"  => (x0 / 16f, (16f - z1) / 16f, x1 / 16f, (16f - z0) / 16f),
            "up"    => (x0 / 16f, z0 / 16f, x1 / 16f, z1 / 16f),
            "north" => ((16f - x1) / 16f, (16f - y1) / 16f, (16f - x0) / 16f, (16f - y0) / 16f),
            "south" => (x0 / 16f, (16f - y1) / 16f, x1 / 16f, (16f - y0) / 16f),
            "west"  => (z0 / 16f, (16f - y1) / 16f, z1 / 16f, (16f - y0) / 16f),
            "east"  => ((16f - z1) / 16f, (16f - y1) / 16f, (16f - z0) / 16f, (16f - y0) / 16f),
            _       => (0f, 0f, 1f, 1f)
        };
    }

    internal static vec2[] GetFaceUv(string faceName, BlockModelElement element, BlockModelFace face)
    {
        var (u0, v0, u1, v1) = face.Uv is { Length: 4 } uv
            ? (uv[0] / 16f, uv[1] / 16f, uv[2] / 16f, uv[3] / 16f)
            : DefaultUvForFace(faceName, element);

        vec2 tl = new(u0, v0), tr = new(u1, v0), br = new(u1, v1), bl = new(u0, v1);
        // A clockwise quarter-turn moves the bottom-left sample to the top-left.
        return ((face.Rotation / 90 % 4 + 4) % 4) switch
        {
            1 => [bl, tl, tr, br],
            2 => [br, bl, tl, tr],
            3 => [tr, br, bl, tl],
            _ => [tl, tr, br, bl]
        };
    }

    // ── Element rotation ──────────────────────────────────────────────────────

    private static mat4 BuildElementRotation(ElementRotation rot)
    {
        float ox = rot.Origin[0] * Scale;
        float oy = rot.Origin[1] * Scale;
        float oz = rot.Origin[2] * Scale;

        float rad = rot.Angle * MathF.PI / 180f;

        mat4 toOrigin   = mat4.Translate(new vec3(-ox, -oy, -oz));
        mat4 fromOrigin = mat4.Translate(new vec3( ox,  oy,  oz));

        mat4 rotation = rot.Axis.ToLower() switch
        {
            "x" => mat4.RotateX(rad),
            "y" => mat4.RotateY(rad),
            "z" => mat4.RotateZ(rad),
            _   => mat4.Identity
        };

        // If rescale, we'd normally scale the non-rotating axes to compensate for the
        // diagonal distortion, but this is a minor visual detail we skip for simplicity.
        return fromOrigin * rotation * toOrigin;
    }

    // ── Variant transform ─────────────────────────────────────────────────────

    private static mat4 BuildVariantTransform(int rotX, int rotY)
    {
        if (rotX == 0 && rotY == 0) return mat4.Identity;

        float radX = rotX * MathF.PI / 180f;
        float radY = rotY * MathF.PI / 180f;

        // Block model convention: X rotation = clockwise when looking from +X,
        // which is the opposite of standard math (right-hand rule). Y rotation
        // uses the same direction as standard math.
        mat4 rx = mat4.RotateX(-radX);
        mat4 ry = mat4.RotateY(radY);
        // Blockstate rotations are about the block center, not its mesh origin.
        return mat4.Translate(new vec3(0.5f)) * ry * rx * mat4.Translate(new vec3(-0.5f));
    }

    // ── Transform helpers ─────────────────────────────────────────────────────

    private static vec3 TransformPoint(mat4 m, vec3 p)
    {
        vec4 t = m * new vec4(p, 1f);
        return new vec3(t.x, t.y, t.z);
    }

    private static vec3 TransformNormal(mat4 m, vec3 n)
    {
        // Use the upper-left 3×3 (no translation) for normals
        vec4 t = m * new vec4(n, 0f);
        var  r = new vec3(t.x, t.y, t.z);
        return r.LengthSqr > 0 ? r.Normalized : vec3.UnitY;
    }
}
