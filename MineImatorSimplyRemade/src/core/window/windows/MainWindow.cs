using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.audio;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.history;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.render;
using MineImatorSimplyRemade.core.startup;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.update;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using NativeFileDialogSharp;
using Silk.NET.OpenGL;
using StbImageSharp;
using Veldrid.Sdl2;

namespace MineImatorSimplyRemade.core.window.windows;

public class MainWindow : Window
{
    private readonly record struct SplashTextSegment(string Text, bool Strikethrough, bool Italic);

    public static bool IsAnimationRenderExportActive { get; private set; }

    private enum ProjectDialogMode
    {
        NewProject,
        SaveAs
    }

    private enum ToastKind
    {
        Success,
        Error
    }

    private enum PendingSaveAction
    {
        None,
        Save
    }

    private enum RenderMode
    {
        Image,
        Video
    }

    private enum ResourcePackImportStage
    {
        None,
        CopyPack,
        ReloadBlocks,
        ReloadTerrain,
        ReloadItems,
        RefreshUi,
        Complete
    }

    public static Random Rnd = new Random();

    // Anchored to the per-user app-data directory (not AppContext.BaseDirectory/CWD) so the
    // path is stable regardless of the process's working directory or install location's
    // write permissions - see Window.SetupImgui for why every context needs an explicit,
    // non-default ini path.
    private static readonly string ImGuiIniPath = Path.Combine(main.ApplicationLocalDirectoryPath, "imgui.ini");
    private static readonly string SplashImagePath = Path.Combine(AppContext.BaseDirectory, "data/splashes", "splash.png");
    private static readonly string SplashCreditPath = Path.Combine(AppContext.BaseDirectory, "data/splashes", "credit.txt");
    private static readonly string SplashTextPath = Path.Combine(AppContext.BaseDirectory, "data/splashes", "splash.txt");

    public const string ViewportDockId = "Viewport";
    public const string SceneTreeDockId = "Scene Tree";
    public const string PropertiesDockId = "Properties";
    public const string TimelineDockId = "Timeline";
    public const string ContentBrowserDockId = "Content Browser";

    private bool _dockSpaceInitialized;
    private bool _dockSpaceRebuildRequested;
    private SpawnMenu? _spawnMenu;
    private WorldImporter? _worldImporter;
    private Viewport? _cameraViewport;
    private ContentBrowser? _contentBrowser;
    private Viewport? _mainViewport;
    private Timeline? _timeline;
    private PropertiesPanel? _propertiesPanel;

    private readonly Menubar _menubar;
    private readonly PerformancePanel _performancePanel = new();
    public PerformanceMetricsOverlay MetricsOverlay { get; } = new();
    private readonly ProjectManager _projectManager = ProjectManager.Instance;
    private readonly ProjectBackupService _projectBackups = new();
    private readonly Queue<string> _droppedFiles = new();
    private readonly Dictionary<string, uint> _thumbnailTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Vector2> _thumbnailDimensions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _homeSplashPool = new();
    private readonly List<SplashTextSegment> _homeSplashSegments = new();
    private ImFontPtr _homeSplashItalicFont;
    private bool _homeSplashItalicFontLoaded;
    private bool _homeSplashItalicFontAttempted;
    private string _homeSplashPlainText = "Splash Screen Placeholder";
    private string _homeSplashCreditText = "(unassigned)";

    private bool _openProjectDialogPopup;
    private bool _openAboutPopup;
    private bool _openRenderPopup;
    private bool _showProjectHome = true;
    private string _newProjectNameBuffer = "Untitled Project";
    private ProjectDialogMode _projectDialogMode = ProjectDialogMode.NewProject;

    private RenderMode _renderPopupMode = RenderMode.Image;
    private int _renderPopupWidth = 1920;
    private int _renderPopupHeight = 1080;
    private int _renderPopupFramerate = 30;
    private int _renderPopupBitrateKbps = 12000;
    private bool _renderPopupHighQuality = true;
    private bool _renderPopupShowHiddenObjects;
    private bool _renderPopupAnimationPoseAcknowledged;
    private string _renderPopupImageFormat = "png";
    private string _renderPopupVideoFormat = "mp4";
    private string _renderPopupPreset = "1080P";

    private bool _renderJobActive;
    private bool _renderJobFinished;
    private RenderMode _renderJobMode = RenderMode.Image;
    private string _renderJobStatus = "";
    private string _renderJobOutputPath = "";
    private int _renderFrameCurrent;
    private int _renderFrameStart;
    private int _renderFrameTotal = 1;
    private int _renderJobWidth;
    private int _renderJobHeight;
    private int _renderJobSampleCurrent;
    private int _renderJobSampleTotal;
    private bool _renderJobShowHiddenObjects;
    private int _renderTimelineRestoreFrame;
    private bool _renderVideoWarmupFrame;
    private WiggleSamplingState? _renderWiggleSampler;
    private string _renderTempFramesDir = "";
    private Task<string>? _renderEncodeTask;
    private bool _closeRenderPopupRequested;
    private double _renderJobStartedAtSeconds;
    private uint _renderPreviewTexture;
    private bool _nativeExportPreview;
    private int _renderPreviewWidth;
    private int _renderPreviewHeight;
    private RenderExporter? _renderExporter;

    private bool _openResourcePackImportPopup;
    private bool _resourcePackImportActive;
    private bool _resourcePackImportFinished;
    private ResourcePackImportStage _resourcePackImportStage = ResourcePackImportStage.None;
    private string _resourcePackImportSourcePath = "";
    private string _resourcePackImportedPath = "";
    private string _resourcePackImportStatus = "";
    private string _resourcePackImportDetail = "";
    private string _resourcePackImportError = "";
    private float _resourcePackImportProgress;

    // Update checker fields
    private bool _openUpdatePopup;
    private bool _updateCheckInProgress;
    private UpdateChecker.UpdateCheckResult? _lastUpdateCheckResult;
    private bool _updateDownloadInProgress;
    private float _updateDownloadProgress;
    private string _updateDownloadStatus = "";
    private Task? _updateCheckTask;
    private Task? _updateDownloadTask;

    private static readonly int[] RenderFramerateOptions = [12, 24, 25, 30, 48, 50, 60, 120];
    private static readonly int[] RenderBitrateOptionsKbps = [4000, 8000, 12000, 20000, 40000, 80000];

    private string _toastMessage = "";
    private ToastKind _toastKind = ToastKind.Success;
    private double _toastExpiresAtSeconds;
    private bool _showSavingToast;

    private PendingSaveAction _pendingSaveAction;
    private bool _pendingSavePrimed;

    private bool _showUnsavedChangesDialog;
    private bool _handleCloseWithUnsavedChanges;
    private bool _allowWindowClose;

    private SceneTree? _sceneTree;
    private PreferencesPanel? _preferencesPanel;

    private readonly string _appTitle;
    private readonly string _aboutVersion;
    private string _lastAppliedWindowTitle = "";

    private const int MaxUndoEntries = 100;

    private readonly List<SceneHistoryAction> _undoActions = new();
    private readonly List<SceneHistoryAction> _redoActions = new();

    private readonly Dictionary<SceneObject, ProjectSceneObjectEntry> _historyObjectBaselines = new();
    private readonly Dictionary<SceneObject, ProjectSceneObjectEntry> _activeHistoryObjectBaselines = new();
    private SceneHistoryAction.HierarchyState? _historyHierarchyBaseline;
    private SceneHistoryAction.ProjectState? _historyProjectBaseline;
    private bool _historyInteractionActive;

    private readonly UiPanel[] _panels =
    [
        new Viewport(),
        new Timeline(),
        new ContentBrowser(),
        new SceneTree(),
        new PropertiesPanel(),
        new PreferencesPanel()
    ];

    private static readonly string[] SplashItalicFontCandidates =
    [
        "segoeuii.ttf",
        "ariali.ttf",
        "calibrii.ttf",
        "tahomai.ttf"
    ];

    public MainWindow(int width, int height, string title, GL? gl = null, bool visible = true,
        int major = 3, int minor = 3) : base(width, height, title, gl, visible, major, minor)
    {
        _appTitle = title;
        _menubar = new Menubar();
        _menubar.NewProjectRequested = OpenNewProjectPopup;
        _menubar.OpenProjectRequested = OpenProjectFromDialog;
        _menubar.OpenRecentRequested = () =>
        {
            PickRandomHomeSplash();
            _showProjectHome = true;
        };
        _menubar.SaveProjectRequested = SaveProjectWithScene;
        _menubar.SaveProjectAsRequested = OpenSaveAsPopup;
        _menubar.UndoRequested = PerformUndo;
        _menubar.RedoRequested = PerformRedo;
        _menubar.BuildModeEnabled = () => _mainViewport?.BuildModeEnabled == true;
        _menubar.CanToggleBuildMode = () => _mainViewport?.CanToggleBuildMode == true;
        _menubar.BuildModeToggleRequested = () => _mainViewport?.ToggleBuildMode();
        _menubar.CutRequested = () =>
        {
            if (_propertiesPanel?.ShaderEditorHasFocus == true)
                _propertiesPanel.CutSelectedShaderNode();
            else
                _timeline?.CutSelectedKeyframes();
        };
        _menubar.CopyRequested = () =>
        {
            if (_propertiesPanel?.ShaderEditorHasFocus == true)
                _propertiesPanel.CopySelectedShaderNode();
            else
                _timeline?.CopySelectedKeyframes();
        };
        _menubar.PasteRequested = () =>
        {
            if (_propertiesPanel?.ShaderEditorHasFocus == true)
                _propertiesPanel.PasteShaderNode();
            else
                _timeline?.PasteAtCurrentFrame();
        };
        _menubar.SelectAllRequested = () =>
        {
            if (_timeline?.HasEditFocus == true)
                _timeline.SelectAllKeyframes();
            else
                _sceneTree?.SelectAllObjects();
        };
        _menubar.CanCutOrCopy = () => _propertiesPanel?.ShaderEditorHasFocus == true
            ? _propertiesPanel.CanCopyShaderNode
            : _timeline?.HasEditFocus == true && _timeline.HasSelectedKeyframes;
        _menubar.CanPaste = () => _propertiesPanel?.ShaderEditorHasFocus == true
            ? _propertiesPanel.CanPasteShaderNode
            : _timeline?.HasEditFocus == true && _timeline.HasClipboardKeyframes;
        _menubar.DuplicateRequested = () =>
        {
            if (_propertiesPanel?.ShaderEditorHasFocus == true)
                _propertiesPanel.DuplicateSelectedShaderNode();
            else
                _sceneTree?.DuplicateSelectedObjects();
        };
        _menubar.DeleteRequested = () =>
        {
            if (_propertiesPanel?.ShaderEditorHasFocus == true)
                _propertiesPanel.DeleteSelectedShaderNode();
            else if (_timeline?.HasEditFocus == true)
                _timeline.DeleteSelectedKeyframes();
            else
                _sceneTree?.DeleteSelectedObjects();
        };
        _menubar.HideRequested = () => _sceneTree?.SetSelectedObjectsHidden(true);
        _menubar.ShowRequested = () => _sceneTree?.SetSelectedObjectsHidden(false);
        _menubar.ImportAssetRequested = ImportAssetFromDialog;
        _menubar.ImportWorldRequested = () => _worldImporter?.Open();
        _menubar.ImportResourcePackRequested = ImportResourcePackArchiveFromDialog;
        _menubar.ImportResourcePackFolderRequested = ImportResourcePackFolderFromDialog;
        _menubar.ResetLayoutRequested = RequestDockSpaceRebuild;
        _menubar.PerformanceRequested = ToggleRenderingDebug;
        _performancePanel.CaptureContext = BuildBenchmarkContext;
        _menubar.ResetWorkCameraRequested = () => _mainViewport?.Camera.ResetToDefaultPose();
        _menubar.HomeScreenRequested = () =>
        {
            PickRandomHomeSplash();
            _showProjectHome = true;
        };
        _menubar.AboutRequested = OpenAboutPopup;
        _menubar.CheckForUpdatesRequested = OpenUpdatePopup;
        _menubar.ReportBugsRequested = OpenIssuesLink;
        _menubar.VisitForumsRequested = OpenForumsLink;
        _menubar.SupportUsRequested = OpenDonateLink;
        _menubar.RenderRequested = OpenRenderPopup;
        _menubar.PreferencesRequested = () => _preferencesPanel?.ToggleVisibility();
        _menubar.ExitRequested = RequestApplicationExit;
        _aboutVersion = ResolveAppVersion();

        ImageResult icon;
        int rng = Rnd.Next(1, 1000);
        icon = rng switch
        {
            777 => LoadEmbeddedImage("icons.chegg"),
            < 500 => LoadEmbeddedImage("icons.Icon"),
            _ => LoadEmbeddedImage(Rnd.Next(0, 1) == 1 ? "icons.tamari" : "icons.prism")
        };

        SetWindowIcon(icon);
        LoadHomeSplashes();
        LoadHomeSplashCredit();
        PickRandomHomeSplash();
        RefreshWindowTitle();
    }

    public Viewport? GetCameraViewport() => _cameraViewport;

    public PreferencesPanel? GetPreferencesPanel() => _preferencesPanel;

    public void ToggleRenderingDebug() => _performancePanel.ToggleVisibility();

