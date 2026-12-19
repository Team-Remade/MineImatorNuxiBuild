using System;
using System.Collections.Generic;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.project;

public enum ProjectAssetType
{
    Unknown,
    Model,
    Image,
    Sound,
    Other
}

public class ProjectAssetEntry
{
    public string DisplayName { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public ProjectAssetType AssetType { get; set; } = ProjectAssetType.Unknown;
    public string SourcePath { get; set; } = "";
    public bool StoredInProject { get; set; } = true;
    public int TextureTileWidth { get; set; }
    public int TextureTileHeight { get; set; }
    public int TextureSheetWidth { get; set; }
    public int TextureSheetHeight { get; set; }
    public Dictionary<string, string> TextureSheetTiles { get; set; } = new();
}

public class RecentProjectEntry
{
    public string ProjectName { get; set; } = "";
    public string ProjectFilePath { get; set; } = "";
    public string LastOpenedUtc { get; set; } = DateTime.UtcNow.ToString("o");
    public string ThumbnailPath { get; set; } = "";
}

public class RecentProjectsState
{
    public List<RecentProjectEntry> Projects { get; set; } = new();
}

public class ProjectManifest
{
    public string ProjectName { get; set; } = "Untitled Project";
    public string CreatedUtc { get; set; } = DateTime.UtcNow.ToString("o");
    public string LastSavedUtc { get; set; } = DateTime.UtcNow.ToString("o");
    public List<ProjectAssetEntry> Assets { get; set; } = new();
    public ProjectRenderSettings Settings { get; set; } = new();
    public ProjectWorkCameraState WorkCamera { get; set; } = new();
    // Index of the active camera used by the preview viewport: 0 = work camera, 1+ = spawned cameras
    public int ActivePreviewCameraIndex { get; set; } = 0;
    public List<ProjectSceneObjectEntry> SceneObjects { get; set; } = new();
    public List<ProjectSceneObjectEntry> ObjectLibrary { get; set; } = new();
    public List<string> SelectedObjectNames { get; set; } = new();
    public ProjectTimelineState Timeline { get; set; } = new();
    public List<ProjectAudioTrack> AudioTracks { get; set; } = new();
}

/// <summary>
/// One audio clip placed on the timeline. References an imported sound asset
/// by project path, with display-name matching for legacy tracks.
/// </summary>
public class ProjectAudioTrack
{
    public string AssetDisplayName { get; set; } = "";
    public string AssetPath { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>Frame on the timeline where playback should start.</summary>
    public int StartFrame { get; set; } = 0;
    /// <summary>Offset (in seconds) into the source clip where playback starts.</summary>
    public float SourceOffsetSeconds { get; set; } = 0f;
    /// <summary>Playback speed and pitch multiplier; 1 is unchanged.</summary>
    public float Pitch { get; set; } = 1f;
    /// <summary>Seconds added to the natural pitched/trimmed duration; negative values trim the end.</summary>
    public float EndOffsetSeconds { get; set; } = 0f;
    /// <summary>Linear gain (0 = silent, 1 = full).  Stored as 0..1.</summary>
    public float Volume { get; set; } = 1f;
    public bool Muted { get; set; } = false;
    public bool Loop { get; set; } = false;
    /// <summary>Optional cached unpitched source duration (seconds) so the timeline can render the
    /// clip even before the audio engine has decoded the underlying file.</summary>
    public float CachedDurationSeconds { get; set; } = 0f;
}

public class ProjectWorkCameraState
{
    public ProjectVec3 Target { get; set; } = new()
    {
        X = 0f,
        Y = 0f,
        Z = 0f
    };

