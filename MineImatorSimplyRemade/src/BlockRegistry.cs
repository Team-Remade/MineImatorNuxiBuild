using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade;

// ── Data models ───────────────────────────────────────────────────────────────

/// <summary>
/// Represents one variant entry from a blockstate JSON file.
/// A variant corresponds to a specific block state (e.g. "axis=y") and
/// points to a model with optional rotation overrides.
/// </summary>
public class BlockVariantEntry
{
    /// <summary>Display name for the UI (e.g. "axis=y" or "snowy=false").</summary>
    public string VariantKey { get; init; } = "";

    /// <summary>Original blockstate key, without UI alternative labels.</summary>
    public string? StateKey { get; init; }

    /// <summary>Fully-resolved model path, e.g. "minecraft:block/oak_log".</summary>
    public string ModelPath { get; init; } = "";

    /// <summary>Optional X-rotation from the blockstate (0, 90, 180, 270).</summary>
    public int RotationX { get; init; }

    /// <summary>Y-rotation in mesher coordinates, opposite to the blockstate's clockwise Y angle.</summary>
    public int RotationY { get; init; }

    /// <summary>
    /// Absolute path to a CEM <c>.jem</c> file, or empty string if this variant
    /// uses a standard block model instead of an entity model.
    /// When set, <see cref="SpawnMenu"/> will use <see cref="CemLoader"/> instead
    /// of <see cref="MinecraftModelMesh"/>.
    /// </summary>
    public string CemPath { get; init; } = "";

    /// <summary>
    /// For multi-part blocks (doors, beds), this holds the second-part variant.
    /// When non-null, its meshes are baked into the same object offset by
    /// <see cref="PartOffsetX"/>, <see cref="PartOffsetY"/>, <see cref="PartOffsetZ"/>.
    /// </summary>
    public BlockVariantEntry? TopHalf { get; init; }

    /// <summary>World-unit offset applied to <see cref="TopHalf"/> meshes.</summary>
    public float PartOffsetX { get; init; } = 0f;
    public float PartOffsetY { get; init; } = 1f; // doors: head is 1 block above
    public float PartOffsetZ { get; init; } = 0f;
}

/// <summary>
/// Resolved, flattened Minecraft block model — the result of walking the
/// parent chain and merging texture and element data.
/// </summary>
public class ResolvedBlockModel
{
    /// <summary>Resolved texture map: slot name → texture key (e.g. "grass_block_top").</summary>
    public Dictionary<string, string> Textures { get; } = new();

    /// <summary>Geometry elements parsed from the model JSON.</summary>
    public List<BlockModelElement> Elements { get; } = new();

    /// <summary>Whether any texture descriptor requires alpha blending even without texture alpha.</summary>
    public bool ForceTranslucent { get; set; }

    /// <summary>
    /// Custom texture atlas size declared by the model's <c>texture_size</c> field.
    /// Standard block models use [16,16] (default); models with larger atlases (e.g.
    /// bed) declare the actual pixel dimensions so UVs can be normalised correctly.
    /// </summary>
    public float TextureSizeX { get; set; } = 16f;
    public float TextureSizeY { get; set; } = 16f;
}

/// <summary>One cuboid element inside a block model JSON.</summary>
public class BlockModelElement
{
    public float[] From { get; set; } = { 0, 0, 0 };
    public float[] To   { get; set; } = { 16, 16, 16 };

    /// <summary>
    /// Optional element-level emitted light (0..15) used by modern block models.
    /// -1 means not specified.
    /// </summary>
    public int LightEmission { get; set; } = -1;

    /// <summary>Optional per-element rotation.</summary>
    public ElementRotation? Rotation { get; set; }

    /// <summary>Face definitions keyed by face name (down/up/north/south/west/east).</summary>
    public Dictionary<string, BlockModelFace> Faces { get; } = new();
}

/// <summary>Optional rotation applied to a single element.</summary>
public class ElementRotation
{
    public float[] Origin { get; set; } = { 8, 8, 8 };
    public string  Axis   { get; set; } = "y";
    public float   Angle  { get; set; }
    public bool    Rescale{ get; set; }
}

/// <summary>One face of a cuboid element.</summary>
public class BlockModelFace
{
    /// <summary>UV rectangle [u1, v1, u2, v2] in 0–16 space. Null = use face default.</summary>
    public float[]? Uv        { get; set; }
    public string   Texture   { get; set; } = "";
    public string?  Cullface  { get; set; }
    public int      TintIndex { get; set; } = -1;
    public int      Rotation  { get; set; } = 0;

    /// <summary>
    /// Optional face-level emitted light (0..15) used by modern block models.
    /// -1 means not specified.
    /// </summary>
    public int      LightEmission { get; set; } = -1;
}

// ── NUX manifest ──────────────────────────────────────────────────────────────

internal class NuxManifest
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("name")]    public string Name    { get; set; } = "";
    [JsonPropertyName("revision")]public int    Revision{ get; set; }
}

// ── BlockRegistry ─────────────────────────────────────────────────────────────

/// <summary>
/// Loads all block data from the most recent <c>.nux</c> version folder found
/// under <c>data/minecraft/versions/</c>.
///
/// After <see cref="Initialize"/> is called:
/// <list type="bullet">
///   <item><see cref="Blocks"/> — sorted list of block names (e.g. "grass_block")</item>
///   <item><see cref="GetVariants"/> — variants for a given block name</item>
///   <item><see cref="ResolveModel"/> — fully-resolved model for a given model path</item>
/// </list>
/// </summary>
public static class BlockRegistry
{
    // ── Public data ───────────────────────────────────────────────────────────

    /// <summary>All block names discovered from blockstate files, sorted.</summary>
    public static IReadOnlyList<string> Blocks => _blocks;

    /// <summary>The resolved version string (e.g. "1.3.2").</summary>
    public static string LoadedVersion { get; private set; } = "";

    /// <summary>Root path of the loaded version folder.</summary>
    public static string VersionRoot { get; private set; } = "";