    public void InitializeRuntime(Action<StartupProgressState>? progress = null)
    {
        EnsureHomeSplashItalicFont();

        GL gl = GL;

        const int totalSteps = 7;

        void ReportStep(int currentStep, string phase, string status, float progressWithinStep, string detail = "")
        {
            float clampedStepProgress = Math.Clamp(progressWithinStep, 0f, 1f);
            progress?.Invoke(new StartupProgressState
            {
                Title = Localization.T("text.common.preparing_mine_imator_simply_remade"),
                CurrentStep = currentStep,
                TotalSteps = totalSteps,
                Phase = phase,
                Status = status,
                Detail = detail,
                Progress = ((currentStep - 1) + clampedStepProgress) / totalSteps
            });
        }

        SelectionManager.Initialize();
        ReportStep(1, Localization.T("text.window.main.bootstrapping_editor_services"), Localization.T("text.window.main.selection_state_ready"), 1f);

        Services.AudioEngine.Initialize();
        ReportStep(1, Localization.T("text.window.main.bootstrapping_editor_services"), Localization.T("text.window.main.audio_engine_ready"), 1f, Services.AudioEngine.IsInitialized ? Localization.T("text.window.main.openal_device_initialised") : Localization.T("text.window.main.audio_disabled_no_openal_device"));

        BlockRegistry.Initialize((value, detail) => ReportStep(2, Localization.T("text.window.main.indexing_minecraft_data"), Localization.T("text.window.main.loading_block_registry"), value, detail));
        ReportStep(2, Localization.T("text.window.main.indexing_minecraft_data"), Localization.T("text.window.main.block_registry_ready"), 1f, Localization.Format("text.window.main.loaded_version", BlockRegistry.LoadedVersion));

        TerrainAtlas.Initialize(gl, (value, detail) => ReportStep(3, Localization.T("text.window.main.uploading_block_textures"), Localization.T("text.window.main.building_terrain_atlas"), value, detail));
        ReportStep(3, Localization.T("text.window.main.uploading_block_textures"), Localization.T("text.window.main.terrain_atlas_ready"), 1f, Localization.Format("text.window.main.texture_s_available", TerrainAtlas.Textures.Count));

        CtmAtlas.Initialize(gl);
        ReportStep(3, Localization.T("text.window.main.loading_connected_textures"), Localization.T("text.window.main.ctm_ready"), 1f, Localization.T("text.window.main.connected_texture_support_initialized"));

        ItemsAtlas.Initialize(gl, (value, detail) => ReportStep(4, Localization.T("text.window.main.uploading_item_textures"), Localization.T("text.window.main.building_item_atlas"), value, detail));
        ReportStep(4, Localization.T("text.window.main.uploading_item_textures"), Localization.T("text.window.main.item_atlas_ready"), 1f, Localization.Format("text.window.main.tile_s_available", ItemsAtlas.Textures.Count));

        CharacterRegistry.Initialize((value, detail) => ReportStep(5, Localization.T("text.window.main.discovering_characters"), Localization.T("text.window.main.scanning_model_libraries"), value, detail));
        ReportStep(5, Localization.T("text.window.main.discovering_characters"), Localization.T("text.window.main.character_registry_ready"), 1f, Localization.Format("text.window.main.character_s_found", CharacterRegistry.Characters.Count));

        ReportStep(6, Localization.T("text.window.main.preparing_runtime"), Localization.T("text.window.main.binding_model_import_systems"), 0f);
        MineImatorLoader.Instance.Initialize(gl);
        ReportStep(6, Localization.T("text.window.main.preparing_runtime"), Localization.T("text.window.main.model_import_systems_ready"), 1f);

        Console.WriteLine("OpenGL compatibility programs will load on first use.");
        Console.WriteLine("NuxT compute preparation deferred until GPU path tracing is first requested.");

        ReportStep(7, Localization.T("text.window.main.constructing_editor_ui"), Localization.T("text.window.main.creating_panels_and_viewports"), 0f);

        Viewport? viewport = null;
        SceneTree? sceneTree = null;
        PropertiesPanel? propertiesPanel = null;
        PreferencesPanel? preferencesPanel = null;
        Timeline? timeline = null;

        foreach (UiPanel panel in _panels)
        {
            panel.Gl = gl;
            switch (panel)
            {
                case Viewport vp:
                    viewport = vp;
                    _mainViewport = vp;
                    vp.InitFramebuffer(1, 1);
                    vp.InitGroundPlane();
                    ReportStep(7, Localization.T("text.window.main.constructing_editor_ui"), Localization.T("text.window.main.creating_panels_and_viewports"), 0.30f, Localization.T("text.window.main.viewport_framebuffer_initialized"));
                    break;
                case SceneTree st:
                    sceneTree = st;
                    _sceneTree = st;
                    break;
                case PropertiesPanel pp:
                    propertiesPanel = pp;
                    _propertiesPanel = pp;
                    break;
                case PreferencesPanel pref:
                    preferencesPanel = pref;
                    _preferencesPanel = pref;
                    break;
                case ContentBrowser cb:
                    _contentBrowser = cb;
                    break;
                case Timeline tl:
                    timeline = tl;
                    _timeline = tl;
                    break;
            }
        }

        if (sceneTree != null && viewport != null)
            sceneTree.Viewport = viewport;
        if (propertiesPanel != null)
            propertiesPanel.SceneTree = sceneTree;
        if (viewport != null && propertiesPanel != null)
            viewport.PropertiesPanel = propertiesPanel;
        if (viewport != null && preferencesPanel != null)
            viewport.PreferencesPanel = preferencesPanel;
        if (timeline != null && viewport != null)
            timeline.Viewport = viewport;
        if (timeline != null && propertiesPanel != null)
            propertiesPanel.Timeline = timeline;
        if (viewport != null && propertiesPanel != null)
            propertiesPanel.Viewport = viewport;
        if (timeline != null)
        {
            SelectionManager.Instance.Timeline = timeline;
            timeline.KeyframesImporting += CaptureKeyframeEditBaselines;
            timeline.KeyframesRetiming += CaptureKeyframeEditBaselines;
        }

        sceneTree?.Initialize();
        propertiesPanel?.Initialize();
        timeline?.Initialize();
        ReportStep(7, Localization.T("text.window.main.constructing_editor_ui"), Localization.T("text.window.main.creating_panels_and_viewports"), 0.65f, Localization.T("text.window.main.panels_initialized"));

        if (viewport != null)
        {
            _spawnMenu = new SpawnMenu
            {
                Gl = gl,
                Viewport = viewport,
                ProjectManager = _projectManager,
                PreferencesPanel = preferencesPanel
            };
            _worldImporter = new WorldImporter(_spawnMenu, gl);
            _spawnMenu.ImportWorldRequested = _worldImporter.Open;
            if (propertiesPanel != null)
                propertiesPanel.SpawnMenu = _spawnMenu;
            viewport.SpawnMenu = _spawnMenu;
            viewport.ContentDrawer = _contentBrowser;
            viewport.BuildStructureEditing = obj => CaptureKeyframeEditBaselines([obj]);
            viewport.BuildModeError = ShowErrorToast;
            if (_contentBrowser != null)
            {
                _contentBrowser.SpawnMenu = _spawnMenu;
                _contentBrowser.Timeline  = _timeline;
                _contentBrowser.ImportResourcePackRequested = ImportResourcePackArchiveFromDialog;
                _contentBrowser.ImportResourcePackFolderRequested = ImportResourcePackFolderFromDialog;
            }
        }

        ReportStep(7, Localization.T("text.window.main.constructing_editor_ui"), Localization.T("text.window.main.creating_panels_and_viewports"), 0.82f, Localization.T("text.window.main.spawn_tools_connected"));

        if (viewport != null)
        {
            _cameraViewport = new Viewport
            {
                Gl = gl,
                IsPreviewViewport = true,
                MainViewport = viewport,
                OverlaysEnabled = false
            };
            if (VeldridContext.SceneRenderer == null) _cameraViewport.InitPreviewViewport(320, 200);
            viewport.PreviewViewport = _cameraViewport;
        }

        ReportStep(7, Localization.T("text.window.main.constructing_editor_ui"), Localization.T("text.window.main.editor_ready"), 1f, Localization.T("text.window.main.main_window_will_appear_shortly"));

        // Load preferences after all UI is ready
        if (_preferencesPanel != null)
        {
            _preferencesPanel.UiScaleChanged += scale => UiScale = scale;
            _preferencesPanel.LoadPreferences();
            UiScale = _preferencesPanel.UiScale;

            if (_cameraViewport != null)
            {
                _cameraViewport.ApplySavedVisibilityState(
                    _preferencesPanel.PreviewViewportVisible,
                    _preferencesPanel.PreviewViewportUndocked);
            }
        }
    }

    protected override void RenderUi()
    {
        if (_mainViewport?.IsPhysicsBaking != true) ImportDroppedFiles();
        SyncPreviewViewportPreferenceState();

        if (_mainViewport != null)
            _mainViewport.SuppressInlinePreviewViewport = _showProjectHome;

        ProcessPendingSaveAction();
        RefreshWindowTitle();
        AdvanceRenderJob();
        AdvanceResourcePackImportJob();
        _mainViewport?.AdvanceClothBake();
        _mainViewport?.AdvanceWiggleBake();
        _mainViewport?.AdvanceRigidBodyBake();

        _menubar.Render();
        RenderProjectDialogs();
        RenderResourcePackImportPopup();
        RenderUnsavedChangesDialog();

        ImGuiViewportPtr mainViewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(mainViewport.WorkPos);
        ImGui.SetNextWindowSize(mainViewport.WorkSize);
        ImGui.SetNextWindowViewport(mainViewport.ID);

        ImGuiWindowFlags dockWindowFlags =
            ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoTitleBar |
            ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoBackground;

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0.0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0.0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.Begin("##DockSpaceWindow", dockWindowFlags);
        ImGui.PopStyleVar(3);

        uint dockspaceId = ImGui.GetID("##MainDockSpace");
        ImGui.DockSpace(dockspaceId, Vector2.Zero, ImGuiDockNodeFlags.PassthruCentralNode);

        bool shouldSetupDefaultDockspace = _dockSpaceRebuildRequested || (!_dockSpaceInitialized && !File.Exists(ImGuiIniPath));
        if (shouldSetupDefaultDockspace)
        {
            SetupDefaultDockSpace(dockspaceId, mainViewport.WorkSize);
            _dockSpaceInitialized = true;
            _dockSpaceRebuildRequested = false;
        }

        ImGui.End();

        _cameraViewport?.BeginCameraViewsFrame();
        foreach (UiPanel panel in _panels)
        {
            using var panelTiming = FrameProfiler.Shared.Measure(panel switch
            {
                Viewport => ProfileStage.MainViewportPanel,
                Timeline => ProfileStage.TimelinePanel,
                SceneTree => ProfileStage.SceneTreePanel,
                PropertiesPanel => ProfileStage.PropertiesPanel,
                ContentBrowser => ProfileStage.ContentBrowserPanel,
                PreferencesPanel => ProfileStage.PreferencesPanel,
                _ => ProfileStage.OtherPanels
            });
            panel.Render();
        }

        _cameraViewport?.RenderNativeDetachedPreview();
        HandleKeyboardShortcuts();

        using (FrameProfiler.Shared.Measure(ProfileStage.OtherPanels))
        {
            _spawnMenu?.Render();
            _worldImporter?.Render();
        }
        using (FrameProfiler.Shared.Measure(ProfileStage.HistoryTracking))
            UpdateUndoRedoTracking();
        UpdateAutomaticBackups();
        RenderProjectHomeScreen();
        RenderToast();
        _mainViewport?.DrawClothBakePopup();
        _mainViewport?.DrawRigidBodyBakePopup();
        _mainViewport?.DrawWiggleBakePopup();
        _performancePanel.Render();
        MetricsOverlay.Render();
    }

    private unsafe string BuildBenchmarkContext()
    {
        int nodes = 0, hidden = 0, meshes = 0, depth = 0;
        long vertices = 0;
        if (_mainViewport != null)
            foreach (var root in _mainViewport.SceneObjects)
                CountNodes(root, 1);
        string gpu = Silk.NET.Core.Native.SilkMarshal.PtrToString((IntPtr)GL.GetString(StringName.Renderer)) ?? "Unknown";
        string glVersion = Silk.NET.Core.Native.SilkMarshal.PtrToString((IntPtr)GL.GetString(StringName.Version)) ?? "Unknown";
        var sceneDevice = MineImatorSimplyRemade.core.graphics.VeldridContext.GraphicsDevice;
        string sceneBackend = sceneDevice == null ? "OpenGL" : $"{sceneDevice.BackendType} ({sceneDevice.DeviceName})";
        string transfers = VeldridContext.Presenter is { } ui
            ? $"Native UI window presents: {ui.PresentedWindows}; legacy UI image imports: {ui.LegacyImageReads}; " +
              $"scene readbacks: {VeldridContext.SceneRenderer?.SceneReadbacks}; pick texels: {VeldridContext.SceneRenderer?.PickTexelsRead}; " +
              $"focus depth reads: {VeldridContext.SceneRenderer?.FocusDepthReads}; legacy material imports: {VeldridContext.SceneRenderer?.LegacyTextureImports}; " +
              $"native camera previews/feeds: {VeldridContext.SceneRenderer?.CameraPreviewsRendered}/{VeldridContext.SceneRenderer?.CameraFeedsRendered}; " +
              $"feed copies to/from GL: {VeldridContext.Assets?.FeedReadbacks}/{VeldridContext.Assets?.FeedUploads}\n"
            : "";
        return $"Scene backend: {(_mainViewport?.UsesOpenGlScene == true ? "OpenGL" : sceneBackend)}\nUI: {(VeldridContext.Presenter == null ? "OpenGL" : sceneDevice!.BackendType.ToString())}; camera preview: {(_cameraViewport?.UsesOpenGlScene == true ? "OpenGL" : sceneBackend)}; native export readbacks: {VeldridContext.SceneRenderer?.ExportReadbacks ?? 0}; native NuxT samples: {VeldridContext.SceneRenderer?.NuxTSamplesDispatched ?? 0}\nGPU (OpenGL): {gpu}\nOpenGL: {glVersion}\nWindow framebuffer: {WindowWidth}x{WindowHeight}\n" +
               transfers +
               $"FPS cap: {_preferencesPanel?.TargetFps ?? 60} (0 = unlimited)\n" +
               $"Main viewport: {_mainViewport?.GetProfilingDescription()}\n" +
               $"Preview: {_cameraViewport?.GetProfilingDescription()}, inline={_cameraViewport?.InlineVisible}, detached={_cameraViewport?.Undocked}\n" +
               $"Scene roots: {_mainViewport?.SceneObjects.Count ?? 0}, nodes: {nodes}, editor-hidden nodes: {hidden}, max depth: {depth}\n" +
               $"Mesh instances: {meshes}, vertices (including repeated mesh instances): {vertices}, selected objects: {SelectionManager.Instance?.SelectedObjects.Count ?? 0}\n" +
               $"Timeline playing: {_timeline?.IsPlaying ?? false}\nAnimation export active: {IsAnimationRenderExportActive}";

        void CountNodes(MineImatorSimplyRemadeNuxi.core.objs.SceneObject node, int level)
        {
            nodes++;
            if (node.IsHidden) hidden++;
            depth = Math.Max(depth, level);
            meshes += node.Visuals.Count;
            foreach (var mesh in node.Visuals) vertices += mesh.Vertices.Count;
            foreach (var child in node.Children) CountNodes(child, level + 1);
        }
    }

    private void RequestDockSpaceRebuild()
    {
        _dockSpaceRebuildRequested = true;
    }

    public override void Dispose()
    {
        _droppedFiles.Clear();
        ShutdownWorldImporter();
        ShutdownViewportFramebuffers();
        base.Dispose();
    }

    public void ShutdownViewportFramebuffers()
    {
        GlContext.MakeCurrent();
        _mainViewport?.DisposeFramebufferResources();
        _cameraViewport?.DisposeFramebufferResources();
    }

    protected override void OnPresentationWindowRestored(IntPtr old)
    {
        _mainViewport?.InvalidateNativeThumbnail();
    }

    public void ShutdownWorldImporter()
    {
        GlContext.MakeCurrent();
        _worldImporter?.Dispose();
    }

    private void SyncPreviewViewportPreferenceState()
    {
        if (_preferencesPanel == null || _cameraViewport == null)
            return;

        bool nextUndocked = _cameraViewport.Undocked;
        bool nextVisible = _cameraViewport.Undocked || _cameraViewport.InlineVisible;

        if (_preferencesPanel.PreviewViewportUndocked == nextUndocked &&
            _preferencesPanel.PreviewViewportVisible == nextVisible)
            return;

        _preferencesPanel.PreviewViewportUndocked = nextUndocked;
        _preferencesPanel.PreviewViewportVisible = nextVisible;
        _preferencesPanel.SavePreferences();
    }

    private void CaptureCurrentSceneAsSavedState()
    {
        if (!_projectManager.HasProject || _mainViewport == null)
        {
            _projectManager.SetDirty(false);
            return;
        }

        _projectManager.SetDirty(false);
    }

    private void RefreshWindowTitle()
    {
        string title;
        if (_projectManager.HasProject)
        {
            string state = _projectManager.IsDirty ? "*" : "";
            title = $"{_appTitle} - {_projectManager.Manifest.ProjectName}{state}";
        }
        else
        {
            title = Localization.Format("text.window.main.no_project", _appTitle);
        }

        if (string.Equals(title, _lastAppliedWindowTitle, StringComparison.Ordinal))
            return;

        SetWindowTitle(title);
        _lastAppliedWindowTitle = title;
    }

    private bool _keyboardShortcutsArmed;

    private void HandleKeyboardShortcuts()
    {
        if (_worldImporter?.IsOpen == true) return;
        if (_timeline?.IsRetimingKeyframes == true) return;

        // Ignore shortcut keys inherited from the IDE/launcher while the app
        // window is opening. Shortcuts become active after all of them have
        // been observed released for at least one frame.
        if (!_keyboardShortcutsArmed)
        {
            if (Keybinds.AllReleased("highQualityPreview", "shadowDebug", "renderImage", "renderAnimation", "renderingDebug", "metrics"))
                _keyboardShortcutsArmed = true;
            return;
        }

        if (Keybinds.Pressed("metrics"))
        {
            MetricsOverlay.ToggleVisibility();
            return;
        }

        if (Keybinds.Pressed("renderingDebug"))
        {
            ToggleRenderingDebug();
            return;
        }

        if (Keybinds.Pressed("highQualityPreview"))
        {
            if (_cameraViewport?.IsVisible == true)
                _cameraViewport.ToggleHighQualityPreview();
            else
                _mainViewport?.ToggleHighQualityPreview();
            return;
        }

        if (Keybinds.Pressed("shadowDebug"))
        {
            if (_cameraViewport?.DetachedPreviewFocused == true) _cameraViewport.ToggleShadowDebugMode();
            else _mainViewport?.ToggleShadowDebugMode();
            return;
        }

        if (Keybinds.Pressed("renderImage"))
        {
            OpenRenderPopup(Menubar.RenderRequestKind.Image);
            return;
        }

        if (Keybinds.Pressed("renderAnimation"))
        {
            OpenRenderPopup(Menubar.RenderRequestKind.Video);
            return;
        }

        // The focused shader editor owns node edit shortcuts so they never reach scene objects.
        if (_propertiesPanel?.HandleShaderEditorShortcuts() == true)
            return;

        if (Keybinds.Pressed("delete"))
        {
            if (_timeline?.IsWindowHovered == true || _timeline?.HasEditFocus == true)
            {
                _timeline?.DeleteSelectedKeyframes();
            }
            else
            {
                _sceneTree?.DeleteSelectedObjects();
            }
            return;
        }

        if (Keybinds.Pressed("playPause"))
        {
            if (_timeline != null && (_timeline.IsWindowHovered || _timeline.HasEditFocus))
            {
                _timeline.TogglePlayPause();
                return;
            }
        }

        if (Keybinds.Pressed("newProject"))
        {
            OpenNewProjectPopup();
            return;
        }

        if (Keybinds.Pressed("openProject"))
        {
            OpenProjectFromDialog();
            return;
        }

        if (Keybinds.Pressed("duplicate"))
        {
            _sceneTree?.DuplicateSelectedObjects();
            return;
        }

        if (Keybinds.Pressed("undo"))
        {
            PerformUndo();
            return;
        }

        if (Keybinds.Pressed("redo") || Keybinds.Pressed("redoAlternate"))
        {
            PerformRedo();
            return;
        }

        if (Keybinds.Pressed("saveProjectAs"))
        {
            OpenSaveAsPopup();
            return;
        }

        if (Keybinds.Pressed("saveProject"))
            RequestSaveProject();
        else if (Keybinds.Pressed("preferences"))
            _preferencesPanel?.ToggleVisibility();
        else if (Keybinds.Pressed("importAsset"))
            ImportAssetFromDialog();
        else if (Keybinds.Pressed("hide"))
            _sceneTree?.SetSelectedObjectsHidden(true);
        else if (Keybinds.Pressed("show"))
            _sceneTree?.SetSelectedObjectsHidden(false);
        else if (_timeline?.HasEditFocus != true && Keybinds.Pressed("selectAll"))
            _sceneTree?.SelectAllObjects();
    }