    public float Yaw { get; set; } = 0.5f;
    public float Pitch { get; set; } = 0.4f;
    public float Distance { get; set; } = 5f;
}

public class ProjectRenderSettings
{
    private int _maxArrayInstances = SceneModifier.DefaultMaxInstances;
    private int _maxParticlesPerSpawner = ParticlePresetSimulation.SafetyLimit;
    public int NuxTSamples { get; set; } = 32;
    public int NuxTMaxBounces { get; set; } = 4;
    public float NuxTResolutionScale { get; set; } = 0.5f;
    public float NuxTExposure { get; set; } = 1f;
    public int NuxTSeed { get; set; } = 1;
    public bool NuxTDenoiserEnabled { get; set; }
    public float NuxTVolumeStepSize { get; set; } = 0.25f;
    public int NuxTVolumeMaxSteps { get; set; } = 96;
    public int NuxTVolumeLightSamples { get; set; } = 4;
    public bool NuxTVolumeShadows { get; set; } = true;
    public int MaxArrayInstances
    {
        get => _maxArrayInstances;
        set => _maxArrayInstances = value is >= 1 and <= SceneModifier.MaxInstances
            ? value : throw new InvalidDataException("Maximum array instances must be from 1 to 10000.");
    }
    public int MaxParticlesPerSpawner
    {
        get => _maxParticlesPerSpawner;
        set => _maxParticlesPerSpawner = value is >= 1 and <= ParticlePresetSimulation.SafetyLimit
            ? value : throw new InvalidDataException("Maximum particles per spawner must be from 1 to 10000.");
    }
    public WiggleSceneSettings Wiggle { get; set; } = new();
    public RigidBodyWorldSettings RigidBodyWorld { get; set; } = new();
    public SimulationBakeRange ClothBakeRange { get; set; }
    public SimulationBakeRange WiggleBakeRange { get; set; }
    public bool WatermarkEnabled { get; set; }
    public string WatermarkImagePath { get; set; } = "";
    public int WatermarkHorizontalAlignment { get; set; } = 2;
    public int WatermarkVerticalAlignment { get; set; } = 2;
    public float WatermarkPadding { get; set; } = 20f;
    public float WatermarkScale { get; set; } = 1f;
    public float WatermarkOpacity { get; set; } = 1f;
    public bool TransparentBackground { get; set; }
    public bool AntiAliasingEnabled { get; set; } = false;
    public float AntiAliasingSubpixel { get; set; } = 0.75f;
    public float AntiAliasingEdgeThreshold { get; set; } = 0.125f;
    public float AntiAliasingMinimumThreshold { get; set; } = 0.03125f;
    public bool AmbientOcclusionEnabled { get; set; } = true;
    public float AmbientOcclusionRadius { get; set; } = 12f;
    public float AmbientOcclusionStrength { get; set; } = 1f;
    public int AmbientOcclusionSampleCount { get; set; } = 24;
    public ProjectVec3 AmbientOcclusionColor { get; set; } = new() { X = 0f, Y = 0f, Z = 0f };
    public float AmbientOcclusionRatio { get; set; } = 0.222f;
    public float AmbientOcclusionRatioBalance { get; set; } = 0.35f;
    public bool IndirectLightingEnabled { get; set; } = true;
    public string GlobalIlluminationMode { get; set; } = "screenspace";
    public int IndirectLightingBounces { get; set; } = 1;
    public int IndirectLightingResolutionDivisor { get; set; } = 1;
    public float IndirectLightingPrecision { get; set; } = 0.3f;
    public float IndirectLightingStrength { get; set; } = 1f;
    public float IndirectLightingRayStep { get; set; } = 3f;
    public float IndirectLightingBlurRadius { get; set; } = 1f;
    public bool IndirectLightingDenoiser { get; set; } = true;
    public float IndirectLightingDenoiserStrength { get; set; } = 100f;
    public float ReflectionPrecision { get; set; } = 0.5f;
    public float ReflectionEdgeFade { get; set; }
    public float ReflectionThickness { get; set; } = 0.2f;
    public int ReflectionBounces { get; set; } = 1;
    public int ReflectionResolutionDivisor { get; set; } = 1;
    public bool WaterReflections { get; set; } = true;
    public float WaterRoughness { get; set; }
    public float WaterWaveStrength { get; set; } = 1f;
    public float WaterWaveSpeed { get; set; } = 1f;
    public float WaterWaveScale { get; set; } = 1f;
    public int WaterWaveDetail { get; set; } = 6;
    public bool WaterMimicRtx { get; set; }
    public int WaterRtxStyle { get; set; }
    public bool ShadowsEnabled { get; set; } = true;
    public bool TransparentShadows { get; set; }
    public int SunShadowBufferSize { get; set; } = 2048;
    public int SpotShadowBufferSize { get; set; } = 1024;
    public int PointShadowBufferSize { get; set; } = 1024;
    public float ShadowBlurStrength { get; set; } = 1f;
    public bool GlowEnabled { get; set; } = false;
    public float GlowStrength { get; set; } = 0.6f;
    public float GlowSize { get; set; } = 6f;
    public bool SubsurfaceEnabled { get; set; } = false;
    public int SubsurfaceBlurSamples { get; set; } = 8;
    public float SubsurfaceStrength { get; set; } = 1f;
    public float SubsurfaceDesaturation { get; set; } = 0f;
    public float SubsurfaceColorThreshold { get; set; } = 0f;
    public float SubsurfaceRadiusR { get; set; } = 1f;
    public float SubsurfaceRadiusG { get; set; } = 1f;
    public float SubsurfaceRadiusB { get; set; } = 1f;
    public float SubsurfaceHighlightSize { get; set; } = 1f;
    public float SubsurfaceHighlightStrength { get; set; } = 1f;
    public float SubsurfaceHighlightSharpness { get; set; } = 2f;
    public float SubsurfaceHighlightDesaturation { get; set; } = 0f;
    public float SubsurfaceHighlightColorThreshold { get; set; } = 0f;
    public float SubsurfaceAbsorption { get; set; } = 0.35f;
    public bool ColorManagementEnabled { get; set; } = false;
    public int ColorManagementToneMapper { get; set; } = 1;
    public float ColorManagementExposure { get; set; } = 0f;
    public float ColorManagementGamma { get; set; } = 2.2f;
    public int ColorManagementLook { get; set; } = 0;
    public Dictionary<string, List<ProjectBackgroundKeyframeEntry>> BackgroundKeyframes { get; set; } = new();
    public int ResolutionWidth { get; set; } = 1920;
    public int ResolutionHeight { get; set; } = 1080;
    public int Framerate { get; set; } = 30;
    public string RenderMode { get; set; } = "image";
    public string RenderImageFormat { get; set; } = "png";
    public string RenderVideoFormat { get; set; } = "mp4";
    public int RenderVideoBitrateKbps { get; set; } = 12000;
    public string RenderResolutionPreset { get; set; } = "1080P";
    public bool RenderShowHiddenObjects { get; set; } = false;
    public int TextureAnimationFps { get; set; } = 20;
    public bool UseSky { get; set; } = true;
    public string SkyMode { get; set; } = "minecraft";
    public string SkyTexture { get; set; } = "";
    public ProjectVec3 SkyRotation { get; set; } = new();
    public bool SkyboxMapped { get; set; } = false;
    public bool UseAdvancedSky { get; set; } = false;
    public bool FogEnabled { get; set; } = true;
    public bool WindEnabled { get; set; }
    public float WindSpeed { get; set; } = 0.1f;
    public float WindStrength { get; set; } = 0.5f;
    public float WindDirection { get; set; } = 45f;
    public float WindDirectionalSpeed { get; set; } = 0.2f;
    public float WindDirectionalStrength { get; set; } = 1.5f;
    public bool SkyFog { get; set; } = true;
    public bool CustomFogColor { get; set; } = false;
    public ProjectVec3 FogColor { get; set; } = new() { X = 0.5764706f, Y = 0.5764706f, Z = 1f };
    public bool CustomObjectFogColor { get; set; } = false;
    public ProjectVec3 ObjectFogColor { get; set; } = new() { X = 0.5764706f, Y = 0.5764706f, Z = 1f };
    public float FogDistance { get; set; } = 10000f;
    public float FogFadeSize { get; set; } = 2000f;
    public float FogHeight { get; set; } = 1250f;
    public bool HeightFog { get; set; } = false;
    public bool CustomHeightFogColor { get; set; } = false;
    public ProjectVec3 HeightFogColor { get; set; } = new() { X = 0.5764706f, Y = 0.5764706f, Z = 1f };
    public float HeightFogSize { get; set; } = 4000f;
    public float HeightFogOffset { get; set; } = -3850f;
    public ProjectVec3 SkyHorizonDay { get; set; } = new() { X = 0.72f, Y = 0.84f, Z = 1f };
    public ProjectVec3 SkyZenithDay { get; set; } = new() { X = 0.28f, Y = 0.55f, Z = 0.95f };
    public ProjectVec3 SkyHorizonSunset { get; set; } = new() { X = 1f, Y = 0.48f, Z = 0.2f };
    public ProjectVec3 SkyZenithSunset { get; set; } = new() { X = 0.22f, Y = 0.3f, Z = 0.62f };
    public ProjectVec3 SkyHorizonNight { get; set; } = new() { X = 0.055f, Y = 0.075f, Z = 0.16f };
    public ProjectVec3 SkyZenithNight { get; set; } = new() { X = 0.008f, Y = 0.012f, Z = 0.045f };
    public string SunTexture { get; set; } = "minecraft:environment/sun.png";
    public string MoonTexture { get; set; } = "minecraft:environment/moon_phases.png";
    public string CloudTexture { get; set; } = "minecraft:environment/clouds.png";
    public ProjectVec3 CloudColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f };
    public string CloudRenderMode { get; set; } = "3d";
    public bool CloudsVisible { get; set; } = true;
    public float CloudSpeed { get; set; } = 0f;
    public float CloudOffsetX { get; set; } = 0f;
    public float CloudOffsetY { get; set; } = 0f;
    public float CloudHeight { get; set; } = 2294f;
    public float CloudBlockSize { get; set; } = 1536f;
    public float CloudThickness { get; set; } = 64f;
    public int MoonPhase { get; set; } = 0;
    public float SkyTime { get; set; } = 0f;
    public float SunSize { get; set; } = 16f;
    public ProjectVec3 SunAngle { get; set; } = new() { X = 135f, Y = 0f, Z = 0f };
    public float MoonSize { get; set; } = 16f;
    public ProjectVec3 MoonAngle { get; set; } = new() { X = 315f, Y = 0f, Z = 0f };
    public ProjectVec3 SunFillLightColor { get; set; } = new() { X = 1f, Y = 0.96862745f, Z = 0.89411765f };
    public float SunFillLightStrength { get; set; } = 0.25f;
    public bool SunFillLightCastsShadows { get; set; } = true;
    public ProjectVec3 MoonFillLightColor { get; set; } = new() { X = 0.6f, Y = 0.65f, Z = 1f };
    public float MoonFillLightStrength { get; set; } = 0.1f;
    public bool MoonFillLightCastsShadows { get; set; } = false;
    public string BackgroundRenderMode { get; set; } = "stretch";
    public bool StretchBackground { get; set; } = true;
    public float BackgroundScale { get; set; } = 1f;
    public float BackgroundRotationDegrees { get; set; } = 0f;
    public float BackgroundOffsetX { get; set; } = 0f;
    public float BackgroundOffsetY { get; set; } = 0f;
    public string BackgroundImagePath { get; set; } = "No image selected";
    public bool FloorVisible { get; set; } = true;
    public bool OpaqueLeaves { get; set; }
    public string Biome { get; set; } = "default";
    public MineImatorSimplyRemade.core.mdl.meshes.BiomeColors CustomBiomeColors { get; set; } = new();
    public string FloorTextureAtlas { get; set; } = "block";
    public string FloorTileKey { get; set; } = "grass_block_top";
    public ProjectVec4 BackgroundColor { get; set; } = new()
    {
        X = 0.5764706f,
        Y = 0.5764706f,
        Z = 1f,
        W = 1f
    };
    public bool Twilight { get; set; } = true;
    public bool ShowStars { get; set; } = true;
    public float StarDensity { get; set; } = 1f;
    public float StarBrightness { get; set; } = 1f;
    public float StarTwinkleSpeed { get; set; } = 1f;
    public ProjectVec3 StarColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f };
    public ProjectVec3 NightCloudColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f };
    public ProjectVec3 AmbientLightColor { get; set; } = new()
    {
        X = 1f,
        Y = 1f,
        Z = 1f
    };
    public float AmbientLightStrength { get; set; } = 0.35f;
    public ProjectVec3 NightAmbientLightColor { get; set; } = new() { X = 0.05f, Y = 0.05f, Z = 0.2f };
    public float NightAmbientLightStrength { get; set; } = 0.15f;
    public ProjectVec3 FillLightColor { get; set; } = new()
    {
        X = 0.85f,
        Y = 0.85f,
        Z = 0.85f
    };
    public float FillLightStrength { get; set; } = 1f;
    public bool FillLightCastsShadows { get; set; } = true;
}

