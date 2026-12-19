using System.Numerics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material.materials;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.world;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using NativeFileDialogSharp;
using Silk.NET.OpenGL;
using StbImageSharp;

namespace MineImatorSimplyRemade.core.ui.Panels;

// ── Atlas source enum ─────────────────────────────────────────────────────────

/// <summary>Which Minecraft texture atlas to source tiles from in the Items spawn tab.</summary>
public enum ItemAtlasSource
{
    ItemAtlas,
    BlockAtlas,
    LocalAtlas
}

/// <summary>
/// Four-column spawn menu (Categories | Objects | Variants | Preview) displayed as a
/// floating ImGui window.  Ported from the Nuxi reference project.
///
/// Usage
/// ─────
///  1. Create an instance and assign <see cref="Viewport"/> (the target viewport)
///     and <see cref="Gl"/> (the OpenGL context, inherited from <see cref="UiPanel"/>).
///  2. Call <see cref="Render"/> every frame from the main render loop.
///  3. Call <see cref="Toggle"/> (e.g. from a button handler) to open/close.
/// </summary>
public partial class SpawnMenu : UiPanel
{
    private const string SceneryLoadLabel = "Load schematic...";
    private const string WorldImportLabel = "Import from world...";
    public Action? ImportWorldRequested { get; set; }

    private static readonly string[] WoolColors =
    {
        "white", "orange", "magenta", "light_blue", "yellow", "lime", "pink", "gray",
        "light_gray", "cyan", "purple", "blue", "brown", "green", "red", "black"
    };

    // ── State ────────────────────────────────────────────────────────────────
    private bool _isOpen = false;
    private bool _placeWithCursor = true;

    public void SpawnWithCursor(Func<SceneObject?> spawn, SceneObject? existingObject = null)
    {
        if (Viewport == null) return;
        Viewport.CancelObjectPlacement();
        if (!_placeWithCursor)
        {
            spawn();
            return;
        }

        _isOpen = false;
        Viewport.RequestObjectPlacement(position =>
        {
            var obj = spawn();
            if (obj == null) return;
            CompletePlacement(obj, position);
        }, existingObject);
    }

    public void SpawnSchematicWithCursor(Func<SceneObject?> spawn, SceneObject? existingObject = null)
    {
        if (Viewport == null) return;
        Viewport.CancelObjectPlacement();
        if (!_placeWithCursor)
        {
            spawn();
            return;
        }

        _isOpen = false;
        Viewport.RequestObjectPlacementWithSurface((position, normal) =>
        {
            var obj = spawn();
            if (obj == null) return;
            vec3 placement = obj.SchematicDimensions is { } dimensions
                ? CalculateSchematicPlacementPosition(position, normal, dimensions)
                : obj.SchematicPlacementBoundsMin is { } boundsMin && obj.SchematicPlacementBoundsMax is { } boundsMax
                    ? CalculateSchematicPlacementPositionFromBounds(position, normal, boundsMin, boundsMax)
                    : position;
            CompletePlacement(obj, placement);
        }, existingObject);
    }

    public SceneObject? SpawnAtSurface(Func<SceneObject?> spawn, vec3 position, vec3 normal, bool alignSchematic = false)
    {
        if (Viewport == null) return null;

        var obj = spawn();
        if (obj == null) return null;

        vec3 placement = alignSchematic
            ? obj.SchematicDimensions is { } dimensions
                ? CalculateSchematicPlacementPosition(position, normal, dimensions)
                : obj.SchematicPlacementBoundsMin is { } boundsMin && obj.SchematicPlacementBoundsMax is { } boundsMax
                    ? CalculateSchematicPlacementPositionFromBounds(position, normal, boundsMin, boundsMax)
                    : position
            : position;
        CompletePlacement(obj, placement);
        return obj;
    }

    private void CompletePlacement(SceneObject obj, vec3 position)
    {
        obj.SetLocalPosition(position);
        if (obj is CameraSceneObject camera)
            camera.SyncCameraToTransform();
        SelectionManager.Instance?.ClearSelection();
        SelectionManager.Instance?.SelectObject(obj);
        core.project.ProjectManager.Instance.SetDirty(true);
    }

    internal static vec3 CalculateSchematicPlacementPosition(vec3 position, vec3 surfaceNormal, vec3 size)
    {
        float absX = MathF.Abs(surfaceNormal.x), absY = MathF.Abs(surfaceNormal.y), absZ = MathF.Abs(surfaceNormal.z);
        vec3 normal = absX + absY + absZ < 1e-6f
            ? vec3.UnitY
            : absX >= absY && absX >= absZ
                ? new vec3(MathF.Sign(surfaceNormal.x), 0, 0)
                : absY >= absZ
                    ? new vec3(0, MathF.Sign(surfaceNormal.y), 0)
                    : new vec3(0, 0, MathF.Sign(surfaceNormal.z));

        float CenterX(float coordinate) => MathF.Floor(coordinate + 0.5f);
        float CenterY(float coordinate) => MathF.Floor(coordinate) + 0.5f;
        var blockCenter = new vec3(
            CenterX(position.x - normal.x * 0.5f),
            CenterY(position.y - normal.y * 0.5f),
            CenterX(position.z - normal.z * 0.5f));
        vec3 sourceFace = blockCenter + normal * 0.5f;

        float centeredX = MathF.Floor(size.x * 0.5f) - (size.x - 1f) * 0.5f;
        float centeredY = MathF.Ceiling(size.y * 0.5f) - 0.5f;
        float centeredZ = MathF.Floor(size.z * 0.5f) - (size.z - 1f) * 0.5f;
        var targetFace = new vec3(
            normal.x > 0 ? -size.x * 0.5f : normal.x < 0 ? size.x * 0.5f : centeredX,
            normal.y > 0 ? 0f : normal.y < 0 ? size.y : centeredY,
            normal.z > 0 ? -size.z * 0.5f : normal.z < 0 ? size.z * 0.5f : centeredZ);
        return sourceFace - targetFace;
    }

    internal static vec3 CalculateSchematicPlacementPositionFromBounds(vec3 position, vec3 surfaceNormal,
        vec3 boundsMin, vec3 boundsMax)
    {
        float absX = MathF.Abs(surfaceNormal.x), absY = MathF.Abs(surfaceNormal.y), absZ = MathF.Abs(surfaceNormal.z);
        vec3 normal = absX + absY + absZ < 1e-6f
            ? vec3.UnitY
            : absX >= absY && absX >= absZ
                ? new vec3(MathF.Sign(surfaceNormal.x), 0, 0)
                : absY >= absZ
                    ? new vec3(0, MathF.Sign(surfaceNormal.y), 0)
                    : new vec3(0, 0, MathF.Sign(surfaceNormal.z));

        float CenterX(float coordinate) => MathF.Floor(coordinate + 0.5f);
        float CenterY(float coordinate) => MathF.Floor(coordinate) + 0.5f;
        var blockCenter = new vec3(
            CenterX(position.x - normal.x * 0.5f),
            CenterY(position.y - normal.y * 0.5f),
            CenterX(position.z - normal.z * 0.5f));
        vec3 sourceFace = blockCenter + normal * 0.5f;
        vec3 center = (boundsMin + boundsMax) * 0.5f;
        vec3 size = boundsMax - boundsMin;

        float GridOffset(float extent, bool vertical)
        {
            float blocks = MathF.Round(extent);
            if (blocks < 1f || MathF.Abs(extent - blocks) > 0.001f) return 0f;
            return vertical
                ? MathF.Ceiling(blocks * 0.5f) - 0.5f - blocks * 0.5f
                : MathF.Floor(blocks * 0.5f) - (blocks - 1f) * 0.5f;
        }

        var targetFace = new vec3(
            normal.x > 0 ? boundsMin.x : normal.x < 0 ? boundsMax.x : center.x + GridOffset(size.x, false),
            normal.y > 0 ? boundsMin.y : normal.y < 0 ? boundsMax.y : center.y + GridOffset(size.y, true),
            normal.z > 0 ? boundsMin.z : normal.z < 0 ? boundsMax.z : center.z + GridOffset(size.z, false));
        return sourceFace - targetFace;
    }

    // Retry-prompt state for schematic loads that fail on invalid/corrupt data.
    private string? _pendingSchematicRetryPath;
    private string  _pendingSchematicRetryResourcePackId = "";
    private string? _pendingSchematicRetryError;
    private string? _lastSchematicLoadError;
    private string? _objectImportError;

    private string _selectedCategory  = "Primitives";
    private int    _selectedObjectIndex  = -1;
    private int    _selectedVariantIndex = -1;
    private int _localizationRevision = -1;

    private string _searchQuery  = "";
    private string _searchBuffer = "";

    // ── Items category state ─────────────────────────────────────────────────

    /// <summary>Which atlas is currently selected in the Items tab.</summary>
    private ItemAtlasSource _itemAtlasSource = ItemAtlasSource.ItemAtlas;

    /// <summary>
    /// Currently selected tile key (e.g. <c>"3,2"</c>), or empty string for none.
    /// </summary>
    private string _selectedTileKey = "";

    /// <summary>When true (default) the spawned mesh is extruded; otherwise flat.</summary>
    private bool _item3DMode = true;
    private bool _itemBounce;
    private bool _itemSpin;
    private bool _itemFaceCamera;

    /// <summary>Search filter applied to the tile grid list.</summary>
    private string _itemSearchBuffer = "";
    private string _itemSearchQuery  = "";

    /// <summary>Counter used to generate unique custom-item keys.</summary>
    private int _customItemTextureCounter = 1;

    // Category → list of object names
    private readonly Dictionary<string, List<string>> _categories;

    // Variant data per-object (populated for Blocks when that system is added)
    private List<string> _currentVariants = new();

    // Particle spawner category state
    private string _particleLibrarySearchBuffer = "";
    private string _particleLibrarySearchQuery = "";
    private string _selectedParticleLibraryEntryId = "";
    private List<string>? _particlePresetFiles;