    private void ProcessPendingSaveAction()
    {
        if (_pendingSaveAction == PendingSaveAction.None)
            return;

        if (!_pendingSavePrimed)
        {
            _pendingSavePrimed = true;
            _showSavingToast = true;
            return;
        }

        _pendingSavePrimed = false;
        _showSavingToast = false;

        if (_pendingSaveAction == PendingSaveAction.Save)
        {
            _pendingSaveAction = PendingSaveAction.None;
            SaveProjectWithSceneInternal();
        }
    }

    private void RequestSaveProject()
    {
        if (_pendingSaveAction != PendingSaveAction.None)
            return;

        _pendingSaveAction = PendingSaveAction.Save;
        _pendingSavePrimed = false;
    }

    private unsafe void RenderProjectHomeScreen()
    {
        if (!_showProjectHome)
            return;

        ImGuiViewportPtr mainViewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(mainViewport.WorkPos);
        ImGui.SetNextWindowSize(mainViewport.WorkSize);
        ImGui.SetNextWindowViewport(mainViewport.ID);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(28f, 24f) * mainViewport.DpiScale);

        ImGuiWindowFlags flags =
            ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoTitleBar |
            ImGuiWindowFlags.NoCollapse |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoMove;

        ImGui.Begin(Localization.Label("text.common.project_home_screen", "Project Home Screen"), flags);
        ImGui.PopStyleVar(3);

        float scale = UiTheme.Scale;
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        Vector2 splashMin = ImGui.GetCursorScreenPos();
        float homeContentWidth = ImGui.GetContentRegionAvail().X;
        float splashWidth = MathF.Max(0f, MathF.Min(homeContentWidth, 640f * scale));
        Vector2 splashSize = new Vector2(splashWidth, splashWidth * 9f / 16f);
        Vector2 splashMax = splashMin + splashSize;
        uint splashTexture = GetThumbnailTexture(SplashImagePath);

