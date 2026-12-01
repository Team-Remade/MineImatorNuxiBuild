using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GlmSharp;
using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.GLFW;
using Hexa.NET.ImGui.Backends.OpenGL3;
using Silk.NET.GLFW;
using Silk.NET.OpenGL;
using StbImageSharp;
using Monitor = Silk.NET.GLFW.Monitor;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.graphics;

namespace MineImatorSimplyRemade.core.window;

public class Window : IDisposable
{
    // GLFW 3.3 hint not exposed by Silk.NET's WindowHintBool enum.
    private const WindowHintBool ScaleToMonitor = (WindowHintBool)0x0002200C;
    protected unsafe WindowHandle* windowHandle;
    public unsafe WindowHandle* WindowHandle => windowHandle;
    private unsafe WindowHandle* _compatibilityContext;
    internal unsafe WindowHandle* GlContextHandle => _compatibilityContext != null ? _compatibilityContext : windowHandle;
    private VeldridImGuiRenderer? _presenter;
    private string _title;
    private ImageResult? _icon;
    public int WindowWidth, WindowHeight;
    
    private GL _gl;
    public GL GL => _gl;
    protected Glfw Glfw;
    
    private vec4 clearColor = new vec4(0, 0, 0, 1);
    private ImGuiIOPtr io;
    protected ImGuiContextPtr ImGuiContext { get; private set; }

    private ImGuiStyle _unscaledStyle;
    private float _dpiScale;
    private float _appliedUiScale;
    private float _uiScale = 1f;
    public float UiScale
    {
        get => _uiScale;
        set => _uiScale = UiTheme.NormalizeUiScale(value);
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private unsafe delegate void ViewportChangedCallback(ImGuiViewport* viewport);
    private ViewportChangedCallback? _viewportChangedCallback;

    // Always scale from the original metrics, never from rounded, already-scaled values.
    private unsafe void ApplyDpiScale(float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0)
            scale = 1f;
        if (_dpiScale == scale && _appliedUiScale == UiScale)
            return;

        var style = ImGui.GetStyle();
        ImGuiStyle previous = *style.Handle;
        ImGuiStylePtr previousStyle = new(&previous);
        *style.Handle = _unscaledStyle;
        for (int i = 0; i < (int)ImGuiCol.Count; i++)
            style.Colors[i] = previousStyle.Colors[i];
        style.Alpha = previousStyle.Alpha;
        style.DisabledAlpha = previousStyle.DisabledAlpha;
        style.FontScaleMain = UiScale;
        style.FontScaleDpi = scale;
        style.ScaleAllSizes(scale * UiScale);
        _dpiScale = scale;
        _appliedUiScale = UiScale;
    }

    protected unsafe void UpdateDpiScale()
    {
        var platform = ImGui.GetPlatformIO();
        var getScale = (delegate* unmanaged[Cdecl]<ImGuiViewport*, float>)platform.PlatformGetWindowDpiScale;
        ApplyDpiScale(getScale != null ? getScale(ImGui.GetMainViewport().Handle) : 1f);
    }

    // Dear ImGui stores io.IniFilename as a raw pointer (it never copies or owns the
    // string), so the backing buffer must be allocated on the unmanaged heap and kept
    // alive for the lifetime of this window's context. Freed in ShutdownImgui().
    private unsafe byte* _iniFilenameBuffer;

    // Exposed to subclasses for custom render paths.
    protected float ClearR => clearColor.r;
    protected float ClearG => clearColor.g;
    protected float ClearB => clearColor.b;
    protected float ClearA => clearColor.a;