    // ── Private state ─────────────────────────────────────────────────────────

    private static readonly List<string> _blocks = new();

    /// <summary>Block name → list of variant entries.</summary>
    private static readonly Dictionary<string, List<BlockVariantEntry>> _variants = new();

    private static readonly Dictionary<(string PackId, string BlockName), List<BlockVariantEntry>> _externalVariants = new();

    // Keyed by the source variant list so multipart rules follow resource-pack selection.
    private static readonly Dictionary<IReadOnlyList<BlockVariantEntry>, List<(JsonObject? When, BlockVariantEntry Variant)>> _multipartParts = new();

    private static readonly Dictionary<IReadOnlyList<BlockVariantEntry>, IReadOnlyList<BlockVariantEntry>> _importVariants = new();

    /// <summary>
    /// Block name → source container id (resource pack / java mod id).
    /// Empty string means vanilla/version-root data.
    /// </summary>
    private static readonly Dictionary<string, string> _blockSourceIds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raw parsed model JSON cache, scoped to the selected pack and block source.</summary>
    private static readonly Dictionary<(string PackId, string SourceId, string ModelPath), JsonObject?> _rawModelCache = new();

    /// <summary>
    /// External model JSON indexed by pack and normalized model path.
    /// </summary>
    private static readonly Dictionary<(string PackId, string ModelPath), JsonObject> _externalModels = new();

    // Namespaced mod dependencies remain available without enabling standalone pack overrides.
    private static readonly Dictionary<string, JsonObject> _modModels = new();

    /// <summary>Resolved model cache, scoped to the selected pack and block source.</summary>
    private static readonly Dictionary<(string PackId, string SourceId, string ModelPath), ResolvedBlockModel> _resolvedCache = new();

    // ── Initialization ────────────────────────────────────────────────────────

    /// <summary>
    /// Scans <c>data/minecraft/versions/</c> for <c>.nux</c> files, picks the
    /// most recent one by revision (then name), and loads all blockstates.
    /// Safe to call multiple times; subsequent calls re-load from scratch.
    /// </summary>
    public static void Initialize(Action<float, string>? progress = null)
    {
        _blocks.Clear();
        _variants.Clear();
        _externalVariants.Clear();
        _multipartParts.Clear();
        _importVariants.Clear();
        _blockSourceIds.Clear();
        _rawModelCache.Clear();
        _resolvedCache.Clear();
        _externalModels.Clear();
        _modModels.Clear();

        progress?.Invoke(0f, "Locating Minecraft version data...");

        string basePath    = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        string versionsDir = Path.Combine(basePath, "data", "minecraft", "versions");

        if (!Directory.Exists(versionsDir))
        {
            return;
        }

        // ── Find the most recent .nux file ────────────────────────────────────
        string? versionRoot = FindBestVersionRoot(versionsDir);
        if (versionRoot == null)
        {
            return;
        }

        VersionRoot   = versionRoot;
        LoadedVersion = Path.GetFileName(versionRoot);

        BuildExtraVariants();
        progress?.Invoke(0.08f, $"Using version {LoadedVersion}");

        // ── Load blockstates ──────────────────────────────────────────────────
        string blockstatesDir = Path.Combine(versionRoot, "blockstates");
        if (!Directory.Exists(blockstatesDir))
        {
            return;
        }

        string[] blockstateFiles = Directory.GetFiles(blockstatesDir, "*.json", SearchOption.TopDirectoryOnly);
        int blockstateCount = Math.Max(blockstateFiles.Length, 1);

        for (int i = 0; i < blockstateFiles.Length; i++)
        {
            string file = blockstateFiles[i];
            string blockName = Path.GetFileNameWithoutExtension(file);
            try
            {
                ParseBlockstate(blockName, file);
                if (_variants.ContainsKey(blockName))
                    _blockSourceIds[blockName] = "";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error parsing blockstate '{blockName}': {ex.Message}");
            }

            progress?.Invoke(0.10f + ((i + 1) / (float)blockstateCount) * 0.60f, $"Blockstate: {blockName}");
        }

        LoadExternalAssets((value, detail) => progress?.Invoke(0.70f + value * 0.30f, detail));

        _blocks.AddRange(_blockSourceIds.Keys.OrderBy(k => k));
        Console.WriteLine($"Loaded {_blocks.Count} blocks.");
        progress?.Invoke(1f, $"Loaded {_blocks.Count} block entries");
    }