        if (splashTexture != 0)
        {
            Vector2 splashUvMin = Vector2.Zero;
            Vector2 splashUvMax = Vector2.One;
            if (_thumbnailDimensions.TryGetValue(SplashImagePath, out Vector2 splashImageDimensions))
                CalculateCenteredImageUv(splashImageDimensions, splashSize, out splashUvMin, out splashUvMax);

            drawList.AddImageRounded(
                new ImTextureRef(texId: (ulong)splashTexture),
                splashMin,
                splashMax,
                splashUvMin,
                splashUvMax,
                0xFFFFFFFF,
                18f * scale,
                ImDrawFlags.RoundCornersAll);
            ImGui.Dummy(splashSize);
        }
        else
        {
            drawList.AddRectFilled(splashMin, splashMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.16f, 0.18f, 0.22f, 1f)), 18f * scale);
            ImGui.Dummy(splashSize);
        }

        drawList.AddRect(splashMin, splashMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.34f, 0.40f, 0.48f, 1f)), 18f * scale, ImDrawFlags.RoundCornersAll, 2f * scale);
        Vector2 titlePos = splashMin + new Vector2(24f, 24f) * scale;
        string titleText = Localization.T("text.window.main.mine_imator_simply_remade");
        Vector2 titleSize = ImGui.CalcTextSize(titleText);
        Vector2 titlePanelMin = titlePos - new Vector2(10f, 6f) * scale;
        Vector2 titlePanelMax = titlePos + titleSize + new Vector2(10f, 6f) * scale;
        uint labelPanelColor = ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.06f, 0.08f, 0.68f));
        drawList.AddRectFilled(titlePanelMin, titlePanelMax, labelPanelColor, 8f * scale);

        drawList.AddText(
            titlePos,
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.92f, 0.95f, 0.98f, 1f)),
            titleText);

        string splashPreview = _homeSplashPlainText == "Splash Screen Placeholder" ? Localization.T("text.window.main.splash_screen_placeholder") : _homeSplashPlainText;
        Vector2 splashTextPos = splashMin + new Vector2(24f, 56f) * scale;
        Vector2 splashTextClipMax = new Vector2(splashMin.X + homeContentWidth, splashMax.Y) - new Vector2(10f, 10f) * scale;
        float splashTextMaxWidth = splashTextClipMax.X - splashTextPos.X;
        float splashTextMaxHeight = splashTextClipMax.Y - splashTextPos.Y;
        IReadOnlyList<SplashTextSegment> splashSegments = _homeSplashPlainText == "Splash Screen Placeholder" || _homeSplashSegments.Count == 0
            ? new[] { new SplashTextSegment(splashPreview, false, false) }
            : _homeSplashSegments;
        List<List<SplashTextSegment>> splashLines = LayoutHomeSplashText(
            splashSegments,
            splashTextMaxWidth,
            splashTextMaxHeight,
            out Vector2 splashTextSize);

        if (splashTextSize.X > 0f && splashTextSize.Y > 0f)
        {
            Vector2 splashPanelMin = splashTextPos - new Vector2(10f, 5f) * scale;
            Vector2 splashPanelMax = splashTextPos + splashTextSize + new Vector2(10f, 5f) * scale;
            drawList.AddRectFilled(splashPanelMin, splashPanelMax, labelPanelColor, 8f * scale);
            drawList.PushClipRect(splashTextPos, splashTextClipMax, true);
            DrawHomeSplashText(
                drawList,
                splashLines,
                splashTextPos,
                ImGui.ColorConvertFloat4ToU32(new Vector4(0.70f, 0.75f, 0.82f, 1f)));
            drawList.PopClipRect();
        }

        UiText.Disabled(Localization.Format("text.window.main.splash_art_credits", _homeSplashCreditText == "(unassigned)" ? Localization.T("text.window.main.unassigned") : _homeSplashCreditText));
        ImGui.Spacing();

        float leftWidth = MathF.Min(320f * scale, ImGui.GetContentRegionAvail().X * 0.34f);
        float recentWidth = ImGui.GetContentRegionAvail().X - leftWidth - ImGui.GetStyle().ItemSpacing.X;
        float bodyHeight = MathF.Max(260f * scale, ImGui.GetContentRegionAvail().Y - 8f * scale);

        ImGui.BeginChild("##projectActions", new Vector2(leftWidth, bodyHeight), ImGuiChildFlags.Borders);
        ImGui.TextUnformatted(Localization.T("text.common.projects"));
        ImGui.Separator();
        UiText.Wrapped(Localization.T("text.window.main.create_a_fresh_project_load_an_existing_one_or_reopen_something_recent"));
        ImGui.Spacing();

        if (ImGui.Button(Localization.Label("text.common.new_project", "New Project"), new Vector2(-1, 36f * scale)))
            OpenNewProjectPopup();
        if (ImGui.Button(Localization.Label("text.window.main.load_project", "Load Project"), new Vector2(-1, 36f * scale)))
            OpenProjectFromDialog();

        ImGui.Spacing();
        if (_projectManager.HasProject)
        {
            UiText.Disabled(Localization.T("text.window.main.current_project"));
            UiText.Wrapped(_projectManager.Manifest.ProjectName);
            UiText.Wrapped(_projectManager.ProjectFilePath);
        }
        else
        {
            UiText.Disabled(Localization.T("text.window.main.no_project_currently_open"));
        }
        ImGui.EndChild();
        ImGui.SameLine();

        ImGui.BeginChild("##recentProjects", new Vector2(recentWidth, bodyHeight), ImGuiChildFlags.Borders);
        ImGui.TextUnformatted(Localization.T("text.window.main.recent_projects"));
        ImGui.SameLine();
        UiText.Disabled(Localization.T("text.window.main.max_100"));
        ImGui.Separator();

        var recents = _projectManager.GetRecentProjects();
        if (recents.Count == 0)
        {
            UiText.Disabled(Localization.T("text.window.main.no_recent_projects_yet"));
        }
        else
        {
            float cardWidth = 210f * scale;
            float thumbHeight = 96f * scale;
            float spacing = ImGui.GetStyle().ItemSpacing.X;
            int columns = Math.Max(1, (int)((recentWidth - 24f * scale) / (cardWidth + spacing)));

            for (int i = 0; i < recents.Count; i++)
            {
                RecentProjectEntry recent = recents[i];
                ImGui.BeginChild($"##recentCard{i}", new Vector2(cardWidth, 0), ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY);
                ImDrawListPtr cardDrawList = ImGui.GetWindowDrawList();

                Vector2 thumbMin = ImGui.GetCursorScreenPos();
                Vector2 thumbSize = new Vector2(ImGui.GetContentRegionAvail().X, thumbHeight);
                Vector2 thumbMax = thumbMin + thumbSize;
                cardDrawList.AddRectFilled(thumbMin, thumbMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.19f, 0.20f, 0.24f, 1f)), 10f);
                cardDrawList.AddRect(thumbMin, thumbMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.36f, 0.40f, 0.45f, 1f)), 10f, ImDrawFlags.RoundCornersAll, 1.5f);

                uint thumbnailTexture = GetThumbnailTexture(recent.ThumbnailPath);
                if (thumbnailTexture != 0)
                {
                    ImGui.Image(new ImTextureRef(texId: (ulong)thumbnailTexture), thumbSize, Vector2.Zero, Vector2.One);
                }
                else
                {
                    cardDrawList.AddText(thumbMin + new Vector2(18f, 36f) * scale, ImGui.ColorConvertFloat4ToU32(new Vector4(0.82f, 0.84f, 0.88f, 1f)), Localization.T("text.window.main.thumbnail_placeholder"));
                    ImGui.Dummy(thumbSize);
                }

                UiText.Wrapped(recent.ProjectName);
                UiText.Disabled(Path.GetFileName(recent.ProjectFilePath));
                UiText.Disabled(recent.LastOpenedUtc);

                bool exists = File.Exists(recent.ProjectFilePath);
                if (!exists)
                    ImGui.BeginDisabled();
                if (ImGui.Button(Localization.Label("text.window.main.open", "Open"), new Vector2(-1, 28f * scale)))
                    OpenRecentProject(recent.ProjectFilePath);
                if (!exists)
                    ImGui.EndDisabled();

                if (ImGui.Button(Localization.Label("text.window.main.remove_from_recent", "Remove From Recent"), new Vector2(-1, 24f * scale)))
                {
                    _projectManager.RemoveRecentProject(recent.ProjectFilePath);
                    ImGui.EndChild();
                    if ((i + 1) % columns != 0)
                        ImGui.SameLine();
                    continue;
                }

                if (!exists)
                {
                    UiText.Colored(new Vector4(0.92f, 0.55f, 0.42f, 1f), Localization.T("text.window.main.missing_from_disk"));
                }

                ImGui.EndChild();
                if ((i + 1) % columns != 0)
                    ImGui.SameLine();
            }
        }

        ImGui.EndChild();
        ImGui.End();
    }

    private void RenderProjectDialogs()
    {
        if (_openProjectDialogPopup)
        {
            _openProjectDialogPopup = false;
            ImGui.OpenPopup(Localization.DisplayLabel(GetProjectDialogTitle()));
        }

        if (_openAboutPopup)
        {
            _openAboutPopup = false;
            ImGui.OpenPopup(Localization.Label("text.window.main.about_mine_imator_nuxi_build", "About Mine Imator Nuxi Build"));
        }

        SetNextModalToMainViewport();
        bool popupOpen = true;
        string popupTitle = _projectDialogMode == ProjectDialogMode.SaveAs ? Localization.Label("text.window.main.save_project_as", "Save Project As") : Localization.Label("text.common.new_project", "New Project");
        if (ImGui.BeginPopupModal(popupTitle, ref popupOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted(_projectDialogMode == ProjectDialogMode.SaveAs ? Localization.T("text.window.main.project_name_copy") : Localization.T("text.window.main.project_name"));
            ImGui.SetNextItemWidth(320f * UiTheme.Scale);
            ImGui.InputText("##newProjectName", ref _newProjectNameBuffer, 128);

            string actionLabel = _projectDialogMode == ProjectDialogMode.SaveAs ? Localization.Label("text.window.main.save_copy", "Save Copy") : Localization.Label("text.window.main.create", "Create");
            if (ImGui.Button(actionLabel, new Vector2(120 * UiTheme.Scale, 0)))
            {
                string name = string.IsNullOrWhiteSpace(_newProjectNameBuffer) ? "Untitled Project" : _newProjectNameBuffer.Trim();
                if (ExecuteProjectDialogAction(name))
                    ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.common.cancel", "Cancel"), new Vector2(120 * UiTheme.Scale, 0)))
                ImGui.CloseCurrentPopup();

            ImGui.EndPopup();
        }

        RenderAboutPopup();
        RenderUpdatePopup();

        RenderRenderPopup();
    }

    private void OpenAboutPopup()
    {
        _openAboutPopup = true;
    }

    private void OpenUpdatePopup()
    {
        _openUpdatePopup = true;
        
        // Start checking for updates if not already in progress
        if (!_updateCheckInProgress && _updateCheckTask == null)
        {
            _updateCheckInProgress = true;
            _lastUpdateCheckResult = null;
            _updateCheckTask = Task.Run(async () =>
            {
                try
                {
                    _lastUpdateCheckResult = await UpdateChecker.CheckForUpdatesAsync();
                }
                catch (Exception ex)
                {
                    _lastUpdateCheckResult = new UpdateChecker.UpdateCheckResult
                    {
                        Success = false,
                        Message = Localization.Format("text.common.error", ex.Message)
                    };
                }
                finally
                {
                    _updateCheckInProgress = false;
                }
            });
        }
    }

    private static string ResolveAppVersion()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
            return informational!;

        string? fileVersion = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        if (!string.IsNullOrWhiteSpace(fileVersion))
            return fileVersion!;

        return assembly.GetName().Version?.ToString() ?? Localization.T("text.common.unknown");
    }

    private void RenderAboutPopup()
    {
        SetNextModalToMainViewport();
        bool popupOpen = true;
        if (!ImGui.BeginPopupModal(Localization.Label("text.window.main.about_mine_imator_nuxi_build", "About Mine Imator Nuxi Build"), ref popupOpen, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.TextUnformatted(Localization.T("text.window.main.mine_imator_nuxi_build"));
        UiText.Disabled(Localization.Format("text.window.main.version", _aboutVersion));
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextUnformatted(Localization.T("text.window.main.credits"));

        if (ImGui.BeginChild("##aboutCredits", new Vector2(720f, 300f) * UiTheme.Scale, ImGuiChildFlags.Borders))
        {
            UiText.Wrapped(Localization.T("text.window.main.mine_imator_david_andrei"));
            UiText.Wrapped(Localization.T("text.window.main.mine_imator_development_david_nimi_marvin_mbanders"));
            UiText.Wrapped(Localization.T("text.window.main.mine_imator_beta_testing_9redwoods_anxiouscynic_hozq_jossamations_rollo"));
            UiText.Wrapped(Localization.T("text.window.main.mine_imator_branding_voxy"));
            ImGui.Spacing();
            UiText.Wrapped(Localization.T("text.window.main.nuxi_project_management_frosty_boi_ashfx"));
            UiText.Wrapped(Localization.T("text.window.main.nuxi_development_frosty_boi_zandar_github_contributors"));
            UiText.Wrapped(Localization.T("text.window.main.nuxi_beta_testing_ashfx_pikan_evelyn_lolin"));
            UiText.Wrapped(Localization.T("text.window.main.nuxi_branding_ashfx"));
        }
        ImGui.EndChild();

        ImGui.Spacing();
        if (ImGui.Button(Localization.Label("text.window.main.donate_ko_fi", "Donate (Ko-fi)"), new Vector2(150f * UiTheme.Scale, 0f)))
            OpenDonateLink();

        ImGui.SameLine();
        if (ImGui.Button(Localization.Label("text.window.main.join_discord", "Join Discord"), new Vector2(150f * UiTheme.Scale, 0f)))
            OpenDiscordLink();

        ImGui.SameLine();
        if (ImGui.Button(Localization.Label("text.window.main.close", "Close"), new Vector2(120f * UiTheme.Scale, 0f)))
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void RenderUpdatePopup()
    {
        if (!_openUpdatePopup)
            return;

        SetNextModalToMainViewport();
        bool isOpen = true;
        if (!ImGui.BeginPopupModal(Localization.Label("text.common.check_for_updates", "Check for Updates"), ref isOpen, ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (!isOpen) _openUpdatePopup = false;
            return;
        }

        if (_updateCheckInProgress || _updateCheckTask != null && !_updateCheckTask.IsCompleted)
        {
            ImGui.TextUnformatted(Localization.T("text.window.main.checking_for_updates"));
            // Simple loading animation using text
            var spinnerChars = new[] { "|", "/", "—", "\\" };
            var frame = (int)((DateTime.UtcNow.Ticks / 100000000) % 4);
            UiText.Disabled(spinnerChars[frame]);
        }
        else if (_lastUpdateCheckResult != null)
        {
            if (!_lastUpdateCheckResult.Success)
            {
                UiText.Colored(new Vector4(1, 0.5f, 0.5f, 1), Localization.T("text.window.main.check_failed"));
                UiText.Wrapped(_lastUpdateCheckResult.Message == null ? Localization.T("text.window.main.unknown_error") : Localization.DisplayText(_lastUpdateCheckResult.Message));
            }
            else if (_lastUpdateCheckResult.UpdateAvailable)
            {
                UiText.Colored(new Vector4(0.5f, 1f, 0.5f, 1), Localization.T("text.window.main.update_available"));
                ImGui.TextUnformatted(Localization.Format("text.window.main.current_version", UpdateChecker.GetCurrentVersion()));
                ImGui.TextUnformatted(Localization.Format("text.window.main.available_version", _lastUpdateCheckResult.AvailableVersion));
                ImGui.Spacing();
                
                if (!string.IsNullOrWhiteSpace(_lastUpdateCheckResult.AvailableVersionName))
                {
                    UiText.Disabled(Localization.T("text.window.main.release_name"));
                    UiText.Wrapped(_lastUpdateCheckResult.AvailableVersionName);
                    ImGui.Spacing();
                }

                if (!string.IsNullOrWhiteSpace(_lastUpdateCheckResult.ChangeLog))
                {
                    UiText.Disabled(Localization.T("text.window.main.changelog"));
                    if (ImGui.BeginChild("##updateChangelog", new Vector2(600f, 200f) * UiTheme.Scale, ImGuiChildFlags.Borders))
                    {
                        UiText.Wrapped(_lastUpdateCheckResult.ChangeLog);
                        ImGui.EndChild();
                    }
                    ImGui.Spacing();
                }

                if (_updateDownloadInProgress || _updateDownloadTask != null && !_updateDownloadTask.IsCompleted)
                {
                    ImGui.ProgressBar(_updateDownloadProgress, new Vector2(-1, 0), $"{(_updateDownloadProgress * 100):F1}%");
                    UiText.Wrapped(Localization.DisplayText(_updateDownloadStatus));
                }
                else
                {
                    if (ImGui.Button(Localization.Label("text.window.main.install_update", "Install Update"), new Vector2(150 * UiTheme.Scale, 0)))
                    {
                        if (!string.IsNullOrWhiteSpace(_lastUpdateCheckResult.DownloadUrl))
                        {
                            _updateDownloadInProgress = true;
                            _updateDownloadProgress = 0;
                            _updateDownloadStatus = Localization.T("text.window.main.installing_update");
                            _updateDownloadTask = Task.Run(async () =>
                            {
                                try
                                {
                                    var (success, message, needsRestart) = await UpdateChecker.InstallUpdateWhileRunningAsync(
                                        _lastUpdateCheckResult.DownloadUrl,
                                        (downloaded, total) =>
                                        {
                                            _updateDownloadProgress = total > 0 ? (float)downloaded / total : 0;
                                            _updateDownloadStatus = Localization.Format("text.window.main.progress_2", FormatBytes(downloaded), FormatBytes(total));
                                        });

                                    _updateDownloadStatus = success switch
                                    {
                                        true when needsRestart => message,
                                        true => Localization.Format("text.window.main.success", message),
                                        _ => Localization.Format("text.common.error", message)
                                    };
                                }
                                catch (Exception ex)
                                {
                                    _updateDownloadStatus = Localization.Format("text.common.error", ex.Message);
                                }
                                finally
                                {
                                    _updateDownloadInProgress = false;
                                }
                            });
                        }
                    }

                    ImGui.SameLine();
                    if (ImGui.Button(Localization.Label("text.window.main.visit_release", "Visit Release"), new Vector2(120 * UiTheme.Scale, 0)))
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = "https://github.com/Team-Remade/MineImatorNuxiBuild/releases",
                                UseShellExecute = true
                            });
                        }
                        catch { }
                    }
                }
            }
            else
            {
                UiText.Colored(new Vector4(0.5f, 1f, 0.5f, 1), Localization.T("text.window.main.up_to_date"));
                ImGui.TextUnformatted(Localization.Format("text.window.main.you_are_running_the_latest_version", UpdateChecker.GetCurrentVersion()));
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (ImGui.Button(Localization.Label("text.window.main.close", "Close"), new Vector2(120 * UiTheme.Scale, 0)))
        {
            ImGui.CloseCurrentPopup();
            _openUpdatePopup = false;
        }

        ImGui.EndPopup();
    }

    private static string FormatBytes(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB" };
        double len = bytes;
        int order = 0;
        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len = len / 1024;
        }
        return $"{len:0.##} {sizes[order]}";
    }

    private static void OpenDonateLink()
    {
        const string donateUrl = "https://ko-fi.com/forestw";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = donateUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch failures and keep the editor responsive.
        }
    }

    private static void OpenDiscordLink()
    {
        const string discordInviteUrl = "https://discord.gg/eswvppFuAD";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = discordInviteUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch failures and keep the editor responsive.
        }
    }

    private static void OpenForumsLink()
    {
        const string forumsUrl = "https://www.mineimatorforums.com/";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = forumsUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch failures and keep the editor responsive.
        }
    }

    private static void OpenIssuesLink()
    {
        const string issuesUrl = "https://github.com/Team-Remade/MineImatorNuxiBuild/issues";
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = issuesUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch failures and keep the editor responsive.
        }
    }

    private void OpenRenderPopup(Menubar.RenderRequestKind kind)
    {
        _renderPopupMode = kind == Menubar.RenderRequestKind.Video ? RenderMode.Video : RenderMode.Image;

        if (_propertiesPanel != null)
        {
            _renderPopupWidth = _propertiesPanel.GetResolutionWidth();
            _renderPopupHeight = _propertiesPanel.GetResolutionHeight();
            _renderPopupFramerate = _propertiesPanel.GetFramerate();

            _renderPopupMode = string.Equals(_propertiesPanel.GetRenderMode(), "video", StringComparison.OrdinalIgnoreCase)
                ? RenderMode.Video
                : _renderPopupMode;
            _renderPopupImageFormat = _propertiesPanel.GetRenderImageFormat();
            _renderPopupVideoFormat = _propertiesPanel.GetRenderVideoFormat();
            _renderPopupBitrateKbps = _propertiesPanel.GetRenderVideoBitrateKbps();
            _renderPopupPreset = _propertiesPanel.GetRenderResolutionPreset();
            _renderPopupShowHiddenObjects = _propertiesPanel.GetRenderShowHiddenObjects();
        }

        _renderPopupAnimationPoseAcknowledged = false;
        if (_renderPopupMode == RenderMode.Image && _timeline?.IsPlaying == true)
            _timeline.TogglePlayPause();
        _openRenderPopup = true;
    }

    private void RenderRenderPopup()
    {
        if (_openRenderPopup)
        {
            _openRenderPopup = false;
            ImGui.OpenPopup(Localization.Label("text.common.render_output", "Render Output"));
        }

        if (_renderJobActive)
            ImGui.OpenPopup(Localization.Label("text.common.render_output", "Render Output"));

        SetNextModalToMainViewport();
        bool popupOpen = true;
        if (!ImGui.BeginPopupModal(Localization.Label("text.common.render_output", "Render Output"), ref popupOpen, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        if (_closeRenderPopupRequested)
        {
            _closeRenderPopupRequested = false;
            _renderJobFinished = false;
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        if (_renderJobActive || _renderJobFinished)
            RenderRenderProgressSection();

        bool settingsChanged = false;
        bool controlsDisabled = _renderJobActive;
        if (controlsDisabled)
            ImGui.BeginDisabled();

        string modeLabel = _renderPopupMode == RenderMode.Video ? Localization.T("text.window.main.video") : Localization.T("text.common.image");
        if (ImGui.BeginCombo(Localization.Label("text.window.main.output_type", "Output Type"), modeLabel))
        {
            bool imageSelected = _renderPopupMode == RenderMode.Image;
            if (ImGui.Selectable(Localization.Label("text.common.image", "Image"), imageSelected))
            {
                _renderPopupMode = RenderMode.Image;
                _renderPopupAnimationPoseAcknowledged = false;
                if (_timeline?.IsPlaying == true)
                    _timeline.TogglePlayPause();
                settingsChanged = true;
            }

            bool videoSelected = _renderPopupMode == RenderMode.Video;
            if (ImGui.Selectable(Localization.Label("text.window.main.video", "Video"), videoSelected))
            {
                _renderPopupMode = RenderMode.Video;
                _renderPopupAnimationPoseAcknowledged = false;
                settingsChanged = true;
            }

            ImGui.EndCombo();
        }

        string selectedPresetLabel = _renderPopupPreset == "Custom" ? Localization.T("text.common.custom") : Localization.DisplayText(_renderPopupPreset);
        if (ImGui.BeginCombo(Localization.Label("text.window.main.resolution_preset", "Resolution Preset"), selectedPresetLabel))
        {
            foreach (var preset in PropertiesPanel.ResolutionPresets)
            {
                bool selected = string.Equals(_renderPopupPreset, preset.Name, StringComparison.OrdinalIgnoreCase);
                if (ImGui.Selectable(Localization.DisplayLabel(preset.Name), selected))
                {
                    _renderPopupPreset = preset.Name;
                    _renderPopupWidth = preset.Width;
                    _renderPopupHeight = preset.Height;
                    settingsChanged = true;
                }
            }

            bool customSelected = string.Equals(_renderPopupPreset, "Custom", StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable(Localization.Label("text.common.custom", "Custom"), customSelected))
            {
                _renderPopupPreset = "Custom";
                settingsChanged = true;
            }

            ImGui.EndCombo();
        }

        int width = Math.Max(1, _renderPopupWidth);
        int height = Math.Max(1, _renderPopupHeight);
        ImGui.SetNextItemWidth(120f * UiTheme.Scale);
        if (ImGui.GetIO().WantTextInput)
        {
            string widthBuffer = width.ToString(CultureInfo.InvariantCulture);
            if (ImGui.InputText(Localization.Label("text.common.width", "Width"), ref widthBuffer, 16, ImGuiInputTextFlags.CharsDecimal))
            {
                widthBuffer = Timeline.SanitizeIntegerText(widthBuffer);
                if (int.TryParse(widthBuffer, NumberStyles.Integer | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedWidth))
                {
                    _renderPopupWidth = Math.Max(1, parsedWidth);
                    _renderPopupPreset = "Custom";
                    settingsChanged = true;
                }
            }
        }
        else if (ImGui.DragInt(Localization.Label("text.common.width", "Width"), ref width, 1f, 1, 100000, "%d", ImGuiSliderFlags.AlwaysClamp))
        {
            _renderPopupWidth = Math.Max(1, width);
            _renderPopupPreset = "Custom";
            settingsChanged = true;
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(120f * UiTheme.Scale);
        if (ImGui.GetIO().WantTextInput)
        {
            string heightBuffer = height.ToString(CultureInfo.InvariantCulture);
            if (ImGui.InputText(Localization.Label("text.common.height", "Height"), ref heightBuffer, 16, ImGuiInputTextFlags.CharsDecimal))
            {
                heightBuffer = Timeline.SanitizeIntegerText(heightBuffer);
                if (int.TryParse(heightBuffer, NumberStyles.Integer | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedHeight))
                {
                    _renderPopupHeight = Math.Max(1, parsedHeight);
                    _renderPopupPreset = "Custom";
                    settingsChanged = true;
                }
            }
        }
        else if (ImGui.DragInt(Localization.Label("text.common.height", "Height"), ref height, 1f, 1, 100000, "%d", ImGuiSliderFlags.AlwaysClamp))
        {
            _renderPopupHeight = Math.Max(1, height);
            _renderPopupPreset = "Custom";
            settingsChanged = true;
        }

        bool highQuality = _renderPopupHighQuality;
        if (ImGui.Checkbox(Localization.Label("text.window.main.render_high_quality", "Render high quality"), ref highQuality))
            _renderPopupHighQuality = highQuality;

        UiText.Disabled(_renderPopupHighQuality
            ? Localization.T("text.window.main.rendered_mode_exports_include_lighting_and_shadows")
            : Localization.T("text.window.main.unrendered_mode_exports_keep_the_current_fast_viewport_setup"));

        if (ImGui.Checkbox(Localization.Label("text.window.main.show_hidden_objects", "Show hidden objects"), ref _renderPopupShowHiddenObjects))
            settingsChanged = true;
        if (ImGui.IsItemHovered())
            UiText.Tooltip(Localization.T("text.window.main.show_hidden_objects_tooltip"));

        bool transparentBackground = _propertiesPanel?.TransparentBackground == true;
        if (transparentBackground)
        {
            if (_renderPopupImageFormat == "jpg")
            {
                _renderPopupImageFormat = "png";
                settingsChanged = true;
            }
            if (_renderPopupVideoFormat is not ("mov" or "png"))
            {
                _renderPopupVideoFormat = "mov";
                settingsChanged = true;
            }
        }

        if (_renderPopupMode == RenderMode.Image)
        {
            string formatLabel = _renderPopupImageFormat.ToUpperInvariant();
            if (ImGui.BeginCombo(Localization.Label("text.window.main.file_format", "File Format"), Localization.DisplayText(formatLabel)))
            {
                foreach (string candidate in new[] { "png", "jpg", "webp" })
                {
                    if (transparentBackground && candidate == "jpg")
                        continue;
                    bool selected = string.Equals(_renderPopupImageFormat, candidate, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(Localization.DisplayLabel(candidate.ToUpperInvariant()), selected))
                    {
                        _renderPopupImageFormat = candidate;
                        settingsChanged = true;
                    }
                }

                ImGui.EndCombo();
            }
        }
        else
        {
            string formatLabel = _renderPopupVideoFormat == "png"
                ? Localization.T("text.window.main.png_sequence")
                : Localization.DisplayText(_renderPopupVideoFormat.ToUpperInvariant());
            if (ImGui.BeginCombo(Localization.Label("text.window.main.file_format", "File Format"), formatLabel))
            {
                foreach (string candidate in new[] { "mp4", "webm", "mov", "png" })
                {
                    if (transparentBackground && candidate is not ("mov" or "png"))
                        continue;
                    bool selected = string.Equals(_renderPopupVideoFormat, candidate, StringComparison.OrdinalIgnoreCase);
                    string candidateLabel = candidate == "png"
                        ? Localization.Label("text.window.main.png_sequence", "PNG Sequence")
                        : Localization.DisplayLabel(candidate.ToUpperInvariant());
                    if (ImGui.Selectable(candidateLabel, selected))
                    {
                        _renderPopupVideoFormat = candidate;
                        settingsChanged = true;
                    }
                }

                ImGui.EndCombo();
            }

            string fpsLabel = Localization.Format("text.window.main.fps", _renderPopupFramerate);
            if (ImGui.BeginCombo(Localization.Label("text.window.main.framerate", "Framerate"), fpsLabel))
            {
                foreach (int fps in RenderFramerateOptions)
                {
                    bool selected = _renderPopupFramerate == fps;
                    if (ImGui.Selectable(Localization.ComposeLabel(Localization.Format("text.window.main.fps", fps), $"{fps} fps"), selected))
                    {
                        _renderPopupFramerate = fps;
                        settingsChanged = true;
                    }
                }

                ImGui.EndCombo();
            }

            ImGui.BeginDisabled(_renderPopupVideoFormat is "png" or "mov");
            string bitrateLabel = Localization.Format("text.window.main.kbps", _renderPopupBitrateKbps);
            if (ImGui.BeginCombo(Localization.Label("text.window.main.bitrate", "Bitrate"), bitrateLabel))
            {
                foreach (int bitrate in RenderBitrateOptionsKbps)
                {
                    bool selected = _renderPopupBitrateKbps == bitrate;
                    if (ImGui.Selectable(Localization.ComposeLabel(Localization.Format("text.window.main.kbps", bitrate), $"{bitrate} kbps"), selected))
                    {
                        _renderPopupBitrateKbps = bitrate;
                        settingsChanged = true;
                    }
                }

                ImGui.EndCombo();
            }
            ImGui.EndDisabled();

            if (_renderPopupVideoFormat == "png")
            {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 360f * UiTheme.Scale);
                UiText.Disabled(Localization.T("text.window.main.png_sequence_hint"));
                ImGui.PopTextWrapPos();
            }
        }

        if (settingsChanged)
            ApplyRenderPopupToProjectSettings();

        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 360f * UiTheme.Scale);
        if (_renderPopupMode == RenderMode.Image)
        {
            UiText.Wrapped(Localization.T("text.window.main.image_render_current_pose_hint"));
        }
        else
        {
            UiText.Wrapped(Localization.T("text.window.main.animation_render_pose_warning"));
            ImGui.BeginDisabled(_timeline == null);
            if (ImGui.Button(Localization.Label("text.panel.timeline.key_changed_properties", "Key Changed Properties")))
                _timeline?.KeyChangedPropertiesAtCurrentFrame();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered())
                UiText.Tooltip(Localization.T("text.panel.timeline.key_changed_properties_hint"));
            ImGui.Checkbox(Localization.Label("text.window.main.animation_render_pose_acknowledgement", "I understand that unkeyed pose values may be lost."), ref _renderPopupAnimationPoseAcknowledged);
        }
        ImGui.PopTextWrapPos();

        ImGui.BeginDisabled(_renderPopupMode == RenderMode.Video && !_renderPopupAnimationPoseAcknowledged);
        if (ImGui.Button(Localization.Label("text.window.main.start_render", "Start Render"), new Vector2(140 * UiTheme.Scale, 0)))
        {
            StartRenderJob();
        }
        ImGui.EndDisabled();

        if (controlsDisabled)
            ImGui.EndDisabled();

        ImGui.SameLine();
        if (_renderJobActive)
        {
            if (ImGui.Button(Localization.Label("text.window.main.abort", "Abort"), new Vector2(120 * UiTheme.Scale, 0)))
                CancelRenderJob(Localization.T("text.window.main.render_canceled"));
        }
        else
        {
            if (ImGui.Button(_renderJobFinished ? Localization.Label("text.window.main.close", "Close") : Localization.Label("text.common.cancel", "Cancel"), new Vector2(120 * UiTheme.Scale, 0)))
            {
                _renderJobFinished = false;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    private void AdvanceResourcePackImportJob()
    {
        if (!_resourcePackImportActive)
            return;

        try
        {
            switch (_resourcePackImportStage)
            {
                case ResourcePackImportStage.CopyPack:
                    _resourcePackImportStatus = Localization.T("text.window.main.copying_resource_pack_into_project");
                    _resourcePackImportDetail = Path.GetFileName(_resourcePackImportSourcePath);
                    _resourcePackImportProgress = 0.08f;
                    _resourcePackImportedPath = _projectManager.ImportResourcePack(_resourcePackImportSourcePath);
                    _resourcePackImportProgress = 0.20f;
                    _resourcePackImportStage = ResourcePackImportStage.ReloadBlocks;
                    break;

                case ResourcePackImportStage.ReloadBlocks:
                    _resourcePackImportStatus = Localization.T("text.window.main.reloading_block_registry");
                    BlockRegistry.Initialize((value, detail) =>
                    {
                        _resourcePackImportProgress = 0.20f + value * 0.22f;
                        _resourcePackImportDetail = detail;
                    });
                    _resourcePackImportProgress = 0.42f;
                    _resourcePackImportStage = ResourcePackImportStage.ReloadTerrain;
                    break;

                case ResourcePackImportStage.ReloadTerrain:
                    _resourcePackImportStatus = Localization.T("text.window.main.reloading_terrain_textures");
                    TerrainAtlas.LoadAdditionalResourcePacks(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        MinecraftDataLoader.GetResourcePackId(Path.GetFileName(_resourcePackImportedPath))
                    });
                    _resourcePackImportProgress = 0.70f;
                    _resourcePackImportStage = ResourcePackImportStage.ReloadItems;
                    break;

                case ResourcePackImportStage.ReloadItems:
                    _resourcePackImportStatus = Localization.T("text.window.main.reloading_item_textures");
                    ItemsAtlas.LoadAdditionalResourcePacks(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        MinecraftDataLoader.GetResourcePackId(Path.GetFileName(_resourcePackImportedPath))
                    });
                    _resourcePackImportProgress = 0.94f;
                    _resourcePackImportStage = ResourcePackImportStage.RefreshUi;
                    break;

                case ResourcePackImportStage.RefreshUi:
                    _resourcePackImportStatus = Localization.T("text.window.main.refreshing_spawn_menu_options");
                    _resourcePackImportDetail = Localization.T("text.window.main.syncing_source_selectors");
                    CtmAtlas.Initialize(GL);
                    _spawnMenu?.RefreshExternalAssetOptions();
                    _resourcePackImportProgress = 1f;
                    _resourcePackImportStage = ResourcePackImportStage.Complete;
                    break;

                case ResourcePackImportStage.Complete:
                    _resourcePackImportActive = false;
                    _resourcePackImportFinished = true;
                    _resourcePackImportStatus = Localization.T("text.window.main.resource_pack_imported_successfully");
                    _resourcePackImportDetail = Path.GetFileName(_resourcePackImportedPath);
                    _resourcePackImportError = "";
                    ShowSuccessToast(Localization.Format("text.window.main.imported_resource_pack", Path.GetFileName(_resourcePackImportedPath)));
                    break;
            }
        }
        catch (Exception ex)
        {
            _resourcePackImportActive = false;
            _resourcePackImportFinished = true;
            _resourcePackImportError = ex.Message;
            _resourcePackImportStatus = Localization.T("text.window.main.resource_pack_import_failed");
            _resourcePackImportDetail = ex.Message;
            ShowErrorToast(Localization.Format("text.window.main.resource_pack_import_failed_2", ex.Message));
        }
    }

    private void RenderResourcePackImportPopup()
    {
        if (_openResourcePackImportPopup)
        {
            _openResourcePackImportPopup = false;
            ImGui.OpenPopup(Localization.Label("text.common.import_resource_pack", "Import Resource Pack"));
        }

        if (_resourcePackImportActive || _resourcePackImportFinished)
            ImGui.OpenPopup(Localization.Label("text.common.import_resource_pack", "Import Resource Pack"));

        SetNextModalToMainViewport();
        bool popupOpen = true;
        if (!ImGui.BeginPopupModal(Localization.Label("text.common.import_resource_pack", "Import Resource Pack"), ref popupOpen, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        float clampedProgress = Math.Clamp(_resourcePackImportProgress, 0f, 1f);
        ImGui.TextUnformatted(_resourcePackImportStatus);
        ImGui.ProgressBar(clampedProgress, new Vector2(360f * UiTheme.Scale, 0f), $"{clampedProgress * 100f:0.0}%");

        if (!string.IsNullOrWhiteSpace(_resourcePackImportDetail))
        {
            ImGui.Spacing();
            UiText.Wrapped(_resourcePackImportDetail);
        }

        ImGui.Spacing();
        if (_resourcePackImportActive)
        {
            UiText.Disabled(Localization.T("text.window.main.please_wait_while_assets_are_reloaded"));
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(_resourcePackImportError))
                UiText.Colored(new Vector4(0.92f, 0.38f, 0.38f, 1f), _resourcePackImportError);

            if (ImGui.Button(Localization.Label("text.window.main.close", "Close"), new Vector2(120f * UiTheme.Scale, 0f)))
            {
                _resourcePackImportFinished = false;
                _resourcePackImportStage = ResourcePackImportStage.None;
                _resourcePackImportSourcePath = "";
                _resourcePackImportedPath = "";
                _resourcePackImportStatus = "";
                _resourcePackImportDetail = "";
                _resourcePackImportError = "";
                _resourcePackImportProgress = 0f;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndPopup();
    }

    private unsafe void RenderRenderProgressSection()
    {
        float sampleProgress = _renderJobSampleTotal <= 0
            ? 0f
            : Math.Clamp(_renderJobSampleCurrent / (float)_renderJobSampleTotal, 0f, 1f);
        float progress = _renderFrameTotal <= 0
            ? 0f
            : Math.Clamp((_renderFrameCurrent + sampleProgress) / _renderFrameTotal, 0f, 1f);
        double elapsed = Math.Max(0d, GetNowSeconds() - _renderJobStartedAtSeconds);

        ImGui.SeparatorText(Localization.T("text.window.main.progress"));
        UiText.Wrapped(_renderJobStatus);
        ImGui.ProgressBar(progress, new Vector2(360f * UiTheme.Scale, 0f), $"{progress * 100f:0.0}%");
        ImGui.TextUnformatted(Localization.Format("text.window.main.frames", _renderFrameCurrent, _renderFrameTotal));
        if (_renderJobSampleTotal > 0)
            ImGui.TextUnformatted($"Path-tracing samples: {_renderJobSampleCurrent}/{_renderJobSampleTotal} spp");
        ImGui.TextUnformatted(Localization.Format("text.window.main.elapsed_s", elapsed));

        bool nativePreview = _nativeExportPreview && VeldridContext.Presenter?.ExportView != null;
        if ((nativePreview || !_nativeExportPreview && _renderPreviewTexture != 0) && _renderPreviewWidth > 0 && _renderPreviewHeight > 0)
        {
            ImGui.TextUnformatted(Localization.T("text.window.main.preview"));
            float maxWidth = 360f;
            float previewWidth = maxWidth;
            float previewHeight = previewWidth * (_renderPreviewHeight / (float)_renderPreviewWidth);
            if (previewHeight > 220f)
            {
                previewHeight = 220f;
                previewWidth = previewHeight * (_renderPreviewWidth / (float)_renderPreviewHeight);
            }

            _cameraViewport?.RenderTransparencyBackground(ImGui.GetCursorScreenPos(), new Vector2(previewWidth, previewHeight));
            ImGui.Image(
                new ImTextureRef(texId: nativePreview ? VeldridImGuiRenderer.ExportImage : _renderPreviewTexture),
                new Vector2(previewWidth, previewHeight),
                new Vector2(0, nativePreview ? 1 : 0),
                new Vector2(1, nativePreview ? 0 : 1));
        }

        ImGui.Separator();
    }

    private void ApplyRenderPopupToProjectSettings()
    {
        if (_propertiesPanel == null)
            return;

        _renderPopupWidth = Math.Max(1, _renderPopupWidth);
        _renderPopupHeight = Math.Max(1, _renderPopupHeight);
        _renderPopupFramerate = Math.Clamp(_renderPopupFramerate, 1, 120);
        _renderPopupBitrateKbps = Math.Clamp(_renderPopupBitrateKbps, 500, 200000);

        string mode = _renderPopupMode == RenderMode.Video ? "video" : "image";
        _propertiesPanel.SetRenderDimensionsAndFramerate(_renderPopupWidth, _renderPopupHeight, _renderPopupFramerate);
        _propertiesPanel.SetRenderExportSettings(mode, _renderPopupImageFormat, _renderPopupVideoFormat, _renderPopupBitrateKbps, _renderPopupPreset, _renderPopupShowHiddenObjects);

        _projectManager.SetDirty(true);
    }

    private void StartRenderJob()
    {
        if (_cameraViewport == null)
        {
            ShowErrorToast(Localization.T("text.window.main.render_failed_camera_viewport_is_not_initialized"));
            return;
        }

        if (!_projectManager.HasProject)
        {
            ShowErrorToast(Localization.T("text.window.main.open_or_create_a_project_before_rendering"));
            return;
        }

        if (_renderJobActive)
            return;

        if (_renderPopupMode == RenderMode.Video && !_renderPopupAnimationPoseAcknowledged)
            return;

        // Pause without evaluating keyframes so capture keeps the current, possibly unkeyed pose.
        if (_renderPopupMode == RenderMode.Image && _timeline?.IsPlaying == true)
            _timeline.TogglePlayPause();

        int width = Math.Max(1, _renderPopupWidth);
        int height = Math.Max(1, _renderPopupHeight);

        bool isPngSequence = _renderPopupMode == RenderMode.Video && _renderPopupVideoFormat == "png";
        if (_renderPopupMode == RenderMode.Video && !isPngSequence)
        {
            if ((width & 1) != 0) width -= 1;
            if ((height & 1) != 0) height -= 1;
            width = Math.Max(2, width);
            height = Math.Max(2, height);
        }

        string rendersDir = Path.Combine(_projectManager.ProjectFolder, "renders");
        Directory.CreateDirectory(rendersDir);

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string baseName = MakeSafeRenderBaseName(_projectManager.Manifest.ProjectName);

        string target;
        string? selectedOutput;
        if (isPngSequence)
        {
            var result = Dialog.FolderPicker(rendersDir);
            if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
                return;

            selectedOutput = Path.Combine(result.Path, $"{baseName}_{stamp}_png");
            if (Directory.Exists(selectedOutput) || File.Exists(selectedOutput))
                selectedOutput += $"_{Guid.NewGuid():N}";
        }
        else if (_renderPopupMode == RenderMode.Video)
        {
            target = Path.Combine(rendersDir, $"{baseName}_{stamp}.{_renderPopupVideoFormat}");
            selectedOutput = PickRenderOutputPath(target, _renderPopupVideoFormat);
        }
        else
        {
            target = Path.Combine(rendersDir, $"{baseName}_{stamp}.{_renderPopupImageFormat}");
            selectedOutput = PickRenderOutputPath(target, _renderPopupImageFormat);
        }

        if (string.IsNullOrWhiteSpace(selectedOutput))
            return;

        string normalizedPath = isPngSequence
            ? selectedOutput
            : EnsureOutputExtension(selectedOutput, _renderPopupMode == RenderMode.Video ? _renderPopupVideoFormat : _renderPopupImageFormat);

        try
        {
            IsAnimationRenderExportActive = false;
            _renderWiggleSampler = null;
            _renderTempFramesDir = "";
            _renderJobMode = _renderPopupMode;
            if (_renderJobMode == RenderMode.Video && _timeline != null)
                _renderTimelineRestoreFrame = _timeline.CurrentFrame;
            _renderExporter = new RenderExporter(_cameraViewport);
            _renderJobActive = true;
            _renderJobFinished = false;
            _renderJobStatus = Localization.T("text.window.main.starting_render");
            _renderJobOutputPath = normalizedPath;
            _renderJobStartedAtSeconds = GetNowSeconds();
            _renderJobWidth = width;
            _renderJobHeight = height;
            _renderJobSampleCurrent = 0;
            _renderJobSampleTotal = 0;
            _renderJobShowHiddenObjects = _renderPopupShowHiddenObjects;
            _renderFrameCurrent = 0;
            _renderVideoWarmupFrame = false;
            _closeRenderPopupRequested = false;

            if (_renderJobMode == RenderMode.Video)
            {
                _renderPopupAnimationPoseAcknowledged = false;
                IsAnimationRenderExportActive = true;
                if (_timeline == null)
                    throw new InvalidOperationException(Localization.T("text.window.main.timeline_is_not_initialized"));

                var range = _timeline.GetAnimationExportRange();
                _renderFrameStart = range.StartFrame;
                _renderFrameTotal = range.EndFrame - range.StartFrame + 1;
                _timeline.SetCurrentFrameForRender(_renderFrameStart);
                _renderWiggleSampler = new();
                _cameraViewport.UpdateWiggleWithSamplingState(throwOnError: true, samplingState: _renderWiggleSampler);
                _renderVideoWarmupFrame = true;
                _renderTempFramesDir = "";
                if (isPngSequence)
                {
                    Directory.CreateDirectory(_renderJobOutputPath);
                }
                else
                {
                    _renderTempFramesDir = Path.Combine(rendersDir, $"_render_frames_{stamp}_{Guid.NewGuid():N}");
                    Directory.CreateDirectory(_renderTempFramesDir);
                }
                _renderEncodeTask = null;
            }
            else
            {
                _renderFrameTotal = 1;
                _renderTempFramesDir = "";
                _renderEncodeTask = null;
            }

            _renderPopupWidth = width;
            _renderPopupHeight = height;
            ApplyRenderPopupToProjectSettings();
        }
        catch (Exception ex)
        {
            IsAnimationRenderExportActive = false;
            _renderWiggleSampler = null;
            if (_renderJobMode == RenderMode.Video && _timeline != null)
                _timeline.SetCurrentFrame(_renderTimelineRestoreFrame);
            _renderJobActive = false;
            _renderJobFinished = true;
            _renderJobStatus = Localization.Format("text.window.main.render_failed", ex.Message);
            CleanupRenderTempFrames();
            ShowErrorToast(_renderJobStatus);
        }
    }

    private void AdvanceRenderJob()
    {
        if (!_renderJobActive || _cameraViewport == null || _renderExporter == null)
            return;

        try
        {
            if (_renderJobMode == RenderMode.Image)
            {
                _renderJobStatus = Localization.T("text.window.main.rendering_image");
                bool rgba = _cameraViewport.TransparentBackground;
                if (!_cameraViewport.CaptureCurrentView((uint)_renderJobWidth, (uint)_renderJobHeight,
                        _renderPopupHighQuality, out byte[] frame, out bool renderComplete, out int completedSamples,
                        out int totalSamples, showHiddenObjects: _renderJobShowHiddenObjects, rgba: rgba,
                        progressiveNuxTExport: true))
                    throw new InvalidOperationException(Localization.T("text.common.failed_to_capture_render_frame"));

                UpdateRenderPreviewTexture(frame, _renderJobWidth, _renderJobHeight, rgba);
                _renderJobSampleCurrent = completedSamples;
                _renderJobSampleTotal = totalSamples;
                if (!renderComplete)
                    return;

                _renderExporter.ExportImageFromRgb(_renderJobWidth, _renderJobHeight, _renderPopupImageFormat, _renderJobOutputPath, frame, rgba);

                _renderFrameCurrent = 1;
                CompleteRenderJobSuccess();
                return;
            }

            if (_timeline == null)
                throw new InvalidOperationException(Localization.T("text.window.main.render_session_is_missing_timeline_state"));

            if (_renderVideoWarmupFrame)
            {
                _renderVideoWarmupFrame = false;
                _renderJobStatus = Localization.Format("text.window.main.preparing_frame", _renderFrameStart);
                return;
            }

            if (_renderFrameCurrent < _renderFrameTotal)
            {
                int timelineFrame = _renderFrameStart + _renderFrameCurrent;
                _timeline.SetCurrentFrameForRender(timelineFrame);
                _cameraViewport.UpdateWiggleWithSamplingState(throwOnError: true, samplingState: _renderWiggleSampler);
                bool rgba = _cameraViewport.TransparentBackground;
                if (!_cameraViewport.CaptureCurrentView((uint)_renderJobWidth, (uint)_renderJobHeight,
                        _renderPopupHighQuality, out byte[] frame, out bool renderComplete, out int completedSamples,
                        out int totalSamples, showHiddenObjects: _renderJobShowHiddenObjects, rgba: rgba,
                        progressiveNuxTExport: true))
                    throw new InvalidOperationException(Localization.Format("text.window.main.failed_to_capture_frame", timelineFrame));

                UpdateRenderPreviewTexture(frame, _renderJobWidth, _renderJobHeight, rgba);
                _renderJobSampleCurrent = completedSamples;
                _renderJobSampleTotal = totalSamples;
                if (!renderComplete)
                    return;

                if (_renderPopupVideoFormat == "png")
                {
                    string framePath = Path.Combine(_renderJobOutputPath, $"frame_{_renderFrameCurrent:D6}.png");
                    Viewport.WritePng(framePath, frame, _renderJobWidth, _renderJobHeight, bottomUp: false, rgba: rgba);
                }
                else if (rgba)
                {
                    string framePath = Path.Combine(_renderTempFramesDir, $"frame_{_renderFrameCurrent:D6}.png");
                    Viewport.WritePng(framePath, frame, _renderJobWidth, _renderJobHeight, bottomUp: false, rgba: true);
                }
                else
                {
                    string framePath = Path.Combine(_renderTempFramesDir, $"frame_{_renderFrameCurrent:D6}.ppm");
                    WritePpmFrame(framePath, frame, _renderJobWidth, _renderJobHeight);
                }

                int justRenderedFrame = _renderFrameCurrent;
                _renderFrameCurrent++;
                _renderJobSampleCurrent = 0;
                _renderJobSampleTotal = 0;
                _renderJobStatus = Localization.Format("text.window.main.rendered_frame", justRenderedFrame, _renderFrameTotal - 1);
            }

            if (_renderFrameCurrent >= _renderFrameTotal && _renderEncodeTask == null)
            {
                if (_renderPopupVideoFormat == "png")
                {
                    CompleteRenderJobSuccess();
                    return;
                }

                _renderJobStatus = Localization.T("text.window.main.encoding_video");
                string tempDir = _renderTempFramesDir;
                string outputPath = _renderJobOutputPath;
                int fps = _renderPopupFramerate;
                int bitrate = _renderPopupBitrateKbps;
                string format = _renderPopupVideoFormat;
                int startFrame = _renderFrameStart;
                int totalFrames = _renderFrameTotal;
                bool rgba = _cameraViewport.TransparentBackground;
                _renderEncodeTask = Task.Run(() => RenderExporter.EncodePpmSequenceToVideo(tempDir, fps, bitrate, format, outputPath, _timeline, startFrame, totalFrames, rgba));
            }

            if (_renderEncodeTask != null)
            {
                if (!_renderEncodeTask.IsCompleted)
                    return;

                if (_renderEncodeTask.IsFaulted)
                    throw _renderEncodeTask.Exception?.GetBaseException() ?? new InvalidOperationException(Localization.T("text.window.main.video_encoding_failed"));

                CompleteRenderJobSuccess();
            }
        }
        catch (Exception ex)
        {
            FailRenderJob(ex.Message);
        }
    }

    private void CompleteRenderJobSuccess()
    {
        IsAnimationRenderExportActive = false;
        _renderWiggleSampler = null;
        if (_renderJobMode == RenderMode.Video && _timeline != null)
            _timeline.SetCurrentFrame(_renderTimelineRestoreFrame);
        _cameraViewport?.CancelNuxTExportCapture();

        _renderEncodeTask = null;
        _renderExporter = null;
        _renderJobSampleCurrent = 0;
        _renderJobSampleTotal = 0;
        _renderJobActive = false;
        _renderJobFinished = true;
        _renderJobStatus = Localization.Format("text.window.main.render_complete", Path.GetFileName(_renderJobOutputPath));
        _closeRenderPopupRequested = true;
        CleanupRenderTempFrames();
        ShowSuccessToast(Localization.Format("text.window.main.rendered", Path.GetFileName(_renderJobOutputPath)));
    }

    private void CancelRenderJob(string message)
    {
        IsAnimationRenderExportActive = false;
        _renderWiggleSampler = null;
        if (_renderJobMode == RenderMode.Video && _timeline != null)
            _timeline.SetCurrentFrame(_renderTimelineRestoreFrame);
        _cameraViewport?.CancelNuxTExportCapture();

        _renderEncodeTask = null;
        _renderExporter = null;
        _renderJobSampleCurrent = 0;
        _renderJobSampleTotal = 0;
        _renderJobActive = false;
        _renderJobFinished = true;
        _renderJobStatus = message;
        _closeRenderPopupRequested = true;
        CleanupRenderTempFrames();
    }

    private void FailRenderJob(string error)
    {
        CancelRenderJob(Localization.Format("text.window.main.render_failed", error));
        ShowErrorToast(_renderJobStatus);
    }

    private unsafe void UpdateRenderPreviewTexture(byte[] rgbPixels, int width, int height, bool rgba = false)
    {
        if (_cameraViewport?.LastExportNative == true && VeldridContext.Presenter is { } presenter)
        {
            presenter.ExportView = VeldridContext.SceneRenderer!.ExportView;
            _nativeExportPreview = true;
            _renderPreviewWidth = width;
            _renderPreviewHeight = height;
            return;
        }
        bool reallocate = _nativeExportPreview || _renderPreviewTexture == 0;
        _nativeExportPreview = false;
        if (GL == null)
            return;

        if (_renderPreviewTexture == 0)
        {
            GL.GenTextures(1, out _renderPreviewTexture);
            GL.BindTexture(GLEnum.Texture2D, _renderPreviewTexture);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        }
        else
        {
            GL.BindTexture(GLEnum.Texture2D, _renderPreviewTexture);
        }

        GL.PixelStore(GLEnum.UnpackAlignment, 1);
        fixed (byte* p = rgbPixels)
        {
            if (reallocate || _renderPreviewWidth != width || _renderPreviewHeight != height)
            {
                GL.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0, rgba ? PixelFormat.Rgba : PixelFormat.Rgb, GLEnum.UnsignedByte, p);
                _renderPreviewWidth = width;
                _renderPreviewHeight = height;
            }
            else
            {
                GL.TexSubImage2D(GLEnum.Texture2D, 0, 0, 0, (uint)width, (uint)height, rgba ? PixelFormat.Rgba : PixelFormat.Rgb, GLEnum.UnsignedByte, p);
            }
        }
        GL.PixelStore(GLEnum.UnpackAlignment, 4);
        GL.BindTexture(GLEnum.Texture2D, 0);
    }

    private void CleanupRenderTempFrames()
    {
        if (string.IsNullOrWhiteSpace(_renderTempFramesDir))
            return;

        try
        {
            if (Directory.Exists(_renderTempFramesDir))
                Directory.Delete(_renderTempFramesDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temporary render frames.
        }

        _renderTempFramesDir = "";
    }

    private static void WritePpmFrame(string filePath, byte[] rgbPixels, int width, int height)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? ".");
        byte[] header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");

        using var stream = File.Create(filePath);
        stream.Write(header, 0, header.Length);
        stream.Write(rgbPixels, 0, rgbPixels.Length);
    }

    private static string? PickRenderOutputPath(string defaultPath, string format)
    {
        string extension = NormalizeOutputExtension(format);
        var result = Dialog.FileSave(extension, defaultPath);
        if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
            return null;

        return result.Path;
    }

    private static string EnsureOutputExtension(string outputPath, string format)
    {
        string extension = NormalizeOutputExtension(format);
        string expected = "." + extension;

        if (string.Equals(Path.GetExtension(outputPath), expected, StringComparison.OrdinalIgnoreCase))
            return outputPath;

        return Path.ChangeExtension(outputPath, expected);
    }

    private static string NormalizeOutputExtension(string format)
    {
        string normalized = (format ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "jpeg" => "jpg",
            "png" => "png",
            "jpg" => "jpg",
            "webp" => "webp",
            "mp4" => "mp4",
            "webm" => "webm",
            "mov" => "mov",
            _ => "png"
        };
    }

    private static string MakeSafeRenderBaseName(string projectName)
    {
        string fallback = string.IsNullOrWhiteSpace(projectName) ? "Render" : projectName.Trim();
        foreach (char invalid in Path.GetInvalidFileNameChars())
            fallback = fallback.Replace(invalid, '_');

        return string.IsNullOrWhiteSpace(fallback) ? "Render" : fallback;
    }

    private void OpenProjectFromDialog()
    {
        var result = Dialog.FileOpen("nxProj,miproject");
        if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
            return;

        if (IsMineImatorProjectFile(result.Path))
        {
            OpenMineImatorProject(result.Path);
            return;
        }

        if (_projectManager.LoadProject(result.Path))
        {
            _showProjectHome = false;
            LoadProjectScene();
            CaptureCurrentSceneAsSavedState();
            RefreshWindowTitle();
        }
        else
        {
            ShowErrorToast(Localization.T("text.window.main.failed_to_open_project"));
        }
    }

    private static bool IsMineImatorProjectFile(string path) =>
        string.Equals(Path.GetExtension(path), ".miproject", StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens a Mine-imator .miproject by importing it into a new project.</summary>
    private void OpenMineImatorProject(string path)
    {
        if (_spawnMenu == null || !File.Exists(path))
        {
            ShowErrorToast(Localization.T("text.window.main.failed_to_open_project"));
            return;
        }

        try
        {
            _projectManager.CreateNewProject(Path.GetFileNameWithoutExtension(path));
            _showProjectHome = false;
            LoadProjectScene();
            var root = _spawnMenu.SpawnCustomModelFromPath(path);
            if (root == null)
                ShowErrorToast(Localization.T("text.window.main.failed_to_open_project"));
            RefreshWindowTitle();
        }
        catch (Exception ex)
        {
            ShowErrorToast(Localization.Format("text.window.main.asset_import_failed", Path.GetFileName(path), ex.Message));
        }
    }

    private void OpenRecentProject(string projectFilePath)
    {
        if (string.IsNullOrWhiteSpace(projectFilePath))
            return;

        if (!File.Exists(projectFilePath))
        {
            _projectManager.RemoveRecentProject(projectFilePath);
            return;
        }

        if (_projectManager.LoadProject(projectFilePath))
        {
            _showProjectHome = false;
            LoadProjectScene();
            CaptureCurrentSceneAsSavedState();
            RefreshWindowTitle();
        }
        else
        {
            ShowErrorToast(Localization.T("text.window.main.failed_to_open_recent_project"));
        }
    }

    private void ImportAssetFromDialog()
    {
        if (!_projectManager.HasProject)
        {
            OpenNewProjectPopup();
            return;
        }

        var result = Dialog.FileOpen(ProjectManager.AssetImportFilter);
        if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
            return;

        ImportAssetFromPath(result.Path);
    }

    protected override unsafe void OnSdlEvent(SDL_Event ev)
    {
        if (ev.type != SDL_EventType.DropFile) return;
        SDL_DropEvent drop = Unsafe.As<SDL_Event, SDL_DropEvent>(ref ev);
        string? path = Marshal.PtrToStringUTF8((IntPtr)drop.file);
        if (!string.IsNullOrWhiteSpace(path)) _droppedFiles.Enqueue(path);
    }

    private void ImportDroppedFiles()
    {
        if (_droppedFiles.Count == 0)
            return;

        if (!_projectManager.HasProject && _droppedFiles.TryPeek(out string? firstDropped) &&
            IsMineImatorProjectFile(firstDropped))
        {
            _droppedFiles.Clear();
            OpenMineImatorProject(firstDropped);
            return;
        }

        if (!_projectManager.HasProject)
        {
            _droppedFiles.Clear();
            OpenNewProjectPopup();
            ShowErrorToast(Localization.T("text.window.main.open_project_before_import"));
            return;
        }

        int imported = 0;
        bool failed = false;
        while (_droppedFiles.TryDequeue(out string? path))
        {
            if (ProjectManager.DetectImportAssetType(path) == ProjectAssetType.Image && _contentBrowser != null)
            {
                _contentBrowser.RequestImageImport(path);
                continue;
            }
            if (ImportAssetFromPath(path))
                imported++;
            else
                failed = true;
        }

        if (!failed && imported > 0)
            ShowSuccessToast(Localization.Format("text.window.main.imported_assets", imported));
    }

    private bool ImportAssetFromPath(string path)
    {
        try
        {
            ProjectAssetType type = ProjectManager.DetectImportAssetType(path);
            bool scenery = ProjectManager.SceneryImportFilter.Split(',').Contains(
                Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase);
            if ((type == ProjectAssetType.Other && !scenery) || !File.Exists(path))
            {
                ShowErrorToast(Localization.Format("text.window.main.unsupported_import_file", Path.GetFileName(path)));
                return false;
            }

            if (type == ProjectAssetType.Image)
            {
                if (_contentBrowser == null)
                    throw new InvalidOperationException("The texture import dialog is not available.");
                _contentBrowser.RequestImageImport(path);
                return true;
            }
            _projectManager.AddAsset(path, type);
            return true;
        }
        catch (Exception ex)
        {
            ShowErrorToast(Localization.Format("text.window.main.asset_import_failed", Path.GetFileName(path), ex.Message));
            return false;
        }
    }

    private void ImportResourcePackArchiveFromDialog()
    {
        if (!_projectManager.HasProject)
        {
            OpenNewProjectPopup();
            return;
        }

        var result = Dialog.FileOpen("zip");
        if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
            return;

        QueueResourcePackImport(result.Path);
    }

    private void ImportResourcePackFolderFromDialog()
    {
        if (!_projectManager.HasProject)
        {
            OpenNewProjectPopup();
            return;
        }

        var result = Dialog.FolderPicker();
        if (!result.IsOk || string.IsNullOrWhiteSpace(result.Path))
            return;

        QueueResourcePackImport(result.Path);
    }

    private void QueueResourcePackImport(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return;

        if (_resourcePackImportActive)
        {
            ShowErrorToast(Localization.T("text.window.main.a_resource_pack_import_is_already_running"));
            return;
        }

        _resourcePackImportSourcePath = sourcePath;
        _resourcePackImportedPath = "";
        _resourcePackImportError = "";
        _resourcePackImportProgress = 0f;
        _resourcePackImportStatus = Localization.T("text.window.main.preparing_import");
        _resourcePackImportDetail = Path.GetFileName(sourcePath);
        _resourcePackImportFinished = false;
        _resourcePackImportActive = true;
        _resourcePackImportStage = ResourcePackImportStage.CopyPack;
        _openResourcePackImportPopup = true;
    }

    private void UpdateAutomaticBackups()
    {
        if (_preferencesPanel == null || _mainViewport == null)
            return;

        bool canCapture = !_showProjectHome && !_renderJobActive && !_resourcePackImportActive &&
                          _worldImporter?.IsOpen != true && _timeline?.IsPlaying != true &&
                          !ImGui.IsAnyItemActive() &&
                          !ImGui.IsMouseDown(ImGuiMouseButton.Left) &&
                          !ImGui.IsMouseDown(ImGuiMouseButton.Right) &&
                          !ImGui.IsMouseDown(ImGuiMouseButton.Middle);
        try
        {
            _projectBackups.Update(_projectManager, _preferencesPanel.AutomaticBackups,
                _preferencesPanel.NumberOfBackupsToKeep, _preferencesPanel.BackupIntervalMinutes,
                canCapture, snapshot => ProjectSceneSerializer.WriteSceneToManifest(
                    snapshot, _mainViewport, _timeline, _propertiesPanel));
        }
        catch (Exception ex)
        {
            ShowErrorToast(Localization.Format("text.window.main.backup_failed", ex.Message));
        }
    }

    private void SaveProjectWithScene()
    {
        if (!_projectManager.HasProject)
        {
            OpenNewProjectPopup();
            return;
        }

        RequestSaveProject();
    }

    private void SaveProjectWithSceneInternal()
    {
        if (!_projectManager.HasProject)
        {
            OpenNewProjectPopup();
            return;
        }

        if (_mainViewport == null)
            return;

        try
        {
            ProjectSceneSerializer.WriteSceneToManifest(_projectManager.Manifest, _mainViewport, _timeline, _propertiesPanel);
            _projectManager.SaveManifest();
            CaptureCurrentSceneAsSavedState();
            RefreshProjectThumbnail();
            RefreshWindowTitle();
            ShowSuccessToast(Localization.Format("text.window.main.saved", _projectManager.Manifest.ProjectName));
        }
        catch (Exception ex)
        {
            ShowErrorToast(Localization.Format("text.window.main.save_failed", ex.Message));
        }
    }

    private void LoadProjectScene()
    {
        if (_mainViewport == null || _spawnMenu == null || !_projectManager.HasProject)
            return;

        ReloadMinecraftDataForCurrentProject();
        ProjectSceneSerializer.LoadSceneFromManifest(_projectManager.Manifest, _mainViewport, _spawnMenu, _timeline, _propertiesPanel);
        ResetUndoRedoHistory();
    }

    private void ReloadMinecraftDataForCurrentProject()
    {
        BlockRegistry.Initialize();
        TerrainAtlas.Initialize(GL);
        ItemsAtlas.Initialize(GL);
        CtmAtlas.Initialize(GL);
        _spawnMenu?.RefreshExternalAssetOptions();
    }

    private void ResetUndoRedoHistory()
    {
        _undoActions.Clear();
        _redoActions.Clear();
        _historyObjectBaselines.Clear();
        _activeHistoryObjectBaselines.Clear();
        _historyInteractionActive = false;
        CaptureSelectedObjectBaselines(_historyObjectBaselines);
        _historyHierarchyBaseline = _mainViewport == null ? null : new SceneHistoryAction.HierarchyState(_mainViewport);
        _historyProjectBaseline = SceneHistoryAction.ProjectState.Capture(_projectManager.Manifest);
    }

    private void CaptureSelectedObjectBaselines(Dictionary<SceneObject, ProjectSceneObjectEntry> destination)
    {
        destination.Clear();
        if (SelectionManager.Instance == null)
            return;

        foreach (SceneObject obj in SelectionManager.Instance.SelectedObjects)
            destination[obj] = ProjectSceneSerializer.CaptureObjectState(obj);
    }

    private void CaptureKeyframeEditBaselines(IReadOnlyList<SceneObject> objects)
    {
        foreach (var obj in objects)
        {
            if (!_historyObjectBaselines.ContainsKey(obj))
                _historyObjectBaselines[obj] = ProjectSceneSerializer.CaptureObjectState(obj);
            if (_historyInteractionActive && !_activeHistoryObjectBaselines.ContainsKey(obj))
                _activeHistoryObjectBaselines[obj] = _historyObjectBaselines[obj];
        }
    }

    private static void PushHistoryAction(List<SceneHistoryAction> actions, SceneHistoryAction action)
    {
        if (actions.Count >= MaxUndoEntries)
            actions.RemoveAt(0);

        actions.Add(action);
    }

    private void UpdateUndoRedoTracking(bool commitInteraction = false)
    {
        if (!_projectManager.HasProject || _mainViewport == null || _spawnMenu == null)
            return;

        var currentStates = new Dictionary<SceneObject, ProjectSceneObjectEntry>();
        CaptureSelectedObjectBaselines(currentStates);

        bool interactionActive = ImGui.IsAnyItemActive() ||
                                 ImGui.IsMouseDown(ImGuiMouseButton.Left) ||
                                 ImGui.IsMouseDown(ImGuiMouseButton.Right) ||
                                 ImGui.IsMouseDown(ImGuiMouseButton.Middle);

        if (interactionActive && !commitInteraction)
        {
            if (!_historyInteractionActive)
            {
                _activeHistoryObjectBaselines.Clear();
                foreach ((SceneObject obj, ProjectSceneObjectEntry state) in _historyObjectBaselines)
                    _activeHistoryObjectBaselines[obj] = state;
            }

            _historyInteractionActive = true;
            return;
        }

        Dictionary<SceneObject, ProjectSceneObjectEntry> beforeStates = _historyInteractionActive
            ? _activeHistoryObjectBaselines
            : _historyObjectBaselines;
        _historyInteractionActive = false;
        var currentHierarchy = SceneHistoryAction.HierarchyState.Capture(_mainViewport, _historyHierarchyBaseline);
        // Capture persisted settings, not the background values evaluated during playback.
        var currentProject = SceneHistoryAction.ProjectState.Capture(_projectManager.Manifest);
        // Clicking away can commit an editor and deselect its object in the same frame.
        SceneHistoryAction? action = SceneHistoryAction.Create(beforeStates
            .Select(pair => (pair.Key, pair.Value, currentStates.TryGetValue(pair.Key, out var state)
                ? state
                : ProjectSceneSerializer.CaptureObjectState(pair.Key))),
            _historyHierarchyBaseline ?? currentHierarchy,
            currentHierarchy,
            _historyProjectBaseline ?? currentProject,
            currentProject);
        if (action != null)
        {
            PushHistoryAction(_undoActions, action);
            _redoActions.Clear();
            _projectManager.SetDirty(true);
            RefreshWindowTitle();
        }

        _activeHistoryObjectBaselines.Clear();
        _historyHierarchyBaseline = currentHierarchy;
        _historyProjectBaseline = currentProject;
        _historyObjectBaselines.Clear();
        foreach ((SceneObject obj, ProjectSceneObjectEntry state) in currentStates)
            _historyObjectBaselines[obj] = state;
    }

    private void PerformUndo()
    {
        UpdateUndoRedoTracking(commitInteraction: true);
        if (_undoActions.Count == 0 || _mainViewport == null)
            return;

        SceneHistoryAction action = _undoActions[^1];
        if (action.Apply(_mainViewport, _propertiesPanel, undo: true))
        {
            _timeline?.RefreshFromScene();
            _undoActions.RemoveAt(_undoActions.Count - 1);
            PushHistoryAction(_redoActions, action);
            CaptureSelectedObjectBaselines(_historyObjectBaselines);
            _historyHierarchyBaseline = new SceneHistoryAction.HierarchyState(_mainViewport);
            _historyProjectBaseline = SceneHistoryAction.ProjectState.Capture(_projectManager.Manifest);
            _activeHistoryObjectBaselines.Clear();
            _historyInteractionActive = false;
            _projectManager.SetDirty(true);
            RefreshWindowTitle();
        }
    }

    private void PerformRedo()
    {
        UpdateUndoRedoTracking(commitInteraction: true);
        if (_redoActions.Count == 0 || _mainViewport == null)
            return;

        SceneHistoryAction action = _redoActions[^1];
        if (action.Apply(_mainViewport, _propertiesPanel, undo: false))
        {
            _timeline?.RefreshFromScene();
            _redoActions.RemoveAt(_redoActions.Count - 1);
            PushHistoryAction(_undoActions, action);
            CaptureSelectedObjectBaselines(_historyObjectBaselines);
            _historyHierarchyBaseline = new SceneHistoryAction.HierarchyState(_mainViewport);
            _historyProjectBaseline = SceneHistoryAction.ProjectState.Capture(_projectManager.Manifest);
            _activeHistoryObjectBaselines.Clear();
            _historyInteractionActive = false;
            _projectManager.SetDirty(true);
            RefreshWindowTitle();
        }
    }

    private void OpenNewProjectPopup()
    {
        _projectDialogMode = ProjectDialogMode.NewProject;
        _newProjectNameBuffer = "Untitled Project";
        _openProjectDialogPopup = true;
    }

    private void OpenSaveAsPopup()
    {
        if (!_projectManager.HasProject)
        {
            OpenNewProjectPopup();
            return;
        }

        _projectDialogMode = ProjectDialogMode.SaveAs;
        _newProjectNameBuffer = string.IsNullOrWhiteSpace(_projectManager.Manifest.ProjectName)
            ? "Untitled Project"
            : _projectManager.Manifest.ProjectName;
        _openProjectDialogPopup = true;
    }

    private string GetProjectDialogTitle()
    {
        return _projectDialogMode == ProjectDialogMode.SaveAs ? "Save Project As" : "New Project";
    }

    private bool ExecuteProjectDialogAction(string name)
    {
        try
        {
            if (_projectDialogMode == ProjectDialogMode.SaveAs)
            {
                if (_mainViewport == null)
                    return false;

                ProjectSceneSerializer.WriteSceneToManifest(_projectManager.Manifest, _mainViewport, _timeline, _propertiesPanel);
                _projectManager.SaveProjectAs(name);
                CaptureCurrentSceneAsSavedState();
                RefreshProjectThumbnail();
                RefreshWindowTitle();
                ShowSuccessToast(Localization.Format("text.window.main.saved_copy_as", name));
                _showProjectHome = false;
                return true;
            }

            _projectManager.CreateNewProject(name);
            _showProjectHome = false;

            if (_mainViewport != null && _spawnMenu != null)
                ProjectSceneSerializer.LoadSceneFromManifest(_projectManager.Manifest, _mainViewport, _spawnMenu, _timeline, _propertiesPanel);

            SaveProjectWithSceneInternal();
            RefreshWindowTitle();
            return true;
        }
        catch (Exception ex)
        {
            ShowErrorToast(_projectDialogMode == ProjectDialogMode.SaveAs
                ? Localization.Format("text.window.main.save_project_as_failed", ex.Message)
                : Localization.Format("text.window.main.new_project_failed", ex.Message));
            return false;
        }
    }

    private void ShowSuccessToast(string message)
    {
        ShowToast(message, ToastKind.Success, 2.4);
    }

    private void ShowErrorToast(string message)
    {
        ShowToast(message, ToastKind.Error, 4.0);
    }

    private void ShowToast(string message, ToastKind kind, double durationSeconds)
    {
        _toastMessage = message;
        _toastKind = kind;
        _toastExpiresAtSeconds = GetNowSeconds() + durationSeconds;
    }

    private void RenderToast()
    {
        if (_showSavingToast)
        {
            RenderToastWindow(Localization.T("text.window.main.saving"), ToastKind.Success, 1f);
            return;
        }

        if (string.IsNullOrWhiteSpace(_toastMessage))
            return;

        double now = GetNowSeconds();
        if (now >= _toastExpiresAtSeconds)
        {
            _toastMessage = "";
            return;
        }

        double remaining = _toastExpiresAtSeconds - now;
        float alpha = 1f;
        const float fadeWindowSeconds = 0.45f;
        if (remaining < fadeWindowSeconds)
            alpha = Math.Clamp((float)(remaining / fadeWindowSeconds), 0f, 1f);

        RenderToastWindow(_toastMessage, _toastKind, alpha);
    }

    private static double GetNowSeconds()
    {
        return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    }

    private void RenderToastWindow(string message, ToastKind kind, float alpha)
    {
        ImGuiViewportPtr mainViewport = ImGui.GetMainViewport();
        float scale = mainViewport.DpiScale;
        Vector2 size = new Vector2(280f * scale, 0f);
        Vector2 pos = new Vector2(mainViewport.WorkPos.X + mainViewport.WorkSize.X - size.X - 20f * scale, mainViewport.WorkPos.Y + 20f * scale);

        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.SetNextWindowViewport(mainViewport.ID);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14f, 12f) * scale);

        Vector4 bgColor;
        Vector4 borderColor;
        Vector4 textColor;
        if (kind == ToastKind.Error)
        {
            bgColor = new Vector4(0.24f, 0.10f, 0.10f, 0.96f * alpha);
            borderColor = new Vector4(0.76f, 0.28f, 0.28f, 1f * alpha);
            textColor = new Vector4(1.00f, 0.82f, 0.82f, alpha);
        }
        else
        {
            bgColor = new Vector4(0.10f, 0.16f, 0.12f, 0.96f * alpha);
            borderColor = new Vector4(0.28f, 0.55f, 0.34f, 1f * alpha);
            textColor = new Vector4(0.72f, 0.96f, 0.78f, alpha);
        }

        ImGui.PushStyleColor(ImGuiCol.WindowBg, bgColor);
        ImGui.PushStyleColor(ImGuiCol.Border, borderColor);

        ImGuiWindowFlags flags =
            ImGuiWindowFlags.NoDocking |
            ImGuiWindowFlags.NoTitleBar |
            ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoScrollbar |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoNav |
            ImGuiWindowFlags.NoInputs;

        ImGui.Begin("##SaveToast", flags);
        UiText.Colored(textColor, message);
        ImGui.End();

        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
    }

    private void RefreshProjectThumbnail()
    {
        if (_mainViewport == null || !_projectManager.HasProject)
            return;

        string thumbnailPath = Path.Combine(_projectManager.ProjectFolder, "thumbnail.png");
        if (_mainViewport.SaveThumbnail(thumbnailPath))
        {
            _projectManager.UpdateRecentProjectThumbnail(_projectManager.ProjectFilePath, thumbnailPath);
            InvalidateThumbnailTexture(thumbnailPath);
        }
    }

    private uint GetThumbnailTexture(string thumbnailPath)
    {
        if (GL == null || string.IsNullOrWhiteSpace(thumbnailPath) || !File.Exists(thumbnailPath))
            return 0;

        if (_thumbnailTextures.TryGetValue(thumbnailPath, out uint cached))
            return cached;

        try
        {
            using var stream = File.OpenRead(thumbnailPath);
            ImageResult img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);

            GL.GenTextures(1, out uint texId);
            GL.BindTexture(GLEnum.Texture2D, texId);
            VeldridTextureAssets.Upload(GL, texId, img.Data, (uint)img.Width, (uint)img.Height, linear: true);

            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            GL.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            GL.BindTexture(GLEnum.Texture2D, 0);

            _thumbnailDimensions[thumbnailPath] = new Vector2(img.Width, img.Height);
            _thumbnailTextures[thumbnailPath] = texId;
            return texId;
        }
        catch
        {
            return 0;
        }
    }

    private static void CalculateCenteredImageUv(Vector2 imageSize, Vector2 targetSize, out Vector2 uvMin, out Vector2 uvMax)
    {
        uvMin = Vector2.Zero;
        uvMax = Vector2.One;
        if (imageSize.X <= 0f || imageSize.Y <= 0f || targetSize.X <= 0f || targetSize.Y <= 0f)
            return;

        float imageAspect = imageSize.X / imageSize.Y;
        float targetAspect = targetSize.X / targetSize.Y;
        if (imageAspect > targetAspect)
        {
            float visibleWidth = targetAspect / imageAspect;
            float uOffset = (1f - visibleWidth) * 0.5f;
            uvMin = new Vector2(uOffset, 0f);
            uvMax = new Vector2(1f - uOffset, 1f);
        }
        else
        {
            float visibleHeight = imageAspect / targetAspect;
            float vOffset = (1f - visibleHeight) * 0.5f;
            uvMin = new Vector2(0f, vOffset);
            uvMax = new Vector2(1f, 1f - vOffset);
        }
    }

    private void InvalidateThumbnailTexture(string thumbnailPath)
    {
        if (string.IsNullOrWhiteSpace(thumbnailPath))
            return;

        if (_thumbnailTextures.TryGetValue(thumbnailPath, out uint texId))
        {
            VeldridTextureAssets.Delete(GL, texId);
            _thumbnailTextures.Remove(thumbnailPath);
            _thumbnailDimensions.Remove(thumbnailPath);
        }
    }

    private void LoadHomeSplashes()
    {
        _homeSplashPool.Clear();

        try
        {
            if (!File.Exists(SplashTextPath))
                return;

            foreach (string raw in File.ReadAllLines(SplashTextPath))
            {
                string line = raw.Trim();
                if (!string.IsNullOrWhiteSpace(line))
                    _homeSplashPool.Add(line);
            }
        }
        catch
        {
            // Keep fallback splash text if loading fails.
        }
    }

    private void LoadHomeSplashCredit()
    {
        _homeSplashCreditText = "(unassigned)";

        try
        {
            if (!File.Exists(SplashCreditPath))
                return;

            string creditText = File.ReadAllText(SplashCreditPath).Trim();
            if (!string.IsNullOrWhiteSpace(creditText))
                _homeSplashCreditText = creditText;
        }
        catch
        {
            // Keep fallback credit text if loading fails.
        }
    }

    private void PickRandomHomeSplash()
    {
        if (_homeSplashPool.Count == 0)
            LoadHomeSplashes();

        string selected = _homeSplashPool.Count > 0
            ? _homeSplashPool[Rnd.Next(_homeSplashPool.Count)]
            : "Splash Screen Placeholder";

        _homeSplashSegments.Clear();
        _homeSplashSegments.AddRange(ParseSplashSegments(selected));

        var plain = new StringBuilder();
        foreach (SplashTextSegment segment in _homeSplashSegments)
            plain.Append(segment.Text);

        _homeSplashPlainText = plain.Length > 0 ? plain.ToString() : "Splash Screen Placeholder";
    }

    private static List<SplashTextSegment> ParseSplashSegments(string source)
    {
        var result = new List<SplashTextSegment>();
        if (string.IsNullOrEmpty(source))
        {
            result.Add(new SplashTextSegment("", false, false));
            return result;
        }

        var buffer = new StringBuilder();
        bool strike = false;
        bool italic = false;

        void Flush()
        {
            if (buffer.Length == 0)
                return;

            result.Add(new SplashTextSegment(buffer.ToString(), strike, italic));
            buffer.Clear();
        }

        for (int i = 0; i < source.Length; i++)
        {
            if (source[i] == '~')
            {
                int runLength = 1;
                while (i + runLength < source.Length && source[i + runLength] == '~')
                    runLength++;

                Flush();
                strike = !strike;
                i += runLength - 1;
                continue;
            }

            if (source[i] == '*')
            {
                int runLength = 1;
                while (i + runLength < source.Length && source[i + runLength] == '*')
                    runLength++;

                if (runLength == 1)
                {
                    Flush();
                    italic = !italic;
                    continue;
                }

                buffer.Append('*', runLength);
                i += runLength - 1;
                continue;
            }

            buffer.Append(source[i]);
        }

        Flush();

        if (result.Count == 0)
            result.Add(new SplashTextSegment(source, false, false));

        return result;
    }

    private List<List<SplashTextSegment>> LayoutHomeSplashText(
        IReadOnlyList<SplashTextSegment> segments,
        float maxWidth,
        float maxHeight,
        out Vector2 size)
    {
        size = Vector2.Zero;
        float lineHeight = ImGui.GetTextLineHeight();
        if (maxWidth <= 0f || maxHeight < lineHeight || lineHeight <= 0f)
            return new List<List<SplashTextSegment>>();

        int maxLines = (int)(maxHeight / lineHeight);
        if (maxLines < 1)
            return new List<List<SplashTextSegment>>();

        var lines = new List<List<SplashTextSegment>> { new() };
        List<SplashTextSegment> currentLine = lines[0];
        float currentLineWidth = 0f;
        float maxLineWidth = 0f;
        bool stopped = false;

        float Measure(string text) => ImGui.CalcTextSize(text).X;

        void TrimTrailingWhitespace()
        {
            while (currentLine.Count > 0)
            {
                SplashTextSegment last = currentLine[^1];
                string trimmed = last.Text.TrimEnd();
                if (trimmed.Length == last.Text.Length)
                    break;

                currentLineWidth += Measure(trimmed) - Measure(last.Text);
                if (trimmed.Length == 0)
                    currentLine.RemoveAt(currentLine.Count - 1);
                else
                    currentLine[^1] = last with { Text = trimmed };
            }
        }

        void NextLine()
        {
            TrimTrailingWhitespace();
            maxLineWidth = MathF.Max(maxLineWidth, currentLineWidth);
            if (lines.Count >= maxLines)
            {
                stopped = true;
                return;
            }

            currentLine = new List<SplashTextSegment>();
            lines.Add(currentLine);
            currentLineWidth = 0f;
        }

        void Append(string text, SplashTextSegment style)
        {
            if (text.Length == 0)
                return;

            if (currentLine.Count > 0 && currentLine[^1].Strikethrough == style.Strikethrough && currentLine[^1].Italic == style.Italic)
            {
                SplashTextSegment previous = currentLine[^1];
                string combined = previous.Text + text;
                currentLineWidth += Measure(combined) - Measure(previous.Text);
                currentLine[^1] = previous with { Text = combined };
            }
            else
            {
                currentLine.Add(style with { Text = text });
                currentLineWidth += Measure(text);
            }
        }

        void AddToken(string text, SplashTextSegment style, bool whitespace)
        {
            if (stopped || text.Length == 0)
                return;

            float textWidth = Measure(text);
            if (whitespace)
            {
                if (currentLineWidth <= 0f)
                    return;
                if (currentLineWidth + textWidth > maxWidth)
                {
                    NextLine();
                    return;
                }

                Append(text, style);
                return;
            }

            if (currentLineWidth > 0f && currentLineWidth + textWidth > maxWidth)
                NextLine();
            if (stopped)
                return;

            if (textWidth <= maxWidth)
            {
                Append(text, style);
                return;
            }

            foreach (Rune rune in text.EnumerateRunes())
            {
                string runeText = rune.ToString();
                float runeWidth = Measure(runeText);
                if (currentLineWidth > 0f && currentLineWidth + runeWidth > maxWidth)
                    NextLine();
                if (stopped)
                    return;
                Append(runeText, style);
            }
        }

        var token = new StringBuilder();
        SplashTextSegment tokenStyle = default;
        bool tokenWhitespace = false;
        bool hasToken = false;

        void FlushToken()
        {
            if (!hasToken)
                return;
            AddToken(token.ToString(), tokenStyle, tokenWhitespace);
            token.Clear();
            hasToken = false;
        }

        foreach (SplashTextSegment segment in segments)
        {
            for (int i = 0; i < segment.Text.Length && !stopped; i++)
            {
                char character = segment.Text[i];
                if (character == '\r')
                    continue;
                if (character == '\n')
                {
                    FlushToken();
                    if (!stopped)
                        NextLine();
                    continue;
                }

                bool whitespace = char.IsWhiteSpace(character);
                if (hasToken && (whitespace != tokenWhitespace || segment.Italic != tokenStyle.Italic || segment.Strikethrough != tokenStyle.Strikethrough))
                    FlushToken();
                if (!hasToken)
                {
                    tokenStyle = segment;
                    tokenWhitespace = whitespace;
                    hasToken = true;
                }
                token.Append(character);
            }
            if (stopped)
                break;
        }

        FlushToken();
        while (lines.Count > 0 && lines[^1].Count == 0)
            lines.RemoveAt(lines.Count - 1);

        maxLineWidth = MathF.Max(maxLineWidth, currentLineWidth);
        size = new Vector2(maxLineWidth, lines.Count * lineHeight);
        return lines;
    }

    private unsafe void DrawHomeSplashText(
        ImDrawListPtr drawList,
        IReadOnlyList<List<SplashTextSegment>> lines,
        Vector2 start,
        uint textColor)
    {
        float lineHeight = ImGui.GetTextLineHeight();
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            Vector2 cursor = start + new Vector2(0f, lineIndex * lineHeight);
            foreach (SplashTextSegment segment in lines[lineIndex])
            {
                bool useItalic = segment.Italic && _homeSplashItalicFontLoaded;
                Vector2 segmentSize = ImGui.CalcTextSize(segment.Text);

                if (useItalic)
                    drawList.AddText(_homeSplashItalicFont, 13f, cursor, textColor, segment.Text);
                else
                    drawList.AddText(cursor, textColor, segment.Text);

                if (segment.Strikethrough)
                {
                    float y = cursor.Y + segmentSize.Y * 0.52f;
                    drawList.AddLine(
                        cursor with { Y = y },
                        new Vector2(cursor.X + segmentSize.X, y),
                        textColor,
                        1.6f);
                }

                cursor.X += segmentSize.X;
            }
        }
    }

    private unsafe void EnsureHomeSplashItalicFont()
    {
        if (_homeSplashItalicFontAttempted)
            return;

        _homeSplashItalicFontAttempted = true;

        try
        {
            string fontsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (string.IsNullOrWhiteSpace(fontsDirectory) || !Directory.Exists(fontsDirectory))
                return;

            ImGuiIOPtr io = ImGui.GetIO();
            const float fontSize = 13f;

            foreach (string candidate in SplashItalicFontCandidates)
            {
                string candidatePath = Path.Combine(fontsDirectory, candidate);
                if (!File.Exists(candidatePath))
                    continue;

                _homeSplashItalicFont = io.Fonts.AddFontFromFileTTF(candidatePath, fontSize);
                _homeSplashItalicFontLoaded = true;
                break;
            }
        }
        catch
        {
            // Fallback to non-italic rendering if loading an italic system font fails.
        }
    }

    private unsafe void SetupDefaultDockSpace(uint dockspaceId, Vector2 size)
    {
        ImGuiP.DockBuilderRemoveNode(dockspaceId);
        ImGuiP.DockBuilderAddNode(dockspaceId, ImGuiDockNodeFlags.None);
        ImGuiP.DockBuilderSetNodeSize(dockspaceId, size);

        uint rightId = 0;
        uint leftId = ImGuiP.DockBuilderSplitNode(dockspaceId, ImGuiDir.Left, 0.70f, null, &rightId);

        uint timelineDockId = 0;
        uint viewportDockId = ImGuiP.DockBuilderSplitNode(leftId, ImGuiDir.Up, 0.75f, null, &timelineDockId);

        uint propertiesDockId = 0;
        uint sceneTreeDockId = ImGuiP.DockBuilderSplitNode(rightId, ImGuiDir.Up, 0.30f, null, &propertiesDockId);

        ImGuiP.DockBuilderDockWindow(Localization.DisplayLabel(ViewportDockId), viewportDockId);
        ImGuiP.DockBuilderDockWindow(Localization.DisplayLabel(TimelineDockId), timelineDockId);
        ImGuiP.DockBuilderDockWindow(Localization.DisplayLabel(ContentBrowserDockId), timelineDockId);
        ImGuiP.DockBuilderDockWindow(Localization.DisplayLabel(SceneTreeDockId), sceneTreeDockId);
        ImGuiP.DockBuilderDockWindow(Localization.DisplayLabel(PropertiesDockId), propertiesDockId);

        ImGuiP.DockBuilderFinish(dockspaceId);
    }

    private void RequestApplicationExit()
    {
        CheckAndHandleUnsavedChanges();
    }

    public bool CanWindowClose()
    {
        // If we've already determined the window can close, allow it
        if (_allowWindowClose)
            return true;

        // If there's no project or no unsaved changes, allow close
        if (!_projectManager.HasProject || !_projectManager.IsDirty)
            return true;

        // If we're not already handling the close dialog, start handling it
        if (!_handleCloseWithUnsavedChanges)
        {
            _handleCloseWithUnsavedChanges = true;
            _showUnsavedChangesDialog = true;
        }

        // Don't close the window yet - we're showing the dialog
        return false;
    }

    private void CheckAndHandleUnsavedChanges()
    {
        if (!_projectManager.HasProject || !_projectManager.IsDirty)
        {
            // No unsaved changes, save preferences and proceed with close
            _preferencesPanel?.SavePreferences();
            SetCloseRequested(true);
            return;
        }

        _handleCloseWithUnsavedChanges = true;
        _showUnsavedChangesDialog = true;
    }

    private void RenderUnsavedChangesDialog()
    {
        if (!_showUnsavedChangesDialog)
            return;

        if (!ImGui.IsPopupOpen(Localization.Label("text.window.main.unsaved_changes", "Unsaved Changes")))
            ImGui.OpenPopup(Localization.Label("text.window.main.unsaved_changes", "Unsaved Changes"));

        ImGuiViewportPtr viewport = ImGui.GetMainViewport();
        Vector2 center = new Vector2(viewport.Pos.X + viewport.Size.X * 0.5f, viewport.Pos.Y + viewport.Size.Y * 0.5f);
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowViewport(viewport.ID);

        if (ImGui.BeginPopupModal(Localization.Label("text.window.main.unsaved_changes", "Unsaved Changes"), ref _showUnsavedChangesDialog, ImGuiWindowFlags.AlwaysAutoResize))
        {
            UiText.Wrapped(Localization.Format("text.window.main.the_project_has_unsaved_changes", _projectManager.Manifest.ProjectName));
            UiText.Wrapped(Localization.T("text.window.main.what_would_you_like_to_do"));
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            bool shouldSave = false;
            bool shouldExit = false;

            float buttonWidth = 150f * UiTheme.Scale;
            float totalButtonWidth = (buttonWidth * 3) + (ImGui.GetStyle().ItemSpacing.X * 2);
            float availableWidth = ImGui.GetContentRegionAvail().X;
            float offset = (availableWidth - totalButtonWidth) / 2;

            if (offset > 0)
                ImGui.Indent(offset);

            if (ImGui.Button(Localization.Label("text.window.main.save", "Save"), new Vector2(buttonWidth, 0)))
            {
                shouldSave = true;
            }

            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.window.main.exit_without_saving", "Exit without Saving"), new Vector2(buttonWidth, 0)))
            {
                shouldExit = true;
            }

            ImGui.SameLine();
            if (ImGui.Button(Localization.Label("text.common.cancel", "Cancel"), new Vector2(buttonWidth, 0)))
            {
                ImGui.CloseCurrentPopup();
                _showUnsavedChangesDialog = false;
                _handleCloseWithUnsavedChanges = false;
                _allowWindowClose = false;
                SetCloseRequested(false);
            }

            if (offset > 0)
                ImGui.Unindent(offset);

            if (shouldSave)
            {
                SaveProjectWithSceneInternal();
                ImGui.CloseCurrentPopup();
                _showUnsavedChangesDialog = false;
                _handleCloseWithUnsavedChanges = false;
                _preferencesPanel?.SavePreferences();
                SetCloseRequested(true);
            }
            else if (shouldExit)
            {
                ImGui.CloseCurrentPopup();
                _showUnsavedChangesDialog = false;
                _handleCloseWithUnsavedChanges = false;
                _allowWindowClose = true;
                _preferencesPanel?.SavePreferences();
                SetCloseRequested(true);
            }

            ImGui.EndPopup();
        }
    }

    private static void SetNextModalToMainViewport()
    {
        ImGuiViewportPtr viewport = ImGui.GetMainViewport();
        Vector2 center = new Vector2(
            viewport.WorkPos.X + viewport.WorkSize.X * 0.5f,
            viewport.WorkPos.Y + viewport.WorkSize.Y * 0.5f);
        ImGui.SetNextWindowPos(center, ImGuiCond.Appearing, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowViewport(viewport.ID);
    }
}