public class ProjectBackgroundKeyframeEntry
{
    public int Frame { get; set; }
    public string Value { get; set; } = "";
    public bool Discrete { get; set; }
    public string InterpolationType { get; set; } = "linear";
}

public class ProjectTimelineState
{
    public int CurrentFrame { get; set; } = 0;
    public int MaxFrames { get; set; } = 300;
    public float FrameRate { get; set; } = 30f;
    public bool AutoKeyframe { get; set; } = false;
    public bool LoopPlayback { get; set; } = false;
    public bool GhostModeEnabled { get; set; } = false;
    public List<string> GhostTracks { get; set; } = new();
    public int? PlaybackRegionStart { get; set; }
    public int? PlaybackRegionEnd { get; set; }
    public List<ProjectTimelineMarker> Markers { get; set; } = new();
}

public class ProjectTimelineMarker
{
    public int Frame { get; set; }
    public string Label { get; set; } = "Marker";
    public float Red { get; set; } = 0.9f;
    public float Green { get; set; } = 0.2f;
    public float Blue { get; set; } = 0.2f;
    public float Alpha { get; set; } = 1f;
}

public class ProjectKeyframeEntry
{
    public int Frame { get; set; }
    public object Value { get; set; } = 0f;
    public string InterpolationType { get; set; } = "linear";
}