    private List<string> GetParticleSpawnerOptions()
    {
        _particlePresetFiles ??= ParticlePreset.EnumerateFiles(
            Path.Combine(AppContext.BaseDirectory, "data", "Particles")).ToList();
        return new[] { "Particle Spawner" }.Concat(_particlePresetFiles.Select(ParticlePresetLabel))
            .Where(name => string.IsNullOrEmpty(_searchQuery) || name.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static string ParticlePresetLabel(string path) =>
        Path.Combine(Path.GetFileName(Path.GetDirectoryName(path))!, Path.GetFileNameWithoutExtension(path));

    private string? SelectedParticlePresetPath
    {
        get
        {
            string? label = GetParticleSpawnerOptions().ElementAtOrDefault(_selectedObjectIndex);
            return _particlePresetFiles?.FirstOrDefault(path => ParticlePresetLabel(path) == label);
        }
    }

    // Custom-model history (in-memory; load/save not yet implemented)
    private readonly List<string>             _customModelHistory = new();
    private readonly Dictionary<string, string> _customModelPaths = new(); // displayName → full path
    private readonly Dictionary<string, ProjectSceneObjectEntry> _customArchivePreviews = new();

    // ── Owner reference ──────────────────────────────────────────────────────
    /// <summary>The viewport whose child list receives newly spawned objects.</summary>
    public Viewport? Viewport { get; set; }
    /// <summary>
    /// Optional project manager used to copy externally loaded schematics into
    /// the active project so scene save/load remains portable.
    /// </summary>
    public ProjectManager? ProjectManager { get; set; }
    /// <summary>
    /// Optional preferences panel reference to access spawn behavior preferences
    /// like CopyWorkCameraIntoNewCameras.
    /// </summary>
    public PreferencesPanel? PreferencesPanel { get; set; }

    // ── Window positioning ───────────────────────────────────────────────────
    private Vector2? _nextWindowPos;

    // ── Blocks category state ─────────────────────────────────────────────────

    /// <summary>Search filter applied to the blocks object list.</summary>
    private string _blockSearchBuffer = "";
    private string _blockSearchQuery  = "";

    /// <summary>
    /// Selected resource pack stack for block/schematic spawning, highest priority first.
    /// Empty means default (base game textures).
    /// </summary>
    private string _spawnResourcePackId = "";

    /// <summary>
    /// Selected source ID for block list filtering.
    /// Empty means default/vanilla block list.
    /// </summary>
    private string _spawnBlockSourceId = "";

    /// <summary>
    /// Selected source ID for item spawning.
    /// Empty means default/base atlas keys (non-external).
    /// </summary>
    private string _spawnItemSourceId = "";

    private readonly List<string> _availableResourcePackIds = new();
    private readonly List<string> _availableSceneryResourcePackIds = new();
    private readonly List<string> _availableSourceModIds = new();
    private readonly List<string> _availableItemSourceIds = new();

    // ── Characters category state ──────────────────────────────────────────────

    /// <summary>Search filter applied to the characters object list.</summary>
    private string _charSearchBuffer = "";
    private string _charSearchQuery  = "";

    /// <summary>
    /// Index into the selected character's <see cref="CharacterEntry.TextureVariants"/> list.
    /// -1 means no explicit selection (use the model's built-in default texture).
    /// </summary>
    private int _selectedCharTextureIndex = -1;

    /// <summary>
    /// Absolute path chosen by the user when the "Custom" texture variant is selected.
    /// Reset whenever the character selection changes.
    /// </summary>
    private string _customCharTexturePath = "";
    private string _skinUsername = "";
    private string? _skinDownloadError;
    private Task<string>? _skinDownloadTask;
    private int _characterSelectionRevision;
    private int _skinDownloadRevision;
    private CharacterEntry? _skinDownloadEntry;
    private readonly Dictionary<string, IReadOnlyList<ModelPartEntry>> _modelParts = new(StringComparer.OrdinalIgnoreCase);
    private List<CharacterEntry>? _modelPartCatalog;

    // ── Primitive texture state ──────────────────────────────────────────────────

    /// <summary>
    /// Absolute path to the selected texture for spawning textured primitives.
    /// Reset whenever the object selection changes away from textured primitives.
    /// </summary>
    private string _selectedPrimitiveTexturePath = "";

    /// <summary>
    /// Orientation used when spawning the Plane primitive.
    /// </summary>
    private PlaneOrientation _selectedPrimitivePlaneOrientation = PlaneOrientation.XY;

    /// <summary>
    /// Cube UV mode for textured cube spawning. False maps each face to the
    /// full texture; true uses a 3x2 cubemap unwrap.
    /// </summary>
    private bool _selectedPrimitiveCubeMapped = false;
    private bool _selectedPrimitiveSphereSmooth = true;
    private int _selectedPrimitiveSphereSegments = 32;
    private int _selectedPrimitiveSphereRings = 30;
    private int _selectedPrimitiveIcosphereSubdivision = 0;
    private float _selectedPrimitiveIcosphereMorph = 0f;
    private float _selectedPrimitiveTorusMajorRadius = 1f;
    private float _selectedPrimitiveTorusMinorRadius = 0.4f;
    private int _selectedPrimitiveRadialSegments = 32;
    private bool _selectedPrimitiveRadialSmooth = true;
    private bool _selectedPrimitiveRadialClosed = true;
    private bool _selectedPrimitiveRadialMapped = false;

    /// <summary>
    /// OpenGL texture ID for the currently selected primitive texture.
    /// 0 means no texture (use default material).
    /// </summary>
    private uint _selectedPrimitiveTextureId = 0;

    // ── Preview renderer ──────────────────────────────────────────────────────

    /// <summary>Off-screen FBO renderer that draws the preview column content.</summary>
    private PreviewRenderer? _previewRenderer;

    /// <summary>
    /// Meshes currently loaded for the preview.  Rebuilt whenever the selection
    /// key changes.  Disposed with the old meshes before rebuilding.
    /// </summary>
    private List<Mesh> _previewMeshes = new();

    /// <summary>
    /// When the selected category is "Characters" this holds the temporary
    /// <see cref="CharacterSceneObject"/> built purely for the preview FBO.
    /// Its meshes are disposed and it is recreated whenever the selection key changes.
    /// </summary>
    private SceneObject? _previewCharacter;

    /// <summary>
    /// Opaque string identifying the last selection rendered.  When it changes
    /// <see cref="_previewMeshes"/> is rebuilt.
    /// </summary>
    private string _previewKey = "";

    // ── Constructor ──────────────────────────────────────────────────────────
    public SpawnMenu()
    {
        _categories = new Dictionary<string, List<string>>
        {
            { "Camera",     new List<string> { "Camera" } },
            { "Light",      new List<string> { "Point Light", "Spot Light", "Fill Light", "Area Light" } },
            {
                "Primitives", new List<string>
                {
                    "Empty", "Cube", "Sphere", "Icosphere", "Torus", "Cylinder", "Cone", "Plane", "Text Mesh", "Path"
                }
            },
            // Items renders its own custom UI in the objects/variants columns.
            { "Items",        new List<string>() },
            // Blocks: populated from BlockRegistry at render time.
            { "Blocks",       new List<string>() },
            // Characters: populated from CharacterRegistry at render time.
            { "Characters",   new List<string>() },
            { "Equipment",    new List<string>() },
            { "Props",        new List<string>() },
            { "Model part",   new List<string>() },
            { "Particle Spawners", new List<string> { "Particle Spawner" } },
            { "Effects", new List<string> { "Lightning", "Ring / Portal", "Procedural Effect", "Fluid Simulation" } },
            { "Scenery",      new List<string> { SceneryLoadLabel, WorldImportLabel } },
            { "Custom Models", new List<string> { "Load..." } }
        };

        UpdateCustomModelsCategory();
        RefreshBlocksCategory();
        RefreshCharactersCategory();
        RefreshResourcePackOptions();
    }

    // ── Blocks category helpers ───────────────────────────────────────────────

    /// <summary>Rebuilds the Blocks category list from <see cref="BlockRegistry"/>.</summary>
    public void RefreshBlocksCategory()
    {
        _categories["Blocks"] = BlockRegistry.Blocks.ToList();
    }

    // ── Characters category helpers ────────────────────────────────────────────

    /// <summary>Rebuilds the Characters category list from <see cref="CharacterRegistry"/>.</summary>
    public void RefreshCharactersCategory()
    {
        _categories["Characters"] = CharacterRegistry.Characters
            .Select(c => c.Name)
            .ToList();
        _categories["Equipment"] = CharacterRegistry.Equipment.Select(entry => entry.Name).ToList();
        _categories["Props"] = CharacterRegistry.Props.Select(entry => entry.Name).ToList();
        _modelPartCatalog = null;
        _modelParts.Clear();
    }

    private bool IsModelCatalogCategory => _selectedCategory is "Characters" or "Equipment" or "Props" or "Model part";

    private IReadOnlyList<ModelPartEntry> GetModelParts(string path)
    {
        if (_modelParts.TryGetValue(path, out var parts)) return parts;
        try
        {
            parts = CharacterRegistry.GetModelParts(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _objectImportError = $"Failed to list model parts: {ex.Message}";
            Console.Error.WriteLine(_objectImportError);
            parts = [];
        }
        _modelParts[path] = parts;
        return parts;
    }

    private IReadOnlyList<CharacterEntry> ModelPartCatalog => _modelPartCatalog ??=
        CharacterRegistry.Characters.Concat(CharacterRegistry.Equipment).Concat(CharacterRegistry.Props)
            .Where(entry => GetModelParts(entry.FilePath).Count > 1 ||
                entry.TextureVariants.Any(variant => !string.IsNullOrEmpty(variant.ModelPath) &&
                    GetModelParts(variant.ModelPath).Count > 1))
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToList();

    private ModelPartEntry? SelectedModelPart
    {
        get
        {
            var entry = SelectedModelCatalog.ElementAtOrDefault(_selectedObjectIndex);
            if (entry == null) return null;
            var parts = GetModelParts(ResolveCharacterModelPath(entry));
            return parts.Count > 1 ? parts.ElementAtOrDefault(Math.Max(0, _selectedVariantIndex)) : null;
        }
    }

    private IReadOnlyList<CharacterEntry> SelectedModelCatalog => _selectedCategory switch
    {
        "Equipment" => CharacterRegistry.Equipment,
        "Props" => CharacterRegistry.Props,
        "Model part" => ModelPartCatalog,
        _ => CharacterRegistry.Characters
    };

    public void RefreshExternalAssetOptions()
    {
        RefreshBlocksCategory();
        RefreshResourcePackOptions();
    }

    private void RefreshResourcePackOptions()
    {
        _availableResourcePackIds.Clear();
        _availableResourcePackIds.Add("");

        foreach (string id in MinecraftDataLoader.GetAvailableResourcePackIds())
            _availableResourcePackIds.Add(id);

        _availableSceneryResourcePackIds.Clear();
        _availableSceneryResourcePackIds.Add("");

        foreach (string id in MinecraftDataLoader.GetAvailableStandaloneResourcePackIds())
            _availableSceneryResourcePackIds.Add(id);

        _availableSourceModIds.Clear();
        _availableSourceModIds.Add("");

        foreach (string id in MinecraftDataLoader.GetAvailableJavaModIds())
            _availableSourceModIds.Add(id);

        _availableItemSourceIds.Clear();
        _availableItemSourceIds.Add("");

        foreach (string id in MinecraftDataLoader.GetAvailableResourcePackIds())
            _availableItemSourceIds.Add(id);

        _spawnResourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(string.Join(';',
            MinecraftDataLoader.GetResourcePackStack(_spawnResourcePackId)
                .Where(id => _availableResourcePackIds.Contains(id, StringComparer.OrdinalIgnoreCase))));

        _spawnBlockSourceId = MinecraftDataLoader.NormalizeResourcePackId(_spawnBlockSourceId);
        if (!_availableSourceModIds.Contains(_spawnBlockSourceId, StringComparer.OrdinalIgnoreCase))
            _spawnBlockSourceId = "";

        _spawnItemSourceId = MinecraftDataLoader.NormalizeResourcePackId(_spawnItemSourceId);
        if (!_availableItemSourceIds.Contains(_spawnItemSourceId, StringComparer.OrdinalIgnoreCase))
            _spawnItemSourceId = "";

        if (_selectedCategory == "Blocks" && _selectedObjectIndex >= 0 &&
            _selectedObjectIndex < BlockRegistry.Blocks.Count)
        {
            OnBlockSelected(BlockRegistry.Blocks[_selectedObjectIndex]);
            if (_selectedVariantIndex >= _currentVariants.Count)
                _selectedVariantIndex = -1;
        }
    }

    private bool RenderResourcePackSelector(
        string idSuffix,
        ref string selectedSourceId,
        string label = "Resource Pack:",
        IReadOnlyList<string>? availableIds = null)
    {
        ImGui.TextUnformatted(Localization.DisplayText(label));
        ImGui.SetNextItemWidth(-1);

        bool changed = false;
        string normalizedSelected = MinecraftDataLoader.NormalizeResourcePackId(selectedSourceId);
        var options = availableIds ?? _availableResourcePackIds;

        int selectedIndex = 0;
        for (int i = 0; i < options.Count; i++)
        {
            if (!string.Equals(options[i], normalizedSelected, StringComparison.OrdinalIgnoreCase))
                continue;

            selectedIndex = i;
            break;
        }

        string selectedLabel = selectedIndex == 0
            ? Localization.T("text.common.default")
            : options[selectedIndex];

        if (ImGui.BeginCombo($"##resourcePack{idSuffix}", selectedLabel))
        {
            for (int i = 0; i < options.Count; i++)
            {
                string value = options[i];
                string optionLabel = i == 0 ? Localization.Label("text.common.default", "Default") : value;
                bool selected = i == selectedIndex;

                if (ImGui.Selectable(optionLabel, selected))
                {
                    selectedSourceId = value;
                    changed = true;
                }

                if (selected)
                    ImGui.SetItemDefaultFocus();
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    // ── Public API ───────────────────────────────────────────────────────────

    /// <summary>
    /// Toggles the spawn menu open or closed.  When opening, the window is
    /// positioned so its top-left corner is at <paramref name="screenPos"/>.
    /// Pass the bottom of the button that triggered it.
    /// If <paramref name="screenPos"/> is null the window is centred on screen.
    /// </summary>
    public void Toggle(Vector2? screenPos = null)
    {
        Viewport?.CancelObjectPlacement();
        if (_isOpen)
        {
            _isOpen = false;
            return;
        }

        RefreshResourcePackOptions();
        _isOpen       = true;
        _nextWindowPos = screenPos;
    }

    public override unsafe void Render()
    {
        if (!_isOpen)
        {
            _armorEditorVisible = false;
            _bannerEditorVisible = false;
        }
        if (!_armorEditorVisible) DisposeArmorEditorPreview();
        if (!_bannerEditorVisible) DisposeBannerPatternEditorPreview();
        CompleteSkinDownload();
        // Rendered every frame regardless of _isOpen so a schematic load
        // failure triggered from the content browser or elsewhere can still
        // prompt the user, even if the spawn menu window itself isn't shown.
        RenderSchematicLoadRetryDialog();
        string objectImportTitle = Localization.Label("text.panel.spawn.object_import", "Object Import");
        if (_objectImportError != null)
            ImGui.OpenPopup(objectImportTitle);
        bool importErrorOpen = true;
        if (ImGui.BeginPopupModal(objectImportTitle, ref importErrorOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 420f * UiTheme.Scale);
            UiText.Wrapped(Localization.Format("text.panel.spawn.object_import_failed", _objectImportError));
            ImGui.PopTextWrapPos();
            if (ImGui.Button(Localization.Label("text.window.main.close", "Close")))
            {
                _objectImportError = null;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
        if (!importErrorOpen) _objectImportError = null;

        if (!_isOpen) return;

        if (_localizationRevision != Localization.Revision)
        {
            _localizationRevision = Localization.Revision;
            // Translated search results may reorder the index-based selection.
            if (!string.IsNullOrEmpty(_searchQuery) &&
                _selectedCategory is "Camera" or "Light" or "Primitives" or "Scenery" or "Particle Spawners" or "Effects" or "Custom Models")
            {
                _selectedObjectIndex = -1;
                _selectedVariantIndex = -1;
            }
        }

        ImGuiViewportPtr mainViewport = ImGui.GetMainViewport();
        Vector2 workPos = mainViewport.WorkPos;
        Vector2 workSize = mainViewport.WorkSize;
        const float spawnMenuWidth = 1150f;
        const float spawnMenuHeight = 440f;

        if (_nextWindowPos.HasValue)
        {
            // Clamp to the active viewport work rect so monitor moves don't snap
            // the menu back to the primary display.
            float minX = workPos.X;
            float minY = workPos.Y;
            float maxX = workPos.X + Math.Max(0f, workSize.X - spawnMenuWidth);
            float maxY = workPos.Y + Math.Max(0f, workSize.Y - spawnMenuHeight);
            float wx = Math.Clamp(_nextWindowPos.Value.X, minX, maxX);
            float wy = Math.Clamp(_nextWindowPos.Value.Y, minY, maxY);
            ImGui.SetNextWindowPos(new Vector2(wx, wy), ImGuiCond.Always);
            _nextWindowPos = null; // only force position on the first frame
        }
        else
        {
            // Centre in the current viewport work area.
            ImGui.SetNextWindowPos(
                new Vector2(workPos.X + workSize.X * 0.5f, workPos.Y + workSize.Y * 0.5f),
                ImGuiCond.Appearing,
                new Vector2(0.5f, 0.5f));
        }

        ImGui.SetNextWindowSize(new Vector2(spawnMenuWidth, spawnMenuHeight), ImGuiCond.Appearing);
        ImGui.SetNextWindowViewport(mainViewport.ID);

        // Update the off-screen 3-D preview before the window draws
        UpdatePreview(Mesh.DeltaTime);

        if (ImGui.Begin(Localization.Label("text.common.spawn_menu", "Spawn Menu##SpawnMenuWindow"), ref _isOpen))
        {
            RenderSearchBar();
            ImGui.Separator();
            RenderMainColumns();
            ImGui.Separator();
            RenderBottomBar();
            RenderArmorEditor();
            RenderBannerPatternEditor();
        }

        ImGui.End();
    }

    // ── Private rendering helpers ────────────────────────────────────────────

    private void RenderSearchBar()
    {
        ImGui.TextUnformatted(Localization.T("text.panel.spawn.search"));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-80);
        if (ImGui.InputText("##search", ref _searchBuffer, 256))
        {
            _searchQuery         = _searchBuffer;
            _selectedObjectIndex  = -1;
            _selectedVariantIndex = -1;
        }

        ImGui.SameLine();
        if (ImGui.Button(Localization.Label("text.common.clear", "Clear")))
        {
            _searchBuffer        = "";
            _searchQuery         = "";
            _selectedObjectIndex  = -1;
            _selectedVariantIndex = -1;
        }
    }

    // ── Preview mesh management ───────────────────────────────────────────────

    /// <summary>
    /// Ensures the <see cref="PreviewRenderer"/> is created and initialised,
    /// computes the current selection key, rebuilds <see cref="_previewMeshes"/>
    /// when the selection has changed, and renders them into the preview FBO.
    /// Must be called each frame <em>before</em> the ImGui column that displays
    /// the result, so the FBO texture is ready for <c>ImGui.Image</c>.
    /// </summary>
    private void UpdatePreview(double deltaTime)
    {
        if (Gl == null) return;

        // Lazy-init the renderer
        if (_previewRenderer == null)
        {
            _previewRenderer = new PreviewRenderer(Gl);
            _previewRenderer.Initialize();
        }

        // Compute a key that uniquely identifies what should be previewed
        string newKey = ComputePreviewKey();

        if (newKey != _previewKey)
        {
            _previewKey = newKey;

            // Dispose old preview meshes
            foreach (var m in _previewMeshes) m.Dispose();
            _previewMeshes.Clear();

            // Dispose old preview character meshes
            DisposePreviewCharacter();

            // Build fresh meshes for the new selection
            if (!string.IsNullOrEmpty(newKey))
            {
                try
                {
                    _previewMeshes = BuildPreviewMeshes();
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    _objectImportError = $"Failed to load model preview: {ex.Message}";
                    Console.Error.WriteLine(_objectImportError);
                }
            }

            // Tune camera distance to fit the object type
            _previewRenderer.Distance = GetPreviewDistance();
            _previewRenderer.Yaw      = 0.75f;
            _previewRenderer.Pitch    = 0.35f;
        }

        // Render into FBO every frame (so auto-rotation plays)
        _previewRenderer.Render(_previewMeshes, _previewKey, deltaTime, sceneRoot: _previewCharacter,
            centerMeshes: _selectedCategory is "Blocks" or "Effects" or "Characters" or "Equipment" or "Props" or "Model part" or "Custom Models",
            isolatedLighting: true);
    }

    /// <summary>Returns a string that uniquely identifies the current selection.</summary>
    private string ComputePreviewKey()
    {
        if (_selectedCategory == "Custom Models")
        {
            var filtered = GetFilteredObjects();
            return _selectedObjectIndex >= 0 && _selectedObjectIndex < filtered.Count &&
                   _customModelPaths.TryGetValue(filtered[_selectedObjectIndex], out string? path)
                ? $"custom:{path}" : "";
        }
        return _selectedCategory switch
        {
            "Items"  => string.IsNullOrEmpty(_selectedTileKey) ? ""
                        : $"item:{(int)_itemAtlasSource}:{_selectedTileKey}:{_item3DMode}",
            "Blocks" => _selectedObjectIndex < 0 ||
                        _selectedObjectIndex >= BlockRegistry.Blocks.Count ? "" :
                        $"block:{BlockRegistry.Blocks[_selectedObjectIndex]}:" +
                        $"{(_selectedVariantIndex >= 0 ? _selectedVariantIndex : 0)}:" +
                        $"rp:{MinecraftDataLoader.NormalizeResourcePackStack(_spawnResourcePackId)}",
            "Characters" or "Equipment" or "Props" or "Model part" => _selectedObjectIndex < 0 ||
                            _selectedObjectIndex >= SelectedModelCatalog.Count ? "" :
                            $"char:{SelectedModelCatalog[_selectedObjectIndex].FilePath}" +
                            $":{_selectedCharTextureIndex}:{_customCharTexturePath}:{_selectedCategory}:{_selectedVariantIndex}",
            "Primitives" => _selectedObjectIndex < 0 ? "" :
                            $"primitive:{GetFilteredObjects().ElementAtOrDefault(_selectedObjectIndex) ?? ""}:" +
                            $"{_selectedPrimitivePlaneOrientation}:{_selectedPrimitiveCubeMapped}:" +
                            $"{_selectedPrimitiveSphereSegments}:{_selectedPrimitiveSphereRings}:{_selectedPrimitiveSphereSmooth}:" +
                            $"{_selectedPrimitiveIcosphereSubdivision}:{_selectedPrimitiveIcosphereMorph}:" +
                            $"{_selectedPrimitiveTorusMajorRadius}:{_selectedPrimitiveTorusMinorRadius}:" +
                            $"{_selectedPrimitiveRadialSegments}:{_selectedPrimitiveRadialSmooth}:{_selectedPrimitiveRadialClosed}:{_selectedPrimitiveRadialMapped}:" +
                            $"{_selectedPrimitiveTextureId}:{_selectedPrimitiveTexturePath}",
            _ => _selectedObjectIndex < 0 ? "" :
                  $"std:{_selectedCategory}:{GetFilteredObjects().ElementAtOrDefault(_selectedObjectIndex) ?? ""}:" +
                  $"rp:{(_selectedCategory == "Scenery" ? MinecraftDataLoader.NormalizeResourcePackStack(_spawnResourcePackId) : "")}"
        };
    }

    /// <summary>Returns a camera distance appropriate for the selected object type.</summary>
    private float GetPreviewDistance()
    {
        return _selectedCategory switch
        {
            "Blocks"     => 2.2f,
            "Items"      => 2.2f,
            "Camera"     => 3.5f,
            "Primitives" => 2.2f,
            "Effects" => 5f,
            "Characters" or "Equipment" or "Props" or "Model part" => 3.5f,
            _            => 2.5f
        };
    }

    /// <summary>
    /// Builds and returns GL meshes for the currently selected item.
    /// Hierarchical models are stored in <see cref="_previewCharacter"/> instead of the flat mesh list.
    /// </summary>
    private List<Mesh> BuildPreviewMeshes()
    {
        if (Gl == null) return new List<Mesh>();

        switch (_selectedCategory)
        {
            case "Items":
            {
                if (string.IsNullOrEmpty(_selectedTileKey)) return new List<Mesh>();

                uint tileTexId = 0;
                byte[]? tilePixels = null;
                int tileSize;
                int tileWidth;
                int tileHeight;

                if (_itemAtlasSource == ItemAtlasSource.ItemAtlas)
                {
                    ItemsAtlas.Textures.TryGetValue(_selectedTileKey, out tileTexId);
                    ItemsAtlas.TilePixels.TryGetValue(_selectedTileKey, out tilePixels);
                    ItemsAtlas.TryGetTileDimensions(_selectedTileKey, out tileWidth, out tileHeight);
                    tileSize = Math.Max(tileWidth, tileHeight);
                }
                else
                {
                    TerrainAtlas.Textures.TryGetValue(_selectedTileKey, out tileTexId);
                    TerrainAtlas.TilePixels.TryGetValue(_selectedTileKey, out tilePixels);
                    tileWidth = TerrainAtlas.TileSize;
                    tileHeight = TerrainAtlas.TileSize;
                    tileSize = InferTileSizeFromPixels(tilePixels, TerrainAtlas.TileSize);
                }

                if (tileTexId == 0 || tilePixels == null) return new List<Mesh>();

                var mesh = new ExtrudedItemMesh(
                    Gl, tileTexId, tilePixels,
                    is3D: _item3DMode, tileSize: tileSize, tileWidth: tileWidth, tileHeight: tileHeight,
                    extrudeDepth: 1f / 16f);
                mesh.MinecraftTextureKey = _selectedTileKey;
                mesh.MinecraftItemTexture = _itemAtlasSource == ItemAtlasSource.ItemAtlas;
                return new List<Mesh> { mesh };
            }

            case "Blocks":
            {
                if (_selectedObjectIndex < 0 ||
                    _selectedObjectIndex >= BlockRegistry.Blocks.Count)
                    return new List<Mesh>();

                string blockName = BlockRegistry.Blocks[_selectedObjectIndex];
                if (GetBlockBannerModel(blockName) is { } bannerModel)
                {
                    _previewCharacter = BuildBlockBanner(blockName, bannerModel);
                    return new List<Mesh>();
                }

                int variantIdx   = _selectedVariantIndex >= 0 ? _selectedVariantIndex : 0;
                var variants     = GetSpawnBlockVariants(blockName);
                if (variants.Count == 0) return new List<Mesh>();
                if (variantIdx >= variants.Count) variantIdx = 0;

                var variant  = variants[variantIdx];
                var meshes   = new List<Mesh>();

                AppendBlockMeshesForPreview(meshes, variant, blockName);
                if (variant.TopHalf != null)
                {
                    var topMeshes = new List<Mesh>();
                    AppendBlockMeshesForPreview(topMeshes, variant.TopHalf, blockName);
                    vec3 topShift = new vec3(
                        variant.PartOffsetX,
                        variant.PartOffsetY,
                        variant.PartOffsetZ);
                    foreach (var m in topMeshes)
                    {
                        for (int i = 0; i < m.Vertices.Count; i++)
                            m.Vertices[i] += topShift;
                        m.Upload();
                    }
                    meshes.AddRange(topMeshes);
                }
                return meshes;
            }

            case "Effects":
            {
                var filtered = GetFilteredObjects();
                if (_selectedObjectIndex < 0 || _selectedObjectIndex >= filtered.Count)
                    return new List<Mesh>();
                if (filtered[_selectedObjectIndex] == "Fluid Simulation")
                {
                    var fluid = new FluidSceneObject();
                    fluid.AddMesh(new Mesh(Gl));
                    fluid.EvaluateGeometry(0f);
                    fluid.ApplyMaterialSettingsToMeshes();
                    return fluid.Visuals.ToList();
                }
                var effect = new ProceduralEffectSceneObject
                {
                    Settings = filtered[_selectedObjectIndex] == "Ring / Portal"
                        ? ProceduralEffectSettings.Portal : ProceduralEffectSettings.Lightning
                };
                effect.AddMesh(new Mesh(Gl));
                effect.EvaluateGeometry(0f);
                effect.ApplyMaterialSettingsToMeshes();
                return effect.Visuals.ToList();
            }

            case "Primitives":
            {
                var filtered = GetFilteredObjects();
                if (_selectedObjectIndex < 0 || _selectedObjectIndex >= filtered.Count)
                    return new List<Mesh>();

                string name = filtered[_selectedObjectIndex];
                if (name == "Empty") return new List<Mesh>();
                if (name == "Path")
                {
                    var path = CreateDefaultPath("Path");
                    path.Settings = path.Settings with { Shape = PathShape.Tube, Radius = 0.04f };
                    path.AddMesh(new Mesh(Gl));
                    path.EvaluateGeometry();
                    path.ApplyMaterialSettingsToMeshes();
                    return path.Visuals.ToList();
                }
                if (name == "Text Mesh")
                {
                    var text = new SceneObject { ObjectType = name, SpawnCategory = "Primitives" };
                    TextMeshFactory.Rebuild(text, Gl);
                    return text.Visuals.ToList();
                }

                Mesh mesh = name switch
                {
                    "Cube" => new CubeMesh(Gl, _selectedPrimitiveCubeMapped),
                    "Sphere" => new SphereMesh(Gl, 0.5f, _selectedPrimitiveSphereSegments,
                        _selectedPrimitiveSphereRings, _selectedPrimitiveSphereSmooth),
                    "Icosphere" => new IcosphereMesh(Gl, 0.5f, _selectedPrimitiveIcosphereSubdivision,
                        _selectedPrimitiveSphereSmooth, _selectedPrimitiveIcosphereMorph),
                    "Torus" => new TorusMesh(Gl, 0.5f, _selectedPrimitiveRadialSegments,
                        _selectedPrimitiveRadialSmooth, _selectedPrimitiveTorusMajorRadius,
                        _selectedPrimitiveTorusMinorRadius),
                    "Cylinder" => new CylinderMesh(Gl, _selectedPrimitiveRadialSegments,
                        _selectedPrimitiveRadialSmooth, _selectedPrimitiveRadialClosed, _selectedPrimitiveRadialMapped),
                    "Cone" => new ConeMesh(Gl, _selectedPrimitiveRadialSegments,
                        _selectedPrimitiveRadialSmooth, _selectedPrimitiveRadialClosed, _selectedPrimitiveRadialMapped),
                    "Plane" => new PlaneMesh(Gl, 1f, 1f, _selectedPrimitivePlaneOrientation),
                    _ => throw new InvalidOperationException($"Unsupported primitive: {name}")
                };
                mesh.DoubleSided = name == "Plane";
                if ((name is "Cube" or "Sphere" or "Icosphere" or "Torus" or "Cylinder" or "Cone" or "Plane") &&
                    _selectedPrimitiveTextureId != 0)
                {
                    mesh.TextureId = _selectedPrimitiveTextureId;
                    if (mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is StandardMaterial material)
                        material.AlbedoColor = new vec4(1f, 1f, 1f, 1f);
                }
                return new List<Mesh> { mesh };
            }

            case "Custom Models":
            {
                var filtered = GetFilteredObjects();
                if (_selectedObjectIndex < 0 || _selectedObjectIndex >= filtered.Count ||
                    !_customModelPaths.TryGetValue(filtered[_selectedObjectIndex], out string? path))
                    return new List<Mesh>();

                if (Path.GetExtension(path).Equals(".nxObj", StringComparison.OrdinalIgnoreCase))
                {
                    _previewCharacter = NxObjectArchive.CreatePreview(_customArchivePreviews[path], this);
                }
                else if (Path.GetExtension(path).Equals(".miobject", StringComparison.OrdinalIgnoreCase) ||
                         Path.GetExtension(path).Equals(".miproject", StringComparison.OrdinalIgnoreCase))
                    _previewCharacter = SpawnMineImatorObject(path, importBackground: false);
                else if (Path.GetExtension(path).Equals(".mimodel", StringComparison.OrdinalIgnoreCase))
                    _previewCharacter = SpawnMineImatorModel(path);
                else if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
                    _previewCharacter = LoadCustomBlockModel(path);
                else
                    _previewCharacter = AssimpModelLoader.Load(Gl, path);

                if (_previewCharacter == null)
                {
                    _objectImportError = $"Failed to load model preview: {path}";
                    Console.Error.WriteLine(_objectImportError);
                }
                return new List<Mesh>();
            }

            case "Characters":
            case "Equipment":
            case "Props":
            case "Model part":
            {
                if (_selectedObjectIndex < 0 ||
                    _selectedObjectIndex >= SelectedModelCatalog.Count)
                    return new List<Mesh>();

                var entry = SelectedModelCatalog[_selectedObjectIndex];
                if (string.IsNullOrEmpty(entry.FilePath)) return new List<Mesh>();
                var selectedPart = _selectedCategory == "Model part" ? SelectedModelPart : null;
                if (_selectedCategory == "Model part" && selectedPart == null) return new List<Mesh>();

                string modelPath = ResolveCharacterModelPath(entry);
                string ext = Path.GetExtension(modelPath).ToLowerInvariant();

                SceneObject? character;

                if (ext == ".mimodel")
                {
                    // Mine Imator native format — load via MineImatorLoader.
                    string? textureOverridePath = ResolveCharacterTextureOverride(entry);

                    var loader = MineImatorLoader.Instance;
                    var model  = loader.LoadModel(modelPath);
                    if (model == null) return new List<Mesh>();

                    var miChar = loader.CreateCharacterFromModel(model);
                    if (miChar == null) return new List<Mesh>();

                    // Apply texture variant if one was selected.
                    if (!string.IsNullOrEmpty(textureOverridePath) && File.Exists(textureOverridePath))
                    {
                        uint overrideTexId = loader.LoadTextureFromFile(textureOverridePath, makeSquare: true);
                        if (overrideTexId != 0)
                            MineImatorLoader.ApplyTextureOverrideToScene(miChar, overrideTexId, model.GetTexture());
                    }

                    character = miChar;
                }
                else
                {
                    // Binary / standard 3-D format (.glb, .gltf, .fbx, .obj, …) — use Assimp.
                    if (Gl == null) return new List<Mesh>();
                    character = AssimpModelLoader.Load(Gl, modelPath);
                    if (character == null) return new List<Mesh>();

                    // Apply the selected texture variant, same as the .mimodel branch above —
                    // Assimp always loads whatever texture is embedded/referenced by the
                    // model's own material, so the override must be stomped on afterwards.
                    string? textureOverridePath = ResolveCharacterTextureOverride(entry);
                    if (!string.IsNullOrEmpty(textureOverridePath) && File.Exists(textureOverridePath))
                    {
                        uint overrideTexId = MineImatorLoader.Instance.LoadTextureFromFile(textureOverridePath);
                        if (overrideTexId != 0)
                            ApplyTextureOverrideToCharacter(character, overrideTexId);
                    }
                }

                // Store the hierarchy so PreviewRenderer can render it with proper world matrices.
                _previewCharacter = selectedPart == null ? character :
                    ExtractModelPart(character, selectedPart.SourceNodePath);

                // Return an empty flat mesh list; the renderer will walk the hierarchy.
                return new List<Mesh>();
            }

            default:
                return new List<Mesh>();
        }
    }

    private string ResolveCharacterModelPath(CharacterEntry entry)
    {
        int index = _selectedCharTextureIndex >= 0 && _selectedCharTextureIndex < entry.TextureVariants.Count
            ? _selectedCharTextureIndex : 0;
        return entry.TextureVariants.Count > 0 && !string.IsNullOrEmpty(entry.TextureVariants[index].ModelPath)
            ? entry.TextureVariants[index].ModelPath : entry.FilePath;
    }

    /// <summary>
    /// Resolves the texture override path for the currently selected character variant.
    /// Returns null when no override should be applied (use the model's built-in default).
    /// </summary>
    private string? ResolveCharacterTextureOverride(CharacterEntry entry)
    {
        if (_selectedCharTextureIndex < 0 ||
            _selectedCharTextureIndex >= entry.TextureVariants.Count)
            return null;

        var variant = entry.TextureVariants[_selectedCharTextureIndex];
        if (variant.IsCustom)
            return string.IsNullOrEmpty(_customCharTexturePath) ? null : _customCharTexturePath;

        return string.IsNullOrEmpty(variant.FilePath) ? null : variant.FilePath;
    }

    /// <summary>
    /// Disposes all meshes attached to <see cref="_previewCharacter"/> and clears it.
    /// </summary>
    private void DisposePreviewCharacter()
    {
        if (_previewCharacter == null) return;

        foreach (var mesh in _previewCharacter.GetMeshInstancesRecursively())
            mesh.Dispose();

        _previewCharacter = null;
    }

    /// <summary>
    /// Builds block meshes from a <see cref="BlockVariantEntry"/> and appends them
    /// to <paramref name="meshes"/>.  Mirrors <see cref="AddBlockMeshes"/> but does
    /// not attach anything to a SceneObject.
    /// </summary>
    private void AppendBlockMeshesForPreview(List<Mesh> meshes, BlockVariantEntry variant, string blockName = "",
        Func<MinecraftModelMesh.ModelFace, bool>? terrainFace = null)
    {
        if (Gl == null) return;

        string textureSourceId = GetEffectiveBlockTextureSourceId(blockName);

        ResolvedBlockModel? resolved = null;
        if (!string.IsNullOrEmpty(variant.ModelPath))
            resolved = BlockRegistry.ResolveModel(variant.ModelPath, _spawnResourcePackId, blockName);

        List<Mesh> built;
        if (MobHeadBlockMesh.GetModelName(blockName) != null)
            built = MobHeadBlockMesh.Build(Gl, blockName, variant, textureSourceId);
        else if (!string.IsNullOrEmpty(variant.CemPath))
        {
            built = CemLoader.Load(Gl, variant.CemPath, BlockRegistry.VersionRoot, textureSourceId);
            PreserveAtlasTextureKeys(built);
        }
        else if (resolved != null)
            built = MinecraftModelMesh.Build(Gl, resolved, variant.RotationX, variant.RotationY, textureSourceId, blockName,
                1, 1, 1, null, terrainFace);
        else
            built = new List<Mesh>
            {
                MinecraftModelMesh.BuildTexturedFallbackCube(Gl, null, blockNameHint: blockName, resourcePackId: textureSourceId)
            };

        ApplyVariantRotationToCemMeshes(built, variant);

        meshes.AddRange(built);
    }

    private static void PreserveAtlasTextureKeys(List<Mesh> meshes)
    {
        // CEM only exposes handles. Recover known atlas identities once per build,
        // never while appending vertices, and leave ambiguous handles unidentified.
        var keysByTexture = new Dictionary<uint, string>();
        foreach (var (key, textureId) in TerrainAtlas.Textures)
        {
            if (textureId == 0) continue;
            if (!keysByTexture.TryAdd(textureId, key))
                keysByTexture[textureId] = "";
        }

        foreach (var mesh in meshes)
            if (mesh.MinecraftTextureKey.Length == 0 && keysByTexture.TryGetValue(mesh.TextureId, out string? key))
                mesh.MinecraftTextureKey = key;
    }

    private static void ApplyVariantRotationToCemMeshes(List<Mesh> meshes, BlockVariantEntry variant)
    {
        if (string.IsNullOrEmpty(variant.CemPath))
            return;

        int turnsX = NormalizeQuarterTurns(variant.RotationX);
        int turnsY = NormalizeQuarterTurns(variant.RotationY);
        if (turnsX == 0 && turnsY == 0)
            return;

        bool hasAnyVertex = false;
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float minZ = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        float maxZ = float.MinValue;

        foreach (var mesh in meshes)
        {
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                hasAnyVertex = true;
                var v = mesh.Vertices[i];
                if (v.x < minX) minX = v.x;
                if (v.y < minY) minY = v.y;
                if (v.z < minZ) minZ = v.z;
                if (v.x > maxX) maxX = v.x;
                if (v.y > maxY) maxY = v.y;
                if (v.z > maxZ) maxZ = v.z;
            }
        }

        if (!hasAnyVertex)
            return;

        var pivot = new vec3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f);

        foreach (var mesh in meshes)
        {
            for (int i = 0; i < mesh.Vertices.Count; i++)
            {
                vec3 v = mesh.Vertices[i] - pivot;
                v = RotateQuarterTurnsX(v, turnsX);
                v = RotateQuarterTurnsY(v, turnsY);
                mesh.Vertices[i] = v + pivot;

                if (i < mesh.Normals.Count)
                {
                    vec3 n = mesh.Normals[i];
                    n = RotateQuarterTurnsX(n, turnsX);
                    n = RotateQuarterTurnsY(n, turnsY);
                    mesh.Normals[i] = n;
                }
            }

            mesh.Upload();
        }
    }

    private static int NormalizeQuarterTurns(int degrees)
    {
        int normalized = ((degrees % 360) + 360) % 360;
        return normalized / 90;
    }

    private static vec3 RotateQuarterTurnsX(vec3 v, int turns)
    {
        return turns switch
        {
            1 => new vec3(v.x, -v.z, v.y),
            2 => new vec3(v.x, -v.y, -v.z),
            3 => new vec3(v.x, v.z, -v.y),
            _ => v
        };
    }

    private static vec3 RotateQuarterTurnsY(vec3 v, int turns)
    {
        return turns switch
        {
            1 => new vec3(v.z, v.y, -v.x),
            2 => new vec3(-v.x, v.y, -v.z),
            3 => new vec3(-v.z, v.y, v.x),
            _ => v
        };
    }

    private void RenderMainColumns()
    {
        float totalHeight = ImGui.GetContentRegionAvail().Y - 40; // leave room for bottom bar

        ImGui.BeginChild("##cols", new Vector2(0, totalHeight));
        float columnWidth = ImGui.GetContentRegionAvail().X / 4f;

        // ── Categories ──────────────────────────────────────────────────────
        ImGui.BeginChild("##categories", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.panel.spawn.categories"));
        ImGui.Separator();

        foreach (var category in _categories.Keys)
        {
            bool selected = _selectedCategory == category;
            if (ImGui.Selectable(Localization.DisplayLabel(category), selected))
            {
                if (_selectedCategory != category)
                {
                    _selectedCategory          = category;
                    _selectedObjectIndex        = -1;
                    _selectedVariantIndex       = -1;
                    _selectedCharTextureIndex   = -1;
                    _customCharTexturePath      = "";
                    ResetSkinDownloadSelection();
                    _currentVariants.Clear();
                }
            }
        }

        ImGui.EndChild();
        ImGui.SameLine();

        // ── Objects / Items / Blocks custom UI ───────────────────────────────
        if (_selectedCategory == "Items")
        {
            RenderItemsObjectsColumn(columnWidth);
            ImGui.SameLine();
            RenderItemsVariantsColumn(columnWidth);
            ImGui.SameLine();
            RenderItemsPreviewColumn();
        }
        else if (_selectedCategory == "Blocks")
        {
            RenderBlocksObjectsColumn(columnWidth);
            ImGui.SameLine();
            RenderBlocksVariantsColumn(columnWidth);
            ImGui.SameLine();
            RenderBlocksPreviewColumn();
        }
        else if (IsModelCatalogCategory)
        {
            RenderCharactersObjectsColumn(columnWidth);
            ImGui.SameLine();
            RenderCharactersVariantsColumn(columnWidth);
            ImGui.SameLine();
            RenderStandardPreviewColumn();
        }
        else if (_selectedCategory == "Particle Spawners")
        {
            RenderParticleSpawnerObjectsColumn(columnWidth);
            ImGui.SameLine();
            RenderParticleSpawnerVariantsColumn(columnWidth);
            ImGui.SameLine();
            RenderParticleSpawnerPreviewColumn();
        }
        else
        {
            // Standard objects column
            ImGui.BeginChild("##objects", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
            UiText.Disabled(Localization.T("text.panel.spawn.objects"));
            ImGui.Separator();

            if (_categories.TryGetValue(_selectedCategory, out var objectList))
            {
                var filtered = string.IsNullOrEmpty(_searchQuery)
                    ? objectList
                    : objectList
                        .Where(o => o.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                            ((_selectedCategory is "Camera" or "Light" or "Primitives" or "Scenery" or "Particle Spawners" or "Effects" ||
                              (_selectedCategory == "Custom Models" && o == "Load...")) &&
                             Localization.DisplayText(o).Contains(_searchQuery, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                for (int i = 0; i < filtered.Count; i++)
                {
                    bool sel = _selectedObjectIndex == i;
                    string objectLabel = filtered[i] + "##obj" + i;
                    if (_selectedCategory != "Custom Models" || filtered[i] == "Load...")
                        objectLabel = Localization.DisplayLabel(objectLabel);
                    if (ImGui.Selectable(objectLabel, sel) && (!sel || _selectedCategory != "Primitives"))
                    {
                        _selectedObjectIndex  = i;
                        _selectedVariantIndex = -1;
                        OnObjectSelected(filtered[i]);
                    }

                    // Double-click spawns immediately (except "Load...")
                    if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        _selectedObjectIndex = i;
                        OnObjectDoubleClicked(filtered[i]);
                    }
                }
            }

            ImGui.EndChild();
            ImGui.SameLine();

            // ── Variants ────────────────────────────────────────────────────
            ImGui.BeginChild("##variants", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
            UiText.Disabled(Localization.T("text.panel.spawn.variants"));
            ImGui.Separator();

            if (_selectedCategory == "Scenery")
            {
                ResourcePackStackSelector.Render(
                    "Scenery",
                    ref _spawnResourcePackId,
                    "Resource Packs:",
                    _availableSceneryResourcePackIds);
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();
            }

            // ── Primitive texture selection ──────────────────────────────────
            var filteredObjects = GetFilteredObjects();
            bool isSpherePrimitive = _selectedCategory == "Primitives" &&
                _selectedObjectIndex >= 0 && _selectedObjectIndex < filteredObjects.Count &&
                filteredObjects[_selectedObjectIndex] == "Sphere";
            if (isSpherePrimitive)
            {
                UiText.Disabled(Localization.T("text.panel.spawn.sphere_geometry"));
                bool changed = ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##sphereSmoothSpawn"), ref _selectedPrimitiveSphereSmooth);
                changed |= ImGui.DragInt(Localization.Label("text.common.segments", "Segments##sphereSegmentsSpawn"), ref _selectedPrimitiveSphereSegments, 1f, 3, 256);
                changed |= ImGui.DragInt(Localization.Label("text.common.rings", "Rings##sphereRingsSpawn"), ref _selectedPrimitiveSphereRings, 1f, 2, 254);
                _selectedPrimitiveSphereSegments = Math.Clamp(_selectedPrimitiveSphereSegments, 3, 256);
                _selectedPrimitiveSphereRings = Math.Clamp(_selectedPrimitiveSphereRings, 2, 254);
                if (changed) _previewKey = "";
                ImGui.Spacing();
            }

            bool isIcospherePrimitive = _selectedCategory == "Primitives" &&
                _selectedObjectIndex >= 0 && _selectedObjectIndex < filteredObjects.Count &&
                filteredObjects[_selectedObjectIndex] == "Icosphere";
            if (isIcospherePrimitive)
            {
                UiText.Disabled("Icosphere Geometry");
                bool changed = ImGui.DragInt(Localization.DisplayLabel("Subdivision##icosphereSubdivisionSpawn"),
                    ref _selectedPrimitiveIcosphereSubdivision, 1f, 0, 5);
                changed |= ImGui.DragFloat(Localization.DisplayLabel("Morph##icosphereMorphSpawn"),
                    ref _selectedPrimitiveIcosphereMorph, 0.01f, -2f, 5f);
                changed |= ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##icosphereSmoothSpawn"),
                    ref _selectedPrimitiveSphereSmooth);
                _selectedPrimitiveIcosphereSubdivision = Math.Clamp(_selectedPrimitiveIcosphereSubdivision, 0, 5);
                _selectedPrimitiveIcosphereMorph = Math.Clamp(_selectedPrimitiveIcosphereMorph, -2f, 5f);
                if (changed) _previewKey = "";
                ImGui.Spacing();
            }

            bool isTorusPrimitive = _selectedCategory == "Primitives" &&
                _selectedObjectIndex >= 0 && _selectedObjectIndex < filteredObjects.Count &&
                filteredObjects[_selectedObjectIndex] == "Torus";
            if (isTorusPrimitive)
            {
                UiText.Disabled("Torus Geometry");
                bool changed = ImGui.DragInt(Localization.DisplayLabel("Detail##torusDetailSpawn"),
                    ref _selectedPrimitiveRadialSegments, 1f, 3, 256);
                changed |= ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##torusSmoothSpawn"),
                    ref _selectedPrimitiveRadialSmooth);
                changed |= ImGui.DragFloat(Localization.DisplayLabel("Major Radius##torusMajorSpawn"),
                    ref _selectedPrimitiveTorusMajorRadius, 0.01f, 0f, 5f);
                changed |= ImGui.DragFloat(Localization.DisplayLabel("Minor Radius##torusMinorSpawn"),
                    ref _selectedPrimitiveTorusMinorRadius, 0.01f, 0f, 5f);
                _selectedPrimitiveRadialSegments = Math.Clamp(_selectedPrimitiveRadialSegments, 3, 256);
                _selectedPrimitiveTorusMajorRadius = Math.Clamp(_selectedPrimitiveTorusMajorRadius, 0f, 5f);
                _selectedPrimitiveTorusMinorRadius = Math.Clamp(_selectedPrimitiveTorusMinorRadius, 0f, 5f);
                if (changed) _previewKey = "";
                ImGui.Spacing();
            }

            bool isPrimitiveWithTexture = _selectedCategory == "Primitives" &&
                _selectedObjectIndex >= 0 && _selectedObjectIndex < filteredObjects.Count &&
                (filteredObjects[_selectedObjectIndex] is "Plane" or "Cube" or "Sphere" or "Icosphere" or "Torus" or
                    "Cylinder" or "Cone");

            if (isPrimitiveWithTexture)
            {
                string primitiveName = filteredObjects[_selectedObjectIndex];
                if (primitiveName is "Cylinder" or "Cone")
                {
                    UiText.Disabled(Localization.DisplayText(primitiveName));
                    bool changed = ImGui.DragInt(Localization.DisplayLabel("Detail##radialSegmentsSpawn"), ref _selectedPrimitiveRadialSegments, 1f, 3, 256);
                    changed |= ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##radialSmoothSpawn"), ref _selectedPrimitiveRadialSmooth);
                    changed |= ImGui.Checkbox(Localization.DisplayLabel("Closed##radialClosedSpawn"), ref _selectedPrimitiveRadialClosed);
                    changed |= ImGui.Checkbox(Localization.Label("text.panel.spawn.mapped", "Mapped##radialMappedSpawn"), ref _selectedPrimitiveRadialMapped);
                    _selectedPrimitiveRadialSegments = Math.Clamp(_selectedPrimitiveRadialSegments, 3, 256);
                    if (changed) _previewKey = "";
                    ImGui.Spacing();
                }
                if (primitiveName == "Plane")
                {
                    UiText.Disabled(Localization.T("text.common.orientation"));
                    string[] orientationOptions = { "XY", "XZ" };
                    int orientationIndex = _selectedPrimitivePlaneOrientation == PlaneOrientation.XZ ? 1 : 0;
                    if (ImGui.Combo("##planeOrientation", ref orientationIndex, orientationOptions, orientationOptions.Length))
                    {
                        _selectedPrimitivePlaneOrientation = orientationIndex == 1 ? PlaneOrientation.XZ : PlaneOrientation.XY;
                        _previewKey = "";
                    }

                    ImGui.Spacing();
                }
                else if (primitiveName == "Cube")
                {
                    UiText.Disabled(Localization.T("text.panel.spawn.uv_mapping"));
                    if (ImGui.Checkbox(Localization.Label("text.panel.spawn.mapped", "Mapped##cubeMappedSpawn"), ref _selectedPrimitiveCubeMapped))
                        _previewKey = ""; // force preview rebuild when UV mode changes

                    if (ImGui.Button(Localization.Label("text.panel.spawn.save_uv_map", "Save UV map...##cubeUvMap"), new Vector2(-1, 0)))
                        SaveCubeUvMapGuide();

                    UiText.Disabled(Localization.T("text.panel.spawn.exports_the_cube_layout_reference_image"));
                    ImGui.Spacing();
                }

                UiText.Disabled(Localization.T("text.panel.spawn.texture"));
                ImGui.Spacing();

                // Show current texture
                if (!string.IsNullOrEmpty(_selectedPrimitiveTexturePath))
                {
                    string fileName = Path.GetFileName(_selectedPrimitiveTexturePath);
                    ImGui.TextUnformatted(Localization.Format("text.panel.spawn.current", fileName));
                }
                else
                {
                    UiText.Disabled(Localization.T("text.panel.spawn.none"));
                }

                ImGui.Spacing();

                // Texture buttons
                if (ImGui.Button(Localization.Label("text.panel.spawn.load_texture", "Load texture..."), new Vector2(-1, 0)))
                {
                    var result = Dialog.FileOpen("png,jpg,jpeg,bmp,tga,gif,webp,tiff");
                    if (result.IsOk && !string.IsNullOrWhiteSpace(result.Path) && File.Exists(result.Path))
                    {
                        // Clean up old texture
                        if (_selectedPrimitiveTextureId != 0 && Gl != null)
                            graphics.VeldridTextureAssets.Delete(Gl, _selectedPrimitiveTextureId);

                        // Load new texture
                        _selectedPrimitiveTexturePath = result.Path;
                        _selectedPrimitiveTextureId = LoadPrimitiveTextureFromFile(result.Path);
                        _previewKey = "";

                        if (_selectedPrimitiveTextureId != 0)
                        {
                            _selectedVariantIndex = 1; // Select "Load texture..."
                        }
                        else
                        {
                            _selectedPrimitiveTexturePath = "";
                            _selectedVariantIndex = 0; // Reset to "None"
                        }
                    }
                }

                if (ImGui.Button(Localization.Label("text.common.clear", "Clear"), new Vector2(-1, 0)))
                {
                    if (_selectedPrimitiveTextureId != 0 && Gl != null)
                        graphics.VeldridTextureAssets.Delete(Gl, _selectedPrimitiveTextureId);
                    _selectedPrimitiveTextureId = 0;
                    _selectedPrimitiveTexturePath = "";
                    _selectedVariantIndex = 0;
                    _previewKey = "";
                }

                ImGui.Separator();
                ImGui.Spacing();
            }

            if (_currentVariants.Count > 0)
            {
                for (int i = 0; i < _currentVariants.Count; i++)
                {
                    bool sel = _selectedVariantIndex == i;
                    if (ImGui.Selectable(Localization.DisplayLabel(_currentVariants[i] + "##var" + i), sel))
                        _selectedVariantIndex = i;

                    if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        _selectedVariantIndex = i;
                        TrySpawn();
                    }
                }
            }
            else if (!isPrimitiveWithTexture)
            {
                UiText.Disabled(Localization.T("text.panel.spawn.not_available"));
            }

            ImGui.EndChild();
            ImGui.SameLine();

            // ── Preview ─────────────────────────────────────────────────────
            RenderStandardPreviewColumn();
        }

        ImGui.EndChild(); // ##cols
    }

    // ── Standard (non-Items, non-Blocks) preview column ──────────────────────

    private void RenderStandardPreviewColumn()
    {
        ImGui.BeginChild("##stdPreview", new Vector2(0, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.common.preview"));
        ImGui.Separator();

        var filtered = GetFilteredObjects();
        if (_selectedObjectIndex >= 0 && _selectedObjectIndex < filtered.Count)
        {
            string objectName = filtered[_selectedObjectIndex];

            bool hasGeometry = HasPreviewGeometry;

            ImGui.Spacing();
            RenderPreviewImage(hasGeometry);
            ImGui.Spacing();

            // Centred name label
            CentreText(_selectedCategory is "Camera" or "Light" or "Primitives" or "Scenery" or "Effects"
                ? Localization.DisplayText(objectName) : objectName);
        }
        else
        {
            ImGui.Spacing();
            UiText.Disabled(Localization.T("text.panel.spawn.select_an_object_to_see_a_preview"));
        }

        ImGui.EndChild();
    }

    // ── Items category UI ─────────────────────────────────────────────────────

    private unsafe void RenderItemsObjectsColumn(float columnWidth)
    {
        ImGui.BeginChild("##itemsObjects", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.panel.spawn.tiles"));
        ImGui.Separator();

        // Atlas source dropdown
        ImGui.TextUnformatted(Localization.T("text.panel.spawn.atlas"));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        int atlasIdx = (int)_itemAtlasSource;
        string[] atlasNames = [Localization.T("text.common.item_atlas"), Localization.T("text.common.block_atlas")];
        if (ImGui.Combo("##atlasSource", ref atlasIdx, atlasNames, atlasNames.Length))
        {
            _itemAtlasSource = (ItemAtlasSource)atlasIdx;
            _selectedTileKey = ""; // reset selection when switching atlas
        }

        ImGui.Spacing();

        bool itemSourceChanged = RenderResourcePackSelector(
            "ItemsSource",
            ref _spawnItemSourceId,
            "Source:",
            _availableItemSourceIds);
        if (itemSourceChanged &&
            !string.IsNullOrWhiteSpace(_selectedTileKey) &&
            !IsTextureKeyFromSelectedSource(_selectedTileKey, _spawnItemSourceId))
        {
            _selectedTileKey = "";
        }

        ImGui.Spacing();

        // Search filter
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##itemSearch", Localization.T("text.panel.spawn.filter_tiles_e_g_grass"), ref _itemSearchBuffer, 64))
            _itemSearchQuery = _itemSearchBuffer;

        ImGui.Separator();

        // Tile grid – show all available tiles as icon buttons in a grid
        const float iconSize = 28f;
        float availWidth = ImGui.GetContentRegionAvail().X;
        int   cols       = Math.Max(1, (int)(availWidth / (iconSize + 4f)));

        ImGui.BeginChild("##tileGrid", new Vector2(0, 0));

        if (_itemAtlasSource == ItemAtlasSource.ItemAtlas)
            ItemsAtlas.EnsureProjectCustomTexturesLoaded();

        var textures = _itemAtlasSource == ItemAtlasSource.ItemAtlas
            ? ItemsAtlas.Textures
            : TerrainAtlas.Textures;

        var filteredTextures = textures
            .Where(static kvp => kvp.Value != 0)
            .Where(kvp => IsTextureKeyFromSelectedSource(kvp.Key, _spawnItemSourceId))
            .Where(kvp => string.IsNullOrEmpty(_itemSearchQuery) || kvp.Key.Contains(_itemSearchQuery, StringComparison.OrdinalIgnoreCase))
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int col = 0;
        foreach (var kvp in filteredTextures)
        {
            string key    = kvp.Key;
            uint   texId  = kvp.Value;

            // Apply search filter
            if (!string.IsNullOrEmpty(_itemSearchQuery) &&
                !key.Contains(_itemSearchQuery, StringComparison.OrdinalIgnoreCase))
                continue;

            bool isSel = _selectedTileKey == key;

            if (col > 0) ImGui.SameLine();
            if (col >= cols) { col = 0; }

            // Highlight selected tile
            if (isSel)
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.3f, 0.5f, 0.9f, 0.8f));

            bool clicked = ImGui.ImageButton(
                $"##tile_{key}",
                new ImTextureRef(texId: (ulong)texId),
                new Vector2(iconSize, iconSize),
                new Vector2(0, 0),
                new Vector2(1, 1));

            if (isSel)
                ImGui.PopStyleColor();

            if (clicked)
                _selectedTileKey = key;

            if (ImGui.IsItemHovered())
                UiText.Tooltip(key);

            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                _selectedTileKey = key;
                TrySpawnItem();
            }

            col++;
            if (col >= cols) col = 0;
        }

        ImGui.EndChild(); // ##tileGrid
        ImGui.EndChild(); // ##itemsObjects
    }

    private void RenderItemsVariantsColumn(float columnWidth)
    {
        ImGui.BeginChild("##itemsVariants", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.panel.spawn.options"));
        ImGui.Separator();

        ImGui.Checkbox(Localization.Label("text.panel.spawn.3d_extruded", "3D (extruded)"), ref _item3DMode);
        ImGui.Checkbox(Localization.Label("text.panel.properties.item_bounce", "Bounce"), ref _itemBounce);
        ImGui.Checkbox(Localization.Label("text.panel.properties.item_spin", "Spin"), ref _itemSpin);
        ImGui.Checkbox(Localization.Label("text.panel.properties.face_camera", "Face Camera"), ref _itemFaceCamera);
        ImGui.Spacing();
        UiText.Disabled(_item3DMode
            ? Localization.T("text.panel.spawn.each_pixel_is_extruded_to_form_a_hull_mesh")
            : Localization.T("text.panel.spawn.flat_double_sided_plane_with_the_tile_texture"));

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.Button(Localization.Label("text.common.load_custom_image", "Load custom image...##itemCustom"), new Vector2(-1, 0)))
            ImportCustomItemImageFromDialog(selectInSpawnMenu: true);

        ImGui.EndChild();
    }

    private string? ImportCustomItemImageFromDialog(bool selectInSpawnMenu)
    {
        if (Gl == null)
            return null;

        var result = Dialog.FileOpen("png,jpg,jpeg,bmp,tga,gif,webp,tiff");
        if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
            return null;

        string sourcePath = result.Path;
        if (!File.Exists(sourcePath))
            return null;

        string resolvedPath = ResolveItemImagePathForProject(sourcePath, out string? projectRelativePath);

        string key;
        if (!string.IsNullOrWhiteSpace(projectRelativePath))
        {
            key = ItemsAtlas.BuildProjectCustomTextureKey(projectRelativePath);
        }
        else
        {
            string keyBase = Path.GetFileNameWithoutExtension(resolvedPath);
            if (string.IsNullOrWhiteSpace(keyBase))
                keyBase = "custom_item";

            key = $"custom:{SanitizeCustomItemKey(keyBase)}";
            while (ItemsAtlas.Textures.ContainsKey(key))
                key = $"custom:{SanitizeCustomItemKey(keyBase)}_{_customItemTextureCounter++}";
        }

        if (!ItemsAtlas.TryRegisterCustomTextureFromFile(key, resolvedPath))
            return null;

        if (selectInSpawnMenu)
        {
            _itemAtlasSource = ItemAtlasSource.ItemAtlas;
            _selectedTileKey = key;
        }

        return key;
    }

    public string? ImportCustomItemImageFromDialogForProperties()
    {
        return ImportCustomItemImageFromDialog(selectInSpawnMenu: false);
    }

    private string ResolveItemImagePathForProject(string sourcePath, out string? projectRelativePath)
    {
        projectRelativePath = null;

        var projectManager = ProjectManager ?? core.project.ProjectManager.Instance;
        string fullSourcePath = projectManager.ResolveAssetPath(sourcePath);

        if (projectManager == null || !projectManager.HasProject)
            return fullSourcePath;

        try
        {
            var existing = projectManager.GetProjectAssets().FirstOrDefault(a =>
                a.AssetType == ProjectAssetType.Image &&
                projectManager.AssetMatchesPath(a, fullSourcePath));

            var asset = existing ?? projectManager.AddAsset(fullSourcePath, ProjectAssetType.Image);
            projectRelativePath = asset.StoredInProject && !string.IsNullOrWhiteSpace(asset.RelativePath)
                ? asset.RelativePath
                : Path.GetFileName(projectManager.GetAssetFullPath(asset));

            return projectManager.GetAssetFullPath(asset);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not register custom item image in project assets: {ex.Message}");
            return fullSourcePath;
        }
    }

    private static string SanitizeCustomItemKey(string key)
    {
        var chars = key
            .Trim()
            .ToLowerInvariant()
            .Select(ch =>
                (ch >= 'a' && ch <= 'z') ||
                (ch >= '0' && ch <= '9') ||
                ch == '_' || ch == '-'
                    ? ch
                    : '_')
            .ToArray();

        string sanitized = new string(chars).Trim('_');
        return string.IsNullOrWhiteSpace(sanitized) ? "custom_item" : sanitized;
    }

    private void RenderItemsPreviewColumn()
    {
        ImGui.BeginChild("##itemsPreview", new Vector2(0, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.common.preview"));
        ImGui.Separator();

        if (!string.IsNullOrEmpty(_selectedTileKey))
        {
            bool hasGeometry = HasPreviewGeometry;

            ImGui.Spacing();
            RenderPreviewImage(hasGeometry);
            ImGui.Spacing();

            string atlasLabel = _itemAtlasSource == ItemAtlasSource.ItemAtlas ? Localization.T("text.panel.spawn.itematlas") : Localization.T("text.panel.spawn.blockatlas");
            CentreText($"{atlasLabel}[{_selectedTileKey}]");
            ImGui.Spacing();
            CentreText(_item3DMode ? Localization.T("text.panel.spawn.3d_extruded_2") : Localization.T("text.panel.spawn.flat_plane"));
        }
        else
        {
            ImGui.Spacing();
            UiText.Disabled(Localization.T("text.panel.spawn.select_a_tile_to_see_a_preview"));
        }

        ImGui.EndChild();
    }

    // ── Blocks category UI ────────────────────────────────────────────────────

    private void RenderBlocksObjectsColumn(float columnWidth)
    {
        ImGui.BeginChild("##blocksObjects", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.common.blocks"));
        ImGui.Separator();

        bool blockSourceChanged = RenderResourcePackSelector(
            "BlocksSource",
            ref _spawnBlockSourceId,
            "Source Mod:",
            _availableSourceModIds);
        if (blockSourceChanged && _selectedObjectIndex >= 0 && _selectedObjectIndex < BlockRegistry.Blocks.Count)
        {
            string selectedBlock = BlockRegistry.Blocks[_selectedObjectIndex];
            if (!IsBlockFromSelectedSource(selectedBlock, _spawnBlockSourceId))
            {
                _selectedObjectIndex = -1;
                _selectedVariantIndex = -1;
                _currentVariants.Clear();
            }
        }

        ImGui.Spacing();
        ImGui.Separator();

        // Per-column search (overrides the global search for this column)
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##blockSearch", Localization.T("text.common.filter_blocks"), ref _blockSearchBuffer, 128))
        {
            _blockSearchQuery    = _blockSearchBuffer;
            _selectedObjectIndex  = -1;
            _selectedVariantIndex = -1;
            _currentVariants.Clear();
        }

        ImGui.Separator();

        ImGui.BeginChild("##blockList", new Vector2(0, 0));

        var blockList = BlockRegistry.Blocks;
        string query  = string.IsNullOrEmpty(_blockSearchQuery) ? _searchQuery : _blockSearchQuery;

        int displayIndex = 0;
        for (int i = 0; i < blockList.Count; i++)
        {
            string name = blockList[i];
            if (!IsBlockFromSelectedSource(name, _spawnBlockSourceId))
                continue;

            if (!string.IsNullOrEmpty(query) &&
                !name.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            bool sel = _selectedObjectIndex == i;
            if (ImGui.Selectable(name + "##blk" + i, sel))
            {
                _selectedObjectIndex  = i;
                _selectedVariantIndex = -1;
                OnBlockSelected(name);
            }

            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                _selectedObjectIndex = i;
                OnBlockSelected(name);
                // Auto-select first variant
                if (_currentVariants.Count > 0)
                    _selectedVariantIndex = 0;
                TrySpawn();
            }

            displayIndex++;
        }

        if (displayIndex == 0)
            UiText.Disabled(Localization.T("text.panel.spawn.no_blocks_found"));

        ImGui.EndChild(); // ##blockList
        ImGui.EndChild(); // ##blocksObjects
    }

    private void RenderBlocksVariantsColumn(float columnWidth)
    {
        ImGui.BeginChild("##blocksVariants", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.panel.spawn.variants"));
        ImGui.Separator();

        if (ResourcePackStackSelector.Render("BlocksResourcePack", ref _spawnResourcePackId, "Resource Packs:", _availableResourcePackIds))
        {
            _selectedVariantIndex = -1;
            _currentVariants.Clear();
            if (_selectedObjectIndex >= 0 && _selectedObjectIndex < BlockRegistry.Blocks.Count)
                OnBlockSelected(BlockRegistry.Blocks[_selectedObjectIndex]);
        }
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (_currentVariants.Count > 0)
        {
            for (int i = 0; i < _currentVariants.Count; i++)
            {
                bool sel = _selectedVariantIndex == i;
                if (ImGui.Selectable(_currentVariants[i] + "##bvar" + i, sel))
                    _selectedVariantIndex = i;

                if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    _selectedVariantIndex = i;
                    TrySpawn();
                }
            }
        }
        else if (_selectedObjectIndex >= 0)
        {
            ImGui.Spacing();
            UiText.Disabled(Localization.T("text.panel.spawn.no_variants"));
        }
        else
        {
            ImGui.Spacing();
            UiText.Disabled(Localization.T("text.panel.spawn.select_a_block_to_see_its_variants"));
        }

        ImGui.EndChild();
    }

    private void RenderBlocksPreviewColumn()
    {
        ImGui.BeginChild("##blocksPreview", new Vector2(0, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.common.preview"));
        ImGui.Separator();

        if (_selectedObjectIndex >= 0 && _selectedObjectIndex < BlockRegistry.Blocks.Count)
        {
            string blockName = BlockRegistry.Blocks[_selectedObjectIndex];
            int variantIdx   = _selectedVariantIndex >= 0 ? _selectedVariantIndex : 0;
            var variants     = GetSpawnBlockVariants(blockName);

            if (variants.Count > 0 && variantIdx < variants.Count)
            {
                bool hasGeometry = HasPreviewGeometry;

                ImGui.Spacing();
                RenderPreviewImage(hasGeometry);
                ImGui.Spacing();
                CentreText(blockName);

                string varKey = variants[variantIdx].VariantKey;
                if (!string.IsNullOrEmpty(varKey))
                {
                    ImGui.Spacing();
                    CentreText(varKey);
                }
            }
            else
            {
                ImGui.Spacing();
                UiText.Disabled(Localization.T("text.panel.spawn.no_variants"));
            }
        }
        else
        {
            ImGui.Spacing();
            UiText.Disabled(Localization.T("text.panel.spawn.select_a_block_to_see_a_preview"));
        }

        ImGui.EndChild();
    }

    // ── Characters category UI ────────────────────────────────────────────────

    private void RenderCharactersObjectsColumn(float columnWidth)
    {
        ImGui.BeginChild("##charObjects", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.DisplayText(_selectedCategory));
        ImGui.Separator();

        // Per-column search
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##charSearch", Localization.T("text.panel.spawn.filter_models"), ref _charSearchBuffer, 128))
        {
            _charSearchQuery     = _charSearchBuffer;
            _selectedObjectIndex  = -1;
            _selectedVariantIndex = -1;
            ResetSkinDownloadSelection();
        }

        ImGui.Separator();

        ImGui.BeginChild("##charList", new Vector2(0, 0));

        var chars = SelectedModelCatalog;
        string query = string.IsNullOrEmpty(_charSearchQuery) ? _searchQuery : _charSearchQuery;

        int displayIndex = 0;
        for (int i = 0; i < chars.Count; i++)
        {
            var entry = chars[i];

            if (!string.IsNullOrEmpty(query) &&
                !entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !entry.Group.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            // Show a group prefix when the character lives in a sub-folder
            string label = string.IsNullOrEmpty(entry.Group)
                ? entry.Name
                : $"[{entry.Group}] {entry.Name}";

            bool sel = _selectedObjectIndex == i;
            if (ImGui.Selectable(label + "##char" + i, sel))
            {
                _selectedObjectIndex       = i;
                _selectedVariantIndex      = -1;
                _selectedCharTextureIndex  = -1;
                _customCharTexturePath     = "";
                ResetSkinDownloadSelection();
                _currentVariants.Clear();
            }

            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                _selectedObjectIndex = i;
                TrySpawn();
            }

            displayIndex++;
        }

        if (displayIndex == 0)
            UiText.Disabled(chars.Count == 0
                ? Localization.Format("text.panel.spawn.no_models_found_in_folders", _selectedCategory.ToLowerInvariant())
                : Localization.T("text.panel.spawn.no_matches"));

        ImGui.EndChild(); // ##charList
        ImGui.EndChild(); // ##charObjects
    }

    // ── Characters variants column ────────────────────────────────────────────

    /// <summary>
    /// Renders the Variants column for the Characters category.
    /// Shows a texture selector when the selected character has a
    /// <c>textures.nux</c> manifest; otherwise shows a "(not available)" notice.
    /// </summary>
    private void RenderCharactersVariantsColumn(float columnWidth)
    {
        ImGui.BeginChild("##charVariants", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.panel.spawn.texture"));
        ImGui.Separator();

        if (_selectedObjectIndex >= 0 &&
            _selectedObjectIndex < SelectedModelCatalog.Count)
        {
            var entry = SelectedModelCatalog[_selectedObjectIndex];

            if (_selectedCategory == "Equipment" && ArmorModelBuilder.Supports(entry))
            {
                if (ImGui.Button(Localization.Label("text.panel.spawn.armor_editor", "Armor Editor"), new Vector2(-1, 0)))
                    OpenArmorEditor(entry);
                ImGui.Separator();
            }
            if (_selectedCategory == "Props" && entry.Name is "standing_banner" or "wall_banner")
            {
                if (ImGui.Button(Localization.Label("text.panel.spawn.banner_pattern_editor", "Pattern Editor"),
                    new Vector2(-1, 0)))
                    OpenBannerPatternEditor(entry);
                ImGui.Separator();
            }

            if (_selectedCategory == "Model part")
            {
                UiText.Disabled(Localization.T("text.panel.spawn.model_part"));
                var parts = GetModelParts(ResolveCharacterModelPath(entry));
                if (parts.Count > 1)
                {
                    for (int i = 0; i < parts.Count; i++)
                    {
                        if (ImGui.Selectable(parts[i].Name + "##part" + i, i == Math.Max(0, _selectedVariantIndex)))
                            _selectedVariantIndex = i;
                        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                        {
                            _selectedVariantIndex = i;
                            TrySpawn();
                        }
                    }
                }
                else
                    UiText.Disabled(Localization.T("text.panel.spawn.no_model_parts"));
                ImGui.Separator();
            }

            if (entry.TextureVariants.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextUnformatted(Localization.T("text.panel.spawn.skin"));

                // Build the names array for the combo box
                string[] variantNames = entry.TextureVariants
                    .Select(v => v.Name)
                    .ToArray();

                // Default to first variant (index 0) when nothing is explicitly chosen
                int comboIndex = _selectedCharTextureIndex >= 0 &&
                                 _selectedCharTextureIndex < variantNames.Length
                    ? _selectedCharTextureIndex
                    : 0;

                ImGui.SetNextItemWidth(-1);
                if (ImGui.Combo("##charTexture", ref comboIndex, variantNames, variantNames.Length))
                {
                    _selectedCharTextureIndex = comboIndex;
                    ResetSkinDownloadSelection();
                    if (_selectedCategory == "Model part") _selectedVariantIndex = -1;
                }

                ImGui.Spacing();

                // Show each variant as a selectable list entry as well
                for (int i = 0; i < entry.TextureVariants.Count; i++)
                {
                    bool sel = (i == comboIndex);
                    if (ImGui.Selectable(entry.TextureVariants[i].Name + "##ctex" + i, sel))
                    {
                        _selectedCharTextureIndex = i;
                        ResetSkinDownloadSelection();
                        if (_selectedCategory == "Model part") _selectedVariantIndex = -1;
                    }

                    if (ImGui.IsItemHovered() &&
                        ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        _selectedCharTextureIndex = i;
                        ResetSkinDownloadSelection();
                        TrySpawn();
                    }
                }

                // ── Custom variant file picker ─────────────────────────────
                var selectedVariant = entry.TextureVariants[comboIndex];
                if (selectedVariant.IsCustom)
                {
                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Spacing();

                    if (ImGui.Button(Localization.Label("text.panel.spawn.browse", "Browse...##charTexBrowse"), new Vector2(-1, 0)))
                    {
                        var result = Dialog.FileOpen("png,jpg,jpeg,tga,bmp");
                        if (result.IsOk && !string.IsNullOrEmpty(result.Path))
                        {
                            ResetSkinDownloadSelection();
                            _customCharTexturePath = result.Path;
                        }
                    }

                    ImGui.Spacing();

                    if (!string.IsNullOrEmpty(_customCharTexturePath))
                    {
                        // Show just the filename — full path is too long for the column
                        string fileName = Path.GetFileName(_customCharTexturePath);
                        UiText.Disabled(fileName);
                        if (ImGui.IsItemHovered())
                            UiText.Tooltip(_customCharTexturePath);
                    }
                    else
                    {
                        UiText.Disabled(Localization.T("text.panel.spawn.no_file_chosen"));
                    }
                }

                if (_selectedCategory == "Characters" &&
                    (entry.Name.Equals("alex", StringComparison.OrdinalIgnoreCase) ||
                     entry.Name.Equals("steve", StringComparison.OrdinalIgnoreCase)) &&
                    entry.TextureVariants.Any(variant => variant.IsCustom))
                    RenderSkinDownload();
            }
            else
            {
                ImGui.Spacing();
                UiText.Disabled(Localization.T("text.panel.spawn.no_texture_variants"));
            }
        }
        else
        {
            ImGui.Spacing();
            UiText.Disabled(Localization.T("text.panel.spawn.select_a_character_to_see_textures"));
        }

        ImGui.EndChild();
    }

    // ── Particle Spawners category UI ───────────────────────────────────────

    private sealed class ParticleLibraryOption
    {
        public string Id = "";
        public string Name = "";
        public string ObjectType = "";
    }

    private void RenderParticleSpawnerObjectsColumn(float columnWidth)
    {
        ImGui.BeginChild("##particleSpawnerObjects", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.panel.spawn.objects"));
        ImGui.Separator();

        var filtered = GetParticleSpawnerOptions();
        for (int i = 0; i < filtered.Count; i++)
        {
            bool selected = _selectedObjectIndex == i;
            if (ImGui.Selectable(Localization.DisplayLabel(filtered[i] + "##particleSpawnerObj" + i), selected))
            {
                _selectedObjectIndex = i;
                _selectedVariantIndex = -1;
            }

            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && CanSpawn())
            {
                _selectedObjectIndex = i;
                TrySpawn();
            }
        }

        ImGui.EndChild();
    }

    private void RenderParticleSpawnerVariantsColumn(float columnWidth)
    {
        ImGui.BeginChild("##particleSpawnerVariants", new Vector2(columnWidth, 0), ImGuiChildFlags.Borders);
        if (SelectedParticlePresetPath != null)
        {
            UiText.Wrapped(Localization.T("text.particles.preset_source"));
            ImGui.EndChild();
            return;
        }
        UiText.Disabled(Localization.T("text.common.particle_source"));
        ImGui.Separator();

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##particleSourceSearch", Localization.T("text.panel.spawn.search_object_library"), ref _particleLibrarySearchBuffer, 128))
            _particleLibrarySearchQuery = _particleLibrarySearchBuffer;

        ImGui.Separator();

        var options = GetParticleLibraryOptions();
        string query = _particleLibrarySearchQuery?.Trim() ?? "";
        int shown = 0;

        ImGui.BeginChild("##particleSourceList", new Vector2(0, 0));
        foreach (var option in options)
        {
            if (!string.IsNullOrEmpty(query) &&
                option.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                option.ObjectType.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            shown++;
            bool selected = string.Equals(_selectedParticleLibraryEntryId, option.Id, StringComparison.OrdinalIgnoreCase);
            string label = $"{option.Name} [{option.ObjectType}]##particleSource_{option.Id}";
            if (ImGui.Selectable(label, selected))
                _selectedParticleLibraryEntryId = option.Id;

            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && CanSpawn())
            {
                _selectedParticleLibraryEntryId = option.Id;
                TrySpawn();
            }
        }

        if (shown == 0)
            UiText.Disabled(options.Count == 0 ? Localization.T("text.panel.spawn.no_object_library_entries_available") : Localization.T("text.panel.spawn.no_matches_2"));

        ImGui.EndChild();
        ImGui.EndChild();
    }

    private void RenderParticleSpawnerPreviewColumn()
    {
        ImGui.BeginChild("##particleSpawnerPreview", new Vector2(0, 0), ImGuiChildFlags.Borders);
        UiText.Disabled(Localization.T("text.common.preview"));
        ImGui.Separator();

        ImGui.Spacing();
        CentreText(Localization.T("text.common.particle_spawner"));
        ImGui.Spacing();

        if (SelectedParticlePresetPath is { } presetPath)
        {
            CentreText(Path.GetFileNameWithoutExtension(presetPath));
            UiText.Wrapped(Localization.T("text.particles.preset_edit_hint"));
            ImGui.EndChild();
            return;
        }

        var selected = GetParticleLibraryOptions().FirstOrDefault(o =>
            string.Equals(o.Id, _selectedParticleLibraryEntryId, StringComparison.OrdinalIgnoreCase));

        if (selected != null)
            CentreText(Localization.Format("text.panel.spawn.source_2", selected.Name));
        else
            UiText.Disabled(Localization.T("text.panel.spawn.no_source_selected_you_can_assign_one_later_in_properties_particles"));

        ImGui.EndChild();
    }

    private List<ParticleLibraryOption> GetParticleLibraryOptions()
    {
        EnsureObjectLibraryInitializedForSpawn();

        var result = new List<ParticleLibraryOption>();
        if (ProjectManager?.Manifest?.ObjectLibrary == null)
            return result;

        CollectParticleLibraryOptions(ProjectManager.Manifest.ObjectLibrary, result);

        result = result
            .GroupBy(static x => x.Id, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g.First())
            .OrderBy(static x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(_selectedParticleLibraryEntryId) &&
            !result.Any(x => string.Equals(x.Id, _selectedParticleLibraryEntryId, StringComparison.OrdinalIgnoreCase)))
        {
            _selectedParticleLibraryEntryId = "";
        }

        return result;
    }

    private static void CollectParticleLibraryOptions(IEnumerable<ProjectSceneObjectEntry> nodes, List<ParticleLibraryOption> output)
    {
        foreach (var node in nodes)
        {
            if (!string.IsNullOrWhiteSpace(node.LibraryEntryId) &&
                !string.Equals(node.SpawnCategory, "Particle Spawners", StringComparison.OrdinalIgnoreCase))
            {
                output.Add(new ParticleLibraryOption
                {
                    Id = node.LibraryEntryId,
                    Name = string.IsNullOrWhiteSpace(node.Name)
                        ? (string.IsNullOrWhiteSpace(node.ObjectType) ? "Object" : node.ObjectType)
                        : node.Name,
                    ObjectType = string.IsNullOrWhiteSpace(node.ObjectType) ? "Object" : node.ObjectType
                });
            }

            CollectParticleLibraryOptions(node.Children, output);
        }
    }

    private void EnsureObjectLibraryInitializedForSpawn()
    {
        if (ProjectManager?.Manifest == null || Viewport == null)
            return;

        ProjectManager.Manifest.ObjectLibrary ??= new List<ProjectSceneObjectEntry>();

        foreach (var root in Viewport.SceneObjects)
        {
            if (root.IsRuntimeTransient)
                continue;

            EnsureSceneLibrarySourceIdsForSpawn(root);

            if (ContainsLibraryEntryId(ProjectManager.Manifest.ObjectLibrary, root.LibrarySourceId))
                continue;

            var entry = ProjectSceneSerializer.SerializeObjectForLibrary(root);
            entry.LibraryEntryId = root.LibrarySourceId;
            entry.LibrarySourceId = root.LibrarySourceId;
            if (string.IsNullOrWhiteSpace(entry.Name))
                entry.Name = string.IsNullOrWhiteSpace(entry.ObjectType) ? "Object" : entry.ObjectType;

            ProjectManager.Manifest.ObjectLibrary.Add(entry);
        }
    }

    private static void EnsureSceneLibrarySourceIdsForSpawn(SceneObject obj)
    {
        if (obj.IsRuntimeTransient)
            return;

        if (string.IsNullOrWhiteSpace(obj.LibrarySourceId))
            obj.LibrarySourceId = string.IsNullOrWhiteSpace(obj.ObjectId) ? Guid.NewGuid().ToString("N") : obj.ObjectId;

        foreach (var child in obj.Children)
            EnsureSceneLibrarySourceIdsForSpawn(child);
    }

    private static bool ContainsLibraryEntryId(IEnumerable<ProjectSceneObjectEntry> nodes, string libraryEntryId)
    {
        if (string.IsNullOrWhiteSpace(libraryEntryId))
            return false;

        foreach (var node in nodes)
        {
            if (string.Equals(node.LibraryEntryId, libraryEntryId, StringComparison.OrdinalIgnoreCase))
                return true;

            if (ContainsLibraryEntryId(node.Children, libraryEntryId))
                return true;
        }

        return false;
    }

    // ── Shared preview helpers ────────────────────────────────────────────────

    private bool HasPreviewGeometry => (_previewMeshes.Count > 0 || _previewCharacter != null) &&
                                       _previewRenderer != null && _previewRenderer.ColorTexture != 0;

    /// <summary>
    /// Draws the preview FBO texture (if <paramref name="hasGeometry"/> is true) or a
    /// "no preview" placeholder.  The image is centred in the available horizontal space
    /// and sized to fit both the column width and a maximum of 180 px.
    /// </summary>
    private unsafe void RenderPreviewImage(bool hasGeometry)
    {
        float avail = ImGui.GetContentRegionAvail().X - 8f;
        float size  = Math.Min(avail, 180f);

        float indent = (ImGui.GetContentRegionAvail().X - size) / 2f;
        if (indent > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);

        if (hasGeometry && _previewRenderer != null)
        {
            // OpenGL textures are stored bottom-up; flip UV Y so the image is right-side-up.
            ImGui.Image(
                new ImTextureRef(texId: (ulong)_previewRenderer.ColorTexture),
                new Vector2(size, size),
                new Vector2(0, 1),   // uv0: (0,1) = top-left in GL coords
                new Vector2(1, 0));  // uv1: (1,0) = bottom-right in GL coords

            // Allow dragging on the preview image to orbit the camera
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                var delta = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left);
                ImGui.ResetMouseDragDelta(ImGuiMouseButton.Left);
                _previewRenderer.Orbit(delta.X * 0.01f, -delta.Y * 0.01f);
            }
        }
        else
        {
            // Placeholder rectangle
            var drawList = ImGui.GetWindowDrawList();
            var pos      = ImGui.GetCursorScreenPos();
            drawList.AddRectFilled(pos, new Vector2(pos.X + size, pos.Y + size),
                                   0xFF222226, 4f);
            drawList.AddRect(pos, new Vector2(pos.X + size, pos.Y + size),
                             0xFF555566, 4f, 0, 1.5f);

            // "no preview" text centred inside the box
            string msg = Localization.T("text.panel.spawn.no_preview");
            var ts = ImGui.CalcTextSize(msg);
            ImGui.SetCursorScreenPos(new Vector2(
                pos.X + (size - ts.X) * 0.5f,
                pos.Y + (size - ts.Y) * 0.5f));
            UiText.Disabled(msg);
            // Advance cursor past the rectangle
            ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + size));
            ImGui.Dummy(new Vector2(size, 0));
        }
    }

    /// <summary>Renders <paramref name="text"/> centred in the current column.</summary>
    private static void CentreText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        float lw     = ImGui.CalcTextSize(text).X;
        float indent = (ImGui.GetContentRegionAvail().X - lw) / 2f;
        if (indent > 0) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + indent);
        UiText.Disabled(text);
    }

    private void RenderBottomBar()
    {
        ImGui.Checkbox("Place with cursor", ref _placeWithCursor);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("After spawning, click a scene surface to place the object. Escape cancels placement.");
        ImGui.SameLine();
        float buttonWidth = 110f;
        ImGui.SetCursorPosX(ImGui.GetContentRegionAvail().X - buttonWidth + ImGui.GetCursorPosX());

        bool canSpawn = CanSpawn();
        if (!canSpawn) ImGui.BeginDisabled();

        if (ImGui.Button(Localization.Label("text.panel.spawn.spawn", "Spawn"), new Vector2(buttonWidth, 28)))
            TrySpawn();

        if (!canSpawn) ImGui.EndDisabled();
    }

    private bool CanSpawn()
    {
        if (_selectedCategory == "Items")
            return !string.IsNullOrEmpty(_selectedTileKey);

        if (_selectedCategory == "Particle Spawners")
            return _selectedObjectIndex >= 0 && _selectedObjectIndex < GetParticleSpawnerOptions().Count;

        if (_selectedObjectIndex < 0) return false;

        var filtered = GetFilteredObjects();
        if (_selectedObjectIndex >= filtered.Count) return false;

        var objectName = filtered[_selectedObjectIndex];

        if (_selectedCategory == "Custom Models")
            return objectName == "Load..." || _customModelPaths.ContainsKey(objectName);

        if (_selectedCategory == "Scenery")
            return objectName is SceneryLoadLabel or WorldImportLabel;

        if (_selectedCategory == "Blocks")
        {
            // A block is spawnable as soon as one is selected; variant defaults to first if not chosen
            var blockList = BlockRegistry.Blocks;
            return _selectedObjectIndex >= 0 &&
                   _selectedObjectIndex < blockList.Count &&
                   GetSpawnBlockVariants(blockList[_selectedObjectIndex]).Count > 0;
        }

        if (IsModelCatalogCategory)
        {
            var chars = SelectedModelCatalog;
            if (_selectedObjectIndex < 0 || _selectedObjectIndex >= chars.Count)
                return false;
            if (_selectedCategory == "Model part" && SelectedModelPart == null)
                return false;

            // If the selected texture variant is Custom, a file must have been picked.
            var charEntry = chars[_selectedObjectIndex];
            if (charEntry.TextureVariants.Count > 0)
            {
                int texIdx = _selectedCharTextureIndex >= 0 &&
                             _selectedCharTextureIndex < charEntry.TextureVariants.Count
                    ? _selectedCharTextureIndex : 0;
                if (charEntry.TextureVariants[texIdx].IsCustom &&
                    string.IsNullOrEmpty(_customCharTexturePath))
                    return false;
            }
        }

        return true;
    }

    // ── Event handlers ───────────────────────────────────────────────────────

    private void OnObjectSelected(string objectName)
    {
        if (_selectedCategory == "Scenery" && objectName == WorldImportLabel)
        {
            ImportWorldRequested?.Invoke();
            _isOpen = false;
            return;
        }
        if (_selectedCategory == "Scenery" && objectName == SceneryLoadLabel)
        {
            _currentVariants.Clear();
            OpenSchematicFileDialog();
            return;
        }

        if (_selectedCategory == "Custom Models" && objectName == "Load...")
        {
            _currentVariants.Clear();
            OpenCustomModelFileDialog();
            return;
        }

        // Handle textured primitive selection: add texture option to variants
        if (_selectedCategory == "Primitives" && (objectName is "Plane" or "Cube" or "Sphere" or "Icosphere" or "Torus" or
            "Cylinder" or "Cone"))
        {
            _currentVariants.Clear();
            _currentVariants.Add("None");
            _currentVariants.Add("Load texture...");
            _selectedPrimitiveCubeMapped = false;
            // Reset texture if switching away from textured primitive
            if (_selectedPrimitiveTextureId != 0)
            {
                if (Gl != null) graphics.VeldridTextureAssets.Delete(Gl, _selectedPrimitiveTextureId);
                _selectedPrimitiveTextureId = 0;
            }
            _selectedPrimitiveTexturePath = "";
            _selectedVariantIndex = 0; // Select "None" by default
        }
        else
        {
            _currentVariants.Clear();
            // Clean up texture if switching to non-textured primitive
            if (_selectedPrimitiveTextureId != 0)
            {
                if (Gl != null) graphics.VeldridTextureAssets.Delete(Gl, _selectedPrimitiveTextureId);
                _selectedPrimitiveTextureId = 0;
            }
            _selectedPrimitiveTexturePath = "";
        }
    }

    private void OnBlockSelected(string blockName)
    {
        _currentVariants.Clear();
        var variants = GetSpawnBlockVariants(blockName);
        foreach (var v in variants)
            _currentVariants.Add(v.VariantKey);
    }

    private void OnObjectDoubleClicked(string objectName)
    {
        if (_selectedCategory == "Scenery" && objectName == SceneryLoadLabel)
            return; // single-click already handled in OnObjectSelected

        if (_selectedCategory == "Custom Models" && objectName == "Load...")
            return; // single-click already handled in OnObjectSelected

        TrySpawn();
    }

    /// <summary>
    /// Opens a native file-open dialog filtered to common 3-D model formats.
    /// On success the model is imported via the matching format loader,
    /// added to the scene, and the entry is stored in the custom-model history.
    /// </summary>
    private void OpenCustomModelFileDialog()
    {
        if (Viewport == null || Gl == null) return;

        var result = Dialog.FileOpen(
            core.project.ProjectManager.ModelImportFilter);

        if (result.IsOk && !string.IsNullOrEmpty(result.Path) &&
            core.project.ProjectManager.DetectImportAssetType(result.Path) == ProjectAssetType.Model)
            SpawnWithCursor(() => SpawnCustomModelFromPath(result.Path));
    }

    /// <summary>
    /// Opens a native file-open dialog for Minecraft schematic files.
    /// </summary>
    private void OpenSchematicFileDialog()
    {
        if (Viewport == null || Gl == null) return;

        var result = Dialog.FileOpen(core.project.ProjectManager.SceneryImportFilter);
        if (!result.IsOk || string.IsNullOrEmpty(result.Path)) return;

        string pathToSpawn = ResolveSchematicPathForProject(result.Path);
        string resourcePackId = _spawnResourcePackId;
        SpawnSchematicWithCursor(() => SpawnSchematicFromPathInteractive(pathToSpawn, resourcePackId));
    }

    private string ResolveSchematicPathForProject(string sourcePath)
    {
        var projectManager = ProjectManager ?? core.project.ProjectManager.Instance;
        string fullSourcePath = projectManager.ResolveAssetPath(sourcePath);

        if (ProjectManager == null || !ProjectManager.HasProject)
            return fullSourcePath;

        try
        {
            var existing = ProjectManager.GetProjectAssets().FirstOrDefault(a =>
                ProjectManager.AssetMatchesPath(a, fullSourcePath));
            if (existing != null)
                return ProjectManager.GetAssetFullPath(existing);

            var added = ProjectManager.AddAsset(fullSourcePath, ProjectAssetType.Other);
            return ProjectManager.GetAssetFullPath(added);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not register schematic in project assets: {ex.Message}");
            return fullSourcePath;
        }
    }

    /// <summary>
    /// Loads the model at <paramref name="filePath"/> and spawns the resulting
    /// hierarchy as a child of the scene root.
    ///
    /// Supports:
    ///  - .mimodel / .miobject  — Mine Imator model files (via MineImatorLoader)
    ///  - .json — Minecraft cuboid block models (via BlockModelLoader)
    ///  - .glb / .gltf and all Assimp-supported formats (via AssimpModelLoader)
    ///
    /// <paramref name="textureOverridePath"/> — when not null, overrides the
    /// model's default/embedded texture with this PNG path. Applied directly
    /// during load for <c>.mimodel</c>, and applied afterwards by walking the
    /// resulting hierarchy for Assimp-loaded formats (.glb/.gltf/.fbx/etc.).
    ///
    /// Returns the root <see cref="SceneObject"/> on success, or <c>null</c> on error.
    /// </summary>
    public SceneObject? SpawnCustomModelFromPath(string filePath, string? textureOverridePath = null, bool registerAsset = true)
    {
        if (Viewport == null || Gl == null) return null;

        if (Path.GetExtension(filePath).Equals(".nxObj", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string archivePath = registerAsset ? ResolveModelPathForProject(filePath) : filePath;
                var imported = NxObjectArchive.Import(archivePath, Viewport, this);
                _customArchivePreviews[archivePath] = ProjectSceneSerializer.SerializeObjectForLibrary(imported);
                AddToCustomModelHistory(archivePath, Path.GetFileNameWithoutExtension(archivePath));
                return imported;
            }
            catch (Exception ex)
            {
                _objectImportError = ex.Message;
                return null;
            }
        }

        string pathToSpawn = registerAsset ? ResolveModelPathForProject(filePath) : filePath;

        if (registerAsset && !string.IsNullOrEmpty(textureOverridePath))
        {
            try
            {
                textureOverridePath = ResolveTexturePathForProject(textureOverridePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.Error.WriteLine($"Could not copy model texture to project: {ex.Message}");
                _objectImportError = ex.Message;
                return null;
            }
        }

        string ext = Path.GetExtension(pathToSpawn).ToLowerInvariant();

        SceneObject? root;

        switch (ext)
        {
            case ".json":
                root = LoadCustomBlockModel(pathToSpawn, textureOverridePath);
                break;
            case ".mimodel":
                root = SpawnMineImatorModel(pathToSpawn, textureOverridePath);
                break;
            case ".miobject":
            case ".miproject":
                try
                {
                    root = SpawnMineImatorObject(pathToSpawn, registerAsset, importAudio: registerAsset);
                }
                catch (InvalidDataException ex)
                {
                    Console.Error.WriteLine($"Mine-imator import failed: {ex.Message}");
                    _objectImportError = ex.Message;
                    return null;
                }
                break;
            default:
            {
                root = AssimpModelLoader.Load(Gl, pathToSpawn);

                // AssimpModelLoader always uses whatever diffuse/embedded texture
                // is baked into the GLB/GLTF/etc. material — it has no concept of
                // a texture-variant override. Apply the selected variant here by
                // stomping mesh.TextureId across the loaded hierarchy, mirroring
                // what SpawnMineImatorModel does internally for .mimodel.
                if (root != null && !string.IsNullOrEmpty(textureOverridePath) && File.Exists(textureOverridePath))
                {
                    uint overrideTexId = MineImatorLoader.Instance.LoadTextureFromFile(textureOverridePath);
                    if (overrideTexId != 0)
                        ApplyTextureOverrideToCharacter(root, overrideTexId);
                }

                break;
            }
        }

        if (root == null)
        {
            Console.Error.WriteLine($"Failed to load model: {pathToSpawn}");
            return null;
        }

        // Remember which texture variant was selected (if any) so that
        // ProjectSceneSerializer can persist it and re-apply it the next time
        // this object is re-imported from SourceAssetPath (e.g. on project
        // load) — otherwise a reload always falls back to the source file's
        // own default/embedded texture.
        root.TextureOverridePath = textureOverridePath ?? "";
        RecordSourceNodes(root, new List<int>());

        void RecordSourceNodes(SceneObject node, List<int> path)
        {
            node.SourceAssetPath = pathToSpawn;
            node.SourceNodePath = path.Count == 0 ? null : path.ToList();
            if (string.IsNullOrEmpty(node.TextureOverridePath)) node.TextureOverridePath = root.TextureOverridePath;
            for (int index = 0; index < node.Children.Count; index++)
            {
                path.Add(index);
                RecordSourceNodes(node.Children[index], path);
                path.RemoveAt(path.Count - 1);
            }
        }

        string displayName = Path.GetFileNameWithoutExtension(pathToSpawn);
        if (string.IsNullOrEmpty(root.Name)) root.Name = displayName;

        AddToCustomModelHistory(pathToSpawn, displayName);
        Viewport.SceneObjects.Add(root);
        if (ext is ".miobject" or ".miproject")
            Timeline.Instance?.LoadKeyframesForAllObjects(new[] { root }.Concat(root.GetAllDescendants()));
        return root;
    }

    private SceneObject? LoadCustomBlockModel(string path, string? textureOverridePath = null)
    {
        try
        {
            var warnings = new List<string>();
            var root = BlockModelLoader.Load(Gl!, path, textureOverridePath, message =>
            {
                Console.Error.WriteLine(message);
                warnings.Add(message);
            });
            if (warnings.Count > 0) _objectImportError = string.Join(Environment.NewLine, warnings.Distinct());
            return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        {
            _objectImportError = $"Block model import failed: {ex.Message}";
            Console.Error.WriteLine(_objectImportError);
            return null;
        }
    }

    private string ResolveModelPathForProject(string sourcePath)
    {
        var projectManager = ProjectManager ?? core.project.ProjectManager.Instance;
        string fullSourcePath = projectManager.ResolveAssetPath(sourcePath);

        if (ProjectManager == null || !ProjectManager.HasProject)
            return fullSourcePath;

        try
        {
            var existing = ProjectManager.GetProjectAssets().FirstOrDefault(a =>
                ProjectManager.AssetMatchesPath(a, fullSourcePath));
            if (existing != null)
            {
                if (existing.AssetType == ProjectAssetType.Model)
                    ProjectManager.EnsureModelAssetIntegrity(existing);
                return ProjectManager.GetAssetFullPath(existing);
            }

            var added = ProjectManager.AddAsset(fullSourcePath, ProjectAssetType.Model);
            return ProjectManager.GetAssetFullPath(added);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not register model in project assets: {ex.Message}");
            return fullSourcePath;
        }
    }

    /// <summary>
    /// Loads a Mine Imator .mimodel file and creates a CharacterSceneObject.
    /// When <paramref name="textureOverridePath"/> is non-null, replaces the base
    /// skin without changing separately textured overlays or accessories.
    /// </summary>
    private SceneObject? SpawnMineImatorModel(string filePath, string? textureOverridePath = null)
    {
        var loader = MineImatorLoader.Instance;
        var model  = loader.LoadModel(filePath);
        if (model == null) return null;

        var character = loader.CreateCharacterFromModel(model);
        if (character == null) return null;

        character.Name = model.Name ?? Path.GetFileNameWithoutExtension(filePath);
        character.SourceAssetPath = filePath;
        character.AssignObjectId();

        if (!string.IsNullOrEmpty(textureOverridePath) && File.Exists(textureOverridePath))
        {
            uint overrideTexId = loader.LoadTextureFromFile(textureOverridePath, makeSquare: true);
            if (overrideTexId != 0)
                MineImatorLoader.ApplyTextureOverrideToScene(character, overrideTexId, model.GetTexture());
        }

        return character;
    }

    /// <summary>
    /// Walks the full scene-object hierarchy of <paramref name="root"/> and
    /// replaces the skin texture on every bone/mesh that already carries a
    /// non-zero <c>TextureId</c>.
    ///
    /// For <see cref="MiBoneSceneObject"/> nodes the override is also written
    /// into the stored shape data so it survives bend-angle regeneration.
    /// </summary>
    private static void ApplyTextureOverrideToCharacter(SceneObject root, uint textureId)
    {
        if (root is MiBoneSceneObject miBone)
        {
            miBone.OverrideTexture(textureId);
        }
        else
        {
            foreach (var mesh in root.Visuals.Where(mesh => mesh.TextureId != 0))
            {
                mesh.TextureId = textureId;
            }
        }

        foreach (var child in root.Children)
            ApplyTextureOverrideToCharacter(child, textureId);
    }

    /// <summary>
    /// Loads a Mine Imator .miobject file and creates a scene hierarchy.
    /// </summary>
    private SceneObject? SpawnMineImatorObject(string filePath, bool importBackground, bool importAudio = false)
    {
        var loader   = MineImatorLoader.Instance;
        var miObject = loader.LoadMiObject(filePath);
        if (miObject == null) return null;

        var warnings = new List<string>();
        var scene = loader.CreateSceneFromMiObject(miObject, SpawnMiObjectItemViaSpawnMenu, warnings.Add,
            path => BuildImportedScenery(path));
        if (scene == null) return null;
        if (importBackground)
            Viewport?.PropertiesPanel?.ImportMineImatorBackground(miObject, warnings.Add);
        if (importAudio && (miObject.Timelines ?? []).Any(MiObjectFeatureMapper.IsAudio))
        {
            if (Timeline.Instance is { } timeline)
                timeline.ImportMineImatorAudio(miObject, warnings.Add);
            else
                MiObjectFeatureMapper.Report("MIObject audio could not be imported: the audio timeline is unavailable.", warnings.Add);
        }
        if (warnings.Count > 0) _objectImportError = string.Join(Environment.NewLine, warnings.Distinct());

        scene.Name = Path.GetFileNameWithoutExtension(filePath);
        scene.SourceAssetPath = filePath;
        scene.AssignObjectId();
        return scene;
    }

    private SceneObject? SpawnMiObjectItemViaSpawnMenu(MiTemplate template, MiTimeline timeline,
        IReadOnlyDictionary<string, MiResource> resourceInfoById, string objectDirectory)
    {
        if (Viewport == null || Gl == null || template?.Item == null)
            return null;
        var selection = MiObjectItemSelection.Resolve(template, timeline, GetFirstTimelineKeyframe(timeline),
            resourceInfoById, objectDirectory);
        if (selection == null || !File.Exists(selection.TexturePath))
            return null;
        string texturePath = selection.TexturePath;

        ImageResult image;
        try
        {
            image = ImageResult.FromMemory(File.ReadAllBytes(texturePath), ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to load MIObject item texture '{texturePath}': {ex.Message}");
            return null;
        }

        int texWidth = image.Width;
        int texHeight = image.Height;
        int columns = selection.Columns;
        int rows = selection.Rows;
        int cellWidth = Math.Max(1, texWidth / columns);
        int cellHeight = Math.Max(1, texHeight / rows);

        int columnIndex = selection.ColumnIndex;
        int rowIndex = selection.RowIndex;

        byte[] tilePixels = ExtractItemSheetTile(image.Data, texWidth, texHeight,
            columnIndex * cellWidth, rowIndex * cellHeight, cellWidth, cellHeight);

        string sheetKey = ItemsAtlas.BuildTemporaryItemSheetKey(texturePath, columns, rows);
        if (!ItemsAtlas.TryRegisterTemporaryItemSheet(sheetKey, texturePath, columns, rows))
            return null;

        string keyBase = Path.GetFileNameWithoutExtension(texturePath);
        if (string.IsNullOrWhiteSpace(keyBase))
            keyBase = timeline.Name;
        if (string.IsNullOrWhiteSpace(keyBase))
            keyBase = "miobject_item";

        string key = $"miobject:{SanitizeCustomItemKey(keyBase)}_{columnIndex}_{rowIndex}";
        while (ItemsAtlas.Textures.ContainsKey(key))
            key = $"miobject:{SanitizeCustomItemKey(keyBase)}_{columnIndex}_{rowIndex}_{_customItemTextureCounter++}";

        if (!ItemsAtlas.TryRegisterTemporaryItemTile(sheetKey, key, columnIndex, rowIndex))
            return null;

        var obj = SpawnItemObject(key, ItemAtlasSource.ItemAtlas, template.Item.ThreeD);
        if (obj == null)
            return null;

        Viewport.SceneObjects.Remove(obj);
        obj.Name = !string.IsNullOrWhiteSpace(timeline.Name) ? timeline.Name : "Item";
        obj.ObjectType = "Item";
        obj.ItemFaceCamera = template.Item.FaceCamera;
        obj.PivotOffset = ExtrudedItemMesh.GetDefaultPivotOffset(cellWidth, cellHeight);
        obj.ResourcePackId = "";
        obj.TemporaryItemSheetPath = texturePath;
        obj.TemporaryItemSheetCacheKey = sheetKey;
        obj.TemporaryItemSheetColumns = columns;
        obj.TemporaryItemSheetRows = rows;
        obj.TemporaryItemSheetColumnIndex = columnIndex;
        obj.TemporaryItemSheetRowIndex = rowIndex;
        return obj;
    }

    public bool EnsureTemporaryItemSheetTile(ProjectSceneObjectEntry entry, string tileKey)
    {
        if (string.IsNullOrWhiteSpace(tileKey) || ItemsAtlas.Textures.ContainsKey(tileKey))
            return true;
        if (string.IsNullOrWhiteSpace(entry.TemporaryItemSheetPath) ||
            entry.TemporaryItemSheetColumns <= 0 || entry.TemporaryItemSheetRows <= 0)
            return false;

        string sheetPath = ProjectManager?.ResolveProjectPath(entry.TemporaryItemSheetPath) ?? entry.TemporaryItemSheetPath;
        string sheetKey = !string.IsNullOrWhiteSpace(entry.TemporaryItemSheetCacheKey)
            ? entry.TemporaryItemSheetCacheKey
            : ItemsAtlas.BuildTemporaryItemSheetKey(sheetPath, entry.TemporaryItemSheetColumns, entry.TemporaryItemSheetRows);

        if (!ItemsAtlas.TryRegisterTemporaryItemSheet(sheetKey, sheetPath, entry.TemporaryItemSheetColumns, entry.TemporaryItemSheetRows))
            return false;

        return ItemsAtlas.TryRegisterTemporaryItemTile(sheetKey, tileKey,
            entry.TemporaryItemSheetColumnIndex, entry.TemporaryItemSheetRowIndex);
    }

    private static MiKeyframe? GetFirstTimelineKeyframe(MiTimeline timeline)
    {
        if (timeline.Keyframes == null || timeline.Keyframes.Count == 0)
            return null;

        if (timeline.Keyframes.TryGetValue("0", out var zeroFrame) && zeroFrame != null)
            return zeroFrame;

        return timeline.Keyframes
            .OrderBy(kv => int.TryParse(kv.Key, out var n) ? n : int.MaxValue)
            .Select(kv => kv.Value)
            .FirstOrDefault(kf => kf != null);
    }

    private static byte[] ExtractItemSheetTile(byte[] rgbaPixels, int imageWidth, int imageHeight,
        int startX, int startY, int tileWidth, int tileHeight)
    {
        var tilePixels = new byte[tileWidth * tileHeight * 4];

        for (int y = 0; y < tileHeight; y++)
        {
            int srcIndex = ((startY + y) * imageWidth + startX) * 4;
            int dstIndex = y * tileWidth * 4;
            System.Buffer.BlockCopy(rgbaPixels, srcIndex, tilePixels, dstIndex, tileWidth * 4);
        }

        return tilePixels;
    }

    private void SpawnCustomModel(string objectName)
    {
        if (objectName == "Load...")
        {
            OpenCustomModelFileDialog();
            return;
        }

        // Re-spawn a model from the history list.
        if (_customModelPaths.TryGetValue(objectName, out string? path))
        {
            SpawnWithCursor(() => SpawnCustomModelFromPath(path));
            _isOpen = false;
        }
    }

    private void SpawnScenery(string objectName)
    {
        if (objectName == WorldImportLabel)
        {
            ImportWorldRequested?.Invoke();
            _isOpen = false;
            return;
        }
        if (objectName != SceneryLoadLabel) return;
        OpenSchematicFileDialog();
    }

    /// <summary>
    /// Loads a schematic file in response to a direct user action (the file-open
    /// dialog, or double-clicking it in the content browser). Unlike
    /// <see cref="SpawnSchematicFromPath"/>, if the file contains invalid/corrupt
    /// data and loading fails, this shows a Retry/Cancel dialog asking the user
    /// whether they want to try loading it again, instead of silently giving up.
    /// </summary>
    public SceneObject? SpawnSchematicFromPathInteractive(string filePath, string resourcePackId = "")
    {
        var root = SpawnSchematicFromPath(filePath, resourcePackId);
        if (root == null)
        {
            _pendingSchematicRetryPath = filePath;
            _pendingSchematicRetryResourcePackId = resourcePackId;
            _pendingSchematicRetryError = _lastSchematicLoadError ?? Localization.T("text.panel.spawn.the_file_could_not_be_loaded");
        }
        return root;
    }

    /// <summary>
    /// Renders the "schematic failed to load, try again?" confirmation popup.
    /// Safe to call every frame; it only opens/draws when a retry is pending.
    /// </summary>
    private void RenderSchematicLoadRetryDialog()
    {
        if (_pendingSchematicRetryPath != null)
            ImGui.OpenPopup("##schematicLoadRetryConfirm");

        ImGuiViewportPtr mainViewport = ImGui.GetMainViewport();
        Vector2 center = new Vector2(
            mainViewport.WorkPos.X + mainViewport.WorkSize.X * 0.5f,
            mainViewport.WorkPos.Y + mainViewport.WorkSize.Y * 0.5f);
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowViewport(mainViewport.ID);

        bool popupOpen = true;
        if (!ImGui.BeginPopupModal("##schematicLoadRetryConfirm", ref popupOpen, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        if (_pendingSchematicRetryPath != null)
        {
            string fileName = Path.GetFileName(_pendingSchematicRetryPath);
            UiText.Wrapped(Localization.Format("text.panel.spawn.failed_to_load_schematic", fileName));
            UiText.Wrapped(Localization.DisplayText(_pendingSchematicRetryError ?? Localization.T("text.panel.spawn.the_file_contains_invalid_data")));
            ImGui.Separator();
            UiText.Wrapped(Localization.T("text.panel.spawn.do_you_want_to_try_loading_it_again"));

            if (ImGui.Button(Localization.Label("text.panel.spawn.retry", "Retry"), new Vector2(120, 0)))
            {
                string retryPath = _pendingSchematicRetryPath;
                string retryPack = _pendingSchematicRetryResourcePackId;

                var root = SpawnSchematicFromPath(retryPath, retryPack);
                if (root == null)
                {
                    // Still failing — keep the popup open with the fresh error.
                    _pendingSchematicRetryError = _lastSchematicLoadError ?? Localization.T("text.panel.spawn.the_file_could_not_be_loaded");
                }
                else
                {
                    _pendingSchematicRetryPath = null;
                    _pendingSchematicRetryError = null;
                    _isOpen = false;
                    ImGui.CloseCurrentPopup();
                    SpawnSchematicWithCursor(() => root, root);
                }
            }

            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.common.cancel", "Cancel"), new Vector2(120, 0)))
            {
                Console.Error.WriteLine($"Gave up loading schematic: {_pendingSchematicRetryPath}");
                _pendingSchematicRetryPath = null;
                _pendingSchematicRetryError = null;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    /// <summary>
    /// Loads schematics (preferring compatible meshcache sidecars) or standalone
    /// meshcache files and spawns them as a merged scenery object.
    /// </summary>
    public SceneObject? SpawnSchematicFromPath(string filePath, string resourcePackId = "")
        => BuildSchematicFromPath(filePath, resourcePackId, addToScene: true);

    /// <summary>Builds scenery for a Mine-imator import, honoring the template's repeat and randomize settings.</summary>
    private SceneObject? BuildImportedScenery(string path)
    {
        var repeat = MiObjectFeatureMapper.PendingSceneryRepeat;
        if (repeat == null) return BuildSchematicFromPath(path, "", addToScene: false);
        (_sceneryTileX, _sceneryTileY, _sceneryTileZ, _sceneryRandomize) = (repeat.X, repeat.Y, repeat.Z, repeat.Randomize);
        try
        {
            var root = BuildSchematicFromPath(path, "", addToScene: false);
            if (root != null)
            {
                root.TileX = repeat.X;
                root.TileY = repeat.Y;
                root.TileZ = repeat.Z;
                root.SceneryRandomize = repeat.Randomize;
            }
            return root;
        }
        finally
        {
            (_sceneryTileX, _sceneryTileY, _sceneryTileZ, _sceneryRandomize) = (1, 1, 1, false);
        }
    }

    // Per-spawn scenery repeat/randomize settings read by BuildSchematicSteps (spawning is synchronous).
    private int _sceneryTileX = 1, _sceneryTileY = 1, _sceneryTileZ = 1;
    private bool _sceneryRandomize;

    /// <summary>Spawns a schematic repeated tileX*tileY*tileZ times, optionally with randomized block rotations.</summary>
    public SceneObject? SpawnSchematicFromPath(string filePath, string resourcePackId,
        int tileX, int tileY, int tileZ, bool randomize)
    {
        (_sceneryTileX, _sceneryTileY, _sceneryTileZ, _sceneryRandomize) = (tileX, tileY, tileZ, randomize);
        try
        {
            var root = SpawnSchematicFromPath(filePath, resourcePackId);
            if (root != null)
            {
                root.TileX = Math.Clamp(tileX, 1, SceneObject.MaxTilesPerAxis);
                root.TileY = Math.Clamp(tileY, 1, SceneObject.MaxTilesPerAxis);
                root.TileZ = Math.Clamp(tileZ, 1, SceneObject.MaxTilesPerAxis);
                root.SceneryRandomize = randomize;
            }
            return root;
        }
        finally
        {
            (_sceneryTileX, _sceneryTileY, _sceneryTileZ, _sceneryRandomize) = (1, 1, 1, false);
        }
    }

    /// <summary>
    /// Mine-imator "randomize": blocks with several weighted model variants (random rotations)
    /// pick one per position instead of always using the first.
    /// </summary>
    private void RandomizeSceneryVariants(VariantRenderInfo?[] voxels, int width, int length,
        string resourcePackId, Dictionary<string, VariantRenderInfo> variantCache)
    {
        var alternatives = new Dictionary<(string Block, string State), VariantRenderInfo[]>();
        for (int i = 0; i < voxels.Length; i++)
        {
            if (voxels[i] is not { } info || info.BlockName is "water" or "lava") continue;
            var key = (info.BlockName, info.Variant.StateKey ?? info.Variant.VariantKey);
            if (!alternatives.TryGetValue(key, out var choices))
            {
                var weighted = BlockRegistry.GetImportVariants(info.BlockName, resourcePackId)
                    .Where(v => string.Equals(v.StateKey ?? v.VariantKey, key.Item2, StringComparison.Ordinal))
                    .ToList();
                choices = weighted.Count > 1 && weighted.All(v => string.IsNullOrEmpty(v.CemPath))
                    ? weighted.Select(v => GetOrCreateVariantRenderInfo(info.BlockName, v, variantCache)).ToArray()
                    : [];
                alternatives[key] = choices;
            }
            if (choices.Length < 2) continue;
            int x = i % width, z = i / width % length, y = i / (width * length);
            uint hash = unchecked((uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791));
            hash ^= hash >> 13; hash = unchecked(hash * 0x5bd1e995); hash ^= hash >> 15;
            voxels[i] = choices[hash % (uint)choices.Length];
        }
    }

    internal SceneObject CreateSchematicPreview(string filePath, string resourcePackId)
        => BuildSchematicFromPath(filePath, resourcePackId, addToScene: false) ??
           throw new InvalidDataException(_lastSchematicLoadError ?? "The terrain could not be meshed.");

    private SceneObject? BuildSchematicFromPath(string filePath, string resourcePackId, bool addToScene,
        SchematicDebrisRegion? cutout = null, List<TerrainDebrisCell>? debris = null)
    {
        if (Viewport == null || Gl == null) return null;
        _lastSchematicLoadError = null;
        bool isCache = MeshCacheData.IsCache(filePath);
        string? cachePath = cutout != null ? null : isCache ? filePath : MeshCacheData.FindSidecar(filePath);
        if (cachePath != null && !isCache && CtmAtlas.HasRules(resourcePackId))
            cachePath = null;
        if (cachePath != null)
        {
            try
            {
                var cached = BuildMeshCache(cachePath, filePath, resourcePackId);
                if (addToScene) Viewport.SceneObjects.Add(cached);
                return cached;
            }
            catch (Exception ex) when (IsMeshCacheLoadError(ex))
            {
                Console.Error.WriteLine($"Failed loading meshcache '{cachePath}': {ex.Message}");
                if (isCache)
                {
                    _lastSchematicLoadError = ex.Message;
                    return null;
                }
                Console.Error.WriteLine($"Rebuilding schematic '{filePath}' without its meshcache.");
            }
        }
        SchematicData schematic;
        try
        {
            schematic = SchematicData.Load(filePath);
        }
        catch (Exception ex)
        {
            _lastSchematicLoadError = Localization.Format("text.panel.spawn.the_schematic_data_could_not_be_read", ex.Message);
            Console.Error.WriteLine($"Failed reading schematic '{filePath}': {ex.Message}");
            return null;
        }
        using var build = new SchematicPreviewBuild(this, filePath, resourcePackId,
            Task.FromResult<SchematicData?>(schematic), CancellationToken.None, cutout, debris);
        while (!build.Advance())
            build.PendingTask?.GetAwaiter().GetResult();
        if (build.Error != null)
        {
            _lastSchematicLoadError = build.Error;
            Console.Error.WriteLine($"Schematic '{filePath}': {build.Error}");
            return null;
        }
        var root = build.TakeResult() ??
            throw new InvalidDataException("The terrain could not be meshed.");
        if (addToScene) Viewport.SceneObjects.Add(root);
        return root;
    }

    internal SchematicPreviewBuild CreateWorldPreviewBuild(WorldVolume volume, WorldBlockFilter filter,
        string resourcePackId, CancellationToken token)
    {
        var snapshot = new WorldBlockFilter { Enabled = filter.Enabled, Mode = filter.Mode };
        snapshot.FilteredBlocks.UnionWith(filter.FilteredBlocks);
        var data = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var filtered = volume.ApplyFilter(snapshot);
            if (filtered.NonAirCount == 0) return null;
            string path = Path.Combine(Path.GetTempPath(), $"nuxi-world-preview-{Guid.NewGuid():N}.schem");
            try
            {
                filtered.SaveSchematic(path);
                token.ThrowIfCancellationRequested();
                return SchematicData.Load(path);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }, token);
        return new SchematicPreviewBuild(this, "World preview", resourcePackId, data, token);
    }

    internal sealed class SchematicPreviewBuild : IDisposable
    {
        private readonly SpawnMenu _owner;
        private readonly string _resourcePackId;
        private readonly IEnumerator<Task> _steps;
        private readonly CancellationTokenSource _cancellation;
        private SceneObject? _result;
        internal Task? PendingTask { get; private set; }
        internal string? Error { get; private set; }

        internal SchematicPreviewBuild(SpawnMenu owner, string path, string resourcePackId,
            Task<SchematicData?> data, CancellationToken token,
            SchematicDebrisRegion? cutout = null, List<TerrainDebrisCell>? debris = null, BuildGrid? buildGrid = null)
        {
            _owner = owner;
            _resourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(resourcePackId);
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            _steps = owner.BuildSchematicSteps(path, _resourcePackId, data, _cancellation.Token,
                root => _result = root, error => Error = error, cutout, debris, buildGrid).GetEnumerator();
        }

        internal bool Advance()
        {
            if (PendingTask is { IsCompleted: false }) return false;
            PendingTask?.GetAwaiter().GetResult();
            string previous = _owner._spawnResourcePackId;
            _owner._spawnResourcePackId = _resourcePackId;
            try
            {
                if (!_steps.MoveNext()) return true;
                PendingTask = _steps.Current;
                return false;
            }
            finally { _owner._spawnResourcePackId = previous; }
        }

        internal SceneObject? TakeResult()
        {
            var result = _result;
            _result = null;
            return result;
        }

        public void Dispose()
        {
            _cancellation.Cancel();
            _steps.Dispose();
            _cancellation.Dispose();
            if (_result != null)
                foreach (var mesh in _result.Visuals) mesh.Dispose();
            if (PendingTask != null)
                _ = PendingTask.ContinueWith(task => Console.Error.WriteLine($"World preview: {task.Exception}"),
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }

    private IEnumerable<Task> BuildSchematicSteps(string filePath, string normalizedResourcePackId,
        Task<SchematicData?> data, CancellationToken token, Action<SceneObject> completed, Action<string> failed,
        SchematicDebrisRegion? cutout, List<TerrainDebrisCell>? debris, BuildGrid? buildGrid)
    {
        yield return data;
        token.ThrowIfCancellationRequested();
        var schematic = data.GetAwaiter().GetResult();
        vec3 meshOffset = vec3.Zero;
        if (buildGrid != null) schematic = buildGrid.Compose(out meshOffset);
        if (schematic == null) yield break;
        SceneObject? root = null;
        try
        {
            int width = schematic.Width;
            int height = schematic.Height;
            int length = schematic.Length;
            int total = schematic.Count;
            var variantCache = new Dictionary<string, VariantRenderInfo>(StringComparer.OrdinalIgnoreCase);
            var voxelInfos = new VariantRenderInfo?[total];
            // Minecraft fluid "level" state (0-7 = flowing amount, 8-15 = falling) per voxel.
            // Only meaningful when the voxel's VariantRenderInfo.BlockName is "water"/"lava";
            // populated by both loaders below. Kept out of VariantRenderInfo/variantCache since
            // fluid geometry depends on neighbouring voxels, not just the block's own variant,
            // so it can't be precomputed/shared the way cube-face geometry is.
            var liquidLevels = new int[total];
            var availableBlocks = new HashSet<string>(BlockRegistry.Blocks, StringComparer.OrdinalIgnoreCase);

            if (schematic is { Blocks.Length: 0, Palette: { } palette })
            {
                foreach (var step in LoadModernPaletteBlocks(
                    palette,
                    schematic.PaletteIndices,
                    total,
                    width,
                    length,
                    availableBlocks,
                    variantCache,
                    voxelInfos,
                    liquidLevels))
                {
                    token.ThrowIfCancellationRequested();
                    yield return Task.CompletedTask;
                }
            }
            else
            {
                foreach (var step in LoadLegacyBlocks(
                    schematic,
                    width,
                    height,
                    length,
                    total,
                    availableBlocks,
                    variantCache,
                    voxelInfos,
                    liquidLevels))
                {
                    token.ThrowIfCancellationRequested();
                    yield return Task.CompletedTask;
                }
            }

            int tileX = Math.Clamp(_sceneryTileX, 1, SceneObject.MaxTilesPerAxis);
            int tileY = Math.Clamp(_sceneryTileY, 1, SceneObject.MaxTilesPerAxis);
            int tileZ = Math.Clamp(_sceneryTileZ, 1, SceneObject.MaxTilesPerAxis);
            if (tileX > 1 || tileY > 1 || tileZ > 1)
            {
                long tiledTotal = (long)width * tileX * height * tileY * length * tileZ;
                if (tiledTotal > 67_108_864L)
                    throw new InvalidDataException("The repeated schematic is too large.");
                int sourceWidth = width, sourceHeight = height, sourceLength = length;
                width = sourceWidth * tileX;
                height = sourceHeight * tileY;
                length = sourceLength * tileZ;
                total = (int)tiledTotal;
                var tiledInfos = new VariantRenderInfo?[total];
                var tiledLevels = new int[total];
                for (int y = 0; y < height; y++)
                    for (int z = 0; z < length; z++)
                        for (int x = 0; x < width; x++)
                        {
                            int sourceIndex = (y % sourceHeight * sourceLength + z % sourceLength) * sourceWidth + x % sourceWidth;
                            int targetIndex = (y * length + z) * width + x;
                            tiledInfos[targetIndex] = voxelInfos[sourceIndex];
                            tiledLevels[targetIndex] = liquidLevels[sourceIndex];
                        }
                voxelInfos = tiledInfos;
                liquidLevels = tiledLevels;
            }
            if (_sceneryRandomize)
                RandomizeSceneryVariants(voxelInfos, width, length, normalizedResourcePackId, variantCache);

            if (cutout != null)
                ExtractTerrainDebris(cutout, schematic, voxelInfos, normalizedResourcePackId, debris);

            string baseName = Path.GetFileNameWithoutExtension(filePath);
            int nextNum = GetNextAvailableObjectNumber(baseName);
            string fullName = nextNum > 1 ? $"{baseName}{nextNum}" : baseName;

            root = new SceneObject
            {
                Name = fullName,
                ObjectType = "Schematic",
                SpawnCategory = "Scenery",
                SchematicDimensions = new vec3(width, height, length),
                ResourcePackId = normalizedResourcePackId,
                SourceAssetPath = filePath,
                SceneryCutout = cutout,
                Position = vec3.Zero,
                PivotOffset = vec3.Zero,
                InheritPivotOffset = false
            };
            root.AssignObjectId();

            float originX = (width - 1) * 0.5f;
            float originZ = (length - 1) * 0.5f;

            var largeChestPlacements = new LargeChestPlacementSet();
            foreach (var step in BuildLargeChestPlacements(
                voxelInfos,
                width,
                height,
                length,
                originX,
                originZ,
                variantCache, largeChestPlacements))
            {
                token.ThrowIfCancellationRequested();
                yield return Task.CompletedTask;
            }

            // Snapshot atlas lookups before handing immutable render templates to the worker.
            var fluids = new Dictionary<string, LiquidTextures>(StringComparer.OrdinalIgnoreCase);
            foreach (string fluid in new[] { "water", "lava" })
                fluids.Add(fluid, ResolveLiquidTextures(fluid, normalizedResourcePackId));
            var merge = Task.Run(() => MergeSchematic(voxelInfos, liquidLevels, width, height, length,
                largeChestPlacements, fluids, token), token);
            yield return merge;
            var merged = merge.GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            if (merged.Count == 0 && schematic.EmbeddedModels.Length == 0 && cutout == null && buildGrid == null)
            {
                failed(Localization.T("text.panel.spawn.the_schematic_had_no_spawnable_blocks"));
                yield break;
            }

            // Classify the actual diffuse handle, which may be a fallback from
            // a different logical key (for example a missing fluid flow texture).
            var texIdToKey = new Dictionary<uint, string>();
            foreach (var kv in TerrainAtlas.Textures)
                texIdToKey[kv.Value] = kv.Key;

            foreach (var kv in merged)
            {
                token.ThrowIfCancellationRequested();
                var acc = kv.Value;
                if (acc.Vertices.Count == 0) continue;

                uint textureId = kv.Key.TextureId;
                byte autoEmissionLevel = kv.Key.AutoEmissionLevel;

                var mesh = new Mesh(Gl)
                {
                    TextureId = textureId,
                    MinecraftTextureKey = kv.Key.MinecraftTextureKey,
                    TerrainWindKind = kv.Key.TerrainWindKind,
                    EndPortalSurface = kv.Key.EndPortalSurface,
                    MinecraftItemTexture = kv.Key.MinecraftItemTexture,
                    BaseTint = kv.Key.Tint,
                    Albedo = kv.Key.Tint,
                    BiomeTint = kv.Key.BiomeTint,
                    AnimationKey = TerrainAtlas.GetAnimationKey(textureId),
                    IsTranslucent = kv.Key.IsTranslucent ||
                                    (texIdToKey.TryGetValue(textureId, out string? texKey) &&
                                     TerrainAtlas.IsTextureTranslucent(texKey))
                };
                mesh.AutoEmissionLevel = autoEmissionLevel;
                if (acc.AutoEmissionCenters != null)
                    mesh.AutoEmissionCenters.AddRange(meshOffset == vec3.Zero
                        ? acc.AutoEmissionCenters : acc.AutoEmissionCenters.Select(v => v + meshOffset));
                mesh.Vertices.AddRange(meshOffset == vec3.Zero
                    ? acc.Vertices : acc.Vertices.Select(v => v + meshOffset));
                mesh.Normals.AddRange(acc.Normals);
                mesh.TexCoords.AddRange(acc.TexCoords);
                mesh.Upload();
                root.AddMesh(mesh);
                yield return Task.CompletedTask;
            }

            if (schematic.EmbeddedModels.Length > 0)
            {
                using var specialImporter = new WorldSpecialBlockImporter(this, normalizedResourcePackId, []);
                specialImporter.AddEmbedded(schematic.EmbeddedModels, root);
            }
            root.ApplyMaterialSettingsToMeshes();

            if (root.Visuals.Count == 0 && cutout == null && buildGrid == null)
            {
                failed(Localization.T("text.panel.spawn.the_schematic_produced_no_renderable_geometry"));
                yield break;
            }

            completed(root);
            root = null;
        }
        finally
        {
            if (root != null)
                foreach (var mesh in root.Visuals) mesh.Dispose();
        }
    }

    private static Dictionary<MeshBatchKey, MeshAccumulator> MergeSchematic(
        VariantRenderInfo?[] voxels, int[] liquidLevels, int width, int height, int length,
        LargeChestPlacementSet chests, Dictionary<string, LiquidTextures> fluids, CancellationToken token)
    {
        var merged = new Dictionary<MeshBatchKey, MeshAccumulator>();
        float originX = (width - 1) * 0.5f, originZ = (length - 1) * 0.5f;
        for (int y = 0; y < height; y++)
        for (int z = 0; z < length; z++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int index = (y * length + z) * width + x;
                if (chests.SkippedIndices.Contains(index)) continue;
                if (chests.ByAnchorIndex.TryGetValue(index, out var chest))
                {
                    foreach (var template in chest.Info.Templates)
                        AppendTemplate(GetOrCreateAccumulator(merged, template.TextureId, chest.Info.AutoEmissionLevel,
                            template.Tint, template.MinecraftTextureKey, template.MinecraftItemTexture, template.BiomeTint,
                            template.TerrainWindKind, template.EndPortalSurface, template.IsTranslucent),
                            template, chest.Px, chest.Py, chest.Pz);
                    continue;
                }
                var info = voxels[index];
                if (info == null) continue;
                float px = x - originX, py = y + 0.5f, pz = z - originZ;
                if (fluids.TryGetValue(info.BlockName, out var fluid))
                    EmitLiquidVoxel(merged, voxels, liquidLevels, width, height, length, x, y, z,
                        px, py, pz, info.BlockName, liquidLevels[index], info.AutoEmissionLevel, fluid);
                else if (info.IsCullableCube && info.CubeFaces != null)
                    EmitCubeFacesWithCulling(merged, info, info.CubeFaces, voxels, width, height, length,
                        x, y, z, px, py, pz);
                else
                {
                    foreach (var template in info.Templates)
                        AppendTemplate(GetOrCreateAccumulator(merged, template.TextureId, info.AutoEmissionLevel,
                            template.Tint, template.MinecraftTextureKey, template.MinecraftItemTexture, template.BiomeTint,
                            template.TerrainWindKind, template.EndPortalSurface, template.IsTranslucent), template, px, py, pz);
                    if (info.ModelFaces != null)
                        foreach (var face in info.ModelFaces)
                            if (face.Material.Ctm != null)
                                EmitFace(merged, face.Material, face.Quad, face.Normal, new vec3(px, py, pz),
                                    info.AutoEmissionLevel, new TerrainCtmNeighbors(voxels, new(width, height, length),
                                        new(x, y, z), info.BlockName, face.FaceName, face.Material.MinecraftTextureKey,
                                        face.Quad.Item1, face.Quad.Item3, face.Normal,
                                        face.Material.Ctm.ConnectByTexture));
                }
            }
        }
        return merged;
    }

    private sealed class LargeChestPlacement
    {
        public required VariantRenderInfo Info;
        public float Px;
        public float Py;
        public float Pz;
    }

    private sealed class LargeChestPlacementSet
    {
        public readonly Dictionary<int, LargeChestPlacement> ByAnchorIndex = new();
        public readonly HashSet<int> SkippedIndices = new();
    }

    private IEnumerable<int> BuildLargeChestPlacements(
        VariantRenderInfo?[] voxelInfos,
        int width,
        int height,
        int length,
        float originX,
        float originZ,
        Dictionary<string, VariantRenderInfo> variantCache,
        LargeChestPlacementSet result)
    {
        int layerSize = width * length;
        int total = voxelInfos.Length;
        var processed = new HashSet<int>();

        for (int index = 0; index < total; index++)
        {
            if ((index & 2047) == 0) yield return index;
            if (processed.Contains(index))
                continue;

            var info = voxelInfos[index];
            if (info == null)
                continue;

            if (!IsChestType(info.BlockName))
                continue;

            if (!TryGetVariantFacing(info.Variant, out string? facing) || string.IsNullOrEmpty(facing))
                continue;

            int y = index / layerSize;
            int rem = index % layerSize;
            int z = rem / width;
            int x = rem % width;

            (int dx, int dz)[] pairAxis = facing switch
            {
                "north" or "south" => new[] { (1, 0), (-1, 0) },
                "east" or "west" => new[] { (0, 1), (0, -1) },
                _ => Array.Empty<(int, int)>()
            };

            int pairIndex = -1;
            int pairX = 0;
            int pairZ = 0;

            foreach (var (dx, dz) in pairAxis)
            {
                int nx = x + dx;
                int nz = z + dz;
                if (nx < 0 || nz < 0 || nx >= width || nz >= length)
                    continue;

                int nIndex = y * layerSize + nz * width + nx;
                var other = voxelInfos[nIndex];
                if (other == null || !IsChestType(other.BlockName))
                    continue;

                if (!string.Equals(other.BlockName, info.BlockName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!TryGetVariantFacing(other.Variant, out string? otherFacing) ||
                    !string.Equals(otherFacing, facing, StringComparison.OrdinalIgnoreCase))
                    continue;

                pairIndex = nIndex;
                pairX = nx;
                pairZ = nz;
                break;
            }

            if (pairIndex < 0)
                continue;

            processed.Add(index);
            processed.Add(pairIndex);

            if (!TryCreateLargeChestRenderInfo(info.BlockName, facing, variantCache, out var largeInfo) || largeInfo == null)
                continue;

            int anchor = Math.Min(index, pairIndex);
            float cx = (x + pairX) * 0.5f;
            float cz = (z + pairZ) * 0.5f;

            result.ByAnchorIndex[anchor] = new LargeChestPlacement
            {
                Info = largeInfo,
                Px = cx - originX,
                Py = y + 0.5f,
                Pz = cz - originZ
            };

            result.SkippedIndices.Add(index);
            result.SkippedIndices.Add(pairIndex);
            result.SkippedIndices.Remove(anchor);
            yield return index;
        }
    }

    private static bool IsChestType(string blockName)
    {
        return string.Equals(blockName, "chest", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(blockName, "trapped_chest", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetVariantFacing(BlockVariantEntry variant, out string? facing)
    {
        var props = ParseVariantKeyProperties(variant.VariantKey);
        if (props.TryGetValue("facing", out string? v) && !string.IsNullOrWhiteSpace(v))
        {
            facing = v;
            return true;
        }

        facing = null;
        return false;
    }

    private bool TryCreateLargeChestRenderInfo(
        string blockName,
        string facing,
        Dictionary<string, VariantRenderInfo> variantCache,
        out VariantRenderInfo? info)
    {
        info = null;

        var largeVariant = BlockRegistry.GetVariants(blockName, _spawnResourcePackId)
            .FirstOrDefault(v => string.Equals(v.VariantKey, "large", StringComparison.OrdinalIgnoreCase));
        if (largeVariant == null)
            return false;

        int rotationY = facing switch
        {
            "east" => 90,
            "south" => 180,
            "west" => 270,
            _ => 0
        };

        var orientedLarge = new BlockVariantEntry
        {
            VariantKey = $"large,facing={facing}",
            ModelPath = largeVariant.ModelPath,
            RotationX = largeVariant.RotationX,
            RotationY = rotationY,
            CemPath = largeVariant.CemPath,
            TopHalf = largeVariant.TopHalf,
            PartOffsetX = largeVariant.PartOffsetX,
            PartOffsetY = largeVariant.PartOffsetY,
            PartOffsetZ = largeVariant.PartOffsetZ
        };

        info = GetOrCreateVariantRenderInfo(blockName, orientedLarge, variantCache);
        return true;
    }

    private sealed class MeshAccumulator
    {
        public readonly List<vec3> Vertices = new();
        public readonly List<vec3> Normals = new();
        public readonly List<vec2> TexCoords = new();
        public HashSet<vec3>? AutoEmissionCenters;
    }

    private readonly struct MeshBatchKey : IEquatable<MeshBatchKey>
    {
        public readonly uint TextureId;
        public readonly byte AutoEmissionLevel;
        public readonly vec3 Tint;
        public readonly string MinecraftTextureKey;
        public readonly bool MinecraftItemTexture;
        public readonly BiomeTintKind BiomeTint;
        public readonly int TerrainWindKind;
        public readonly bool EndPortalSurface;
        public readonly bool IsTranslucent;

        public MeshBatchKey(uint textureId, byte autoEmissionLevel, vec3 tint,
                            string minecraftTextureKey, bool minecraftItemTexture, BiomeTintKind biomeTint,
                            int terrainWindKind, bool endPortalSurface, bool isTranslucent)
        {
            TextureId = textureId;
            AutoEmissionLevel = autoEmissionLevel;
            Tint = tint;
            MinecraftTextureKey = minecraftTextureKey;
            MinecraftItemTexture = minecraftItemTexture;
            BiomeTint = biomeTint;
            TerrainWindKind = terrainWindKind;
            EndPortalSurface = endPortalSurface;
            IsTranslucent = isTranslucent;
        }

        public bool Equals(MeshBatchKey other) =>
            TextureId == other.TextureId && AutoEmissionLevel == other.AutoEmissionLevel && Tint == other.Tint &&
            MinecraftTextureKey == other.MinecraftTextureKey && MinecraftItemTexture == other.MinecraftItemTexture &&
            BiomeTint == other.BiomeTint && TerrainWindKind == other.TerrainWindKind &&
            EndPortalSurface == other.EndPortalSurface && IsTranslucent == other.IsTranslucent;

        public override bool Equals(object? obj) => obj is MeshBatchKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            HashCode.Combine(TextureId, AutoEmissionLevel, Tint, MinecraftTextureKey,
                MinecraftItemTexture, BiomeTint, TerrainWindKind, EndPortalSurface), IsTranslucent);
    }

    private sealed class MeshTemplate
    {
        public uint TextureId;
        public string MinecraftTextureKey = "";
        public bool MinecraftItemTexture;
        public int TerrainWindKind;
        public bool EndPortalSurface;
        public bool IsTranslucent;
        public vec3 Tint = new(1f);
        public BiomeTintKind BiomeTint;
        public vec3[] Vertices = Array.Empty<vec3>();
        public vec3[] Normals = Array.Empty<vec3>();
        public vec2[] TexCoords = Array.Empty<vec2>();
    }

    private sealed class TerrainFaceMaterial
    {
        public required uint TextureId;
        public required string MinecraftTextureKey;
        public string BaseTextureKey = "";
        public int TerrainWindKind;
        public bool IsTranslucent;
        public vec3 Tint = new(1f);
        public BiomeTintKind BiomeTint;
        public required vec2[] Uv; // TL, TR, BR, BL
        public TerrainCtmRule? Ctm;
    }

    private sealed record TerrainModelFace(TerrainFaceMaterial Material, (vec3, vec3, vec3, vec3) Quad,
        vec3 Normal, string FaceName);
    private readonly record struct TerrainCtmTile(uint Texture, string? Key, bool IsTranslucent);
    private sealed record TerrainCtmRule(CtmProperties Rule, bool ConnectByTexture, TerrainCtmTile[] Tiles);

    private sealed class CubeFaceSet
    {
        public List<TerrainFaceMaterial> Up = new();
        public List<TerrainFaceMaterial> Down = new();
        public List<TerrainFaceMaterial> North = new();
        public List<TerrainFaceMaterial> South = new();
        public List<TerrainFaceMaterial> West = new();
        public List<TerrainFaceMaterial> East = new();
        public vec3 Min = new(-0.5f);
        public vec3 Max = new(0.5f);

        public List<TerrainFaceMaterial>? GetFaces(string face) => face switch
        {
            "up" => Up, "down" => Down, "north" => North, "south" => South, "west" => West, "east" => East,
            _ => null
        };
    }

    private sealed class VariantRenderInfo
    {
        public required string BlockName;
        public required BlockVariantEntry Variant;
        public bool IsCullableCube;
        public CubeFaceSet? CubeFaces;
        public List<MeshTemplate> Templates = new();
        public List<TerrainModelFace>? ModelFaces;
        public byte AutoEmissionLevel;

        /// <summary>
        /// Whether this block should hide the touching face of an adjacent block
        /// (i.e. count as an occluder in <see cref="EmitCubeFacesWithCulling"/>'s
        /// and <see cref="EmitLiquidVoxel"/>'s neighbour checks).
        /// Distinct from <see cref="IsCullableCube"/>: that flag only says the
        /// block's *own* geometry is a plain full cube eligible for the fast
        /// per-face-culling path — it says nothing about whether the block is
        /// actually opaque. Glass, leaves, ice and liquids are all full cubes
        /// (<c>IsCullableCube == true</c>) but must never occlude a neighbour,
        /// since you can see through/past them to the neighbour's face.
        /// Defaults to false so non-cube render paths (fences, templates, etc.)
        /// never accidentally occlude anything.
        /// </summary>
        public bool IsOpaque;
    }

    /// <summary>
    /// Vanilla-block name patterns that are geometrically a full cube (so
    /// <see cref="TryBuildCullableCubeFaces"/> succeeds and <c>IsCullableCube</c>
    /// is true) but are not actually opaque, and therefore must not occlude a
    /// neighbouring block's face. Matched case-insensitively as a substring so
    /// coloured/variant names (stained_glass, azalea_leaves, packed_ice, …) are
    /// all covered by one entry. Over-including here only costs a few extra
    /// triangles on the neighbour; under-including causes missing faces, so this
    /// list errs on the side of including anything remotely translucent.
    /// </summary>
    private static readonly string[] NonOccludingBlockNamePatterns =
    {
        "glass", "leaves", "ice",
    };

    private static readonly Dictionary<string, byte> AutoEmissiveBlockLightLevels =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["lava"] = 15,
            ["glowstone"] = 15,
            ["sea_lantern"] = 15,
            ["beacon"] = 15,
            ["jack_o_lantern"] = 15,
            ["shroomlight"] = 15,
            ["campfire"] = 15,
            ["soul_campfire"] = 10,
            ["lantern"] = 15,
            ["soul_lantern"] = 10,
            ["redstone_torch"] = 7,
            ["torch"] = 14,
            ["soul_torch"] = 10,
            ["end_rod"] = 14,
            ["respawn_anchor"] = 15,
            ["furnace"] = 13,
            ["blast_furnace"] = 13,
            ["smoker"] = 13,
            ["crying_obsidian"] = 10,
            ["magma_block"] = 3,
            ["redstone_ore"] = 9,
            ["deepslate_redstone_ore"] = 9,
            ["ochre_froglight"] = 15,
            ["pearlescent_froglight"] = 15,
            ["verdant_froglight"] = 15,
            ["glow_lichen"] = 7,
            ["light"] = 15,
            ["fire"] = 15,
            ["soul_fire"] = 10,
            ["nether_portal"] = 11,
            ["end_portal"] = 15,
            ["end_gateway"] = 15,
            ["sculk_catalyst"] = 6,
            ["sculk_sensor"] = 1,
            ["calibrated_sculk_sensor"] = 1,
            ["sculk_shrieker"] = 2,
            ["copper_bulb"] = 15,
            ["lightning_rod"] = 14
        };

    private static byte GetFallbackAutoEmissionLevel(string blockName)
    {
        if (AutoEmissiveBlockLightLevels.TryGetValue(blockName, out byte level))
            return level;

        if (blockName.EndsWith("_torch", StringComparison.OrdinalIgnoreCase))
            return 14;
        if (blockName.EndsWith("_lantern", StringComparison.OrdinalIgnoreCase))
            return 15;
        if (blockName.Contains("portal", StringComparison.OrdinalIgnoreCase))
            return 11;
        if (blockName.Contains("candle", StringComparison.OrdinalIgnoreCase))
            return 12;

        return 0;
    }

    private static byte GetModelEmissionLevel(ResolvedBlockModel? model)
    {
        if (model == null)
            return 0;

        int maxLevel = 0;
        foreach (var element in model.Elements)
        {
            if (element.LightEmission >= 0)
                maxLevel = Math.Max(maxLevel, Math.Clamp(element.LightEmission, 0, 15));

            foreach (var face in element.Faces.Values)
            {
                if (face.LightEmission >= 0)
                    maxLevel = Math.Max(maxLevel, Math.Clamp(face.LightEmission, 0, 15));
            }
        }

        return (byte)Math.Clamp(maxLevel, 0, 15);
    }

    private byte ComputeAutoEmissionLevel(string blockName, BlockVariantEntry variant, string resourcePackId)
    {
        byte maxLevel = GetFallbackAutoEmissionLevel(blockName);

        if (!string.IsNullOrEmpty(variant.ModelPath))
        {
            var resolved = BlockRegistry.ResolveModel(variant.ModelPath, resourcePackId, blockName);
            maxLevel = Math.Max(maxLevel, GetModelEmissionLevel(resolved));
        }

        if (variant.TopHalf != null && !string.IsNullOrEmpty(variant.TopHalf.ModelPath))
        {
            var topResolved = BlockRegistry.ResolveModel(variant.TopHalf.ModelPath, resourcePackId, blockName);
            maxLevel = Math.Max(maxLevel, GetModelEmissionLevel(topResolved));
        }

        return maxLevel;
    }

    private static bool IsNonOccludingBlock(string blockName)
    {
        foreach (string pattern in NonOccludingBlockNamePatterns)
        {
            if (blockName.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private IEnumerable<int> LoadModernPaletteBlocks(
        Dictionary<int, string> paletteLookup,
        int[] paletteIndices,
        int total,
        int width,
        int length,
        HashSet<string> availableBlocks,
        Dictionary<string, VariantRenderInfo> variantCache,
        VariantRenderInfo?[] outVoxels,
        int[] outLiquidLevels)
    {
        var idToInfo = new Dictionary<int, VariantRenderInfo?>();
        var idToLevel = new Dictionary<int, int>();
        var fencesWithoutConnections = new Dictionary<int, Dictionary<string, string>>();
        for (int i = 0; i < total; i++)
        {
            if ((i & 2047) == 0) yield return i;
            int paletteId = paletteIndices[i];
            if (!idToInfo.TryGetValue(paletteId, out var info))
            {
                if (!paletteLookup.TryGetValue(paletteId, out string? stateText) || string.IsNullOrEmpty(stateText) ||
                    !TryParsePaletteState(stateText, out var blockName, out var props) ||
                    string.Equals(blockName, "air", StringComparison.OrdinalIgnoreCase) ||
                    !availableBlocks.Contains(blockName))
                {
                    idToInfo[paletteId] = null;
                    continue;
                }

                if (blockName.EndsWith("_fence", StringComparison.OrdinalIgnoreCase))
                {
                    if (!props.ContainsKey("north") || !props.ContainsKey("east") ||
                        !props.ContainsKey("south") || !props.ContainsKey("west"))
                        fencesWithoutConnections[paletteId] = props;
                }

                info = GetOrCreateBlockStateRenderInfo(blockName, props, variantCache);
                idToInfo[paletteId] = info;
                yield return i;

                // Fluid "level" state (0-7 flowing amount, 8-15 falling) — carried separately
                // from the variant since our water/lava blockstate has no per-level variants and
                // fluid geometry is generated fresh per-voxel from neighbour data (see EmitLiquidVoxel).
                if ((string.Equals(blockName, "water", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(blockName, "lava", StringComparison.OrdinalIgnoreCase)) &&
                    props.TryGetValue("level", out string? levelStr) &&
                    int.TryParse(levelStr, out int parsedLevel))
                {
                    idToLevel[paletteId] = Math.Clamp(parsedLevel, 0, 15);
                }
            }

            if (info != null) outVoxels[i] = info;
            if (idToLevel.TryGetValue(paletteId, out int level))
                outLiquidLevels[i] = level;
        }

        // Bedrock stores fence connections implicitly. Resolve them only after all
        // neighbours have render info, without overriding explicit Java states.
        if (fencesWithoutConnections.Count == 0) yield break;
        for (int i = 0; i < total; i++)
        {
            if ((i & 2047) == 0) yield return i;
            if (!fencesWithoutConnections.TryGetValue(paletteIndices[i], out var originalProps) ||
                outVoxels[i] is not { } fence)
                continue;

            var props = BuildConnectedFenceProperties(width, length, outVoxels, i, originalProps, fence);
            outVoxels[i] = GetOrCreateBlockStateRenderInfo(fence.BlockName, props, variantCache);
            yield return i;
        }
    }

    private static Dictionary<string, string> BuildConnectedFenceProperties(int width, int length, VariantRenderInfo?[] outVoxels, int i,
        Dictionary<string, string> originalProps, VariantRenderInfo fence)
    {
        int x = i % width;
        int z = i / width % length;
        var props = new Dictionary<string, string>(originalProps, StringComparer.OrdinalIgnoreCase);

        void AddConnection(string direction, int neighborIndex, bool inBounds)
        {
            ResolveFenceConnection(outVoxels, props, direction, inBounds, neighborIndex, fence);
        }

        AddConnection("north", i - width, z > 0);
        AddConnection("east", i + 1, x + 1 < width);
        AddConnection("south", i + width, z + 1 < length);
        AddConnection("west", i - 1, x > 0);
        return props;
    }

    private static void ResolveFenceConnection(VariantRenderInfo?[] outVoxels, Dictionary<string, string> props, string direction,
        bool inBounds, int neighborIndex, VariantRenderInfo fence)
    {
        if (props.ContainsKey(direction)) return;
        bool connects = false;
        if (inBounds && outVoxels[neighborIndex] is { } neighbor)
        {
            if (neighbor.BlockName.EndsWith("_fence", StringComparison.OrdinalIgnoreCase))
                connects = (fence.BlockName == "nether_brick_fence") == (neighbor.BlockName == "nether_brick_fence");
            else if (neighbor.BlockName.EndsWith("_fence_gate", StringComparison.OrdinalIgnoreCase))
            {
                var gateProps = ParseVariantKeyProperties(neighbor.Variant.VariantKey);
                if (gateProps.TryGetValue("facing", out string? facing))
                    connects = (direction is "east" or "west") == (facing is "north" or "south");
            }
            else
                connects = neighbor.IsOpaque && neighbor.CubeFaces is { } faces &&
                           faces.Min == new vec3(-0.5f) && faces.Max == new vec3(0.5f);
        }
        props[direction] = connects ? "true" : "false";
    }

    private static Dictionary<string, string> BuildConnectedPaneProperties(
        int width,
        int length,
        VariantRenderInfo?[] outVoxels,
        int index,
        Dictionary<string, string> originalProps)
    {
        int x = index % width;
        int z = index / width % length;
        var props = new Dictionary<string, string>(originalProps, StringComparer.OrdinalIgnoreCase);
        ResolvePaneConnection(outVoxels, props, "north", z > 0, index - width);
        ResolvePaneConnection(outVoxels, props, "east", x + 1 < width, index + 1);
        ResolvePaneConnection(outVoxels, props, "south", z + 1 < length, index + width);
        ResolvePaneConnection(outVoxels, props, "west", x > 0, index - 1);
        return props;
    }

    private static void ResolvePaneConnection(
        VariantRenderInfo?[] outVoxels,
        Dictionary<string, string> props,
        string direction,
        bool inBounds,
        int neighborIndex)
    {
        if (props.ContainsKey(direction)) return;
        bool connects = false;
        if (inBounds && outVoxels[neighborIndex] is { } neighbor)
        {
            if (IsLegacyPaneBlock(neighbor.BlockName))
                connects = true;
            else if (neighbor.CubeFaces is { } faces && faces.Min == new vec3(-0.5f) && faces.Max == new vec3(0.5f))
                connects = true;
        }
        props[direction] = connects ? "true" : "false";
    }

    private static bool IsLegacyPaneBlock(string blockName) =>
        blockName.Equals("iron_bars", StringComparison.OrdinalIgnoreCase) ||
        blockName.EndsWith("_pane", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> BuildLegacyFireProperties(
        int width,
        int height,
        int length,
        VariantRenderInfo?[] outVoxels,
        int index,
        Dictionary<string, string> originalProps)
    {
        int layer = width * length;
        int x = index % width;
        int z = index / width % length;
        int y = index / layer;
        var props = new Dictionary<string, string>(originalProps, StringComparer.OrdinalIgnoreCase);

        props["north"] = LegacyCanBurn(outVoxels, index - width, z > 0) ? "true" : "false";
        props["east"] = LegacyCanBurn(outVoxels, index + 1, x + 1 < width) ? "true" : "false";
        props["south"] = LegacyCanBurn(outVoxels, index + width, z + 1 < length) ? "true" : "false";
        props["west"] = LegacyCanBurn(outVoxels, index - 1, x > 0) ? "true" : "false";
        props["up"] = LegacyCanBurn(outVoxels, index + layer, y + 1 < height) ? "true" : "false";
        return props;
    }

    private static bool LegacyCanBurn(VariantRenderInfo?[] outVoxels, int index, bool inBounds)
    {
        if (!inBounds || outVoxels[index] is not { } neighbor) return false;
        string name = neighbor.BlockName;
        bool wood = name.StartsWith("oak_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("spruce_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("birch_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("jungle_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("acacia_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("dark_oak_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("mangrove_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("cherry_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("bamboo_", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("pale_oak_", StringComparison.OrdinalIgnoreCase);
        return wood ||
               name.Contains("planks", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("leaves", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("wool", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith("_log", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith("_wood", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith("_carpet", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("hay_block", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("bamboo", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> BuildLegacyRedstoneWireProperties(
        int width,
        int height,
        int length,
        VariantRenderInfo?[] outVoxels,
        int index,
        Dictionary<string, string> originalProps)
    {
        int layer = width * length;
        int x = index % width;
        int z = index / width % length;
        int y = index / layer;
        var props = new Dictionary<string, string>(originalProps, StringComparer.OrdinalIgnoreCase);

        void Set(string direction, int neighborIndex, int belowIndex, int aboveIndex, bool inBounds,
            bool belowInBounds, bool aboveInBounds)
        {
            string value = "none";
            if (inBounds && outVoxels[neighborIndex] is { } neighbor)
            {
                if (neighbor.BlockName.Equals("redstone_wire", StringComparison.OrdinalIgnoreCase) ||
                    IsLegacyRedstoneComponent(neighbor.BlockName))
                    value = "side";
                else if (neighbor.IsOpaque && aboveInBounds && outVoxels[aboveIndex]?.BlockName == "redstone_wire")
                    value = "up";
            }
            if (value == "none" && belowInBounds && outVoxels[belowIndex]?.BlockName == "redstone_wire")
                value = "side";
            props[direction] = value;
        }

        Set("north", index - width, index - width - layer, index - width + layer, z > 0,
            z > 0 && y > 0, z > 0 && y + 1 < height);
        Set("east", index + 1, index + 1 - layer, index + 1 + layer, x + 1 < width,
            x + 1 < width && y > 0, x + 1 < width && y + 1 < height);
        Set("south", index + width, index + width - layer, index + width + layer, z + 1 < length,
            z + 1 < length && y > 0, z + 1 < length && y + 1 < height);
        Set("west", index - 1, index - 1 - layer, index - 1 + layer, x > 0,
            x > 0 && y > 0, x > 0 && y + 1 < height);
        return props;
    }

    private static bool IsLegacyRedstoneComponent(string blockName) =>
        blockName.Contains("redstone_torch", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("repeater", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("comparator", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("lever", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("button", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("pressure_plate", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("daylight_detector", StringComparison.OrdinalIgnoreCase) ||
        blockName.Contains("tripwire_hook", StringComparison.OrdinalIgnoreCase) ||
        blockName.Equals("redstone_block", StringComparison.OrdinalIgnoreCase) ||
        blockName.Equals("target", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<int> LoadLegacyBlocks(
        SchematicData schematic,
        int width,
        int height,
        int length,
        int total,
        HashSet<string> availableBlocks,
        Dictionary<string, VariantRenderInfo> variantCache,
        VariantRenderInfo?[] outVoxels,
        int[] outLiquidLevels)
    {
        byte[] blocks = schematic.Blocks;
        byte[] data = schematic.Metadata;

        var legacyCache = new Dictionary<int, VariantRenderInfo?>();
        var blocksWithoutConnections = new Dictionary<int, Dictionary<string, string>>();

        for (int i = 0; i < total; i++)
        {
            if ((i & 2047) == 0) yield return i;
            int blockId = schematic.GetLegacyBlockId(i);
            if (blockId == 0) continue;
            int blockData = schematic.GetLegacyMetadata(i);

            // Legacy fluid metadata is the "level" state directly (0-7 flowing amount,
            // 8-15 falling) for both the flowing (8/10) and stationary/source (9/11) block IDs.
            if (blockId == 8 || blockId == 9 || blockId == 10 || blockId == 11)
                outLiquidLevels[i] = blockData;

            if (blockId is 64 or 71 or >= 193 and <= 197)
            {
                if (!TryResolveLegacyDoor(
                        blockId,
                        blockData,
                        blocks,
                        data,
                        i,
                        width,
                        height,
                        length,
                        out var doorName,
                        out var doorHint,
                        out _))
                {
                    outVoxels[i] = null;
                    continue;
                }

                if (!availableBlocks.Contains(doorName))
                {
                    outVoxels[i] = null;
                    continue;
                }

                Dictionary<string, string>? doorProps =
                    TryParseVariantHintProperties(doorHint, out var parsedDoorProps) ? parsedDoorProps : null;

                var doorVariant = PickBestVariantForProperties(BlockRegistry.GetImportVariants(doorName, _spawnResourcePackId), doorProps, doorHint);
                outVoxels[i] = doorVariant == null
                    ? null
                    : GetOrCreateVariantRenderInfo(doorName, doorVariant, variantCache);
                yield return i;
                continue;
            }

            if (TryResolveLegacyBlock(blockId, blockData, out var connectedBlockName, out var connectionHint) &&
                availableBlocks.Contains(connectedBlockName) &&
                (connectedBlockName.EndsWith("_fence", StringComparison.OrdinalIgnoreCase) ||
                 IsLegacyPaneBlock(connectedBlockName) ||
                 connectedBlockName is "fire" or "redstone_wire"))
            {
                Dictionary<string, string> connectionProps =
                    TryParseVariantHintProperties(connectionHint, out var parsedConnectionProps)
                        ? parsedConnectionProps
                        : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var connectedInfo = GetOrCreateBlockStateRenderInfo(connectedBlockName, connectionProps, variantCache);
                outVoxels[i] = connectedInfo;
                if (connectedInfo != null)
                    blocksWithoutConnections[i] = connectionProps;
                yield return i;
                continue;
            }

            int legacyKey = (blockId << 8) | blockData;

            if (!legacyCache.TryGetValue(legacyKey, out var info))
            {
                if (!TryResolveLegacyBlock(blockId, blockData, out var blockName, out var variantHint) ||
                    string.Equals(blockName, "air", StringComparison.OrdinalIgnoreCase) ||
                    !availableBlocks.Contains(blockName))
                {
                    legacyCache[legacyKey] = null;
                    continue;
                }

                Dictionary<string, string>? props =
                    TryParseVariantHintProperties(variantHint, out var parsedProps) ? parsedProps : null;

                var variant = PickBestVariantForProperties(BlockRegistry.GetImportVariants(blockName, _spawnResourcePackId), props, variantHint);
                if (variant == null)
                {
                    legacyCache[legacyKey] = null;
                    continue;
                }

                info = GetOrCreateVariantRenderInfo(blockName, variant, variantCache);
                legacyCache[legacyKey] = info;
                yield return i;
            }

            outVoxels[i] = info;
        }

        // Edited legacy scenery keeps the original voxel data alongside the replacement palette.
        // Resolve connections only once both layers have populated the same grid.
        if (schematic.Palette is { } edits)
        {
            foreach (int step in LoadModernPaletteBlocks(edits, schematic.PaletteIndices, total, width, length,
                         availableBlocks, variantCache, outVoxels, outLiquidLevels))
                yield return step;
        }

        foreach (var (index, originalProps) in blocksWithoutConnections)
        {
            if ((index & 2047) == 0) yield return index;
            if (outVoxels[index] is not { } connectable)
                continue;

            Dictionary<string, string> props = connectable.BlockName switch
            {
                "fire" => BuildLegacyFireProperties(width, height, length, outVoxels, index, originalProps),
                "redstone_wire" => BuildLegacyRedstoneWireProperties(width, height, length, outVoxels, index, originalProps),
                _ when connectable.BlockName.EndsWith("_fence", StringComparison.OrdinalIgnoreCase) =>
                    BuildConnectedFenceProperties(width, length, outVoxels, index, originalProps, connectable),
                _ => BuildConnectedPaneProperties(width, length, outVoxels, index, originalProps)
            };
            outVoxels[index] = GetOrCreateBlockStateRenderInfo(connectable.BlockName, props, variantCache);
        }

    }

    private VariantRenderInfo? GetOrCreateBlockStateRenderInfo(
        string blockName,
        Dictionary<string, string>? props,
        Dictionary<string, VariantRenderInfo> cache)
    {
        string stateKey = props == null ? "" : string.Join(",", props.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
        string cacheKey = $"multipart|{blockName}|{stateKey}";
        if (cache.TryGetValue(cacheKey, out var existing))
            return existing;

        var parts = BlockRegistry.GetMultipartVariants(blockName, props, _spawnResourcePackId);
        if (parts == null)
        {
            var variant = PickBestVariantForProperties(BlockRegistry.GetImportVariants(blockName, _spawnResourcePackId), props, null);
            return variant == null ? null : GetOrCreateVariantRenderInfo(blockName, variant, cache);
        }
        if (parts.Count == 0) return null;

        var firstPart = parts[0];

        var info = new VariantRenderInfo
        {
            BlockName = blockName,
            Variant = firstPart,
            IsCullableCube = false,
            CubeFaces = null
        };
        var collectFace = CollectTerrainFaces(info);
        foreach (var part in parts)
            info.Templates.AddRange(BuildVariantTemplates(part, blockName, collectFace));

        byte emissionLevel = 0;
        foreach (var part in parts)
            emissionLevel = Math.Max(emissionLevel, ComputeAutoEmissionLevel(blockName, part, _spawnResourcePackId));
        info.AutoEmissionLevel = emissionLevel;

        cache[cacheKey] = info;
        return info;
    }

    private VariantRenderInfo GetOrCreateVariantRenderInfo(
        string blockName,
        BlockVariantEntry variant,
        Dictionary<string, VariantRenderInfo> cache)
    {
        string cacheKey = $"{blockName}|{variant.VariantKey}|{variant.ModelPath}|{variant.RotationX}|{variant.RotationY}|{variant.CemPath}";
        if (cache.TryGetValue(cacheKey, out var existing))
            return existing;

        var info = new VariantRenderInfo
        {
            BlockName = blockName,
            Variant = variant
        };

        info.AutoEmissionLevel = ComputeAutoEmissionLevel(blockName, variant, _spawnResourcePackId);

        info.CubeFaces = TryBuildCullableCubeFaces(variant, blockName);
        info.IsCullableCube = info.CubeFaces != null;
        // Water/lava are always full cubes geometrically but are handled entirely by
        // EmitLiquidVoxel and must never occlude a neighbour's face (see IsOpaque doc).
        info.IsOpaque = info.IsCullableCube &&
                        !string.Equals(blockName, "water", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(blockName, "lava", StringComparison.OrdinalIgnoreCase) &&
                        !IsNonOccludingBlock(blockName);

        if (!info.IsCullableCube)
            info.Templates = BuildVariantTemplates(variant, blockName,
                IsChestType(blockName) ? null : CollectTerrainFaces(info));

        cache[cacheKey] = info;
        return info;
    }

    private CubeFaceSet? TryBuildCullableCubeFaces(BlockVariantEntry variant, string blockName)
    {
        if (MinecraftModelMesh.IsEndPortalBlock(blockName)) return null;
        if (MobHeadBlockMesh.GetModelName(blockName) != null ||
            !string.IsNullOrEmpty(variant.CemPath) || variant.TopHalf != null || variant.RotationX != 0)
            return null;

        if (string.IsNullOrEmpty(variant.ModelPath))
            return null;

        var resolved = BlockRegistry.ResolveModel(variant.ModelPath, _spawnResourcePackId, blockName);
        if (resolved == null || resolved.Elements.Count == 0)
            return null;

        string textureSourceId = GetEffectiveBlockTextureSourceId(blockName);
        TerrainFaceMaterial? BuildFace(BlockModelElement element, string faceName)
        {
            if (!element.Faces.TryGetValue(faceName, out var face)) return null;

            string? texKey = BlockRegistry.ResolveTextureKey(resolved, face.Texture);
            if (string.IsNullOrEmpty(texKey)) return null;

            string resolvedTexKey = TerrainAtlas.ResolveTextureKey(texKey, textureSourceId, blockName);
            if (!TerrainAtlas.Textures.TryGetValue(resolvedTexKey, out uint texId) || texId == 0) return null;

            var uv = MinecraftModelMesh.GetFaceUv(faceName, element, face);
            return new TerrainFaceMaterial
            {
                TextureId = texId,
                MinecraftTextureKey = resolvedTexKey,
                BaseTextureKey = texKey,
                TerrainWindKind = WindSettings.ClassifyBlock(blockName, texKey),
                Uv = uv,
                BiomeTint = MinecraftModelMesh.GetFaceTintKind(blockName, face, texKey, resolvedTexKey),
                IsTranslucent = resolved.ForceTranslucent || TerrainAtlas.IsTextureTranslucent(texKey)
            };
        }

        var set = new CubeFaceSet();
        float[]? commonFrom = null;
        float[]? commonTo = null;
        foreach (var element in resolved.Elements)
        {
            if (element.Rotation != null ||
                element.From.Length < 3 || element.To.Length < 3)
                return null;

            commonFrom ??= element.From;
            commonTo ??= element.To;
            if (!element.From.AsSpan(0, 3).SequenceEqual(commonFrom.AsSpan(0, 3)) ||
                !element.To.AsSpan(0, 3).SequenceEqual(commonTo.AsSpan(0, 3)))
                return null;

            bool AddFace(string faceName, List<TerrainFaceMaterial> destination)
            {
                if (!element.Faces.ContainsKey(faceName)) return true;
                var face = BuildFace(element, faceName);
                if (face == null) return false;
                destination.Add(face);
                return true;
            }

            if (!AddFace("up", set.Up) || !AddFace("down", set.Down) ||
                !AddFace("north", set.North) || !AddFace("south", set.South) ||
                !AddFace("west", set.West) || !AddFace("east", set.East))
                return null;
        }

        if (set.Up.Count == 0 || set.Down.Count == 0 || set.North.Count == 0 ||
            set.South.Count == 0 || set.West.Count == 0 || set.East.Count == 0)
            return null;

        set.Min = new vec3(commonFrom![0] / 16f - 0.5f, commonFrom[1] / 16f - 0.5f, commonFrom[2] / 16f - 0.5f);
        set.Max = new vec3(commonTo![0] / 16f - 0.5f, commonTo[1] / 16f - 0.5f, commonTo[2] / 16f - 0.5f);

        int turnsY = NormalizeQuarterTurns(variant.RotationY);
        if (turnsY != 0)
            RotateCubeFacesY(set, turnsY);

        if (CtmAtlas.HasRulesForBlock(textureSourceId, blockName))
            foreach (string faceName in TerrainFaceNames)
                foreach (var face in set.GetFaces(faceName)!)
                    face.Ctm = PrepareTerrainCtmRule(blockName, face.BaseTextureKey, faceName, textureSourceId, face.TextureId);

        return set;
    }

    private static readonly string[] TerrainFaceNames = ["up", "down", "north", "south", "west", "east"];

    private static TerrainCtmRule? PrepareTerrainCtmRule(string blockName, string textureKey, string faceName,
        string textureSourceId, uint baseTexture)
    {
        var rule = CtmResolver.FindRule(blockName, textureKey, faceName, textureSourceId);
        if (rule == null || rule.Method == "top" && !CtmResolver.IsSideFace(faceName))
            return null;

        var tiles = new TerrainCtmTile[CtmResolver.TileCount(rule)];
        for (int i = 0; i < tiles.Length; i++)
        {
            if (CtmProperties.UsesBaseTile(rule.Tiles[i]))
            {
                tiles[i] = new TerrainCtmTile(baseTexture, null, false);
                continue;
            }
            uint texture = CtmAtlas.ResolveTileTexture(rule, i, textureSourceId, blockName);
            tiles[i] = new TerrainCtmTile(texture, CtmAtlas.GetTextureKey(texture), CtmAtlas.IsTranslucent(texture));
        }
        bool connectByTexture = rule.Connect == "tile" || rule.Connect.Length == 0 && rule.MatchBlocks.Count == 0;
        return new TerrainCtmRule(rule, connectByTexture, tiles);
    }

    private Func<MinecraftModelMesh.ModelFace, bool>? CollectTerrainFaces(VariantRenderInfo info)
    {
        string textureSourceId = GetEffectiveBlockTextureSourceId(info.BlockName);
        if (!CtmAtlas.HasRulesForBlock(textureSourceId, info.BlockName)) return null;

        return face =>
        {
            var (a, b, c, d) = face.Quad;
            var center = new vec3(0.5f);
            string faceName = MinecraftModelMesh.FaceNameForNormal(face.Normal);
            var material = new TerrainFaceMaterial
            {
                TextureId = face.Texture,
                MinecraftTextureKey = face.ResolvedTextureKey,
                TerrainWindKind = WindSettings.ClassifyBlock(info.BlockName, face.ResolvedTextureKey),
                BiomeTint = face.BiomeTint,
                IsTranslucent = face.IsTranslucent,
                Uv = face.Uv,
                Ctm = PrepareTerrainCtmRule(info.BlockName, face.TextureKey, faceName, textureSourceId, face.Texture)
            };
            (info.ModelFaces ??= []).Add(new TerrainModelFace(material, (a - center, b - center, c - center, d - center),
                face.Normal, faceName));
            return material.Ctm != null;
        };
    }

    private static void RotateCubeFacesY(CubeFaceSet set, int turns)
    {
        turns = ((turns % 4) + 4) % 4;
        for (int i = 0; i < turns; i++)
        {
            var oldNorth = set.North;
            var oldEast = set.East;
            var oldSouth = set.South;
            var oldWest = set.West;

            set.North = oldEast;
            set.East = oldSouth;
            set.South = oldWest;
            set.West = oldNorth;

            // A Y turn looks opposite from above and below the cube.
            foreach (var face in set.Up)
                face.Uv = [face.Uv[1], face.Uv[2], face.Uv[3], face.Uv[0]];
            foreach (var face in set.Down)
                face.Uv = [face.Uv[3], face.Uv[0], face.Uv[1], face.Uv[2]];

            float oldMinX = set.Min.x;
            float oldMaxX = set.Max.x;
            float oldMinZ = set.Min.z;
            float oldMaxZ = set.Max.z;
            set.Min = new vec3(oldMinZ, set.Min.y, -oldMaxX);
            set.Max = new vec3(oldMaxZ, set.Max.y, -oldMinX);
        }
    }

    private List<MeshTemplate> BuildVariantTemplates(BlockVariantEntry variant, string blockName,
        Func<MinecraftModelMesh.ModelFace, bool>? terrainFace)
    {
        var templates = new List<MeshTemplate>();
        var meshes = BuildVariantMeshes(variant, blockName, terrainFace);

        foreach (var mesh in meshes)
        {
            templates.Add(new MeshTemplate
            {
                TextureId = mesh.TextureId,
                MinecraftTextureKey = mesh.MinecraftTextureKey,
                TerrainWindKind = mesh.EffectiveWindKind,
                EndPortalSurface = mesh.EndPortalSurface,
                MinecraftItemTexture = mesh.MinecraftItemTexture,
                Tint = mesh.Albedo,
                BiomeTint = mesh.BiomeTint,
                IsTranslucent = mesh.IsTranslucent,
                // Schematic placement uses voxel centers; generators use native block coordinates.
                Vertices = mesh.Vertices.Select(vertex => vertex - new vec3(0.5f)).ToArray(),
                Normals = mesh.Normals.ToArray(),
                TexCoords = mesh.TexCoords.ToArray()
            });
            mesh.Dispose();
        }

        return templates;
    }

    private List<Mesh> BuildVariantMeshes(BlockVariantEntry variant, string blockName,
        Func<MinecraftModelMesh.ModelFace, bool>? terrainFace)
    {
        var meshes = new List<Mesh>();

        AppendBlockMeshesForPreview(meshes, variant, blockName, terrainFace);
        if (variant.TopHalf != null)
        {
            var top = new List<Mesh>();
            var shift = new vec3(variant.PartOffsetX, variant.PartOffsetY, variant.PartOffsetZ);
            AppendBlockMeshesForPreview(top, variant.TopHalf, blockName, terrainFace == null ? null : face =>
            {
                var (a, b, c, d) = face.Quad;
                return terrainFace(face with { Quad = (a + shift, b + shift, c + shift, d + shift) });
            });
            foreach (var m in top)
            {
                for (int i = 0; i < m.Vertices.Count; i++)
                    m.Vertices[i] += shift;
                m.Upload();
            }
            meshes.AddRange(top);
        }

        return meshes;
    }

    internal static bool TryParsePaletteState(
        string paletteState,
        out string blockName,
        out Dictionary<string, string> properties)
    {
        properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string rawName = paletteState;
        int bracket = paletteState.IndexOf('[');
        if (bracket >= 0)
            rawName = paletteState[..bracket];

        blockName = rawName.Trim();
        // The registry uses bare names for vanilla blocks and namespaced IDs for mods.
        if (blockName.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase))
            blockName = blockName["minecraft:".Length..];
        blockName = BlockRegistry.NormalizeBlockName(blockName);
        if (string.IsNullOrEmpty(blockName)) return false;

        if (bracket < 0) return true;

        int endBracket = paletteState.LastIndexOf(']');
        if (endBracket <= bracket) return true;

        string body = paletteState[(bracket + 1)..endBracket];
        foreach (string token in body.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = token.IndexOf('=');
            if (eq <= 0 || eq >= token.Length - 1) continue;

            string key = token[..eq].Trim();
            string value = token[(eq + 1)..].Trim();
            if (key.Length > 0)
                properties[key] = value;
        }

        return true;
    }

    private static bool TryParseVariantHintProperties(string? hint, out Dictionary<string, string> props)
    {
        props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(hint)) return false;

        foreach (string token in hint.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = token.IndexOf('=');
            if (eq <= 0 || eq >= token.Length - 1) continue;

            string key = token[..eq].Trim();
            string value = token[(eq + 1)..].Trim();
            if (key.Length > 0)
                props[key] = value;
        }

        return props.Count > 0;
    }

    private static Dictionary<string, string> ParseVariantKeyProperties(string variantKey)
    {
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(variantKey) ||
            string.Equals(variantKey, "default", StringComparison.OrdinalIgnoreCase))
            return props;

        foreach (string token in variantKey.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = token.IndexOf('=');
            if (eq <= 0 || eq >= token.Length - 1) continue;

            string key = token[..eq].Trim();
            string value = token[(eq + 1)..].Trim();
            if (key.Length > 0)
                props[key] = value;
        }

        return props;
    }

    internal static BlockVariantEntry? PickBestVariantForProperties(
        IReadOnlyList<BlockVariantEntry> variants,
        Dictionary<string, string>? desiredProps,
        string? variantHint)
    {
        if (variants.Count == 0) return null;

        if (desiredProps == null || desiredProps.Count == 0)
            return PickBestVariant(variants, variantHint);

        BlockVariantEntry? best = null;
        int bestScore = -1;

        foreach (var variant in variants)
        {
            var props = ParseVariantKeyProperties(variant.StateKey ?? variant.VariantKey);
            if (props.Count == 0)
            {
                if (best == null)
                    best = variant;
                continue;
            }

            int score = 0;
            bool invalid = false;
            foreach (var kv in props)
            {
                if (!desiredProps.TryGetValue(kv.Key, out string? desiredValue))
                    continue;

                if (!string.Equals(desiredValue, kv.Value, StringComparison.OrdinalIgnoreCase))
                {
                    invalid = true;
                    break;
                }

                score++;
            }

            if (invalid) continue;
            if (score > bestScore)
            {
                bestScore = score;
                best = variant;
            }
        }

        return best ?? PickBestVariant(variants, variantHint);
    }

    private static BlockVariantEntry PickBestVariant(IReadOnlyList<BlockVariantEntry> variants, string? variantHint)
    {
        if (variants.Count == 0)
            throw new InvalidOperationException("Cannot pick a variant from an empty list.");

        if (string.IsNullOrWhiteSpace(variantHint))
            return variants[0];

        var exact = variants.FirstOrDefault(v =>
            string.Equals(v.VariantKey, variantHint, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        var containing = variants.FirstOrDefault(v =>
            v.VariantKey.Contains(variantHint, StringComparison.OrdinalIgnoreCase));
        return containing ?? variants[0];
    }

    private static MeshAccumulator GetOrCreateAccumulator(
        Dictionary<MeshBatchKey, MeshAccumulator> merged,
        uint textureId,
        byte autoEmissionLevel,
        vec3 tint,
        string minecraftTextureKey,
        bool minecraftItemTexture = false,
        BiomeTintKind biomeTint = BiomeTintKind.None,
        int terrainWindKind = 0,
        bool endPortalSurface = false,
        bool isTranslucent = false)
    {
        var key = new MeshBatchKey(textureId, autoEmissionLevel, tint, minecraftTextureKey, minecraftItemTexture,
            biomeTint, terrainWindKind, endPortalSurface, isTranslucent);
        if (!merged.TryGetValue(key, out var acc))
        {
            acc = new MeshAccumulator
            {
                AutoEmissionCenters = autoEmissionLevel > 0 ? new HashSet<vec3>() : null
            };
            merged[key] = acc;
        }

        return acc;
    }

    private static void AppendTemplate(MeshAccumulator acc, MeshTemplate template, float px, float py, float pz)
    {
        var shift = new vec3(px, py, pz);
        if (template.Vertices.Length > 0)
            acc.AutoEmissionCenters?.Add(shift);
        for (int i = 0; i < template.Vertices.Length; i++)
        {
            acc.Vertices.Add(template.Vertices[i] + shift);
            acc.Normals.Add(i < template.Normals.Length ? template.Normals[i] : vec3.UnitY);
            acc.TexCoords.Add(i < template.TexCoords.Length ? template.TexCoords[i] : vec2.Zero);
        }
    }

    private static void EmitCubeFacesWithCulling(
        Dictionary<MeshBatchKey, MeshAccumulator> merged,
        VariantRenderInfo info,
        CubeFaceSet faces,
        VariantRenderInfo?[] voxels,
        int width,
        int height,
        int length,
        int x,
        int y,
        int z,
        float px,
        float py,
        float pz)
    {
        bool IsOccluded(int nx, int ny, int nz, string faceName)
        {
            if (nx < 0 || ny < 0 || nz < 0 || nx >= width || ny >= height || nz >= length)
                return false;

            int nIndex = ny * width * length + nz * width + nx;
            var n = voxels[nIndex];
            // IsOpaque (not IsCullableCube): glass/leaves/ice/liquids are full cubes
            // geometrically but must never hide a neighbour's face — see VariantRenderInfo.IsOpaque.
            if (n == null || !n.IsOpaque || n.CubeFaces == null)
                return false;

            var neighbor = n.CubeFaces;
            const float epsilon = 0.0001f;
            return faceName switch
            {
                "up" => neighbor.Min.y <= faces.Max.y - 1f + epsilon &&
                        neighbor.Min.x <= faces.Min.x + epsilon && neighbor.Max.x >= faces.Max.x - epsilon &&
                        neighbor.Min.z <= faces.Min.z + epsilon && neighbor.Max.z >= faces.Max.z - epsilon,
                "down" => neighbor.Max.y >= faces.Min.y + 1f - epsilon &&
                          neighbor.Min.x <= faces.Min.x + epsilon && neighbor.Max.x >= faces.Max.x - epsilon &&
                          neighbor.Min.z <= faces.Min.z + epsilon && neighbor.Max.z >= faces.Max.z - epsilon,
                "north" => neighbor.Max.z >= faces.Min.z + 1f - epsilon &&
                           neighbor.Min.x <= faces.Min.x + epsilon && neighbor.Max.x >= faces.Max.x - epsilon &&
                           neighbor.Min.y <= faces.Min.y + epsilon && neighbor.Max.y >= faces.Max.y - epsilon,
                "south" => neighbor.Min.z <= faces.Max.z - 1f + epsilon &&
                           neighbor.Min.x <= faces.Min.x + epsilon && neighbor.Max.x >= faces.Max.x - epsilon &&
                           neighbor.Min.y <= faces.Min.y + epsilon && neighbor.Max.y >= faces.Max.y - epsilon,
                "west" => neighbor.Max.x >= faces.Min.x + 1f - epsilon &&
                          neighbor.Min.y <= faces.Min.y + epsilon && neighbor.Max.y >= faces.Max.y - epsilon &&
                          neighbor.Min.z <= faces.Min.z + epsilon && neighbor.Max.z >= faces.Max.z - epsilon,
                "east" => neighbor.Min.x <= faces.Max.x - 1f + epsilon &&
                          neighbor.Min.y <= faces.Min.y + epsilon && neighbor.Max.y >= faces.Max.y - epsilon &&
                          neighbor.Min.z <= faces.Min.z + epsilon && neighbor.Max.z >= faces.Max.z - epsilon,
                _ => false
            };
        }

        void EmitFaces(List<TerrainFaceMaterial> faceLayers, string faceName)
        {
            var quad = MinecraftModelMesh.QuadForFace(faceName,
                faces.Min.x, faces.Min.y, faces.Min.z, faces.Max.x, faces.Max.y, faces.Max.z);
            var normal = MinecraftModelMesh.NormalForFace(faceName);
            foreach (var face in faceLayers)
                EmitFace(merged, face, quad, normal, new vec3(px, py, pz), info.AutoEmissionLevel,
                    face.Ctm == null ? default : new TerrainCtmNeighbors(voxels, new(width, height, length),
                        new(x, y, z), info.BlockName, faceName, face.MinecraftTextureKey, quad.Item1, quad.Item3, normal,
                        face.Ctm.ConnectByTexture));
        }

        if (!IsOccluded(x, y + 1, z, "up")) EmitFaces(faces.Up, "up");
        if (!IsOccluded(x, y - 1, z, "down")) EmitFaces(faces.Down, "down");
        if (!IsOccluded(x, y, z - 1, "north")) EmitFaces(faces.North, "north");
        if (!IsOccluded(x, y, z + 1, "south")) EmitFaces(faces.South, "south");
        if (!IsOccluded(x - 1, y, z, "west")) EmitFaces(faces.West, "west");
        if (!IsOccluded(x + 1, y, z, "east")) EmitFaces(faces.East, "east");
    }

    private readonly record struct TerrainCtmNeighbors(VariantRenderInfo?[] Voxels, ivec3 Size, ivec3 Cell,
        string BlockName, string FaceName, string TextureKey, vec3 FacePoint, vec3 OppositePoint, vec3 Normal,
        bool ConnectByTexture)
        : CtmResolver.INeighbors
    {
        public bool Connects(ivec3 offset)
        {
            var cell = Cell + offset;
            if ((uint)cell.x >= (uint)Size.x || (uint)cell.y >= (uint)Size.y || (uint)cell.z >= (uint)Size.z)
                return false;
            var neighbor = Voxels[(cell.y * Size.z + cell.z) * Size.x + cell.x];
            if (neighbor == null || !ConnectByTexture &&
                !string.Equals(neighbor.BlockName, BlockName, StringComparison.OrdinalIgnoreCase))
                return false;

            var shift = new vec3(offset.x, offset.y, offset.z);
            if (neighbor.CubeFaces is { } cube && cube.GetFaces(FaceName) is { } faces)
            {
                var quad = MinecraftModelMesh.QuadForFace(FaceName,
                    cube.Min.x, cube.Min.y, cube.Min.z, cube.Max.x, cube.Max.y, cube.Max.z);
                if (!Touches(quad.Item1 + shift, quad.Item3 + shift, offset)) return false;
                if (!ConnectByTexture) return faces.Count != 0;
                foreach (var face in faces)
                    if (face.MinecraftTextureKey == TextureKey) return true;
            }
            if (neighbor.ModelFaces != null)
                foreach (var face in neighbor.ModelFaces)
                    if (face.FaceName == FaceName && Touches(face.Quad.Item1 + shift, face.Quad.Item3 + shift, offset) &&
                        (!ConnectByTexture || face.Material.MinecraftTextureKey == TextureKey))
                        return true;
            return false;
        }

        private bool Touches(vec3 a, vec3 b, ivec3 offset)
        {
            const float epsilon = 0.0001f;
            if (MathF.Abs(vec3.Dot(a - FacePoint, Normal)) >= epsilon) return false;
            return (MathF.Abs(Normal.x) > 0.5f || Overlap(FacePoint.x, OppositePoint.x, a.x, b.x, offset.x)) &&
                (MathF.Abs(Normal.y) > 0.5f || Overlap(FacePoint.y, OppositePoint.y, a.y, b.y, offset.y)) &&
                (MathF.Abs(Normal.z) > 0.5f || Overlap(FacePoint.z, OppositePoint.z, a.z, b.z, offset.z));

            static bool Overlap(float a, float b, float c, float d, int step)
            {
                float span = MathF.Min(MathF.Max(a, b), MathF.Max(c, d)) - MathF.Max(MathF.Min(a, b), MathF.Min(c, d));
                return step == 0 ? span > epsilon : span >= -epsilon;
            }
        }
    }

    private static void EmitFace(
        Dictionary<MeshBatchKey, MeshAccumulator> merged,
        TerrainFaceMaterial face,
        (vec3, vec3, vec3, vec3) localQuad,
        vec3 normal,
        vec3 shift,
        byte autoEmissionLevel,
        TerrainCtmNeighbors neighbors)
    {
        var (a, b, c, d) = localQuad;
        var quad = (a + shift, b + shift, c + shift, d + shift);
        if (face.Ctm is { } rule &&
            TryEmitConnectedFace(merged, face, rule, localQuad, quad, normal, shift, autoEmissionLevel, neighbors))
            return;

        var acc = GetOrCreateAccumulator(merged, face.TextureId, autoEmissionLevel, face.Tint, face.MinecraftTextureKey,
            biomeTint: face.BiomeTint, terrainWindKind: face.TerrainWindKind, isTranslucent: face.IsTranslucent);
        acc.AutoEmissionCenters?.Add(shift);
        MinecraftModelMesh.AppendFace(acc.Vertices, acc.Normals, acc.TexCoords, quad, normal, face.Uv);
    }

    private static bool TryEmitConnectedFace(Dictionary<MeshBatchKey, MeshAccumulator> merged, TerrainFaceMaterial face,
        TerrainCtmRule rule, (vec3, vec3, vec3, vec3) localQuad, (vec3, vec3, vec3, vec3) quad, vec3 normal,
        vec3 shift, byte autoEmissionLevel, TerrainCtmNeighbors neighbors)
    {
        Span<int> indices = stackalloc int[4];
        if (!CtmResolver.TrySelectTiles(rule.Rule, neighbors, neighbors.FaceName, neighbors.Cell,
            MinecraftModelMesh.TextureStep(localQuad, face.Uv, uAxis: true),
            MinecraftModelMesh.TextureStep(localQuad, face.Uv, uAxis: false), indices))
            return false;

        foreach (int i in indices)
            if ((uint)i >= (uint)rule.Tiles.Length || rule.Tiles[i].Texture == 0) return false;
        MinecraftModelMesh.EmitCtmQuads<int>(quad, face.Uv, indices, (part, uv, index) =>
        {
            var tile = rule.Tiles[index];
            var batch = GetOrCreateAccumulator(merged, tile.Texture, autoEmissionLevel, face.Tint,
                tile.Key ?? face.MinecraftTextureKey, biomeTint: face.BiomeTint, terrainWindKind: face.TerrainWindKind,
                isTranslucent: face.IsTranslucent || tile.IsTranslucent);
            batch.AutoEmissionCenters?.Add(shift);
            MinecraftModelMesh.AppendFace(batch.Vertices, batch.Normals, batch.TexCoords, part, normal, uv);
        });
        return true;
    }

    // ── Liquid (water/lava) mesh generation ─────────────────────────────────────
    //
    // Vanilla fluid blocks carry a "level" state — 0-7 for flowing amount (0 = a
    // full/source-height block, 7 = the thinnest visible trickle) and 8-15 for
    // "falling" (waterfalls/lavafalls, always rendered as a full-height cube).
    // Neighbouring fluid blocks of a lower level pull this block's *corners*
    // (not just a single flat top) down to blend smoothly between them, which is
    // why a fixed full cube looks wrong once more than one fluid block is placed
    // next to another — this mirrors Mine-imator's `block_generate_liquid` script.
    //
    // Corner order used throughout (looking down the +Y axis, our world is X/Z
    // horizontal, Y up): 0=(x-,z-) 1=(x+,z-) 2=(x+,z+) 3=(x-,z+).

    /// <summary>Vanilla's fluid height curve: source (level 0) caps at 14/16, the
    /// lowest flowing level (7) is almost flat, and any "falling" level (8-15) is
    /// always a full-height block.</summary>
    private static float LiquidLevelHeight(int level) =>
        level >= 8 ? 1f : (14f - (level / 7f) * 13.5f) / 16f;

    /// <summary>
    /// Appends a triangle to <paramref name="acc"/>, automatically reordering
    /// (a,b,c) so the winding faces <paramref name="expectedDir"/> and storing the
    /// triangle's own (possibly sloped) geometric normal rather than a fixed one,
    /// so sloped liquid surfaces still shade correctly.
    /// </summary>
    private static void AddLiquidTri(
        MeshAccumulator acc,
        vec3 a, vec3 b, vec3 c,
        vec3 expectedDir,
        vec2 ua, vec2 ub, vec2 uc)
    {
        vec3 cross = vec3.Cross(b - a, c - a);
        if (vec3.Dot(cross, expectedDir) < 0f)
        {
            (b, c) = (c, b);
            (ub, uc) = (uc, ub);
            cross = vec3.Cross(b - a, c - a);
        }

        vec3 normal = cross.LengthSqr > 1e-12f ? cross.Normalized : expectedDir.Normalized;

        acc.Vertices.Add(a); acc.Normals.Add(normal); acc.TexCoords.Add(ua);
        acc.Vertices.Add(b); acc.Normals.Add(normal); acc.TexCoords.Add(ub);
        acc.Vertices.Add(c); acc.Normals.Add(normal); acc.TexCoords.Add(uc);
    }

    /// <summary>
    /// Emits one side face of a liquid voxel between two adjacent top corners at
    /// (<paramref name="xA"/>,<paramref name="zA"/>) and (<paramref name="xB"/>,<paramref name="zB"/>),
    /// whose heights (0-1 fraction of a block) may differ. The shared, lower
    /// portion (up to the shorter corner) is a plain quad; any extra height on the
    /// taller corner is filled with a triangle, matching how Minecraft crops the
    /// flow texture from the bottom up rather than stretching it.
    /// </summary>
    private static void EmitLiquidSideFace(
        MeshAccumulator acc,
        vec3 normal,
        float baseY,
        float xA, float zA, float heightA, float uA,
        float xB, float zB, float heightB, float uB)
    {
        float minH = MathF.Min(heightA, heightB);
        var topA = new vec3(xA, baseY + minH, zA);
        var topB = new vec3(xB, baseY + minH, zB);
        var botA = new vec3(xA, baseY, zA);
        var botB = new vec3(xB, baseY, zB);

        float vTop = 1f - minH;
        const float vBot = 1f;

        AddLiquidTri(acc, topA, topB, botB, normal, new vec2(uA, vTop), new vec2(uB, vTop), new vec2(uB, vBot));
        AddLiquidTri(acc, topA, botB, botA, normal, new vec2(uA, vTop), new vec2(uB, vBot), new vec2(uA, vBot));

        if (MathF.Abs(heightA - heightB) > 1e-4f)
        {
            if (heightA > heightB)
            {
                var extra = new vec3(xA, baseY + heightA, zA);
                AddLiquidTri(acc, topA, topB, extra, normal,
                    new vec2(uA, vTop), new vec2(uB, vTop), new vec2(uA, 1f - heightA));
            }
            else
            {
                var extra = new vec3(xB, baseY + heightB, zB);
                AddLiquidTri(acc, topA, topB, extra, normal,
                    new vec2(uA, vTop), new vec2(uB, vTop), new vec2(uB, 1f - heightB));
            }
        }
    }

    /// <summary>
    /// Builds a neighbour-aware liquid mesh (sloped/blended top surface, cropped
    /// flow-textured sides, falling-column full cubes) for one water/lava voxel
    /// during schematic import, appending geometry directly into <paramref name="merged"/>.
    /// Face culling matches same-fluid neighbours (no internal faces between two
    /// touching water blocks) and fully opaque neighbours (no faces buried inside
    /// solid terrain).
    /// </summary>
    private readonly record struct LiquidTextures(string StillKey, string FlowKey, uint Still, uint Flow, BiomeTintKind Tint);

    private static LiquidTextures ResolveLiquidTextures(string blockName, string resourcePackId)
    {
        string stillKey = TerrainAtlas.ResolveTextureKey(blockName + "_still", resourcePackId);
        string flowKey = TerrainAtlas.ResolveTextureKey(blockName + "_flow", resourcePackId);
        TerrainAtlas.Textures.TryGetValue(stillKey, out uint still);
        TerrainAtlas.Textures.TryGetValue(flowKey, out uint flow);
        return new LiquidTextures(stillKey, flowKey, still, flow == 0 ? still : flow,
            MinecraftModelMesh.TryGetDefaultBlockTint(blockName, out _) ? BiomeTintKind.Water : BiomeTintKind.None);
    }

    private static void EmitLiquidVoxel(
        Dictionary<MeshBatchKey, MeshAccumulator> merged,
        VariantRenderInfo?[] voxels,
        int[] liquidLevels,
        int width, int height, int length,
        int x, int y, int z,
        float px, float py, float pz,
        string blockName,
        int level,
        byte autoEmissionLevel,
        LiquidTextures textures)
    {
        int GetIndex(int nx, int ny, int nz)
        {
            if (nx < 0 || ny < 0 || nz < 0 || nx >= width || ny >= height || nz >= length)
                return -1;
            return ny * width * length + nz * width + nx;
        }

        bool SameFluid(int nx, int ny, int nz)
        {
            int idx = GetIndex(nx, ny, nz);
            if (idx < 0) return false;
            var n = voxels[idx];
            return n != null && string.Equals(n.BlockName, blockName, StringComparison.OrdinalIgnoreCase);
        }

        int NeighborLevel(int nx, int ny, int nz)
        {
            int idx = GetIndex(nx, ny, nz);
            return idx < 0 ? 0 : liquidLevels[idx];
        }

        bool IsSolid(int nx, int ny, int nz)
        {
            int idx = GetIndex(nx, ny, nz);
            if (idx < 0) return false;
            var n = voxels[idx];
            return n != null && n.IsOpaque;
        }

        bool matchXp = SameFluid(x + 1, y, z);
        bool matchXn = SameFluid(x - 1, y, z);
        bool matchZp = SameFluid(x, y, z + 1);
        bool matchZn = SameFluid(x, y, z - 1);
        bool matchUp = SameFluid(x, y + 1, z);
        bool matchDown = SameFluid(x, y - 1, z);

        bool solidXp = IsSolid(x + 1, y, z);
        bool solidXn = IsSolid(x - 1, y, z);
        bool solidZp = IsSolid(x, y, z + 1);
        bool solidZn = IsSolid(x, y, z - 1);
        bool solidDown = IsSolid(x, y - 1, z);

        // Fully enclosed by the same fluid / solid terrain on every side — nothing visible.
        if ((matchXp || solidXp) && (matchXn || solidXn) &&
            (matchZp || solidZp) && (matchZn || solidZn) &&
            matchUp && (matchDown || solidDown))
            return;

        if (textures.Still == 0) return;
        var stillAcc = GetOrCreateAccumulator(merged, textures.Still, autoEmissionLevel, new vec3(1f), textures.StillKey, biomeTint: textures.Tint);
        var flowAcc = GetOrCreateAccumulator(merged, textures.Flow, autoEmissionLevel, new vec3(1f), textures.FlowKey, biomeTint: textures.Tint);
        stillAcc.AutoEmissionCenters?.Add(new vec3(px, py, pz));
        flowAcc.AutoEmissionCenters?.Add(new vec3(px, py, pz));

        bool falling = level >= 8;
        float myHeight = LiquidLevelHeight(level);

        float corner0z, corner1z, corner2z, corner3z;

        // A block with fluid directly above it never shows its own top surface, so its
        // exact height doesn't matter visually — treat it (and falling columns) as full
        // height, matching Mine-imator's "fix wave gaps" handling.
        if (falling || matchUp)
        {
            corner0z = corner1z = corner2z = corner3z = 1f;
        }
        else
        {
            int SideOrCornerLevel(int nx, int nz)
            {
                if (!SameFluid(nx, y, nz)) return level;
                if (SameFluid(nx, y + 1, nz)) return 8; // stacked fluid above -> treat as full
                return NeighborLevel(nx, y, nz);
            }

            float sideXp = LiquidLevelHeight(SideOrCornerLevel(x + 1, z));
            float sideXn = LiquidLevelHeight(SideOrCornerLevel(x - 1, z));
            float sideZp = LiquidLevelHeight(SideOrCornerLevel(x, z + 1));
            float sideZn = LiquidLevelHeight(SideOrCornerLevel(x, z - 1));

            float c0 = LiquidLevelHeight(SideOrCornerLevel(x - 1, z - 1));
            float c1 = LiquidLevelHeight(SideOrCornerLevel(x + 1, z - 1));
            float c2 = LiquidLevelHeight(SideOrCornerLevel(x + 1, z + 1));
            float c3 = LiquidLevelHeight(SideOrCornerLevel(x - 1, z + 1));

            corner0z = MathF.Max(myHeight, MathF.Max(c0, MathF.Max(sideXn, sideZn)));
            corner1z = MathF.Max(myHeight, MathF.Max(c1, MathF.Max(sideXp, sideZn)));
            corner2z = MathF.Max(myHeight, MathF.Max(c2, MathF.Max(sideXp, sideZp)));
            corner3z = MathF.Max(myHeight, MathF.Max(c3, MathF.Max(sideXn, sideZp)));
        }

        float baseY = py - 0.5f;
        float xn = px - 0.5f, xp = px + 0.5f;
        float zn = pz - 0.5f, zp = pz + 0.5f;

        // ── Top face: a 4-triangle fan (not a flat quad) so each corner can sit at
        //    its own blended height. ──────────────────────────────────────────────
        if (!matchUp)
        {
            float avgZ = (corner0z + corner1z + corner2z + corner3z) * 0.25f;
            var mid = new vec3(px, baseY + avgZ, pz);
            var t0 = new vec3(xn, baseY + corner0z, zn);
            var t1 = new vec3(xp, baseY + corner1z, zn);
            var t2 = new vec3(xp, baseY + corner2z, zp);
            var t3 = new vec3(xn, baseY + corner3z, zp);
            var uMid = new vec2(0.5f, 0.5f);
            var u0 = new vec2(0f, 0f);
            var u1 = new vec2(1f, 0f);
            var u2 = new vec2(1f, 1f);
            var u3 = new vec2(0f, 1f);

            vec3 up = new vec3(0f, 1f, 0f);
            AddLiquidTri(stillAcc, mid, t0, t1, up, uMid, u0, u1);
            AddLiquidTri(stillAcc, mid, t1, t2, up, uMid, u1, u2);
            AddLiquidTri(stillAcc, mid, t2, t3, up, uMid, u2, u3);
            AddLiquidTri(stillAcc, mid, t3, t0, up, uMid, u3, u0);
        }

        // ── Bottom face (flat; fluids always touch the block's floor). ───────────
        if (!matchDown && !solidDown)
        {
            var b0 = new vec3(xn, baseY, zn);
            var b1 = new vec3(xp, baseY, zn);
            var b2 = new vec3(xp, baseY, zp);
            var b3 = new vec3(xn, baseY, zp);
            vec3 down = new vec3(0f, -1f, 0f);
            AddLiquidTri(stillAcc, b0, b2, b1, down, new vec2(0, 0), new vec2(1, 1), new vec2(1, 0));
            AddLiquidTri(stillAcc, b0, b3, b2, down, new vec2(0, 0), new vec2(0, 1), new vec2(1, 1));
        }

        // ── Side faces, cropped from the flow texture's bottom edge upward. ──────
        if (!matchXp && !solidXp)
            EmitLiquidSideFace(flowAcc, new vec3(1f, 0f, 0f), baseY, xp, zn, corner1z, 0f, xp, zp, corner2z, 1f);
        if (!matchXn && !solidXn)
            EmitLiquidSideFace(flowAcc, new vec3(-1f, 0f, 0f), baseY, xn, zp, corner3z, 0f, xn, zn, corner0z, 1f);
        if (!matchZn && !solidZn)
            EmitLiquidSideFace(flowAcc, new vec3(0f, 0f, -1f), baseY, xn, zn, corner0z, 0f, xp, zn, corner1z, 1f);
        if (!matchZp && !solidZp)
            EmitLiquidSideFace(flowAcc, new vec3(0f, 0f, 1f), baseY, xp, zp, corner2z, 0f, xn, zp, corner3z, 1f);
    }

    internal static bool TryResolveLegacyBlock(
        int blockId,
        int blockData,
        out string blockName,
        out string? variantHint)
    {
        variantHint = null;

        switch (blockId)
        {
            case 0: blockName = "air"; return true;
            case 1: blockName = "stone"; return true;
            case 2: blockName = "grass_block"; return true;
            case 3: blockName = "dirt"; return true;
            case 4: blockName = "cobblestone"; return true;
            case 5:
                blockName = (blockData & 0x3) switch
                {
                    1 => "spruce_planks",
                    2 => "birch_planks",
                    3 => "jungle_planks",
                    _ => "oak_planks"
                };
                return true;
            case 6:
                blockName = (blockData & 0x7) switch
                {
                    1 => "spruce_sapling",
                    2 => "birch_sapling",
                    3 => "jungle_sapling",
                    4 => "acacia_sapling",
                    5 => "dark_oak_sapling",
                    _ => "oak_sapling"
                };
                return true;
            case 7: blockName = "bedrock"; return true;
            case 8: blockName = "water"; variantHint = "level=0"; return true;
            case 9: blockName = "water"; variantHint = "level=0"; return true;
            case 10: blockName = "lava"; variantHint = "level=0"; return true;
            case 11: blockName = "lava"; variantHint = "level=0"; return true;
            case 12: blockName = (blockData & 0x1) == 1 ? "red_sand" : "sand"; return true;
            case 13: blockName = "gravel"; return true;
            case 14: blockName = "gold_ore"; return true;
            case 15: blockName = "iron_ore"; return true;
            case 16: blockName = "coal_ore"; return true;
            case 17:
                blockName = (blockData & 0x3) switch
                {
                    1 => "spruce_log",
                    2 => "birch_log",
                    3 => "jungle_log",
                    _ => "oak_log"
                };
                variantHint = (blockData & 0xC) switch
                {
                    0x4 => "axis=x",
                    0x8 => "axis=z",
                    _ => "axis=y"
                };
                return true;
            case 18:
                blockName = (blockData & 0x3) switch
                {
                    1 => "spruce_leaves",
                    2 => "birch_leaves",
                    3 => "jungle_leaves",
                    _ => "oak_leaves"
                };
                return true;
            case 19: blockName = "sponge"; return true;
            case 20: blockName = "glass"; return true;
            case 21: blockName = "lapis_ore"; return true;
            case 22: blockName = "lapis_block"; return true;
            case 23: blockName = "dispenser"; return true;
            case 24: blockName = "sandstone"; return true;
            case 25: blockName = "note_block"; return true;
            case 26: blockName = "red_bed"; return true;
            case 27: blockName = "powered_rail"; return true;
            case 28: blockName = "detector_rail"; return true;
            case 29:
                blockName = "sticky_piston";
                variantHint = LegacyPistonVariantHint(blockData);
                return true;
            case 30: blockName = "cobweb"; return true;
            case 31:
                blockName = (blockData & 0x3) switch
                {
                    1 => "short_grass",
                    2 => "fern",
                    _ => "dead_bush"
                };
                return true;
            case 32: blockName = "dead_bush"; return true;
            case 33:
                blockName = "piston";
                variantHint = LegacyPistonVariantHint(blockData);
                return true;
            case 35:
                blockName = WoolColors[blockData & 0x0F] + "_wool";
                return true;
            case 34:
            case 36:
                blockName = "piston_head";
                variantHint = LegacyPistonHeadVariantHint(blockData);
                return true;
            case 37: blockName = "dandelion"; return true;
            case 38: blockName = "poppy"; return true;
            case 39: blockName = "brown_mushroom"; return true;
            case 40: blockName = "red_mushroom"; return true;
            case 41: blockName = "gold_block"; return true;
            case 42: blockName = "iron_block"; return true;
            case 43:
            {
                // Legacy double slabs by type metadata.
                int type = blockData & 0x7;
                blockName = type switch
                {
                    1 => "sandstone_slab",
                    2 => "oak_slab",
                    3 => "cobblestone_slab",
                    4 => "brick_slab",
                    _ => "smooth_stone_slab"
                };
                variantHint = "type=double";
                return true;
            }
            case 44:
            {
                // Legacy half slabs by type + top-bit metadata.
                int type = blockData & 0x7;
                bool isTop = (blockData & 0x8) != 0;
                blockName = type switch
                {
                    1 => "sandstone_slab",
                    2 => "oak_slab",
                    3 => "cobblestone_slab",
                    4 => "brick_slab",
                    _ => "smooth_stone_slab"
                };
                variantHint = isTop ? "type=top" : "type=bottom";
                return true;
            }
            case 45: blockName = "bricks"; return true;
            case 46: blockName = "tnt"; return true;
            case 47: blockName = "bookshelf"; return true;
            case 48: blockName = "mossy_cobblestone"; return true;
            case 49: blockName = "obsidian"; return true;
            case 50:
            {
                // 1-4 are wall-mounted; 5 (and 0) are standing torches.
                if (TryLegacyHorizontalFacingFromTorchData(blockData, out string? torchFacing))
                {
                    blockName = "wall_torch";
                    variantHint = $"facing={torchFacing}";
                }
                else
                {
                    blockName = "torch";
                }
                return true;
            }
            case 51:
                blockName = "fire";
                variantHint = "north=false,east=false,south=false,west=false,up=false";
                return true;
            case 52: blockName = "spawner"; return true;
            case 53:
                blockName = "oak_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 54:
            {
                blockName = "chest";
                if (TryLegacyHorizontalFacingFrom2To5(blockData, out string? chestFacing))
                    variantHint = $"facing={chestFacing}";
                return true;
            }
            case 55:
                blockName = "redstone_wire";
                variantHint = LegacyRedstoneWireVariantHint(blockData);
                return true;
            case 56: blockName = "diamond_ore"; return true;
            case 57: blockName = "diamond_block"; return true;
            case 58: blockName = "crafting_table"; return true;
            case 59:
                blockName = "wheat";
                variantHint = $"age={Math.Clamp(blockData, 0, 7)}";
                return true;
            case 60: blockName = "farmland"; return true;
            case 61:
            {
                blockName = "furnace";
                if (TryLegacyFurnaceFacing(blockData, out string? furnaceFacing))
                    variantHint = $"facing={furnaceFacing},lit=false";
                else
                    variantHint = "lit=false";
                return true;
            }
            case 62:
            {
                blockName = "furnace";
                if (TryLegacyFurnaceFacing(blockData, out string? furnaceFacing))
                    variantHint = $"facing={furnaceFacing},lit=true";
                else
                    variantHint = "lit=true";
                return true;
            }
            case 63: blockName = "oak_sign"; return true;
            case 64: blockName = "oak_door"; return true; // contextual state resolved in TryLoadLegacyBlocks
            case 65: blockName = "ladder"; return true;
            case 66:
                blockName = "rail";
                variantHint = LegacyRailVariantHint(blockData);
                return true;
            case 67:
                blockName = "cobblestone_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 68:
            {
                if (TryLegacyHorizontalFacingFrom2To5(blockData, out string? signFacing))
                {
                    blockName = "oak_wall_sign";
                    variantHint = $"facing={OppositeFacing(signFacing ?? "north")}";
                }
                else
                {
                    blockName = "oak_sign";
                }
                return true;
            }
            case 69: blockName = "lever"; return true;
            case 70: blockName = "stone_pressure_plate"; return true;
            case 71: blockName = "iron_door"; return true; // contextual state resolved in TryLoadLegacyBlocks
            case 72: blockName = "oak_pressure_plate"; return true;
            case 73: blockName = "redstone_ore"; return true;
            case 74: blockName = "redstone_ore"; return true;
            case 75:
            case 76:
            {
                if (TryLegacyHorizontalFacingFromTorchData(blockData, out string? redTorchFacing))
                {
                    blockName = "redstone_wall_torch";
                    variantHint = $"facing={redTorchFacing},lit={(blockId == 76 ? "true" : "false")}";
                }
                else
                {
                    blockName = "redstone_torch";
                    variantHint = blockId == 76 ? "lit=true" : "lit=false";
                }
                return true;
            }
            case 77:
            case 143:
            {
                blockName = blockId == 77 ? "stone_button" : "oak_button";
                bool powered = (blockData & 0x8) != 0;
                int orient = blockData & 0x7;
                if (TryLegacyHorizontalFacingFromButtonData(orient, out string? buttonFacing))
                    variantHint = $"face=wall,facing={buttonFacing},powered={(powered ? "true" : "false")}";
                else
                {
                    string face = orient == 0 ? "ceiling" : orient == 5 ? "floor" : "wall";
                    variantHint = $"face={face},facing=north,powered={(powered ? "true" : "false")}";
                }
                return true;
            }
            case 78: blockName = "snow"; return true;
            case 79: blockName = "ice"; return true;
            case 80: blockName = "snow_block"; return true;
            case 81: blockName = "cactus"; return true;
            case 82: blockName = "clay"; return true;
            case 83: blockName = "sugar_cane"; return true;
            case 84: blockName = "jukebox"; return true;
            case 85: blockName = "oak_fence"; return true;
            case 86: blockName = "carved_pumpkin"; return true;
            case 87: blockName = "netherrack"; return true;
            case 88: blockName = "soul_sand"; return true;
            case 89: blockName = "glowstone"; return true;
            case 91: blockName = "jack_o_lantern"; return true;
            case 96:
            {
                // Legacy trapdoor data: lower bits = facing, bit2=open, bit3=top-half.
                blockName = "oak_trapdoor";
                bool open = (blockData & 0x4) != 0;
                bool top = (blockData & 0x8) != 0;
                string facing = (blockData & 0x3) switch
                {
                    0 => "north",
                    1 => "south",
                    2 => "east",
                    3 => "west",
                    _ => "north"
                };
                variantHint = $"facing={facing},half={(top ? "top" : "bottom")},open={(open ? "true" : "false")}";
                return true;
            }
            case 97:
                blockName = (blockData & 0x7) switch
                {
                    1 => "infested_cobblestone",
                    2 => "infested_stone_bricks",
                    3 => "infested_mossy_stone_bricks",
                    4 => "infested_cracked_stone_bricks",
                    5 => "infested_chiseled_stone_bricks",
                    _ => "infested_stone"
                };
                return true;
            case 95: blockName = WoolColors[blockData & 0x0F] + "_stained_glass"; return true;
            case 98: blockName = "stone_bricks"; return true;
            case 99:
            case 100:
                blockName = blockData is 10 or 15
                    ? "mushroom_stem"
                    : blockId == 99 ? "brown_mushroom_block" : "red_mushroom_block";
                variantHint = LegacyHugeMushroomVariantHint(blockData);
                return true;
            case 103: blockName = "melon"; return true;
            case 101: blockName = "iron_bars"; return true;
            case 102: blockName = "glass_pane"; return true;
            case 106:
                blockName = "vine";
                variantHint = $"south={((blockData & 0x1) != 0).ToString().ToLowerInvariant()}," +
                              $"west={((blockData & 0x2) != 0).ToString().ToLowerInvariant()}," +
                              $"north={((blockData & 0x4) != 0).ToString().ToLowerInvariant()}," +
                              $"east={((blockData & 0x8) != 0).ToString().ToLowerInvariant()},up=false";
                return true;
            case 107:
                blockName = "oak_fence_gate";
                variantHint = LegacyFenceGateVariantHint(blockData);
                return true;
            case 108:
                blockName = "brick_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 109:
                blockName = "stone_brick_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 112: blockName = "nether_bricks"; return true;
            case 111: blockName = "lily_pad"; return true;
            case 113: blockName = "nether_brick_fence"; return true;
            case 114:
                blockName = "nether_brick_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 118:
                blockName = blockData is > 0 and <= 3 ? "water_cauldron" : "cauldron";
                if (blockName == "water_cauldron")
                    variantHint = $"level={Math.Clamp(blockData, 1, 3)}";
                return true;
            case 121: blockName = "end_stone"; return true;
            case 123: blockName = "redstone_lamp"; return true;
            case 125: blockName = "double_oak_slab"; return true;
            case 126: blockName = "oak_slab"; return true;
            case 128:
                blockName = "sandstone_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 129: blockName = "emerald_ore"; return true;
            case 133: blockName = "emerald_block"; return true;
            case 134:
                blockName = "spruce_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 135:
                blockName = "birch_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 136:
                blockName = "jungle_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 131:
            {
                blockName = "tripwire_hook";
                string facing = (blockData & 0x3) switch
                {
                    0 => "south",
                    1 => "west",
                    2 => "north",
                    _ => "east"
                };
                bool attached = (blockData & 0x4) != 0;
                bool powered = (blockData & 0x8) != 0;
                variantHint = $"facing={facing},attached={attached.ToString().ToLowerInvariant()},powered={powered.ToString().ToLowerInvariant()}";
                return true;
            }
            case 132:
                blockName = "tripwire";
                variantHint = $"attached={((blockData & 0x2) != 0).ToString().ToLowerInvariant()}," +
                              $"disarmed={((blockData & 0x4) != 0).ToString().ToLowerInvariant()}," +
                              $"powered={((blockData & 0x1) != 0).ToString().ToLowerInvariant()}," +
                              "north=false,east=false,south=false,west=false";
                return true;
            case 144: blockName = "skeleton_skull"; return true;
            case 145:
                blockName = (blockData & 0xC) switch
                {
                    0x4 => "chipped_anvil",
                    0x8 => "damaged_anvil",
                    _ => "anvil"
                };
                variantHint = (blockData & 0x1) == 0 ? "facing=north" : "facing=east";
                return true;
            case 146:
            {
                blockName = "trapped_chest";
                if (TryLegacyHorizontalFacingFrom2To5(blockData, out string? trappedFacing))
                    variantHint = $"facing={trappedFacing}";
                return true;
            }
            case 152: blockName = "redstone_block"; return true;
            case 155: blockName = "quartz_block"; return true;
            case 156:
                blockName = "quartz_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 159: blockName = WoolColors[blockData & 0x0F] + "_terracotta"; return true;
            case 161:
                blockName = (blockData & 0x1) == 1 ? "dark_oak_leaves" : "acacia_leaves";
                return true;
            case 162:
                blockName = (blockData & 0x1) == 1 ? "dark_oak_log" : "acacia_log";
                variantHint = (blockData & 0xC) switch
                {
                    0x4 => "axis=x",
                    0x8 => "axis=z",
                    _ => "axis=y"
                };
                return true;
            case 163:
                blockName = "acacia_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 164:
                blockName = "dark_oak_stairs";
                variantHint = LegacyStairsVariantHint(blockData);
                return true;
            case 170: blockName = "hay_block"; return true;
            case 171: blockName = WoolColors[blockData & 0x0F] + "_carpet"; return true;
            case 172: blockName = "terracotta"; return true;
            case 173: blockName = "coal_block"; return true;
            case 174: blockName = "packed_ice"; return true;
            case 175: blockName = "sunflower"; return true;
            default:
                blockName = string.Empty;
                return false;
        }
    }

    private static string LegacyStairsVariantHint(int data)
    {
        // Legacy stair metadata stores the ascending face direction used by modern facing.
        string facing = (data & 0x3) switch
        {
            0 => "east",
            1 => "west",
            2 => "south",
            3 => "north",
            _ => "north"
        };

        string half = (data & 0x4) != 0 ? "top" : "bottom";
        return $"facing={facing},half={half},shape=straight";
    }

    private static string LegacyPistonVariantHint(int data)
    {
        string facing = LegacyPistonFacing(data);
        bool extended = (data & 0x8) != 0;
        return $"facing={facing},extended={extended.ToString().ToLowerInvariant()}";
    }

    private static string LegacyPistonHeadVariantHint(int data)
    {
        string facing = LegacyPistonFacing(data);
        string type = (data & 0x8) != 0 ? "sticky" : "normal";
        return $"facing={facing},short=false,type={type}";
    }

    private static string LegacyPistonFacing(int data) => (data & 0x7) switch
    {
        0 => "down",
        1 => "up",
        2 => "north",
        3 => "south",
        4 => "west",
        5 => "east",
        _ => "north"
    };

    private static string LegacyRailVariantHint(int data)
    {
        string shape = (data & 0x0F) switch
        {
            1 => "east_west",
            2 => "ascending_east",
            3 => "ascending_west",
            4 => "ascending_north",
            5 => "ascending_south",
            6 => "south_east",
            7 => "south_west",
            8 => "north_west",
            9 => "north_east",
            _ => "north_south"
        };
        return $"shape={shape}";
    }

    private static string LegacyRedstoneWireVariantHint(int data) =>
        $"north=none,east=none,south=none,west=none,power={Math.Clamp(data, 0, 15)}";

    private static string LegacyFenceGateVariantHint(int data)
    {
        string facing = (data & 0x3) switch
        {
            0 => "south",
            1 => "west",
            2 => "north",
            _ => "east"
        };
        bool open = (data & 0x4) != 0;
        bool powered = (data & 0x8) != 0;
        return $"facing={facing},open={open.ToString().ToLowerInvariant()},in_wall=false,powered={powered.ToString().ToLowerInvariant()}";
    }

    private static string LegacyHugeMushroomVariantHint(int data)
    {
        string[] cappedFaces = (data & 0x0F) switch
        {
            1 => ["up", "west", "north"],
            2 => ["up", "north"],
            3 => ["up", "north", "east"],
            4 => ["up", "west"],
            5 => ["up"],
            6 => ["up", "east"],
            7 => ["up", "south", "west"],
            8 => ["up", "south"],
            9 => ["up", "east", "south"],
            10 => ["north", "east", "south", "west"],
            14 => ["up", "down", "north", "east", "south", "west"],
            15 => ["up", "down", "north", "east", "south", "west"],
            _ => []
        };
        var capped = new HashSet<string>(cappedFaces, StringComparer.OrdinalIgnoreCase);
        return string.Join(",", new[] { "down", "east", "north", "south", "up", "west" }
            .Select(face => $"{face}={(capped.Contains(face) ? "true" : "false")}"));
    }

    private static bool TryLegacyHorizontalFacingFrom2To5(int data, out string? facing)
    {
        facing = (data & 0x7) switch
        {
            2 => "south",
            3 => "north",
            4 => "west",
            5 => "east",
            _ => null
        };
        return facing != null;
    }

    private static bool TryLegacyHorizontalFacingFromTorchData(int data, out string? facing)
    {
        facing = (data & 0x7) switch
        {
            1 => "east",
            2 => "west",
            3 => "north",
            4 => "south",
            _ => null
        };
        return facing != null;
    }

    private static bool TryLegacyHorizontalFacingFromButtonData(int data, out string? facing)
    {
        facing = data switch
        {
            1 => "east",
            2 => "west",
            3 => "south",
            4 => "north",
            _ => null
        };
        return facing != null;
    }

    private static bool TryLegacyFurnaceFacing(int data, out string? facing)
    {
        facing = (data & 0x7) switch
        {
            2 => "north",
            3 => "south",
            4 => "west",
            5 => "east",
            _ => null
        };
        return facing != null;
    }

    private static string OppositeFacing(string facing)
    {
        return facing switch
        {
            "north" => "south",
            "south" => "north",
            "east" => "west",
            "west" => "east",
            _ => facing
        };
    }

    private static bool TryResolveLegacyDoor(
        int blockId,
        int blockData,
        byte[] blocks,
        byte[] data,
        int index,
        int width,
        int height,
        int length,
        out string blockName,
        out string variantHint,
        out bool isUpperHalf)
    {
        blockName = blockId switch
        {
            71 => "iron_door",
            193 => "spruce_door",
            194 => "birch_door",
            195 => "jungle_door",
            196 => "acacia_door",
            197 => "dark_oak_door",
            _ => "oak_door"
        };

        int layerSize = width * length;
        bool isUpper = (blockData & 0x8) != 0;
        isUpperHalf = isUpper;

        int lowerData = blockData;
        int upperData = 0;

        if (isUpper)
        {
            int below = index - layerSize;
            if (below >= 0 && below < blocks.Length && blocks[below] == blockId)
                lowerData = below < data.Length ? data[below] & 0x0F : 0;
            upperData = blockData;
        }
        else
        {
            int above = index + layerSize;
            if (above >= 0 && above < blocks.Length && blocks[above] == blockId)
                upperData = above < data.Length ? data[above] & 0x0F : 0;
        }

        string facing = (lowerData & 0x3) switch
        {
            0 => "east",
            1 => "south",
            2 => "west",
            3 => "north",
            _ => "north"
        };

        bool open = (lowerData & 0x4) != 0;
        bool hingeRight = (upperData & 0x1) != 0;

        string half = isUpper ? "upper" : "lower";
        string hinge = hingeRight ? "right" : "left";
        variantHint = $"facing={facing},half={half},hinge={hinge},open={(open ? "true" : "false")}";
        return true;
    }

    private static string BuildLegacyFenceVariantHint(byte[] blocks, int index, int width, int height, int length)
    {
        int layerSize = width * length;
        int y = index / layerSize;
        int rem = index % layerSize;
        int z = rem / width;
        int x = rem % width;

        bool IsFenceLike(int nx, int ny, int nz)
        {
            if (nx < 0 || ny < 0 || nz < 0 || nx >= width || ny >= height || nz >= length)
                return false;

            int nIndex = ny * layerSize + nz * width + nx;
            int id = blocks[nIndex];
            return id == 85 || id == 107; // oak_fence and oak_fence_gate
        }

        bool north = IsFenceLike(x, y, z - 1);
        bool east = IsFenceLike(x + 1, y, z);
        bool south = IsFenceLike(x, y, z + 1);
        bool west = IsFenceLike(x - 1, y, z);

        return $"north={(north ? "true" : "false")},east={(east ? "true" : "false")},south={(south ? "true" : "false")},west={(west ? "true" : "false")}";
    }

    /// <summary>
    /// Loads a texture from the given file path and creates an OpenGL texture.
    /// Supports PNG, JPG, BMP, TGA, GIF, WebP, and TIFF formats with RGBA color components.
    /// Images are flipped vertically on load to match OpenGL conventions.
    /// </summary>
    private unsafe uint LoadPrimitiveTextureFromFile(string filePath)
    {
        if (Gl == null || !File.Exists(filePath))
            return 0;

        try
        {
            // Flip image vertically on load for OpenGL Y-axis convention
            StbImage.stbi_set_flip_vertically_on_load(1);
            
            var bytes = File.ReadAllBytes(filePath);
            ImageResult img = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
            
            // Reset to default behavior
            StbImage.stbi_set_flip_vertically_on_load(0);

            uint tex = Gl.GenTexture();
            Gl.BindTexture(GLEnum.Texture2D, tex);

            graphics.VeldridTextureAssets.Upload(Gl, tex, img.Data, (uint)img.Width, (uint)img.Height, linear: true);

            // Use linear filtering for better image quality
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
            // Allow wrapping for tileable textures
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.BindTexture(GLEnum.Texture2D, 0);

            return tex;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to load primitive texture '{filePath}': {ex.Message}");
            return 0;
        }
    }

    /// <summary>
    /// Copies a texture file to the project's assets folder and returns the project-relative path.
    /// If no project is active, returns the original absolute path.
    /// </summary>
    private string CopyTextureToProject(string sourcePath)
    {
        if (!File.Exists(sourcePath))
            return "";

        if (ProjectManager == null || !ProjectManager.HasProject)
            return sourcePath;

        try
        {
            return ResolveTexturePathForProject(sourcePath, relativePath: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to copy texture to project: {ex.Message}");
            return sourcePath;
        }
    }

    private string ResolveTexturePathForProject(string sourcePath, bool relativePath = false)
    {
        var manager = ProjectManager ?? core.project.ProjectManager.Instance;
        string fullSourcePath = manager.ResolveAssetPath(sourcePath);
        if (!manager.HasProject)
            return fullSourcePath;

        var existing = manager.GetProjectAssets().FirstOrDefault(asset =>
            asset.AssetType == ProjectAssetType.Image && manager.AssetMatchesPath(asset, fullSourcePath));
        var texture = existing ?? manager.AddAsset(fullSourcePath, ProjectAssetType.Image);
        if (relativePath && texture.StoredInProject && !string.IsNullOrWhiteSpace(texture.RelativePath))
            return texture.RelativePath;
        return manager.GetAssetFullPath(texture);
    }

    // ── Spawn logic ───────────────────────────────────────────────────────────

    private void TrySpawn()
    {
        if (_selectedCategory == "Items")
        {
            TrySpawnItem();
            return;
        }

        if (_selectedCategory == "Particle Spawners")
        {
            TrySpawnParticleSpawner();
            return;
        }

        if (_selectedCategory == "Scenery")
        {
            var filteredScenery = GetFilteredObjects();
            if (_selectedObjectIndex < 0 || _selectedObjectIndex >= filteredScenery.Count) return;
            SpawnScenery(filteredScenery[_selectedObjectIndex]);
            return;
        }

        if (_selectedCategory == "Blocks")
        {
            TrySpawnBlock();
            return;
        }

        if (IsModelCatalogCategory)
        {
            TrySpawnCharacter();
            return;
        }

        var filtered = GetFilteredObjects();
        if (_selectedObjectIndex < 0 || _selectedObjectIndex >= filtered.Count) return;

        SpawnObject(filtered[_selectedObjectIndex]);
        _isOpen = false;
    }

    private void TrySpawnParticleSpawner()
    {
        if (_selectedObjectIndex < 0)
            return;

        string? presetPath = SelectedParticlePresetPath;
        string baseName = presetPath == null ? "Particle Spawner" : Path.GetFileNameWithoutExtension(presetPath);
        int nextNum = GetNextAvailableObjectNumber(baseName);
        string fullName = nextNum > 1 ? $"{baseName}{nextNum}" : baseName;

        string libraryEntryId = _selectedParticleLibraryEntryId;
        SpawnWithCursor(() =>
        {
            try
            {
                return presetPath == null ? SpawnParticleSpawnerObject(fullName, libraryEntryId) :
                    SpawnParticlePresetObject(fullName, presetPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.Error.WriteLine($"Failed to load particle preset '{presetPath}': {ex.Message}");
                _objectImportError = ex.Message;
                return null;
            }
        });
        _isOpen = false;
    }

    private void TrySpawnBlock()
    {
        if (_selectedObjectIndex < 0) return;

        // Get the block name from the registry list (not the filtered category list,
        // since blocks uses its own per-column search)
        var blockList = BlockRegistry.Blocks;
        if (_selectedObjectIndex >= blockList.Count) return;

        string blockName = blockList[_selectedObjectIndex];
        if (GetBlockBannerModel(blockName) is { } bannerModel)
        {
            SpawnWithCursor(() => BuildBlockBanner(blockName, bannerModel) is { } banner
                ? RegisterBannerProp(banner, blockName, "")
                : null);
            _isOpen = false;
            return;
        }

        // Default to first variant if none explicitly selected
        int variantIndex = _selectedVariantIndex >= 0 ? _selectedVariantIndex : 0;
        var variants = GetSpawnBlockVariants(blockName);
        if (variants.Count == 0) return;
        if (variantIndex >= variants.Count) variantIndex = 0;

        var variant = variants[variantIndex];
        string resourcePackId = _spawnResourcePackId;
        SpawnWithCursor(() => SpawnBlockObject(blockName, variant, resourcePackId));
        _isOpen = false;
    }

    private string GetEffectiveBlockTextureSourceId(string blockName = "")
    {
        string normalizedResourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(_spawnResourcePackId);
        if (!string.IsNullOrWhiteSpace(normalizedResourcePackId))
            return normalizedResourcePackId;

        string blockSourceId = string.IsNullOrEmpty(blockName)
            ? _spawnBlockSourceId
            : BlockRegistry.GetBlockSourceId(blockName);
        return MinecraftDataLoader.NormalizeResourcePackId(blockSourceId);
    }

    private void ResetSkinDownloadSelection()
    {
        _characterSelectionRevision++;
        _skinDownloadError = null;
    }

    private void RenderSkinDownload()
    {
        ImGui.Separator();
        UiText.Wrapped(Localization.T("text.panel.spawn.skin_username"));
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##skinUsername", Localization.T("text.panel.spawn.java_username"), ref _skinUsername, 64);
        bool valid = MinecraftSkinDownloader.IsValidUsername(_skinUsername.Trim());
        ImGui.BeginDisabled(_skinDownloadTask != null || !valid);
        if (ImGui.Button(Localization.Label("text.panel.spawn.download_skin", "Download skin##downloadSkin"), new Vector2(-1, 0)))
        {
            _skinDownloadError = null;
            _skinDownloadRevision = _characterSelectionRevision;
            _skinDownloadEntry = SelectedModelCatalog[_selectedObjectIndex];
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MineImatorSimplyRemade", "Skins");
            _skinDownloadTask = MinecraftSkinDownloader.DownloadAsync(_skinUsername, directory);
        }
        ImGui.EndDisabled();
        if (_skinDownloadTask != null)
            UiText.Wrapped(Localization.T("text.panel.spawn.downloading_skin"));
        else if (_skinDownloadError != null)
            UiText.Wrapped(Localization.Format("text.panel.spawn.skin_download_failed", _skinDownloadError));
        else if (!valid && _skinUsername.Length > 0)
            UiText.Wrapped(Localization.T("text.panel.spawn.invalid_skin_username"));
    }

    private void CompleteSkinDownload()
    {
        if (_skinDownloadTask is not { IsCompleted: true }) return;
        bool stillSelected = _skinDownloadRevision == _characterSelectionRevision &&
            _selectedCategory == "Characters" && _selectedObjectIndex >= 0 &&
            _selectedObjectIndex < SelectedModelCatalog.Count &&
            ReferenceEquals(SelectedModelCatalog[_selectedObjectIndex], _skinDownloadEntry);
        try
        {
            string path = _skinDownloadTask.GetAwaiter().GetResult();
            if (stillSelected)
            {
                _customCharTexturePath = path;
                _selectedCharTextureIndex = _skinDownloadEntry!.TextureVariants.ToList().FindIndex(variant => variant.IsCustom);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or
            UnauthorizedAccessException or JsonException or FormatException or OperationCanceledException or ArgumentException)
        {
            if (stillSelected)
                _skinDownloadError = exception.Message;
        }
        finally
        {
            _skinDownloadTask = null;
            _skinDownloadEntry = null;
        }
    }

    private void TrySpawnCharacter()
    {
        var chars = SelectedModelCatalog;
        if (_selectedObjectIndex < 0 || _selectedObjectIndex >= chars.Count) return;

        var entry = chars[_selectedObjectIndex];

        // Resolve optional texture override from the variants list
        string? textureOverride = null;
        if (entry.TextureVariants.Count > 0)
        {
            int texIdx = _selectedCharTextureIndex >= 0 &&
                         _selectedCharTextureIndex < entry.TextureVariants.Count
                ? _selectedCharTextureIndex
                : 0;

            var variant = entry.TextureVariants[texIdx];
            if (variant.IsCustom)
            {
                // Custom variant: require the user to have picked a file first.
                if (string.IsNullOrEmpty(_customCharTexturePath)) return;
                textureOverride = _customCharTexturePath;
            }
            else
            {
                textureOverride = variant.FilePath;
            }
        }

        string modelPath = ResolveCharacterModelPath(entry);
        string category = _selectedCategory;
        var part = category == "Model part" ? SelectedModelPart : null;
        if (category == "Model part" && part == null) return;
        SpawnWithCursor(() =>
        {
            if (part != null)
                return SpawnModelPartFromPath(modelPath, part.SourceNodePath, textureOverride);
            var model = SpawnCustomModelFromPath(modelPath, textureOverride);
            if (model != null)
            {
                model.SpawnCategory = category;
                model.InheritPose = string.Equals(category, "Equipment", StringComparison.Ordinal);
            }
            return model;
        });
        _isOpen = false;
    }

    public SceneObject? SpawnModelPartFromPath(string modelPath, IReadOnlyList<int> sourceNodePath,
        string? textureOverridePath = null)
    {
        var root = SpawnCustomModelFromPath(modelPath, textureOverridePath);
        if (root == null) return null;
        Viewport!.SceneObjects.Remove(root);
        try
        {
            var part = ExtractModelPart(root, sourceNodePath);
            int number = GetNextAvailableObjectNumber(part.Name);
            if (number > 1) part.Name += number;
            Viewport.SceneObjects.Add(part);
            return part;
        }
        catch (InvalidDataException ex)
        {
            _objectImportError = ex.Message;
            Console.Error.WriteLine(_objectImportError);
            return null;
        }
    }

    public static SceneObject ExtractModelPart(SceneObject root, IReadOnlyList<int> sourceNodePath)
    {
        SceneObject part = root;
        foreach (int index in sourceNodePath)
        {
            if ((uint)index >= (uint)part.Children.Count)
            {
                DisposeModelGeometry(root);
                throw new InvalidDataException("The selected model part's source node path is invalid.");
            }
            part = part.Children[index];
        }
        part.Parent?.RemoveChild(part);
        foreach (var child in part.Children.ToArray())
        {
            part.RemoveChild(child);
            DisposeModelGeometry(child);
        }
        if (part != root) DisposeModelGeometry(root);
        part.SetLocalPosition(vec3.Zero);
        if (part is MiBoneSceneObject bone) bone.CommitBasePose();
        part.SourceNodePath = sourceNodePath.ToList();
        part.SpawnCategory = "Model part";
        part.RestoreExactChildren = true;
        part.IsSelectable = true;
        part.HideInSceneTree = false;
        return part;
    }

    private static void DisposeModelGeometry(SceneObject root)
    {
        foreach (var node in new[] { root }.Concat(root.GetAllDescendants()))
        {
            foreach (var mesh in node.Visuals) mesh.Dispose();
            if (node is BoneSceneObject bone) bone.IndicatorMesh?.Dispose();
        }
    }

    private void TrySpawnItem()
    {
        if (string.IsNullOrEmpty(_selectedTileKey)) return;
        string tileKey = _selectedTileKey;
        ItemAtlasSource atlasSource = _itemAtlasSource;
        bool is3D = _item3DMode;
        bool bounce = _itemBounce, spin = _itemSpin, faceCamera = _itemFaceCamera;
        SpawnWithCursor(() => SpawnItemObject(tileKey, atlasSource, is3D, bounce, spin, faceCamera));
        _isOpen = false;
    }

    private void SpawnObject(string objectName)
    {
        if (Viewport == null) return;

        int nextNum = GetNextAvailableObjectNumber(objectName);
        string fullName = nextNum > 1 ? $"{objectName}{nextNum}" : objectName;

        switch (_selectedCategory)
        {
            case "Camera":
                SpawnWithCursor(() => SpawnCameraObject(fullName));
                break;

            case "Light":
                SpawnWithCursor(() => SpawnLightObject(fullName, objectName));
                break;

            case "Effects":
                if (objectName == "Fluid Simulation")
                    SpawnWithCursor(() => SpawnFluidObject(fullName));
                else
                {
                    var settings = objectName == "Ring / Portal"
                        ? ProceduralEffectSettings.Portal : ProceduralEffectSettings.Lightning;
                    SpawnWithCursor(() => SpawnProceduralEffectObject(fullName, settings));
                }
                break;

            case "Custom Models":
                SpawnCustomModel(objectName);
                break;

            case "Scenery":
                SpawnScenery(objectName);
                break;

            default:
                // Primitives and any future categories that use SceneObject
                // For textured primitives, pass the selected texture
                if (_selectedCategory == "Primitives" && (objectName is "Plane" or "Cube" or "Sphere" or "Cylinder" or "Cone"))
                {
                    string texturePath = "";
                    if (_selectedPrimitiveTextureId != 0 && !string.IsNullOrEmpty(_selectedPrimitiveTexturePath))
                    {
                        texturePath = CopyTextureToProject(_selectedPrimitiveTexturePath);
                    }
                    var orientation = _selectedPrimitivePlaneOrientation;
                    bool cubeMapped = _selectedPrimitiveCubeMapped;
                    bool sphereSmooth = _selectedPrimitiveSphereSmooth;
                    int sphereSegments = _selectedPrimitiveSphereSegments, sphereRings = _selectedPrimitiveSphereRings;
                    int radialSegments = _selectedPrimitiveRadialSegments;
                    bool radialSmooth = _selectedPrimitiveRadialSmooth, radialClosed = _selectedPrimitiveRadialClosed;
                    bool radialMapped = _selectedPrimitiveRadialMapped;
                    int icosphereSubdivision = _selectedPrimitiveIcosphereSubdivision;
                    float icosphereMorph = _selectedPrimitiveIcosphereMorph;
                    float torusMajorRadius = _selectedPrimitiveTorusMajorRadius;
                    float torusMinorRadius = _selectedPrimitiveTorusMinorRadius;
                    SpawnWithCursor(() => SpawnPrimitiveObject(objectName, fullName, 0, texturePath,
                        orientation, cubeMapped, sphereSmooth, sphereSegments, sphereRings,
                        radialSegments, radialSmooth, radialClosed, radialMapped,
                        icosphereSubdivision, icosphereMorph, torusMajorRadius, torusMinorRadius));
                }
                else
                {
                    SpawnWithCursor(() => SpawnPrimitiveObject(objectName, fullName));
                }
                break;
        }

        // The SceneTree rebuilds itself every frame from Viewport.SceneObjects,
        // so no explicit refresh call is needed after a spawn.
    }

    /// <summary>
    /// Creates and registers a <see cref="SceneObject"/> carrying an
    /// <see cref="ExtrudedItemMesh"/> built from the selected atlas tile.
    /// </summary>
    public SceneObject? SpawnItemObject(string tileKey, ItemAtlasSource atlasSource, bool is3D,
        bool bounce = false, bool spin = false, bool faceCamera = false)
    {
        if (Viewport == null || Gl == null) return null;

        if (atlasSource == ItemAtlasSource.ItemAtlas)
            ItemsAtlas.EnsureProjectCustomTexturesLoaded();

        // Resolve texture ID and pixel data from the appropriate atlas
        uint tileTexId = 0;
        byte[]? tilePixels = null;
        int tileWidth;
        int tileHeight;

        if (atlasSource == ItemAtlasSource.ItemAtlas)
        {
            ItemsAtlas.Textures.TryGetValue(tileKey, out tileTexId);
            ItemsAtlas.TilePixels.TryGetValue(tileKey, out tilePixels);
            ItemsAtlas.TryGetTileDimensions(tileKey, out tileWidth, out tileHeight);
        }
        else
        {
            TerrainAtlas.Textures.TryGetValue(tileKey, out tileTexId);
            TerrainAtlas.TilePixels.TryGetValue(tileKey, out tilePixels);
            tileWidth = TerrainAtlas.TileSize;
            tileHeight = TerrainAtlas.TileSize;
        }

        if (tileTexId == 0 || tilePixels == null) return null;

        string atlasLabel = atlasSource == ItemAtlasSource.ItemAtlas ? "Item" : "Block";
        string baseName   = $"{atlasLabel}[{tileKey}]";
        int nextNum       = GetNextAvailableObjectNumber(baseName);
        string fullName   = nextNum > 1 ? $"{baseName}{nextNum}" : baseName;

        var obj = new SceneObject
        {
            Name          = fullName,
            ObjectType    = baseName,
            SpawnCategory = "Items",
            TextureType   = atlasSource == ItemAtlasSource.ItemAtlas ? "item" : "block",
            ItemTileKey   = tileKey,
            ItemBounce    = bounce,
            ItemSpin      = spin,
            ItemFaceCamera = faceCamera,
            ResourcePackId = GetSourceIdFromTextureKey(tileKey),
            Position      = vec3.Zero
        };
        obj.AssignObjectId();

        int tileSize = Math.Max(tileWidth, tileHeight);
        obj.PivotOffset = ExtrudedItemMesh.GetDefaultPivotOffset(tileWidth, tileHeight);
        var mesh = new ExtrudedItemMesh(
            Gl,
            tileTexId,
            tilePixels,
            is3D: is3D,
            tileSize: tileSize,
            tileWidth: tileWidth,
            tileHeight: tileHeight,
            extrudeDepth: 1f / 16f);
        mesh.MinecraftTextureKey = tileKey;
        mesh.MinecraftItemTexture = atlasSource == ItemAtlasSource.ItemAtlas;

        obj.AddMesh(mesh);
        Viewport.SceneObjects.Add(obj);
        return obj;
    }

    public FluidSceneObject? SpawnFluidObject(string objectName, FluidSettings? settings = null)
    {
        if (Viewport == null) return null;
        var obj = new FluidSceneObject { Name = objectName, Settings = settings ?? new() };
        obj.AssignObjectId();
        if (Gl != null)
        {
            obj.AddMesh(new Mesh(Gl));
            obj.EvaluateGeometry(0f);
            obj.ApplyMaterialSettingsToMeshes();
        }
        Viewport.SceneObjects.Add(obj);
        return obj;
    }

    private static int InferTileSizeFromPixels(byte[]? pixels, int fallback)
    {
        if (pixels == null || pixels.Length < 4)
            return fallback;

        int pixelCount = pixels.Length / 4;
        int side = (int)Math.Sqrt(pixelCount);
        return side > 0 && side * side == pixelCount ? side : fallback;
    }

    private static bool IsTextureKeyFromSelectedSource(string textureKey, string selectedSourceId)
    {
        string selected = MinecraftDataLoader.NormalizeResourcePackId(selectedSourceId);
        string keySource = GetSourceIdFromTextureKey(textureKey);

        // Default source shows base/non-external keys.
        if (string.IsNullOrWhiteSpace(selected))
            return string.IsNullOrWhiteSpace(keySource);

        return string.Equals(keySource, selected, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBlockFromSelectedSource(string blockName, string selectedSourceId)
    {
        string selected = MinecraftDataLoader.NormalizeResourcePackId(selectedSourceId);
        string blockSource = MinecraftDataLoader.NormalizeResourcePackId(BlockRegistry.GetBlockSourceId(blockName));

        // Default source shows vanilla/non-namespaced blocks.
        if (string.IsNullOrWhiteSpace(selected))
            return string.IsNullOrWhiteSpace(blockSource);

        return string.Equals(blockSource, selected, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetSourceIdFromTextureKey(string textureKey)
    {
        if (string.IsNullOrWhiteSpace(textureKey))
            return "";

        const string prefix = "resourcepack:";
        if (!textureKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return "";

        string rest = textureKey[prefix.Length..];
        int sep = rest.IndexOf(':');
        if (sep <= 0)
            return "";

        return MinecraftDataLoader.NormalizeResourcePackId(rest[..sep]);
    }

    // ── Public spawn helpers ─────────────────────────────────────────────────

    private static PathSceneObject CreateDefaultPath(string name)
    {
        var path = new PathSceneObject { Name = name };
        vec3[] positions = [new(-2, 0, 0), new(0, 0, 2), new(2, 0, 0), new(0, 0, -2)];
        for (int i = 0; i < positions.Length; i++)
            path.AddChild(new PathPointSceneObject { Name = $"Point {i + 1}", Position = positions[i] });
        return path;
    }

    public PathSceneObject? SpawnPathObject(string objectName, bool addDefaultPoints = true)
    {
        if (Viewport == null) return null;
        var path = new PathSceneObject { Name = objectName };
        path.AssignObjectId();
        if (Gl != null) path.AddMesh(new Mesh(Gl));
        Viewport.SceneObjects.Add(path);
        if (addDefaultPoints)
        {
            foreach (var point in CreateDefaultPath(objectName).Children.OfType<PathPointSceneObject>())
            {
                var spawned = SpawnPathPointObject(point.Name)!;
                spawned.Position = point.Position;
                Viewport.SceneObjects.Remove(spawned);
                path.AddChild(spawned);
            }
        }
        path.EvaluateGeometry();
        path.ApplyMaterialSettingsToMeshes();
        return path;
    }

    public PathPointSceneObject? SpawnPathPointObject(string objectName)
    {
        if (Viewport == null) return null;
        var point = new PathPointSceneObject { Name = objectName };
        point.AssignObjectId();
        if (Gl != null) point.AddMesh(new SphereMesh(Gl, 0.12f, 8, 6) { PickOnly = true });
        Viewport.SceneObjects.Add(point);
        return point;
    }

    public ProceduralEffectSceneObject? SpawnProceduralEffectObject(string objectName, ProceduralEffectSettings settings)
    {
        if (Viewport == null) return null;
        var obj = new ProceduralEffectSceneObject { Name = objectName, Settings = settings };
        obj.AssignObjectId();
        if (Gl != null)
        {
            obj.AddMesh(new Mesh(Gl));
            obj.EvaluateGeometry(0f);
            obj.ApplyMaterialSettingsToMeshes();
        }
        Viewport.SceneObjects.Add(obj);
        return obj;
    }

    public ParticleSpawnerSceneObject? SpawnParticleSpawnerObject(
        string objectName,
        string libraryEntryId,
        string? libraryDisplayName = null)
    {
        if (Viewport == null)
            return null;

        string displayName = libraryDisplayName ?? "";
        if (string.IsNullOrWhiteSpace(displayName))
        {
            var selected = GetParticleLibraryOptions().FirstOrDefault(x =>
                string.Equals(x.Id, libraryEntryId, StringComparison.OrdinalIgnoreCase));
            if (selected != null)
                displayName = selected.Name;
        }

        var obj = new ParticleSpawnerSceneObject
        {
            Name = objectName,
            ObjectType = "Particle Spawner",
            SpawnCategory = "Particle Spawners",
            Position = vec3.Zero,
            PivotOffset = vec3.Zero
        };
        obj.SetParticleSource(libraryEntryId, displayName);
        obj.AssignObjectId();

        if (Gl != null)
        {
            var pickMesh = new CubeMesh(Gl)
            {
                Alpha = 0f,
                Albedo = vec3.Zero,
                PickOnly = true
            };
            obj.AddMesh(pickMesh);
        }

        Viewport.SceneObjects.Add(obj);
        return obj;
    }

    public ParticleSpawnerSceneObject? SpawnParticlePresetObject(string objectName, string filePath)
    {
        ParticlePreset preset = ParticlePreset.Load(filePath);
        ValidatePresetTextures(preset);
        ParticleSpawnerSceneObject? obj = SpawnParticleSpawnerObject(objectName, "");
        obj?.SetPreset(preset.Document);
        return obj;
    }

    private static string PresetTexturePath(string sprite, int frame)
    {
        int frames = ParticlePreset.Sprite(sprite).Frames;
        string name = frames > 1 ? $"{sprite}_{frame}" : sprite;
        return Path.Combine(MinecraftDataLoader.GetVersionRoot(), "textures", "particle", name + ".png");
    }

    private static void ValidatePresetTextures(ParticlePreset preset)
    {
        foreach (JsonObject type in preset.Types)
        {
            if (ParticlePreset.Text(type, "temp_type", "template") != "template") continue;
            string sprite = ParticlePreset.Text(type, "sprite_template", "generic");
            for (int frame = 0; frame < ParticlePreset.Sprite(sprite).Frames; frame++)
                if (!File.Exists(PresetTexturePath(sprite, frame)))
                    throw new FileNotFoundException("Particle sprite texture is missing.", PresetTexturePath(sprite, frame));
        }
    }

    internal SceneObject CreatePresetParticle(ParticlePreset preset, int typeIndex)
    {
        JsonObject type = preset.Types[typeIndex];
        if (ParticlePreset.Text(type, "temp_type", "template") == "templateobj")
        {
            JsonObject templateData = ((JsonArray)preset.Document["templates"]!).OfType<JsonObject>()
                .First(template => ParticlePreset.Text(template, "id") == ParticlePreset.Text(type, "temp"));
            MiTemplate template = JsonSerializer.Deserialize(templateData, AppJsonContext.Default.MiTemplate)!;
            SceneObject blockParticle = MiObjectTemplateFactory.Create(MineImatorLoader.Instance, Gl, template, new MiTimeline(),
                new Dictionary<string, MiResource>(), "") ??
                throw new InvalidDataException($"Could not create particle block '{template.Id}'.");
            blockParticle.PivotOffset = new vec3(-blockParticle.TileX, -blockParticle.TileY, -blockParticle.TileZ) * 0.5f;
            if (Gl != null && blockParticle.Visuals.Count == 0)
                throw new InvalidDataException($"Particle block '{blockParticle.ObjectType}' has no renderable Minecraft model.");
            return blockParticle;
        }
        string sprite = ParticlePreset.Text(type, "sprite_template", "generic");
        var obj = new ParticleSpriteSceneObject { SpriteTemplate = sprite, PivotOffset = vec3.Zero };
        obj.SetExplicitMaterialSettings();
        obj.MaterialSettings.DoubleSided = true;
        if (Gl != null)
        {
            float size = ParticlePreset.Sprite(sprite).Size;
            var mesh = new PlaneMesh(Gl, size, size, PlaneOrientation.XY) { IsTranslucent = true };
            // Particle images are loaded top-first, unlike the plane's bottom-origin UVs.
            for (int i = 0; i < mesh.TexCoords.Count; i++)
                mesh.TexCoords[i] = new vec2(mesh.TexCoords[i].x, 1f - mesh.TexCoords[i].y);
            mesh.Upload();
            obj.AddMesh(mesh);
        }
        return obj;
    }

    internal void SetPresetParticleFrame(ParticleSpriteSceneObject obj, int frame)
    {
        if (obj.CurrentFrame == frame) return;
        obj.CurrentFrame = frame;
        string path = PresetTexturePath(obj.SpriteTemplate, frame);
        obj.AlbedoTexturePath = path;
        if (Gl != null)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("Particle sprite texture is missing.", path);
            uint texture = MineImatorLoader.Instance.LoadTextureFromFile(path);
            if (texture == 0) throw new IOException($"Could not load particle texture '{path}'.");
            foreach (var mesh in obj.Visuals) mesh.TextureId = texture;
        }
    }

    /// <summary>Creates and registers a <see cref="CameraSceneObject"/> in the viewport.</summary>
    public CameraSceneObject? SpawnCameraObject(string objectName)
    {
        if (Viewport == null) return null;

        // Place the new camera at the work camera's current eye position and orientation.
        var workCam = Viewport.Camera;
        vec3 spawnPos = workCam.Position;
        float spawnYaw   = workCam.Yaw;
        float spawnPitch = workCam.Pitch;

        var obj = new CameraSceneObject
        {
            Name          = objectName,
            ObjectType    = "Camera",
            SpawnCategory = "Camera",
            PivotOffset   = vec3.Zero
        };
        obj.SetLocalPosition(spawnPos);
        // Camera pitch and mesh RotateX use opposite signs; both angles are radians.
        obj.SetLocalRotation(new vec3(-spawnPitch, spawnYaw, 0f));
        obj.AssignObjectId();

        // Sync the embedded Camera to match the scene-object transform.
        obj.SyncCameraToTransform();

        // If the preference is enabled, copy the full work camera state into the new camera.
        if (PreferencesPanel != null && PreferencesPanel.CopyWorkCameraIntoNewCameras)
        {
            // Copy camera view parameters (Target, Yaw, Pitch, Distance, FovY)
            obj.ViewCamera.Target   = workCam.Target;
            obj.ViewCamera.Yaw      = workCam.Yaw;
            obj.ViewCamera.Pitch    = workCam.Pitch;
            obj.ViewCamera.Distance = workCam.Distance;
            obj.ViewCamera.FovY     = workCam.FovY;
            obj.ViewCamera.Near     = workCam.Near;
            obj.ViewCamera.Far      = workCam.Far;
        }

        // Load the Camera.glb mesh from embedded resources and attach it as the
        // visual representation.  We extract to a temp file because AssimpModelLoader
        // requires a file-system path.
        if (Gl != null)
        {
            var cameraModelRoot = LoadEmbeddedCameraModel(Gl, "Camera.glb");
            if (cameraModelRoot != null)
            {
                // Flatten visuals from the loaded hierarchy into the camera object.
                FlattenVisualsInto(cameraModelRoot, obj);

                // Mark every camera mesh as unlit (flat colour, no shading) and as
                // an overlay (renders in front of all scene geometry).
                foreach (var mesh in obj.Visuals)
                {
                    mesh.Unlit             = true;
                    mesh.DepthTestDisabled = true;
                    obj.InactiveVisuals.Add(mesh);
                }
            }

            // Load the active variant mesh and attach it as a separate visual set.
            // Only one set is visible at a time, controlled by obj.Active.
            int visualCountBeforeActive = obj.Visuals.Count;
            var activeModelRoot = LoadEmbeddedCameraModel(Gl, "CameraActive.glb");
            if (activeModelRoot != null)
            {
                FlattenVisualsInto(activeModelRoot, obj);
                for (int i = visualCountBeforeActive; i < obj.Visuals.Count; i++)
                {
                    var mesh = obj.Visuals[i];
                    mesh.Unlit             = true;
                    mesh.DepthTestDisabled = true;
                    obj.ActiveVisuals.Add(mesh);
                }
            }

            // Apply the initial visibility state: a freshly spawned camera is
            // inactive, so show the inactive mesh set and hide the active one.
            obj.RefreshActiveMesh();

            // Add an invisible cube for object picking (same approach as lights).
            var pickMesh = new CubeMesh(Gl)
            {
                Alpha    = 0f,
                Albedo   = vec3.Zero,
                PickOnly = true
            };
            obj.AddMesh(pickMesh);
        }

        Viewport.SceneObjects.Add(obj);
        return obj;
    }

    /// <summary>
    /// Extracts an embedded <c>*.glb</c> camera model to a temporary file and
    /// loads it via <see cref="AssimpModelLoader"/>.  Returns null on failure.
    /// <paramref name="fileName"/> is the bare file name inside
    /// <c>MineImatorSimplyRemade.assets.mesh</c> (e.g. <c>Camera.glb</c>).
    /// </summary>
    private static SceneObject? LoadEmbeddedCameraModel(GL gl, string fileName)
    {
        string resourceName = $"MineImatorSimplyRemade.assets.mesh.{fileName}";
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            Console.Error.WriteLine($"Embedded {fileName} not found.");
            return null;
        }

        // Write to a temp file so Assimp can load it.
        string tempName = $"MineImatorSimplyRemade_{Path.GetFileNameWithoutExtension(fileName)}.glb";
        string tempPath = Path.Combine(Path.GetTempPath(), tempName);
        using (var fs = File.Create(tempPath))
            stream.CopyTo(fs);

        return AssimpModelLoader.Load(gl, tempPath);
    }

    private static void SaveCubeUvMapGuide()
    {
        const string defaultFileName = "cube-uv-map.png";

        string defaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            defaultFileName);

        var saveResult = Dialog.FileSave("png", defaultPath);
        if (!saveResult.IsOk || string.IsNullOrWhiteSpace(saveResult.Path))
            return;

        string outputPath = saveResult.Path;
        if (!string.Equals(Path.GetExtension(outputPath), ".png", StringComparison.OrdinalIgnoreCase))
            outputPath = Path.ChangeExtension(outputPath, ".png");

        try
        {
            string? outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(outputDir))
                Directory.CreateDirectory(outputDir);

            // Axis labels avoid front/back ambiguity after converting the
            // reference atlas from Z-up to the editor's Y-up coordinates.
            const string guide = """
                <svg xmlns="http://www.w3.org/2000/svg" width="384" height="256" viewBox="0 0 384 256">
                  <path fill="#ffb3b3" d="M0 0h128v128H0z"/>
                  <path fill="#b3b3ff" d="M128 0h128v128H128z"/>
                  <path fill="#ffffb3" d="M256 0h128v128H256z"/>
                  <path fill="#b3ffb3" d="M0 128h128v128H0z"/>
                  <path fill="#b3ffff" d="M128 128h128v128H128z"/>
                  <path fill="#ffb3ff" d="M256 128h128v128H256z"/>
                  <g fill="black" font-family="Arial" font-size="18" text-anchor="middle">
                    <text x="64" y="56">-Z</text><text x="192" y="56">-X</text><text x="320" y="56">+X</text>
                    <text x="64" y="184">+Z</text><text x="192" y="184">+Y</text><text x="320" y="184">-Y</text>
                    <text x="64" y="82">Back</text><text x="192" y="82">Left</text><text x="320" y="82">Right</text>
                    <text x="64" y="210">Front</text><text x="192" y="210">Top</text><text x="320" y="210">Bottom</text>
                  </g>
                </svg>
                """;
            using var image = new ImageMagick.MagickImage(System.Text.Encoding.UTF8.GetBytes(guide));
            image.Write(outputPath, ImageMagick.MagickFormat.Png);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to save cube UV map guide: {ex.Message}");
        }
    }

    /// <summary>
    /// Recursively collects all <see cref="Mesh"/> visuals from <paramref name="source"/>
    /// and its children and adds them to <paramref name="target"/>'s Visuals list.
    /// </summary>
    private static void FlattenVisualsInto(
        SceneObject source,
        SceneObject target)
    {
        foreach (var mesh in source.Visuals)
            target.AddMesh(mesh);

        foreach (var child in source.Children)
            FlattenVisualsInto(child, target);
    }

    /// <summary>Creates and registers a <see cref="LightSceneObject"/> in the viewport.</summary>
    public LightSceneObject? SpawnLightObject(string objectName, string lightKind = "Point Light")
    {
        if (Viewport == null) return null;

        var type = lightKind switch
        {
            "Spot Light" => LightType.Spot,
            "Fill Light" => LightType.Fill,
            "Area Light" => LightType.Area,
            _ => LightType.Point,
        };

        var obj = new LightSceneObject
        {
            Name          = objectName,
            ObjectType    = lightKind,
            SpawnCategory = "Light",
            Type          = type,
            LightEnergy   = type == LightType.Fill ? 0.25f : 1f,
            Position      = vec3.Zero,
            PivotOffset   = vec3.Zero,
        };
        obj.AssignObjectId();

        // Add a fully-transparent cube so the pick pass can detect clicks on the
        // light (the billboard geometry lives outside the normal Visuals pipeline).
        // Alpha = 0 → invisible in normal/transparent render passes;
        // the flat-colour pick shader ignores alpha so it still works for selection.
        if (Gl != null)
        {
            var pickMesh = new CubeMesh(Gl)
            {
                Alpha    = 0f,       // invisible in normal rendering
                Albedo   = vec3.Zero,
                PickOnly = true
            };
            obj.AddMesh(pickMesh);
        }

        Viewport.SceneObjects.Add(obj);
        return obj;
    }

    /// <summary>Creates and registers a primitive <see cref="SceneObject"/> in the viewport.</summary>
    public SceneObject? SpawnPrimitiveObject(string primitiveType, string objectName, uint textureId = 0,
                                             string texturePath = "", PlaneOrientation planeOrientation = PlaneOrientation.XY,
                                             bool cubeMapped = false, bool sphereSmooth = true,
                                             int sphereSegments = 32, int sphereRings = 30,
                                             int radialSegments = 32, bool radialSmooth = true, bool radialClosed = true,
                                             bool radialMapped = false, int icosphereSubdivision = 0,
                                             float icosphereMorph = 0f, float torusMajorRadius = 1f,
                                             float torusMinorRadius = 0.4f)
    {
        if (Viewport == null) return null;

        if (primitiveType == "Path") return SpawnPathObject(objectName);

        var obj = new SceneObject
        {
            Name          = objectName,
            ObjectType    = primitiveType,
            SpawnCategory = "Primitives",
            Position      = vec3.Zero,
            PivotOffset   = new vec3(0f, 0.5f, 0f),
            AlbedoTexturePath = texturePath,
            PrimitiveCubeMapped = cubeMapped,
            PrimitiveSphereSmooth = sphereSmooth,
            PrimitiveSphereSegments = Math.Clamp(sphereSegments, 3, 256),
            PrimitiveSphereRings = Math.Clamp(sphereRings, 2, 254),
            PrimitiveIcosphereSubdivision = Math.Clamp(icosphereSubdivision, 0, 5),
            PrimitiveIcosphereMorph = Math.Clamp(icosphereMorph, -2f, 5f),
            PrimitiveTorusMajorRadius = Math.Clamp(torusMajorRadius, 0f, 5f),
            PrimitiveTorusMinorRadius = Math.Clamp(torusMinorRadius, 0f, 5f),
            PrimitiveRadialSegments = Math.Clamp(radialSegments, 3, 256),
            PrimitiveRadialSmooth = radialSmooth,
            PrimitiveRadialClosed = radialClosed,
            PrimitiveRadialMapped = radialMapped
        };
        obj.AssignObjectId();

        // Create mesh geometry for supported primitive types.
        // Use the scene texture cache, never the menu's disposable preview handle.
        if (Gl != null && textureId == 0 && !string.IsNullOrEmpty(texturePath))
            textureId = obj.LoadTexture(texturePath);

        if (primitiveType == "Plane")
        {
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.DoubleSided = true;
        }
        if (primitiveType == "Plane" && Gl != null)
        {
            // 1-unit × 1-unit plane using the selected orientation.
            var mesh = new PlaneMesh(Gl, 1f, 1f, planeOrientation);
            
            // Apply texture if provided
            if (textureId != 0)
            {
                mesh.TextureId = textureId;
                
                // Configure material for transparency
                if (mesh.GetSurfaceCount() > 0)
                {
                    var material = mesh.SurfaceGetMaterial(0);
                    if (material is StandardMaterial stdMat)
                    {
                        stdMat.AlbedoColor = new vec4(1f, 1f, 1f, 1f); // White for full color pass-through
                        stdMat.DoubleSided = true;
                    }
                }
            }
            
            obj.AddMesh(mesh);
        }

        if (primitiveType == "Cube" && Gl != null)
        {
            var mesh = new CubeMesh(Gl, cubeMapped);

            if (textureId != 0)
            {
                mesh.TextureId = textureId;
                if (mesh.GetSurfaceCount() > 0)
                {
                    var material = mesh.SurfaceGetMaterial(0);
                    if (material is StandardMaterial stdMat)
                        stdMat.AlbedoColor = new vec4(1f, 1f, 1f, 1f);
                }
            }

            obj.AddMesh(mesh);
        }

        if (primitiveType == "Sphere" && Gl != null)
        {
            var mesh = new SphereMesh(Gl, 0.5f, obj.PrimitiveSphereSegments,
                obj.PrimitiveSphereRings, obj.PrimitiveSphereSmooth);

            if (textureId != 0)
            {
                mesh.TextureId = textureId;
                if (mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is StandardMaterial stdMat)
                    stdMat.AlbedoColor = new vec4(1f, 1f, 1f, 1f);
            }

            obj.AddMesh(mesh);
        }

        if (primitiveType == "Icosphere" && Gl != null)
        {
            var mesh = new IcosphereMesh(Gl, 0.5f, obj.PrimitiveIcosphereSubdivision,
                obj.PrimitiveSphereSmooth, obj.PrimitiveIcosphereMorph);
            ApplyTexture(mesh);
            obj.AddMesh(mesh);
        }

        if (primitiveType == "Torus" && Gl != null)
        {
            var mesh = new TorusMesh(Gl, 0.5f, obj.PrimitiveRadialSegments,
                obj.PrimitiveRadialSmooth, obj.PrimitiveTorusMajorRadius,
                obj.PrimitiveTorusMinorRadius);
            ApplyTexture(mesh);
            obj.AddMesh(mesh);
        }

        if ((primitiveType is "Cylinder" or "Cone") && Gl != null)
        {
            Mesh mesh = primitiveType == "Cylinder"
                ? new CylinderMesh(Gl, obj.PrimitiveRadialSegments, obj.PrimitiveRadialSmooth, obj.PrimitiveRadialClosed, obj.PrimitiveRadialMapped)
                : new ConeMesh(Gl, obj.PrimitiveRadialSegments, obj.PrimitiveRadialSmooth, obj.PrimitiveRadialClosed, obj.PrimitiveRadialMapped);
            if (textureId != 0)
            {
                mesh.TextureId = textureId;
                if (mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is StandardMaterial material)
                    material.AlbedoColor = new vec4(1f, 1f, 1f, 1f);
            }
            obj.AddMesh(mesh);
        }

        if (primitiveType == "Text Mesh" && Gl != null)
            TextMeshFactory.Rebuild(obj, Gl);

        if (primitiveType == "Plane")
            obj.ApplyMaterialSettingsToMeshes();

        Viewport.SceneObjects.Add(obj);
        return obj;

        void ApplyTexture(Mesh mesh)
        {
            if (textureId == 0) return;
            mesh.TextureId = textureId;
            if (mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is StandardMaterial material)
                material.AlbedoColor = new vec4(1f, 1f, 1f, 1f);
        }
    }

    /// <summary>
    /// Creates and registers a block <see cref="SceneObject"/> whose geometry is
    /// built from the Minecraft model JSON for the chosen variant.
    /// For two-block-tall blocks (doors), the top half's meshes are added to the
    /// same object with their vertices offset +1 in Y so the door is a single unit.
    /// </summary>
    /// <param name="tileX">Tile count along +X (≥1, ≤ <see cref="SceneObject.MaxTilesPerAxis"/>).</param>
    /// <param name="tileY">Tile count along +Y (≥1, ≤ <see cref="SceneObject.MaxTilesPerAxis"/>).</param>
    /// <param name="tileZ">Tile count along +Z (≥1, ≤ <see cref="SceneObject.MaxTilesPerAxis"/>).</param>
    public SceneObject? SpawnBlockObject(string blockName, BlockVariantEntry variant, string resourcePackId = "",
                                         int tileX = 1, int tileY = 1, int tileZ = 1)
        => CreateBlockObject(blockName, variant, resourcePackId, tileX, tileY, tileZ, addToScene: true);

    internal SceneObject? CreateBlockObject(string blockName, BlockVariantEntry variant, string resourcePackId,
        int tileX = 1, int tileY = 1, int tileZ = 1, bool addToScene = false)
    {
        if (Viewport == null || Gl == null) return null;

        blockName = BlockRegistry.NormalizeBlockName(blockName);
        string normalizedResourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(resourcePackId);

        int nextNum     = GetNextAvailableObjectNumber(blockName);
        string fullName = nextNum > 1 ? $"{blockName}{nextNum}" : blockName;

        var obj = new SceneObject
        {
            Name          = fullName,
            ObjectType    = blockName,
            SpawnCategory = "Blocks",
            BlockVariant  = variant.VariantKey,
            TextureType   = "block",
            ResourcePackId = normalizedResourcePackId,
            Position      = vec3.Zero,
            PivotOffset   = new vec3(-0.5f, 0f, -0.5f),
            TileX         = tileX,
            TileY         = tileY,
            TileZ         = tileZ
        };
        obj.AssignObjectId();

        int effTileX = obj.GetEffectiveTileX();
        int effTileY = obj.GetEffectiveTileY();
        int effTileZ = obj.GetEffectiveTileZ();

        // Bottom/foot part (or full single-block)
        AddBlockMeshes(obj, variant, normalizedResourcePackId,
                       0f, 0f, 0f,
                       effTileX, effTileY, effTileZ);

        // Second part — bake offset directly into the mesh vertices
        if (variant.TopHalf != null)
            AddBlockMeshes(obj, variant.TopHalf,
                           normalizedResourcePackId,
                           variant.PartOffsetX, variant.PartOffsetY, variant.PartOffsetZ,
                           effTileX, effTileY, effTileZ);

        obj.ApplyMaterialSettingsToMeshes();

        if (addToScene) Viewport.SceneObjects.Add(obj);
        return obj;
    }

    /// <summary>
    /// Regenerates the meshes on an already-spawned block to reflect the current
    /// tile, variant, or resource-pack state.  Preserves object identity, name,
    /// transform, and other properties.
    /// </summary>
    public bool RebuildBlockMeshes(SceneObject target)
    {
        if (target == null || Viewport == null)
            return false;

        if (!string.Equals(target.SpawnCategory, "Blocks", StringComparison.Ordinal))
            return false;

        if (target.HasBannerPattern)
        {
            BannerPatternSystem.ApplyToScene(target, target.BannerBaseColor, target.BannerPatternLayers);
            return true;
        }

        string normalizedResourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(target.ResourcePackId);

        var variants = BlockRegistry.GetVariants(target.ObjectType, normalizedResourcePackId);
        var variant = variants.FirstOrDefault(v => string.Equals(v.VariantKey, target.BlockVariant, StringComparison.Ordinal))
                      ?? variants.FirstOrDefault();
        if (variant == null)
            return false;

        var temp = SpawnBlockObject(target.ObjectType, variant, normalizedResourcePackId,
                                    target.GetEffectiveTileX(),
                                    target.GetEffectiveTileY(),
                                    target.GetEffectiveTileZ());
        return temp != null && ReplaceObjectMeshesFromTempSpawn(target, temp, normalizedResourcePackId);
    }

    public bool ApplyResourcePackToSpawnedObject(SceneObject target, string resourcePackId)
    {
        if (target == null || Viewport == null)
            return false;

        string normalizedResourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(resourcePackId);

        if (string.Equals(target.SpawnCategory, "Blocks", StringComparison.Ordinal))
        {
            if (target.HasBannerPattern)
            {
                target.ResourcePackId = normalizedResourcePackId;
                BannerPatternSystem.ApplyToScene(target, target.BannerBaseColor, target.BannerPatternLayers);
                return true;
            }
            var variants = BlockRegistry.GetVariants(target.ObjectType, normalizedResourcePackId);
            var variant = variants.FirstOrDefault(v => string.Equals(v.VariantKey, target.BlockVariant, StringComparison.Ordinal))
                          ?? variants.FirstOrDefault();
            if (variant == null)
                return false;

            var temp = SpawnBlockObject(target.ObjectType, variant, normalizedResourcePackId,
                target.GetEffectiveTileX(), target.GetEffectiveTileY(), target.GetEffectiveTileZ());
            return temp != null && ReplaceObjectMeshesFromTempSpawn(target, temp, normalizedResourcePackId);
        }

        if (string.Equals(target.SpawnCategory, "Scenery", StringComparison.Ordinal))
        {
            if (target.BuildCells is { } cells)
            {
                RebuildBuildStructure(target, target.SourceAssetPath, normalizedResourcePackId, cells);
                return true;
            }
            if (string.IsNullOrWhiteSpace(target.SourceAssetPath) || !File.Exists(target.SourceAssetPath))
                return false;

            var temp = target.SceneryCutout is { } cutout
                ? SpawnSchematicCutout(target.SourceAssetPath, normalizedResourcePackId, cutout)
                : SpawnSchematicFromPath(target.SourceAssetPath, normalizedResourcePackId,
                    target.GetEffectiveTileX(), target.GetEffectiveTileY(), target.GetEffectiveTileZ(), target.SceneryRandomize);
            return temp != null && ReplaceObjectMeshesFromTempSpawn(target, temp, normalizedResourcePackId);
        }

        return false;
    }

    public bool ApplyItemTextureToSpawnedObject(SceneObject target, ItemAtlasSource atlasSource, string tileKey)
    {
        if (target == null || Viewport == null || string.IsNullOrWhiteSpace(tileKey))
            return false;

        bool is3D = target.Visuals.OfType<ExtrudedItemMesh>().FirstOrDefault()?.Is3D ?? true;
        var temp = SpawnItemObject(tileKey, atlasSource, is3D);
        if (temp == null)
            return false;

        bool ok = ReplaceObjectMeshesFromTempSpawn(target, temp, target.ResourcePackId ?? "");
        if (!ok)
            return false;

        target.ObjectType = temp.ObjectType;
        target.TextureType = atlasSource == ItemAtlasSource.BlockAtlas ? "block" : "item";
        target.ItemTileKey = tileKey;
        return true;
    }

    public bool ApplyTemporaryItemSheetSlotToSpawnedObject(SceneObject target, int columnIndex, int rowIndex)
    {
        if (target == null || Viewport == null)
            return false;
        if (string.IsNullOrWhiteSpace(target.TemporaryItemSheetPath) ||
            target.TemporaryItemSheetColumns <= 0 || target.TemporaryItemSheetRows <= 0)
            return false;

        string sheetPath = ProjectManager?.ResolveProjectPath(target.TemporaryItemSheetPath) ?? target.TemporaryItemSheetPath;
        string sheetKey = !string.IsNullOrWhiteSpace(target.TemporaryItemSheetCacheKey)
            ? target.TemporaryItemSheetCacheKey
            : ItemsAtlas.BuildTemporaryItemSheetKey(sheetPath, target.TemporaryItemSheetColumns, target.TemporaryItemSheetRows);

        if (!ItemsAtlas.TryRegisterTemporaryItemSheet(sheetKey, sheetPath, target.TemporaryItemSheetColumns, target.TemporaryItemSheetRows))
            return false;

        int clampedColumn = Math.Clamp(columnIndex, 0, target.TemporaryItemSheetColumns - 1);
        int clampedRow = Math.Clamp(rowIndex, 0, target.TemporaryItemSheetRows - 1);
        string tileKey = BuildTemporaryItemSheetTileKey(target, clampedColumn, clampedRow);

        if (!ItemsAtlas.Textures.ContainsKey(tileKey) &&
            !ItemsAtlas.TryRegisterTemporaryItemTile(sheetKey, tileKey, clampedColumn, clampedRow))
            return false;

        bool is3D = target.Visuals.OfType<ExtrudedItemMesh>().FirstOrDefault()?.Is3D ?? true;
        var temp = SpawnItemObject(tileKey, ItemAtlasSource.ItemAtlas, is3D);
        if (temp == null)
            return false;

        if (!ReplaceObjectMeshesFromTempSpawn(target, temp, ""))
            return false;

        target.ItemTileKey = tileKey;
        target.TextureType = "local";
        target.ResourcePackId = "";
        target.TemporaryItemSheetCacheKey = sheetKey;
        target.TemporaryItemSheetColumnIndex = clampedColumn;
        target.TemporaryItemSheetRowIndex = clampedRow;
        return true;
    }

    public string? EnsureTemporaryItemSheetTile(SceneObject target, int columnIndex, int rowIndex)
    {
        if (target == null)
            return null;
        if (string.IsNullOrWhiteSpace(target.TemporaryItemSheetPath) ||
            target.TemporaryItemSheetColumns <= 0 || target.TemporaryItemSheetRows <= 0)
            return null;

        string sheetPath = ProjectManager?.ResolveProjectPath(target.TemporaryItemSheetPath) ?? target.TemporaryItemSheetPath;
        string sheetKey = !string.IsNullOrWhiteSpace(target.TemporaryItemSheetCacheKey)
            ? target.TemporaryItemSheetCacheKey
            : ItemsAtlas.BuildTemporaryItemSheetKey(sheetPath, target.TemporaryItemSheetColumns, target.TemporaryItemSheetRows);

        if (!ItemsAtlas.TryRegisterTemporaryItemSheet(sheetKey, sheetPath, target.TemporaryItemSheetColumns, target.TemporaryItemSheetRows))
            return null;

        int clampedColumn = Math.Clamp(columnIndex, 0, target.TemporaryItemSheetColumns - 1);
        int clampedRow = Math.Clamp(rowIndex, 0, target.TemporaryItemSheetRows - 1);
        string tileKey = BuildTemporaryItemSheetTileKey(target, clampedColumn, clampedRow);

        if (!ItemsAtlas.Textures.ContainsKey(tileKey) &&
            !ItemsAtlas.TryRegisterTemporaryItemTile(sheetKey, tileKey, clampedColumn, clampedRow))
            return null;

        target.TemporaryItemSheetCacheKey = sheetKey;
        return tileKey;
    }

    private static string BuildTemporaryItemSheetTileKey(SceneObject target, int columnIndex, int rowIndex)
    {
        string keyBase = Path.GetFileNameWithoutExtension(target.TemporaryItemSheetPath);
        if (string.IsNullOrWhiteSpace(keyBase))
            keyBase = !string.IsNullOrWhiteSpace(target.Name) ? target.Name : "miobject_item";

        return $"miobject:{SanitizeCustomItemKey(keyBase)}_{target.ObjectId}_{columnIndex}_{rowIndex}";
    }

    private bool ReplaceObjectMeshesFromTempSpawn(SceneObject target, SceneObject temp, string normalizedResourcePackId)
    {
        if (temp.Visuals.Count == 0 && temp.SceneryCutout == null && temp.BuildCells == null)
        {
            Viewport?.SceneObjects.Remove(temp);
            return false;
        }

        foreach (Mesh mesh in target.Visuals.ToList())
        {
            target.RemoveMesh(mesh);
            mesh.Dispose();
        }

        foreach (Mesh mesh in temp.Visuals.ToList())
        {
            temp.RemoveMesh(mesh);
            target.AddMesh(mesh);
        }

        Viewport?.SceneObjects.Remove(temp);
        target.ResourcePackId = normalizedResourcePackId;
        target.ApplyMaterialSettingsToMeshes();
        return true;
    }

    /// <summary>
    /// Builds meshes for <paramref name="variant"/> and adds them to <paramref name="obj"/>,
    /// shifting every vertex by the given block-unit offsets and replicating the
    /// geometry according to the tile counts.
    /// </summary>
    private void AddBlockMeshes(SceneObject obj, BlockVariantEntry variant,
                                string resourcePackId = "",
                                float offsetX = 0f, float offsetY = 0f, float offsetZ = 0f,
                                int tileX = 1, int tileY = 1, int tileZ = 1)
    {
        ResolvedBlockModel? resolved = null;
        if (!string.IsNullOrEmpty(variant.ModelPath))
            resolved = BlockRegistry.ResolveModel(variant.ModelPath, resourcePackId, obj.ObjectType);

        List<Mesh> meshes;
        if (MobHeadBlockMesh.GetModelName(obj.ObjectType) != null)
            meshes = MobHeadBlockMesh.Build(Gl!, obj.ObjectType, variant, resourcePackId, tileX, tileY, tileZ);
        else if (!string.IsNullOrEmpty(variant.CemPath))
        {
            meshes = CemLoader.Load(Gl!, variant.CemPath, BlockRegistry.VersionRoot, resourcePackId);
            PreserveAtlasTextureKeys(meshes);
        }
        else if (resolved != null)
            meshes = MinecraftModelMesh.Build(Gl!, resolved, variant.RotationX, variant.RotationY, resourcePackId,
                                              obj.ObjectType,
                                              tileX, tileY, tileZ);
        else
            meshes = new List<Mesh> { MinecraftModelMesh.BuildTexturedFallbackCube(Gl!, null,
                blockNameHint: obj.ObjectType, resourcePackId: resourcePackId,
                tileX: tileX, tileY: tileY, tileZ: tileZ) };

        if (offsetX != 0f || offsetY != 0f || offsetZ != 0f)
        {
            var shift = new vec3(offsetX, offsetY, offsetZ);
            foreach (var mesh in meshes)
            {
                for (int i = 0; i < mesh.Vertices.Count; i++)
                    mesh.Vertices[i] += shift;
                mesh.Upload();
            }
        }

        byte autoEmissionLevel = ComputeAutoEmissionLevel(obj.ObjectType, variant, resourcePackId);
        foreach (var mesh in meshes)
            mesh.AutoEmissionLevel = autoEmissionLevel;

        foreach (var mesh in meshes)
            obj.AddMesh(mesh);
    }

    // ── Utility helpers ───────────────────────────────────────────────────────

    private List<string> GetFilteredObjects()
    {
        // Model columns filter visually but keep unfiltered catalog indices for selection.
        if (IsModelCatalogCategory)
            return SelectedModelCatalog.Select(entry => entry.Name).ToList();
        if (_selectedCategory == "Particle Spawners")
            return GetParticleSpawnerOptions();
        if (!_categories.TryGetValue(_selectedCategory, out var all))
            return new List<string>();

        return string.IsNullOrEmpty(_searchQuery)
            ? all
            : all.Where(o => o.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) ||
                ((_selectedCategory is "Camera" or "Light" or "Primitives" or "Scenery" or "Particle Spawners" or "Effects" ||
                  (_selectedCategory == "Custom Models" && o == "Load...")) &&
                 Localization.DisplayText(o).Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    /// <summary>
    /// Returns the lowest positive integer N such that neither
    /// "<paramref name="objectType"/>" (treated as N=1) nor
    /// "<paramref name="objectType"/>N" (N≥2) is already used in the scene.
    /// </summary>
    private int GetNextAvailableObjectNumber(string objectType)
    {
        var usedNumbers = new HashSet<int>();

        if (Viewport != null)
            foreach (var root in Viewport.SceneObjects)
                ScanNode(root);

        int next = 1;
        while (usedNumbers.Contains(next)) next++;
        return next;

        void ScanNode(SceneObject node)
        {
            var name = node.GetDisplayName();
            if (name == objectType)
            {
                usedNumbers.Add(1);
            }
            else if (name.StartsWith(objectType) && name.Length > objectType.Length)
            {
                var suffix = name[objectType.Length..];
                if (int.TryParse(suffix, out int num))
                    usedNumbers.Add(num);
            }

            foreach (var child in node.Children)
                ScanNode(child);
        }
    }

    private void UpdateCustomModelsCategory()
    {
        var list = new List<string> { "Load..." };
        list.AddRange(_customModelPaths.Select(kvp => kvp.Key));
        _categories["Custom Models"] = list;
    }

    private void AddToCustomModelHistory(string modelPath, string displayName)
    {
        if (_customModelHistory.Contains(modelPath))
        {
            _customModelHistory.Remove(modelPath);
            var oldKey = _customModelPaths.FirstOrDefault(x => x.Value == modelPath).Key;
            if (!string.IsNullOrEmpty(oldKey))
                _customModelPaths.Remove(oldKey);
        }

        _customModelHistory.Insert(0, modelPath);
        _customModelPaths[displayName] = modelPath;
        UpdateCustomModelsCategory();

        if (_selectedCategory == "Custom Models")
            _selectedObjectIndex = -1;
    }
}
