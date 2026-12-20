using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.OpenGL3;
using Hexa.NET.ImGui.Backends.SDL2;
using Silk.NET.OpenGL;
using StbImageSharp;
using Veldrid.Sdl2;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.graphics;

namespace MineImatorSimplyRemade.core.window;

public class Window : IDisposable
{
    private static Window? _renderingUiWindow;
    [StructLayout(LayoutKind.Explicit, Size = 56)]
    private struct SdlPreciseMouseWheelFields
    {
        [FieldOffset(28)] public float X;
        [FieldOffset(32)] public float Y;
    }

    private readonly SdlGlContext _glContext;
    private Sdl2Window? _presentationWindow;
    protected Sdl2Window windowHandle => _presentationWindow ?? _glContext.Window;
    public Sdl2Window WindowHandle => windowHandle;
    internal SdlGlContext GlContext => _glContext;
    internal Sdl2Window GlContextHandle => _glContext.Window;
    private VeldridImGuiRenderer? _presenter;
    private string _title;
    private ImageResult? _icon;
    private bool _shouldClose;
    private bool _showAfterNextFrame;
    private bool _globalEventsRegistered;
    private bool _propertyValueDragRequested;
    private bool _propertyValueMouseCaptured;
    private bool _propertyDragStartPositionValid;
    private System.Numerics.Vector2 _propertyDragMousePosition;
    private System.Numerics.Vector2 _propertyDragStartMousePosition;
    private System.Numerics.Vector2 _propertyDragRestoreMousePosition;
    private readonly Action<SDL_Event> _windowEventTarget;
    private readonly Action<SDL_Event> _globalEventTarget;
    public int WindowWidth, WindowHeight;
    
    private GL _gl;
    public bool HasPresentedFrame { get; private set; }
    public GL GL => _gl;
    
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
            ImGuiImplSDL2.SetCurrentContext(ImGuiContext);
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

    private void UpdateWindowSize()
    {
        (WindowWidth, WindowHeight) = SdlPlatform.GetDrawableSize(windowHandle.SdlWindowHandle);
    }

    /// <summary>
    /// Creates a visible window with its own GL context.
    /// Used for the main application window.
    /// </summary>
    protected Window(int width, int height, string title, GL? gl = null, bool visible = true,
        int major = 3, int minor = 3, bool resizable = true, SdlGlContext? shareWith = null, bool allowHighDpi = false)
    {
        _title = title;
        _gl = gl!;
        _windowEventTarget = HandleWindowEvent;
        _globalEventTarget = HandleGlobalEvent;
        _glContext = SdlGlContext.TryCreate(title, width, height, major, minor, visible, shareWith, resizable, allowHighDpi)
            ?? throw new InvalidOperationException($"SDL could not create an OpenGL {major}.{minor} window: {SdlPlatform.GetError()}");
        SdlPlatform.SetEventTarget(_glContext.WindowHandle, _windowEventTarget);
        UpdateWindowSize();
    }

    // Never attach a Vulkan/DXGI swapchain to a window which already owns a WGL drawable.
    // Keep that (still hidden) window for legacy rendering and camera context sharing.
    internal unsafe void EnableVeldridPresentation(Veldrid.GraphicsBackend backend)
    {
        if (ImGuiContext.Handle != null || VeldridContext.IsInitialized)
            throw new InvalidOperationException("Select the presentation backend before initializing ImGui.");
        _glContext.MakeCurrent();
        IntPtr compatibilityWindow = _glContext.WindowHandle;
        bool wasVisible = SdlPlatform.IsWindowVisible(compatibilityWindow);
        var (x, y) = SdlPlatform.GetWindowPosition(compatibilityWindow);
        var (w, h) = SdlPlatform.GetWindowSize(compatibilityWindow);
        SDL_WindowFlags flags = SDL_WindowFlags.Hidden | SDL_WindowFlags.Resizable | SDL_WindowFlags.AllowHighDpi;
        if (backend == Veldrid.GraphicsBackend.Vulkan) flags |= (SDL_WindowFlags)0x10000000;
        Sdl2Window candidate = SdlPlatform.CreateWindow(_title, x, y, w, h, flags);
        try
        {
            SdlPlatform.SetEventTarget(candidate.SdlWindowHandle, _windowEventTarget);
            var (width, height) = SdlPlatform.GetDrawableSize(candidate.SdlWindowHandle);
            var chain = new Veldrid.SwapchainDescription(VeldridContext.CreateSwapchainSource(candidate.SdlWindowHandle),
                (uint)Math.Max(1, width), (uint)Math.Max(1, height), null, false);
            VeldridContext.CreateSceneRenderer(_gl, backend, chain);
            _presentationWindow = candidate;
            _presenter = VeldridContext.Presenter;
            WindowWidth = width;
            WindowHeight = height;
            if (_icon != null) SetWindowIcon(_icon);
            SdlPlatform.HideWindow(compatibilityWindow);
            if (wasVisible) Show();
        }
        catch
        {
            SdlPlatform.SetEventTarget(candidate.SdlWindowHandle, null);
            VeldridContext.Dispose();
            SdlPlatform.DestroyWindow(candidate);
            throw;
        }
    }

