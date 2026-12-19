using System;
using MineImatorSimplyRemade.core.window;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

public static class VeldridContext
{
    public static GraphicsDevice? GraphicsDevice { get; private set; }
    public static ResourceFactory? ResourceFactory => GraphicsDevice?.ResourceFactory;
    public static CommandList? MainCommandList { get; private set; }
    public static Swapchain? MainSwapchain => _hasMainSwapchain ? GraphicsDevice?.MainSwapchain : null;
    private static bool _hasMainSwapchain;

    public static VeldridSceneRenderer? SceneRenderer { get; private set; }
    internal static VeldridImGuiRenderer? Presenter { get; private set; }
    private static VeldridTextureAssets? _assets;
    internal static VeldridTextureAssets? Assets => _assets;
    private static VeldridSceneRenderer? _retiredScene;
    private static VeldridPostProcessor? _retiredPost;
    /// <summary>Runs the camera effects natively on <see cref="GraphicsDevice"/> (offscreen scene path only).</summary>
    public static VeldridPostProcessor? PostProcessor { get; private set; }

    public static VeldridPipelineCache? PipelineCache { get; private set; }
    public static VeldridUniformBufferPool? UniformBufferPool { get; private set; }
    public static VeldridResourceSetPool? ResourceSetPool { get; private set; }
    public static VeldridBufferUploadManager? UploadManager { get; private set; }
    public static VeldridCommandRecorder? CommandRecorder { get; private set; }

    public static bool IsInitialized => GraphicsDevice != null;

    public static void CreateSceneRenderer(Silk.NET.OpenGL.GL gl, GraphicsBackend backend, SwapchainDescription? presentation = null)
    {
        if (IsInitialized)
            throw new InvalidOperationException("A Veldrid device is already initialized.");

        var options = new GraphicsDeviceOptions(
            debug: false,
            swapchainDepthFormat: null,
            syncToVerticalBlank: false,
            resourceBindingModel: ResourceBindingModel.Improved,
            preferDepthRangeZeroToOne: true,
            preferStandardClipSpaceYDirection: true);

        try
        {
            GraphicsDevice = backend switch
            {
                GraphicsBackend.Vulkan => presentation is { } vk ? Veldrid.GraphicsDevice.CreateVulkan(options, vk) :
                    Veldrid.GraphicsDevice.CreateVulkan(options),
                _ => throw new NotSupportedException($"Unsupported scene backend: {backend}")
            };
            _hasMainSwapchain = presentation.HasValue;
            _assets = new VeldridTextureAssets(GraphicsDevice, gl);
            if (_hasMainSwapchain) Presenter = new VeldridImGuiRenderer(GraphicsDevice, gl, _assets);
            SceneRenderer = new VeldridSceneRenderer(GraphicsDevice, gl, _assets);
            PostProcessor = new VeldridPostProcessor(GraphicsDevice);
            Console.WriteLine($"[Veldrid] Scene, cameras and exports: {GraphicsDevice.BackendType} ({GraphicsDevice.DeviceName}); presentation: {(Presenter == null ? "OpenGL bridge" : "native ImGui swapchain")}. NuxT compute loads on first use.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static GraphicsDevice CreateGraphicsDevice(
        IntPtr sdlWindow,
        int width,
        int height,
        GraphicsBackend preferredBackend = GraphicsBackend.Vulkan)
    {
        var swapchainSource = CreateSwapchainSource(sdlWindow);
        var swapchainDesc = new SwapchainDescription(
            swapchainSource,
            (uint)Math.Max(1, width),
            (uint)Math.Max(1, height),
            PixelFormat.R32_Float,
            false,
            false);

        var options = new GraphicsDeviceOptions(
            debug: false,
            swapchainDepthFormat: PixelFormat.R32_Float,
            syncToVerticalBlank: false,
            resourceBindingModel: ResourceBindingModel.Improved,
            preferDepthRangeZeroToOne: true);

        try
        {
            if (preferredBackend != GraphicsBackend.Vulkan || !GraphicsDevice.IsBackendSupported(GraphicsBackend.Vulkan))
                throw new NotSupportedException($"Vulkan is unavailable (requested {preferredBackend}).");
            GraphicsDevice = GraphicsDevice.CreateVulkan(options, swapchainDesc);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Veldrid] Failed to initialize Vulkan: {ex.Message}");
            throw;
        }

        MainCommandList = GraphicsDevice.ResourceFactory.CreateCommandList();
        _hasMainSwapchain = true;

        // Initialize shared caching and resource management subsystems
        PipelineCache = new VeldridPipelineCache(GraphicsDevice);
        UniformBufferPool = new VeldridUniformBufferPool(GraphicsDevice);
        ResourceSetPool = new VeldridResourceSetPool(GraphicsDevice);
        UploadManager = new VeldridBufferUploadManager(GraphicsDevice);
        CommandRecorder = new VeldridCommandRecorder(GraphicsDevice);

        Console.WriteLine($"[Veldrid] Graphics Device Initialized: Backend={GraphicsDevice.BackendType}, DeviceName={GraphicsDevice.DeviceName}");

        return GraphicsDevice;
    }

    /// <summary>
    /// Resets per-frame allocator pools at the start of a new frame.
    /// </summary>
    public static void BeginFrame()
    {
        UniformBufferPool?.Reset();
    }

    /// <summary>
    /// Submits pending command lists and executes frame submission.
    /// </summary>
    public static void EndFrame()
    {
        CommandRecorder?.SubmitPending();
        if (Presenter == null) _assets?.EndUiFrame();
        ReleaseRetiredScene();
    }

    public static SwapchainSource CreateSwapchainSource(IntPtr sdlWindow) => SdlPlatform.CreateSwapchainSource(sdlWindow);

    internal static void DisableSceneRenderer()
    {
        if (SceneRenderer == null) return;
        try { SyncCameraFeedsToGl(); }
        catch (Exception ex)
        {
            // A lost device may no longer be readable. The next GL render regenerates the feeds.
            Console.Error.WriteLine($"[Veldrid] Could not preserve camera feed history during OpenGL recovery: {ex}");
        }
        // A later preview can fail after ImGui has queued the main image. Keep both
        // borrowed views alive through this presentation, even though new draws use GL.
        _retiredScene = SceneRenderer;
        _retiredPost = PostProcessor;
        SceneRenderer = null;
        PostProcessor = null;
    }

    internal static void SyncCameraFeedsToGl()
    {
        if (SceneRenderer != null) _assets?.SyncFeedsToGl(SceneRenderer);
    }

    private static void ReleaseRetiredScene()
    {
        if (_retiredScene == null) return;
        if (Presenter != null) Presenter.SceneView = Presenter.PreviewView = Presenter.ExportView = null;
        _retiredScene.Dispose();
        _retiredPost?.Dispose();
        _retiredScene = null;
        _retiredPost = null;
    }

    public static void Dispose()
    {
        DisableSceneRenderer();
        ReleaseRetiredScene();
        Presenter?.Dispose();
        Presenter = null;
        _assets?.Dispose();
        _assets = null;
        CommandRecorder?.Dispose();
        CommandRecorder = null;
        UploadManager?.Dispose();
        UploadManager = null;
        ResourceSetPool?.Dispose();
        ResourceSetPool = null;
        UniformBufferPool?.Dispose();
        UniformBufferPool = null;
        PipelineCache?.Dispose();
        PipelineCache = null;

        MainCommandList?.Dispose();
        MainCommandList = null;
        GraphicsDevice?.Dispose();
        GraphicsDevice = null;
        _hasMainSwapchain = false;
    }
}
