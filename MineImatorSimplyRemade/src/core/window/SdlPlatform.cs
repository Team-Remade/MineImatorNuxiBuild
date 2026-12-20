using System.Runtime.InteropServices;
using System.Text;
using Veldrid.Sdl2;

namespace MineImatorSimplyRemade.core.window;

/// <summary>
/// Process-wide SDL2 state behind every window, OpenGL context and ImGui platform window. Windows are Veldrid
/// <see cref="Sdl2Window"/> instances and the native library is the SDL2 runtime that ships with Veldrid.SDL2;
/// entry points Veldrid does not bind are resolved from that same library. Call everything from the thread that
/// called <see cref="Initialize"/>.
/// </summary>
public static unsafe class SdlPlatform
{
    private static bool _initialized;
    private static readonly List<Sdl2Window> Windows = new();
    private static readonly HashSet<Sdl2Window> Destroying = new(ReferenceEqualityComparer.Instance);
    private static readonly Dictionary<IntPtr, SDL_WindowFlags> WindowFlags = new();
    private static readonly Dictionary<uint, Action<SDL_Event>> EventTargets = new();
    private static readonly List<Action<SDL_Event>> GlobalTargets = new();
    private const uint DwmwaUseImmersiveDarkMode = 20;
    private const uint DwmwaUseImmersiveDarkModeLegacy = 19;

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref int value, uint valueSize);

    // SDL 2.0.8 functions that Veldrid.SDL2 does not expose.
    private static delegate* unmanaged[Cdecl]<int, SdlRect*, int> _getDisplayUsableBounds;
    private static delegate* unmanaged[Cdecl]<int, float*, float*, float*, int> _getDisplayDpi;
    private static delegate* unmanaged[Cdecl]<int*, int*, uint> _getGlobalMouseState;
    private static delegate* unmanaged[Cdecl]<int, int, int> _warpMouseGlobal;
    private static delegate* unmanaged[Cdecl]<int, int> _setRelativeMouseMode;
    private static delegate* unmanaged[Cdecl]<IntPtr> _getKeyboardFocus;
    private static delegate* unmanaged[Cdecl]<IntPtr> _getMouseFocus;
    private static delegate* unmanaged[Cdecl]<void> _startTextInput;
    private static delegate* unmanaged[Cdecl]<SdlRect*, void> _setTextInputRect;
    private static delegate* unmanaged[Cdecl]<void*, int, int, int, int, uint, uint, uint, uint, IntPtr> _createRgbSurfaceFrom;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _freeSurface;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> _setWindowIcon;
    private static delegate* unmanaged[Cdecl]<IntPtr, int> _setWindowInputFocus;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _restoreWindow;
    private static delegate* unmanaged[Cdecl]<uint, IntPtr> _getWindowFromId;
    private static delegate* unmanaged[Cdecl]<uint, int, byte> _eventState;
    private static delegate* unmanaged[Cdecl]<IntPtr, int*, int*, void> _glGetDrawableSize;
    private static delegate* unmanaged[Cdecl]<IntPtr, int*, int*, void> _getWindowSizeInPixels;
    private static delegate* unmanaged[Cdecl]<IntPtr> _glGetCurrentWindow;
    private static delegate* unmanaged[Cdecl]<int*, int*, uint> _getRelativeMouseState;
    private static delegate* unmanaged[Cdecl]<byte*> _getClipboardText;
    private static delegate* unmanaged[Cdecl]<byte*, int> _setClipboardText;
    private static delegate* unmanaged[Cdecl]<byte*> _getCurrentVideoDriver;
    private static delegate* unmanaged[Cdecl]<void> _quit;

    [StructLayout(LayoutKind.Sequential)]
    private struct SdlVersion
    {
        public byte Major;
        public byte Minor;
        public byte Patch;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SdlRect
    {
        public int X, Y, W, H;
    }

    public static bool IsInitialized => _initialized;
    public static bool SupportsPreciseMouseWheel { get; private set; }

    /// <summary>Initializes SDL video and events once per process. Safe to call repeatedly.</summary>
    public static void Initialize()
    {
        if (_initialized) return;
        // ImGui captures the mouse itself while a button is held; let clicks that focus a window also reach it.
        Sdl2Native.SDL_SetHint("SDL_MOUSE_FOCUS_CLICKTHROUGH", "1");
        Sdl2Native.SDL_SetHint("SDL_MOUSE_AUTO_CAPTURE", "0");
        Sdl2Native.SDL_SetHint("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS", "0");
        Sdl2Native.SDL_SetHint("SDL_IME_SHOW_UI", "1");
        Sdl2Native.SDL_SetHint("SDL_VIDEO_X11_NET_WM_BYPASS_COMPOSITOR", "0");
        if (Sdl2Native.SDL_Init(SDLInitFlags.Video) != 0)
            throw new InvalidOperationException($"SDL could not initialize video: {GetError()}");
        IntPtr library = LoadLibrary();
        T* Export<T>(string name) where T : unmanaged =>
            (T*)(NativeLibrary.TryGetExport(library, name, out IntPtr address) ? address : IntPtr.Zero);
        var getVersion = (delegate* unmanaged[Cdecl]<SdlVersion*, void>)Export<byte>("SDL_GetVersion");
        if (getVersion != null)
        {
            SdlVersion version;
            getVersion(&version);
            SupportsPreciseMouseWheel = version.Major > 2 || version.Major == 2 &&
                (version.Minor > 0 || version.Minor == 0 && version.Patch >= 18);
        }
        _getDisplayUsableBounds = (delegate* unmanaged[Cdecl]<int, SdlRect*, int>)Export<byte>("SDL_GetDisplayUsableBounds");
        _getDisplayDpi = (delegate* unmanaged[Cdecl]<int, float*, float*, float*, int>)Export<byte>("SDL_GetDisplayDPI");
        _getGlobalMouseState = (delegate* unmanaged[Cdecl]<int*, int*, uint>)Export<byte>("SDL_GetGlobalMouseState");
        _warpMouseGlobal = (delegate* unmanaged[Cdecl]<int, int, int>)Export<byte>("SDL_WarpMouseGlobal");
        _setRelativeMouseMode = (delegate* unmanaged[Cdecl]<int, int>)Export<byte>("SDL_SetRelativeMouseMode");
        _getKeyboardFocus = (delegate* unmanaged[Cdecl]<IntPtr>)Export<byte>("SDL_GetKeyboardFocus");
        _getMouseFocus = (delegate* unmanaged[Cdecl]<IntPtr>)Export<byte>("SDL_GetMouseFocus");
        _startTextInput = (delegate* unmanaged[Cdecl]<void>)Export<byte>("SDL_StartTextInput");
        _setTextInputRect = (delegate* unmanaged[Cdecl]<SdlRect*, void>)Export<byte>("SDL_SetTextInputRect");
        _createRgbSurfaceFrom = (delegate* unmanaged[Cdecl]<void*, int, int, int, int, uint, uint, uint, uint, IntPtr>)
            Export<byte>("SDL_CreateRGBSurfaceFrom");
        _freeSurface = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export<byte>("SDL_FreeSurface");
        _setWindowIcon = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)Export<byte>("SDL_SetWindowIcon");
        _setWindowInputFocus = (delegate* unmanaged[Cdecl]<IntPtr, int>)Export<byte>("SDL_SetWindowInputFocus");
        _restoreWindow = (delegate* unmanaged[Cdecl]<IntPtr, void>)Export<byte>("SDL_RestoreWindow");
        _getWindowFromId = (delegate* unmanaged[Cdecl]<uint, IntPtr>)Export<byte>("SDL_GetWindowFromID");
        _eventState = (delegate* unmanaged[Cdecl]<uint, int, byte>)Export<byte>("SDL_EventState");
        _glGetDrawableSize = (delegate* unmanaged[Cdecl]<IntPtr, int*, int*, void>)Export<byte>("SDL_GL_GetDrawableSize");
        _getWindowSizeInPixels = (delegate* unmanaged[Cdecl]<IntPtr, int*, int*, void>)Export<byte>("SDL_GetWindowSizeInPixels");
        _glGetCurrentWindow = (delegate* unmanaged[Cdecl]<IntPtr>)Export<byte>("SDL_GL_GetCurrentWindow");
        _getRelativeMouseState = (delegate* unmanaged[Cdecl]<int*, int*, uint>)Export<byte>("SDL_GetRelativeMouseState");
        _getClipboardText = (delegate* unmanaged[Cdecl]<byte*>)Export<byte>("SDL_GetClipboardText");
        _setClipboardText = (delegate* unmanaged[Cdecl]<byte*, int>)Export<byte>("SDL_SetClipboardText");
        _getCurrentVideoDriver = (delegate* unmanaged[Cdecl]<byte*>)Export<byte>("SDL_GetCurrentVideoDriver");
        _quit = (delegate* unmanaged[Cdecl]<void>)Export<byte>("SDL_Quit");
        if (_eventState != null)
        {
            _eventState((uint)SDL_EventType.DropFile, Sdl2Native.SDL_ENABLE);
            _eventState((uint)SDL_EventType.DropBegin, Sdl2Native.SDL_ENABLE);
            _eventState((uint)SDL_EventType.DropComplete, Sdl2Native.SDL_ENABLE);
        }
        Sdl2Events.Subscribe(Dispatch);
        _initialized = true;
    }

    // Veldrid.SDL2 has already loaded the runtime; resolve the same module rather than a second copy.
    private static IntPtr LoadLibrary()
    {
        string[] names = OperatingSystem.IsWindows() ? ["SDL2.dll", "SDL2"]
            : OperatingSystem.IsMacOS() ? ["libsdl2.dylib", "libSDL2.dylib", "libSDL2-2.0.0.dylib"]
            : ["libSDL2-2.0.so.0", "libSDL2-2.0.so", "libSDL2.so"];
        foreach (string name in names)
        {
            if (NativeLibrary.TryLoad(name, typeof(SdlPlatform).Assembly, null, out IntPtr handle) ||
                NativeLibrary.TryLoad(name, typeof(Sdl2Native).Assembly, null, out handle) ||
                NativeLibrary.TryLoad(name, out handle))
                return handle;
        }
        throw new DllNotFoundException("The SDL2 runtime shipped with Veldrid.SDL2 could not be located.");
    }

    /// <summary>Shuts SDL down at application exit. Every window must already be destroyed.</summary>
    public static void Shutdown()
    {
        if (!_initialized) return;
        foreach (var window in Windows.ToArray()) DestroyWindow(window);
        Sdl2Events.Unsubscribe(Dispatch);
        EventTargets.Clear();
        WindowFlags.Clear();
        GlobalTargets.Clear();
        if (_quit != null) _quit();
        _initialized = false;
    }

    public static string GetError()
    {
        byte* error = Sdl2Native.SDL_GetError();
        return error == null ? "unknown SDL error" : Marshal.PtrToStringUTF8((IntPtr)error) ?? "unknown SDL error";
    }

    /// <summary>Creates a tracked window. Its pending events are drained by <see cref="PumpEvents"/>.</summary>
    public static Sdl2Window CreateWindow(string title, int x, int y, int width, int height, SDL_WindowFlags flags)
    {
        Initialize();
        var window = new Sdl2Window(title, x, y, Math.Max(1, width), Math.Max(1, height), flags, threadedProcessing: false);
        if (window.SdlWindowHandle == IntPtr.Zero)
        {
            string error = GetError();
            Destroying.Add(window);
            try { window.Close(); }
            finally { Destroying.Remove(window); }
            throw new InvalidOperationException($"SDL could not create the window '{title}': {error}");
        }
        if (OperatingSystem.IsWindows() && (flags & SDL_WindowFlags.Borderless) == 0)
            SetDarkTitleBar(window.SdlWindowHandle);
        // User close requests never destroy a window; the owner decides from the raw event.
        window.SetCloseRequestedHandler(() => !Destroying.Contains(window));
        Windows.Add(window);
        WindowFlags[window.SdlWindowHandle] = flags;
        return window;
    }

    private static void SetDarkTitleBar(IntPtr window)
    {
        IntPtr handle = GetNativeHandle(window);
        if (handle == IntPtr.Zero) return;

        int enabled = 1;
        try
        {
            if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
        }
        catch (DllNotFoundException)
        {
            // Older or restricted Windows environments may not provide DWM.
        }
        catch (EntryPointNotFoundException)
        {
            // Keep window creation working when the DWM API is unavailable.
        }
    }

    public static void DestroyWindow(Sdl2Window? window)
    {
        if (window == null || !Windows.Remove(window)) return;
        EventTargets.Remove(GetWindowId(window.SdlWindowHandle));
        WindowFlags.Remove(window.SdlWindowHandle);
        if (!window.Exists) return;
        Destroying.Add(window);
        try { window.Close(); }
        finally { Destroying.Remove(window); }
    }

    /// <summary>Routes raw SDL events of one window (by SDL window id) to <paramref name="target"/>.</summary>
    public static void SetEventTarget(IntPtr window, Action<SDL_Event>? target)
    {
        uint id = GetWindowId(window);
        if (id == 0) return;
        if (target == null) EventTargets.Remove(id);
        else EventTargets[id] = target;
    }

    /// <summary>Receives events that carry no window, such as quit requests.</summary>
    public static void AddGlobalEventTarget(Action<SDL_Event> target) => GlobalTargets.Add(target);
    public static void RemoveGlobalEventTarget(Action<SDL_Event> target) => GlobalTargets.Remove(target);

    /// <summary>Polls SDL once, routes every event to its window's target, then drains the tracked windows.</summary>
    public static void PumpEvents()
    {
        if (!_initialized) return;
        Sdl2Events.ProcessEvents();
        // Sdl2Window queues the events of its own window until it is pumped.
        foreach (var window in Windows.ToArray())
            if (window.Exists) window.PumpEvents();
    }

    private static void Dispatch(ref SDL_Event ev)
    {
        uint windowId;
        switch (ev.type)
        {
            case SDL_EventType.WindowEvent:
            case SDL_EventType.KeyDown:
            case SDL_EventType.KeyUp:
            case SDL_EventType.TextEditing:
            case SDL_EventType.TextInput:
            case SDL_EventType.MouseMotion:
            case SDL_EventType.MouseButtonDown:
            case SDL_EventType.MouseButtonUp:
            case SDL_EventType.MouseWheel:
                windowId = ev.windowID;
                break;
            case SDL_EventType.DropBegin:
            case SDL_EventType.DropComplete:
            case SDL_EventType.DropFile:
            case SDL_EventType.DropText:
            {
                ref var drop = ref System.Runtime.CompilerServices.Unsafe.As<SDL_Event, SDL_DropEvent>(ref ev);
                windowId = drop.windowID;
                break;
            }
            default:
                windowId = 0;
                break;
        }
        // Targets must copy a dropped path now: the owning Sdl2Window frees it when its queue is drained.
        SDL_Event copy = ev;
        if (windowId != 0 && EventTargets.TryGetValue(windowId, out var target))
            target(copy);
        else
            foreach (var global in GlobalTargets.ToArray()) global(copy);
    }

    public static uint GetWindowId(IntPtr window) => window == IntPtr.Zero ? 0 : Sdl2Native.SDL_GetWindowID(window);

    public static IntPtr GetWindowFromId(uint id) => _getWindowFromId != null && id != 0 ? _getWindowFromId(id) : IntPtr.Zero;

    public static IntPtr GetWindowFromPlatformHandle(IntPtr platformHandle)
    {
        nuint id = (nuint)platformHandle;
        return id <= uint.MaxValue ? GetWindowFromId((uint)id) : IntPtr.Zero;
    }

    public static SDL_WindowFlags GetWindowFlags(IntPtr window) => Sdl2Native.SDL_GetWindowFlags(window);

    public static bool IsWindowVisible(IntPtr window) => (GetWindowFlags(window) & SDL_WindowFlags.Shown) != 0;
    public static bool IsWindowMaximized(IntPtr window) => (GetWindowFlags(window) & SDL_WindowFlags.Maximized) != 0;

    public static void ShowWindow(IntPtr window) => Sdl2Native.SDL_ShowWindow(window);
    public static void HideWindow(IntPtr window) => Sdl2Native.SDL_HideWindow(window);
    public static void MaximizeWindow(IntPtr window) => Sdl2Native.SDL_MaximizeWindow(window);
    public static void RestoreWindow(IntPtr window)
    {
        if (_restoreWindow != null) _restoreWindow(window);
    }
    public static void SetWindowTitle(IntPtr window, string title) => Sdl2Native.SDL_SetWindowTitle(window, title);
    public static void SetWindowPosition(IntPtr window, int x, int y) => Sdl2Native.SDL_SetWindowPosition(window, x, y);
    public static void SetWindowSize(IntPtr window, int width, int height) => Sdl2Native.SDL_SetWindowSize(window, width, height);

    public static bool HasInputFocus(IntPtr window) =>
        window != IntPtr.Zero && (GetWindowFlags(window) & SDL_WindowFlags.InputFocus) != 0;

    public static (int X, int Y) GetWindowPosition(IntPtr window)
    {
        int x, y;
        Sdl2Native.SDL_GetWindowPosition(window, &x, &y);
        return (x, y);
    }

    public static (int Width, int Height) GetWindowSize(IntPtr window)
    {
        int width, height;
        Sdl2Native.SDL_GetWindowSize(window, &width, &height);
        return (width, height);
    }

    /// <summary>Pixel size of an OpenGL window's default framebuffer.</summary>
    public static (int Width, int Height) GetDrawableSize(IntPtr window)
    {
        int width, height;
        if (WindowFlags.TryGetValue(window, out var flags) && (flags & SDL_WindowFlags.OpenGL) != 0 && _glGetDrawableSize != null)
            _glGetDrawableSize(window, &width, &height);
        else if (_getWindowSizeInPixels != null)
            _getWindowSizeInPixels(window, &width, &height);
        else
            return GetWindowSize(window);
        return (width, height);
    }

    public static int DisplayCount => Math.Max(0, Sdl2Native.SDL_GetNumVideoDisplays());

    public static SdlRect GetDisplayBounds(int display)
    {
        Veldrid.Rectangle bounds;
        if (Sdl2Native.SDL_GetDisplayBounds(display, &bounds) != 0) return default;
        return new SdlRect { X = bounds.X, Y = bounds.Y, W = bounds.Width, H = bounds.Height };
    }

    public static SdlRect GetDisplayUsableBounds(int display)
    {
        SdlRect bounds;
        if (_getDisplayUsableBounds != null && _getDisplayUsableBounds(display, &bounds) == 0 && bounds.W > 0 && bounds.H > 0)
            return bounds;
        return GetDisplayBounds(display);
    }

    /// <summary>Scale of the display relative to 96 DPI, or 1 when the platform reports none.</summary>
    public static float GetDisplayScale(int display)
    {
        float dpi;
        if (_getDisplayDpi == null || display < 0 || _getDisplayDpi(display, &dpi, null, null) != 0 || !(dpi > 0f))
            return 1f;
        return OperatingSystem.IsMacOS() ? 1f : dpi / 96f;
    }

    public static float GetWindowScale(IntPtr window) => GetDisplayScale(Sdl2Native.SDL_GetWindowDisplayIndex(window));

    public static IntPtr KeyboardFocus => _getKeyboardFocus != null ? _getKeyboardFocus() : IntPtr.Zero;
    public static IntPtr MouseFocus => _getMouseFocus != null ? _getMouseFocus() : IntPtr.Zero;

    public static bool CanUseGlobalMouseState
    {
        get
        {
            if (_getGlobalMouseState == null || _getCurrentVideoDriver == null) return false;
            string driver = Marshal.PtrToStringUTF8((IntPtr)_getCurrentVideoDriver()) ?? "";
            return driver.StartsWith("windows", StringComparison.Ordinal) || driver.StartsWith("cocoa", StringComparison.Ordinal) ||
                   driver.StartsWith("x11", StringComparison.Ordinal);
        }
    }

    public static (int X, int Y) GetGlobalMouseState(out uint buttons)
    {
        int x = 0, y = 0;
        buttons = _getGlobalMouseState != null ? _getGlobalMouseState(&x, &y) : 0;
        return (x, y);
    }

    /// <summary>Moves the cursor to desktop coordinates, falling back to window coordinates.</summary>
    public static void WarpMouse(IntPtr window, int screenX, int screenY)
    {
        if (_warpMouseGlobal != null && _warpMouseGlobal(screenX, screenY) == 0) return;
        if (window == IntPtr.Zero) return;
        var (x, y) = GetWindowPosition(window);
        Sdl2Native.SDL_WarpMouseInWindow(window, screenX - x, screenY - y);
    }

    public static void WarpMouseInWindow(IntPtr window, int x, int y)
    {
        if (window != IntPtr.Zero) Sdl2Native.SDL_WarpMouseInWindow(window, x, y);
    }

    /// <summary>Relative motion accumulated since the previous call, used while the cursor is captured.</summary>
    public static (int X, int Y) TakeRelativeMouseMotion()
    {
        int x = 0, y = 0;
        if (_getRelativeMouseState != null) _getRelativeMouseState(&x, &y);
        return (x, y);
    }

    public static bool TrySetRelativeMouseMode(bool enabled) =>
        _setRelativeMouseMode != null && _setRelativeMouseMode(enabled ? 1 : 0) == 0;

    public static void SetRelativeMouseMode(bool enabled) => TrySetRelativeMouseMode(enabled);

    public static void StartTextInput()
    {
        if (_startTextInput != null) _startTextInput();
    }

    public static void SetTextInputRect(int x, int y, int width, int height)
    {
        if (_setTextInputRect == null) return;
        var rect = new SdlRect { X = x, Y = y, W = width, H = height };
        _setTextInputRect(&rect);
    }

    public static void SetWindowInputFocus(IntPtr window)
    {
        Sdl2Native.SDL_RaiseWindow(window);
        if (_setWindowInputFocus != null) _setWindowInputFocus(window);
    }

    /// <summary>Returns the clipboard's text, or null when it holds none.</summary>
    public static string? GetClipboardText()
    {
        if (_getClipboardText == null) return Sdl2Native.SDL_GetClipboardText();
        byte* text = _getClipboardText();
        if (text == null) return null;
        try { return Marshal.PtrToStringUTF8((IntPtr)text); }
        finally { Sdl2Native.SDL_free(text); }
    }

    public static void SetClipboardText(string text)
    {
        if (_setClipboardText == null)
        {
            Sdl2Native.SDL_SetClipboardText(text);
            return;
        }
        byte[] bytes = Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* data = bytes) _setClipboardText(data);
    }

    /// <summary>Sets an RGBA8 window icon (rows top to bottom).</summary>
    public static void SetWindowIcon(IntPtr window, byte[] rgba, int width, int height)
    {
        if (_createRgbSurfaceFrom == null || _setWindowIcon == null || window == IntPtr.Zero) return;
        if (rgba.Length < width * height * 4) throw new ArgumentException("The icon has fewer pixels than its size.", nameof(rgba));
        fixed (byte* pixels = rgba)
        {
            IntPtr surface = BitConverter.IsLittleEndian
                ? _createRgbSurfaceFrom(pixels, width, height, 32, width * 4, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000)
                : _createRgbSurfaceFrom(pixels, width, height, 32, width * 4, 0xFF000000, 0x00FF0000, 0x0000FF00, 0x000000FF);
            if (surface == IntPtr.Zero) return;
            try { _setWindowIcon(window, surface); }
            finally { _freeSurface(surface); }
        }
    }

    public static IntPtr CurrentGlWindow => _glGetCurrentWindow != null ? _glGetCurrentWindow() : IntPtr.Zero;

    public static nint GetGlProcAddress(string name) => Sdl2Native.SDL_GL_GetProcAddress(name);

    /// <summary>Swapchain source for a Veldrid device presenting into <paramref name="window"/>.</summary>
    public static Veldrid.SwapchainSource CreateSwapchainSource(IntPtr window)
    {
        SDL_SysWMinfo info;
        Sdl2Native.SDL_GetVersion(&info.version);
        if (Sdl2Native.SDL_GetWMWindowInfo(window, &info) == 0)
            throw new InvalidOperationException($"SDL could not describe the native window: {GetError()}");
        switch (info.subsystem)
        {
            case SysWMType.Windows:
            {
                var win32 = System.Runtime.CompilerServices.Unsafe.Read<Win32WindowInfo>(&info.info);
                return Veldrid.SwapchainSource.CreateWin32(win32.Sdl2Window, win32.hinstance);
            }
            case SysWMType.X11:
            {
                var x11 = System.Runtime.CompilerServices.Unsafe.Read<X11WindowInfo>(&info.info);
                return Veldrid.SwapchainSource.CreateXlib(x11.display, x11.Sdl2Window);
            }
            case SysWMType.Wayland:
            {
                var wayland = System.Runtime.CompilerServices.Unsafe.Read<WaylandWindowInfo>(&info.info);
                return Veldrid.SwapchainSource.CreateWayland(wayland.display, wayland.surface);
            }
            case SysWMType.Cocoa:
            {
                var cocoa = System.Runtime.CompilerServices.Unsafe.Read<CocoaWindowInfo>(&info.info);
                return Veldrid.SwapchainSource.CreateNSWindow(cocoa.Window);
            }
            default:
                throw new PlatformNotSupportedException($"Veldrid cannot present into a {info.subsystem} window.");
        }
    }

    /// <summary>Native window handle (HWND on Windows) for platform-specific calls, or zero.</summary>
    public static IntPtr GetNativeHandle(IntPtr window)
    {
        SDL_SysWMinfo info;
        Sdl2Native.SDL_GetVersion(&info.version);
        if (window == IntPtr.Zero || Sdl2Native.SDL_GetWMWindowInfo(window, &info) == 0) return IntPtr.Zero;
        return info.subsystem switch
        {
            SysWMType.Windows => System.Runtime.CompilerServices.Unsafe.Read<Win32WindowInfo>(&info.info).Sdl2Window,
            SysWMType.Cocoa => System.Runtime.CompilerServices.Unsafe.Read<CocoaWindowInfo>(&info.info).Window,
            SysWMType.X11 => System.Runtime.CompilerServices.Unsafe.Read<X11WindowInfo>(&info.info).Sdl2Window,
            _ => IntPtr.Zero
        };
    }
}
