using Silk.NET.OpenGL;
using Veldrid.Sdl2;

namespace MineImatorSimplyRemade.core.window;

/// <summary>
/// An OpenGL context and the SDL window whose default framebuffer it draws to. With SDL a context can only be
/// current together with a window, so hidden contexts (tools, tests and the compatibility context behind native
/// Veldrid presentation) own an invisible window.
/// </summary>
public sealed class SdlGlContext : IDisposable
{
    private bool _ownsWindow;

    public Sdl2Window Window { get; }
    public IntPtr Context { get; private set; }
    public IntPtr WindowHandle => Window.SdlWindowHandle;
    public int MajorVersion { get; }
    public int MinorVersion { get; }

    private SdlGlContext(Sdl2Window window, IntPtr context, int major, int minor, bool ownsWindow)
    {
        Window = window;
        Context = context;
        MajorVersion = major;
        MinorVersion = minor;
        _ownsWindow = ownsWindow;
    }

    /// <summary>The context that is current on this thread, if it is one of ours.</summary>
    public static IntPtr CurrentContext => SdlPlatform.IsInitialized ? Sdl2Native.SDL_GL_GetCurrentContext() : IntPtr.Zero;

    /// <summary>Applies the OpenGL attributes that SDL reads when it creates a window's pixel format.</summary>
    public static void SetWindowAttributes()
    {
        SdlPlatform.Initialize();
        // Match the renderer's expected framebuffer: RGBA8, 24-bit depth, 8-bit stencil.
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.RedSize, 8);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.GreenSize, 8);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.BlueSize, 8);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.AlphaSize, 8);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.DepthSize, 24);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.StencilSize, 8);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.DoubleBuffer, 1);
    }

    /// <summary>
    /// Creates a core-profile context on <paramref name="window"/>, which must have been created with
    /// <see cref="SDL_WindowFlags.OpenGL"/>. With <paramref name="share"/> the new context shares its objects.
    /// Leaves the new context current. Returns null when the driver cannot provide that version, leaving the
    /// previously current context current.
    /// </summary>
    public static SdlGlContext? TryAttach(Sdl2Window window, int major, int minor, SdlGlContext? share = null, bool ownsWindow = false)
    {
        IntPtr previousWindow = SdlPlatform.CurrentGlWindow, previousContext = CurrentContext;
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.ContextMajorVersion, major);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.ContextMinorVersion, minor);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.ContextProfileMask, (int)SDL_GLProfile.Core);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.ContextFlags,
            OperatingSystem.IsMacOS() ? (int)SDL_GLContextFlag.ForwardCompatible : 0);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.ShareWithCurrentContext, share != null ? 1 : 0);
        if (share != null) share.MakeCurrent();
        IntPtr context = Sdl2Native.SDL_GL_CreateContext(window.SdlWindowHandle);
        Sdl2Native.SDL_GL_SetAttribute(SDL_GLAttribute.ShareWithCurrentContext, 0);
        if (context == IntPtr.Zero)
        {
            RestoreCurrent(previousWindow, previousContext);
            return null;
        }
        if (Sdl2Native.SDL_GL_MakeCurrent(window.SdlWindowHandle, context) != 0)
        {
            Sdl2Native.SDL_GL_DeleteContext(context);
            RestoreCurrent(previousWindow, previousContext);
            return null;
        }
        // The frame limiter paces the editor; never block in SwapWindow.
        Sdl2Native.SDL_GL_SetSwapInterval(0);
        return new SdlGlContext(window, context, major, minor, ownsWindow);
    }

    // A failed SDL_GL_CreateContext can leave no context current (WGL deletes its temporary context) while SDL still
    // records the previous one, which turns SDL_GL_MakeCurrent for that context into a no-op. Clear SDL's record first.
    private static void RestoreCurrent(IntPtr window, IntPtr context)
    {
        Sdl2Native.SDL_GL_MakeCurrent(IntPtr.Zero, IntPtr.Zero);
        if (context != IntPtr.Zero) Sdl2Native.SDL_GL_MakeCurrent(window, context);
    }

    /// <summary>Creates a window with its own context, or returns null when the version is unavailable.</summary>
    public static SdlGlContext? TryCreate(string title, int width, int height, int major = 3, int minor = 3,
        bool visible = false, SdlGlContext? share = null, bool resizable = false, bool allowHighDpi = false)
    {
        SetWindowAttributes();
        var flags = SDL_WindowFlags.OpenGL | (visible ? SDL_WindowFlags.Shown : SDL_WindowFlags.Hidden);
        if (resizable) flags |= SDL_WindowFlags.Resizable;
        if (allowHighDpi) flags |= SDL_WindowFlags.AllowHighDpi;
        Sdl2Window window;
        try
        {
            window = SdlPlatform.CreateWindow(title, Sdl2Native.SDL_WINDOWPOS_CENTERED, Sdl2Native.SDL_WINDOWPOS_CENTERED,
                width, height, flags);
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine($"[SDL] {ex.Message}");
            return null;
        }
        var context = TryAttach(window, major, minor, share, ownsWindow: true);
        if (context == null)
        {
            Console.Error.WriteLine($"[SDL] OpenGL {major}.{minor} core context unavailable: {SdlPlatform.GetError()}");
            SdlPlatform.DestroyWindow(window);
        }
        return context;
    }

    /// <summary>Creates a window with its own context and makes it current, or throws with SDL's reason.</summary>
    public static SdlGlContext Create(string title, int width, int height, int major = 3, int minor = 3,
        bool visible = false, SdlGlContext? share = null) =>
        TryCreate(title, width, height, major, minor, visible, share) ??
        throw new InvalidOperationException($"OpenGL {major}.{minor} context for '{title}' unavailable: {SdlPlatform.GetError()}");

    public void MakeCurrent()
    {
        ObjectDisposedException.ThrowIf(Context == IntPtr.Zero, this);
        if (Sdl2Native.SDL_GL_MakeCurrent(WindowHandle, Context) != 0)
            throw new InvalidOperationException($"SDL could not make the OpenGL context current: {SdlPlatform.GetError()}");
    }

    public bool IsCurrent => Context != IntPtr.Zero && CurrentContext == Context;

    /// <summary>Loads OpenGL entry points through this context (it must be current).</summary>
    public GL CreateGL()
    {
        MakeCurrent();
        return GL.GetApi(SdlPlatform.GetGlProcAddress);
    }

    public void SwapBuffers() => Sdl2Native.SDL_GL_SwapWindow(WindowHandle);

    /// <summary>Pixel size of the default framebuffer.</summary>
    public (int Width, int Height) DrawableSize => SdlPlatform.GetDrawableSize(WindowHandle);

    public void Dispose()
    {
        if (Context != IntPtr.Zero)
        {
            if (IsCurrent) Sdl2Native.SDL_GL_MakeCurrent(IntPtr.Zero, IntPtr.Zero);
            Sdl2Native.SDL_GL_DeleteContext(Context);
            Context = IntPtr.Zero;
        }
        if (_ownsWindow)
        {
            _ownsWindow = false;
            SdlPlatform.DestroyWindow(Window);
        }
    }
}