    private static void LoadExternalAssets(Action<float, string>? progress = null)
    {
        int currentContainer = 0;
        int totalContainers = 0;

        foreach (var file in MinecraftDataLoader.EnumerateResourcePackFiles(
                     "assets",
                     ".json",
                     (_, containerName, current, total) =>
                     {
                         currentContainer = current;
                         totalContainers = total;
                         float ratio = total <= 0 ? 0f : (current - 1) / (float)total;
                         progress?.Invoke(ratio, $"Scanning asset container {current}/{total}: {containerName}");
                     }))
        {
            string rel = file.RelativePath.Replace('\\', '/');
            string[] parts = rel.Split('/', StringSplitOptions.RemoveEmptyEntries);

            // Expected: assets/<namespace>/<category>/...<file>.json
            if (parts.Length < 4)
                continue;
            if (!string.Equals(parts[0], "assets", StringComparison.OrdinalIgnoreCase))
                continue;

            string assetNamespace = parts[1].ToLowerInvariant();
            string category = parts[2].ToLowerInvariant();

            JsonObject? root;
            try
            {
                string text = MinecraftDataLoader.DecodeUtf8(file.Data);
                root = JsonNode.Parse(text)?.AsObject();
            }
            catch
            {
                continue;
            }

            if (root == null)
                continue;

            string packId = MinecraftDataLoader.GetResourcePackId(file.PackName);

            if (string.Equals(category, "blockstates", StringComparison.OrdinalIgnoreCase) && parts.Length == 4)
            {
                string blockName = Path.GetFileNameWithoutExtension(parts[3]);
                if (string.IsNullOrWhiteSpace(blockName))
                    continue;

                string key = string.Equals(assetNamespace, "minecraft", StringComparison.OrdinalIgnoreCase)
                    ? blockName
                    : $"{assetNamespace}:{blockName}";

                try
                {
                    ParseBlockstate(key, root, packId);
                    if (_externalVariants.ContainsKey((packId, key)))
                    {
                        string sourceKey = NormalizeBlockName(key);
                        // Overrides must not change a block's default asset source.
                        if (file.IsJavaMod && !_variants.ContainsKey(sourceKey))
                            _blockSourceIds[sourceKey] = packId;
                        else
                            _blockSourceIds.TryAdd(sourceKey, packId);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error parsing external blockstate '{key}' from '{file.PackName}': {ex.Message}");
                }

                continue;
            }

            if (string.Equals(category, "models", StringComparison.OrdinalIgnoreCase) && parts.Length >= 5)
            {
                string modelPath = string.Join('/', parts.Skip(3));
                if (!modelPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    continue;

                modelPath = modelPath[..^5];
                string key = string.Equals(assetNamespace, "minecraft", StringComparison.OrdinalIgnoreCase)
                    ? modelPath
                    : $"{assetNamespace}:{modelPath}";

                _externalModels[(packId, key.ToLowerInvariant())] = root;
                if (file.IsJavaMod && key.Contains(':'))
                    _modModels[key.ToLowerInvariant()] = root;
            }

            if (totalContainers > 0)
            {
                float ratio = Math.Clamp(currentContainer / (float)totalContainers, 0f, 1f);
                progress?.Invoke(ratio, $"Reading external asset: {file.RelativePath}");
            }
        }

        progress?.Invoke(1f, "External block assets indexed");
    }

    // ── Public query API ──────────────────────────────────────────────────────

    /// <summary>Returns variants from the selected pack, falling back to the block's original source.</summary>
    public static IReadOnlyList<BlockVariantEntry> GetVariants(string blockName, string resourcePackId = "")
    {
        blockName = NormalizeBlockName(blockName);
        if (core.mdl.meshes.MobHeadBlockMesh.GetModelName(blockName) != null)
            return core.mdl.meshes.MobHeadBlockMesh.GetVariants(blockName);
        foreach (string packId in MinecraftDataLoader.GetResourcePackStack(resourcePackId))
            if (_externalVariants.TryGetValue((packId, blockName), out var selected) ||
                (blockName == "short_grass" && _externalVariants.TryGetValue((packId, "grass"), out selected)))
                return selected;

        string sourceId = GetBlockSourceId(blockName);
        if (_externalVariants.TryGetValue((sourceId, blockName), out var original))
            return original;

        return _variants.TryGetValue(blockName, out var list) ? list : Array.Empty<BlockVariantEntry>();
    }

    public static string GetBlockSourceId(string blockName)
    {
        return _blockSourceIds.TryGetValue(NormalizeBlockName(blockName), out string? id)
            ? id
            : "";
    }

    internal static IReadOnlyList<BlockVariantEntry>? GetMultipartVariants(
        string blockName, IReadOnlyDictionary<string, string>? properties, string resourcePackId = "")
    {
        var variants = GetVariants(blockName, resourcePackId);
        if (!_multipartParts.TryGetValue(variants, out var parts))
            return null;

        return parts.Where(part => MatchesMultipartCondition(part.When, properties))
            .Select(part => part.Variant).ToArray();
    }

    /// <summary>Per-voxel variants before browser-only bed replacement and half compression.</summary>
    internal static IReadOnlyList<BlockVariantEntry> GetImportVariants(string blockName, string resourcePackId = "")
    {
        var variants = GetVariants(blockName, resourcePackId);
        return _importVariants.TryGetValue(variants, out var imported) ? imported : variants;
    }

    private static bool MatchesMultipartCondition(JsonObject? condition, IReadOnlyDictionary<string, string>? properties)
    {
        if (condition == null) return true;

        foreach (var property in condition)
        {
            if (property.Key is "OR" or "AND" && property.Value is JsonArray children)
            {
                bool Matches(JsonNode? child) => child is JsonObject obj && MatchesMultipartCondition(obj, properties);
                if (property.Key == "OR" ? !children.Any(Matches) : !children.All(Matches))
                    return false;
                continue;
            }

            if (properties == null || !properties.TryGetValue(property.Key, out string? value))
                return false;

            string expected = property.Value?.GetValue<string>() ?? "";
            bool negated = expected.StartsWith('!');
            if (negated) expected = expected[1..];
            bool matches = expected.Split('|').Contains(value, StringComparer.OrdinalIgnoreCase);
            if (matches == negated) return false;
        }

        return true;
    }

    /// <summary>Upgrades old Java block IDs without changing other namespaces or raw Bedrock IDs.</summary>
    public static string NormalizeBlockName(string blockName)
    {
        if (blockName.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase))
            blockName = blockName["minecraft:".Length..];
        return blockName == "grass" && _variants.ContainsKey("short_grass") ? "short_grass" : blockName;
    }

    /// <summary>
    /// Resolves a model path (e.g. "minecraft:block/grass_block") to a
    /// <see cref="ResolvedBlockModel"/> by walking the parent chain.
    /// The selected pack overlays the block's original source and bundled models throughout the chain.
    /// Returns null if the model cannot be found.
    /// </summary>
    public static ResolvedBlockModel? ResolveModel(string modelPath, string resourcePackId = "", string blockName = "")
    {
        string normalized = NormalizeModelPath(modelPath).ToLowerInvariant();
        string packId = MinecraftDataLoader.NormalizeResourcePackStack(resourcePackId);
        string sourceId = GetBlockSourceId(blockName);
        var key = (packId, sourceId, normalized);
        if (_resolvedCache.TryGetValue(key, out var cached))
            return cached;

        var resolved = BuildResolvedModel(normalized, new HashSet<string>(), packId, sourceId);
        if (resolved != null)
            _resolvedCache[key] = resolved;
        return resolved;
    }

    // ── Extra variants ────────────────────────────────────────────────────────

    /// <summary>
    /// Additional variants injected after blockstate parsing, keyed by block name.
    /// Used to surface CEM models (e.g. large chests) that have no corresponding
    /// blockstate variant in the JSON files.
    /// Populated lazily inside <see cref="BuildExtraVariants"/> once
    /// <see cref="VersionRoot"/> is known.
    /// </summary>
    private static readonly Dictionary<string, List<BlockVariantEntry>> _extraVariants = new();

    /// <summary>
    /// Blocks whose parsed variants should be fully replaced by <see cref="_extraVariants"/>
    /// (rather than appended to them).
    /// </summary>
    private static readonly HashSet<string> _replaceVariants = new();

    private static void BuildExtraVariants()
    {
        _extraVariants.Clear();
        _replaceVariants.Clear();

        void AddCemVariant(string blockName, string variantKey, string cemStem)
        {
            string cemDir  = Path.Combine(VersionRoot, "optifine", "cem");
            string cemFile = Path.Combine(cemDir, cemStem + ".jem");
            if (!File.Exists(cemFile)) return;

            if (!_extraVariants.TryGetValue(blockName, out var list))
            {
                list = new List<BlockVariantEntry>();
                _extraVariants[blockName] = list;
            }

            list.Add(new BlockVariantEntry
            {
                VariantKey = variantKey,
                ModelPath  = "",
                CemPath    = cemFile
            });
        }

        void AddModelVariant(string blockName, string variantKey, string modelPath, int rotationY = 0, bool useCemOverride = true)
        {
            if (!_extraVariants.TryGetValue(blockName, out var list))
            {
                list = new List<BlockVariantEntry>();
                _extraVariants[blockName] = list;
            }

            string cemPath = "";
            if (useCemOverride)
                cemPath = GetCemPath(NormalizeModelPath(modelPath)) ?? "";

            list.Add(new BlockVariantEntry
            {
                VariantKey = variantKey,
                ModelPath = modelPath,
                RotationY = (360 - rotationY) % 360,
                CemPath = cemPath
            });
        }

        // Large chest variants on chest + trapped_chest
        AddCemVariant("chest",         "large",         "chest_large");
        AddCemVariant("trapped_chest", "large",         "trapped_chest_large");

        // Legacy schematic import needs explicit facing variants for chest models.
        // Keep CEM enabled so chest textures/materials remain correct.
        AddModelVariant("chest", "facing=north", "minecraft:block/chest", 0, useCemOverride: true);
        AddModelVariant("chest", "facing=east", "minecraft:block/chest", 90, useCemOverride: true);
        AddModelVariant("chest", "facing=south", "minecraft:block/chest", 180, useCemOverride: true);
        AddModelVariant("chest", "facing=west", "minecraft:block/chest", 270, useCemOverride: true);

        AddModelVariant("trapped_chest", "facing=north", "minecraft:block/trapped_chest", 0, useCemOverride: true);
        AddModelVariant("trapped_chest", "facing=east", "minecraft:block/trapped_chest", 90, useCemOverride: true);
        AddModelVariant("trapped_chest", "facing=south", "minecraft:block/trapped_chest", 180, useCemOverride: true);
        AddModelVariant("trapped_chest", "facing=west", "minecraft:block/trapped_chest", 270, useCemOverride: true);

        // This resource pack collapses oak_wall_sign blockstate to a default sign model,
        // so inject explicit directional wall-sign variants.
        AddModelVariant("oak_wall_sign", "facing=north", "minecraft:block/oak_wall_sign", 0, useCemOverride: false);
        AddModelVariant("oak_wall_sign", "facing=east", "minecraft:block/oak_wall_sign", 90, useCemOverride: false);
        AddModelVariant("oak_wall_sign", "facing=south", "minecraft:block/oak_wall_sign", 180, useCemOverride: false);
        AddModelVariant("oak_wall_sign", "facing=west", "minecraft:block/oak_wall_sign", 270, useCemOverride: false);

        // Bed: pair head + foot as a single two-block object.
        // The bed's head portion is spawned at the origin and the foot portion
        // is offset by +1 in Z, matching the updated bed layout.
        string bedStatesDir = Path.Combine(VersionRoot, "blockstates");
        if (Directory.Exists(bedStatesDir))
        {
            foreach (string bedStateFile in Directory.GetFiles(bedStatesDir, "*_bed.json"))
            {
                string blockName = Path.GetFileNameWithoutExtension(bedStateFile);
                AddBedVariant(blockName);
                _replaceVariants.Add(blockName);
            }
        }
    }

    private static void AddBedVariant(string blockName)
    {
        // Bed textures are shared per-color: minecraft:entity/bed/red
        // blockName is e.g. "red_bed" → models are "red_bed_foot" and "red_bed_head"
        string footModel = $"minecraft:block/{blockName}_foot";
        string headModel = $"minecraft:block/{blockName}_head";

        var foot = new BlockVariantEntry
        {
            VariantKey = "foot",
            ModelPath  = footModel,
        };

        var head = new BlockVariantEntry
        {
            VariantKey = "head",
            ModelPath  = headModel,
        };

        var combined = new BlockVariantEntry
        {
            VariantKey  = "default",
            ModelPath   = headModel,   // head at Z=0
            TopHalf     = foot,
            PartOffsetX = 0f,
            PartOffsetY = 0f,
            PartOffsetZ = 1f           // foot offset by +1 in Z
        };

        if (!_extraVariants.TryGetValue(blockName, out var list))
        {
            list = new List<BlockVariantEntry>();
            _extraVariants[blockName] = list;
        }
        list.Add(combined);
    }

    // ── CEM mapping ───────────────────────────────────────────────────────────

    /// <summary>
    /// Maps a block model path (normalised, no namespace) to the CEM .jem filename
    /// (without extension) that should be used instead of a block model JSON.
    /// Key = normalised model path (e.g. "block/chest").
    /// Value = .jem filename stem (e.g. "chest").
    /// </summary>
    private static readonly Dictionary<string, string> CemModelMap = new(StringComparer.OrdinalIgnoreCase)
    {
        { "block/chest",           "chest"              },
        { "block/trapped_chest",   "trapped_chest"      },
        { "block/ender_chest",     "ender_chest"        },
        { "block/chest_large",     "chest_large"        },
        { "block/trapped_chest_large", "trapped_chest_large" },
        { "block/locked_chest",    "chest"              }, // locked chest reuses normal chest model
    };

    /// <summary>
    /// Returns the absolute path to the CEM .jem file for <paramref name="normalizedModelPath"/>,
    /// or null if no CEM override is registered.
    /// </summary>
    private static string? GetCemPath(string normalizedModelPath)
    {
        if (!CemModelMap.TryGetValue(normalizedModelPath, out string? stem)) return null;
        string cemDir = Path.Combine(VersionRoot, "optifine", "cem");
        string cemFile = Path.Combine(cemDir, stem + ".jem");
        return File.Exists(cemFile) ? cemFile : null;
    }

    // ── Private parsing helpers ───────────────────────────────────────────────

    private static string? FindBestVersionRoot(string versionsDir)
    {
        string[] nuxFiles = Directory.GetFiles(versionsDir, "*.nux", SearchOption.TopDirectoryOnly);
        if (nuxFiles.Length == 0)
        {
            // Fall back: look for any subdirectory
            string[] subDirs = Directory.GetDirectories(versionsDir);
            if (subDirs.Length > 0)
                return subDirs.OrderByDescending(d => d).First();
            return null;
        }

        // Parse all manifests and pick the highest revision (tie-break: alphabetically last name)
        NuxManifest? best = null;
        string?      bestFolder = null;

        foreach (string nuxFile in nuxFiles)
        {
            try
            {
                string text = File.ReadAllText(nuxFile);
                var manifest = JsonSerializer.Deserialize(text, AppJsonContext.Default.NuxManifest);
                if (manifest == null) continue;

                // The version folder has the same name as the .nux file (minus extension)
                string folderName = Path.GetFileNameWithoutExtension(nuxFile);
                string candidate  = Path.Combine(versionsDir, folderName);
                if (!Directory.Exists(candidate)) continue;

                if (best != null &&
                    manifest.Revision <= best.Revision &&
                    (manifest.Revision != best.Revision ||
                     string.Compare(manifest.Name, best.Name, StringComparison.OrdinalIgnoreCase) <= 0)) continue;
                best       = manifest;
                bestFolder = candidate;
            }
            catch { /* skip malformed manifests */ }
        }

        return bestFolder;
    }

    private static void ParseBlockstate(string blockName, string filePath)
    {
        string text = File.ReadAllText(filePath);
        var root    = JsonNode.Parse(text)?.AsObject();
        if (root == null) return;

        ParseBlockstate(blockName, root);
    }

    private static void ParseBlockstate(string blockName, JsonObject root, string packId = "")
    {

        var variantList = new List<BlockVariantEntry>();
        List<(JsonObject? When, BlockVariantEntry Variant)>? multipartParts = null;

        if (root["variants"] is JsonObject variantsObj)
        {
            foreach (var prop in variantsObj)
            {
                string variantKey = prop.Key; // e.g. "axis=y", "snowy=false", ""
                if (prop.Value != null)
                    ParseVariantToken(variantKey, prop.Value, variantList);
            }
        }
        else if (root["multipart"] is JsonArray multipartArr)
        {
            multipartParts = new();
            // Multipart blockstates (fences, glass panes, walls, redstone, etc.)
            // Each part has an "apply" field with a model (and optional rotation).
            // We collect all unique model+rotation combinations as individual variants
            // so the user can select any part to preview.
            var seen = new HashSet<string>();
            foreach (JsonNode? part in multipartArr)
            {
                if (part is not JsonObject partObj) continue;
                JsonNode? applyToken = partObj["apply"];
                if (applyToken == null) continue;

                // "apply" can be a single object or an array
                IEnumerable<JsonObject> applies = applyToken is JsonArray applyArr
                    ? applyArr.OfType<JsonObject>()
                    : applyToken is JsonObject applyObj ? new[] { applyObj } : Enumerable.Empty<JsonObject>();

                bool firstApply = true;
                foreach (JsonObject apply in applies)
                {
                    string model = apply["model"]?.GetValue<string>() ?? "";
                    if (string.IsNullOrEmpty(model)) continue;

                    int rx = apply["x"]?.GetValue<int>() ?? 0;
                    int ry = apply["y"]?.GetValue<int>() ?? 0;

                    // Derive a readable variant key from the model name + rotation
                    string modelShort = model.Contains(':') ? model[(model.IndexOf(':') + 1)..] : model;
                    if (modelShort.StartsWith("block/")) modelShort = modelShort["block/".Length..];
                    string dedupeKey = $"{model}|{rx}|{ry}";

                    string variantKey = modelShort;
                    if (rx != 0 || ry != 0)
                        variantKey += $" (x{rx} y{ry})";

                    string cemPath = GetCemPath(NormalizeModelPath(model));

                    var entry = new BlockVariantEntry
                    {
                        VariantKey = variantKey,
                        ModelPath  = model,
                        RotationX  = rx,
                        RotationY  = (360 - ry) % 360,
                        CemPath    = cemPath ?? ""
                    };

                    // An apply array contains alternatives, not simultaneous geometry.
                    // Keep one deterministic choice per part for imported terrain.
                    if (firstApply)
                    {
                        multipartParts.Add((partObj["when"] as JsonObject, entry));
                        firstApply = false;
                    }
                    if (seen.Add(dedupeKey))
                        variantList.Add(entry);
                }
            }

            // If no parts could be parsed, fall back to a named placeholder
            if (variantList.Count == 0)
            {
                variantList.Add(new BlockVariantEntry
                {
                    VariantKey = "default",
                    ModelPath  = "",
                    RotationX  = 0,
                    RotationY  = 0
                });
            }
        }

        var importVariants = variantList.ToList();

        // Merge (or replace) extra variants registered for this block.
        // These only apply to vanilla block keys.
        if (!blockName.Contains(':') && _extraVariants.TryGetValue(blockName, out var extras))
        {
            if (_replaceVariants.Contains(blockName))
                variantList = extras.ToList();
            else
            {
                variantList.AddRange(extras);
                importVariants.AddRange(extras.Where(v => v.TopHalf == null));
            }
        }

        // Compress two-block-tall variants (doors): pair lower+upper halves
        var compressed = CompressTwoBlockVariants(variantList);

        if (compressed.Count > 0)
        {
            if (multipartParts != null)
                _multipartParts[compressed] = multipartParts;
            else
                _importVariants[compressed] = importVariants;

            if (string.IsNullOrEmpty(packId))
                _variants[blockName] = compressed;
            else
                _externalVariants[(packId, blockName)] = compressed;
        }
    }

    /// <summary>
    /// Detects blockstate variant lists that use <c>half=lower</c> / <c>half=upper</c>
    /// (door-style two-block-tall blocks) and merges each lower variant with its
    /// matching upper variant.  The resulting list contains only the lower-half
    /// entries with <see cref="BlockVariantEntry.TopHalf"/> populated, keyed by
    /// a display name that omits the <c>half=</c> property.
    ///
    /// If no <c>half=</c> properties are found the original list is returned unchanged.
    /// </summary>
    private static List<BlockVariantEntry> CompressTwoBlockVariants(List<BlockVariantEntry> variants)
    {
        // Only compress when all variants carry a half= property
        bool hasHalf = variants.Any(v =>
            v.VariantKey.Contains("half=lower", StringComparison.OrdinalIgnoreCase) ||
            v.VariantKey.Contains("half=upper", StringComparison.OrdinalIgnoreCase));

        if (!hasHalf) return variants;

        // Separate into lower and upper buckets, keyed by the state without half=
        var lowers = new Dictionary<string, BlockVariantEntry>();
        var uppers = new Dictionary<string, BlockVariantEntry>();

        foreach (var v in variants)
        {
            string key = v.VariantKey;
            if (key.Contains("half=lower", StringComparison.OrdinalIgnoreCase))
            {
                string baseKey = StripHalfProperty(key);
                lowers[baseKey] = v;
            }
            else if (key.Contains("half=upper", StringComparison.OrdinalIgnoreCase))
            {
                string baseKey = StripHalfProperty(key);
                uppers[baseKey] = v;
            }
        }

        // Pair each lower with its matching upper
        var result = new List<BlockVariantEntry>();
        foreach (var (baseKey, lower) in lowers.OrderBy(k => k.Key))
        {
            uppers.TryGetValue(baseKey, out var upper);
            result.Add(new BlockVariantEntry
            {
                VariantKey  = baseKey,   // display name without half=
                StateKey    = StripHalfProperty(lower.StateKey ?? lower.VariantKey),
                ModelPath   = lower.ModelPath,
                RotationX   = lower.RotationX,
                RotationY   = lower.RotationY,
                CemPath     = lower.CemPath,
                TopHalf     = upper,
                PartOffsetY = 1f         // door upper half is 1 block above
            });
        }

        return result.Count > 0 ? result : variants;
    }

    /// <summary>
    /// Removes the <c>half=lower</c> or <c>half=upper</c> segment (and any
    /// trailing/leading comma) from a variant key string.
    /// </summary>
    private static string StripHalfProperty(string key)
    {
        // Remove ",half=lower", ",half=upper", "half=lower,", "half=upper,"
        string result = key;
        foreach (string pat in new[] { ",half=lower", ",half=upper", "half=lower,", "half=upper," })
            result = result.Replace(pat, "", StringComparison.OrdinalIgnoreCase);
        // If it was the only property, strip without comma
        result = result.Replace("half=lower", "", StringComparison.OrdinalIgnoreCase)
                       .Replace("half=upper", "", StringComparison.OrdinalIgnoreCase)
                       .Trim(',', ' ');
        return string.IsNullOrEmpty(result) ? "default" : result;
    }

    private static void ParseVariantToken(string variantKey, JsonNode token, List<BlockVariantEntry> list)
    {
        // A variant value can be a single object or an array of objects (random rotations)
        if (token is JsonArray arr)
        {
            // Multiple weighted variants — expose each as its own entry
            for (int i = 0; i < arr.Count; i++)
            {
                if (arr[i] is JsonObject obj)
                {
                    string suffix = arr.Count > 1 ? $" [{i}]" : "";
                    list.Add(ParseVariantObject(variantKey.Length > 0 ? variantKey + suffix : $"default{suffix}", obj, variantKey));
                }
            }
        }
        else if (token is JsonObject obj)
        {
            string displayKey = variantKey.Length > 0 ? variantKey : "default";
            list.Add(ParseVariantObject(displayKey, obj, variantKey));
        }
    }

    private static BlockVariantEntry ParseVariantObject(string key, JsonObject obj, string stateKey)
    {
        string model = obj["model"]?.GetValue<string>() ?? "";
        int    rx    = obj["x"]?.GetValue<int>() ?? 0;
        int    ry    = obj["y"]?.GetValue<int>() ?? 0;

        string cemPath = GetCemPath(NormalizeModelPath(model));

        return new BlockVariantEntry
        {
            VariantKey = key,
            StateKey   = stateKey,
            ModelPath  = model,
            RotationX  = rx,
            RotationY  = (360 - ry) % 360,
            CemPath    = cemPath ?? ""
        };
    }

    // ── Model resolution ──────────────────────────────────────────────────────

    private static ResolvedBlockModel? BuildResolvedModel(string modelPath, HashSet<string> visited, string packId, string sourceId)
    {
        if (!visited.Add(modelPath))
        {
            Console.WriteLine($"Circular parent reference: {modelPath}");
            return null;
        }

        JsonObject? raw = LoadRawModel(modelPath, packId, sourceId);
        if (raw == null) return null;

        // Recursively resolve parent first
        ResolvedBlockModel? parentResolved = null;
        if (raw["parent"] is JsonValue parentToken &&
            parentToken.TryGetValue(out string? parentValue))
        {
            string parentPath = NormalizeModelPath(parentValue ?? "").ToLowerInvariant();
            // Skip the built-in "builtin/generated" or "builtin/entity" parents
            if (!parentPath.StartsWith("builtin/") && !parentPath.Contains("builtin/"))
                parentResolved = BuildResolvedModel(parentPath, visited, packId, sourceId);
        }

        return ParseModelJson(raw, parentResolved);
    }

    internal static ResolvedBlockModel ParseModelJson(JsonObject raw, ResolvedBlockModel? parentResolved = null)
    {
        // Start from parent (or empty) then overlay this model's data
        var result = new ResolvedBlockModel();

        // Inherit parent texture size, then allow this model to override it
        if (parentResolved != null)
        {
            result.TextureSizeX = parentResolved.TextureSizeX;
            result.TextureSizeY = parentResolved.TextureSizeY;
            result.ForceTranslucent = parentResolved.ForceTranslucent;
        }

        // texture_size: [w, h] — present in models that use non-16×16 UV space
        if (raw["texture_size"] is JsonArray tsArr && tsArr.Count >= 2)
        {
            result.TextureSizeX = tsArr[0]!.GetValue<float>();
            result.TextureSizeY = tsArr[1]!.GetValue<float>();
        }

        // Copy parent textures
        if (parentResolved != null)
            foreach (var kvp in parentResolved.Textures)
                result.Textures[kvp.Key] = kvp.Value;

        // Copy parent elements (only if this model does not override them)
        bool hasOwnElements = raw["elements"] is JsonArray ea && ea.Count > 0;
        if (parentResolved != null && !hasOwnElements)
            foreach (var el in parentResolved.Elements)
                result.Elements.Add(el);

        // Override / add textures from this model
        if (raw["textures"] is JsonObject texObj)
        {
            foreach (var prop in texObj)
            {
                string slotName  = prop.Key;
                if (prop.Value is JsonValue slotToken &&
                    slotToken.TryGetValue(out string? slotValue) &&
                    slotValue != null)
                {
                    result.Textures[slotName] = slotValue;
                }
                else if (prop.Value is JsonObject descriptor)
                {
                    if (descriptor["sprite"] is JsonValue spriteToken &&
                        spriteToken.TryGetValue(out string? sprite) &&
                        !string.IsNullOrWhiteSpace(sprite))
                        result.Textures[slotName] = sprite;
                    else if (descriptor["texture"] is JsonValue textureToken &&
                             textureToken.TryGetValue(out string? texture) &&
                             !string.IsNullOrWhiteSpace(texture))
                        result.Textures[slotName] = texture;

                    if (descriptor["force_translucent"] is JsonValue forceToken &&
                        forceToken.TryGetValue(out bool forceTranslucent) && forceTranslucent)
                        result.ForceTranslucent = true;
                }
            }
        }

        // Resolve texture reference chains (e.g. "#all" → "block/grass")
        ResolveTextureRefs(result.Textures);

        // Parse own elements
        if (hasOwnElements && raw["elements"] is JsonArray elements)
        {
            foreach (JsonNode? elToken in elements)
            {
                if (elToken is not JsonObject elObj) continue;
                var element = ParseElement(elObj, result.Textures);
                if (element != null)
                    result.Elements.Add(element);
            }
        }

        return result;
    }

    private static void ResolveTextureRefs(Dictionary<string, string> textures)
    {
        // Each value may be "#slotName" → dereference until we get a concrete path.
        // Limit iterations to avoid infinite loops on malformed data.
        for (int pass = 0; pass < 8; pass++)
        {
            bool changed = false;
            foreach (var key in textures.Keys.ToList())
            {
                string value = textures[key];
                if (value.StartsWith('#'))
                {
                    string refKey = value[1..];
                    if (textures.TryGetValue(refKey, out string? resolved) && !resolved.StartsWith('#'))
                    {
                        textures[key] = resolved;
                        changed = true;
                    }
                }
            }
            if (!changed) break;
        }
    }

    private static BlockModelElement? ParseElement(JsonObject obj, Dictionary<string, string> textures)
    {
        var fromArr = JsonNodeToFloatArray(obj["from"]);
        var toArr   = JsonNodeToFloatArray(obj["to"]);
        if (fromArr == null || toArr == null || fromArr.Length < 3 || toArr.Length < 3)
            return null;

        var el = new BlockModelElement
        {
            From = fromArr,
            To   = toArr,
            LightEmission = obj["light_emission"]?.GetValue<int>() ?? -1,
        };

        // Optional element rotation
        if (obj["rotation"] is JsonObject rotObj)
        {
            el.Rotation = new ElementRotation
            {
                Origin  = JsonNodeToFloatArray(rotObj["origin"]) ?? new float[] { 8, 8, 8 },
                Axis    = rotObj["axis"]?.GetValue<string>() ?? "y",
                Angle   = rotObj["angle"]?.GetValue<float>() ?? 0f,
                Rescale = rotObj["rescale"]?.GetValue<bool>() ?? false
            };
        }

        // Faces
        if (obj["faces"] is JsonObject facesObj)
        {
            foreach (var faceProp in facesObj)
            {
                if (faceProp.Value is not JsonObject faceObj) continue;

                var face = new BlockModelFace
                {
                    Texture   = faceObj["texture"]?.GetValue<string>() ?? "",
                    Cullface  = faceObj["cullface"]?.GetValue<string>(),
                    TintIndex = faceObj["tintindex"]?.GetValue<int>() ?? -1,
                    Rotation  = faceObj["rotation"]?.GetValue<int>() ?? 0,
                    LightEmission = faceObj["light_emission"]?.GetValue<int>() ?? -1
                };

                if (faceObj["uv"] is JsonArray uvArr && uvArr.Count == 4)
                {
                    // UV values are always in 0–16 logical space regardless of texture_size.
                    // texture_size only describes the pixel resolution of the atlas texture
                    // and does not affect how UVs are interpreted here.
                    face.Uv = new float[]
                    {
                        uvArr[0]!.GetValue<float>(),
                        uvArr[1]!.GetValue<float>(),
                        uvArr[2]!.GetValue<float>(),
                        uvArr[3]!.GetValue<float>()
                    };
                }

                el.Faces[faceProp.Key] = face;
            }
        }

        return el;
    }

    /// <summary>Converts a JsonNode (expected to be a JsonArray of numbers) to float[].</summary>
    private static float[]? JsonNodeToFloatArray(JsonNode? node)
    {
        if (node is not JsonArray arr) return null;
        var result = new float[arr.Count];
        for (int i = 0; i < arr.Count; i++)
            result[i] = arr[i]?.GetValue<float>() ?? 0f;
        return result;
    }

    private static JsonObject? LoadRawModel(string normalizedPath, string packId, string sourceId)
    {
        var key = (packId, sourceId, normalizedPath);
        if (_rawModelCache.TryGetValue(key, out var cached))
            return cached;

        foreach (string selectedId in MinecraftDataLoader.GetResourcePackStack(packId))
        {
            if (!_externalModels.TryGetValue((selectedId, normalizedPath), out var selected) &&
                !(normalizedPath == "block/short_grass" &&
                  _externalModels.TryGetValue((selectedId, "block/grass"), out selected)))
                continue;
            _rawModelCache[key] = selected;
            return selected;
        }

        if (_externalModels.TryGetValue((sourceId, normalizedPath), out JsonObject? external) ||
            (normalizedPath == "block/short_grass" && _externalModels.TryGetValue((sourceId, "block/grass"), out external)) ||
            _modModels.TryGetValue(normalizedPath, out external))
        {
            _rawModelCache[key] = external;
            return external;
        }

        // Any remaining namespaced path is non-vanilla and was not found in external assets.
        if (normalizedPath.Contains(':'))
        {
            _rawModelCache[key] = null;
            return null;
        }

        // normalizedPath is like "block/grass_block" or "minecraft:block/grass_block"
        // Strip the "minecraft:" prefix if present
        string relativePath = normalizedPath;
        if (relativePath.StartsWith("minecraft:"))
            relativePath = relativePath["minecraft:".Length..];

        // models/<relativePath>.json
        string filePath = Path.Combine(VersionRoot, "models", relativePath + ".json");

        JsonObject? result = null;
        if (File.Exists(filePath))
        {
            try
            {
                string text = File.ReadAllText(filePath);
                result = JsonNode.Parse(text)?.AsObject();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to parse model '{filePath}': {ex.Message}");
            }
        }

        _rawModelCache[key] = result;
        return result;
    }

    /// <summary>
    /// Normalises a model reference to a consistently-formed path.
    /// Examples:
    ///   "minecraft:block/grass_block"       → "block/grass_block"
    ///   "biomesoplenty:block/algal_end_stone" → "biomesoplenty:block/algal_end_stone"
    ///   "block/grass_block"                 → "block/grass_block"
    ///   "#all"                         → "#all"   (texture ref, leave as-is)
    /// </summary>
    private static string NormalizeModelPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        // Keep texture refs as-is
        if (path.StartsWith('#')) return path;

        // Preserve non-minecraft namespaces so mod models resolve correctly.
        int colon = path.IndexOf(':');
        if (colon >= 0)
        {
            string ns = path[..colon];
            string rest = path[(colon + 1)..];
            return string.Equals(ns, "minecraft", StringComparison.OrdinalIgnoreCase) ? rest : $"{ns.ToLowerInvariant()}:{rest}";
        }

        return path;
    }