    /// <summary>Makes the OS window visible.</summary>
    public void Show() => SdlPlatform.ShowWindow(windowHandle.SdlWindowHandle);

    /// <summary>Shows the window after its next successfully presented frame.</summary>
    public void ShowAfterNextFrame() => _showAfterNextFrame = true;

    private void OnFramePresented()
    {
        HasPresentedFrame = true;
        if (!_showAfterNextFrame) return;
        _showAfterNextFrame = false;
        Show();
    }

    /// <summary>Hides the OS window without destroying it.</summary>
    public void Hide() => SdlPlatform.HideWindow(windowHandle.SdlWindowHandle);

    /// <summary>Returns true if the OS close button has been pressed.</summary>
    public bool ShouldClose => _shouldClose;

    public void SetCloseRequested(bool requested) => _shouldClose = requested;

    /// <summary>
    /// Creates an independent ImGui context for this window and fully initialises
    /// both the SDL2 and OpenGL3 backends against this window's SDL handle.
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
        ImGuiImplSDL2.SetCurrentContext(ImGuiContext);
        var platformWindow = Unsafe.BitCast<IntPtr, SDLWindowPtr>(windowHandle.SdlWindowHandle);
        if (_presenter == null)
        {
            if (!ImGuiImplSDL2.InitForOpenGL(platformWindow, (void*)_glContext.Context))
                throw new InvalidOperationException("SDL2 ImGui initialization failed for OpenGL.");
            ImGuiImplOpenGL3.SetCurrentContext(ImGuiContext);
            ImGuiImplOpenGL3.Init("#version 150");
        }
        else
        {
            bool initialized = VeldridContext.GraphicsDevice?.BackendType switch
            {
                Veldrid.GraphicsBackend.Vulkan => ImGuiImplSDL2.InitForVulkan(platformWindow),
                _ => ImGuiImplSDL2.InitForOther(platformWindow)
            };
            if (!initialized)
                throw new InvalidOperationException("SDL2 ImGui initialization failed for native presentation.");
            _presenter.Attach();
        }
        SdlPlatform.AddGlobalEventTarget(_globalEventTarget);
        _globalEventsRegistered = true;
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