    /// <summary>
    /// Activates this window's ImGui context and both backends.
    /// Call before any ImGui work when implementing a custom <see cref="Render"/> override.
    /// </summary>
    protected unsafe void SetContextCurrent()
    {
        if (ImGuiContext.Handle != null)
        {
            ImGui.SetCurrentContext(ImGuiContext);
            ImGuiImplGLFW.SetCurrentContext(ImGuiContext);
            if (_presenter == null) ImGuiImplOpenGL3.SetCurrentContext(ImGuiContext);
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> with this window's ImGui context set current,
    /// then restores whatever ImGui context was current beforehand.
    ///
    /// Every <see cref="Window"/> owns an independent <see cref="ImGuiContext"/> (see
    /// <see cref="SetupImgui"/>), each with its own <c>ImGuiStyle</c>. Style-only calls
    /// (e.g. <c>ImGui.StyleColorsDark()</c>, direct <c>style.Colors[...]</c> writes) apply
    /// only to whichever context is current when they run, so callers that need to sync
    /// styling (theme/accent color) across multiple windows must repeat those calls once
    /// per window's context. This helper makes that safe to do from outside the window's
    /// own render loop (e.g. from a "theme changed" callback firing while a different
    /// window's context is current) without leaving the wrong context active afterward.
    /// </summary>
    public unsafe void WithContextCurrent(Action action)
    {
        if (ImGuiContext.Handle == null || action == null)
            return;

        ImGuiContextPtr previous = ImGui.GetCurrentContext();
        ImGui.SetCurrentContext(ImGuiContext);

        action();

        if (previous.Handle != null)
            ImGui.SetCurrentContext(previous);
    }

    private unsafe void FrameBufferResizeCallback(WindowHandle* windowHandle, int width, int height)
    {
        WindowWidth = width;
        WindowHeight = height;
    }

    /// <summary>
    /// Creates a visible window with its own GL context.
    /// Used for the main application window.
    /// </summary>
    protected unsafe Window(int width, int height, string title, Glfw glfw, GL gl = null, bool visible = true,
                            bool scaleToMonitor = false)
    {
        Glfw = glfw;
        _title = title;

        if (!visible)
            Glfw.WindowHint(WindowHintBool.Visible, false);

        Glfw.WindowHint(ScaleToMonitor, scaleToMonitor);
        windowHandle = Glfw.CreateWindow(width, height, title, null, null);
        Glfw.WindowHint(ScaleToMonitor, false);

        if (!visible)
            Glfw.WindowHint(WindowHintBool.Visible, true);

        _gl = gl;

        WindowWidth = width;
        WindowHeight = height;

        if (windowHandle != null)
            Glfw.GetFramebufferSize(windowHandle, out WindowWidth, out WindowHeight);
        if (windowHandle != null) Glfw.SetFramebufferSizeCallback(windowHandle, FrameBufferResizeCallback);
    }

    /// <summary>
    /// Creates a window that shares the GL context of <paramref name="shareWith"/>.
    /// The window starts hidden; call <see cref="Show"/> to make it visible.
    /// Use this for all secondary windows (camera view, render output, etc.) so
    /// they can access textures and FBOs created on the main context.
    /// </summary>
    protected unsafe Window(int width, int height, string title, Glfw glfw, GL gl,
                         WindowHandle* shareWith)
    {
        Glfw = glfw;
        _title = title;

        // Start hidden — caller decides when to show it.
        Glfw.WindowHint(WindowHintBool.Visible, false);
        Glfw.WindowHint(ScaleToMonitor, true);
        windowHandle = Glfw.CreateWindow(width, height, title, null, shareWith);
        Glfw.WindowHint(ScaleToMonitor, false);
        // Reset the visible hint so subsequent windows aren't affected.
        Glfw.WindowHint(WindowHintBool.Visible, true);

        _gl = gl;

        WindowWidth = width;
        WindowHeight = height;

        if (windowHandle != null)
            Glfw.GetFramebufferSize(windowHandle, out WindowWidth, out WindowHeight);
        Glfw.SetFramebufferSizeCallback(windowHandle, FrameBufferResizeCallback);
    }

    // Never attach a Vulkan/DXGI swapchain to a window which already owns a WGL drawable.
    // Keep that (still hidden) window for legacy rendering and camera context sharing.
    internal unsafe void EnableVeldridPresentation(Veldrid.GraphicsBackend backend)
    {
        if (ImGuiContext.Handle != null || VeldridContext.IsInitialized)
            throw new InvalidOperationException("Select the presentation backend before initializing ImGui.");
        Glfw.MakeContextCurrent(windowHandle);
        Glfw.GetWindowSize(windowHandle, out int w, out int h);
        Glfw.GetWindowPos(windowHandle, out int x, out int y);
        Glfw.WindowHint(WindowHintBool.Visible, false);
        Glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.NoApi);
        WindowHandle* candidate;
        try { candidate = Glfw.CreateWindow(w, h, _title, null, null); }
        finally
        {
            Glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.OpenGL);
            Glfw.WindowHint(WindowHintBool.Visible, true);
        }
        if (candidate == null) throw new InvalidOperationException("GLFW could not create the native presentation window.");
        try
        {
            Glfw.SetWindowPos(candidate, x, y);
            Glfw.GetFramebufferSize(candidate, out int width, out int height);
            var chain = new Veldrid.SwapchainDescription(VeldridContext.CreateSwapchainSource(Glfw, candidate),
                (uint)Math.Max(1, width), (uint)Math.Max(1, height), null, false);
            VeldridContext.CreateSceneRenderer(_gl, backend, chain);
            Glfw.SetFramebufferSizeCallback(candidate, FrameBufferResizeCallback);
            Glfw.SetFramebufferSizeCallback(windowHandle, null);
            _compatibilityContext = windowHandle;
            windowHandle = candidate;
            _presenter = VeldridContext.Presenter;
            WindowWidth = width;
            WindowHeight = height;
            if (_icon != null) SetWindowIcon(_icon);
        }
        catch
        {
            if (_compatibilityContext != null)
            {
                windowHandle = _compatibilityContext;
                _compatibilityContext = null;
                _presenter = null;
                Glfw.SetFramebufferSizeCallback(windowHandle, FrameBufferResizeCallback);
            }
            VeldridContext.Dispose();
            Glfw.DestroyWindow(candidate);
            throw;
        }
    }

