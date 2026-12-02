using System.Numerics;
using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.GLFW;
using Hexa.NET.ImGui.Backends.OpenGL3;
using MineImatorSimplyRemade.core.diagnostics;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using Silk.NET.GLFW;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.window.windows;

/// <summary>
/// A standalone GLFW window for the camera viewport.
/// Created when an OpenGL preview is undocked, with a shared GL context so
/// textures from the main window are accessible.
///
/// GL rendering (scene into FBO) always runs on the main GL context because
/// FBOs are per-context objects and cannot be shared.  Only ImGui and
/// SwapBuffers run on this window's own context.
/// </summary>
public class CameraWindow : Window
{
    private Viewport? _panel;
    public Action? RenderingDebugRequested { get; set; }
    public PerformanceMetricsOverlay? MetricsOverlay { get; set; }

    /// <summary>The main window's GLFW handle, used to restore its GL context
    /// after this window finishes its ImGui frame.</summary>
    private readonly Window _main;

    public unsafe CameraWindow(Glfw glfw, GL gl, MainWindow main)
        : this(glfw, gl, (Window)main) { }

    internal unsafe CameraWindow(Glfw glfw, GL gl, Window main)
        : base(640, 420, Localization.T("text.common.camera_view"), glfw, gl, main.GlContextHandle)
    {
        _main = main;
    }

    public Viewport? Panel
    {
        set => _panel = value;
    }

    /// <summary>
    /// Renders one frame of the camera window.
    ///
    /// Scene rendering and hit testing use the main context's FBOs and VAOs.
    /// Only the ImGui backend renders into this window's shared GL drawable.
    /// </summary>
    public override unsafe void Render()
    {
        if (_panel == null) return;

        {
            using var setupScope = FrameProfiler.Shared.Measure(ProfileStage.UiSetup);
            SetWindowTitle(Localization.T("text.common.camera_view"));
            SetContextCurrent();
            Glfw.MakeContextCurrent(WindowHandle);

            GL.ClearColor(ClearR, ClearG, ClearB, ClearA);
            GL.Clear(ClearBufferMask.ColorBufferBit |
                     ClearBufferMask.DepthBufferBit);

            ImGuiImplOpenGL3.NewFrame();
            ImGuiImplGLFW.NewFrame();
            UpdateDpiScale();
            ImGui.NewFrame();
        }

        Glfw.MakeContextCurrent(_main.GlContextHandle);
        try { RenderUi(); }
        finally { Glfw.MakeContextCurrent(WindowHandle); }

        {
            using var drawScope = FrameProfiler.Shared.Measure(ProfileStage.ImGuiDraw);
            ImGui.Render();
            ImGuiImplOpenGL3.RenderDrawData(ImGui.GetDrawData());
        }

        // Required every frame that ends with ImGui.Render() — without this,
        // ImGui asserts on the next NewFrame() that UpdatePlatformWindows was skipped.
        var ioFlags = ImGui.GetIO().ConfigFlags;
        if ((ioFlags & ImGuiConfigFlags.ViewportsEnable) != 0)
        {
            using var platformScope = FrameProfiler.Shared.Measure(ProfileStage.PlatformWindows);
            ImGui.UpdatePlatformWindows();
            ImGui.RenderPlatformWindowsDefault();
            Glfw.MakeContextCurrent(WindowHandle);
        }

        {
            using var swapScope = FrameProfiler.Shared.Measure(ProfileStage.SwapBuffers);
            Glfw.SwapBuffers(WindowHandle);
        }

        Glfw.MakeContextCurrent(_main.GlContextHandle);
    }

    protected override unsafe void RenderUi()
    {
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Right) || ImGui.GetIO().AppFocusLost ||
            ImGui.GetIO().WantTextInput || Keybinds.IsCapturing)
            _panel?.StopFreeFly();

        // Handle keyboard shortcuts specific to this undocked window
        HandleCameraWindowKeyboardShortcuts();

        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos);
        ImGui.SetNextWindowSize(vp.Size);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.Begin("##CamWinHost",
            ImGuiWindowFlags.NoTitleBar      |
            ImGuiWindowFlags.NoResize        |
            ImGuiWindowFlags.NoMove          |
            ImGuiWindowFlags.NoScrollbar     |
            ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoBringToFrontOnFocus);
        ImGui.PopStyleVar();

        _panel!.DrawCameraPreviewContents(_panel.GetSpawnedCamerasPublic(), detached: true);
        ImGui.End();
        MetricsOverlay?.Render();
    }

    /// <summary>
    /// Handles the configured preview/debug shortcuts in the undocked camera window.
    /// This ensures that when the camera window is in focus in its own native window,
    /// keyboard shortcuts are processed by this window's ImGui context instead of 
    /// being lost to the main window's context.
    /// </summary>
    private bool _keyboardShortcutsArmed;

    private void HandleCameraWindowKeyboardShortcuts()
    {
        if (_panel == null)
            return;

        if (!_keyboardShortcutsArmed)
        {
            if (Keybinds.AllReleased("highQualityPreview", "shadowDebug", "renderingDebug", "metrics"))
                _keyboardShortcutsArmed = true;
            return;
        }

        if (Keybinds.Pressed("metrics"))
            MetricsOverlay?.ToggleVisibility();
        else if (Keybinds.Pressed("renderingDebug"))
            RenderingDebugRequested?.Invoke();
        else if (Keybinds.Pressed("highQualityPreview"))
            _panel.ToggleHighQualityPreview();
        else if (Keybinds.Pressed("shadowDebug"))
            _panel.ToggleShadowDebugMode();
    }
}