/// <summary>
/// Persists the current (non-keyframed) weight of a single shape key.
/// <see cref="MeshIndex"/> is a best-effort hint matching the object's
/// depth-first mesh order at save time; <see cref="Name"/> is the primary
/// match key on load so weights survive the model being re-imported with a
/// different mesh/morph-target order.
/// </summary>
public class ProjectShapeKeyWeightEntry
{
    public int MeshIndex { get; set; }
    public string Name { get; set; } = "";
    public float Weight { get; set; }
}

public class ProjectVec3
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
}

public class ProjectVec4
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float W { get; set; }
}

public sealed class ProjectFluidSettings
{
    public int ParticleCount { get; set; } = 216;
    public int Seed { get; set; } = 1;
    public float ParticleRadius { get; set; } = 0.065f;
    public float SmoothingRadius { get; set; } = 0.28f;
    public float Gravity { get; set; } = 9.81f;
    public float Viscosity { get; set; } = 0.08f;
    public float Pressure { get; set; } = 0.85f;
    public float Bounce { get; set; } = 0.25f;
    public bool MeshCollisions { get; set; }
    public float CollisionFriction { get; set; } = 0.15f;
    public bool ShowBounds { get; set; } = true;
    public int Iterations { get; set; } = 4;
    public ProjectVec3 Bounds { get; set; } = new() { X = 1.8f, Y = 1.8f, Z = 1.8f };
    public ProjectVec3 InitialVelocity { get; set; } = new();
    public float SimulationSpeed { get; set; } = 1f;
    public FluidRenderMode RenderMode { get; set; } = FluidRenderMode.Surface;
    public int SurfaceResolution { get; set; } = 20;
    public float SurfaceRadius { get; set; } = 0.4f;
    public float SurfaceThreshold { get; set; } = 0.16f;
    public bool RigidBodyInteraction { get; set; } = true;
    public float Density { get; set; } = 1000f;
    public float LinearDrag { get; set; } = 4f;
    public float AngularDrag { get; set; } = 0.5f;

    public static ProjectFluidSettings From(FluidSettings settings) => new()
    {
        ParticleCount = settings.ParticleCount,
        Seed = settings.Seed,
        ParticleRadius = settings.ParticleRadius,
        SmoothingRadius = settings.SmoothingRadius,
        Gravity = settings.Gravity,
        Viscosity = settings.Viscosity,
        Pressure = settings.Pressure,
        Bounce = settings.Bounce,
        MeshCollisions = settings.MeshCollisions,
        CollisionFriction = settings.CollisionFriction,
        ShowBounds = settings.ShowBounds,
        Iterations = settings.Iterations,
        Bounds = new ProjectVec3 { X = settings.Bounds.x, Y = settings.Bounds.y, Z = settings.Bounds.z },
        InitialVelocity = new ProjectVec3
        {
            X = settings.InitialVelocity.x,
            Y = settings.InitialVelocity.y,
            Z = settings.InitialVelocity.z
        },
        SimulationSpeed = settings.SimulationSpeed,
        RenderMode = settings.RenderMode,
        SurfaceResolution = settings.SurfaceResolution,
        SurfaceRadius = settings.SurfaceRadius,
        SurfaceThreshold = settings.SurfaceThreshold,
        RigidBodyInteraction = settings.RigidBodyInteraction,
        Density = settings.Density,
        LinearDrag = settings.LinearDrag,
        AngularDrag = settings.AngularDrag
    };

    public FluidSettings ToRuntime() => new FluidSettings
    {
        ParticleCount = ParticleCount,
        Seed = Seed,
        ParticleRadius = ParticleRadius,
        SmoothingRadius = SmoothingRadius,
        Gravity = Gravity,
        Viscosity = Viscosity,
        Pressure = Pressure,
        Bounce = Bounce,
        MeshCollisions = MeshCollisions,
        CollisionFriction = CollisionFriction,
        ShowBounds = ShowBounds,
        Iterations = Iterations,
        Bounds = new vec3(Bounds.X, Bounds.Y, Bounds.Z),
        InitialVelocity = new vec3(InitialVelocity.X, InitialVelocity.Y, InitialVelocity.Z),
        SimulationSpeed = SimulationSpeed,
        RenderMode = RenderMode,
        SurfaceResolution = SurfaceResolution,
        SurfaceRadius = SurfaceRadius,
        SurfaceThreshold = SurfaceThreshold,
        RigidBodyInteraction = RigidBodyInteraction,
        Density = Density,
        LinearDrag = LinearDrag,
        AngularDrag = AngularDrag
    }.Validated();
}

/// <summary>Serialized particle frames from a coupled rigid body bake.</summary>
public sealed class ProjectFluidBake
{
    public int StartFrame { get; set; }
    public RigidBodyWorldSettings? World { get; set; }
    public string Id { get; set; } = "";
    public float Framerate { get; set; }
    public ProjectFluidSettings Settings { get; set; } = new();
    public float[][] Frames { get; set; } = [];

