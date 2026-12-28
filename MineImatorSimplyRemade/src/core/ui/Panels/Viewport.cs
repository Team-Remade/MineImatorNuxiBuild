using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Reflection;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material.materials;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemade.core.window.windows;
using MineImatorSimplyRemade.gizmo;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Silk.NET.OpenGL;
using StbImageSharp;
using Buffer = System.Buffer;
using Shader = MineImatorSimplyRemade.core.mdl.Shader;
using static MineImatorSimplyRemade.core.graphics.MeshSkinning;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport : UiPanel
{
    private enum SceneRenderMode
    {
        Unrendered,
        Rendered
    }

    private enum ViewportRenderMode
    {
        Wireframe,
        FlatUnshaded,
        Shaded,
        Rendered
    }

    private enum RenderedPassMode
    {
        Combined,
        AmbientOcclusion,
        Shadow,
        SolidColors
    }

    private sealed class RenderBoneDictionary(SceneObject root)
    {
        private Dictionary<string, BoneSceneObject>? _value;

        public Dictionary<string, BoneSceneObject> Value => _value ??= BuildBoneDictionary(root);
    }

    // ── Scene ──────────────────────────────────────────────────────────────────

    public List<SceneObject> SceneObjects { get; } = new();
    private ModifierEvaluation? _modifierEvaluation;

    private void ResetModifierEvaluation() =>
        (MainViewport ?? this)._modifierEvaluation = new ModifierEvaluation((MainViewport ?? this).SceneObjects);

    private IEnumerable<mat4> GetModifiedWorldMatrices(SceneObject obj, mat4 source, vec3? cameraPos = null,
        bool sourcePrepared = false)
    {
        var owner = MainViewport ?? this;
        owner._modifierEvaluation ??= new ModifierEvaluation(owner.SceneObjects);
        if (string.Equals(obj.SpawnCategory, "Items", StringComparison.OrdinalIgnoreCase))
            cameraPos ??= Mesh.GlobalCameraPosition;
        foreach (var delta in owner._modifierEvaluation.GetDeltas(obj))
            yield return sourcePrepared && delta == mat4.Identity ? source : cameraPos.HasValue
                ? GetRenderableWorldMatrixForInstance(obj, cameraPos.Value, delta)
                : delta * source;
    }

    private Action<vec3>? _placeObject;
    private Action<vec3, vec3>? _placeObjectOnSurface;
    private SceneObject? _placementExcludedRoot;
    private bool _consumePlacementClick;
    private int _placementReleaseFrame = -1;

    public void CancelObjectPlacement()
    {
        var owner = MainViewport ?? this;
        owner._placeObject = null;
        owner._placeObjectOnSurface = null;
        owner._placementExcludedRoot = null;
    }

    public void RequestObjectPlacement(Action<vec3> placeObject, SceneObject? excludedRoot = null)
    {
        var owner = MainViewport ?? this;
        owner.CancelDepthOfFieldFocus();
        owner._placeObject = placeObject;
        owner._placeObjectOnSurface = null;
        owner._placementExcludedRoot = excludedRoot;
    }

    public void RequestObjectPlacementWithSurface(Action<vec3, vec3> placeObject, SceneObject? excludedRoot = null)
    {
        var owner = MainViewport ?? this;
        owner.CancelDepthOfFieldFocus();
        owner._placeObject = null;
        owner._placeObjectOnSurface = placeObject;
        owner._placementExcludedRoot = excludedRoot;
    }

    private bool _showHiddenObjects;
    private bool _profilingCameraFeeds;
    private readonly List<ParticleSpawnerSceneObject> _particleSpawnersToUpdate = new();

    private bool IsObjectVisible(SceneObject obj) =>
        obj.GetEffectiveVisibility() && (_showHiddenObjects || !obj.IsHiddenForRendering());

    /// <summary>Capture-start metadata only; does not include camera or asset names.</summary>
    public string GetProfilingDescription()
    {
        uint width = IsPreviewViewport ? (_displayPreviewWidth != 0 ? _displayPreviewWidth : _previewWidth) : _viewportWidth;
        uint height = IsPreviewViewport ? (_displayPreviewHeight != 0 ? _displayPreviewHeight : _previewHeight) : _viewportHeight;
        int cameraIndex = IsPreviewViewport ? _selectedCameraIndex : _activeCameraIndex;
        return $"{(IsPreviewViewport ? "Preview" : "Main")}: framebuffer={width}x{height}; " +
               $"mode={_viewportRenderMode}; pass={_renderedPassMode}; overlays={OverlaysEnabled}; " +
               $"showHidden={_showHiddenObjects}; cameraIndex={cameraIndex}";
    }

    // ── Panel references ───────────────────────────────────────────────────────

    /// <summary>
    /// Reference to the properties panel, used to read the background color
    /// for the viewport clear color.
    /// </summary>
    public PropertiesPanel? PropertiesPanel { get; set; }

    /// <summary>
    /// Reference to the preferences panel, used to apply theme colors to buttons.
    /// </summary>
    public PreferencesPanel? PreferencesPanel { get; set; }


    // ── Ground plane ───────────────────────────────────────────────────────────

    /// <summary>
    /// The XZ-plane ground mesh that displays the tiled terrain texture.
    /// Initialised in <see cref="InitGroundPlane"/> after atlases are loaded.
    /// Exposed so the <see cref="CameraViewport"/> can render the same ground plane.
    /// </summary>
    public PlaneMesh? GroundPlane => _groundPlane;
    private PlaneMesh? _groundPlane;
    private CubeMesh? _particleEmissionWireCube;
    private LightRangeRingMesh? _particleEmissionWireRing;
    private mat4 _groundPlaneModel = mat4.Identity;
    public mat4 GroundPlaneModel => _groundPlaneModel;
    public bool GroundPlaneVisible { get; private set; } = true;
    public string GroundTileAtlas { get; private set; } = "block";
    public string GroundTileKey { get; private set; } = "grass_block_top";

    // ── Background image plane ───────────────────────────────────────────────

    private Shader? _backgroundShader;
    private uint _backgroundVao;
    private uint _backgroundVbo;
    private uint _backgroundTexture;
    // Bumped whenever _backgroundTexture is replaced, so the Veldrid copy knows to re-import it.
    private int _backgroundTextureRevision;
    private int _backgroundImageWidth;
    private int _backgroundImageHeight;
    private int _backgroundRenderMode;
    private float _backgroundUserScale = 1f;
    private float _backgroundRotationRadians;
    private Vector2 _backgroundUserOffset = Vector2.Zero;
    private string _backgroundImagePath = "No image selected";

    // ── Minecraft-style procedural sky ─────────────────────────────────────
    private Shader? _skyShader;
    private uint _sunTexture, _moonTexture, _cloudTexture;
    private uint _environmentTexture;
    // Bumped whenever a sun, moon, cloud or environment texture is replaced, so the Veldrid copies re-import.
    private int _skyTextureRevision;
    private string _loadedEnvironmentPath = "";
    private string? _attemptedEnvironmentPath;
    public string SkyTextureError { get; private set; } = "";
    private readonly uint[] _moonPhaseTextures = new uint[8];
    private readonly string[] _loadedMoonPhasePaths = new string[8];
    private bool _moonTextureIsAtlas = true;
    private bool _useMoonPhaseTextures;
    private string _loadedSunPath = "", _loadedMoonPath = "", _loadedCloudPath = "";

    private const string LegacySunTexturePath = "minecraft:environment/sun.png";
    private const string ModernSunTexturePath = "minecraft:environment/celestial/sun.png";
    private const string LegacyMoonTexturePath = "minecraft:environment/moon_phases.png";
    private static readonly string[] ModernMoonPhaseFileNames =
    [
        // Preserve vanilla legacy moon phase order (indices 0..7).
        "full_moon.png",
        "waning_gibbous.png",
        "third_quarter.png",
        "waning_crescent.png",
        "new_moon.png",
        "waxing_crescent.png",
        "first_quarter.png",
        "waxing_gibbous.png"
    ];

    // ── Camera ─────────────────────────────────────────────────────────────────

    public Camera Camera { get; } = new Camera();

    // ── Gizmo ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// The 3D transform gizmo for moving/rotating/scaling selected objects.
    /// Created in <see cref="InitFramebuffer"/> once the GL context is ready.
    /// </summary>
    public Gizmo3D? Gizmo { get; private set; }

    // ── Input handling ─────────────────────────────────────────────────────────

    /// <summary>
    /// Centralized input handler for camera controls.
    /// Abstracts away ImGui dependencies to work with both main and undocked windows.
    /// </summary>
    private Input _input = new Input();
    private Input _previewInput = new Input();
    private bool _transformToolbarOwnsMouse;

    // ── Orbit drag state ───────────────────────────────────────────────────────

    private bool  _dragging;
    private bool  _panning;
    private bool  _gizmoDragging;
    /// <summary>
    /// Screen position where the left mouse button was pressed this drag sequence.
    /// Used to distinguish a click (no/minimal movement) from an orbit drag.
    /// </summary>

    /// <summary>
    /// Movement threshold in pixels beyond which a left-button hold is treated as
    /// an orbit drag rather than a click.
    /// </summary>
    private const float OrbitDragThreshold = 4f;

    // ── Free-fly state ─────────────────────────────────────────────────────────

    /// <summary>
    /// True while the right mouse button is held and free-fly mode is active.
    /// Mouse look and WASD/QE movement are processed when this is true.
    /// </summary>
    private bool _freeFly;

    /// <summary>Current movement speed multiplier for free-fly, adjusted by scroll wheel.</summary>
    private float _freeFlySpeed = 5f;

    /// <summary>Mouse sensitivity for free-fly look (radians per pixel).</summary>
    private const float FreeFlyLookSensitivity = 0.003f;

    // ── Click position for deferred pick ──────────────────────────────────────

    /// <summary>
    /// Screen-space mouse position captured on left-button release for the scene renderer.
    /// NaN means no pick is pending.
    /// </summary>
    private float _pendingPickX = float.NaN;
    private float _pendingPickY = float.NaN;

    /// <summary>Whether Ctrl was held at the time of the pending pick click.</summary>
    private bool _pendingPickCtrl;

    // ── Shared scene UBO ──────────────────────────────────────────────────────

    private SceneUniformBuffer? _sceneUBO;

    // ── Framebuffer ────────────────────────────────────────────────────────────

    private uint _fbo;
    private uint _colorTex;
    private VeldridSceneRenderer? _nativeThumbnailSource;
    internal void InvalidateNativeThumbnail() => _nativeThumbnailSource = null;
    internal bool UsesOpenGlScene { get; private set; }
    private uint _depthTex;
    private uint _giAlbedoTex;
    private uint _giRadianceTex;
    private Shader? _ambientOcclusionShader;
    private Shader? _indirectLightingShader;
    private Shader? _indirectDenoiseShader;
    private Shader? _glowShader;
    private Shader? _alphaResolveShader;
    private Shader? _bloomShader;
    private Shader? _filmGrainShader;
    private Shader? _antiAliasingShader;
    private Shader? _colorManagementShader;
    private Shader? _colorCorrectionShader;
    private Shader? _vignetteShader;
    private Shader? _chromaticAberrationShader;
    private Shader? _distortShader;
    private Shader? _pixelateShader;
    private Shader? _heatDistortShader;
    private Shader? _vhsShader;
    private bool _colorManagementHdr;
    private bool _previewColorManagementHdr;
    private Shader? _depthOfFieldShader;
    private Shader? _motionBlurShader;
    private CameraSceneObject? _focusCamera;
    private CameraEffect? _focusEffect;
    private DepthOfFieldFocusTarget _focusTarget;
    private (Viewport Source, Vector2 Offset, Vector2 Size)? _focusPoint;
    public string DepthOfFieldFocusMessage { get; private set; } = "";
    private struct IndirectTargets
    {
        public uint Fbo, Texture, PingFbo, PingTexture;
        public uint Width, Height;
    }

    private IndirectTargets _indirectTargets;
    private uint _glowFbo;
    private uint _glowTex;
    private uint _glowPingFbo;
    private uint _glowPingTex;
    private uint _shadowFbo;
    private uint _shadowTex;
    private uint _shadowMapSize = 2048;
    private uint _allocatedShadowMapSize;
    private Shader? _shadowShader;
    private ShadowCasterSet? _shadowCasterSet;
    private uint _pointShadowFbo;
    private Shader? _pointShadowShader;
    // Must match MAX_POINT_SHADOWS in simple.frag.
    private const int MaxPointShadowLights = 8;
    private readonly uint[] _pointShadowCubeTextures = new uint[MaxPointShadowLights];
    private readonly int[] _pointShadowTextureSizes = new int[MaxPointShadowLights];
    private int _directionalShadowCacheSignature;
    private bool _hasDirectionalShadowCache;
    private mat4 _directionalShadowLightSpaceMatrix;
    private int _pointShadowCacheSignature;
    private bool _hasPointShadowCache;

    private static readonly vec3[] PointShadowFaceDirections =
    [
        new vec3(1f, 0f, 0f),
        new vec3(-1f, 0f, 0f),
        new vec3(0f, 1f, 0f),
        new vec3(0f, -1f, 0f),
        new vec3(0f, 0f, 1f),
        new vec3(0f, 0f, -1f)
    ];

    private static readonly vec3[] PointShadowFaceUps =
    [
        new vec3(0f, -1f, 0f),
        new vec3(0f, -1f, 0f),
        new vec3(0f, 0f, 1f),
        new vec3(0f, 0f, -1f),
        new vec3(0f, -1f, 0f),
        new vec3(0f, -1f, 0f)
    ];

    private uint _viewportWidth, _viewportHeight;

    // ── Pick framebuffer ───────────────────────────────────────────────────────

    /// <summary>Off-screen FBO used for the colour-ID pick pass.</summary>
    private uint _pickFbo;

    /// <summary>RGBA colour texture for the pick pass (same size as the main FBO).</summary>
    private uint _pickColorTex;

    /// <summary>Depth renderbuffer shared with the pick FBO.</summary>
    private uint _pickRbo;
    private uint _pickWidth, _pickHeight;

    /// <summary>Flat-colour shader used in the pick pass (outputs uPickColor).</summary>
    private Shader? _pickShader;

    // ── Sobel selection highlight ──────────────────────────────────────────────

    /// <summary>
    /// Off-screen R8 framebuffer used to stamp a flat white mask of the selected
    /// objects.  The Sobel edge shader then reads this to find silhouette edges.
    /// </summary>
    private uint _silhouetteFbo;
    private uint _silhouetteTex;

    /// <summary>Shader that writes flat white into the silhouette mask FBO.</summary>
    private Shader? _silhouetteShader;

    /// <summary>
    /// Full-screen Sobel edge detection shader.  Reads <see cref="_silhouetteTex"/>
    /// and paints the detected edges into the main display FBO.
    /// </summary>
    private Shader? _edgeShader;

    /// <summary>
    /// Empty VAO required by the full-screen triangle draw call used in the edge pass.
    /// OpenGL 3.3 Core Profile mandates a VAO even when no vertex data is sourced.
    /// </summary>
    private uint _edgeVao;

    /// <summary>Colour of the Sobel selection outline (RGBA).</summary>
    private static readonly vec4 EdgeColor = new vec4(1.0f, 0.65f, 0.0f, 1.0f);

    /// <summary>Minimum Sobel gradient magnitude treated as an edge (0–1).</summary>
    private const float EdgeThreshold = 0.4f;

    // ── Camera dropdown ────────────────────────────────────────────────────────

    /// <summary>
    /// Sentinel value for the camera-selection indices meaning "use the
    /// render-output camera" — i.e. the first visible active camera, or the
    /// first visible camera if none is active, or the work camera otherwise.
    /// </summary>
    public const int RenderOutputIndex = -1;

    /// <summary>
    /// Index of the active camera for the main viewport.
    /// <see cref="RenderOutputIndex"/> (-1) = use the render-output camera.
    /// 0 = work camera; 1+ = spawned cameras by index.
    /// </summary>
    private int _activeCameraIndex = 0;

    // ── Overlay visibility ─────────────────────────────────────────────────────

    /// <summary>
    /// When true (default) the viewport renders editor overlays: the 3-D gizmo,
    /// the selection outline, light billboards, and bone indicators.
    /// Set to false by the "Overlays" toggle button in the top bar.
    /// </summary>
    public bool OverlaysEnabled { get; set; } = true;

    private bool _ruleOfThirdsEnabled;

    /// <summary>
    /// Enables manual particle preview while paused. When enabled, only
    /// user-selected particle spawners are simulated.
    /// </summary>
    public bool ParticlePreviewEnabled { get; set; } = false;

    private ViewportRenderMode _viewportRenderMode = ViewportRenderMode.Shaded;
    private RenderedPassMode _renderedPassMode = RenderedPassMode.Combined;
    public bool HighQualityPreviewEnabled { get; private set; }
    public bool ShadowDebugEnabled { get; private set; }

    // ── Secondary camera viewport ──────────────────────────────────────────────

    /// <summary>
    /// The secondary camera viewport panel (inline overlay + optional undocked window).
    /// Set by <see cref="MainWindow"/> after construction.
    /// </summary>
    public Viewport? PreviewViewport { get; set; }

    /// <summary>
    /// When true, the inline camera preview overlay is skipped.
    /// Useful when a fullscreen launcher/home screen is shown above the editor.
    /// </summary>
    public bool SuppressInlinePreviewViewport { get; set; } = false;

    // ── Preview viewport state ────────────────────────────────────────────────

    /// <summary>True if this viewport is a preview (secondary) viewport rather than the main editor viewport.</summary>
    public bool IsPreviewViewport { get; set; } = false;

    /// <summary>Reference to the main viewport for preview instances to access scene objects.</summary>
    public Viewport? MainViewport { get; set; }

    private int _selectedCameraIndex = 0;
    /// <summary>Public accessor for the selected camera index (0 = work camera, 1+ = spawned cameras).</summary>
    public int SelectedCameraIndex
    {
        get => _selectedCameraIndex;
        set => _selectedCameraIndex = value;
    }


    private uint _previewFbo;
    private uint _previewColorTex;
    private uint _previewDepthTex;
    private uint _previewGiAlbedoTex;
    private uint _previewGiRadianceTex;
    private uint _previewGlowFbo;
    private uint _previewGlowTex;
    private uint _previewGlowPingFbo;
    private uint _previewGlowPingTex;
    private IndirectTargets _previewIndirectTargets;
    private uint _previewWidth = 1;
    private uint _previewHeight = 1;
    private uint _displayPreviewWidth, _displayPreviewHeight;
    private uint _previewShadowFbo;
    private uint _previewShadowTex;
    private uint _previewAllocatedShadowMapSize;
    private Shader? _previewShadowShader;
    private uint _previewPointShadowFbo;
    private Shader? _previewPointShadowShader;
    private readonly uint[] _previewPointShadowCubeTextures = new uint[MaxPointShadowLights];
    private readonly int[] _previewPointShadowTextureSizes = new int[MaxPointShadowLights];
    private int _previewDirectionalShadowCacheSignature;
    private bool _hasPreviewDirectionalShadowCache;
    private mat4 _previewDirectionalShadowLightSpaceMatrix;
    private int _previewPointShadowCacheSignature;
    private bool _hasPreviewPointShadowCache;

    // The preview has its own Sobel outline targets.
    private uint _previewSilhouetteFbo;
    private uint _previewSilhouetteTex;

    // Stable targets for scene-camera albedo textures. The normal preview
    // texture is shared/resized by the UI and therefore cannot be bound
    // directly to scene objects.
    private readonly Dictionary<string, uint> _cameraFeedTextures = new(StringComparer.Ordinal);
    private int _cameraFeedRevision;
    private bool _editorFeedsPending;
    internal void BeginCameraViewsFrame() => _editorFeedsPending = true;
    private uint _cameraFeedCopyFbo;
    private const uint CameraFeedSize = 512;

    // Keep the relative point until the next preview render, which may have a different size.
    private (Vector2 Offset, Vector2 Size, bool Ctrl)? _pendingPreviewPick;

    public uint ColorTexture => _previewColorTex;

    /// <summary>True while the preview is in its own window.</summary>
    private bool _undocked;
    public bool Undocked
    {
        get => _undocked;
        set
        {
            if (_undocked != value)
                StopFreeFly();
            _undocked = value;
        }
    }

    /// <summary>
    /// Raised when the user clicks "Pop".  The subscriber (MainWindow / main.cs)
    /// should create a <see cref="CameraWindow"/> and add it to the window list.
    /// </summary>
    public event Action? PopRequested;

    /// <summary>
    /// Raised when the preview requests that an undocked camera window be hidden.
    /// </summary>
    public event Action? HideRequested;

    public enum Corner { BottomRight, BottomLeft, TopRight, TopLeft }
    private Corner _corner = Corner.BottomRight;

    /// <summary>Current corner the inline preview is anchored to.</summary>
    public Corner InlineCorner => _corner;

    private Vector2 _inlineSize = new Vector2(340f, 220f);
    private const float InlineMinW = 160f;
    private const float InlineMinH = 120f;
    private const float InlinePad = 8f;
    private bool _inlineResizeDragActive;
    private bool _inlineResizeDragActiveLastFrame;
    private Vector2 _prevInlineWindowSize;
    private bool _hasPrevInlineWindowSize;

    /// <summary>
    /// Tracks whether the inline preview window is being manually dragged by the user.
    /// Used to suppress position forcing and camera input while dragging.
    /// </summary>
    private bool _inlineDragActive;
    private Vector2 _inlineWindowLastPos = Vector2.Zero;
    private bool _inlineMouseWasDownLastFrame;
    private Vector2 _inlineMouseDownPos = Vector2.Zero;
    private int _inlineFramesSinceMouseUp;
    private Vector2 _inlineWindowPosBeforeSnap = Vector2.Zero;
    private bool _inlineSnappedThisInteraction;
    private Vector2 _prevImageMin = Vector2.Zero;
    private Vector2 _prevImageSize = Vector2.Zero;

    public bool InlineVisible { get; private set; } = true;

    public bool IsInlineVisible =>
        !Undocked &&
        InlineVisible &&
        !(MainViewport?.SuppressInlinePreviewViewport ?? false);

    public bool IsVisible => Undocked || IsInlineVisible;



    // ── Spawn menu / bench button ──────────────────────────────────────────────

    /// <summary>
    /// The floating spawn-object menu.  Set by <see cref="MainWindow"/> after
    /// both objects are created so the bench button can trigger it.
    /// </summary>
    public SpawnMenu? SpawnMenu { get; set; }
    public ContentBrowser? ContentDrawer { get; set; }

    /// <summary>
    /// OpenGL texture handle for the bench icon displayed as a button in the
    /// top-left corner of the viewport.  Loaded in <see cref="InitFramebuffer"/>.
    /// </summary>
    private uint _benchTexture;

    // ── Bone indicator ─────────────────────────────────────────────────────────

    /// <summary>Flat-colour shader used to draw the bone octahedron indicators.</summary>
    private Shader? _boneShader;

    /// <summary>RGBA colour for unselected bone indicators.</summary>
    private static readonly vec4 BoneColor         = new(0.80f, 0.65f, 0.10f, 1f); // amber
    /// <summary>RGBA colour for selected bone indicators.</summary>
    private static readonly vec4 BoneColorSelected = new(1.00f, 0.90f, 0.20f, 1f); // bright yellow

    // ── Light billboard ────────────────────────────────────────────────────────

    /// <summary>Billboard shader used to draw camera-facing light icons.</summary>
    private Shader? _billboardShader;

    /// <summary>GL texture handle for <c>light.png</c>.</summary>
    private uint _lightIconTexture;

    /// <summary>GL texture handle for <c>lightRay.png</c>.</summary>
    private uint _lightRayTexture;

    /// <summary>World-space size of the light icon billboard (metres).</summary>
    private const float LightBillboardSize = 0.5f;

    /// <summary>World-space size of the light-ray billboard (slightly larger, drawn behind).</summary>
    private const float LightRayBillboardSize = 0.8f;

    // ── Light wireframe gizmos (Mine-imator style outlines) ─────────────────────

    /// <summary>
    /// Draws Mine-imator–style wireframe gizmos for every light in the scene:
    /// a bulb circle + range circle for point lights; a cone box + edge lines +
    /// base ring for spot lights.  The glow billboard is kept separately.
    /// </summary>
    private LightGizmoRenderer? _lightGizmoRenderer;

    // ── Ground plane setup ─────────────────────────────────────────────────────

    /// <summary>
    /// Creates a camera-following tiled XZ ground plane and assigns the <c>grass_block_top</c>
    /// texture as its surface.  Must be called after both the GL context and
    /// <see cref="TerrainAtlas"/> are initialised.
    /// </summary>
    public void InitGroundPlane()
    {
        if (Gl == null) return;

        // Keep the quad reasonably sized to avoid visible interpolation artifacts
        // on very large two-triangle planes; recentering still makes it feel infinite.
        _groundPlane = new PlaneMesh(Gl, 512f, 512f, PlaneOrientation.XZ)
        {
            TextureRepeat = new vec2(512f, 512f)
        };

        SetGroundPlaneTexture("block", "grass_block_top");
    }

    public void SetGroundPlaneVisible(bool visible)
    {
        GroundPlaneVisible = visible;
    }

    public bool SetGroundPlaneTexture(string atlasKind, string tileKey)
    {
        if (_groundPlane == null)
            return false;

        string normalizedAtlas = string.Equals(atlasKind, "item", StringComparison.OrdinalIgnoreCase)
            ? "item"
            : "block";
        string normalizedKey = tileKey.Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey))
            return false;

        var atlas = normalizedAtlas == "item" ? ItemsAtlas.Textures : TerrainAtlas.Textures;
        if (!atlas.TryGetValue(normalizedKey, out uint tileId))
            return false;

        _groundPlane.TextureId = tileId;
        _groundPlane.Albedo = new vec3(1f, 1f, 1f);
        _groundPlane.BiomeTint = normalizedAtlas == "block"
            ? MinecraftModelMesh.GetTextureTintKind(normalizedKey) : BiomeTintKind.None;

        GroundTileAtlas = normalizedAtlas;
        GroundTileKey = normalizedKey;
        return true;
    }

    private void SyncLegacyRenderFlags()
    {
        HighQualityPreviewEnabled = _viewportRenderMode == ViewportRenderMode.Rendered;
        ShadowDebugEnabled = HighQualityPreviewEnabled && _renderedPassMode == RenderedPassMode.Shadow;
    }

    private void SetRenderMode(ViewportRenderMode mode)
    {
        _viewportRenderMode = mode;
        if (_viewportRenderMode != ViewportRenderMode.Rendered)
            _renderedPassMode = RenderedPassMode.Combined;
        SyncLegacyRenderFlags();
    }

    private void SetRenderedPass(RenderedPassMode pass)
    {
        _renderedPassMode = pass;
        if (_viewportRenderMode != ViewportRenderMode.Rendered)
            _viewportRenderMode = ViewportRenderMode.Rendered;
        SyncLegacyRenderFlags();
    }

    private string GetRenderModeLabel()
    {
        return _viewportRenderMode switch
        {
            ViewportRenderMode.Wireframe => Localization.T("text.panel.viewport.wireframe"),
            ViewportRenderMode.FlatUnshaded => Localization.T("text.common.flat"),
            ViewportRenderMode.Shaded => Localization.T("text.panel.viewport.shaded"),
            ViewportRenderMode.Rendered => Localization.T("text.panel.viewport.rendered"),
            _ => Localization.T("text.panel.viewport.shaded")
        };
    }

    private string GetRenderedPassLabel()
    {
        return _renderedPassMode switch
        {
            RenderedPassMode.Combined => Localization.T("text.panel.viewport.combined"),
            RenderedPassMode.AmbientOcclusion => Localization.T("text.panel.viewport.ao"),
            RenderedPassMode.Shadow => Localization.T("text.panel.viewport.shadow"),
            RenderedPassMode.SolidColors => Localization.T("text.panel.viewport.solid_colors"),
            _ => Localization.T("text.panel.viewport.combined")
        };
    }

    private void DrawRenderModeSelector(string idSuffix, float width = 170f)
    {
        string previewLabel = _viewportRenderMode == ViewportRenderMode.Rendered
            ? $"{GetRenderModeLabel()} | {GetRenderedPassLabel()}"
            : GetRenderModeLabel();

        ImGui.SetNextItemWidth(width);

        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.05f, 0.05f, 0.05f, 0.88f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.12f, 0.12f, 0.12f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.16f, 0.16f, 0.16f, 0.98f));

        if (ImGui.BeginCombo($"##renderModeCombo{idSuffix}", previewLabel))
        {
            bool wire = _viewportRenderMode == ViewportRenderMode.Wireframe;
            if (ImGui.Selectable(Localization.Label("text.panel.viewport.wireframe", "Wireframe"), wire)) SetRenderMode(ViewportRenderMode.Wireframe);
            if (wire) ImGui.SetItemDefaultFocus();

            bool flat = _viewportRenderMode == ViewportRenderMode.FlatUnshaded;
            if (ImGui.Selectable(Localization.Label("text.panel.viewport.flat_unshaded", "Flat (Unshaded)"), flat)) SetRenderMode(ViewportRenderMode.FlatUnshaded);

            bool shaded = _viewportRenderMode == ViewportRenderMode.Shaded;
            if (ImGui.Selectable(Localization.Label("text.panel.viewport.shaded", "Shaded"), shaded)) SetRenderMode(ViewportRenderMode.Shaded);

            bool rendered = _viewportRenderMode == ViewportRenderMode.Rendered;
            if (ImGui.Selectable(Localization.Label("text.panel.viewport.rendered", "Rendered"), rendered)) SetRenderMode(ViewportRenderMode.Rendered);

            if (_viewportRenderMode == ViewportRenderMode.Rendered)
            {
                ImGui.Separator();
                UiText.Disabled(Localization.T("text.panel.viewport.render_pass"));

                bool combined = _renderedPassMode == RenderedPassMode.Combined;
                if (ImGui.Selectable(Localization.Label("text.panel.viewport.combined", "Combined"), combined)) SetRenderedPass(RenderedPassMode.Combined);

                bool ao = _renderedPassMode == RenderedPassMode.AmbientOcclusion;
                if (ImGui.Selectable(Localization.Label("text.panel.viewport.ao", "AO"), ao)) SetRenderedPass(RenderedPassMode.AmbientOcclusion);

                bool shadow = _renderedPassMode == RenderedPassMode.Shadow;
                if (ImGui.Selectable(Localization.Label("text.panel.viewport.shadow", "Shadow"), shadow)) SetRenderedPass(RenderedPassMode.Shadow);

                bool solidColors = _renderedPassMode == RenderedPassMode.SolidColors;
                if (ImGui.Selectable(Localization.Label("text.panel.viewport.solid_colors_debug", "Solid Colors (Debug)"), solidColors)) SetRenderedPass(RenderedPassMode.SolidColors);
            }

            ImGui.EndCombo();
        }

        ImGui.PopStyleColor(3);
    }

    public void DrawRenderModeSelectorPublic(string idSuffix, float width = 170f)
    {
        DrawRenderModeSelector(idSuffix, width);
    }

    public void ToggleHighQualityPreview()
    {
        if (_viewportRenderMode == ViewportRenderMode.Rendered)
            SetRenderMode(ViewportRenderMode.Shaded);
        else
            SetRenderMode(ViewportRenderMode.Rendered);
    }

    public void ToggleShadowDebugMode()
    {
        if (_viewportRenderMode != ViewportRenderMode.Rendered)
        {
            SetRenderMode(ViewportRenderMode.Rendered);
            SetRenderedPass(RenderedPassMode.Shadow);
            return;
        }

        if (_renderedPassMode == RenderedPassMode.Shadow)
            SetRenderedPass(RenderedPassMode.Combined);
        else
            SetRenderedPass(RenderedPassMode.Shadow);
    }

    // ── FBO setup ──────────────────────────────────────────────────────────────

    public unsafe void InitFramebuffer(uint width, uint height)
    {
        _colorManagementHdr = false;
        _viewportWidth  = width;
        _viewportHeight = height;

        // ── Display FBO ───────────────────────────────────────────────────────
        Gl.GenFramebuffers(1, out _fbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _fbo);

        // Colour attachment
        Gl.GenTextures(1, out _colorTex);
        Gl.BindTexture(GLEnum.Texture2D, _colorTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, width, height, 0,
                      PixelFormat.Rgba, GLEnum.UnsignedByte, (void*)0);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0,
                                GLEnum.Texture2D, _colorTex, 0);

        InitGiTexture(ref _giAlbedoTex, width, height, GLEnum.ColorAttachment1);
        InitGiTexture(ref _giRadianceTex, width, height, GLEnum.ColorAttachment2);
        InitGiTexture(ref _outlineNormalTex, width, height, GLEnum.ColorAttachment3);

        // Sampleable depth texture used by the ambient-occlusion post pass.
        Gl.GenTextures(1, out _depthTex);
        Gl.BindTexture(GLEnum.Texture2D, _depthTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent24, width, height, 0,
            PixelFormat.DepthComponent, GLEnum.UnsignedInt, null);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _depthTex, 0);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);

        var status = Gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Console.Error.WriteLine($"Framebuffer incomplete: {status}");

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);

        // ── Silhouette mask FBO ───────────────────────────────────────────────
        InitSilhouetteFbo(width, height);

        // ── Silhouette shader (flat white into the mask FBO) ──────────────────
        _silhouetteShader = new Shader(Gl);
        _silhouetteShader.CompileShader("pick.vert", "silhouette.frag");

        // ── Sobel edge shader (full-screen quad, reads mask, writes edges) ────
        _edgeShader = new Shader(Gl);
        _edgeShader.CompileShader("edge.vert", "edge.frag");
        _ambientOcclusionShader = new Shader(Gl);
        _ambientOcclusionShader.CompileShader("edge.vert", "ambient_occlusion.frag");
        _indirectLightingShader = new Shader(Gl);
        _indirectLightingShader.CompileShader("edge.vert", "indirect_lighting.frag");
        _indirectDenoiseShader = new Shader(Gl);
        _indirectDenoiseShader.CompileShader("edge.vert", "indirect_denoise.frag");
        _glowShader = new Shader(Gl);
        _glowShader.CompileShader("edge.vert", "glow.frag");
        _bloomShader = new Shader(Gl);
        _bloomShader.CompileShader("edge.vert", "bloom.frag");
        _filmGrainShader = new Shader(Gl);
        _filmGrainShader.CompileShader("edge.vert", "film_grain.frag");
        _antiAliasingShader = new Shader(Gl);
        _antiAliasingShader.CompileShader("edge.vert", "fxaa.frag");
        _colorManagementShader = new Shader(Gl);
        _colorManagementShader.CompileShader("edge.vert", "color_management.frag");
        _colorCorrectionShader = new Shader(Gl);
        _colorCorrectionShader.CompileShader("edge.vert", "color_correction.frag");
        _depthOfFieldShader = new Shader(Gl);
        _depthOfFieldShader.CompileShader("edge.vert", "depth_of_field.frag");
        _motionBlurShader = new Shader(Gl);
        _motionBlurShader.CompileShader("edge.vert", "motion_blur.frag");

        // ── Background quad shader + geometry ───────────────────────────────
        InitBackgroundRenderer();
        InitSkyRenderer();

        // ── Glow ping texture/FBO ───────────────────────────────────────────
        InitGlowResources(ref _glowFbo, ref _glowTex, width, height, "Main glow");
        InitGlowResources(ref _glowPingFbo, ref _glowPingTex, width, height, "Main glow ping");

        // ── Empty VAO for the full-screen triangle draw (Core Profile req.) ───
        Gl.GenVertexArrays(1, out _edgeVao);

        // ── Bench button texture ──────────────────────────────────────────────
        _benchTexture = LoadEmbeddedTexture("bench");
        ViewportIcons.Initialize(Gl);

        // ── Gizmo ─────────────────────────────────────────────────────────────
        // Initialise the gizmo now that the GL context is fully ready.
        Gizmo = new Gizmo3D(Gl);
        Gizmo.SnapSettings = PreferencesPanel?.Snapping ?? new SnapSettings();
        Gizmo.CreateSnapGeometry = BuildSnapGeometry;
        Gizmo.Init();

        // Register the gizmo with the SelectionManager so selection changes
        // automatically sync to the gizmo handle set.
        if (SelectionManager.Instance != null)
            SelectionManager.Instance.Gizmo = Gizmo;

        // ── Light billboard resources ──────────────────────────────────────────
        InitLightBillboards();

        // ── Scene UBO (shared by all meshes) ──────────────────────────────────
        _sceneUBO = new SceneUniformBuffer(Gl);
        Mesh.SceneUBO = _sceneUBO;

        // Apply persisted project background settings if available.
        if (PropertiesPanel != null)
            SetBackgroundImage(
                PropertiesPanel.BackgroundImagePath,
                PropertiesPanel.BackgroundRenderMode,
                PropertiesPanel.BackgroundScale,
                PropertiesPanel.BackgroundRotationDegrees,
                new Vector2(PropertiesPanel.BackgroundOffset[0], PropertiesPanel.BackgroundOffset[1]));
    }

    private unsafe void InitBackgroundRenderer()
    {
        _backgroundShader = new Shader(Gl);
        _backgroundShader.CompileShader("background.vert", "background.frag");

        float[] quadVertices =
        {
            // pos      // uv
            -1f, -1f,   0f, 0f,
             1f, -1f,   1f, 0f,
             1f,  1f,   1f, 1f,
            -1f, -1f,   0f, 0f,
             1f,  1f,   1f, 1f,
            -1f,  1f,   0f, 1f,
        };

        Gl.GenVertexArrays(1, out _backgroundVao);
        Gl.GenBuffers(1, out _backgroundVbo);

        Gl.BindVertexArray(_backgroundVao);
        Gl.BindBuffer(GLEnum.ArrayBuffer, _backgroundVbo);
        fixed (float* ptr = quadVertices)
            Gl.BufferData(GLEnum.ArrayBuffer, (uint)(quadVertices.Length * sizeof(float)), ptr, GLEnum.StaticDraw);

        const uint stride = 4 * sizeof(float);
        Gl.VertexAttribPointer(0, 2, GLEnum.Float, false, stride, 0);
        Gl.EnableVertexAttribArray(0);
        Gl.VertexAttribPointer(1, 2, GLEnum.Float, false, stride, 2 * sizeof(float));
        Gl.EnableVertexAttribArray(1);

        Gl.BindBuffer(GLEnum.ArrayBuffer, 0);
        Gl.BindVertexArray(0);
    }

    private void InitSkyRenderer()
    {
        _skyShader = new Shader(Gl);
        _skyShader.CompileShader("sky.vert", "sky.frag");
        ReloadSkyTextures();
    }

    public void ReloadSkyTextures()
    {
        if (Gl == null || PropertiesPanel == null) return;
        LoadEnvironmentTexture(PropertiesPanel.SkyTexture);
        LoadSunSkyTexture(PropertiesPanel.SunTexture);
        LoadMoonSkyTextures(PropertiesPanel.MoonTexture);
        LoadSkyTexture(PropertiesPanel.CloudTexture, ref _cloudTexture, ref _loadedCloudPath, true);
    }

    private void LoadEnvironmentTexture(string configuredPath)
    {
        string path = string.IsNullOrWhiteSpace(configuredPath) ? "" : ProjectManager.Instance.ResolveProjectPath(configuredPath);
        if (path == _attemptedEnvironmentPath) return;
        _attemptedEnvironmentPath = path;
        SkyTextureError = "";
        if (_environmentTexture != 0) VeldridTextureAssets.Delete(Gl, _environmentTexture);
        _environmentTexture = 0;
        _skyTextureRevision++;
        _loadedEnvironmentPath = "";
        if (path.Length == 0) return;
        try
        {
            if (TryLoadSkyTexture(path, ref _environmentTexture, ref _loadedEnvironmentPath, out _, out _, preserveColor: true))
                return;
            SkyTextureError = $"Could not load sky texture '{configuredPath}'. Select or import a readable image.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SkyTextureError = $"Could not load sky texture '{configuredPath}': {ex.Message}";
        }
        Console.Error.WriteLine(SkyTextureError);
    }

    private void LoadSunSkyTexture(string configuredPath)
    {
        if (TryLoadSkyTexture(configuredPath, ref _sunTexture, ref _loadedSunPath, out _, out _))
            return;

        if (string.Equals(configuredPath, LegacySunTexturePath, StringComparison.OrdinalIgnoreCase))
            TryLoadSkyTexture(ModernSunTexturePath, ref _sunTexture, ref _loadedSunPath, out _, out _);
        else if (string.Equals(configuredPath, ModernSunTexturePath, StringComparison.OrdinalIgnoreCase))
            TryLoadSkyTexture(LegacySunTexturePath, ref _sunTexture, ref _loadedSunPath, out _, out _);
    }

    private void LoadMoonSkyTextures(string configuredPath)
    {
        // Prefer the configured moon texture when available.
        if (TryLoadSkyTexture(configuredPath, ref _moonTexture, ref _loadedMoonPath, out int width, out int height))
        {
            _moonTextureIsAtlas = IsMoonAtlasSize(width, height);
            _useMoonPhaseTextures = false;
            DeleteMoonPhaseTextures();
            return;
        }

        // Legacy moon atlas path moved to split phase files in modern versions.
        if (string.Equals(configuredPath, LegacyMoonTexturePath, StringComparison.OrdinalIgnoreCase) &&
            TryLoadModernMoonPhaseTextures())
        {
            _moonTextureIsAtlas = false;
            _useMoonPhaseTextures = true;
            return;
        }

        _moonTextureIsAtlas = true;
        _useMoonPhaseTextures = false;
    }

    private bool TryLoadModernMoonPhaseTextures()
    {
        bool loadedAll = true;
        for (int i = 0; i < ModernMoonPhaseFileNames.Length; i++)
        {
            string phasePath = $"minecraft:environment/celestial/moon/{ModernMoonPhaseFileNames[i]}";
            if (!TryLoadSkyTexture(phasePath, ref _moonPhaseTextures[i], ref _loadedMoonPhasePaths[i], out _, out _))
                loadedAll = false;
        }

        if (!loadedAll)
        {
            DeleteMoonPhaseTextures();
            return false;
        }

        if (_moonTexture != 0)
        {
            VeldridTextureAssets.Delete(Gl, _moonTexture);
            _moonTexture = 0;
        }
        _skyTextureRevision++;
        _loadedMoonPath = LegacyMoonTexturePath;
        return true;
    }

    private void DeleteMoonPhaseTextures()
    {
        if (Gl == null) return;
        _skyTextureRevision++;
        for (int i = 0; i < _moonPhaseTextures.Length; i++)
        {
            if (_moonPhaseTextures[i] != 0)
                VeldridTextureAssets.Delete(Gl, _moonPhaseTextures[i]);
            _moonPhaseTextures[i] = 0;
            _loadedMoonPhasePaths[i] = "";
        }
    }

    private uint GetMoonTextureForPhase(int phase)
    {
        if (!_useMoonPhaseTextures)
            return _moonTexture;

        int index = Math.Clamp(phase, 0, _moonPhaseTextures.Length - 1);
        uint phaseTexture = _moonPhaseTextures[index];
        return phaseTexture != 0 ? phaseTexture : _moonTexture;
    }

    private static bool IsMoonAtlasSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return false;
        if (width % 4 != 0 || height % 2 != 0)
            return false;
        return (width / 4) == (height / 2);
    }

    private unsafe void LoadSkyTexture(string configuredPath, ref uint texture, ref string loadedPath, bool repeat = false)
    {
        TryLoadSkyTexture(configuredPath, ref texture, ref loadedPath, out _, out _, repeat);
    }

    private unsafe bool TryLoadSkyTexture(
        string configuredPath,
        ref uint texture,
        ref string loadedPath,
        out int width,
        out int height,
        bool repeat = false,
        bool preserveColor = false)
    {
        width = 0;
        height = 0;
        if (string.IsNullOrWhiteSpace(configuredPath)) return false;
        if (string.Equals(configuredPath, loadedPath, StringComparison.OrdinalIgnoreCase) && texture != 0)
            return true;
        byte[]? data = null;
        if (configuredPath.StartsWith("resourcepack:", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = configuredPath.Split(':', 3);
            if (parts.Length == 3)
                data = MinecraftDataLoader.EnumerateResourcePackFiles("assets", ".png")
                    .FirstOrDefault(f => MinecraftDataLoader.GetResourcePackId(f.PackName) == parts[1] &&
                                         f.RelativePath.Equals(parts[2], StringComparison.OrdinalIgnoreCase))?.Data;
        }
        else
        {
            string path = configuredPath.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(MinecraftDataLoader.GetVersionRoot(), "textures", configuredPath[10..].Replace('/', Path.DirectorySeparatorChar))
                : Path.GetFullPath(configuredPath);
            if (File.Exists(path)) data = File.ReadAllBytes(path);
        }
        if (data == null || data.Length == 0) return false;
        try
        {
            using MemoryStream stream = new(data);
            StbImage.stbi_set_flip_vertically_on_load(0);
            ImageResult image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            width = image.Width;
            height = image.Height;
            // Legacy sun/moon PNGs are RGB and encode transparency as black.
            bool pngHasAlpha = data.Length > 25 && (data[25] == 4 || data[25] == 6);
            if (!preserveColor && !pngHasAlpha)
            {
                for (int i = 0; i < image.Data.Length; i += 4)
                {
                    byte alpha = Math.Max(image.Data[i], Math.Max(image.Data[i + 1], image.Data[i + 2]));
                    image.Data[i + 3] = alpha;
                    if (alpha > 0)
                    {
                        image.Data[i] = (byte)Math.Min(255, image.Data[i] * 255 / alpha);
                        image.Data[i + 1] = (byte)Math.Min(255, image.Data[i + 1] * 255 / alpha);
                        image.Data[i + 2] = (byte)Math.Min(255, image.Data[i + 2] * 255 / alpha);
                    }
                }
            }
            if (texture != 0) VeldridTextureAssets.Delete(Gl, texture);
            Gl.GenTextures(1, out texture);
            _skyTextureRevision++;
            Gl.BindTexture(GLEnum.Texture2D, texture);
            VeldridTextureAssets.Upload(Gl, texture, image.Data, (uint)image.Width, (uint)image.Height, linear: preserveColor);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)(preserveColor ? GLEnum.Linear : GLEnum.Nearest));
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)(preserveColor ? GLEnum.Linear : GLEnum.Nearest));
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)(repeat ? GLEnum.Repeat : GLEnum.ClampToEdge));
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)(repeat ? GLEnum.Repeat : GLEnum.ClampToEdge));
            Gl.BindTexture(GLEnum.Texture2D, 0);
            loadedPath = configuredPath;
            return true;
        }
        catch (Exception ex) { Console.Error.WriteLine($"Failed to load sky texture '{configuredPath}': {ex.Message}"); }
        return false;
    }

    private static vec3 DirectionFromEuler(float[] degrees)
    {
        float x = glm.Radians(degrees[0]), y = glm.Radians(degrees[1]), z = glm.Radians(degrees[2]);
        vec3 v = new(0f, 0f, -1f);
        v = new vec3(v.x, v.y * MathF.Cos(x) - v.z * MathF.Sin(x), v.y * MathF.Sin(x) + v.z * MathF.Cos(x));
        v = new vec3(v.x * MathF.Cos(y) + v.z * MathF.Sin(y), v.y, -v.x * MathF.Sin(y) + v.z * MathF.Cos(y));
        return new vec3(v.x * MathF.Cos(z) - v.y * MathF.Sin(z), v.x * MathF.Sin(z) + v.y * MathF.Cos(z), v.z).Normalized;
    }

    // Keep celestial fill lights from affecting the world when they are too
    // close to/below the horizon by X-rotation.
    private const float CelestialFillLightMinXAngle = 5f;
    private const float CelestialFillLightMaxXAngle = 175f;

    private static float NormalizeAngle360(float angleDegrees)
    {
        float wrapped = angleDegrees % 360f;
        if (wrapped < 0f)
            wrapped += 360f;
        return wrapped;
    }

    private static bool IsCelestialFillLightActive(float xAngleDegrees)
    {
        float normalizedX = NormalizeAngle360(xAngleDegrees);
        return normalizedX >= CelestialFillLightMinXAngle && normalizedX <= CelestialFillLightMaxXAngle;
    }

    private (vec3 Sun, vec3 Moon, vec3 Fog) PrepareSceneEnvironment(Camera camera)
    {
        Mesh.GlobalCameraPosition = camera.Position;
        Mesh.EffectTime = GetTimelineEffectTimeSeconds();
        Mesh.EffectFrame = Timeline.Instance?.CurrentFrame ?? 0;
        Mesh.WaterSurface = PropertiesPanel?.GetWaterSurface() ?? WaterSurfaceSettings.Default;
        var p = PropertiesPanel;
        if (p == null) return (vec3.Zero, vec3.Zero, vec3.Zero);
        Mesh.Wind = new WindSettings(p.WindEnabled, p.WindSpeed, p.WindStrength, p.WindDirection,
            p.WindDirectionalSpeed, p.WindDirectionalStrength, GetTimelineEffectTimeSeconds());
        ConfigureWind(IsPreviewViewport ? MainViewport?.SceneObjects ?? SceneObjects : SceneObjects);
        float orbit = p.SkyTime * 15f;
        float[] sunAngles = [p.SunAngle[0] + orbit, p.SunAngle[1], p.SunAngle[2]];
        bool sunFillLightActive = IsCelestialFillLightActive(sunAngles[0]);
        vec3 sunDirection = DirectionFromEuler(sunAngles);
        vec3 groundCenter = new vec3(
            MathF.Floor(camera.Position.x),
            0f,
            MathF.Floor(camera.Position.z));
        _groundPlaneModel = mat4.Translate(groundCenter);
        if (_groundPlane != null)
        {
            // Keep UV sampling anchored in world space while the mesh recenters.
            _groundPlane.TextureOffset = new vec2(groundCenter.x, groundCenter.z);
        }
        Mesh.GlobalSunFillLightDirection = sunDirection;
        Mesh.GlobalSunFillLightColor = new vec3(p.SunFillLightColor[0], p.SunFillLightColor[1], p.SunFillLightColor[2]);
        Mesh.GlobalSunFillLightStrength = (p.UseSky && sunFillLightActive) ? p.SunFillLightStrength : 0f;
        Mesh.SunFillLightCastsShadows = p.UseSky && sunFillLightActive && p.SunFillLightCastsShadows;
        float[] moonAngles = [p.MoonAngle[0] + orbit, p.MoonAngle[1], p.MoonAngle[2]];
        bool moonFillLightActive = IsCelestialFillLightActive(moonAngles[0]);
        vec3 moonDirection = DirectionFromEuler(moonAngles);
        Mesh.GlobalMoonFillLightDirection = moonDirection;
        Mesh.GlobalMoonFillLightColor = new vec3(p.MoonFillLightColor[0], p.MoonFillLightColor[1], p.MoonFillLightColor[2]);
        Mesh.GlobalMoonFillLightStrength = (p.UseSky && moonFillLightActive) ? p.MoonFillLightStrength : 0f;
        Mesh.MoonFillLightCastsShadows = p.UseSky && moonFillLightActive && p.MoonFillLightCastsShadows;
        Mesh.MainFillLightCastsShadows = p.FillLightCastsShadows;
        float nightFactor = ComputeNightBlend(sunDirection.y);
        float ambR = p.AmbientLightColor[0] * (1f - nightFactor) + p.NightAmbientLightColor[0] * nightFactor;
        float ambG = p.AmbientLightColor[1] * (1f - nightFactor) + p.NightAmbientLightColor[1] * nightFactor;
        float ambB = p.AmbientLightColor[2] * (1f - nightFactor) + p.NightAmbientLightColor[2] * nightFactor;
        float ambStr = p.AmbientLightStrength * (1f - nightFactor) + p.NightAmbientLightStrength * nightFactor;
        Mesh.GlobalAmbientColor = new vec3(Math.Clamp(ambR, 0f, 1f), Math.Clamp(ambG, 0f, 1f), Math.Clamp(ambB, 0f, 1f));
        Mesh.GlobalAmbientStrength = Math.Clamp(ambStr, 0f, 5f);
        vec3 fogColor = p.CustomFogColor
            ? new vec3(p.FogColor[0], p.FogColor[1], p.FogColor[2])
            : new vec3(p.BackgroundColor[0], p.BackgroundColor[1], p.BackgroundColor[2]);
        Mesh.FogEnabled = p.FogEnabled;
        Mesh.FogColor = p.CustomObjectFogColor
            ? new vec3(p.ObjectFogColor[0], p.ObjectFogColor[1], p.ObjectFogColor[2])
            : fogColor;
        Mesh.FogDistance = Math.Max(0f, p.FogDistance);
        Mesh.FogFadeSize = Math.Max(1f, p.FogFadeSize);
        Mesh.FogHeight = p.FogHeight;
        Mesh.HeightFogEnabled = p.HeightFog;
        Mesh.HeightFogColor = p.CustomHeightFogColor
            ? new vec3(p.HeightFogColor[0], p.HeightFogColor[1], p.HeightFogColor[2])
            : Mesh.FogColor;
        Mesh.HeightFogSize = Math.Max(1f, p.HeightFogSize);
        Mesh.HeightFogOffset = p.HeightFogOffset;
        return (sunDirection, moonDirection, fogColor);
    }

    private static void ConfigureWind(IEnumerable<SceneObject> objects)
    {
        foreach (var obj in objects)
        {
            foreach (var mesh in obj.Visuals)
            {
                mesh.AffectedByWind = obj.AffectedByWind;
                mesh.TerrainAffectedByWind = obj.TerrainAffectedByWind && !mesh.MinecraftItemTexture;
                mesh.WaterAffectedByWind = obj.WaterAffectedByWind;
            }
            ConfigureWind(obj.Children);
        }
    }

    private void RenderSky(Camera camera, uint width, uint height)
    {
        var p = PropertiesPanel;
        if (p == null) return;
        var (sunDirection, moonDirection, fogColor) = PrepareSceneEnvironment(camera);
        if (p.TransparentBackground || !p.UseSky || _skyShader == null || _backgroundVao == 0) return;
        ReloadSkyTextures();
        bool texturedSky = p.SkyMode is "sphere" or "box";
        if (texturedSky && _environmentTexture == 0) return;
        mat4 cameraWorld = camera.GetViewMatrix().Inverse;
        vec3 forward = (cameraWorld * new vec4(0f, 0f, -1f, 0f)).xyz.Normalized;
        vec3 right = (cameraWorld * new vec4(1f, 0f, 0f, 0f)).xyz.Normalized;
        vec3 up = (cameraWorld * new vec4(0f, 1f, 0f, 0f)).xyz.Normalized;
        uint program = _skyShader.ShaderProgram;
        Gl.Enable(GLEnum.DepthTest); Gl.DepthFunc(GLEnum.Always); Gl.DepthMask(true); Gl.Disable(GLEnum.CullFace); Gl.UseProgram(program);
        void V3(string n, vec3 v) { int l = Gl.GetUniformLocation(program, n); if (l >= 0) Gl.Uniform3(l, v.x, v.y, v.z); }
        void C3(string n, float[] v) { int l = Gl.GetUniformLocation(program, n); if (l >= 0) Gl.Uniform3(l, v[0], v[1], v[2]); }
        void F(string n, float v) { int l = Gl.GetUniformLocation(program, n); if (l >= 0) Gl.Uniform1(l, v); }
        int skyMode = Gl.GetUniformLocation(program, "uSkyMode");
        if (skyMode >= 0) Gl.Uniform1(skyMode, p.SkyMode == "sphere" ? 1 : p.SkyMode == "box" ? 2 : 0);
        int mapped = Gl.GetUniformLocation(program, "uSkyboxMapped");
        if (mapped >= 0) Gl.Uniform1(mapped, p.SkyboxMapped ? 1 : 0);
        C3("uSkyRotation", p.SkyRotation);
        V3("uCameraForward", forward); V3("uCameraRight", right); V3("uCameraUp", up);
        V3("uCameraPosition", camera.Position);
        F("uTanHalfFov", MathF.Tan(camera.FovY * 0.5f)); F("uAspect", height > 0 ? (float)width / height : 1f);
        F("uCameraNear", camera.Near); F("uCameraFar", camera.Far);
        C3("uHorizonDay", p.SkyHorizonDay); C3("uZenithDay", p.SkyZenithDay);
        C3("uHorizonSunset", p.SkyHorizonSunset); C3("uZenithSunset", p.SkyZenithSunset);
        C3("uHorizonNight", p.SkyHorizonNight); C3("uZenithNight", p.SkyZenithNight);
        C3("uCloudColor", p.CloudColor);
        C3("uNightCloudColor", p.NightCloudColor);
        int cloudMode = Gl.GetUniformLocation(program, "uCloudMode");
        if (cloudMode >= 0) Gl.Uniform1(cloudMode, !p.CloudsVisible ? -1 : p.CloudRenderMode == "story" ? 1 : p.CloudRenderMode == "flat" ? 2 : 0);
        float animationSeconds = (Timeline.Instance?.CurrentFrame ?? 0) / (float)Math.Max(1, p.GetFramerate());
        int cloudOffset = Gl.GetUniformLocation(program, "uCloudOffset");
        if (cloudOffset >= 0) Gl.Uniform2(cloudOffset, p.CloudOffset[0] + p.CloudSpeed * animationSeconds, p.CloudOffset[1]);
        F("uCloudHeight", p.CloudHeight); F("uCloudBlockSize", p.CloudBlockSize); F("uCloudThickness", p.CloudThickness);
        V3("uSunDirection", sunDirection); V3("uMoonDirection", moonDirection);
        F("uSunSize", p.SunSize); F("uMoonSize", p.MoonSize);
        int phase = Gl.GetUniformLocation(program, "uMoonPhase"); if (phase >= 0) Gl.Uniform1(phase, p.MoonPhase);
        int moonAtlas = Gl.GetUniformLocation(program, "uMoonAtlasEnabled"); if (moonAtlas >= 0) Gl.Uniform1(moonAtlas, _moonTextureIsAtlas ? 1 : 0);
        int twilight = Gl.GetUniformLocation(program, "uTwilight"); if (twilight >= 0) Gl.Uniform1(twilight, p.Twilight ? 1 : 0);
        int showStars = Gl.GetUniformLocation(program, "uShowStars"); if (showStars >= 0) Gl.Uniform1(showStars, p.ShowStars ? 1 : 0);
        F("uStarDensity", p.StarDensity);
        F("uStarBrightness", p.StarBrightness);
        F("uStarTwinkleSpeed", p.StarTwinkleSpeed);
        C3("uStarColor", p.StarColor);
        F("uTime", animationSeconds);
        int fogEnabled = Gl.GetUniformLocation(program, "uFogEnabled"); if (fogEnabled >= 0) Gl.Uniform1(fogEnabled, p.FogEnabled && p.SkyFog ? 1 : 0);
        V3("uFogColor", fogColor);
        Gl.ActiveTexture(GLEnum.Texture0); Gl.BindTexture(GLEnum.Texture2D, _sunTexture);
        int sun = Gl.GetUniformLocation(program, "uSunTex"); if (sun >= 0) Gl.Uniform1(sun, 0);
        Gl.ActiveTexture(GLEnum.Texture1); Gl.BindTexture(GLEnum.Texture2D, GetMoonTextureForPhase(p.MoonPhase));
        int moon = Gl.GetUniformLocation(program, "uMoonTex"); if (moon >= 0) Gl.Uniform1(moon, 1);
        Gl.ActiveTexture(GLEnum.Texture2); Gl.BindTexture(GLEnum.Texture2D, _cloudTexture);
        int clouds = Gl.GetUniformLocation(program, "uCloudTex"); if (clouds >= 0) Gl.Uniform1(clouds, 2);
        Gl.ActiveTexture(GLEnum.Texture3); Gl.BindTexture(GLEnum.Texture2D, _environmentTexture);
        if (_environmentTexture != 0)
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)(p.SkyMode == "sphere" ? GLEnum.Repeat : GLEnum.ClampToEdge));
        int environment = Gl.GetUniformLocation(program, "uEnvironmentTex"); if (environment >= 0) Gl.Uniform1(environment, 3);
        Gl.BindVertexArray(_backgroundVao); Gl.DrawArrays(GLEnum.Triangles, 0, 6); Gl.BindVertexArray(0);
        Gl.ActiveTexture(GLEnum.Texture0); Gl.DepthMask(true); Gl.Enable(GLEnum.DepthTest); Gl.DepthFunc(GLEnum.Less); Gl.Enable(GLEnum.CullFace);
    }

    private static float ComputeNightBlend(float sunY)
    {
        float t = Math.Clamp((sunY + 0.18f) / 0.2f, 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    public void RenderSkyPublic(Camera camera, uint width, uint height) => RenderSky(camera, width, height);

    private static int ParseBackgroundRenderMode(string mode)
    {
        if (string.Equals(mode, "fit", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (string.Equals(mode, "original", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 0;
    }

    public void SetBackgroundImage(string imagePath, bool stretch)
    {
        SetBackgroundImage(imagePath, stretch ? "stretch" : "original", 1f, 0f, Vector2.Zero);
    }

    public void SetBackgroundImage(string imagePath, string renderMode, float userScale, float rotationDegrees, Vector2 userOffset)
    {
        _backgroundRenderMode = ParseBackgroundRenderMode(renderMode);
        _backgroundUserScale = Math.Clamp(userScale, 0.01f, 20f);
        _backgroundRotationRadians = rotationDegrees * (MathF.PI / 180f);
        _backgroundUserOffset = userOffset;

        string normalizedPath = string.IsNullOrWhiteSpace(imagePath) ? "No image selected" : imagePath.Trim();
        bool samePathLoaded = string.Equals(normalizedPath, _backgroundImagePath, StringComparison.OrdinalIgnoreCase) &&
                              _backgroundTexture != 0;
        if (samePathLoaded)
            return;

        _backgroundImagePath = normalizedPath;
        DisposeBackgroundTexture();

        if (string.Equals(_backgroundImagePath, "No image selected", StringComparison.OrdinalIgnoreCase))
            return;

        string resolvedPath = ResolveBackgroundImagePath(_backgroundImagePath);
        if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
            return;

        TryLoadBackgroundTexture(resolvedPath);
    }

    private string ResolveBackgroundImagePath(string configuredPath)
    {
        string resolvedPath = ProjectManager.Instance.ResolveAssetPath(configuredPath);
        if (File.Exists(resolvedPath))
            return resolvedPath;
        if (configuredPath.StartsWith(DataAssetRemapper.ReferencePrefix, StringComparison.OrdinalIgnoreCase))
            return resolvedPath;

        if (ProjectManager.Instance.HasProject)
        {
            string insideProject = Path.Combine(ProjectManager.Instance.ProjectFolder, configuredPath);
            if (File.Exists(insideProject))
                return insideProject;

            string fileOnly = Path.GetFileName(configuredPath);
            if (!string.IsNullOrWhiteSpace(fileOnly))
            {
                string underImages = Path.Combine(ProjectManager.Instance.ImagesFolder, fileOnly);
                if (File.Exists(underImages))
                    return underImages;
            }
        }

        return configuredPath;
    }

    private unsafe void TryLoadBackgroundTexture(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            ImageResult img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            if (img.Data == null || img.Data.Length == 0)
                return;

            _backgroundImageWidth = img.Width;
            _backgroundImageHeight = img.Height;

            int rowBytes = img.Width * 4;
            byte[] flipped = new byte[img.Data.Length];
            for (int row = 0; row < img.Height; row++)
            {
                int srcRow = img.Height - 1 - row;
                Buffer.BlockCopy(img.Data, srcRow * rowBytes, flipped, row * rowBytes, rowBytes);
            }

            Gl.GenTextures(1, out _backgroundTexture);
            _backgroundTextureRevision++;
            Gl.BindTexture(GLEnum.Texture2D, _backgroundTexture);
            VeldridTextureAssets.Upload(Gl, _backgroundTexture, flipped, (uint)img.Width, (uint)img.Height, linear: true);

            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(GLEnum.Texture2D, 0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to load background image '{path}': {ex.Message}");
            DisposeBackgroundTexture();
        }
    }

    private void DisposeBackgroundTexture()
    {
        if (_backgroundTexture != 0)
        {
            VeldridTextureAssets.Delete(Gl, _backgroundTexture);
            _backgroundTexture = 0;
            _backgroundTextureRevision++;
        }

        _backgroundImageWidth = 0;
        _backgroundImageHeight = 0;
    }

    public void RenderBackgroundPlanePublic(uint viewportWidth, uint viewportHeight)
    {
        RenderBackgroundPlane(viewportWidth, viewportHeight);
    }

    private void RenderBackgroundPlane(uint viewportWidth, uint viewportHeight)
    {
        if (PropertiesPanel?.TransparentBackground == true)
            return;
        if (_backgroundShader == null || _backgroundTexture == 0 || _backgroundVao == 0)
            return;

        Gl.Disable(GLEnum.DepthTest);
        Gl.DepthMask(false);
        Gl.Disable(GLEnum.CullFace);
        Gl.Enable(GLEnum.Blend);
        Gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);

        uint program = _backgroundShader.ShaderProgram;
        Gl.UseProgram(program);

        int texLoc = Gl.GetUniformLocation(program, "uBackgroundTex");
        if (texLoc >= 0) Gl.Uniform1(texLoc, 0);

        int modeLoc = Gl.GetUniformLocation(program, "uMode");
        if (modeLoc >= 0) Gl.Uniform1(modeLoc, _backgroundRenderMode);

        int userScaleLoc = Gl.GetUniformLocation(program, "uUserScale");
        if (userScaleLoc >= 0) Gl.Uniform1(userScaleLoc, _backgroundUserScale);

        int userRotationLoc = Gl.GetUniformLocation(program, "uUserRotationRadians");
        if (userRotationLoc >= 0) Gl.Uniform1(userRotationLoc, _backgroundRotationRadians);

        int userOffsetLoc = Gl.GetUniformLocation(program, "uUserOffset");
        if (userOffsetLoc >= 0) Gl.Uniform2(userOffsetLoc, _backgroundUserOffset.X, _backgroundUserOffset.Y);

        int viewportLoc = Gl.GetUniformLocation(program, "uViewportSize");
        if (viewportLoc >= 0) Gl.Uniform2(viewportLoc, (float)viewportWidth, viewportHeight);

        int imageLoc = Gl.GetUniformLocation(program, "uImageSize");
        if (imageLoc >= 0) Gl.Uniform2(imageLoc, _backgroundImageWidth, (float)_backgroundImageHeight);

        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, _backgroundTexture);
        Gl.BindVertexArray(_backgroundVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 6);

        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.Disable(GLEnum.Blend);

        Gl.DepthMask(true);
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
        Gl.FrontFace(GLEnum.Ccw);
    }

    private unsafe void InitPickFramebuffer(uint width, uint height)
    {
        if (_pickFbo != 0 && _pickWidth == width && _pickHeight == height) return;
        if (_pickFbo == 0) Gl.GenFramebuffers(1, out _pickFbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _pickFbo);

        if (_pickColorTex == 0) Gl.GenTextures(1, out _pickColorTex);
        Gl.BindTexture(GLEnum.Texture2D, _pickColorTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, width, height, 0,
                      PixelFormat.Rgba, GLEnum.UnsignedByte, (void*)0);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0,
                                GLEnum.Texture2D, _pickColorTex, 0);

        // Depth renderbuffer (no stencil needed for the pick pass).
        if (_pickRbo == 0) Gl.GenRenderbuffers(1, out _pickRbo);
        Gl.BindRenderbuffer(GLEnum.Renderbuffer, _pickRbo);
        Gl.RenderbufferStorage(GLEnum.Renderbuffer, GLEnum.DepthComponent24, width, height);
        Gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthAttachment,
                                   GLEnum.Renderbuffer, _pickRbo);

        var status = Gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        if (status != GLEnum.FramebufferComplete)
            throw new InvalidOperationException($"Pick framebuffer incomplete: {status}");
        _pickWidth = width;
        _pickHeight = height;
    }

    private unsafe void InitSilhouetteFbo(uint width, uint height)
    {
        Gl.GenFramebuffers(1, out _silhouetteFbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _silhouetteFbo);

        // Single-channel R8 texture — stores the flat white silhouette mask.
        Gl.GenTextures(1, out _silhouetteTex);
        Gl.BindTexture(GLEnum.Texture2D, _silhouetteTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.R8, width, height, 0,
                      PixelFormat.Red, GLEnum.UnsignedByte, (void*)0);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        // Clamp to border (0) so Sobel samples outside the texture edge return 0.
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0,
                                GLEnum.Texture2D, _silhouetteTex, 0);

        // No depth needed — we use GL_ALWAYS depth test in the silhouette pass.
        var status = Gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Console.Error.WriteLine($"Silhouette framebuffer incomplete: {status}");

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
    }

    // ── Light billboard init ───────────────────────────────────────────────────

    /// <summary>
    /// Loads shared billboard assets. GL-only buffers and programs are created by the compatibility pass.
    /// </summary>
    private void InitLightBillboards()
    {
        if (Gl == null) return;

        // Load textures.
        _lightIconTexture = LoadEmbeddedTexture("light",    nearest: true);
        _lightRayTexture  = LoadEmbeddedTexture("lightRay", nearest: true);

        // Mine-imator–style wireframe gizmo renderer for light range/shape.
        _lightGizmoRenderer = new LightGizmoRenderer(Gl);
    }

    /// <summary>
    /// Builds and returns a VAO for a unit XY quad (positions at ±0.5, UVs 0-1).
    /// The billboard vertex shader uses <c>aPos</c> (loc 0) and <c>aTexCoord</c> (loc 1).
    /// </summary>
    private unsafe uint CreateBillboardVao()
    {
        if (Gl == null) return 0;

        float[] verts =
        {
             0.5f,  0.5f, 1f, 1f,
             0.5f, -0.5f, 1f, 0f,
            -0.5f, -0.5f, 0f, 0f,
            -0.5f,  0.5f, 0f, 1f,
        };
        uint[] indices = { 0, 1, 2, 0, 2, 3 };

        uint vao, vbo, ebo;
        Gl.GenVertexArrays(1, out vao);
        Gl.GenBuffers(1, out vbo);
        Gl.GenBuffers(1, out ebo);

        Gl.BindVertexArray(vao);

        Gl.BindBuffer(GLEnum.ArrayBuffer, vbo);
        fixed (float* p = verts)
            Gl.BufferData(GLEnum.ArrayBuffer, (uint)(verts.Length * sizeof(float)), p, GLEnum.StaticDraw);

        Gl.BindBuffer(GLEnum.ElementArrayBuffer, ebo);
        fixed (uint* p = indices)
            Gl.BufferData(GLEnum.ElementArrayBuffer, (uint)(indices.Length * sizeof(uint)), p, GLEnum.StaticDraw);

        uint stride = 4 * sizeof(float);
        Gl.VertexAttribPointer(0, 2, GLEnum.Float, false, stride, 0);
        Gl.EnableVertexAttribArray(0);
        Gl.VertexAttribPointer(1, 2, GLEnum.Float, false, stride, 2 * sizeof(float));
        Gl.EnableVertexAttribArray(1);

        Gl.BindVertexArray(0);
        Gl.BindBuffer(GLEnum.ArrayBuffer, 0);

        LightSceneObject.BillboardVbo = vbo;
        LightSceneObject.BillboardEbo = ebo;

        return vao;
    }

    // ── Light billboard render ─────────────────────────────────────────────────

    /// <summary>
    /// Draws a camera-facing icon + ray billboard for every visible
    /// <see cref="LightSceneObject"/> in the scene.
    /// Must be called while the main FBO is bound and blending is disabled
    /// (it enables/disables blending internally).
    /// </summary>
    private unsafe void RenderLightBillboards(mat4 view, mat4 proj)
    {
        if (_lightGizmoRenderer == null) return;
        if (_billboardShader == null)
        {
            _billboardShader = new Shader(Gl);
            _billboardShader.CompileShader("billboard.vert", "billboard.frag");
            LightSceneObject.BillboardVao = CreateBillboardVao();
        }

        uint prog = _billboardShader.ShaderProgram;
        Gl.UseProgram(prog);

        // Blend: normal alpha (premultiplied would require different blend, but PNG
        // icons are straight-alpha so use standard src-alpha / one-minus-src-alpha).
        Gl.Enable(GLEnum.Blend);
        Gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
        Gl.Disable(GLEnum.CullFace);
        Gl.DepthMask(false); // don't write depth — billboards sit on top

        // Upload view + proj (shared for all billboards this frame).
        int viewLoc = Gl.GetUniformLocation(prog, "uView");
        int projLoc = Gl.GetUniformLocation(prog, "uProj");
        int posLoc  = Gl.GetUniformLocation(prog, "uWorldPos");
        int sizeLoc = Gl.GetUniformLocation(prog, "uSize");
        int texLoc  = Gl.GetUniformLocation(prog, "uTexture");
        int tintLoc = Gl.GetUniformLocation(prog, "uTint");

        if (viewLoc >= 0)
        {
            float[] vf =
            {
                view.m00, view.m01, view.m02, view.m03,
                view.m10, view.m11, view.m12, view.m13,
                view.m20, view.m21, view.m22, view.m23,
                view.m30, view.m31, view.m32, view.m33,
            };
            fixed (float* p = vf) Gl.UniformMatrix4(viewLoc, 1, false, p);
        }
        if (projLoc >= 0)
        {
            float[] pf =
            {
                proj.m00, proj.m01, proj.m02, proj.m03,
                proj.m10, proj.m11, proj.m12, proj.m13,
                proj.m20, proj.m21, proj.m22, proj.m23,
                proj.m30, proj.m31, proj.m32, proj.m33,
            };
            fixed (float* p = pf) Gl.UniformMatrix4(projLoc, 1, false, p);
        }

        Gl.BindVertexArray(LightSceneObject.BillboardVao);
        Gl.ActiveTexture(GLEnum.Texture0);
        if (texLoc >= 0) Gl.Uniform1(texLoc, 0);

        VisitLightBillboards((pos, size, texture, tint) =>
        {
            if (posLoc >= 0) Gl.Uniform3(posLoc, pos.x, pos.y, pos.z);
            if (sizeLoc >= 0) Gl.Uniform1(sizeLoc, size);
            if (tintLoc >= 0) Gl.Uniform4(tintLoc, tint.x, tint.y, tint.z, tint.w);
            Gl.BindTexture(GLEnum.Texture2D, texture);
            Gl.DrawElements(GLEnum.Triangles, 6, GLEnum.UnsignedInt, (void*)0);
        });

        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.DepthMask(true);
        Gl.Disable(GLEnum.Blend);
        Gl.Enable(GLEnum.CullFace);
    }

    private void VisitVisibleEditorObjects(Action<SceneObject> visit)
    {
        foreach (var root in SceneObjects) Walk(root);
        void Walk(SceneObject obj)
        {
            if (!obj.GetEffectiveVisibility()) return;
            if (_showHiddenObjects || !obj.IsHiddenForRendering()) visit(obj);
            foreach (var child in obj.Children) Walk(child);
        }
    }

    private void VisitLightBillboards(Action<vec3, float, uint, vec4> draw)
    {
        VisitVisibleEditorObjects(obj =>
        {
            if (obj is not LightSceneObject light) return;
            var world = light.GetWorldMatrix();
            vec3 pos = new(world.m30, world.m31, world.m32);
            if (_lightRayTexture != 0) draw(pos, LightRayBillboardSize, _lightRayTexture, light.LightColor);
            if (_lightIconTexture != 0) draw(pos, LightBillboardSize, _lightIconTexture, vec4.Ones);
        });
    }

    // ── Bone indicator render ─────────────────────────────────────────────────

    /// <summary>
    /// Draws a small flat-coloured octahedron at the origin of every visible
    /// <see cref="BoneSceneObject"/> in the scene, using the gizmo shader.
    /// Selected bones are drawn in a brighter colour.
    /// Indicators are visible through geometry and do not write scene depth.
    /// </summary>
    private void RenderBoneIndicators(mat4 view, mat4 proj)
    {
        if (_lightGizmoRenderer == null) return;
        if (_boneShader == null)
        {
            _boneShader = new Shader(Gl);
            _boneShader.CompileShader("gizmo.vert", "gizmo.frag");
        }

        uint prog = _boneShader.ShaderProgram;
        Gl.UseProgram(prog);

        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Always); // always draw on top of geometry
        Gl.DepthMask(false);         // don't pollute the depth buffer
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);

        int mvpLoc   = Gl.GetUniformLocation(prog, "uMVP");
        int colorLoc = Gl.GetUniformLocation(prog, "uColor");

        VisitBoneIndicators(proj * view, (mesh, mvp, color) =>
        {
            UploadFlatMVP(mvpLoc, mvp);
            if (colorLoc >= 0) Gl.Uniform4(colorLoc, color.x, color.y, color.z, color.w);
            mesh.RenderPickPass(Gl);
        });

        Gl.DepthMask(true);
        Gl.DepthFunc(GLEnum.Less); // restore normal depth testing
        Gl.Enable(GLEnum.CullFace);
    }

    private bool ShouldShowBoneIndicator(BoneSceneObject bone) => bone is MiBoneSceneObject
        ? PreferencesPanel?.HideMineImatorBoneDisplayShapes != true
        : PreferencesPanel?.HideRegularAssetBoneDisplayShapes != true;

    private void VisitBoneIndicators(mat4 viewProj, Action<Mesh, mat4, vec4> draw)
    {
        VisitVisibleEditorObjects(obj =>
        {
            if (obj is not BoneSceneObject { IndicatorMesh: { } indicator } bone || !ShouldShowBoneIndicator(bone)) return;
            var color = SelectionManager.Instance?.SelectedObjects.Contains(obj) == true ? BoneColorSelected : BoneColor;
            foreach (mat4 model in GetModifiedWorldMatrices(obj, obj.GetWorldMatrix()))
                draw(indicator, viewProj * model, color);
        });
    }

    // ── Light wireframe gizmos (Mine-imator style) ────────────────────────────

    /// <summary>
    /// Draws Mine-imator–style wireframe outlines for every visible light:
    ///   • Point light: small bulb circle + coloured range circle
    ///   • Spot light:  small bulb circle + cone-box outline + axis/edge lines + base ring
    /// The glow billboard is rendered separately by <see cref="RenderLightBillboards"/>.
    /// </summary>
    private void RenderLightGizmos(mat4 view, mat4 proj, int viewportW, int viewportH, float fovDeg)
    {
        if (_lightGizmoRenderer == null) return;
        _lightGizmoRenderer.Draw(SceneObjects, view, proj, viewportW, viewportH, fovDeg);
    }

    private unsafe void UploadFlatMVP(int mvpLoc, mat4 mvp)
    {
        if (mvpLoc >= 0) Gl.UniformMatrix4(mvpLoc, 1, false, (float*)&mvp);
    }

    /// <summary>
    /// Renders light billboards, bone indicators, and light wireframe gizmos into
    /// the currently bound FBO using the supplied camera matrices.  Called by
    /// <see cref="CameraViewport"/> when its <c>OverlaysEnabled</c> flag is set,
    /// so the two viewports share the same overlay shaders and geometry.
    ///
    /// The caller is responsible for binding the target FBO and setting the
    /// viewport dimensions before calling this method.  GL state is restored to
    /// the expected scene defaults (depth-test on/Less, cull-face on/Back) on return.
    /// </summary>
    public void RenderOverlaysPublic(mat4 view, mat4 proj,
        int viewportW = 0, int viewportH = 0, float fovDeg = 60f)
    {
        RenderLightBillboards(view, proj);

        // Restore state that billboards may have altered.
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);

        RenderBoneIndicators(view, proj);

        // Restore state that bone indicators may have altered.
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);

        // Mine-imator–style wireframe light gizmos (bulb circle, range circle,
        // spot cone box, axis/edge lines, base ring).
        int vw = viewportW > 0 ? viewportW : (int)_viewportWidth;
        int vh = viewportH > 0 ? viewportH : (int)_viewportHeight;
        RenderLightGizmos(view, proj, vw, vh, fovDeg);

        // Restore state that gizmos may have altered.
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);

        // Particle spawner emission bounds (wireframe box / ellipsoid).
        RenderParticleSpawnerEmissionShapes(view, proj);
    }

    private void RenderParticleSpawnerEmissionShapes(mat4 view, mat4 proj)
    {
        if (Gl == null)
            return;

        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Always);
        Gl.DepthMask(false);
        Gl.Disable(GLEnum.CullFace);
        Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Line);

        VisitEmissionShapes((box, model) =>
        {
            Mesh mesh = box ? _particleEmissionWireCube ??= new CubeMesh(Gl) :
                _particleEmissionWireRing ??= new LightRangeRingMesh(Gl);
            mesh.DoubleSided = true;
            mesh.Albedo = EmissionGuideColor.xyz;
            RenderMeshWithModeOverride(mesh, model, view, proj, true, includeFog: false);
        });

        Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Fill);
        Gl.DepthMask(true);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
    }

    private static readonly vec4 EmissionGuideColor = new(0.25f, 0.85f, 1f, 1f);

    private void VisitEmissionShapes(Action<bool, mat4> draw) => VisitVisibleEditorObjects(obj =>
    {
        if (obj is FluidSceneObject fluid && fluid.Settings.ShowBounds)
        {
            vec3 scale = new vec3(
                MathF.Max(0.0001f, fluid.Settings.Bounds.x * 2f),
                MathF.Max(0.0001f, fluid.Settings.Bounds.y * 2f),
                MathF.Max(0.0001f, fluid.Settings.Bounds.z * 2f));
            draw(true, fluid.GetWorldMatrix() * mat4.Scale(scale));
        }

        if (obj is ParticleSpawnerSceneObject spawner && !spawner.IsRuntimeTransient)
        {
            vec3 extents = new vec3(
                MathF.Max(0f, spawner.EmissionExtents.x),
                MathF.Max(0f, spawner.EmissionExtents.y),
                MathF.Max(0f, spawner.EmissionExtents.z));

            vec3 emissionScale = new vec3(
                MathF.Max(0.0001f, extents.x * 2f),
                MathF.Max(0.0001f, extents.y * 2f),
                MathF.Max(0.0001f, extents.z * 2f));

            mat4 baseTransform = spawner.TopLevelParticles || spawner.Preset != null
                ? mat4.Translate(spawner.GetWorldPosition())
                : spawner.GetWorldMatrix();

            if (spawner.EffectiveEmissionShape == ParticleEmissionShape.Box)
            {
                mat4 boxModel = baseTransform * mat4.Scale(emissionScale);
                draw(true, boxModel);
            }
            else
            {
                mat4 scaled = baseTransform * mat4.Scale(emissionScale);

                // Draw 3 orthogonal rings to represent a wireframe ellipsoid.
                draw(false, scaled);

                mat4 xyRing = scaled * mat4.Rotate(MathF.PI * 0.5f, vec3.UnitX);
                draw(false, xyRing);

                mat4 yzRing = scaled * mat4.Rotate(MathF.PI * 0.5f, vec3.UnitZ);
                draw(false, yzRing);
            }
        }

    });

    /// <summary>
    /// Loads an image from the embedded assembly resources and uploads it as a
    /// 2-D OpenGL texture, returning the texture handle.
    /// The resource name is the base name without path or extension
    /// (e.g. <c>"bench"</c> maps to <c>MineImatorSimplyRemade.assets.img.bench.png</c>).
    /// Pass <paramref name="nearest"/>=true for pixel-art textures that should use
    /// nearest-neighbour filtering instead of linear.
    /// Returns 0 if the resource is not found or if <see cref="Gl"/> is null.
    /// </summary>
    private unsafe uint LoadEmbeddedTexture(string resourceName, bool nearest = false)
    {
        if (Gl == null) return 0;

        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(
            $"MineImatorSimplyRemade.assets.img.{resourceName}.png");
        if (stream == null)
        {
            Console.Error.WriteLine($"Embedded texture not found: {resourceName}");
            return 0;
        }

        var img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);

        // OpenGL expects pixel row 0 at the bottom; StbImageSharp delivers row 0 at
        // the top.  Flip the rows in-place so the texture is the right way up.
        int rowBytes = img.Width * 4; // RGBA = 4 bytes per pixel
        byte[] flipped = new byte[img.Data.Length];
        for (int row = 0; row < img.Height; row++)
        {
            int srcRow = img.Height - 1 - row;
            Buffer.BlockCopy(img.Data, srcRow * rowBytes, flipped, row * rowBytes, rowBytes);
        }

        uint tex = Gl.GenTexture();
        Gl.BindTexture(GLEnum.Texture2D, tex);

        VeldridTextureAssets.Upload(Gl, tex, flipped, (uint)img.Width, (uint)img.Height, linear: !nearest);

        var filter = nearest ? TextureMinFilter.Nearest : TextureMinFilter.Linear;
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)filter);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, nearest ? (int)TextureMagFilter.Nearest : (int)TextureMagFilter.Linear);
        Gl.BindTexture(GLEnum.Texture2D, 0);

        return tex;
    }

    private unsafe void ResizeFramebuffer(uint width, uint height)
    {
        _nativeThumbnailSource = null;
        _viewportWidth  = width;
        _viewportHeight = height;

        // Resize display FBO attachments.
        ResizeGlowResources(_colorTex, width, height, hdr: _colorManagementHdr, sceneColor: true);

        Gl.BindTexture(GLEnum.Texture2D, _depthTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent24, width, height, 0,
            PixelFormat.DepthComponent, GLEnum.UnsignedInt, null);

        // Resize silhouette mask FBO attachment.
        Gl.BindTexture(GLEnum.Texture2D, _silhouetteTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.R8, width, height, 0,
                      PixelFormat.Red, GLEnum.UnsignedByte, (void*)0);

        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.BindRenderbuffer(GLEnum.Renderbuffer, 0);

        ResizeGlowResources(_giAlbedoTex, width, height, hdr: true);
        ResizeGlowResources(_giRadianceTex, width, height, hdr: true);
        ResizeGlowResources(_outlineNormalTex, width, height, hdr: true);
        ResizeGlowResources(_glowTex, width, height, hdr: _colorManagementHdr);
        ResizeGlowResources(_glowPingTex, width, height, hdr: _colorManagementHdr);
    }

    private void InitGiTexture(ref uint texture, uint width, uint height, GLEnum attachment)
    {
        if (Gl == null || width == 0 || height == 0)
            return;

        if (texture == 0)
            Gl.GenTextures(1, out texture);
        ResizeGlowResources(texture, width, height, hdr: true);
        Gl.BindTexture(GLEnum.Texture2D, texture);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, attachment, GLEnum.Texture2D, texture, 0);
    }

    private unsafe void InitGlowResources(ref uint fbo, ref uint texture, uint width, uint height, string label, bool hdr = false)
    {
        if (Gl == null || width == 0 || height == 0)
            return;

        if (fbo == 0)
            Gl.GenFramebuffers(1, out fbo);
        if (texture == 0)
            Gl.GenTextures(1, out texture);

        ResizeGlowResources(texture, width, height, hdr);
        Gl.BindTexture(GLEnum.Texture2D, texture);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)(hdr ? TextureMinFilter.Nearest : TextureMinFilter.Linear));
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)(hdr ? TextureMagFilter.Nearest : TextureMagFilter.Linear));
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        Gl.BindFramebuffer(GLEnum.Framebuffer, fbo);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, texture, 0);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);

        var status = Gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Console.Error.WriteLine($"{label} framebuffer incomplete: {status}");

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
    }

    private unsafe void ResizeGlowResources(uint texture, uint width, uint height, bool hdr = false, bool sceneColor = false)
    {
        if (Gl == null || texture == 0 || width == 0 || height == 0)
            return;

        Gl.BindTexture(GLEnum.Texture2D, texture);
        // Bloom needs floating-point scratch color and coverage so small highlights survive repeated blur.
        bool floatingPoint = hdr || !sceneColor;
        Gl.TexImage2D(GLEnum.Texture2D, 0, floatingPoint ? InternalFormat.Rgba16f : InternalFormat.Rgba8, width, height, 0,
            PixelFormat.Rgba, floatingPoint ? GLEnum.Float : GLEnum.UnsignedByte, (void*)0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
    }

    private void EnsureColorManagementTargets(bool preview, uint width, uint height, bool enabled)
    {
        if (Gl == null || width == 0 || height == 0)
            return;

        ref bool hdr = ref (preview ? ref _previewColorManagementHdr : ref _colorManagementHdr);
        if (hdr == enabled)
            return;

        // Preserve unclipped highlights through glow/DOF until the final display transform.
        // Keep legacy 8-bit scene storage when disabled, including for diagnostic render passes.
        ResizeGlowResources(preview ? _previewColorTex : _colorTex, width, height, hdr: enabled, sceneColor: true);
        ResizeGlowResources(preview ? _previewGlowTex : _glowTex, width, height, hdr: enabled);
        ResizeGlowResources(preview ? _previewGlowPingTex : _glowPingTex, width, height, hdr: enabled);
        hdr = enabled;
    }

    public void DisposeFramebufferResources()
    {
        _nativeThumbnailSource = null;
        if (Gl == null)
            return;

        foreach (uint texture in _cameraFeedTextures.Values) VeldridTextureAssets.Delete(Gl, texture);
        _cameraFeedTextures.Clear();
        DeleteFramebuffer(ref _cameraFeedCopyFbo);
        DisposeLensDirtResources();
        DisposeCustomFillShadowTargets();
        _pickShader?.Dispose();
        _pickShader = null;
        DeleteFramebuffer(ref _pickFbo);
        DeleteTexture(ref _pickColorTex);
        if (_pickRbo != 0) Gl.DeleteRenderbuffer(_pickRbo);
        _pickRbo = _pickWidth = _pickHeight = 0;
        ReleaseTransparentShadowTargets(preview: false);
        ReleaseTransparentShadowTargets(preview: true);
        _motionBlurShader?.Dispose();
        _motionBlurShader = null;
        _outlineShader?.Dispose();
        _outlineShader = null;
        _watermarkShader?.Dispose();
        _watermarkShader = null;
        if (_vignetteShader != null)
        {
            _vignetteShader.Dispose();
            _vignetteShader = null;
        }
        if (_chromaticAberrationShader != null)
        {
            _chromaticAberrationShader.Dispose();
            _chromaticAberrationShader = null;
        }
        if (_distortShader != null)
        {
            _distortShader.Dispose();
            _distortShader = null;
        }
        if (_pixelateShader != null)
        {
            _pixelateShader.Dispose();
            _pixelateShader = null;
        }
        if (_heatDistortShader != null)
        {
            _heatDistortShader.Dispose();
            _heatDistortShader = null;
        }
        _vhsShader?.Dispose();
        _vhsShader = null;
        _cinematicBarsShader?.Dispose();
        _cinematicBarsShader = null;
        DeleteFramebuffer(ref _fbo);
        DeleteFramebuffer(ref _graphBackdropFbo);
        DeleteTexture(ref _graphBackdropTex);
        _graphBackdropWidth = _graphBackdropHeight = 0;
        DeleteFramebuffer(ref _reflectionFbo);
        DeleteTexture(ref _reflectionDepthTex);
        DeleteTexture(ref _reflectionNormalTex);
        _reflectionWidth = _reflectionHeight = 0;
        DeleteTexture(ref _colorTex);
        DeleteTexture(ref _depthTex);
        DeleteTexture(ref _giAlbedoTex);
        DeleteTexture(ref _giRadianceTex);
        DeleteTexture(ref _outlineNormalTex);
        DisposeIndirectTargets(ref _indirectTargets);
        DeleteTexture(ref _shadowColorTex);
        DeleteTexture(ref _previewShadowColorTex);
        for (int i = 0; i < MaxPointShadowLights; i++)
        {
            DeleteTexture(ref _pointShadowColorCubeTextures[i]);
            DeleteTexture(ref _previewPointShadowColorCubeTextures[i]);
            _pointShadowColorTextureSizes[i] = 0;
            _previewPointShadowColorTextureSizes[i] = 0;
        }
        _shadowColorTextureSize = 0;
        _previewShadowColorTextureSize = 0;
        _hasDirectionalShadowCache = false;
        _hasPointShadowCache = false;
        _hasPreviewDirectionalShadowCache = false;
        _hasPreviewPointShadowCache = false;

        DeleteFramebuffer(ref _previewFbo);
        DeleteTexture(ref _previewColorTex);
        DeleteTexture(ref _previewDepthTex);
        DeleteTexture(ref _previewGiAlbedoTex);
        DeleteTexture(ref _previewGiRadianceTex);
        DeleteTexture(ref _previewOutlineNormalTex);
        DisposeIndirectTargets(ref _previewIndirectTargets);

        void DisposeIndirectTargets(ref IndirectTargets targets)
        {
            DeleteFramebuffer(ref targets.Fbo);
            DeleteTexture(ref targets.Texture);
            DeleteFramebuffer(ref targets.PingFbo);
            DeleteTexture(ref targets.PingTexture);
            targets = default;
        }

        void DeleteTexture(ref uint texture)
        {
            if (texture == 0)
                return;
            Gl.DeleteTexture(texture);
            texture = 0;
        }

        void DeleteFramebuffer(ref uint framebuffer)
        {
            if (framebuffer == 0)
                return;
            Gl.DeleteFramebuffer(framebuffer);
            framebuffer = 0;
        }
    }

    private void ApplyGlowPassGeneric(
        uint sceneFbo,
        uint sourceColorTex,
        uint glowFbo,
        uint glowTex,
        uint glowPingFbo,
        uint glowPingTex,
        uint width,
        uint height,
        PropertiesPanel? settings,
        RenderedPassMode passMode,
        bool compositeScene = true)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.Glow);
        if (Gl == null || _glowShader == null || sceneFbo == 0 || sourceColorTex == 0 || glowFbo == 0 || glowTex == 0 || glowPingFbo == 0 || glowPingTex == 0)
            return;
        if (width == 0 || height == 0 || settings == null || passMode != RenderedPassMode.Combined || !settings.GlowEnabled)
            return;

        float glowStrength = Math.Clamp(settings.GlowStrength, 0f, 2f);
        float glowSize = Math.Clamp(settings.GlowSize, 0f, 20f);
        if (glowStrength <= 0f || glowSize <= 0f)
            return;

        uint program = _glowShader.ShaderProgram;
        int sceneLoc = Gl.GetUniformLocation(program, "uScene");
        int texelLoc = Gl.GetUniformLocation(program, "uTexelSize");
        int strengthLoc = Gl.GetUniformLocation(program, "uStrength");
        int sizeLoc = Gl.GetUniformLocation(program, "uSize");
        int directionLoc = Gl.GetUniformLocation(program, "uDirection");
        int modeLoc = Gl.GetUniformLocation(program, "uMode");

        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);

        // Pass 1: threshold extraction from the scene.
        Gl.BindFramebuffer(GLEnum.Framebuffer, glowFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.Viewport(0, 0, width, height);
        Gl.ClearColor(0f, 0f, 0f, 1f);
        Gl.Clear(ClearBufferMask.ColorBufferBit);
        Gl.UseProgram(program);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, sourceColorTex);
        Gl.Uniform1(_glowShader.GetUniformLocation("uTransparentOutput"), settings.TransparentBackground ? 1 : 0);
        if (sceneLoc >= 0) Gl.Uniform1(sceneLoc, 0);
        if (texelLoc >= 0) Gl.Uniform2(texelLoc, 1f / width, 1f / height);
        if (strengthLoc >= 0) Gl.Uniform1(strengthLoc, 1f);
        if (sizeLoc >= 0) Gl.Uniform1(sizeLoc, glowSize);
        if (directionLoc >= 0) Gl.Uniform2(directionLoc, 1f, 0f);
        if (modeLoc >= 0) Gl.Uniform1(modeLoc, 0);
        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);

        // Pass 2: separable Gaussian blur, 3 stages, mirrored from the upscaled build.
        const int blurPassCount = 3;
        for (int i = 0; i < blurPassCount; i++)
        {
            float radius = glowSize / (1f + (1.333f * i));

            // Horizontal
            Gl.BindFramebuffer(GLEnum.Framebuffer, glowPingFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.Viewport(0, 0, width, height);
            Gl.BindTexture(GLEnum.Texture2D, glowTex);
            if (sceneLoc >= 0) Gl.Uniform1(sceneLoc, 0);
            if (texelLoc >= 0) Gl.Uniform2(texelLoc, 1f / width, 1f / height);
            if (strengthLoc >= 0) Gl.Uniform1(strengthLoc, 1f);
            if (sizeLoc >= 0) Gl.Uniform1(sizeLoc, radius);
            if (directionLoc >= 0) Gl.Uniform2(directionLoc, 1f, 0f);
            if (modeLoc >= 0) Gl.Uniform1(modeLoc, 1);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);

            // Vertical
            Gl.BindFramebuffer(GLEnum.Framebuffer, glowFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.Viewport(0, 0, width, height);
            Gl.BindTexture(GLEnum.Texture2D, glowPingTex);
            if (sizeLoc >= 0) Gl.Uniform1(sizeLoc, radius);
            if (directionLoc >= 0) Gl.Uniform2(directionLoc, 0f, 1f);
            if (modeLoc >= 0) Gl.Uniform1(modeLoc, 1);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        }

        if (_captureLensDirt)
        {
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, glowFbo);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _lensDirtGlowFbo);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            _lensDirtGlowStrength = glowStrength;
        }

        // Pass 3: additive composite into the scene color texture.
        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, sourceColorTex, 0);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.Viewport(0, 0, width, height);
        if (settings.TransparentBackground)
        {
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, glowPingFbo);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
            Gl.ActiveTexture(GLEnum.Texture1);
            Gl.BindTexture(GLEnum.Texture2D, glowPingTex);
            Gl.Uniform1(_glowShader.GetUniformLocation("uBaseScene"), 1);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.Disable(GLEnum.Blend);
        }
        else
        {
            Gl.Enable(GLEnum.Blend);
            Gl.BlendFuncSeparate(GLEnum.One, GLEnum.One, GLEnum.Zero, GLEnum.One);
        }
        Gl.BindTexture(GLEnum.Texture2D, glowTex);
        if (strengthLoc >= 0) Gl.Uniform1(strengthLoc, glowStrength);
        if (sizeLoc >= 0) Gl.Uniform1(sizeLoc, glowSize);
        if (directionLoc >= 0) Gl.Uniform2(directionLoc, 1f, 0f);
        if (modeLoc >= 0) Gl.Uniform1(modeLoc, 2);
        if (compositeScene)
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.Disable(GLEnum.Blend);

        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
    }

    public unsafe bool SaveThumbnail(string filePath, int outputWidth = 320, int outputHeight = 180)
    {
        if (Gl == null || _fbo == 0 || _viewportWidth == 0 || _viewportHeight == 0)
            return false;

        int srcWidth = (int)_viewportWidth;
        int srcHeight = (int)_viewportHeight;
        int srcStride = srcWidth * 3;
        byte[] source = new byte[srcStride * srcHeight];

        _nativeThumbnailSource?.CopyCompletedFrameToGl(_colorTex);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _fbo);
        Gl.PixelStore(GLEnum.PackAlignment, 1);
        fixed (byte* p = source)
            Gl.ReadPixels(0, 0, (uint)srcWidth, (uint)srcHeight, GLEnum.Rgb, GLEnum.UnsignedByte, p);
        Gl.PixelStore(GLEnum.PackAlignment, 4);
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);

        byte[] resized = ResizeRgbNearest(source, srcWidth, srcHeight, outputWidth, outputHeight);
        WritePng24(filePath, resized, outputWidth, outputHeight, bottomUp: true);
        return true;
    }

    private static byte[] ResizeRgbNearest(byte[] source, int srcWidth, int srcHeight, int dstWidth, int dstHeight)
    {
        byte[] dest = new byte[dstWidth * dstHeight * 3];

        for (int y = 0; y < dstHeight; y++)
        {
            int srcY = y * srcHeight / dstHeight;
            for (int x = 0; x < dstWidth; x++)
            {
                int srcX = x * srcWidth / dstWidth;
                int srcIndex = (srcY * srcWidth + srcX) * 3;
                int dstIndex = (y * dstWidth + x) * 3;

                dest[dstIndex + 0] = source[srcIndex + 0];
                dest[dstIndex + 1] = source[srcIndex + 1];
                dest[dstIndex + 2] = source[srcIndex + 2];
            }
        }

        return dest;
    }

    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    internal static void WritePng24(string filePath, byte[] rgbPixels, int width, int height, bool bottomUp)
        => WritePng(filePath, rgbPixels, width, height, bottomUp, false);

    internal static void WritePng(string filePath, byte[] rgbPixels, int width, int height, bool bottomUp, bool rgba)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int channels = rgba ? 4 : 3;
        if (rgbPixels.Length != checked(width * height * channels))
            throw new ArgumentException("Unexpected frame size.", nameof(rgbPixels));

        Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? ".");

        int stride = width * channels;
        byte[] scanlines = new byte[height * (stride + 1)];
        for (int y = 0; y < height; y++)
        {
            int destRow = y * (stride + 1);
            int srcY = bottomUp ? height - 1 - y : y;
            int srcRow = srcY * stride;
            Buffer.BlockCopy(rgbPixels, srcRow, scanlines, destRow + 1, stride);
        }

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = rgba ? (byte)6 : (byte)2;

        byte[] compressed;
        using (var compressedStream = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressedStream, CompressionLevel.SmallestSize, leaveOpen: true))
                zlib.Write(scanlines, 0, scanlines.Length);

            compressed = compressedStream.ToArray();
        }

        using var stream = File.Create(filePath);
        stream.Write(PngSignature, 0, PngSignature.Length);
        WritePngChunk(stream, "IHDR", ihdr);
        WritePngChunk(stream, "IDAT", compressed);
        WritePngChunk(stream, "IEND", []);
    }

    private static void WritePngChunk(Stream stream, string chunkType, byte[] data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(header[..4], (uint)data.Length);
        header[4] = (byte)chunkType[0];
        header[5] = (byte)chunkType[1];
        header[6] = (byte)chunkType[2];
        header[7] = (byte)chunkType[3];

        stream.Write(header);
        if (data.Length > 0)
            stream.Write(data, 0, data.Length);

        uint crc = ComputePngCrc32(chunkType, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint ComputePngCrc32(string chunkType, byte[] data)
    {
        uint crc = 0xFFFFFFFFu;

        for (int i = 0; i < chunkType.Length; i++)
            crc = UpdatePngCrc32(crc, (byte)chunkType[i]);

        for (int i = 0; i < data.Length; i++)
            crc = UpdatePngCrc32(crc, data[i]);

        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdatePngCrc32(uint crc, byte value)
    {
        crc ^= value;
        for (int bit = 0; bit < 8; bit++)
        {
            if ((crc & 1u) != 0)
                crc = (crc >> 1) ^ 0xEDB88320u;
            else
                crc >>= 1;
        }

        return crc;
    }

    // ── Render ─────────────────────────────────────────────────────────────────

    // Height of the top bar (camera dropdown + bench button row) in pixels.
    private static float TopBarHeight => 28f * UiTheme.Scale;

    internal static bool ShouldStopFreeFly(bool rightMouseDown, bool buildFirstPerson, bool inputBlocked) =>
        inputBlocked || (!buildFirstPerson && !rightMouseDown);

    public override unsafe void Render()
    {
        var io = ImGui.GetIO();
        if (ShouldStopFreeFly(ImGui.IsMouseDown(ImGuiMouseButton.Right), _buildFirstPerson,
                io.AppFocusLost || io.WantTextInput || Keybinds.IsCapturing))
            _input.StopFreeFly();
        if (PreviewViewport is { IsVisible: false } preview)
            preview.StopFreeFly();

        // Gizmo interaction needs the current solved pose; input changes are solved again below.
        InverseKinematicsSolver.Evaluate(SceneObjects, Timeline.Instance?.CurrentFrame ?? 0, Timeline.Instance?.Framerate ?? 30f);
        UpdateWiggle();
        // Outer window uses the default window padding so the tab bar, borders,
        // and title bar all behave normally when docked.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);

        bool viewportExpanded = ImGui.Begin(Localization.Label("text.common.viewport", "Viewport"));
        ImGui.PopStyleVar(); // pop WindowBorderSize — done before widgets
        if (!viewportExpanded)
        {
            _input.StopFreeFly();
            ImGui.End();
            return;
        }

        var totalSize = ImGui.GetContentRegionAvail();

        // Skip rendering until ImGui has finished its first layout pass and the
        // panel has a real size.
        if (totalSize.X < 16 || totalSize.Y < 16)
        {
            _input.StopFreeFly();
            ImGui.End();
            return;
        }

        // ── Top bar ───────────────────────────────────────────────────────────
        // Left-aligned: bench button | camera dropdown.
        // Background drawn via the draw list; widgets laid out with SameLine.
        {
            float barPadX = 4f * UiTheme.Scale;
            float barPadY = 3f * UiTheme.Scale;
            float iconSize = TopBarHeight - barPadY * 2f;

            // Solid background strip.
            var barMin = ImGui.GetCursorScreenPos();
            var barMax = new Vector2(barMin.X + totalSize.X, barMin.Y + TopBarHeight);
            ImGui.GetWindowDrawList().AddRectFilled(barMin, barMax,
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.13f, 0.13f, 0.13f, 1.0f)));

            // Vertically centre items within the bar height.
            float itemY = ImGui.GetCursorPosY() + barPadY;
            float headerHeight = TopBarHeight;

            // Bench button.
            if (_benchTexture != 0)
            {
                ImGui.SetCursorPos(new Vector2(ImGui.GetCursorPosX() + barPadX, itemY));
                ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0, 0, 0, 0));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1, 1, 1, 0.10f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive,  new Vector4(1, 1, 1, 0.20f));
                bool benchClicked = ImGui.ImageButton(
                    "##benchBtn",
                    new ImTextureRef(texId: (ulong)_benchTexture),
                    new Vector2(iconSize, iconSize),
                    new Vector2(0, 1),
                    new Vector2(1, 0));
                ImGui.PopStyleColor(3);
                if (benchClicked && SpawnMenu != null)
                {
                    var btnMax = ImGui.GetItemRectMax();
                    var btnMin = ImGui.GetItemRectMin();
                    SpawnMenu.Toggle(new Vector2(btnMin.X, btnMax.Y + 4f));
                }
                ImGui.SameLine();
            }

            // Camera dropdown — immediately to the right of the bench button.
            {
                var spawnedCams = GetSpawnedCameras();
                string currentCamLabel;
                if (_activeCameraIndex == RenderOutputIndex)
                {
                    currentCamLabel = Localization.T("text.common.render_output");
                }
                else if (_activeCameraIndex == 0)
                {
                    currentCamLabel = Localization.T("text.panel.viewport.work_camera");
                }
                else
                {
                    currentCamLabel = _activeCameraIndex - 1 < spawnedCams.Count
                        ? spawnedCams[_activeCameraIndex - 1].Name
                        : Localization.T("text.common.render_output");
                }

                ImGui.SetCursorPosY(itemY);
                ImGui.SetNextItemWidth(160f * UiTheme.Scale);
                if (ImGui.BeginCombo("##vpCamSelect", currentCamLabel))
                {
                    bool roSel = _activeCameraIndex == RenderOutputIndex;
                    if (ImGui.Selectable(Localization.Label("text.common.render_output", "Render Output##vpcamRO"), roSel)) _activeCameraIndex = RenderOutputIndex;
                    if (roSel) ImGui.SetItemDefaultFocus();

                    bool workSel = _activeCameraIndex == 0;
                    if (ImGui.Selectable(Localization.Label("text.panel.viewport.work_camera", "Work Camera"), workSel)) _activeCameraIndex = 0;
                    if (workSel) ImGui.SetItemDefaultFocus();
                    for (int i = 0; i < spawnedCams.Count; i++)
                    {
                        bool sel = _activeCameraIndex == i + 1;
                        if (ImGui.Selectable(spawnedCams[i].Name + "##vpcam" + i, sel))
                            _activeCameraIndex = i + 1;
                        if (sel) ImGui.SetItemDefaultFocus();
                    }
                    ImGui.EndCombo();
                }
                if (_activeCameraIndex > spawnedCams.Count)
                    _activeCameraIndex = 0;
            }

            // Overlays toggle button — right-aligned at the end of the bar.
            {
                ImGui.SameLine();
                ImGui.SetCursorPosY(itemY);

                // Tint the button to indicate the active state using accent color when enabled.
                if (!OverlaysEnabled)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0.20f, 0.20f, 0.20f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.30f, 0.30f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive,  new Vector4(0.40f, 0.40f, 0.40f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.Text,          new Vector4(0.50f, 0.50f, 0.50f, 1.0f));
                }
                else
                {
                    var accentColor = GetAccentColorFromPreferences();
                    ImGui.PushStyleColor(ImGuiCol.Button,        accentColor with { W = 0.6f });
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, accentColor with { W = 0.8f });
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive,  accentColor);
                    ImGui.PushStyleColor(ImGuiCol.Text,          new Vector4(1.0f, 1.0f, 1.0f, 1.0f));
                }

                if (ViewportIcons.Button("vpOverlays", ViewportIcons.Overlays,
                        Localization.T("text.common.overlays"), iconSize))
                    OverlaysEnabled = !OverlaysEnabled;

                ImGui.PopStyleColor(4);
            }

            ImGui.SameLine();
            ImGui.SetCursorPosY(itemY);
            DrawRuleOfThirdsToggle(iconSize);

            ImGui.SameLine();
            ImGui.SetCursorPosY(itemY);
            DrawParticlePreviewToggle();

            if (PreviewViewport != null)
            {
                bool previewVisible = PreviewViewport.IsVisible;

                ImGui.SameLine();
                ImGui.SetCursorPosY(itemY);

                if (!previewVisible)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0.20f, 0.20f, 0.20f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.30f, 0.30f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive,  new Vector4(0.40f, 0.40f, 0.40f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.Text,          new Vector4(0.60f, 0.60f, 0.60f, 1.0f));
                }
                else
                {
                    var accentColor = GetAccentColorFromPreferences();
                    ImGui.PushStyleColor(ImGuiCol.Button,        accentColor with { W = 0.6f });
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, accentColor with { W = 0.8f });
                    ImGui.PushStyleColor(ImGuiCol.ButtonActive,  accentColor);
                    ImGui.PushStyleColor(ImGuiCol.Text,          new Vector4(1.0f, 1.0f, 1.0f, 1.0f));
                }

                if (ViewportIcons.Button("vpPreview", ViewportIcons.Preview,
                        Localization.T(previewVisible ? "text.panel.viewport.hide_preview" : "text.panel.viewport.show_preview"), iconSize))
                    PreviewViewport.ToggleInlineVisibility();

                ImGui.PopStyleColor(4);
            }

            // Render mode selector (header, top-right), with a second row when
            // the left-side camera controls leave no room for it.
            float controlRight = ImGui.GetItemRectMax().X - barMin.X;
            float renderModeWidth = MathF.Min(176f * UiTheme.Scale,
                MathF.Max(1f, totalSize.X - barPadX * 2f));
            float rightAlignedX = totalSize.X - renderModeWidth - barPadX;
            float selectorY = itemY;
            if (rightAlignedX < controlRight + ImGui.GetStyle().ItemSpacing.X)
            {
                selectorY += TopBarHeight;
                headerHeight += TopBarHeight;
                var secondRowMin = new Vector2(barMin.X, barMin.Y + TopBarHeight);
                var secondRowMax = new Vector2(barMax.X, barMin.Y + headerHeight);
                ImGui.GetWindowDrawList().AddRectFilled(secondRowMin, secondRowMax,
                    ImGui.ColorConvertFloat4ToU32(new Vector4(0.13f, 0.13f, 0.13f, 1.0f)));
                rightAlignedX = barPadX;
            }
            ImGui.SetCursorPos(new Vector2(rightAlignedX, selectorY));
            DrawRenderModeSelector("MainHeader", renderModeWidth);

            // Advance the layout cursor to the bottom edge of the bar.
            var winPos  = ImGui.GetWindowPos();
            float barBottomLocal = (barMin.Y + headerHeight) - winPos.Y - ImGui.GetScrollY();
            ImGui.SetCursorPosY(barBottomLocal);
        }

        if (!IsPreviewViewport)
            RenderBuildModeToolbar();

        // ── 3D image child window ─────────────────────────────────────────────
        // A zero-padding child window fills the remaining area below the bar.
        // Using a child means the image's clip rect is independent of the outer
        // window's padding/tab-bar, so nothing clips the top of the 3D view.
        var imageAreaSize = ImGui.GetContentRegionAvail();
        if (_buildMode && !IsPreviewViewport && imageAreaSize.X > 4f && imageAreaSize.Y > 0f)
        {
            float spacing = ImGui.GetStyle().ItemSpacing.X;
            float inventoryWidth = MathF.Min(250f * UiTheme.Scale, (imageAreaSize.X - spacing) * 0.4f);
            if (inventoryWidth >= 1f)
            {
                RenderBuildInventory(new Vector2(inventoryWidth, imageAreaSize.Y));
                ImGui.SameLine();
                imageAreaSize = ImGui.GetContentRegionAvail();
            }
        }
        if (imageAreaSize.X < 1) imageAreaSize.X = 1;
        if (imageAreaSize.Y < 1) imageAreaSize.Y = 1;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.BeginChild("##vpImage", imageAreaSize, ImGuiChildFlags.None,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleVar();

        var (activeCamera, activeCamObj) = GetActiveRenderCamera();
        Mesh.WaterSurface = PropertiesPanel?.GetWaterSurface() ?? WaterSurfaceSettings.Default;
        string? openGlSceneReason = VeldridContext.SceneRenderer is { } preparing && !NativeMaterialsReady(preparing, wait: false)
            ? preparing.MaterialFailure ?? "Preparing native material shaders"
            : null;
        if (openGlSceneReason != null)
        {
            UiText.Disabled($"Lantern (OpenGL) | {openGlSceneReason}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Graph, reflection, refraction and fog materials compile once per machine; OpenGL draws the scene meanwhile.");
        }
        else if (VeldridContext.SceneRenderer != null)
        {
            UiText.Disabled($"Lantern ({VeldridContext.GraphicsDevice!.BackendType}) | {(VeldridContext.Presenter == null ? "OpenGL bridge" : "native presentation")}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Veldrid draws the scene, camera feeds, previews and exports on the selected device.");
        }

        var size = ImGui.GetContentRegionAvail();
        if (size.X < 1) size.X = 1;
        if (size.Y < 1) size.Y = 1;

        uint w = (uint)size.X;
        uint h = (uint)size.Y;

        // ── Resize FBO when panel changes size ────────────────────────────────
        if (w != _viewportWidth || h != _viewportHeight)
            ResizeFramebuffer(w, h);

        // Capture image rect before the Image call so HandleCameraInput and the
        // pick pass both have the correct sub-window coordinates.
        var imageMin  = ImGui.GetCursorScreenPos();
        var imageSize = size;

        // The active camera (work camera or a spawned camera) drives both input and
        // rendering so controls always affect what is being viewed.
        EnsureColorManagementTargets(false, w, h, ResolveColorManagementSettings(PropertiesPanel, activeCamObj).Enabled &&
            _viewportRenderMode == ViewportRenderMode.Rendered && _renderedPassMode == RenderedPassMode.Combined);

        // ── Camera orbit/pan input ─────────────────────────────────────────────
        // A child window stays above the image and is submitted before scene input.
        if (!_buildMode)
            HandleGizmoModeShortcuts(_input, ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows));
        bool transformToolbarHovered = !_buildMode && RenderTransformToolbar(imageMin, imageSize);
        var nativeScene = openGlSceneReason == null ? VeldridContext.SceneRenderer : null;
        HandleCameraInput(imageMin, imageSize, activeCamera, activeCamObj, transformToolbarHovered, nativeScene);

        Mesh.DeltaTime = ImGui.GetIO().DeltaTime;
        bool timelinePlaying = Timeline.Instance?.IsPlaying ?? false;
        Mesh.AnimatedTextureTimelineTimeSeconds = (Timeline.Instance?.CurrentFrame ?? 0) /
            (double)MathF.Max(1f, Timeline.Instance?.Framerate ?? 30f);
        Mesh.AdvanceAnimatedTextures = timelinePlaying || MainWindow.IsAnimationRenderExportActive;
        int textureAnimFps = Math.Clamp(PropertiesPanel?.TextureAnimationFps ?? 20, 1, 240);
        Mesh.AnimatedTextureSpeedScale = textureAnimFps / 20.0;
        if (!IsPreviewViewport)
        {
            using var particleScope = FrameProfiler.Shared.Measure(ProfileStage.ParticleUpdate);
            UpdateParticleSpawners(SceneObjects, (float)Mesh.DeltaTime, timelinePlaying);
        }
        // Input and simulation can move targets. Every view must use that same updated pose.
        InverseKinematicsSolver.Evaluate(SceneObjects, Timeline.Instance?.CurrentFrame ?? 0, Timeline.Instance?.Framerate ?? 30f);
        UpdateWiggle();
        UpdateCloth();
        UpdateProceduralEffects(IsPreviewViewport ? MainViewport?.SceneObjects ?? SceneObjects : SceneObjects,
            GetTimelineEffectTimeSeconds());
        PreviewViewport?.UpdateCameraTextureFeeds();
        if (VeldridContext.SceneRenderer == null) nativeScene = null;

        // ── 3D render into FBO ────────────────────────────────────────────────
        bool renderedWithVeldrid = false;
        ulong displayTexture = _colorTex;
        _nativeThumbnailSource = null;
        if (nativeScene != null)
        {
            try
            {
                displayTexture = RenderVeldridScene(nativeScene, VeldridContext.PostProcessor!, activeCamera, activeCamObj,
                    w, h, imageMin, imageSize, VeldridContext.Presenter);
                renderedWithVeldrid = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Veldrid] Scene rendering failed: {ex}. Reverting to OpenGL.");
                _nativeThumbnailSource = null;
                VeldridContext.DisableSceneRenderer();
            }
        }

        if (!renderedWithVeldrid)
        {
            VeldridContext.SyncCameraFeedsToGl();
            // Excludes camera feeds above and the inline preview below.
            using var mainSceneScope = FrameProfiler.Shared.Measure(ProfileStage.MainScene);
            FrameProfiler.Shared.Count(ProfileCounter.MainRenderInvocations);
            Camera renderCamera;
            mat4 view, proj;
            float renderNear, renderFar;
            Frustum frustum;
            {
                using var preparationScope = FrameProfiler.Shared.Measure(ProfileStage.ScenePreparation);
                Gl.BindFramebuffer(GLEnum.Framebuffer, _fbo);
                Gl.DrawBuffer(GLEnum.ColorAttachment0);
                Gl.ReadBuffer(GLEnum.ColorAttachment0);
                Gl.Viewport(0, 0, w, h);

                Gl.Enable(GLEnum.DepthTest);
                Gl.DepthFunc(GLEnum.Less);

                Gl.Enable(GLEnum.CullFace);
                Gl.CullFace(GLEnum.Back);
                Gl.FrontFace(GLEnum.Ccw);

                float[] bg = PropertiesPanel?.BackgroundColor ?? [0.18f, 0.18f, 0.18f, 1.0f];
                if (PropertiesPanel?.TransparentBackground == true)
                    Gl.ClearColor(0f, 0f, 0f, 0f);
                else
                    Gl.ClearColor(bg[0], bg[1], bg[2], bg[3]);
                Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

                float aspect = (h > 0) ? (float)w / h : 1f;

                renderCamera = BuildPreparedCamera(activeCamera, activeCamObj);

                view = renderCamera.GetViewMatrix();
                proj = renderCamera.GetProjectionMatrix(aspect);
                renderNear = renderCamera.Near;
                renderFar = renderCamera.Far;

                RenderSky(renderCamera, w, h);
                RenderBackgroundPlane(w, h);


                // Build frustum for per-frame culling.
                frustum = Frustum.FromViewProj(proj * view);
            }

            // ── Per-frame mesh globals ─────────────────────────────────────────────
            using var evaluation = SceneObject.BeginRenderEvaluation();
            ResetModifierEvaluation();
            foreach (var root in SceneObjects)
                root.RefreshInheritedMaterials();
            Mesh.ShadowsEnabled = false;
            Mesh.ShadowMapTexture = 0;
            Mesh.ShadowLightSpaceMatrix = mat4.Identity;
            Mesh.ShadowDebugMode = 0;
            bool globalShadows = PropertiesPanel?.ShadowsEnabled ?? true;
            Mesh.DirectionalShadowEnabled = globalShadows && (Mesh.MainFillLightCastsShadows ||
                            Mesh.SunFillLightCastsShadows ||
                            Mesh.MoonFillLightCastsShadows);
            Array.Clear(Mesh.PointShadowCubeTextures, 0, Mesh.PointShadowCubeTextures.Length);

            // Rebuild the full scene light list every frame so that moved / deleted
            // lights are always up-to-date. This is the unfiltered candidate list;
            // Mesh.PointLights (what the shader actually reads) is repopulated per
            // mesh by SelectPointLightsForMesh just before each draw call.
            Dictionary<LightSceneObject, int> pointShadowIndices = new();
            _cachedAllPointLights.Clear();
            vec3 camPos = renderCamera.Position;

            SceneRenderMode renderMode = _viewportRenderMode == ViewportRenderMode.Rendered
                ? SceneRenderMode.Rendered
                : SceneRenderMode.Unrendered;
            SceneRenderMode rasterRenderMode = renderMode;
            FillLightUniforms fillLights = CollectFillLights(SceneObjects, rasterRenderMode,
                globalShadows && rasterRenderMode == SceneRenderMode.Rendered);
            bool forceUnshaded = _viewportRenderMode == ViewportRenderMode.FlatUnshaded ||
                                 _viewportRenderMode == ViewportRenderMode.Wireframe;
            bool wireframeMode = _viewportRenderMode == ViewportRenderMode.Wireframe;
            bool useWorldGi = rasterRenderMode == SceneRenderMode.Rendered &&
                      PropertiesPanel?.IndirectLightingEnabled == true &&
                      string.Equals(PropertiesPanel.GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);
            bool useScreenSpaceGi = rasterRenderMode == SceneRenderMode.Rendered &&
                        PropertiesPanel?.IndirectLightingEnabled == true &&
                        !string.Equals(PropertiesPanel.GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);
            Mesh.IndirectWorldEnabled = useWorldGi;
            Mesh.IndirectWorldStrength = Math.Clamp(PropertiesPanel?.IndirectLightingStrength ?? 1f, 0f, 4f);
            Mesh.SssEnabled = rasterRenderMode == SceneRenderMode.Rendered && PropertiesPanel?.SubsurfaceEnabled == true;
            if (rasterRenderMode == SceneRenderMode.Rendered)
            {
                Mesh.TransparentShadowsEnabled = globalShadows && PropertiesPanel?.TransparentShadows == true;
                if (!Mesh.TransparentShadowsEnabled)
                    ReleaseTransparentShadowTargets(preview: false);
                ConfigureShadowAndSubsurfaceProperties(PropertiesPanel);
                Mesh.ShadowDebugMode = _renderedPassMode == RenderedPassMode.Shadow ? 1 : (_renderedPassMode == RenderedPassMode.SolidColors ? 2 : 0);
                if (Mesh.DirectionalShadowEnabled)
                    RenderShadowMap();
                if (globalShadows)
                    pointShadowIndices = RenderPointShadowMaps(camPos);
            }

            if (rasterRenderMode == SceneRenderMode.Rendered)
                CollectPointLights(SceneObjects, rasterRenderMode, pointShadowIndices, useScreenSpaceGi, _cachedAllPointLights);

            using var fillShadowMap = BindCustomFillShadowMap(SceneObjects, ref fillLights);

            // ── Upload scene UBO ──────────────────────────────────────────────────
            if (_sceneUBO != null)
            {
                Mesh.SceneUBO = _sceneUBO;
                float fillStrength   = Math.Clamp(Mesh.GlobalFillLightStrength, 0f, 5f);
                var   fillColor      = new vec3(
                    Math.Clamp(Mesh.GlobalFillLightColor.x, 0f, 1f),
                    Math.Clamp(Mesh.GlobalFillLightColor.y, 0f, 1f),
                    Math.Clamp(Mesh.GlobalFillLightColor.z, 0f, 1f));
                float sunStrength    = Math.Clamp(Mesh.GlobalSunFillLightStrength, 0f, 5f);
                float moonStrength   = Math.Clamp(Mesh.GlobalMoonFillLightStrength, 0f, 5f);
                float ambientStrength= Math.Clamp(Mesh.GlobalAmbientStrength, 0f, 5f);
                var   ambientColor   = new vec3(
                    Math.Clamp(Mesh.GlobalAmbientColor.x, 0f, 1f),
                    Math.Clamp(Mesh.GlobalAmbientColor.y, 0f, 1f),
                    Math.Clamp(Mesh.GlobalAmbientColor.z, 0f, 1f));

                bool mainShadows  = Mesh.MainFillLightCastsShadows && !Mesh.SunFillLightCastsShadows && !Mesh.MoonFillLightCastsShadows;
                bool sunShadows   = Mesh.SunFillLightCastsShadows && !Mesh.MoonFillLightCastsShadows;
                bool moonShadows  = Mesh.MoonFillLightCastsShadows;

                _sceneUBO.Upload(
                    Mesh.ShadowLightSpaceMatrix,
                    ambientColor * ambientStrength,
                    new vec3(1f, 1f, 1f).Normalized,
                    fillColor * fillStrength,
                    Mesh.GlobalSunFillLightDirection,
                    Mesh.GlobalSunFillLightColor * sunStrength,
                    Mesh.GlobalMoonFillLightDirection,
                    Mesh.GlobalMoonFillLightColor * moonStrength,
                    Mesh.ShadowDebugMode,
                    mainShadows,
                    sunShadows,
                    moonShadows,
                    fillLights);
            }

            // ── Ground plane ──────────────────────────────────────────────────────
            bool outlineNormals = renderMode == SceneRenderMode.Rendered &&
                _renderedPassMode == RenderedPassMode.Combined && NeedsOutlineNormals(activeCamObj);
            bool reflectionNormals = !forceUnshaded && NeedsReflectionNormals(PropertiesPanel, SceneObjects);
            SetGiDrawBuffers(useScreenSpaceGi && _renderedPassMode == RenderedPassMode.Combined,
                clear: true, outlineNormals: outlineNormals || reflectionNormals);
            if (wireframeMode)
                Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Line);

            if (_groundPlane != null && GroundPlaneVisible)
            {
                using var drawScope = FrameProfiler.Shared.Measure(ProfileStage.SceneDraw);
                SelectPointLightsForMesh(vec3.Zero, _cachedAllPointLights);
                RenderMeshWithModeOverride(_groundPlane, _groundPlaneModel, view, proj, forceUnshaded);
            }

            // ── Scene objects ─────────────────────────────────────────────────────
            // Collect parts for stable render-depth ordering, optionally splitting AO participants.
            {
                using var collectionScope = FrameProfiler.Shared.Measure(ProfileStage.SceneCollection);
                _cachedRenderItems.Clear();
                _cachedRenderItemsNoAo.Clear();
                _cachedOverlays.Clear();

                CollectRenderPairs(SceneObjects, camPos, rasterRenderMode, frustum, _cachedRenderItems, _cachedRenderItemsNoAo, _cachedOverlays);
            }

            bool splitAoObjects = rasterRenderMode == SceneRenderMode.Rendered &&
                                  _ambientOcclusionShader != null &&
                                  PropertiesPanel?.AmbientOcclusionEnabled == true;

            if (splitAoObjects)
            {
                RenderDepthOrdered(view, proj, _cachedRenderItems, _cachedAllPointLights, forceUnshaded, translucentOnly: false,
                    reflectionNormals: reflectionNormals);
            }
            else
            {
                _cachedRenderItems.AddRange(_cachedRenderItemsNoAo);
                RenderDepthOrdered(view, proj, _cachedRenderItems, _cachedAllPointLights, forceUnshaded,
                    reflectionNormals: reflectionNormals);
            }
            if (wireframeMode)
                Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Fill);

            SetGiDrawBuffers(false);
            if (rasterRenderMode == SceneRenderMode.Rendered)
                RenderAmbientOcclusion(_fbo, _depthTex, w, h, renderNear, renderFar, PropertiesPanel, _renderedPassMode);

            if (splitAoObjects && _renderedPassMode != RenderedPassMode.AmbientOcclusion)
            {
                SetGiDrawBuffers(useScreenSpaceGi && _renderedPassMode == RenderedPassMode.Combined,
                    outlineNormals: outlineNormals || reflectionNormals);
                RenderDepthOrdered(view, proj, _cachedRenderItemsNoAo, _cachedAllPointLights, forceUnshaded, translucentOnly: false,
                    reflectionNormals: reflectionNormals);
                SetGiDrawBuffers(false);
                _cachedRenderItems.AddRange(_cachedRenderItemsNoAo);
                if (wireframeMode)
                    Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Line);
                RenderDepthOrdered(view, proj, _cachedRenderItems, _cachedAllPointLights, forceUnshaded, translucentOnly: true,
                    reflectionNormals: reflectionNormals);
                if (wireframeMode)
                    Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Fill);
            }

            ResolveSceneAlpha(_fbo, _glowFbo, _glowTex, w, h);

            if (rasterRenderMode == SceneRenderMode.Rendered)
                ApplyIndirectLightingPassGeneric(_fbo, _colorTex, _depthTex, _glowPingFbo,
                    w, h, _giAlbedoTex, _giRadianceTex, proj, PropertiesPanel, _renderedPassMode);

            PrepareLensDirt(renderMode == SceneRenderMode.Rendered && _renderedPassMode == RenderedPassMode.Combined
                ? activeCamObj : null, w, h);
            if (renderMode == SceneRenderMode.Rendered)
                ApplyGlowPassGeneric(_fbo, _colorTex, _glowFbo, _glowTex, _glowPingFbo, _glowPingTex, w, h, PropertiesPanel, _renderedPassMode);

            ResolveDepthOfFieldFocus(_fbo, w, h, renderNear, renderFar, activeCamObj);
            if (renderMode == SceneRenderMode.Rendered && _renderedPassMode == RenderedPassMode.Combined)
            {
                ApplyMotionBlurPass(_fbo, _colorTex, _depthTex, _glowFbo, _glowTex, w, h,
                    renderCamera, activeCamObj);
                ApplyOutlinePass(_fbo, _depthTex, _outlineNormalTex, _glowFbo, _glowTex,
                    w, h, renderNear, renderFar, activeCamObj);
                ApplyDepthOfFieldPass(_fbo, _colorTex, _depthTex, _glowFbo, _glowTex, w, h, renderNear, renderFar, activeCamObj);
                ApplyBloomPass(_fbo, _colorTex, _glowFbo, _glowTex, _glowPingFbo, _glowPingTex, w, h, activeCamObj);
                ApplyLensDirtPass(_fbo, _colorTex, _glowFbo, _glowTex, _glowPingFbo, _glowPingTex, w, h, activeCamObj);
                ApplyColorManagementPass(_fbo, _glowFbo, _glowTex, w, h, PropertiesPanel, activeCamObj);
                ApplyColorCorrectionPass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyVignettePass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyChromaticAberrationPass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyDistortPass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyHeatDistortPass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyVhsPass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyAntiAliasingPass(_fbo, _glowFbo, _glowTex, w, h, PropertiesPanel);
                ApplyFilmGrainPass(_fbo, _colorTex, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyPixelatePass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);
                ApplyWatermarkPass(_fbo, _glowFbo, _glowTex, w, h, PropertiesPanel);
            }
            else if (_renderedPassMode == RenderedPassMode.Combined)
                ApplyCameraMaterialPass(_fbo, _glowFbo, _glowTex, w, h, activeCamObj);

            ApplyCinematicBarsPass(_fbo, w, h, activeCamObj);

            if (OverlaysEnabled)
            {
                using var overlaysScope = FrameProfiler.Shared.Measure(ProfileStage.Overlays);
                // ── Object-mesh overlays (e.g. camera icon) ───────────────────────────
                // Rendered with depth-test off so they always appear on top.
                // Mesh.Render() handles the DepthTestDisabled / Unlit flags internally.
                foreach (var (model, mesh) in _cachedOverlays)
                {
                    SelectPointLightsForMesh(new vec3(model.m30, model.m31, model.m32), _cachedAllPointLights);
                    mesh.Render(model, view, proj);
                }

                // ── Light billboards (glow icon + ray — kept from original system) ──────
                // Drawn after transparent geometry, before the selection outline so
                // selected lights still receive the orange Sobel outline.
                RenderLightBillboards(view, proj);

                // Restore state that billboards may have altered.
                Gl.Enable(GLEnum.DepthTest);
                Gl.DepthFunc(GLEnum.Less);
                Gl.Enable(GLEnum.CullFace);
                Gl.CullFace(GLEnum.Back);

                // ── Bone indicators ───────────────────────────────────────────────────
                RenderBoneIndicators(view, proj);

                // ── Light wireframe gizmos (Mine-imator style) ───────────────────────
                // Bulb circle + range circle for point lights;
                // cone outline + edge lines + base ring for spot lights.
                Gl.Enable(GLEnum.DepthTest);
                Gl.DepthFunc(GLEnum.Less);
                Gl.Enable(GLEnum.CullFace);
                Gl.CullFace(GLEnum.Back);
                RenderLightGizmos(view, proj, (int)w, (int)h, glm.Degrees(renderCamera.FovY));

                // Selected particle spawner emission bounds (wireframe box / ellipsoid).
                RenderParticleSpawnerEmissionShapes(view, proj);

                // ── Selection highlight: Sobel edge detection ─────────────────────────
                // Pass 1: stamp flat-white silhouette mask into _silhouetteFbo.
                //         No depth test → X-ray: occluded parts still contribute.
                RenderSilhouettePass(view, proj);
                // Pass 2: Sobel filter over the mask; composite edges onto _fbo.
                //         Restores depth/cull/FBO state before returning.
                RenderEdgePass();

                // ── Gizmo 3D ──────────────────────────────────────────────────────────
                Gizmo?.Render(activeCamera, view, proj, imageMin, size);
            }

            Gl.Disable(GLEnum.CullFace);
            Gl.Disable(GLEnum.DepthTest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
            Mesh.ShadowsEnabled = false;
            Mesh.ShadowMapTexture = 0;
            Mesh.ShadowLightSpaceMatrix = mat4.Identity;
            Mesh.ShadowDebugMode = 0;
            Mesh.IndirectWorldEnabled = false;
            Array.Clear(Mesh.PointShadowCubeTextures, 0, Mesh.PointShadowCubeTextures.Length);

            // ── Colour-pick pass (only when a click was queued this frame) ─────────
            if (!float.IsNaN(_pendingPickX))
                ExecutePendingPick(imageMin, imageSize, view, proj);
        }

        UsesOpenGlScene = !renderedWithVeldrid;

        // ── Display renderer image as ImGui image (flip V for OpenGL→ImGui convention) ────
        RenderTransparencyBackground(imageMin, imageSize);
        ImGui.Image(
            new ImTextureRef(texId: displayTexture),
            size,
            new Vector2(0, 1),
            new Vector2(1, 0));

        if (!IsPreviewViewport && !_buildMode && !transformToolbarHovered &&
            Gizmo?.Editing != true && _placeObject == null && _placeObjectOnSurface == null &&
            ContentDrawer is { } contentBrowser)
        {
            ContentBrowser.RenderAssetDropTarget(imageMin, imageSize, contentBrowser.CanSpawnAsset,
                (asset, screenPoint) =>
                {
                    Camera preparedCamera = BuildPreparedCamera(activeCamera, activeCamObj);
                    ExecuteViewportPick(w, h, preparedCamera.GetViewMatrix(),
                        preparedCamera.GetProjectionMatrix((float)w / h), SceneObjects, imageMin, imageSize,
                        screenPoint, false, renderedWithVeldrid ? nativeScene : null,
                        placeOnSurface: (position, normal) => contentBrowser.SpawnDroppedAsset(asset, position, normal));
                });
        }

        if (UseNuxTRenderer)
            DrawNuxTStatusOverlay(this, imageMin);

        RenderRuleOfThirdsOverlay(imageMin, imageSize);
        if (OverlaysEnabled)
            RenderPathOverlay(BuildPreparedCamera(activeCamera, activeCamObj), imageMin, imageSize);
        RenderClothVertexOverlay(BuildPreparedCamera(activeCamera, activeCamObj), imageMin, imageSize);
        RenderTerrainDebrisOverlay(BuildPreparedCamera(activeCamera, activeCamObj), imageMin, imageSize);
        RenderBuildCrosshair(imageMin, imageSize);

        // ── Gizmo overlay (rotation arc drawn on the ImGui draw list) ─────────
        if (OverlaysEnabled)
            Gizmo?.RenderOverlay(activeCamera, imageMin, size);

        // ── Inline preview viewport (bottom-right overlay) ──────────────────────
        if (PreviewViewport?.IsInlineVisible == true)
        {
            var spawnedCams = PreviewViewport.GetSpawnedCamerasPublic();
            PreviewViewport.RenderInline(imageMin, imageSize, spawnedCams);
        }

        // Draw after other viewport UI so the fly-speed badge stays readable.
        RenderFreeFlySpeedOverlay(imageMin, imageSize);

        // FPS badge, only in rendered (high-quality) mode, in a corner the
        // preview viewport isn't already occupying.
        if (HighQualityPreviewEnabled)
            RenderFpsOverlay(imageMin, imageSize, PickFpsCornerAvoidingPreview());

        ImGui.EndChild();
        ImGui.End();
    }

    private bool RenderTransformToolbar(Vector2 imageMin, Vector2 imageSize)
    {
        if (!OverlaysEnabled || Gizmo == null)
            return false;

        float scale = UiTheme.Scale;
        float buttonSize = 28f * scale;
        float padding = 4f * scale;
        float spacing = 2f * scale;
        var toolbarSize = new Vector2(buttonSize + padding * 2f,
            buttonSize * 6f + spacing * 5f + padding * 2f);
        var toolbarMin = imageMin + new Vector2(8f * scale);
        if (PreviewViewport is { IsInlineVisible: true, InlineCorner: Corner.TopLeft or Corner.BottomLeft })
            toolbarMin.X = imageMin.X + imageSize.X - toolbarSize.X - 8f * scale;
        if (imageSize.X < toolbarSize.X + 16f * scale || imageSize.Y < toolbarSize.Y + 16f * scale)
            return false;

        bool hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) &&
                       ImGui.IsMouseHoveringRect(toolbarMin, toolbarMin + toolbarSize);
        var cursor = ImGui.GetCursorScreenPos();
        var accent = GetAccentColorFromPreferences();
        ImGui.SetCursorScreenPos(toolbarMin);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padding));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(spacing));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 3f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 2f * scale);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.13f, 0.13f, 0.13f, 0.94f));
        if (ImGui.BeginChild("##vpTransformToolbar", toolbarSize, ImGuiChildFlags.AlwaysUseWindowPadding,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.GetWindowDrawList().AddRectFilled(toolbarMin, toolbarMin + toolbarSize,
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.055f, 0.055f, 0.055f, 0.96f)), 5f * scale);
            ImGui.BeginDisabled(Gizmo.Editing || _input.HasLeftPressCapture || _input.IsDragging ||
                                _input.IsPanning || _input.IsFreeFlyActive);
            DrawMode(Gizmo3D.ToolMode.Move, ViewportIcons.Position, "text.common.position", "toggleGizmoMove");
            DrawMode(Gizmo3D.ToolMode.Rotate, ViewportIcons.Rotation, "text.common.rotation", "toggleGizmoRotate");
            DrawMode(Gizmo3D.ToolMode.Bend, ViewportIcons.Bend, "text.panel.timeline.bend", "toggleGizmoBend");
            DrawMode(Gizmo3D.ToolMode.Scale, ViewportIcons.Scale, "text.common.scale", "toggleGizmoScale");
            bool localSpace = Gizmo.UseLocalSpace;
            if (DrawToggle("vpTransformSpace", localSpace ? ViewportIcons.LocalSpace : ViewportIcons.GlobalSpace,
                    localSpace ? "text.panel.viewport.gizmo_local_space" : "text.panel.viewport.gizmo_global_space",
                    "toggleGizmoSpace", localSpace))
                Gizmo.UseLocalSpace = !localSpace;
            if (DrawToggle("vpSnap", ViewportIcons.Magnet, "text.snap.toggle", "toggleSnapping",
                    Gizmo.SnapSettings.Enabled, "text.snap.settings_hint"))
            {
                Gizmo.SnapSettings.Enabled = !Gizmo.SnapSettings.Enabled;
                PreferencesPanel?.SavePreferences();
            }
            if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                ImGui.OpenPopup("vpSnapSettingsPopup");
            RenderSnapSettings();
            hovered |= ImGui.IsPopupOpen("vpSnapSettingsPopup");
            ImGui.EndDisabled();
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(4);
        ImGui.SetCursorScreenPos(cursor);
        return hovered;

        void DrawMode(Gizmo3D.ToolMode mode, uint icon, string labelKey, string bindingId)
        {
            if (DrawToggle($"vpTransform{mode}", icon, labelKey, bindingId, (Gizmo.Mode & mode) != 0))
                Gizmo.Mode ^= mode;
        }

        bool DrawToggle(string id, uint icon, string labelKey, string bindingId, bool enabled,
            string? tooltipHintKey = null)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, enabled
                ? accent with { W = 0.35f } : new Vector4(1f, 1f, 1f, 0.04f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, accent with { W = 0.55f });
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, accent with { W = 0.8f });
            ImGui.PushStyleColor(ImGuiCol.Text, enabled
                ? accent with { W = 1f } : new Vector4(0.6f, 0.6f, 0.6f, 1f));
            string label = Localization.T(labelKey);
            string tooltip = $"{label} ({Keybinds.DisplayLabel(bindingId)})";
            if (tooltipHintKey != null)
                tooltip += $"\n{Localization.T(tooltipHintKey)}";
            bool clicked = ViewportIcons.Button(id, icon, label, buttonSize,
                tooltip);
            ImGui.PopStyleColor(4);
            return clicked;
        }
    }

    private void RenderSnapSettings()
    {
        if (Gizmo == null || !ImGui.BeginPopup("vpSnapSettingsPopup")) return;
        SnapSettings settings = Gizmo.SnapSettings;
        bool changed = false;
        ImGui.TextUnformatted(Localization.T("text.snap.settings"));
        ImGui.Separator();
        foreach (var mode in Enum.GetValues<SnapMode>())
            if (ImGui.RadioButton(Localization.T($"text.snap.mode.{mode.ToString().ToLowerInvariant()}"), settings.Mode == mode))
            {
                settings.Mode = mode;
                changed = true;
            }
        if (settings.Mode == SnapMode.Geometry)
        {
            foreach (var element in Enum.GetValues<SnapElements>())
            {
                bool selected = (settings.Elements & element) != 0;
                if (ImGui.Checkbox(Localization.T($"text.snap.element.{element.ToString().ToLowerInvariant()}"), ref selected))
                {
                    if (selected) settings.Elements |= element;
                    else if ((settings.Elements & ~element) != 0) settings.Elements &= ~element;
                    changed = true;
                }
            }
            bool xray = settings.XRay, align = settings.AlignToNormal;
            if (ImGui.Checkbox(Localization.T("text.snap.xray"), ref xray))
            {
                settings.XRay = xray;
                changed = true;
            }
            if (ImGui.Checkbox(Localization.T("text.snap.align"), ref align))
            {
                settings.AlignToNormal = align;
                changed = true;
            }
            float radius = settings.PixelRadius;
            if (ImGui.SliderFloat(Localization.T("text.snap.radius"), ref radius, 4f, 64f, "%.0f px"))
            {
                settings.PixelRadius = radius;
                changed = true;
            }
        }
        ImGui.Separator();
        bool move = settings.Move, rotate = settings.Rotate, scale = settings.Scale;
        if (ImGui.Checkbox(Localization.T("text.snap.affect_move"), ref move)) { settings.Move = move; changed = true; }
        if (ImGui.Checkbox(Localization.T("text.snap.affect_rotate"), ref rotate)) { settings.Rotate = rotate; changed = true; }
        if (ImGui.Checkbox(Localization.T("text.snap.affect_scale"), ref scale)) { settings.Scale = scale; changed = true; }
        float translation = settings.TranslationStep, rotation = settings.RotationStep, scaleStep = settings.ScaleStep;
        if (Step("text.snap.translation_step", ref translation, 0.001f, 1024f)) { settings.TranslationStep = translation; changed = true; }
        if (Step("text.snap.rotation_step", ref rotation, 0.01f, 180f)) { settings.RotationStep = rotation; changed = true; }
        if (Step("text.snap.scale_step", ref scaleStep, 0.001f, 10f)) { settings.ScaleStep = scaleStep; changed = true; }
        ImGui.Separator();
        ImGui.TextUnformatted(Localization.T("text.snap.help"));
        if (changed) PreferencesPanel?.SavePreferences();
        ImGui.EndPopup();

        static bool Step(string key, ref float value, float min, float max)
        {
            ImGui.SetNextItemWidth(130f * UiTheme.Scale);
            return ImGui.DragFloat(Localization.T(key), ref value, min, min, max, "%.3f",
                ImGuiSliderFlags.AlwaysClamp);
        }
    }

    private SnapGeometry BuildSnapGeometry(Camera camera, Vector2 imageMin, Vector2 imageSize)
    {
        var owner = MainViewport ?? this;
        owner.ResetModifierEvaluation();
        var scene = new SnapGeometry(camera, imageMin, imageSize);
        foreach (var root in owner.SceneObjects)
            Collect(root, BuildBoneDictionary(root));
        scene.Build();
        return scene;

        bool Excluded(SceneObject obj)
        {
            for (SceneObject? current = obj; current != null; current = current.Parent)
                if (Gizmo?.IsSelected(current) == true) return true;
            return false;
        }

        void Collect(SceneObject obj, Dictionary<string, BoneSceneObject>? bones)
        {
            if (Excluded(obj) || !obj.GetEffectiveVisibility()) return;
            if (owner.IsObjectVisible(obj))
            {
                mat4 source = GetRenderableWorldMatrix(obj, camera.Position);
                var models = owner.GetModifiedWorldMatrices(obj, source, camera.Position).ToArray();
                foreach (mat4 delta in owner._modifierEvaluation!.GetDeltas(obj))
                    scene.AddOrigin((delta * new vec4(obj.GetWorldPosition(), 1f)).xyz);
                foreach (var mesh in obj.Visuals)
                {
                    if (mesh.PickOnly || mesh.DepthTestDisabled) continue;
                    if (mesh.IsSkinned && bones != null)
                    {
                        if (mesh.BoneNames.Any(name => bones.TryGetValue(name, out var bone) && Excluded(bone)))
                            continue;
                        UpdateBoneMatrices(mesh, source, bones);
                    }
                    var vertices = VeldridSceneRenderer.BuildVertices(mesh);
                    foreach (mat4 model in models)
                    {
                        var positions = new vec3[vertices.Length];
                        for (int i = 0; i < positions.Length; i++)
                        {
                            positions[i] = (model * new vec4(vertices[i].Position, 1f)).xyz;
                            if (mesh.WindActive)
                                positions[i] += SnapWindOffset(positions[i], vertices[i].TexCoord, mesh.WindKind);
                        }
                        scene.AddMesh(positions, mesh.Indices);
                    }
                }
            }
            foreach (var child in obj.Children) Collect(child, bones);
        }
    }

    private static vec3 SnapWindOffset(vec3 position, vec2 uv, int kind)
    {
        vec4 parameters = Mesh.Wind.Parameters;
        vec2 heading = Mesh.Wind.Heading;
        float phase = position.x * 0.73f + position.z * 0.51f;
        float flutter = MathF.Sin(phase + parameters.x) + 0.35f * MathF.Sin(phase * 2.31f - parameters.x * 1.73f);
        float gust = MathF.Sin((position.x * heading.x + position.z * heading.y) * 0.42f - parameters.z);
        if (kind == 2)
            return new vec3(0f, 0.04f * (MathF.Sin(phase * 1.7f + parameters.x) * parameters.y + gust * parameters.w), 0f);
        float weight = kind == 3 ? 1f - Math.Clamp(uv.y, 0f, 1f) : kind == 4 ? 2f - Math.Clamp(uv.y, 0f, 1f) : 1f;
        vec2 sway = new vec2(-heading.y, heading.x) * flutter * parameters.y + heading * gust * parameters.w;
        return new vec3(sway.x, 0.12f * flutter * parameters.y, sway.y) * (0.08f * weight);
    }

    public void DrawRuleOfThirdsToggle(float height = 0f)
    {
        if (!_ruleOfThirdsEnabled)
        {
            ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0.20f, 0.20f, 0.20f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.30f, 0.30f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive,  new Vector4(0.40f, 0.40f, 0.40f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.Text,          new Vector4(0.60f, 0.60f, 0.60f, 1.0f));
        }
        else
        {
            var accentColor = GetAccentColorFromPreferences();
            ImGui.PushStyleColor(ImGuiCol.Button,        accentColor with { W = 0.6f });
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, accentColor with { W = 0.8f });
            ImGui.PushStyleColor(ImGuiCol.ButtonActive,  accentColor);
            ImGui.PushStyleColor(ImGuiCol.Text,          Vector4.One);
        }

        if (ViewportIcons.Button("vpThirds", ViewportIcons.Thirds,
                Localization.T("text.panel.viewport.thirds"), height,
                Localization.T("text.panel.viewport.toggle_rule_of_thirds")))
            _ruleOfThirdsEnabled = !_ruleOfThirdsEnabled;

        ImGui.PopStyleColor(4);
    }

    public void RenderRuleOfThirdsOverlay(Vector2 imageMin, Vector2 imageSize)
    {
        if (!_ruleOfThirdsEnabled)
            return;

        var drawList = ImGui.GetWindowDrawList();
        var imageMax = imageMin + imageSize;
        uint shadowColor = ImGui.ColorConvertFloat4ToU32(new Vector4(0f, 0f, 0f, 0.65f));
        uint guideColor = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 0.7f));
        drawList.PushClipRect(imageMin, imageMax, true);
        for (int i = 1; i <= 2; i++)
        {
            float x = imageMin.X + imageSize.X * i / 3f;
            float y = imageMin.Y + imageSize.Y * i / 3f;
            var top = new Vector2(x, imageMin.Y);
            var bottom = new Vector2(x, imageMax.Y);
            var left = new Vector2(imageMin.X, y);
            var right = new Vector2(imageMax.X, y);
            // Dark backing keeps the guide visible against bright scenes.
            drawList.AddLine(top, bottom, shadowColor, 3f * UiTheme.Scale);
            drawList.AddLine(left, right, shadowColor, 3f * UiTheme.Scale);
            drawList.AddLine(top, bottom, guideColor, UiTheme.Scale);
            drawList.AddLine(left, right, guideColor, UiTheme.Scale);
        }

        drawList.PopClipRect();
    }

    private void RenderPathOverlay(Camera camera, Vector2 imageMin, Vector2 imageSize)
    {
        var draw = ImGui.GetWindowDrawList();
        mat4 vp = camera.GetProjectionMatrix(imageSize.X / imageSize.Y) * camera.GetViewMatrix();
        draw.PushClipRect(imageMin, imageMin + imageSize, true);
        DrawObjects(MainViewport?.SceneObjects ?? SceneObjects);
        draw.PopClipRect();

        bool Project(vec3 point, out Vector2 screen)
        {
            vec4 clip = vp * new vec4(point, 1f);
            screen = default;
            if (clip.w <= 0.001f || clip.z < -clip.w || clip.z > clip.w) return false;
            screen = imageMin + new Vector2((clip.x / clip.w + 1f) * 0.5f * imageSize.X,
                (1f - clip.y / clip.w) * 0.5f * imageSize.Y);
            return true;
        }
        void DrawObjects(IEnumerable<SceneObject> objects)
        {
            foreach (var obj in objects)
            {
                if (!IsObjectVisible(obj)) continue;
                if (obj is PathSceneObject path)
                {
                    var samples = path.Samples;
                    mat4 world = path.GetWorldMatrixNoPivot();
                    uint color = path.IsSelected ? 0xFF66BBFF : 0xFFBBBBBB;
                    for (int i = 0; i < samples.Count - 1; i++)
                    {
                        vec3 a = (world * new vec4(samples[i].Position, 1f)).xyz;
                        vec3 b = (world * new vec4(samples[i + 1].Position, 1f)).xyz;
                        if (Project(a, out var start) && Project(b, out var end))
                            draw.AddLine(start, end, color, 2f * UiTheme.Scale);
                    }
                }
                if (obj is PathPointSceneObject && Project(obj.GetWorldPosition(), out var position))
                    draw.AddCircleFilled(position, (obj.IsSelected ? 6f : 4f) * UiTheme.Scale,
                        obj.IsSelected ? 0xFF66BBFF : 0xFFFFFFFF);
                DrawObjects(obj.Children);
            }
        }
    }

    private static bool NeedsReflectionNormals(PropertiesPanel? settings, List<SceneObject> objects) =>
        settings?.ReflectionBounces > 1 && objects.Any(HasReflectiveMesh);

    private static bool HasReflectiveMesh(SceneObject obj) =>
        obj.Visuals.Any(mesh => mesh.UsesScreenSpaceReflections) || obj.GetChildrenObjects().Any(HasReflectiveMesh);

    /// <summary>
    /// Whether the native renderer has the shader variant of every graph, reflection, refraction and fog material in the
    /// scene. Missing variants start compiling in the background; <paramref name="wait"/> finishes them first.
    /// </summary>
    internal bool NativeMaterialsReady(VeldridSceneRenderer renderer, bool wait)
    {
        bool ready = true;
        void Visit(IEnumerable<SceneObject> objects)
        {
            foreach (var obj in objects)
            {
                foreach (var mesh in obj.Visuals)
                    ready &= renderer.PrepareMaterial(mesh, wait);
                Visit(obj.GetChildrenObjects());
            }
        }
        Visit(SceneObjects);
        return ready;
    }

    /// <summary>
    /// Draws the sky and then the background image into the Veldrid scene before any geometry. Both follow the same
    /// conditions and settings as <c>RenderSky</c> and <c>RenderBackgroundPlane</c>; neither touches the depth buffer.
    /// </summary>
    private void DrawVeldridBackdrop(VeldridSceneRenderer renderer, VeldridPostProcessor processor, Camera camera,
        (vec3 Sun, vec3 Moon, vec3 Fog) environment, uint width, uint height)
    {
        var p = PropertiesPanel;
        if (p == null || p.TransparentBackground) return;
        var nearest = processor.GetSampler(Veldrid.SamplerFilter.MinPoint_MagPoint_MipPoint,
            Veldrid.SamplerAddressMode.Clamp, Veldrid.SamplerAddressMode.Clamp);

        if (p.UseSky)
        {
            ReloadSkyTextures();
            bool texturedSky = p.SkyMode is "sphere" or "box";
            if (!texturedSky || _environmentTexture != 0)
            {
                mat4 cameraWorld = camera.GetViewMatrix().Inverse;
                vec3 forward = (cameraWorld * new vec4(0f, 0f, -1f, 0f)).xyz.Normalized;
                vec3 right = (cameraWorld * new vec4(1f, 0f, 0f, 0f)).xyz.Normalized;
                vec3 up = (cameraWorld * new vec4(0f, 1f, 0f, 0f)).xyz.Normalized;
                static vec3 Color(float[] value) => new(value[0], value[1], value[2]);
                float animationSeconds = (Timeline.Instance?.CurrentFrame ?? 0) / (float)Math.Max(1, p.GetFramerate());
                var sky = processor.GetPass("sky.frag", "sky.vert", VeldridPostProcessor.QuadPositionLayout);
                sky.Set("uSkyMode", p.SkyMode == "sphere" ? 1 : p.SkyMode == "box" ? 2 : 0);
                sky.Set("uSkyboxMapped", p.SkyboxMapped);
                sky.Set("uSkyRotation", Color(p.SkyRotation));
                sky.Set("uCameraForward", forward);
                sky.Set("uCameraRight", right);
                sky.Set("uCameraUp", up);
                sky.Set("uCameraPosition", camera.Position);
                sky.Set("uTanHalfFov", MathF.Tan(camera.FovY * 0.5f));
                sky.Set("uAspect", height > 0 ? (float)width / height : 1f);
                sky.Set("uCameraNear", camera.Near);
                sky.Set("uCameraFar", camera.Far);
                sky.Set("uHorizonDay", Color(p.SkyHorizonDay));
                sky.Set("uZenithDay", Color(p.SkyZenithDay));
                sky.Set("uHorizonSunset", Color(p.SkyHorizonSunset));
                sky.Set("uZenithSunset", Color(p.SkyZenithSunset));
                sky.Set("uHorizonNight", Color(p.SkyHorizonNight));
                sky.Set("uZenithNight", Color(p.SkyZenithNight));
                sky.Set("uCloudColor", Color(p.CloudColor));
                sky.Set("uNightCloudColor", Color(p.NightCloudColor));
                sky.Set("uCloudMode", !p.CloudsVisible ? -1 : p.CloudRenderMode == "story" ? 1 : p.CloudRenderMode == "flat" ? 2 : 0);
                sky.Set("uCloudOffset", new vec2(p.CloudOffset[0] + p.CloudSpeed * animationSeconds, p.CloudOffset[1]));
                sky.Set("uCloudHeight", p.CloudHeight);
                sky.Set("uCloudBlockSize", p.CloudBlockSize);
                sky.Set("uCloudThickness", p.CloudThickness);
                sky.Set("uSunDirection", environment.Sun);
                sky.Set("uMoonDirection", environment.Moon);
                sky.Set("uSunSize", p.SunSize);
                sky.Set("uMoonSize", p.MoonSize);
                sky.Set("uMoonPhase", p.MoonPhase);
                sky.Set("uMoonAtlasEnabled", _moonTextureIsAtlas);
                sky.Set("uTwilight", p.Twilight);
                sky.Set("uShowStars", p.ShowStars);
                sky.Set("uStarDensity", p.StarDensity);
                sky.Set("uStarBrightness", p.StarBrightness);
                sky.Set("uStarTwinkleSpeed", p.StarTwinkleSpeed);
                sky.Set("uStarColor", Color(p.StarColor));
                sky.Set("uTime", animationSeconds);
                sky.Set("uFogEnabled", p.FogEnabled && p.SkyFog);
                sky.Set("uFogColor", environment.Fog);
                uint moonTexture = GetMoonTextureForPhase(p.MoonPhase);
                sky.SetTexture("uSunTex", renderer.ImportPersistentTexture("sky.sun", _sunTexture, _skyTextureRevision).TextureView, nearest);
                sky.SetTexture("uMoonTex", renderer.ImportPersistentTexture($"sky.moon.{moonTexture}", moonTexture, _skyTextureRevision).TextureView, nearest);
                sky.SetTexture("uCloudTex", renderer.ImportPersistentTexture("sky.cloud", _cloudTexture, _skyTextureRevision).TextureView,
                    processor.GetSampler(Veldrid.SamplerFilter.MinPoint_MagPoint_MipPoint,
                        Veldrid.SamplerAddressMode.Wrap, Veldrid.SamplerAddressMode.Wrap));
                sky.SetTexture("uEnvironmentTex", renderer.ImportPersistentTexture("sky.environment", _environmentTexture, _skyTextureRevision).TextureView,
                    processor.GetSampler(Veldrid.SamplerFilter.MinLinear_MagLinear_MipPoint,
                        p.SkyMode == "sphere" ? Veldrid.SamplerAddressMode.Wrap : Veldrid.SamplerAddressMode.Clamp,
                        Veldrid.SamplerAddressMode.Clamp));
                renderer.DrawBackdrop(sky, VeldridFullscreenPass.BlendMode.Opaque, processor.BackdropQuad, 6,
                    depthWrite: true);
            }
        }

        if (_backgroundTexture != 0)
        {
            var image = processor.GetPass("background.frag", "background.vert", VeldridPostProcessor.QuadPositionUvLayout);
            image.Set("uMode", _backgroundRenderMode);
            image.Set("uUserScale", _backgroundUserScale);
            image.Set("uUserRotationRadians", _backgroundRotationRadians);
            image.Set("uUserOffset", new vec2(_backgroundUserOffset.X, _backgroundUserOffset.Y));
            image.Set("uViewportSize", new vec2(width, height));
            image.Set("uImageSize", new vec2(_backgroundImageWidth, _backgroundImageHeight));
            image.SetTexture("uBackgroundTex",
                renderer.ImportPersistentTexture("background", _backgroundTexture, _backgroundTextureRevision).TextureView,
                processor.LinearClamp);
            renderer.DrawBackdrop(image, VeldridFullscreenPass.BlendMode.Alpha, processor.BackdropQuad, 6);
        }
    }

    private static bool IsWatermarkActive(PropertiesPanel? settings) =>
        settings?.WatermarkEnabled == true && !string.IsNullOrWhiteSpace(settings.WatermarkImagePath) &&
        settings.WatermarkOpacity > 0f;

    private Camera? SampleMotionBlurCamera(CameraSceneObject? camera)
    {
        var timeline = Timeline.Instance;
        if (camera == null || timeline == null || !camera.Effects.Any(effect => effect.Enabled &&
                effect.Type == CameraEffectType.MotionBlur && float.IsFinite(effect.MotionBlur.ShutterAngle) &&
                effect.MotionBlur.ShutterAngle > 0f))
            return null;

        bool followsSelectedCamera = ReferenceEquals(GetActiveRenderCamera().sceneObj, camera);
        Func<CameraSceneObject?> resolveCamera = followsSelectedCamera
            ? () => GetActiveRenderCamera().sceneObj
            : () => camera;
        return timeline.SampleMotionBlurCamera(camera, MainViewport?.SceneObjects ?? SceneObjects,
            resolveCamera, sampled => BuildPreparedCamera(sampled.ViewCamera, sampled));
    }

    /// <summary>
    /// Camera effects that run natively on Veldrid, in the order the OpenGL path applies them.
    /// <paramref name="openGlTail"/> is true only when the configured watermark image could not be
    /// imported; in that case the watermark and cinematic bars remain on OpenGL.
    /// </summary>
    private List<IVeldridPostEffect> BuildVeldridEffects(CameraSceneObject? camera, Camera sceneCamera,
        VeldridSceneRenderer renderer, uint width, uint height, bool renderedCombined, bool combined,
        VeldridSceneRenderer.View view, Camera? previousMotionCamera, out bool openGlTail)
    {
        var effects = new List<IVeldridPostEffect>();
        if (TransparentBackground)
            effects.Add(VeldridCameraEffects.AlphaResolve());
        bool feed = view == VeldridSceneRenderer.View.Feed;
        if (renderedCombined || (feed && combined))
        {
            if (renderedCombined && (feed || !UseNuxTRenderer) && ScreenSpaceGiSettings.From(PropertiesPanel) is { } gi)
                effects.Add(new VeldridSceneEffects.IndirectLighting(gi, sceneCamera.GetProjectionMatrix((float)width / height)));
            bool bloomActive = camera?.Effects.Any(effect => effect.Enabled && effect.Type == CameraEffectType.Bloom &&
                effect.Bloom.Intensity != 0f) == true;
            bool glowActive = PropertiesPanel is { GlowEnabled: true } &&
                Math.Clamp(PropertiesPanel.GlowStrength, 0f, 2f) > 0f && Math.Clamp(PropertiesPanel.GlowSize, 0f, 20f) > 0f;
            var dirtEffects = camera?.Effects.Where(effect => effect.Enabled && effect.Type == CameraEffectType.LensDirt &&
                !string.IsNullOrEmpty(effect.LensDirt.TexturePath) && effect.LensDirt.Intensity > 0f &&
                (effect.LensDirt.AffectedByBloom || effect.LensDirt.AffectedByGlow)).ToArray() ?? [];
            bool captureGlow = glowActive && dirtEffects.Any(effect => effect.LensDirt.AffectedByGlow);
            bool captureBloom = bloomActive && dirtEffects.Any(effect => effect.LensDirt.AffectedByBloom);
            if ((renderedCombined || captureGlow) && VeldridCameraEffects.Glow(PropertiesPanel, captureGlow, renderedCombined) is { } glow)
                effects.Add(glow);
            if (previousMotionCamera != null)
                effects.AddRange(VeldridCameraEffects.MotionBlur(camera, sceneCamera, previousMotionCamera,
                    (float)width / height));
            effects.AddRange(VeldridCameraEffects.Outline(camera, sceneCamera.Near, sceneCamera.Far));
            effects.AddRange(VeldridCameraEffects.DepthOfField(camera, sceneCamera.Near, sceneCamera.Far));
            effects.AddRange(VeldridCameraEffects.Bloom(camera, TransparentBackground, captureBloom));
            float glowStrength = glowActive ? Math.Clamp(PropertiesPanel!.GlowStrength, 0f, 2f) : 0f;
            foreach (var effect in dirtEffects)
            {
                var settings = effect.LensDirt;
                uint dirtTexture = camera!.LoadTexture(settings.TexturePath);
                if (dirtTexture == 0)
                {
                    Console.Error.WriteLine($"Could not load lens dirt texture '{settings.TexturePath}'.");
                    continue;
                }
                var dirt = renderer.ImportPersistentTexture($"lens-dirt:{dirtTexture}", dirtTexture, 0);
                bool useBloom = settings.AffectedByBloom && bloomActive;
                bool useGlow = settings.AffectedByGlow && glowActive;
                effects.Add(VeldridCameraEffects.LensDirt(settings, dirt, glowStrength, TransparentBackground,
                    useBloom, useGlow));
            }
            var colorManagement = ResolveColorManagementSettings(PropertiesPanel, camera);
            if (VeldridCameraEffects.ColorManagement(colorManagement.Enabled, colorManagement.ToneMapper,
                    colorManagement.Exposure, colorManagement.Gamma, colorManagement.Look) is { } toneMap)
                effects.Add(toneMap);
            else if (UseNuxTRenderer && view != VeldridSceneRenderer.View.Feed)
                effects.Add(VeldridCameraEffects.NuxTOutputTransform());
            effects.AddRange(VeldridCameraEffects.ColorCorrection(camera));
            effects.AddRange(VeldridCameraEffects.Vignette(camera));
            effects.AddRange(VeldridCameraEffects.ChromaticAberration(camera));
            effects.AddRange(VeldridCameraEffects.Distort(camera));
            effects.AddRange(VeldridCameraEffects.HeatDistort(camera, GetTimelineEffectTimeSeconds()));
            effects.AddRange(VeldridCameraEffects.Vhs(camera, GetTimelineEffectTimeSeconds()));
            if (PropertiesPanel is { } panel && VeldridCameraEffects.AntiAliasing(panel.AntiAliasingEnabled,
                    panel.AntiAliasingSubpixel, panel.AntiAliasingEdgeThreshold, panel.AntiAliasingMinimumThreshold) is { } antiAliasing)
                effects.Add(antiAliasing);
            if (VeldridCameraEffects.FilmGrain(camera, Timeline.Instance?.CurrentFrame ?? 0) is { } grain)
                effects.Add(grain);
            effects.AddRange(VeldridCameraEffects.Pixelate(camera));
        }
        else if (combined)
            effects.AddRange(VeldridCameraEffects.CameraMaterial(camera));
        openGlTail = false;
        bool watermarkLast = view is VeldridSceneRenderer.View.Preview or VeldridSceneRenderer.View.Export;
        if (watermarkLast)
            effects.AddRange(VeldridCameraEffects.CinematicBars(camera));
        if (!feed && (renderedCombined || view == VeldridSceneRenderer.View.Export) && IsWatermarkActive(PropertiesPanel))
        {
            string path = ProjectManager.Instance.ResolveAssetPath(PropertiesPanel!.WatermarkImagePath);
            uint texture = MineImatorLoader.Instance.LoadTextureFromFile(path, flipVertically: true);
            if (texture != 0)
            {
                var image = renderer.ImportPersistentTexture("watermark", texture, 0);
                float scale = Math.Clamp(PropertiesPanel.WatermarkScale, 0.01f, 20f);
                float padding = Math.Clamp(PropertiesPanel.WatermarkPadding, 0f, 100000f);
                effects.Add(VeldridCameraEffects.Watermark(image, width, height, scale, padding,
                    PropertiesPanel.WatermarkHorizontalAlignment, PropertiesPanel.WatermarkVerticalAlignment,
                    PropertiesPanel.WatermarkOpacity));
            }
            else
            {
                Console.Error.WriteLine($"Could not load watermark image '{path}'.");
                openGlTail = true;
            }
        }
        if (!openGlTail && !watermarkLast)
            effects.AddRange(VeldridCameraEffects.CinematicBars(camera));
        return effects;
    }

    internal ulong RenderVeldridScene(
        VeldridSceneRenderer renderer, VeldridPostProcessor processor, Camera activeCamera, CameraSceneObject? activeCamObj,
        uint width, uint height, Vector2 imageMin, Vector2 imageSize, VeldridImGuiRenderer? presenter = null,
        Viewport? cameraViewport = null, VeldridTextureAssets.CameraFeed? feed = null, bool highQuality = false,
        bool export = false, bool progressiveExport = false, bool nativeOnly = false)
    {
        var output = cameraViewport ?? this;
        var destination = export ? VeldridSceneRenderer.View.Export : cameraViewport == null ? VeldridSceneRenderer.View.Main :
            feed == null ? VeldridSceneRenderer.View.Preview : VeldridSceneRenderer.View.Feed;
        using var sceneScope = FrameProfiler.Shared.Measure(cameraViewport == null ? ProfileStage.MainScene :
            feed == null ? ProfileStage.PreviewScene : ProfileStage.CameraFeeds);
        if (feed == null) FrameProfiler.Shared.Count(cameraViewport == null ? ProfileCounter.MainRenderInvocations : ProfileCounter.PreviewRenderInvocations);
        var mode = highQuality ? ViewportRenderMode.Rendered : output._viewportRenderMode;
        var pass = highQuality ? RenderedPassMode.Combined : output._renderedPassMode;
        bool interactive = !export && feed == null;
        bool overlays = interactive && output.OverlaysEnabled;
        Camera camera = BuildPreparedCamera(activeCamera, activeCamObj);
        var environment = PrepareSceneEnvironment(camera);
        mat4 view = camera.GetViewMatrix();
        mat4 projection = camera.GetProjectionMatrix((float)width / height);
        var frustum = Frustum.FromViewProj(projection * view);
        float[] background = PropertiesPanel?.BackgroundColor ?? [0.18f, 0.18f, 0.18f, 1f];
        bool wireframe = mode == ViewportRenderMode.Wireframe;
        bool forceUnshaded = wireframe || mode == ViewportRenderMode.FlatUnshaded;
        SceneRenderMode renderMode = mode == ViewportRenderMode.Rendered
            ? SceneRenderMode.Rendered : SceneRenderMode.Unrendered;

        Mesh.DeltaTime = ImGui.GetIO().DeltaTime;
        bool timelinePlaying = Timeline.Instance?.IsPlaying ?? false;
        Mesh.AnimatedTextureTimelineTimeSeconds = (Timeline.Instance?.CurrentFrame ?? 0) /
            (double)MathF.Max(1f, Timeline.Instance?.Framerate ?? 30f);
        Mesh.AdvanceAnimatedTextures = timelinePlaying || MainWindow.IsAnimationRenderExportActive;
        Mesh.AnimatedTextureSpeedScale = Math.Clamp(PropertiesPanel?.TextureAnimationFps ?? 20, 1, 240) / 20.0;
        using var evaluation = SceneObject.BeginRenderEvaluation();
        ResetModifierEvaluation();
        foreach (var root in SceneObjects)
            root.RefreshInheritedMaterials();

        _cachedRenderItems.Clear();
        _cachedRenderItemsNoAo.Clear();
        _cachedOverlays.Clear();
        bool renderedCombined = renderMode == SceneRenderMode.Rendered && pass == RenderedPassMode.Combined;
        bool trace = feed == null && ShouldUseNuxTRasterFallback(UseNuxTRenderer,
            renderMode == SceneRenderMode.Rendered, pass == RenderedPassMode.Combined);
        if (trace) renderMode = SceneRenderMode.Unrendered;
        bool rendered = renderMode == SceneRenderMode.Rendered;
        bool screenSpaceGi = rendered && ScreenSpaceGiSettings.Enabled(PropertiesPanel);
        Mesh.IndirectWorldEnabled = rendered && PropertiesPanel?.IndirectLightingEnabled == true && !screenSpaceGi;
        Mesh.IndirectWorldStrength = Math.Clamp(PropertiesPanel?.IndirectLightingStrength ?? 1f, 0f, 4f);
        Mesh.ShadowDebugMode = !rendered ? 0 : pass switch
        {
            RenderedPassMode.Shadow => 1,
            RenderedPassMode.SolidColors => 2,
            _ => 0
        };
        bool shadows = rendered && (PropertiesPanel?.ShadowsEnabled ?? true);
        Mesh.SssEnabled = rendered && PropertiesPanel?.SubsurfaceEnabled == true;
        if (rendered) ConfigureShadowAndSubsurfaceProperties(PropertiesPanel);
        Dictionary<LightSceneObject, int> shadowIndices = new();
        var fills = CollectFillLights(SceneObjects, renderMode, shadows);

        bool combinedPass = pass == RenderedPassMode.Combined;
        using (FrameProfiler.Shared.Measure(ProfileStage.SceneCollection))
            CollectRenderPairs(SceneObjects, camera.Position, renderMode, frustum,
                _cachedRenderItems, _cachedRenderItemsNoAo, _cachedOverlays);
        bool needsAuxiliaryAttachments = rendered || !forceUnshaded &&
            (_cachedRenderItems.Any(item => item.mesh.UsesScreenSpaceOptics) ||
             _cachedRenderItemsNoAo.Any(item => item.mesh.UsesScreenSpaceOptics)) ||
            activeCamObj?.Effects.Any(effect => effect.Enabled && effect.Type == CameraEffectType.Outline) == true;
        renderer.BeginFrame(destination, width, height, view, projection,
            PropertiesPanel?.TransparentBackground == true ? Vector4.Zero :
                new Vector4(background[0], background[1], background[2], background[3]), wireframe,
            fills, shadows ? () => RecordVeldridShadows(renderer, camera.Position, fills, shadowIndices) : null,
            hdr: (renderedCombined || feed != null && combinedPass) &&
                 (ResolveColorManagementSettings(PropertiesPanel, activeCamObj).Enabled || trace),
            auxiliaryAttachments: needsAuxiliaryAttachments,
            fastPreview: !rendered && !forceUnshaded && !trace && !needsAuxiliaryAttachments);
        _cachedAllPointLights.Clear();
        if (rendered)
            CollectPointLights(SceneObjects, renderMode, shadowIndices, screenSpaceGi, _cachedAllPointLights);
        _pointLightSelections.Clear();
        _pointLightSelectionIndices.Clear();
        // Screen-space optical materials use the normal attachment; the target retains MRTs for those views.
        var (reflectionTrace, reflectionDivisor) = ResolveReflectionTrace(MainViewport?.PropertiesPanel ?? PropertiesPanel,
            reflectionNormals: true);
        renderer.SetReflectionTrace(reflectionTrace, reflectionDivisor);
        DrawVeldridBackdrop(renderer, processor, camera, environment, width, height);
        if (_groundPlane != null && GroundPlaneVisible)
        {
            SelectPointLightsForMesh(vec3.Zero, _cachedAllPointLights);
            renderer.Draw(_groundPlane, _groundPlaneModel, forceUnshaded);
        }
        bool aoOnly = rendered && pass == RenderedPassMode.AmbientOcclusion;
        bool splitAo = rendered && PropertiesPanel?.AmbientOcclusionEnabled == true;
        if (Mesh.InstancingEnabled)
            renderer.ReserveInstanceTransforms(checked((_cachedRenderItems.Count + _cachedRenderItemsNoAo.Count) *
                (splitAo ? 2 : 1)));
        if (splitAo)
        {
            DrawItems(_cachedRenderItems, translucentOnly: false);
            if (combinedPass || aoOnly)
                renderer.ApplyAmbientOcclusion(processor, PropertiesPanel, camera.Near, camera.Far, aoOnly);
            if (!aoOnly)
            {
                DrawItems(_cachedRenderItemsNoAo, translucentOnly: false);
                _cachedRenderItems.AddRange(_cachedRenderItemsNoAo);
                DrawItems(_cachedRenderItems, translucentOnly: true);
            }
        }
        else
        {
            _cachedRenderItems.AddRange(_cachedRenderItemsNoAo);
            DrawItems(_cachedRenderItems, translucentOnly: null);
            if (aoOnly)
                renderer.ApplyAmbientOcclusion(processor, PropertiesPanel, camera.Near, camera.Far, true);
        }
        if (interactive) output.ResolveDepthOfFieldFocus(0, width, height, camera.Near, camera.Far, activeCamObj, renderer);
        Camera? previousMotionCamera = renderedCombined || feed != null && combinedPass
            ? output.SampleMotionBlurCamera(activeCamObj)
            : null;
        var nativeEffects = BuildVeldridEffects(activeCamObj, camera, renderer, width, height,
            renderedCombined, combinedPass, destination, previousMotionCamera, out bool openGlTail);
        if (trace)
        {
            var traced = RenderNuxTImage(activeCamera, activeCamObj, width, height, export, output, progressiveExport, renderer);
            var traceView = traced.NativeTexture;
            if (traced.GlTexture != 0 && VeldridContext.Assets!.TryResolve(traced.GlTexture, out var cpuTexture, out _)) traceView = cpuTexture.TextureView;
            if (traceView != null)
                nativeEffects.Insert(TransparentBackground ? 1 : 0, new VeldridCameraEffects.NuxTComposite(traceView));
        }
        bool retryPreviewOnGl = cameraViewport != null && openGlTail;
        bool direct = export || feed != null || retryPreviewOnGl || ((nativeOnly || presenter != null) && !openGlTail);
        uint glImage = cameraViewport?._previewColorTex ?? _colorTex;
        var image = renderer.FinishFrame(direct ? null : glImage, processor, nativeEffects, overlays && !openGlTail ? _cachedOverlays : null,
            overlays && !openGlTail ? DrawEditorOverlays : null, feed);
        if (cameraViewport == null) _nativeThumbnailSource = direct ? renderer : null;
        if (interactive && direct && !retryPreviewOnGl && presenter != null)
        {
            if (cameraViewport == null) presenter!.SceneView = image.ColorTextureView;
            else presenter!.PreviewView = image.ColorTextureView;
        }
        if (openGlTail && cameraViewport == null)
        {
            // The watermark could not be imported by Veldrid; keep it and the bars on OpenGL.
            ApplyWatermarkPass(_fbo, _glowFbo, _glowTex, width, height, PropertiesPanel);
            ApplyCinematicBarsPass(_fbo, width, height, activeCamObj);
        }

        Mesh.ShadowsEnabled = false;
        Mesh.ShadowMapTexture = 0;
        Mesh.ShadowLightSpaceMatrix = mat4.Identity;
        Mesh.ShadowDebugMode = 0;
        Mesh.IndirectWorldEnabled = false;
        Array.Clear(Mesh.PointShadowCubeTextures);
        if (openGlTail && cameraViewport == null && overlays)
        {
            Gl.BindFramebuffer(GLEnum.Framebuffer, _fbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.Viewport(0, 0, width, height);
            Gl.DepthMask(true);
            Gl.Clear(ClearBufferMask.DepthBufferBit);
            foreach (var (model, mesh) in _cachedOverlays)
                mesh.Render(model, view, projection, useSceneLighting: false);
            RenderLightBillboards(view, projection);
            RenderBoneIndicators(view, projection);
            RenderLightGizmos(view, projection, (int)width, (int)height, glm.Degrees(camera.FovY));
            RenderParticleSpawnerEmissionShapes(view, projection);
            RenderSilhouettePass(view, projection);
            RenderEdgePass();
            Gizmo?.Render(activeCamera, view, projection, imageMin, imageSize);
        }
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.DepthTest);
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        if (cameraViewport == null && !float.IsNaN(_pendingPickX))
            ExecutePendingPick(imageMin, imageSize, view, projection, renderer);
        if (retryPreviewOnGl || feed != null) return 0;
        if (export) return VeldridImGuiRenderer.ExportImage;
        if (cameraViewport != null && feed == null)
            cameraViewport.ExecutePreviewPick(width, height, view, projection, renderer);
        return direct ? (cameraViewport == null ? VeldridImGuiRenderer.SceneImage : VeldridImGuiRenderer.PreviewImage) : glImage;

        void DrawEditorOverlays(VeldridFramebuffer final)
        {
            using var scope = FrameProfiler.Shared.Measure(ProfileStage.Overlays);
            var overlay = new VeldridSceneRenderer.EditorOverlays(renderer, processor, final, view, projection);
            VisitLightBillboards(overlay.Billboard);
            VisitBoneIndicators(projection * view, overlay.FlatMesh);
            _lightGizmoRenderer?.VisitLines(SceneObjects, view, projection, (int)width, (int)height,
                glm.Degrees(camera.FovY), overlay.LightLines);
            overlay.FlushLightLines();
            VisitEmissionShapes((box, model) => overlay.Bounds(box, model, EmissionGuideColor));
            if (SelectionManager.Instance is { SelectedObjects.Count: > 0 } sm)
            {
                VisitSelectionMeshes(sm, overlay.Silhouette);
                overlay.Outline(EdgeColor, EdgeThreshold);
            }
            Gizmo?.Render(activeCamera, view, projection, imageMin, imageSize, overlay.Handle);
        }

        void DrawItems(List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> items,
            bool? translucentOnly)
        {
            using var drawScope = FrameProfiler.Shared.Measure(ProfileStage.SceneDraw);
            using (FrameProfiler.Shared.Measure(ProfileStage.SceneSort))
                SortRenderItems(items, camera.Position, translucentOnly);
            bool sharedLights = _cachedAllPointLights.Count <= MaxLightsPerMesh;
            if (sharedLights && Mesh.InstancingEnabled && Mesh.InstancingReorder && !forceUnshaded)
                GatherInstanceRuns(items);
            for (int orderIndex = 0; orderIndex < _renderOrder.Count;)
            {
                var item = items[_renderOrder[orderIndex].index];
                bool previousBlur = item.mesh.BlurTexture;
                bool previousIncludeFog = item.mesh.IncludeInFog;
                item.mesh.BlurTexture = item.blurTexture;
                item.mesh.IncludeInFog = item.includeFog;
                SelectPointLightsForMesh(new vec3(item.model.m30, item.model.m31, item.model.m32), _cachedAllPointLights,
                    cacheSelection: true);
                int combinedEnd = orderIndex + 1;
                _combinedMeshes.Clear();
                _combinedMeshes.Add(item.mesh);
                int combinedVertices = item.mesh.Vertices.Count;
                if (renderer.CanCombineScene(item.mesh))
                {
                    while (combinedEnd < _renderOrder.Count)
                    {
                        var next = items[_renderOrder[combinedEnd].index];
                        if (next.model != item.model || next.includeFog != item.includeFog ||
                            next.blurTexture != item.blurTexture || next.textureMipmaps != item.textureMipmaps ||
                            next.mesh.Vertices.Count > 1_000_000 - combinedVertices)
                            break;

                        bool compatible = renderer.CanCombineScene(next.mesh) &&
                            item.mesh.CanCombineValidatedGeometryWithInDrawOrder(next.mesh);
                        if (!compatible) break;
                        _combinedMeshes.Add(next.mesh);
                        combinedVertices += next.mesh.Vertices.Count;
                        combinedEnd++;
                    }
                }
                if (combinedEnd - orderIndex > 1)
                {
                    try
                    {
                        renderer.DrawValidatedCombinedScene(item.mesh, _combinedMeshes, item.model, forceUnshaded);
                    }
                    finally
                    {
                        item.mesh.BlurTexture = previousBlur;
                        item.mesh.IncludeInFog = previousIncludeFog;
                    }
                    orderIndex = combinedEnd;
                    continue;
                }
                int runEnd = orderIndex + 1;
                bool canBatch = sharedLights && Mesh.InstancingEnabled && !forceUnshaded &&
                    runEnd < _renderOrder.Count && renderer.CanInstanceScene(item.mesh);
                if (canBatch)
                {
                    _instanceModels.Clear();
                    _instanceModels.Add(item.model);
                    while (runEnd < _renderOrder.Count)
                    {
                        var next = items[_renderOrder[runEnd].index];
                        if (next.includeFog != item.includeFog || next.blurTexture != item.blurTexture ||
                            next.textureMipmaps != item.textureMipmaps)
                            break;

                        bool nextBlur = next.mesh.BlurTexture;
                        bool nextIncludeFog = next.mesh.IncludeInFog;
                        next.mesh.BlurTexture = next.blurTexture;
                        next.mesh.IncludeInFog = next.includeFog;
                        bool compatible;
                        try
                        {
                            compatible = renderer.CanInstanceScene(next.mesh) && item.mesh.CanInstanceWith(next.mesh);
                        }
                        finally
                        {
                            next.mesh.BlurTexture = nextBlur;
                            next.mesh.IncludeInFog = nextIncludeFog;
                        }
                        if (!compatible) break;
                        _instanceModels.Add(next.model);
                        runEnd++;
                    }
                }
                try
                {
                    if (runEnd - orderIndex > 1)
                        renderer.DrawInstanced(item.mesh, _instanceModels, forceUnshaded);
                    else
                    {
                        renderer.Draw(item.mesh, item.model, forceUnshaded);
                        FrameProfiler.Shared.Count(ProfileCounter.MeshesSubmitted);
                    }
                }
                finally
                {
                    item.mesh.BlurTexture = previousBlur;
                    item.mesh.IncludeInFog = previousIncludeFog;
                }
                orderIndex = runEnd;
            }
        }
    }

    /// <summary>
    /// Draws a small framed "FPS: nn" badge in the requested corner of the
    /// given image area. Used to indicate performance in whichever viewport
    /// is currently in rendered (high-quality) mode.
    /// </summary>
    public void RenderFpsOverlay(Vector2 imageMin, Vector2 imageSize, Corner corner)
    {
        if (imageSize.X < 1f || imageSize.Y < 1f) return;

        float fps = ImGui.GetIO().Framerate;
        if (fps <= 0f) return;

        string label = Localization.Format("text.panel.viewport.fps", fps);
        Vector2 textSize = ImGui.CalcTextSize(label);

        const float margin = 10f;
        const float padX = 10f;
        const float padY = 6f;

        Vector2 boxSize = new(textSize.X + padX * 2f, textSize.Y + padY * 2f);

        float boxX = corner switch
        {
            Corner.BottomLeft or Corner.TopLeft => imageMin.X + margin,
            _ => imageMin.X + imageSize.X - boxSize.X - margin,
        };
        float boxY = corner switch
        {
            Corner.TopLeft or Corner.TopRight => imageMin.Y + margin,
            _ => imageMin.Y + imageSize.Y - boxSize.Y - margin,
        };

        Vector2 boxMin = new(boxX, boxY);
        Vector2 boxMax = new(boxMin.X + boxSize.X, boxMin.Y + boxSize.Y);
        Vector2 textPos = new(boxMin.X + padX, boxMin.Y + padY);

        var drawList = ImGui.GetWindowDrawList();
        uint bgColor     = ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.05f, 0.05f, 0.86f));
        uint borderColor = ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.75f, 0.95f, 0.95f));
        uint textColor   = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f));

        drawList.PushClipRect(imageMin, imageMin + imageSize, true);
        drawList.AddRectFilled(boxMin, boxMax, bgColor, 6f);
        drawList.AddRect(boxMin, boxMax, borderColor, 6f);
        drawList.AddText(textPos, textColor, label);
        drawList.PopClipRect();
    }

    /// <summary>
    /// Picks a bottom corner for the main viewport's FPS overlay, avoiding
    /// the corner currently occupied by the inline preview viewport.
    /// </summary>
    private Corner PickFpsCornerAvoidingPreview()
    {
        if (PreviewViewport?.IsInlineVisible == true)
        {
            return PreviewViewport.InlineCorner switch
            {
                Corner.BottomRight => Corner.BottomLeft,
                Corner.BottomLeft  => Corner.BottomRight,
                _ => Corner.BottomRight,
            };
        }

        return Corner.BottomRight;
    }

    private void RenderFreeFlySpeedOverlay(Vector2 imageMin, Vector2 imageSize)
    {
        if (!_freeFly) return;
        if (imageSize.X < 1f || imageSize.Y < 1f) return;

        string label = Localization.Format("text.common.fly_speed_x", _freeFlySpeed);
        Vector2 textSize = ImGui.CalcTextSize(label);

        const float margin = 10f;
        const float padX = 10f;
        const float padY = 6f;

        Vector2 boxMin = new Vector2(
            imageMin.X + imageSize.X - textSize.X - (padX * 2f) - margin,
            imageMin.Y + margin);
        Vector2 boxMax = new Vector2(
            boxMin.X + textSize.X + (padX * 2f),
            boxMin.Y + textSize.Y + (padY * 2f));
        Vector2 textPos = new Vector2(boxMin.X + padX, boxMin.Y + padY);

        var drawList = ImGui.GetWindowDrawList();
        uint bgColor = ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.05f, 0.05f, 0.86f));
        uint borderColor = ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.78f, 0.22f, 0.95f));
        uint textColor = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f));

        drawList.PushClipRect(imageMin, imageMin + imageSize, true);
        drawList.AddRectFilled(boxMin, boxMax, bgColor, 6f);
        drawList.AddRect(boxMin, boxMax, borderColor, 6f);
        drawList.AddText(textPos, textColor, label);
        drawList.PopClipRect();
    }

    private unsafe void EnsureShadowResources()
    {
        _shadowMapSize = (uint)Math.Clamp(PropertiesPanel?.SunShadowBufferSize ?? 2048, 256, 8192);
        if (Gl == null)
            return;
        if (_shadowShader != null)
        {
            if (_allocatedShadowMapSize != _shadowMapSize)
            {
                Gl.BindTexture(GLEnum.Texture2D, _shadowTex);
                Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent32f, _shadowMapSize,
                    _shadowMapSize, 0, PixelFormat.DepthComponent, GLEnum.Float, null);
                Gl.BindTexture(GLEnum.Texture2D, 0);
                _allocatedShadowMapSize = _shadowMapSize;
                _hasDirectionalShadowCache = false;
            }
            return;
        }

        _shadowShader = new Shader(Gl);
        _shadowShader.CompileShader("shadow_depth.vert", "shadow_depth.frag");

        Gl.GenFramebuffers(1, out _shadowFbo);
        Gl.GenTextures(1, out _shadowTex);
        Gl.BindTexture(GLEnum.Texture2D, _shadowTex);
        Gl.TexImage2D(
            GLEnum.Texture2D,
            0,
            InternalFormat.DepthComponent32f,
            _shadowMapSize,
            _shadowMapSize,
            0,
            PixelFormat.DepthComponent,
            GLEnum.Float,
            null);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
        float[] borderColor = [1f, 1f, 1f, 1f];
        fixed (float* borderPtr = borderColor)
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureBorderColor, borderPtr);

        Gl.BindFramebuffer(GLEnum.Framebuffer, _shadowFbo);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _shadowTex, 0);
        Gl.DrawBuffer(GLEnum.None);
        Gl.ReadBuffer(GLEnum.None);
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        _allocatedShadowMapSize = _shadowMapSize;
    }

    private unsafe void EnsurePointShadowResources()
    {
        if (Gl == null || _pointShadowShader != null)
            return;

        _pointShadowShader = new Shader(Gl);
        _pointShadowShader.CompileShader("point_shadow_depth.vert", "point_shadow_depth.frag");

        Gl.GenFramebuffers(1, out _pointShadowFbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _pointShadowFbo);
        Gl.DrawBuffer(GLEnum.None);
        Gl.ReadBuffer(GLEnum.None);

        for (int i = 0; i < MaxPointShadowLights; i++)
        {
            Gl.GenTextures(1, out _pointShadowCubeTextures[i]);
            Gl.BindTexture(GLEnum.TextureCubeMap, _pointShadowCubeTextures[i]);
            for (int face = 0; face < 6; face++)
            {
                Gl.TexImage2D(
                    GLEnum.TextureCubeMapPositiveX + face,
                    0,
                    InternalFormat.DepthComponent32f,
                    1024,
                    1024,
                    0,
                    PixelFormat.DepthComponent,
                    GLEnum.Float,
                    null);
            }

            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
            _pointShadowTextureSizes[i] = 1024;
        }

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.TextureCubeMap, 0);
    }

    private unsafe void EnsurePreviewShadowResources()
    {
        if (Gl == null || !IsPreviewViewport)
            return;

        var properties = MainViewport?.PropertiesPanel ?? PropertiesPanel;
        _shadowMapSize = (uint)Math.Clamp(properties?.SunShadowBufferSize ?? 2048, 256, 8192);
        if (_previewShadowShader != null)
        {
            if (_previewAllocatedShadowMapSize != _shadowMapSize)
            {
                Gl.BindTexture(GLEnum.Texture2D, _previewShadowTex);
                Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent32f, _shadowMapSize,
                    _shadowMapSize, 0, PixelFormat.DepthComponent, GLEnum.Float, null);
                Gl.BindTexture(GLEnum.Texture2D, 0);
                _previewAllocatedShadowMapSize = _shadowMapSize;
                _hasPreviewDirectionalShadowCache = false;
            }
            return;
        }

        _previewShadowShader = new Shader(Gl);
        _previewShadowShader.CompileShader("shadow_depth.vert", "shadow_depth.frag");

        Gl.GenFramebuffers(1, out _previewShadowFbo);
        Gl.GenTextures(1, out _previewShadowTex);
        Gl.BindTexture(GLEnum.Texture2D, _previewShadowTex);
        Gl.TexImage2D(
            GLEnum.Texture2D,
            0,
            InternalFormat.DepthComponent32f,
            _shadowMapSize,
            _shadowMapSize,
            0,
            PixelFormat.DepthComponent,
            GLEnum.Float,
            null);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
        float[] borderColor = [1f, 1f, 1f, 1f];
        fixed (float* borderPtr = borderColor)
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureBorderColor, borderPtr);

        Gl.BindFramebuffer(GLEnum.Framebuffer, _previewShadowFbo);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _previewShadowTex, 0);
        Gl.DrawBuffer(GLEnum.None);
        Gl.ReadBuffer(GLEnum.None);
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        _previewAllocatedShadowMapSize = _shadowMapSize;
    }

    private unsafe void EnsurePreviewPointShadowResources()
    {
        if (Gl == null || !IsPreviewViewport || _previewPointShadowShader != null)
            return;

        _previewPointShadowShader = new Shader(Gl);
        _previewPointShadowShader.CompileShader("point_shadow_depth.vert", "point_shadow_depth.frag");

        Gl.GenFramebuffers(1, out _previewPointShadowFbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _previewPointShadowFbo);
        Gl.DrawBuffer(GLEnum.None);
        Gl.ReadBuffer(GLEnum.None);

        for (int i = 0; i < MaxPointShadowLights; i++)
        {
            Gl.GenTextures(1, out _previewPointShadowCubeTextures[i]);
            Gl.BindTexture(GLEnum.TextureCubeMap, _previewPointShadowCubeTextures[i]);
            for (int face = 0; face < 6; face++)
            {
                Gl.TexImage2D(
                    GLEnum.TextureCubeMapPositiveX + face,
                    0,
                    InternalFormat.DepthComponent32f,
                    1024,
                    1024,
                    0,
                    PixelFormat.DepthComponent,
                    GLEnum.Float,
                    null);
            }

            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
            _previewPointShadowTextureSizes[i] = 1024;
        }

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.TextureCubeMap, 0);
    }

    private bool HasAnyShadowCasters(IEnumerable<SceneObject> objects, SceneRenderMode renderMode)
    {
        foreach (var obj in objects)
        {
            if (!obj.GetEffectiveVisibility() || !ShouldRenderInQuality(obj, renderMode))
                continue;

            if (IsObjectVisible(obj) && obj.CastShadow && obj.Visuals.Any(m => !m.PickOnly &&
                    !m.DepthTestDisabled && !m.DepthWriteDisabled && m.Vertices.Count != 0))
                return true;

            if (HasAnyShadowCasters(obj.Children, renderMode))
                return true;
        }
        return false;
    }

    private void RenderShadowMap()
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.ShadowPass);
        if (Gl == null)
            return;

        bool transparentShadows = PropertiesPanel?.TransparentShadows == true;
        Mesh.TransparentShadowsEnabled = transparentShadows;

        bool hasShadowCasters = HasAnyShadowCasters(SceneObjects, SceneRenderMode.Rendered);
        if (!hasShadowCasters)
        {
            Mesh.ShadowsEnabled = false;
            Mesh.ShadowMapTexture = 0;
            return;
        }

        EnsureShadowResources();
        if (_shadowShader == null || _shadowFbo == 0 || _shadowTex == 0)
            return;

        // A cached shadow map can only be reused while paused, so hashing the scene is skipped otherwise.
        bool canReuseShadows = CanReuseShadowMaps();
        int cacheSignature = canReuseShadows ? ComputeShadowCacheSignature(SceneObjects, includePointLights: false) : 0;
        mat4 lightViewProj = GetDirectionalShadowLightSpaceMatrix(cacheSignature, out bool reuseShadowMap);
        Mesh.ShadowsEnabled = true;
        Mesh.ShadowMapTexture = transparentShadows
            ? EnsureDirectionalShadowColorTexture(preview: false, _shadowMapSize)
            : _shadowTex;
        Mesh.ShadowLightSpaceMatrix = lightViewProj;

        if (reuseShadowMap)
            return;

        Gl.Viewport(0, 0, _shadowMapSize, _shadowMapSize);
        Gl.Enable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        var casters = CollectShadowCasters(SceneObjects, SceneRenderMode.Rendered);
        var visibleCasters = casters.Select(lightViewProj);

        RenderShadowPassWithOptionalTransparency(_shadowFbo, GLEnum.Texture2D,
            transparentShadows ? Mesh.ShadowMapTexture : 0, transparentShadows, () =>
            {
                // Neighbouring casters mostly share material state; a batch lets RenderShadow skip repeated uniforms.
                using (Mesh.BeginRenderBatch(Gl))
                    DrawShadowCasters(visibleCasters, lightViewProj, _shadowShader!, casters);
            });

        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _fbo);
        Gl.Viewport(0, 0, _viewportWidth, _viewportHeight);

        // Without a computed signature the map cannot be matched later, so the next paused frame redraws it.
        _directionalShadowCacheSignature = cacheSignature;
        _directionalShadowLightSpaceMatrix = lightViewProj;
        _hasDirectionalShadowCache = canReuseShadows;
    }

    private mat4 GetDirectionalShadowLightSpaceMatrix(int cacheSignature, out bool reuseShadowMap)
    {
        reuseShadowMap = CanReuseShadowMaps() &&
            _hasDirectionalShadowCache &&
            _directionalShadowCacheSignature == cacheSignature;
        if (reuseShadowMap)
        {
            // A cached depth map must be sampled with the matrix that produced it.
            FrameProfiler.Shared.Count(ProfileCounter.ShadowCacheHits);
            return _directionalShadowLightSpaceMatrix;
        }

        return ComputeShadowLightSpaceMatrix();
    }

    private Dictionary<LightSceneObject, int> RenderPointShadowMaps(vec3 cameraPos)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.ShadowPass);
        Dictionary<LightSceneObject, int> shadowIndices = new();
        if (Gl == null)
            return shadowIndices;

        bool transparentShadows = PropertiesPanel?.TransparentShadows == true;
        Mesh.TransparentShadowsEnabled = transparentShadows;

        var shadowLights = SelectPointShadowCasters(SceneObjects, cameraPos);
        Array.Clear(Mesh.PointShadowCubeTextures);
        if (shadowLights.Count == 0)
        {
            _hasPointShadowCache = false;
            return shadowIndices;
        }
        EnsurePointShadowResources();
        if (_pointShadowShader == null || _pointShadowFbo == 0)
            return shadowIndices;

        int lightCount = shadowLights.Count;
        bool canReuseShadows = CanReuseShadowMaps();
        int cacheSignature = canReuseShadows ? ComputeShadowCacheSignature(SceneObjects, includePointLights: true) : 0;
        bool refreshShadowMaps = !canReuseShadows ||
            !_hasPointShadowCache ||
            _pointShadowCacheSignature != cacheSignature;
        ShadowCasterSet? shadowCasters = refreshShadowMaps
            ? CollectShadowCasters(SceneObjects, SceneRenderMode.Rendered)
            : null;

        for (int lightIndex = 0; lightIndex < lightCount; lightIndex++)
        {
            var (light, position, range) = shadowLights[lightIndex];
            int shadowSize = light.Type == LightType.Spot
                ? PropertiesPanel?.SpotShadowBufferSize ?? 1024
                : PropertiesPanel?.PointShadowBufferSize ?? 1024;
            ResizePointShadowTexture(lightIndex, shadowSize);
            shadowIndices[light] = lightIndex;
            uint pointShadowTexture = transparentShadows
                ? EnsurePointShadowColorTexture(preview: false, lightIndex, _pointShadowTextureSizes[lightIndex])
                : _pointShadowCubeTextures[lightIndex];
            Mesh.PointShadowCubeTextures[lightIndex] = pointShadowTexture;

            if (!refreshShadowMaps)
                continue;

            float farPlane = Math.Max(range, 0.5f);
            mat4 projection = mat4.Perspective(glm.Radians(90f), 1f, 0.05f, farPlane);

            for (int face = 0; face < 6; face++)
            {
                mat4 view = mat4.LookAt(position, position + PointShadowFaceDirections[face], PointShadowFaceUps[face]);
                mat4 lightViewProj = projection * view;
                var visible = shadowCasters!.Select(lightViewProj, position, farPlane);

                Gl.BindFramebuffer(GLEnum.Framebuffer, _pointShadowFbo);
                Gl.FramebufferTexture2D(
                    GLEnum.Framebuffer,
                    GLEnum.DepthAttachment,
                    GLEnum.TextureCubeMapPositiveX + face,
                    _pointShadowCubeTextures[lightIndex],
                    0);
                Gl.Viewport(0, 0, (uint)shadowSize, (uint)shadowSize);
                Gl.Enable(GLEnum.DepthTest);
                Gl.Disable(GLEnum.CullFace);

                RenderShadowPassWithOptionalTransparency(_pointShadowFbo, GLEnum.TextureCubeMapPositiveX + face,
                    transparentShadows ? pointShadowTexture : 0, transparentShadows, () =>
                    {
                        using (Mesh.BeginRenderBatch(Gl))
                            DrawPointShadowCasters(visible, lightViewProj, position, farPlane, _pointShadowShader!, shadowCasters!);
                    });
            }
        }

        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _fbo);
        Gl.Viewport(0, 0, _viewportWidth, _viewportHeight);
        _pointShadowCacheSignature = cacheSignature;
        _hasPointShadowCache = canReuseShadows;
        return shadowIndices;
    }

    private static bool CanReuseShadowMaps()
    {
        return !(Timeline.Instance?.IsPlaying ?? false) && !MainWindow.IsAnimationRenderExportActive;
    }

    private int ComputeShadowCacheSignature(IEnumerable<SceneObject> objects, bool includePointLights)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.ShadowSignature);
        var hash = new HashCode();
        var source = IsPreviewViewport ? MainViewport ?? this : this;
        hash.Add(source.PreviewViewport?._cameraFeedRevision ?? 0);
        hash.Add(_showHiddenObjects);
        hash.Add(TerrainAtlas.OpaqueLeaves);
        hash.Add(_shadowMapSize);
        hash.Add(source.PropertiesPanel?.PointShadowBufferSize ?? 1024);
        hash.Add(source.PropertiesPanel?.SpotShadowBufferSize ?? 1024);
        hash.Add(source.PropertiesPanel?.TransparentShadows == true);
        if (!includePointLights)
        {
            hash.Add(source.GroundPlaneVisible);
            hash.Add(Mesh.MoonFillLightCastsShadows);
            hash.Add(Mesh.SunFillLightCastsShadows);
            hash.Add(Mesh.GlobalMoonFillLightDirection.x);
            hash.Add(Mesh.GlobalMoonFillLightDirection.y);
            hash.Add(Mesh.GlobalMoonFillLightDirection.z);
            hash.Add(Mesh.GlobalSunFillLightDirection.x);
            hash.Add(Mesh.GlobalSunFillLightDirection.y);
            hash.Add(Mesh.GlobalSunFillLightDirection.z);
        }
        AddShadowCacheState(objects, includePointLights, ref hash);
        return hash.ToHashCode();
    }

    private void AddShadowCacheState(
        IEnumerable<SceneObject> objects,
        bool includePointLights,
        ref HashCode hash)
    {
        foreach (var obj in objects)
        {
            obj.UpdateBevelGeometry();
            hash.Add(obj);
            hash.Add(obj.Parent);
            hash.Add(obj.ObjectVisible);
            hash.Add(obj.IsHiddenForRendering());
            hash.Add(obj.InheritVisibility);
            hash.Add(obj.CastShadow);
            hash.Add(obj.IgnoreDepth);
            hash.Add(obj.AffectedByWind);
            hash.Add(obj.TerrainAffectedByWind);
            hash.Add(obj.WaterAffectedByWind);
            hash.Add(obj.RenderInHighQuality);
            hash.Add(obj.Position.x);
            hash.Add(obj.Position.y);
            hash.Add(obj.Position.z);
            hash.Add(obj.Rotation.x);
            hash.Add(obj.Rotation.y);
            hash.Add(obj.Rotation.z);
            hash.Add(obj.Scale.x);
            hash.Add(obj.Scale.y);
            hash.Add(obj.Scale.z);
            hash.Add(obj.Visuals.Count);

            // Include every node's resolved transform: non-casting bones can still
            // deform a visible skinned mesh, and point lights can inherit transforms.
            hash.Add(obj.GetWorldMatrix());
            foreach (var model in GetModifiedWorldMatrices(obj, obj.GetWorldMatrix())) hash.Add(model);
            hash.Add(obj.GetEffectiveInvertFaces());
            if (obj is BoneSceneObject bone) hash.Add(bone.BoneName);
            if (obj.RenderInHighQuality && IsObjectVisible(obj) && obj.CastShadow)
            {
                for (int i = 0; i < obj.Visuals.Count; i++)
                    obj.Visuals[i].AddShadowCacheState(ref hash);
            }

            if (includePointLights && obj is LightSceneObject { Type: not (LightType.Fill or LightType.Area) } light)
            {
                hash.Add(light.LightShadowEnabled);
                hash.Add(light.Type);
                hash.Add(light.LightRange);
            }

            AddShadowCacheState(obj.Children, includePointLights, ref hash);
        }
    }

    private unsafe void ResizePointShadowTexture(int index, int requestedSize)
    {
        int size = Math.Clamp(requestedSize, 256, 8192);
        if (Gl == null || _pointShadowTextureSizes[index] == size)
            return;
        Gl.BindTexture(GLEnum.TextureCubeMap, _pointShadowCubeTextures[index]);
        for (int face = 0; face < 6; face++)
            Gl.TexImage2D(GLEnum.TextureCubeMapPositiveX + face, 0, InternalFormat.DepthComponent32f,
                (uint)size, (uint)size, 0, PixelFormat.DepthComponent, GLEnum.Float, null);
        Gl.BindTexture(GLEnum.TextureCubeMap, 0);
        _pointShadowTextureSizes[index] = size;
    }

    private unsafe void ResizePreviewPointShadowTexture(int index, int requestedSize)
    {
        int size = Math.Clamp(requestedSize, 256, 8192);
        if (Gl == null || _previewPointShadowTextureSizes[index] == size)
            return;
        Gl.BindTexture(GLEnum.TextureCubeMap, _previewPointShadowCubeTextures[index]);
        for (int face = 0; face < 6; face++)
            Gl.TexImage2D(GLEnum.TextureCubeMapPositiveX + face, 0, InternalFormat.DepthComponent32f,
                (uint)size, (uint)size, 0, PixelFormat.DepthComponent, GLEnum.Float, null);
        Gl.BindTexture(GLEnum.TextureCubeMap, 0);
        _previewPointShadowTextureSizes[index] = size;
    }

    private mat4 ComputeShadowLightSpaceMatrix()
    {
        vec3 lightDir = Mesh.MoonFillLightCastsShadows
            ? Mesh.GlobalMoonFillLightDirection
            : Mesh.SunFillLightCastsShadows
                ? Mesh.GlobalSunFillLightDirection
                : new vec3(1f, 1f, 1f).Normalized;
        var sceneObjects = IsPreviewViewport ? (MainViewport?.SceneObjects ?? SceneObjects) : SceneObjects;
        return BuildDirectionalShadowMatrix(CollectDirectionalShadowBounds(sceneObjects), lightDir);
    }

    private SceneShadowBounds CollectDirectionalShadowBounds(IEnumerable<SceneObject> sceneObjects, bool includeReceivers = false)
    {
        var bounds = new SceneShadowBounds();
        {
            using var boundsScope = FrameProfiler.Shared.Measure(ProfileStage.ShadowBounds);
            FrameProfiler.Shared.Count(ProfileCounter.ShadowBoundsRebuilds);
            CollectShadowBounds(sceneObjects, ref bounds, SceneRenderMode.Rendered, includeReceivers);
        }

        bool groundVisible = IsPreviewViewport ? (MainViewport?.GroundPlaneVisible ?? GroundPlaneVisible) : GroundPlaneVisible;
        if (groundVisible && bounds.HasAny)
        {
            bounds.Include(new vec3(bounds.Min.x, 0f, bounds.Min.z));
            bounds.Include(new vec3(bounds.Max.x, 0f, bounds.Max.z));
        }

        if (!bounds.HasAny)
        {
            bounds.Include(new vec3(-8f, 0f, -8f));
            bounds.Include(new vec3(8f, 8f, 8f));
        }

        return bounds;
    }

    private static mat4 BuildDirectionalShadowMatrix(SceneShadowBounds bounds, vec3 lightDir)
    {
        vec3 center = (bounds.Min + bounds.Max) * 0.5f;
        vec3 extents = bounds.Max - bounds.Min;
        float radius = Math.Max(12f, Math.Max(extents.x, Math.Max(extents.y, extents.z)) * 0.8f + 8f);
        vec3 lightPos = center + lightDir * (radius * 1.8f);

        vec3 up = MathF.Abs(lightDir.y) > 0.99f ? vec3.UnitZ : vec3.UnitY;
        mat4 lightView = mat4.LookAt(lightPos, center, up);
        vec3[] corners =
        [
            new(bounds.Min.x, bounds.Min.y, bounds.Min.z),
            new(bounds.Min.x, bounds.Min.y, bounds.Max.z),
            new(bounds.Min.x, bounds.Max.y, bounds.Min.z),
            new(bounds.Min.x, bounds.Max.y, bounds.Max.z),
            new(bounds.Max.x, bounds.Min.y, bounds.Min.z),
            new(bounds.Max.x, bounds.Min.y, bounds.Max.z),
            new(bounds.Max.x, bounds.Max.y, bounds.Min.z),
            new(bounds.Max.x, bounds.Max.y, bounds.Max.z)
        ];

        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        float minDepth = float.PositiveInfinity;
        float maxDepth = float.NegativeInfinity;

        foreach (vec3 corner in corners)
        {
            vec4 lightSpace = lightView * new vec4(corner, 1f);
            minX = Math.Min(minX, lightSpace.x);
            maxX = Math.Max(maxX, lightSpace.x);
            minY = Math.Min(minY, lightSpace.y);
            maxY = Math.Max(maxY, lightSpace.y);

            float depth = -lightSpace.z;
            minDepth = Math.Min(minDepth, depth);
            maxDepth = Math.Max(maxDepth, depth);
        }

        const float xyPadding = 6f;
        const float zPadding = 12f;
        mat4 lightProj = mat4.Ortho(
            minX - xyPadding,
            maxX + xyPadding,
            minY - xyPadding,
            maxY + xyPadding,
            Math.Max(0.1f, minDepth - zPadding),
            Math.Max(minDepth - zPadding + 1f, maxDepth + zPadding));
        return lightProj * lightView;
    }

    private static float GetConservativeTransformScale(mat4 transform)
    {
        vec3 x = new(transform.m00, transform.m10, transform.m20);
        vec3 y = new(transform.m01, transform.m11, transform.m21);
        vec3 z = new(transform.m02, transform.m12, transform.m22);
        static float Dot(vec3 a, vec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        float xx = x.LengthSqr, yy = y.LengthSqr, zz = z.LengthSqr;
        float xy = MathF.Abs(Dot(x, y)), xz = MathF.Abs(Dot(x, z)), yz = MathF.Abs(Dot(y, z));
        // The absolute row-sum bound of AᵀA bounds its largest eigenvalue and preserves orthogonal scale.
        return MathF.Sqrt(MathF.Max(xx + xy + xz, MathF.Max(yy + xy + yz, zz + xz + yz))) * 1.000001f;
    }

    private readonly record struct ShadowCaster(SceneObject Root, SceneObject Owner, Mesh Mesh, mat4 SourceModel,
        mat4 Model, vec3 WorldCenter, float WorldRadius, bool InvertFaces);

    private sealed class ShadowCasterSet
    {
        private readonly List<ShadowCaster> _casters = new();
        private readonly Dictionary<SceneObject, Dictionary<string, BoneSceneObject>> _boneDictionaries = new();
        private readonly HashSet<(SceneObject Owner, Mesh Mesh)> _updatedBoneMeshes = new();
        private readonly List<ShadowCaster> _visible = new();

        public void Clear()
        {
            _casters.Clear();
            _boneDictionaries.Clear();
            _updatedBoneMeshes.Clear();
            _visible.Clear();
        }

        public void Add(ShadowCaster caster) => _casters.Add(caster);

        public List<ShadowCaster> Select(mat4 lightViewProj, vec3? light = null, float range = 0f)
        {
            _visible.Clear();
            Frustum frustum = Frustum.FromViewProj(lightViewProj);
            foreach (var caster in _casters)
                if ((light is not { } position || (caster.WorldCenter - position).Length - caster.WorldRadius <= range) &&
                    frustum.TestSphere(caster.WorldCenter, caster.WorldRadius))
                    _visible.Add(caster);
            return _visible;
        }

        public void Draw(List<ShadowCaster> visible, Action<Mesh, mat4> draw)
        {
            foreach (var caster in visible)
            {
                caster.Mesh.CullFrontFaces = caster.InvertFaces;
                if (caster.Mesh.IsSkinned)
                {
                    if (!_boneDictionaries.TryGetValue(caster.Root, out var bones))
                        _boneDictionaries.Add(caster.Root, bones = BuildBoneDictionary(caster.Root));
                    if (_updatedBoneMeshes.Add((caster.Owner, caster.Mesh)))
                        UpdateBoneMatrices(caster.Mesh, caster.SourceModel, bones);
                }
                draw(caster.Mesh, caster.Model);
            }
        }

        public void Visit(mat4 lightViewProj, Action<Mesh, mat4> draw, vec3? light = null, float range = 0f) =>
            Draw(Select(lightViewProj, light, range), draw);
    }

    private ShadowCasterSet CollectShadowCasters(IEnumerable<SceneObject> objects, SceneRenderMode renderMode)
    {
        ShadowCasterSet casters = _shadowCasterSet ??= new ShadowCasterSet();
        casters.Clear();
        foreach (var root in objects)
            Collect(root, root);
        return casters;

        void Collect(SceneObject obj, SceneObject root)
        {
            if (!obj.GetEffectiveVisibility() || !ShouldRenderInQuality(obj, renderMode))
                return;

            obj.UpdateBevelGeometry();
            mat4 sourceModel = obj.GetWorldMatrix();
            if (IsObjectVisible(obj) && obj.CastShadow && !obj.IgnoreDepth)
            {
                bool invertFaces = obj.GetEffectiveInvertFaces();
                foreach (mat4 model in GetModifiedWorldMatrices(obj, sourceModel))
                    foreach (var mesh in obj.Visuals)
                    {
                        if (mesh.PickOnly || mesh.DepthTestDisabled || mesh.DepthWriteDisabled || mesh.IsFogVolume)
                            continue;
                        var (localCenter, localRadius) = mesh.GetShadowBounds();
                        vec3 worldCenter = new vec3((model * new vec4(localCenter, 1f)).xyz);
                        float worldRadius = localRadius * GetConservativeTransformScale(model) + mesh.WindBoundsPadding;
                        casters.Add(new ShadowCaster(root, obj, mesh, sourceModel, model, worldCenter, worldRadius, invertFaces));
                    }
            }

            foreach (var child in obj.Children)
                Collect(child, root);
        }
    }

    private static void DrawShadowCasters(List<ShadowCaster> visible, mat4 lightViewProj, Shader shadowShader,
        ShadowCasterSet casterSet) => casterSet.Draw(visible,
        (mesh, model) => mesh.RenderShadow(shadowShader, lightViewProj, model));

    private static void DrawPointShadowCasters(List<ShadowCaster> visible, mat4 lightViewProj, vec3 lightPos,
        float farPlane, Shader pointShadowShader, ShadowCasterSet casterSet) => casterSet.Draw(visible,
        (mesh, model) => mesh.RenderPointShadow(pointShadowShader, lightViewProj, model, lightPos, farPlane));

    private void CollectShadowBounds(IEnumerable<SceneObject> objects, ref SceneShadowBounds bounds, SceneRenderMode renderMode,
        bool includeReceivers = false)
    {
        foreach (var obj in objects)
        {
            if (!obj.GetEffectiveVisibility())
                continue;
            if (!ShouldRenderInQuality(obj, renderMode))
                continue;

            obj.UpdateBevelGeometry();

            if (IsObjectVisible(obj) && (obj.CastShadow || includeReceivers) && !obj.IgnoreDepth)
            {
                foreach (mat4 world in GetModifiedWorldMatrices(obj, obj.GetWorldMatrix()))
                {
                    bool includedMeshVertex = false;
                    foreach (var mesh in obj.Visuals.Where(m => !m.PickOnly &&
                                 !m.DepthTestDisabled && !m.DepthWriteDisabled && !m.IsFogVolume && m.Vertices.Count != 0))
                    {
                        includedMeshVertex = true;
                        // Use the local bounding sphere to compute world-space extents,
                        // avoiding per-vertex iteration over every mesh.
                        var (localCenter, localRadius) = mesh.GetShadowBounds();
                        vec3 worldCenter = new vec3((world * new vec4(localCenter, 1f)).xyz);
                        float scale = GetConservativeTransformScale(world);
                        float worldRadius = localRadius * scale + mesh.WindBoundsPadding;
                        bounds.Include(worldCenter - new vec3(worldRadius));
                        bounds.Include(worldCenter + new vec3(worldRadius));
                    }

                    if (!includedMeshVertex && !includeReceivers)
                        bounds.Include(new vec3(world.m30, world.m31, world.m32));
                }
            }

            CollectShadowBounds(obj.Children, ref bounds, renderMode, includeReceivers);
        }
    }

    private List<(LightSceneObject Light, vec3 Position, float Range)> SelectPointShadowCasters(IEnumerable<SceneObject> objects, vec3 cameraPos)
    {
        List<(LightSceneObject Light, vec3 Position, float Range)> lights = [];
        CollectPointShadowCasters(objects, SceneRenderMode.Rendered, lights);
        if (lights.Count > MaxPointShadowLights)
        {
            lights.Sort((a, b) => (a.Position - cameraPos).LengthSqr.CompareTo((b.Position - cameraPos).LengthSqr));
            lights.RemoveRange(MaxPointShadowLights, lights.Count - MaxPointShadowLights);
        }
        return lights;
    }

    private static void ConfigureShadowAndSubsurfaceProperties(PropertiesPanel? panel)
    {
        Mesh.ShadowBlurStrength = Math.Clamp(panel?.ShadowBlurStrength ?? 1f, 0f, 4f);
        Mesh.SssBlurSamples = Math.Clamp(panel?.SubsurfaceBlurSamples ?? 8, 0, 32);
        Mesh.SssStrength = Math.Clamp(panel?.SubsurfaceStrength ?? 1f, 0f, 4f);
        Mesh.SssDesaturation = Math.Clamp(panel?.SubsurfaceDesaturation ?? 0f, 0f, 1f);
        Mesh.SssColorThreshold = Math.Clamp(panel?.SubsurfaceColorThreshold ?? 0f, 0f, 1f);
        Mesh.SssRadius = panel == null ? vec3.Ones : new vec3(
            Math.Clamp(panel.SubsurfaceRadiusRgb[0], 0f, 8f),
            Math.Clamp(panel.SubsurfaceRadiusRgb[1], 0f, 8f),
            Math.Clamp(panel.SubsurfaceRadiusRgb[2], 0f, 8f));
        Mesh.SssHighlightSize = Math.Clamp(panel?.SubsurfaceHighlightSize ?? 1f, 0f, 8f);
        Mesh.SssHighlightStrength = Math.Clamp(panel?.SubsurfaceHighlightStrength ?? 1f, 0f, 8f);
        Mesh.SssHighlightSharpness = Math.Clamp(panel?.SubsurfaceHighlightSharpness ?? 2f, 0.01f, 16f);
        Mesh.SssHighlightDesaturation = Math.Clamp(panel?.SubsurfaceHighlightDesaturation ?? 0f, 0f, 1f);
        Mesh.SssHighlightColorThreshold = Math.Clamp(panel?.SubsurfaceHighlightColorThreshold ?? 0f, 0f, 1f);
        Mesh.SssAbsorption = Math.Clamp(panel?.SubsurfaceAbsorption ?? 0.35f, -0.95f, 0.95f);
    }

    private void RecordVeldridShadows(VeldridSceneRenderer renderer, vec3 cameraPos, FillLightUniforms fills,
        Dictionary<LightSceneObject, int> indices)
    {
        using var scope = FrameProfiler.Shared.Measure(ProfileStage.ShadowPass);
        if (!HasAnyShadowCasters(SceneObjects, SceneRenderMode.Rendered)) return;
        bool reuse = CanReuseShadowMaps();
        bool transparent = PropertiesPanel?.TransparentShadows == true;
        bool directional = Mesh.MainFillLightCastsShadows || Mesh.SunFillLightCastsShadows || Mesh.MoonFillLightCastsShadows;
        int? directionalSignature = reuse && (directional || fills.ShadowCount > 0) ? ComputeShadowCacheSignature(SceneObjects, false) : null;
        ShadowCasterSet? shadowCasters = null;
        ShadowCasterSet GetShadowCasters() => shadowCasters ??= CollectShadowCasters(SceneObjects, SceneRenderMode.Rendered);
        void Visit(mat4 matrix, Action<Mesh, mat4> draw) =>
            GetShadowCasters().Visit(matrix, draw);
        if (directional)
        {
            uint size = (uint)Math.Clamp(PropertiesPanel?.SunShadowBufferSize ?? 2048, 256, 8192);
            renderer.RecordDirectionalShadow(size, transparent, directionalSignature, ComputeShadowLightSpaceMatrix, Visit);
        }
        if (fills.ShadowCount > 0)
        {
            uint size = (uint)Math.Clamp(PropertiesPanel?.SunShadowBufferSize ?? 2048, 256, 2048);
            var hash = new HashCode();
            hash.Add(directionalSignature);
            for (int i = 0; i < fills.Count; i++)
                if (fills.DirectionAndShadowSlot(i).w > 0)
                    for (int field = 0; field < 5; field++)
                        hash.Add(fills.LightValue(i, field));
            renderer.RecordFillShadows(size, transparent, reuse ? hash.ToHashCode() : null, fills.ShadowCount,
                matrices => ComputeFillShadowMatrices(SceneObjects, fills, matrices), Visit);
        }
        var lights = SelectPointShadowCasters(SceneObjects, cameraPos);
        int? sceneSignature = reuse && lights.Count > 0 ? ComputeShadowCacheSignature(SceneObjects, true) : null;
        for (int i = 0; i < lights.Count; i++)
        {
            var (light, position, far) = lights[i];
            uint size = (uint)Math.Clamp((light.Type == LightType.Spot ? PropertiesPanel?.SpotShadowBufferSize :
                PropertiesPanel?.PointShadowBufferSize) ?? 1024, 256, 8192);
            var projection = mat4.Perspective(glm.Radians(90f), 1f, 0.05f, far);
            indices.Add(light, i);
            renderer.RecordPointShadow(i, size, transparent,
                sceneSignature is { } signature ? HashCode.Combine(signature, light, position, far) : null,
                position, far, face => projection * mat4.LookAt(position, position + PointShadowFaceDirections[face], PointShadowFaceUps[face]),
                (matrix, draw) => GetShadowCasters().Visit(matrix, draw, position, far));
        }
    }

    private void CollectPointShadowCasters(IEnumerable<SceneObject> objects, SceneRenderMode renderMode, List<(LightSceneObject Light, vec3 Position, float Range)> result)
    {
        foreach (var obj in objects)
        {
            if (!obj.GetEffectiveVisibility())
                continue;
            if (!ShouldRenderInQuality(obj, renderMode))
                continue;

            if (IsObjectVisible(obj) && obj is LightSceneObject { Type: not (LightType.Fill or LightType.Area), LightShadowEnabled: true } light)
            {
                mat4 world = obj.GetWorldMatrix();
                result.Add((light, new vec3(world.m30, world.m31, world.m32), Math.Max(light.LightRange, 0.5f)));
            }

            CollectPointShadowCasters(obj.Children, renderMode, result);
        }
    }

    /// <summary>
    /// Public method for preview viewport to render directional shadow map.
    /// Renders shadows into the preview viewport's own shadow framebuffer.
    /// </summary>
    public void RenderShadowMapPublic()
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.ShadowPass);
        if (Gl == null || !IsPreviewViewport)
            return;

        var sceneObjects = MainViewport?.SceneObjects ?? [];
        bool transparentShadows = (MainViewport?.PropertiesPanel ?? PropertiesPanel)?.TransparentShadows == true;
        Mesh.TransparentShadowsEnabled = transparentShadows;
        bool hasShadowCasters = HasAnyShadowCasters(sceneObjects, SceneRenderMode.Rendered);
        if (!hasShadowCasters)
        {
            Mesh.ShadowsEnabled = false;
            Mesh.ShadowMapTexture = 0;
            return;
        }

        EnsurePreviewShadowResources();
        if (_previewShadowShader == null || _previewShadowFbo == 0 || _previewShadowTex == 0)
            return;

        bool canReuseShadows = CanReuseShadowMaps();
        int cacheSignature = canReuseShadows ? ComputeShadowCacheSignature(sceneObjects, includePointLights: false) : 0;
        bool reuseShadowMap = canReuseShadows && _hasPreviewDirectionalShadowCache &&
            _previewDirectionalShadowCacheSignature == cacheSignature;
        mat4 lightViewProj = reuseShadowMap
            ? _previewDirectionalShadowLightSpaceMatrix
            : ComputeShadowLightSpaceMatrix();
        Mesh.ShadowsEnabled = true;
        Mesh.ShadowMapTexture = transparentShadows
            ? EnsureDirectionalShadowColorTexture(preview: true, _previewAllocatedShadowMapSize)
            : _previewShadowTex;
        Mesh.ShadowLightSpaceMatrix = lightViewProj;

        if (reuseShadowMap)
        {
            FrameProfiler.Shared.Count(ProfileCounter.ShadowCacheHits);
            return;
        }

        Gl.Viewport(0, 0, _previewAllocatedShadowMapSize, _previewAllocatedShadowMapSize);
        Gl.Enable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        var casters = CollectShadowCasters(sceneObjects, SceneRenderMode.Rendered);
        var visibleCasters = casters.Select(lightViewProj);

        RenderShadowPassWithOptionalTransparency(_previewShadowFbo, GLEnum.Texture2D,
            transparentShadows ? Mesh.ShadowMapTexture : 0, transparentShadows, () =>
            {
                using (Mesh.BeginRenderBatch(Gl))
                    DrawShadowCasters(visibleCasters, lightViewProj, _previewShadowShader!, casters);
            });

        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _previewFbo);
        Gl.Viewport(0, 0, _previewWidth, _previewHeight);
        _previewDirectionalShadowCacheSignature = cacheSignature;
        _previewDirectionalShadowLightSpaceMatrix = lightViewProj;
        _hasPreviewDirectionalShadowCache = canReuseShadows;
    }

    /// <summary>
    /// Public method for preview viewport to render point shadow maps.
    /// Renders shadows into the preview viewport's own point shadow framebuffer.
    /// </summary>
    public Dictionary<LightSceneObject, int> RenderPointShadowMapsPublic(vec3 cameraPos)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.ShadowPass);
        Dictionary<LightSceneObject, int> shadowIndices = new();
        if (Gl == null || !IsPreviewViewport)
            return shadowIndices;

        var shadowLights = SelectPointShadowCasters(MainViewport?.SceneObjects ?? [], cameraPos);
        Array.Clear(Mesh.PointShadowCubeTextures);
        if (shadowLights.Count == 0)
        {
            _hasPreviewPointShadowCache = false;
            return shadowIndices;
        }
        EnsurePreviewPointShadowResources();
        if (_previewPointShadowShader == null || _previewPointShadowFbo == 0)
            return shadowIndices;

        int lightCount = shadowLights.Count;

        var properties = MainViewport?.PropertiesPanel ?? PropertiesPanel;
        bool transparentShadows = properties?.TransparentShadows == true;
        Mesh.TransparentShadowsEnabled = transparentShadows;
        bool canReuseShadows = CanReuseShadowMaps();
        int cacheSignature = 0;
        if (canReuseShadows)
        {
            var hash = new HashCode();
            hash.Add(ComputeShadowCacheSignature(MainViewport?.SceneObjects ?? [], includePointLights: true));
            // A camera move can change the selected lights and their cubemap slots.
            for (int i = 0; i < lightCount; i++) hash.Add(shadowLights[i].Light);
            cacheSignature = hash.ToHashCode();
        }
        bool refreshShadowMaps = !canReuseShadows || !_hasPreviewPointShadowCache ||
            _previewPointShadowCacheSignature != cacheSignature;
        ShadowCasterSet? shadowCasters = refreshShadowMaps
            ? CollectShadowCasters(MainViewport?.SceneObjects ?? [], SceneRenderMode.Rendered)
            : null;
        for (int lightIndex = 0; lightIndex < lightCount; lightIndex++)
        {
            var (light, position, range) = shadowLights[lightIndex];
            int shadowSize = light.Type == LightType.Spot
                ? properties?.SpotShadowBufferSize ?? 1024
                : properties?.PointShadowBufferSize ?? 1024;
            ResizePreviewPointShadowTexture(lightIndex, shadowSize);
            shadowSize = _previewPointShadowTextureSizes[lightIndex];
            shadowIndices[light] = lightIndex;
            uint pointShadowTexture = transparentShadows
                ? EnsurePointShadowColorTexture(preview: true, lightIndex, shadowSize)
                : _previewPointShadowCubeTextures[lightIndex];
            Mesh.PointShadowCubeTextures[lightIndex] = pointShadowTexture;

            if (!refreshShadowMaps)
                continue;

            float farPlane = Math.Max(range, 0.5f);
            mat4 projection = mat4.Perspective(glm.Radians(90f), 1f, 0.05f, farPlane);

            for (int face = 0; face < 6; face++)
            {
                mat4 view = mat4.LookAt(position, position + PointShadowFaceDirections[face], PointShadowFaceUps[face]);
                mat4 lightViewProj = projection * view;
                var visibleCasters = shadowCasters!.Select(lightViewProj, position, farPlane);

                Gl.BindFramebuffer(GLEnum.Framebuffer, _previewPointShadowFbo);
                Gl.FramebufferTexture2D(
                    GLEnum.Framebuffer,
                    GLEnum.DepthAttachment,
                    GLEnum.TextureCubeMapPositiveX + face,
                    _previewPointShadowCubeTextures[lightIndex],
                    0);
                Gl.Viewport(0, 0, (uint)shadowSize, (uint)shadowSize);
                Gl.Enable(GLEnum.DepthTest);
                Gl.Disable(GLEnum.CullFace);

                RenderShadowPassWithOptionalTransparency(_previewPointShadowFbo, GLEnum.TextureCubeMapPositiveX + face,
                    transparentShadows ? pointShadowTexture : 0, transparentShadows, () =>
                    {
                        using (Mesh.BeginRenderBatch(Gl))
                            DrawPointShadowCasters(visibleCasters, lightViewProj, position, farPlane,
                                _previewPointShadowShader!, shadowCasters!);
                    });
            }
        }

        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _previewFbo);
        Gl.Viewport(0, 0, _previewWidth, _previewHeight);
        _previewPointShadowCacheSignature = cacheSignature;
        _hasPreviewPointShadowCache = canReuseShadows;
        return shadowIndices;
    }

    private struct SceneShadowBounds
    {
        public bool HasAny;
        public vec3 Min;
        public vec3 Max;

        public void Include(vec3 point)
        {
            if (!HasAny)
            {
                Min = point;
                Max = point;
                HasAny = true;
                return;
            }

            Min = new vec3(Math.Min(Min.x, point.x), Math.Min(Min.y, point.y), Math.Min(Min.z, point.z));
            Max = new vec3(Math.Max(Max.x, point.x), Math.Max(Max.y, point.y), Math.Max(Max.z, point.z));
        }
    }

    // ── Viewport picking ──────────────────────────────────────────────────────

    // Scale before dividing: normalizing a one-pixel offset to float first can round it into the previous row.
    private static ivec2 ViewportPixel(Vector2 offset, Vector2 size, uint width, uint height) => new(
        Math.Clamp((int)((double)offset.X * width / size.X), 0, (int)width - 1),
        (int)height - 1 - Math.Clamp((int)((double)offset.Y * height / size.Y), 0, (int)height - 1));
    private void ExecutePendingPick(Vector2 imageMin, Vector2 imageSize, mat4 view, mat4 proj, VeldridSceneRenderer? renderer = null)
    {
        var point = new Vector2(_pendingPickX, _pendingPickY);
        _pendingPickX = float.NaN;
        _pendingPickY = float.NaN;
        ExecuteViewportPick(_viewportWidth, _viewportHeight, view, proj, SceneObjects, imageMin, imageSize,
            point, _pendingPickCtrl, renderer);
    }

    /// <summary>
    /// Hit testing is backend-specific; selection and placement decisions are shared.
    /// The caller supplies the same prepared camera and image rectangle as the displayed scene.
    /// </summary>
    internal void ExecuteViewportPick(
        uint w,
        uint h,
        mat4 view,
        mat4 proj,
        IEnumerable<SceneObject> sceneObjects,
        Vector2 imageMin,
        Vector2 imageSize,
        Vector2 screenPoint,
        bool ctrlHeld,
        VeldridSceneRenderer? renderer = null,
        Action<vec3>? placeAtSurface = null,
        Action<vec3, vec3>? placeOnSurface = null)
    {
        // Selection callbacks can edit raw public fields while handling a pick.
        using var uncached = SceneObject.SuspendRenderEvaluation();
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.Picking);
        if (w == 0 || h == 0 || imageSize.X <= 0f || imageSize.Y <= 0f) return;
        var offset = screenPoint - imageMin;
        if (!(offset.X >= 0f && offset.X <= imageSize.X && offset.Y >= 0f && offset.Y <= imageSize.Y))
        {
            if (!ctrlHeld) SelectionManager.Instance?.ClearSelection();
            return;
        }

        var pixel = ViewportPixel(offset, imageSize, w, h);
        int pixelX = pixel.x, pixelY = pixel.y;
        bool surfacePlacement = placeAtSurface != null || placeOnSurface != null;
        bool neighbors = placeOnSurface != null;
        ResetModifierEvaluation();
        var cameraPosition = (view.Inverse * new vec4(0, 0, 0, 1)).xyz;
        PickSamples samples = renderer?.ReadPick(w, h, pixelX, pixelY, proj * view, surfacePlacement, neighbors,
            draw => VisitPickGeometry(sceneObjects, cameraPosition, surfacePlacement, draw))
            ?? ReadGlPick(w, h, pixelX, pixelY, view, proj, sceneObjects, surfacePlacement, neighbors);

        if (surfacePlacement)
        {
            float depth = samples.Depth;
            mat4 inverse = (proj * view).Inverse;
            float x = (pixelX + 0.5f) / w * 2f - 1f;
            float y = (pixelY + 0.5f) / h * 2f - 1f;
            vec4 surfacePoint = inverse * new vec4(x, y, depth * 2f - 1f, 1f);
            bool hasSurface = depth < 1f && MathF.Abs(surfacePoint.w) > 1e-6f;
            vec3 position = hasSurface ? surfacePoint.xyz / surfacePoint.w : vec3.Zero;
            vec3 normal = hasSurface && neighbors
                ? EstimatePickingSurfaceNormal(pixelX, pixelY, w, h, inverse, position, samples)
                : vec3.UnitY;
            vec4 near = inverse * new vec4(x, y, -1f, 1f);
            vec4 far = inverse * new vec4(x, y, 1f, 1f);
            vec3 origin = near.xyz / near.w;
            vec3 direction = (far.xyz / far.w - origin).Normalized;
            if (MathF.Abs(direction.y) >= 1e-6f)
            {
                float distance = -origin.y / direction.y;
                // Visible ground occludes underground objects; otherwise it is an empty-space fallback.
                if (distance >= 0f && (!hasSurface ||
                    (MainViewport ?? this).GroundPlaneVisible && distance < (position - origin).Length))
                {
                    position = origin + direction * distance;
                    normal = vec3.UnitY;
                    hasSurface = true;
                }
            }
            bool validSurface = hasSurface && float.IsFinite(position.x) && float.IsFinite(position.y) &&
                                float.IsFinite(position.z);
            if (!float.IsFinite(normal.x) || !float.IsFinite(normal.y) || !float.IsFinite(normal.z))
                normal = vec3.UnitY;
            if (validSurface)
            {
                if (placeOnSurface != null)
                    placeOnSurface(position, normal);
                else
                    placeAtSurface?.Invoke(position);
            }
            return;
        }

        int pickId = samples.Id;
        if (pickId == 0)
        {
            if (!ctrlHeld) SelectionManager.Instance?.ClearSelection();
            return;
        }

        // Resolve pick ID → SceneObject.
        SceneObject? hit = FindObjectByPickId(sceneObjects, pickId)?.GetViewportSelectionTarget();

        var sm = SelectionManager.Instance;
        if (sm == null) return;

        if (ctrlHeld)
        {
            if (hit != null) sm.ToggleSelection(hit);
        }
        else
        {
            sm.SelectOnly(hit);
        }
    }

    private unsafe PickSamples ReadGlPick(uint width, uint height, int x, int y, mat4 view, mat4 proj,
        IEnumerable<SceneObject> objects, bool surfacesOnly, bool neighbors)
    {
        VeldridContext.SyncCameraFeedsToGl();
        int drawFbo = Gl.GetInteger(GLEnum.DrawFramebufferBinding), readFbo = Gl.GetInteger(GLEnum.ReadFramebufferBinding);
        int rbo = Gl.GetInteger(GLEnum.RenderbufferBinding), program = Gl.GetInteger(GLEnum.CurrentProgram);
        int vao = Gl.GetInteger(GLEnum.VertexArrayBinding);
        int cullMode = Gl.GetInteger(GLEnum.CullFaceMode), depthFunc = Gl.GetInteger(GLEnum.DepthFunc);
        int winding = Gl.GetInteger(GLEnum.FrontFace);
        bool depthWrite = Gl.GetInteger(GLEnum.DepthWritemask) != 0, depthTest = Gl.IsEnabled(GLEnum.DepthTest);
        bool cull = Gl.IsEnabled(GLEnum.CullFace), blend = Gl.IsEnabled(GLEnum.Blend), scissor = Gl.IsEnabled(GLEnum.ScissorTest);
        int* viewport = stackalloc int[4];
        Gl.GetInteger(GLEnum.Viewport, viewport);
        int activeTexture = Gl.GetInteger(GLEnum.ActiveTexture);
        Gl.ActiveTexture(GLEnum.Texture1);
        int texture1 = Gl.GetInteger(GLEnum.TextureBinding2D);
        Gl.ActiveTexture(GLEnum.Texture0);
        var pack = new GlTextureBridge.TransferState(Gl, read: true);
        try
        {
            InitPickFramebuffer(width, height);
            if (_pickShader == null)
            {
                var shader = new Shader(Gl);
                shader.CompileShader("pick.vert", "pick.frag");
                _pickShader = shader;
            }
            Gl.BindFramebuffer(GLEnum.Framebuffer, _pickFbo);
            Gl.Viewport(0, 0, width, height);
            Gl.Enable(GLEnum.DepthTest);
            Gl.DepthFunc(GLEnum.Less);
            Gl.DepthMask(true);
            Gl.Disable(GLEnum.Blend);
            Gl.Disable(GLEnum.ScissorTest);
            Gl.Disable(GLEnum.CullFace);
            Gl.FrontFace(GLEnum.Ccw);
            float* clear = stackalloc float[4] { 0, 0, 0, 0 };
            Gl.ClearBuffer(GLEnum.Color, 0, clear);
            float one = 1f;
            Gl.ClearBuffer(GLEnum.Depth, 0, &one);
            Gl.UseProgram(_pickShader.ShaderProgram);
            RenderPickObjects(objects, view, proj, surfacesOnly: surfacesOnly);
            if (!surfacesOnly)
            {
                byte* rgba = stackalloc byte[4];
                Gl.ReadPixels(x, y, 1, 1, GLEnum.Rgba, GLEnum.UnsignedByte, rgba);
                return new PickSamples(rgba[3] < 5 ? 0 : rgba[0] | (rgba[1] << 8) | (rgba[2] << 16), 1f);
            }
            int radius = neighbors ? 1 : 0;
            int left = Math.Max(0, x - radius), bottom = Math.Max(0, y - radius);
            int cols = Math.Min((int)width - 1, x + radius) - left + 1;
            int rows = Math.Min((int)height - 1, y + radius) - bottom + 1;
            float* depths = stackalloc float[9];
            Gl.ReadPixels(left, bottom, (uint)cols, (uint)rows, GLEnum.DepthComponent, GLEnum.Float, depths);
            float At(int dx, int dy)
            {
                int col = x - left + dx, row = y - bottom + dy;
                return (uint)col < cols && (uint)row < rows ? depths[row * cols + col] : 1f;
            }
            return new PickSamples(0, At(0, 0), At(-1, 0), At(1, 0), At(0, -1), At(0, 1));
        }
        finally
        {
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFbo);
            Gl.BindRenderbuffer(GLEnum.Renderbuffer, (uint)rbo);
            Gl.Viewport(viewport[0], viewport[1], (uint)viewport[2], (uint)viewport[3]);
            Gl.DepthMask(depthWrite);
            Gl.DepthFunc((GLEnum)depthFunc);
            if (!depthTest) Gl.Disable(GLEnum.DepthTest);
            if (cull) Gl.Enable(GLEnum.CullFace); else Gl.Disable(GLEnum.CullFace);
            Gl.CullFace((GLEnum)cullMode);
            Gl.FrontFace((GLEnum)winding);
            if (blend) Gl.Enable(GLEnum.Blend);
            if (scissor) Gl.Enable(GLEnum.ScissorTest);
            Gl.UseProgram((uint)program);
            Gl.BindVertexArray((uint)vao);
            Gl.ActiveTexture(GLEnum.Texture0);
            pack.Dispose();
            Gl.ActiveTexture(GLEnum.Texture1);
            Gl.BindTexture(GLEnum.Texture2D, (uint)texture1);
            Gl.ActiveTexture((GLEnum)activeTexture);
        }
    }

    private static vec3 EstimatePickingSurfaceNormal(int pixelX, int pixelY, uint width, uint height,
        mat4 inverse, vec3 center, PickSamples samples)
    {
        bool TryRead(int x, int y, float depth, out vec3 position)
        {
            position = vec3.Zero;
            if (x < 0 || y < 0 || x >= width || y >= height) return false;
            if (!float.IsFinite(depth) || depth >= 1f) return false;
            float ndcX = (x + 0.5f) / width * 2f - 1f;
            float ndcY = (y + 0.5f) / height * 2f - 1f;
            vec4 world = inverse * new vec4(ndcX, ndcY, depth * 2f - 1f, 1f);
            if (MathF.Abs(world.w) <= 1e-6f) return false;
            position = world.xyz / world.w;
            return float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z);
        }

        bool hasLeft = TryRead(pixelX - 1, pixelY, samples.Left, out vec3 left);
        bool hasRight = TryRead(pixelX + 1, pixelY, samples.Right, out vec3 right);
        bool hasDown = TryRead(pixelX, pixelY - 1, samples.Down, out vec3 down);
        bool hasUp = TryRead(pixelX, pixelY + 1, samples.Up, out vec3 up);
        if ((!hasLeft && !hasRight) || (!hasDown && !hasUp)) return vec3.UnitY;

        vec3 horizontal = hasLeft && hasRight ? right - left : hasRight ? right - center : center - left;
        vec3 vertical = hasDown && hasUp ? up - down : hasUp ? up - center : center - down;
        vec3 normal = vec3.Cross(horizontal, vertical);
        if (normal.LengthSqr < 1e-10f) return vec3.UnitY;

        float absX = MathF.Abs(normal.x), absY = MathF.Abs(normal.y), absZ = MathF.Abs(normal.z);
        return absX >= absY && absX >= absZ
            ? new vec3(MathF.Sign(normal.x), 0, 0)
            : absY >= absZ
                ? new vec3(0, MathF.Sign(normal.y), 0)
                : new vec3(0, 0, MathF.Sign(normal.z));
    }

    /// <summary>
    /// Recursively renders every selectable scene object using the flat pick shader.
    /// Objects with no meshes (or <c>IsSelectable == false</c>) are skipped.
    /// Skinned meshes are deformed using the current bone palette so picking
    /// matches the rendered pose.
    /// </summary>
    private unsafe void RenderPickObjects(
        IEnumerable<SceneObject> objects,
        mat4 view,
        mat4 proj,
        Dictionary<string, BoneSceneObject>? boneDict = null,
        bool surfacesOnly = false)
    {
        if (_pickShader == null) return;
        mat4 viewProj = proj * view;
        int mvpLoc = _pickShader.GetUniformLocation("uMVP"), colorLoc = _pickShader.GetUniformLocation("uPickColor");
        VisitPickGeometry(objects, (view.Inverse * new vec4(0, 0, 0, 1)).xyz, surfacesOnly, (mesh, model, owner, _) =>
        {
            UploadFlatMVP(mvpLoc, viewProj * model);
            if (colorLoc >= 0) Gl.Uniform3(colorLoc, owner.PickColor.x, owner.PickColor.y, owner.PickColor.z);
            if (surfacesOnly)
            {
                if (mesh.DoubleSided) Gl.Disable(GLEnum.CullFace);
                else
                {
                    Gl.Enable(GLEnum.CullFace);
                    Gl.CullFace(mesh.CullFrontFaces ? GLEnum.Front : GLEnum.Back);
                }
            }
            mesh.ApplySkinningUniforms(_pickShader);
            mesh.RenderPickPass(_pickShader, model);
        }, boneDict);
    }

    private void VisitPickGeometry(IEnumerable<SceneObject> objects, vec3 cameraPosition, bool surfacesOnly,
        DrawPickMesh draw, Dictionary<string, BoneSceneObject>? boneDict = null)
    {
        foreach (var root in objects)
        {
            var bones = boneDict;
            Visit(root, root, ref bones);
        }

        void Visit(SceneObject obj, SceneObject root, ref Dictionary<string, BoneSceneObject>? bones)
        {
            if (surfacesOnly && ReferenceEquals(obj, (MainViewport ?? this)._placementExcludedRoot)) return;
            if (!obj.GetEffectiveVisibility()) return;
            obj.UpdateBevelGeometry();
            Mesh? indicator = !surfacesOnly && obj is BoneSceneObject bone && ShouldShowBoneIndicator(bone)
                ? bone.IndicatorMesh : null;
            var geometryOwner = obj.GetCombinedGeometryOwner();
            if (IsObjectVisible(obj) && (surfacesOnly || geometryOwner.IsSelectable) && (obj.Visuals.Count > 0 || indicator != null))
            {
                mat4 sourceModel = GetRenderableWorldMatrix(obj, cameraPosition);
                foreach (mat4 model in GetModifiedWorldMatrices(obj, sourceModel, cameraPosition))
                {
                    foreach (var mesh in obj.Visuals)
                    {
                        if (surfacesOnly && mesh.PickOnly) continue;
                        if (mesh.IsSkinned)
                        {
                            bones ??= BuildBoneDictionary(root);
                            UpdateBoneMatrices(mesh, sourceModel, bones);
                        }
                        draw(mesh, model, geometryOwner, obj.BlurTexture);
                    }

                    // Draw the bone indicator octahedron as an additional pick target.
                    if (indicator != null) draw(indicator, model, geometryOwner, obj.BlurTexture);
                }
            }

            foreach (var child in obj.Children) Visit(child, root, ref bones);
        }
    }

    /// <summary>
    /// Pass 1 of the Sobel outline effect.
    ///
    /// Renders every visible mesh belonging to a selected object into the
    /// single-channel <see cref="_silhouetteFbo"/> as flat white (1.0).  The FBO
    /// has no depth attachment; <c>GL_ALWAYS</c> ensures occluded parts of the
    /// object still contribute to the mask, so the outline is drawn "through"
    /// other geometry.
    /// </summary>
    private void RenderSilhouettePass(mat4 view, mat4 proj)
    {
        RenderSilhouettePassGeneric(_silhouetteFbo, _viewportWidth, _viewportHeight, view, proj);
    }

    /// <summary>
    /// Pass 1 of the Sobel outline effect.
    ///
    /// Renders every visible mesh belonging to a selected object into the
    /// supplied single-channel framebuffer as flat white (1.0).  The FBO has no
    /// depth attachment; <c>GL_ALWAYS</c> ensures occluded parts of the object
    /// still contribute to the mask, so the outline is drawn "through" other
    /// geometry.  Shared by the main and preview viewports.
    /// </summary>
    private unsafe void RenderSilhouettePassGeneric(uint silhouetteFbo, uint w, uint h, mat4 view, mat4 proj)
    {
        if (_silhouetteShader == null || silhouetteFbo == 0) return;

        var sm = SelectionManager.Instance;
        if (sm == null || sm.SelectedObjects.Count == 0) return;

        Gl.BindFramebuffer(GLEnum.Framebuffer, silhouetteFbo);
        Gl.Viewport(0, 0, w, h);

        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.DepthTest);   // always stamp the full shape, even if behind other objects

        Gl.ClearColor(0f, 0f, 0f, 0f);
        Gl.Clear(ClearBufferMask.ColorBufferBit);

        uint prog = _silhouetteShader.ShaderProgram;
        Gl.UseProgram(prog);

        int mvpLoc = Gl.GetUniformLocation(prog, "uMVP");

        VisitSelectionMeshes(sm, (mesh, model, _) =>
        {
            UploadFlatMVP(mvpLoc, proj * view * model);
            mesh.ApplySkinningUniforms(_silhouetteShader);
            mesh.RenderPickPass(_silhouetteShader, model);
        });
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
    }

    private void VisitSelectionMeshes(SelectionManager sm, Action<Mesh, mat4, bool> draw)
    {
        // Outline the full selected hierarchy: each selected object plus all descendants.
        var outlineObjects = new List<SceneObject>();
        var outlineVisited = new HashSet<SceneObject>();
        foreach (var selected in sm.SelectedObjects)
            CollectObjectAndDescendants(selected, outlineObjects, outlineVisited);

        var boneDictCache = new Dictionary<SceneObject, Dictionary<string, BoneSceneObject>>();

        foreach (var obj in outlineObjects)
        {
            if (!IsObjectVisible(obj)) continue;
            if (obj.Visuals.Count == 0) continue;

            mat4 sourceModel = GetRenderableWorldMatrix(obj, Mesh.GlobalCameraPosition);
            foreach (var mesh in obj.Visuals)
            {
                if (!mesh.IsSkinned) continue;
                var root = obj;
                while (root.Parent != null) root = root.Parent;
                if (!boneDictCache.TryGetValue(root, out var boneDict))
                {
                    boneDict = BuildBoneDictionary(root);
                    boneDictCache[root] = boneDict;
                }

                UpdateBoneMatrices(mesh, sourceModel, boneDict);
            }
            foreach (mat4 model in GetModifiedWorldMatrices(obj, sourceModel, Mesh.GlobalCameraPosition))
                foreach (var mesh in obj.Visuals)
                    draw(mesh, model, obj.BlurTexture);
        }
    }

    private static void CollectObjectAndDescendants(SceneObject root, List<SceneObject> output, HashSet<SceneObject> visited)
    {
        if (!visited.Add(root))
            return;

        output.Add(root);

        foreach (var child in root.Children)
            CollectObjectAndDescendants(child, output, visited);
    }

    /// <summary>
    /// Pass 2 of the Sobel outline effect.
    ///
    /// Runs a full-screen Sobel gradient filter over the supplied silhouette
    /// mask and blends the resulting edge pixels on top of the supplied display
    /// framebuffer using <see cref="EdgeColor"/>.  Shared by the main and
    /// preview viewports.
    /// </summary>
    private void RenderEdgePass()
    {
        RenderEdgePassGeneric(_fbo, _silhouetteTex, _viewportWidth, _viewportHeight);
    }

    private void RenderEdgePassGeneric(uint displayFbo, uint silhouetteTex, uint w, uint h)
    {
        if (_edgeShader == null || displayFbo == 0 || silhouetteTex == 0) return;

        var sm = SelectionManager.Instance;
        if (sm == null || sm.SelectedObjects.Count == 0) return;

        // Draw into the supplied scene FBO.
        Gl.BindFramebuffer(GLEnum.Framebuffer, displayFbo);
        Gl.Viewport(0, 0, w, h);

        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);

        // Additive-style alpha blend so the edge sits on top of the scene.
        Gl.Enable(GLEnum.Blend);
        Gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);

        uint prog = _edgeShader.ShaderProgram;
        Gl.UseProgram(prog);

        // Bind the silhouette mask texture to unit 0.
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, silhouetteTex);
        int maskLoc = Gl.GetUniformLocation(prog, "uMask");
        if (maskLoc >= 0) Gl.Uniform1(maskLoc, 0);

        // Texel size = 1 / viewport.  The shader uses this both for UV from
        // gl_FragCoord and for computing neighbour sample offsets.
        int texelLoc = Gl.GetUniformLocation(prog, "uTexelSize");
        if (texelLoc >= 0)
            Gl.Uniform2(texelLoc,
                        1f / w,
                        1f / h);

        int colorLoc = Gl.GetUniformLocation(prog, "uEdgeColor");
        if (colorLoc >= 0)
            Gl.Uniform4(colorLoc, EdgeColor.x, EdgeColor.y, EdgeColor.z, EdgeColor.w);

        int threshLoc = Gl.GetUniformLocation(prog, "uThreshold");
        if (threshLoc >= 0) Gl.Uniform1(threshLoc, EdgeThreshold);

        // Full-screen triangle: 3 vertices, no VBO.
        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);

        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.Disable(GLEnum.Blend);

        // Restore depth/cull state so subsequent passes (e.g. the gizmo in the
        // main viewport) draw correctly.
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
    }

    /// <summary>
    /// Recursively walks <paramref name="objects"/> and appends every visible point or spot
    /// <see cref="LightSceneObject"/> to <paramref name="result"/> — the full,
    /// unfiltered list of every light in the scene this frame. This is no
    /// longer written directly into <see cref="Mesh.PointLights"/>: that field
    /// is now a small per-draw-call scratch buffer that
    /// <see cref="SelectPointLightsForMesh"/> repopulates before every
    /// individual mesh render, picking only the lights most relevant to that
    /// mesh (see remarks there for why).
    /// For spot lights the light's world-space forward direction is computed
    /// by rotating the local -Z axis by the world rotation; for point lights
    /// the direction is (0,0,0) and the spot-cosines are 0, which the shader
    /// interprets as "no cone test".
    /// </summary>
    private void CollectPointLights(
        IEnumerable<SceneObject> objects,
        SceneRenderMode renderMode,
        Dictionary<LightSceneObject, int> shadowIndices,
        bool screenSpaceIndirectFallback,
        List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex, vec3 direction, float indirectEnergy, float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)> result)
    {
        foreach (var obj in objects)
        {
            if (!obj.GetEffectiveVisibility()) continue;
            if (!ShouldRenderInQuality(obj, renderMode)) continue;

            if (!IsObjectVisible(obj))
            {
                CollectPointLights(obj.Children, renderMode, shadowIndices, screenSpaceIndirectFallback, result);
                continue;
            }

            if (obj is LightSceneObject { Type: not (LightType.Fill or LightType.Area) } light)
            {
                mat4 world = obj.GetWorldMatrix();
                var pos    = new vec3(world.m30, world.m31, world.m32);
                var col    = new vec3(light.LightColor.x, light.LightColor.y, light.LightColor.z);
                int shadowIndex = shadowIndices.TryGetValue(light, out int index) ? index : -1;

                vec3  dir          = vec3.Zero;
                float spotOuterCos = 0f;
                float spotInnerCos = 0f;

                if (light.Type == LightType.Spot)
                {
                    // Use the same world matrix multiplication that the cone/stick
                    // use so the lighting direction exactly matches the visual.
                    // The mesh is built along local +Z, so the world-space aim is
                    // world * (0,0,1,0) (ignoring the translation column).
                    vec4 worldForwardH = world * new vec4(0f, 0f, 1f, 0f);
                    vec3 worldDir = new vec3(worldForwardH.x, worldForwardH.y, worldForwardH.z);
                    float len = worldDir.Length;
                    dir = len > 0.0001f ? worldDir / len : new vec3(0f, 0f, 1f);

                    // LightSpotAngle is the FULL cone angle in degrees; the
                    // shader uses cosine of the half-angle.  Blend is the
                    // soft-edge band in degrees, also relative to the half-angle.
                    float halfAngleDeg = Math.Clamp(light.LightSpotAngle * 0.5f, 0f, 89.9f);
                    float blendDeg     = Math.Clamp(light.LightSpotBlend, 0f, halfAngleDeg);
                    float innerDeg     = halfAngleDeg + blendDeg;   // fully off outside this
                    spotOuterCos = MathF.Cos(glm.Radians(halfAngleDeg));
                    spotInnerCos = MathF.Cos(glm.Radians(Math.Min(innerDeg, 89.9f)));
                }

                result.Add((
                    pos, col, light.LightRange, light.LightEnergy, shadowIndex,
                    dir, light.LightIndirectEnergy,
                    spotOuterCos, spotInnerCos, light.LightSpecular, light.LightRealisticFalloff));
            }

            // Screen-space GI samples emissive surfaces directly; proxy lights would count them twice.
            if (!screenSpaceIndirectFallback)
                AddEmissivePointLightsForObject(obj, result);

            CollectPointLights(obj.Children, renderMode, shadowIndices, screenSpaceIndirectFallback, result);
        }
    }

    private FillLightUniforms CollectFillLights(IEnumerable<SceneObject> objects, SceneRenderMode renderMode,
        bool allowShadows = false)
    {
        FillLightUniforms result = default;
        Collect(objects, ref result);
        return result;

        void Collect(IEnumerable<SceneObject> nodes, ref FillLightUniforms lights)
        {
            foreach (var obj in nodes)
            {
                if (lights.IsFull) break;
                if (!obj.GetEffectiveVisibility() || !ShouldRenderInQuality(obj, renderMode)) continue;

                if (obj is LightSceneObject { Type: LightType.Fill or LightType.Area } light && IsObjectVisible(light))
                {
                    vec3 radiance = light.GetFillRadiance();
                    if (radiance == vec3.Zero || light.Type == LightType.Area && !light.HasValidAreaDimensions)
                        continue;

                    bool castsShadows = allowShadows && light.FillLightShadowEnabled;
                    if (light.Type == LightType.Area)
                    {
                        var (position, direction, right, up) = LightSceneObject.GetAreaFrame(light.GetWorldMatrix());
                        lights.Add(direction, radiance, castsShadows, position, right,
                            light.LightAreaWidth * 0.5f, up, light.LightAreaHeight * 0.5f,
                            Math.Max(light.LightRange, 0f), isArea: true);
                    }
                    else
                    {
                        lights.Add(-LightSceneObject.GetFillAim(light.GetWorldMatrix()), radiance, castsShadows);
                    }
                }

                if (obj.Children.Count > 0)
                    Collect(obj.Children, ref lights);
            }
        }
    }

    private readonly HashSet<vec3> _emissiveProxyCenters = new();

    /// <summary>
    /// Converts emissive mesh materials into lightweight local point lights so
    /// emissive blocks (for example glowstone) can illuminate nearby surfaces.
    /// These pseudo-lights are unshadowed and use a bounded range derived from
    /// mesh size and emissive energy.
    /// </summary>
    private void AddEmissivePointLightsForObject(
        SceneObject obj,
        List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex, vec3 direction, float indirectEnergy, float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)> result)
    {
        if (obj.Visuals.Count == 0)
            return;

        bool autoEmission = obj.GetEffectiveMaterialSettings().AutoEmission;
        foreach (mat4 world in GetModifiedWorldMatrices(obj, obj.GetWorldMatrix()))
        {
            _emissiveProxyCenters.Clear();
            float worldScale = MathF.Max(
                new vec3(world.m00, world.m10, world.m20).Length,
                MathF.Max(
                    new vec3(world.m01, world.m11, world.m21).Length,
                    new vec3(world.m02, world.m12, world.m22).Length));

            foreach (var mesh in obj.Visuals)
            {
                if (mesh.PickOnly || mesh.Vertices.Count == 0)
                    continue;
                if (!mesh.EmissionEnabled)
                    continue;

                float emissionEnergy = MathF.Max(mesh.EmissionEnergy, 0f);
                vec3 emissionColor = new vec3(
                    MathF.Max(mesh.EmissionColor.x, 0f),
                    MathF.Max(mesh.EmissionColor.y, 0f),
                    MathF.Max(mesh.EmissionColor.z, 0f));
                emissionColor *= ResourcePackMaterialTextures.GetEmissionAverage(mesh.EmissionTexture);

                float colorLuma = MathF.Max(emissionColor.x, MathF.Max(emissionColor.y, emissionColor.z));
                if (emissionEnergy <= 0.0001f || colorLuma <= 0.0001f)
                    continue;

                bool useBlockCenters = autoEmission && mesh.AutoEmissionLevel > 0 &&
                    mesh.AutoEmissionCenters.Count > 0;
                if (useBlockCenters)
                {
                    foreach (vec3 center in mesh.AutoEmissionCenters)
                    {
                        // A block can contribute several texture/face batches, but only one light.
                        if (_emissiveProxyCenters.Add(center))
                            AddLight(center, MathF.Sqrt(3f) * 0.5f);
                    }
                }
                else
                {
                    AddLight(mesh.BoundingSphereCenter, mesh.BoundingSphereRadius);
                }

                void AddLight(vec3 localCenter, float localRadius)
                {
                    vec3 worldCenter = new vec3((world * new vec4(localCenter, 1f)).xyz);
                    float worldRadius = MathF.Max(localRadius * worldScale, 0.15f);

                    // Bound influence by source size, not the extent of the merged terrain batch.
                    float lightRange = Math.Clamp((worldRadius * 3.5f) + (emissionEnergy * 2.0f), 0.5f, 40f);
                    float lightEnergy = mesh.EmissionIndirectOnly
                        ? 0f
                        : Math.Clamp(emissionEnergy * 0.6f, 0f, 10f);
                    float indirectEnergy = Math.Clamp(emissionEnergy, 0f, 16f);

                    result.Add((
                        worldCenter,
                        emissionColor,
                        lightRange,
                        lightEnergy,
                        -1,
                        vec3.Zero,
                        indirectEnergy,
                        0f,
                        0f,
                        0f,
                        false));
                }
            }
            FrameProfiler.Shared.Count(ProfileCounter.EmissiveProxyLights);
        }
    }

    private static bool ShouldRenderInQuality(SceneObject obj, SceneRenderMode renderMode)
    {
        return renderMode == SceneRenderMode.Rendered
            ? obj.RenderInHighQuality
            : obj.RenderInLowQuality;
    }

    // ── Reusable per-frame lists (reduces allocations) ────────────────────────

    private readonly List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex, vec3 direction, float indirectEnergy, float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)> _cachedAllPointLights = new();
    private readonly List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> _cachedRenderItems = new();
    private readonly List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> _cachedRenderItemsNoAo = new();
    private readonly List<(mat4 model, Mesh mesh)> _cachedOverlays = new();
    private readonly List<(bool ignoresDepth, bool translucent, float depth, float distance, int index)> _renderOrder = new();
    private readonly HashSet<uint> _preparedMipmaps = new();
    private readonly List<mat4> _instanceModels = new();
    private readonly Dictionary<vec3, int> _pointLightSelections = new();
    private readonly List<int> _pointLightSelectionIndices = new();

    /// <summary>
    /// Maximum number of point/spot lights selected per individual mesh draw
    /// call. Kept comfortably below the shader's absolute <c>MAX_POINT_LIGHTS</c>
    /// (32, see simple.frag) so there is headroom.
    /// </summary>
    private const int MaxLightsPerMesh = 16;

    /// <summary>
    /// Picks the <see cref="MaxLightsPerMesh"/> lights most relevant to a mesh
    /// centred at <paramref name="meshWorldPos"/> out of every light in the
    /// scene (<paramref name="allLights"/>) and writes them into
    /// <see cref="Mesh.PointLights"/> — the small per-draw-call buffer that
    /// <see cref="Mesh.Render"/> reads uniforms from — immediately before that
    /// mesh's <c>Render</c> call.
    ///
    /// Before this existed, <see cref="Mesh.PointLights"/> held one shared,
    /// scene-tree-order list used identically by every mesh, truncated at a
    /// flat cap; duplicating enough lights meant some lights fell off the end
    /// of that single list and stopped affecting *every* mesh in the scene,
    /// regardless of whether they were actually near enough to matter. This
    /// mirrors how Godot's Forward Mobile / Compatibility renderers select
    /// lights per mesh instance once a scene exceeds their per-object light
    /// cap (see https://github.com/godotengine/godot/pull/107234): score
    /// every candidate light by distance to the mesh divided by its
    /// range*energy (closer / brighter / longer-range light wins), and keep
    /// only the best-scoring <see cref="MaxLightsPerMesh"/> — so a mesh always
    /// lights from its own nearest/brightest lights no matter how many other
    /// lights exist elsewhere in the scene.
    /// </summary>
    private unsafe void SelectPointLightsForMesh(
        vec3 meshWorldPos,
        List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex, vec3 direction, float indirectEnergy, float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)> allLights,
        bool cacheSelection = false)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.LightSelection);
        Mesh.PointLights.Clear();

        if (cacheSelection && _pointLightSelections.TryGetValue(meshWorldPos, out int offset))
        {
            for (int i = 0; i < MaxLightsPerMesh; i++)
                Mesh.PointLights.Add(allLights[_pointLightSelectionIndices[offset + i]]);
            FrameProfiler.Shared.Count(ProfileCounter.LightSelectionCacheHits);
            return;
        }

        FrameProfiler.Shared.Count(ProfileCounter.LightCandidatesExamined, allLights.Count);
        if (allLights.Count <= MaxLightsPerMesh)
        {
            Mesh.PointLights.AddRange(allLights);
            return;
        }

        // Retain only the best 16 in a max-heap, rather than sorting every
        // emissive proxy in the scene for every submitted mesh.
        (float score, int index)* best = stackalloc (float, int)[MaxLightsPerMesh];
        for (int i = 0; i < allLights.Count; i++)
        {
            var l = allLights[i];
            float rangeEnergy = MathF.Max(0.01f, l.range * MathF.Max(l.energy, 0.01f));
            float score = (l.pos - meshWorldPos).Length / rangeEnergy;
            var candidate = (score, i);
            if (i < MaxLightsPerMesh)
            {
                int slot = i;
                while (slot > 0)
                {
                    int parent = (slot - 1) / 2;
                    if (CompareLightScore(candidate, best[parent]) <= 0) break;
                    best[slot] = best[parent];
                    slot = parent;
                }
                best[slot] = candidate;
            }
            else if (CompareLightScore(candidate, best[0]) < 0)
            {
                int slot = 0;
                while (slot * 2 + 1 < MaxLightsPerMesh)
                {
                    int child = slot * 2 + 1;
                    if (child + 1 < MaxLightsPerMesh && CompareLightScore(best[child + 1], best[child]) > 0)
                        child++;
                    if (CompareLightScore(candidate, best[child]) >= 0) break;
                    best[slot] = best[child];
                    slot = child;
                }
                best[slot] = candidate;
            }
        }

        // Sorting just the retained set preserves nearest/brightest upload order.
        for (int i = 1; i < MaxLightsPerMesh; i++)
        {
            var candidate = best[i];
            int slot = i;
            while (slot > 0 && CompareLightScore(candidate, best[slot - 1]) < 0)
            {
                best[slot] = best[slot - 1];
                slot--;
            }
            best[slot] = candidate;
        }

        if (cacheSelection)
            _pointLightSelections[meshWorldPos] = _pointLightSelectionIndices.Count;
        for (int i = 0; i < MaxLightsPerMesh; i++)
        {
            Mesh.PointLights.Add(allLights[best[i].index]);
            if (cacheSelection)
                _pointLightSelectionIndices.Add(best[i].index);
        }
    }

    private static int CompareLightScore((float score, int index) a, (float score, int index) b)
    {
        int scoreOrder = a.score.CompareTo(b.score);
        // Equal relevance keeps the earlier scene light, avoiding arbitrary tie flicker.
        return scoreOrder != 0 ? scoreOrder : a.index.CompareTo(b.index);
    }

    private void RenderAmbientOcclusion(uint displayFbo, uint depthTexture, uint width, uint height,
        float nearPlane, float farPlane, PropertiesPanel? settings, RenderedPassMode passMode)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.AmbientOcclusion);
        if (displayFbo == 0 || depthTexture == 0 || width == 0 || height == 0)
            return;

        bool aoOnlyPass = passMode == RenderedPassMode.AmbientOcclusion;
        if (passMode != RenderedPassMode.Combined && !aoOnlyPass)
            return;
        bool aoEnabled = _ambientOcclusionShader != null && settings?.AmbientOcclusionEnabled == true;

        if (!aoEnabled)
        {
            if (aoOnlyPass)
            {
                Gl.BindFramebuffer(GLEnum.Framebuffer, displayFbo);
                Gl.DrawBuffer(GLEnum.ColorAttachment0);
                Gl.ReadBuffer(GLEnum.ColorAttachment0);
                Gl.Viewport(0, 0, width, height);
                Gl.ClearColor(0f, 0f, 0f, 1f);
                Gl.Clear(ClearBufferMask.ColorBufferBit);
            }
            return;
        }

        Gl.BindFramebuffer(GLEnum.Framebuffer, displayFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.Viewport(0, 0, width, height);
        // Avoid a framebuffer feedback loop while the attached depth texture is sampled.
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, 0, 0);
        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        if (aoOnlyPass)
        {
            Gl.Disable(GLEnum.Blend);
            Gl.ClearColor(0f, 0f, 0f, 1f);
            Gl.Clear(ClearBufferMask.ColorBufferBit);
        }
        else
        {
            Gl.Enable(GLEnum.Blend);
            Gl.BlendFuncSeparate(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha, GLEnum.Zero, GLEnum.One);
        }

        Shader aoShader = _ambientOcclusionShader!;
        PropertiesPanel aoSettings = settings!;
        uint program = aoShader.ShaderProgram;
        Gl.UseProgram(program);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, depthTexture);

        void Float(string name, float value)
        {
            int location = Gl.GetUniformLocation(program, name);
            if (location >= 0) Gl.Uniform1(location, value);
        }

        int depthLocation = Gl.GetUniformLocation(program, "uDepth");
        if (depthLocation >= 0) Gl.Uniform1(depthLocation, 0);
        Float("uNear", Math.Max(0.001f, nearPlane));
        Float("uFar", Math.Max(nearPlane + 0.001f, farPlane));
        Float("uRadius", Math.Clamp(aoSettings.AmbientOcclusionRadius, 0f, 128f));
        Float("uStrength", Math.Clamp(aoSettings.AmbientOcclusionStrength, 0f, 2f));
        Float("uRatio", Math.Clamp(aoSettings.AmbientOcclusionRatio, 0f, 1f));
        Float("uRatioBalance", Math.Clamp(aoSettings.AmbientOcclusionRatioBalance, 0f, 1f));
        int sampleCountLocation = Gl.GetUniformLocation(program, "uSampleCount");
        if (sampleCountLocation >= 0)
            Gl.Uniform1(sampleCountLocation, Math.Clamp(aoSettings.AmbientOcclusionSampleCount, 1, 128));
        int outputModeLocation = Gl.GetUniformLocation(program, "uOutputMode");
        if (outputModeLocation >= 0)
            Gl.Uniform1(outputModeLocation, aoOnlyPass ? 1 : 0);
        int colorLocation = Gl.GetUniformLocation(program, "uColor");
        if (colorLocation >= 0)
            Gl.Uniform3(colorLocation, aoSettings.AmbientOcclusionColor[0], aoSettings.AmbientOcclusionColor[1],
                aoSettings.AmbientOcclusionColor[2]);

        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, depthTexture, 0);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.Disable(GLEnum.Blend);
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
    }

    private unsafe void SetGiDrawBuffers(bool enabled, bool clear = false, bool outlineNormals = false)
    {
        if (outlineNormals && clear)
        {
            Gl.ClearColor(0f, 0f, 0f, 0f);
            Gl.DrawBuffer(GLEnum.ColorAttachment3);
            Gl.Clear(ClearBufferMask.ColorBufferBit);
        }
        if (enabled && clear)
        {
            Gl.ClearColor(0f, 0f, 0f, 0f);
            Gl.DrawBuffer(GLEnum.ColorAttachment1);
            Gl.Clear(ClearBufferMask.ColorBufferBit);
            Gl.DrawBuffer(GLEnum.ColorAttachment2);
            Gl.Clear(ClearBufferMask.ColorBufferBit);
        }
        if (enabled || outlineNormals)
        {
            GLEnum* attachments = stackalloc GLEnum[] { GLEnum.ColorAttachment0,
                enabled ? GLEnum.ColorAttachment1 : GLEnum.None,
                enabled ? GLEnum.ColorAttachment2 : GLEnum.None,
                outlineNormals ? GLEnum.ColorAttachment3 : GLEnum.None };
            Gl.DrawBuffers(4, attachments);
            Gl.Disable(GLEnum.Blend, 1);
            Gl.Disable(GLEnum.Blend, 2);
            Gl.Disable(GLEnum.Blend, 3);
        }
        else
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
    }

    private unsafe void ApplyIndirectLightingPassGeneric(
        uint sceneFbo,
        uint sourceColorTex,
        uint depthTexture,
        uint compositeFbo,
        uint width,
        uint height,
        uint albedoTexture,
        uint radianceTexture,
        mat4 projection,
        PropertiesPanel? settings,
        RenderedPassMode passMode,
        bool preview = false)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.IndirectLighting);
        if (Gl == null || settings == null || passMode != RenderedPassMode.Combined)
            return;
        if (_indirectLightingShader == null || _indirectDenoiseShader == null || sourceColorTex == 0 || depthTexture == 0 ||
            albedoTexture == 0 || radianceTexture == 0 ||
            compositeFbo == 0 || width == 0 || height == 0)
            return;

        if (ScreenSpaceGiSettings.From(settings) is not { } gi)
            return;
        var (precision, strength, rayStep, blurRadius, denoiserStrength, bounces, divisor) = gi;
        uint indirectWidth = (width + divisor - 1) / divisor;
        uint indirectHeight = (height + divisor - 1) / divisor;
        ref var targets = ref (preview ? ref _previewIndirectTargets : ref _indirectTargets);
        if (targets.Width != indirectWidth || targets.Height != indirectHeight)
        {
            Gl.ActiveTexture(GLEnum.Texture0);
            InitGlowResources(ref targets.Fbo, ref targets.Texture, indirectWidth, indirectHeight, "Indirect lighting", hdr: true);
            InitGlowResources(ref targets.PingFbo, ref targets.PingTexture, indirectWidth, indirectHeight, "Indirect lighting ping", hdr: true);
            targets.Width = indirectWidth;
            targets.Height = indirectHeight;
        }

        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);
        mat4 inverseProjection = projection.Inverse;

        void Sampler(uint program, string name, int unit, uint texture)
        {
            Gl.ActiveTexture(GLEnum.Texture0 + unit);
            Gl.BindTexture(GLEnum.Texture2D, texture);
            int location = Gl.GetUniformLocation(program, name);
            if (location >= 0) Gl.Uniform1(location, unit);
        }
        void Float(uint program, string name, float value)
        {
            int location = Gl.GetUniformLocation(program, name);
            if (location >= 0) Gl.Uniform1(location, value);
        }
        void TexelSize(uint program, string name, uint w, uint h)
        {
            int location = Gl.GetUniformLocation(program, name);
            if (location >= 0) Gl.Uniform2(location, 1f / w, 1f / h);
        }
        void Matrix(uint program, string name, mat4 matrix)
        {
            int location = Gl.GetUniformLocation(program, name);
            if (location < 0) return;
            float[] values =
            [
                matrix.m00, matrix.m01, matrix.m02, matrix.m03,
                matrix.m10, matrix.m11, matrix.m12, matrix.m13,
                matrix.m20, matrix.m21, matrix.m22, matrix.m23,
                matrix.m30, matrix.m31, matrix.m32, matrix.m33
            ];
            fixed (float* data = values) Gl.UniformMatrix4(location, 1, false, data);
        }

        // Trace scene-linear outgoing diffuse/emissive light, never the fogged display image.
        Gl.Viewport(0, 0, indirectWidth, indirectHeight);
        uint indirectProgram = _indirectLightingShader.ShaderProgram;
        Gl.UseProgram(indirectProgram);
        Sampler(indirectProgram, "uScene", 0, radianceTexture);
        Sampler(indirectProgram, "uDepth", 1, depthTexture);
        Sampler(indirectProgram, "uAlbedo", 2, albedoTexture);
        Matrix(indirectProgram, "uProjection", projection);
        Matrix(indirectProgram, "uInverseProjection", inverseProjection);
        int sampleLoc = Gl.GetUniformLocation(indirectProgram, "uSampleCount");
        int previousLoc = Gl.GetUniformLocation(indirectProgram, "uHasPreviousBounce");
        TexelSize(indirectProgram, "uTexelSize", width, height);
        TexelSize(indirectProgram, "uOutputTexelSize", indirectWidth, indirectHeight);
        Float(indirectProgram, "uPrecision", precision);
        Float(indirectProgram, "uRayStep", rayStep);
        if (sampleLoc >= 0) Gl.Uniform1(sampleLoc, gi.Samples);

        Gl.BindVertexArray(_edgeVao);
        var current = (Fbo: targets.PingFbo, Texture: targets.PingTexture);
        var next = (Fbo: targets.Fbo, Texture: targets.Texture);
        for (int bounce = 0; bounce < bounces; bounce++)
        {
            Gl.BindFramebuffer(GLEnum.Framebuffer, next.Fbo);
            Sampler(indirectProgram, "uPreviousBounce", 3, current.Texture);
            if (previousLoc >= 0) Gl.Uniform1(previousLoc, bounce == 0 ? 0 : 1);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
            (current, next) = (next, current);
        }

        uint filterProgram = _indirectDenoiseShader.ShaderProgram;
        Gl.UseProgram(filterProgram);
        Sampler(filterProgram, "uDepth", 1, depthTexture);
        Sampler(filterProgram, "uAlbedo", 2, albedoTexture);
        Sampler(filterProgram, "uScene", 3, sourceColorTex);
        Matrix(filterProgram, "uInverseProjection", inverseProjection);
        TexelSize(filterProgram, "uTexelSize", width, height);
        TexelSize(filterProgram, "uOutputTexelSize", indirectWidth, indirectHeight);
        TexelSize(filterProgram, "uIndirectTexelSize", indirectWidth, indirectHeight);
        int modeLoc = Gl.GetUniformLocation(filterProgram, "uMode");
        if (modeLoc >= 0) Gl.Uniform1(modeLoc, 0);
        void Filter(uint input, uint target, float radius, float directionX, float directionY, float amount)
        {
            Gl.BindFramebuffer(GLEnum.Framebuffer, target);
            Sampler(filterProgram, "uIndirectTex", 0, input);
            Float(filterProgram, "uBlurRadius", radius);
            Float(filterProgram, "uDenoiseStrength", amount);
            int directionLoc = Gl.GetUniformLocation(filterProgram, "uDirection");
            if (directionLoc >= 0) Gl.Uniform2(directionLoc, directionX, directionY);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        }
        // Every blur stage rejects incompatible surfaces, not just the final denoiser.
        if (blurRadius > 0.001f)
        {
            Filter(current.Texture, next.Fbo, blurRadius, 1f, 0f, 200f);
            Filter(next.Texture, current.Fbo, blurRadius, 0f, 1f, 200f);
        }

        if (denoiserStrength > 0.001f)
        {
            Filter(current.Texture, next.Fbo, 1f, 0f, 0f, denoiserStrength);
            (current, next) = (next, current);
        }

        // Use the full-size post-processing scratch target before glow populates it.
        Gl.BindFramebuffer(GLEnum.Framebuffer, compositeFbo);
        Gl.Viewport(0, 0, width, height);
        TexelSize(filterProgram, "uOutputTexelSize", width, height);
        if (modeLoc >= 0) Gl.Uniform1(modeLoc, 1);
        Float(filterProgram, "uStrength", strength);
        Sampler(filterProgram, "uIndirectTex", 0, current.Texture);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, compositeFbo);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, sceneFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
            ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);

        Gl.BindVertexArray(0);
        for (int unit = 3; unit >= 1; unit--)
        {
            Gl.ActiveTexture(GLEnum.Texture0 + unit);
            Gl.BindTexture(GLEnum.Texture2D, 0);
        }
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.Disable(GLEnum.Blend);
        Gl.Enable(GLEnum.DepthTest);
        Gl.DepthFunc(GLEnum.Less);
        Gl.Enable(GLEnum.CullFace);
        Gl.CullFace(GLEnum.Back);
    }

    /// <summary>
    /// GI material data and the normal/reflectivity attachment follow the winning depth fragment, not display alpha
    /// blending; reflectivity is stored as alpha above one, which blending would also apply to the stored normal.
    /// </summary>
    private void DisableAuxiliaryBlending()
    {
        Gl.Disable(GLEnum.Blend, 1);
        Gl.Disable(GLEnum.Blend, 2);
        Gl.Disable(GLEnum.Blend, 3);
    }

    private void SortRenderItems(
        List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> items,
        vec3 cameraPosition, bool? translucentOnly)
    {
        _renderOrder.Clear();
        bool sorted = true;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!translucentOnly.HasValue || item.mesh.RequiresTranslucentPass == translucentOnly.Value)
            {
                var key = item.mesh.GetRenderSortKey(item.model, cameraPosition, item.sortDepth, i);
                if (sorted && _renderOrder.Count > 0 && _renderOrder[^1].CompareTo(key) > 0) sorted = false;
                _renderOrder.Add(key);
            }
        }
        if (!sorted) _renderOrder.Sort();
    }

    /// <summary>
    /// Matches Modelbench's render_world pipeline: parts are drawn once in
    /// ascending render-depth order with both blending and depth writes enabled.
    /// Thus a partially transparent earlier part leaves its colour on screen and
    /// its depth prevents later parts behind it from drawing. Fully transparent
    /// fragments are discarded by the material shader and write no depth.
    /// Texture-classified translucent surfaces are drawn last without depth writes.
    /// </summary>
    private void RenderDepthOrdered(
        mat4 view, mat4 proj,
        List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> renderItems,
        List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex, vec3 direction, float indirectEnergy,
            float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)> allLights,
        bool forceUnshaded,
        bool? translucentOnly = null, bool reflectionNormals = false)
    {
        // Shared across main, preview and feeds; includes stable render-depth sorting.
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.SceneDraw);
        using (FrameProfiler.Shared.Measure(ProfileStage.SceneSort))
        {
            vec3 cameraPosition = (view.Inverse * new vec4(0f, 0f, 0f, 1f)).xyz;
            SortRenderItems(renderItems, cameraPosition, translucentOnly);
        }
        _preparedMipmaps.Clear();
        // Selection depends only on this pass's light list and the exact mesh origin.
        _pointLightSelections.Clear();
        _pointLightSelectionIndices.Clear();
        using var uniformBatch = Mesh.BeginRenderBatch(Gl);
        Gl.Enable(GLEnum.Blend);
        Gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
        DisableAuxiliaryBlending();
        Gl.DepthMask(true);
        // Skip redundant GL state calls between consecutive meshes; Mesh.Render only changes the
        // depth mask for meshes that disable depth writes or tests, which invalidate the cache.
        bool? cachedDepthMask = true;
        bool? cachedColorMaskEnabled = null;
        bool? cachedReflectionNormalMask = null;
        MaterialBlendMode? cachedBlendMode = null;
        // Every mesh sees the same lights unless the scene has more than MaxLightsPerMesh of them.
        bool sharedLights = allLights.Count <= MaxLightsPerMesh;
        var reflectionSettings = MainViewport?.PropertiesPanel ?? PropertiesPanel;
        if (sharedLights && Mesh.InstancingEnabled && Mesh.InstancingReorder && !forceUnshaded)
            GatherInstanceRuns(renderItems);
        for (int orderIndex = 0; orderIndex < _renderOrder.Count; orderIndex++)
        {
            var (model, mesh, _, includeFog, blurTexture, textureMipmaps) = renderItems[_renderOrder[orderIndex].index];
            // Optical surfaces sample the scene already drawn, never the active framebuffer attachment.
            if (mesh.UsesScreenSpaceOptics && !mesh.IsFogVolume && !forceUnshaded)
            {
                CaptureShaderGraphBackdrop();
                if (mesh.UsesScreenSpaceReflections && Mesh.ShaderGraphSceneColorTexture != 0)
                    CaptureReflectionInputs(view, proj, reflectionSettings, reflectionNormals,
                        mesh.UsesDefaultWaterMaterial && Mesh.WaterSurface.MimicRtx);
            }
            // A fog volume is ray marched against the scene drawn so far: it needs that colour (for coloured
            // extinction), the scene depth and the range of the volume along every camera ray.
            bool fogVolume = false;
            if (mesh.IsFogVolume && !forceUnshaded)
            {
                CaptureShaderGraphBackdrop();
                fogVolume = CaptureFogVolumeInputs(mesh, model, view, proj);
                // The range pass enables blending on every draw buffer.
                DisableAuxiliaryBlending();
                cachedBlendMode = null;
            }
            bool translucent = mesh.RequiresTranslucentPass;
            bool depthMask = !translucent && !mesh.DepthWriteDisabled;
            if (cachedDepthMask != depthMask)
            {
                Gl.DepthMask(depthMask);
                cachedDepthMask = depthMask;
            }
            bool writeReflectionNormal = depthMask && !mesh.DepthTestDisabled && !fogVolume;
            if (reflectionNormals && cachedReflectionNormalMask != writeReflectionNormal)
            {
                Gl.ColorMask(3, writeReflectionNormal, writeReflectionNormal, writeReflectionNormal, writeReflectionNormal);
                cachedReflectionNormalMask = writeReflectionNormal;
            }
            if (cachedColorMaskEnabled != !translucent)
            {
                Gl.ColorMask(1, !translucent, !translucent, !translucent, !translucent);
                Gl.ColorMask(2, !translucent, !translucent, !translucent, !translucent);
                cachedColorMaskEnabled = !translucent;
            }
            if (cachedBlendMode != mesh.BlendMode)
            {
                Mesh.ApplyBlendMode(Gl, mesh.BlendMode);
                cachedBlendMode = mesh.BlendMode;
            }
            if (fogVolume)
            {
                // The shader returns premultiplied in-scattered light and the opacity of the medium, so
                // the result is light + transmittance * what is behind, whatever the material blend mode.
                Gl.BlendEquation(GLEnum.FuncAdd);
                Gl.BlendFuncSeparate(GLEnum.One, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);
                cachedBlendMode = null;
            }
            SelectPointLightsForMesh(new vec3(model.m30, model.m31, model.m32), allLights, cacheSelection: true);
            int combinedEnd = orderIndex + 1;
            _combinedMeshes.Clear();
            _combinedMeshes.Add(mesh);
            int combinedVertices = mesh.Vertices.Count;
            while (combinedEnd < _renderOrder.Count)
            {
                var next = renderItems[_renderOrder[combinedEnd].index];
                if (next.model != model || next.includeFog != includeFog || next.blurTexture != blurTexture ||
                    next.textureMipmaps != textureMipmaps || !mesh.CanCombineGeometryWith(next.mesh) ||
                    next.mesh.Vertices.Count > 1_000_000 - combinedVertices)
                    break;
                _combinedMeshes.Add(next.mesh);
                combinedVertices += next.mesh.Vertices.Count;
                combinedEnd++;
            }
            if (combinedEnd - orderIndex > 1)
            {
                mesh.PrepareCombinedGeometry(_combinedMeshes);
                try
                {
                    RenderMeshWithModeOverride(mesh, model, view, proj, forceUnshaded, includeFog, blurTexture,
                        textureMipmaps, _preparedMipmaps);
                }
                finally { Mesh.ClearPendingCombinedGeometry(); }
                FrameProfiler.Shared.Count(ProfileCounter.CombinedGeometryDrawCalls);
                FrameProfiler.Shared.Count(ProfileCounter.CombinedGeometryMeshes, combinedEnd - orderIndex);
                FrameProfiler.Shared.Count(ProfileCounter.MeshesSubmitted, combinedEnd - orderIndex - 1);
                orderIndex = combinedEnd - 1;
                if (mesh.DepthWriteDisabled || mesh.DepthTestDisabled) cachedDepthMask = null;
                continue;
            }
            // Consecutive identical meshes (same geometry and shading state) draw as one instanced call.
            // Instances render in submission order, so blending and depth results are unchanged.
            int runEnd = orderIndex + 1;
            // The vertex-count test is the cheap early-out; most neighbours differ.
            if (sharedLights && Mesh.InstancingEnabled && !forceUnshaded && runEnd < _renderOrder.Count &&
                renderItems[_renderOrder[runEnd].index].mesh.Vertices.Count == mesh.Vertices.Count &&
                mesh.IsInstanceable)
            {
                _instanceModels.Clear();
                _instanceModels.Add(model);
                while (runEnd < _renderOrder.Count)
                {
                    var next = renderItems[_renderOrder[runEnd].index];
                    if (next.includeFog != includeFog || next.blurTexture != blurTexture ||
                        next.textureMipmaps != textureMipmaps || !mesh.CanInstanceWith(next.mesh))
                        break;
                    _instanceModels.Add(next.model);
                    runEnd++;
                }
            }
            if (runEnd - orderIndex > 1)
            {
                Mesh.SetPendingInstances(_instanceModels);
                try
                {
                    RenderMeshWithModeOverride(mesh, model, view, proj, forceUnshaded, includeFog, blurTexture, textureMipmaps, _preparedMipmaps);
                }
                finally { Mesh.SetPendingInstances(null); }
                FrameProfiler.Shared.Count(ProfileCounter.InstancedDrawCalls);
                FrameProfiler.Shared.Count(ProfileCounter.InstancedMeshes, runEnd - orderIndex);
                FrameProfiler.Shared.Count(ProfileCounter.MeshesSubmitted, runEnd - orderIndex - 1);
                orderIndex = runEnd - 1;
            }
            else
                RenderMeshWithModeOverride(mesh, model, view, proj, forceUnshaded, includeFog, blurTexture, textureMipmaps, _preparedMipmaps);
            if (mesh.DepthWriteDisabled || mesh.DepthTestDisabled || fogVolume)
                cachedDepthMask = null;
            if (fogVolume)
            {
                Mesh.FogVolumeRangeTexture = 0;
                Mesh.FogVolumeSceneDepthTexture = 0;
            }
        }
        Gl.DepthMask(true);
        Mesh.FogVolumeRangeTexture = 0;
        Mesh.FogVolumeSceneDepthTexture = 0;
        Mesh.ShaderGraphSceneColorTexture = 0;
        Mesh.ReflectionDepthTexture = Mesh.ReflectionNormalTexture = 0;
        Gl.ColorMask(1, true, true, true, true);
        Gl.ColorMask(2, true, true, true, true);
        if (reflectionNormals) Gl.ColorMask(3, true, true, true, true);
        Gl.BlendEquation(GLEnum.FuncAdd);
        Gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
        Gl.Disable(GLEnum.Blend);
    }

    private readonly Dictionary<object, List<int>> _instanceGroups = new();
    private readonly List<Mesh> _combinedMeshes = new();
    private readonly List<List<int>> _instanceGroupPool = new();
    private readonly List<(bool ignoresDepth, bool translucent, float depth, float distance, int index)> _gatheredOrder = new();
    private bool[] _gathered = [];

    /// <summary>
    /// Moves each later mesh that can share an instanced draw with an earlier one to directly behind it.
    /// </summary>
    private void GatherInstanceRuns(
        List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> renderItems)
    {
        int count = _renderOrder.Count;
        if (_gathered.Length < count) _gathered = new bool[Math.Max(count, _gathered.Length * 2)];
        Array.Clear(_gathered, 0, count);
        foreach (var list in _instanceGroups.Values) { list.Clear(); _instanceGroupPool.Add(list); }
        _instanceGroups.Clear();
        bool anyGroup = false;
        for (int position = 0; position < count; position++)
        {
            var key = _renderOrder[position];
            if (key.ignoresDepth || key.translucent) continue;
            object? geometry = renderItems[key.index].mesh.InstanceGeometryKey;
            if (geometry == null) continue;
            if (!_instanceGroups.TryGetValue(geometry, out var positions))
            {
                if (_instanceGroupPool.Count > 0)
                {
                    positions = _instanceGroupPool[^1];
                    _instanceGroupPool.RemoveAt(_instanceGroupPool.Count - 1);
                }
                else positions = new List<int>();
                _instanceGroups[geometry] = positions;
            }
            positions.Add(position);
            anyGroup |= positions.Count > 1;
        }
        if (!anyGroup) return;

        _gatheredOrder.Clear();
        for (int position = 0; position < count; position++)
        {
            if (_gathered[position]) continue;
            var key = _renderOrder[position];
            _gatheredOrder.Add(key);
            if (key.ignoresDepth || key.translucent) continue;
            var head = renderItems[key.index];
            object? geometry = head.mesh.InstanceGeometryKey;
            if (geometry == null || !_instanceGroups.TryGetValue(geometry, out var positions) || positions.Count < 2)
                continue;
            foreach (int other in positions)
            {
                if (other <= position || _gathered[other]) continue;
                var item = renderItems[_renderOrder[other].index];
                if (item.includeFog != head.includeFog || item.blurTexture != head.blurTexture ||
                    item.textureMipmaps != head.textureMipmaps || !head.mesh.CanInstanceWith(item.mesh))
                    continue;
                _gathered[other] = true;
                _gatheredOrder.Add(_renderOrder[other]);
            }
        }
        _renderOrder.Clear();
        _renderOrder.AddRange(_gatheredOrder);
    }

    private uint _graphBackdropFbo, _graphBackdropTex;
    private int _graphBackdropWidth, _graphBackdropHeight;
    private uint _reflectionFbo, _reflectionDepthTex, _reflectionNormalTex;
    private int _reflectionWidth, _reflectionHeight;
    private bool _reflectionUnsupported;
    private int _reflectionTextureUnits;

    private unsafe void CaptureReflectionInputs(mat4 view, mat4 proj, PropertiesPanel? settings, bool reflectionNormals,
        bool needsPixelDepth)
    {
        var (traceSettings, divisor) = ResolveReflectionTrace(settings, reflectionNormals);
        int bounces = (int)traceSettings.w;
        Mesh.ReflectionTraceSettings = traceSettings with { w = 0 };
        Mesh.ReflectionDepthTexture = Mesh.ReflectionNormalTexture = 0;
        if (_reflectionUnsupported) return;
        if (_reflectionTextureUnits == 0) Gl.GetInteger(GLEnum.MaxTextureImageUnits, out _reflectionTextureUnits);
        if (_reflectionTextureUnits <= Mesh.FogVolumeSceneDepthUnit)
        {
            _reflectionUnsupported = true;
            Console.Error.WriteLine("Reflection tracing needs 18 texture units; using backdrop reflections.");
            return;
        }

        if (needsPixelDepth) divisor = 1;
        int width = Math.Max(1, (_graphBackdropWidth + divisor - 1) / divisor);
        int height = Math.Max(1, (_graphBackdropHeight + divisor - 1) / divisor);
        Gl.GetInteger(GLEnum.DrawFramebufferBinding, out int drawFbo);
        Gl.GetInteger(GLEnum.ReadFramebufferBinding, out int readFbo);
        if (_reflectionWidth != width || _reflectionHeight != height)
        {
            if (_reflectionFbo == 0)
            {
                _reflectionFbo = Gl.GenFramebuffer();
                _reflectionDepthTex = Gl.GenTexture();
                _reflectionNormalTex = Gl.GenTexture();
            }
            Gl.GetInteger(GLEnum.TextureBinding2D, out int previousTexture);
            AllocateSnapshotTexture(_reflectionDepthTex, width, height, InternalFormat.DepthComponent24,
                PixelFormat.DepthComponent, GLEnum.UnsignedInt);
            AllocateSnapshotTexture(_reflectionNormalTex, width, height, InternalFormat.Rgba16f,
                PixelFormat.Rgba, GLEnum.HalfFloat);
            Gl.BindTexture(GLEnum.Texture2D, (uint)previousTexture);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _reflectionFbo);
            Gl.FramebufferTexture2D(GLEnum.DrawFramebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _reflectionDepthTex, 0);
            Gl.FramebufferTexture2D(GLEnum.DrawFramebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, _reflectionNormalTex, 0);
            if (Gl.CheckFramebufferStatus(GLEnum.DrawFramebuffer) != GLEnum.FramebufferComplete)
            {
                Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
                _reflectionUnsupported = true;
                Console.Error.WriteLine("Reflection trace framebuffer is incomplete; using backdrop reflections.");
                return;
            }
            (_reflectionWidth, _reflectionHeight) = (width, height);
        }

        bool scissor = Gl.IsEnabled(EnableCap.ScissorTest);
        if (scissor) Gl.Disable(EnableCap.ScissorTest);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)drawFbo);
        Gl.GetInteger(GLEnum.ReadBuffer, out int readBuffer);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _reflectionFbo);
        var mask = ClearBufferMask.DepthBufferBit;
        if (bounces > 1)
        {
            Gl.ReadBuffer(GLEnum.ColorAttachment3);
            mask |= ClearBufferMask.ColorBufferBit;
        }
        int x = (int)Mesh.OpticsViewportOrigin.x, y = (int)Mesh.OpticsViewportOrigin.y;
        Gl.BlitFramebuffer(x, y, x + _graphBackdropWidth, y + _graphBackdropHeight,
            0, 0, width, height, mask, GLEnum.Nearest);
        Gl.ReadBuffer((GLEnum)readBuffer);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFbo);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
        if (scissor) Gl.Enable(EnableCap.ScissorTest);

        Mesh.ReflectionDepthTexture = _reflectionDepthTex;
        Mesh.ReflectionNormalTexture = bounces > 1 ? _reflectionNormalTex : 0;
        Mesh.ReflectionInverseViewProj = (proj * view).Inverse;
        Mesh.ReflectionTraceSettings = traceSettings;
    }

    /// <summary>
    /// Screen-space reflection quality shared by both raster backends: (steps, edge fade, thickness in blocks, bounces) and
    /// the depth/normal snapshot's resolution divisor. Extra bounces need the scene's normal and reflectivity attachment.
    /// </summary>
    internal static (vec4 Trace, int Divisor) ResolveReflectionTrace(PropertiesPanel? settings, bool reflectionNormals)
    {
        int divisor = PropertiesPanel.NormalizeRenderResolutionDivisor(settings?.ReflectionResolutionDivisor ?? 1);
        float precision = Math.Clamp(settings?.ReflectionPrecision ?? 0.5f, 0f, 1f);
        int steps = (int)MathF.Round((16f + 80f * precision) / divisor);
        int bounces = reflectionNormals ? Math.Clamp(settings?.ReflectionBounces ?? 1, 1, PropertiesPanel.MaxReflectionBounces) : 1;
        return (new vec4(steps, Math.Clamp(settings?.ReflectionEdgeFade ?? 0f, 0f, 1f),
            Math.Clamp(settings?.ReflectionThickness ?? 0.2f, 0.01f, 4f), bounces), divisor);
    }

    private unsafe void AllocateSnapshotTexture(uint texture, int width, int height, InternalFormat format,
        PixelFormat pixelFormat, GLEnum pixelType)
    {
        Gl.BindTexture(GLEnum.Texture2D, texture);
        Gl.TexImage2D(GLEnum.Texture2D, 0, format, (uint)width, (uint)height, 0, pixelFormat, pixelType, null);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMaxLevel, 0);
    }

    /// <summary>
    /// Copies colour attachment 0 of the bound scene framebuffer for screen-space refraction by
    /// transmissive custom shaders. Leaves the framebuffer bindings and read buffer unchanged.
    /// </summary>
    private unsafe void CaptureShaderGraphBackdrop()
    {
        Mesh.InvalidateBatchTextureCache();
        Mesh.ShaderGraphSceneColorTexture = 0;
        Gl.GetInteger(GLEnum.DrawFramebufferBinding, out int drawFbo);
        if (drawFbo == 0) return;
        Span<int> viewport = stackalloc int[4];
        Gl.GetInteger(GLEnum.Viewport, viewport);
        int width = viewport[2], height = viewport[3];
        if (width <= 0 || height <= 0) return;
        if (_graphBackdropTex == 0 || _graphBackdropWidth != width || _graphBackdropHeight != height)
        {
            if (_graphBackdropTex == 0) _graphBackdropTex = Gl.GenTexture();
            if (_graphBackdropFbo == 0) _graphBackdropFbo = Gl.GenFramebuffer();
            Gl.GetInteger(GLEnum.TextureBinding2D, out int previousTexture);
            Gl.BindTexture(GLEnum.Texture2D, _graphBackdropTex);
            Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba16f, (uint)width, (uint)height, 0,
                PixelFormat.Rgba, PixelType.HalfFloat, null);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
            Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMaxLevel, 0);
            Gl.BindTexture(GLEnum.Texture2D, (uint)previousTexture);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _graphBackdropFbo);
            Gl.FramebufferTexture2D(GLEnum.DrawFramebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, _graphBackdropTex, 0);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
            (_graphBackdropWidth, _graphBackdropHeight) = (width, height);
        }
        Gl.GetInteger(GLEnum.ReadFramebufferBinding, out int readFbo);
        bool scissor = Gl.IsEnabled(EnableCap.ScissorTest);
        if (scissor) Gl.Disable(EnableCap.ScissorTest);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)drawFbo);
        Gl.GetInteger(GLEnum.ReadBuffer, out int readBuffer);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _graphBackdropFbo);
        Gl.BlitFramebuffer(viewport[0], viewport[1], viewport[0] + width, viewport[1] + height,
            0, 0, width, height, ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
        Gl.ReadBuffer((GLEnum)readBuffer);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFbo);
        if (scissor) Gl.Enable(EnableCap.ScissorTest);
        Mesh.ShaderGraphSceneColorTexture = _graphBackdropTex;
        Mesh.OpticsViewportOrigin = new vec2(viewport[0], viewport[1]);
    }

    private uint _fogRangeFbo, _fogRangeTex, _fogDepthFbo, _fogDepthTex;
    private int _fogWidth, _fogHeight;
    private bool _fogUnsupported;

    /// <summary>
    /// Prepares the inputs the shader needs to ray march <paramref name="mesh"/>, a fog volume, against the
    /// scene drawn so far: a copy of the scene depth and, per pixel, the nearest outward-facing and farthest
    /// inward-facing surface of the volume (see <see cref="Mesh.FogVolumeRangeTexture"/>). Leaves the
    /// framebuffer bindings, viewport and scissor state as they were. Returns false when the volume has to
    /// draw as a plain translucent shell instead.
    /// </summary>
    private unsafe bool CaptureFogVolumeInputs(Mesh mesh, mat4 model, mat4 view, mat4 proj)
    {
        Mesh.FogVolumeRangeTexture = 0;
        Mesh.FogVolumeSceneDepthTexture = 0;
        if (_fogUnsupported) return false;
        Gl.GetInteger(GLEnum.DrawFramebufferBinding, out int drawFbo);
        if (drawFbo == 0) return false;
        Gl.GetInteger(GLEnum.MaxTextureImageUnits, out int textureUnits);
        if (textureUnits <= Mesh.FogVolumeSceneDepthUnit)
        {
            _fogUnsupported = true;
            Console.Error.WriteLine("Fog volumes need 18 texture units; drawing them as translucent shells.");
            return false;
        }
        Span<int> viewport = stackalloc int[4];
        Gl.GetInteger(GLEnum.Viewport, viewport);
        int width = viewport[2], height = viewport[3];
        if (width <= 0 || height <= 0) return false;
        Mesh.InvalidateBatchTextureCache();

        Gl.GetInteger(GLEnum.ReadFramebufferBinding, out int readFbo);
        Gl.GetInteger(GLEnum.ReadBuffer, out int readBuffer);
        if (_fogRangeTex == 0 || _fogWidth != width || _fogHeight != height)
        {
            Gl.GetInteger(GLEnum.TextureBinding2D, out int previousTexture);
            if (_fogRangeTex == 0)
            {
                _fogRangeTex = Gl.GenTexture();
                _fogDepthTex = Gl.GenTexture();
                _fogRangeFbo = Gl.GenFramebuffer();
                _fogDepthFbo = Gl.GenFramebuffer();
            }
            AllocateSnapshotTexture(_fogRangeTex, width, height, InternalFormat.Rgba32f, PixelFormat.Rgba, GLEnum.Float);
            AllocateSnapshotTexture(_fogDepthTex, width, height, InternalFormat.DepthComponent24, PixelFormat.DepthComponent, GLEnum.UnsignedInt);
            Gl.BindTexture(GLEnum.Texture2D, (uint)previousTexture);
            Gl.BindFramebuffer(GLEnum.Framebuffer, _fogRangeFbo);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, _fogRangeTex, 0);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            bool complete = Gl.CheckFramebufferStatus(GLEnum.Framebuffer) == GLEnum.FramebufferComplete;
            Gl.BindFramebuffer(GLEnum.Framebuffer, _fogDepthFbo);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _fogDepthTex, 0);
            Gl.DrawBuffer(GLEnum.None);
            Gl.ReadBuffer(GLEnum.None);
            complete &= Gl.CheckFramebufferStatus(GLEnum.Framebuffer) == GLEnum.FramebufferComplete;
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFbo);
            Gl.ReadBuffer((GLEnum)readBuffer);
            (_fogWidth, _fogHeight) = (width, height);
            if (!complete)
            {
                _fogUnsupported = true;
                Console.Error.WriteLine("Fog volume framebuffers are incomplete; drawing volumes as translucent shells.");
                return false;
            }
        }

        bool scissor = Gl.IsEnabled(EnableCap.ScissorTest);
        if (scissor) Gl.Disable(EnableCap.ScissorTest);

        // Scene depth: volumes write none, so this holds the opaque surfaces that end a camera ray inside one.
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)drawFbo);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _fogDepthFbo);
        Gl.BlitFramebuffer(viewport[0], viewport[1], viewport[0] + width, viewport[1] + height,
            0, 0, width, height, ClearBufferMask.DepthBufferBit, GLEnum.Nearest);

        // Range pass: the maximum over inward-facing and the minimum over outward-facing surface distances.
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _fogRangeFbo);
        Gl.Viewport(0, 0, (uint)width, (uint)height);
        Gl.ColorMask(0, true, true, true, true);
        Span<float> empty = stackalloc float[] { 0f, 0f, 0f, 1e30f };
        Gl.ClearBuffer(GLEnum.Color, 0, empty);
        Gl.Enable(GLEnum.Blend);
        Gl.BlendEquationSeparate(GLEnum.Max, GLEnum.Min);
        Gl.BlendFuncSeparate(GLEnum.One, GLEnum.One, GLEnum.One, GLEnum.One);
        Mesh.FogVolumeRangePass = true;
        try { mesh.Render(model, view, proj, null, useSceneLighting: false); }
        finally { Mesh.FogVolumeRangePass = false; }
        Gl.BlendEquationSeparate(GLEnum.FuncAdd, GLEnum.FuncAdd);
        Gl.BlendFuncSeparate(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);

        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFbo);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFbo);
        Gl.ReadBuffer((GLEnum)readBuffer);
        Gl.Viewport(viewport[0], viewport[1], (uint)width, (uint)height);
        if (scissor) Gl.Enable(EnableCap.ScissorTest);
        Mesh.InvalidateBatchTextureCache();

        Mesh.FogVolumeRangeTexture = _fogRangeTex;
        Mesh.FogVolumeSceneDepthTexture = _fogDepthTex;
        Mesh.FogVolumeOrigin = new vec2(viewport[0], viewport[1]);
        Mesh.FogVolumeInverseViewProj = (proj * view).Inverse;
        return true;
    }

    private static void RenderMeshWithModeOverride(
        Mesh mesh,
        mat4 model,
        mat4 view,
        mat4 proj,
        bool forceUnshaded,
        bool includeFog = true,
        bool blurTexture = false,
        bool textureMipmaps = false,
        HashSet<uint>? preparedMipmaps = null)
    {
        // Counts helper submissions, including ground, but not direct overlay/shadow/pick draws.
        FrameProfiler.Shared.Count(ProfileCounter.MeshesSubmitted);
        bool previousUnlit = mesh.Unlit;
        bool previousIncludeFog = mesh.IncludeInFog;
        bool previousBlurTexture = mesh.BlurTexture;
        bool previousTextureMipmaps = mesh.TextureMipmaps;

        mesh.IncludeInFog = includeFog;
        mesh.BlurTexture = blurTexture;
        mesh.TextureMipmaps = textureMipmaps;

        if (forceUnshaded)
            mesh.Unlit = true;

        mesh.Render(model, view, proj, preparedMipmaps);

        if (forceUnshaded)
            mesh.Unlit = previousUnlit;

        mesh.IncludeInFog = previousIncludeFog;
        mesh.BlurTexture = previousBlurTexture;
        mesh.TextureMipmaps = previousTextureMipmaps;
    }

    /// <summary>
    /// Recursively collects (worldMatrix, mesh) pairs from every visible node in the
    /// scene hierarchy.  Each node uses its own <see cref="SceneObject.GetWorldMatrix"/>
    /// so that child nodes are correctly positioned relative to their parents.
    /// </summary>
    private void CollectRenderPairs(
        IEnumerable<SceneObject> objects,
        vec3 camPos,
        SceneRenderMode renderMode,
        Frustum frustum,
        List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> renderItems,
        List<(mat4 model, Mesh mesh, float sortDepth, bool includeFog, bool blurTexture, bool textureMipmaps)> renderItemsNoAo,
        List<(mat4 model, Mesh mesh)> overlays,
        RenderBoneDictionary? boneDict = null)
    {
        foreach (var obj in objects)
        {
            FrameProfiler.Shared.Count(ProfileCounter.SceneNodesVisited);
            if (!obj.GetEffectiveVisibility()) continue;
            if (!ShouldRenderInQuality(obj, renderMode)) continue;
            obj.UpdateBevelGeometry();

            // Hidden nodes suppress only their own meshes, not explicitly shown descendants.
            var localBoneDict = boneDict ?? new RenderBoneDictionary(obj);
            if (!IsObjectVisible(obj))
            {
                CollectRenderPairs(obj.Children, camPos, renderMode, frustum, renderItems, renderItemsNoAo, overlays, localBoneDict);
                continue;
            }

            mat4 sourceModel = GetRenderableWorldMatrix(obj, camPos);
            bool invertFaces = obj.GetEffectiveInvertFaces();
            var modifierOwner = MainViewport ?? this;
            modifierOwner._modifierEvaluation ??= new ModifierEvaluation(modifierOwner.SceneObjects);
            var deltas = modifierOwner._modifierEvaluation.GetDeltas(obj);
            for (int deltaIndex = 0; deltaIndex < deltas.Count; deltaIndex++)
            {
                mat4 delta = deltas[deltaIndex];
                mat4 model = delta == mat4.Identity
                    ? sourceModel
                    : GetRenderableWorldMatrixForInstance(obj, camPos, delta);
                float scale = MathF.Max(
                    new vec3(model.m00, model.m10, model.m20).Length,
                    MathF.Max(
                        new vec3(model.m01, model.m11, model.m21).Length,
                        new vec3(model.m02, model.m12, model.m22).Length));

                // Only this node's own Visuals — not its descendants.
                var visuals = obj.Visuals;
                for (int visualIndex = 0; visualIndex < visuals.Count; visualIndex++)
                {
                    var mesh = visuals[visualIndex];
                    if (mesh.PickOnly) continue;
                    mesh.DepthWriteDisabled = obj.IgnoreDepth;
                    mesh.CullFrontFaces = invertFaces;

                    // Frustum culling: test mesh bounding sphere against the view frustum.
                    // Overlay / always-visible meshes skip the test.
                    if (!mesh.DepthTestDisabled)
                    {
                        vec3 worldCenter = new vec3((model * new vec4(mesh.BoundingSphereCenter, 1f)).xyz);
                        float worldRadius = mesh.BoundingSphereRadius * scale + mesh.WindBoundsPadding;
                        if (!frustum.TestSphere(worldCenter, worldRadius))
                            continue;
                    }

                    if (mesh.IsSkinned)
                        UpdateBoneMatrices(mesh, sourceModel, localBoneDict.Value);

                    // Overlay meshes (e.g. camera icon) are collected separately so
                    // they can be shown/hidden with the Overlays toggle and are never
                    // fed into the normal depth-sorted scene passes.
                    if (mesh.DepthTestDisabled)
                    {
                        overlays.Add((model, mesh));
                        continue;
                    }

                    var targetList = obj.IncludeInAmbientOcclusion && !obj.IgnoreDepth
                        ? renderItems
                        : renderItemsNoAo;
                    targetList.Add((
                        model,
                        mesh,
                        mesh.SortDepth + obj.RenderDepthOffset,
                        obj.IncludeInFog,
                        obj.BlurTexture,
                        obj.TextureMipmaps));
                }
            }

            // Recurse into children so each child uses its own world matrix.
            CollectRenderPairs(obj.Children, camPos, renderMode, frustum, renderItems, renderItemsNoAo, overlays, localBoneDict);
        }
    }

    private static mat4 GetRenderableWorldMatrix(SceneObject obj, vec3 cameraPos)
    {
        return GetRenderableWorldMatrixForInstance(obj, cameraPos, mat4.Identity);
    }

    private static mat4 GetRenderableWorldMatrixForInstance(SceneObject obj, vec3 cameraPos, mat4 delta)
    {
        mat4 world = delta * obj.GetWorldMatrix();

        bool isItem = string.Equals(obj.SpawnCategory, "Items", StringComparison.OrdinalIgnoreCase);
        if (isItem && !obj.ItemBounce && !obj.ItemSpin && !obj.ItemFaceCamera)
            return world;
        bool faceCamera = isItem ? obj.ItemFaceCamera :
            string.Equals(obj.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            (obj.PrimitivePlaneFaceCamera && string.Equals(obj.ObjectType, "Plane", StringComparison.OrdinalIgnoreCase)
             || obj.TextMeshFaceCamera && string.Equals(obj.ObjectType, "Text Mesh", StringComparison.OrdinalIgnoreCase));
        float seconds = isItem ? GetTimelineEffectTimeSeconds() : 0f;
        mat4 bounce = isItem && obj.ItemBounce
            ? mat4.Translate(new vec3(0f, 0.1f * MathF.Sin(MathF.Tau * seconds), 0f))
            : mat4.Identity;
        if (isItem && !faceCamera)
        {
            mat4 spin = obj.ItemSpin ? mat4.RotateY(MathF.Tau * seconds / 4f) : mat4.Identity;
            return bounce * delta * obj.GetWorldMatrixNoPivot() * spin * mat4.Translate(obj.PivotOffset);
        }
        if (!faceCamera ||
            obj.Visuals.Count == 0)
            return world;

        // The billboard is rebuilt around the logical pivot, not the already
        // offset mesh center; applying PivotOffset twice shifts the plane.
        world = bounce * delta * obj.GetWorldMatrixNoPivot();
        vec3 worldPos = new vec3(world.m30, world.m31, world.m32);
        vec3 toCamera = cameraPos - worldPos;
        if (toCamera.LengthSqr <= 1e-10f)
            toCamera = new vec3(0f, 0f, -1f);

        vec3 forward = toCamera.Normalized;
        vec3 upRef = vec3.UnitY;
        if (MathF.Abs(vec3.Dot(forward, upRef)) > 0.999f)
            upRef = new vec3(0f, 0f, 1f);

        vec3 right = vec3.Cross(upRef, forward).Normalized;
        vec3 up = vec3.Cross(forward, right).Normalized;
        bool horizontalPlane = obj.Visuals.OfType<PlaneMesh>().FirstOrDefault()?.Orientation == PlaneOrientation.XZ;
        vec3 localY = horizontalPlane ? forward : up;
        vec3 localZ = horizontalPlane ? -up : forward;

        vec3 row0 = new vec3(world.m00, world.m01, world.m02);
        vec3 row1 = new vec3(world.m10, world.m11, world.m12);
        vec3 row2 = new vec3(world.m20, world.m21, world.m22);
        vec3 scale = new vec3(
            MathF.Max(row0.Length, 1e-6f),
            MathF.Max(row1.Length, 1e-6f),
            MathF.Max(row2.Length, 1e-6f));

        mat4 rotation = mat4.Identity;
        rotation.m00 = right.x; rotation.m01 = right.y; rotation.m02 = right.z;
        rotation.m10 = localY.x; rotation.m11 = localY.y; rotation.m12 = localY.z;
        rotation.m20 = localZ.x; rotation.m21 = localZ.y; rotation.m22 = localZ.z;

        mat4 translation = mat4.Translate(worldPos);
        mat4 scaling = mat4.Scale(scale);
        mat4 pivot = mat4.Translate(obj.PivotOffset);
        mat4 roll = obj is ParticleSpriteSceneObject sprite ? mat4.RotateZ(sprite.RollRadians) : mat4.Identity;
        return translation * rotation * roll * scaling * pivot;
    }

    private void UpdateProceduralEffects(IReadOnlyList<SceneObject> objects, float seconds)
    {
        float framerate = Timeline.Instance?.Framerate ?? 30f;
        List<FluidSceneObject>? fluids = null;
        CollectActiveFluids(objects);
        IReadOnlyList<ClothTriangle> colliders = [];
        if (fluids != null)
        {
            var allObjects = EnumerateClothObjects(objects).ToArray();
            colliders = CollectClothColliders(allObjects, fluids.SelectMany(fluid => fluid.Visuals).ToHashSet());
        }
        Update(objects, seconds, colliders);

        void CollectActiveFluids(IReadOnlyList<SceneObject> nodes)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                var obj = nodes[i];
                if (obj is FluidSceneObject fluid && fluid.Settings.MeshCollisions &&
                    fluid.GetEffectiveVisibility() && !fluid.HasValidBake(framerate))
                    (fluids ??= new()).Add(fluid);
                CollectActiveFluids(obj.Children);
            }
        }

        void Update(IReadOnlyList<SceneObject> nodes, float time, IReadOnlyList<ClothTriangle> triangles)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                var obj = nodes[i];
                if (obj is FluidSceneObject fluid)
                    fluid.EvaluateGeometry(time, fluid.Settings.MeshCollisions ? triangles : null, framerate);
                if (obj is ProceduralEffectSceneObject effect)
                    effect.EvaluateGeometry(time);
                if (obj is PathSceneObject path)
                    path.EvaluateGeometry();
                Update(obj.Children, time, triangles);
            }
        }
    }

    private IReadOnlyList<ClothTriangle>? _particleColliderSnapshot;
    private bool _updatingParticleSpawners;

    internal IReadOnlyList<ClothTriangle> GetParticleColliders()
    {
        if (_particleColliderSnapshot != null) return _particleColliderSnapshot;
        var objects = EnumerateClothObjects(SceneObjects).Where(obj => !obj.IsRuntimeTransient).ToArray();
        var snapshot = CollectClothColliders(objects, [], []);
        if (_updatingParticleSpawners) _particleColliderSnapshot = snapshot;
        return snapshot;
    }

    private void UpdateParticleSpawners(IReadOnlyList<SceneObject> objects, float deltaTime, bool timelinePlaying)
    {
        if (SpawnMenu == null)
            return;

        SelectionManager? selection = SelectionManager.Instance;
        float timelineSeconds = GetTimelineEffectTimeSeconds();
        _particleSpawnersToUpdate.Clear();
        _updatingParticleSpawners = true;
        try
        {
            // Discover first: simulation can insert/remove roots and child nodes.
            CollectParticleSpawners(objects, _particleSpawnersToUpdate);
            foreach (var spawner in _particleSpawnersToUpdate)
            {
                spawner.ApplyPerformanceLimit();
                bool previewSelected = ParticlePreviewEnabled &&
                                       selection != null &&
                                       selection.IsSelected(spawner);

                if (spawner.TerrainDebris != null)
                    spawner.SimulateTerrainDebris(Timeline.Instance?.CurrentFrame ?? 0,
                        MathF.Max(1f, Timeline.Instance?.Framerate ?? 30f), this, SpawnMenu);
                else if (timelinePlaying || !previewSelected && spawner.Preset != null)
                    spawner.SimulateToTime(timelineSeconds, this, SpawnMenu);
                else if (previewSelected)
                    spawner.Step(deltaTime, this, SpawnMenu);
            }
        }
        finally
        {
            _updatingParticleSpawners = false;
            _particleColliderSnapshot = null;
            _particleSpawnersToUpdate.Clear();
        }
    }

    internal static void CollectParticleSpawners(IReadOnlyList<SceneObject> objects, List<ParticleSpawnerSceneObject> result)
    {
        for (int i = 0; i < objects.Count; i++)
            if (objects[i].GetEffectiveVisibility())
                Collect(objects[i], result);

        static void Collect(SceneObject obj, List<ParticleSpawnerSceneObject> result)
        {
            // Preserve the original authored-invisible-parent subtree pruning.
            if (!obj.ObjectVisible) return;
            if (obj is ParticleSpawnerSceneObject spawner && !spawner.IsRuntimeTransient)
                result.Add(spawner);
            var children = obj.Children;
            for (int i = 0; i < children.Count; i++)
                Collect(children[i], result);
        }
    }

    /// <summary>
    /// Builds a name → BoneSceneObject lookup for the entire hierarchy rooted at
    /// <paramref name="root"/>.
    /// </summary>
    /// <summary>
    /// Collects all <see cref="CameraSceneObject"/> instances from the entire scene.
    /// </summary>
    private List<CameraSceneObject> GetSpawnedCameras()
    {
        var result = new List<CameraSceneObject>();
        CollectSpawnedCameras(SceneObjects, result);
        return result;
    }

    private static void CollectSpawnedCameras(
        IEnumerable<SceneObject> objects,
        List<CameraSceneObject> result)
    {
        foreach (var obj in objects)
        {
            if (obj is CameraSceneObject cam) result.Add(cam);
            CollectSpawnedCameras(obj.Children, result);
        }
    }

    /// <summary>
    /// Gets the accent color from the PreferencesPanel, or returns a default purple if not available.
    /// Used by buttons to match the active theme accent color.
    /// </summary>
    private Vector4 GetAccentColorFromPreferences()
    {
        if (PreferencesPanel == null)
            return new Vector4(0.8f, 0.3f, 1.0f, 1.0f); // default purple

        return PreferencesPanel.Accent switch
        {
            PreferencesPanel.AccentColor.Red => new Vector4(1.0f, 0.2f, 0.2f, 1.0f),
            PreferencesPanel.AccentColor.Orange => new Vector4(1.0f, 0.6f, 0.2f, 1.0f),
            PreferencesPanel.AccentColor.Yellow => new Vector4(1.0f, 1.0f, 0.2f, 1.0f),
            PreferencesPanel.AccentColor.Lime => new Vector4(0.7f, 1.0f, 0.2f, 1.0f),
            PreferencesPanel.AccentColor.Green => new Vector4(0.2f, 1.0f, 0.5f, 1.0f),
            PreferencesPanel.AccentColor.SkyBlue => new Vector4(0.4f, 0.8f, 1.0f, 1.0f),
            PreferencesPanel.AccentColor.Blue => new Vector4(0.3f, 0.5f, 1.0f, 1.0f),
            PreferencesPanel.AccentColor.Purple => new Vector4(0.8f, 0.3f, 1.0f, 1.0f),
            PreferencesPanel.AccentColor.Pink => new Vector4(1.0f, 0.4f, 0.7f, 1.0f),
            PreferencesPanel.AccentColor.Custom => new Vector4(0.5f, 0.5f, 0.5f, 1.0f),
            _ => new Vector4(0.8f, 0.3f, 1.0f, 1.0f) // default purple
        };
    }

    // ── Preview viewport support ───────────────────────────────────────────────

    internal void StopFreeFly()
    {
        _input.StopFreeFly();
        _previewInput.StopFreeFly();
    }

    public void ToggleInlineVisibility()
    {
        if (IsPreviewViewport)
        {
            StopFreeFly();
            if (Undocked)
            {
                Undocked = false;
                InlineVisible = false;
                HideRequested?.Invoke();
                return;
            }
            InlineVisible = !InlineVisible;
        }
    }

    /// <summary>
    /// Applies a persisted preview visibility state.
    /// Valid states are:
    /// - docked + visible
    /// - docked + hidden
    /// - undocked + visible
    /// </summary>
    public void ApplySavedVisibilityState(bool visible, bool undocked)
    {
        if (!IsPreviewViewport)
            return;

        StopFreeFly();

        if (undocked)
        {
            Undocked = true;
            InlineVisible = false;
            return;
        }

        Undocked = false;
        InlineVisible = visible;
    }

    /// <summary>
    /// Transitions an undocked preview back to inline mode and shows it.
    /// </summary>
    public void DockToInlineVisible()
    {
        if (!IsPreviewViewport)
            return;

        Undocked = false;
        InlineVisible = true;
    }

    public unsafe void InitPreviewViewport(uint width, uint height)
    {
        if (!IsPreviewViewport || Gl == null) return;
        _previewColorManagementHdr = false;
        _previewWidth = width;
        _previewHeight = height;

        Gl.GenFramebuffers(1, out _previewFbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _previewFbo);

        Gl.GenTextures(1, out _previewColorTex);
        Gl.BindTexture(GLEnum.Texture2D, _previewColorTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, width, height, 0,
                      PixelFormat.Rgba, GLEnum.UnsignedByte, (void*)0);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0,
                                GLEnum.Texture2D, _previewColorTex, 0);

        InitGiTexture(ref _previewGiAlbedoTex, width, height, GLEnum.ColorAttachment1);
        InitGiTexture(ref _previewGiRadianceTex, width, height, GLEnum.ColorAttachment2);
        InitGiTexture(ref _previewOutlineNormalTex, width, height, GLEnum.ColorAttachment3);

        Gl.GenTextures(1, out _previewDepthTex);
        Gl.BindTexture(GLEnum.Texture2D, _previewDepthTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent24, width, height, 0,
            PixelFormat.DepthComponent, GLEnum.UnsignedInt, null);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, _previewDepthTex, 0);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);

        var status = Gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Console.Error.WriteLine($"Preview framebuffer incomplete: {status}");

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);

        // ── Scene UBO ───────────────────────────────────────────────────────
        // The preview viewport needs its own UBO so it can upload the correct
        // shadow light-space matrix independently from the main viewport.
        _sceneUBO ??= new SceneUniformBuffer(Gl);

        EnsurePreviewSilhouetteFbo(width, height);

        // Shaders are shared conceptually with the main viewport; compile them
        // here too so the preview can run its own passes without depending on
        // the main viewport having initialised first.
        if (_silhouetteShader == null)
        {
            _silhouetteShader = new Shader(Gl);
            _silhouetteShader.CompileShader("pick.vert", "silhouette.frag");
        }
        if (_edgeShader == null)
        {
            _edgeShader = new Shader(Gl);
            _edgeShader.CompileShader("edge.vert", "edge.frag");
            Gl.GenVertexArrays(1, out _edgeVao);
        }
        if (_ambientOcclusionShader == null)
        {
            _ambientOcclusionShader = new Shader(Gl);
            _ambientOcclusionShader.CompileShader("edge.vert", "ambient_occlusion.frag");
        }
        if (_indirectLightingShader == null)
        {
            _indirectLightingShader = new Shader(Gl);
            _indirectLightingShader.CompileShader("edge.vert", "indirect_lighting.frag");
        }
        if (_indirectDenoiseShader == null)
        {
            _indirectDenoiseShader = new Shader(Gl);
            _indirectDenoiseShader.CompileShader("edge.vert", "indirect_denoise.frag");
        }
        if (_glowShader == null)
        {
            _glowShader = new Shader(Gl);
            _glowShader.CompileShader("edge.vert", "glow.frag");
        }
        if (_filmGrainShader == null)
        {
            _filmGrainShader = new Shader(Gl);
            _filmGrainShader.CompileShader("edge.vert", "film_grain.frag");
        }
        if (_bloomShader == null)
        {
            _bloomShader = new Shader(Gl);
            _bloomShader.CompileShader("edge.vert", "bloom.frag");
        }
        if (_antiAliasingShader == null)
        {
            _antiAliasingShader = new Shader(Gl);
            _antiAliasingShader.CompileShader("edge.vert", "fxaa.frag");
        }
        if (_depthOfFieldShader == null)
        {
            _depthOfFieldShader = new Shader(Gl);
            _depthOfFieldShader.CompileShader("edge.vert", "depth_of_field.frag");
        }
        if (_motionBlurShader == null)
        {
            _motionBlurShader = new Shader(Gl);
            _motionBlurShader.CompileShader("edge.vert", "motion_blur.frag");
        }
        if (_colorManagementShader == null)
        {
            _colorManagementShader = new Shader(Gl);
            _colorManagementShader.CompileShader("edge.vert", "color_management.frag");
        }
        if (_colorCorrectionShader == null)
        {
            _colorCorrectionShader = new Shader(Gl);
            _colorCorrectionShader.CompileShader("edge.vert", "color_correction.frag");
        }

        InitGlowResources(ref _previewGlowFbo, ref _previewGlowTex, width, height, "Preview glow");
        InitGlowResources(ref _previewGlowPingFbo, ref _previewGlowPingTex, width, height, "Preview glow ping");

        // Share the transform gizmo with the main viewport so it renders and
        // can be interacted with from the preview as well. Selection is
        // already global via SelectionManager, so both viewports drive the
        // same gizmo instance and share hover/drag state.
        if (MainViewport?.Gizmo != null)
            Gizmo = MainViewport.Gizmo;
    }

    private unsafe void EnsurePreviewSilhouetteFbo(uint width, uint height)
    {
        if (Gl == null || _previewSilhouetteFbo != 0) return;

        Gl.GenFramebuffers(1, out _previewSilhouetteFbo);
        Gl.BindFramebuffer(GLEnum.Framebuffer, _previewSilhouetteFbo);

        Gl.GenTextures(1, out _previewSilhouetteTex);
        Gl.BindTexture(GLEnum.Texture2D, _previewSilhouetteTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.R8, width, height, 0,
                      PixelFormat.Red, GLEnum.UnsignedByte, (void*)0);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0,
                                GLEnum.Texture2D, _previewSilhouetteTex, 0);

        var status = Gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Console.Error.WriteLine($"Preview silhouette framebuffer incomplete: {status}");

        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
    }

    public unsafe void ResizeFboPublic(uint w, uint h)
    {
        if (!IsPreviewViewport || Gl == null) return;
        if (_previewFbo == 0) { InitPreviewViewport(w, h); return; }
        if (w == _previewWidth && h == _previewHeight) return;
        _previewWidth = w;
        _previewHeight = h;

        ResizeGlowResources(_previewColorTex, w, h, hdr: _previewColorManagementHdr, sceneColor: true);
        Gl.BindTexture(GLEnum.Texture2D, _previewDepthTex);
        Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent24, w, h, 0,
            PixelFormat.DepthComponent, GLEnum.UnsignedInt, null);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.BindRenderbuffer(GLEnum.Renderbuffer, 0);

        EnsurePreviewSilhouetteFbo(w, h);

        if (_previewSilhouetteTex != 0)
        {
            Gl.BindTexture(GLEnum.Texture2D, _previewSilhouetteTex);
            Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.R8, w, h, 0,
                          PixelFormat.Red, GLEnum.UnsignedByte, (void*)0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
        }

        ResizeGlowResources(_previewGiAlbedoTex, w, h, hdr: true);
        ResizeGlowResources(_previewGiRadianceTex, w, h, hdr: true);
        ResizeGlowResources(_previewOutlineNormalTex, w, h, hdr: true);
        ResizeGlowResources(_previewGlowTex, w, h, hdr: _previewColorManagementHdr);
        ResizeGlowResources(_previewGlowPingTex, w, h, hdr: _previewColorManagementHdr);
    }

    public List<CameraSceneObject> GetSpawnedCamerasPublic()
    {
        var result = new List<CameraSceneObject>();
        var sourceSceneObjects = IsPreviewViewport ? (MainViewport?.SceneObjects ?? SceneObjects) : SceneObjects;
        CollectSpawnedCameras(sourceSceneObjects, result);
        return result;
    }

    public (Camera, CameraSceneObject?) DrawCameraDropdownInternal(List<CameraSceneObject> spawned)
    {
        if (_selectedCameraIndex > spawned.Count) _selectedCameraIndex = 0;
        return GetActiveCameraPreview(spawned);
    }

    public (Camera, CameraSceneObject?) DrawCameraDropdownPublic(List<CameraSceneObject> spawned)
        => DrawCameraDropdown(spawned);

    private (Camera cam, CameraSceneObject? sceneObj) GetActiveCameraPreview(List<CameraSceneObject> spawned)
    {
        switch (_selectedCameraIndex)
        {
            case RenderOutputIndex:
                return GetRenderOutputCamera(spawned);
            case 0:
                return (MainViewport?.Camera ?? Camera, null);
        }

        int idx = _selectedCameraIndex - 1;
        if (idx >= 0 && idx < spawned.Count)
        {
            var camObj = spawned[idx];
            camObj.SyncCameraToTransform();
            return (camObj.ViewCamera, camObj);
        }
        _selectedCameraIndex = 0;
        return (MainViewport?.Camera ?? Camera, null);
    }

    /// <summary>
    /// Resolves the camera used for render output (image / video export).
    /// Priority:
    ///   1. The first visible camera with <see cref="CameraSceneObject.Active"/>
    ///      set to <c>true</c>.
    ///   2. Otherwise, the first visible camera in the scene tree.
    ///   3. Otherwise, the work camera (index 0).
    /// </summary>
    public (Camera cam, CameraSceneObject? sceneObj) GetRenderOutputCamera(List<CameraSceneObject> spawned)
    {
        CameraSceneObject? firstVisible = null;
        foreach (var cam in spawned.Where(cam => cam.GetEffectiveVisibility()))
        {
            if (cam.Active) return ResolveCamera(cam);
            firstVisible ??= cam;
        }

        return firstVisible != null ? ResolveCamera(firstVisible) : (MainViewport?.Camera ?? Camera, null);
    }

    private (Camera cam, CameraSceneObject? sceneObj) ResolveCamera(CameraSceneObject cam)
    {
        cam.SyncCameraToTransform();
        return (cam.ViewCamera, cam);
    }

    private Camera BuildPreparedCamera(Camera source, CameraSceneObject? sceneObj)
    {
        var prepared = CloneCamera(source);
        float effectTimeSeconds = GetTimelineEffectTimeSeconds();

        if (sceneObj != null)
        {
            prepared.FovY = glm.Radians(sceneObj.Fov);
            prepared.Near = sceneObj.Near;
            prepared.Far = sceneObj.Far;

            if (sceneObj.Effects.Count > 0)
                ApplyCameraEffects(prepared, sceneObj.Effects, effectTimeSeconds);
        }

        return prepared;
    }

    private static float GetTimelineEffectTimeSeconds()
    {
        var timeline = Timeline.Instance;
        if (timeline == null)
            return 0f;

        float fps = MathF.Max(1f, timeline.Framerate);
        return timeline.CurrentFrame / fps;
    }

    private static Camera CloneCamera(Camera source)
    {
        return new Camera
        {
            Target = source.Target,
            Yaw = source.Yaw,
            Pitch = source.Pitch,
            Roll = source.Roll,
            Distance = source.Distance,
            FovY = source.FovY,
            Near = source.Near,
            Far = source.Far
        };
    }

    private static void ApplyCameraEffects(Camera camera, IEnumerable<CameraEffect> effects, float timeSeconds)
    {
        foreach (var effect in effects)
        {
            if (!effect.Enabled || effect.Type != CameraEffectType.CameraShake)
                continue;

            var shake = effect.Shake ?? new CameraShakeSettings();
            float trauma = Math.Clamp(shake.Trauma, 0f, 100f);
            vec3 noise = new vec3(
                SampleShakeNoise(timeSeconds, shake.Speed.x, shake.Offset.x, 0.73f),
                SampleShakeNoise(timeSeconds, shake.Speed.y, shake.Offset.y, 1.61f),
                SampleShakeNoise(timeSeconds, shake.Speed.z, shake.Offset.z, 2.29f));

            if (shake.Mode is CameraShakeMode.Positional or CameraShakeMode.Both)
            {
                vec3 forward = (camera.Target - camera.Position).Normalized;
                vec3 right = vec3.Cross(forward, vec3.UnitY);
                if (right.LengthSqr < 1e-8f)
                    right = vec3.UnitX;
                else
                    right = right.Normalized;

                vec3 up = vec3.Cross(right, forward).Normalized;
                vec3 positionalOffset =
                    right * (noise.x * shake.Strength.x * trauma) +
                    up * (noise.y * shake.Strength.y * trauma) +
                    forward * (noise.z * shake.Strength.z * trauma);

                camera.Target += positionalOffset;
            }

            if (shake.Mode is CameraShakeMode.Rotational or CameraShakeMode.Both)
            {
                camera.Yaw += noise.x * shake.Strength.x * trauma;
                camera.Pitch = Math.Clamp(
                    camera.Pitch + noise.y * shake.Strength.y * trauma,
                    -MathF.PI / 2f + 0.01f,
                    MathF.PI / 2f - 0.01f);
                camera.Yaw += noise.z * shake.Strength.z * trauma * 0.25f;
            }
        }
    }

    private static float SampleShakeNoise(float timeSeconds, float speed, float offset, float seed)
    {
        float phase = timeSeconds * speed + offset + seed;
        float harmonic1 = MathF.Sin(phase);
        float harmonic2 = 0.5f * MathF.Sin(phase * 2.13f + 1.37f + seed * 0.7f);
        float harmonic3 = 0.25f * MathF.Sin(phase * 4.37f + 2.51f + seed * 1.3f);
        return (harmonic1 + harmonic2 + harmonic3) / 1.75f;
    }

    public void RequestDepthOfFieldFocus(CameraSceneObject camera, CameraEffect effect, DepthOfFieldFocusTarget target)
    {
        CancelObjectPlacement();
        _focusCamera = camera;
        _focusEffect = effect;
        _focusTarget = target;
        _focusPoint = null;
        DepthOfFieldFocusMessage = target == DepthOfFieldFocusTarget.PickPoint
            ? Localization.T("text.panel.viewport.click_in_a_viewport_showing_this_camera_escape_to_cancel")
            : Localization.T("text.panel.viewport.waiting_for_this_camera_to_render_foreground_background_selects_the_nearest");
    }

    public bool IsDepthOfFieldFocusPending(CameraSceneObject camera, CameraEffect effect) =>
        ReferenceEquals(camera, _focusCamera) && ReferenceEquals(effect, _focusEffect);

    public void CancelDepthOfFieldFocus()
    {
        _focusCamera = null;
        _focusEffect = null;
        _focusPoint = null;
        DepthOfFieldFocusMessage = "";
    }

    private bool HandleObjectPlacementInput(Camera camera, CameraSceneObject? sceneObject, bool hovered,
        Vector2 imageMin, Vector2 imageSize, bool preview, VeldridSceneRenderer? renderer = null)
    {
        var owner = MainViewport ?? this;
        // Consume the release in every viewport too, so it cannot become a selection click.
        if (owner._consumePlacementClick)
        {
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                owner._consumePlacementClick = false;
                owner._placementReleaseFrame = ImGui.GetFrameCount();
            }
            return true;
        }
        if (owner._placementReleaseFrame == ImGui.GetFrameCount()) return true;
        if (owner._placeObject == null && owner._placeObjectOnSurface == null) return false;
        if (ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            owner.CancelObjectPlacement();
            return true;
        }
        Vector2 point = ImGui.GetMousePos() - imageMin;
        if (!hovered || imageSize.X <= 0 || imageSize.Y <= 0 ||
            point.X < 0 || point.Y < 0 || point.X >= imageSize.X || point.Y >= imageSize.Y)
            return true;

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.SetTooltip("Click a surface to place the object. Escape to cancel.");
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            owner._consumePlacementClick = true;
            Camera prepared = BuildPreparedCamera(camera, sceneObject);
            uint width = preview ? (_displayPreviewWidth != 0 ? _displayPreviewWidth : _previewWidth) : _viewportWidth;
            uint height = preview ? (_displayPreviewHeight != 0 ? _displayPreviewHeight : _previewHeight) : _viewportHeight;
            if (width == 0 || height == 0) return true;
            ExecuteViewportPick(width, height,
                prepared.GetViewMatrix(), prepared.GetProjectionMatrix((float)width / height),
                owner.SceneObjects, imageMin, imageSize, ImGui.GetMousePos(), false, renderer,
                owner._placeObject is { } place ? position => { owner.CancelObjectPlacement(); place(position); } : null,
                owner._placeObjectOnSurface is { } placeOnSurface ? (position, normal) =>
                    { owner.CancelObjectPlacement(); placeOnSurface(position, normal); } : null);
        }
        return true;
    }

    private bool HandleDepthOfFieldFocusInput(CameraSceneObject? camera, bool hovered, Vector2 imageMin, Vector2 imageSize)
    {
        var owner = MainViewport ?? this;
        if (owner._focusEffect == null) return false;
        if (ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            owner.CancelDepthOfFieldFocus();
            return false;
        }
        if (owner._focusTarget != DepthOfFieldFocusTarget.PickPoint ||
            !ReferenceEquals(owner._focusCamera, camera) || !hovered)
            return false;
        Vector2 point = ImGui.GetMousePos() - imageMin;
        if (imageSize.X <= 0 || imageSize.Y <= 0 ||
            point.X < 0 || point.Y < 0 || point.X >= imageSize.X || point.Y >= imageSize.Y)
            return false;
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            owner._focusPoint = (this, point, imageSize);
        return true;
    }

    private void ResolveDepthOfFieldFocus(uint framebuffer, uint width, uint height, float near, float far,
        CameraSceneObject? camera, VeldridSceneRenderer? renderer = null)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.DepthOfField);
        var owner = MainViewport ?? this;
        var effect = owner._focusEffect;
        if (effect == null || camera == null || !ReferenceEquals(owner._focusCamera, camera) || (renderer == null && Gl == null))
            return;
        if (!camera.Effects.Contains(effect))
        {
            owner.CancelDepthOfFieldFocus();
            return;
        }
        ivec2 point = default;
        if (owner._focusTarget == DepthOfFieldFocusTarget.PickPoint)
        {
            if (owner._focusPoint is not { } click || !ReferenceEquals(click.Source, this)) return;
            point = ViewportPixel(click.Offset, click.Size, width, height);
        }
        float depth = renderer != null ? renderer.ReadFocusDepth(owner._focusTarget, point) :
            ReadGlFocusDepth(framebuffer, width, height, owner._focusTarget, point);
        if (owner._focusTarget != DepthOfFieldFocusTarget.PickPoint && (depth < 0f || depth >= 1f))
        {
            owner.CancelDepthOfFieldFocus();
            owner.DepthOfFieldFocusMessage = Localization.T("text.panel.viewport.no_visible_surface_found_view_this_camera_s_scene_and_try_again");
            return;
        }
        effect.DepthOfField.Depth = DepthOfFieldSettings.LinearizeDepth(depth, near, far);
        int index = camera.Effects.IndexOf(effect);
        Timeline.Instance?.RecordAutoKeyframe(camera, $"camera.effect.{index}.depth_of_field.depth");
        ProjectManager.Instance.SetDirty(true);
        owner.CancelDepthOfFieldFocus();
    }

    private unsafe float ReadGlFocusDepth(uint framebuffer, uint width, uint height, DepthOfFieldFocusTarget target, ivec2 point)
    {
        int previous = Gl.GetInteger(GLEnum.ReadFramebufferBinding);
        using var pack = new GlTextureBridge.TransferState(Gl, read: true);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, framebuffer);
        try
        {
            if (target == DepthOfFieldFocusTarget.PickPoint)
            {
                float depth;
                Gl.ReadPixels(point.x, point.y, 1, 1, GLEnum.DepthComponent, GLEnum.Float, &depth);
                return depth;
            }
            float[] depths = new float[checked((int)(width * height))];
            fixed (float* pixels = depths)
                Gl.ReadPixels(0, 0, width, height, GLEnum.DepthComponent, GLEnum.Float, pixels);
            bool foreground = target == DepthOfFieldFocusTarget.Foreground;
            float result = foreground ? 1f : -1f;
            foreach (float sample in depths)
                if (sample >= 0f && sample < 1f)
                    result = foreground ? MathF.Min(result, sample) : MathF.Max(result, sample);
            return result;
        }
        finally { Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)previous); }
    }

    private unsafe void ApplyMotionBlurPass(uint sceneFbo, uint sceneTexture, uint depthTexture,
        uint scratchFbo, uint scratchTexture, uint width, uint height, Camera renderCamera,
        CameraSceneObject? camera)
    {
        if (Gl == null || _motionBlurShader == null || camera == null || width == 0 || height == 0)
            return;

        Camera? previousCamera = null;
        foreach (var effect in camera.Effects)
        {
            float shutterAngle = effect.MotionBlur.ShutterAngle;
            if (!effect.Enabled || effect.Type != CameraEffectType.MotionBlur ||
                !float.IsFinite(shutterAngle) || shutterAngle <= 0f)
                continue;
            previousCamera ??= SampleMotionBlurCamera(camera);
            if (previousCamera == null)
                return;
            mat4 currentView = renderCamera.GetViewMatrix();
            mat4 previousView = previousCamera.GetViewMatrix();
            if (currentView.Equals(previousView) && MathF.Abs(renderCamera.FovY - previousCamera.FovY) < 0.000001f)
                continue;

            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, 0, 0);

            bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
            bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
            bool blend = Gl.IsEnabled(GLEnum.Blend);
            Gl.Disable(GLEnum.DepthTest);
            Gl.Disable(GLEnum.CullFace);
            Gl.Disable(GLEnum.Blend);
            Gl.Viewport(0, 0, width, height);
            Gl.UseProgram(_motionBlurShader.ShaderProgram);
            Gl.BindVertexArray(_edgeVao);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
            Gl.Uniform1(_motionBlurShader.GetUniformLocation("uScene"), 0);
            Gl.ActiveTexture(GLEnum.Texture1);
            Gl.BindTexture(GLEnum.Texture2D, depthTexture);
            Gl.Uniform1(_motionBlurShader.GetUniformLocation("uDepth"), 1);
            Gl.Uniform2(_motionBlurShader.GetUniformLocation("uResolution"), (float)width, (float)height);
            Gl.Uniform2(_motionBlurShader.GetUniformLocation("uClip"), renderCamera.Near, renderCamera.Far);
            Gl.Uniform4(_motionBlurShader.GetUniformLocation("uCameraLens"),
                MathF.Tan(renderCamera.FovY * 0.5f), MathF.Tan(previousCamera.FovY * 0.5f),
                (float)width / height, Math.Clamp(shutterAngle / 360f, 0f, 1f));
            mat4 currentInverseView = currentView.Inverse;
            Gl.UniformMatrix4(_motionBlurShader.GetUniformLocation("uCurrentInverseView"), 1, false,
                (float*)&currentInverseView);
            Gl.UniformMatrix4(_motionBlurShader.GetUniformLocation("uPreviousView"), 1, false,
                (float*)&previousView);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);

            Gl.BindVertexArray(0);
            Gl.ActiveTexture(GLEnum.Texture1);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, depthTexture, 0);
            if (depthTest) Gl.Enable(GLEnum.DepthTest); else Gl.Disable(GLEnum.DepthTest);
            if (cullFace) Gl.Enable(GLEnum.CullFace); else Gl.Disable(GLEnum.CullFace);
            if (blend) Gl.Enable(GLEnum.Blend); else Gl.Disable(GLEnum.Blend);
        }
    }

    private void ApplyDepthOfFieldPass(uint sceneFbo, uint sceneTexture, uint depthTexture,
        uint scratchFbo, uint scratchTexture, uint width, uint height, float near, float far,
        CameraSceneObject? camera)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.DepthOfField);
        if (Gl == null || _depthOfFieldShader == null || camera == null || width == 0 || height == 0)
            return;
        foreach (var effect in camera.Effects)
        {
            if (!effect.Enabled || effect.Type != CameraEffectType.DepthOfField || effect.DepthOfField.BlurSize <= 0f)
                continue;
            var settings = effect.DepthOfField;
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
            // Sampling an attached depth texture is undefined even with depth testing disabled.
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, 0, 0);
            Gl.Disable(GLEnum.DepthTest);
            Gl.Disable(GLEnum.CullFace);
            Gl.Disable(GLEnum.Blend);
            Gl.Viewport(0, 0, width, height);
            Gl.UseProgram(_depthOfFieldShader.ShaderProgram);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
            Gl.Uniform1(_depthOfFieldShader.GetUniformLocation("uScene"), 0);
            Gl.ActiveTexture(GLEnum.Texture1);
            Gl.BindTexture(GLEnum.Texture2D, depthTexture);
            Gl.Uniform1(_depthOfFieldShader.GetUniformLocation("uDepth"), 1);
            Gl.Uniform2(_depthOfFieldShader.GetUniformLocation("uResolution"), (float)width, (float)height);
            Gl.Uniform2(_depthOfFieldShader.GetUniformLocation("uClip"), near, far);
            Gl.Uniform3(_depthOfFieldShader.GetUniformLocation("uBlades"), (float)Math.Clamp(camera.BladeCount, 0, 16),
                camera.BladeAngle % 360f, Math.Clamp(camera.BladeStretch, -100f, 100f));
            Gl.Uniform4(_depthOfFieldShader.GetUniformLocation("uFocus"), MathF.Max(0f, settings.Depth),
                MathF.Max(0f, settings.FocusRange), MathF.Max(0f, settings.FadeSize), Math.Clamp(settings.BlurSize, 0f, 100f));
            Gl.Uniform4(_depthOfFieldShader.GetUniformLocation("uBokeh"), Math.Clamp(settings.AnamorphicRatio, 0.1f, 10f),
                Math.Clamp(settings.EdgeHighlight, 0f, 1f), Math.Clamp(settings.HighlightThreshold, 0f, 1f),
                Math.Clamp(settings.HighlightStrength, 0f, 10f));
            Gl.Uniform1(_depthOfFieldShader.GetUniformLocation("uColorFringe"), settings.ColorFringe ? 1 : 0);
            Gl.Uniform3(_depthOfFieldShader.GetUniformLocation("uFringeAngles"), settings.RedAngle, settings.GreenAngle, settings.BlueAngle);
            Gl.Uniform3(_depthOfFieldShader.GetUniformLocation("uFringeOffsets"), settings.RedOffset, settings.GreenOffset, settings.BlueOffset);
            Gl.BindVertexArray(_edgeVao);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
            Gl.BindVertexArray(0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, depthTexture, 0);
            Gl.Enable(GLEnum.DepthTest);
            Gl.Enable(GLEnum.CullFace);
        }
    }

    private void ApplyBloomPass(uint sceneFbo, uint sceneTexture, uint bloomFbo, uint bloomTexture,
        uint pingFbo, uint pingTexture, uint width, uint height, CameraSceneObject? camera)
    {
        if (Gl == null || _bloomShader == null || camera == null || width == 0 || height == 0 ||
            sceneFbo == 0 || sceneTexture == 0 || bloomFbo == 0 || bloomTexture == 0 || pingFbo == 0 || pingTexture == 0)
            return;

        foreach (var effect in camera.Effects)
        {
            if (!effect.Enabled || effect.Type != CameraEffectType.Bloom || effect.Bloom.Intensity == 0f)
                continue;
            using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.Glow);
            var settings = effect.Bloom;
            foreach (var control in BloomSettings.Controls)
                if (!float.IsFinite(settings.GetValue(control.Key)))
                    throw new InvalidDataException($"Bloom {control.Key} must be finite.");
            bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
            bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
            bool blend = Gl.IsEnabled(GLEnum.Blend);
            Gl.Disable(GLEnum.DepthTest);
            Gl.Disable(GLEnum.CullFace);
            Gl.Disable(GLEnum.Blend);
            Gl.Viewport(0, 0, width, height);
            Gl.UseProgram(_bloomShader.ShaderProgram);
            Gl.BindVertexArray(_edgeVao);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, sceneTexture);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uScene"), 0);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uBloom"), 1);
            Gl.Uniform2(_bloomShader.GetUniformLocation("uTexelSize"), 1f / width, 1f / height);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uThreshold"), settings.Threshold / 100f);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uIntensity"), settings.Intensity / 100f);
            Gl.Uniform3(_bloomShader.GetUniformLocation("uBlendColor"), Math.Clamp(settings.BlendColorR, 0f, 1f),
                Math.Clamp(settings.BlendColorG, 0f, 1f), Math.Clamp(settings.BlendColorB, 0f, 1f));
            Gl.Uniform1(_bloomShader.GetUniformLocation("uBlendMode"), Math.Clamp((int)settings.BlendMode, 0, 4));
            Gl.Uniform1(_bloomShader.GetUniformLocation("uTransparentOutput"), TransparentBackground ? 1 : 0);

            Gl.BindFramebuffer(GLEnum.Framebuffer, bloomFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uPass"), 0);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);

            // Radius is relative to the image's shorter side; 100% ratio is circular.
            float radius = MathF.Abs(settings.Radius) * 0.0004f * Math.Min(width, height);
            float ratio = MathF.Max(MathF.Abs(settings.AnamorphicRatio), 0.001f) / 100f;
            float horizontal = radius * MathF.Sqrt(ratio);
            float vertical = radius / MathF.Sqrt(ratio);
            // Grow the kernel gradually to avoid gaps between taps at large radii.
            int stages = Math.Clamp((int)MathF.Ceiling(MathF.Log2(MathF.Max(1f, MathF.Max(horizontal, vertical)))) + 1, 1, 10);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uPass"), 1);
            for (int stage = 0; stage < stages && radius > 0f; stage++)
            {
                float scale = 0.5f / MathF.Pow(2f, stages - stage - 1);
                Gl.BindFramebuffer(GLEnum.Framebuffer, pingFbo);
                Gl.DrawBuffer(GLEnum.ColorAttachment0);
                Gl.BindTexture(GLEnum.Texture2D, bloomTexture);
                Gl.Uniform2(_bloomShader.GetUniformLocation("uStep"), horizontal * scale / width, 0f);
                Gl.DrawArrays(GLEnum.Triangles, 0, 3);

                Gl.BindFramebuffer(GLEnum.Framebuffer, bloomFbo);
                Gl.DrawBuffer(GLEnum.ColorAttachment0);
                Gl.BindTexture(GLEnum.Texture2D, pingTexture);
                Gl.Uniform2(_bloomShader.GetUniformLocation("uStep"), 0f, vertical * scale / height);
                Gl.DrawArrays(GLEnum.Triangles, 0, 3);
            }

            if (_captureLensDirt)
            {
                int srcRgb = Gl.GetInteger(GLEnum.BlendSrcRgb);
                int dstRgb = Gl.GetInteger(GLEnum.BlendDstRgb);
                int srcAlpha = Gl.GetInteger(GLEnum.BlendSrcAlpha);
                int dstAlpha = Gl.GetInteger(GLEnum.BlendDstAlpha);
                Gl.BindFramebuffer(GLEnum.Framebuffer, _lensDirtBloomFbo);
                Gl.DrawBuffer(GLEnum.ColorAttachment0);
                Gl.BindTexture(GLEnum.Texture2D, bloomTexture);
                Gl.Uniform1(_bloomShader.GetUniformLocation("uPass"), 3);
                Gl.Enable(GLEnum.Blend);
                Gl.BlendFuncSeparate(GLEnum.One, GLEnum.One, GLEnum.Zero, GLEnum.One);
                Gl.DrawArrays(GLEnum.Triangles, 0, 3);
                Gl.Disable(GLEnum.Blend);
                Gl.BlendFuncSeparate((GLEnum)srcRgb, (GLEnum)dstRgb, (GLEnum)srcAlpha, (GLEnum)dstAlpha);
            }

            // The ping target is free after blur. Copy the base to avoid sampling our output attachment.
            Gl.BindTexture(GLEnum.Texture2D, 0);
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, pingFbo);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.BindTexture(GLEnum.Texture2D, pingTexture);
            Gl.ActiveTexture(GLEnum.Texture1);
            Gl.BindTexture(GLEnum.Texture2D, bloomTexture);
            Gl.Uniform1(_bloomShader.GetUniformLocation("uPass"), 2);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);

            Gl.BindVertexArray(0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            if (depthTest) Gl.Enable(GLEnum.DepthTest);
            if (cullFace) Gl.Enable(GLEnum.CullFace);
            if (blend) Gl.Enable(GLEnum.Blend);
        }
    }

    private static (bool Enabled, int ToneMapper, float Exposure, float Gamma, int Look) ResolveColorManagementSettings(
        PropertiesPanel? settings, CameraSceneObject? camera)
    {
        if (camera?.ColorManagementOverrideEnabled == true)
            return (camera.ColorManagementEnabled, camera.ColorManagementToneMapper, camera.ColorManagementExposure,
                camera.ColorManagementGamma, camera.ColorManagementLook);

        return (settings?.ColorManagementEnabled == true, settings?.ColorManagementToneMapper ?? 1,
            settings?.ColorManagementExposure ?? 0f, settings?.ColorManagementGamma ?? 2.2f, settings?.ColorManagementLook ?? 0);
    }

    private void ApplyColorManagementPass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, PropertiesPanel? settings, CameraSceneObject? camera)
    {
        var colorManagement = ResolveColorManagementSettings(settings, camera);
        if (Gl == null || _colorManagementShader == null || !colorManagement.Enabled ||
            width == 0 || height == 0 || sceneFbo == 0 || scratchFbo == 0 || scratchTexture == 0)
            return;

        bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
        bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
        bool blend = Gl.IsEnabled(GLEnum.Blend);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
        Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
            ClearBufferMask.ColorBufferBit, GLEnum.Nearest);

        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);
        Gl.Viewport(0, 0, width, height);
        Gl.UseProgram(_colorManagementShader.ShaderProgram);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
        Gl.Uniform1(_colorManagementShader.GetUniformLocation("uScene"), 0);
        Gl.Uniform2(_colorManagementShader.GetUniformLocation("uTexelSize"), 1f / width, 1f / height);
        Gl.Uniform1(_colorManagementShader.GetUniformLocation("uToneMapper"), Math.Clamp(colorManagement.ToneMapper, 0, 8));
        Gl.Uniform1(_colorManagementShader.GetUniformLocation("uExposure"), colorManagement.Exposure);
        Gl.Uniform1(_colorManagementShader.GetUniformLocation("uGamma"), colorManagement.Gamma);
        Gl.Uniform1(_colorManagementShader.GetUniformLocation("uLook"), Math.Clamp(colorManagement.Look, 0, 9));
        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        if (depthTest) Gl.Enable(GLEnum.DepthTest);
        if (cullFace) Gl.Enable(GLEnum.CullFace);
        if (blend) Gl.Enable(GLEnum.Blend);
    }

    private void ApplyColorCorrectionPass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, CameraSceneObject? camera)
    {
        if (Gl == null || _colorCorrectionShader == null || camera == null ||
            width == 0 || height == 0 || sceneFbo == 0 || scratchFbo == 0 || scratchTexture == 0)
            return;

        foreach (var effect in camera.Effects)
        {
            if (!effect.Enabled || effect.Type != CameraEffectType.ColorCorrection)
                continue;

            ApplyColorAdjustmentPass(sceneFbo, scratchFbo, scratchTexture, width, height,
                effect.ColorCorrection, vec3.Ones, vec4.Zero);
        }

        ApplyCameraMaterialPass(sceneFbo, scratchFbo, scratchTexture, width, height, camera);
    }

    private void ApplyCameraMaterialPass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, CameraSceneObject? camera)
    {
        if (camera == null || (camera.BlendColor == vec3.Ones && camera.MixColor.w == 0f && camera.ColorAdjustments.IsNeutral))
            return;

        ApplyColorAdjustmentPass(sceneFbo, scratchFbo, scratchTexture, width, height,
            null, camera.BlendColor, camera.MixColor, camera.ColorAdjustments);
    }

    private void ApplyColorAdjustmentPass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, ColorCorrectionSettings? settings, vec3 blendColor, vec4 mixColor,
        MaterialColorAdjustments? colorAdjustments = null)
    {
        if (Gl == null || _colorCorrectionShader == null || width == 0 || height == 0 ||
            sceneFbo == 0 || scratchFbo == 0 || scratchTexture == 0)
            return;

        bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
        bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
        bool blend = Gl.IsEnabled(GLEnum.Blend);
        // Copy each result before the next effect to preserve stack order without feedback.
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
        Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
            ClearBufferMask.ColorBufferBit, GLEnum.Nearest);

        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);
        Gl.Viewport(0, 0, width, height);
        Gl.UseProgram(_colorCorrectionShader.ShaderProgram);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uScene"), 0);
        Gl.Uniform2(_colorCorrectionShader.GetUniformLocation("uTexelSize"), 1f / width, 1f / height);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uContrast"), settings?.Contrast ?? 100f);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uBrightness"), settings?.Brightness ?? 100f);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uSaturation"), settings?.Saturation ?? 100f);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uVibrance"), settings?.Vibrance ?? 0f);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uHue"), settings?.Hue ?? 0f);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uInvertStrength"), settings is { Invert: true } ? settings.InvertStrength : 0f);
        Gl.Uniform1(_colorCorrectionShader.GetUniformLocation("uColorBurn"), settings?.ColorBurn ?? 0f);
        Gl.Uniform3(_colorCorrectionShader.GetUniformLocation("uBurnColor"),
            settings?.BurnColorR ?? 1f, settings?.BurnColorG ?? 1f, settings?.BurnColorB ?? 1f);
        Gl.Uniform3(_colorCorrectionShader.GetUniformLocation("uBlendColor"), blendColor.x, blendColor.y, blendColor.z);
        Gl.Uniform4(_colorCorrectionShader.GetUniformLocation("uMixColor"), mixColor.x, mixColor.y, mixColor.z, mixColor.w);
        _colorCorrectionShader.SetColorAdjustments(colorAdjustments ?? new MaterialColorAdjustments());
        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        if (depthTest) Gl.Enable(GLEnum.DepthTest);
        if (cullFace) Gl.Enable(GLEnum.CullFace);
        if (blend) Gl.Enable(GLEnum.Blend);
    }

    private void ApplyVignettePass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, CameraSceneObject? camera)
    {
        if (Gl == null || camera == null || width == 0 || height == 0 ||
            sceneFbo == 0 || scratchFbo == 0 || scratchTexture == 0)
            return;

        foreach (var effect in camera.Effects)
        {
            if (!effect.Enabled || effect.Type != CameraEffectType.Vignette || effect.Vignette.Strength <= 0f ||
                effect.Vignette.Radius >= 100f)
                continue;
            if (_vignetteShader == null)
            {
                _vignetteShader = new Shader(Gl);
                _vignetteShader.CompileShader("edge.vert", "vignette.frag");
            }
            var settings = effect.Vignette;
            bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
            bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
            bool blend = Gl.IsEnabled(GLEnum.Blend);
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.Disable(GLEnum.DepthTest);
            Gl.Disable(GLEnum.CullFace);
            Gl.Disable(GLEnum.Blend);
            Gl.Viewport(0, 0, width, height);
            Gl.UseProgram(_vignetteShader.ShaderProgram);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
            Gl.Uniform1(_vignetteShader.GetUniformLocation("uScene"), 0);
            Gl.Uniform2(_vignetteShader.GetUniformLocation("uResolution"), (float)width, (float)height);
            Gl.Uniform1(_vignetteShader.GetUniformLocation("uRadius"), settings.Radius);
            Gl.Uniform1(_vignetteShader.GetUniformLocation("uSoftness"), settings.Softness);
            Gl.Uniform1(_vignetteShader.GetUniformLocation("uStrength"), settings.Strength);
            Gl.Uniform3(_vignetteShader.GetUniformLocation("uColor"), settings.ColorR, settings.ColorG, settings.ColorB);
            Gl.BindVertexArray(_edgeVao);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
            Gl.BindVertexArray(0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            if (depthTest) Gl.Enable(GLEnum.DepthTest);
            if (cullFace) Gl.Enable(GLEnum.CullFace);
            if (blend) Gl.Enable(GLEnum.Blend);
        }
    }

    private void ResolveSceneAlpha(uint sceneFbo, uint scratchFbo, uint scratchTexture, uint width, uint height)
    {
        if (!TransparentBackground)
            return;

        if (_alphaResolveShader == null)
        {
            _alphaResolveShader = new Shader(Gl);
            _alphaResolveShader.CompileShader("edge.vert", "alpha_resolve.frag");
        }

        bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
        bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
        bool blend = Gl.IsEnabled(GLEnum.Blend);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
            ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);
        Gl.Viewport(0, 0, width, height);
        Gl.UseProgram(_alphaResolveShader.ShaderProgram);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
        Gl.Uniform1(_alphaResolveShader.GetUniformLocation("uScene"), 0);
        Gl.Uniform2(_alphaResolveShader.GetUniformLocation("uTexelSize"), 1f / width, 1f / height);
        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        if (depthTest) Gl.Enable(GLEnum.DepthTest);
        if (cullFace) Gl.Enable(GLEnum.CullFace);
        if (blend) Gl.Enable(GLEnum.Blend);
    }

    private void ApplyAntiAliasingPass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, PropertiesPanel? settings)
    {
        if (Gl == null || _antiAliasingShader == null || settings?.AntiAliasingEnabled != true ||
            width == 0 || height == 0 || sceneFbo == 0 || scratchFbo == 0 || scratchTexture == 0)
            return;

        bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
        bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
        bool blend = Gl.IsEnabled(GLEnum.Blend);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
        Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
            ClearBufferMask.ColorBufferBit, GLEnum.Nearest);

        // Use the existing linear-filtered scratch target to avoid sampling our output attachment.
        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);
        Gl.Viewport(0, 0, width, height);
        Gl.UseProgram(_antiAliasingShader.ShaderProgram);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
        Gl.Uniform1(_antiAliasingShader.GetUniformLocation("uScene"), 0);
        Gl.Uniform2(_antiAliasingShader.GetUniformLocation("uTexelSize"), 1f / width, 1f / height);
        Gl.Uniform1(_antiAliasingShader.GetUniformLocation("uSubpixel"), settings.AntiAliasingSubpixel);
        Gl.Uniform1(_antiAliasingShader.GetUniformLocation("uEdgeThreshold"), settings.AntiAliasingEdgeThreshold);
        Gl.Uniform1(_antiAliasingShader.GetUniformLocation("uMinimumThreshold"), settings.AntiAliasingMinimumThreshold);
        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        if (depthTest) Gl.Enable(GLEnum.DepthTest);
        if (cullFace) Gl.Enable(GLEnum.CullFace);
        if (blend) Gl.Enable(GLEnum.Blend);
    }

    private void ApplyFilmGrainPass(uint sceneFbo, uint sceneTexture, uint scratchFbo, uint scratchTexture,
        uint width, uint height, CameraSceneObject? cameraObject)
    {
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.FilmGrain);
        if (Gl == null || _filmGrainShader == null || cameraObject == null || width == 0 || height == 0)
            return;

        var grains = cameraObject.Effects.Where(effect => effect.Enabled && effect.Type == CameraEffectType.FilmGrain).ToList();
        if (grains.Count == 0) return;
        foreach (var effect in grains)
        foreach (var control in new[] { "strength", "saturation", "size" })
            if (!float.IsFinite(effect.FilmGrain.GetValue(control)))
                throw new InvalidDataException($"Film grain {control} must be finite.");

        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
        Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
            ClearBufferMask.ColorBufferBit, GLEnum.Nearest);

        Gl.Disable(GLEnum.DepthTest);
        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.Blend);
        Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
        Gl.Viewport(0, 0, width, height);

        uint program = _filmGrainShader.ShaderProgram;
        Gl.UseProgram(program);
        Gl.ActiveTexture(GLEnum.Texture0);
        Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
        int sceneLoc = Gl.GetUniformLocation(program, "uScene");
        if (sceneLoc >= 0) Gl.Uniform1(sceneLoc, 0);

        float strength = grains.Sum(effect => effect.FilmGrain.Strength);
        float weight = MathF.Max(0.0001f, grains.Sum(effect => MathF.Abs(effect.FilmGrain.Strength)));
        float saturation = grains.Sum(effect => effect.FilmGrain.Saturation * MathF.Abs(effect.FilmGrain.Strength)) / weight;
        float size = grains.Sum(effect => effect.FilmGrain.Size * MathF.Abs(effect.FilmGrain.Strength)) / weight;
        int frame = Timeline.Instance?.CurrentFrame ?? 0;

        int strengthLoc = Gl.GetUniformLocation(program, "uStrength");
        int saturationLoc = Gl.GetUniformLocation(program, "uSaturation");
        int sizeLoc = Gl.GetUniformLocation(program, "uSize");
        int frameLoc = Gl.GetUniformLocation(program, "uFrame");
        int resolutionLoc = Gl.GetUniformLocation(program, "uResolution");
        if (strengthLoc >= 0) Gl.Uniform1(strengthLoc, strength);
        if (saturationLoc >= 0) Gl.Uniform1(saturationLoc, saturation);
        if (sizeLoc >= 0) Gl.Uniform1(sizeLoc, size);
        if (frameLoc >= 0) Gl.Uniform1(frameLoc, (float)frame);
        if (resolutionLoc >= 0) Gl.Uniform2(resolutionLoc, (float)width, (float)height);

        Gl.BindVertexArray(_edgeVao);
        Gl.DrawArrays(GLEnum.Triangles, 0, 3);
        Gl.BindVertexArray(0);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        Gl.Enable(GLEnum.DepthTest);
        Gl.Enable(GLEnum.CullFace);
    }

    public unsafe void RenderInline(Vector2 imageMin, Vector2 imageSize, List<CameraSceneObject> spawned)
    {
        if (!IsInlineVisible) return;

        _inlineSize.X = Math.Clamp(_inlineSize.X, InlineMinW, Math.Max(InlineMinW, imageSize.X - InlinePad * 2));
        _inlineSize.Y = Math.Clamp(_inlineSize.Y, InlineMinH, Math.Max(InlineMinH, imageSize.Y - InlinePad * 2));

        // ── Get current mouse and window state for position control ─────────────────
        var io = ImGui.GetIO();
        Vector2 mouse = io.MousePos;

        // Detect if bounds have changed (viewport was resized)
        bool boundsChanged = !_hasPrevInlineWindowSize || 
                             _prevImageMin != imageMin || 
                             _prevImageSize != imageSize;

        float posX = _corner switch
        {
            Corner.BottomLeft or Corner.TopLeft => imageMin.X + InlinePad,
            _ => imageMin.X + imageSize.X - _inlineSize.X - InlinePad,
        };
        float posY = _corner switch
        {
            Corner.TopLeft or Corner.TopRight => imageMin.Y + InlinePad,
            _ => imageMin.Y + imageSize.Y - _inlineSize.Y - InlinePad,
        };

        // Allow free dragging while mouse is down. After release, snap to the nearest corner once.
        bool shouldSnapToCorner = _inlineFramesSinceMouseUp > 2 && _inlineFramesSinceMouseUp < 60 && !_inlineSnappedThisInteraction;
        if (shouldSnapToCorner)
        {
            // Use the stored position from before snapping to calculate nearest corner
            float midX = imageMin.X + imageSize.X * 0.5f;
            float midY = imageMin.Y + imageSize.Y * 0.5f;
                
            bool isLeft = _inlineWindowPosBeforeSnap.X < midX;
            bool isTop = _inlineWindowPosBeforeSnap.Y < midY;
                
            Corner nearestCorner = (isTop, isLeft) switch
            {
                (true, true) => Corner.TopLeft,
                (true, false) => Corner.TopRight,
                (false, true) => Corner.BottomLeft,
                (false, false) => Corner.BottomRight,
            };
                
            posX = nearestCorner switch
            {
                Corner.BottomLeft or Corner.TopLeft => imageMin.X + InlinePad,
                _ => imageMin.X + imageSize.X - _inlineSize.X - InlinePad,
            };
            posY = nearestCorner switch
            {
                Corner.TopLeft or Corner.TopRight => imageMin.Y + InlinePad,
                _ => imageMin.Y + imageSize.Y - _inlineSize.Y - InlinePad,
            };
                
        ImGui.SetNextWindowPos(new Vector2(posX, posY), ImGuiCond.Always);
            _corner = nearestCorner;  // Update the corner tracking
            _inlineSnappedThisInteraction = true;
        }
        else if (boundsChanged && !_inlineDragActive && _inlineFramesSinceMouseUp > 0)
        {
            // Bounds changed (viewport resized) - reposition the window to stay in its current corner
            ImGui.SetNextWindowPos(new Vector2(posX, posY), ImGuiCond.Always);
        }
        
        ImGui.SetNextWindowSize(_inlineSize, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(
            new Vector2(InlineMinW, InlineMinH),
            new Vector2(Math.Max(InlineMinW, imageSize.X - InlinePad * 2), Math.Max(InlineMinH, imageSize.Y - InlinePad * 2)));

        ImGuiWindowFlags flags =
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoScrollWithMouse |
            ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoDocking;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(4, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.08f, 0.08f, 0.08f, 0.90f));
        bool beginOk = ImGui.Begin(Localization.Label("text.common.camera_view", "Camera View##CamViewInline"), flags);
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);

        if (!beginOk) { ImGui.End(); return; }

        _inlineSize = ImGui.GetWindowSize();
        
        // Store the window's actual position BEFORE we snap it, so next frame we can calculate
        // the nearest corner based on where the user actually dragged it to
        if (_inlineFramesSinceMouseUp == 0)
        {
            // Just released the mouse - store the position for nearest-corner calculation
            _inlineWindowPosBeforeSnap = ImGui.GetWindowPos();
        }

        Vector2 winPos = ImGui.GetWindowPos();
        Vector2 winSz = _inlineSize;
        bool leftDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        bool hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows);
        
        // ── Track mouse interaction state for camera input suppression ─────────────
        bool mouseJustPressed = leftDown && !_inlineMouseWasDownLastFrame;
        switch (leftDown)
        {
            case true when hovered:
                {
                    if (mouseJustPressed)
                    {
                        _inlineMouseDownPos = mouse;
                        _inlineSnappedThisInteraction = false;  // Reset snap flag for new drag
                    }

                    _inlineFramesSinceMouseUp = 0;
                    break;
                }
            // Mouse was just released - end drag mode
            case false when _inlineMouseWasDownLastFrame:
                _inlineDragActive = false;
                _inlineFramesSinceMouseUp = 0;
                break;
            case false:
                _inlineFramesSinceMouseUp++;
                break;
        }
        
        _inlineMouseWasDownLastFrame = leftDown && hovered;
        _inlineWindowLastPos = winPos;

        bool overResizeGrip = mouse.X >= winPos.X + winSz.X - 28f &&
                              mouse.X <= winPos.X + winSz.X + 12f &&
                              mouse.Y >= winPos.Y + winSz.Y - 28f &&
                              mouse.Y <= winPos.Y + winSz.Y + 12f;

        bool sizeChangedThisFrame = _hasPrevInlineWindowSize &&
                                    (MathF.Abs(winSz.X - _prevInlineWindowSize.X) > 0.1f ||
                                     MathF.Abs(winSz.Y - _prevInlineWindowSize.Y) > 0.1f);

        if (!leftDown)
            _inlineResizeDragActive = false;
        else if (!_inlineResizeDragActive && ((hovered && overResizeGrip) || sizeChangedThisFrame))
            _inlineResizeDragActive = true;

        // When resize ends, reset snap flags to allow snapping to nearest corner
        if (_inlineResizeDragActiveLastFrame && !_inlineResizeDragActive)
        {
            _inlineSnappedThisInteraction = false;
            _inlineFramesSinceMouseUp = 0;
        }

        _inlineResizeDragActiveLastFrame = _inlineResizeDragActive;
        _prevInlineWindowSize = winSz;
        _hasPrevInlineWindowSize = true;

        // Store current bounds for next frame to detect viewport resizing
        _prevImageMin = imageMin;
        _prevImageSize = imageSize;

        DrawCameraPreviewContents(spawned, detached: false);
        ImGui.End();
    }

    internal bool DetachedPreviewFocused { get; private set; }

    internal unsafe void RenderNativeDetachedPreview()
    {
        DetachedPreviewFocused = false;
        if (!Undocked || VeldridContext.Presenter == null) return;
        using var scope = FrameProfiler.Shared.Measure(ProfileStage.PreviewWindow);
        var windowClass = new ImGuiWindowClass { ViewportFlagsOverrideSet = ImGuiViewportFlags.NoAutoMerge };
        ImGui.SetNextWindowClass(&windowClass);
        ImGui.SetNextWindowSize(new Vector2(640, 420), ImGuiCond.FirstUseEver);
        bool open = true;
        bool expanded = ImGui.Begin(Localization.Label("text.common.camera_view", "Camera View###DetachedCameraPreview"),
            ref open, ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoScrollbar);
        DetachedPreviewFocused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (expanded && open) DrawCameraPreviewContents(GetSpawnedCamerasPublic(), detached: true);
        ImGui.End();
        if (!open) DockToInlineVisible();
    }

    internal unsafe void DrawCameraPreviewContents(List<CameraSceneObject> spawned, bool detached)
    {
        var (activeCam, sceneObj) = DrawCameraDropdown(spawned);

        ImGui.SameLine();
        DrawRuleOfThirdsToggle();

        ImGui.SameLine();
        DrawParticlePreviewToggle();

        ImGui.SameLine();
        if (detached ? ViewportIcons.Button("vpDock", ViewportIcons.Dock, Localization.T("text.window.camera.dock")) :
            ViewportIcons.Button("vpPopOut", ViewportIcons.PopOut, Localization.T("text.panel.viewport.pop")))
        {
            if (detached) DockToInlineVisible();
            else
            {
                Undocked = true;
                if (VeldridContext.Presenter == null) PopRequested?.Invoke();
            }
            return;
        }

        ImGui.SameLine();
        {
            if (!OverlaysEnabled)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.20f, 0.20f, 0.20f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.30f, 0.30f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.40f, 0.40f, 0.40f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.50f, 0.50f, 0.50f, 1.0f));
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.25f, 0.45f, 0.25f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.55f, 0.30f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.35f, 0.60f, 0.35f, 1.0f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.90f, 0.95f, 0.90f, 1.0f));
            }

            if (ViewportIcons.Button("vpOverlays", ViewportIcons.Overlays, Localization.T("text.common.overlays")))
                OverlaysEnabled = !OverlaysEnabled;

            ImGui.PopStyleColor(4);
        }

        ImGui.SameLine();
        DrawRenderModeSelector(detached ? "PreviewWindowHeader" : "PreviewInlineHeader", detached ? 176f * UiTheme.Scale : 176f);
        if (detached) ImGui.Separator();

        var avail = ImGui.GetContentRegionAvail();
        if (avail.X >= 4 && avail.Y >= 4)
        {
            Vector2 drawSize = GetPreviewDrawSize(avail);
            uint w = (uint)Math.Max(1, (int)MathF.Round(drawSize.X));
            uint h = (uint)Math.Max(1, (int)MathF.Round(drawSize.Y));
            ulong image = RenderCameraPreview(activeCam, sceneObj, w, h);

            Vector2 startPos = ImGui.GetCursorPos();
            if (avail.X > drawSize.X)
                ImGui.SetCursorPosX(startPos.X + (avail.X - drawSize.X) * 0.5f);
            if (avail.Y > drawSize.Y)
                ImGui.SetCursorPosY(startPos.Y + (avail.Y - drawSize.Y) * 0.5f);

            // Handle input AFTER cursor is positioned (so bounds are correct for centered image)
            bool allowCameraInput = ImGui.IsWindowHovered();
            var previewImageMin = ImGui.GetCursorScreenPos();
            var previewImageSize = drawSize;
            HandleFreeFlyPublic(activeCam, sceneObj, allowCameraInput, previewImageMin, previewImageSize);

            RenderTransparencyBackground(previewImageMin, previewImageSize);
            ImGui.Image(
                new ImTextureRef(texId: image),
                drawSize,
                new Vector2(0, 1),
                new Vector2(1, 0));

            MainViewport?.DrawNuxTStatusOverlay(this, previewImageMin);

            RenderRuleOfThirdsOverlay(previewImageMin, previewImageSize);

            // Gizmo rotation-arc overlay (drawn on the ImGui draw list so it
            // sits on top of the rendered preview image, using the screen
            // rect of that image for correct screen-space projection).
            if (OverlaysEnabled)
                Gizmo?.RenderOverlay(activeCam, previewImageMin, previewImageSize);

            if (HighQualityPreviewEnabled)
                RenderFpsOverlay(previewImageMin, previewImageSize, Corner.BottomRight);
        }

    }

    internal bool DrawParticlePreviewToggle()
    {
        Viewport stateViewport = MainViewport ?? this;
        if (!stateViewport.ParticlePreviewEnabled)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.20f, 0.20f, 0.20f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.30f, 0.30f, 0.30f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.40f, 0.40f, 0.40f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.60f, 0.60f, 0.60f, 1.0f));
        }
        else
        {
            var accentColor = stateViewport.GetAccentColorFromPreferences();
            ImGui.PushStyleColor(ImGuiCol.Button, accentColor with { W = 0.6f });
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, accentColor with { W = 0.8f });
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, accentColor);
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.0f, 1.0f, 1.0f, 1.0f));
        }

        bool clicked = ViewportIcons.Button("vpParticles", ViewportIcons.Particles,
            Localization.T("text.panel.viewport.particle_preview"));
        if (clicked)
            stateViewport.ParticlePreviewEnabled = !stateViewport.ParticlePreviewEnabled;

        ImGui.PopStyleColor(4);
        return clicked;
    }

    public (Camera, CameraSceneObject?) DrawCameraDropdown(List<CameraSceneObject> spawned)
    {
        string currentLabel = _selectedCameraIndex switch
        {
            RenderOutputIndex => Localization.T("text.common.render_output"),
            0 => Localization.T("text.panel.viewport.work_camera"),
            _ => _selectedCameraIndex - 1 < spawned.Count ? spawned[_selectedCameraIndex - 1].Name : Localization.T("text.common.render_output")
        };

        ImGui.SetNextItemWidth(160f * UiTheme.Scale);
        if (ImGui.BeginCombo("##camSelect", currentLabel))
        {
            bool roSel = _selectedCameraIndex == RenderOutputIndex;
            if (ImGui.Selectable(Localization.Label("text.common.render_output", "Render Output##camRO"), roSel)) _selectedCameraIndex = RenderOutputIndex;
            if (roSel) ImGui.SetItemDefaultFocus();

            bool workSel = _selectedCameraIndex == 0;
            if (ImGui.Selectable(Localization.Label("text.panel.viewport.work_camera", "Work Camera"), workSel)) _selectedCameraIndex = 0;
            if (workSel) ImGui.SetItemDefaultFocus();

            for (int i = 0; i < spawned.Count; i++)
            {
                bool sel = _selectedCameraIndex == i + 1;
                if (ImGui.Selectable(spawned[i].Name + "##cam" + i, sel))
                    _selectedCameraIndex = i + 1;
                if (sel) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        if (_selectedCameraIndex > spawned.Count) _selectedCameraIndex = 0;
        return GetActiveCameraPreview(spawned);
    }

    public Vector2 GetPreviewDrawSize(Vector2 available)
    {
        float fallbackAspect = available.Y > 0f ? available.X / available.Y : (16f / 9f);
        float targetAspect = GetProjectPreviewAspect(fallbackAspect);
        return FitSizeToAspect(available, targetAspect);
    }

    private float GetProjectPreviewAspect(float fallbackAspect)
    {
        var mainVp = MainViewport;
        int width = mainVp?.PropertiesPanel?.GetResolutionWidth() ?? 0;
        int height = mainVp?.PropertiesPanel?.GetResolutionHeight() ?? 0;
        if (width <= 0 || height <= 0)
            return fallbackAspect > 0f ? fallbackAspect : (16f / 9f);

        return width / (float)height;
    }

    private static Vector2 FitSizeToAspect(Vector2 available, float aspect)
    {
        float availW = MathF.Max(1f, available.X);
        float availH = MathF.Max(1f, available.Y);
        float safeAspect = aspect > 0f ? aspect : (availW / availH);

        float drawW = availW;
        float drawH = drawW / safeAspect;
        if (drawH > availH)
        {
            drawH = availH;
            drawW = drawH * safeAspect;
        }

        return new Vector2(drawW, drawH);
    }

    /// <summary>
    /// Updates every camera view currently referenced by a scene object's
    /// <see cref="SceneObject.CameraTextureObjectId"/>. Each camera has a stable material
    /// texture separate from the render target, including when a camera sees its own screen.
    /// </summary>
    public unsafe void UpdateCameraTextureFeeds()
    {
        _editorFeedsPending = false;
        // Includes collection, feed rendering and texture copies, but not the visible preview.
        using var profileScope = FrameProfiler.Shared.Measure(ProfileStage.CameraFeeds);
        if (!IsPreviewViewport || Gl == null || MainViewport == null)
            return;

        var objects = new List<SceneObject>();
        foreach (var root in MainViewport.SceneObjects)
            CollectCameraTextureObjects(root, objects);
        if (objects.Count == 0 && _cameraFeedTextures.Count == 0) return;

        var cameras = new Dictionary<string, CameraSceneObject>(StringComparer.Ordinal);
        foreach (var camera in GetSpawnedCamerasPublic())
        {
            if (!string.IsNullOrEmpty(camera.ObjectId))
                cameras[camera.ObjectId] = camera;
        }

        // Allocate and assign all destinations first. This means feeds sample
        // the previous completed frame rather than the shared preview target,
        // avoiding recursive read/write feedback when cameras see screens.
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var obj in objects)
        {
            if (!cameras.ContainsKey(obj.CameraTextureObjectId))
            {
                obj.CameraTextureId = 0;
                continue;
            }
            active.Add(obj.CameraTextureObjectId);
            obj.CameraTextureId = GetOrCreateCameraFeedTexture(obj.CameraTextureObjectId);
        }
        foreach (string unused in _cameraFeedTextures.Keys.Where(id => !active.Contains(id)).ToArray())
        {
            VeldridTextureAssets.Delete(Gl, _cameraFeedTextures[unused]);
            _cameraFeedTextures.Remove(unused);
        }
        if (active.Count == 0) return;

        bool overlays = OverlaysEnabled;
        bool renderFeedsHighQuality =
            _viewportRenderMode == ViewportRenderMode.Rendered ||
            MainViewport._viewportRenderMode == ViewportRenderMode.Rendered;
        OverlaysEnabled = false;
        bool wasProfilingCameraFeeds = _profilingCameraFeeds;
        _profilingCameraFeeds = true;
        try
        {
            foreach (var cameraId in objects.Select(o => o.CameraTextureObjectId).Distinct(StringComparer.Ordinal))
            {
                if (!cameras.TryGetValue(cameraId, out var camera)) continue;
                uint destination = _cameraFeedTextures[cameraId];

                camera.SyncCameraToTransform();
                FrameProfiler.Shared.Count(ProfileCounter.CameraFeedRenderInvocations);
                _cameraFeedRevision++;
                if (TryRenderNativeCamera(camera.ViewCamera, camera, CameraFeedSize, CameraFeedSize, destination, renderFeedsHighQuality, out _))
                    continue;
                ResizeFboPublic(CameraFeedSize, CameraFeedSize);
                RenderScenePublic(camera.ViewCamera, camera, CameraFeedSize, CameraFeedSize,
                    highQuality: renderFeedsHighQuality, applyCameraEffects: true);

                if (_cameraFeedCopyFbo == 0)
                    Gl.GenFramebuffers(1, out _cameraFeedCopyFbo);
                Gl.BindFramebuffer(GLEnum.ReadFramebuffer, _previewFbo);
                Gl.ReadBuffer(GLEnum.ColorAttachment0);
                Gl.BindFramebuffer(GLEnum.DrawFramebuffer, _cameraFeedCopyFbo);
                Gl.FramebufferTexture2D(GLEnum.DrawFramebuffer, GLEnum.ColorAttachment0,
                    GLEnum.Texture2D, destination, 0);
                Gl.DrawBuffer(GLEnum.ColorAttachment0);
                Gl.BlitFramebuffer(0, 0, (int)CameraFeedSize, (int)CameraFeedSize,
                    0, 0, (int)CameraFeedSize, (int)CameraFeedSize,
                    ClearBufferMask.ColorBufferBit, GLEnum.Linear);
                if (VeldridContext.Assets is { } assets) assets.GetFeed(destination).Latest = VeldridTextureAssets.CameraFeed.Writer.OpenGL;
            }
        }
        finally
        {
            _profilingCameraFeeds = wasProfilingCameraFeeds;
            OverlaysEnabled = overlays;
            Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        }
    }

    private static void CollectCameraTextureObjects(SceneObject obj, List<SceneObject> result)
    {
        if (!string.IsNullOrEmpty(obj.CameraTextureObjectId)) result.Add(obj);
        else obj.CameraTextureId = 0;
        foreach (var child in obj.Children)
            CollectCameraTextureObjects(child, result);
    }

    private unsafe uint GetOrCreateCameraFeedTexture(string cameraId)
    {
        if (_cameraFeedTextures.TryGetValue(cameraId, out uint existing)) return existing;

        Gl!.GenTextures(1, out uint texture);
        Gl.BindTexture(GLEnum.Texture2D, texture);
        // A self-referencing screen has transparent black history on its first frame.
        byte[] initial = new byte[CameraFeedSize * CameraFeedSize * 4];
        using (var transfer = new GlTextureBridge.TransferState(Gl, read: false, texture))
        fixed (byte* pixels = initial)
            Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, CameraFeedSize, CameraFeedSize,
                0, GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
        Gl.BindTexture(GLEnum.Texture2D, 0);
        VeldridContext.Assets?.RegisterFeed(texture, CameraFeedSize, initial);
        _cameraFeedTextures[cameraId] = texture;
        return texture;
    }

    internal ulong RenderCameraPreview(Camera camera, CameraSceneObject? cameraObject, uint width, uint height)
    {
        // The detached preview can still be visible while the main viewport is collapsed.
        if (_editorFeedsPending) UpdateCameraTextureFeeds();
        Gizmo = MainViewport!.Gizmo;
        _displayPreviewWidth = width;
        _displayPreviewHeight = height;
        UsesOpenGlScene = !TryRenderNativeCamera(camera, cameraObject, width, height, 0, false, out var image);
        if (!UsesOpenGlScene) return image;
        ResizeFboPublic(width, height);
        RenderScenePublic(camera, cameraObject, width, height);
        return _previewColorTex;
    }

    private bool TryRenderNativeCamera(Camera camera, CameraSceneObject? cameraObject, uint width, uint height,
        uint feedId, bool highQuality, out ulong image, bool export = false, bool progressiveExport = false)
    {
        image = 0;
        if (VeldridContext.SceneRenderer is not { } renderer || MainViewport is not { } main)
            return false;
        // Interactive views draw with OpenGL while material variants compile; an export waits for them.
        if (!main.NativeMaterialsReady(renderer, wait: export)) return false;
        bool wasHidden = main._showHiddenObjects;
        main._showHiddenObjects = _showHiddenObjects;
        using var preparation = SceneObject.SuspendRenderEvaluation();
        try
        {
            PrepareCameraScene();
            var presenter = VeldridContext.Presenter;
            if (presenter == null && feedId == 0 && !export) ResizeFboPublic(width, height);
            image = main.RenderVeldridScene(renderer, VeldridContext.PostProcessor!, camera, cameraObject, width, height,
                Vector2.Zero, new Vector2(width, height), presenter, this,
                feedId != 0 ? VeldridContext.Assets!.GetFeed(feedId) : null, highQuality, export, progressiveExport);
            return feedId != 0 || image != 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Veldrid] Camera {(export ? "export" : feedId == 0 ? "preview" : "feed")} failed: {ex}. Reverting to OpenGL.");
            main.InvalidateNativeThumbnail();
            VeldridContext.DisableSceneRenderer();
            return false;
        }
        finally { main._showHiddenObjects = wasHidden; }
    }

    private void PrepareCameraScene()
    {
        Mesh.DeltaTime = ImGui.GetIO().DeltaTime;
        bool timelinePlaying = Timeline.Instance?.IsPlaying ?? false;
        Mesh.AnimatedTextureTimelineTimeSeconds = (Timeline.Instance?.CurrentFrame ?? 0) /
            (double)MathF.Max(1f, Timeline.Instance?.Framerate ?? 30f);
        if (!IsPreviewViewport)
        {
            using var particleScope = FrameProfiler.Shared.Measure(ProfileStage.ParticleUpdate);
            UpdateParticleSpawners(SceneObjects, (float)Mesh.DeltaTime, timelinePlaying);
        }
        InverseKinematicsSolver.Evaluate(MainViewport!.SceneObjects, Timeline.Instance?.CurrentFrame ?? 0, Timeline.Instance?.Framerate ?? 30f);
        UpdateWiggle();
        UpdateCloth();
        UpdateProceduralEffects(MainViewport.SceneObjects, GetTimelineEffectTimeSeconds());
    }

    public void RenderScenePublic(Camera cam, CameraSceneObject? sceneObj, uint w, uint h,
        bool highQuality = false, bool applyCameraEffects = false, bool applyWatermark = false,
        bool progressiveNuxTExport = false)
    {
        if (Gl == null || MainViewport == null) return;
        VeldridContext.SyncCameraFeedsToGl();
        using var uncachedPreparation = SceneObject.SuspendRenderEvaluation();
        PrepareCameraScene();
        bool timelinePlaying = Timeline.Instance?.IsPlaying ?? false;
        // Render substages/counters aggregate across all views; feed time stays out of PreviewScene.
        using var sceneScope = FrameProfiler.Shared.Measure(
            _profilingCameraFeeds ? ProfileStage.CameraFeeds : ProfileStage.PreviewScene);
        if (!_profilingCameraFeeds)
            FrameProfiler.Shared.Count(ProfileCounter.PreviewRenderInvocations);

        ViewportRenderMode effectiveMode = highQuality ? ViewportRenderMode.Rendered : _viewportRenderMode;
        SceneRenderMode renderMode = effectiveMode == ViewportRenderMode.Rendered
            ? SceneRenderMode.Rendered
            : SceneRenderMode.Unrendered;
        bool forceUnshaded = effectiveMode == ViewportRenderMode.FlatUnshaded ||
                             effectiveMode == ViewportRenderMode.Wireframe;
        bool wireframeMode = effectiveMode == ViewportRenderMode.Wireframe;
        RenderedPassMode effectivePassMode = highQuality ? RenderedPassMode.Combined : _renderedPassMode;
        SceneRenderMode rasterRenderMode = renderMode;
        EnsureColorManagementTargets(true, w, h, ResolveColorManagementSettings(MainViewport.PropertiesPanel, sceneObj).Enabled &&
            (renderMode == SceneRenderMode.Rendered || applyCameraEffects) && effectivePassMode == RenderedPassMode.Combined);
        bool previewWorldGi = rasterRenderMode == SceneRenderMode.Rendered &&
                      MainViewport.PropertiesPanel?.IndirectLightingEnabled == true &&
                      string.Equals(MainViewport.PropertiesPanel.GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);
        bool previewScreenSpaceGi = rasterRenderMode == SceneRenderMode.Rendered &&
                        MainViewport.PropertiesPanel?.IndirectLightingEnabled == true &&
                        !string.Equals(MainViewport.PropertiesPanel.GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);
        Mesh.IndirectWorldEnabled = previewWorldGi;
        Mesh.IndirectWorldStrength = Math.Clamp(MainViewport.PropertiesPanel?.IndirectLightingStrength ?? 1f, 0f, 4f);
        Mesh.SssEnabled = rasterRenderMode == SceneRenderMode.Rendered && MainViewport.PropertiesPanel?.SubsurfaceEnabled == true;

        Camera renderCamera;
        mat4 view, proj;
        {
            using var preparationScope = FrameProfiler.Shared.Measure(ProfileStage.PreviewPreparation);
            Gl.BindFramebuffer(GLEnum.Framebuffer, _previewFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.Viewport(0, 0, w, h);

            Gl.Enable(GLEnum.DepthTest);
            Gl.DepthFunc(GLEnum.Less);
            Gl.Enable(GLEnum.CullFace);
            Gl.CullFace(GLEnum.Back);
            Gl.FrontFace(GLEnum.Ccw);

            float[] bg = MainViewport.PropertiesPanel?.BackgroundColor ?? [0.18f, 0.18f, 0.18f, 1.0f];
            if (MainViewport.PropertiesPanel?.TransparentBackground == true)
                Gl.ClearColor(0f, 0f, 0f, 0f);
            else
                Gl.ClearColor(bg[0], bg[1], bg[2], bg[3]);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            float aspect = h > 0 ? (float)w / h : 1f;

            renderCamera = BuildPreparedCamera(cam, sceneObj);

            view = renderCamera.GetViewMatrix();
            proj = renderCamera.GetProjectionMatrix(aspect);
        }

        MainViewport.RenderSkyPublic(renderCamera, w, h);
        MainViewport.RenderBackgroundPlanePublic(w, h);


        using var evaluation = SceneObject.BeginRenderEvaluation();
        ResetModifierEvaluation();
        foreach (var root in MainViewport.SceneObjects)
            root.RefreshInheritedMaterials();
        Mesh.AdvanceAnimatedTextures = timelinePlaying || MainWindow.IsAnimationRenderExportActive;
        int textureAnimFps = Math.Clamp(MainViewport.PropertiesPanel?.TextureAnimationFps ?? 20, 1, 240);
        Mesh.AnimatedTextureSpeedScale = textureAnimFps / 20.0;
        Mesh.ShadowsEnabled = false;
        Mesh.ShadowMapTexture = 0;
        Mesh.ShadowLightSpaceMatrix = mat4.Identity;
        Mesh.ShadowDebugMode = 0;
        bool globalShadows = MainViewport.PropertiesPanel?.ShadowsEnabled ?? true;
        FillLightUniforms fillLights = CollectFillLights(MainViewport.SceneObjects, rasterRenderMode,
            globalShadows && rasterRenderMode == SceneRenderMode.Rendered);
        Mesh.DirectionalShadowEnabled = globalShadows && (Mesh.MainFillLightCastsShadows ||
                        Mesh.SunFillLightCastsShadows ||
                        Mesh.MoonFillLightCastsShadows);
        Array.Clear(Mesh.PointShadowCubeTextures, 0, Mesh.PointShadowCubeTextures.Length);

        Dictionary<LightSceneObject, int> pointShadowIndices = new();
        var allPointLights = new List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex, vec3 direction, float indirectEnergy, float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)>();
        vec3 camPos = renderCamera.Position;

        if (rasterRenderMode == SceneRenderMode.Rendered)
        {
            Mesh.TransparentShadowsEnabled = globalShadows && MainViewport.PropertiesPanel?.TransparentShadows == true;
            if (!Mesh.TransparentShadowsEnabled)
                ReleaseTransparentShadowTargets(preview: true);
            ConfigureShadowAndSubsurfaceProperties(MainViewport.PropertiesPanel);
            Mesh.ShadowDebugMode = effectivePassMode == RenderedPassMode.Shadow ? 1 : (effectivePassMode == RenderedPassMode.SolidColors ? 2 : 0);
            if (Mesh.DirectionalShadowEnabled)
                RenderShadowMapPublic();
            if (globalShadows)
                pointShadowIndices = RenderPointShadowMapsPublic(camPos);
        }

        using var fillShadowMap = BindCustomFillShadowMap(MainViewport.SceneObjects, ref fillLights);

        // ── Upload scene UBO ─────────────────────────────────────────────────
        if (_sceneUBO != null)
        {
            Mesh.SceneUBO = _sceneUBO;
            float fillStrength    = Math.Clamp(Mesh.GlobalFillLightStrength, 0f, 5f);
            var   fillColor       = new vec3(
                Math.Clamp(Mesh.GlobalFillLightColor.x, 0f, 1f),
                Math.Clamp(Mesh.GlobalFillLightColor.y, 0f, 1f),
                Math.Clamp(Mesh.GlobalFillLightColor.z, 0f, 1f));
            float sunStrength     = Math.Clamp(Mesh.GlobalSunFillLightStrength, 0f, 5f);
            float moonStrength    = Math.Clamp(Mesh.GlobalMoonFillLightStrength, 0f, 5f);
            float ambientStrength = Math.Clamp(Mesh.GlobalAmbientStrength, 0f, 5f);
            var   ambientColor    = new vec3(
                Math.Clamp(Mesh.GlobalAmbientColor.x, 0f, 1f),
                Math.Clamp(Mesh.GlobalAmbientColor.y, 0f, 1f),
                Math.Clamp(Mesh.GlobalAmbientColor.z, 0f, 1f));

            bool mainShadows = Mesh.MainFillLightCastsShadows && !Mesh.SunFillLightCastsShadows && !Mesh.MoonFillLightCastsShadows;
            bool sunShadows  = Mesh.SunFillLightCastsShadows && !Mesh.MoonFillLightCastsShadows;
            bool moonShadows = Mesh.MoonFillLightCastsShadows;

            _sceneUBO.Upload(
                Mesh.ShadowLightSpaceMatrix,
                ambientColor * ambientStrength,
                new vec3(1f, 1f, 1f).Normalized,
                fillColor * fillStrength,
                Mesh.GlobalSunFillLightDirection,
                Mesh.GlobalSunFillLightColor * sunStrength,
                Mesh.GlobalMoonFillLightDirection,
                Mesh.GlobalMoonFillLightColor * moonStrength,
                Mesh.ShadowDebugMode,
                mainShadows,
                sunShadows,
                moonShadows,
                fillLights);
        }

        if (rasterRenderMode == SceneRenderMode.Rendered)
            CollectPointLights(MainViewport.SceneObjects, rasterRenderMode, pointShadowIndices, previewScreenSpaceGi, allPointLights);

        if (wireframeMode)
            Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Line);

        bool outlineNormals = (renderMode == SceneRenderMode.Rendered || applyCameraEffects) &&
            effectivePassMode == RenderedPassMode.Combined && NeedsOutlineNormals(sceneObj);
        bool reflectionNormals = !forceUnshaded && NeedsReflectionNormals(MainViewport.PropertiesPanel, MainViewport.SceneObjects);
        SetGiDrawBuffers(previewScreenSpaceGi && effectivePassMode == RenderedPassMode.Combined,
            clear: true, outlineNormals: outlineNormals || reflectionNormals);
        if (MainViewport.GroundPlane != null && MainViewport.GroundPlaneVisible)
        {
            using var drawScope = FrameProfiler.Shared.Measure(ProfileStage.SceneDraw);
            SelectPointLightsForMesh(vec3.Zero, allPointLights);
            RenderMeshWithModeOverride(MainViewport.GroundPlane, MainViewport.GroundPlaneModel, view, proj, forceUnshaded);
        }

        var renderItems = _cachedRenderItems;
        var renderItemsNoAo = _cachedRenderItemsNoAo;
        var overlays = _cachedOverlays;
        renderItems.Clear();
        renderItemsNoAo.Clear();
        overlays.Clear();
        Frustum previewFrustum = Frustum.FromViewProj(proj * view);
        {
            using var collectionScope = FrameProfiler.Shared.Measure(ProfileStage.SceneCollection);
            CollectRenderPairs(MainViewport.SceneObjects, camPos, rasterRenderMode, previewFrustum, renderItems, renderItemsNoAo, overlays);
        }

        bool splitAoObjects = rasterRenderMode == SceneRenderMode.Rendered &&
                              _ambientOcclusionShader != null &&
                              MainViewport.PropertiesPanel?.AmbientOcclusionEnabled == true;

        if (splitAoObjects)
        {
            RenderDepthOrdered(view, proj, renderItems, allPointLights, forceUnshaded, translucentOnly: false,
                reflectionNormals: reflectionNormals);
        }
        else
        {
            renderItems.AddRange(renderItemsNoAo);
            RenderDepthOrdered(view, proj, renderItems, allPointLights, forceUnshaded, reflectionNormals: reflectionNormals);
        }
        if (wireframeMode)
            Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Fill);

        SetGiDrawBuffers(false);
        if (rasterRenderMode == SceneRenderMode.Rendered)
            RenderAmbientOcclusion(_previewFbo, _previewDepthTex, w, h, renderCamera.Near, renderCamera.Far, MainViewport.PropertiesPanel, effectivePassMode);

        if (splitAoObjects && effectivePassMode != RenderedPassMode.AmbientOcclusion)
        {
            SetGiDrawBuffers(previewScreenSpaceGi && effectivePassMode == RenderedPassMode.Combined,
                outlineNormals: outlineNormals || reflectionNormals);
            RenderDepthOrdered(view, proj, renderItemsNoAo, allPointLights, forceUnshaded, translucentOnly: false,
                reflectionNormals: reflectionNormals);
            SetGiDrawBuffers(false);
            renderItems.AddRange(renderItemsNoAo);
            if (wireframeMode)
                Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Line);
            RenderDepthOrdered(view, proj, renderItems, allPointLights, forceUnshaded, translucentOnly: true,
                reflectionNormals: reflectionNormals);
            if (wireframeMode)
                Gl.PolygonMode(GLEnum.FrontAndBack, PolygonMode.Fill);
        }

        ResolveSceneAlpha(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h);

        if (rasterRenderMode == SceneRenderMode.Rendered)
            ApplyIndirectLightingPassGeneric(_previewFbo, _previewColorTex, _previewDepthTex, _previewGlowPingFbo,
                w, h, _previewGiAlbedoTex, _previewGiRadianceTex, proj, MainViewport.PropertiesPanel, effectivePassMode, preview: true);

        PrepareLensDirt((renderMode == SceneRenderMode.Rendered || applyCameraEffects) &&
            effectivePassMode == RenderedPassMode.Combined ? sceneObj : null, w, h);
        // Shaded camera feeds can illuminate dirt without changing their existing scene glow/compositing behavior.
        if (renderMode == SceneRenderMode.Rendered || (applyCameraEffects && _captureLensDirt))
            ApplyGlowPassGeneric(_previewFbo, _previewColorTex, _previewGlowFbo, _previewGlowTex, _previewGlowPingFbo, _previewGlowPingTex,
                w, h, MainViewport.PropertiesPanel, effectivePassMode, compositeScene: renderMode == SceneRenderMode.Rendered);

        // Live camera textures must include their camera's post effects even
        // when the preview viewport itself is in a shaded/unrendered mode.
        bool interactivePreview = !applyCameraEffects && !highQuality && !applyWatermark;
        if (interactivePreview)
            ResolveDepthOfFieldFocus(_previewFbo, w, h, renderCamera.Near, renderCamera.Far, sceneObj);
        if ((renderMode == SceneRenderMode.Rendered || applyCameraEffects) &&
            effectivePassMode == RenderedPassMode.Combined)
        {
            ApplyMotionBlurPass(_previewFbo, _previewColorTex, _previewDepthTex, _previewGlowFbo, _previewGlowTex,
                w, h, renderCamera, sceneObj);
            ApplyOutlinePass(_previewFbo, _previewDepthTex, _previewOutlineNormalTex, _previewGlowFbo, _previewGlowTex,
                w, h, renderCamera.Near, renderCamera.Far, sceneObj);
            ApplyDepthOfFieldPass(_previewFbo, _previewColorTex, _previewDepthTex, _previewGlowFbo, _previewGlowTex,
                w, h, renderCamera.Near, renderCamera.Far, sceneObj);
            ApplyBloomPass(_previewFbo, _previewColorTex, _previewGlowFbo, _previewGlowTex,
                _previewGlowPingFbo, _previewGlowPingTex, w, h, sceneObj);
            ApplyLensDirtPass(_previewFbo, _previewColorTex, _previewGlowFbo, _previewGlowTex,
                _previewGlowPingFbo, _previewGlowPingTex, w, h, sceneObj);
            ApplyColorManagementPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, MainViewport.PropertiesPanel, sceneObj);
            ApplyColorCorrectionPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyVignettePass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyChromaticAberrationPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyDistortPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyHeatDistortPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyVhsPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyAntiAliasingPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, MainViewport.PropertiesPanel);
            ApplyFilmGrainPass(_previewFbo, _previewColorTex, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
            ApplyPixelatePass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);
        }
        else if (effectivePassMode == RenderedPassMode.Combined)
            ApplyCameraMaterialPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, sceneObj);

        ApplyCinematicBarsPass(_previewFbo, w, h, sceneObj);

        if (!applyCameraEffects && (applyWatermark ||
            (renderMode == SceneRenderMode.Rendered && effectivePassMode == RenderedPassMode.Combined)))
            ApplyWatermarkPass(_previewFbo, _previewGlowFbo, _previewGlowTex, w, h, MainViewport.PropertiesPanel);

        if (OverlaysEnabled)
        {
            using var overlaysScope = FrameProfiler.Shared.Measure(ProfileStage.Overlays);
            foreach (var (model, mesh) in overlays)
            {
                SelectPointLightsForMesh(new vec3(model.m30, model.m31, model.m32), allPointLights);
                mesh.Render(model, view, proj);
            }

            MainViewport.RenderOverlaysPublic(view, proj, (int)w, (int)h, glm.Degrees(renderCamera.FovY));

            // Selection outline (Sobel edge over a silhouette mask) so the
            // user can see which object is currently selected inside the
            // preview viewport.
            RenderSilhouettePassGeneric(_previewSilhouetteFbo, w, h, view, proj);
            // Composite the outline onto the preview framebuffer.
            Gl.BindFramebuffer(GLEnum.Framebuffer, _previewFbo);
            Gl.Viewport(0, 0, w, h);
            RenderEdgePassGeneric(_previewFbo, _previewSilhouetteTex, w, h);

            // Transform gizmo — uses the preview camera so the handles are
            // sized/perspective-correct relative to what the preview shows.
            Gizmo?.Render(cam, view, proj, Vector2.Zero, new Vector2(w, h));
        }

        // ── Pending pick (left-click) → GPU colour-ID pass ───────────────────
        if (interactivePreview) ExecutePreviewPick(w, h, view, proj, null);

        Gl.Disable(GLEnum.CullFace);
        Gl.Disable(GLEnum.DepthTest);
        Gl.BindFramebuffer(GLEnum.Framebuffer, 0);
        Mesh.ShadowsEnabled = false;
        Mesh.ShadowMapTexture = 0;
        Mesh.ShadowLightSpaceMatrix = mat4.Identity;
        Mesh.IndirectWorldEnabled = false;
        Mesh.ShadowDebugMode = 0;
        Array.Clear(Mesh.PointShadowCubeTextures, 0, Mesh.PointShadowCubeTextures.Length);
    }

    private void ExecutePreviewPick(uint width, uint height, mat4 view, mat4 projection, VeldridSceneRenderer? renderer)
    {
        if (_pendingPreviewPick is not { } point) return;
        _pendingPreviewPick = null;
        ExecuteViewportPick(width, height, view, projection, MainViewport!.SceneObjects, Vector2.Zero, point.Size, point.Offset, point.Ctrl, renderer);
    }

    private const float SpawnedCameraRollSpeed = MathF.PI / 2f;

    private static void ApplySpawnedCameraRoll(Camera camera, CameraSceneObject? sceneObj, bool freeFlyActive,
        bool keyboardBlocked, float deltaTime)
    {
        if (!freeFlyActive || keyboardBlocked || sceneObj == null || !ReferenceEquals(camera, sceneObj.ViewCamera))
            return;

        float direction = (Keybinds.Down("flyRollRight") ? 1f : 0f) -
                          (Keybinds.Down("flyRollLeft") ? 1f : 0f);
        if (direction != 0f && float.IsFinite(deltaTime) && deltaTime > 0f)
            camera.Roll += direction * SpawnedCameraRollSpeed * deltaTime;
    }

    public unsafe void HandleFreeFlyPublic(Camera cam, CameraSceneObject? sceneObj, bool hovered, Vector2 imageMin, Vector2 imageSize)
    {
        var io = ImGui.GetIO();
        bool keyboardBlocked = io.WantTextInput || io.AppFocusLost || Keybinds.IsCapturing;
        if (keyboardBlocked || !ImGui.IsMouseDown(ImGuiMouseButton.Right))
            _previewInput.StopFreeFly();
        if (HandleObjectPlacementInput(cam, sceneObj, hovered, imageMin, imageSize, true, UsesOpenGlScene ? null : VeldridContext.SceneRenderer) ||
            HandleDepthOfFieldFocusInput(sceneObj, hovered, imageMin, imageSize))
        {
            _previewInput.ClearPendingPick();
            _pendingPreviewPick = null;
            return;
        }
        // Allow input to continue while free-fly is active even if the ImGui
        // window hover state changes (the OS cursor is locked by SDL so the real
        // cursor never moved — only the internal ImGui position drifts).
        // Also continue while an orbit/pan/gizmo drag is active so the mouse-
        // wrap at the viewport edge can fire and the action keeps going even
        // when the cursor has been dragged past the ImGui window boundary.
        if (!_previewInput.IsFreeFlyActive && !_previewInput.HasLeftPressCapture && !hovered &&
            !_previewInput.IsDragging && !_previewInput.IsPanning && !_previewInput.IsGizmoDragging) return;

        HandleGizmoModeShortcuts(_previewInput, hovered);

        Vector2 mousePos = new Vector2(io.MousePos.X, io.MousePos.Y);

        // Gather full input state for undocked window (same as main viewport)
        bool mouseDown_Left = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        bool mouseDown_Right = ImGui.IsMouseDown(ImGuiMouseButton.Right);
        bool mouseDown_Middle = ImGui.IsMouseDown(ImGuiMouseButton.Middle);
        bool mouseClicked_Left = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        bool mouseClicked_Right = !keyboardBlocked && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        bool mouseReleased_Left = ImGui.IsMouseReleased(ImGuiMouseButton.Left);
        bool mouseReleased_Right = ImGui.IsMouseReleased(ImGuiMouseButton.Right);
        float mouseWheel = io.MouseWheel;

        bool flyForward = Keybinds.Down("flyForward");
        bool flyBackward = Keybinds.Down("flyBackward");
        bool flyLeft = Keybinds.Down("flyLeft");
        bool flyRight = Keybinds.Down("flyRight");
        bool flyUp = Keybinds.Down("flyUp");
        bool flyDown = Keybinds.Down("flyDown");
        bool flyFaster = Keybinds.Down("flyFaster");
        bool flySlower = Keybinds.Down("flySlower");

        bool toggleGizmoSpace = Keybinds.Pressed("toggleGizmoSpace");
        bool resetFlyCamera = Keybinds.Pressed("resetFlyCamera");

        // Process full input (orbit, pan, zoom, free-fly, gizmo) through the
        // centralized input handler. The gizmo is shared with the main viewport
        // (see InitPreviewViewport) so hover/drag works here as well.
        var previousCameraPose = (cam.Target, cam.Yaw, cam.Pitch, cam.Roll, cam.Distance);
        IntPtr inputWindow = SdlPlatform.GetWindowFromPlatformHandle((IntPtr)ImGui.GetWindowViewport().PlatformHandle);
        _previewInput.ProcessInput(
            cam,
            MainViewport?.Gizmo,
            imageMin,
            imageSize,
            inputWindow,
            mousePos,
            mouseDown_Left,
            mouseDown_Right,
            mouseDown_Middle,
            mouseClicked_Left,
            mouseClicked_Right,
            mouseReleased_Left,
            mouseReleased_Right,
            mouseWheel,
            flyForward, flyBackward, flyLeft, flyRight,
            flyUp, flyDown, flyFaster, flySlower,
            toggleGizmoSpace,
            resetFlyCamera,
            io.DeltaTime,
            hovered,
            io.KeyCtrl,
            OverlaysEnabled,
            snapFine: io.KeyShift
        );

        ApplySpawnedCameraRoll(cam, sceneObj, _previewInput.IsFreeFlyActive, keyboardBlocked, io.DeltaTime);

        // Idle preview frames must not rewrite authored camera transforms.
        if (previousCameraPose != (cam.Target, cam.Yaw, cam.Pitch, cam.Roll, cam.Distance))
            sceneObj?.SyncTransformFromCamera();

        if (_previewInput.HasPendingPick)
        {
            var (pickX, pickY) = _previewInput.PendingPickPosition;
            _pendingPreviewPick = (new Vector2(pickX, pickY) - imageMin, imageSize, _previewInput.PendingPickCtrl);
            _previewInput.ClearPendingPick();
        }
    }

    public bool TransparentBackground => (MainViewport?.PropertiesPanel ?? PropertiesPanel)?.TransparentBackground == true;

    public void RenderTransparencyBackground(Vector2 position, Vector2 size)
    {
        if (!TransparentBackground)
            return;

        const float cell = 16f;
        var draw = ImGui.GetWindowDrawList();
        for (int y = 0; y * cell < size.Y; y++)
            for (int x = 0; x * cell < size.X; x++)
            {
                var min = position + new Vector2(x * cell, y * cell);
                var max = position + Vector2.Min(new Vector2((x + 1) * cell, (y + 1) * cell), size);
                draw.AddRectFilled(min, max, (x + y) % 2 == 0 ? 0xFF383838u : 0xFF505050u);
            }
    }

    internal bool LastExportNative { get; private set; }

    public bool CaptureCurrentViewRgb(uint w, uint h, bool highQuality, out byte[] rgbPixels, bool showHiddenObjects = false)
        => CaptureCurrentView(w, h, highQuality, out rgbPixels, showHiddenObjects);

    public bool CaptureCurrentView(uint w, uint h, bool highQuality, out byte[] rgbPixels,
        bool showHiddenObjects = false, bool rgba = false)
        => CaptureCurrentView(w, h, highQuality, out rgbPixels, out _, out _, out _, showHiddenObjects, rgba);

    public unsafe bool CaptureCurrentView(uint w, uint h, bool highQuality, out byte[] rgbPixels,
        out bool renderComplete, out int completedSamples, out int totalSamples,
        bool showHiddenObjects = false, bool rgba = false, bool progressiveNuxTExport = false)
    {
        rgbPixels = Array.Empty<byte>();
        LastExportNative = false;
        renderComplete = true;
        completedSamples = 0;
        totalSamples = 0;
        if (Gl == null || MainViewport == null || w == 0 || h == 0)
            return false;
        if ((ulong)w * h > (ulong)Array.MaxLength / (rgba ? 4u : 3u))
            throw new ArgumentOutOfRangeException(nameof(w), $"The {w}x{h} export exceeds the maximum managed frame size.");

        var spawned = GetSpawnedCamerasPublic();
        var (activeCam, sceneObj) = GetRenderOutputCamera(spawned);

        bool previousOverlays = OverlaysEnabled;
        bool previousShowHiddenObjects = _showHiddenObjects;
        bool previousMainHidden = MainViewport._showHiddenObjects;
        OverlaysEnabled = false;
        _showHiddenObjects = showHiddenObjects;
        MainViewport._showHiddenObjects = showHiddenObjects;
        try
        {
            UpdateCameraTextureFeeds();
            bool native = TryRenderNativeCamera(activeCam, sceneObj, w, h, 0, highQuality, out _, export: true, progressiveExport: progressiveNuxTExport);
            if (!native)
            {
                ResizeFboPublic(w, h);
                RenderScenePublic(activeCam, sceneObj, w, h, highQuality, applyWatermark: true,
                    progressiveNuxTExport: progressiveNuxTExport);
            }

            bool usesNuxT = native && MainViewport.UseNuxTRenderer &&
                            (highQuality || _viewportRenderMode == ViewportRenderMode.Rendered) &&
                            (highQuality || _renderedPassMode == RenderedPassMode.Combined);
            if (progressiveNuxTExport && usesNuxT &&
                !MainViewport.TryGetNuxTExportProgress(this, out completedSamples, out totalSamples, out renderComplete))
            {
                throw new InvalidOperationException("NuxT export progress is unavailable.");
            }

            if (native)
            {
                rgbPixels = VeldridContext.SceneRenderer!.ReadExport(rgba);
                LastExportNative = true;
                return true;
            }
            if (!ReadFramebufferPixels(_previewFbo, w, h, rgba, out rgbPixels))
                return false;

            FlipRgbRows(rgbPixels, (int)w, (int)h, rgba ? 4 : 3);
            return true;
        }
        finally
        {
            _showHiddenObjects = previousShowHiddenObjects;
            MainViewport._showHiddenObjects = previousMainHidden;
            OverlaysEnabled = previousOverlays;
            if (previousShowHiddenObjects != showHiddenObjects)
                UpdateCameraTextureFeeds();
        }
    }

    private unsafe bool ReadFramebufferPixels(uint framebuffer, uint width, uint height, bool rgba,
        out byte[] pixels)
    {
        pixels = Array.Empty<byte>();
        if (Gl == null || framebuffer == 0 || width == 0 || height == 0)
            return false;

        int previousReadFramebuffer = Gl.GetInteger(GLEnum.ReadFramebufferBinding);
        int previousPackAlignment = Gl.GetInteger(GLEnum.PackAlignment);
        int previousPackRowLength = Gl.GetInteger(GLEnum.PackRowLength);
        int previousPackSkipPixels = Gl.GetInteger(GLEnum.PackSkipPixels);
        int previousPackSkipRows = Gl.GetInteger(GLEnum.PackSkipRows);
        int previousPackBuffer = Gl.GetInteger(GLEnum.PixelPackBufferBinding);
        int previousFramebufferReadBuffer = (int)GLEnum.ColorAttachment0;
        bool readFramebufferBound = false;
        try
        {
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, framebuffer);
            readFramebufferBound = true;
            previousFramebufferReadBuffer = Gl.GetInteger(GLEnum.ReadBuffer);
            if (Gl.CheckFramebufferStatus(GLEnum.ReadFramebuffer) != GLEnum.FramebufferComplete)
                return false;

            long byteCount;
            try
            {
                byteCount = checked((long)width * height * (rgba ? 4 : 3));
            }
            catch (OverflowException)
            {
                return false;
            }
            if (byteCount > int.MaxValue)
                return false;

            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.BindBuffer(GLEnum.PixelPackBuffer, 0);
            Gl.PixelStore(GLEnum.PackAlignment, 1);
            Gl.PixelStore(GLEnum.PackRowLength, 0);
            Gl.PixelStore(GLEnum.PackSkipPixels, 0);
            Gl.PixelStore(GLEnum.PackSkipRows, 0);
            pixels = new byte[(int)byteCount];
            fixed (byte* p = pixels)
                Gl.ReadPixels(0, 0, width, height, rgba ? GLEnum.Rgba : GLEnum.Rgb, GLEnum.UnsignedByte, p);
            return true;
        }
        finally
        {
            if (readFramebufferBound)
                Gl.ReadBuffer((GLEnum)previousFramebufferReadBuffer);
            Gl.PixelStore(GLEnum.PackAlignment, previousPackAlignment);
            Gl.PixelStore(GLEnum.PackRowLength, previousPackRowLength);
            Gl.PixelStore(GLEnum.PackSkipPixels, previousPackSkipPixels);
            Gl.PixelStore(GLEnum.PackSkipRows, previousPackSkipRows);
            Gl.BindBuffer(GLEnum.PixelPackBuffer, (uint)previousPackBuffer);
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)previousReadFramebuffer);
        }
    }

    private static void FlipRgbRows(byte[] rgbPixels, int width, int height, int channels = 3)
    {
        int stride = width * channels;
        byte[] row = new byte[stride];

        for (int y = 0; y < height / 2; y++)
        {
            int top = y * stride;
            int bottom = (height - 1 - y) * stride;

            Buffer.BlockCopy(rgbPixels, top, row, 0, stride);
            Buffer.BlockCopy(rgbPixels, bottom, rgbPixels, top, stride);
            Buffer.BlockCopy(row, 0, rgbPixels, bottom, stride);
        }
    }

    /// <summary>
    /// Returns the active render <see cref="Camera"/> based on <see cref="_activeCameraIndex"/>.
    /// Index 0 = work camera; 1+ = spawned cameras.
    /// Also returns the associated <see cref="CameraSceneObject"/> if applicable.
    /// </summary>
    private (Camera cam, CameraSceneObject? sceneObj) GetActiveRenderCamera()
    {
        if (_activeCameraIndex == RenderOutputIndex)
        {
            var spawnedRO = GetSpawnedCameras();
            return GetRenderOutputCamera(spawnedRO);
        }

        if (_activeCameraIndex == 0) return (Camera, null);

        var spawned = GetSpawnedCameras();
        int idx     = _activeCameraIndex - 1;

        if (idx >= 0 && idx < spawned.Count)
        {
            var camObj = spawned[idx];
            camObj.SyncCameraToTransform();
            return (camObj.ViewCamera, camObj);
        }

        _activeCameraIndex = 0;
        return (Camera, null);
    }

    /// <summary>
    /// Depth-first search for the <see cref="SceneObject"/> whose
    /// <see cref="SceneObject.PickColorId"/> matches <paramref name="pickId"/>.
    /// Returns null if no match is found.
    /// </summary>
    private static SceneObject? FindObjectByPickId(IEnumerable<SceneObject> objects, int pickId)
    {
        foreach (var obj in objects)
        {
            if (obj.PickColorId == pickId) return obj;
            var hit = FindObjectByPickId(obj.Children, pickId);
            if (hit != null) return hit;
        }
        return null;
    }

    // ── Camera / gizmo input ───────────────────────────────────────────────────

    private void HandleGizmoModeShortcuts(Input input, bool hovered)
    {
        if (Gizmo != null && (MainViewport ?? this).PreferencesPanel is { } preferences)
            Gizmo.SnapSettings = preferences.Snapping;
        if (!hovered || !OverlaysEnabled || Gizmo == null || Gizmo.Editing || ImGui.GetIO().AppFocusLost ||
            ImGui.IsAnyItemActive() || Input.IsAnyFreeFlyActive || input.HasLeftPressCapture ||
            input.IsDragging || input.IsPanning || input.IsGizmoDragging ||
            ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseDown(ImGuiMouseButton.Middle) ||
            ImGui.IsMouseDown(ImGuiMouseButton.Right))
            return;

        if (Keybinds.Pressed("toggleGizmoMove")) Gizmo.Mode ^= Gizmo3D.ToolMode.Move;
        if (Keybinds.Pressed("toggleGizmoRotate")) Gizmo.Mode ^= Gizmo3D.ToolMode.Rotate;
        if (Keybinds.Pressed("toggleGizmoBend")) Gizmo.Mode ^= Gizmo3D.ToolMode.Bend;
        if (Keybinds.Pressed("toggleGizmoScale")) Gizmo.Mode ^= Gizmo3D.ToolMode.Scale;
        if (Keybinds.Pressed("toggleSnapping"))
        {
            Gizmo.SnapSettings.Enabled = !Gizmo.SnapSettings.Enabled;
            (MainViewport ?? this).PreferencesPanel?.SavePreferences();
        }
    }

    private unsafe void HandleCameraInput(Vector2 imageMin, Vector2 imageSize, Camera camera, CameraSceneObject? sceneObj,
        bool transformToolbarHovered, VeldridSceneRenderer? renderer)
    {
        var io = ImGui.GetIO();
        bool keyboardBlocked = io.WantTextInput || io.AppFocusLost || Keybinds.IsCapturing;
        if (HandleBuildModeInput(camera, sceneObj, imageMin, imageSize, keyboardBlocked))
            return;
        if (keyboardBlocked || !ImGui.IsMouseDown(ImGuiMouseButton.Right))
            _input.StopFreeFly();
        if (HandleClothVertexInput(BuildPreparedCamera(camera, sceneObj), imageMin, imageSize, transformToolbarHovered))
            return;
        if (HandleTerrainDebrisInput(BuildPreparedCamera(camera, sceneObj), imageMin, imageSize, transformToolbarHovered))
            return;

        bool sceneInputCaptured = _input.HasLeftPressCapture || _input.IsDragging || _input.IsGizmoDragging ||
                                  _input.IsPanning || _input.IsFreeFlyActive;
        if (transformToolbarHovered && !sceneInputCaptured &&
            (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle) ||
             ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
            _transformToolbarOwnsMouse = true;

        // Keep toolbar presses out of scene input even if the pointer leaves before release.
        bool blockSceneInput = _transformToolbarOwnsMouse || (transformToolbarHovered && !sceneInputCaptured);
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseDown(ImGuiMouseButton.Middle) &&
            !ImGui.IsMouseDown(ImGuiMouseButton.Right))
            _transformToolbarOwnsMouse = false;
        if (blockSceneInput)
        {
            _input.ClearPendingPick();
            _pendingPickX = float.NaN;
            _pendingPickY = float.NaN;
            return;
        }

        if (HandleObjectPlacementInput(camera, sceneObj, ImGui.IsWindowHovered(), imageMin, imageSize, false, renderer) ||
            HandleDepthOfFieldFocusInput(sceneObj, ImGui.IsWindowHovered(), imageMin, imageSize))
        {
            _input.ClearPendingPick();
            _pendingPickX = float.NaN;
            _pendingPickY = float.NaN;
            return;
        }
        // Allow input to continue while free-fly is active even if the ImGui
        // mouse position has drifted outside the panel (the OS cursor is locked
        // so the real cursor never moved — only the internal position).
        // Also continue while an orbit/pan/gizmo drag is active so the mouse-
        // wrap at the viewport edge can fire and the action keeps going even
        // when the cursor has been dragged past the ImGui window boundary.
        bool windowHovered = ImGui.IsWindowHovered();
        if (!_input.IsFreeFlyActive && !_input.HasLeftPressCapture && !windowHovered &&
            !_input.IsDragging && !_input.IsPanning && !_input.IsGizmoDragging) return;

        // While free-fly is active, tell ImGui this window owns the mouse so
        // other panels and widgets do not receive hover/click events.
        if (_input.IsFreeFlyActive)
            ImGui.SetNextFrameWantCaptureMouse(true);

        Vector2 mousePos = new Vector2(io.MousePos.X, io.MousePos.Y);

        // Gather input state
        bool mouseDown_Left = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        bool mouseDown_Right = ImGui.IsMouseDown(ImGuiMouseButton.Right);
        bool mouseDown_Middle = ImGui.IsMouseDown(ImGuiMouseButton.Middle);
        bool mouseClicked_Left = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        bool mouseClicked_Right = !keyboardBlocked && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        bool mouseReleased_Left = ImGui.IsMouseReleased(ImGuiMouseButton.Left);
        bool mouseReleased_Right = ImGui.IsMouseReleased(ImGuiMouseButton.Right);
        float mouseWheel = io.MouseWheel;

        bool flyForward = Keybinds.Down("flyForward");
        bool flyBackward = Keybinds.Down("flyBackward");
        bool flyLeft = Keybinds.Down("flyLeft");
        bool flyRight = Keybinds.Down("flyRight");
        bool flyUp = Keybinds.Down("flyUp");
        bool flyDown = Keybinds.Down("flyDown");
        bool flyFaster = Keybinds.Down("flyFaster");
        bool flySlower = Keybinds.Down("flySlower");

        bool toggleGizmoSpace = Keybinds.Pressed("toggleGizmoSpace");
        bool resetFlyCamera = Keybinds.Pressed("resetFlyCamera");

        // Process input through the centralized input handler
        var previousCameraPose = (camera.Target, camera.Yaw, camera.Pitch, camera.Roll, camera.Distance);
        IntPtr inputWindow = SdlPlatform.GetWindowFromPlatformHandle((IntPtr)ImGui.GetWindowViewport().PlatformHandle);
        _input.ProcessInput(
            camera,
            Gizmo,
            imageMin,
            imageSize,
            inputWindow,
            mousePos,
            mouseDown_Left,
            mouseDown_Right,
            mouseDown_Middle,
            mouseClicked_Left,
            mouseClicked_Right,
            mouseReleased_Left,
            mouseReleased_Right,
            mouseWheel,
            flyForward, flyBackward, flyLeft, flyRight,
            flyUp, flyDown, flyFaster, flySlower,
            toggleGizmoSpace, resetFlyCamera,
            io.DeltaTime,
            windowHovered,
            io.KeyCtrl,
            OverlaysEnabled && !_buildMode,
            snapFine: io.KeyShift
        );

        ApplySpawnedCameraRoll(camera, sceneObj, _input.IsFreeFlyActive, keyboardBlocked, io.DeltaTime);

        if (previousCameraPose != (camera.Target, camera.Yaw, camera.Pitch, camera.Roll, camera.Distance))
            sceneObj?.SyncTransformFromCamera();

        // Sync old fields for backward compatibility
        _freeFly = _input.IsFreeFlyActive;
        _freeFlySpeed = _input.FreeFlySpeed;
        _dragging = _input.IsDragging;
        _panning = _input.IsPanning;
        _gizmoDragging = _input.IsGizmoDragging;

        // Handle pending pick
        if (_input.HasPendingPick)
        {
            var (pickX, pickY) = _input.PendingPickPosition;
            _pendingPickX = pickX;
            _pendingPickY = pickY;
            _pendingPickCtrl = _input.PendingPickCtrl;
            _input.ClearPendingPick();
        }
    }
}