    /// <summary>Makes the OS window visible.</summary>
    public unsafe void Show() => Glfw.ShowWindow(windowHandle);

    /// <summary>Hides the OS window without destroying it.</summary>
    public unsafe void Hide() => Glfw.HideWindow(windowHandle);

    /// <summary>Returns true if the OS close button has been pressed.</summary>
    public unsafe bool ShouldClose => Glfw.WindowShouldClose(windowHandle);

    /// <summary>
    /// Creates an independent ImGui context for this window and fully initialises
    /// both the GLFW and OpenGL3 backends against this window's GLFW handle.
    /// Each window that calls this owns its own context; <see cref="Render"/> sets
    /// it current at the start of every frame so windows never interfere.
    /// </summary>
    /// <param name="iniFilename">
    /// Absolute path this context should use for its imgui.ini (docking/window layout)
    /// settings, or <c>null</c> to disable ini load/save entirely for this context.
    /// Every window created via <see cref="Window"/> gets its own independent ImGui
    /// context, but Dear ImGui's default <c>io.IniFilename</c> is the bare relative
    /// name <c>"imgui.ini"</c> for every context. Left unset, every window in the
    /// process (startup splash, main window, camera window, ...) would silently read
    /// from and autosave to that same relative-to-CWD file, racing each other and
    /// making "is this the first launch" checks unreliable. Callers must pass an
    /// explicit absolute path (for windows whose layout should persist) or explicit
    /// <c>null</c> (for windows that have no dockable layout to persist) so only one
    /// context ever owns a given ini file.
    /// </param>
    public unsafe void SetupImgui(string? iniFilename)
    {
        ImGuiContext = ImGui.CreateContext();
        ImGui.SetCurrentContext(ImGuiContext);
        
        io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        io.ConfigFlags |= ImGuiConfigFlags.ViewportsEnable;
        io.ConfigWindowsMoveFromTitleBarOnly = true;
        io.ConfigDpiScaleFonts = true;
        io.ConfigDpiScaleViewports = true;

        // io.IniFilename is a raw byte* that Dear ImGui reads from directly (on
        // NewFrame()/autosave) without ever copying it, so the buffer must be
        // allocated on the unmanaged heap and kept alive - see _iniFilenameBuffer.
        // Passing null disables ini load/save entirely for this context.
        _iniFilenameBuffer = iniFilename != null
            ? (byte*)Marshal.StringToCoTaskMemUTF8(iniFilename)
            : null;
        io.IniFilename = _iniFilenameBuffer;

        UiTheme.SetupDefaultFont(io);
        UiTheme.ApplyModernMetrics(ImGui.GetStyle());
        UiTheme.ApplyTheme(UiTheme.ThemePreset.Darker, UiTheme.AccentPreset.Purple);
        _unscaledStyle = *ImGui.GetStyle().Handle;
        
        InitializeImguiBackends();
    }