    public static ProjectFluidBake From(FluidBake bake) => new()
    {
        Id = bake.Id, Framerate = bake.Framerate, StartFrame = bake.StartFrame, World = bake.World,
        Settings = ProjectFluidSettings.From(bake.Settings), Frames = bake.Frames
    };

    public FluidBake ToRuntime()
    {
        if (Settings == null) throw new InvalidDataException("Saved fluid bake settings are missing.");
        var bake = new FluidBake
        {
            Id = Id, Framerate = Framerate, StartFrame = StartFrame, World = World,
            Settings = Settings.ToRuntime(), Frames = Frames
        };
        bake.Validate();
        return bake;
    }
}

public class ProjectSceneObjectEntry
{
    public string ObjectId { get; set; } = "";
    public string LibraryEntryId { get; set; } = "";
    public string LibrarySourceId { get; set; } = "";
    public string Name { get; set; } = "";
    public string ObjectType { get; set; } = "";
    public string SpawnCategory { get; set; } = "";
    public string BlockVariant { get; set; } = "";
    public bool HasBannerPattern { get; set; }
    public string BannerBaseColor { get; set; } = "white";
    public List<BannerPatternLayer> BannerPatternLayers { get; set; } = new();
    public string TextureType { get; set; } = "item";
    // Semicolon-separated pack stack, highest priority first. Single-ID saves need no migration.
    public string ResourcePackId { get; set; } = "";
    public string NormalResourcePackId { get; set; } = "";
    public string EmissionResourcePackId { get; set; } = "";
    public string SourceAssetPath { get; set; } = "";
    public List<int>? SourceNodePath { get; set; }
    public bool RestoreExactChildren { get; set; }
    public string AlbedoTexturePath { get; set; } = "";
    public string NormalTexturePath { get; set; } = "";
    public string EmissionTexturePath { get; set; } = "";
    public string SurfaceTexturePath { get; set; } = "";
    // Null preserves packed maps whose original channel sources were not recorded.
    public string? OcclusionTexturePath { get; set; }
    public string? RoughnessTexturePath { get; set; }
    public string? MetallicTexturePath { get; set; }
    public string? HeightTexturePath { get; set; }
    public string CameraTextureObjectId { get; set; } = "";
    public string TemporaryItemSheetPath { get; set; } = "";
    public string TemporaryItemSheetCacheKey { get; set; } = "";
    public int TemporaryItemSheetColumns { get; set; } = 0;
    public int TemporaryItemSheetRows { get; set; } = 0;
    public int TemporaryItemSheetColumnIndex { get; set; } = 0;
    public int TemporaryItemSheetRowIndex { get; set; } = 0;

    // Path to the character texture-variant image selected in the spawn menu
    // at import time (e.g. a "skin" chosen from a character's textures.nux
    // manifest). Re-applied on load after the model is re-imported from
    // SourceAssetPath, since the source file's own default texture is always
    // what gets loaded first.
    public string TextureOverridePath { get; set; } = "";

    // Block tiling (1 = no tiling). Only applied to objects in the Blocks
    // spawn category. Clamped to [1, 1000] per axis on load.
    public int TileX { get; set; } = 1;
    public int TileY { get; set; } = 1;
    public int TileZ { get; set; } = 1;
    public bool SceneryRandomize { get; set; }
    public SchematicDebrisRegion? SceneryCutout { get; set; }
    public BuildCell[]? BuildCells { get; set; }
    public string DebrisSpawnerId { get; set; } = "";

    // 0 (including absent) uses centered generated block meshes; 1 uses native coordinates.
    public int BlockMeshOriginVersion { get; set; }

    // Primitive plane orientation. Only used for Primitives/Plane objects.
    public PlaneOrientation PrimitivePlaneOrientation { get; set; } = PlaneOrientation.XY;
    public int PrimitivePlaneSubdivisions { get; set; } = 1;

    // Primitive plane billboard option. Only used for Primitives/Plane objects.
    public bool PrimitivePlaneFaceCamera { get; set; } = false;

    // Primitive cube UV mode. Only used for Primitives/Cube objects.
    // False = each face maps to the full texture; true = 3x2 cubemap unwrap.
    public bool PrimitiveCubeMapped { get; set; } = false;
    public bool PrimitiveSphereSmooth { get; set; } = true;
    public int PrimitiveSphereSegments { get; set; } = 32;
    public int PrimitiveSphereRings { get; set; } = 16;
    public int PrimitiveIcosphereSubdivision { get; set; }
    public float PrimitiveIcosphereMorph { get; set; }
    public float PrimitiveTorusMajorRadius { get; set; } = 1f;
    public float PrimitiveTorusMinorRadius { get; set; } = 0.4f;
    public int PrimitiveRadialSegments { get; set; } = 32;
    public bool PrimitiveRadialSmooth { get; set; } = true;
    public bool PrimitiveRadialClosed { get; set; } = true;
    public bool PrimitiveRadialMapped { get; set; } = false;
    public string TextMeshFontPath { get; set; } = "minecraftia";
    public string TextMeshBaseString { get; set; } = "Text";
    public string TextMeshStringOverride { get; set; } = "";
    public bool TextMeshExtruded { get; set; } = false;
    public float TextMeshExtrusionDepth { get; set; } = 0.08f;
    public bool TextMeshFaceCamera { get; set; } = false;
    public int TextMeshHorizontalAlignment { get; set; } = 1;
    public int TextMeshVerticalAlignment { get; set; } = 1;
    public bool TextMeshAntialiasing { get; set; } = true;
    public float TextMeshFontSize { get; set; } = 64f;
    public bool TextMeshOutlineEnabled { get; set; } = false;
    public ProjectVec4 TextMeshOutlineColor { get; set; } = new() { W = 1f };
    public float TextMeshOutlineThickness { get; set; } = 2f;

