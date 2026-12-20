using System.Numerics;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.mdl.material.materials;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using NativeFileDialogSharp;
using Silk.NET.OpenGL;
using StbImageSharp;
using TimelinePanel = MineImatorSimplyRemade.core.ui.Panels.Timeline;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class PropertiesPanel : UiPanel
{
    private const string NoImageSelected = "No image selected";
    private const string BackgroundModeStretch = "stretch";
    private const string BackgroundModeFit = "fit";
    private const string BackgroundModeOriginal = "original";
    private string _pbrImportError = "";
    private readonly TextureImportDialog _textureImport = new();

    // ── Project tab state ─────────────────────────────────────────────────────

    public Node Floor;

    public readonly float[] BackgroundColor = [0.5764706f, 0.5764706f, 1f, 1f];

    public bool UseSky = true;
    public bool TransparentBackground;
    public string SkyMode = "minecraft";
    public string SkyTexture = "";
    public readonly float[] SkyRotation = [0f, 0f, 0f];
    public bool SkyboxMapped;
    public bool UseAdvancedSky;
    public bool FogEnabled = true;
    public bool WindEnabled;
    public float WindSpeed = 0.1f;
    public float WindStrength = 0.5f;
    public float WindDirection = 45f;
    public float WindDirectionalSpeed = 0.2f;
    public float WindDirectionalStrength = 1.5f;
    public bool OpaqueLeaves;
    public string Biome = "default";
    public BiomeColors CustomBiomeColors = new();
    public bool SkyFog = true;
    public bool CustomFogColor;
    public readonly float[] FogColor = [0.5764706f, 0.5764706f, 1f];
    public bool CustomObjectFogColor;
    public readonly float[] ObjectFogColor = [0.5764706f, 0.5764706f, 1f];
    public float FogDistance = 10000f;
    public float FogFadeSize = 2000f;
    public float FogHeight = 1250f;
    public bool HeightFog;
    public bool CustomHeightFogColor;
    public readonly float[] HeightFogColor = [0.5764706f, 0.5764706f, 1f];
    public float HeightFogSize = 4000f;
    public float HeightFogOffset = -3850f;
    public readonly float[] SkyHorizonDay = [0.72f, 0.84f, 1f];
    public readonly float[] SkyZenithDay = [0.28f, 0.55f, 0.95f];
    public readonly float[] SkyHorizonSunset = [1f, 0.48f, 0.2f];
    public readonly float[] SkyZenithSunset = [0.22f, 0.3f, 0.62f];
    public readonly float[] SkyHorizonNight = [0.055f, 0.075f, 0.16f];
    public readonly float[] SkyZenithNight = [0.008f, 0.012f, 0.045f];
    public string SunTexture = "minecraft:environment/sun.png";
    public string MoonTexture = "minecraft:environment/moon_phases.png";
    public string CloudTexture = "minecraft:environment/clouds.png";
    public readonly float[] CloudColor = [1f, 1f, 1f];
    public string CloudRenderMode = "3d";
    public bool CloudsVisible = true;
    public float CloudSpeed;
    public readonly float[] CloudOffset = [0f, 0f];
    public float CloudHeight = 2294f;
    public float CloudBlockSize = 1536f;
    public float CloudThickness = 64f;
    public int MoonPhase;
    public float SkyTime;
    public float SunSize = 16f;
    public readonly float[] SunAngle = [135f, 0f, 0f];
    public float MoonSize = 16f;
    public readonly float[] MoonAngle = [315f, 0f, 0f];
    public readonly float[] SunFillLightColor = [1f, 0.96862745f, 0.89411765f];
    public float SunFillLightStrength = 0.25f;
    public bool SunFillLightCastsShadows = true;
    public readonly float[] MoonFillLightColor = [0.6f, 0.65f, 1f];
    public float MoonFillLightStrength = 0.1f;
    public bool MoonFillLightCastsShadows = false;
    public bool Twilight = true;
    public bool ShowStars = true;
    public float StarDensity = 1f;
    public float StarBrightness = 1f;
    public float StarTwinkleSpeed = 1f;
    public readonly float[] StarColor = [1f, 1f, 1f];
    public readonly float[] NightCloudColor = [1f, 1f, 1f];
    public readonly float[] AmbientLightColor = [1f, 1f, 1f];
    public float AmbientLightStrength = 0.35f;
    public readonly float[] NightAmbientLightColor = [0.05f, 0.05f, 0.2f];
    public float NightAmbientLightStrength = 0.15f;
    public readonly float[] FillLightColor = [0.85f, 0.85f, 0.85f];
    public float FillLightStrength = 1f;
    public bool FillLightCastsShadows = true;

    public bool AntiAliasingEnabled;
    public float AntiAliasingSubpixel = 0.75f;
    public float AntiAliasingEdgeThreshold = 0.125f;
    public float AntiAliasingMinimumThreshold = 0.03125f;
    public int NuxTSamples = 32;
    public int NuxTMaxBounces = 4;
    public float NuxTResolutionScale = 0.5f;
    public float NuxTExposure = 1f;
    public int NuxTSeed = 1;
    public bool NuxTDenoiserEnabled;
    public float NuxTVolumeStepSize = 0.25f;
    public int NuxTVolumeMaxSteps = 96;
    public int NuxTVolumeLightSamples = 4;
    public bool NuxTVolumeShadows = true;
    public bool AmbientOcclusionEnabled = true;
    public float AmbientOcclusionRadius = 12f;
    public float AmbientOcclusionStrength = 1f;
    public int AmbientOcclusionSampleCount = 24;
    public readonly float[] AmbientOcclusionColor = [0f, 0f, 0f];
    public float AmbientOcclusionRatio = 0.222f;
    public float AmbientOcclusionRatioBalance = 0.35f;
    public bool IndirectLightingEnabled = true;
    public string GlobalIlluminationMode = "screenspace";
    internal const int MaxIndirectLightingBounces = 4;
    public int IndirectLightingBounces = 1;
    public int IndirectLightingResolutionDivisor = 1;
    public float IndirectLightingPrecision = 0.3f;
    public float IndirectLightingStrength = 1f;
    public float IndirectLightingRayStep = 3f;
    public float IndirectLightingBlurRadius = 1f;
    public bool IndirectLightingDenoiser = true;
    public float IndirectLightingDenoiserStrength = 100f;
    internal const int MaxReflectionBounces = 4;
    public float ReflectionPrecision = 0.5f;
    public float ReflectionEdgeFade;
    public float ReflectionThickness = 0.2f;
    public int ReflectionBounces = 1;
    public int ReflectionResolutionDivisor = 1;
    public bool WaterReflections = true;
    public float WaterRoughness;
    public float WaterWaveStrength = 1f;
    public float WaterWaveSpeed = 1f;
    public float WaterWaveScale = 1f;
    public int WaterWaveDetail = 6;
    public bool WaterMimicRtx;
    public int WaterRtxStyle;

    internal WaterSurfaceSettings GetWaterSurface() =>
        new WaterSurfaceSettings(WaterReflections, WaterRoughness, WaterWaveStrength, WaterWaveSpeed,
            WaterWaveScale, WaterWaveDetail, WaterMimicRtx, WaterRtxStyle).Validated();
    public bool ShadowsEnabled = true;
    public bool TransparentShadows;
    public int SunShadowBufferSize = 2048;
    public int SpotShadowBufferSize = 1024;
    public int PointShadowBufferSize = 1024;
    public float ShadowBlurStrength = 1f;
    public bool GlowEnabled;
    public float GlowStrength = 0.6f;
    public float GlowSize = 6f;
    public bool SubsurfaceEnabled;
    public int SubsurfaceBlurSamples = 8;
    public float SubsurfaceStrength = 1f;
    public float SubsurfaceDesaturation = 0f;
    public float SubsurfaceColorThreshold = 0f;
    public readonly float[] SubsurfaceRadiusRgb = [1f, 1f, 1f];
    public float SubsurfaceHighlightSize = 1f;
    public float SubsurfaceHighlightStrength = 1f;
    public float SubsurfaceHighlightSharpness = 2f;
    public float SubsurfaceHighlightDesaturation = 0f;
    public float SubsurfaceHighlightColorThreshold = 0f;
    public float SubsurfaceAbsorption = 0.35f;
    public bool ColorManagementEnabled = false;
    public int ColorManagementToneMapper = 1;
    public float ColorManagementExposure = 0f;
    public float ColorManagementGamma = 2.2f;
    public int ColorManagementLook = 0;
    private static readonly string[] ColorManagementToneMapperOptions =
        ["text.panel.properties.tone_map_reinhard", "text.panel.properties.tone_map_aces", "text.panel.properties.tone_map_uchimura",
         "text.panel.properties.tone_map_lottes", "text.panel.properties.tone_map_hable", "text.panel.properties.tone_map_gt7_curve",
         "text.panel.properties.tone_map_pbr_neutral", "text.panel.properties.tone_map_agx", "text.panel.properties.tone_map_filmic"];
    private static readonly string[] ColorManagementLookOptions =
        ["text.common.none", "text.panel.properties.color_management_look_punchy", "text.panel.properties.color_management_look_grayscale",
         "text.panel.properties.color_management_look_very_high_contrast", "text.panel.properties.color_management_look_high_contrast",
         "text.panel.properties.color_management_look_medium_high_contrast", "text.panel.properties.color_management_look_medium_contrast",
         "text.panel.properties.color_management_look_medium_low_contrast", "text.panel.properties.color_management_look_low_contrast",
         "text.panel.properties.color_management_look_very_low_contrast"];

    private string _projectName = "Untitled Project";
    private string _selectedBackgroundKeyProperty = "SkyTime";
    private static readonly string[] BackgroundKeyframeProperties = BuildBackgroundKeyframeProperties();
    private int _resolutionWidth = 1920;
    private int _resolutionHeight = 1080;
    internal readonly record struct ResolutionPreset(string Name, int Width, int Height);
    internal static readonly ResolutionPreset[] ResolutionPresets =
    [
        new("Avatar 512x512", 512, 512),
        new("VGA 640x480", 640, 480),
        new("720P", 1280, 720),
        new("1080P", 1920, 1080),
        new("1440P", 2560, 1440),
        new("4K", 3840, 2160),
        new("720P Cinematic", 1280, 544),
        new("1080P Cinematic", 1920, 816),
        new("1440P Cinematic", 2560, 1088),
        new("1600P Cinematic", 3200, 1360),
        new("UW4k Cinematic", 3840, 1600),
        new("UW5k Cinematic", 5120, 2160),
        new("Preview 960x400", 960, 400)
    ];
    private int _framerate = 30;
    private string _renderMode = "image";
    private string _renderImageFormat = "png";
    private string _renderVideoFormat = "mp4";
    private int _renderVideoBitrateKbps = 12000;
    private string _renderResolutionPreset = "1080P";
    private bool _renderShowHiddenObjects;
    private string _librarySearch = "";
    private string _selectedLibraryEntryId = "";

    public int GetResolutionWidth()  => _resolutionWidth;
    public int GetResolutionHeight() => _resolutionHeight;
    public int GetFramerate()        => _framerate;
    public string GetRenderMode() => _renderMode;

    private static bool PropertyDragFloat(string label, ref float value, float speed = 1f, float min = 0f,
        float max = 0f, string? format = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = ImGui.DragFloat(label, ref value, speed, min, max, format ?? "%.3f", flags);
        MineImatorSimplyRemade.core.window.Window.ObservePropertyValueDrag();
        return changed;
    }

    private static bool PropertyDragInt(string label, ref int value, float speed = 1f, int min = 0,
        int max = 0, string? format = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = ImGui.DragInt(label, ref value, speed, min, max, format ?? "%d", flags);
        MineImatorSimplyRemade.core.window.Window.ObservePropertyValueDrag();
        return changed;
    }

    private static bool PropertyDragFloat2(string label, ref Vector2 value, float speed = 1f, float min = 0f,
        float max = 0f, string? format = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = ImGui.DragFloat2(label, ref value, speed, min, max, format ?? "%.3f", flags);
        MineImatorSimplyRemade.core.window.Window.ObservePropertyValueDrag();
        return changed;
    }

    private static unsafe bool PropertyDragFloat2(string label, float* value, float speed = 1f, float min = 0f,
        float max = 0f, string? format = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = ImGui.DragFloat2(label, value, speed, min, max, format ?? "%.3f", flags);
        MineImatorSimplyRemade.core.window.Window.ObservePropertyValueDrag();
        return changed;
    }

    private static bool PropertyDragFloat3(string label, ref Vector3 value, float speed = 1f, float min = 0f,
        float max = 0f, string? format = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = ImGui.DragFloat3(label, ref value, speed, min, max, format ?? "%.3f", flags);
        MineImatorSimplyRemade.core.window.Window.ObservePropertyValueDrag();
        return changed;
    }

    private static unsafe bool PropertyDragFloat3(string label, float* value, float speed = 1f, float min = 0f,
        float max = 0f, string? format = null, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        bool changed = ImGui.DragFloat3(label, value, speed, min, max, format ?? "%.3f", flags);
        MineImatorSimplyRemade.core.window.Window.ObservePropertyValueDrag();
        return changed;
    }

    private static bool InputFloatEditor(string label, ref float value, float speed, float min, float max, string? format = null)
    {
        if (ImGui.GetIO().WantTextInput)
        {
            string buffer = value.ToString(format ?? "G", CultureInfo.InvariantCulture);
            string previousBuffer = buffer;
            ImGui.SetNextItemWidth(90f);
            bool changed = ImGui.InputText(Localization.DisplayLabel(label), ref buffer, 64, ImGuiInputTextFlags.CharsScientific);

            if (buffer != previousBuffer)
            {
                buffer = SanitizeNumericText(buffer, allowDecimal: true, allowExponent: true);
                if (float.TryParse(buffer, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedValue) &&
                    float.IsFinite(parsedValue))
                {
                    value = SanitizeFloatValue(parsedValue, min, max);
                    return true;
                }

                value = SanitizeFloatValue(value, min, max);
            }

            return changed;
        }

        value = SanitizeFloatValue(value, min, max);

        bool changedByDrag = PropertyDragFloat(
            Localization.DisplayLabel(label),
            ref value,
            speed,
            min,
            max,
            format ?? "%.3f",
            ImGuiSliderFlags.AlwaysClamp);

        if (changedByDrag)
            value = SanitizeFloatValue(value, min, max);

        return changedByDrag;
    }

    private static bool InputIntEditor(string label, ref int value, int step, int stepFast, int min, int max)
    {
        if (ImGui.GetIO().WantTextInput)
        {
            string buffer = value.ToString(CultureInfo.InvariantCulture);
            string previousBuffer = buffer;
            ImGui.SetNextItemWidth(90f);
            bool changed = ImGui.InputText(Localization.DisplayLabel(label), ref buffer, 64, ImGuiInputTextFlags.CharsDecimal);

            if (buffer != previousBuffer)
            {
                buffer = SanitizeNumericText(buffer, allowDecimal: false, allowExponent: false);
                if (int.TryParse(buffer, NumberStyles.Integer | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedValue))
                {
                    value = SanitizeIntValue(parsedValue, min, max);
                    return true;
                }

                value = SanitizeIntValue(value, min, max);
            }

            return changed;
        }

        value = SanitizeIntValue(value, min, max);

        bool changedByDrag = PropertyDragInt(
            Localization.DisplayLabel(label),
            ref value,
            step,
            min,
            max,
            "%d",
            ImGuiSliderFlags.AlwaysClamp);

        if (changedByDrag)
            value = SanitizeIntValue(value, min, max);

        return changedByDrag;
    }

    private static float SanitizeFloatValue(float value, float min, float max)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            value = min;

        return Math.Clamp(value, min, max);
    }

    private static int SanitizeIntValue(int value, int min, int max)
    {
        return Math.Clamp(value, min, max);
    }

    private static string SanitizeNumericText(string text, bool allowDecimal, bool allowExponent)
    {
        return NumericExpressionParser.SanitizeText(text, allowDecimal, allowExponent);
    }
    public string GetRenderImageFormat() => _renderImageFormat;
    public string GetRenderVideoFormat() => _renderVideoFormat;
    public int GetRenderVideoBitrateKbps() => _renderVideoBitrateKbps;
    public string GetRenderResolutionPreset() => _renderResolutionPreset;
    public bool GetRenderShowHiddenObjects() => _renderShowHiddenObjects;

    public void SetRenderDimensionsAndFramerate(int width, int height, int framerate)
    {
        _resolutionWidth = Math.Max(1, width);
        _resolutionHeight = Math.Max(1, height);
        _framerate = Math.Clamp(framerate, 1, 120);

        if (ProjectManager.Instance.HasProject)
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
    }

    public void SetRenderExportSettings(string mode, string imageFormat, string videoFormat, int videoBitrateKbps, string resolutionPreset, bool showHiddenObjects)
    {
        _renderMode = string.Equals(mode, "video", StringComparison.OrdinalIgnoreCase) ? "video" : "image";
        _renderImageFormat = string.IsNullOrWhiteSpace(imageFormat) ? "png" : imageFormat.Trim().ToLowerInvariant();
        _renderVideoFormat = string.IsNullOrWhiteSpace(videoFormat) ? "mp4" : videoFormat.Trim().ToLowerInvariant();
        _renderVideoBitrateKbps = Math.Clamp(videoBitrateKbps, 500, 200000);
        _renderResolutionPreset = string.IsNullOrWhiteSpace(resolutionPreset) ? "Custom" : resolutionPreset.Trim();
        _renderShowHiddenObjects = showHiddenObjects;

        if (ProjectManager.Instance.HasProject)
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
    }

    public int    TextureAnimationFps  = 20;
    public int MaxArrayInstances = SceneModifier.DefaultMaxInstances;
    public int MaxParticlesPerSpawner = ParticlePresetSimulation.SafetyLimit;
    public bool WatermarkEnabled;
    public string WatermarkImagePath = "";
    public int WatermarkHorizontalAlignment = 2;
    public int WatermarkVerticalAlignment = 2;
    public float WatermarkPadding = 20f;
    public float WatermarkScale = 1f;
    public float WatermarkOpacity = 1f;
    public string BackgroundImagePath  = NoImageSelected;
    public string BackgroundRenderMode = BackgroundModeStretch;
    public float  BackgroundScale      = 1f;
    public float  BackgroundRotationDegrees;
    public readonly float[] BackgroundOffset = [0f, 0f];
    public bool   StretchBackground    = true;
    public bool   FloorVisible         = true;
    public string FloorTextureAtlas    = "block";
    public string FloorTileKey         = "grass_block_top";

    // ── Object tab state ──────────────────────────────────────────────────────

    private SceneObject _currentObject;
    private readonly ObjectNameEditor _nameEditor = new();

    // Scale link toggle
    private bool _linkScale = true;
    private static readonly string[] CameraEffectAddOptions = { "Camera Shake", "Film Grain", "Depth of Field", "Bloom", "Color Correction", "Lens Dirt", "Vignette", "Chromatic Aberration", "Distort", "Outline", "Pixelate", "Heat Distort", "Cinematic Bars", "VHS", "Motion Blur" };
    private static readonly string[] CameraShakeModeOptions = { "Rotational", "Positional", "Both" };
    private static readonly string[] BloomBlendModeOptions =
        ["text.panel.properties.blend_normal", "text.panel.properties.blend_add", "text.panel.properties.blend_screen",
         "text.panel.properties.blend_multiply", "text.panel.properties.blend_overlay"];

    // ── Right-click keyframe context menu ──────────────────────────────────
    
    private bool              _openPropContextMenu;
    private string?           _ctxPropertyPath;
    private Vector2 _ctxMenuPos;

    // ── Texture tracking for dropdown ────────────────────────────────────────
    private Dictionary<uint, string> _loadedTexturePathCache = new();

    // ── Shape key search filter ──────────────────────────────────────────────
    private string _shapeKeySearch = "";
    private uint[] _cachedTextureIds = Array.Empty<uint>();

    // ── Public wiring ─────────────────────────────────────────────────────────

    /// <summary>Set from MainWindow after both panels are initialised.</summary>
    public Timeline? Timeline { get; set; }
    public Viewport? Viewport { get; set; }
    public SpawnMenu? SpawnMenu { get; set; }

    /// <summary>
    /// Subscribe to SelectionManager events.  Call once from App.Initialize()
    /// after SelectionManager.Initialize() has been called.
    /// </summary>
    public void Initialize()
    {
        if (SelectionManager.Instance != null)
            SelectionManager.Instance.SelectionChanged += OnSelectionChanged;

        LoadProjectSettingsFromManifest(ProjectManager.Instance.Manifest);
    }

    public void LoadProjectSettingsFromManifest(ProjectManifest manifest)
    {
        if (manifest == null)
            return;

        _projectName = string.IsNullOrWhiteSpace(manifest.ProjectName) ? "Untitled Project" : manifest.ProjectName;

        ProjectRenderSettings settings = manifest.Settings;
        MaxArrayInstances = settings.MaxArrayInstances;
        MaxParticlesPerSpawner = settings.MaxParticlesPerSpawner;
        if (settings.Wiggle == null) throw new InvalidDataException("Wiggle scene settings are missing.");
        settings.Wiggle.Validate();
        settings.RigidBodyWorld ??= new();
        settings.RigidBodyWorld.Validate();
        WatermarkEnabled = settings.WatermarkEnabled;
        WatermarkImagePath = settings.WatermarkImagePath ?? "";
        WatermarkHorizontalAlignment = Math.Clamp(settings.WatermarkHorizontalAlignment, 0, 2);
        WatermarkVerticalAlignment = Math.Clamp(settings.WatermarkVerticalAlignment, 0, 2);
        WatermarkPadding = SanitizeFloatValue(settings.WatermarkPadding, 0f, 100000f);
        WatermarkScale = SanitizeFloatValue(settings.WatermarkScale, 0.01f, 20f);
        WatermarkOpacity = SanitizeFloatValue(settings.WatermarkOpacity, 0f, 1f);
        AntiAliasingEnabled = settings.AntiAliasingEnabled;
        AntiAliasingSubpixel = float.IsFinite(settings.AntiAliasingSubpixel) ? Math.Clamp(settings.AntiAliasingSubpixel, 0f, 1f) : 0.75f;
        AntiAliasingEdgeThreshold = float.IsFinite(settings.AntiAliasingEdgeThreshold) ? Math.Clamp(settings.AntiAliasingEdgeThreshold, 0.03125f, 0.5f) : 0.125f;
        AntiAliasingMinimumThreshold = float.IsFinite(settings.AntiAliasingMinimumThreshold) ? Math.Clamp(settings.AntiAliasingMinimumThreshold, 0.001f, 0.25f) : 0.03125f;
        NuxTSamples = Math.Clamp(settings.NuxTSamples, 1, 4096);
        NuxTMaxBounces = Math.Clamp(settings.NuxTMaxBounces, 0, 16);
        NuxTResolutionScale = float.IsFinite(settings.NuxTResolutionScale) ? Math.Clamp(settings.NuxTResolutionScale, 0.1f, 1f) : 0.5f;
        NuxTExposure = float.IsFinite(settings.NuxTExposure) ? Math.Clamp(settings.NuxTExposure, 0.05f, 8f) : 1f;
        NuxTSeed = settings.NuxTSeed;
        NuxTDenoiserEnabled = settings.NuxTDenoiserEnabled;
        NuxTVolumeStepSize = float.IsFinite(settings.NuxTVolumeStepSize) ? Math.Clamp(settings.NuxTVolumeStepSize, 0.02f, 2f) : 0.25f;
        NuxTVolumeMaxSteps = Math.Clamp(settings.NuxTVolumeMaxSteps, 8, 512);
        NuxTVolumeLightSamples = Math.Clamp(settings.NuxTVolumeLightSamples, 0, 32);
        NuxTVolumeShadows = settings.NuxTVolumeShadows;
        AmbientOcclusionEnabled = settings.AmbientOcclusionEnabled;
        AmbientOcclusionRadius = Math.Clamp(settings.AmbientOcclusionRadius, 0f, 128f);
        AmbientOcclusionStrength = Math.Clamp(settings.AmbientOcclusionStrength, 0f, 2f);
        AmbientOcclusionSampleCount = Math.Clamp(settings.AmbientOcclusionSampleCount, 1, 128);
        ReadColor(settings.AmbientOcclusionColor, AmbientOcclusionColor);
        AmbientOcclusionRatio = Math.Clamp(settings.AmbientOcclusionRatio, 0f, 1f);
        AmbientOcclusionRatioBalance = Math.Clamp(settings.AmbientOcclusionRatioBalance, 0f, 1f);
        IndirectLightingEnabled = settings.IndirectLightingEnabled;
        GlobalIlluminationMode = NormalizeGlobalIlluminationMode(settings.GlobalIlluminationMode);
        IndirectLightingBounces = Math.Clamp(settings.IndirectLightingBounces, 1, MaxIndirectLightingBounces);
        IndirectLightingResolutionDivisor = NormalizeIndirectLightingResolution(settings.IndirectLightingResolutionDivisor);
        IndirectLightingPrecision = Math.Clamp(settings.IndirectLightingPrecision, 0f, 1f);
        IndirectLightingStrength = Math.Clamp(settings.IndirectLightingStrength, 0f, 4f);
        IndirectLightingRayStep = Math.Clamp(settings.IndirectLightingRayStep, 1f, 64f);
        IndirectLightingBlurRadius = Math.Clamp(settings.IndirectLightingBlurRadius, 0f, 8f);
        IndirectLightingDenoiser = settings.IndirectLightingDenoiser;
        IndirectLightingDenoiserStrength = Math.Clamp(settings.IndirectLightingDenoiserStrength, 0f, 200f);
        ReflectionPrecision = Math.Clamp(settings.ReflectionPrecision, 0f, 1f);
        ReflectionEdgeFade = Math.Clamp(settings.ReflectionEdgeFade, 0f, 1f);
        ReflectionThickness = Math.Clamp(settings.ReflectionThickness, 0.01f, 4f);
        ReflectionBounces = Math.Clamp(settings.ReflectionBounces, 1, MaxReflectionBounces);
        ReflectionResolutionDivisor = NormalizeRenderResolutionDivisor(settings.ReflectionResolutionDivisor);
        (WaterReflections, WaterRoughness, WaterWaveStrength, WaterWaveSpeed, WaterWaveScale, WaterWaveDetail,
            WaterMimicRtx, WaterRtxStyle) =
            new WaterSurfaceSettings(settings.WaterReflections, settings.WaterRoughness, settings.WaterWaveStrength,
                settings.WaterWaveSpeed, settings.WaterWaveScale, settings.WaterWaveDetail,
                settings.WaterMimicRtx, settings.WaterRtxStyle).Validated();
        ShadowsEnabled = settings.ShadowsEnabled;
        TransparentShadows = settings.TransparentShadows;
        SunShadowBufferSize = NormalizeShadowBufferSize(settings.SunShadowBufferSize, 2048);
        SpotShadowBufferSize = NormalizeShadowBufferSize(settings.SpotShadowBufferSize, 1024);
        PointShadowBufferSize = NormalizeShadowBufferSize(settings.PointShadowBufferSize, 1024);
        ShadowBlurStrength = Math.Clamp(settings.ShadowBlurStrength, 0f, 4f);
        GlowEnabled = settings.GlowEnabled;
        GlowStrength = Math.Clamp(settings.GlowStrength, 0f, 2f);
        GlowSize = Math.Clamp(settings.GlowSize, 0f, 20f);
        SubsurfaceEnabled = settings.SubsurfaceEnabled;
        SubsurfaceBlurSamples = Math.Clamp(settings.SubsurfaceBlurSamples, 0, 32);
        SubsurfaceStrength = Math.Clamp(settings.SubsurfaceStrength, 0f, 4f);
        SubsurfaceDesaturation = Math.Clamp(settings.SubsurfaceDesaturation, 0f, 1f);
        SubsurfaceColorThreshold = Math.Clamp(settings.SubsurfaceColorThreshold, 0f, 1f);
        SubsurfaceRadiusRgb[0] = Math.Clamp(settings.SubsurfaceRadiusR, 0f, 8f);
        SubsurfaceRadiusRgb[1] = Math.Clamp(settings.SubsurfaceRadiusG, 0f, 8f);
        SubsurfaceRadiusRgb[2] = Math.Clamp(settings.SubsurfaceRadiusB, 0f, 8f);
        SubsurfaceHighlightSize = Math.Clamp(settings.SubsurfaceHighlightSize, 0f, 8f);
        SubsurfaceHighlightStrength = Math.Clamp(settings.SubsurfaceHighlightStrength, 0f, 8f);
        SubsurfaceHighlightSharpness = Math.Clamp(settings.SubsurfaceHighlightSharpness, 0.01f, 16f);
        SubsurfaceHighlightDesaturation = Math.Clamp(settings.SubsurfaceHighlightDesaturation, 0f, 1f);
        SubsurfaceHighlightColorThreshold = Math.Clamp(settings.SubsurfaceHighlightColorThreshold, 0f, 1f);
        SubsurfaceAbsorption = Math.Clamp(settings.SubsurfaceAbsorption, -0.95f, 0.95f);
        ColorManagementEnabled = settings.ColorManagementEnabled;
        ColorManagementToneMapper = Math.Clamp(settings.ColorManagementToneMapper, 0, ColorManagementToneMapperOptions.Length - 1);
        ColorManagementExposure = float.IsFinite(settings.ColorManagementExposure) ? Math.Clamp(settings.ColorManagementExposure, -10f, 10f) : 0f;
        ColorManagementGamma = float.IsFinite(settings.ColorManagementGamma) ? Math.Clamp(settings.ColorManagementGamma, 0.1f, 5f) : 2.2f;
        ColorManagementLook = Math.Clamp(settings.ColorManagementLook, 0, ColorManagementLookOptions.Length - 1);
        _resolutionWidth = Math.Max(1, settings.ResolutionWidth);
        _resolutionHeight = Math.Max(1, settings.ResolutionHeight);
        _framerate = Math.Clamp(settings.Framerate, 1, 120);
        _renderMode = string.Equals(settings.RenderMode, "video", StringComparison.OrdinalIgnoreCase) ? "video" : "image";
        _renderImageFormat = string.IsNullOrWhiteSpace(settings.RenderImageFormat) ? "png" : settings.RenderImageFormat.Trim().ToLowerInvariant();
        _renderVideoFormat = string.IsNullOrWhiteSpace(settings.RenderVideoFormat) ? "mp4" : settings.RenderVideoFormat.Trim().ToLowerInvariant();
        _renderVideoBitrateKbps = Math.Clamp(settings.RenderVideoBitrateKbps, 500, 200000);
        _renderResolutionPreset = string.IsNullOrWhiteSpace(settings.RenderResolutionPreset) ? "Custom" : settings.RenderResolutionPreset.Trim();
        _renderShowHiddenObjects = settings.RenderShowHiddenObjects;
        TextureAnimationFps = Math.Clamp(settings.TextureAnimationFps, 1, 240);
        TransparentBackground = settings.TransparentBackground;
        UseSky = settings.UseSky;
        SkyMode = settings.SkyMode is "sphere" or "box" ? settings.SkyMode : "minecraft";
        SkyTexture = settings.SkyTexture;
        ReadColor(settings.SkyRotation, SkyRotation);
        SkyboxMapped = settings.SkyboxMapped;
        UseAdvancedSky = settings.UseAdvancedSky;
        FogEnabled = settings.FogEnabled; SkyFog = settings.SkyFog;
        WindEnabled = settings.WindEnabled;
        WindSpeed = Math.Clamp(settings.WindSpeed, 0f, 10f);
        WindStrength = Math.Clamp(settings.WindStrength, 0f, 10f);
        WindDirection = Math.Clamp(settings.WindDirection, -360f, 360f);
        WindDirectionalSpeed = Math.Clamp(settings.WindDirectionalSpeed, 0f, 10f);
        WindDirectionalStrength = Math.Clamp(settings.WindDirectionalStrength, 0f, 10f);
        OpaqueLeaves = settings.OpaqueLeaves;
        Biome = settings.Biome;
        CustomBiomeColors = settings.CustomBiomeColors.Clone();
        CustomFogColor = settings.CustomFogColor; ReadColor(settings.FogColor, FogColor);
        CustomObjectFogColor = settings.CustomObjectFogColor; ReadColor(settings.ObjectFogColor, ObjectFogColor);
        FogDistance = Math.Max(0f, settings.FogDistance); FogFadeSize = Math.Max(1f, settings.FogFadeSize); FogHeight = settings.FogHeight;
        HeightFog = settings.HeightFog; CustomHeightFogColor = settings.CustomHeightFogColor;
        ReadColor(settings.HeightFogColor, HeightFogColor);
        HeightFogSize = Math.Max(1f, settings.HeightFogSize); HeightFogOffset = settings.HeightFogOffset;
        ReadColor(settings.SkyHorizonDay, SkyHorizonDay); ReadColor(settings.SkyZenithDay, SkyZenithDay);
        ReadColor(settings.SkyHorizonSunset, SkyHorizonSunset); ReadColor(settings.SkyZenithSunset, SkyZenithSunset);
        ReadColor(settings.SkyHorizonNight, SkyHorizonNight); ReadColor(settings.SkyZenithNight, SkyZenithNight);
        SunTexture = string.IsNullOrWhiteSpace(settings.SunTexture) ? "minecraft:environment/sun.png" : settings.SunTexture;
        MoonTexture = string.IsNullOrWhiteSpace(settings.MoonTexture) ? "minecraft:environment/moon_phases.png" : settings.MoonTexture;
        CloudTexture = string.IsNullOrWhiteSpace(settings.CloudTexture) ? "minecraft:environment/clouds.png" : settings.CloudTexture;
        ReadColor(settings.CloudColor, CloudColor);
        ReadColor(settings.NightCloudColor, NightCloudColor);
        Twilight = settings.Twilight;
        ShowStars = settings.ShowStars;
        StarDensity = Math.Clamp(settings.StarDensity, 0f, 5f);
        StarBrightness = Math.Clamp(settings.StarBrightness, 0f, 5f);
        StarTwinkleSpeed = Math.Clamp(settings.StarTwinkleSpeed, 0f, 5f);
        ReadColor(settings.StarColor, StarColor);
        CloudRenderMode = settings.CloudRenderMode is "story" or "flat" ? settings.CloudRenderMode : "3d";
        CloudsVisible = settings.CloudsVisible;
        CloudSpeed = settings.CloudSpeed;
        CloudOffset[0] = settings.CloudOffsetX; CloudOffset[1] = settings.CloudOffsetY;
        CloudHeight = Math.Max(0f, settings.CloudHeight);
        CloudBlockSize = Math.Max(1f, settings.CloudBlockSize);
        CloudThickness = Math.Max(1f, settings.CloudThickness);
        MoonPhase = Math.Clamp(settings.MoonPhase, 0, 7);
        SkyTime = Math.Clamp(settings.SkyTime, 0f, 24f);
        SunSize = Math.Clamp(settings.SunSize, 0.1f, 90f); MoonSize = Math.Clamp(settings.MoonSize, 0.1f, 90f);
        ReadColor(settings.SunAngle, SunAngle); ReadColor(settings.MoonAngle, MoonAngle);
        ReadColor(settings.SunFillLightColor, SunFillLightColor);
        SunFillLightStrength = Math.Clamp(settings.SunFillLightStrength, 0f, 5f);
        SunFillLightCastsShadows = settings.SunFillLightCastsShadows;
        ReadColor(settings.MoonFillLightColor, MoonFillLightColor);
        MoonFillLightStrength = Math.Clamp(settings.MoonFillLightStrength, 0f, 5f);
        MoonFillLightCastsShadows = settings.MoonFillLightCastsShadows;
        BackgroundRenderMode = NormalizeBackgroundRenderMode(settings.BackgroundRenderMode);
        StretchBackground = settings.StretchBackground;
        if (string.IsNullOrWhiteSpace(settings.BackgroundRenderMode))
            BackgroundRenderMode = StretchBackground ? BackgroundModeStretch : BackgroundModeOriginal;

        BackgroundScale = Math.Clamp(settings.BackgroundScale, 0.01f, 20f);
        BackgroundRotationDegrees = Math.Clamp(settings.BackgroundRotationDegrees, -360f, 360f);
        BackgroundOffset[0] = settings.BackgroundOffsetX;
        BackgroundOffset[1] = settings.BackgroundOffsetY;
        BackgroundImagePath = string.IsNullOrWhiteSpace(settings.BackgroundImagePath)
            ? NoImageSelected
            : settings.BackgroundImagePath;
        FloorVisible = settings.FloorVisible;
        FloorTextureAtlas = NormalizeFloorAtlas(settings.FloorTextureAtlas);
        FloorTileKey = string.IsNullOrWhiteSpace(settings.FloorTileKey)
            ? "grass_block_top"
            : settings.FloorTileKey;

        ProjectVec4 bg = settings.BackgroundColor;
        BackgroundColor[0] = bg.X;
        BackgroundColor[1] = bg.Y;
        BackgroundColor[2] = bg.Z;
        BackgroundColor[3] = bg.W;

        ProjectVec3 ambient = settings.AmbientLightColor;
        AmbientLightColor[0] = ambient.X;
        AmbientLightColor[1] = ambient.Y;
        AmbientLightColor[2] = ambient.Z;
        AmbientLightStrength = settings.AmbientLightStrength;
        ProjectVec3 nightAmbient = settings.NightAmbientLightColor;
        NightAmbientLightColor[0] = nightAmbient.X;
        NightAmbientLightColor[1] = nightAmbient.Y;
        NightAmbientLightColor[2] = nightAmbient.Z;
        NightAmbientLightStrength = settings.NightAmbientLightStrength;
        
        ProjectVec3 fillLight = settings.FillLightColor;
        FillLightColor[0] = fillLight.X;
        FillLightColor[1] = fillLight.Y;
        FillLightColor[2] = fillLight.Z;
        FillLightStrength = settings.FillLightStrength;
        FillLightCastsShadows = settings.FillLightCastsShadows;

        ApplyFloorSettingsToViewport();
        ApplyBackgroundSettingsToViewport();
        ApplyAmbientSettingsToRenderer();
        Timeline?.SetFrameRate(_framerate);
    }

    public void WriteProjectSettingsToManifest(ProjectManifest manifest)
    {
        if (manifest == null)
            return;

        string normalizedName = string.IsNullOrWhiteSpace(_projectName) ? "Untitled Project" : _projectName.Trim();
        _projectName = normalizedName;
        manifest.ProjectName = normalizedName;

        manifest.Settings.MaxArrayInstances = Math.Clamp(MaxArrayInstances, 1, SceneModifier.MaxInstances);
        manifest.Settings.MaxParticlesPerSpawner = Math.Clamp(MaxParticlesPerSpawner, 1, ParticlePresetSimulation.SafetyLimit);
        manifest.Settings.WatermarkEnabled = WatermarkEnabled;
        manifest.Settings.WatermarkImagePath = ProjectManager.Instance.ToAssetReference(WatermarkImagePath);
        manifest.Settings.WatermarkHorizontalAlignment = Math.Clamp(WatermarkHorizontalAlignment, 0, 2);
        manifest.Settings.WatermarkVerticalAlignment = Math.Clamp(WatermarkVerticalAlignment, 0, 2);
        manifest.Settings.WatermarkPadding = SanitizeFloatValue(WatermarkPadding, 0f, 100000f);
        manifest.Settings.WatermarkScale = SanitizeFloatValue(WatermarkScale, 0.01f, 20f);
        manifest.Settings.WatermarkOpacity = SanitizeFloatValue(WatermarkOpacity, 0f, 1f);
        manifest.Settings.AntiAliasingEnabled = AntiAliasingEnabled;
        manifest.Settings.AntiAliasingSubpixel = Math.Clamp(AntiAliasingSubpixel, 0f, 1f);
        manifest.Settings.AntiAliasingEdgeThreshold = Math.Clamp(AntiAliasingEdgeThreshold, 0.03125f, 0.5f);
        manifest.Settings.AntiAliasingMinimumThreshold = Math.Clamp(AntiAliasingMinimumThreshold, 0.001f, 0.25f);
        manifest.Settings.NuxTSamples = Math.Clamp(NuxTSamples, 1, 4096);
        manifest.Settings.NuxTMaxBounces = Math.Clamp(NuxTMaxBounces, 0, 16);
        manifest.Settings.NuxTResolutionScale = float.IsFinite(NuxTResolutionScale) ? Math.Clamp(NuxTResolutionScale, 0.1f, 1f) : 0.5f;
        manifest.Settings.NuxTExposure = float.IsFinite(NuxTExposure) ? Math.Clamp(NuxTExposure, 0.05f, 8f) : 1f;
        manifest.Settings.NuxTSeed = NuxTSeed;
        manifest.Settings.NuxTDenoiserEnabled = NuxTDenoiserEnabled;
        manifest.Settings.NuxTVolumeStepSize = float.IsFinite(NuxTVolumeStepSize) ? Math.Clamp(NuxTVolumeStepSize, 0.02f, 2f) : 0.25f;
        manifest.Settings.NuxTVolumeMaxSteps = Math.Clamp(NuxTVolumeMaxSteps, 8, 512);
        manifest.Settings.NuxTVolumeLightSamples = Math.Clamp(NuxTVolumeLightSamples, 0, 32);
        manifest.Settings.NuxTVolumeShadows = NuxTVolumeShadows;
        manifest.Settings.AmbientOcclusionEnabled = AmbientOcclusionEnabled;
        manifest.Settings.AmbientOcclusionRadius = Math.Clamp(AmbientOcclusionRadius, 0f, 128f);
        manifest.Settings.AmbientOcclusionStrength = Math.Clamp(AmbientOcclusionStrength, 0f, 2f);
        manifest.Settings.AmbientOcclusionSampleCount = Math.Clamp(AmbientOcclusionSampleCount, 1, 128);
        manifest.Settings.AmbientOcclusionColor = ToVec3(AmbientOcclusionColor);
        manifest.Settings.AmbientOcclusionRatio = Math.Clamp(AmbientOcclusionRatio, 0f, 1f);
        manifest.Settings.AmbientOcclusionRatioBalance = Math.Clamp(AmbientOcclusionRatioBalance, 0f, 1f);
        manifest.Settings.IndirectLightingEnabled = IndirectLightingEnabled;
        manifest.Settings.GlobalIlluminationMode = NormalizeGlobalIlluminationMode(GlobalIlluminationMode);
        manifest.Settings.IndirectLightingBounces = Math.Clamp(IndirectLightingBounces, 1, MaxIndirectLightingBounces);
        manifest.Settings.IndirectLightingResolutionDivisor = NormalizeIndirectLightingResolution(IndirectLightingResolutionDivisor);
        manifest.Settings.IndirectLightingPrecision = Math.Clamp(IndirectLightingPrecision, 0f, 1f);
        manifest.Settings.IndirectLightingStrength = Math.Clamp(IndirectLightingStrength, 0f, 4f);
        manifest.Settings.IndirectLightingRayStep = Math.Clamp(IndirectLightingRayStep, 1f, 64f);
        manifest.Settings.IndirectLightingBlurRadius = Math.Clamp(IndirectLightingBlurRadius, 0f, 8f);
        manifest.Settings.IndirectLightingDenoiser = IndirectLightingDenoiser;
        manifest.Settings.IndirectLightingDenoiserStrength = Math.Clamp(IndirectLightingDenoiserStrength, 0f, 200f);
        manifest.Settings.ReflectionPrecision = Math.Clamp(ReflectionPrecision, 0f, 1f);
        manifest.Settings.ReflectionEdgeFade = Math.Clamp(ReflectionEdgeFade, 0f, 1f);
        manifest.Settings.ReflectionThickness = Math.Clamp(ReflectionThickness, 0.01f, 4f);
        manifest.Settings.ReflectionBounces = Math.Clamp(ReflectionBounces, 1, MaxReflectionBounces);
        manifest.Settings.ReflectionResolutionDivisor = NormalizeRenderResolutionDivisor(ReflectionResolutionDivisor);
        (manifest.Settings.WaterReflections, manifest.Settings.WaterRoughness, manifest.Settings.WaterWaveStrength,
            manifest.Settings.WaterWaveSpeed, manifest.Settings.WaterWaveScale, manifest.Settings.WaterWaveDetail,
            manifest.Settings.WaterMimicRtx, manifest.Settings.WaterRtxStyle) =
            GetWaterSurface();
        manifest.Settings.ShadowsEnabled = ShadowsEnabled;
        manifest.Settings.TransparentShadows = TransparentShadows;
        manifest.Settings.SunShadowBufferSize = NormalizeShadowBufferSize(SunShadowBufferSize, 2048);
        manifest.Settings.SpotShadowBufferSize = NormalizeShadowBufferSize(SpotShadowBufferSize, 1024);
        manifest.Settings.PointShadowBufferSize = NormalizeShadowBufferSize(PointShadowBufferSize, 1024);
        manifest.Settings.ShadowBlurStrength = Math.Clamp(ShadowBlurStrength, 0f, 4f);
        manifest.Settings.GlowEnabled = GlowEnabled;
        manifest.Settings.GlowStrength = Math.Clamp(GlowStrength, 0f, 2f);
        manifest.Settings.GlowSize = Math.Clamp(GlowSize, 0f, 20f);
        manifest.Settings.SubsurfaceEnabled = SubsurfaceEnabled;
        manifest.Settings.SubsurfaceBlurSamples = Math.Clamp(SubsurfaceBlurSamples, 0, 32);
        manifest.Settings.SubsurfaceStrength = Math.Clamp(SubsurfaceStrength, 0f, 4f);
        manifest.Settings.SubsurfaceDesaturation = Math.Clamp(SubsurfaceDesaturation, 0f, 1f);
        manifest.Settings.SubsurfaceColorThreshold = Math.Clamp(SubsurfaceColorThreshold, 0f, 1f);
        manifest.Settings.SubsurfaceRadiusR = Math.Clamp(SubsurfaceRadiusRgb[0], 0f, 8f);
        manifest.Settings.SubsurfaceRadiusG = Math.Clamp(SubsurfaceRadiusRgb[1], 0f, 8f);
        manifest.Settings.SubsurfaceRadiusB = Math.Clamp(SubsurfaceRadiusRgb[2], 0f, 8f);
        manifest.Settings.SubsurfaceHighlightSize = Math.Clamp(SubsurfaceHighlightSize, 0f, 8f);
        manifest.Settings.SubsurfaceHighlightStrength = Math.Clamp(SubsurfaceHighlightStrength, 0f, 8f);
        manifest.Settings.SubsurfaceHighlightSharpness = Math.Clamp(SubsurfaceHighlightSharpness, 0.01f, 16f);
        manifest.Settings.SubsurfaceHighlightDesaturation = Math.Clamp(SubsurfaceHighlightDesaturation, 0f, 1f);
        manifest.Settings.SubsurfaceHighlightColorThreshold = Math.Clamp(SubsurfaceHighlightColorThreshold, 0f, 1f);
        manifest.Settings.SubsurfaceAbsorption = Math.Clamp(SubsurfaceAbsorption, -0.95f, 0.95f);
        manifest.Settings.ColorManagementEnabled = ColorManagementEnabled;
        manifest.Settings.ColorManagementToneMapper = Math.Clamp(ColorManagementToneMapper, 0, ColorManagementToneMapperOptions.Length - 1);
        manifest.Settings.ColorManagementExposure = float.IsFinite(ColorManagementExposure) ? Math.Clamp(ColorManagementExposure, -10f, 10f) : 0f;
        manifest.Settings.ColorManagementGamma = float.IsFinite(ColorManagementGamma) ? Math.Clamp(ColorManagementGamma, 0.1f, 5f) : 2.2f;
        manifest.Settings.ColorManagementLook = Math.Clamp(ColorManagementLook, 0, ColorManagementLookOptions.Length - 1);

        manifest.Settings.ResolutionWidth = Math.Max(1, _resolutionWidth);
        manifest.Settings.ResolutionHeight = Math.Max(1, _resolutionHeight);
        manifest.Settings.Framerate = Math.Clamp(_framerate, 1, 120);
        manifest.Settings.RenderMode = string.Equals(_renderMode, "video", StringComparison.OrdinalIgnoreCase) ? "video" : "image";
        manifest.Settings.RenderImageFormat = string.IsNullOrWhiteSpace(_renderImageFormat) ? "png" : _renderImageFormat.Trim().ToLowerInvariant();
        manifest.Settings.RenderVideoFormat = string.IsNullOrWhiteSpace(_renderVideoFormat) ? "mp4" : _renderVideoFormat.Trim().ToLowerInvariant();
        manifest.Settings.RenderVideoBitrateKbps = Math.Clamp(_renderVideoBitrateKbps, 500, 200000);
        manifest.Settings.RenderResolutionPreset = string.IsNullOrWhiteSpace(_renderResolutionPreset) ? "Custom" : _renderResolutionPreset.Trim();
        manifest.Settings.RenderShowHiddenObjects = _renderShowHiddenObjects;
        manifest.Settings.TextureAnimationFps = Math.Clamp(TextureAnimationFps, 1, 240);
        manifest.Settings.TransparentBackground = TransparentBackground;
        manifest.Settings.UseSky = UseSky;
        manifest.Settings.SkyMode = SkyMode;
        manifest.Settings.SkyTexture = SkyTexture;
        manifest.Settings.SkyRotation = ToVec3(SkyRotation);
        manifest.Settings.SkyboxMapped = SkyboxMapped;
        manifest.Settings.UseAdvancedSky = UseAdvancedSky;
        manifest.Settings.FogEnabled = FogEnabled; manifest.Settings.SkyFog = SkyFog;
        manifest.Settings.WindEnabled = WindEnabled;
        manifest.Settings.WindSpeed = WindSpeed;
        manifest.Settings.WindStrength = WindStrength;
        manifest.Settings.WindDirection = WindDirection;
        manifest.Settings.WindDirectionalSpeed = WindDirectionalSpeed;
        manifest.Settings.WindDirectionalStrength = WindDirectionalStrength;
        manifest.Settings.OpaqueLeaves = OpaqueLeaves;
        manifest.Settings.Biome = Biome;
        manifest.Settings.CustomBiomeColors = CustomBiomeColors.Clone();
        manifest.Settings.CustomFogColor = CustomFogColor; manifest.Settings.FogColor = ToVec3(FogColor);
        manifest.Settings.CustomObjectFogColor = CustomObjectFogColor; manifest.Settings.ObjectFogColor = ToVec3(ObjectFogColor);
        manifest.Settings.FogDistance = Math.Max(0f, FogDistance); manifest.Settings.FogFadeSize = Math.Max(1f, FogFadeSize); manifest.Settings.FogHeight = FogHeight;
        manifest.Settings.HeightFog = HeightFog; manifest.Settings.CustomHeightFogColor = CustomHeightFogColor;
        manifest.Settings.HeightFogColor = ToVec3(HeightFogColor);
        manifest.Settings.HeightFogSize = Math.Max(1f, HeightFogSize); manifest.Settings.HeightFogOffset = HeightFogOffset;
        manifest.Settings.SkyHorizonDay = ToVec3(SkyHorizonDay); manifest.Settings.SkyZenithDay = ToVec3(SkyZenithDay);
        manifest.Settings.SkyHorizonSunset = ToVec3(SkyHorizonSunset); manifest.Settings.SkyZenithSunset = ToVec3(SkyZenithSunset);
        manifest.Settings.SkyHorizonNight = ToVec3(SkyHorizonNight); manifest.Settings.SkyZenithNight = ToVec3(SkyZenithNight);
        manifest.Settings.SunTexture = SunTexture; manifest.Settings.MoonTexture = MoonTexture;
        manifest.Settings.CloudTexture = CloudTexture;
        manifest.Settings.CloudColor = ToVec3(CloudColor);
        manifest.Settings.NightCloudColor = ToVec3(NightCloudColor);
        manifest.Settings.Twilight = Twilight;
        manifest.Settings.ShowStars = ShowStars;
        manifest.Settings.StarDensity = StarDensity;
        manifest.Settings.StarBrightness = StarBrightness;
        manifest.Settings.StarTwinkleSpeed = StarTwinkleSpeed;
        manifest.Settings.StarColor = ToVec3(StarColor);
        manifest.Settings.CloudRenderMode = CloudRenderMode;
        manifest.Settings.CloudsVisible = CloudsVisible;
        manifest.Settings.CloudSpeed = CloudSpeed;
        manifest.Settings.CloudOffsetX = CloudOffset[0]; manifest.Settings.CloudOffsetY = CloudOffset[1];
        manifest.Settings.CloudHeight = Math.Max(0f, CloudHeight);
        manifest.Settings.CloudBlockSize = Math.Max(1f, CloudBlockSize);
        manifest.Settings.CloudThickness = Math.Max(1f, CloudThickness);
        manifest.Settings.MoonPhase = Math.Clamp(MoonPhase, 0, 7);
        manifest.Settings.SkyTime = Math.Clamp(SkyTime, 0f, 24f);
        manifest.Settings.SunSize = Math.Clamp(SunSize, 0.1f, 90f); manifest.Settings.MoonSize = Math.Clamp(MoonSize, 0.1f, 90f);
        manifest.Settings.SunAngle = ToVec3(SunAngle); manifest.Settings.MoonAngle = ToVec3(MoonAngle);
        manifest.Settings.SunFillLightColor = ToVec3(SunFillLightColor);
        manifest.Settings.SunFillLightStrength = Math.Clamp(SunFillLightStrength, 0f, 5f);
        manifest.Settings.SunFillLightCastsShadows = SunFillLightCastsShadows;
        manifest.Settings.MoonFillLightColor = ToVec3(MoonFillLightColor);
        manifest.Settings.MoonFillLightStrength = Math.Clamp(MoonFillLightStrength, 0f, 5f);
        manifest.Settings.MoonFillLightCastsShadows = MoonFillLightCastsShadows;
        BackgroundRenderMode = NormalizeBackgroundRenderMode(BackgroundRenderMode);
        BackgroundScale = Math.Clamp(BackgroundScale, 0.01f, 20f);
        BackgroundRotationDegrees = Math.Clamp(BackgroundRotationDegrees, -360f, 360f);

        manifest.Settings.BackgroundRenderMode = BackgroundRenderMode;
        manifest.Settings.StretchBackground = string.Equals(BackgroundRenderMode, BackgroundModeStretch, StringComparison.OrdinalIgnoreCase);
        manifest.Settings.BackgroundScale = BackgroundScale;
        manifest.Settings.BackgroundRotationDegrees = BackgroundRotationDegrees;
        manifest.Settings.BackgroundOffsetX = BackgroundOffset[0];
        manifest.Settings.BackgroundOffsetY = BackgroundOffset[1];
        manifest.Settings.BackgroundImagePath = string.IsNullOrWhiteSpace(BackgroundImagePath)
            ? NoImageSelected
            : ProjectManager.Instance.ToProjectRelativePath(BackgroundImagePath);
        manifest.Settings.FloorVisible = FloorVisible;
        manifest.Settings.FloorTextureAtlas = NormalizeFloorAtlas(FloorTextureAtlas);
        manifest.Settings.FloorTileKey = string.IsNullOrWhiteSpace(FloorTileKey)
            ? "grass_block_top"
            : FloorTileKey;

        manifest.Settings.BackgroundColor = new ProjectVec4
        {
            X = BackgroundColor[0],
            Y = BackgroundColor[1],
            Z = BackgroundColor[2],
            W = BackgroundColor[3]
        };
        manifest.Settings.AmbientLightColor = new ProjectVec3
        {
            X = AmbientLightColor[0],
            Y = AmbientLightColor[1],
            Z = AmbientLightColor[2]
        };
        manifest.Settings.AmbientLightStrength = AmbientLightStrength;
        manifest.Settings.NightAmbientLightColor = new ProjectVec3
        {
            X = NightAmbientLightColor[0],
            Y = NightAmbientLightColor[1],
            Z = NightAmbientLightColor[2]
        };
        manifest.Settings.NightAmbientLightStrength = NightAmbientLightStrength;
        manifest.Settings.FillLightColor = new ProjectVec3
        {
            X = FillLightColor[0],
            Y = FillLightColor[1],
            Z = FillLightColor[2]
        };
        manifest.Settings.FillLightStrength = FillLightStrength;
        manifest.Settings.FillLightCastsShadows = FillLightCastsShadows;
    }

    private static void ReadColor(ProjectVec3 value, float[] target)
    {
        target[0] = value.X; target[1] = value.Y; target[2] = value.Z;
    }

    private static ProjectVec3 ToVec3(float[] value) => new() { X = value[0], Y = value[1], Z = value[2] };

    private static int NormalizeShadowBufferSize(int value, int fallback)
    {
        int[] sizes = [256, 512, 1024, 2048, 4096, 8192];
        return sizes.Contains(value) ? value : fallback;
    }

    internal static int NormalizeIndirectLightingResolution(int divisor) => NormalizeRenderResolutionDivisor(divisor);

    internal static int NormalizeRenderResolutionDivisor(int divisor) => divisor is 2 or 4 ? divisor : 1;

    private static string NormalizeGlobalIlluminationMode(string mode)
    {
        return string.Equals(mode, "world", StringComparison.OrdinalIgnoreCase)
            ? "world"
            : "screenspace";
    }

    private void ApplyAmbientSettingsToRenderer()
    {
        AmbientLightColor[0] = Math.Clamp(AmbientLightColor[0], 0f, 1f);
        AmbientLightColor[1] = Math.Clamp(AmbientLightColor[1], 0f, 1f);
        AmbientLightColor[2] = Math.Clamp(AmbientLightColor[2], 0f, 1f);
        AmbientLightStrength = Math.Clamp(AmbientLightStrength, 0f, 5f);

        Mesh.GlobalAmbientColor = new vec3(
            AmbientLightColor[0],
            AmbientLightColor[1],
            AmbientLightColor[2]);
        Mesh.GlobalAmbientStrength = AmbientLightStrength;
        
        FillLightColor[0] = Math.Clamp(FillLightColor[0], 0f, 1f);
        FillLightColor[1] = Math.Clamp(FillLightColor[1], 0f, 1f);
        FillLightColor[2] = Math.Clamp(FillLightColor[2], 0f, 1f);
        FillLightStrength = Math.Clamp(FillLightStrength, 0f, 5f);

        Mesh.GlobalFillLightColor = new vec3(
            FillLightColor[0],
            FillLightColor[1],
            FillLightColor[2]);
        Mesh.GlobalFillLightStrength = FillLightStrength;
        Mesh.DirectionalShadowEnabled = FillLightCastsShadows;
    }

    private static string NormalizeFloorAtlas(string atlas)
    {
        return string.Equals(atlas, "item", StringComparison.OrdinalIgnoreCase) ? "item" : "block";
    }

    private static string NormalizeBackgroundRenderMode(string mode)
    {
        if (string.Equals(mode, BackgroundModeFit, StringComparison.OrdinalIgnoreCase))
            return BackgroundModeFit;
        if (string.Equals(mode, BackgroundModeOriginal, StringComparison.OrdinalIgnoreCase))
            return BackgroundModeOriginal;
        return BackgroundModeStretch;
    }

    private static string? ExtractItemTileKeyFromObjectType(string objectType)
    {
        if (string.IsNullOrWhiteSpace(objectType))
            return null;

        int open = objectType.IndexOf('[');
        int close = objectType.LastIndexOf(']');
        if (open < 0 || close <= open)
            return null;

        return objectType[(open + 1)..close];
    }

    private static IEnumerable<string> GetItemAtlasKeys(ItemAtlasSource atlasSource)
    {
        if (atlasSource == ItemAtlasSource.ItemAtlas)
            ItemsAtlas.EnsureProjectCustomTexturesLoaded();

        if (atlasSource == ItemAtlasSource.LocalAtlas)
            return Enumerable.Empty<string>();

        var atlas = atlasSource == ItemAtlasSource.BlockAtlas ? TerrainAtlas.Textures : ItemsAtlas.Textures;
        return atlas.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
    }

    private ItemAtlasSource GetObjectItemAtlasSource(SceneObject obj)
    {
        if (!string.Equals(obj.SpawnCategory, "Items", StringComparison.Ordinal))
            return ItemAtlasSource.ItemAtlas;

        if (string.Equals(obj.TextureType, "block", StringComparison.OrdinalIgnoreCase))
            return ItemAtlasSource.BlockAtlas;

        if (string.Equals(obj.TextureType, "local", StringComparison.OrdinalIgnoreCase) &&
            obj.TemporaryItemSheetColumns > 0 && obj.TemporaryItemSheetRows > 0)
            return ItemAtlasSource.LocalAtlas;

        return ItemAtlasSource.ItemAtlas;
    }

    private IEnumerable<(string Key, int Column, int Row)> GetLocalItemSheetKeys(SceneObject obj)
    {
        if (SpawnMenu == null || obj == null || obj.TemporaryItemSheetColumns <= 0 || obj.TemporaryItemSheetRows <= 0)
            yield break;

        for (int row = 0; row < obj.TemporaryItemSheetRows; row++)
        {
            for (int column = 0; column < obj.TemporaryItemSheetColumns; column++)
            {
                string? key = SpawnMenu.EnsureTemporaryItemSheetTile(obj, column, row);
                if (!string.IsNullOrWhiteSpace(key))
                    yield return (key, column, row);
            }
        }
    }

    private IEnumerable<string> GetFloorAtlasKeys()
    {
        if (NormalizeFloorAtlas(FloorTextureAtlas) == "item")
            ItemsAtlas.EnsureProjectCustomTexturesLoaded();

        var atlas = NormalizeFloorAtlas(FloorTextureAtlas) == "item" ? ItemsAtlas.Textures : TerrainAtlas.Textures;
        return atlas.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase);
    }

    private void ApplyFloorSettingsToViewport()
    {
        if (Viewport == null)
            return;

        FloorTextureAtlas = NormalizeFloorAtlas(FloorTextureAtlas);
        Viewport.SetGroundPlaneVisible(FloorVisible);

        if (!Viewport.SetGroundPlaneTexture(FloorTextureAtlas, FloorTileKey))
        {
            string? fallback = GetFloorAtlasKeys().FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(fallback))
            {
                FloorTileKey = fallback;
                Viewport.SetGroundPlaneTexture(FloorTextureAtlas, FloorTileKey);
            }
        }
    }

    private void ApplyBackgroundSettingsToViewport()
    {
        TerrainAtlas.SetOpaqueLeaves(OpaqueLeaves);
        BiomeEnvironment.Apply(Biome, CustomBiomeColors);
        Viewport?.SetBackgroundImage(
            BackgroundImagePath,
            BackgroundRenderMode,
            BackgroundScale,
            BackgroundRotationDegrees,
            new Vector2(BackgroundOffset[0], BackgroundOffset[1]));
    }

    private IReadOnlyList<ProjectAssetEntry> GetBackgroundImageAssets()
    {
        return ProjectManager.Instance
            .GetProjectAssets()
            .Where(asset => asset.AssetType == ProjectAssetType.Image &&
                !TextureSheetPicker.IsGeneratedTile(ProjectManager.Instance.GetAssetFullPath(asset)))
            .ToList();
    }

    private void RenderObjectLibrarySection(ProjectManager projectManager)
    {
        if (Viewport == null || SpawnMenu == null)
        {
            UiText.Disabled(Localization.T("text.panel.properties.object_library_is_unavailable_until_the_viewport_is_ready"));
            return;
        }

        EnsureObjectLibraryInitialized(projectManager.Manifest);

        var library = projectManager.Manifest.ObjectLibrary;
        var libraryUsageCounts = BuildLibraryUsageCounts();

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##ProjectObjectLibrarySearch", Localization.T("text.panel.properties.search_spawned_objects"), ref _librarySearch, 256);
        ImGui.Spacing();

        float treeHeight = MathF.Min(360f, MathF.Max(120f, ImGui.GetContentRegionAvail().Y * 0.6f));
        if (ImGui.BeginChild("##ProjectObjectLibraryTree", new Vector2(0f, treeHeight), ImGuiChildFlags.Borders))
        {
            bool anyVisible = false;
            foreach (var root in BuildLibraryTreeRoots(library).OrderBy(static x => x.Name, StringComparer.OrdinalIgnoreCase))
                anyVisible |= RenderObjectLibraryTreeNode(root, libraryUsageCounts);

            if (!anyVisible)
                UiText.Disabled(Localization.T("text.panel.properties.no_library_objects_match_your_search"));
        }
        ImGui.EndChild();

        var selected = FindLibraryEntryById(library, _selectedLibraryEntryId);
        if (selected != null)
        {
            int usageCount = GetLibraryUsageCount(libraryUsageCounts, selected.LibraryEntryId);
            string type = string.IsNullOrWhiteSpace(selected.ObjectType) ? "Object" : selected.ObjectType;
            UiText.Disabled(Localization.Format("text.panel.properties.type_2", type));
            UiText.Disabled(Localization.Format("text.panel.properties.used_in_scene", usageCount));

            if (ImGui.Button(Localization.Label("text.panel.properties.replace_asset", "Replace Asset")))
                ReplaceLibraryAssetFromDialog(projectManager, selected);

            if (!string.IsNullOrEmpty(_libraryReplacementMessage))
                ImGui.TextWrapped(_libraryReplacementMessage);

            if (ImGui.Button(Localization.Label("text.panel.properties.create_in_scene_from_base", "Create In Scene From Base")))
            {
                SceneObject? created = ProjectSceneSerializer.SpawnObjectFromEntry(selected, Viewport, SpawnMenu);
                if (created != null)
                {
                    SelectionManager.Instance?.ClearSelection();
                    SelectionManager.Instance?.SelectObject(created);
                    projectManager.SetDirty(true);
                }
            }

            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.panel.properties.delete_from_library", "Delete From Library")))
            {
                string nextSelectionId = GetNextLibrarySelectionIdAfterDeletion(projectManager.Manifest.ObjectLibrary, selected.LibraryEntryId);
                RemoveLibraryEntry(projectManager.Manifest, selected.LibraryEntryId);
                RemoveSceneObjectsFromLibrary(selected.LibraryEntryId);
                _selectedLibraryEntryId = nextSelectionId;
                projectManager.SetDirty(true);
            }
        }
        else if (library.Count == 0)
        {
            UiText.Disabled(Localization.T("text.panel.properties.no_objects_have_been_spawned_yet"));
        }

        bool hasSelectedLibraryObject = selected != null;
        if (!hasSelectedLibraryObject)
            ImGui.BeginDisabled();

        if (ImGui.Button(Localization.Label("text.panel.properties.duplicate_selected_library_object", "Duplicate Selected Library Object")) && selected != null)
        {
            var newEntry = CloneLibraryEntryRecursive(selected);
            var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectLibraryEntryIds(projectManager.Manifest.ObjectLibrary, usedIds);
            EnsureUniqueLibraryIdsRecursive(newEntry, usedIds);
            newEntry.Name = EnsureUniqueLibraryName(projectManager.Manifest.ObjectLibrary, (selected.Name ?? "Object") + " Copy");
            projectManager.Manifest.ObjectLibrary.Add(newEntry);
            _selectedLibraryEntryId = newEntry.LibraryEntryId;
            projectManager.SetDirty(true);
        }

        if (!hasSelectedLibraryObject)
            ImGui.EndDisabled();
    }

    private static ProjectSceneObjectEntry CloneLibraryEntryRecursive(ProjectSceneObjectEntry source)
    {
        var clone = new ProjectSceneObjectEntry
        {
            LibraryEntryId = source.LibraryEntryId,
            LibrarySourceId = source.LibrarySourceId,
            ObjectId = source.ObjectId,
            Name = source.Name,
            ObjectType = source.ObjectType,
            ProceduralEffect = source.ProceduralEffect,
            Path = source.Path,
            PathPointAngle = source.PathPointAngle,
            PathPointScale = source.PathPointScale,
            PathFollowObjectId = source.PathFollowObjectId,
            PathFollowOffset = source.PathFollowOffset,
            Modifiers = source.Modifiers?.ToList(),
            BoneName = source.BoneName,
            Wiggle = source.Wiggle,
            WiggleBake = source.WiggleBake,
            ExcludeFromRagdoll = source.ExcludeFromRagdoll,
            WiggleRig = source.WiggleRig,
            WiggleCollider = source.WiggleCollider,
            BoneEndOffset = source.BoneEndOffset == null ? null : new ProjectVec3
            {
                X = source.BoneEndOffset.X, Y = source.BoneEndOffset.Y, Z = source.BoneEndOffset.Z
            },
            BoneConstraints = source.BoneConstraints?.Select(constraint => new ProjectBoneConstraintEntry
            {
                Enabled = constraint.Enabled,
                Type = constraint.Type,
                InverseKinematics = new ProjectInverseKinematicsSettings
                {
                    TargetObjectId = constraint.InverseKinematics.TargetObjectId,
                    PoleObjectId = constraint.InverseKinematics.PoleObjectId,
                    ChainLength = constraint.InverseKinematics.ChainLength,
                    Iterations = constraint.InverseKinematics.Iterations,
                    PoleAngle = constraint.InverseKinematics.PoleAngle,
                    Influence = constraint.InverseKinematics.Influence,
                    LockOrientation = constraint.InverseKinematics.LockOrientation,
                    Bones = constraint.InverseKinematics.Bones.Select(participation => new ProjectIkBoneSettings
                    {
                        BoneObjectId = participation.BoneObjectId,
                        AllowRotation = participation.AllowRotation,
                        AllowBend = participation.AllowBend
                    }).ToList()
                }
            }).ToList(),
            CopyConstraints = source.CopyConstraints?.Select(constraint => new ProjectCopyConstraintEntry
            {
                Enabled = constraint.Enabled, Type = constraint.Type, TargetObjectId = constraint.TargetObjectId,
                Offset = constraint.Offset == null ? null : new ProjectVec3
                {
                    X = constraint.Offset.X, Y = constraint.Offset.Y, Z = constraint.Offset.Z
                },
                AxisX = constraint.AxisX, AxisY = constraint.AxisY, AxisZ = constraint.AxisZ,
                SourceAxisX = constraint.SourceAxisX, SourceAxisY = constraint.SourceAxisY, SourceAxisZ = constraint.SourceAxisZ,
                Blend = constraint.Blend, BentHalf = constraint.BentHalf, Rotate = constraint.Rotate,
                SourceRotationAxis = constraint.SourceRotationAxis, BendAxis = constraint.BendAxis,
                RotationMultiplier = constraint.RotationMultiplier,
                UseBendAxisMask = constraint.UseBendAxisMask,
                SourceRotationAxisX = constraint.SourceRotationAxisX,
                SourceRotationAxisY = constraint.SourceRotationAxisY,
                SourceRotationAxisZ = constraint.SourceRotationAxisZ
            }).ToList(),
            SpawnCategory = source.SpawnCategory,
            BlockVariant = source.BlockVariant,
            HasBannerPattern = source.HasBannerPattern,
            BannerBaseColor = source.BannerBaseColor,
            BannerPatternLayers = source.BannerPatternLayers.Select(layer => layer.Clone()).ToList(),
            TextureType = source.TextureType,
            ResourcePackId = source.ResourcePackId,
            SourceAssetPath = source.SourceAssetPath,
            BuildCells = source.BuildCells?.ToArray(),
            AlbedoTexturePath = source.AlbedoTexturePath,
            NormalTexturePath = source.NormalTexturePath,
            EmissionTexturePath = source.EmissionTexturePath,
            SurfaceTexturePath = source.SurfaceTexturePath,
            OcclusionTexturePath = source.OcclusionTexturePath,
            RoughnessTexturePath = source.RoughnessTexturePath,
            MetallicTexturePath = source.MetallicTexturePath,
            HeightTexturePath = source.HeightTexturePath,
            NormalResourcePackId = source.NormalResourcePackId,
            EmissionResourcePackId = source.EmissionResourcePackId,
            CameraTextureObjectId = source.CameraTextureObjectId,
            TextureOverridePath = source.TextureOverridePath,
            TileX = source.TileX,
            TileY = source.TileY,
            TileZ = source.TileZ,
            BlockMeshOriginVersion = source.BlockMeshOriginVersion,
            Position = new ProjectVec3 { X = source.Position.X, Y = source.Position.Y, Z = source.Position.Z },
            Rotation = new ProjectVec3 { X = source.Rotation.X, Y = source.Rotation.Y, Z = source.Rotation.Z },
            BoneOffsetRotation = source.BoneOffsetRotation is { } offsetRotation
                ? new ProjectVec3 { X = offsetRotation.X, Y = offsetRotation.Y, Z = offsetRotation.Z } : null,
            Scale = new ProjectVec3 { X = source.Scale.X, Y = source.Scale.Y, Z = source.Scale.Z },
            BendAngle = source.BendAngle == null
                ? null
                : new ProjectVec3 { X = source.BendAngle.X, Y = source.BendAngle.Y, Z = source.BendAngle.Z },
            PivotOffset = new ProjectVec3 { X = source.PivotOffset.X, Y = source.PivotOffset.Y, Z = source.PivotOffset.Z },
            InheritPosition = source.InheritPosition,
            InheritRotation = source.InheritRotation,
            InheritScale = source.InheritScale,
            UsePropertyInheritance = source.UsePropertyInheritance,
            InheritAlpha = source.InheritAlpha,
            InheritColor = source.InheritColor,
            InheritTexture = source.InheritTexture,
            InheritSurface = source.InheritSurface,
            InheritSubsurface = source.InheritSubsurface,
            InheritGlowColor = source.InheritGlowColor,
            InheritSelect = source.InheritSelect,
            InheritModifiers = source.InheritModifiers,
            CombineChildren = source.CombineChildren,
            InheritPose = source.InheritPose,
            ScaleResize = source.ScaleResize,
            LockBend = source.LockBend,
            TagColor = source.TagColor,
            LockToBentHalf = source.LockToBentHalf,
            InheritBend = source.InheritBend,
            InheritPivotOffset = source.InheritPivotOffset,
            PivotOffsetInheritsModelOrigin = source.PivotOffsetInheritsModelOrigin,
            InheritVisibility = source.InheritVisibility,
            ObjectVisible = source.ObjectVisible,
            IsHidden = source.IsHidden,
            CastShadow = source.CastShadow,
            IgnoreDepth = source.IgnoreDepth,
            InvertFaces = source.InvertFaces,
            BlurTexture = source.BlurTexture,
            TextureMipmaps = source.TextureMipmaps,
            IncludeInAmbientOcclusion = source.IncludeInAmbientOcclusion,
            IncludeInFog = source.IncludeInFog,
            AffectedByWind = source.AffectedByWind,
            TerrainAffectedByWind = source.TerrainAffectedByWind,
            WaterAffectedByWind = source.WaterAffectedByWind,
            RenderInHighQuality = source.RenderInHighQuality,
            RenderInLowQuality = source.RenderInLowQuality,
            RenderDepthOffset = source.RenderDepthOffset,
            IsSelectable = source.IsSelectable,
            HideInSceneTree = source.HideInSceneTree,
            HasMaterialOverrides = source.HasMaterialOverrides,
            AlbedoColor = new ProjectVec4 { X = source.AlbedoColor.X, Y = source.AlbedoColor.Y, Z = source.AlbedoColor.Z, W = source.AlbedoColor.W },
            BlendColor = new ProjectVec4 { X = source.BlendColor.X, Y = source.BlendColor.Y, Z = source.BlendColor.Z, W = source.BlendColor.W },
            ColorAdjustments = ProjectColorAdjustments.FromRuntime(source.ColorAdjustments.ToRuntime()),
            CustomShader = source.CustomShader,
            MixColor = new ProjectVec4 { X = source.MixColor.X, Y = source.MixColor.Y, Z = source.MixColor.Z, W = source.MixColor.W },
            Metallic = source.Metallic,
            Roughness = source.Roughness,
            PbrEnabled = source.PbrEnabled,
            Reflection = source.Reflection,
            Ior = source.Ior,
            Transmission = source.Transmission,
            Specular = source.Specular,
            RefractionDepth = source.RefractionDepth,
            NormalStrength = source.NormalStrength,
            OcclusionStrength = source.OcclusionStrength,
            HeightScale = source.HeightScale,
            NormalEnabled = source.NormalEnabled,
            Transparency = source.Transparency,
            DoubleSided = source.DoubleSided,
            TextureOffsetH = source.TextureOffsetH,
            TextureOffsetV = source.TextureOffsetV,
            TextureRepeatH = source.TextureRepeatH,
            TextureRepeatV = source.TextureRepeatV,
            TextureMirrorH = source.TextureMirrorH,
            TextureMirrorV = source.TextureMirrorV,
            EmissionEnabled = source.EmissionEnabled,
            EmissionColor = new ProjectVec4 { X = source.EmissionColor.X, Y = source.EmissionColor.Y, Z = source.EmissionColor.Z, W = source.EmissionColor.W },
            EmissionEnergy = source.EmissionEnergy,
            Subsurface = source.Subsurface,
            SubsurfaceRadiusR = source.SubsurfaceRadiusR,
            SubsurfaceRadiusG = source.SubsurfaceRadiusG,
            SubsurfaceRadiusB = source.SubsurfaceRadiusB,
            SubsurfaceColor = new ProjectVec4 { X = source.SubsurfaceColor.X, Y = source.SubsurfaceColor.Y, Z = source.SubsurfaceColor.Z, W = source.SubsurfaceColor.W },
            SubsurfaceHighlight = source.SubsurfaceHighlight,
            SubsurfaceHighlightStrength = source.SubsurfaceHighlightStrength,
            EmissionIndirectOnly = source.EmissionIndirectOnly,
            AutoEmission = source.AutoEmission,
            AutoEmissionColor = new ProjectVec4 { X = source.AutoEmissionColor.X, Y = source.AutoEmissionColor.Y, Z = source.AutoEmissionColor.Z, W = source.AutoEmissionColor.W },
            AutoEmissionEnergy = source.AutoEmissionEnergy,
            GlintMode = source.GlintMode,
            GlintScale = source.GlintScale,
            GlintSpeed = source.GlintSpeed,
            GlintStrength = source.GlintStrength,
            GlintTexturePath = source.GlintTexturePath,
            ItemTileKey = source.ItemTileKey,
            ItemIs3D = source.ItemIs3D,
            ItemBounce = source.ItemBounce,
            ItemSpin = source.ItemSpin,
            ItemFaceCamera = source.ItemFaceCamera,
            ParticleLibraryEntryId = source.ParticleLibraryEntryId,
            ParticlePreset = (System.Text.Json.Nodes.JsonObject?)source.ParticlePreset?.DeepClone(),
            ParticleSeed = source.ParticleSeed,
            ParticleFreeze = source.ParticleFreeze,
            ParticleAttractorObjectId = source.ParticleAttractorObjectId,
            ParticleAttractorForce = source.ParticleAttractorForce,
            ParticleLibraryDisplayName = source.ParticleLibraryDisplayName,
            ParticleEmitting = source.ParticleEmitting,
            ParticleOneShot = source.ParticleOneShot,
            ParticleAmount = source.ParticleAmount,
            ParticleSpawnRate = source.ParticleSpawnRate,
            ParticleLifetimeMin = source.ParticleLifetimeMin,
            ParticleLifetimeMax = source.ParticleLifetimeMax,
            ParticleSimulationSpeed = source.ParticleSimulationSpeed,
            ParticleLinearDamping = source.ParticleLinearDamping,
            ParticleAngularDamping = source.ParticleAngularDamping,
            ParticleEmissionShape = source.ParticleEmissionShape,
            ParticleUseDirectionalEmission = source.ParticleUseDirectionalEmission,
            ParticleDirection = new ProjectVec3
            {
                X = source.ParticleDirection.X,
                Y = source.ParticleDirection.Y,
                Z = source.ParticleDirection.Z
            },
            ParticleSpreadDegrees = source.ParticleSpreadDegrees,
            ParticleInitialSpeedMin = source.ParticleInitialSpeedMin,
            ParticleInitialSpeedMax = source.ParticleInitialSpeedMax,
            ParticleSpawnBoxExtents = new ProjectVec3
            {
                X = source.ParticleSpawnBoxExtents.X,
                Y = source.ParticleSpawnBoxExtents.Y,
                Z = source.ParticleSpawnBoxExtents.Z
            },
            ParticleInitialVelocityMin = new ProjectVec3
            {
                X = source.ParticleInitialVelocityMin.X,
                Y = source.ParticleInitialVelocityMin.Y,
                Z = source.ParticleInitialVelocityMin.Z
            },
            ParticleInitialVelocityMax = new ProjectVec3
            {
                X = source.ParticleInitialVelocityMax.X,
                Y = source.ParticleInitialVelocityMax.Y,
                Z = source.ParticleInitialVelocityMax.Z
            },
            ParticleGravity = new ProjectVec3
            {
                X = source.ParticleGravity.X,
                Y = source.ParticleGravity.Y,
                Z = source.ParticleGravity.Z
            },
            ParticleInitialRotationMinDegrees = new ProjectVec3
            {
                X = source.ParticleInitialRotationMinDegrees.X,
                Y = source.ParticleInitialRotationMinDegrees.Y,
                Z = source.ParticleInitialRotationMinDegrees.Z
            },
            ParticleInitialRotationMaxDegrees = new ProjectVec3
            {
                X = source.ParticleInitialRotationMaxDegrees.X,
                Y = source.ParticleInitialRotationMaxDegrees.Y,
                Z = source.ParticleInitialRotationMaxDegrees.Z
            },
            ParticleAngularVelocityMinDegrees = new ProjectVec3
            {
                X = source.ParticleAngularVelocityMinDegrees.X,
                Y = source.ParticleAngularVelocityMinDegrees.Y,
                Z = source.ParticleAngularVelocityMinDegrees.Z
            },
            ParticleAngularVelocityMaxDegrees = new ProjectVec3
            {
                X = source.ParticleAngularVelocityMaxDegrees.X,
                Y = source.ParticleAngularVelocityMaxDegrees.Y,
                Z = source.ParticleAngularVelocityMaxDegrees.Z
            },
            ParticleStartScaleMin = source.ParticleStartScaleMin,
            ParticleStartScaleMax = source.ParticleStartScaleMax,
            ParticleEndScaleMin = source.ParticleEndScaleMin,
            ParticleEndScaleMax = source.ParticleEndScaleMax,
            ParticleTopLevelParticles = source.ParticleTopLevelParticles,
            PrimitivePlaneOrientation = source.PrimitivePlaneOrientation,
            PrimitivePlaneSubdivisions = source.PrimitivePlaneSubdivisions,
            PrimitivePlaneFaceCamera = source.PrimitivePlaneFaceCamera,
            PrimitiveCubeMapped = source.PrimitiveCubeMapped,
            PrimitiveSphereSmooth = source.PrimitiveSphereSmooth,
            PrimitiveSphereSegments = source.PrimitiveSphereSegments,
            PrimitiveSphereRings = source.PrimitiveSphereRings,
            PrimitiveIcosphereSubdivision = source.PrimitiveIcosphereSubdivision,
            PrimitiveIcosphereMorph = source.PrimitiveIcosphereMorph,
            PrimitiveTorusMajorRadius = source.PrimitiveTorusMajorRadius,
            PrimitiveTorusMinorRadius = source.PrimitiveTorusMinorRadius,
            PrimitiveRadialSegments = source.PrimitiveRadialSegments,
            PrimitiveRadialSmooth = source.PrimitiveRadialSmooth,
            PrimitiveRadialClosed = source.PrimitiveRadialClosed,
            PrimitiveRadialMapped = source.PrimitiveRadialMapped,
            TextMeshFontPath = source.TextMeshFontPath,
            TextMeshBaseString = source.TextMeshBaseString,
            TextMeshStringOverride = source.TextMeshStringOverride,
            TextMeshExtruded = source.TextMeshExtruded,
            TextMeshExtrusionDepth = source.TextMeshExtrusionDepth,
            TextMeshFaceCamera = source.TextMeshFaceCamera,
            TextMeshHorizontalAlignment = source.TextMeshHorizontalAlignment,
            TextMeshVerticalAlignment = source.TextMeshVerticalAlignment,
            TextMeshAntialiasing = source.TextMeshAntialiasing,
            TextMeshFontSize = source.TextMeshFontSize,
            TextMeshOutlineEnabled = source.TextMeshOutlineEnabled,
            TextMeshOutlineColor = source.TextMeshOutlineColor,
            TextMeshOutlineThickness = source.TextMeshOutlineThickness,
            CameraFov = source.CameraFov,
            CameraNear = source.CameraNear,
            CameraFar = source.CameraFar,
            CameraActive = source.CameraActive,
            CameraBladeCount = source.CameraBladeCount,
            CameraBladeAngle = source.CameraBladeAngle,
            CameraBladeStretch = source.CameraBladeStretch,
            CameraBlendColor = new ProjectVec3 { X = source.CameraBlendColor.X, Y = source.CameraBlendColor.Y, Z = source.CameraBlendColor.Z },
            CameraColorAdjustments = ProjectColorAdjustments.FromRuntime(source.CameraColorAdjustments.ToRuntime()),
            CameraMixColor = new ProjectVec4 { X = source.CameraMixColor.X, Y = source.CameraMixColor.Y, Z = source.CameraMixColor.Z, W = source.CameraMixColor.W },
            CameraOrbitEnabled = source.CameraOrbitEnabled,
            CameraOrbitDistance = source.CameraOrbitDistance,
            CameraOrbitRotationXY = source.CameraOrbitRotationXY,
            CameraOrbitRotationZ = source.CameraOrbitRotationZ,
            CameraOrbitLookAtPoint = source.CameraOrbitLookAtPoint,
            CameraColorManagementOverrideEnabled = source.CameraColorManagementOverrideEnabled,
            CameraColorManagementEnabled = source.CameraColorManagementEnabled,
            CameraColorManagementToneMapper = source.CameraColorManagementToneMapper,
            CameraColorManagementExposure = source.CameraColorManagementExposure,
            CameraColorManagementGamma = source.CameraColorManagementGamma,
            CameraColorManagementLook = source.CameraColorManagementLook,
            CameraEffects = source.CameraEffects
                .Select(effect => new ProjectCameraEffectEntry
                {
                    Enabled = effect.Enabled,
                    Type = effect.Type,
                    DepthOfField = effect.DepthOfField.Clone(),
                    Bloom = effect.Bloom.Clone(),
                    LensDirt = effect.LensDirt.Clone(),
                    Vignette = effect.Vignette.Clone(),
                    ChromaticAberration = effect.ChromaticAberration.Clone(),
                    Distort = effect.Distort.Clone(),
                    Pixelate = effect.Pixelate.Clone(),
                    HeatDistort = effect.HeatDistort.Clone(),
                    Vhs = effect.Vhs.Clone(),
                    CinematicBars = effect.CinematicBars.Clone(),
                    Outline = effect.Outline.Clone(),
                    ColorCorrection = effect.ColorCorrection.Clone(),
                    MotionBlur = new ProjectMotionBlurSettings { ShutterAngle = effect.MotionBlur.ShutterAngle },
                    Shake = new ProjectCameraShakeSettings
                    {
                        Mode = effect.Shake.Mode,
                        Trauma = effect.Shake.Trauma,
                        Strength = new ProjectVec3
                        {
                            X = effect.Shake.Strength.X,
                            Y = effect.Shake.Strength.Y,
                            Z = effect.Shake.Strength.Z
                        },
                        Speed = new ProjectVec3
                        {
                            X = effect.Shake.Speed.X,
                            Y = effect.Shake.Speed.Y,
                            Z = effect.Shake.Speed.Z
                        },
                        Offset = new ProjectVec3
                        {
                            X = effect.Shake.Offset.X,
                            Y = effect.Shake.Offset.Y,
                            Z = effect.Shake.Offset.Z
                        }
                    },
                    FilmGrain = new ProjectFilmGrainSettings
                    {
                        Strength = effect.FilmGrain.Strength,
                        Saturation = effect.FilmGrain.Saturation,
                        Size = effect.FilmGrain.Size
                    }
                })
                .ToList(),
            LightColor = new ProjectVec4 { X = source.LightColor.X, Y = source.LightColor.Y, Z = source.LightColor.Z, W = source.LightColor.W },
            LightEnergy = source.LightEnergy,
            LightRange = source.LightRange,
            LightIndirectEnergy = source.LightIndirectEnergy,
            LightSpecular = source.LightSpecular,
            LightSize = source.LightSize,
            LightFadeSize = source.LightFadeSize,
            LightRealisticFalloff = source.LightRealisticFalloff,
            LightShadowEnabled = source.LightShadowEnabled,
            FillLightShadowEnabled = source.FillLightShadowEnabled,
            LightType = source.LightType,
            LightSpotAngle = source.LightSpotAngle,
            LightSpotBlend = source.LightSpotBlend,
            LightAreaWidth = source.LightAreaWidth,
            LightAreaHeight = source.LightAreaHeight,
            Keyframes = source.Keyframes.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Select(k => new ProjectKeyframeEntry
                {
                    Frame = k.Frame,
                    Value = k.Value,
                    InterpolationType = k.InterpolationType
                }).ToList()),
            ShapeKeyWeights = source.ShapeKeyWeights.Select(weight => new ProjectShapeKeyWeightEntry
            {
                MeshIndex = weight.MeshIndex,
                Name = weight.Name,
                Weight = weight.Weight
            }).ToList()
        };

        foreach (var child in source.Children)
            clone.Children.Add(CloneLibraryEntryRecursive(child));

        return clone;
    }

    private bool RenderObjectLibraryTreeNode(
        ProjectSceneObjectEntry entry,
        IReadOnlyDictionary<string, int> libraryUsageCounts)
    {
        if (!ShouldShowLibraryEntry(entry))
            return false;

        bool isSelected = string.Equals(entry.LibraryEntryId, _selectedLibraryEntryId, StringComparison.OrdinalIgnoreCase);
        string displayLabel = GetLibraryDisplayLabel(entry);
        int usageCount = GetLibraryUsageCount(libraryUsageCounts, entry.LibraryEntryId);
        string label = Localization.Format("text.panel.properties.in_scene", displayLabel, usageCount) + $"###{displayLabel} ({usageCount} in scene)##{entry.LibraryEntryId}";
        bool hasChildren = entry.Children.Count > 0;

        ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen;
        if (isSelected)
            flags |= ImGuiTreeNodeFlags.Selected;
        if (!hasChildren)
            flags |= ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen;

        bool open = ImGui.TreeNodeEx(label, flags);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
            _selectedLibraryEntryId = entry.LibraryEntryId;

        if (hasChildren && open)
        {
            foreach (var child in entry.Children)
                RenderObjectLibraryTreeNode(child, libraryUsageCounts);
            ImGui.TreePop();
        }

        return true;
    }

    private bool ShouldShowLibraryEntry(ProjectSceneObjectEntry entry)
    {
        if (string.IsNullOrWhiteSpace(_librarySearch))
            return true;

        string type = string.IsNullOrWhiteSpace(entry.ObjectType) ? "Object" : entry.ObjectType;
        string name = string.IsNullOrWhiteSpace(entry.Name) ? type : entry.Name;
        if (name.IndexOf(_librarySearch, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (type.IndexOf(_librarySearch, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        foreach (var child in entry.Children)
            if (ShouldShowLibraryEntry(child))
                return true;

        return false;
    }

    private static List<ProjectSceneObjectEntry> BuildLibraryTreeRoots(IReadOnlyList<ProjectSceneObjectEntry> library)
    {
        var roots = new List<ProjectSceneObjectEntry>();
        var referencedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in library)
            CollectReferencedLibraryIds(entry, referencedIds);

        foreach (var entry in library)
        {
            if (string.IsNullOrWhiteSpace(entry.LibraryEntryId) || !referencedIds.Contains(entry.LibraryEntryId))
                roots.Add(entry);
        }

        return roots;
    }

    private static void CollectReferencedLibraryIds(ProjectSceneObjectEntry node, HashSet<string> referencedIds)
    {
        foreach (var child in node.Children)
        {
            if (!string.IsNullOrWhiteSpace(child.LibraryEntryId))
                referencedIds.Add(child.LibraryEntryId);
            CollectReferencedLibraryIds(child, referencedIds);
        }
    }

    private static string GetNextLibrarySelectionIdAfterDeletion(IReadOnlyList<ProjectSceneObjectEntry> library, string deletedLibraryEntryId)
    {
        if (string.IsNullOrWhiteSpace(deletedLibraryEntryId))
            return "";

        var target = FindLibraryEntryById(library, deletedLibraryEntryId);
        if (target == null)
            return "";

        var removedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectLibrarySubtreeIds(target, removedIds);

        var orderedIds = new List<string>();
        foreach (var root in BuildLibraryTreeRoots(library).OrderBy(static x => x.Name, StringComparer.OrdinalIgnoreCase))
            AppendLibraryDisplayOrderIds(root, orderedIds);

        int deletedIndex = orderedIds.FindIndex(id => string.Equals(id, deletedLibraryEntryId, StringComparison.OrdinalIgnoreCase));
        if (deletedIndex < 0)
            return "";

        for (int i = deletedIndex + 1; i < orderedIds.Count; i++)
        {
            if (!removedIds.Contains(orderedIds[i]))
                return orderedIds[i];
        }

        for (int i = deletedIndex - 1; i >= 0; i--)
        {
            if (!removedIds.Contains(orderedIds[i]))
                return orderedIds[i];
        }

        return "";
    }

    private static void CollectLibrarySubtreeIds(ProjectSceneObjectEntry node, HashSet<string> ids)
    {
        if (!string.IsNullOrWhiteSpace(node.LibraryEntryId))
            ids.Add(node.LibraryEntryId);

        foreach (var child in node.Children)
            CollectLibrarySubtreeIds(child, ids);
    }

    private static void AppendLibraryDisplayOrderIds(ProjectSceneObjectEntry node, List<string> orderedIds)
    {
        if (!string.IsNullOrWhiteSpace(node.LibraryEntryId))
            orderedIds.Add(node.LibraryEntryId);

        foreach (var child in node.Children)
            AppendLibraryDisplayOrderIds(child, orderedIds);
    }

    private static string GetLibraryDisplayLabel(ProjectSceneObjectEntry entry)
    {
        string type = string.IsNullOrWhiteSpace(entry.ObjectType) ? "Object" : entry.ObjectType;
        string name = string.IsNullOrWhiteSpace(entry.Name) ? type : entry.Name;
        return $"{name} [{type}]";
    }

    private void EnsureObjectLibraryInitialized(ProjectManifest manifest)
    {
        manifest.ObjectLibrary ??= new List<ProjectSceneObjectEntry>();

        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.ObjectLibrary)
            EnsureUniqueLibraryIdsRecursive(entry, usedIds);

        if (Viewport == null)
            return;

        foreach (var root in Viewport.SceneObjects)
        {
            EnsureSceneLibrarySourceIdsRecursive(root);

            if (usedIds.Contains(root.LibrarySourceId))
                continue;

            var libraryEntry = ProjectSceneSerializer.SerializeObjectForLibrary(root);
            libraryEntry.LibraryEntryId = root.LibrarySourceId;
            libraryEntry.LibrarySourceId = root.LibrarySourceId;
            EnsureUniqueLibraryIdsRecursive(libraryEntry, usedIds);
            if (string.IsNullOrWhiteSpace(libraryEntry.Name))
                libraryEntry.Name = string.IsNullOrWhiteSpace(libraryEntry.ObjectType) ? "Object" : libraryEntry.ObjectType;
            manifest.ObjectLibrary.Add(libraryEntry);
        }
    }

    private static void EnsureUniqueLibraryIdsRecursive(ProjectSceneObjectEntry entry, HashSet<string> usedIds)
    {
        string id = entry.LibraryEntryId;
        if (string.IsNullOrWhiteSpace(id) || usedIds.Contains(id))
            id = Guid.NewGuid().ToString("N");

        entry.LibraryEntryId = id;
        entry.LibrarySourceId = id;
        if (string.IsNullOrWhiteSpace(entry.Name))
            entry.Name = string.IsNullOrWhiteSpace(entry.ObjectType) ? "Object" : entry.ObjectType;

        usedIds.Add(id);

        foreach (var child in entry.Children)
            EnsureUniqueLibraryIdsRecursive(child, usedIds);
    }

    private Dictionary<string, int> BuildLibraryUsageCounts()
    {
        var usageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (Viewport != null)
        {
            for (int i = 0; i < Viewport.SceneObjects.Count; i++)
                AccumulateLibraryUsageCounts(Viewport.SceneObjects[i], usageCounts);
        }

        return usageCounts;
    }

    private static void AccumulateLibraryUsageCounts(SceneObject obj, Dictionary<string, int> usageCounts)
    {
        if (!string.IsNullOrWhiteSpace(obj.LibrarySourceId))
        {
            usageCounts.TryGetValue(obj.LibrarySourceId, out int usageCount);
            usageCounts[obj.LibrarySourceId] = usageCount + 1;
        }

        for (int i = 0; i < obj.Children.Count; i++)
            AccumulateLibraryUsageCounts(obj.Children[i], usageCounts);
    }

    private static int GetLibraryUsageCount(
        IReadOnlyDictionary<string, int> libraryUsageCounts,
        string libraryEntryId)
    {
        return string.IsNullOrWhiteSpace(libraryEntryId) ||
               !libraryUsageCounts.TryGetValue(libraryEntryId, out int usageCount)
            ? 0
            : usageCount;
    }

    private static ProjectSceneObjectEntry? FindLibraryEntryById(IEnumerable<ProjectSceneObjectEntry> nodes, string libraryEntryId)
    {
        if (string.IsNullOrWhiteSpace(libraryEntryId))
            return null;

        foreach (var entry in nodes)
        {
            if (string.Equals(entry.LibraryEntryId, libraryEntryId, StringComparison.OrdinalIgnoreCase))
                return entry;

            var nested = FindLibraryEntryById(entry.Children, libraryEntryId);
            if (nested != null)
                return nested;
        }

        return null;
    }

    private static void CollectParticleSourceEntries(IEnumerable<ProjectSceneObjectEntry> nodes, List<ProjectSceneObjectEntry> output)
    {
        foreach (var node in nodes)
        {
            if (!string.Equals(node.SpawnCategory, "Particle Spawners", StringComparison.OrdinalIgnoreCase))
                output.Add(node);

            CollectParticleSourceEntries(node.Children, output);
        }
    }

    private static void RemoveLibraryEntry(ProjectManifest manifest, string libraryEntryId)
    {
        if (string.IsNullOrWhiteSpace(libraryEntryId))
            return;

        manifest.ObjectLibrary.RemoveAll(entry =>
            string.Equals(entry.LibraryEntryId, libraryEntryId, StringComparison.OrdinalIgnoreCase));

        foreach (var entry in manifest.ObjectLibrary)
            RemoveLibraryEntryRecursive(entry, libraryEntryId);
    }

    private static void RemoveLibraryEntryRecursive(ProjectSceneObjectEntry node, string libraryEntryId)
    {
        node.Children.RemoveAll(child =>
            string.Equals(child.LibraryEntryId, libraryEntryId, StringComparison.OrdinalIgnoreCase));

        foreach (var child in node.Children)
            RemoveLibraryEntryRecursive(child, libraryEntryId);
    }

    private static void CollectLibraryEntryIds(IEnumerable<ProjectSceneObjectEntry> nodes, HashSet<string> ids)
    {
        foreach (var node in nodes)
        {
            if (!string.IsNullOrWhiteSpace(node.LibraryEntryId))
                ids.Add(node.LibraryEntryId);
            CollectLibraryEntryIds(node.Children, ids);
        }
    }

    private static void EnsureSceneLibrarySourceIdsRecursive(SceneObject obj)
    {
        if (string.IsNullOrWhiteSpace(obj.LibrarySourceId))
            obj.LibrarySourceId = string.IsNullOrWhiteSpace(obj.ObjectId) ? Guid.NewGuid().ToString("N") : obj.ObjectId;

        for (int i = 0; i < obj.Children.Count; i++)
            EnsureSceneLibrarySourceIdsRecursive(obj.Children[i]);
    }

    private void CaptureCopyConstraintOffset(SceneObject owner, CopyConstraint constraint, string prefix)
    {
        if (constraint.Type == CopyConstraintType.LookAt) return;
        SceneObject? FindTarget(SceneObject obj)
        {
            if (obj == owner) return null;
            if (obj.ObjectId == constraint.TargetObjectId) return obj;
            foreach (var child in obj.Children)
                if (FindTarget(child) is { } found) return found;
            return null;
        }
        if (Viewport == null || string.IsNullOrEmpty(constraint.TargetObjectId)) return;
        foreach (var root in Viewport.SceneObjects)
            if (FindTarget(root) is { } target)
            {
                CopyConstraintSolver.CaptureOffset(owner, constraint, target);
                foreach (string axis in new[] { "x", "y", "z" })
                    Timeline?.RecordAutoKeyframe(owner, $"{prefix}.offset.{axis}");
                break;
            }
    }

    private static bool DrawEditorTreeNode(string label, ImGuiTreeNodeFlags flags)
    {
        float buttonSize = ImGui.GetFrameHeight();
        float textWidth = ImGui.GetContentRegionAvail().X - buttonSize * 2f - ImGui.GetStyle().ItemSpacing.X;
        int idStart = label.IndexOf("##", StringComparison.Ordinal);
        string visibleLabel = idStart < 0 ? label : label[..idStart];
        string idSuffix = idStart < 0 ? $"###{label}" : label[idStart..];
        bool truncated = false;
        if (ImGui.CalcTextSize(visibleLabel).X > textWidth)
        {
            truncated = true;
            const string ellipsis = "…";
            var elements = new List<string>();
            var enumerator = StringInfo.GetTextElementEnumerator(visibleLabel);
            while (enumerator.MoveNext()) elements.Add(enumerator.GetTextElement());
            visibleLabel = string.Empty;
            for (int count = elements.Count - 1; count >= 0; count--)
            {
                string candidate = string.Concat(elements.Take(count)).TrimEnd() + ellipsis;
                if (ImGui.CalcTextSize(candidate).X <= textWidth)
                {
                    visibleLabel = candidate;
                    break;
                }
            }
        }

        return ImGui.TreeNodeEx(truncated ? visibleLabel + idSuffix : label,
            flags | ImGuiTreeNodeFlags.FramePadding);
    }

    private static bool DrawEditorRemoveButton(string id)
    {
        float buttonSize = ImGui.GetFrameHeight();
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0f, ImGui.GetContentRegionAvail().X - buttonSize));
        bool remove = ImGui.Button($"-##{id}", new Vector2(buttonSize));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Localization.DisplayText("Remove"));
        return remove;
    }

    private void DrawConstraints(SceneObject owner)
    {
        if (!ImGui.CollapsingHeader(Localization.DisplayLabel("Constraints"))) return;
        ImGui.PushID("constraints");
        float buttonSize = ImGui.GetFrameHeight();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0f, ImGui.GetContentRegionAvail().X - buttonSize));
        if (ImGui.Button("+##add", new Vector2(buttonSize))) ImGui.OpenPopup("##addMenu");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Localization.DisplayText("Add Constraint"));
        if (ImGui.BeginPopup("##addMenu"))
        {
            foreach (var type in Enum.GetValues<CopyConstraintType>())
            {
                if ((type is CopyConstraintType.RotationToBend or CopyConstraintType.Bend or CopyConstraintType.BendIk) &&
                    owner is not MiBoneSceneObject { BendParameters: not null })
                    continue;
                if (ImGui.MenuItem(Localization.DisplayLabel(TimelinePanel.GetCopyConstraintLabel(type))))
                {
                    int bendAxis = owner is MiBoneSceneObject { BendParameters: { } bp }
                        ? bp.AxisX ? 0 : bp.AxisY ? 1 : 2 : 0;
                    bool bendX = owner is MiBoneSceneObject { BendParameters: { } bendXParams } && bendXParams.AxisX;
                    bool bendY = owner is MiBoneSceneObject { BendParameters: { } bendYParams } && bendYParams.AxisY;
                    bool bendZ = owner is MiBoneSceneObject { BendParameters: { } bendZParams } && bendZParams.AxisZ;
                    owner.CopyConstraints.Add(new CopyConstraint
                    {
                        Type = type, Offset = type == CopyConstraintType.Scale ? vec3.Ones : vec3.Zero,
                        BendAxis = bendAxis,
                        UseBendAxisMask = type is CopyConstraintType.RotationToBend or CopyConstraintType.BendIk,
                        AxisX = type == CopyConstraintType.BendIk ? bendX : type != CopyConstraintType.RotationToBend || bendAxis == 0,
                        AxisY = type == CopyConstraintType.BendIk ? bendY : type != CopyConstraintType.RotationToBend || bendAxis == 1,
                        AxisZ = type == CopyConstraintType.BendIk ? bendZ : type != CopyConstraintType.RotationToBend || bendAxis == 2,
                        SourceRotationAxisX = type == CopyConstraintType.RotationToBend ? 0 : null,
                        SourceRotationAxisY = type == CopyConstraintType.RotationToBend ? 1 : null,
                        SourceRotationAxisZ = type == CopyConstraintType.RotationToBend ? 2 : null
                    });
                    ProjectManager.Instance.SetDirty(true);
                }
            }
            if (owner is BoneSceneObject bone && ImGui.MenuItem(Localization.DisplayLabel("Inverse Kinematics")))
            {
                bone.Constraints.Add(new BoneConstraint());
                ProjectManager.Instance.SetDirty(true);
            }
            ImGui.EndPopup();
        }

        var objects = new List<SceneObject>();
        void Collect(SceneObject obj)
        {
            // A target cannot depend on the constrained object's evaluated transform.
            if (obj == owner) return;
            objects.Add(obj);
            foreach (var child in obj.Children) Collect(child);
        }
        if (Viewport != null)
            foreach (var root in Viewport.SceneObjects) Collect(root);

        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 6f * UiTheme.Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f) * UiTheme.Scale);
        bool visible = ImGui.BeginChild("##list", Vector2.Zero,
            ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysAutoResize | ImGuiChildFlags.AlwaysUseWindowPadding);
        int removeIndex = -1;
        if (visible && owner.CopyConstraints.Count == 0 &&
            (owner is not BoneSceneObject emptyBone || emptyBone.Constraints.Count == 0))
            UiText.Disabled(Localization.T("text.panel.properties.ik_no_constraints"));
        if (visible)
            for (int i = 0; i < owner.CopyConstraints.Count; i++)
            {
                var constraint = owner.CopyConstraints[i];
                string prefix = $"copy_constraint.{i}";
                ImGui.PushID(i);
                if (i > 0) ImGui.Separator();
                bool expanded = DrawEditorTreeNode(Localization.DisplayLabel(TimelinePanel.GetCopyConstraintLabel(constraint.Type)),
                    ImGuiTreeNodeFlags.DefaultOpen);
                if (DrawEditorRemoveButton("remove")) removeIndex = i;
                if (expanded)
                {
                    void Changed(string channel, bool recapture = false)
                    {
                        // Settings are assigned first; the evaluated owner pose is unchanged until the next solver pass.
                        if (recapture && constraint.Type != CopyConstraintType.BendIk)
                            CaptureCopyConstraintOffset(owner, constraint, prefix);
                        Timeline?.RecordAutoKeyframe(owner, $"{prefix}.{channel}");
                        ProjectManager.Instance.SetDirty(true);
                    }
                    bool enabled = constraint.Enabled;
                    if (ImGui.Checkbox(Localization.DisplayLabel("Enabled"), ref enabled))
                    {
                        constraint.Enabled = enabled;
                        Changed("enabled", enabled);
                    }
                    RegisterPropertyContext($"{prefix}.enabled");
                    var target = objects.FirstOrDefault(obj => obj.ObjectId == constraint.TargetObjectId);
                    string preview = string.IsNullOrEmpty(constraint.TargetObjectId) ? Localization.T("text.common.none")
                        : target?.Name ?? Localization.DisplayText("Missing object");
                    if (ImGui.BeginCombo(Localization.DisplayLabel("Target Object"), preview))
                    {
                        if (ImGui.Selectable(Localization.Label("text.common.none", "None"), string.IsNullOrEmpty(constraint.TargetObjectId)))
                        {
                            constraint.TargetObjectId = "";
                            Changed("target");
                        }
                        foreach (var candidate in objects)
                        {
                            if (constraint.Type == CopyConstraintType.Bend && candidate is not MiBoneSceneObject { BendParameters: not null })
                                continue;
                            if (ImGui.Selectable($"{candidate.Name}##{candidate.ObjectId}", candidate.ObjectId == constraint.TargetObjectId))
                            {
                                constraint.TargetObjectId = candidate.ObjectId;
                                Changed("target", true);
                            }
                        }
                        ImGui.EndCombo();
                    }
                    RegisterPropertyContext($"{prefix}.target");
                    target = objects.FirstOrDefault(obj => obj.ObjectId == constraint.TargetObjectId);
                    if (constraint.Type is not (CopyConstraintType.Scale or CopyConstraintType.Bend or CopyConstraintType.BendIk or CopyConstraintType.LookAt) &&
                        target is MiBoneSceneObject)
                    {
                        bool bentHalf = constraint.BentHalf;
                        if (ImGui.Checkbox(Localization.DisplayLabel("Bent Half"), ref bentHalf))
                        {
                            constraint.BentHalf = bentHalf;
                            Changed("bent_half", true);
                        }
                        RegisterPropertyContext($"{prefix}.bent_half");
                    }
                    if (constraint.Type == CopyConstraintType.Position)
                    {
                        bool rotate = constraint.Rotate;
                        if (ImGui.Checkbox(Localization.DisplayLabel("Rotate"), ref rotate))
                        {
                            constraint.Rotate = rotate;
                            Changed("rotate", true);
                        }
                        RegisterPropertyContext($"{prefix}.rotate");
                    }
                    if (constraint.Type is CopyConstraintType.RotationToBend or CopyConstraintType.BendIk)
                    {
                        string[] axes = ["X", "Y", "Z"];
                        for (int axis = 0; axis < 3; axis++)
                        {
                            ImGui.PushID(axis);
                            string component = axes[axis].ToLowerInvariant();
                            bool supported = owner is MiBoneSceneObject { BendParameters: { } bp } &&
                                (axis == 0 ? bp.AxisX : axis == 1 ? bp.AxisY : bp.AxisZ);
                            bool active = constraint.IsBendAxisEnabled(axis);
                            ImGui.BeginDisabled(!supported);
                            if (ImGui.Checkbox(Localization.DisplayLabel($"Bend {axes[axis]}"), ref active))
                            {
                                constraint.SetBendAxisEnabled(axis, active);
                                Changed($"axis.{component}");
                            }
                            RegisterPropertyContext($"{prefix}.axis.{component}");
                            ImGui.EndDisabled();
                            if (active && supported && constraint.Type == CopyConstraintType.RotationToBend)
                            {
                                ImGui.Indent();
                                int sourceAxis = constraint.GetSourceRotationAxis(axis);
                                if (ImGui.Combo(Localization.DisplayLabel("Source Rotation Axis"), ref sourceAxis, axes, axes.Length))
                                {
                                    if (axis == 0) constraint.SourceRotationAxisX = sourceAxis;
                                    else if (axis == 1) constraint.SourceRotationAxisY = sourceAxis;
                                    else constraint.SourceRotationAxisZ = sourceAxis;
                                    Changed($"source_rotation_axis.{component}");
                                }
                                RegisterPropertyContext($"{prefix}.source_rotation_axis.{component}");
                                float bendOffset = constraint.Offset[axis];
                                if (PropertyDragFloat(Localization.DisplayLabel("Offset (degrees)"), ref bendOffset, 0.1f))
                                {
                                    vec3 offset = constraint.Offset;
                                    offset[axis] = bendOffset;
                                    constraint.Offset = offset;
                                    Changed($"offset.{component}");
                                }
                                RegisterPropertyContext($"{prefix}.offset.{component}");
                                ImGui.Unindent();
                            }
                            ImGui.PopID();
                        }
                        if (constraint.Type == CopyConstraintType.RotationToBend)
                        {
                            float multiplier = constraint.RotationMultiplier;
                            if (PropertyDragFloat(Localization.DisplayLabel("Rotation Multiplier"), ref multiplier, 0.01f))
                            {
                                constraint.RotationMultiplier = multiplier;
                                Changed("rotation_multiplier");
                            }
                            RegisterPropertyContext($"{prefix}.rotation_multiplier");
                            UiText.Wrapped(Localization.DisplayText("Uses target world rotation. A negative multiplier reverses the bend."));
                        }
                    }
                    else
                    {
                        float factor = constraint.Type == CopyConstraintType.Position ? 16f
                            : constraint.Type is CopyConstraintType.Rotation or CopyConstraintType.LookAt ? 180f / MathF.PI : 1f;
                        var offset = new Vector3(constraint.Offset.x, constraint.Offset.y, constraint.Offset.z) * factor;
                        string offsetLabel = constraint.Type == CopyConstraintType.Position ? "Offset (pixels)"
                            : constraint.Type is CopyConstraintType.Rotation or CopyConstraintType.Bend or CopyConstraintType.LookAt ? "Offset (degrees)" : "Offset";
                        if (PropertyDragFloat3(Localization.DisplayLabel(offsetLabel), ref offset, 0.1f))
                        {
                            constraint.Offset = new vec3(offset.X, offset.Y, offset.Z) / factor;
                            foreach (string axis in new[] { "x", "y", "z" }) Changed($"offset.{axis}");
                        }
                        RegisterPropertyContext($"{prefix}.offset.x", $"{prefix}.offset.y", $"{prefix}.offset.z");
                        for (int axis = 0; axis < 3 && constraint.Type != CopyConstraintType.LookAt; axis++)
                        {
                            ImGui.PushID(axis);
                            string component = axis == 0 ? "x" : axis == 1 ? "y" : "z";
                            bool active = axis == 0 ? constraint.AxisX : axis == 1 ? constraint.AxisY : constraint.AxisZ;
                            bool supported = constraint.Type != CopyConstraintType.Bend ||
                                owner is MiBoneSceneObject { BendParameters: { } bp } && (axis == 0 ? bp.AxisX : axis == 1 ? bp.AxisY : bp.AxisZ);
                            ImGui.BeginDisabled(!supported);
                            if (ImGui.Checkbox(Localization.DisplayLabel(axis == 0 ? "Axis X" : axis == 1 ? "Axis Y" : "Axis Z"), ref active))
                            {
                                if (axis == 0) constraint.AxisX = active;
                                else if (axis == 1) constraint.AxisY = active;
                                else constraint.AxisZ = active;
                                Changed($"axis.{component}");
                            }
                            RegisterPropertyContext($"{prefix}.axis.{component}");
                            ImGui.SameLine();
                            ImGui.BeginDisabled(!active);
                            int sourceAxis = constraint.GetSourceAxis(axis);
                            string[] axes = ["X", "Y", "Z"];
                            if (ImGui.Combo(Localization.DisplayLabel("Source Axis"), ref sourceAxis, axes, axes.Length))
                            {
                                if (axis == 0) constraint.SourceAxisX = sourceAxis;
                                else if (axis == 1) constraint.SourceAxisY = sourceAxis;
                                else constraint.SourceAxisZ = sourceAxis;
                                Changed($"source_axis.{component}");
                            }
                            RegisterPropertyContext($"{prefix}.source_axis.{component}");
                            ImGui.EndDisabled();
                            ImGui.EndDisabled();
                            ImGui.PopID();
                        }
                    }
                    float blendFactor = constraint.Type is CopyConstraintType.LookAt or CopyConstraintType.BendIk ? 100f : 1f;
                    float blend = constraint.Blend * blendFactor;
                    string blendLabel = constraint.Type == CopyConstraintType.BendIk
                        ? Localization.Label("text.panel.properties.ik_influence", "Influence")
                        : Localization.DisplayLabel("Blend");
                    if (ImGui.SliderFloat(blendLabel,
                            ref blend, 0f, blendFactor))
                    {
                        constraint.Blend = constraint.Type is CopyConstraintType.LookAt or CopyConstraintType.BendIk
                            ? Math.Clamp(blend / blendFactor, 0f, 1f) : blend;
                        Changed("blend");
                    }
                    RegisterPropertyContext($"{prefix}.blend");
                    if (string.IsNullOrEmpty(constraint.TargetObjectId))
                        UiText.Disabled(Localization.T("text.panel.properties.copy_select_target"));
                    else if (target == null)
                        UiText.Wrapped(Localization.T("text.panel.properties.copy_invalid_target"));
                    ImGui.TreePop();
                }
                ImGui.PopID();
            }
        if (removeIndex >= 0)
        {
            owner.CopyConstraints.RemoveAt(removeIndex);
            var shiftedTracks = owner.Keyframes.Where(pair => pair.Key.StartsWith("copy_constraint.", StringComparison.Ordinal))
                .Select(pair => (pair.Key, pair.Value, Parts: pair.Key.Split('.')))
                .Where(track => track.Parts.Length >= 3 && int.TryParse(track.Parts[1], out int index) && index >= removeIndex).ToArray();
            foreach (var track in shiftedTracks) owner.Keyframes.Remove(track.Key);
            foreach (var track in shiftedTracks)
            {
                int index = int.Parse(track.Parts[1], CultureInfo.InvariantCulture);
                if (index > removeIndex)
                    owner.Keyframes[$"copy_constraint.{index - 1}.{string.Join('.', track.Parts.Skip(2))}"] = track.Value;
            }
            Timeline?.RefreshFromScene();
            ProjectManager.Instance.SetDirty(true);
        }
        if (visible && owner is BoneSceneObject constraintBone && constraintBone.Constraints.Count > 0)
        {
            if (owner.CopyConstraints.Count > 0) ImGui.Separator();
            DrawBoneConstraints(constraintBone);
        }
        ImGui.EndChild();
        ImGui.PopStyleVar(2);
        ImGui.PopID();
    }

    private void DrawBoneConstraints(BoneSceneObject bone)
    {
        ImGui.PushID("boneConstraints");
        int removeIndex = -1;
        {
            var objects = new List<SceneObject>();
            void Collect(SceneObject obj)
            {
                objects.Add(obj);
                foreach (var child in obj.Children) Collect(child);
            }
            if (Viewport != null)
                foreach (var root in Viewport.SceneObjects) Collect(root);

            for (int i = 0; i < bone.Constraints.Count; i++)
            {
                var constraint = bone.Constraints[i];
                ImGui.PushID(i);
                if (i > 0) ImGui.Separator();
                bool expanded = DrawEditorTreeNode(Localization.DisplayLabel("Inverse Kinematics##constraint"),
                    ImGuiTreeNodeFlags.DefaultOpen);
                if (DrawEditorRemoveButton("remove")) removeIndex = i;
                if (expanded)
                {
                    bool enabled = constraint.Enabled;
                    bool changed = ImGui.Checkbox(Localization.DisplayLabel("Enabled"), ref enabled);
                    constraint.Enabled = enabled;
                    if (changed) Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.enabled");
                    RegisterPropertyContext($"constraint.{i}.ik.enabled");
                    var ik = constraint.InverseKinematics;
                    var chain = new List<BoneSceneObject>();
                    for (SceneObject? current = bone; current is BoneSceneObject chainBone && chain.Count < Math.Clamp(ik.ChainLength, 1, 256); current = current.Parent)
                        chain.Add(chainBone);

                    bool IsDrivenObject(SceneObject candidate)
                    {
                        for (SceneObject? current = candidate; current != null; current = current.Parent)
                            if (current is BoneSceneObject currentBone && chain.Contains(currentBone)) return true;
                        return false;
                    }

                    bool ObjectSelector(string label, ref string objectId)
                    {
                        string selectedId = objectId;
                        string preview = string.IsNullOrEmpty(selectedId) ? Localization.T("text.common.none") :
                            objects.FirstOrDefault(obj => obj.ObjectId == selectedId)?.Name ?? Localization.DisplayText("Missing object");
                        bool selectionChanged = false;
                        if (ImGui.BeginCombo(Localization.DisplayLabel(label), preview))
                        {
                            if (ImGui.Selectable(Localization.Label("text.common.none", "None"), string.IsNullOrEmpty(selectedId)))
                            {
                                objectId = "";
                                selectionChanged = true;
                            }
                            foreach (var candidate in objects)
                            {
                                if (IsDrivenObject(candidate)) continue;
                                if (ImGui.Selectable($"{candidate.Name}##{candidate.ObjectId}", candidate.ObjectId == selectedId))
                                {
                                    objectId = candidate.ObjectId;
                                    selectionChanged = true;
                                }
                            }
                            ImGui.EndCombo();
                        }
                        return selectionChanged;
                    }

                    string targetId = ik.TargetObjectId;
                    string poleId = ik.PoleObjectId;
                    if (ObjectSelector("Target Object", ref targetId))
                    {
                        ik.TargetObjectId = targetId;
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.target");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.target");
                    if (ObjectSelector("Pole Object", ref poleId))
                    {
                        ik.PoleObjectId = poleId;
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.pole");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.pole");
                    bool lockOrientation = ik.LockOrientation;
                    if (ImGui.Checkbox(Localization.DisplayLabel("Lock Orientation"), ref lockOrientation))
                    {
                        ik.LockOrientation = lockOrientation;
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.lock_orientation");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.lock_orientation");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Localization.T("text.panel.properties.ik_lock_orientation_tooltip"));
                    int chainLength = ik.ChainLength;
                    if (ImGui.InputInt(Localization.DisplayLabel("Chain Length"), ref chainLength))
                    {
                        ik.ChainLength = Math.Clamp(chainLength, 1, 256);
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.chain_length");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.chain_length");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Localization.T("text.panel.properties.ik_chain_length_tooltip"));
                    float influence = ik.Influence;
                    if (ImGui.SliderFloat(Localization.DisplayLabel("Influence"), ref influence, 0f, 1f))
                    {
                        ik.Influence = influence;
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.influence");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.influence");
                    float poleAngle = ik.PoleAngle;
                    if (PropertyDragFloat(Localization.DisplayLabel("Pole Angle"), ref poleAngle, 0.5f, -360f, 360f, Localization.T("text.panel.properties.ik_angle_format")))
                    {
                        ik.PoleAngle = poleAngle;
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.pole_angle");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.pole_angle");
                    int iterations = ik.Iterations;
                    if (ImGui.InputInt(Localization.DisplayLabel("Iterations"), ref iterations))
                    {
                        ik.Iterations = Math.Clamp(iterations, 1, 256);
                        Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.iterations");
                        changed = true;
                    }
                    RegisterPropertyContext($"constraint.{i}.ik.iterations");
                    UiText.Disabled(Localization.DisplayText("Chain Participation"));
                    for (int depth = 0; depth < chain.Count; depth++)
                    {
                        var chainBone = chain[depth];
                        ImGui.PushID(chainBone.ObjectId);
                        UiText.Wrapped(chainBone.Name);
                        var participation = ik.Bones.FirstOrDefault(entry => entry.BoneObjectId == chainBone.ObjectId);
                        bool rotate = participation?.AllowRotation ?? true;
                        bool bend = participation?.AllowBend ?? true;
                        bool rotationChanged = ImGui.Checkbox(Localization.DisplayLabel("Rotate"), ref rotate);
                        RegisterPropertyContext($"constraint.{i}.ik.bone.{depth}.rotate");
                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip(Localization.T("text.panel.properties.ik_rotate_tooltip"));
                        bool bendChanged = false;
                        if (chainBone is MiBoneSceneObject miBone && miBone.BendParameters.HasValue)
                        {
                            ImGui.SameLine();
                            bendChanged = ImGui.Checkbox(Localization.DisplayLabel("Bend"), ref bend);
                            RegisterPropertyContext($"constraint.{i}.ik.bone.{depth}.bend");
                        }
                        if (rotationChanged || bendChanged)
                        {
                            if (participation == null)
                            {
                                participation = new IkBoneSettings { BoneObjectId = chainBone.ObjectId };
                                ik.Bones.Add(participation);
                            }
                            participation.AllowRotation = rotate;
                            participation.AllowBend = bend;
                            if (rotationChanged) Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.bone.{depth}.rotate");
                            if (bendChanged) Timeline?.RecordAutoKeyframe(bone, $"constraint.{i}.ik.bone.{depth}.bend");
                            changed = true;
                        }
                        ImGui.PopID();
                    }
                    if (string.IsNullOrEmpty(ik.TargetObjectId))
                        UiText.Disabled(Localization.T("text.panel.properties.ik_select_target"));
                    else if (objects.FirstOrDefault(obj => obj.ObjectId == ik.TargetObjectId) is not { } target || IsDrivenObject(target))
                        UiText.Wrapped(Localization.T("text.panel.properties.ik_invalid_target"));
                    if (changed) ProjectManager.Instance.SetDirty(true);
                    ImGui.TreePop();
                }
                ImGui.PopID();
            }
            if (bone.Constraints.Count > 0)
            {
                ImGui.Separator();
                bool customEnd = bone.EndOffset.HasValue;
                if (ImGui.Checkbox(Localization.DisplayLabel("Custom Bone End"), ref customEnd))
                {
                    bone.EndOffset = customEnd ? new vec3(0f, 1f, 0f) : null;
                    Timeline?.RecordAutoKeyframe(bone, "bone.end_enabled");
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterPropertyContext("bone.end_enabled");
                if (bone.EndOffset is vec3 end)
                {
                    var value = new Vector3(end.x, end.y, end.z) * 16f;
                    if (PropertyDragFloat3(Localization.DisplayLabel("End Offset"), ref value, 0.1f))
                    {
                        bone.EndOffset = new vec3(value.X, value.Y, value.Z) / 16f;
                        foreach (string axis in new[] { "x", "y", "z" })
                            Timeline?.RecordAutoKeyframe(bone, $"bone.end.{axis}");
                        ProjectManager.Instance.SetDirty(true);
                    }
                    RegisterPropertyContext("bone.end.x", "bone.end.y", "bone.end.z");
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Localization.T("text.panel.properties.ik_end_offset_tooltip"));
            }
        }
        if (removeIndex >= 0)
        {
            bone.Constraints.RemoveAt(removeIndex);
            var shiftedTracks = bone.Keyframes.Where(pair => pair.Key.StartsWith("constraint.", StringComparison.Ordinal))
                .Select(pair => (pair.Key, pair.Value, Parts: pair.Key.Split('.')))
                .Where(track => track.Parts.Length >= 3 && int.TryParse(track.Parts[1], out int index) && index >= removeIndex)
                .ToArray();
            foreach (var track in shiftedTracks)
                bone.Keyframes.Remove(track.Key);
            foreach (var track in shiftedTracks)
            {
                int index = int.Parse(track.Parts[1], CultureInfo.InvariantCulture);
                if (index > removeIndex)
                    bone.Keyframes[$"constraint.{index - 1}.{string.Join('.', track.Parts.Skip(2))}"] = track.Value;
            }
            Timeline?.RefreshFromScene();
            ProjectManager.Instance.SetDirty(true);
        }
        ImGui.PopID();
    }

    private void RemoveSceneObjectsFromLibrary(string libraryEntryId)
    {
        if (Viewport == null || string.IsNullOrWhiteSpace(libraryEntryId))
            return;

        foreach (var root in Viewport.SceneObjects.ToList())
        {
            if (string.Equals(root.LibrarySourceId, libraryEntryId, StringComparison.OrdinalIgnoreCase))
            {
                DeleteSceneObjectRecursive(root);
                continue;
            }

            RemoveSceneObjectsFromLibraryRecursive(root, libraryEntryId);
        }
    }

    private void RemoveSceneObjectsFromLibraryRecursive(SceneObject parent, string libraryEntryId)
    {
        foreach (var child in parent.Children.ToList())
        {
            if (string.Equals(child.LibrarySourceId, libraryEntryId, StringComparison.OrdinalIgnoreCase))
            {
                DeleteSceneObjectRecursive(child);
                continue;
            }

            RemoveSceneObjectsFromLibraryRecursive(child, libraryEntryId);
        }
    }

    private void DeleteSceneObjectRecursive(SceneObject obj)
    {
        foreach (var child in obj.Children.ToList())
            DeleteSceneObjectRecursive(child);

        SelectionManager.Instance?.DeselectObject(obj);
        if (obj.Parent != null)
            obj.Parent.RemoveChild(obj);
        else
            Viewport?.SceneObjects.Remove(obj);
    }

    private static string EnsureUniqueLibraryName(IReadOnlyCollection<ProjectSceneObjectEntry> library, string desiredName)
    {
        string baseName = string.IsNullOrWhiteSpace(desiredName) ? "Object Copy" : desiredName.Trim();
        var used = new HashSet<string>(
            library.Select(entry => string.IsNullOrWhiteSpace(entry.Name) ? "" : entry.Name.Trim()),
            StringComparer.OrdinalIgnoreCase);

        if (!used.Contains(baseName))
            return baseName;

        int suffix = 2;
        while (used.Contains($"{baseName} {suffix}"))
            suffix++;

        return $"{baseName} {suffix}";
    }

    private static string GetBackgroundImageLabel(string backgroundImagePath)
    {
        return string.IsNullOrWhiteSpace(backgroundImagePath) ||
               string.Equals(backgroundImagePath, NoImageSelected, StringComparison.OrdinalIgnoreCase)
            ? NoImageSelected
            : Path.GetFileName(backgroundImagePath);
    }

    private void ImportBackgroundImageFromDialog()
    {
        if (!ProjectManager.Instance.HasProject)
            return;
        RequestTextureImport(path => AssignBackgroundTexture(path, sky: false));
    }

    private string ResolveAlbedoTexturePathForProject(string sourcePath)
    {
        string fullSourcePath = Path.GetFullPath(sourcePath);
        if (!ProjectManager.Instance.HasProject)
            return fullSourcePath;
        if (TextureSheetPicker.IsGeneratedTile(fullSourcePath))
            return fullSourcePath;

        try
        {
            var existing = ProjectManager.Instance.GetProjectAssets().FirstOrDefault(a =>
                a.AssetType == ProjectAssetType.Image &&
                ProjectManager.Instance.AssetMatchesPath(a, fullSourcePath));

            var asset = existing ?? ProjectManager.Instance.AddAsset(fullSourcePath, ProjectAssetType.Image);
            return ProjectManager.Instance.GetAssetFullPath(asset);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not register albedo texture in project assets: {ex.Message}");
            return fullSourcePath;
        }
    }
    
    // ── Selection callback ────────────────────────────────────────────────────

    private void OnSelectionChanged()
    {
        _nameEditor.Commit();
        _pbrImportError = "";
        var sel = SelectionManager.Instance?.SelectedObjects;
        _currentObject = (sel != null && sel.Count > 0) ? sel[0] : null;
        
        // If object has a stored albedo texture path but hasn't loaded the texture yet, load it now
        if (_currentObject != null && 
            !string.IsNullOrEmpty(_currentObject.AlbedoTexturePath) &&
            SupportsAlbedoTexture(_currentObject))
        {
            // Check if any mesh already has the texture loaded
            bool hasTexture = _currentObject.Visuals.Any(mesh => mesh.TextureId != 0);

            // If not loaded, load it from the stored path
            if (!hasTexture)
            {
                string fullPath = ProjectManager.Instance.ResolveAssetPath(_currentObject.AlbedoTexturePath);
                if (File.Exists(fullPath))
                {
                    OnLoadAlbedoTextureForObject(_currentObject, fullPath);
                }
            }
        }
    }

    /// <summary>
    /// Reapplies authored albedo overrides after source models have been loaded.
    /// </summary>
    public void LoadPendingAlbedoTextures(IEnumerable<SceneObject> sceneObjects)
    {
        if (Gl == null) return;

        foreach (var root in sceneObjects)
            LoadPendingAlbedoTexturesRecursive(root);
    }

    private void LoadPendingAlbedoTexturesRecursive(SceneObject obj)
    {
        if (obj == null) return;

        if (SupportsAlbedoTexture(obj) &&
            !string.IsNullOrEmpty(obj.AlbedoTexturePath) && string.IsNullOrEmpty(obj.CameraTextureObjectId))
        {
            string fullPath = ProjectManager.Instance.ResolveAssetPath(obj.AlbedoTexturePath);
            if (File.Exists(fullPath))
                OnLoadAlbedoTextureForObject(obj, fullPath);
        }

        foreach (var child in obj.Children)
            LoadPendingAlbedoTexturesRecursive(child);
    }
    
    public override void Render()
    {
        ApplyBackgroundAnimation(Timeline?.CurrentFrame ?? 0);
        if (ImGui.Begin(Localization.Label("text.common.properties", "Properties"),
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (ImGui.BeginTabBar("PropertiesTabs"))
            {
                RenderProjectTab();
                RenderObjectTab();
                ImGui.EndTabBar();
            }
            
            ProcessPropertyContextRequest();
            RenderPropertyContextMenu();
        }
        _nameEditor.CommitIfHidden();
        _textureImport.Render(Gl);
        ImGui.End();
        RenderShaderGraphEditor();
    }
    
    private void RenderProjectTab()
    {
        if (!ImGui.BeginTabItem(Localization.Label("text.panel.properties.project", "Project"))) return;

        if (ImGui.BeginChild("##ProjectProperties", Vector2.Zero, ImGuiChildFlags.AlwaysUseWindowPadding))
            RenderProjectProperties();
        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private void DrawProjectResolutionControls()
    {
        int selectedPreset = -1;
        if (!string.Equals(_renderResolutionPreset, "Custom", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < ResolutionPresets.Length; i++)
            {
                if (ResolutionPresets[i].Width == _resolutionWidth && ResolutionPresets[i].Height == _resolutionHeight)
                {
                    selectedPreset = i;
                    break;
                }
            }
        }

        ImGui.TextUnformatted(Localization.T("text.panel.properties.resolution"));
        string preview = selectedPreset >= 0
            ? $"{Localization.DisplayText(ResolutionPresets[selectedPreset].Name)} ({_resolutionWidth} x {_resolutionHeight})"
            : $"{Localization.T("text.common.custom")} ({_resolutionWidth} x {_resolutionHeight})";
        bool changed = false;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##ProjectResolutionPreset", preview))
        {
            for (int i = 0; i < ResolutionPresets.Length; i++)
            {
                var preset = ResolutionPresets[i];
                bool selected = selectedPreset == i;
                if (ImGui.Selectable($"{Localization.DisplayText(preset.Name)} ({preset.Width} x {preset.Height})", selected))
                {
                    selectedPreset = i;
                    _resolutionWidth = preset.Width;
                    _resolutionHeight = preset.Height;
                    _renderResolutionPreset = preset.Name;
                    changed = true;
                }
                if (selected) ImGui.SetItemDefaultFocus();
            }
            if (ImGui.Selectable(Localization.Label("text.common.custom", "Custom"), selectedPreset < 0))
            {
                selectedPreset = -1;
                _renderResolutionPreset = "Custom";
                changed = true;
            }
            if (selectedPreset < 0) ImGui.SetItemDefaultFocus();
            ImGui.EndCombo();
        }

        if (selectedPreset < 0)
        {
            ImGui.SetNextItemWidth(80f * UiTheme.Scale);
            changed |= InputIntEditor("##ResWidth", ref _resolutionWidth, 1, 10, 1, int.MaxValue);
            RegisterProjectPropertyContext(nameof(_resolutionWidth), 1, int.MaxValue);
            ImGui.SameLine();
            ImGui.TextUnformatted(" x ");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(80f * UiTheme.Scale);
            changed |= InputIntEditor("##ResHeight", ref _resolutionHeight, 1, 10, 1, int.MaxValue);
            RegisterProjectPropertyContext(nameof(_resolutionHeight), 1, int.MaxValue);
            if (changed) _renderResolutionPreset = "Custom";
        }

        if (changed)
        {
            var projectManager = ProjectManager.Instance;
            WriteProjectSettingsToManifest(projectManager.Manifest);
            projectManager.SetDirty(true);
        }
    }

    private void RenderProjectProperties()
    {
        ImGui.TextUnformatted(Localization.T("text.panel.properties.project_properties"));
        ImGui.Separator();

        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.project_settings", "Project Settings"), ImGuiTreeNodeFlags.DefaultOpen))
        {
            var projectManager = ProjectManager.Instance;

            ImGui.TextUnformatted(Localization.T("text.panel.properties.project_name"));
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputText("##ProjectName", ref _projectName, 256))
            {
                WriteProjectSettingsToManifest(projectManager.Manifest);
                projectManager.SetDirty(true);
            }
            RegisterProjectPropertyContext(nameof(_projectName));

            ImGui.BeginDisabled(!projectManager.HasProject);
            if (ImGui.Button(Localization.Label("text.panel.properties.open_project_folder", "Open Project Folder")))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = projectManager.ProjectFolder,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Could not open project folder: {ex.Message}");
                }
            }
            ImGui.EndDisabled();

            ImGui.Spacing();
            DrawProjectResolutionControls();

            ImGui.Spacing();
            ImGui.TextUnformatted(Localization.T("text.panel.properties.framerate"));
            ImGui.SetNextItemWidth(80);
            bool frameRateChanged = InputIntEditor("##Framerate", ref _framerate, 1, 10, 1, 120);
            RegisterProjectPropertyContext(nameof(_framerate), 1, 120);
            ImGui.SameLine();
            ImGui.TextUnformatted(Localization.T("text.panel.properties.fps"));
            if (frameRateChanged)
            {
                _framerate = Math.Clamp(_framerate, 1, 120);
                Timeline?.SetFrameRate(_framerate);
                WriteProjectSettingsToManifest(projectManager.Manifest);
                projectManager.SetDirty(true);
            }

            ImGui.Spacing();
            ImGui.TextUnformatted(Localization.T("text.panel.properties.texture_animation_speed"));
            ImGui.SetNextItemWidth(80);
            bool textureFpsChanged = InputIntEditor("##TexAnimSpeed", ref TextureAnimationFps, 1, 10, 1, 120);
            RegisterProjectPropertyContext(nameof(TextureAnimationFps), 1, 240);
            ImGui.SameLine();
            ImGui.TextUnformatted(Localization.T("text.panel.properties.fps"));
            if (textureFpsChanged)
            {
                TextureAnimationFps = Math.Clamp(TextureAnimationFps, 1, 240);
                WriteProjectSettingsToManifest(projectManager.Manifest);
                projectManager.SetDirty(true);
            }

        }

        RenderBackgroundProperties();

        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.render_settings", "Render Settings")))
            RenderRenderSettings();

        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.performance", "Performance")))
            RenderPerformanceSettings();

        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.library", "Library")))
            RenderObjectLibrarySection(ProjectManager.Instance);

    }

    private void RenderBackgroundProperties()
    {
        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.background_settings", "Background Settings")))
        {
            if (BeginBackgroundSection("text.panel.properties.backdrop", "Backdrop"))
            {
                RenderBackgroundColorSettings();
                RenderBackgroundImageSettings();
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.sky_settings", "Sky Settings"))
            {
                RenderBackgroundSkySettings();
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.ground_biome", "Ground & Biome"))
            {
                RenderBackgroundBiomeSettings();
                RenderGroundFloorSettings();
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.lighting", "Lighting"))
            {
                RenderBackgroundLightingSettings();
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.fog", "Fog"))
            {
                RenderBackgroundFogSettings();
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.wind", "Wind"))
            {
                DrawWindSettings();
                ImGui.TreePop();
            }
        }
    }

    private static bool BeginBackgroundSection(string localizationKey, string label)
    {
        return ImGui.TreeNode(Localization.Label(localizationKey, label));
    }

    private void RenderBackgroundBiomeSettings()
    {
        RenderBiomeSettings();
        if (ImGui.Checkbox(Localization.Label("text.panel.properties.opaque_leaves", "Opaque leaves"), ref OpaqueLeaves))
        {
            ApplyBackgroundSettingsToViewport();
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterProjectPropertyContext(nameof(OpaqueLeaves));
    }

    private unsafe void RenderBackgroundSkySettings()
    {
        bool skyChanged = false;
        bool useSky = UseSky;
        if (ImGui.Checkbox(Localization.Label("text.panel.properties.sky_enabled", "Sky"), ref useSky)) { UseSky = useSky; skyChanged = true; }
        RegisterBackgroundKeyframeContext(nameof(UseSky));

        if (UseSky)
        {
            string skyLabel = SkyMode == "sphere" ? "Sky Sphere" : SkyMode == "box" ? "Skybox" : "Minecraft Sky";
            bool skyModeOpen = ImGui.BeginCombo(Localization.Label("text.panel.properties.sky_mode", "Sky Mode"), Localization.DisplayText(skyLabel));
            RegisterBackgroundKeyframeContext(nameof(SkyMode));
            if (skyModeOpen)
            {
                foreach (var (mode, label) in new[] { ("minecraft", "Minecraft Sky"), ("sphere", "Sky Sphere"), ("box", "Skybox") })
                    if (ImGui.Selectable(Localization.DisplayText(label), SkyMode == mode)) { SkyMode = mode; skyChanged = true; }
                ImGui.EndCombo();
            }
            if (SkyMode is "sphere" or "box")
            {
                skyChanged |= EnvironmentTextureSelector();
                fixed (float* rotation = SkyRotation)
                    skyChanged |= PropertyDragFloat3(Localization.Label("text.panel.properties.sky_rotation", "Sky Rotation (XYZ)"), rotation, 0.25f, -360f, 360f);
                RegisterBackgroundKeyframeContext(nameof(SkyRotation));
                if (SkyMode == "box")
                {
                    skyChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.skybox_mapped", "Mapped##skybox"), ref SkyboxMapped);
                    RegisterBackgroundKeyframeContext(nameof(SkyboxMapped));
                }
                UiText.Disabled(Localization.T(SkyMode == "sphere" ? "text.panel.properties.sky_sphere_help" : "text.panel.properties.skybox_help"));
                if (!string.IsNullOrEmpty(Viewport?.SkyTextureError))
                    ImGui.TextWrapped(Viewport.SkyTextureError);
            }
        }

        if (UseSky && SkyMode == "minecraft")
        {
            skyChanged |= ImGui.SliderFloat(Localization.Label("text.panel.properties.time", "Time"), ref SkyTime, 0f, 24f, "%.2f h");
            RegisterBackgroundKeyframeContext(nameof(SkyTime));

            if (BeginBackgroundSection("text.panel.properties.sky_colors", "Sky Colors"))
            {
                skyChanged |= SkyColorEditor("Horizon Day", SkyHorizonDay);
                skyChanged |= SkyColorEditor("Zenith Day", SkyZenithDay);
                skyChanged |= SkyColorEditor("Horizon Sunset", SkyHorizonSunset);
                skyChanged |= SkyColorEditor("Zenith Sunset", SkyZenithSunset);
                skyChanged |= SkyColorEditor("Night Horizon", SkyHorizonNight);
                skyChanged |= SkyColorEditor("Night Zenith", SkyZenithNight);
                bool twilight = Twilight;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.twilight", "Twilight"), ref twilight)) { Twilight = twilight; skyChanged = true; }
                RegisterBackgroundKeyframeContext(nameof(Twilight));
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.stars", "Stars"))
            {
                bool showStars = ShowStars;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.show_stars", "Show Stars##stars"), ref showStars)) { ShowStars = showStars; skyChanged = true; }
                RegisterBackgroundKeyframeContext(nameof(ShowStars));
                if (ShowStars)
                {
                    ImGui.Indent();
                    skyChanged |= InputFloatEditor("Density", ref StarDensity, 0.01f, 0f, 5f, "%.2f");
                    RegisterBackgroundKeyframeContext(nameof(StarDensity));
                    skyChanged |= InputFloatEditor("Brightness", ref StarBrightness, 0.01f, 0f, 5f, "%.2f");
                    RegisterBackgroundKeyframeContext(nameof(StarBrightness));
                    skyChanged |= InputFloatEditor("Twinkle Speed", ref StarTwinkleSpeed, 0.01f, 0f, 5f, "%.2f");
                    RegisterBackgroundKeyframeContext(nameof(StarTwinkleSpeed));
                    skyChanged |= SkyColorEditor("Star Color", StarColor);
                    ImGui.Unindent();
                }
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.sun_moon", "Sun & Moon"))
            {
                skyChanged |= SkyTextureSelector("Sun Texture", ref SunTexture, "sun.png");
                skyChanged |= SkyTextureSelector("Moon Texture", ref MoonTexture, "moon_phases.png");
                skyChanged |= ImGui.SliderInt(Localization.Label("text.panel.properties.moon_phase", "Moon Phase"), ref MoonPhase, 0, 7);
                RegisterBackgroundKeyframeContext(nameof(MoonPhase));
                skyChanged |= InputFloatEditor("Sun Size (degrees)", ref SunSize, 0.1f, 0.1f, 90f);
                RegisterBackgroundKeyframeContext(nameof(SunSize));
                fixed (float* value = SunAngle) skyChanged |= PropertyDragFloat3(Localization.Label("text.panel.properties.sun_angle_xyz", "Sun Angle (XYZ)"), value, 0.25f, -360f, 360f);
                RegisterBackgroundKeyframeContext(nameof(SunAngle));
                skyChanged |= InputFloatEditor("Moon Size (degrees)", ref MoonSize, 0.1f, 0.1f, 90f);
                RegisterBackgroundKeyframeContext(nameof(MoonSize));
                fixed (float* value = MoonAngle) skyChanged |= PropertyDragFloat3(Localization.Label("text.panel.properties.moon_angle_xyz", "Moon Angle (XYZ)"), value, 0.25f, -360f, 360f);
                RegisterBackgroundKeyframeContext(nameof(MoonAngle));
                skyChanged |= SkyColorEditor("Sun Fill Light", SunFillLightColor);
                skyChanged |= InputFloatEditor("Sun Fill Strength", ref SunFillLightStrength, 0.01f, 0f, 5f);
                RegisterBackgroundKeyframeContext(nameof(SunFillLightStrength));
                skyChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.sun_fill_casts_shadows", "Sun Fill Casts Shadows"), ref SunFillLightCastsShadows);
                RegisterBackgroundKeyframeContext(nameof(SunFillLightCastsShadows));
                skyChanged |= SkyColorEditor("Moon Fill Light", MoonFillLightColor);
                skyChanged |= InputFloatEditor("Moon Fill Strength", ref MoonFillLightStrength, 0.01f, 0f, 5f);
                RegisterBackgroundKeyframeContext(nameof(MoonFillLightStrength));
                skyChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.moon_fill_casts_shadows", "Moon Fill Casts Shadows"), ref MoonFillLightCastsShadows);
                RegisterBackgroundKeyframeContext(nameof(MoonFillLightCastsShadows));
                ImGui.TreePop();
            }

            if (BeginBackgroundSection("text.panel.properties.clouds", "Clouds"))
            {
                skyChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.show_clouds", "Show Clouds"), ref CloudsVisible);
                RegisterBackgroundKeyframeContext(nameof(CloudsVisible));
                skyChanged |= SkyColorEditor("Cloud Color", CloudColor);
                skyChanged |= SkyColorEditor("Night Cloud Color", NightCloudColor);
                skyChanged |= SkyTextureSelector("Cloud Texture", ref CloudTexture, "clouds.png");
                string cloudModeLabel = CloudRenderMode == "story" ? "Story Mode" : CloudRenderMode == "flat" ? "Flat" : "3D";
                bool cloudModeOpen = ImGui.BeginCombo(Localization.Label("text.panel.properties.cloud_rendering", "Cloud Rendering"), Localization.DisplayText(cloudModeLabel));
                RegisterBackgroundKeyframeContext(nameof(CloudRenderMode));
                if (cloudModeOpen)
                {
                    if (ImGui.Selectable(Localization.Label("text.panel.properties.3d", "3D"), CloudRenderMode == "3d")) { CloudRenderMode = "3d"; skyChanged = true; }
                    if (ImGui.Selectable(Localization.Label("text.panel.properties.story_mode", "Story Mode"), CloudRenderMode == "story")) { CloudRenderMode = "story"; skyChanged = true; }
                    if (ImGui.Selectable(Localization.Label("text.common.flat", "Flat"), CloudRenderMode == "flat")) { CloudRenderMode = "flat"; skyChanged = true; }
                    ImGui.EndCombo();
                }
                skyChanged |= InputFloatEditor("Cloud Speed", ref CloudSpeed, 1f, -10000f, 10000f, "%.0f px/s");
                RegisterBackgroundKeyframeContext(nameof(CloudSpeed));
                fixed (float* value = CloudOffset) skyChanged |= PropertyDragFloat2(Localization.Label("text.panel.properties.cloud_offset", "Cloud Offset"), value, 1f, -100000f, 100000f, "%.0f px");
                RegisterBackgroundKeyframeContext(nameof(CloudOffset));
                skyChanged |= InputFloatEditor("Cloud Height", ref CloudHeight, 1f, 0f, 100000f, "%.0f px");
                RegisterBackgroundKeyframeContext(nameof(CloudHeight));
                skyChanged |= InputFloatEditor("Cloud Block Size", ref CloudBlockSize, 1f, 1f, 100000f, "%.0f px");
                RegisterBackgroundKeyframeContext(nameof(CloudBlockSize));
                skyChanged |= InputFloatEditor("Cloud Thickness", ref CloudThickness, 1f, 1f, 100000f, "%.0f px");
                RegisterBackgroundKeyframeContext(nameof(CloudThickness));
                ImGui.TreePop();
            }
        }
        else if (!UseSky)
            UiText.Disabled(Localization.T("text.panel.properties.solid_background_color_is_active"));

        if (skyChanged)
        {
            Viewport?.ReloadSkyTextures();
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private void RenderBackgroundFogSettings()
    {
        ImGui.SeparatorText(Localization.T("text.panel.properties.fog"));
        bool fogChanged = ImGui.Checkbox(Localization.Label("text.panel.properties.enable_fog", "Enable Fog"), ref FogEnabled);
        RegisterProjectPropertyContext(nameof(FogEnabled));
        if (FogEnabled)
        {
            ImGui.Indent();
            fogChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.fog_the_sky", "Fog the Sky"), ref SkyFog);
            RegisterProjectPropertyContext(nameof(SkyFog));
            fogChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.custom_fog_color", "Custom Fog Color"), ref CustomFogColor);
            RegisterProjectPropertyContext(nameof(CustomFogColor));
            if (CustomFogColor) fogChanged |= SkyColorEditor("Fog Color", FogColor);
            fogChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.custom_object_fog_color", "Custom Object Fog Color"), ref CustomObjectFogColor);
            RegisterProjectPropertyContext(nameof(CustomObjectFogColor));
            if (CustomObjectFogColor) fogChanged |= SkyColorEditor("Object Fog Color", ObjectFogColor);
            fogChanged |= InputFloatEditor("Distance", ref FogDistance, 10f, 0f, 1000000f, "%.0f px");
            RegisterProjectPropertyContext(nameof(FogDistance), 0, 1000000);
            fogChanged |= InputFloatEditor("Fade Size", ref FogFadeSize, 10f, 1f, 1000000f, "%.0f px");
            RegisterProjectPropertyContext(nameof(FogFadeSize), 1, 1000000);
            fogChanged |= InputFloatEditor("Height", ref FogHeight, 10f, -1000000f, 1000000f, "%.0f px");
            RegisterProjectPropertyContext(nameof(FogHeight), -1000000, 1000000);
            fogChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.height_fog", "Height Fog"), ref HeightFog);
            RegisterProjectPropertyContext(nameof(HeightFog));
            if (HeightFog)
            {
                fogChanged |= ImGui.Checkbox(Localization.Label("text.panel.properties.custom_height_fog_color", "Custom Height Fog Color"), ref CustomHeightFogColor);
                RegisterProjectPropertyContext(nameof(CustomHeightFogColor));
                if (CustomHeightFogColor) fogChanged |= SkyColorEditor("Height Fog Color", HeightFogColor);
                fogChanged |= InputFloatEditor("Height Fog Size", ref HeightFogSize, 10f, 1f, 1000000f, "%.0f px");
                RegisterProjectPropertyContext(nameof(HeightFogSize), 1, 1000000);
                fogChanged |= InputFloatEditor("Height Fog Offset", ref HeightFogOffset, 10f, -1000000f, 1000000f, "%.0f px");
                RegisterProjectPropertyContext(nameof(HeightFogOffset), -1000000, 1000000);
            }
            ImGui.Unindent();
        }
        if (fogChanged)
        {
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private unsafe void RenderBackgroundColorSettings()
    {
        ImGui.Separator();
        ImGui.TextUnformatted(Localization.T("text.panel.properties.background_color"));
        ImGui.SetNextItemWidth(-1);
        fixed (byte* label = "##BackgroundColor"u8)
        fixed (float* bgColorPtr = BackgroundColor)
        {
            if (ImGui.ColorEdit4(label, bgColorPtr, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions))
            {
                WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
                ProjectManager.Instance.SetDirty(true);
            }
        }
        RegisterBackgroundKeyframeContext(nameof(BackgroundColor));

        ImGui.Spacing();
        ImGui.TextUnformatted(Localization.T("text.panel.properties.presets"));
        var presets = new (string name, float r, float g, float b, float a)[]
        {
            ("Dawn",    1f,          0.7f,        0.5f,  1f),
            ("Morning", 0.6f,        0.8f,        1f,    1f),
            ("Day",     0.5764706f,  0.5764706f,  1f,    1f),
            ("Sunset",  1f,          0.5f,        0.3f,  1f),
            ("Dusk",    0.3f,        0.4f,        0.7f,  1f),
            ("Night",   0.05f,       0.05f,       0.15f, 1f)
        };
        for (int i = 0; i < presets.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            if (ImGui.Button(Localization.DisplayLabel(presets[i].name)))
            {
                BackgroundColor[0] = presets[i].r;
                BackgroundColor[1] = presets[i].g;
                BackgroundColor[2] = presets[i].b;
                BackgroundColor[3] = presets[i].a;
                WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
                ProjectManager.Instance.SetDirty(true);
            }
        }
        ImGui.Spacing();
    }

    private void RenderGroundFloorSettings()
    {
        bool floorVisible = FloorVisible;
        if (ImGui.Checkbox(Localization.Label("text.panel.properties.show_floor", "Show Floor"), ref floorVisible))
        {
            FloorVisible = floorVisible;
            ApplyFloorSettingsToViewport();
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterBackgroundKeyframeContext(nameof(FloorVisible));

        if (FloorVisible)
        {
            bool floorChanged = false;
            string floorAtlasLabel = NormalizeFloorAtlas(FloorTextureAtlas) == "item" ? "Item Atlas" : "Block Atlas";
            bool floorAtlasOpen = ImGui.BeginCombo(Localization.Label("text.panel.properties.floor_atlas", "Floor Atlas"), Localization.DisplayText(floorAtlasLabel));
            RegisterBackgroundKeyframeContext(nameof(FloorTextureAtlas));
            if (floorAtlasOpen)
            {
                bool useBlock = NormalizeFloorAtlas(FloorTextureAtlas) == "block";
                if (ImGui.Selectable(Localization.Label("text.common.block_atlas", "Block Atlas"), useBlock))
                {
                    FloorTextureAtlas = "block";
                    floorChanged = true;
                }

                bool useItem = NormalizeFloorAtlas(FloorTextureAtlas) == "item";
                if (ImGui.Selectable(Localization.Label("text.common.item_atlas", "Item Atlas"), useItem))
                {
                    FloorTextureAtlas = "item";
                    floorChanged = true;
                }

                ImGui.EndCombo();
            }

            ImGui.TextUnformatted(Localization.T("text.panel.properties.floor_tile"));
            ImGui.SetNextItemWidth(-1);
            bool floorTileOpen = ImGui.BeginCombo("##FloorTile", FloorTileKey);
            RegisterBackgroundKeyframeContext(nameof(FloorTileKey));
            if (floorTileOpen)
            {
                foreach (string key in GetFloorAtlasKeys())
                {
                    bool selected = string.Equals(key, FloorTileKey, StringComparison.Ordinal);
                    if (ImGui.Selectable(key, selected))
                    {
                        FloorTileKey = key;
                        floorChanged = true;
                    }
                }
                ImGui.EndCombo();
            }

            if (floorChanged)
            {
                ApplyFloorSettingsToViewport();
                WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
                ProjectManager.Instance.SetDirty(true);
            }
        }
    }

    private void RenderBackgroundImageSettings()
    {
        ImGui.Spacing();
        bool backgroundChanged = false;
                
        var imageAssets = GetBackgroundImageAssets();
        string selectedImageLabel = GetBackgroundImageLabel(BackgroundImagePath);
        if (selectedImageLabel != NoImageSelected)
            selectedImageLabel = TextureSheetPicker.Label(BackgroundImagePath);
        ImGui.TextUnformatted(Localization.T("text.panel.properties.background_image"));
        ImGui.SetNextItemWidth(-1);
        bool backgroundImageOpen = ImGui.BeginCombo("##BackgroundImage", selectedImageLabel == NoImageSelected ? Localization.T("text.common.no_image_selected") : selectedImageLabel);
        RegisterBackgroundKeyframeContext(nameof(BackgroundImagePath));
        if (backgroundImageOpen)
        {
            bool noneSelected = string.Equals(BackgroundImagePath, NoImageSelected, StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable(Localization.Label("text.common.no_image_selected", "No image selected"), noneSelected))
            {
                BackgroundImagePath = NoImageSelected;
                backgroundChanged = true;
            }

            foreach (var asset in imageAssets)
            {
                string candidatePath = !string.IsNullOrWhiteSpace(asset.RelativePath)
                    ? asset.RelativePath
                    : asset.SourcePath;
                if (string.IsNullOrWhiteSpace(candidatePath))
                    continue;

                bool selected = string.Equals(candidatePath, BackgroundImagePath, StringComparison.OrdinalIgnoreCase);
                string optionLabel = string.IsNullOrWhiteSpace(asset.DisplayName)
                    ? Path.GetFileName(candidatePath)
                    : asset.DisplayName;

                if (ImGui.Selectable(optionLabel + "##" + candidatePath, selected))
                {
                    ApplySheetSelection(candidatePath, path => AssignBackgroundTexture(path, sky: false));
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.Button(Localization.Label("text.common.import", "Import##backgroundImport")))
            ImportBackgroundImageFromDialog();

        ImGui.SameLine();
        if (ImGui.Button(Localization.Label("text.common.clear", "Clear##backgroundClear")) && !string.Equals(BackgroundImagePath, NoImageSelected, StringComparison.OrdinalIgnoreCase))
        {
            BackgroundImagePath = NoImageSelected;
            backgroundChanged = true;
        }
        DrawTextureSheetPicker("BackgroundSheet", BackgroundImagePath, path => AssignBackgroundTexture(path, sky: false));

        string modeLabel = BackgroundRenderMode switch
        {
            BackgroundModeFit => "Fit",
            BackgroundModeOriginal => "Original",
            _ => "Stretch"
        };

        bool backgroundModeOpen = ImGui.BeginCombo(Localization.Label("text.panel.properties.background_mode", "Background Mode"), Localization.DisplayText(modeLabel));
        RegisterBackgroundKeyframeContext(nameof(BackgroundRenderMode));
        if (backgroundModeOpen)
        {
            bool isStretch = string.Equals(BackgroundRenderMode, BackgroundModeStretch, StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable(Localization.Label("text.panel.properties.stretch", "Stretch"), isStretch))
            {
                BackgroundRenderMode = BackgroundModeStretch;
                StretchBackground = true;
                backgroundChanged = true;
            }

            bool isFit = string.Equals(BackgroundRenderMode, BackgroundModeFit, StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable(Localization.Label("text.panel.properties.fit", "Fit"), isFit))
            {
                BackgroundRenderMode = BackgroundModeFit;
                StretchBackground = false;
                backgroundChanged = true;
            }

            bool isOriginal = string.Equals(BackgroundRenderMode, BackgroundModeOriginal, StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable(Localization.Label("text.panel.properties.original", "Original"), isOriginal))
            {
                BackgroundRenderMode = BackgroundModeOriginal;
                StretchBackground = false;
                backgroundChanged = true;
            }

            ImGui.EndCombo();
        }

        float backgroundScale = BackgroundScale;
        if (InputFloatEditor("Background Scale", ref backgroundScale, 0.01f, 0.01f, 20f))
        {
            BackgroundScale = Math.Clamp(backgroundScale, 0.01f, 20f);
            backgroundChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(BackgroundScale));

        float backgroundRotation = BackgroundRotationDegrees;
        if (InputFloatEditor("Background Rotation", ref backgroundRotation, 0.25f, -360f, 360f))
        {
            BackgroundRotationDegrees = Math.Clamp(backgroundRotation, -360f, 360f);
            backgroundChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(BackgroundRotationDegrees));

        float offsetX = BackgroundOffset[0];
        if (InputFloatEditor("Background Offset X", ref offsetX, 0.005f, -3f, 3f))
        {
            BackgroundOffset[0] = offsetX;
            backgroundChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(BackgroundOffset) + ".0");

        float offsetY = BackgroundOffset[1];
        if (InputFloatEditor("Background Offset Y", ref offsetY, 0.005f, -3f, 3f))
        {
            BackgroundOffset[1] = offsetY;
            backgroundChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(BackgroundOffset) + ".1");

        if (backgroundChanged)
        {
            ApplyBackgroundSettingsToViewport();
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private unsafe void RenderBackgroundLightingSettings()
    {
        ImGui.TextUnformatted(Localization.T("text.panel.properties.ambient_light"));
        bool ambientChanged = false;
        ImGui.SetNextItemWidth(-1);
        fixed (byte* ambientLabel = "##AmbientLightColor"u8)
        fixed (float* ambientColorPtr = AmbientLightColor)
        {
            if (ImGui.ColorEdit3(ambientLabel, ambientColorPtr, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions))
                ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(AmbientLightColor));

        float ambientStrength = AmbientLightStrength;
        ImGui.SetNextItemWidth(120f);
        if (InputFloatEditor("Ambient Strength", ref ambientStrength, 0.01f, 0f, 5f))
        {
            AmbientLightStrength = ambientStrength;
            ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(AmbientLightStrength));

        ImGui.Spacing();
        ImGui.TextUnformatted(Localization.T("text.panel.properties.night_ambient"));
        ImGui.SetNextItemWidth(-1);
        fixed (byte* nightAmbientLabel = "##NightAmbientLightColor"u8)
        fixed (float* nightAmbientColorPtr = NightAmbientLightColor)
        {
            if (ImGui.ColorEdit3(nightAmbientLabel, nightAmbientColorPtr, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions))
                ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(NightAmbientLightColor));

        float nightAmbientStrength = NightAmbientLightStrength;
        ImGui.SetNextItemWidth(120f);
        if (InputFloatEditor("Night Ambient Strength", ref nightAmbientStrength, 0.01f, 0f, 5f))
        {
            NightAmbientLightStrength = nightAmbientStrength;
            ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(NightAmbientLightStrength));

        ImGui.Spacing();
        ImGui.TextUnformatted(Localization.T("text.panel.properties.fill_light"));
        ImGui.SetNextItemWidth(-1);
        fixed (byte* fillLabel = "##FillLightColor"u8)
        fixed (float* fillColorPtr = FillLightColor)
        {
            if (ImGui.ColorEdit3(fillLabel, fillColorPtr, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions))
                ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(FillLightColor));

        float fillStrength = FillLightStrength;
        ImGui.SetNextItemWidth(120f);
        if (InputFloatEditor("Fill Strength", ref fillStrength, 0.01f, 0f, 5f))
        {
            FillLightStrength = fillStrength;
            ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(FillLightStrength));

        bool fillLightCastsShadows = FillLightCastsShadows;
        if (ImGui.Checkbox(Localization.Label("text.panel.properties.fill_light_casts_shadows", "Fill Light Casts Shadows"), ref fillLightCastsShadows))
        {
            FillLightCastsShadows = fillLightCastsShadows;
            ambientChanged = true;
        }
        RegisterBackgroundKeyframeContext(nameof(FillLightCastsShadows));

        if (ambientChanged)
        {
            ApplyAmbientSettingsToRenderer();
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private unsafe void RenderRenderSettings()
    {
        bool changed = false;

        // The renderer is an app preference, not a project setting, so it stays the same in every project.
        bool pathTracer = Viewport?.UseNuxTRenderer ?? false;
        bool nuxTAvailable = global::MineImatorSimplyRemade.core.ui.Panels.Viewport.IsNuxTAvailable;
        const string pathTracerKey = "text.panel.properties.nuxt.path_tracer";
        if (ImGui.BeginCombo(Localization.Label("text.panel.properties.nuxt.renderer", "Renderer##appRenderer"),
                pathTracer ? Localization.T(pathTracerKey) : "Lantern"))
        {
            if (ImGui.Selectable("Lantern", !pathTracer))
                Viewport?.SetNuxTRenderer(false);
            ImGui.BeginDisabled(!nuxTAvailable);
            if (ImGui.Selectable(Localization.Label(pathTracerKey, "NuxT Path Tracer"), pathTracer))
                Viewport?.SetNuxTRenderer(true);
            ImGui.EndDisabled();
            if (!nuxTAvailable && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(Localization.T("text.panel.properties.nuxt.unavailable"));
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            UiText.Tooltip(Localization.T("text.panel.properties.nuxt.renderer_tooltip"));

        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.transparent_background", "Transparent Background"), ref TransparentBackground);
        RegisterProjectPropertyContext(nameof(TransparentBackground));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Localization.T("text.panel.properties.transparent_background_tooltip"));

        if (!nuxTAvailable)
            UiText.Wrapped(Localization.T("text.panel.properties.nuxt.unavailable"));
        ImGui.BeginDisabled(!nuxTAvailable);
        if (ImGui.TreeNode(Localization.Label(pathTracerKey, "NuxT Path Tracer")))
        {
            UiText.Wrapped(Localization.T("text.panel.properties.nuxt.description"));
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.samples", "Samples##nuxt"), ref NuxTSamples, 1, 4096);
            RegisterProjectPropertyContext(nameof(NuxTSamples), 1, 4096);
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.nuxt.max_bounces", "Max bounces##nuxt"), ref NuxTMaxBounces, 0, 16);
            RegisterProjectPropertyContext(nameof(NuxTMaxBounces), 0, 16);
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.nuxt.render_scale", "Render scale##nuxt"), ref NuxTResolutionScale, 0.1f, 1f, "%.2f");
            RegisterProjectPropertyContext(nameof(NuxTResolutionScale), 0.1f, 1f);
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.nuxt.exposure", "Exposure##nuxt"), ref NuxTExposure, 0.05f, 8f, "%.2f");
            RegisterProjectPropertyContext(nameof(NuxTExposure), 0.05f, 8f);
            changed |= ImGui.InputInt(Localization.Label("text.panel.properties.nuxt.seed", "Seed##nuxt"), ref NuxTSeed);
            RegisterProjectPropertyContext(nameof(NuxTSeed));
            changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.nuxt.denoiser", "Denoiser (Intel Open Image Denoise)##nuxt"), ref NuxTDenoiserEnabled);
            RegisterProjectPropertyContext(nameof(NuxTDenoiserEnabled));
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.nuxt.denoiser_tooltip"));
            ImGui.SeparatorText(Localization.T("text.panel.properties.nuxt.fog_volumes"));
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.nuxt.fog_step_size", "Step size##nuxtFog"), ref NuxTVolumeStepSize, 0.02f, 2f, "%.2f blocks",
                ImGuiSliderFlags.Logarithmic | ImGuiSliderFlags.AlwaysClamp);
            RegisterProjectPropertyContext(nameof(NuxTVolumeStepSize), 0.02f, 2f);
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.nuxt.fog_step_size_tooltip"));
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.nuxt.fog_max_steps", "Max steps##nuxtFog"), ref NuxTVolumeMaxSteps, 8, 512);
            RegisterProjectPropertyContext(nameof(NuxTVolumeMaxSteps), 8, 512);
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.nuxt.fog_max_steps_tooltip"));
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.nuxt.fog_light_samples", "Light samples##nuxtFog"), ref NuxTVolumeLightSamples, 0, 32);
            RegisterProjectPropertyContext(nameof(NuxTVolumeLightSamples), 0, 32);
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.nuxt.fog_light_samples_tooltip"));
            changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.nuxt.fog_shadows", "Fog shadows##nuxtFog"), ref NuxTVolumeShadows);
            RegisterProjectPropertyContext(nameof(NuxTVolumeShadows));
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.nuxt.fog_shadows_tooltip"));
            ImGui.TreePop();
        }
        ImGui.EndDisabled();

        changed |= DrawWatermarkSettings();

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.reflections", "Reflections")))
        {
            changed |= PercentageSlider("Precision##reflections", ref ReflectionPrecision, 0f, 100f);
            RegisterProjectPropertyContext(nameof(ReflectionPrecision), 0f, 1f);
            changed |= PercentageSlider("Edge Fade Amount##reflections", ref ReflectionEdgeFade, 0f, 100f);
            RegisterProjectPropertyContext(nameof(ReflectionEdgeFade), 0f, 1f);
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.reflection_thickness", "Thickness##reflections"),
                ref ReflectionThickness, 0.01f, 4f, "%.2f blocks", ImGuiSliderFlags.Logarithmic | ImGuiSliderFlags.AlwaysClamp);
            RegisterProjectPropertyContext(nameof(ReflectionThickness), 0.01f, 4f);
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.reflection_thickness_tooltip"));
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.indirect_bounces", "Bounces##reflections"),
                ref ReflectionBounces, 1, MaxReflectionBounces, "%d", ImGuiSliderFlags.AlwaysClamp);
            RegisterProjectPropertyContext(nameof(ReflectionBounces), 1, MaxReflectionBounces);
            changed |= DrawRenderResolution(Localization.Label("text.panel.properties.indirect_resolution", "Resolution##reflections"),
                nameof(ReflectionResolutionDivisor), ref ReflectionResolutionDivisor);
            ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.water_material", "Water Material")))
        {
            changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.water_reflections", "Water Reflections"), ref WaterReflections);
            RegisterProjectPropertyContext(nameof(WaterReflections));
            if (WaterReflections)
            {
                changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.water_mimic_rtx", "Mimmic RTX"), ref WaterMimicRtx);
                RegisterProjectPropertyContext(nameof(WaterMimicRtx));
                if (WaterMimicRtx)
                {
                    string[] styles = [Localization.T("text.panel.properties.water_rtx_clear"),
                        Localization.T("text.panel.properties.water_rtx_tinted")];
                    changed |= ImGui.Combo(Localization.Label("text.panel.properties.water_rtx_style", "Water Style"),
                        ref WaterRtxStyle, styles, styles.Length);
                    RegisterProjectPropertyContext(nameof(WaterRtxStyle), 0, 1);
                }
                changed |= PercentageSlider(Localization.Label("text.panel.properties.water_roughness", "Roughness##water"), ref WaterRoughness, 0f, 100f);
                RegisterProjectPropertyContext(nameof(WaterRoughness), 0f, 1f);
                changed |= PercentageSlider(Localization.Label("text.panel.properties.water_wave_strength", "Wave Strength##water"), ref WaterWaveStrength, 0f, 100f);
                RegisterProjectPropertyContext(nameof(WaterWaveStrength), 0f, 1f);
                changed |= PercentageSlider(Localization.Label("text.panel.properties.water_wave_speed", "Wave Speed##water"), ref WaterWaveSpeed, 0f, 1000f);
                RegisterProjectPropertyContext(nameof(WaterWaveSpeed), 0f, 10f);
                changed |= PercentageSlider(Localization.Label("text.panel.properties.water_wave_scale", "Wave Scale##water"), ref WaterWaveScale, 1f, 1000f);
                RegisterProjectPropertyContext(nameof(WaterWaveScale), 0.01f, 10f);
                changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.water_wave_detail", "Wave Detail##water"),
                    ref WaterWaveDetail, 1, 8, "%d", ImGuiSliderFlags.AlwaysClamp);
                RegisterProjectPropertyContext(nameof(WaterWaveDetail), 1, 8);
            }
            ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.anti_aliasing", "Anti-Aliasing")))
        {
        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled##antiAliasing"), ref AntiAliasingEnabled);
        RegisterProjectPropertyContext(nameof(AntiAliasingEnabled));
        if (AntiAliasingEnabled)
        {
            ImGui.Indent();
            changed |= PercentageSlider("Subpixel Smoothing##antiAliasing", ref AntiAliasingSubpixel, 0f, 100f);
            RegisterProjectPropertyContext(nameof(AntiAliasingSubpixel), 0, 1);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Localization.T("text.panel.properties.anti_aliasing_subpixel_smoothing_tooltip"));
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.anti_aliasing_edge_threshold", "Edge Threshold##antiAliasing"), ref AntiAliasingEdgeThreshold, 0.03125f, 0.5f, "%.3f");
            RegisterProjectPropertyContext(nameof(AntiAliasingEdgeThreshold), 0.03125f, 0.5f);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Localization.T("text.panel.properties.anti_aliasing_edge_threshold_tooltip"));
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.anti_aliasing_minimum_threshold", "Minimum Threshold##antiAliasing"), ref AntiAliasingMinimumThreshold, 0.001f, 0.25f, "%.3f");
            RegisterProjectPropertyContext(nameof(AntiAliasingMinimumThreshold), 0.001f, 0.25f);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Localization.T("text.panel.properties.anti_aliasing_minimum_threshold_tooltip"));
            ImGui.TextWrapped(Localization.T("text.panel.properties.anti_aliasing_description"));
            ImGui.Unindent();
        }
        ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.ambient_occlusion", "Ambient Occlusion")))
        {
        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled##ambientOcclusion"), ref AmbientOcclusionEnabled);
        RegisterProjectPropertyContext(nameof(AmbientOcclusionEnabled));
        if (AmbientOcclusionEnabled)
        {
            ImGui.Indent();
            changed |= InputFloatEditor("Radius (px)", ref AmbientOcclusionRadius, 0.25f, 0f, 128f, "%.1f");
            RegisterProjectPropertyContext(nameof(AmbientOcclusionRadius), 0, 128);
            changed |= PercentageSlider("Strength##ao", ref AmbientOcclusionStrength, 0f, 200f);
            RegisterProjectPropertyContext(nameof(AmbientOcclusionStrength), 0, 2);
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.samples", "Samples##ao"), ref AmbientOcclusionSampleCount, 1, 128);
            RegisterProjectPropertyContext(nameof(AmbientOcclusionSampleCount), 1, 128);
            fixed (float* color = AmbientOcclusionColor)
                changed |= ImGui.ColorEdit3(Localization.Label("text.common.color", "Color##ao"), color, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions);
            RegisterProjectPropertyContext(nameof(AmbientOcclusionColor), 0, 1);
            if (ImGui.TreeNode("Advanced##ao"))
            {
                changed |= InputFloatEditor("Ratio##ao", ref AmbientOcclusionRatio, 0.001f, 0f, 1f, "%.3f");
                RegisterProjectPropertyContext(nameof(AmbientOcclusionRatio), 0, 1);
                changed |= InputFloatEditor("Ratio Balance##ao", ref AmbientOcclusionRatioBalance, 0.005f, 0f, 1f, "%.3f");
                RegisterProjectPropertyContext(nameof(AmbientOcclusionRatioBalance), 0, 1);
                ImGui.TreePop();
            }
            ImGui.Unindent();
        }
        ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.indirect_lighting", "Indirect Lighting")))
        {
        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled##indirectLighting"), ref IndirectLightingEnabled);
        RegisterProjectPropertyContext(nameof(IndirectLightingEnabled));
        if (IndirectLightingEnabled)
        {
            ImGui.Indent();

            string giModeLabel = string.Equals(GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase)
                ? "World Space (Experimental)"
                : "Screen Space";

            bool giModeOpen = ImGui.BeginCombo(Localization.Label("text.panel.properties.global_illumination", "Global Illumination"), Localization.DisplayText(giModeLabel));
            RegisterProjectPropertyContext(nameof(GlobalIlluminationMode));
            if (giModeOpen)
            {
                bool screenSelected = !string.Equals(GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(Localization.Label("text.panel.properties.screen_space", "Screen Space"), screenSelected))
                {
                    GlobalIlluminationMode = "screenspace";
                    changed = true;
                }

                bool worldSelected = string.Equals(GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(Localization.Label("text.panel.properties.world_space_experimental", "World Space (Experimental)"), worldSelected))
                {
                    GlobalIlluminationMode = "world";
                    changed = true;
                }
                ImGui.EndCombo();
            }

            if (!string.Equals(GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase))
            {
                changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.indirect_bounces", "Bounces##indirect"),
                    ref IndirectLightingBounces, 1, MaxIndirectLightingBounces);
                RegisterProjectPropertyContext(nameof(IndirectLightingBounces), 1, MaxIndirectLightingBounces);

                changed |= DrawRenderResolution(Localization.Label("text.panel.properties.indirect_resolution", "Resolution##indirect"),
                    nameof(IndirectLightingResolutionDivisor), ref IndirectLightingResolutionDivisor);
            }

            changed |= PercentageSlider("Precision##indirect", ref IndirectLightingPrecision, 0f, 100f);
            RegisterProjectPropertyContext(nameof(IndirectLightingPrecision), 0, 1);
            changed |= PercentageSlider("Strength##indirect", ref IndirectLightingStrength, 0f, 400f);
            RegisterProjectPropertyContext(nameof(IndirectLightingStrength), 0, 4);
            if (ImGui.TreeNode("Advanced##indirect"))
            {
                changed |= InputFloatEditor("Ray Step##indirect", ref IndirectLightingRayStep, 0.1f, 1f, 64f, "%.1f");
                RegisterProjectPropertyContext(nameof(IndirectLightingRayStep), 1, 64);
                changed |= InputFloatEditor("Blur Radius##indirect", ref IndirectLightingBlurRadius, 0.05f, 0f, 8f, "%.2f");
                RegisterProjectPropertyContext(nameof(IndirectLightingBlurRadius), 0, 8);
                ImGui.TreePop();
            }
            if (ImGui.TreeNode(Localization.Label("text.panel.properties.denoiser", "Denoiser##indirectNode")))
            {
                changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.denoiser", "Denoiser##indirect"), ref IndirectLightingDenoiser);
                RegisterProjectPropertyContext(nameof(IndirectLightingDenoiser));
                if (IndirectLightingDenoiser)
                {
                    changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.denoiser_strength", "Denoiser Strength##indirect"), ref IndirectLightingDenoiserStrength, 0f, 200f, "%.0f%%");
                    RegisterProjectPropertyContext(nameof(IndirectLightingDenoiserStrength), 0, 200);
                }
                ImGui.TreePop();
            }

            ImGui.Unindent();
        }
        ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.shadows", "Shadows")))
        {
        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled##globalShadows"), ref ShadowsEnabled);
        RegisterProjectPropertyContext(nameof(ShadowsEnabled));
        if (ShadowsEnabled)
        {
            ImGui.Indent();
            if (ImGui.TreeNode("Resolution##shadows"))
            {
                changed |= ShadowBufferCombo("Sun lamps", ref SunShadowBufferSize);
                RegisterProjectPropertyContext(nameof(SunShadowBufferSize));
                changed |= ShadowBufferCombo("Spot lights", ref SpotShadowBufferSize);
                RegisterProjectPropertyContext(nameof(SpotShadowBufferSize));
                changed |= ShadowBufferCombo("Point lights", ref PointShadowBufferSize);
                RegisterProjectPropertyContext(nameof(PointShadowBufferSize));
                ImGui.TreePop();
            }
            changed |= PercentageSlider("Blur Strength", ref ShadowBlurStrength, 0f, 400f);
            RegisterProjectPropertyContext(nameof(ShadowBlurStrength), 0, 4);
            ImGui.Unindent();
        }
        ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.glow", "Glow")))
        {
        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled##glow"), ref GlowEnabled);
        RegisterProjectPropertyContext(nameof(GlowEnabled));
        if (GlowEnabled)
        {
            ImGui.Indent();
            changed |= PercentageSlider("Strength##glow", ref GlowStrength, 0f, 200f);
            RegisterProjectPropertyContext(nameof(GlowStrength), 0, 2);
            changed |= InputFloatEditor("Size (px)##glow", ref GlowSize, 0.1f, 0f, 20f, "%.1f");
            RegisterProjectPropertyContext(nameof(GlowSize), 0, 20);
            ImGui.Unindent();
        }
        ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.subsurface_scattering", "Subsurface Scattering")))
        {
        changed |= ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled##sss"), ref SubsurfaceEnabled);
        RegisterProjectPropertyContext(nameof(SubsurfaceEnabled));
        if (SubsurfaceEnabled)
        {
            ImGui.Indent();
            changed |= ImGui.SliderInt(Localization.Label("text.panel.properties.blur_samples", "Blur Samples##sss"), ref SubsurfaceBlurSamples, 0, 32);
            RegisterProjectPropertyContext(nameof(SubsurfaceBlurSamples), 0, 32);
            changed |= PercentageSlider("Strength##sss", ref SubsurfaceStrength, 0f, 400f);
            RegisterProjectPropertyContext(nameof(SubsurfaceStrength), 0, 4);
            changed |= PercentageSlider("Desaturation##sss", ref SubsurfaceDesaturation, 0f, 100f);
            RegisterProjectPropertyContext(nameof(SubsurfaceDesaturation), 0, 1);
            changed |= PercentageSlider("Color Threshold##sss", ref SubsurfaceColorThreshold, 0f, 100f);
            RegisterProjectPropertyContext(nameof(SubsurfaceColorThreshold), 0, 1);
            fixed (float* sssRadius = SubsurfaceRadiusRgb)
                changed |= PropertyDragFloat3(Localization.Label("text.panel.properties.radius_rgb", "Radius RGB##sss"), sssRadius, 0.01f, 0f, 8f, "%.3f");
            RegisterProjectPropertyContext(nameof(SubsurfaceRadiusRgb), 0, 8);
            if (ImGui.TreeNode("Highlights##sss"))
            {
                changed |= InputFloatEditor("Highlight Size##sss", ref SubsurfaceHighlightSize, 0.01f, 0f, 8f, "%.2f");
                RegisterProjectPropertyContext(nameof(SubsurfaceHighlightSize), 0, 8);
                changed |= PercentageSlider("Highlight Strength##sss", ref SubsurfaceHighlightStrength, 0f, 800f);
                RegisterProjectPropertyContext(nameof(SubsurfaceHighlightStrength), 0, 8);
                changed |= InputFloatEditor("Highlight Sharpness##sss", ref SubsurfaceHighlightSharpness, 0.05f, 0.01f, 16f, "%.2f");
                RegisterProjectPropertyContext(nameof(SubsurfaceHighlightSharpness), 0.01f, 16);
                changed |= PercentageSlider("Highlight Desaturation##sss", ref SubsurfaceHighlightDesaturation, 0f, 100f);
                RegisterProjectPropertyContext(nameof(SubsurfaceHighlightDesaturation), 0, 1);
                changed |= PercentageSlider("Highlight Color Threshold##sss", ref SubsurfaceHighlightColorThreshold, 0f, 100f);
                RegisterProjectPropertyContext(nameof(SubsurfaceHighlightColorThreshold), 0, 1);
                ImGui.TreePop();
            }
            changed |= ImGui.SliderFloat(Localization.Label("text.panel.properties.absorption", "Absorption##sss"), ref SubsurfaceAbsorption, -0.95f, 0.95f, "%.2f");
            RegisterProjectPropertyContext(nameof(SubsurfaceAbsorption), -0.95f, 0.95f);
            ImGui.Unindent();
        }
        ImGui.TreePop();
        }

        if (ImGui.TreeNode(Localization.Label("text.panel.properties.color_management", "Color Management")))
        {
            changed |= DrawColorManagementControls(ref ColorManagementEnabled, ref ColorManagementToneMapper,
                ref ColorManagementExposure, ref ColorManagementGamma, ref ColorManagementLook);
            ImGui.TreePop();
        }

        if (changed)
        {
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private static bool ContainsMinecraftTerrain(SceneObject obj) =>
        obj.SpawnCategory is "Blocks" or "Scenery" ||
        obj.Visuals.Any(mesh => !mesh.MinecraftItemTexture && !string.IsNullOrEmpty(mesh.MinecraftTextureKey)) ||
        obj.Children.Any(ContainsMinecraftTerrain);

    private void DrawWindSettings()
    {
        ImGui.PushID(Localization.Label("text.panel.properties.wind", "Wind"));
        bool changed = ImGui.Checkbox(Localization.Label("text.panel.properties.wind_enabled", "Enabled##wind"), ref WindEnabled);
        RegisterBackgroundKeyframeContext(nameof(WindEnabled));
        if (WindEnabled)
        {
            changed |= PercentageSlider("Speed##wind", ref WindSpeed, 0f, 1000f);
            RegisterBackgroundKeyframeContext(nameof(WindSpeed));
            changed |= InputFloatEditor("Strength##wind", ref WindStrength, 0.01f, 0f, 10f, "%.2f");
            RegisterBackgroundKeyframeContext(nameof(WindStrength));
            changed |= InputFloatEditor("Direction (degrees)##wind", ref WindDirection, 1f, -360f, 360f, "%.1f");
            RegisterBackgroundKeyframeContext(nameof(WindDirection));
            changed |= PercentageSlider("Directional Speed##wind", ref WindDirectionalSpeed, 0f, 1000f);
            RegisterBackgroundKeyframeContext(nameof(WindDirectionalSpeed));
            changed |= InputFloatEditor("Directional Strength##wind", ref WindDirectionalStrength, 0.01f, 0f, 10f, "%.2f");
            RegisterBackgroundKeyframeContext(nameof(WindDirectionalStrength));
        }
        ImGui.PopID();
        if (!changed) return;
        WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
        ProjectManager.Instance.SetDirty(true);
    }

    private static bool ShadowBufferCombo(string label, ref int value)
    {
        string[] labels = ["256", "512", "1024", "2048", "4096", "8192"];
        int[] values = [256, 512, 1024, 2048, 4096, 8192];
        int selected = Math.Max(0, Array.IndexOf(values, value));
        if (!ImGui.Combo(Localization.DisplayLabel(label), ref selected, labels, labels.Length))
            return false;
        value = values[selected];
        return true;
    }

    private bool DrawRenderResolution(string label, string property, ref int resolution)
    {
        static string ResolutionLabel(int value) => value switch
        {
            2 => Localization.Label("text.panel.properties.indirect_resolution_half", "Half"),
            4 => Localization.Label("text.panel.properties.indirect_resolution_quarter", "Quarter"),
            _ => Localization.Label("text.panel.properties.indirect_resolution_full", "Full")
        };
        int divisor = NormalizeRenderResolutionDivisor(resolution);
        bool open = ImGui.BeginCombo(label, ResolutionLabel(divisor));
        RegisterProjectPropertyContext(property, 1, 4);
        if (!open) return false;
        bool changed = false;
        for (int value = 1; value <= 4; value *= 2)
        {
            if (ImGui.Selectable(ResolutionLabel(value), value == divisor))
            {
                resolution = value;
                changed = value != divisor;
            }
            if (value == divisor) ImGui.SetItemDefaultFocus();
        }
        ImGui.EndCombo();
        return changed;
    }

    private static bool PercentageSlider(string label, ref float normalizedValue, float minimum, float maximum)
    {
        float percent = normalizedValue * 100f;
        if (!ImGui.SliderFloat(Localization.DisplayLabel(label), ref percent, minimum, maximum, "%.0f%%", ImGuiSliderFlags.None))
            return false;
        normalizedValue = percent / 100f;
        return true;
    }

    private static string[] BuildBackgroundKeyframeProperties()
    {
        string[] scalars =
        [
            nameof(UseSky), nameof(SkyMode), nameof(SkyTexture), nameof(SkyboxMapped),
            nameof(SunTexture), nameof(MoonTexture), nameof(CloudTexture), nameof(MoonPhase), nameof(SkyTime),
            nameof(SunSize), nameof(MoonSize), nameof(SunFillLightStrength), nameof(SunFillLightCastsShadows),
            nameof(MoonFillLightStrength), nameof(MoonFillLightCastsShadows),
            nameof(CloudRenderMode), nameof(CloudsVisible), nameof(CloudSpeed), nameof(CloudHeight), nameof(CloudBlockSize), nameof(CloudThickness),
            nameof(FloorVisible), nameof(FloorTextureAtlas), nameof(FloorTileKey), nameof(BackgroundImagePath),
            nameof(BackgroundRenderMode), nameof(BackgroundScale), nameof(BackgroundRotationDegrees),
            nameof(AmbientLightStrength), nameof(NightAmbientLightStrength), nameof(FillLightStrength), nameof(FillLightCastsShadows),
            nameof(Twilight), nameof(ShowStars), nameof(StarDensity), nameof(StarBrightness), nameof(StarTwinkleSpeed),
            nameof(FogEnabled), nameof(SkyFog), nameof(CustomFogColor), nameof(CustomObjectFogColor),
            nameof(FogDistance), nameof(FogFadeSize), nameof(FogHeight),
            nameof(WindEnabled), nameof(WindSpeed), nameof(WindStrength), nameof(WindDirection),
            nameof(WindDirectionalSpeed), nameof(WindDirectionalStrength)
        ];
        string[] vectors =
        [
            nameof(SkyRotation), nameof(SkyHorizonDay), nameof(SkyZenithDay), nameof(SkyHorizonSunset), nameof(SkyZenithSunset),
            nameof(SkyHorizonNight), nameof(SkyZenithNight), nameof(SunAngle), nameof(MoonAngle),
            nameof(SunFillLightColor), nameof(MoonFillLightColor), nameof(CloudColor), nameof(NightCloudColor),
            nameof(CloudOffset), nameof(BackgroundColor),
            nameof(BackgroundOffset), nameof(AmbientLightColor), nameof(NightAmbientLightColor), nameof(FillLightColor),
            nameof(StarColor), nameof(FogColor), nameof(ObjectFogColor)
        ];
        var result = new List<string>(scalars);
        foreach (string vector in vectors)
        {
            int count = vector == nameof(BackgroundColor) ? 4 : vector is nameof(CloudOffset) or nameof(BackgroundOffset) ? 2 : 3;
            for (int i = 0; i < count; i++) result.Add($"{vector}.{i}");
        }
        return result.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    private (FieldInfo field, int component)? ResolveBackgroundProperty(string path)
    {
        string fieldName = path;
        int component = -1;
        int dot = path.LastIndexOf('.');
        if (dot > 0 && int.TryParse(path[(dot + 1)..], out int parsed))
        {
            fieldName = path[..dot];
            component = parsed;
        }
        FieldInfo? field = typeof(PropertiesPanel).GetField(fieldName, BindingFlags.Instance | BindingFlags.Public);
        return field == null ? null : (field, component);
    }

    private object? GetBackgroundPropertyValue(string path)
    {
        var resolved = ResolveBackgroundProperty(path);
        if (!resolved.HasValue) return null;
        object? value = resolved.Value.field.GetValue(this);
        return resolved.Value.component >= 0 && value is float[] array ? array[resolved.Value.component] : value;
    }

    private void SetBackgroundPropertyValue(string path, string serialized, bool discrete, float blendValue = 0f, bool useBlend = false)
    {
        var resolved = ResolveBackgroundProperty(path);
        if (!resolved.HasValue) return;
        FieldInfo field = resolved.Value.field;
        if (resolved.Value.component >= 0 && field.GetValue(this) is float[] array)
        {
            array[resolved.Value.component] = useBlend ? blendValue : float.Parse(serialized, CultureInfo.InvariantCulture);
            return;
        }
        if (field.FieldType == typeof(float)) field.SetValue(this, useBlend ? blendValue : float.Parse(serialized, CultureInfo.InvariantCulture));
        else if (field.FieldType == typeof(int)) field.SetValue(this, int.Parse(serialized, CultureInfo.InvariantCulture));
        else if (field.FieldType == typeof(bool)) field.SetValue(this, bool.Parse(serialized));
        else if (field.FieldType == typeof(string)) field.SetValue(this, serialized);
    }

    private void AddBackgroundKeyframe(string path, int frame)
    {
        object? value = GetBackgroundPropertyValue(path);
        if (value == null) return;
        var tracks = ProjectManager.Instance.Manifest.Settings.BackgroundKeyframes;
        if (!tracks.TryGetValue(path, out var keys)) tracks[path] = keys = new List<ProjectBackgroundKeyframeEntry>();
        bool discrete = value is string or bool or int;
        string serialized = value is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : value.ToString() ?? "";
        var key = keys.FirstOrDefault(k => k.Frame == frame);
        if (key == null) keys.Add(new ProjectBackgroundKeyframeEntry { Frame = frame, Value = serialized, Discrete = discrete });
        else { key.Value = serialized; key.Discrete = discrete; }
        keys.Sort((a, b) => a.Frame.CompareTo(b.Frame));
        ProjectManager.Instance.SetDirty(true);
    }

    private void DrawBackgroundKeyframeControls()
    {
        ImGui.TextUnformatted(Localization.T("text.panel.properties.background_animation"));
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##BackgroundKeyProperty", _selectedBackgroundKeyProperty))
        {
            foreach (string path in BackgroundKeyframeProperties)
                if (ImGui.Selectable(path, path == _selectedBackgroundKeyProperty)) _selectedBackgroundKeyProperty = path;
            ImGui.EndCombo();
        }
        object? current = GetBackgroundPropertyValue(_selectedBackgroundKeyProperty);
        if (current is float floatValue && InputFloatEditor("Value##BackgroundKeyValue", ref floatValue, 0.01f, float.MinValue, float.MaxValue))
            SetBackgroundPropertyValue(_selectedBackgroundKeyProperty, floatValue.ToString(CultureInfo.InvariantCulture), false);
        else if (current is int intValue && InputIntEditor("Value##BackgroundKeyValue", ref intValue, 1, 10, int.MinValue, int.MaxValue))
            SetBackgroundPropertyValue(_selectedBackgroundKeyProperty, intValue.ToString(CultureInfo.InvariantCulture), true);
        else if (current is bool boolValue && ImGui.Checkbox(Localization.Label("text.panel.properties.value", "Value##BackgroundKeyValue"), ref boolValue))
            SetBackgroundPropertyValue(_selectedBackgroundKeyProperty, boolValue.ToString(), true);
        else if (current is string stringValue && ImGui.InputText(Localization.Label("text.panel.properties.value", "Value##BackgroundKeyValue"), ref stringValue, 1024))
            SetBackgroundPropertyValue(_selectedBackgroundKeyProperty, stringValue, true);
        int frame = Timeline?.CurrentFrame ?? 0;
        if (ImGui.Button(Localization.Format("text.panel.properties.add_keyframe_frame", frame) + "###AddBackgroundKeyframe")) AddBackgroundKeyframe(_selectedBackgroundKeyProperty, frame);
        ImGui.SameLine();
        if (ImGui.Button(Localization.Label("text.common.remove", "Remove##BackgroundKey")))
        {
            var tracks = ProjectManager.Instance.Manifest.Settings.BackgroundKeyframes;
            if (tracks.TryGetValue(_selectedBackgroundKeyProperty, out var keys))
            {
                keys.RemoveAll(k => k.Frame == frame);
                if (keys.Count == 0) tracks.Remove(_selectedBackgroundKeyProperty);
                ProjectManager.Instance.SetDirty(true);
            }
        }
        if (ImGui.Button(Localization.Label("text.panel.properties.keyframe_all_background_settings", "Keyframe All Background Settings")))
            foreach (string path in BackgroundKeyframeProperties) AddBackgroundKeyframe(path, frame);
    }

    public void ImportMineImatorBackground(MiObject source, Action<string>? warning = null)
    {
        var imported = MiObjectFeatureMapper.BackgroundTracks(source, warning);
        if (imported.Count == 0) return;
        foreach (var (path, keys) in imported)
            ProjectManager.Instance.Manifest.Settings.BackgroundKeyframes[path] = keys;
        ApplyBackgroundAnimation(Timeline?.CurrentFrame ?? 0);
        WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
        ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyBackgroundAnimation(int frame) => ApplyBackgroundAnimationFiltered(frame, null);

    private void ApplyBackgroundAnimationFiltered(int frame, Func<string, bool>? filter)
    {
        var tracks = ProjectManager.Instance.Manifest?.Settings?.BackgroundKeyframes;
        if (tracks == null || tracks.Count == 0) return;
        bool applied = false;
        foreach (var (path, keys) in tracks)
        {
            if (filter != null && !filter(path)) continue;
            if (keys.Count == 0) continue;
            ProjectBackgroundKeyframeEntry? previous = keys.Where(k => k.Frame <= frame).OrderByDescending(k => k.Frame).FirstOrDefault();
            ProjectBackgroundKeyframeEntry? next = keys.Where(k => k.Frame >= frame).OrderBy(k => k.Frame).FirstOrDefault();
            if (previous == null) continue;
            if (previous.Discrete || next == null || next.Frame == previous.Frame)
                SetBackgroundPropertyValue(path, previous.Value, true);
            else
            {
                float a = float.Parse(previous.Value, CultureInfo.InvariantCulture);
                float b = float.Parse(next.Value, CultureInfo.InvariantCulture);
                float t = (frame - previous.Frame) / (float)(next.Frame - previous.Frame);
                t = core.ui.Panels.Timeline.ApplyInterpolation(t, previous.InterpolationType);
                SetBackgroundPropertyValue(path, previous.Value, false, a + (b - a) * t, true);
            }
            applied = true;
        }
        if (applied)
        {
            ApplyAmbientSettingsToRenderer();
            ApplyFloorSettingsToViewport();
            ApplyBackgroundSettingsToViewport();
        }
    }

    private unsafe bool SkyColorEditor(string label, float[] color)
    {
        bool changed;
        fixed (float* value = color)
            changed = ImGui.ColorEdit3(Localization.DisplayLabel(label), value, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoOptions);
        string path = label switch
        {
            "Horizon Day" => nameof(SkyHorizonDay), "Zenith Day" => nameof(SkyZenithDay),
            "Horizon Sunset" => nameof(SkyHorizonSunset), "Zenith Sunset" => nameof(SkyZenithSunset),
            "Night Horizon" => nameof(SkyHorizonNight), "Night Zenith" => nameof(SkyZenithNight),
            "Cloud Color" => nameof(CloudColor), "Night Cloud Color" => nameof(NightCloudColor),
            "Star Color" => nameof(StarColor),
            "Sun Fill Light" => nameof(SunFillLightColor),
            "Moon Fill Light" => nameof(MoonFillLightColor),
            "Fog Color" => nameof(FogColor), "Object Fog Color" => nameof(ObjectFogColor),
            "Height Fog Color" => nameof(HeightFogColor), _ => label
        };
        if (path is nameof(FogColor) or nameof(ObjectFogColor) or nameof(HeightFogColor))
            RegisterProjectPropertyContext(path, 0, 1);
        else
            RegisterBackgroundKeyframeContext(path);
        return changed;
    }

    private bool EnvironmentTextureSelector()
    {
        bool changed = false;
        bool open = ImGui.BeginCombo(Localization.Label("text.panel.properties.sky_texture", "Sky Texture"),
            string.IsNullOrWhiteSpace(SkyTexture) ? Localization.T("text.common.no_image_selected") : TextureSheetPicker.Label(SkyTexture));
        RegisterBackgroundKeyframeContext(nameof(SkyTexture));
        if (open)
        {
            if (ImGui.Selectable(Localization.T("text.common.no_image_selected"), string.IsNullOrWhiteSpace(SkyTexture)))
            {
                SkyTexture = "";
                changed = true;
            }
            foreach (var asset in GetBackgroundImageAssets())
            {
                string path = asset.StoredInProject && !string.IsNullOrWhiteSpace(asset.RelativePath) ? asset.RelativePath : asset.SourcePath;
                if (ImGui.Selectable(asset.DisplayName + "##sky" + path, SkyTexture == path))
                {
                    ApplySheetSelection(path, selectedPath => AssignBackgroundTexture(selectedPath, sky: true));
                }
            }
            ImGui.EndCombo();
        }
        if (ImGui.Button(Localization.Label("text.common.import", "Import##skyTexture")) && ProjectManager.Instance.HasProject)
        {
            RequestTextureImport(path => AssignBackgroundTexture(path, sky: true));
        }
        DrawTextureSheetPicker("SkySheet", SkyTexture, path => AssignBackgroundTexture(path, sky: true));
        return changed;
    }

    private bool SkyTextureSelector(string label, ref string selected, string vanillaFile)
    {
        bool changed = false;
        string vanilla = $"minecraft:environment/{vanillaFile}";
        string preview = selected.StartsWith("resourcepack:", StringComparison.OrdinalIgnoreCase)
            ? selected[13..]
            : Localization.Format("text.panel.properties.vanilla", Path.GetFileName(selected));
        bool open = ImGui.BeginCombo(Localization.DisplayLabel(label), preview);
        RegisterBackgroundKeyframeContext(label.StartsWith("Sun") ? nameof(SunTexture) : label.StartsWith("Moon") ? nameof(MoonTexture) : nameof(CloudTexture));
        if (open)
        {
            if (ImGui.Selectable(Localization.Format("text.panel.properties.vanilla", vanillaFile) + $"###Vanilla / {vanillaFile}", selected == vanilla))
            {
                selected = vanilla;
                changed = true;
            }

            foreach (var file in MinecraftDataLoader.EnumerateResourcePackFiles("assets", ".png"))
            {
                string normalized = file.RelativePath.Replace('\\', '/');
                if (!normalized.Contains("/textures/environment/", StringComparison.OrdinalIgnoreCase)) continue;
                string key = MinecraftDataLoader.BuildResourcePackTextureKey(file.PackName, normalized);
                string option = $"{file.PackName} / {Path.GetFileName(normalized)}";
                if (ImGui.Selectable(option, selected == key))
                {
                    selected = key;
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        return changed;
    }
    
    private void RenderObjectTab()
    {
        if (!ImGui.BeginTabItem(Localization.Label("text.common.object", "Object"))) return;

        if (ImGui.BeginChild("##ObjectProperties", Vector2.Zero, ImGuiChildFlags.AlwaysUseWindowPadding))
            RenderObjectProperties();
        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private void RenderObjectProperties()
    {
        // ── Object header ─────────────────────────────────────────────────────
        if (_currentObject == null)
        {
            float windowWidth = ImGui.GetWindowWidth();
            string noSelText = Localization.T("text.common.no_object_selected");
            float textWidth  = ImGui.CalcTextSize(noSelText).X;
            ImGui.SetCursorPosX((windowWidth - textWidth) * 0.5f);
            UiText.Disabled(noSelText);
            return;
        }

        ImGui.TextUnformatted(Localization.T("text.common.name"));
        ImGui.SetNextItemWidth(-1);
        _nameEditor.Render(_currentObject, "##objectName");

        ImGui.Separator();

        ImGui.Spacing();

        // ── Position ──────────────────────────────────────────────────────────
        if (ImGui.CollapsingHeader(Localization.Label("text.common.position", "Position")))
        {
            bool inheritPos = _currentObject.InheritPosition;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.inherit_position", "Inherit Position##pos"), ref inheritPos))
                ApplyToSelectedObjects(obj => obj.InheritPosition = inheritPos);
            RegisterObjectPropertyContext("inherit_position", obj => obj.InheritPosition, (obj, value) => obj.InheritPosition = value);

            // MiBoneSceneObjects expose an offset from their model base pose (always zero at load).
            // Plain BoneSceneObjects (GLB) use TargetPosition as an offset from rest pose.
            vec3 rawPos = (_currentObject is MiBoneSceneObject miPos)
                ? miPos.OffsetPosition
                : (_currentObject is BoneSceneObject bonePos)
                    ? bonePos.TargetPosition
                    : _currentObject.LocalPosition;

            float posX = rawPos.x * 16f;
            float posY = rawPos.y * 16f;
            float posZ = rawPos.z * 16f;

            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);
            
            // Position X
            if (InputFloatEditor("X##posX", ref posX, 0.1f, float.MinValue, float.MaxValue))
            {
                rawPos.x = posX / 16f;
                rawPos.y = posY / 16f;
                rawPos.z = posZ / 16f;
                ApplyPosition(rawPos);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "position.x";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            
            // Position Y
            if (InputFloatEditor("Y##posY", ref posY, 0.1f, float.MinValue, float.MaxValue))
            {
                rawPos.x = posX / 16f;
                rawPos.y = posY / 16f;
                rawPos.z = posZ / 16f;
                ApplyPosition(rawPos);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "position.y";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            
            // Position Z
            if (InputFloatEditor("Z##posZ", ref posZ, 0.1f, float.MinValue, float.MaxValue))
            {
                rawPos.x = posX / 16f;
                rawPos.y = posY / 16f;
                rawPos.z = posZ / 16f;
                ApplyPosition(rawPos);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "position.z";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            ImGui.PopItemWidth();

        }

        // ── Rotation ──────────────────────────────────────────────────────────
        // Point lights cannot have rotation (they're omni-directional); spot
        // lights use rotation to aim the cone so they are rotatable.
        bool canRotate = _currentObject is not LightSceneObject rotLight ||
                         rotLight.Type != LightType.Point;
        if (canRotate && ImGui.CollapsingHeader(Localization.Label("text.panel.properties.rotation_degrees", "Rotation (degrees)")))
        {
            bool inheritRot = _currentObject.InheritRotation;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.inherit_rotation", "Inherit Rotation##rot"), ref inheritRot))
                ApplyToSelectedObjects(obj => obj.InheritRotation = inheritRot);
            RegisterObjectPropertyContext("inherit_rotation", obj => obj.InheritRotation, (obj, value) => obj.InheritRotation = value);

            vec3 rawRot = GetEditableRotation(_currentObject);

            float rotX = rawRot.x * (180f / MathF.PI);
            float rotY = rawRot.y * (180f / MathF.PI);
            float rotZ = rawRot.z * (180f / MathF.PI);

            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);
            
            // Rotation X
            if (InputFloatEditor("X##rotX", ref rotX, 0.5f, float.MinValue, float.MaxValue))
            {
                rawRot = new vec3(rotX * (MathF.PI / 180f), rotY * (MathF.PI / 180f), rotZ * (MathF.PI / 180f));
                ApplyRotation(rawRot);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "rotation.x";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            
            // Rotation Y
            if (InputFloatEditor("Y##rotY", ref rotY, 0.5f, float.MinValue, float.MaxValue))
            {
                rawRot = new vec3(rotX * (MathF.PI / 180f), rotY * (MathF.PI / 180f), rotZ * (MathF.PI / 180f));
                ApplyRotation(rawRot);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "rotation.y";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            
            // Rotation Z
            if (InputFloatEditor("Z##rotZ", ref rotZ, 0.5f, float.MinValue, float.MaxValue))
            {
                rawRot = new vec3(rotX * (MathF.PI / 180f), rotY * (MathF.PI / 180f), rotZ * (MathF.PI / 180f));
                ApplyRotation(rawRot);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "rotation.z";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            ImGui.PopItemWidth();

        }

        // ── Scale ─────────────────────────────────────────────────────────────
        // Cameras and point lights cannot have their scale changed
        bool canScale = !(_currentObject is CameraSceneObject) && !(_currentObject is LightSceneObject);
        if (canScale && ImGui.CollapsingHeader(Localization.Label("text.common.scale", "Scale")))
        {
            bool inheritScale = _currentObject.InheritScale;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.inherit_scale", "Inherit Scale##scale"), ref inheritScale))
                ApplyToSelectedObjects(obj => obj.InheritScale = inheritScale);
            RegisterObjectPropertyContext("inherit_scale", obj => obj.InheritScale, (obj, value) => obj.InheritScale = value);

            ImGui.Checkbox(Localization.Label("text.panel.properties.link_scale", "Link Scale"), ref _linkScale);

            vec3 curScale = (_currentObject is MiBoneSceneObject miScale)
                ? miScale.OffsetScale
                : _currentObject.LocalScale;
            float scaleX = curScale.x;
            float scaleY = curScale.y;
            float scaleZ = curScale.z;

            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);
            
            // Scale X
            if (InputFloatEditor("X##scaleX", ref scaleX, 0.01f, float.MinValue, float.MaxValue))
            {
                if (_linkScale)
                {
                    float delta = scaleX - curScale.x;
                    scaleY = curScale.y + delta;
                    scaleZ = curScale.z + delta;
                }
                ApplyScale(new vec3(scaleX, scaleY, scaleZ));
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "scale.x";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            
            // Scale Y
            if (InputFloatEditor("Y##scaleY", ref scaleY, 0.01f, float.MinValue, float.MaxValue))
            {
                if (_linkScale)
                {
                    float delta = scaleY - curScale.y;
                    scaleX = curScale.x + delta;
                    scaleZ = curScale.z + delta;
                }
                ApplyScale(new vec3(scaleX, scaleY, scaleZ));
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "scale.y";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            
            // Scale Z
            if (InputFloatEditor("Z##scaleZ", ref scaleZ, 0.01f, float.MinValue, float.MaxValue))
            {
                if (_linkScale)
                {
                    float delta = scaleZ - curScale.z;
                    scaleX = curScale.x + delta;
                    scaleY = curScale.y + delta;
                }
                ApplyScale(new vec3(scaleX, scaleY, scaleZ));
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "scale.z";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            ImGui.PopItemWidth();

        }

        RenderPivotProperties();

        // ── Bend ──────────────────────────────────────────────────────────────
        // Bend axes are authored per Mine-imator part. Do not offer controls
        // that the selected part cannot actually deform along.
        if (_currentObject is MiBoneSceneObject bendBone &&
            bendBone.BendParameters is BendParams bend &&
            (bend.AxisX || bend.AxisY || bend.AxisZ) &&
            ImGui.CollapsingHeader(Localization.Label("text.panel.properties.bend_degrees", "Bend (degrees)")))
        {
            vec3 angle = bendBone.GetEditableBendAngle();
            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);

            if (bend.AxisX)
            {
                float value = angle.x;
                if (InputFloatEditor("X##bendX", ref value, 0.5f, bend.DirectionMin.x, bend.DirectionMax.x))
                {
                    angle.x = value;
                    ApplyBend(bendBone, angle, "bend.x");
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _ctxPropertyPath = "bend.x";
                    _ctxMenuPos = ImGui.GetMousePos();
                    _openPropContextMenu = true;
                }
            }
            if (bend.AxisY)
            {
                float value = angle.y;
                if (InputFloatEditor("Y##bendY", ref value, 0.5f, bend.DirectionMin.y, bend.DirectionMax.y))
                {
                    angle.y = value;
                    ApplyBend(bendBone, angle, "bend.y");
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _ctxPropertyPath = "bend.y";
                    _ctxMenuPos = ImGui.GetMousePos();
                    _openPropContextMenu = true;
                }
            }
            if (bend.AxisZ)
            {
                float value = angle.z;
                if (InputFloatEditor("Z##bendZ", ref value, 0.5f, bend.DirectionMin.z, bend.DirectionMax.z))
                {
                    angle.z = value;
                    ApplyBend(bendBone, angle, "bend.z");
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _ctxPropertyPath = "bend.z";
                    _ctxMenuPos = ImGui.GetMousePos();
                    _openPropContextMenu = true;
                }
            }
            ImGui.PopItemWidth();

        }

        // ── Block Tiling ───────────────────────────────────────────────────────
        if (string.Equals(_currentObject.SpawnCategory, "Blocks", StringComparison.Ordinal) &&
            ImGui.CollapsingHeader(Localization.Label("text.panel.properties.block_tiling", "Block Tiling")))
        {
            UiText.Wrapped(Localization.T("text.panel.properties.repeat_the_block_along_each_axis_each_axis_is_limited_to_1_1000"));
            ImGui.Spacing();

            int tileX = _currentObject.TileX;
            int tileY = _currentObject.TileY;
            int tileZ = _currentObject.TileZ;

            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);

            bool tileChanged = false;

            if (InputIntEditor("X##tileX", ref tileX, 1, 10, 1, SceneObject.MaxTilesPerAxis))
                tileChanged = true;
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "tile.x";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }

            if (InputIntEditor("Y##tileY", ref tileY, 1, 10, 1, SceneObject.MaxTilesPerAxis))
                tileChanged = true;
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "tile.y";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }

            if (InputIntEditor("Z##tileZ", ref tileZ, 1, 10, 1, SceneObject.MaxTilesPerAxis))
                tileChanged = true;
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "tile.z";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }

            ImGui.PopItemWidth();

            if (tileChanged)
                ApplyBlockTiling(tileX, tileY, tileZ);

            ImGui.Spacing();
            UiText.Disabled(Localization.Format("text.panel.properties.total_blocks", _currentObject.GetEffectiveTileX() * _currentObject.GetEffectiveTileY() * _currentObject.GetEffectiveTileZ()));

        }

        // ── Scenery (schematic / meshcache) Tiling ─────────────────────────────
        if (string.Equals(_currentObject.SpawnCategory, "Scenery", StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(_currentObject.SourceAssetPath) &&
            _currentObject.SceneryCutout == null && _currentObject.BuildCells == null &&
            ImGui.CollapsingHeader(Localization.Label("text.panel.properties.schematic_tiling", "Schematic Tiling")))
        {
            UiText.Wrapped(Localization.T("text.panel.properties.repeat_the_block_along_each_axis_each_axis_is_limited_to_1_1000"));
            ImGui.Spacing();

            int sTileX = _currentObject.TileX;
            int sTileY = _currentObject.TileY;
            int sTileZ = _currentObject.TileZ;
            bool sceneryTileChanged = false;

            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);
            if (InputIntEditor("X##sceneryTileX", ref sTileX, 1, 10, 1, SceneObject.MaxTilesPerAxis))
                sceneryTileChanged = true;
            if (InputIntEditor("Y##sceneryTileY", ref sTileY, 1, 10, 1, SceneObject.MaxTilesPerAxis))
                sceneryTileChanged = true;
            if (InputIntEditor("Z##sceneryTileZ", ref sTileZ, 1, 10, 1, SceneObject.MaxTilesPerAxis))
                sceneryTileChanged = true;
            ImGui.PopItemWidth();

            if (sceneryTileChanged)
                ApplySceneryTiling(sTileX, sTileY, sTileZ, _currentObject.SceneryRandomize);

            bool sceneryRandomize = _currentObject.SceneryRandomize;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.randomize", "Randomize##sceneryRandomize"), ref sceneryRandomize))
                ApplySceneryTiling(_currentObject.TileX, _currentObject.TileY, _currentObject.TileZ, sceneryRandomize);

            ImGui.Spacing();
            UiText.Disabled(Localization.Format("text.panel.properties.total_blocks", _currentObject.GetEffectiveTileX() * _currentObject.GetEffectiveTileY() * _currentObject.GetEffectiveTileZ()));
        }

        if (_currentObject.SpawnCategory == "Scenery")
            RenderTerrainDebrisProperties(_currentObject);

        if (string.Equals(_currentObject.SpawnCategory, "Items", StringComparison.OrdinalIgnoreCase) &&
            ImGui.CollapsingHeader(Localization.Label("text.panel.properties.item", "Item")))
            DrawItemControls();

        if (string.Equals(_currentObject.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_currentObject.ObjectType, "Cube", StringComparison.OrdinalIgnoreCase) &&
            ImGui.CollapsingHeader(Localization.Label("text.common.cube", "Cube")))
        {
            bool mapped = _currentObject.PrimitiveCubeMapped;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.mapped_uvs", "Mapped UVs##cubeMapped"), ref mapped))
            {
                ApplyCubeUvMapping(mapped);
            }

            UiText.Disabled(Localization.T("text.panel.properties.off_each_face_fills_the_full_texture"));
            UiText.Disabled(Localization.T("text.panel.properties.on_unwrap_to_a_3x2_cubemap_layout"));
        }

        if (string.Equals(_currentObject.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_currentObject.ObjectType, "Plane", StringComparison.OrdinalIgnoreCase) &&
            ImGui.CollapsingHeader(Localization.Label("text.common.plane", "Plane")))
        {
            var planeMesh = _currentObject.Visuals.OfType<PlaneMesh>().FirstOrDefault();
            if (planeMesh != null)
            {
                string[] orientationOptions = { "XY", "XZ" };
                int orientationIndex = planeMesh.Orientation == PlaneOrientation.XZ ? 1 : 0;
                if (ImGui.Combo(Localization.Label("text.common.orientation", "Orientation##planeOrientation"), ref orientationIndex, orientationOptions, orientationOptions.Length))
                {
                    planeMesh.SetOrientation(orientationIndex == 1 ? PlaneOrientation.XZ : PlaneOrientation.XY);
                    ProjectManager.Instance.SetDirty(true);
                }

                bool faceCamera = _currentObject.PrimitivePlaneFaceCamera;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.face_camera", "Face Camera##planeFaceCamera"), ref faceCamera))
                {
                    _currentObject.PrimitivePlaneFaceCamera = faceCamera;
                    ProjectManager.Instance.SetDirty(true);
                }

                int subdivisions = _currentObject.PrimitivePlaneSubdivisions;
                if (PropertyDragInt(Localization.DisplayLabel("Subdivisions##planeSubdivisions"), ref subdivisions,
                        1f, 1, 256))
                {
                    _currentObject.PrimitivePlaneSubdivisions = Math.Clamp(subdivisions, 1, 256);
                    planeMesh.SetSubdivisions(_currentObject.PrimitivePlaneSubdivisions);
                    ProjectManager.Instance.SetDirty(true);
                }
            }
            else
            {
                UiText.Disabled(Localization.T("text.panel.properties.plane_mesh_is_unavailable"));
            }
        }

        if (string.Equals(_currentObject.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_currentObject.ObjectType, "Sphere", StringComparison.OrdinalIgnoreCase) &&
            ImGui.CollapsingHeader(Localization.Label("text.common.sphere", "Sphere")))
        {
            bool smooth = _currentObject.PrimitiveSphereSmooth;
            int segments = _currentObject.PrimitiveSphereSegments;
            int rings = _currentObject.PrimitiveSphereRings;
            bool changed = ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##sphereSmooth"), ref smooth);
            changed |= PropertyDragInt(Localization.Label("text.common.segments", "Segments##sphereSegments"), ref segments, 1f, 3, 256);
            changed |= PropertyDragInt(Localization.Label("text.common.rings", "Rings##sphereRings"), ref rings, 1f, 2, 254);

            if (changed)
            {
                segments = Math.Clamp(segments, 3, 256);
                rings = Math.Clamp(rings, 2, 254);
                _currentObject.PrimitiveSphereSmooth = smooth;
                _currentObject.PrimitiveSphereSegments = segments;
                _currentObject.PrimitiveSphereRings = rings;
                _currentObject.Visuals.OfType<SphereMesh>().FirstOrDefault()?.SetGeometry(segments, rings, smooth);
                ProjectManager.Instance.SetDirty(true);
            }
        }

        if (string.Equals(_currentObject.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(_currentObject.ObjectType, "Cylinder", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(_currentObject.ObjectType, "Cone", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(_currentObject.ObjectType, "Torus", StringComparison.OrdinalIgnoreCase)) &&
            ImGui.CollapsingHeader(Localization.DisplayLabel(_currentObject.ObjectType + "##radialGeometry")))
        {
            int segments = _currentObject.PrimitiveRadialSegments;
            bool smooth = _currentObject.PrimitiveRadialSmooth;
            bool closed = _currentObject.PrimitiveRadialClosed;
            bool mapped = _currentObject.PrimitiveRadialMapped;
            bool changed = PropertyDragInt(Localization.DisplayLabel("Detail##radialSegments"), ref segments, 1f, 3, 256);
            changed |= ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##radialSmooth"), ref smooth);
            float torusMajor = _currentObject.PrimitiveTorusMajorRadius;
            float torusMinor = _currentObject.PrimitiveTorusMinorRadius;
            bool isTorus = _currentObject.ObjectType == "Torus";
            if (isTorus)
            {
                changed |= PropertyDragFloat(Localization.DisplayLabel("Major Radius##torusMajor"),
                    ref torusMajor, 0.01f, 0f, 5f);
                changed |= PropertyDragFloat(Localization.DisplayLabel("Minor Radius##torusMinor"),
                    ref torusMinor, 0.01f, 0f, 5f);
            }
            bool mappedChanged = false;
            if (!isTorus)
            {
                changed |= ImGui.Checkbox(Localization.DisplayLabel("Closed##radialClosed"), ref closed);
                mappedChanged = ImGui.Checkbox(Localization.Label("text.panel.properties.mapped_uvs", "Mapped UVs##radialMapped"), ref mapped);
                changed |= mappedChanged;
            }
            if (changed)
            {
                segments = Math.Clamp(segments, 3, 256);
                _currentObject.PrimitiveRadialSegments = segments;
                _currentObject.PrimitiveRadialSmooth = smooth;
                _currentObject.PrimitiveRadialClosed = closed;
                _currentObject.PrimitiveRadialMapped = mapped;
                _currentObject.PrimitiveTorusMajorRadius = Math.Clamp(torusMajor, 0f, 5f);
                _currentObject.PrimitiveTorusMinorRadius = Math.Clamp(torusMinor, 0f, 5f);
                if (mappedChanged)
                {
                    _currentObject.Visuals.OfType<CylinderMesh>().FirstOrDefault()?.SetMapped(mapped);
                    _currentObject.Visuals.OfType<ConeMesh>().FirstOrDefault()?.SetMapped(mapped);
                }
                _currentObject.Visuals.OfType<CylinderMesh>().FirstOrDefault()?.SetGeometry(segments, smooth, closed);
                _currentObject.Visuals.OfType<ConeMesh>().FirstOrDefault()?.SetGeometry(segments, smooth, closed);
                _currentObject.Visuals.OfType<TorusMesh>().FirstOrDefault()?.SetGeometry(segments, smooth,
                    _currentObject.PrimitiveTorusMajorRadius, _currentObject.PrimitiveTorusMinorRadius);
                ProjectManager.Instance.SetDirty(true);
            }
        }

        if (string.Equals(_currentObject.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_currentObject.ObjectType, "Icosphere", StringComparison.OrdinalIgnoreCase) &&
            ImGui.CollapsingHeader(Localization.DisplayLabel("Icosphere##icosphereGeometry")))
        {
            int subdivision = _currentObject.PrimitiveIcosphereSubdivision;
            float morph = _currentObject.PrimitiveIcosphereMorph;
            bool smooth = _currentObject.PrimitiveSphereSmooth;
            bool changed = PropertyDragInt(Localization.DisplayLabel("Subdivision##icosphereSubdivision"),
                ref subdivision, 1f, 0, 5);
            changed |= PropertyDragFloat(Localization.DisplayLabel("Morph##icosphereMorph"), ref morph, 0.01f, -2f, 5f);
            changed |= ImGui.Checkbox(Localization.Label("text.common.smooth_shading", "Smooth Shading##icosphereSmooth"),
                ref smooth);
            if (changed)
            {
                _currentObject.PrimitiveIcosphereSubdivision = Math.Clamp(subdivision, 0, 5);
                _currentObject.PrimitiveIcosphereMorph = Math.Clamp(morph, -2f, 5f);
                _currentObject.PrimitiveSphereSmooth = smooth;
                _currentObject.Visuals.OfType<IcosphereMesh>().FirstOrDefault()?.SetGeometry(
                    _currentObject.PrimitiveIcosphereSubdivision, smooth, _currentObject.PrimitiveIcosphereMorph);
                ProjectManager.Instance.SetDirty(true);
            }
        }

        if (string.Equals(_currentObject.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_currentObject.ObjectType, "Text Mesh", StringComparison.OrdinalIgnoreCase) &&
            ImGui.CollapsingHeader(Localization.Label("text.common.text_mesh", "Text Mesh"), ImGuiTreeNodeFlags.DefaultOpen))
        {
            string baseText = _currentObject.TextMeshBaseString;
            string textOverride = _currentObject.TextMeshStringOverride;
            bool extruded = _currentObject.TextMeshExtruded;
            float extrusionDepth = _currentObject.TextMeshExtrusionDepth;
            bool faceCamera = _currentObject.TextMeshFaceCamera;
            int horizontalAlignment = _currentObject.TextMeshHorizontalAlignment;
            int verticalAlignment = _currentObject.TextMeshVerticalAlignment;
            bool antialiasing = _currentObject.TextMeshAntialiasing;
            float fontSize = _currentObject.TextMeshFontSize;
            bool outlineEnabled = _currentObject.TextMeshOutlineEnabled;
            float outlineThickness = _currentObject.TextMeshOutlineThickness;
            Vector4 outlineColor = new(_currentObject.TextMeshOutlineColor.x, _currentObject.TextMeshOutlineColor.y,
                _currentObject.TextMeshOutlineColor.z, _currentObject.TextMeshOutlineColor.w);
            bool baseTextChanged = ImGui.InputTextMultiline(Localization.Label("text.panel.properties.base_string", "Base String"),
                ref baseText, 4096, new Vector2(-1f, ImGui.GetTextLineHeight() * 4f));
            if (baseTextChanged) _currentObject.TextMeshBaseString = baseText;
            bool overrideChanged = ImGui.InputTextMultiline(Localization.Label("text.panel.properties.string_override", "String Override"),
                ref textOverride, 4096, new Vector2(-1f, ImGui.GetTextLineHeight() * 4f));
            if (overrideChanged)
            {
                _currentObject.TextMeshStringOverride = textOverride;
                Timeline?.RecordAutoKeyframe(_currentObject, "text.string");
            }
            RegisterPropertyContext("text.string");
            bool rebuild = baseTextChanged || overrideChanged;
            UiText.Disabled(Localization.T("text.panel.properties.leave_override_empty_to_use_the_base_string_animate_this_value_for_text_changes"));

            string fontLabel = string.Equals(_currentObject.TextMeshFontPath, "minecraftia", StringComparison.OrdinalIgnoreCase)
                ? "Minecraftia" : string.IsNullOrWhiteSpace(_currentObject.TextMeshFontPath)
                    ? Localization.T("text.panel.properties.system_sans_serif") : Path.GetFileName(_currentObject.TextMeshFontPath);
            ImGui.TextUnformatted(Localization.Format("text.panel.properties.font", fontLabel));
            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.panel.properties.choose_font", "Choose Font...##textMeshFont")))
            {
                var result = Dialog.FileOpen("ttf,otf");
                if (result.IsOk)
                {
                    _currentObject.TextMeshFontPath = result.Path;
                    Timeline?.RecordAutoKeyframe(_currentObject, "text.font");
                    rebuild = true;
                }
            }
            RegisterPropertyContext("text.font");
            ImGui.SameLine();
            if (ImGui.Button("Minecraftia##textMeshFontMinecraftia"))
            {
                _currentObject.TextMeshFontPath = "minecraftia";
                Timeline?.RecordAutoKeyframe(_currentObject, "text.font");
                rebuild = true;
            }
            RegisterPropertyContext("text.font");
            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.panel.properties.system_default", "System Default##textMeshFontDefault")))
            {
                _currentObject.TextMeshFontPath = "";
                Timeline?.RecordAutoKeyframe(_currentObject, "text.font");
                rebuild = true;
            }
            RegisterPropertyContext("text.font");

            string[] horizontalOptions = [Localization.T("text.panel.properties.left"), Localization.T("text.panel.properties.center"), Localization.T("text.panel.properties.right")];
            if (ImGui.Combo(Localization.Label("text.panel.properties.horizontal_alignment", "Horizontal Alignment"), ref horizontalAlignment, horizontalOptions, horizontalOptions.Length))
            { _currentObject.TextMeshHorizontalAlignment = horizontalAlignment; Timeline?.RecordAutoKeyframe(_currentObject, "text.horizontal_alignment"); rebuild = true; }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { _ctxPropertyPath = "text.horizontal_alignment"; _openPropContextMenu = true; }
            string[] verticalOptions = [Localization.T("text.panel.properties.top"), Localization.T("text.panel.properties.center"), Localization.T("text.panel.properties.bottom")];
            if (ImGui.Combo(Localization.Label("text.panel.properties.vertical_alignment", "Vertical Alignment"), ref verticalAlignment, verticalOptions, verticalOptions.Length))
            { _currentObject.TextMeshVerticalAlignment = verticalAlignment; Timeline?.RecordAutoKeyframe(_currentObject, "text.vertical_alignment"); rebuild = true; }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { _ctxPropertyPath = "text.vertical_alignment"; _openPropContextMenu = true; }
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.font_antialiasing", "Font Antialiasing"), ref antialiasing))
            { _currentObject.TextMeshAntialiasing = antialiasing; Timeline?.RecordAutoKeyframe(_currentObject, "text.antialiasing"); rebuild = true; }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { _ctxPropertyPath = "text.antialiasing"; _openPropContextMenu = true; }
            if (PropertyDragFloat(Localization.Label("text.panel.properties.font_size", "Font Size"), ref fontSize, 1f, 1f, 512f, "%.1f"))
            { _currentObject.TextMeshFontSize = Math.Clamp(fontSize, 1f, 512f); Timeline?.RecordAutoKeyframe(_currentObject, "text.font_size"); rebuild = true; }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { _ctxPropertyPath = "text.font_size"; _openPropContextMenu = true; }
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.outline", "Outline"), ref outlineEnabled))
            { _currentObject.TextMeshOutlineEnabled = outlineEnabled; Timeline?.RecordAutoKeyframe(_currentObject, "text.outline_enabled"); rebuild = true; }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { _ctxPropertyPath = "text.outline_enabled"; _openPropContextMenu = true; }
            if (outlineEnabled)
            {
                if (ImGui.ColorEdit4(Localization.Label("text.panel.properties.outline_color", "Outline Color"), ref outlineColor, ImGuiColorEditFlags.NoInputs))
                {
                    _currentObject.TextMeshOutlineColor = new vec4(outlineColor.X, outlineColor.Y, outlineColor.Z, outlineColor.W);
                    Timeline?.RecordAutoKeyframe(_currentObject, "text.outline.r"); Timeline?.RecordAutoKeyframe(_currentObject, "text.outline.g");
                    Timeline?.RecordAutoKeyframe(_currentObject, "text.outline.b"); Timeline?.RecordAutoKeyframe(_currentObject, "text.outline.a"); rebuild = true;
                }
                RegisterPropertyContext("text.outline.r", "text.outline.g", "text.outline.b", "text.outline.a");
                if (PropertyDragFloat(Localization.Label("text.panel.properties.outline_thickness", "Outline Thickness"), ref outlineThickness, 0.1f, 0f, 64f, "%.1f"))
                { _currentObject.TextMeshOutlineThickness = Math.Clamp(outlineThickness, 0f, 64f); Timeline?.RecordAutoKeyframe(_currentObject, "text.outline_thickness"); rebuild = true; }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) { _ctxPropertyPath = "text.outline_thickness"; _openPropContextMenu = true; }
            }

            if (ImGui.Checkbox(Localization.Label("text.panel.properties.3d_extruded", "3D (Extruded)"), ref extruded))
            {
                _currentObject.TextMeshExtruded = extruded;
                Timeline?.RecordAutoKeyframe(_currentObject, "text.extruded");
                rebuild = true;
            }
            RegisterPropertyContext("text.extruded");
            if (extruded)
            {
                if (PropertyDragFloat(Localization.Label("text.panel.properties.extrusion_depth", "Extrusion Depth"), ref extrusionDepth, 0.005f, 0.001f, 10f, "%.3f"))
                {
                    _currentObject.TextMeshExtrusionDepth = Math.Clamp(extrusionDepth, 0.001f, 10f);
                    Timeline?.RecordAutoKeyframe(_currentObject, "text.extrusion_depth");
                    rebuild = true;
                }
                RegisterPropertyContext("text.extrusion_depth");
            }
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.face_camera", "Face Camera"), ref faceCamera))
            {
                _currentObject.TextMeshFaceCamera = faceCamera;
                Timeline?.RecordAutoKeyframe(_currentObject, "text.face_camera");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("text.face_camera");
            if (rebuild)
            {
                _currentObject.TextMeshBaseString = baseText;
                _currentObject.TextMeshStringOverride = textOverride;
                _currentObject.TextMeshExtruded = extruded;
                _currentObject.TextMeshExtrusionDepth = Math.Clamp(extrusionDepth, 0.001f, 10f);
                TextMeshFactory.Rebuild(_currentObject, Gl);
                ProjectManager.Instance.SetDirty(true);
            }
        }

        RenderPathProperties();
        RenderFluidProperties();

        if (_currentObject is ProceduralEffectSceneObject procedural &&
            ImGui.CollapsingHeader(Localization.Label("text.effects.title", "Procedural Effect"), ImGuiTreeNodeFlags.DefaultOpen))
        {
            UiText.Disabled(Localization.T("text.effects.help"));
            foreach (var control in ProceduralEffectSettings.Controls)
            {
                float value = control.Read(procedural.Settings);
                string label = Localization.Label($"text.effects.{control.Key}", control.Label);
                bool changed;
                if (control.Key == "shape")
                {
                    int shape = (int)value;
                    string[] shapes = [Localization.T("text.effects.line"), Localization.T("text.effects.ring"), Localization.T("text.effects.helix")];
                    changed = ImGui.Combo(label, ref shape, shapes, shapes.Length);
                    value = shape;
                }
                else if (control.Key == "smooth")
                {
                    bool smooth = value >= 0.5f;
                    changed = ImGui.Checkbox(label, ref smooth);
                    value = smooth ? 1f : 0f;
                }
                else if (control.Discrete)
                {
                    int number = (int)value;
                    changed = PropertyDragInt(label, ref number, control.Step, (int)control.Min, (int)control.Max);
                    value = number;
                }
                else
                    changed = PropertyDragFloat(label, ref value, control.Step, control.Min, control.Max, "%.3f");

                if (changed)
                {
                    procedural.Settings = control.Set(procedural.Settings, value);
                    Timeline?.RecordAutoKeyframe(procedural, control.Path);
                    ProjectManager.Instance.SetDirty(true);
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _ctxPropertyPath = control.Path;
                    _openPropContextMenu = true;
                }
            }
        }

        if (_currentObject is ParticleSpawnerSceneObject presetSpawner && presetSpawner.Preset != null)
            RenderParticlePresetProperties(presetSpawner);

        if (_currentObject is ParticleSpawnerSceneObject particleSpawner && particleSpawner.Preset == null &&
            ImGui.CollapsingHeader(Localization.Label("text.panel.properties.particles", "Particles"), ImGuiTreeNodeFlags.DefaultOpen))
        {
            EnsureObjectLibraryInitialized(ProjectManager.Instance.Manifest);

            var sourceEntries = new List<ProjectSceneObjectEntry>();
            CollectParticleSourceEntries(ProjectManager.Instance.Manifest.ObjectLibrary, sourceEntries);
            sourceEntries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

            var selectedSource = FindLibraryEntryById(sourceEntries, particleSpawner.ParticleLibraryEntryId);
            string selectedLabel = selectedSource == null
                ? "(none)"
                : $"{selectedSource.Name} [{selectedSource.ObjectType}]";

            if (ImGui.BeginCombo(Localization.Label("text.common.particle_source", "Particle Source"), selectedLabel == "(none)" ? Localization.T("text.panel.properties.none") : selectedLabel))
            {
                bool noneSelected = string.IsNullOrWhiteSpace(particleSpawner.ParticleLibraryEntryId);
                if (ImGui.Selectable(Localization.Label("text.panel.properties.none", "(none)"), noneSelected))
                {
                    particleSpawner.SetParticleSource("", "");
                    ProjectManager.Instance.SetDirty(true);
                }

                foreach (var entry in sourceEntries)
                {
                    bool isSelected = string.Equals(entry.LibraryEntryId, particleSpawner.ParticleLibraryEntryId, StringComparison.OrdinalIgnoreCase);
                    string option = $"{entry.Name} [{entry.ObjectType}]##{entry.LibraryEntryId}";
                    if (ImGui.Selectable(option, isSelected))
                    {
                        particleSpawner.SetParticleSource(entry.LibraryEntryId, entry.Name);
                        ProjectManager.Instance.SetDirty(true);
                    }

                    if (isSelected)
                        ImGui.SetItemDefaultFocus();
                }

                ImGui.EndCombo();
            }

            bool emitting = particleSpawner.Emitting;
            if (ImGui.Checkbox(Localization.Label("text.common.emitting", "Emitting"), ref emitting))
            {
                particleSpawner.Emitting = emitting;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.emitting");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.emitting");

            bool oneShot = particleSpawner.OneShot;
            if (ImGui.Checkbox(Localization.Label("text.common.one_shot", "One Shot"), ref oneShot))
            {
                particleSpawner.OneShot = oneShot;
                particleSpawner.ResetRuntime();
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.one_shot");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.one_shot");

            bool topLevelParticles = particleSpawner.TopLevelParticles;
            if (ImGui.Checkbox(Localization.Label("text.common.top_level_particles", "Top Level Particles"), ref topLevelParticles))
            {
                particleSpawner.TopLevelParticles = topLevelParticles;
                particleSpawner.ResetRuntime();
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.top_level_particles");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.top_level_particles");

            int amount = particleSpawner.Amount;
            if (InputIntEditor("Amount", ref amount, 1, 10, 1, 10000))
            {
                particleSpawner.Amount = amount;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.amount");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.amount");

            float spawnRate = particleSpawner.SpawnRate;
            if (InputFloatEditor("Spawn Rate", ref spawnRate, 0.1f, 0f, 10000f, "%.2f"))
            {
                particleSpawner.SpawnRate = spawnRate;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.spawn_rate");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.spawn_rate");

            float lifeMin = particleSpawner.LifetimeMin;
            if (InputFloatEditor("Lifetime Min", ref lifeMin, 0.01f, 0.01f, 120f, "%.2f"))
            {
                particleSpawner.LifetimeMin = lifeMin;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.lifetime_min");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.lifetime_min");

            float lifeMax = particleSpawner.LifetimeMax;
            if (InputFloatEditor("Lifetime Max", ref lifeMax, 0.01f, 0.01f, 120f, "%.2f"))
            {
                particleSpawner.LifetimeMax = lifeMax;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.lifetime_max");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.lifetime_max");

            float simSpeed = particleSpawner.SimulationSpeed;
            if (InputFloatEditor("Simulation Speed", ref simSpeed, 0.01f, 0f, 32f, "%.2f"))
            {
                particleSpawner.SimulationSpeed = simSpeed;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.simulation_speed");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.simulation_speed");

            float linearDamping = particleSpawner.LinearDamping;
            if (InputFloatEditor("Linear Damping", ref linearDamping, 0.01f, 0f, 100f, "%.3f"))
            {
                particleSpawner.LinearDamping = linearDamping;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.linear_damping");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.linear_damping");

            float angularDamping = particleSpawner.AngularDamping;
            if (InputFloatEditor("Angular Damping", ref angularDamping, 0.01f, 0f, 100f, "%.3f"))
            {
                particleSpawner.AngularDamping = angularDamping;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.angular_damping");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.angular_damping");

            string[] shapeOptions = { Localization.T("text.panel.properties.box"), Localization.T("text.common.sphere") };
            int emissionShape = particleSpawner.EmissionShape == ParticleEmissionShape.Sphere ? 1 : 0;
            if (ImGui.Combo(Localization.Label("text.common.emission_shape", "Emission Shape"), ref emissionShape, shapeOptions, shapeOptions.Length))
            {
                particleSpawner.EmissionShape = emissionShape == 1
                    ? ParticleEmissionShape.Sphere
                    : ParticleEmissionShape.Box;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.emission_shape");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.emission_shape");

            vec3 spawnExtents = particleSpawner.SpawnBoxExtents;
            if (EditVec3Editor(_currentObject, "particleSpawnExtents", ref spawnExtents, 0.01f, 0f, 1000f, "%.3f", "Spawn Extents", "particle.spawn_extents"))
            {
                particleSpawner.SpawnBoxExtents = spawnExtents;
                ProjectManager.Instance.SetDirty(true);
            }

            bool directionalEmission = particleSpawner.UseDirectionalEmission;
            if (ImGui.Checkbox(Localization.Label("text.common.directional_emission", "Directional Emission"), ref directionalEmission))
            {
                particleSpawner.UseDirectionalEmission = directionalEmission;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.directional_emission");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.directional_emission");

            if (particleSpawner.UseDirectionalEmission)
            {
                vec3 direction = particleSpawner.Direction;
                if (EditVec3Editor(_currentObject, "particleDirection", ref direction, 0.01f, -1f, 1f, "%.3f", "Direction", "particle.direction"))
                {
                    particleSpawner.Direction = direction;
                    ProjectManager.Instance.SetDirty(true);
                }

                float spread = particleSpawner.SpreadDegrees;
                if (InputFloatEditor("Spread (degrees)", ref spread, 0.1f, 0f, 180f, "%.2f"))
                {
                    particleSpawner.SpreadDegrees = spread;
                    Timeline?.RecordAutoKeyframe(_currentObject, "particle.spread");
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterPropertyContext("particle.spread");

                float speedMin = particleSpawner.InitialSpeedMin;
                if (InputFloatEditor("Speed Min", ref speedMin, 0.01f, 0f, 10000f, "%.3f"))
                {
                    particleSpawner.InitialSpeedMin = speedMin;
                    Timeline?.RecordAutoKeyframe(_currentObject, "particle.speed_min");
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterPropertyContext("particle.speed_min");

                float speedMax = particleSpawner.InitialSpeedMax;
                if (InputFloatEditor("Speed Max", ref speedMax, 0.01f, 0f, 10000f, "%.3f"))
                {
                    particleSpawner.InitialSpeedMax = speedMax;
                    Timeline?.RecordAutoKeyframe(_currentObject, "particle.speed_max");
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterPropertyContext("particle.speed_max");
            }
            else
            {
                vec3 velocityMin = particleSpawner.InitialVelocityMin;
                if (EditVec3Editor(_currentObject, "particleVelMin", ref velocityMin, 0.01f, -1000f, 1000f, "%.3f", "Velocity Min", "particle.velocity_min"))
                {
                    particleSpawner.InitialVelocityMin = velocityMin;
                    ProjectManager.Instance.SetDirty(true);
                }

                vec3 velocityMax = particleSpawner.InitialVelocityMax;
                if (EditVec3Editor(_currentObject, "particleVelMax", ref velocityMax, 0.01f, -1000f, 1000f, "%.3f", "Velocity Max", "particle.velocity_max"))
                {
                    particleSpawner.InitialVelocityMax = velocityMax;
                    ProjectManager.Instance.SetDirty(true);
                }
            }

            vec3 gravity = particleSpawner.Gravity;
            if (EditVec3Editor(_currentObject, "particleGravity", ref gravity, 0.01f, -1000f, 1000f, "%.3f", "Gravity", "particle.gravity"))
            {
                particleSpawner.Gravity = gravity;
                ProjectManager.Instance.SetDirty(true);
            }

            vec3 rotMin = particleSpawner.InitialRotationMinDegrees;
            if (EditVec3Editor(_currentObject, "particleRotMin", ref rotMin, 0.5f, -3600f, 3600f, "%.2f", "Initial Rotation Min", "particle.rotation_min"))
            {
                particleSpawner.InitialRotationMinDegrees = rotMin;
                ProjectManager.Instance.SetDirty(true);
            }

            vec3 rotMax = particleSpawner.InitialRotationMaxDegrees;
            if (EditVec3Editor(_currentObject, "particleRotMax", ref rotMax, 0.5f, -3600f, 3600f, "%.2f", "Initial Rotation Max", "particle.rotation_max"))
            {
                particleSpawner.InitialRotationMaxDegrees = rotMax;
                ProjectManager.Instance.SetDirty(true);
            }

            vec3 angVelMin = particleSpawner.AngularVelocityMinDegrees;
            if (EditVec3Editor(_currentObject, "particleAngVelMin", ref angVelMin, 0.5f, -3600f, 3600f, "%.2f", "Angular Velocity Min", "particle.angular_velocity_min"))
            {
                particleSpawner.AngularVelocityMinDegrees = angVelMin;
                ProjectManager.Instance.SetDirty(true);
            }

            vec3 angVelMax = particleSpawner.AngularVelocityMaxDegrees;
            if (EditVec3Editor(_currentObject, "particleAngVelMax", ref angVelMax, 0.5f, -3600f, 3600f, "%.2f", "Angular Velocity Max", "particle.angular_velocity_max"))
            {
                particleSpawner.AngularVelocityMaxDegrees = angVelMax;
                ProjectManager.Instance.SetDirty(true);
            }

            float startScaleMin = particleSpawner.StartScaleMin;
            if (InputFloatEditor("Start Scale Min", ref startScaleMin, 0.01f, 0.001f, 1000f, "%.3f"))
            {
                particleSpawner.StartScaleMin = startScaleMin;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.start_scale_min");
                ProjectManager.Instance.SetDirty(true);
            }

            float startScaleMax = particleSpawner.StartScaleMax;
            if (InputFloatEditor("Start Scale Max", ref startScaleMax, 0.01f, 0.001f, 1000f, "%.3f"))
            {
                particleSpawner.StartScaleMax = startScaleMax;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.start_scale_max");
                ProjectManager.Instance.SetDirty(true);
            }

            float endScaleMin = particleSpawner.EndScaleMin;
            if (InputFloatEditor("End Scale Min", ref endScaleMin, 0.01f, 0.001f, 1000f, "%.3f"))
            {
                particleSpawner.EndScaleMin = endScaleMin;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.end_scale_min");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.end_scale_min");

            float endScaleMax = particleSpawner.EndScaleMax;
            if (InputFloatEditor("End Scale Max", ref endScaleMax, 0.01f, 0.001f, 1000f, "%.3f"))
            {
                particleSpawner.EndScaleMax = endScaleMax;
                Timeline?.RecordAutoKeyframe(_currentObject, "particle.end_scale_max");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("particle.end_scale_max");

            UiText.Disabled(Localization.Format("text.panel.properties.active_particles", particleSpawner.ActiveParticleCount));

            if (ImGui.Button(Localization.Label("text.panel.properties.restart_particles", "Restart Particles")))
            {
                particleSpawner.ResetRuntime();
            }
        }

        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.property_inheritance", "Property Inheritance")))
        {
            void InheritanceCheckbox(string label, Func<SceneObject, bool> getValue, Action<SceneObject, bool> apply, bool material = true)
            {
                void Apply(SceneObject obj, bool value)
                {
                    apply(obj, value);
                    if (material)
                    {
                        obj.UsePropertyInheritance = true;
                        obj.PropagateMaterialSettingsToChildren();
                    }
                }
                bool value = getValue(_currentObject);
                if (ImGui.Checkbox(label, ref value))
                {
                    ApplyToSelectedObjects(obj => Apply(obj, value));
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterObjectPropertyContext(label, getValue, Apply);
            }

            if (_currentObject.Parent is MiBoneSceneObject { BendParameters: not null })
            {
                bool internalPart = _currentObject is MiBoneSceneObject;
                ImGui.BeginDisabled(internalPart);
                InheritanceCheckbox(Localization.Label("text.panel.properties.lock_to_bent_half", "Lock to Bent Half"),
                    obj => obj is MiBoneSceneObject ? obj.LockBend > 0f : obj.LockToBentHalf,
                    (obj, value) =>
                    {
                        if (obj is not MiBoneSceneObject)
                            obj.LockToBentHalf = value;
                    }, material: false);
                ImGui.EndDisabled();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    UiText.Tooltip(Localization.T(internalPart
                        ? "text.panel.properties.lock_to_bent_half_model_help"
                        : "text.panel.properties.lock_to_bent_half_help"));
            }

            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_alpha", "Inherit Alpha"),
                obj => obj.InheritAlpha, (obj, value) => obj.InheritAlpha = value);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_color", "Inherit Color"),
                obj => obj.InheritColor, (obj, value) => obj.InheritColor = value);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_texture", "Inherit Texture"),
                obj => obj.InheritTexture, (obj, value) => obj.InheritTexture = value);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_surface", "Inherit Surface"),
                obj => obj.InheritSurface, (obj, value) => obj.InheritSurface = value);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_subsurface", "Inherit Subsurface"),
                obj => obj.InheritSubsurface, (obj, value) => obj.InheritSubsurface = value);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_glow_color", "Inherit Glow Color"),
                obj => obj.InheritGlowColor, (obj, value) => obj.InheritGlowColor = value);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_select", "Inherit Selection"),
                obj => obj.InheritSelect, (obj, value) => obj.InheritSelect = value, material: false);
            InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_modifiers", "Inherit Modifiers"),
                obj => obj.InheritModifiers, (obj, value) => obj.InheritModifiers = value, material: false);
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.properties.inherit_modifiers_help"));
            if (_currentObject is CharacterSceneObject poseModel &&
                poseModel.BoneObjects.Values.Any(bone => bone is MiBoneSceneObject))
            {
                InheritanceCheckbox(Localization.Label("text.panel.properties.inherit_pose", "Inherit Pose"),
                    obj => obj.InheritPose, (obj, value) =>
                    {
                        if (obj is CharacterSceneObject model &&
                            model.BoneObjects.Values.Any(bone => bone is MiBoneSceneObject))
                            model.InheritPose = value;
                    }, material: false);
                if (ImGui.IsItemHovered())
                    UiText.Tooltip(Localization.T("text.panel.properties.inherit_pose_help"));
                if (poseModel.Parent is not CharacterSceneObject parentModel ||
                    !parentModel.BoneObjects.Values.Any(bone => bone is MiBoneSceneObject))
                    ImGui.TextWrapped(Localization.T("text.panel.properties.inherit_pose_parent_hint"));
            }
        }

        // ── Material ──────────────────────────────────────────────────────────
        if (_currentObject is CameraSceneObject materialCamera &&
            ImGui.CollapsingHeader(Localization.Label("text.panel.properties.material", "Material")))
            DrawCameraMaterialControls(materialCamera);

        bool isLight = _currentObject is LightSceneObject || _currentObject is CameraSceneObject;
        if (!isLight && ImGui.CollapsingHeader(Localization.Label("text.panel.properties.material", "Material")))
        {
            // Ensure MaterialSettings exists when we need to write
            EnsureMaterialSettings();
            var mat = _currentObject.MaterialSettings;
            var materialObject = _currentObject;
            if (materialObject.Visuals.Any(mesh => !mesh.PickOnly && !mesh.IsTextAlphaMask && !mesh.EndPortalSurface))
                DrawShaderGraphControls(materialObject);

            bool supportsResourcePack = string.Equals(_currentObject.SpawnCategory, "Blocks", StringComparison.Ordinal) ||
                                        string.Equals(_currentObject.SpawnCategory, "Scenery", StringComparison.Ordinal);
            bool supportsItemImage = string.Equals(_currentObject.SpawnCategory, "Items", StringComparison.Ordinal);

            if (SupportsAlbedoTexture(_currentObject))
            {
                DrawPbrMaterialImport();
                RefreshLoadedTextures();
            }
            mat = _currentObject.MaterialSettings;

            if (!string.IsNullOrEmpty(_pbrImportError))
                ImGui.TextWrapped(_pbrImportError);

            if (ImGui.TreeNodeEx(Localization.Label("text.panel.properties.material_base_color_texture", "Base Color & Texture"),
                ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen))
            {
                if (supportsItemImage)
                {
                    var atlasSource = GetObjectItemAtlasSource(_currentObject);
                    var localItemSheetKeys = atlasSource == ItemAtlasSource.LocalAtlas
                        ? GetLocalItemSheetKeys(_currentObject).ToList()
                        : null;

                    string currentKey = !string.IsNullOrWhiteSpace(_currentObject.ItemTileKey)
                                        ? _currentObject.ItemTileKey
                                        : ExtractItemTileKeyFromObjectType(_currentObject.ObjectType)
                                        ?? (atlasSource == ItemAtlasSource.LocalAtlas
                                            ? localItemSheetKeys?.FirstOrDefault().Key
                                            : GetItemAtlasKeys(atlasSource).FirstOrDefault())
                                        ?? "";

                    string atlasLabel = atlasSource switch
                    {
                        ItemAtlasSource.BlockAtlas => "Block Atlas",
                        ItemAtlasSource.LocalAtlas => "Local Atlas",
                        _ => "Item Atlas"
                    };
                    if (ImGui.BeginCombo(Localization.Label("text.common.item_atlas", "Item Atlas"), Localization.DisplayText(atlasLabel)))
                    {
                        bool useLocal = atlasSource == ItemAtlasSource.LocalAtlas;
                        if (_currentObject.TemporaryItemSheetColumns > 0 && _currentObject.TemporaryItemSheetRows > 0 &&
                            ImGui.Selectable(Localization.Label("text.panel.properties.local_atlas", "Local Atlas"), useLocal))
                        {
                            atlasSource = ItemAtlasSource.LocalAtlas;
                            localItemSheetKeys = GetLocalItemSheetKeys(_currentObject).ToList();
                            currentKey = localItemSheetKeys.FirstOrDefault().Key ?? currentKey;
                        }

                        bool useItem = atlasSource == ItemAtlasSource.ItemAtlas;
                        if (ImGui.Selectable(Localization.Label("text.common.item_atlas", "Item Atlas"), useItem))
                        {
                            atlasSource = ItemAtlasSource.ItemAtlas;
                            _currentObject.TextureType = "item";
                            currentKey = GetItemAtlasKeys(atlasSource).FirstOrDefault() ?? currentKey;
                        }

                        bool useBlock = atlasSource == ItemAtlasSource.BlockAtlas;
                        if (ImGui.Selectable(Localization.Label("text.common.block_atlas", "Block Atlas"), useBlock))
                        {
                            atlasSource = ItemAtlasSource.BlockAtlas;
                            _currentObject.TextureType = "block";
                            currentKey = GetItemAtlasKeys(atlasSource).FirstOrDefault() ?? currentKey;
                        }

                        ImGui.EndCombo();
                    }

                    ImGui.TextUnformatted(Localization.T("text.panel.properties.item_image"));
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##ItemImageKey", string.IsNullOrWhiteSpace(currentKey) ? Localization.T("text.panel.properties.none") : currentKey))
                    {
                        if (atlasSource == ItemAtlasSource.LocalAtlas)
                        {
                            localItemSheetKeys ??= GetLocalItemSheetKeys(_currentObject).ToList();
                            foreach (var entry in localItemSheetKeys)
                            {
                                bool selected = string.Equals(entry.Key, currentKey, StringComparison.Ordinal);
                                string label = Localization.Format("text.panel.properties.column_row", entry.Column, entry.Row + 1) + $"###Column {entry.Column}, Row {entry.Row + 1}##{entry.Key}";
                                if (ImGui.Selectable(label, selected))
                                {
                                    _currentObject.TextureType = "local";
                                    if (SpawnMenu != null && SpawnMenu.ApplyTemporaryItemSheetSlotToSpawnedObject(_currentObject, entry.Column, entry.Row))
                                    {
                                        ProjectManager.Instance.SetDirty(true);
                                        currentKey = _currentObject.ItemTileKey;
                                    }
                                }
                                if (selected)
                                    ImGui.SetItemDefaultFocus();
                            }
                        }
                        else
                        {
                            foreach (string key in GetItemAtlasKeys(atlasSource))
                            {
                                bool selected = string.Equals(key, currentKey, StringComparison.Ordinal);
                                if (ImGui.Selectable(key, selected))
                                {
                                    if (SpawnMenu != null && SpawnMenu.ApplyItemTextureToSpawnedObject(_currentObject, atlasSource, key))
                                    {
                                        ProjectManager.Instance.SetDirty(true);
                                        currentKey = key;
                                    }
                                }
                                if (selected)
                                    ImGui.SetItemDefaultFocus();
                            }
                        }

                        ImGui.EndCombo();
                    }

                    if (ImGui.Button(Localization.Label("text.common.load_custom_image", "Load custom image...##ItemMaterialCustom"), new Vector2(-1, 0)))
                    {
                        string? customKey = SpawnMenu?.ImportCustomItemImageFromDialogForProperties();
                        if (!string.IsNullOrWhiteSpace(customKey) &&
                            SpawnMenu != null &&
                            SpawnMenu.ApplyItemTextureToSpawnedObject(_currentObject, ItemAtlasSource.ItemAtlas, customKey))
                        {
                            ProjectManager.Instance.SetDirty(true);
                        }
                    }

                    if (_currentObject.TemporaryItemSheetColumns > 0 && _currentObject.TemporaryItemSheetRows > 0)
                    {
                        ImGui.SeparatorText(Localization.T("text.panel.properties.item_sheet_slot"));

                        int slotColumn = _currentObject.TemporaryItemSheetColumnIndex;
                        int slotRow = _currentObject.TemporaryItemSheetRowIndex;
                        bool slotChanged = false;

                        ImGui.PushItemWidth(-ImGui.CalcTextSize(Localization.T("text.panel.properties.row")).X - ImGui.GetStyle().ItemInnerSpacing.X * 2);

                        if (InputIntEditor("Column##itemSlotColumn", ref slotColumn, 1, 4, 0, _currentObject.TemporaryItemSheetColumns - 1))
                            slotChanged = true;
                        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        {
                            _ctxPropertyPath = "item.slot";
                            _ctxMenuPos = ImGui.GetMousePos();
                            _openPropContextMenu = true;
                        }

                        if (InputIntEditor("Row##itemSlotRow", ref slotRow, 1, 4, 0, _currentObject.TemporaryItemSheetRows - 1))
                            slotChanged = true;
                        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                        {
                            _ctxPropertyPath = "item.custom_slot";
                            _ctxMenuPos = ImGui.GetMousePos();
                            _openPropContextMenu = true;
                        }

                        ImGui.PopItemWidth();

                        if (slotChanged)
                            ApplyTemporaryItemSheetSlot(slotColumn, slotRow);
                    }

                    ImGui.Spacing();
                }

                if (supportsResourcePack)
                {
                    string candidateSelection = MinecraftDataLoader.NormalizeResourcePackStack(_currentObject.ResourcePackId);
                    var packIds = MinecraftDataLoader.GetAvailableResourcePackIds().ToList();
                    if (ResourcePackStackSelector.Render("ObjectResourcePacks", ref candidateSelection, "Resource Packs:", packIds) &&
                        SpawnMenu != null && SpawnMenu.ApplyResourcePackToSpawnedObject(_currentObject, candidateSelection))
                    {
                        ProjectManager.Instance.SetDirty(true);
                    }

                    ImGui.Spacing();
                }

                // Albedo texture (for renderable geometry)
                if (SupportsAlbedoTexture(_currentObject))
                {
                    ImGui.TextUnformatted(Localization.T("text.panel.properties.albedo_texture"));

                    uint currentTextureId = GetDisplayedAlbedoTextureId(_currentObject);

                    // Build list of available textures for dropdown
                    string currentLabel = Localization.T("text.panel.properties.none");
                    var cameraTextures = Viewport?.GetSpawnedCamerasPublic() ?? [];
                    var selectedCameraTexture = cameraTextures.FirstOrDefault(camera =>
                        string.Equals(camera.ObjectId, _currentObject.CameraTextureObjectId, StringComparison.Ordinal));
                    if (selectedCameraTexture != null)
                    {
                        currentLabel = selectedCameraTexture.Name;
                    }
                    else if (!string.IsNullOrWhiteSpace(_currentObject.AlbedoTexturePath))
                    {
                        string fullPath = ProjectManager.Instance.ResolveAssetPath(_currentObject.AlbedoTexturePath);
                        currentLabel = TextureSheetPicker.Label(fullPath);
                    }
                    else if (currentTextureId != 0)
                    {
                        string? texturePath = MineImatorLoader.Instance.GetTexturePath(currentTextureId);
                        if (texturePath == null) _loadedTexturePathCache.TryGetValue(currentTextureId, out texturePath);
                        currentLabel = Path.GetFileName(texturePath ?? $"Texture_{currentTextureId}");
                    }

                    // Texture dropdown
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##AlbedoTextureCombo", currentLabel))
                    {
                        // "None" option
                        bool hasAssignedTexture = selectedCameraTexture != null ||
                                                  currentTextureId != 0 ||
                                                  !string.IsNullOrWhiteSpace(_currentObject.AlbedoTexturePath);
                        if (ImGui.Selectable(Localization.Label("text.panel.properties.none", "(none)"), !hasAssignedTexture))
                        {
                            // Clear texture from all meshes
                            foreach (var mesh in _currentObject.Visuals)
                            {
                                if (mesh.TextureId != 0)
                                {
                                    mesh.TextureId = 0;
                                }
                            }
                            _currentObject.AlbedoTexturePath = "";
                            _currentObject.CameraTextureObjectId = "";
                            _currentObject.RefreshInheritedMaterials();
                            ProjectManager.Instance.SetDirty(true);
                        }

                        // Camera views are named exactly like their scene-tree objects.
                        foreach (var camera in cameraTextures)
                        {
                            bool selected = ReferenceEquals(camera, selectedCameraTexture);
                            if (ImGui.Selectable(camera.Name, selected))
                            {
                                _currentObject.CameraTextureObjectId = camera.ObjectId;
                                _currentObject.AlbedoTexturePath = "";
                                ProjectManager.Instance.SetDirty(true);
                            }
                            if (selected) ImGui.SetItemDefaultFocus();
                        }

                        if (cameraTextures.Count > 0)
                            ImGui.Separator();

                        // Show all loaded/imported textures as options
                        foreach (var (texId, path) in _loadedTexturePathCache)
                        {
                            if (texId == 0) continue;
                            if (TextureSheetPicker.IsGeneratedTile(path)) continue;
                            string label = Path.GetFileName(path);
                            bool selected = (currentTextureId == texId);
                            if (ImGui.Selectable(label, selected))
                            {
                                if (ProjectManager.Instance.FindTextureSheet(path) != null)
                                {
                                    ApplySheetSelection(path, selectedPath => OnLoadAlbedoTextureForObject(_currentObject, selectedPath));
                                    continue;
                                }
                                _currentObject.CameraTextureObjectId = "";
                                // Check if this is an actual loaded texture or just an imported file
                                bool isLoadedTexture = false;
                                foreach (var mesh in _currentObject.Visuals)
                                {
                                    if (mesh.TextureId == texId)
                                    {
                                        isLoadedTexture = true;
                                        break;
                                    }
                                }

                                if (isLoadedTexture)
                                {
                                    // Already loaded, just set it
                                    foreach (var mesh in _currentObject.Visuals)
                                    {
                                        mesh.TextureId = texId;
                                    }
                                    if (!string.IsNullOrEmpty(path))
                                    {
                                        _currentObject.AlbedoTexturePath = ProjectManager.Instance.ToProjectRelativePath(path);
                                    }
                                }
                                else
                                {
                                    // File hasn't been loaded yet, load it now
                                    if (File.Exists(path))
                                    {
                                        OnLoadAlbedoTextureForObject(_currentObject, path);
                                    }
                                }
                                ProjectManager.Instance.SetDirty(true);
                            }
                            if (selected)
                                ImGui.SetItemDefaultFocus();
                        }

                        ImGui.EndCombo();
                    }

                    if (ImGui.Button(Localization.Label("text.panel.properties.load_new_texture", "Load new texture...##AlbedoTexture"), new Vector2(-1, 0)))
                    {
                        var target = _currentObject;
                        RequestTextureImport(path => OnLoadAlbedoTextureForObject(target, path));
                    }
                    DrawTextureSheetPicker("AlbedoSheet", _currentObject.AlbedoTexturePath,
                        path => OnLoadAlbedoTextureForObject(_currentObject, path));

                    if ((currentTextureId != 0 || !string.IsNullOrEmpty(_currentObject.AlbedoTexturePath) ||
                         !string.IsNullOrEmpty(_currentObject.CameraTextureObjectId)) &&
                        ImGui.Button(Localization.Label("text.panel.properties.clear_texture", "Clear texture##AlbedoTextureClear"), new Vector2(-1, 0)))
                    {
                        foreach (var mesh in _currentObject.Visuals.Where(mesh => mesh.TextureId != 0))
                        {
                            mesh.TextureId = 0;
                        }
                        _currentObject.AlbedoTexturePath = "";
                        _currentObject.CameraTextureObjectId = "";
                        _currentObject.RefreshInheritedMaterials();
                        ProjectManager.Instance.SetDirty(true);
                    }

                    ImGui.Spacing();
                }

                // Alpha – skip for BoneSceneObject
                if (_currentObject is not BoneSceneObject)
                {
                    float alpha = mat?.AlbedoColor.a ?? 1f;
                    ImGui.SetNextItemWidth(-60f);
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.material_opacity", "Alpha"), ref alpha, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.AlbedoColor = new vec4(m.AlbedoColor.r, m.AlbedoColor.g, m.AlbedoColor.b, alpha),
                            alphaOnly: true);
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        _ctxPropertyPath = "material.alpha";
                        _ctxMenuPos = ImGui.GetMousePos();
                        _openPropContextMenu = true;
                    }
                    ImGui.SameLine();
                    ImGui.TextUnformatted(alpha.ToString("F2"));
                }

                // Albedo color
                {
                    vec4 ac = mat?.AlbedoColor ?? new vec4(1f, 1f, 1f, 1f);
                    var vec4 = new Vector4(ac.r, ac.g, ac.b, ac.a);
                    if (ImGui.ColorEdit4(Localization.Label("text.panel.properties.material_base_color", "Albedo"), ref vec4, ImGuiColorEditFlags.NoInputs))
                    {
                        ApplyMaterialEdit(m => m.AlbedoColor = new vec4(vec4.X, vec4.Y, vec4.Z, vec4.W));
                    }
                    RegisterMaterialPropertyContext("material.albedo", m => m.AlbedoColor, (m, color) =>
                        m.AlbedoColor = new vec4(
                            Math.Clamp(color.x, 0f, 1f), Math.Clamp(color.y, 0f, 1f),
                            Math.Clamp(color.z, 0f, 1f), Math.Clamp(color.w, 0f, 1f)), new vec4(1f));
                }

                // Mine-imator-style multiplicative blend colour.
                {
                    vec4 bc = mat?.BlendColor ?? new vec4(1f, 1f, 1f, 1f);
                    var color = new Vector3(bc.r, bc.g, bc.b);
                    if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.blend_color", "Blend Color"), ref color, ImGuiColorEditFlags.NoInputs))
                    {
                        ApplyMaterialEdit(m => m.BlendColor = new vec4(color.X, color.Y, color.Z, 1f));
                    }
                    RegisterPropertyContext("material.blend.r", "material.blend.g", "material.blend.b");
                }

                DrawMaterialColorAdjustments(mat?.ColorAdjustments ?? new MaterialColorAdjustments(), "material",
                    (key, value) => ApplyMaterialEdit(m => m.ColorAdjustments[key] = value));

                // Mix colour uses its alpha channel as the interpolation amount.
                {
                    vec4 mc = mat?.MixColor ?? new vec4(0f, 0f, 0f, 0f);
                    var color = new Vector3(mc.r, mc.g, mc.b);
                    if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.mix_color", "Mix Color"), ref color, ImGuiColorEditFlags.NoInputs))
                    {
                        ApplyMaterialEdit(m => m.MixColor = new vec4(color.X, color.Y, color.Z, m.MixColor.a));
                    }
                    RegisterPropertyContext("material.mix.r", "material.mix.g", "material.mix.b");

                    float mixAmount = mc.a;
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.mix_amount", "Mix Amount"), ref mixAmount, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.MixColor = new vec4(m.MixColor.r, m.MixColor.g, m.MixColor.b, mixAmount));
                    }
                    RegisterPropertyContext("material.mix_percent");
                }

                ImGui.TreePop();
            }

            if (ImGui.TreeNodeEx(Localization.Label("text.panel.properties.material_surface", "Surface"),
                ImGuiTreeNodeFlags.SpanAvailWidth | ImGuiTreeNodeFlags.DefaultOpen))
            {
                // Metallic
                {
                    float metallic = mat?.Metallic ?? 0f;
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.metallic", "Metallic"), ref metallic, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.Metallic = metallic);
                    }
                    RegisterPropertyContext("material.metallic");
                }

                // Roughness
                {
                    float roughness = mat?.Roughness ?? 0.5f;
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.roughness", "Roughness"), ref roughness, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.Roughness = roughness);
                    }
                    RegisterPropertyContext("material.roughness");
                }

                // Reflection and transmission use the scene drawn before this surface.
                {
                    float reflection = mat?.Reflection ?? 0f;
                    if (ImGui.SliderFloat(Localization.DisplayLabel("Reflection##materialReflection"), ref reflection, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.Reflection = reflection);
                    }
                    RegisterPropertyContext("material.reflection");

                    float transmission = mat?.Transmission ?? 0f;
                    if (ImGui.SliderFloat(Localization.DisplayLabel("Transmission##materialTransmission"), ref transmission, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.Transmission = transmission);
                    }
                    RegisterPropertyContext("material.transmission");

                    float ior = mat?.Ior ?? 1.45f;
                    if (ImGui.SliderFloat(Localization.DisplayLabel("Index of Refraction##materialIor"), ref ior, 1f, 4f))
                    {
                        ApplyMaterialEdit(m => m.Ior = ior);
                    }
                    RegisterPropertyContext("material.ior");

                    float specular = mat?.Specular ?? 0.5f;
                    if (ImGui.SliderFloat(Localization.DisplayLabel("Specular##materialSpecular"), ref specular, 0f, 1f))
                    {
                        ApplyMaterialEdit(m => m.Specular = specular);
                    }
                    RegisterPropertyContext("material.specular");

                    float refractionDepth = mat?.RefractionDepth ?? 0.2f;
                    if (ImGui.SliderFloat(Localization.DisplayLabel("Refraction Depth##materialRefractionDepth"), ref refractionDepth, 0f, 16f))
                    {
                        ApplyMaterialEdit(m => m.RefractionDepth = refractionDepth);
                    }
                    RegisterPropertyContext("material.refraction_depth");
                }

                // Alpha Mode
                {
                    int alphaMode = (int)(mat?.AlphaMode ?? MaterialAlphaMode.Blend);
                    string[] alphaModes = [
                        Localization.T("text.panel.properties.alpha_blend"),
                        Localization.T("text.panel.properties.alpha_clip"),
                        Localization.T("text.panel.properties.alpha_hashed")
                    ];
                    if (ImGui.Combo(Localization.Label("text.panel.properties.alpha_mode", "Alpha Mode"), ref alphaMode,
                            alphaModes, alphaModes.Length))
                    {
                        ApplyMaterialEdit(m => m.AlphaMode = (MaterialAlphaMode)alphaMode);
                    }

                    if (alphaMode == (int)MaterialAlphaMode.Clip)
                    {
                        float threshold = mat?.AlphaClipThreshold ?? 0.5f;
                        if (ImGui.SliderFloat(Localization.Label("text.panel.properties.alpha_clip_threshold", "Clip Threshold"),
                                ref threshold, 0f, 1f))
                        {
                            ApplyMaterialEdit(m => m.AlphaClipThreshold = threshold);
                        }
                    }
                }

                // Double Sided
                {
                    bool doubleSided = mat?.DoubleSided ?? false;
                    if (ImGui.Checkbox(Localization.Label("text.panel.properties.double_sided", "Double Sided"), ref doubleSided))
                    {
                        ApplyMaterialEdit(m => m.DoubleSided = doubleSided);
                    }
                    RegisterMaterialPropertyContext("material.double_sided", m => m.DoubleSided, (m, value) => m.DoubleSided = value, false);
                }

                ImGui.TreePop();
            }

            if (SupportsAlbedoTexture(_currentObject) &&
                ImGui.TreeNodeEx(Localization.Label("text.panel.properties.material_surface_maps", "Surface Maps"), ImGuiTreeNodeFlags.SpanAvailWidth))
            {
                DrawPbrSurfaceControls();
                ImGui.TreePop();
            }

            if (ImGui.TreeNodeEx(Localization.Label("text.common.emission", "Material Emission"), ImGuiTreeNodeFlags.SpanAvailWidth))
            {
                // Emission enabled
                {
                    bool emissionEnabled = mat?.EmissionEnabled ?? false;
                    if (ImGui.Checkbox(Localization.Label("text.panel.properties.material_emission_enabled", "Emission"), ref emissionEnabled))
                    {
                        ApplyMaterialEdit(m => m.EmissionEnabled = emissionEnabled);
                    }
                    RegisterMaterialPropertyContext("material.emission_enabled", m => m.EmissionEnabled, (m, value) => m.EmissionEnabled = value, false);
                }

                // Auto emission from Minecraft block metadata (schema/block imports)
                {
                    bool autoEmission = mat?.AutoEmission ?? true;
                    if (ImGui.Checkbox(Localization.Label("text.panel.properties.auto_emission", "Auto Emission"), ref autoEmission))
                    {
                        ApplyMaterialEdit(m => m.AutoEmission = autoEmission, afterEdit: RebuildAutoEmission);
                    }
                    RegisterMaterialPropertyContext("material.auto_emission", m => m.AutoEmission,
                        (m, value) => m.AutoEmission = value, true, RebuildAutoEmission);
                }

                if (mat?.AutoEmission ?? true)
                {
                    vec4 autoColor = mat?.AutoEmissionColor ?? new vec4(1f);
                    var color = new Vector3(autoColor.r, autoColor.g, autoColor.b);
                    if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.auto_emission_color", "Auto Emission Color"), ref color, ImGuiColorEditFlags.NoInputs))
                    {
                        ApplyMaterialEdit(m => m.AutoEmissionColor = new vec4(color.X, color.Y, color.Z, 1f));
                    }
                    RegisterMaterialPropertyContext("material.auto_emission_color", m => m.AutoEmissionColor,
                        (m, value) => m.AutoEmissionColor = new vec4(
                            Math.Clamp(value.x, 0f, 1f), Math.Clamp(value.y, 0f, 1f),
                            Math.Clamp(value.z, 0f, 1f), 1f), new vec4(1f));
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Localization.T("text.panel.properties.auto_emission_color_tooltip"));

                    float autoEnergy = mat?.AutoEmissionEnergy ?? 1f;
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.auto_emission_energy", "Auto Emission Energy"), ref autoEnergy, 0f, 10f))
                    {
                        ApplyMaterialEdit(m => m.AutoEmissionEnergy = autoEnergy);
                    }
                    RegisterMaterialPropertyContext("material.auto_emission_energy", m => m.AutoEmissionEnergy,
                        (m, value) => m.AutoEmissionEnergy = Math.Clamp(value, 0f, 10f), 1f);
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(Localization.T("text.panel.properties.auto_emission_energy_tooltip"));
                }

                // Emission color (no alpha)
                if (mat?.EmissionEnabled == true)
                {
                    vec4 ec = mat?.EmissionColor ?? new vec4(0f, 0f, 0f, 1f);
                    var vec3 = new Vector3(ec.r, ec.g, ec.b);
                    if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.emission_color", "Emission Color"), ref vec3, ImGuiColorEditFlags.NoInputs))
                    {
                        ApplyMaterialEdit(m => m.EmissionColor = new vec4(vec3.X, vec3.Y, vec3.Z, 1f));
                    }
                    RegisterPropertyContext("material.glow.r", "material.glow.g", "material.glow.b");
                }

                // Emission energy
                if (mat?.EmissionEnabled == true)
                {
                    float emEnergy = mat?.EmissionEnergy ?? 1f;
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.emission_energy", "Emission Energy"), ref emEnergy, 0f, 10f))
                    {
                        ApplyMaterialEdit(m => m.EmissionEnergy = emEnergy);
                    }
                    RegisterMaterialPropertyContext("material.emission_energy", m => m.EmissionEnergy,
                        (m, value) => m.EmissionEnergy = Math.Clamp(value, 0f, 10f), 1f);
                }

                // Emission indirect-only toggle
                if (mat?.EmissionEnabled == true || (mat?.AutoEmission ?? true))
                {
                    bool emissionIndirectOnly = mat?.EmissionIndirectOnly ?? false;
                    if (ImGui.Checkbox(Localization.Label("text.panel.properties.emission_indirect_only", "Emission Indirect Only"), ref emissionIndirectOnly))
                    {
                        ApplyMaterialEdit(m => m.EmissionIndirectOnly = emissionIndirectOnly);
                    }
                    RegisterMaterialPropertyContext("material.emission_indirect_only", m => m.EmissionIndirectOnly,
                        (m, value) => m.EmissionIndirectOnly = value, false);
                }

                if (SupportsAlbedoTexture(_currentObject))
                    DrawAuxiliaryTextureSelector(false);

                ImGui.TreePop();
            }

            // Subsurface scattering controls (inspired by Mine-imator high-light shaders).
            if (ImGui.TreeNodeEx(Localization.Label("text.panel.properties.material_subsurface_scattering", "Subsurface Scattering"), ImGuiTreeNodeFlags.SpanAvailWidth))
            {
                float sss = mat?.Subsurface ?? 0f;
                if (PropertyDragFloat(Localization.Label("text.panel.properties.subsurface", "Subsurface"), ref sss, 0.1f, 0f, float.MaxValue, "%.2f px"))
                {
                    ApplyMaterialEdit(m => m.Subsurface = Math.Max(sss, 0f));
                }
                RegisterPropertyContext("material.subsurface");

                vec3 sssRadius = mat?.SubsurfaceRadius ?? vec3.Ones;
                var sssRadiusVec = new Vector3(sssRadius.x, sssRadius.y, sssRadius.z);
                if (PropertyDragFloat3(Localization.Label("text.panel.properties.subsurface_radius_rgb", "Subsurface Radius RGB"), ref sssRadiusVec, 0.01f, 0f, 4f))
                {
                    ApplyMaterialEdit(m => m.SubsurfaceRadius = new vec3(
                        Math.Max(0f, sssRadiusVec.X),
                        Math.Max(0f, sssRadiusVec.Y),
                        Math.Max(0f, sssRadiusVec.Z)));
                }
                RegisterPropertyContext("material.subsurface_radius.r", "material.subsurface_radius.g", "material.subsurface_radius.b");

                vec4 sssColor = mat?.SubsurfaceColor ?? new vec4(1f, 1f, 1f, 1f);
                var sssColorVec = new Vector3(sssColor.r, sssColor.g, sssColor.b);
                if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.subsurface_color", "Subsurface Color"), ref sssColorVec, ImGuiColorEditFlags.NoInputs))
                {
                    ApplyMaterialEdit(m => m.SubsurfaceColor = new vec4(sssColorVec.X, sssColorVec.Y, sssColorVec.Z, 1f));
                }
                RegisterPropertyContext("material.subsurface_color.r", "material.subsurface_color.g", "material.subsurface_color.b");

                float sssHighlight = mat?.SubsurfaceHighlight ?? 0.35f;
                if (ImGui.SliderFloat(Localization.Label("text.panel.properties.subsurface_highlight", "Subsurface Highlight"), ref sssHighlight, -0.95f, 0.95f))
                {
                    ApplyMaterialEdit(m => m.SubsurfaceHighlight = sssHighlight);
                }
                RegisterMaterialPropertyContext("material.subsurface_highlight", m => m.SubsurfaceHighlight,
                    (m, value) => m.SubsurfaceHighlight = Math.Clamp(value, -0.95f, 0.95f), 0.35f);

                float sssHighlightStrength = mat?.SubsurfaceHighlightStrength ?? 0.6f;
                if (ImGui.SliderFloat(Localization.Label("text.panel.properties.subsurface_highlight_strength", "Subsurface Highlight Strength"), ref sssHighlightStrength, 0f, 4f))
                {
                    ApplyMaterialEdit(m => m.SubsurfaceHighlightStrength = sssHighlightStrength);
                }
                RegisterMaterialPropertyContext("material.subsurface_highlight_strength", m => m.SubsurfaceHighlightStrength,
                    (m, value) => m.SubsurfaceHighlightStrength = Math.Clamp(value, 0f, 4f), 0.6f);
                ImGui.TreePop();
            }

            // Texture UV transform
            if (ImGui.TreeNodeEx(Localization.Label("text.panel.properties.material_texture_mapping", "Texture Mapping"), ImGuiTreeNodeFlags.SpanAvailWidth))
            {
                vec2 uvOffset = mat?.TextureOffset ?? vec2.Zero;
                var offset = new Vector2(uvOffset.x, uvOffset.y);
                if (PropertyDragFloat2(Localization.Label("text.panel.properties.texture_offset_hv", "Texture Offset HV"), ref offset, 0.01f))
                {
                    ApplyMaterialEdit(m => m.TextureOffset = new vec2(offset.X, offset.Y));
                }
                RegisterMaterialPropertyContext("material.texture_offset", m => m.TextureOffset,
                    (m, value) => m.TextureOffset = value, vec2.Zero);

                vec2 uvRepeat = mat?.TextureRepeat ?? new vec2(1f, 1f);
                var repeat = new Vector2(uvRepeat.x, uvRepeat.y);
                if (PropertyDragFloat2(Localization.Label("text.panel.properties.texture_repeat_hv", "Texture Repeat HV"), ref repeat, 0.01f, 0.0001f, 256f))
                {
                    ApplyMaterialEdit(m => m.TextureRepeat = new vec2(Math.Max(0.0001f, repeat.X), Math.Max(0.0001f, repeat.Y)));
                }
                RegisterMaterialPropertyContext("material.texture_repeat", m => m.TextureRepeat,
                    (m, value) => m.TextureRepeat = new vec2(
                        Math.Clamp(value.x, 0.0001f, 256f), Math.Clamp(value.y, 0.0001f, 256f)), new vec2(1f, 1f));

                bvec2 uvMirror = mat?.TextureMirror ?? new bvec2(false, false);
                bool mirrorH = uvMirror.x;
                bool mirrorV = uvMirror.y;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.texture_mirror_h", "Texture Mirror H"), ref mirrorH))
                    ApplyMaterialEdit(m => m.TextureMirror = new bvec2(mirrorH, m.TextureMirror.y));
                RegisterMaterialPropertyContext("material.texture_mirror_h", m => m.TextureMirror.x,
                    (m, value) => m.TextureMirror = new bvec2(value, m.TextureMirror.y), false);

                if (ImGui.Checkbox(Localization.Label("text.panel.properties.texture_mirror_v", "Texture Mirror V"), ref mirrorV))
                    ApplyMaterialEdit(m => m.TextureMirror = new bvec2(m.TextureMirror.x, mirrorV));
                RegisterMaterialPropertyContext("material.texture_mirror_v", m => m.TextureMirror.y,
                    (m, value) => m.TextureMirror = new bvec2(m.TextureMirror.x, value), false);
                ImGui.TreePop();
            }

        }

        RenderAppearanceProperties();

        // ── Shape Keys ────────────────────────────────────────────────────────
        if (!isLight && HasAnyShapeKeys(_currentObject) && ImGui.CollapsingHeader(Localization.Label("text.panel.properties.shape_keys", "Shape Keys")))
        {
            RenderShapeKeysSection(_currentObject);
        }

        // ── Light (shown only for LightSceneObject) ───────────────────────────
        if (_currentObject is LightSceneObject light)
        {
            if (ImGui.CollapsingHeader(Localization.Label("text.common.light", "Light")))
            {
                {
                    string[] typeOptions = { Localization.T("text.panel.properties.point"), Localization.T("text.panel.properties.spot"),
                        Localization.T("text.panel.properties.fill"), Localization.T("text.panel.properties.area") };
                    int currentType = (int)light.Type;
                    if (ImGui.Combo(Localization.Label("text.panel.properties.type", "Type##lightType"), ref currentType, typeOptions, typeOptions.Length))
                    {
                        ApplyLightEdit(target => target.Type = (LightType)currentType, "light.type");
                    }
                    RegisterPropertyContext("light.type", () => light.Type,
                        value => ApplyLightEdit(target => target.Type = (LightType)value, "light.type"), LightType.Point);
                }

                // Color
                {
                    var lc   = light.LightColor;
                    var vec3 = new Vector3(lc.r, lc.g, lc.b);
                    if (ImGui.ColorEdit3(Localization.Label("text.common.color", "Color##lightColor"), ref vec3, ImGuiColorEditFlags.NoInputs))
                    {
                        ApplyLightEdit(target => target.LightColor = new vec4(vec3.X, vec3.Y, vec3.Z, 1),
                            "light.color.r", "light.color.g", "light.color.b");
                    }
                    RegisterPropertyContext("light.color.r", "light.color.g", "light.color.b");
                }

                // Energy
                {
                    float energy = light.LightEnergy;
                    if (InputFloatEditor("Energy##lightEnergy", ref energy, 0.05f, 0f, 100f))
                    {
                        ApplyLightEdit(target => target.LightEnergy = energy, "light.energy");
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        _ctxPropertyPath = "light.energy";
                        _ctxMenuPos = ImGui.GetMousePos();
                        _openPropContextMenu = true;
                    }
                }

                // Range
                if (light.Type != LightType.Fill)
                {
                    float range = light.LightRange;
                    if (InputFloatEditor("Range##lightRange", ref range, 0.1f, 0.01f, 500f))
                    {
                        ApplyLightEdit(target => target.LightRange = range, "light.range");
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        _ctxPropertyPath = "light.range";
                        _ctxMenuPos = ImGui.GetMousePos();
                        _openPropContextMenu = true;
                    }
                }

                if (light.Type == LightType.Area)
                {
                    float width = light.LightAreaWidth;
                    if (PropertyDragFloat(Localization.Label("text.panel.properties.light_area_width", "Area Width##lightAreaWidth"), ref width, 0.05f, 0f, 1000f))
                        ApplyLightEdit(target => target.LightAreaWidth = Math.Clamp(width, 0f, 10000f), "light.area_width");
                    RegisterPropertyContext("light.area_width");

                    float height = light.LightAreaHeight;
                    if (PropertyDragFloat(Localization.Label("text.panel.properties.light_area_height", "Area Height##lightAreaHeight"), ref height, 0.05f, 0f, 1000f))
                        ApplyLightEdit(target => target.LightAreaHeight = Math.Clamp(height, 0f, 10000f), "light.area_height");
                    RegisterPropertyContext("light.area_height");
                }

                // Indirect Energy
                if (light.Type is not (LightType.Fill or LightType.Area))
                {
                    float indirect = light.LightIndirectEnergy;
                    if (InputFloatEditor("Indirect Energy##lightIndirect", ref indirect, 0.05f, 0f, 16f))
                    {
                        ApplyLightEdit(target => target.LightIndirectEnergy = indirect, "light.indirect_energy");
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        _ctxPropertyPath = "light.indirect_energy";
                        _ctxMenuPos = ImGui.GetMousePos();
                        _openPropContextMenu = true;
                    }
                }

                // Specular
                if (light.Type is not (LightType.Fill or LightType.Area))
                {
                    float specular = light.LightSpecular;
                    if (ImGui.SliderFloat(Localization.Label("text.common.specular", "Specular##lightSpecular"), ref specular, 0f, 1f))
                    {
                        ApplyLightEdit(target => target.LightSpecular = specular, "light.specular");
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        _ctxPropertyPath = "light.specular";
                        _ctxMenuPos = ImGui.GetMousePos();
                        _openPropContextMenu = true;
                    }
                }

                // Size and fade size
                if (light.Type is not (LightType.Fill or LightType.Area))
                {
                    float size = light.LightSize;
                    if (PropertyDragFloat(Localization.Label("text.panel.properties.light_size", "Light Size##lightSize"), ref size, 0.05f, 0f, 1000f))
                    {
                        ApplyLightEdit(target => target.LightSize = Math.Max(0f, size), "light.size");
                    }
                    RegisterPropertyContext("light.size");

                    float fade = light.LightFadeSize * 100f;
                    if (ImGui.SliderFloat(Localization.Label("text.panel.properties.light_fade_size", "Fade Size (%)##lightFadeSize"), ref fade, 0f, 100f))
                    {
                        ApplyLightEdit(target => target.LightFadeSize = Math.Clamp(fade / 100f, 0f, 1f), "light.fade_size");
                    }
                    RegisterPropertyContext("light.fade_size");
                }

                // Realistic Falloff
                if (light.Type is not (LightType.Fill or LightType.Area))
                {
                    bool realistic = light.LightRealisticFalloff;
                    if (ImGui.Checkbox(Localization.Label("text.panel.properties.light_realistic_falloff", "Realistic Falloff##lightRealisticFalloff"), ref realistic))
                        ApplyLightEdit(target => target.LightRealisticFalloff = realistic);
                    RegisterPropertyContext("light.realistic_falloff", () => light.LightRealisticFalloff,
                        value => ApplyLightEdit(target => target.LightRealisticFalloff = (bool)value), true);
                }

                bool isFill = light.Type is LightType.Fill or LightType.Area;
                bool shadow = isFill ? light.FillLightShadowEnabled : light.LightShadowEnabled;
                void SetShadows(bool enabled) => ApplyLightEdit(target =>
                {
                    if (target.Type is LightType.Fill or LightType.Area)
                        target.FillLightShadowEnabled = enabled;
                    else
                        target.LightShadowEnabled = enabled;
                });
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.cast_shadows", "Cast Shadows##lightShadow"), ref shadow))
                    SetShadows(shadow);
                RegisterPropertyContext(isFill ? "light.fill_shadow_enabled" : "light.shadow_enabled",
                    () => isFill ? light.FillLightShadowEnabled : light.LightShadowEnabled,
                    value => SetShadows((bool)value), !isFill);

                // Spot-only properties
                if (light.Type == LightType.Spot)
                {
                    float angle = light.LightSpotAngle;
                    if (ImGui.SliderFloat(Localization.Label("text.common.spot_angle", "Spot Angle##lightSpotAngle"), ref angle, 1f, 170f))
                    {
                        ApplyLightEdit(target =>
                        {
                            target.LightSpotAngle = angle;
                            target.LightSpotBlend = Math.Min(target.LightSpotBlend, angle * 0.5f);
                        }, "light.spot_angle", "light.spot_blend");
                    }
                    RegisterPropertyContext("light.spot_angle");

                    float blend = light.LightSpotBlend;
                    float maxBlend = Math.Max(0f, light.LightSpotAngle * 0.5f);
                    if (ImGui.SliderFloat(Localization.Label("text.common.spot_blend", "Spot Blend##lightSpotBlend"), ref blend, 0f, maxBlend))
                    {
                        ApplyLightEdit(target => target.LightSpotBlend = Math.Min(blend, target.LightSpotAngle * 0.5f),
                            "light.spot_blend");
                    }
                    RegisterPropertyContext("light.spot_blend");
                }
            }
        }

        DrawConstraints(_currentObject);
        DrawWiggle(_currentObject);
        DrawRagdollBone(_currentObject);
        DrawModifiers(_currentObject);
        RenderCameraProperties();

        // ── Effects (shown only for CameraSceneObject) ────────────────────────
        if (_currentObject is CameraSceneObject cameraObject)
        {
            if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.effects", "Effects")))
            {
                float addButtonSize = ImGui.GetFrameHeight();
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0f, ImGui.GetContentRegionAvail().X - addButtonSize));
                if (ImGui.Button("+##cameraEffectAddButton", new Vector2(addButtonSize)))
                    ImGui.OpenPopup("##cameraEffectAddMenu");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Localization.T("text.panel.properties.add_effect"));

                if (ImGui.BeginPopup("##cameraEffectAddMenu"))
                {
                    for (int i = 0; i < CameraEffectAddOptions.Length; i++)
                    {
                        if (ImGui.MenuItem(Localization.DisplayLabel(CameraEffectAddOptions[i])))
                        {
                            cameraObject.AddEffect((CameraEffectType)i);
                            ProjectManager.Instance.SetDirty(true);
                        }
                    }
                    ImGui.EndPopup();
                }

                ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 6f * UiTheme.Scale);
                ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f) * UiTheme.Scale);
                bool effectsVisible = ImGui.BeginChild("##cameraEffectList", Vector2.Zero,
                    ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysAutoResize | ImGuiChildFlags.AlwaysUseWindowPadding);
                if (effectsVisible && cameraObject.Effects.Count == 0)
                {
                    UiText.Disabled(Localization.T("text.panel.properties.no_effects_added"));
                }
                else if (effectsVisible)
                {
                    int removeIndex = -1;

                    for (int i = 0; i < cameraObject.Effects.Count; i++)
                    {
                        if (i > 0)
                        {
                            ImGui.Spacing();
                            ImGui.Separator();
                            ImGui.Spacing();
                        }

                        var effect = cameraObject.Effects[i];
                        string title = effect.Type switch
                        {
                            CameraEffectType.CameraShake => Localization.T("text.panel.properties.camera_shake") + $"###Camera Shake##cameraEffect{i}",
                            CameraEffectType.FilmGrain => Localization.T("text.panel.properties.film_grain") + $"###Film Grain##cameraEffect{i}",
                            CameraEffectType.DepthOfField => Localization.T("text.panel.properties.depth_of_field") + $"###Depth of Field##cameraEffect{i}",
                            CameraEffectType.Bloom => Localization.T("text.panel.properties.bloom") + $"###Bloom##cameraEffect{i}",
                            CameraEffectType.ColorCorrection => Localization.T("text.panel.properties.color_correction") + $"###Color Correction##cameraEffect{i}",
                            CameraEffectType.LensDirt => Localization.T("text.panel.properties.lens_dirt") + $"###Lens Dirt##cameraEffect{i}",
                            CameraEffectType.Vignette => Localization.T("text.panel.properties.vignette") + $"###Vignette##cameraEffect{i}",
                            CameraEffectType.ChromaticAberration => Localization.T("text.panel.properties.chromatic_aberration") + $"###ChromaticAberration##cameraEffect{i}",
                            CameraEffectType.Distort => Localization.T("text.panel.properties.distort") + $"###Distort##cameraEffect{i}",
                            CameraEffectType.Pixelate => Localization.T("text.panel.properties.pixelate") + $"###Pixelate##cameraEffect{i}",
                            CameraEffectType.HeatDistort => Localization.T("text.panel.properties.heat_distort") + $"###HeatDistort##cameraEffect{i}",
                            CameraEffectType.Vhs => Localization.T("text.panel.properties.vhs") + $"###VHS##cameraEffect{i}",
                            CameraEffectType.CinematicBars => Localization.T("text.panel.properties.cinematic_bars") + $"###CinematicBars##cameraEffect{i}",
                            CameraEffectType.MotionBlur => Localization.T("text.panel.properties.motion_blur") + $"###MotionBlur##cameraEffect{i}",
                            CameraEffectType.Outline => Localization.T("text.panel.properties.outline") + $"###Outline##cameraEffect{i}",
                            _ => Localization.Format("text.panel.properties.effect", i + 1) + $"###Effect {i + 1}##cameraEffect{i}"
                        };

                        bool expanded = DrawEditorTreeNode(title, ImGuiTreeNodeFlags.DefaultOpen);
                        if (DrawEditorRemoveButton($"cameraEffectRemove{i}"))
                            removeIndex = i;
                        if (expanded)
                        {
                            bool effectEnabled = effect.Enabled;
                            string enabledPath = $"camera.effect.{i}.enabled";
                            if (ImGui.Checkbox(Localization.T("text.panel.properties.enabled") + $"##cameraEffectEnabled{i}", ref effectEnabled))
                            {
                                effect.Enabled = effectEnabled;
                                Timeline?.RecordAutoKeyframe(cameraObject, enabledPath);
                                ProjectManager.Instance.SetDirty(true);
                            }
                            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                            {
                                _ctxPropertyPath = enabledPath;
                                _ctxMenuPos = ImGui.GetMousePos();
                                _openPropContextMenu = true;
                            }

                            if (effect.Type == CameraEffectType.CameraShake)
                            {
                                bool changed = false;
                                string basePath = $"camera.effect.{i}.shake";
                                int mode = (int)effect.Shake.Mode;
                                if (ImGui.Combo(Localization.T("text.common.mode") + $"###Mode##cameraShakeMode{i}", ref mode, CameraShakeModeOptions.Select(Localization.DisplayText).ToArray(), CameraShakeModeOptions.Length))
                                {
                                    effect.Shake.Mode = (CameraShakeMode)Math.Clamp(mode, 0, CameraShakeModeOptions.Length - 1);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.mode");
                                    changed = true;
                                }
                                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                                {
                                    _ctxPropertyPath = $"{basePath}.mode";
                                    _ctxMenuPos = ImGui.GetMousePos();
                                    _openPropContextMenu = true;
                                }

                                float trauma = effect.Shake.Trauma;
                                if (ImGui.SliderFloat(Localization.T("text.common.trauma") + $"###Trauma##cameraShakeTrauma{i}", ref trauma, 0f, 5f, "%.3f"))
                                {
                                    effect.Shake.Trauma = trauma;
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.trauma");
                                    changed = true;
                                }
                                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                                {
                                    _ctxPropertyPath = $"{basePath}.trauma";
                                    _ctxMenuPos = ImGui.GetMousePos();
                                    _openPropContextMenu = true;
                                }

                                vec3 strength = effect.Shake.Strength;
                                if (EditVec3Editor(cameraObject, $"shakeStrength{i}", ref strength, 0.001f, -100f, 100f, "%.3f", "Strength", $"{basePath}.strength"))
                                {
                                    effect.Shake.Strength = strength;
                                    changed = true;
                                }

                                vec3 speed = effect.Shake.Speed;
                                if (EditVec3Editor(cameraObject, $"shakeSpeed{i}", ref speed, 0.01f, -200f, 200f, "%.3f", "Speed", $"{basePath}.speed"))
                                {
                                    effect.Shake.Speed = speed;
                                    changed = true;
                                }

                                vec3 offset = effect.Shake.Offset;
                                if (EditVec3Editor(cameraObject, $"shakeOffset{i}", ref offset, 0.01f, -1000f, 1000f, "%.3f", "Offset", $"{basePath}.offset"))
                                {
                                    effect.Shake.Offset = offset;
                                    changed = true;
                                }

                                if (changed)
                                    ProjectManager.Instance.SetDirty(true);
                            }
                            else if (effect.Type == CameraEffectType.FilmGrain)
                            {
                                bool changed = false;
                                string basePath = $"camera.effect.{i}.film_grain";
                                float strength = effect.FilmGrain.Strength;
                                if (ImGui.SliderFloat(Localization.T("text.common.strength") + $"###Strength##filmGrainStrength{i}", ref strength, 0f, 1f, "%.3f"))
                                {
                                    effect.FilmGrain.SetValue("strength", strength);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.strength");
                                    changed = true;
                                }
                                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                                {
                                    _ctxPropertyPath = $"{basePath}.strength";
                                    _ctxMenuPos = ImGui.GetMousePos();
                                    _openPropContextMenu = true;
                                }
                                float saturation = effect.FilmGrain.Saturation;
                                if (ImGui.SliderFloat(Localization.T("text.common.saturation") + $"###Saturation##filmGrainSaturation{i}", ref saturation, 0f, 1f, "%.3f"))
                                {
                                    effect.FilmGrain.SetValue("saturation", saturation);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.saturation");
                                    changed = true;
                                }
                                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                                {
                                    _ctxPropertyPath = $"{basePath}.saturation";
                                    _ctxMenuPos = ImGui.GetMousePos();
                                    _openPropContextMenu = true;
                                }
                                float size = effect.FilmGrain.Size;
                                if (ImGui.SliderFloat(Localization.T("text.common.size") + $"###Size##filmGrainSize{i}", ref size, 0.25f, 8f, "%.2f"))
                                {
                                    effect.FilmGrain.SetValue("size", size);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.size");
                                    changed = true;
                                }
                                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                                {
                                    _ctxPropertyPath = $"{basePath}.size";
                                    _ctxMenuPos = ImGui.GetMousePos();
                                    _openPropContextMenu = true;
                                }
                                if (changed) ProjectManager.Instance.SetDirty(true);
                            }

                            if (effect.Type == CameraEffectType.Bloom)
                            {
                                ImGui.PushID(i);
                                string basePath = $"camera.effect.{i}.bloom";
                                foreach (var control in BloomSettings.Controls)
                                {
                                    if (control.Key is not ("radius" or "intensity" or "threshold" or "anamorphic_ratio"))
                                        continue;
                                    float value = effect.Bloom.GetValue(control.Key);
                                    if (ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value, control.Min, control.Max, "%.1f%%"))
                                    {
                                        effect.Bloom.SetValue(control.Key, value);
                                        Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.{control.Key}");
                                        ProjectManager.Instance.SetDirty(true);
                                    }
                                    RegisterPropertyContext($"{basePath}.{control.Key}");
                                }

                                var color = new Vector3(effect.Bloom.BlendColorR, effect.Bloom.BlendColorG, effect.Bloom.BlendColorB);
                                if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.blend_color", "Blend Color"), ref color, ImGuiColorEditFlags.NoInputs))
                                {
                                    effect.Bloom.SetValue("blend_color.r", color.X);
                                    effect.Bloom.SetValue("blend_color.g", color.Y);
                                    effect.Bloom.SetValue("blend_color.b", color.Z);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.blend_color.r");
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.blend_color.g");
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.blend_color.b");
                                    ProjectManager.Instance.SetDirty(true);
                                }
                                RegisterPropertyContext($"{basePath}.blend_color.r", $"{basePath}.blend_color.g", $"{basePath}.blend_color.b");

                                int mode = (int)effect.Bloom.BlendMode;
                                if (ImGui.Combo(Localization.Label("text.panel.properties.blend_mode", "Blend Mode"), ref mode,
                                    BloomBlendModeOptions.Select(key => Localization.T(key)).ToArray(), BloomBlendModeOptions.Length))
                                {
                                    effect.Bloom.SetValue("mode", mode);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.mode");
                                    ProjectManager.Instance.SetDirty(true);
                                }
                                RegisterPropertyContext($"{basePath}.mode");
                                ImGui.PopID();
                            }

                            if (effect.Type == CameraEffectType.LensDirt)
                                DrawLensDirtControls(cameraObject, i);

                            if (effect.Type == CameraEffectType.Vignette)
                                DrawVignetteControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.ChromaticAberration)
                                DrawChromaticAberrationControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.Distort)
                                DrawDistortControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.Pixelate)
                                DrawPixelateControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.MotionBlur)
                                DrawMotionBlurControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.HeatDistort)
                                DrawHeatDistortControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.Vhs)
                                DrawVhsControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.CinematicBars)
                                DrawCinematicBarsControls(cameraObject, i);
                            if (effect.Type == CameraEffectType.Outline)
                                DrawOutlineControls(cameraObject, i);

                            if (effect.Type == CameraEffectType.ColorCorrection)
                            {
                                ImGui.PushID(i);
                                string basePath = $"camera.effect.{i}.color_correction";
                                foreach (var control in ColorCorrectionSettings.Controls)
                                {
                                    if (control.Key.StartsWith("burn_color.", StringComparison.Ordinal))
                                        continue;
                                    if (control.Key == "invert_strength" && !effect.ColorCorrection.Invert)
                                        continue;

                                    float value = effect.ColorCorrection.GetValue(control.Key);
                                    bool changed;
                                    if (control.Key == "invert")
                                    {
                                        bool invert = effect.ColorCorrection.Invert;
                                        changed = ImGui.Checkbox(Localization.DisplayLabel(control.Label), ref invert);
                                        value = invert ? 1f : 0f;
                                    }
                                    else if (control.Key is "invert_strength" or "color_burn")
                                    {
                                        changed = ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                                            control.Min, control.Max, "%.1f%%", ImGuiSliderFlags.AlwaysClamp);
                                    }
                                    else
                                    {
                                        changed = PropertyDragFloat(Localization.DisplayLabel(control.Label), ref value,
                                            1f, 0f, 0f, control.Key == "hue" ? "%.1f degrees" : "%.1f%%");
                                    }
                                    if (changed && float.IsFinite(value))
                                    {
                                        effect.ColorCorrection.SetValue(control.Key, value);
                                        Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.{control.Key}");
                                        ProjectManager.Instance.SetDirty(true);
                                    }
                                    RegisterPropertyContext($"{basePath}.{control.Key}");
                                }
                                var burnColor = new Vector3(effect.ColorCorrection.BurnColorR,
                                    effect.ColorCorrection.BurnColorG, effect.ColorCorrection.BurnColorB);
                                if (ImGui.ColorEdit3(Localization.Label("text.panel.properties.color_correction_burn_color", "Burn Color"),
                                    ref burnColor, ImGuiColorEditFlags.NoInputs))
                                {
                                    effect.ColorCorrection.SetValue("burn_color.r", burnColor.X);
                                    effect.ColorCorrection.SetValue("burn_color.g", burnColor.Y);
                                    effect.ColorCorrection.SetValue("burn_color.b", burnColor.Z);
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.burn_color.r");
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.burn_color.g");
                                    Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.burn_color.b");
                                    ProjectManager.Instance.SetDirty(true);
                                }
                                RegisterPropertyContext($"{basePath}.burn_color.r", $"{basePath}.burn_color.g", $"{basePath}.burn_color.b");
                                ImGui.PopID();
                            }

                            if (effect.Type == CameraEffectType.DepthOfField)
                            {
                                ImGui.PushID(i);
                                string basePath = $"camera.effect.{i}.depth_of_field";
                                if (ImGui.Button(Localization.Label("text.panel.properties.focus_foreground", "Focus Foreground")))
                                    Viewport?.RequestDepthOfFieldFocus(cameraObject, effect, DepthOfFieldFocusTarget.Foreground);
                                ImGui.SameLine();
                                if (ImGui.Button(Localization.Label("text.panel.properties.focus_background", "Focus Background")))
                                    Viewport?.RequestDepthOfFieldFocus(cameraObject, effect, DepthOfFieldFocusTarget.Background);
                                if (ImGui.Button(Localization.Label("text.panel.properties.pick_focus_point", "Pick Focus Point")))
                                    Viewport?.RequestDepthOfFieldFocus(cameraObject, effect, DepthOfFieldFocusTarget.PickPoint);
                                if (Viewport?.IsDepthOfFieldFocusPending(cameraObject, effect) == true)
                                {
                                    if (ImGui.Button(Localization.Label("text.panel.properties.cancel_focus_selection", "Cancel Focus Selection")))
                                        Viewport.CancelDepthOfFieldFocus();
                                }
                                if (!string.IsNullOrEmpty(Viewport?.DepthOfFieldFocusMessage))
                                    UiText.Wrapped(Localization.DisplayText(Viewport.DepthOfFieldFocusMessage));

                                foreach (var control in DepthOfFieldSettings.Controls)
                                {
                                    if (!effect.DepthOfField.ColorFringe &&
                                        control.Key is "red_angle" or "green_angle" or "blue_angle" or "red_offset" or "green_offset" or "blue_offset")
                                        continue;

                                    float value = effect.DepthOfField.GetValue(control.Key);
                                    Vector4? channelColor = control.Key switch
                                    {
                                        "red_angle" or "red_offset" => new Vector4(0.90f, 0.25f, 0.25f, 1f),
                                        "green_angle" or "green_offset" => new Vector4(0.20f, 0.75f, 0.35f, 1f),
                                        "blue_angle" or "blue_offset" => new Vector4(0.25f, 0.50f, 0.95f, 1f),
                                        _ => null
                                    };
                                    if (channelColor is Vector4 tint)
                                        PushChannelSliderColors(tint);
                                    bool changed;
                                    if (control.Key == "color_fringe")
                                    {
                                        bool enabled = effect.DepthOfField.ColorFringe;
                                        changed = ImGui.Checkbox(Localization.DisplayLabel(control.Label), ref enabled);
                                        value = enabled ? 1f : 0f;
                                    }
                                    else if (control.Key is "depth" or "focus_range" or "fade_size")
                                        changed = PropertyDragFloat(Localization.DisplayLabel(control.Label), ref value, 0.05f, control.Min, control.Max, "%.3f", ImGuiSliderFlags.AlwaysClamp);
                                    else
                                        changed = ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value, control.Min, control.Max, "%.2f", ImGuiSliderFlags.AlwaysClamp);

                                    if (channelColor.HasValue)
                                        ImGui.PopStyleColor(5);

                                    if (changed)
                                    {
                                        effect.DepthOfField.SetValue(control.Key, value);
                                        Timeline?.RecordAutoKeyframe(cameraObject, $"{basePath}.{control.Key}");
                                        ProjectManager.Instance.SetDirty(true);
                                    }
                                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                                    {
                                        _ctxPropertyPath = $"{basePath}.{control.Key}";
                                        _ctxMenuPos = ImGui.GetMousePos();
                                        _openPropContextMenu = true;
                                    }
                                }
                                ImGui.PopID();
                            }

                            ImGui.TreePop();
                        }
                    }

                    if (removeIndex >= 0 && removeIndex < cameraObject.Effects.Count)
                    {
                        cameraObject.Effects.RemoveAt(removeIndex);
                        ProjectManager.Instance.SetDirty(true);
                    }
                }
                ImGui.EndChild();
                ImGui.PopStyleVar(2);
            }
        }

    }

    private void RenderAppearanceProperties()
    {
        if (ImGui.CollapsingHeader(Localization.Label("text.common.appearance", "Appearance")))
        {
            bool affectedByWind = _currentObject.AffectedByWind;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.affected_by_wind", "Effected by wind"), ref affectedByWind))
            {
                ApplyToSelectedSubtrees(obj => obj.AffectedByWind = affectedByWind);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("affected_by_wind", obj => obj.AffectedByWind,
                (obj, value) => obj.AffectedByWind = value, includeDescendants: true);
            if (ContainsMinecraftTerrain(_currentObject))
            {
                bool terrainWind = _currentObject.TerrainAffectedByWind;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.terrain_affected_by_wind", "Terrain effected by wind"), ref terrainWind))
                {
                    ApplyToSelectedSubtrees(obj => obj.TerrainAffectedByWind = terrainWind);
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterObjectPropertyContext("terrain_affected_by_wind", obj => obj.TerrainAffectedByWind,
                    (obj, value) => obj.TerrainAffectedByWind = value, includeDescendants: true);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Localization.T("text.panel.properties.terrain_wind_tooltip"));

                bool waterWind = _currentObject.WaterAffectedByWind;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.water_affected_by_wind", "Water Effected by Wind"), ref waterWind))
                {
                    ApplyToSelectedSubtrees(obj => obj.WaterAffectedByWind = waterWind);
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterObjectPropertyContext("water_affected_by_wind", obj => obj.WaterAffectedByWind,
                    (obj, value) => obj.WaterAffectedByWind = value, includeDescendants: true);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Localization.T("text.panel.properties.water_wind_tooltip"));
            }

            int blendMode = (int)(_currentObject.MaterialSettings?.BlendMode ?? MaterialBlendMode.Normal);
            string[] blendModes = [
                Localization.Label("text.panel.properties.blend_normal", "Normal"),
                Localization.Label("text.panel.properties.blend_add", "Add"),
                Localization.Label("text.panel.properties.blend_subtract", "Subtract"),
                Localization.Label("text.panel.properties.blend_multiply", "Multiply"),
                Localization.Label("text.panel.properties.blend_screen", "Screen")
            ];
            if (ImGui.Combo(Localization.Label("text.panel.properties.blend_mode", "Blend Mode"), ref blendMode,
                    blendModes, blendModes.Length))
            {
                ApplyToSelectedSubtrees(obj =>
                {
                    obj.SetExplicitMaterialSettings();
                    obj.MaterialSettings.BlendMode = (MaterialBlendMode)blendMode;
                    obj.PropagateMaterialSettingsToChildren();
                });
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("blend_mode", obj => obj.MaterialSettings?.BlendMode ?? MaterialBlendMode.Normal, (obj, value) =>
            {
                obj.SetExplicitMaterialSettings();
                obj.MaterialSettings.BlendMode = value;
                obj.PropagateMaterialSettingsToChildren();
            }, includeDescendants: true);

            DrawEnchantmentGlintControls();

            bool vis = _currentObject.ObjectVisible;
            if (ImGui.Checkbox(Localization.Label("text.common.visible", "Visible"), ref vis))
            {
                ApplyToSelectedObjects(obj =>
                {
                    obj.SetObjectVisible(vis);
                    Timeline?.RecordAutoKeyframe(obj, "visible");
                });
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext("visible");

            bool inheritVis = _currentObject.InheritVisibility;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.inherit_visibility", "Inherit Visibility"), ref inheritVis))
            {
                ApplyToSelectedObjects(obj =>
                {
                    obj.InheritVisibility = inheritVis;
                    ApplyToDescendants(obj, child => child.InheritVisibility = inheritVis);
                });
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("inherit_visibility", obj => obj.InheritVisibility,
                (obj, value) => obj.InheritVisibility = value, includeDescendants: true);

            // Hide Cast Shadows for cameras and point lights
            if (!(_currentObject is CameraSceneObject) && !(_currentObject is LightSceneObject))
            {
                bool castShadow = _currentObject.CastShadow;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.cast_shadows", "Cast Shadows"), ref castShadow))
                {
                    ApplyToSelectedSubtrees(obj => obj.CastShadow = castShadow);
                    ProjectManager.Instance.SetDirty(true);
                }
                RegisterObjectPropertyContext("cast_shadow", obj => obj.CastShadow,
                    (obj, value) => obj.CastShadow = value, includeDescendants: true);
            }

            bool ignoreDepth = _currentObject.IgnoreDepth;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.ignore_depth", "Ignore Depth"), ref ignoreDepth))
            {
                ApplyToSelectedSubtrees(obj => obj.IgnoreDepth = ignoreDepth);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("ignore_depth", obj => obj.IgnoreDepth,
                (obj, value) => obj.IgnoreDepth = value, includeDescendants: true);

            bool invertFaces = _currentObject.InvertFaces;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.invert_render_backfaces", "Invert (Render Backfaces)"), ref invertFaces))
            {
                ApplyToSelectedSubtrees(obj => obj.InvertFaces = invertFaces);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("invert_faces", obj => obj.InvertFaces,
                (obj, value) => obj.InvertFaces = value, includeDescendants: true);

            bool blurTexture = _currentObject.BlurTexture;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.blur_texture_linear_filtering", "Blur Texture (Linear Filtering)"), ref blurTexture))
            {
                ApplyToSelectedSubtrees(obj => obj.BlurTexture = blurTexture);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("blur_texture", obj => obj.BlurTexture,
                (obj, value) => obj.BlurTexture = value, includeDescendants: true);

            bool textureMipmaps = _currentObject.TextureMipmaps;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.texture_filtering_mip_maps", "Texture Filtering (Mip Maps)"), ref textureMipmaps))
            {
                ApplyToSelectedSubtrees(obj => obj.TextureMipmaps = textureMipmaps);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("texture_mipmaps", obj => obj.TextureMipmaps,
                (obj, value) => obj.TextureMipmaps = value, includeDescendants: true);

            bool includeAo = _currentObject.IncludeInAmbientOcclusion;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.include_in_ambient_occlusion", "Include In Ambient Occlusion"), ref includeAo))
            {
                ApplyToSelectedSubtrees(obj => obj.IncludeInAmbientOcclusion = includeAo);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("include_ao", obj => obj.IncludeInAmbientOcclusion,
                (obj, value) => obj.IncludeInAmbientOcclusion = value, includeDescendants: true);

            bool includeFog = _currentObject.IncludeInFog;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.include_in_fog", "Include In Fog"), ref includeFog))
            {
                ApplyToSelectedSubtrees(obj => obj.IncludeInFog = includeFog);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("include_fog", obj => obj.IncludeInFog,
                (obj, value) => obj.IncludeInFog = value, includeDescendants: true);

            bool renderHighQuality = _currentObject.RenderInHighQuality;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.render_in_high_quality", "Render In High Quality"), ref renderHighQuality))
            {
                ApplyToSelectedSubtrees(obj => obj.RenderInHighQuality = renderHighQuality);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("render_high_quality", obj => obj.RenderInHighQuality,
                (obj, value) => obj.RenderInHighQuality = value, includeDescendants: true);

            bool renderLowQuality = _currentObject.RenderInLowQuality;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.render_in_low_quality", "Render In Low Quality"), ref renderLowQuality))
            {
                ApplyToSelectedSubtrees(obj => obj.RenderInLowQuality = renderLowQuality);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("render_low_quality", obj => obj.RenderInLowQuality,
                (obj, value) => obj.RenderInLowQuality = value, includeDescendants: true);

            float renderDepth = _currentObject.RenderDepthOffset;
            if (InputFloatEditor("Render Depth", ref renderDepth, 0.01f, -1000f, 1000f, "%.2f"))
            {
                ApplyToSelectedSubtrees(obj => obj.RenderDepthOffset = renderDepth);
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterObjectPropertyContext("render_depth", obj => obj.RenderDepthOffset,
                (obj, value) => obj.RenderDepthOffset = Math.Clamp(value, -1000f, 1000f), includeDescendants: true);

            // Mine-imator models can switch between Modelbench's block-preserving
            // sharp bends and the more finely segmented smooth bend style.
            if (_currentObject is CharacterSceneObject character &&
                character.BoneObjects.Values.Any(bone => bone is MiBoneSceneObject))
            {
                bool sharpBends = character.ModelBendStyle == BendStyle.Blocky;
                if (ImGui.Checkbox(Localization.Label("text.panel.properties.sharp_bends", "Sharp bends"), ref sharpBends))
                {
                    ApplyToSelectedObjects(obj =>
                    {
                        if (obj is CharacterSceneObject selectedCharacter &&
                            selectedCharacter.BoneObjects.Values.Any(bone => bone is MiBoneSceneObject))
                        {
                            selectedCharacter.ModelBendStyle = sharpBends ? BendStyle.Blocky : BendStyle.Realistic;
                        }
                    });
                    ProjectManager.Instance.SetDirty(true);
                }

                if (ImGui.IsItemHovered())
                    UiText.Tooltip(sharpBends
                        ? Localization.T("text.panel.properties.preserves_minecraft_s_blocky_limb_shape_while_bending")
                        : Localization.T("text.panel.properties.uses_additional_segments_for_a_smoother_bend"));
            }
        }
    }

    private void RenderCameraProperties()
    {
        if (_currentObject is CameraSceneObject selectedCamera &&
            ImGui.CollapsingHeader(Localization.Label("text.common.camera", "Camera")))
        {
            float fov = selectedCamera.Fov;
            if (InputFloatEditor("Field of View (degrees)", ref fov, 0.1f, 1f, 179f, "%.1f"))
            {
                ApplyToSelectedObjects(obj =>
                {
                    if (obj is CameraSceneObject camera)
                    {
                        camera.Fov = fov;
                        Timeline?.RecordAutoKeyframe(camera, "camera.fov");
                    }
                });
                ProjectManager.Instance.SetDirty(true);
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "camera.fov";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
            DrawCameraRenderDistanceControl(selectedCamera);
            ImGui.Spacing();
            DrawCameraBladeControls(selectedCamera);
            ImGui.Spacing();
            DrawCameraOrbitControls(selectedCamera);
            ImGui.Spacing();
            ImGui.TextUnformatted(Localization.T("text.panel.properties.color_management"));
            bool overrideEnabled = selectedCamera.ColorManagementOverrideEnabled;
            bool changed = ImGui.Checkbox(Localization.Label("text.panel.properties.camera_custom_color_management",
                "Custom Color Management##cameraCustom"), ref overrideEnabled);
            void ApplyOverride(object value) => ApplyToSelectedObjects(obj =>
            {
                if (obj is CameraSceneObject camera)
                    camera.ColorManagementOverrideEnabled = (bool)value;
            });
            if (changed) ApplyOverride(overrideEnabled);
            RegisterPropertyContext("camera.custom.color_management.override", () => selectedCamera.ColorManagementOverrideEnabled,
                ApplyOverride, false);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(Localization.T("text.panel.properties.camera_custom_color_management_tooltip"));
            if (overrideEnabled)
            {
                bool enabled = selectedCamera.ColorManagementEnabled;
                int toneMapper = selectedCamera.ColorManagementToneMapper;
                float exposure = selectedCamera.ColorManagementExposure;
                float gamma = selectedCamera.ColorManagementGamma;
                int look = selectedCamera.ColorManagementLook;
                ImGui.Indent();
                changed |= DrawColorManagementControls(ref enabled, ref toneMapper, ref exposure, ref gamma, ref look, selectedCamera);
                ImGui.Unindent();
            }
            if (changed) ProjectManager.Instance.SetDirty(true);
            RenderActiveCameraControl();
        }
    }

    private void DrawCameraRenderDistanceControl(CameraSceneObject selectedCamera)
    {
        const float unitsPerMeter = 16f;
        const float clipGap = 0.0001f;
        float minimum = (selectedCamera.Near + clipGap) * unitsPerMeter;
        float distance = selectedCamera.Far * unitsPerMeter;
        if (InputFloatEditor("Render Distance (px)##cameraRenderDistance", ref distance, 1f,
                minimum, MathF.Max(minimum, 1_000_000f), "%.2f"))
        {
            ApplyToSelectedObjects(obj =>
            {
                if (obj is CameraSceneObject camera)
                    camera.Far = MathF.Max(distance / unitsPerMeter, camera.Near + clipGap);
            });
            ProjectManager.Instance.SetDirty(true);
        }
        if (ImGui.IsItemHovered())
            UiText.Tooltip(Localization.T("text.panel.properties.camera_render_distance_tooltip"));
    }

    private void RenderActiveCameraControl()
    {
        if (_currentObject is CameraSceneObject activeCam)
        {
            bool active = activeCam.Active;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.active_camera", "Active Camera"), ref active))
            {
                if (active)
                    CameraSceneObject.SetActiveExclusive(activeCam);
                else
                    activeCam.Active = false;

                Timeline?.RecordAutoKeyframe(activeCam, "camera.active");
            }
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _ctxPropertyPath = "camera.active";
                _ctxMenuPos = ImGui.GetMousePos();
                _openPropContextMenu = true;
            }
        }
    }

    private void RenderPivotProperties()
    {
        // ── Pivot Offset ──────────────────────────────────────────────────────
        if (ImGui.CollapsingHeader(Localization.Label("text.panel.properties.pivot_offset", "Pivot Offset")))
        {
            bool inheritPivot = _currentObject.InheritPivot;
            if (ImGui.Checkbox(Localization.Label("text.panel.properties.inherit_pivot", "Inherit Pivot##pivot"), ref inheritPivot))
                ApplyToSelectedObjects(obj => obj.InheritPivot = inheritPivot);
            RegisterObjectPropertyContext("inherit_pivot", obj => obj.InheritPivot, (obj, value) => obj.InheritPivot = value);

            vec3 pivot = GetEditablePivotOffset(_currentObject);
            float pivX = pivot.x * 16f;
            float pivY = pivot.y * 16f;
            float pivZ = pivot.z * 16f;

            ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);
            if (InputFloatEditor("X##pivX", ref pivX, 0.1f, float.MinValue, float.MaxValue))
                ApplyPivotOffset(new vec3(pivX / 16f, pivY / 16f, pivZ / 16f));
            RegisterPropertyContext("pivot.x");

            if (InputFloatEditor("Y##pivY", ref pivY, 0.1f, float.MinValue, float.MaxValue))
                ApplyPivotOffset(new vec3(pivX / 16f, pivY / 16f, pivZ / 16f));
            RegisterPropertyContext("pivot.y");

            if (InputFloatEditor("Z##pivZ", ref pivZ, 0.1f, float.MinValue, float.MaxValue))
                ApplyPivotOffset(new vec3(pivX / 16f, pivY / 16f, pivZ / 16f));
            RegisterPropertyContext("pivot.z");
            ImGui.PopItemWidth();
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private IReadOnlyList<SceneObject> GetSelectedObjectsForEdit()
    {
        var selected = SelectionManager.Instance?.SelectedObjects;
        if (selected != null && selected.Count > 0)
            return selected;

        return _currentObject != null
            ? new List<SceneObject> { _currentObject }
            : Array.Empty<SceneObject>();
    }

    private void DrawItemControls()
    {
        if (_currentObject == null) return;

        void Edit(bool changed, bool value, Action<SceneObject, bool> set)
        {
            if (!changed) return;
            ApplyToSelectedObjects(obj =>
            {
                if (string.Equals(obj.SpawnCategory, "Items", StringComparison.OrdinalIgnoreCase))
                    set(obj, value);
            });
            ProjectManager.Instance.SetDirty(true);
        }

        ImGui.PushID("itemOptions");
        var mesh = _currentObject.Visuals.OfType<ExtrudedItemMesh>().FirstOrDefault();
        bool is3D = mesh?.Is3D ?? true;
        ImGui.BeginDisabled(mesh == null);
        Edit(ImGui.Checkbox(Localization.Label("text.panel.spawn.3d_extruded", "3D (extruded)"), ref is3D),
            is3D, (obj, value) =>
            {
                foreach (var itemMesh in obj.Visuals.OfType<ExtrudedItemMesh>())
                    itemMesh.Set3D(value);
            });
        ImGui.EndDisabled();
        bool bounce = _currentObject.ItemBounce;
        Edit(ImGui.Checkbox(Localization.Label("text.panel.properties.item_bounce", "Bounce"), ref bounce),
            bounce, (obj, value) => obj.ItemBounce = value);
        bool spin = _currentObject.ItemSpin;
        Edit(ImGui.Checkbox(Localization.Label("text.panel.properties.item_spin", "Spin"), ref spin),
            spin, (obj, value) => obj.ItemSpin = value);
        bool faceCamera = _currentObject.ItemFaceCamera;
        Edit(ImGui.Checkbox(Localization.Label("text.panel.properties.face_camera", "Face Camera"), ref faceCamera),
            faceCamera, (obj, value) => obj.ItemFaceCamera = value);
        ImGui.PopID();
    }

    private void DrawEnchantmentGlintControls()
    {
        if (_currentObject == null || !_currentObject.Visuals.Any(mesh => !mesh.PickOnly)) return;
        if (!ImGui.TreeNodeEx(Localization.Label("text.panel.properties.enchantment_glint", "Enchantment Glint"),
                ImGuiTreeNodeFlags.SpanAvailWidth)) return;

        void Apply(Action<SceneObject> edit)
        {
            ApplyToSelectedSubtrees(obj =>
            {
                if (!obj.Visuals.Any(mesh => !mesh.PickOnly)) return;
                obj.SetExplicitMaterialSettings();
                edit(obj);
                obj.PropagateMaterialSettingsToChildren();
            });
            ProjectManager.Instance.SetDirty(true);
        }

        int mode = (int)(_currentObject.MaterialSettings?.GlintMode ?? MaterialGlintMode.None);
        string[] modes =
        [
            Localization.Label("text.panel.properties.glint_none", "None"),
            Localization.Label("text.panel.properties.glint_item", "Item"),
            Localization.Label("text.panel.properties.glint_armor", "Armor")
        ];
        if (ImGui.Combo(Localization.Label("text.panel.properties.glint_mode", "Mode"), ref mode, modes, modes.Length))
            Apply(obj => obj.MaterialSettings.GlintMode = (MaterialGlintMode)Math.Clamp(mode, 0, 2));

        if ((MaterialGlintMode)Math.Clamp(mode, 0, 2) != MaterialGlintMode.None)
        {
            string currentPath = _currentObject.MaterialSettings?.GlintTexturePath ?? "";
            string currentLabel = string.IsNullOrWhiteSpace(currentPath)
                ? Localization.Label("text.panel.properties.glint_default_texture", "Default Minecraft texture")
                : Path.GetFileName(ProjectManager.Instance.ResolveAssetPath(currentPath));
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo(Localization.Label("text.panel.properties.glint_texture", "Texture"), currentLabel))
            {
                string? selectedPath = null;
                if (ImGui.Selectable(Localization.Label("text.panel.properties.glint_default_texture", "Default Minecraft texture"),
                        string.IsNullOrWhiteSpace(currentPath)))
                    selectedPath = "";
                foreach (var (_, path) in _loadedTexturePathCache.OrderBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(path) || TextureSheetPicker.IsGeneratedTile(path)) continue;
                    string label = Path.GetFileName(path);
                    if (ImGui.Selectable(label, string.Equals(ProjectManager.Instance.ResolveAssetPath(currentPath),
                            ProjectManager.Instance.ResolveAssetPath(path), StringComparison.OrdinalIgnoreCase)))
                        selectedPath = ProjectManager.Instance.ToAssetReference(path);
                }
                if (selectedPath != null)
                    Apply(obj => obj.MaterialSettings.GlintTexturePath = selectedPath);
                ImGui.EndCombo();
            }

            float scale = _currentObject.MaterialSettings?.GlintScale ?? 1f;
            if (PropertyDragFloat(Localization.Label("text.panel.properties.glint_scale", "Scale"), ref scale,
                    0.01f, 0.001f, 1000f, "%.2f"))
                Apply(obj => obj.MaterialSettings.GlintScale = scale);
            float speed = _currentObject.MaterialSettings?.GlintSpeed ?? 1f;
            if (PropertyDragFloat(Localization.Label("text.panel.properties.glint_speed", "Speed"), ref speed,
                    0.01f, -float.MaxValue, float.MaxValue, "%.2f"))
                Apply(obj => obj.MaterialSettings.GlintSpeed = speed);
            float strength = _currentObject.MaterialSettings?.GlintStrength ?? 1f;
            if (PropertyDragFloat(Localization.Label("text.panel.properties.glint_strength", "Strength"), ref strength,
                    0.01f, 0f, float.MaxValue, "%.2f"))
                Apply(obj => obj.MaterialSettings.GlintStrength = strength);
        }

        ImGui.TreePop();
    }

    private void DrawCameraBladeControls(CameraSceneObject camera)
    {
        void Edit<T>(bool changed, string property, T value, Action<CameraSceneObject, T> set)
        {
            string path = "camera." + property;
            if (changed)
            {
                ApplyToSelectedObjects(obj =>
                {
                    if (obj is not CameraSceneObject selected) return;
                    set(selected, value);
                    Timeline?.RecordAutoKeyframe(selected, path);
                });
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext(path);
        }

        ImGui.TextUnformatted(Localization.T("text.panel.properties.camera_blades"));
        ImGui.PushID("cameraBlades");
        int count = camera.BladeCount;
        Edit(InputIntEditor(Localization.Label("text.panel.properties.camera_blade_count", "Blades"),
            ref count, 1, 4, 0, 16), "blade_count", count, (selected, value) => selected.BladeCount = value);
        float angle = camera.BladeAngle;
        Edit(InputFloatEditor(Localization.Label("text.panel.properties.camera_blade_angle", "Blade Angle (degrees)"),
            ref angle, 0.1f, -float.MaxValue, float.MaxValue, "%.2f"), "blade_angle", angle,
            (selected, value) => selected.BladeAngle = value);
        float stretch = camera.BladeStretch;
        Edit(InputFloatEditor(Localization.Label("text.panel.properties.camera_blade_stretch", "Blade Stretch (%)"),
            ref stretch, 1f, -100f, 100f, "%.1f"), "blade_stretch", stretch,
            (selected, value) => selected.BladeStretch = value);
        ImGui.PopID();
    }

    private void DrawCameraOrbitControls(CameraSceneObject camera)
    {
        void Edit<T>(bool changed, string property, T value, Action<CameraSceneObject, T> set)
        {
            string path = "camera." + property;
            if (changed)
            {
                ApplyToSelectedObjects(obj =>
                {
                    if (obj is not CameraSceneObject selected) return;
                    set(selected, value);
                    selected.UpdateVisualPosition();
                    Timeline?.RecordAutoKeyframe(selected, path);
                });
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext(path);
        }

        ImGui.TextUnformatted(Localization.T("text.panel.properties.camera_orbit"));
        ImGui.PushID("cameraOrbit");
        bool enabled = camera.OrbitEnabled;
        Edit(ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled"), ref enabled),
            "orbit_enabled", enabled, (selected, value) => selected.OrbitEnabled = value);
        if (camera.OrbitEnabled)
        {
            ImGui.Indent();
            float distance = camera.OrbitDistance;
            Edit(InputFloatEditor(Localization.Label("text.panel.properties.camera_orbit_distance", "Distance"),
                ref distance, 0.1f, 0f, float.MaxValue, "%.2f"), "orbit_distance", distance,
                (selected, value) => selected.OrbitDistance = value);
            float rotationXY = camera.OrbitRotationXY;
            Edit(InputFloatEditor(Localization.Label("text.panel.properties.camera_orbit_rotation_xy", "Rotation XY"),
                ref rotationXY, 0.1f, -float.MaxValue, float.MaxValue, "%.2f"), "orbit_rotation_xy", rotationXY,
                (selected, value) => selected.OrbitRotationXY = value);
            float rotationZ = camera.OrbitRotationZ;
            Edit(InputFloatEditor(Localization.Label("text.panel.properties.camera_orbit_rotation_z", "Rotation Z"),
                ref rotationZ, 0.1f, -float.MaxValue, float.MaxValue, "%.2f"), "orbit_rotation_z", rotationZ,
                (selected, value) => selected.OrbitRotationZ = value);
            bool lookAt = camera.OrbitLookAtPoint;
            Edit(ImGui.Checkbox(Localization.Label("text.panel.properties.camera_orbit_look_at", "Look at rotation point"),
                ref lookAt), "orbit_look_at", lookAt, (selected, value) => selected.OrbitLookAtPoint = value);
            ImGui.Unindent();
        }
        ImGui.PopID();
    }

    private void DrawMaterialColorAdjustments(MaterialColorAdjustments adjustments, string prefix,
        Action<string, vec3> apply)
    {
        foreach (var (key, label, hsv) in MaterialColorAdjustments.Channels)
        {
            vec3 current = adjustments[key];
            var value = new Vector3(current.x, current.y, current.z);
            string localized = Localization.Label("text.panel.properties." + key, label);
            var flags = ImGuiColorEditFlags.NoInputs;
            if (hsv) flags |= ImGuiColorEditFlags.InputHsv | ImGuiColorEditFlags.DisplayHsv;
            bool edited = ImGui.ColorEdit3(localized, ref value, flags);
            if (hsv && ImGui.IsItemHovered())
                ImGui.SetTooltip("Click to pick a color or edit H / S / V. Hue wraps; saturation and value clamp.");
            if (edited)
                apply(key, new vec3(value.X, value.Y, value.Z));
            RegisterPropertyContext($"{prefix}.{key}.r", $"{prefix}.{key}.g", $"{prefix}.{key}.b");
        }
    }

    private void DrawCameraMaterialControls(CameraSceneObject camera)
    {
        void Edit(bool edited, Action<CameraSceneObject> apply, params string[] paths)
        {
            if (edited)
            {
                ApplyToSelectedObjects(obj =>
                {
                    if (obj is not CameraSceneObject selected) return;
                    apply(selected);
                    foreach (string path in paths)
                        Timeline?.RecordAutoKeyframe(selected, path);
                });
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext(paths);
        }

        var blend = new Vector3(camera.BlendColor.x, camera.BlendColor.y, camera.BlendColor.z);
        Edit(ImGui.ColorEdit3(Localization.Label("text.panel.properties.blend_color", "Blend Color"),
                ref blend, ImGuiColorEditFlags.NoInputs),
            selected => selected.BlendColor = new vec3(blend.X, blend.Y, blend.Z),
            "camera.blend_r", "camera.blend_g", "camera.blend_b");

        DrawMaterialColorAdjustments(camera.ColorAdjustments, "camera", (key, value) =>
        {
            ApplyToSelectedObjects(obj =>
            {
                if (obj is not CameraSceneObject selected) return;
                selected.ColorAdjustments[key] = value;
                foreach (string component in new[] { "r", "g", "b" })
                    Timeline?.RecordAutoKeyframe(selected, $"camera.{key}.{component}");
            });
            ProjectManager.Instance.SetDirty(true);
        });

        var mix = new Vector3(camera.MixColor.x, camera.MixColor.y, camera.MixColor.z);
        Edit(ImGui.ColorEdit3(Localization.Label("text.panel.properties.mix_color", "Mix Color"),
                ref mix, ImGuiColorEditFlags.NoInputs),
            selected => selected.MixColor = new vec4(mix.X, mix.Y, mix.Z, selected.MixColor.w),
            "camera.mix_r", "camera.mix_g", "camera.mix_b");

        float amount = camera.MixColor.w;
        Edit(ImGui.SliderFloat(Localization.Label("text.panel.properties.mix_amount", "Mix Amount"),
                ref amount, 0f, 1f),
            selected => selected.MixColor = new vec4(selected.MixColor.xyz, amount),
            "camera.mix_amount");
    }

    private bool DrawColorManagementControls(ref bool enabled, ref int toneMapper, ref float exposure,
        ref float gamma, ref int look, CameraSceneObject? camera = null)
    {
        bool Edit<T>(bool edited, string property, T value, Func<CameraSceneObject, T> get,
            Action<CameraSceneObject, T> set, T defaultValue) where T : notnull
        {
            if (camera != null)
            {
                void Apply(object newValue) => ApplyToSelectedObjects(obj =>
                {
                    if (obj is CameraSceneObject selectedCamera)
                        set(selectedCamera, (T)newValue);
                });
                if (edited) Apply(value);
                RegisterPropertyContext("camera.custom.color_management." + property, () => get(camera), Apply, defaultValue);
            }
            else
            {
                switch (property)
                {
                    case "enabled": RegisterProjectPropertyContext(nameof(ColorManagementEnabled)); break;
                    case "tone_mapper": RegisterProjectPropertyContext(nameof(ColorManagementToneMapper), 0, ColorManagementToneMapperOptions.Length - 1); break;
                    case "exposure": RegisterProjectPropertyContext(nameof(ColorManagementExposure), -10, 10); break;
                    case "gamma": RegisterProjectPropertyContext(nameof(ColorManagementGamma), 0.1f, 5); break;
                    case "look": RegisterProjectPropertyContext(nameof(ColorManagementLook), 0, ColorManagementLookOptions.Length - 1); break;
                }
            }
            return edited;
        }

        ImGui.PushID(camera == null ? "colorManagement" : "cameraColorManagement");
        bool changed = Edit(ImGui.Checkbox(Localization.Label("text.panel.properties.enabled", "Enabled"), ref enabled),
            "enabled", enabled, obj => obj.ColorManagementEnabled, (obj, value) => obj.ColorManagementEnabled = value, true);
        if (enabled)
        {
            ImGui.Indent();
            changed |= Edit(ImGui.Combo(Localization.Label("text.panel.properties.color_management_tone_map", "Tone Map"), ref toneMapper,
                ColorManagementToneMapperOptions.Select(key => Localization.T(key)).ToArray(), ColorManagementToneMapperOptions.Length),
                "tone_mapper", toneMapper, obj => obj.ColorManagementToneMapper,
                (obj, value) => obj.ColorManagementToneMapper = Math.Clamp(value, 0, ColorManagementToneMapperOptions.Length - 1), 1);
            changed |= Edit(InputFloatEditor("Exposure (stops)", ref exposure, 0.05f, -10f, 10f),
                "exposure", exposure, obj => obj.ColorManagementExposure,
                (obj, value) => obj.ColorManagementExposure = SanitizeFloatValue(value, -10f, 10f), 0f);
            changed |= Edit(InputFloatEditor("Gamma", ref gamma, 0.01f, 0.1f, 5f),
                "gamma", gamma, obj => obj.ColorManagementGamma,
                (obj, value) => obj.ColorManagementGamma = SanitizeFloatValue(value, 0.1f, 5f), 2.2f);
            changed |= Edit(ImGui.Combo(Localization.Label("text.panel.properties.color_management_look", "Look"), ref look,
                ColorManagementLookOptions.Select(key => Localization.T(key)).ToArray(), ColorManagementLookOptions.Length),
                "look", look, obj => obj.ColorManagementLook,
                (obj, value) => obj.ColorManagementLook = Math.Clamp(value, 0, ColorManagementLookOptions.Length - 1), 0);
            ImGui.Unindent();
        }
        ImGui.PopID();
        return changed;
    }

    private void ApplyToSelectedObjects(Action<SceneObject> apply)
    {
        foreach (var obj in GetSelectedObjectsForEdit())
            apply(obj);
    }

    private static bool SupportsMaterialEdit(SceneObject obj) => obj is not (CameraSceneObject or LightSceneObject);

    private void ApplyMaterialEdit(Action<MaterialSettings> apply, bool alphaOnly = false,
        Action<SceneObject>? afterEdit = null)
    {
        ApplyToSelectedObjects(obj =>
        {
            if (!SupportsMaterialEdit(obj) || (alphaOnly && obj is BoneSceneObject))
                return;
            obj.SetExplicitMaterialSettings();
            apply(obj.MaterialSettings);
            obj.PropagateMaterialSettingsToChildren();
            afterEdit?.Invoke(obj);
            if (alphaOnly)
                Timeline?.RecordAutoKeyframe(obj, "material.alpha");
        });
        ProjectManager.Instance.SetDirty(true);
    }

    private void RegisterMaterialPropertyContext<T>(string path, Func<MaterialSettings, T> get,
        Action<MaterialSettings, T> set, T defaultValue, Action<SceneObject>? afterEdit = null)
    {
        var owner = _currentObject;
        RegisterPropertyContext(path, () => get(owner.MaterialSettings)!,
            value => ApplyMaterialEdit(m => set(m, (T)value), afterEdit: afterEdit), defaultValue!);
    }

    private void RebuildAutoEmission(SceneObject obj)
    {
        if (obj.SpawnCategory == "Blocks")
            SpawnMenu?.RebuildBlockMeshes(obj);
        else if (obj.SpawnCategory == "Scenery" && !string.IsNullOrWhiteSpace(obj.SourceAssetPath))
            SpawnMenu?.ApplyResourcePackToSpawnedObject(obj, obj.ResourcePackId);
    }

    private void ApplyLightEdit(Action<LightSceneObject> apply, params string[] channels)
    {
        bool spotOnly = channels.Length > 0 && channels[0].StartsWith("light.spot_", StringComparison.Ordinal);
        foreach (var obj in GetSelectedObjectsForEdit())
        {
            if (obj is not LightSceneObject light || (spotOnly && light.Type != LightType.Spot))
                continue;
            apply(light);
            foreach (string channel in channels)
                Timeline?.RecordAutoKeyframe(light, channel);
        }
        ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyToSelectedSubtrees(Action<SceneObject> apply)
    {
        foreach (var obj in GetSelectedObjectsForEdit())
            ApplyToSubtree(obj, apply);
    }

    private void ApplyPosition(vec3 pos)
    {
        vec3 origin = GetEditablePosition(_currentObject);
        vec3 delta = pos - origin;

        // MiBoneSceneObjects: position is an offset from the base pose.
        // Plain BoneSceneObjects (GLB): position is an offset from the rest pose.
        ApplyToSelectedObjects(obj =>
        {
            vec3 target = GetEditablePosition(obj) + delta;
            SetEditablePosition(obj, target);

            Timeline?.RecordAutoKeyframe(obj, "position.x");
            Timeline?.RecordAutoKeyframe(obj, "position.y");
            Timeline?.RecordAutoKeyframe(obj, "position.z");
        });
        ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyRotation(vec3 rot)
    {
        vec3 origin = GetEditableRotation(_currentObject);
        vec3 delta = rot - origin;

        ApplyToSelectedObjects(obj =>
        {
            if (obj is LightSceneObject { Type: LightType.Point }) return;
            vec3 target = GetEditableRotation(obj) + delta;
            SetEditableRotation(obj, target);

            Timeline?.RecordAutoKeyframe(obj, "rotation.x");
            Timeline?.RecordAutoKeyframe(obj, "rotation.y");
            Timeline?.RecordAutoKeyframe(obj, "rotation.z");
        });
        ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyScale(vec3 scale)
    {
        vec3 origin = GetEditableScale(_currentObject);
        vec3 delta = scale - origin;

        ApplyToSelectedObjects(obj =>
        {
            if (!SupportsMaterialEdit(obj)) return;
            vec3 cur = GetEditableScale(obj);
            vec3 target = cur + delta;
            SetEditableScale(obj, target);

            Timeline?.RecordAutoKeyframe(obj, "scale.x");
            Timeline?.RecordAutoKeyframe(obj, "scale.y");
            Timeline?.RecordAutoKeyframe(obj, "scale.z");
        });
        ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyBend(MiBoneSceneObject bone, vec3 angle, params string[] propertyPaths)
    {
        vec3 origin = bone.GetEditableBendAngle();
        vec3 delta = angle - origin;
        bool changedAny = false;
        ApplyToSelectedObjects(obj =>
        {
            if (obj is not MiBoneSceneObject selectedBone)
                return;

            selectedBone.SetEditableBendAngle(selectedBone.GetEditableBendAngle() + delta);
            foreach (var propertyPath in propertyPaths)
                Timeline?.RecordAutoKeyframe(selectedBone, propertyPath);
            changedAny = true;
        });

        if (!changedAny)
        {
            bone.SetEditableBendAngle(angle);
            foreach (var propertyPath in propertyPaths)
                Timeline?.RecordAutoKeyframe(bone, propertyPath);
            changedAny = true;
        }

        if (changedAny)
            ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyPivotOffset(vec3 pivot)
    {
        vec3 origin = _currentObject != null ? GetEditablePivotOffset(_currentObject) : vec3.Zero;
        vec3 delta = pivot - origin;

        ApplyToSelectedObjects(obj => obj.PivotOffset += obj.SpawnCategory == "Blocks" ? -delta : delta);
        ProjectManager.Instance.SetDirty(true);
    }

    private static vec3 GetEditablePivotOffset(SceneObject obj)
    {
        // Blocks expose a pivot in model coordinates; storage is the opposite visual translation.
        return obj.SpawnCategory == "Blocks" ? -obj.PivotOffset : obj.PivotOffset;
    }

    private static vec3 GetEditablePosition(SceneObject obj)
    {
        if (obj is MiBoneSceneObject miPos)
            return miPos.OffsetPosition;
        if (obj is BoneSceneObject bonePos)
            return bonePos.TargetPosition;
        return obj.LocalPosition;
    }

    private static void SetEditablePosition(SceneObject obj, vec3 value)
    {
        if (obj is MiBoneSceneObject miPos)
            miPos.OffsetPosition = value;
        else if (obj is BoneSceneObject bonePos)
            bonePos.TargetPosition = value;
        else
            obj.SetLocalPosition(value);
    }

    private static vec3 GetEditableRotation(SceneObject obj)
    {
        if (obj is MiBoneSceneObject miRot)
            return miRot.OffsetRotation;
        return obj.LocalRotation;
    }

    private static void SetEditableRotation(SceneObject obj, vec3 value)
    {
        if (obj is MiBoneSceneObject miRot)
            miRot.OffsetRotation = value;
        else
            obj.SetLocalRotation(value);
    }

    private static vec3 GetEditableScale(SceneObject obj)
    {
        if (obj is MiBoneSceneObject miScale)
            return miScale.OffsetScale;
        return obj.LocalScale;
    }

    private static void SetEditableScale(SceneObject obj, vec3 value)
    {
        if (obj is MiBoneSceneObject miScale)
            miScale.OffsetScale = value;
        else
            obj.SetLocalScale(value);
    }

    private bool EditVec3Editor(SceneObject keyframeObject, string idPrefix, ref vec3 value, float speed, float min, float max, string format, string label, string keyframePathPrefix)
    {
        bool changed = false;
        bool xChanged = false;
        bool yChanged = false;
        bool zChanged = false;
        float x = value.x;
        float y = value.y;
        float z = value.z;

        ImGui.TextUnformatted(Localization.DisplayText(label));
        ImGui.PushItemWidth(-ImGui.CalcTextSize("Z").X - ImGui.GetStyle().ItemInnerSpacing.X * 2);
        if (InputFloatEditor($"X##{idPrefix}X", ref x, speed, min, max, format))
        {
            changed = true;
            xChanged = true;
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            _ctxPropertyPath = $"{keyframePathPrefix}.x";
            _ctxMenuPos = ImGui.GetMousePos();
            _openPropContextMenu = true;
        }

        if (InputFloatEditor($"Y##{idPrefix}Y", ref y, speed, min, max, format))
        {
            changed = true;
            yChanged = true;
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            _ctxPropertyPath = $"{keyframePathPrefix}.y";
            _ctxMenuPos = ImGui.GetMousePos();
            _openPropContextMenu = true;
        }

        if (InputFloatEditor($"Z##{idPrefix}Z", ref z, speed, min, max, format))
        {
            changed = true;
            zChanged = true;
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            _ctxPropertyPath = $"{keyframePathPrefix}.z";
            _ctxMenuPos = ImGui.GetMousePos();
            _openPropContextMenu = true;
        }
        ImGui.PopItemWidth();

        if (changed)
        {
            value = new vec3(x, y, z);

            if (xChanged)
                Timeline?.RecordAutoKeyframe(keyframeObject, $"{keyframePathPrefix}.x");
            if (yChanged)
                Timeline?.RecordAutoKeyframe(keyframeObject, $"{keyframePathPrefix}.y");
            if (zChanged)
                Timeline?.RecordAutoKeyframe(keyframeObject, $"{keyframePathPrefix}.z");
        }

        return changed;
    }

    /// <summary>
    /// Applies new block-tile values to the currently selected object, clamps
    /// them to <see cref="SceneObject.MaxTilesPerAxis"/>, and rebuilds the
    /// block meshes to reflect the change.
    /// </summary>
    private void ApplyBlockTiling(int tileX, int tileY, int tileZ)
    {
        if (_currentObject == null) return;

        tileX = Math.Clamp(tileX, 1, SceneObject.MaxTilesPerAxis);
        tileY = Math.Clamp(tileY, 1, SceneObject.MaxTilesPerAxis);
        tileZ = Math.Clamp(tileZ, 1, SceneObject.MaxTilesPerAxis);

        bool dirty = false;
        ApplyToSelectedObjects(obj =>
        {
            if (!string.Equals(obj.SpawnCategory, "Blocks", StringComparison.Ordinal))
                return;

            obj.TileX = tileX;
            obj.TileY = tileY;
            obj.TileZ = tileZ;

            Timeline?.RecordAutoKeyframe(obj, "tile.x");
            Timeline?.RecordAutoKeyframe(obj, "tile.y");
            Timeline?.RecordAutoKeyframe(obj, "tile.z");

            if (SpawnMenu != null && SpawnMenu.RebuildBlockMeshes(obj))
                dirty = true;
        });

        if (dirty)
            ProjectManager.Instance.SetDirty(true);
    }

    private void ApplySceneryTiling(int tileX, int tileY, int tileZ, bool randomize)
    {
        if (_currentObject == null || SpawnMenu == null) return;

        tileX = Math.Clamp(tileX, 1, SceneObject.MaxTilesPerAxis);
        tileY = Math.Clamp(tileY, 1, SceneObject.MaxTilesPerAxis);
        tileZ = Math.Clamp(tileZ, 1, SceneObject.MaxTilesPerAxis);

        bool dirty = false;
        ApplyToSelectedObjects(obj =>
        {
            if (!string.Equals(obj.SpawnCategory, "Scenery", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(obj.SourceAssetPath))
                return;

            var previous = (obj.TileX, obj.TileY, obj.TileZ, obj.SceneryRandomize);
            (obj.TileX, obj.TileY, obj.TileZ, obj.SceneryRandomize) = (tileX, tileY, tileZ, randomize);
            if (SpawnMenu.ApplyResourcePackToSpawnedObject(obj, obj.ResourcePackId))
                dirty = true;
            else
                (obj.TileX, obj.TileY, obj.TileZ, obj.SceneryRandomize) = previous;
        });

        if (dirty)
            ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyTemporaryItemSheetSlot(int columnIndex, int rowIndex)
    {
        if (_currentObject == null || SpawnMenu == null)
            return;

        bool changedAny = false;
        ApplyToSelectedObjects(obj =>
        {
            if (!SpawnMenu.ApplyTemporaryItemSheetSlotToSpawnedObject(obj, columnIndex, rowIndex))
                return;

            Timeline?.RecordAutoKeyframe(obj, "item.slot");
            Timeline?.RecordAutoKeyframe(obj, "item.custom_slot");
            changedAny = true;
        });

        if (changedAny)
            ProjectManager.Instance.SetDirty(true);
    }

    private void ApplyCubeUvMapping(bool mapped)
    {
        if (_currentObject == null) return;

        bool changedAny = false;
        ApplyToSelectedObjects(obj =>
        {
            if (!string.Equals(obj.SpawnCategory, "Primitives", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(obj.ObjectType, "Cube", StringComparison.OrdinalIgnoreCase))
                return;

            var cubeMesh = obj.Visuals.OfType<CubeMesh>().FirstOrDefault();
            if (cubeMesh != null)
            {
                cubeMesh.SetMapped(mapped);
                obj.PrimitiveCubeMapped = mapped;
                changedAny = true;
                return;
            }

            if (Gl == null)
                return;

            uint existingTextureId = obj.Visuals.FirstOrDefault()?.TextureId ?? 0;
            foreach (var mesh in obj.Visuals.ToList())
                mesh.Dispose();
            obj.Visuals.Clear();

            var rebuilt = new CubeMesh(Gl, mapped)
            {
                TextureId = existingTextureId
            };
            obj.AddMesh(rebuilt);
            obj.PrimitiveCubeMapped = mapped;
            changedAny = true;
        });

        if (changedAny)
            ProjectManager.Instance.SetDirty(true);
    }

    /// <summary>
    /// Applies an appearance-setting mutation to this object and all current descendants.
    /// </summary>
    private static void ApplyToSubtree(SceneObject root, Action<SceneObject> apply)
    {
        if (root == null) return;

        apply(root);
        foreach (var child in root.GetAllDescendants())
            apply(child);
    }

    /// <summary>
    /// Applies an appearance-setting mutation to descendants only.
    /// </summary>
    private static void ApplyToDescendants(SceneObject root, Action<SceneObject> apply)
    {
        if (root == null) return;

        foreach (var child in root.GetAllDescendants())
            apply(child);
    }

    /// <summary>
    /// Ensures <see cref="SceneObject.MaterialSettings"/> is non-null before writing.
    /// </summary>
    private void EnsureMaterialSettings()
    {
        if (_currentObject == null) return;
        if (_currentObject.MaterialSettings == null)
            _currentObject.MaterialSettings = new MaterialSettings();
    }

    /// <summary>
    /// Builds a cache of user-imported textures. Scans the project's images folder
    /// to find all imported texture files. Also maps currently loaded texture IDs to their paths.
    /// This ensures imported textures are always shown in the dropdown, even if not currently applied.
    /// </summary>
    private void RefreshLoadedTextures()
    {
        _loadedTexturePathCache.Clear();

        if (Viewport?.SceneObjects == null || !ProjectManager.Instance.HasProject)
            return;

        foreach (var asset in ProjectManager.Instance.GetProjectAssets().Where(asset => asset.AssetType == ProjectAssetType.Image))
        {
            string path = ProjectManager.Instance.GetAssetFullPath(asset);
            uint id = (uint)path.GetHashCode() & 0x7FFFFFFF;
            if (id != 0 && File.Exists(path)) _loadedTexturePathCache[id] = path;
        }

        // First, scan for imported texture files in the project images folder
        string texturesFolder = Path.Combine(ProjectManager.Instance.ProjectFolder, "images");
        if (Directory.Exists(texturesFolder))
        {
            foreach (var filePath in Directory.EnumerateFiles(texturesFolder))
            {
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga" or ".gif" or ".webp" or ".tiff")
                {
                    // Use the relative path as a stable key for imported textures
                    string relativePath = Path.GetRelativePath(ProjectManager.Instance.ProjectFolder, filePath);
                    // Create a stable "fake" ID based on the filename hash
                    uint fakeId = (uint)relativePath.GetHashCode() & 0x7FFFFFFF; // Ensure positive
                    if (fakeId != 0 && !_loadedTexturePathCache.Values.Contains(filePath, StringComparer.OrdinalIgnoreCase))
                    {
                        _loadedTexturePathCache[fakeId] = filePath;
                    }
                }
            }
        }

        // Then scan geometry to find currently loaded textures and map their real IDs
        foreach (var obj in Viewport.SceneObjects)
        {
            ScanGeometryObjectForTextures(obj);
        }

        _cachedTextureIds = _loadedTexturePathCache.Keys.ToArray();
    }

    private static bool SupportsAlbedoTexture(SceneObject obj)
        => obj is CharacterSceneObject || obj.Visuals.Any(mesh => !mesh.PickOnly) ||
           obj.Children.Any(child => child.UsePropertyInheritance && child.InheritTexture && SupportsAlbedoTexture(child));

    private static uint GetDisplayedAlbedoTextureId(SceneObject obj)
    {
        bool hasVisuals = false;
        foreach (var mesh in obj.Visuals)
        {
            if (mesh.PickOnly) continue;
            hasVisuals = true;
            if (mesh.TextureId != 0) return mesh.TextureId;
        }
        if (!hasVisuals)
            foreach (var child in obj.Children)
            {
                uint texture = GetDisplayedAlbedoTextureId(child);
                if (texture != 0) return texture;
            }
        return 0;
    }

    private void ScanGeometryObjectForTextures(SceneObject obj)
    {
        if (obj == null) return;

        if (SupportsAlbedoTexture(obj))
        {
            // Scan this object's meshes for loaded textures
            foreach (var mesh in obj.Visuals.Where(mesh => mesh.TextureId != 0 && !_loadedTexturePathCache.ContainsKey(mesh.TextureId)))
            {
                // Map the real texture ID to its path
                string? loadedPath = MineImatorLoader.Instance.GetTexturePath(mesh.TextureId);
                if (!string.IsNullOrEmpty(loadedPath) || !string.IsNullOrEmpty(obj.AlbedoTexturePath))
                {
                    string fullPath = loadedPath ?? ProjectManager.Instance.ResolveAssetPath(obj.AlbedoTexturePath);

                    // Replace any existing fake/import entry that points to the same file
                    // so this texture appears only once in the dropdown.
                    uint duplicateKey = 0;
                    foreach (var (existingKey, existingPath) in _loadedTexturePathCache)
                    {
                        if (existingKey == mesh.TextureId) continue;
                        if (string.Equals(Path.GetFullPath(existingPath), Path.GetFullPath(fullPath), StringComparison.OrdinalIgnoreCase))
                        {
                            duplicateKey = existingKey;
                            break;
                        }
                    }

                    if (duplicateKey != 0)
                        _loadedTexturePathCache.Remove(duplicateKey);

                    _loadedTexturePathCache[mesh.TextureId] = fullPath;
                }
                else
                {
                    // Fallback if no path is stored
                    _loadedTexturePathCache[mesh.TextureId] = $"Texture_{mesh.TextureId}";
                }
            }
        }

        // Scan children recursively
        foreach (var child in obj.Children)
        {
            ScanGeometryObjectForTextures(child);
        }
    }

    private static void PushChannelSliderColors(Vector4 tint)
    {
        var colors = ImGui.GetStyle().Colors;
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Lerp(colors[(int)ImGuiCol.FrameBg], tint, 0.25f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Vector4.Lerp(colors[(int)ImGuiCol.FrameBgHovered], tint, 0.35f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Vector4.Lerp(colors[(int)ImGuiCol.FrameBgActive], tint, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, tint);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, Vector4.Lerp(tint, Vector4.One, 0.20f));
    }

    private void DrawOutlineControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].Outline;
        string basePath = $"camera.effect.{index}.outline";
        var color = new Vector3(settings.ColorR, settings.ColorG, settings.ColorB);
        if (ImGui.ColorEdit3(Localization.Label("text.common.color", "Color##outline"), ref color, ImGuiColorEditFlags.NoInputs))
        {
            settings.SetValue("color.r", color.X);
            settings.SetValue("color.g", color.Y);
            settings.SetValue("color.b", color.Z);
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.r");
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.g");
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.b");
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterPropertyContext($"{basePath}.color.r", $"{basePath}.color.g", $"{basePath}.color.b");
        foreach (var control in OutlineSettings.Controls)
        {
            if (control.Key.StartsWith("color.", StringComparison.Ordinal) ||
                (!settings.NormalPass && control.Key is "normal_threshold" or "normal_fade"))
                continue;
            float value = settings.GetValue(control.Key);
            bool changed;
            if (control.Key == "normal_pass")
            {
                bool enabled = settings.NormalPass;
                changed = ImGui.Checkbox(Localization.DisplayLabel(control.Label), ref enabled);
                value = enabled ? 1f : 0f;
            }
            else if (control.Key == "mode")
            {
                int mode = (int)settings.BlendMode;
                string[] modes = { "Normal", "Add", "Screen", "Multiply", "Overlay" };
                changed = ImGui.Combo(Localization.DisplayLabel(control.Label), ref mode,
                    modes.Select(Localization.DisplayLabel).ToArray(), modes.Length);
                value = mode;
            }
            else
                changed = ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                    control.Min, control.Max, control.Key == "strength" ? "%.1f%%" :
                    control.Key == "radius" ? "%.1f px" : "%.3f", ImGuiSliderFlags.AlwaysClamp);
            if (changed)
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        ImGui.PopID();
    }

    private void DrawPixelateControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].Pixelate;
        string path = $"camera.effect.{index}.pixelate.size";
        float size = settings.Size;
        if (ImGui.SliderFloat(Localization.Label("text.panel.properties.pixelate_size", "Pixel Size (px)"), ref size,
                1f, 256f, "%.0f px", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.SetValue("size", size);
            Timeline?.RecordAutoKeyframe(camera, path);
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterPropertyContext(path);
        ImGui.PopID();
    }

    private void DrawMotionBlurControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].MotionBlur;
        string path = $"camera.effect.{index}.motion_blur.shutter_angle";
        float angle = settings.ShutterAngle;
        if (ImGui.SliderFloat(Localization.Label("text.panel.properties.motion_blur_shutter_angle", "Shutter Angle (degrees)"),
                ref angle, 0f, 360f, "%.0f°", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.SetValue("shutter_angle", angle);
            Timeline?.RecordAutoKeyframe(camera, path);
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterPropertyContext(path);
        ImGui.PopID();
    }

    private void DrawCinematicBarsControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].CinematicBars;
        string basePath = $"camera.effect.{index}.cinematic_bars";
        foreach (var control in CinematicBarsSettings.Controls)
        {
            if (control.Key.StartsWith("color.", StringComparison.Ordinal))
                continue;
            float value = settings.GetValue(control.Key);
            if (ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                    control.Min, control.Max, control.Key == "rotation" ? "%.1f deg" : "%.1f%%",
                    ImGuiSliderFlags.AlwaysClamp))
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        var color = new Vector3(settings.ColorR, settings.ColorG, settings.ColorB);
        if (ImGui.ColorEdit3(Localization.Label("text.common.color", "Color##cinematicBars"), ref color, ImGuiColorEditFlags.NoInputs))
        {
            settings.SetValue("color.r", color.X);
            settings.SetValue("color.g", color.Y);
            settings.SetValue("color.b", color.Z);
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.r");
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.g");
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.b");
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterPropertyContext($"{basePath}.color.r", $"{basePath}.color.g", $"{basePath}.color.b");
        ImGui.PopID();
    }

    private void DrawHeatDistortControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].HeatDistort;
        string basePath = $"camera.effect.{index}.heat_distort";
        foreach (var control in HeatDistortSettings.Controls)
        {
            float value = settings.GetValue(control.Key);
            if (ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                    control.Min, control.Max, "%.1f%%"))
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        ImGui.PopID();
    }

    private void DrawVhsControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].Vhs;
        string basePath = $"camera.effect.{index}.vhs";
        foreach (var control in VhsSettings.Controls)
        {
            float value = settings.GetValue(control.Key);
            if (ImGui.SliderFloat(Localization.Label($"text.panel.properties.vhs_{control.Key}", control.Label), ref value,
                    control.Min, control.Max, "%.1f%%"))
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        ImGui.PopID();
    }

    private void DrawDistortControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].Distort;
        string basePath = $"camera.effect.{index}.distort";
        foreach (var control in DistortSettings.Controls)
        {
            float value = settings.GetValue(control.Key);
            bool changed;
            if (control.Key == "repeat_image")
            {
                bool enabled = settings.RepeatImage;
                changed = ImGui.Checkbox(Localization.DisplayLabel(control.Label), ref enabled);
                value = enabled ? 1f : 0f;
            }
            else
                changed = ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                    control.Min, control.Max, "%.1f%%");
            if (changed)
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        ImGui.PopID();
    }

    private void DrawChromaticAberrationControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].ChromaticAberration;
        string basePath = $"camera.effect.{index}.chromatic_aberration";
        foreach (var control in ChromaticAberrationSettings.Controls)
        {
            float value = settings.GetValue(control.Key);
            Vector4? channelColor = control.Key switch
            {
                "red_offset" => new Vector4(0.90f, 0.25f, 0.25f, 1f),
                "green_offset" => new Vector4(0.20f, 0.75f, 0.35f, 1f),
                "blue_offset" => new Vector4(0.25f, 0.50f, 0.95f, 1f),
                _ => null
            };
            if (channelColor is Vector4 tint)
                PushChannelSliderColors(tint);
            bool changed;
            if (control.Key == "distort_rgb")
            {
                bool enabled = settings.DistortRgb;
                changed = ImGui.Checkbox(Localization.DisplayLabel(control.Label), ref enabled);
                value = enabled ? 1f : 0f;
            }
            else
                changed = ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                    control.Min, control.Max, "%.1f%%");
            if (channelColor.HasValue)
                ImGui.PopStyleColor(5);
            if (changed)
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        ImGui.PopID();
    }

    private void DrawVignetteControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].Vignette;
        string basePath = $"camera.effect.{index}.vignette";
        foreach (var control in VignetteSettings.Controls)
        {
            if (control.Key.StartsWith("color.", StringComparison.Ordinal))
                continue;
            float value = settings.GetValue(control.Key);
            if (ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                control.Min, control.Max, "%.1f%%", ImGuiSliderFlags.AlwaysClamp))
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        var color = new Vector3(settings.ColorR, settings.ColorG, settings.ColorB);
        if (ImGui.ColorEdit3(Localization.Label("text.common.color", "Color##vignette"), ref color, ImGuiColorEditFlags.NoInputs))
        {
            settings.SetValue("color.r", color.X);
            settings.SetValue("color.g", color.Y);
            settings.SetValue("color.b", color.Z);
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.r");
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.g");
            Timeline?.RecordAutoKeyframe(camera, $"{basePath}.color.b");
            ProjectManager.Instance.SetDirty(true);
        }
        RegisterPropertyContext($"{basePath}.color.r", $"{basePath}.color.g", $"{basePath}.color.b");
        ImGui.PopID();
    }

    private void DrawLensDirtControls(CameraSceneObject camera, int index)
    {
        ImGui.PushID(index);
        var settings = camera.Effects[index].LensDirt;
        DrawLensDirtTextureSelector(camera, settings);
        string basePath = $"camera.effect.{index}.lens_dirt";
        foreach (var control in LensDirtSettings.Controls)
        {
            float value = settings.GetValue(control.Key);
            bool changed;
            if (control.Key is "affected_by_bloom" or "affected_by_glow")
            {
                bool enabled = value >= 0.5f;
                changed = ImGui.Checkbox(Localization.DisplayLabel(control.Label), ref enabled);
                value = enabled ? 1f : 0f;
            }
            else
                changed = ImGui.SliderFloat(Localization.DisplayLabel(control.Label), ref value,
                    control.Min, control.Max, "%.1f%%", ImGuiSliderFlags.AlwaysClamp);
            if (changed)
            {
                settings.SetValue(control.Key, value);
                Timeline?.RecordAutoKeyframe(camera, $"{basePath}.{control.Key}");
                ProjectManager.Instance.SetDirty(true);
            }
            RegisterPropertyContext($"{basePath}.{control.Key}");
        }
        ImGui.PopID();
    }

    private void DrawLensDirtTextureSelector(CameraSceneObject camera, LensDirtSettings settings)
    {
        string current = settings.TexturePath;
        string label = string.IsNullOrEmpty(current) ? Localization.T("text.panel.properties.none") : TextureSheetPicker.Label(current);
        ImGui.TextUnformatted(Localization.T("text.panel.properties.lens_dirt_texture"));
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##LensDirtTexture", label))
        {
            if (ImGui.Selectable(Localization.T("text.panel.properties.none"), string.IsNullOrEmpty(current)))
                Assign("");
            foreach (string path in _loadedTexturePathCache.Values
                .Concat(ProjectManager.Instance.GetProjectAssets()
                    .Where(asset => asset.AssetType == ProjectAssetType.Image)
                    .Select(asset => ProjectManager.Instance.GetAssetFullPath(asset)))
                .Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (TextureSheetPicker.IsGeneratedTile(path)) continue;
                if (ImGui.Selectable(Path.GetFileName(path) + "##" + path,
                    string.Equals(ProjectManager.Instance.ResolveAssetPath(current), path, StringComparison.OrdinalIgnoreCase)))
                    ApplySheetSelection(path, Assign);
            }
            ImGui.EndCombo();
        }
        if (ImGui.Button(Localization.Label("text.panel.properties.load_new_texture", "Load new texture..."), new Vector2(-1, 0)))
            RequestTextureImport(Assign);
        DrawTextureSheetPicker("LensDirtSheet", current, Assign);
        if (!string.IsNullOrEmpty(_pbrImportError))
            UiText.Wrapped(_pbrImportError);

        void Assign(string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                path = ResolveAlbedoTexturePathForProject(path);
                if (Gl == null || camera.LoadTexture(path, reload: true) == 0)
                {
                    _pbrImportError = $"Could not load lens dirt texture '{Path.GetFileName(path)}'.";
                    return;
                }
            }
            settings.TexturePath = path;
            _pbrImportError = "";
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private void DrawAuxiliaryTextureSelector(bool normal)
    {
        string slot = normal ? "Normal" : "Emission";
        string ownPath = normal ? _currentObject.NormalTexturePath : _currentObject.EmissionTexturePath;
        string ownPack = normal ? _currentObject.NormalResourcePackId : _currentObject.EmissionResourcePackId;
        string effectivePath = _currentObject.GetEffectiveAuxiliaryTexturePath(normal);
        string effectivePack = _currentObject.GetEffectiveAuxiliaryResourcePackId(normal);
        string currentLabel = !string.IsNullOrEmpty(effectivePack) ? effectivePack : string.IsNullOrEmpty(effectivePath)
            ? Localization.T("text.panel.properties.none")
            : TextureSheetPicker.Label(effectivePath);

        ImGui.PushID(slot + "Texture");
        ImGui.TextUnformatted(Localization.T(normal
            ? "text.panel.properties.normal_texture"
            : "text.panel.properties.emission_texture"));
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##TextureCombo", currentLabel))
        {
            if (ImGui.Selectable(Localization.T("text.panel.properties.none"), string.IsNullOrEmpty(ownPath) && string.IsNullOrEmpty(ownPack)))
                AssignAuxiliaryTexture(normal, "");

            if (_currentObject.SpawnCategory is "Blocks" or "Items" or "Scenery")
            {
                ImGui.SeparatorText(Localization.T("text.panel.properties.resource_pack"));
                foreach (string packId in MinecraftDataLoader.GetAvailableResourcePackIds())
                {
                    bool selected = string.Equals(effectivePack, packId, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(packId + "##pack", selected))
                        AssignAuxiliaryTexture(normal, "", packId);
                    if (selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.Separator();
            }

            var paths = _loadedTexturePathCache.Values
                .Concat(ProjectManager.Instance.GetProjectAssets()
                    .Where(asset => asset.AssetType == ProjectAssetType.Image)
                    .Select(asset => ProjectManager.Instance.GetAssetFullPath(asset)))
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            foreach (string path in paths)
            {
                if (TextureSheetPicker.IsGeneratedTile(path)) continue;
                bool selected = string.Equals(ProjectManager.Instance.ResolveAssetPath(effectivePath),
                    path, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(Path.GetFileName(path) + "##" + path, selected))
                    ApplySheetSelection(path, selectedPath => AssignAuxiliaryTexture(normal, selectedPath));
                if (selected) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        if (ImGui.Button(Localization.Label("text.panel.properties.load_new_texture", "Load new texture..."), new Vector2(-1, 0)))
        {
            RequestTextureImport(path => AssignAuxiliaryTexture(normal, path));
        }
        DrawTextureSheetPicker(slot + "Sheet", effectivePath, path => AssignAuxiliaryTexture(normal, path));
        if ((!string.IsNullOrEmpty(ownPath) || !string.IsNullOrEmpty(ownPack)) &&
            ImGui.Button(Localization.Label("text.panel.properties.clear_texture", "Clear texture"), new Vector2(-1, 0)))
            AssignAuxiliaryTexture(normal, "");
        ImGui.PopID();
        ImGui.Spacing();
    }

    private void AssignAuxiliaryTexture(bool normal, string path, string resourcePackId = "")
    {
        if (!string.IsNullOrEmpty(path))
        {
            try
            {
                path = ProjectManager.Instance.ResolveAssetPath(path);
                string tilePath = path;
                string name = Path.GetFileNameWithoutExtension(ProjectManager.Instance.FindTextureSheet(path)?.DisplayName ?? path);
                bool directX = normal && (name.Contains("nor_dx", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("normaldx", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("normal_dx", StringComparison.OrdinalIgnoreCase));
                path = ResolveAlbedoTexturePathForProject(PbrMaterialImporter.ImportTexture(path, color: !normal, directXNormal: directX));
                ProjectManager.Instance.RegisterTextureSheetTileAlias(tilePath, path);
                if (Gl == null || _currentObject.LoadTexture(path, reload: true) == 0)
                    throw new InvalidDataException($"Could not load material texture '{Path.GetFileName(path)}'.");
                path = ProjectManager.Instance.ToProjectRelativePath(path);
                _pbrImportError = "";
            }
            catch (Exception ex)
            {
                _pbrImportError = ex.Message;
                return;
            }
        }
        EnsureMaterialSettings();
        _currentObject.SetExplicitMaterialSettings();
        if (normal)
        {
            _currentObject.NormalTexturePath = path;
            _currentObject.NormalResourcePackId = MinecraftDataLoader.NormalizeResourcePackId(resourcePackId);
            _currentObject.MaterialSettings.NormalEnabled = !string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(resourcePackId);
        }
        else
        {
            _currentObject.EmissionTexturePath = path;
            _currentObject.EmissionResourcePackId = MinecraftDataLoader.NormalizeResourcePackId(resourcePackId);
            if (!string.IsNullOrEmpty(path) || !string.IsNullOrEmpty(resourcePackId))
            {
                var settings = _currentObject.MaterialSettings;
                settings.EmissionEnabled = true;
                if (settings.EmissionColor.x == 0f && settings.EmissionColor.y == 0f && settings.EmissionColor.z == 0f)
                    settings.EmissionColor = new vec4(1f);
                if (settings.EmissionEnergy <= 0f) settings.EmissionEnergy = 1f;
            }
        }
        _pbrImportError = "";
        _currentObject.PropagateMaterialSettingsToChildren();
        ProjectManager.Instance.SetDirty(true);
    }

    private void DrawPbrMaterialImport()
    {
        if (!SupportsAlbedoTexture(_currentObject)) return;
        if (ImGui.Button(Localization.Label("text.panel.properties.import_pbr", "Import PBR texture set..."), new Vector2(-1, 0)))
        {
            var result = Dialog.FileOpen("png,jpg,jpeg,bmp,tga,gif,hdr,exr");
            if (result.IsOk && !string.IsNullOrWhiteSpace(result.Path))
            {
                try
                {
                    var imported = PbrMaterialImporter.Import(result.Path);
                    string albedo = string.IsNullOrEmpty(imported.AlbedoPath) ? "" : ResolveAlbedoTexturePathForProject(imported.AlbedoPath);
                    string normal = string.IsNullOrEmpty(imported.NormalPath) ? "" : ResolveAlbedoTexturePathForProject(imported.NormalPath);
                    string emission = string.IsNullOrEmpty(imported.EmissionPath) ? "" : ResolveAlbedoTexturePathForProject(imported.EmissionPath);
                    string surface = string.IsNullOrEmpty(imported.SurfacePath) ? "" : ResolveAlbedoTexturePathForProject(imported.SurfacePath);
                    // Validate every GPU upload before replacing the current material.
                    foreach (string path in new[] { albedo, normal, emission, surface })
                        if (!string.IsNullOrEmpty(path) && _currentObject.LoadTexture(path, reload: true) == 0)
                            throw new InvalidDataException($"Could not load material texture '{Path.GetFileName(path)}'.");

                    EnsureMaterialSettings();
                    _currentObject.SetExplicitMaterialSettings();
                    if (!string.IsNullOrEmpty(albedo)) OnLoadAlbedoTextureForObject(_currentObject, albedo);
                    _currentObject.NormalTexturePath = ProjectManager.Instance.ToProjectRelativePath(normal);
                    _currentObject.EmissionTexturePath = ProjectManager.Instance.ToProjectRelativePath(emission);
                    _currentObject.SurfaceTexturePath = ProjectManager.Instance.ToProjectRelativePath(surface);
                    _currentObject.OcclusionTexturePath = RegisterSurfaceSource(imported.OcclusionPath);
                    _currentObject.RoughnessTexturePath = RegisterSurfaceSource(imported.RoughnessPath);
                    _currentObject.MetallicTexturePath = RegisterSurfaceSource(imported.MetallicPath);
                    _currentObject.HeightTexturePath = RegisterSurfaceSource(imported.HeightPath);
                    _currentObject.NormalResourcePackId = "";
                    _currentObject.EmissionResourcePackId = "";
                    var material = _currentObject.MaterialSettings;
                    material.PbrEnabled = true;
                    material.NormalEnabled = !string.IsNullOrEmpty(normal);
                    material.NormalStrength = 1f;
                    material.OcclusionStrength = 1f;
                    material.HeightScale = imported.HasHeight ? 0.02f : 0f;
                    material.Roughness = imported.HasRoughness ? 1f : 0.5f;
                    material.Metallic = imported.HasMetallic ? 1f : 0f;
                    material.EmissionEnabled = !string.IsNullOrEmpty(emission);
                    material.EmissionColor = new vec4(1f);
                    material.EmissionEnergy = 1f;
                    material.AutoEmission = false;
                    _currentObject.PropagateMaterialSettingsToChildren();
                    ProjectManager.Instance.SetDirty(true);
                    _pbrImportError = "";
                }
                catch (Exception ex)
                {
                    _pbrImportError = ex.Message;
                    Console.Error.WriteLine($"PBR material import failed: {ex.Message}");
                }
            }
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Localization.T("text.panel.properties.import_pbr_hint"));
        ImGui.Spacing();
    }

    private void DrawPbrSurfaceControls()
    {
        var settings = _currentObject.MaterialSettings;
        bool enabled = settings.PbrEnabled;
        float normalStrength = settings.NormalStrength;
        float occlusionStrength = settings.OcclusionStrength;
        float heightScale = settings.HeightScale;
        bool pbrChanged = ImGui.Checkbox(Localization.Label("text.panel.properties.pbr_enabled", "PBR shading"), ref enabled);
        RegisterPropertyContext("material.pbr_enabled");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Localization.T("text.panel.properties.pbr_hint"));
        bool normalChanged = false;
        bool occlusionChanged = false;
        bool heightChanged = false;
        bool changed = pbrChanged;
        ImGui.Spacing();

        DrawAuxiliaryTextureSelector(true);
        if (enabled)
        {
            normalChanged = ImGui.SliderFloat(Localization.Label("text.panel.properties.normal_strength", "Normal strength"), ref normalStrength, 0f, 2f);
            changed |= normalChanged;
            RegisterPropertyContext("material.normal_strength");
        }

        ImGui.Separator();
        ImGui.TextWrapped(Localization.T("text.panel.properties.individual_surface_hint"));
        ImGui.TextWrapped(Localization.T("text.panel.properties.surface_multiplier_hint"));
        DrawSurfaceTextureSelector(1);
        DrawSurfaceTextureSelector(2);
        DrawSurfaceTextureSelector(0);
        if (enabled)
        {
            occlusionChanged = ImGui.SliderFloat(Localization.Label("text.panel.properties.occlusion_strength", "Material AO"), ref occlusionStrength, 0f, 1f);
            changed |= occlusionChanged;
            RegisterPropertyContext("material.occlusion_strength");
        }

        DrawSurfaceTextureSelector(3);
        if (enabled)
        {
            heightChanged = ImGui.SliderFloat(Localization.Label("text.panel.properties.height_scale", "Height / parallax"), ref heightScale, 0f, 0.1f, "%.3f");
            changed |= heightChanged;
            RegisterPropertyContext("material.height_scale");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(Localization.T("text.panel.properties.height_hint"));
            string surfacePath = _currentObject.GetEffectiveSurfaceTexturePath();
            if (!string.IsNullOrEmpty(surfacePath))
            {
                ImGui.Separator();
                ImGui.TextWrapped(Localization.T("text.panel.properties.surface_texture") + ": " + Path.GetFileName(surfacePath));
                if (!string.IsNullOrEmpty(_currentObject.SurfaceTexturePath) &&
                    ImGui.Button(Localization.Label("text.panel.properties.clear_surface", "Clear surface maps")))
                {
                    _currentObject.SurfaceTexturePath = "";
                    _currentObject.OcclusionTexturePath = null;
                    _currentObject.RoughnessTexturePath = null;
                    _currentObject.MetallicTexturePath = null;
                    _currentObject.HeightTexturePath = null;
                    heightScale = 0f;
                    heightChanged = true;
                    changed = true;
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(Localization.T("text.panel.properties.surface_hint"));
            }
        }
        if (changed)
        {
            _currentObject.SetExplicitMaterialSettings();
            settings = _currentObject.MaterialSettings;
            settings.PbrEnabled = enabled;
            settings.NormalStrength = normalStrength;
            settings.OcclusionStrength = occlusionStrength;
            settings.HeightScale = heightScale;
            _currentObject.PropagateMaterialSettingsToChildren();
            if (pbrChanged) Timeline?.RecordAutoKeyframe(_currentObject, "material.pbr_enabled");
            if (normalChanged) Timeline?.RecordAutoKeyframe(_currentObject, "material.normal_strength");
            if (occlusionChanged) Timeline?.RecordAutoKeyframe(_currentObject, "material.occlusion_strength");
            if (heightChanged) Timeline?.RecordAutoKeyframe(_currentObject, "material.height_scale");
            ProjectManager.Instance.SetDirty(true);
        }
    }

    private string? RegisterSurfaceSource(string? path) => string.IsNullOrEmpty(path) ? path
        : ProjectManager.Instance.ToProjectRelativePath(ResolveAlbedoTexturePathForProject(path));

    private void DrawSurfaceTextureSelector(int channel)
    {
        var source = _currentObject.GetEffectiveSurfaceTextureSource();
        string? path = channel switch
        {
            0 => source?.OcclusionTexturePath,
            1 => source?.RoughnessTexturePath,
            2 => source?.MetallicTexturePath,
            _ => source?.HeightTexturePath
        };
        string labelKey = channel switch
        {
            0 => "text.panel.properties.occlusion_texture",
            1 => "text.panel.properties.roughness_texture",
            2 => "text.panel.properties.metallic_texture",
            _ => "text.panel.properties.height_texture"
        };
        bool hasMap = source != null && path != "";
        string currentLabel = !hasMap ? Localization.T("text.panel.properties.none")
            : path == null ? Localization.T("text.panel.properties.baked_surface_map") : TextureSheetPicker.Label(path);
        ImGui.PushID("SurfaceMap" + channel);
        ImGui.TextUnformatted(Localization.T(labelKey));
        ImGui.TextWrapped(currentLabel);
        if (ImGui.BeginCombo("##SurfaceTexture", currentLabel))
        {
            foreach (var asset in ProjectManager.Instance.GetProjectAssets().Where(asset => asset.AssetType == ProjectAssetType.Image).ToArray())
            {
                string assetPath = ProjectManager.Instance.GetAssetFullPath(asset);
                if (TextureSheetPicker.IsGeneratedTile(assetPath)) continue;
                if (ImGui.Selectable(asset.DisplayName + "##" + assetPath))
                    ApplySheetSelection(assetPath, selectedPath => AssignSurfaceTexture(channel, selectedPath));
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(path)) ImGui.SetTooltip(path);
        float availableWidth = ImGui.GetContentRegionAvail().X;
        float buttonWidth = hasMap ? Math.Max(1f, (availableWidth - ImGui.GetStyle().ItemSpacing.X) * 0.5f) : availableWidth;
        if (ImGui.Button(Localization.Label("text.panel.properties.load_new_texture", "Load new texture..."), new Vector2(buttonWidth, 0)))
        {
            RequestTextureImport(selectedPath => AssignSurfaceTexture(channel, selectedPath));
        }
        if (hasMap)
        {
            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.panel.properties.clear_texture", "Clear texture"), new Vector2(buttonWidth, 0)))
                AssignSurfaceTexture(channel, "");
        }
        DrawTextureSheetPicker("SurfaceSheet" + channel, path ?? "", selectedPath => AssignSurfaceTexture(channel, selectedPath));
        ImGui.PopID();
        ImGui.Spacing();
    }

    private void AssignSurfaceTexture(int channel, string path)
    {
        try
        {
            var source = _currentObject.GetEffectiveSurfaceTextureSource();
            string existing = ProjectManager.Instance.ResolveAssetPath(source?.SurfaceTexturePath ?? "");
            string packed = PbrMaterialImporter.SetSurfaceMap(existing, channel, path);
            string surface = string.IsNullOrEmpty(packed) ? "" : ResolveAlbedoTexturePathForProject(packed);
            if (!string.IsNullOrEmpty(surface) && (Gl == null || _currentObject.LoadTexture(surface, reload: true) == 0))
                throw new InvalidDataException("Could not load the updated surface texture.");
            string? assigned = RegisterSurfaceSource(path);
            // A child gets a local copy of the packed channels and their source labels.
            string? occlusion = source == null ? "" : source.OcclusionTexturePath;
            string? roughness = source == null ? "" : source.RoughnessTexturePath;
            string? metallic = source == null ? "" : source.MetallicTexturePath;
            string? height = source == null ? "" : source.HeightTexturePath;
            EnsureMaterialSettings();
            _currentObject.SetExplicitMaterialSettings();
            _currentObject.SurfaceTexturePath = ProjectManager.Instance.ToProjectRelativePath(surface);
            _currentObject.OcclusionTexturePath = channel == 0 ? assigned : occlusion;
            _currentObject.RoughnessTexturePath = channel == 1 ? assigned : roughness;
            _currentObject.MetallicTexturePath = channel == 2 ? assigned : metallic;
            _currentObject.HeightTexturePath = channel == 3 ? assigned : height;
            var material = _currentObject.MaterialSettings;
            if (!string.IsNullOrEmpty(path))
            {
                material.PbrEnabled = true;
                if (channel == 1) material.Roughness = 1f;
                if (channel == 2) material.Metallic = 1f;
                if (channel == 3 && material.HeightScale <= 0f) material.HeightScale = 0.02f;
            }
            else if (channel == 3) material.HeightScale = 0f;
            _currentObject.PropagateMaterialSettingsToChildren();
            ProjectManager.Instance.SetDirty(true);
            _pbrImportError = "";
        }
        catch (Exception ex)
        {
            _pbrImportError = ex.Message;
            Console.Error.WriteLine($"PBR map assignment failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads a texture from file and applies it as the albedo texture to all meshes in the current object.
    /// Supports PNG, JPG, BMP, TGA, GIF, WebP, and TIFF formats with RGBA color components.
    /// </summary>
    private void OnLoadAlbedoTextureForObject(SceneObject obj, string filePath)
    {
        if (obj == null || Gl == null || !File.Exists(filePath))
            return;

        try
        {
            if (Path.GetExtension(filePath).ToLowerInvariant() is ".hdr" or ".exr")
                filePath = ResolveAlbedoTexturePathForProject(PbrMaterialImporter.ImportTexture(filePath, color: true));
            uint tex = obj.LoadTexture(filePath, reload: true);
            if (tex == 0) return;

            // Apply to all meshes
            foreach (var mesh in obj.Visuals)
            {
                mesh.TextureId = tex;
            }

            // Store the relative path for persistence
            obj.AlbedoTexturePath = ProjectManager.Instance.ToProjectRelativePath(filePath);
            obj.CameraTextureObjectId = "";
            obj.RefreshInheritedMaterials();
            _pbrImportError = "";
        }
        catch (Exception ex)
        {
            _pbrImportError = ex.Message;
            Console.Error.WriteLine($"Failed to load albedo texture '{filePath}': {ex.Message}");
        }
    }

    // ── Shape keys (morph targets) ────────────────────────────────────────────

    /// <summary>
    /// Returns true when <paramref name="obj"/> or any of its descendants owns
    /// a <see cref="Mesh"/> with at least one shape key defined.  Used to
    /// decide whether to render the Shape Keys section.
    /// </summary>
    private static bool HasAnyShapeKeys(SceneObject obj)
    {
        foreach (var mesh in obj.Visuals)
            if (mesh.HasShapeKeys) return true;
        var children = obj.Children;
        for (int i = 0; i < children.Count; i++)
            if (HasAnyShapeKeys(children[i])) return true;
        return false;
    }

    /// <summary>
    /// Draws a scrollable list of every shape key on every mesh that belongs
    /// to <paramref name="obj"/> or its descendants.  Each key gets a slider
    /// in the range [-1, 1] (default 0).
    /// </summary>
    private void RenderShapeKeysSection(SceneObject obj)
    {
        var meshes = obj.GetMeshInstancesRecursively();
        int keyCount = 0;
        foreach (var m in meshes) if (m.HasShapeKeys) keyCount += m.ShapeKeys.Count;

        UiText.Wrapped(Localization.T("text.panel.properties.drag_any_slider_to_blend_in_a_shape_key_negative_values_invert_the_morph_right"));
        ImGui.Spacing();

        // Search box — filters the list below by shape key name (case-insensitive).
        ImGui.SetNextItemWidth(-1f);
        ImGui.InputTextWithHint("##shapekeySearch", Localization.T("text.panel.properties.search_shape_keys"), ref _shapeKeySearch, 128);
        ImGui.Spacing();

        // Scrollable child region keeps the section from blowing up the
        // properties panel when a model exposes dozens of morph targets
        // (a common case for facial-rig GLBs).
        float scrollHeight = MathF.Min(320f, MathF.Max(60f, 24f * keyCount + 40f));
        if (ImGui.BeginChild("##shapekeyScroll", new Vector2(0, scrollHeight), ImGuiChildFlags.Borders))
        {
            bool anyVisible = false;
            int meshIndex = 0;
            foreach (var mesh in meshes)
            {
                if (!mesh.HasShapeKeys) { meshIndex++; continue; }

                bool meshHeaderDrawn = false;

                for (int i = 0; i < mesh.ShapeKeys.Count; i++)
                {
                    var sk = mesh.ShapeKeys[i];
                    if (!string.IsNullOrEmpty(_shapeKeySearch) &&
                        sk.Name.IndexOf(_shapeKeySearch, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    if (meshes.Count > 1 && !meshHeaderDrawn)
                    {
                        UiText.Disabled(Localization.Format("text.panel.properties.mesh", meshIndex));
                        ImGui.Separator();
                        meshHeaderDrawn = true;
                    }

                    anyVisible = true;
                    float weight = sk.Weight;
                    string path  = $"shapekey.{meshIndex}.{i}";
                    string label = $"{sk.Name}##mesh{meshIndex}_key{i}";

                    ImGui.SetNextItemWidth(-1f);
                    if (ImGui.SliderFloat(label, ref weight, -1f, 1f, "%.2f"))
                    {
                        mesh.SetShapeKeyWeight(i, weight);
                        ProjectManager.Instance.SetDirty(true);
                        Timeline?.RecordAutoKeyframe(obj, path);
                    }
                    if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        _ctxPropertyPath = path;
                        _ctxMenuPos = ImGui.GetMousePos();
                        _openPropContextMenu = true;
                    }
                }
                meshIndex++;
            }

            if (!anyVisible && !string.IsNullOrEmpty(_shapeKeySearch))
                UiText.Disabled(Localization.T("text.panel.properties.no_shape_keys_match_your_search"));
        }
        ImGui.EndChild();
    }

    // ── Property context menu ─────────────────────────────────────────────────

    private sealed record PropertyContextBinding(string Path, Func<object> Get, Action<object> Set, object Default);
    private PropertyContextBinding? _propertyContextBinding;
    private string[]? _propertyContextPaths;
    private SceneObject? _propertyContextObject;

    private void RegisterObjectPropertyContext<T>(string property, Func<SceneObject, T> getValue,
        Action<SceneObject, T> setValue, bool includeDescendants = false)
    {
        if (!ImGui.IsItemClicked(ImGuiMouseButton.Right) || _currentObject == null) return;
        var owner = _currentObject;
        RegisterPropertyContext("object:" + property, () => getValue(owner)!, value =>
        {
            if (includeDescendants)
                ApplyToSelectedSubtrees(obj => setValue(obj, (T)value));
            else
                ApplyToSelectedObjects(obj => setValue(obj, (T)value));
        }, getValue(new SceneObject())!);
    }

    private void ProcessPropertyContextRequest()
    {
        if (!_openPropContextMenu) return;
        _openPropContextMenu = false;
        _propertyContextObject = _currentObject;
        if (_propertyContextPaths?.FirstOrDefault() != _ctxPropertyPath)
            _propertyContextPaths = null;
        if (_propertyContextBinding?.Path != _ctxPropertyPath)
            _propertyContextBinding = null;
        if (_ctxPropertyPath == null) return;

        if (ImGui.GetIO().KeyShift)
        {
            if (_propertyContextBinding != null || _ctxPropertyPath.StartsWith("background:", StringComparison.Ordinal) ||
                (_currentObject != null && Timeline != null))
                ResetContextPropertyValues(_propertyContextPaths ?? [_ctxPropertyPath], _propertyContextBinding);
        }
        else
            ImGui.OpenPopup("##prop_keyframe_ctx");
    }

    private void RegisterProjectPropertyContext(string fieldName, double minimum = double.MinValue, double maximum = double.MaxValue)
    {
        if (!ImGui.IsItemClicked(ImGuiMouseButton.Right)) return;
        // Like background bindings, project bindings use panel field defaults, not the selected object.
        var field = typeof(PropertiesPanel).GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        object defaultValue = field.GetValue(new PropertiesPanel())!;
        RegisterPropertyContext("project:" + fieldName, () => field.GetValue(this)!, value =>
        {
            if (value is float[] values && field.GetValue(this) is float[] target)
                for (int i = 0; i < target.Length; i++)
                    target[i] = SanitizeFloatValue(values[i], (float)minimum, (float)maximum);
            else
            {
                if (value is float number)
                    value = SanitizeFloatValue(number, (float)minimum, (float)maximum);
                else if (value is int integer)
                    value = fieldName is nameof(SunShadowBufferSize) or nameof(SpotShadowBufferSize) or nameof(PointShadowBufferSize)
                        ? NormalizeShadowBufferSize(integer, (int)defaultValue)
                        : (int)Math.Clamp((double)integer, minimum, maximum);
                else if (fieldName == nameof(GlobalIlluminationMode))
                    value = NormalizeGlobalIlluminationMode((string)value);
                field.SetValue(this, value);
            }
            if (fieldName == nameof(_framerate)) Timeline?.SetFrameRate(_framerate);
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            ProjectManager.Instance.SetDirty(true);
        }, defaultValue);
    }

    private void RegisterPropertyContext(params string[] paths)
    {
        if (!ImGui.IsItemClicked(ImGuiMouseButton.Right) || paths.Length == 0) return;
        _ctxPropertyPath = paths[0];
        _propertyContextPaths = paths;
        _propertyContextBinding = null;
        _ctxMenuPos = ImGui.GetMousePos();
        _openPropContextMenu = true;
    }

    private void RegisterPropertyContext(string path, Func<object> getValue, Action<object> setValue, object defaultValue)
    {
        if (!ImGui.IsItemClicked(ImGuiMouseButton.Right)) return;
        RegisterPropertyContext(path);
        _propertyContextBinding = new(path, getValue, setValue, defaultValue);
    }

    private string[] GetContextPropertyGroup(string path)
    {
        if (_propertyContextPaths is { Length: > 1 } && _propertyContextPaths[0] == path)
            return _propertyContextPaths;
        int dot = path.LastIndexOf('.');
        if (dot < 0) return [path];
        string prefix = path[..dot];
        string component = path[(dot + 1)..];
        if (path.StartsWith("background:", StringComparison.Ordinal))
        {
            if (int.TryParse(component, out _) && GetBackgroundPropertyValue(prefix[11..]) is float[] array)
                return Enumerable.Range(0, array.Length).Select(i => $"{prefix}.{i}").ToArray();
        }
        else if (component is "x" or "y" or "z")
            return [$"{prefix}.x", $"{prefix}.y", $"{prefix}.z"];
        else if (component is "r" or "g" or "b" or "a")
            return component == "a" || prefix == "text.outline"
                ? [$"{prefix}.r", $"{prefix}.g", $"{prefix}.b", $"{prefix}.a"]
                : [$"{prefix}.r", $"{prefix}.g", $"{prefix}.b"];
        return [path];
    }

    private object GetContextPropertyValue(string path, bool defaultValue = false)
    {
        if (path.StartsWith("background:", StringComparison.Ordinal))
            return (defaultValue ? new PropertiesPanel() : this).GetBackgroundPropertyValue(path[11..])!;
        var obj = _currentObject!;
        if (TimelinePanel.TryGetModifier(obj, path, out var modifier, out string modifierChannel))
        {
            object current = TimelinePanel.GetModifierValue(defaultValue ? new SceneModifier { Type = modifier.Type } : modifier, modifierChannel);
            if (modifierChannel is "shake.intensity" or "shake.speed" or "shake.influence")
                return Convert.ToSingle(current, CultureInfo.InvariantCulture) * 100f;
            return modifierChannel is "distance" or "radial.radius" ? Convert.ToSingle(current, CultureInfo.InvariantCulture) * 16f : current;
        }
        int axis = path.EndsWith(".y", StringComparison.Ordinal) ? 1 : path.EndsWith(".z", StringComparison.Ordinal) ? 2 : 0;
        if (path.StartsWith("pivot.", StringComparison.Ordinal))
            return defaultValue ? (obj.SpawnCategory == "Blocks" && axis != 1 ? 8f : 0f) : GetEditablePivotOffset(obj)[axis] * 16f;
        if (path.StartsWith("tile.", StringComparison.Ordinal))
            return defaultValue ? 1f : (float)(axis == 0 ? obj.GetEffectiveTileX() : axis == 1 ? obj.GetEffectiveTileY() : obj.GetEffectiveTileZ());
        if (defaultValue && (path.StartsWith("bend.", StringComparison.Ordinal) || path.StartsWith("shapekey.", StringComparison.Ordinal)))
            return 0f;
        if (TimelinePanel.TryGetCopyConstraint(obj, path, out var copy, out string copyChannel))
        {
            float factor = copy.Type == CopyConstraintType.Position ? 16f
                : copy.Type is CopyConstraintType.Rotation or CopyConstraintType.LookAt ? 180f / MathF.PI : 1f;
            if (defaultValue)
            {
                int defaultBendAxis = obj is MiBoneSceneObject { BendParameters: { } bp }
                    ? bp.AxisX ? 0 : bp.AxisY ? 1 : 2 : 0;
                return copyChannel switch
                {
                    "target" => "",
                    "blend" when copy.Type is CopyConstraintType.LookAt or CopyConstraintType.BendIk => 100f,
                    _ when copy.Type == CopyConstraintType.BendIk && copyChannel.StartsWith("axis.", StringComparison.Ordinal) =>
                        obj is MiBoneSceneObject { BendParameters: { } bendIk } &&
                        (axis == 0 ? bendIk.AxisX : axis == 1 ? bendIk.AxisY : bendIk.AxisZ) ? 1f : 0f,
                    _ when copy.Type == CopyConstraintType.RotationToBend && copyChannel.StartsWith("axis.", StringComparison.Ordinal)
                        => axis == defaultBendAxis ? 1f : 0f,
                    "source_rotation_axis.y" or "source_axis.y" => 1f,
                    "source_rotation_axis.z" or "source_axis.z" => 2f,
                    "enabled" or "axis.x" or "axis.y" or "axis.z" or "blend" or "rotation_multiplier" => 1f,
                    _ when copyChannel.StartsWith("offset.", StringComparison.Ordinal) && copy.Type == CopyConstraintType.Scale => 1f,
                    _ => 0f
                };
            }
            object current = Timeline!.GetPropertyValue(obj, path);
            if ((copy.Type is CopyConstraintType.LookAt or CopyConstraintType.BendIk) && copyChannel == "blend")
                return Convert.ToSingle(current, CultureInfo.InvariantCulture) * 100f;
            return copyChannel.StartsWith("offset.", StringComparison.Ordinal)
                ? Convert.ToSingle(current, CultureInfo.InvariantCulture) * factor : current;
        }
        if (defaultValue && path.StartsWith("constraint.", StringComparison.Ordinal))
            return path.Split('.').Last() switch
            {
                "target" or "pole" => "",
                "enabled" or "influence" or "rotate" or "bend" => 1f,
                "chain_length" => 2f,
                "iterations" => 32f,
                _ => 0f
            };
        if (defaultValue && path.StartsWith("bone.end", StringComparison.Ordinal))
            return path == "bone.end.y" ? 16f : 0f;
        if (defaultValue)
        {
            // Detached defaults preserve the model's base pose and never touch scene resources.
            SceneObject defaults = obj is CameraSceneObject ? new CameraSceneObject()
                : obj is LightSceneObject ? new LightSceneObject()
                : obj is ParticleSpawnerSceneObject ? new ParticleSpawnerSceneObject()
                : obj is PathSceneObject ? new PathSceneObject()
                : obj is PathPointSceneObject ? new PathPointSceneObject()
                : obj is FluidSceneObject ? new FluidSceneObject()
                : obj is ProceduralEffectSceneObject ? new ProceduralEffectSceneObject() : new SceneObject();
            defaults.MaterialSettings = new MaterialSettings();
            if (defaults is CameraSceneObject defaultCamera && obj is CameraSceneObject sourceCamera)
                foreach (var effect in sourceCamera.Effects)
                    defaultCamera.Effects.Add(new CameraEffect { Type = effect.Type });
            return Timeline!.GetPropertyValue(defaults, path);
        }
        object value = Timeline!.GetPropertyValue(obj, path);
        return path == "path_follow.offset" || path.StartsWith("position.", StringComparison.Ordinal) || path.StartsWith("bone.end.", StringComparison.Ordinal)
            ? Convert.ToSingle(value, CultureInfo.InvariantCulture) * 16f : value;
    }

    private void SetContextPropertyValue(string path, object value, bool recordKeyframe = true, bool resetValue = false)
    {
        if (path.StartsWith("background:", StringComparison.Ordinal))
        {
            string backgroundPath = path[11..];
            if (value is float[] array)
                for (int i = 0; i < array.Length; i++)
                    SetContextPropertyValue($"{path}.{i}", array[i]);
            else
            {
                if (value is float number)
                    value = backgroundPath switch
                    {
                        nameof(BackgroundScale) => Math.Clamp(number, 0.01f, 20f),
                        nameof(BackgroundRotationDegrees) => Math.Clamp(number, -360f, 360f),
                        "BackgroundOffset.0" or "BackgroundOffset.1" => Math.Clamp(number, -3f, 3f),
                        _ => number
                    };
                SetBackgroundPropertyValue(backgroundPath, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "", value is not float);
            }
            ApplyFloorSettingsToViewport();
            ApplyBackgroundSettingsToViewport();
            ApplyAmbientSettingsToRenderer();
            if (backgroundPath is nameof(SkyTexture) or nameof(SunTexture) or nameof(MoonTexture) or nameof(CloudTexture))
                Viewport?.ReloadSkyTextures();
            WriteProjectSettingsToManifest(ProjectManager.Instance.Manifest);
            return;
        }
        if (_currentObject == null || Timeline == null) return;
        int axis = path.EndsWith(".y", StringComparison.Ordinal) ? 1 : path.EndsWith(".z", StringComparison.Ordinal) ? 2 : 0;
        foreach (var obj in GetSelectedObjectsForEdit())
        {
            // Indexed effect/mesh paths are local to the object that opened the menu.
            if (obj != _currentObject && (path.StartsWith("modifier.", StringComparison.Ordinal) || path.StartsWith("camera.effect.", StringComparison.Ordinal) || path.StartsWith("constraint.", StringComparison.Ordinal) || path.StartsWith("copy_constraint.", StringComparison.Ordinal) || path.StartsWith("shapekey.", StringComparison.Ordinal)))
                continue;
            if ((path.StartsWith("material.", StringComparison.Ordinal) && !SupportsMaterialEdit(obj)) ||
                (path == "material.alpha" && obj is BoneSceneObject) ||
                (path.StartsWith("light.", StringComparison.Ordinal) && obj is not LightSceneObject) ||
                (path.StartsWith("light.spot_", StringComparison.Ordinal) && obj is LightSceneObject { Type: not LightType.Spot }) ||
                (path.StartsWith("scale.", StringComparison.Ordinal) && obj is CameraSceneObject or LightSceneObject) ||
                (path.StartsWith("rotation.", StringComparison.Ordinal) && obj is LightSceneObject { Type: LightType.Point }))
                continue;
            if (path.StartsWith("pivot.", StringComparison.Ordinal))
            {
                var pivot = GetEditablePivotOffset(obj);
                pivot[axis] = resetValue ? (obj.SpawnCategory == "Blocks" && axis != 1 ? 0.5f : 0f)
                    : Convert.ToSingle(value, CultureInfo.InvariantCulture) / 16f;
                obj.PivotOffset = obj.SpawnCategory == "Blocks" ? -pivot : pivot;
            }
            else if (path.StartsWith("tile.", StringComparison.Ordinal))
            {
                if (obj.SpawnCategory != "Blocks") continue;
                int count = (int)Math.Clamp(MathF.Round(Convert.ToSingle(value, CultureInfo.InvariantCulture)), 1f, SceneObject.MaxTilesPerAxis);
                if (axis == 0) obj.TileX = count; else if (axis == 1) obj.TileY = count; else obj.TileZ = count;
                SpawnMenu?.RebuildBlockMeshes(obj);
            }
            else
            {
                object stored = value;
                bool isCopyConstraint = TimelinePanel.TryGetCopyConstraint(obj, path, out var copy, out string copyChannel);
                if (isCopyConstraint && (copy.Type is CopyConstraintType.LookAt or CopyConstraintType.BendIk) && copyChannel == "blend")
                    stored = Convert.ToSingle(value, CultureInfo.InvariantCulture) / 100f;
                else if (isCopyConstraint && copyChannel.StartsWith("offset.", StringComparison.Ordinal))
                {
                    float factor = copy.Type == CopyConstraintType.Position ? 16f
                        : copy.Type is CopyConstraintType.Rotation or CopyConstraintType.LookAt ? 180f / MathF.PI : 1f;
                    stored = Convert.ToSingle(value, CultureInfo.InvariantCulture) / factor;
                }
                else if (TimelinePanel.TryGetModifier(obj, path, out _, out string shakeChannel) &&
                    shakeChannel is "shake.intensity" or "shake.speed" or "shake.influence")
                    stored = Convert.ToSingle(value, CultureInfo.InvariantCulture) / 100f;
                else if (path == "path_follow.offset" || path.StartsWith("modifier.", StringComparison.Ordinal) && (path.EndsWith(".distance", StringComparison.Ordinal) || path.EndsWith(".radial.radius", StringComparison.Ordinal)) || path.StartsWith("position.", StringComparison.Ordinal) || path.StartsWith("bone.end.", StringComparison.Ordinal))
                    stored = Convert.ToSingle(value, CultureInfo.InvariantCulture) / 16f;
                else if (path.StartsWith("scale.", StringComparison.Ordinal))
                {
                    float scale = Convert.ToSingle(value, CultureInfo.InvariantCulture);
                    if (!float.IsFinite(scale)) return;
                    stored = scale;
                }
                else if (value is not string)
                {
                    float number = Convert.ToSingle(value, CultureInfo.InvariantCulture);
                    if (!float.IsFinite(number)) return;
                    stored = path switch
                    {
                        "light.energy" => Math.Clamp(number, 0f, 100f),
                        "light.range" => Math.Clamp(number, 0.01f, 500f),
                        "light.indirect_energy" => Math.Clamp(number, 0f, 16f),
                        "light.specular" => Math.Clamp(number, 0f, 1f),
                        "light.size" => Math.Clamp(number, 0f, 1000f),
                        "light.fade_size" => Math.Clamp(number, 0f, 1f),
                        "light.spot_angle" => Math.Clamp(number, 1f, 170f),
                        "light.spot_blend" when obj is LightSceneObject light => Math.Clamp(number, 0f, MathF.Max(0f, light.LightSpotAngle * 0.5f)),
                        _ when path.StartsWith("light.color.", StringComparison.Ordinal) => Math.Clamp(number, 0f, 1f),
                        _ when path.StartsWith("shapekey.", StringComparison.Ordinal) => Math.Clamp(number, -1f, 1f),
                        _ => number
                    };
                    if (path.StartsWith("camera.effect.", StringComparison.Ordinal))
                    {
                        string[] parts = path.Split('.');
                        if (parts[3] == "depth_of_field")
                        {
                            var control = DepthOfFieldSettings.Controls.First(c => c.Key == parts[4]);
                            stored = Math.Clamp(number, control.Min, control.Max);
                        }
                        else if (parts[3] == "bloom")
                        {
                            var control = BloomSettings.Controls.First(c => c.Key == string.Join('.', parts.Skip(4)));
                            stored = control.Key switch
                            {
                                "radius" or "intensity" or "threshold" => number,
                                "anamorphic_ratio" => MathF.Max(MathF.Abs(number), 0.001f),
                                _ => Math.Clamp(number, control.Min, control.Max)
                            };
                        }
                        else if (parts[3] == "lens_dirt")
                        {
                            var control = LensDirtSettings.Controls.First(c => c.Key == parts[4]);
                            stored = Math.Clamp(number, control.Min, control.Max);
                        }
                        else if (parts[3] == "vignette")
                        {
                            var control = VignetteSettings.Controls.First(c => c.Key == string.Join('.', parts.Skip(4)));
                            stored = Math.Clamp(number, control.Min, control.Max);
                        }
                        else if (parts[3] == "chromatic_aberration")
                        {
                            var control = ChromaticAberrationSettings.Controls.First(c => c.Key == parts[4]);
                            stored = control.Key == "distort_rgb" ? Math.Clamp(number, control.Min, control.Max) : number;
                        }
                        else if (parts[3] == "distort")
                        {
                            var control = DistortSettings.Controls.First(c => c.Key == parts[4]);
                            stored = control.Key == "repeat_image" ? Math.Clamp(number, control.Min, control.Max) : number;
                        }
                        else if (parts[3] == "pixelate")
                        {
                            var control = PixelateSettings.Controls.First(c => c.Key == parts[4]);
                            stored = Math.Clamp(number, control.Min, control.Max);
                        }
                        else if (parts[3] == "heat_distort")
                        {
                            _ = HeatDistortSettings.Controls.First(c => c.Key == parts[4]);
                            stored = number;
                        }
                        else if (parts[3] == "vhs")
                        {
                            _ = VhsSettings.Controls.First(c => c.Key == parts[4]);
                            stored = number;
                        }
                        else if (parts[3] == "cinematic_bars")
                        {
                            var control = CinematicBarsSettings.Controls.First(c => c.Key == string.Join('.', parts.Skip(4)));
                            stored = Math.Clamp(number, control.Min, control.Max);
                        }
                        else if (parts[3] == "outline")
                        {
                            var control = OutlineSettings.Controls.First(c => c.Key == string.Join('.', parts.Skip(4)));
                            stored = Math.Clamp(number, control.Min, control.Max);
                        }
                        else if (parts[3] == "film_grain")
                            stored = number;
                        else if (parts[3] == "shake")
                            stored = parts[4] switch
                            {
                                "trauma" => Math.Clamp(number, 0f, 5f),
                                "strength" => Math.Clamp(number, -100f, 100f),
                                "speed" => Math.Clamp(number, -200f, 200f),
                                "offset" => Math.Clamp(number, -1000f, 1000f),
                                _ => number
                            };
                    }
                }
                try
                {
                    Timeline.SetPropertyValue(obj, path, stored);
                    if (path.StartsWith("modifier.", StringComparison.Ordinal) || path.StartsWith("path_follow.", StringComparison.Ordinal))
                        _modifierError = null;
                }
                catch (InvalidDataException ex) when (path.StartsWith("modifier.", StringComparison.Ordinal) || path.StartsWith("path_follow.", StringComparison.Ordinal))
                {
                    _modifierErrorOwner = obj;
                    _modifierError = ex.Message;
                    Console.Error.WriteLine($"Modifier edit rejected: {ex.Message}");
                    return;
                }
                if (isCopyConstraint && (copyChannel is "target" or "bent_half" or "rotate" || copyChannel == "enabled" && copy.Enabled))
                    CaptureCopyConstraintOffset(obj, copy, path[..path.LastIndexOf('.')]);
                if (path == "light.spot_angle" && obj is LightSceneObject spot)
                    spot.LightSpotBlend = MathF.Min(spot.LightSpotBlend, spot.LightSpotAngle * 0.5f);
                if (obj is ParticleSpawnerSceneObject particle && path.StartsWith("particle.", StringComparison.Ordinal))
                    particle.ResetRuntime();
            }
            if (recordKeyframe) RecordContextPropertyKeyframes(obj, [path]);
        }
    }

    private void RecordContextPropertyKeyframes(SceneObject obj, string[] paths)
    {
        // Imported rotation channels are coupled, so capture them only after the entire edit.
        if (paths.Any(path => path.StartsWith("rotation.", StringComparison.Ordinal)))
            foreach (string axis in new[] { "x", "y", "z" })
                Timeline?.RecordAutoKeyframe(obj, $"rotation.{axis}");
        foreach (string path in paths)
        {
            if (path.StartsWith("background:", StringComparison.Ordinal) || path.StartsWith("rotation.", StringComparison.Ordinal) ||
                path.StartsWith("pivot.", StringComparison.Ordinal) || path.StartsWith("tile.", StringComparison.Ordinal)) continue;
            if (obj != _currentObject && (path.StartsWith("modifier.", StringComparison.Ordinal) || path.StartsWith("camera.effect.", StringComparison.Ordinal) || path.StartsWith("constraint.", StringComparison.Ordinal) || path.StartsWith("copy_constraint.", StringComparison.Ordinal) || path.StartsWith("shapekey.", StringComparison.Ordinal))) continue;
            Timeline?.RecordAutoKeyframe(obj, path);
            if (path == "light.spot_angle") Timeline?.RecordAutoKeyframe(obj, "light.spot_blend");
        }
    }

    private void ApplyContextPropertyValues(string[] paths, object[] values, bool resetValue = false)
    {
        if (_currentObject != null && Timeline != null && paths.Length > 0 &&
            TimelinePanel.TryGetModifier(_currentObject, paths[0], out var modifier, out _))
        {
            try
            {
                var updated = modifier;
                for (int i = 0; i < paths.Length; i++)
                {
                    if (!TimelinePanel.TryGetModifier(_currentObject, paths[i], out var entry, out string channel) || entry.Id != modifier.Id)
                        throw new InvalidDataException("Modifier value groups must belong to one modifier.");
                    object stored = channel is "distance" or "radial.radius" ? Convert.ToSingle(values[i], CultureInfo.InvariantCulture) / 16f : values[i];
                    if (channel is "shake.intensity" or "shake.speed" or "shake.influence")
                        stored = Convert.ToSingle(values[i], CultureInfo.InvariantCulture) / 100f;
                    updated = TimelinePanel.WithModifierValue(updated, channel, stored);
                }
                _currentObject.Modifiers[_currentObject.Modifiers.FindIndex(entry => entry.Id == modifier.Id)] = updated.Validated();
                if (modifier.Type == SceneModifierType.FollowPath) _currentObject.SetEvaluatedPathFrame(null);
                _modifierError = null;
                RecordContextPropertyKeyframes(_currentObject, paths);
                if (modifier.Type == SceneModifierType.FrameSkip) Timeline.ApplyKeyframesAtCurrentFrame();
            }
            catch (InvalidDataException ex)
            {
                _modifierErrorOwner = _currentObject;
                _modifierError = ex.Message;
                Console.Error.WriteLine($"Modifier edit rejected: {ex.Message}");
            }
            return;
        }
        for (int i = 0; i < paths.Length; i++)
            SetContextPropertyValue(paths[i], values[i], false, resetValue);
        foreach (var obj in GetSelectedObjectsForEdit())
            RecordContextPropertyKeyframes(obj, paths);
    }

    private static object[] GetPropertyComponents(object value) => value switch
    {
        vec2 v => [v.x, v.y],
        vec3 v => [v.x, v.y, v.z],
        vec4 v => [v.x, v.y, v.z, v.w],
        bvec2 v => [v.x, v.y],
        float[] v => v.Cast<object>().ToArray(),
        _ => [value]
    };

    private static object JoinPropertyComponents(object original, object[] values) => original switch
    {
        vec2 => new vec2((float)values[0], (float)values[1]),
        vec3 => new vec3((float)values[0], (float)values[1], (float)values[2]),
        vec4 => new vec4((float)values[0], (float)values[1], (float)values[2], (float)values[3]),
        bvec2 => new bvec2((bool)values[0], (bool)values[1]),
        float[] => values.Cast<float>().ToArray(),
        _ => values[0]
    };

    private void ApplyPropertyValueAction(string[] paths, object[] values, object? aggregate,
        PropertyContextBinding? binding, bool resetValue = false)
    {
        if (binding != null) binding.Set(JoinPropertyComponents(aggregate!, values));
        else if (aggregate != null) SetContextPropertyValue(paths[0], JoinPropertyComponents(aggregate, values));
        else ApplyContextPropertyValues(paths, values, resetValue);
        ProjectManager.Instance.SetDirty(true);
    }

    private void ResetContextPropertyValues(string[] paths, PropertyContextBinding? binding = null)
    {
        object? aggregate = binding?.Get();
        object[] defaults = binding != null ? GetPropertyComponents(binding.Default)
            : paths.Select(path => GetContextPropertyValue(path, true)).ToArray();
        if (binding == null && defaults.Length == 1 && defaults[0] is float[])
        {
            aggregate = defaults[0];
            defaults = GetPropertyComponents(aggregate);
        }
        ApplyPropertyValueAction(paths, defaults, aggregate, binding, true);
    }

    private static bool TryParsePropertyClipboard(string? text, object[] current, out object[] values)
    {
        values = new object[current.Length];
        if (text == null) return false;
        string[] tokens = current.Length == 1 && current[0] is string ? [text]
            : text.Split([',', ';', '\t', '\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length != current.Length && tokens.Length != 1) return false;
        for (int i = 0; i < current.Length; i++)
        {
            string token = tokens[tokens.Length == 1 ? 0 : i];
            if (current[i] is string) values[i] = token;
            else if (current[i] is bool)
            {
                if (!bool.TryParse(token, out bool boolean)) return false;
                values[i] = boolean;
            }
            else if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number))
            {
                Type type = current[i].GetType();
                if (type.IsEnum)
                {
                    if (!Enum.IsDefined(type, (int)number) || number != MathF.Truncate(number)) return false;
                    values[i] = Enum.ToObject(type, (int)number);
                }
                else if (current[i] is int)
                {
                    if (number < int.MinValue || number >= 2147483648f) return false;
                    values[i] = (int)MathF.Round(number);
                }
                else values[i] = number;
            }
            else return false;
        }
        return true;
    }

    private unsafe void RenderPropertyValueActions(string[] paths, PropertyContextBinding? binding = null)
    {
        object? aggregate = binding?.Get();
        object[] current = binding != null ? GetPropertyComponents(aggregate!)
            : paths.Select(path => GetContextPropertyValue(path)).ToArray();
        // Array/color widgets use a single path but still edit all their components together.
        if (binding == null && current.Length == 1 && current[0] is float[])
        {
            aggregate = current[0];
            current = GetPropertyComponents(current[0]);
        }
        void Copy()
        {
            ImGui.SetClipboardText(string.Join(", ", current.Select(value => value is Enum
                ? Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
                : Convert.ToString(value, CultureInfo.InvariantCulture))));
        }
        // The native clipboard can return null when no text is available.
        byte* clipboardPointer = ImGui.GetClipboardText();
        string? clipboardText = clipboardPointer == null ? null
            : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)clipboardPointer);
        bool canPaste = TryParsePropertyClipboard(clipboardText, current, out var pasted);
        if (ImGui.MenuItem("Copy")) Copy();
        if (ImGui.MenuItem("Cut")) { Copy(); ResetContextPropertyValues(paths, binding); }
        if (ImGui.MenuItem("Paste", "", false, canPaste)) ApplyPropertyValueAction(paths, pasted, aggregate, binding);
        if (ImGui.MenuItem("Reset Value")) ResetContextPropertyValues(paths, binding);
    }

    private void RenderPropertyContextMenu()
    {
        if (!ImGui.BeginPopup("##prop_keyframe_ctx")) return;
        if (_ctxPropertyPath == null) { ImGui.EndPopup(); return; }
        bool projectProperty = _ctxPropertyPath.StartsWith("project:", StringComparison.Ordinal);
        bool backgroundProperty = _ctxPropertyPath.StartsWith("background:", StringComparison.Ordinal);
        if (!projectProperty && !backgroundProperty && _currentObject != _propertyContextObject)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var binding = _propertyContextBinding?.Path == _ctxPropertyPath ? _propertyContextBinding : null;
        string[] group = GetContextPropertyGroup(_ctxPropertyPath);
        bool canEdit = binding != null || _ctxPropertyPath.StartsWith("background:", StringComparison.Ordinal) || (_currentObject != null && Timeline != null);
        if (canEdit)
        {
            RenderPropertyValueActions(_propertyContextPaths?.FirstOrDefault() == _ctxPropertyPath ? _propertyContextPaths : [_ctxPropertyPath], binding);
            if (binding == null && group.Length > 1 && !(_propertyContextPaths?.Length > 1 && _propertyContextPaths[0] == _ctxPropertyPath) && ImGui.BeginMenu("All Values"))
            {
                RenderPropertyValueActions(group);
                ImGui.EndMenu();
            }
        }

        if (projectProperty)
        {
            ImGui.EndPopup();
            return;
        }
        ImGui.Separator();

        ImGui.BeginDisabled(binding != null || _ctxPropertyPath.StartsWith("pivot.", StringComparison.Ordinal) || _ctxPropertyPath.StartsWith("tile.", StringComparison.Ordinal));
        if (ImGui.MenuItem(Localization.Label("text.panel.properties.add_keyframe_at_current_frame", "Add Keyframe at Current Frame")))
        {
            if (_ctxPropertyPath.StartsWith("background:", StringComparison.Ordinal))
                AddBackgroundKeyframeGroup(_ctxPropertyPath[11..], Timeline?.CurrentFrame ?? 0);
            else if (_currentObject != null)
                foreach (string path in _propertyContextPaths?.FirstOrDefault() == _ctxPropertyPath ? _propertyContextPaths : [_ctxPropertyPath])
                    Timeline?.AddKeyframeForProperty(_currentObject, path, Timeline?.CurrentFrame ?? 0);
        }
        ImGui.EndDisabled();

        ImGui.EndPopup();
    }

    private void RegisterBackgroundKeyframeContext(string path)
    {
        if (!ImGui.IsItemClicked(ImGuiMouseButton.Right)) return;
        _ctxPropertyPath = "background:" + path;
        _ctxMenuPos = ImGui.GetMousePos();
        _openPropContextMenu = true;
    }

    private void AddBackgroundKeyframeGroup(string path, int frame)
    {
        if (GetBackgroundPropertyValue(path) is float[] values)
        {
            for (int i = 0; i < values.Length; i++) AddBackgroundKeyframe($"{path}.{i}", frame);
        }
        else AddBackgroundKeyframe(path, frame);
    }
}