            _glContext.MakeCurrent();
            if (_presenter == null)
            {
                _gl.ClearColor(clearColor.r, clearColor.g, clearColor.b, clearColor.a);
                _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                ImGuiImplOpenGL3.NewFrame();
            }
            ImGuiImplSDL2.NewFrame();
            UpdateDpiScale();
            ImGui.NewFrame();
        }

        _propertyValueDragRequested = false;
        _renderingUiWindow = this;
        try
        {
            RenderUi();
        }
        finally
        {
            _renderingUiWindow = null;
            UpdatePropertyValueMouseCapture();
        }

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
                    ImGui.UpdatePlatformWindows();
                }
                using var swap = FrameProfiler.Shared.Measure(ProfileStage.SwapBuffers);
                if (_presenter.Present(windowHandle.SdlWindowHandle,
                        new Veldrid.RgbaFloat(ClearR, ClearG, ClearB, ClearA)))
                    OnFramePresented();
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
            _glContext.MakeCurrent();
        }
        using (FrameProfiler.Shared.Measure(ProfileStage.SwapBuffers))
            _glContext.SwapBuffers();
        OnFramePresented();
    }

    internal static void ObservePropertyValueDrag()
    {
        Window? window = _renderingUiWindow;
        if (window == null) return;

        bool mouseDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        bool itemActive = ImGui.IsItemActive();
        if (!mouseDown)
        {
            window._propertyDragStartPositionValid = false;
            return;
        }

        if (!itemActive || ImGui.GetIO().WantTextInput)
        {
            if (!window._propertyValueMouseCaptured)
                window._propertyDragStartPositionValid = false;
            return;
        }

        if (!window._propertyValueMouseCaptured && !ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            if (!window._propertyDragStartPositionValid)
            {
                window._propertyDragStartMousePosition = ImGui.GetIO().MousePos;
                window._propertyDragStartPositionValid = true;
            }
            return;
        }

        if (!ImGui.IsMouseDragging(ImGuiMouseButton.Left)) return;

        if (!window._propertyDragStartPositionValid)
        {
            window._propertyDragStartMousePosition = ImGui.GetIO().MousePos;
            window._propertyDragStartPositionValid = true;
        }
        window._propertyValueDragRequested = true;
    }

    private void UpdatePropertyValueMouseCapture()
    {
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            _propertyDragStartPositionValid = false;

        bool freeFlyActive = MineImatorSimplyRemade.core.Input.IsAnyFreeFlyActive;
        bool hasFocus = SdlPlatform.HasInputFocus(windowHandle.SdlWindowHandle);
        bool captureRequested = _propertyValueDragRequested && ImGui.IsMouseDown(ImGuiMouseButton.Left) &&
                                !freeFlyActive && hasFocus;

        if (_propertyValueMouseCaptured)
        {
            if (!captureRequested)
                EndPropertyValueMouseCapture(restoreCursor: hasFocus && !freeFlyActive);
            return;
        }

        if (!captureRequested) return;

        var io = ImGui.GetIO();
        _propertyDragMousePosition = io.MousePos;
        System.Numerics.Vector2 restorePosition = _propertyDragStartPositionValid
            ? _propertyDragStartMousePosition
            : io.MousePos;
        _propertyDragRestoreMousePosition = restorePosition - ImGui.GetMainViewport().Pos;
        if (!SdlPlatform.TrySetRelativeMouseMode(true)) return;

        SdlPlatform.TakeRelativeMouseMotion();
        _propertyValueMouseCaptured = true;
        _propertyDragStartPositionValid = false;
    }

    private void EndPropertyValueMouseCapture(bool restoreCursor)
    {
        if (!_propertyValueMouseCaptured) return;

        _propertyValueMouseCaptured = false;
        _propertyDragStartPositionValid = false;
        if (!MineImatorSimplyRemade.core.Input.IsAnyFreeFlyActive && !SdlPlatform.TrySetRelativeMouseMode(false))
            Console.Error.WriteLine($"[Input] Could not release property-value mouse capture: {SdlPlatform.GetError()}");

        if (restoreCursor && !MineImatorSimplyRemade.core.Input.IsAnyFreeFlyActive)
            SdlPlatform.WarpMouseInWindow(windowHandle.SdlWindowHandle,
                (int)_propertyDragRestoreMousePosition.X, (int)_propertyDragRestoreMousePosition.Y);
    }

    private void RestoreOpenGlPresentation()
    {
        EndPropertyValueMouseCapture(restoreCursor: true);
        Sdl2Window old = windowHandle;
        IntPtr oldHandle = old.SdlWindowHandle;
        bool visible = SdlPlatform.IsWindowVisible(oldHandle);
        bool maximized = SdlPlatform.IsWindowMaximized(oldHandle);
        var (x, y) = SdlPlatform.GetWindowPosition(oldHandle);
        var (w, h) = SdlPlatform.GetWindowSize(oldHandle);
        _glContext.MakeCurrent();
        _presenter!.Detach();
        ImGuiImplSDL2.Shutdown();
        VeldridContext.Dispose();
        _presenter = null;
        SdlPlatform.SetEventTarget(oldHandle, null);
        _presentationWindow = null;
        SdlPlatform.DestroyWindow(old);
        IntPtr restoredHandle = _glContext.WindowHandle;
        SdlPlatform.SetWindowTitle(restoredHandle, _title);
        SdlPlatform.SetWindowPosition(restoredHandle, x, y);
        SdlPlatform.SetWindowSize(restoredHandle, w, h);
        if (maximized) SdlPlatform.MaximizeWindow(restoredHandle);
        UpdateWindowSize();
        InitializeImguiBackends();
        OnPresentationWindowRestored(oldHandle);
        if (visible) Show();
    }

    protected virtual void OnPresentationWindowRestored(IntPtr old) { }

    /// <summary>
    /// Tears down the ImGui backends and destroys the ImGui context for this window.
    /// Must be called while the shared GL context is still alive and SDL is still initialised.
    /// Idempotent: safe to call more than once.
    /// </summary>
    public unsafe void ShutdownImgui()
    {
        if (ImGuiContext.Handle == null)
            return;

        EndPropertyValueMouseCapture(restoreCursor: true);
        if (_presenter == null) _glContext.MakeCurrent();
        ImGui.SetCurrentContext(ImGuiContext);
        ImGuiImplSDL2.SetCurrentContext(ImGuiContext);
        if (_presenter == null)
        {
            ImGuiImplOpenGL3.SetCurrentContext(ImGuiContext);
            ImGuiImplOpenGL3.Shutdown();
        }
        else _presenter.Detach();
        ImGuiImplSDL2.Shutdown();
        ImGui.DestroyContext(ImGuiContext);
        // Queued native window callbacks must not use the destroyed context.
        ImGuiImplSDL2.SetCurrentContext(default);
        ImGuiImplOpenGL3.SetCurrentContext(default);
        if (_globalEventsRegistered)
        {
            SdlPlatform.RemoveGlobalEventTarget(_globalEventTarget);
            _globalEventsRegistered = false;
        }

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
    
    public void CenterWindow()
    {
        var display = SdlPlatform.GetDisplayUsableBounds(0);
        var (windowWidth, windowHeight) = SdlPlatform.GetWindowSize(windowHandle.SdlWindowHandle);
        SdlPlatform.SetWindowPosition(windowHandle.SdlWindowHandle,
            display.X + (display.W - windowWidth) / 2, display.Y + (display.H - windowHeight) / 2);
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

        SdlPlatform.SetWindowIcon(windowHandle.SdlWindowHandle, imageResult.Data, imageResult.Width, imageResult.Height);
    }

    public void SetWindowTitle(string title)
    {
        _title = title;
        SdlPlatform.SetWindowTitle(windowHandle.SdlWindowHandle, title);
    }

    public virtual void Dispose()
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
        EndPropertyValueMouseCapture(restoreCursor: true);
        IntPtr previousContext = SdlGlContext.CurrentContext;
        IntPtr previousWindow = SdlPlatform.CurrentGlWindow;
        _glContext.MakeCurrent();
        ShutdownImgui();
        if (_presenter != null) VeldridContext.Dispose();
        if (_presentationWindow != null)
        {
            SdlPlatform.SetEventTarget(_presentationWindow.SdlWindowHandle, null);
            SdlPlatform.DestroyWindow(_presentationWindow);
            _presentationWindow = null;
        }
        IntPtr ownContext = _glContext.Context;
        SdlPlatform.SetEventTarget(_glContext.WindowHandle, null);
        _glContext.Dispose();
        if (previousContext != IntPtr.Zero && previousContext != ownContext)
            Sdl2Native.SDL_GL_MakeCurrent(previousWindow, previousContext);
    }

    private void HandleWindowEvent(SDL_Event ev)
    {
        if (ev.type == SDL_EventType.WindowEvent)
        {
            SDL_WindowEvent windowEvent = Unsafe.As<SDL_Event, SDL_WindowEvent>(ref ev);
            if (windowEvent.@event == SDL_WindowEventID.Close) _shouldClose = true;
            else if (windowEvent.@event == SDL_WindowEventID.FocusLost)
                EndPropertyValueMouseCapture(restoreCursor: false);
            else if (windowEvent.@event is SDL_WindowEventID.Resized or SDL_WindowEventID.SizeChanged)
                UpdateWindowSize();
        }
        OnSdlEvent(ev);
        ProcessImGuiEvent(ev);
    }

    private void HandleGlobalEvent(SDL_Event ev)
    {
        if (ev.type == SDL_EventType.Quit) _shouldClose = true;
        OnSdlEvent(ev);
        ProcessImGuiEvent(ev);
    }

    protected virtual void OnSdlEvent(SDL_Event ev) { }

    private unsafe void ProcessImGuiEvent(SDL_Event ev)
    {
        if (ImGuiContext.Handle == null) return;
        ImGuiContextPtr previous = ImGui.GetCurrentContext();
        ImGui.SetCurrentContext(ImGuiContext);
        ImGuiImplSDL2.SetCurrentContext(ImGuiContext);
        if (_propertyValueMouseCaptured && ev.type == SDL_EventType.MouseMotion)
        {
            SDL_MouseMotionEvent motion = Unsafe.As<SDL_Event, SDL_MouseMotionEvent>(ref ev);
            _propertyDragMousePosition += new System.Numerics.Vector2(motion.xrel, motion.yrel);
            ImGui.GetIO().AddMousePosEvent(_propertyDragMousePosition.X, _propertyDragMousePosition.Y);
            if (previous != ImGuiContext)
            {
                ImGui.SetCurrentContext(previous);
                ImGuiImplSDL2.SetCurrentContext(previous);
            }
            return;
        }
        if (!SdlPlatform.SupportsPreciseMouseWheel && ev.type == SDL_EventType.MouseWheel)
        {
            ref SDL_MouseWheelEvent wheel = ref Unsafe.As<SDL_Event, SDL_MouseWheelEvent>(ref ev);
            int x = wheel.x;
            int y = wheel.y;
            ref SdlPreciseMouseWheelFields precise = ref Unsafe.As<SDL_Event, SdlPreciseMouseWheelFields>(ref ev);
            precise.X = x;
            precise.Y = y;
        }
        ref Hexa.NET.ImGui.Backends.SDL2.SDLEvent backendEvent =
            ref Unsafe.As<SDL_Event, Hexa.NET.ImGui.Backends.SDL2.SDLEvent>(ref ev);
        ImGuiImplSDL2.ProcessEvent(ref backendEvent);
        if (previous != ImGuiContext)
        {
            ImGui.SetCurrentContext(previous);
            ImGuiImplSDL2.SetCurrentContext(previous);
        }
    }
}