    public ProjectVec3 Position { get; set; } = new();
    public ProjectVec3 Rotation { get; set; } = new();
    public ProjectVec3? BoneOffsetRotation { get; set; }
    public ProjectVec3 Scale { get; set; } = new() { X = 1f, Y = 1f, Z = 1f };
    public ProjectVec3? BendAngle { get; set; }
    public ProceduralEffectSettings? ProceduralEffect { get; set; }
    public ProjectFluidSettings? Fluid { get; set; }
    public ProjectFluidBake? FluidBake { get; set; }
    public PathSettings? Path { get; set; }
    public float PathPointAngle { get; set; }
    public float PathPointScale { get; set; } = 1f;
    public string PathFollowObjectId { get; set; } = "";
    public float PathFollowOffset { get; set; }
    public string? BoneName { get; set; }
    public ProjectVec3? BoneEndOffset { get; set; }
    public bool ExcludeFromRagdoll { get; set; }
    public WiggleSettings? Wiggle { get; set; }
    public WiggleBake? WiggleBake { get; set; }
    public WiggleRigSettings? WiggleRig { get; set; }
    public WiggleColliderSettings? WiggleCollider { get; set; }
    // Null retains imported defaults for legacy saves; an empty list explicitly clears them.
    public List<ProjectBoneConstraintEntry>? BoneConstraints { get; set; }
    // Null retains imported defaults for legacy saves; an empty list explicitly clears them.
    public List<ProjectCopyConstraintEntry>? CopyConstraints { get; set; }
    public List<SceneModifier>? Modifiers { get; set; }
    public ProjectVec3 PivotOffset { get; set; } = new() { X = 0f, Y = 0.5f, Z = 0f };

    public bool InheritPosition { get; set; } = true;
    public bool InheritRotation { get; set; } = true;
    public bool InheritScale { get; set; } = true;
    // Absent in older native scenes, which retain legacy material inheritance.
    public bool UsePropertyInheritance { get; set; } = false;
    public bool InheritAlpha { get; set; } = false;
    public bool InheritColor { get; set; } = false;
    public bool InheritTexture { get; set; } = false;
    public bool InheritSurface { get; set; } = true;
    public bool InheritSubsurface { get; set; } = true;
    public bool InheritGlowColor { get; set; } = true;
    public bool InheritSelect { get; set; } = false;
    public bool InheritModifiers { get; set; } = true;
    public bool CombineChildren { get; set; } = false;
    public bool InheritPose { get; set; } = false;
    public bool ScaleResize { get; set; } = false;
    public float? LockBend { get; set; }
    public uint? TagColor { get; set; }
    // Null migrates the attachment choice stored in LockBend by older native projects.
    public bool? LockToBentHalf { get; set; }
    public bool? InheritBend { get; set; }
    public bool InheritPivotOffset { get; set; } = false;
    public bool PivotOffsetInheritsModelOrigin { get; set; } = true;
    public bool InheritVisibility { get; set; } = true;
    public bool ObjectVisible { get; set; } = true;
    public bool IsHidden { get; set; } = false;
    public bool CastShadow { get; set; } = true;
    public bool IgnoreDepth { get; set; } = false;
    public bool InvertFaces { get; set; } = false;
    public bool BlurTexture { get; set; } = false;
    public bool TextureMipmaps { get; set; } = false;
    public bool IncludeInAmbientOcclusion { get; set; } = true;
    public bool IncludeInFog { get; set; } = true;
    public bool AffectedByWind { get; set; }
    public bool TerrainAffectedByWind { get; set; } = true;
    public bool WaterAffectedByWind { get; set; } = true;
    public bool RenderInHighQuality { get; set; } = true;
    public bool RenderInLowQuality { get; set; } = true;
    public float RenderDepthOffset { get; set; } = 0f;
    public bool IsSelectable { get; set; } = true;
    public bool IsLocked { get; set; } = false;
    public bool HideInSceneTree { get; set; } = false;