    // ── Texture key resolution ────────────────────────────────────────────────

    /// <summary>
    /// Given a resolved model and a face texture reference (e.g. "#side" or
    /// "block/grass_block_side"), returns the bare texture key suitable for
    /// lookup in <see cref="TerrainAtlas.Textures"/>.
    /// Returns null if it cannot be resolved.
    /// </summary>
    public static string? ResolveTextureKey(ResolvedBlockModel model, string textureRef)
    {
        string? reference = ResolveTextureReference(model, textureRef);
        if (reference == null) return null;
        string value = reference;

        // Split optional namespace (e.g. "minecraft:block/grass").
        string ns = "";
        int colon = value.IndexOf(':');
        if (colon >= 0)
        {
            ns = value[..colon].ToLowerInvariant();
            value = value[(colon + 1)..];
        }

        // "block/" textures are keyed by bare name in TerrainAtlas (e.g. "grass_block_top")
        if (value.StartsWith("block/"))
        {
            string tail = value["block/".Length..];
            if (!string.IsNullOrWhiteSpace(ns) && !string.Equals(ns, "minecraft", StringComparison.OrdinalIgnoreCase))
                return $"{ns}/block/{tail}";

            return tail;
        }

        // "entity/" textures are keyed by their full relative path.
        if (!string.IsNullOrWhiteSpace(ns) && !string.Equals(ns, "minecraft", StringComparison.OrdinalIgnoreCase))
            return $"{ns}/{value}";

        return value;
    }

    internal static string? ResolveTextureReference(ResolvedBlockModel model, string textureRef)
    {
        if (string.IsNullOrEmpty(textureRef)) return null;

        string value = textureRef;

        // Dereference # chains without truncating valid aliases; detect cycles.
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (value.StartsWith('#'))
        {
            string key = value[1..];
            if (!visited.Add(key) || !model.Textures.TryGetValue(key, out string? next) || string.IsNullOrEmpty(next))
                return null;
            value = next;
        }

        return value;
    }
}