    private unsafe void InitializeImguiBackends()
    {
        ImGuiImplGLFW.SetCurrentContext(ImGuiContext);
        IntPtr nativeHandleValue = (IntPtr)windowHandle;
        var platformWindow = Unsafe.BitCast<IntPtr, GLFWwindowPtr>(nativeHandleValue);
        if (_presenter == null)
        {
            ImGuiImplGLFW.InitForOpenGL(platformWindow, true);
            ImGuiImplOpenGL3.SetCurrentContext(ImGuiContext);
            ImGuiImplOpenGL3.Init("#version 150");
        }
        else
        {
            if (!ImGuiImplGLFW.InitForOther(platformWindow, true))
                throw new InvalidOperationException("GLFW ImGui initialization failed for native presentation.");
            _presenter.Attach();
        }
        UpdateDpiScale();

        // Detached panels may be on a different monitor from their parent context.
        _viewportChangedCallback = viewport => ApplyDpiScale(viewport->DpiScale);
        var platform = ImGui.GetPlatformIO();
        platform.PlatformOnChangedViewport =
            (void*)Marshal.GetFunctionPointerForDelegate(_viewportChangedCallback);
    }

    public virtual unsafe void Render()
    {
        using (FrameProfiler.Shared.Measure(ProfileStage.UiSetup))
        {
            SetContextCurrent();

            Glfw.MakeContextCurrent(GlContextHandle);
            if (_presenter == null)
            {
                _gl.ClearColor(clearColor.r, clearColor.g, clearColor.b, clearColor.a);
                _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                ImGuiImplOpenGL3.NewFrame();
            }
            ImGuiImplGLFW.NewFrame();
            UpdateDpiScale();
            ImGui.NewFrame();
        }

        RenderUi();

        using (FrameProfiler.Shared.Measure(ProfileStage.ImGuiDraw))
        {
            ImGui.Render();
            if (_presenter == null) ImGuiImplOpenGL3.RenderDrawData(ImGui.GetDrawData());
        }

        if (_presenter != null)
        {
            try
            {
                if ((io.ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0)
                {
                    using var platformTiming = FrameProfiler.Shared.Measure(ProfileStage.PlatformWindows);
                    // GLFW creates detached windows with the process's current client API hint.
                    Glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.NoApi);
                    try { ImGui.UpdatePlatformWindows(); }
                    finally { Glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.OpenGL); }
                }
                using var swap = FrameProfiler.Shared.Measure(ProfileStage.SwapBuffers);
                _presenter.Present(Glfw, new Veldrid.RgbaFloat(ClearR, ClearG, ClearB, ClearA));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[Veldrid] Editor presentation failed: {ex}. Restoring OpenGL presentation.");
                RestoreOpenGlPresentation();
            }
            return;
        }
        if ((io.ConfigFlags & ImGuiConfigFlags.ViewportsEnable) != 0)
        {
            using var platformTiming = FrameProfiler.Shared.Measure(ProfileStage.PlatformWindows);
            ImGui.UpdatePlatformWindows();
            ImGui.RenderPlatformWindowsDefault();
            Glfw.MakeContextCurrent(windowHandle);
        }
        using (FrameProfiler.Shared.Measure(ProfileStage.SwapBuffers))
            Glfw.SwapBuffers(windowHandle);
    }

    private unsafe void RestoreOpenGlPresentation()
    {
        var old = windowHandle;
        bool visible = Glfw.GetWindowAttrib(old, WindowAttributeGetter.Visible);
        bool maximized = Glfw.GetWindowAttrib(old, WindowAttributeGetter.Maximized);
        Glfw.GetWindowPos(old, out int x, out int y);
        Glfw.GetWindowSize(old, out int w, out int h);
        Glfw.MakeContextCurrent(_compatibilityContext);
        _presenter!.Detach();
        ImGuiImplGLFW.Shutdown();
        VeldridContext.Dispose();
        _presenter = null;
        windowHandle = _compatibilityContext;
        _compatibilityContext = null;
        Glfw.SetWindowTitle(windowHandle, _title);
        Glfw.SetWindowPos(windowHandle, x, y);
        Glfw.SetWindowSize(windowHandle, w, h);
        if (maximized) Glfw.MaximizeWindow(windowHandle);
        Glfw.SetFramebufferSizeCallback(windowHandle, FrameBufferResizeCallback);
        Glfw.GetFramebufferSize(windowHandle, out WindowWidth, out WindowHeight);
        InitializeImguiBackends();
        OnPresentationWindowRestored(old);
        Glfw.DestroyWindow(old);
        if (visible) Show();
    }

    protected virtual unsafe void OnPresentationWindowRestored(WindowHandle* old) { }

    /// <summary>
    /// Tears down the ImGui backends and destroys the ImGui context for this window.
    /// Must be called while the shared GL context is still alive (i.e. before the
    /// owning GLFW window is destroyed) and while GLFW is still initialised.
    /// Idempotent: safe to call more than once.
    /// </summary>
    public unsafe void ShutdownImgui()
    {
        if (ImGuiContext.Handle == null)
            return;

        ImGui.SetCurrentContext(ImGuiContext);
        ImGuiImplGLFW.SetCurrentContext(ImGuiContext);
        if (_presenter == null)
        {
            ImGuiImplOpenGL3.SetCurrentContext(ImGuiContext);
            ImGuiImplOpenGL3.Shutdown();
        }
        else _presenter.Detach();
        ImGuiImplGLFW.Shutdown();
        ImGui.DestroyContext(ImGuiContext);
        // Queued native window callbacks must not use the destroyed context.
        ImGuiImplGLFW.SetCurrentContext(default);
        ImGuiImplOpenGL3.SetCurrentContext(default);

        ImGuiContext = default;
        _viewportChangedCallback = null;
        _dpiScale = 0;

        if (_iniFilenameBuffer != null)
        {
            Marshal.FreeCoTaskMem((IntPtr)_iniFilenameBuffer);
            _iniFilenameBuffer = null;
        }
    }

    protected virtual void RenderUi()
    {
        
    }

    public virtual void SetGL(GL gl)
    {
        _gl = gl;
    }

    public void SetClearColor(vec4 color)
    {
        clearColor = color;
    }
    
    public unsafe void CenterWindow()
    {
        Monitor* monitor = Glfw.GetPrimaryMonitor();
        VideoMode* mode = Glfw.GetVideoMode(monitor);

        int monitorX, monitorY;
        Glfw.GetMonitorPos(monitor, out monitorX, out monitorY);
        
        int windowWidth, windowHeight;
        Glfw.GetWindowSize(windowHandle, out windowWidth, out windowHeight);
        
        int centerX = monitorX + (mode->Width - windowWidth) / 2;
        int centerY = monitorY + (mode->Height - windowHeight) / 2;
        
        Glfw.SetWindowPos(windowHandle, centerX, centerY);
    }

    public ImageResult LoadEmbeddedImage(string resourceName)
    {
        Assembly assembly = Assembly.GetExecutingAssembly();

        using Stream? stream = assembly.GetManifestResourceStream($"MineImatorSimplyRemade.assets.img.{resourceName}.png");
        if (stream == null)
        {
            throw new FileNotFoundException($"Embedded resource {resourceName} not found");
        }
            
        ImageResult imageResult = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            
        return imageResult;
    }

    public unsafe void SetWindowIcon(ImageResult imageResult)
    {
        _icon = imageResult;
        if (imageResult.Comp != ColorComponents.RedGreenBlueAlpha)
        {
            throw new NotSupportedException("Only RedGreenBlueAlpha is supported for window icons");
        }

        fixed (byte* ptr = imageResult.Data)
        {
            Image image = new Image
            {
                Width = imageResult.Width,
                Height = imageResult.Height,
                Pixels = ptr,
            };
            
            Glfw.SetWindowIcon(windowHandle, 1, &image);
        }
    }

    public unsafe void SetWindowTitle(string title)
    {
        _title = title;
        Glfw.SetWindowTitle(windowHandle, title);
    }

    public virtual unsafe void Dispose()
    {
        // ShutdownImgui() -> ImGuiImplOpenGL3.Shutdown() deletes this window's
        // GL objects (shader program, VBO/VAO, font texture) via raw GL calls
        // that operate on whatever context is CURRENTLY bound on this thread -
        // not necessarily this window's own context. Every GL context numbers
        // its objects independently starting from 1, so two unrelated windows'
        // "first shader program ever created" can both end up with the same ID
        // (e.g. both land on program 3). If Dispose() is called while a
        // DIFFERENT window's context happens to be current (as main.cs does
        // for the startup splash window, which is disposed while the main
        // window's context is active), the delete calls silently corrupt that
        // other context's same-numbered objects instead of this window's own -
        // e.g. wiping out the main viewport's pick shader program.
        // Switching to this window's own context first (and restoring whatever
        // was current afterward) makes cleanup target the right objects
        // regardless of what the caller forgot to do.
        var previousContext = Glfw.GetCurrentContext();
        Glfw.MakeContextCurrent(GlContextHandle);
        ShutdownImgui();
        if (_presenter != null) VeldridContext.Dispose();
        if (previousContext == GlContextHandle) previousContext = null;
        Glfw.DestroyWindow(windowHandle);
        if (_compatibilityContext != null) Glfw.DestroyWindow(_compatibilityContext);
        if (previousContext != null)
            Glfw.MakeContextCurrent(previousContext);
    }
}