    // Material override data
    public bool HasMaterialOverrides { get; set; } = false;
    public ProjectVec4 AlbedoColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f, W = 1f };
    public ProjectVec4 BlendColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f, W = 1f };
    public ProjectVec4 MixColor { get; set; } = new() { X = 0f, Y = 0f, Z = 0f, W = 0f };
    public ProjectColorAdjustments ColorAdjustments { get; set; } = new();
    public ShaderGraph? CustomShader { get; set; }
    public float Metallic { get; set; } = 0f;
    public float Roughness { get; set; } = 0.5f;
    public bool PbrEnabled { get; set; } = false;
    public float Reflection { get; set; } = 0f;
    public float Ior { get; set; } = 1.45f;
    public float Transmission { get; set; } = 0f;
    public float Specular { get; set; } = 0.5f;
    public float RefractionDepth { get; set; } = 0.2f;
    public float NormalStrength { get; set; } = 1f;
    public float OcclusionStrength { get; set; } = 1f;
    public float HeightScale { get; set; } = 0f;
    public bool NormalEnabled { get; set; } = false;
    public float Transparency { get; set; } = 0f;
    public MaterialAlphaMode AlphaMode { get; set; } = MaterialAlphaMode.Blend;
    public MaterialBlendMode BlendMode { get; set; } = MaterialBlendMode.Normal;
    public float AlphaClipThreshold { get; set; } = 0.5f;
    public bool DoubleSided { get; set; } = false;
    public float TextureOffsetH { get; set; } = 0f;
    public float TextureOffsetV { get; set; } = 0f;
    public float TextureRepeatH { get; set; } = 1f;
    public float TextureRepeatV { get; set; } = 1f;
    public bool TextureMirrorH { get; set; } = false;
    public bool TextureMirrorV { get; set; } = false;
    public bool EmissionEnabled { get; set; } = false;
    public ProjectVec4 EmissionColor { get; set; } = new() { X = 0f, Y = 0f, Z = 0f, W = 1f };
    public float EmissionEnergy { get; set; } = 1f;
    public float Subsurface { get; set; } = 0f;
    public float SubsurfaceRadiusR { get; set; } = 1f;
    public float SubsurfaceRadiusG { get; set; } = 1f;
    public float SubsurfaceRadiusB { get; set; } = 1f;
    public ProjectVec4 SubsurfaceColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f, W = 1f };
    public float SubsurfaceHighlight { get; set; } = 0.35f;
    public float SubsurfaceHighlightStrength { get; set; } = 0.6f;
    public bool EmissionIndirectOnly { get; set; } = false;
    public bool AutoEmission { get; set; } = true;
    public ProjectVec4 AutoEmissionColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f, W = 1f };
    public float AutoEmissionEnergy { get; set; } = 1f;
    public MaterialGlintMode GlintMode { get; set; } = MaterialGlintMode.None;
    public float GlintScale { get; set; } = 1f;
    public float GlintSpeed { get; set; } = 1f;
    public float GlintStrength { get; set; } = 1f;
    public string GlintTexturePath { get; set; } = "";

    // Item-specific data
    public string ItemTileKey { get; set; } = "";
    public bool ItemIs3D { get; set; } = true;
    public bool ItemBounce { get; set; } = false;
    public bool ItemSpin { get; set; } = false;
    public bool ItemFaceCamera { get; set; } = false;

    // Particle-spawner specific data
    public System.Text.Json.Nodes.JsonObject? ParticlePreset { get; set; }
    public int ParticleSeed { get; set; }
    public bool ParticleFreeze { get; set; }
    public string ParticleAttractorObjectId { get; set; } = "";
    public string ParticleSpawnRegionPathObjectId { get; set; } = "";
    public float ParticleAttractorForce { get; set; }
    public string ParticleLibraryEntryId { get; set; } = "";
    public string ParticleLibraryDisplayName { get; set; } = "";
    public bool ParticleEmitting { get; set; } = true;
    public bool ParticleOneShot { get; set; } = false;
    public int ParticleAmount { get; set; } = 64;
    public float ParticleSpawnRate { get; set; } = 20f;
    public float ParticleLifetimeMin { get; set; } = 1f;
    public float ParticleLifetimeMax { get; set; } = 2f;
    public float ParticleSimulationSpeed { get; set; } = 1f;
    public float ParticleLinearDamping { get; set; } = 0f;
    public float ParticleAngularDamping { get; set; } = 0f;
    public int ParticleEmissionShape { get; set; } = 0;
    public bool ParticleUseDirectionalEmission { get; set; } = false;
    public ProjectVec3 ParticleDirection { get; set; } = new() { X = 0f, Y = 1f, Z = 0f };
    public float ParticleSpreadDegrees { get; set; } = 35f;
    public float ParticleInitialSpeedMin { get; set; } = 1f;
    public float ParticleInitialSpeedMax { get; set; } = 2f;
    public ProjectVec3 ParticleSpawnBoxExtents { get; set; } = new() { X = 0.1f, Y = 0.1f, Z = 0.1f };
    public ProjectVec3 ParticleInitialVelocityMin { get; set; } = new() { X = -0.25f, Y = 0.75f, Z = -0.25f };
    public ProjectVec3 ParticleInitialVelocityMax { get; set; } = new() { X = 0.25f, Y = 1.25f, Z = 0.25f };
    public ProjectVec3 ParticleGravity { get; set; } = new() { X = 0f, Y = -1.25f, Z = 0f };
    public ProjectVec3 ParticleInitialRotationMinDegrees { get; set; } = new() { X = 0f, Y = 0f, Z = 0f };
    public ProjectVec3 ParticleInitialRotationMaxDegrees { get; set; } = new() { X = 360f, Y = 360f, Z = 360f };
    public ProjectVec3 ParticleAngularVelocityMinDegrees { get; set; } = new() { X = -45f, Y = -45f, Z = -45f };
    public ProjectVec3 ParticleAngularVelocityMaxDegrees { get; set; } = new() { X = 45f, Y = 45f, Z = 45f };
    public float ParticleStartScaleMin { get; set; } = 0.75f;
    public float ParticleStartScaleMax { get; set; } = 1.25f;
    public float ParticleEndScaleMin { get; set; } = 0.05f;
    public float ParticleEndScaleMax { get; set; } = 0.25f;
    public bool ParticleTopLevelParticles { get; set; } = false;

    // Camera-specific data
    public float CameraFov { get; set; } = 70f;
    public float CameraNear { get; set; } = 0.05f;
    public float CameraFar { get; set; } = 4000f;
    public bool CameraActive { get; set; } = false;
    public int CameraBladeCount { get; set; }
    public float CameraBladeAngle { get; set; }
    public float CameraBladeStretch { get; set; }
    public ProjectVec3 CameraBlendColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f };
    public ProjectVec4 CameraMixColor { get; set; } = new();
    public ProjectColorAdjustments CameraColorAdjustments { get; set; } = new();
    public bool CameraOrbitEnabled { get; set; }
    public float CameraOrbitDistance { get; set; } = 100f;
    public float CameraOrbitRotationXY { get; set; }
    public float CameraOrbitRotationZ { get; set; }
    public bool CameraOrbitLookAtPoint { get; set; } = true;
    public bool CameraColorManagementOverrideEnabled { get; set; } = false;
    public bool CameraColorManagementEnabled { get; set; } = true;
    public int CameraColorManagementToneMapper { get; set; } = 1;
    public float CameraColorManagementExposure { get; set; } = 0f;
    public float CameraColorManagementGamma { get; set; } = 2.2f;
    public int CameraColorManagementLook { get; set; } = 0;
    public List<ProjectCameraEffectEntry> CameraEffects { get; set; } = new();

    // Light-specific data
    public ProjectVec4 LightColor { get; set; } = new() { X = 1f, Y = 1f, Z = 1f, W = 1f };
    public float LightEnergy { get; set; } = 1f;
    public float LightRange { get; set; } = 5f;
    public float LightIndirectEnergy { get; set; } = 1f;
    public float LightSpecular { get; set; } = 0.5f;
    public float LightSize { get; set; } = 2f;
    public float LightFadeSize { get; set; } = 0.5f;
    public bool LightRealisticFalloff { get; set; } = false;
    public bool LightShadowEnabled { get; set; } = true;
    public bool FillLightShadowEnabled { get; set; }
    // Stored as int for forward compatibility: point, spot, fill, area.
    public int LightType { get; set; } = 0;
    public float LightSpotAngle { get; set; } = 45f;
    public float LightSpotBlend { get; set; } = 5f;
    public float LightAreaWidth { get; set; } = 1f;
    public float LightAreaHeight { get; set; } = 1f;

    public Dictionary<string, List<ProjectKeyframeEntry>> Keyframes { get; set; } = new();

    // Current (non-keyframed) shape key weights. Only non-default (non-zero)
    // weights are stored; matched primarily by name on load (see
    // ProjectShapeKeyWeightEntry).
    public List<ProjectShapeKeyWeightEntry> ShapeKeyWeights { get; set; } = new();

    public List<ProjectSceneObjectEntry> Children { get; set; } = new();
}

public class ProjectCopyConstraintEntry
{
    public bool Enabled { get; set; } = true;
    public CopyConstraintType Type { get; set; } = CopyConstraintType.Position;
    public string TargetObjectId { get; set; } = "";
    public ProjectVec3 Offset { get; set; } = new();
    public bool AxisX { get; set; } = true;
    public bool AxisY { get; set; } = true;
    public bool AxisZ { get; set; } = true;
    public int SourceAxisX { get; set; } = 0;
    public int SourceAxisY { get; set; } = 1;
    public int SourceAxisZ { get; set; } = 2;
    public float Blend { get; set; } = 1f;
    public bool BentHalf { get; set; } = false;
    public bool Rotate { get; set; } = false;
    public int SourceRotationAxis { get; set; } = 0;
    public int BendAxis { get; set; } = 0;
    public float RotationMultiplier { get; set; } = 1f;
    public bool UseBendAxisMask { get; set; } = false;
    public int? SourceRotationAxisX { get; set; } = null;
    public int? SourceRotationAxisY { get; set; } = null;
    public int? SourceRotationAxisZ { get; set; } = null;
}

public class ProjectBoneConstraintEntry
{
    public bool Enabled { get; set; } = true;
    public BoneConstraintType Type { get; set; } = BoneConstraintType.InverseKinematics;
    public ProjectInverseKinematicsSettings InverseKinematics { get; set; } = new();
}

public class ProjectInverseKinematicsSettings
{
    public string TargetObjectId { get; set; } = "";
    public string PoleObjectId { get; set; } = "";
    public int ChainLength { get; set; } = 2;
    public int Iterations { get; set; } = 32;
    public float PoleAngle { get; set; }
    public float Influence { get; set; } = 1f;
    public bool LockOrientation { get; set; } = false;
    public List<ProjectIkBoneSettings> Bones { get; set; } = new();
}

public class ProjectIkBoneSettings
{
    public string BoneObjectId { get; set; } = "";
    public bool AllowRotation { get; set; } = true;
    public bool AllowBend { get; set; } = true;
}

public class ProjectCameraEffectEntry
{
    public bool Enabled { get; set; } = true;
    public CameraEffectType Type { get; set; } = CameraEffectType.CameraShake;
    public ProjectCameraShakeSettings Shake { get; set; } = new();
    public ProjectFilmGrainSettings FilmGrain { get; set; } = new();
    public DepthOfFieldSettings DepthOfField { get; set; } = new();
    public BloomSettings Bloom { get; set; } = new();
    public LensDirtSettings LensDirt { get; set; } = new();
    public VignetteSettings Vignette { get; set; } = new();
    public ChromaticAberrationSettings ChromaticAberration { get; set; } = new();
    public DistortSettings Distort { get; set; } = new();
    public PixelateSettings Pixelate { get; set; } = new();
    public HeatDistortSettings HeatDistort { get; set; } = new();
    public VhsSettings Vhs { get; set; } = new();
    public CinematicBarsSettings CinematicBars { get; set; } = new();
    public OutlineSettings Outline { get; set; } = new();
    public ColorCorrectionSettings ColorCorrection { get; set; } = new();
    public ProjectMotionBlurSettings MotionBlur { get; set; } = new();
}

public class ProjectMotionBlurSettings
{
    public float ShutterAngle { get; set; } = 180f;
}

public class ProjectFilmGrainSettings
{
    public float Strength { get; set; } = 0.15f;
    public float Saturation { get; set; } = 0.5f;
    public float Size { get; set; } = 1f;
}

public class ProjectCameraShakeSettings
{
    public CameraShakeMode Mode { get; set; } = CameraShakeMode.Both;
    public float Trauma { get; set; } = 1f;
    public ProjectVec3 Strength { get; set; } = new() { X = 0.03f, Y = 0.03f, Z = 0.03f };
    public ProjectVec3 Speed { get; set; } = new() { X = 3f, Y = 3.5f, Z = 2.5f };
    public ProjectVec3 Offset { get; set; } = new() { X = 0f, Y = 0f, Z = 0f };
}
