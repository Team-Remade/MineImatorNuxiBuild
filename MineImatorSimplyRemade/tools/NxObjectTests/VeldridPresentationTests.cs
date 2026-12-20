using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemade.core.window.windows;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using PanelViewport = MineImatorSimplyRemade.core.ui.Panels.Viewport;
using Veldrid;
using Veldrid.Sdl2;
using GL = Silk.NET.OpenGL.GL;
using GLEnum = Silk.NET.OpenGL.GLEnum;

internal static partial class Program
{
    private sealed class PresentationWindow() : Window(240, 140, "Native presentation regression", visible: false)
    {
        internal Action? DrawFrame;
        protected override void RenderUi() => DrawFrame!();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void KeepTestWindowHidden(ImGuiViewport* viewport) { }

    private static void VeldridPresentationGraphics(Fixture fixture) => VeldridPresentationGraphics(fixture, cameraOnly: false);

    private static unsafe void VeldridPresentationGraphics(Fixture fixture, bool cameraOnly, bool exportOnly = false)
    {
        SdlPlatform.Initialize();
        int ran = 0;
        try
        {
            using var window = new PresentationWindow();
            Check(window.GlContext.Context != IntPtr.Zero, "GL compatibility window");
            window.GlContext.MakeCurrent();
            using var gl = GL.GetApi(SdlPlatform.GetGlProcAddress);
            window.SetGL(gl);
            foreach (var backend in new[] { GraphicsBackend.Vulkan })
            {
                if (!GraphicsDevice.IsBackendSupported(backend)) continue;
                SdlPlatform.SetWindowSize(window.WindowHandle.SdlWindowHandle, 240, 140);
                window.EnableVeldridPresentation(backend);
                var rendererChoice = new PanelViewport { UseNuxTRenderer = true };
                Check(PanelViewport.IsNuxTAvailable && rendererChoice.UseNuxTRenderer,
                    "A live Vulkan scene renderer enables NuxT selection");
                Check(window.WindowHandle != window.GlContextHandle && SdlGlContext.CurrentContext == window.GlContext.Context,
                    "The visible window is separate from the retained GL context");
                window.SetupImgui(null);
                var io = ImGui.GetIO();
                io.LogFilename = null;
                var platform = ImGui.GetPlatformIO();
                platform.PlatformShowWindow = (void*)(delegate* unmanaged[Cdecl]<ImGuiViewport*, void>)&KeepTestWindowHidden;
                var device = VeldridContext.GraphicsDevice!;
                var scene = VeldridContext.SceneRenderer!;
                var presenter = VeldridContext.Presenter!;
                byte[] colors = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 0, 255];
                string path = fixture.NewPath(".png");
                PanelViewport.WritePng(path, colors, 2, 2, bottomUp: false, rgba: true);
                MineImatorLoader.Instance.Initialize(gl);
                uint asset = MineImatorLoader.Instance.LoadTextureFromFile(path);
                Check(asset != 0, "Production loader created the scene asset");
                using var quad = new Mesh(gl) { TextureId = asset, DoubleSided = true, Unlit = true };
                quad.Vertices.AddRange([new(-1,-1,0), new(1,-1,0), new(1,1,0), new(-1,1,0)]);
                quad.Normals.AddRange(Enumerable.Repeat(vec3.UnitZ, 4));
                quad.TexCoords.AddRange([new(0,0), new(1,0), new(1,1), new(0,1)]);
                quad.Indices = [0,1,2,0,2,3];
                var viewport = new PanelViewport { Gl = gl, OverlaysEnabled = false };
                viewport.InitFramebuffer(32, 32);
                var obj = new SceneObject { PivotOffset = vec3.Zero };
                obj.AssignObjectId();
                obj.Visuals.Add(quad);
                viewport.SceneObjects.Add(obj);
                var camera = new MineImatorSimplyRemade.core.Camera { Pitch = 0, Yaw = 0, Distance = 1, FovY = MathF.PI / 2 };
                uint legacy = gl.GenTexture();
                gl.BindTexture(GLEnum.Texture2D, legacy);
                byte[] legacyPixel = [0, 255, 255, 255];
                void UpdateLegacy()
                {
                    gl.BindTexture(GLEnum.Texture2D, legacy);
                    fixed (byte* p = legacyPixel)
                        gl.TexImage2D(GLEnum.Texture2D, 0, Silk.NET.OpenGL.InternalFormat.Rgba8, 1, 1, 0, GLEnum.Rgba, GLEnum.UnsignedByte, p);
                }
                UpdateLegacy();
                int reads = presenter.LegacyImageReads;
                bool showLegacy = false, detached = false, injectInvalidId = false;
                uint transient = 0;
                ulong lastSceneImage = 0;
                CameraSceneObject? activeCamera = null;
                window.DrawFrame = () =>
                {
                    ulong image = viewport.RenderVeldridScene(scene, VeldridContext.PostProcessor!, camera, activeCamera, 32, 32,
                        Vector2.Zero, new Vector2(32), presenter);
                    lastSceneImage = image;
                    var vp = ImGui.GetMainViewport();
                    var origin = vp.Pos;
                    ImGui.SetNextWindowViewport(vp.ID);
                    ImGui.SetNextWindowPos(origin);
                    ImGui.SetNextWindowSize(vp.Size);
                    ImGui.Begin("Presentation fixture", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground);
                    var list = ImGui.GetWindowDrawList();
                    list.PushClipRect(origin, origin + vp.Size, false);
                    list.AddImage(new ImTextureRef(texId: injectInvalidId ? ulong.MaxValue : image), origin, origin + new Vector2(32),
                        new Vector2(0, 1), new Vector2(1, 0));
                    list.PushClipRect(origin + new Vector2(40, 4), origin + new Vector2(56, 20), true);
                    list.AddImage(new ImTextureRef(texId: (ulong)asset), origin + new Vector2(32,0), origin + new Vector2(64,32));
                    list.PopClipRect();
                    list.AddText(origin + new Vector2(4, 36), uint.MaxValue, showLegacy ? "XYZ" : "Atlas");
                    if (transient != 0)
                    {
                        list.AddImage(new ImTextureRef(texId: (ulong)transient), origin, origin + new Vector2(8));
                        VeldridTextureAssets.Delete(gl, transient);
                    }
                    if (showLegacy)
                        list.AddImage(new ImTextureRef(texId: (ulong)legacy), origin + new Vector2(68,0), origin + new Vector2(92,24));
                    list.PopClipRect();
                    ImGui.End();
                    if (detached)
                    {
                        ImGui.SetNextWindowPos(origin + vp.Size + new Vector2(12));
                        ImGui.SetNextWindowSize(new Vector2(160, 80));
                        ImGui.Begin("Detached fixture", ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing);
                        ImGui.TextUnformatted("Detached font and image");
                        ImGui.Image(new ImTextureRef(texId: image), new Vector2(32));
                        ImGui.End();
                    }
                };
                byte[] ReadUi()
                {
                    var fb = device.MainSwapchain.Framebuffer;
                    using var target = new VeldridFramebuffer(device, fb.Width, fb.Height, hasDepth: false);
                    presenter.Draw(ImGui.GetDrawData(), target.Framebuffer, RgbaFloat.Black);
                    presenter.ReleaseImages();
                    using var staging = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
                        fb.Width, fb.Height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Staging));
                    using var commands = device.ResourceFactory.CreateCommandList();
                    commands.Begin();
                    commands.CopyTexture(target.ColorTexture, staging);
                    commands.End();
                    device.SubmitCommands(commands);
                    device.WaitForIdle();
                    var mapped = device.Map(staging, MapMode.Read);
                    var pixels = new byte[fb.Width * fb.Height * 4];
                    try
                    {
                        for (int y = 0; y < fb.Height; y++)
                            Marshal.Copy(mapped.Data + (int)(y * mapped.RowPitch), pixels, y * (int)fb.Width * 4, (int)fb.Width * 4);
                    }
                    finally { device.Unmap(staging); }
                    return pixels;
                }
                void Pixel(byte[] image, int x, int y, byte r, byte g, byte b)
                {
                    int at = (y * (int)device.MainSwapchain.Framebuffer.Width + x) * 4;
                    Check(image[at] == r && image[at+1] == g && image[at+2] == b,
                        $"{backend} pixel ({x},{y}): expected {r},{g},{b}, got {image[at]},{image[at+1]},{image[at+2]}");
                }
                try
                {
                    SdlPlatform.PumpEvents();
                    if (exportOnly)
                    {
                        VeldridExportOutputs(fixture, viewport, obj);
                        injectInvalidId = true;
                        window.Render();
                        Check(VeldridContext.GraphicsDevice == null, "Export views are released during device recovery");
                        ran++;
                        continue;
                    }
                    if (cameraOnly)
                    {
                        VeldridCameraOutputs(fixture, window, gl, ReadUi, Pixel);
                        SelectionManager.Instance.Gizmo = viewport.Gizmo;
                        injectInvalidId = true;
                        window.Render();
                        Check(VeldridContext.GraphicsDevice == null && window.WindowHandle == window.GlContextHandle,
                            "Camera preview and feed resources survive presentation recovery");
                        quad.Upload();
                        viewport.Camera.Yaw = viewport.Camera.Pitch = 0f;
                        viewport.Camera.Distance = 1f;
                        viewport.Camera.FovY = MathF.PI / 2f;
                        var fallback = new PanelViewport { MainViewport = viewport, Gl = gl, IsPreviewViewport = true, OverlaysEnabled = false };
                        using (var cameraWindow = new CameraWindow(gl, window) { Panel = fallback })
                        {
                        cameraWindow.GlContext.MakeCurrent();
                            cameraWindow.SetupImgui(null);
                            try
                            {
                                cameraWindow.Render();
                                Check(fallback.UsesOpenGlScene && SdlGlContext.CurrentContext == window.GlContext.Context,
                                    "The legacy camera window restores the shared scene context");
                                var (rgba, width, height, _) = GlTextureBridge.Read(gl, fallback.ColorTexture);
                                int lo = (int)((height / 4 * width + width * 3 / 8) * 4);
                                int hi = (int)((height * 3 / 4 * width + width * 5 / 8) * 4);
                                Check(rgba[lo] == 255 && rgba[lo+1] == 0 && rgba[hi] == 255 && rgba[hi+1] == 255,
                                    "The fallback camera window displays the original texture orientation");
                            }
                            finally { fallback.DisposeFramebufferResources(); }
                        }
                        Console.WriteLine($"  {backend}: live camera feeds, preview swapchain, feedback, export and recovery matched.");
                        ran++;
                        continue;
                    }
                    Check(!SdlPlatform.IsWindowVisible(window.WindowHandle.SdlWindowHandle),
                        "Native editor window stays hidden before its first requested presentation");
                    window.ShowAfterNextFrame();
                    window.Render();
                    Check(window.HasPresentedFrame && SdlPlatform.IsWindowVisible(window.WindowHandle.SdlWindowHandle),
                        "Native main-window swap reveals the editor");
                    var first = ReadUi();
                    Equal(VeldridImGuiRenderer.SceneImage, lastSceneImage, "Viewport queued a native texture, not a GL name");
                    Pixel(first, 8, 8, 0, 0, 255);
                    Pixel(first, 24, 24, 0, 255, 0);
                    Pixel(first, 41, 5, 255, 0, 0);
                    Pixel(first, 38, 5, 0, 0, 0);
                    Check(first.Where((_, i) => i / 4 / device.MainSwapchain.Framebuffer.Width >= 36 && i % 4 == 0).Any(value => value > 128), "Font atlas glyphs reach the UI");
                    Equal(0, scene.SceneReadbacks, "Native presentation does not stage/map the scene");
                    Equal(0, scene.LegacyTextureImports, "Material pixels never imported from GL");
                    Equal(reads, presenter.LegacyImageReads, "No GL UI reads for native scene, atlas or owned assets");
                    PanelViewport.WritePng(path, [255,0,255,255], 1, 1, bottomUp: false, rgba: true);
                    Equal(asset, MineImatorLoader.Instance.LoadTextureFromFile(path, reload: true), "Reload preserved the GL alias");
                    SdlPlatform.SetWindowSize(window.WindowHandle.SdlWindowHandle, 283, 157);
                    SdlPlatform.PumpEvents();
                    showLegacy = true;
                    window.Render();
                    Equal((uint)283, device.MainSwapchain.Framebuffer.Width, "Native swapchain resized");
                    var updated = ReadUi();
                    Pixel(updated, 8, 8, 255, 0, 255);
                    Pixel(updated, 41, 5, 255, 0, 255);
                    Pixel(updated, 75, 12, 0, 255, 255);
                    legacyPixel[2] = 0;
                    UpdateLegacy();
                    window.Render();
                    Pixel(ReadUi(), 75, 12, 0, 255, 0);
                    Equal(0, scene.SceneReadbacks, "Legacy UI images do not force a scene readback");
                    Check(presenter.PresentedWindows >= 3, "Native swapchain presented every frame");
                    transient = gl.GenTexture();
                    gl.BindTexture(GLEnum.Texture2D, transient);
                    VeldridTextureAssets.Upload(gl, transient, [240, 40, 20, 255], 1, 1);
                    window.Render();
                    Check(!gl.IsTexture(transient) && VeldridContext.Presenter != null, "Queued UI deletion survived the draw and released its GL name");
                    transient = 0;
                    detached = true;
                    window.Render();
                    int before = presenter.PresentedWindows;
                    window.Render();
                    Check(platform.Viewports.Size > 1 && presenter.PresentedWindows >= before + 2, "Detached panel presented on its own swapchain");
                    detached = false;
                    for (int i = 0; i < 4; i++) window.Render();
                    Equal(1, platform.Viewports.Size, "Detached swapchain window was closed");
                    Equal(0L, scene.PickTexelsRead, "Ordinary viewport frames do not run the picker");
                    showLegacy = false;
                    int importsBeforePick = presenter.LegacyImageReads;
                    const System.Reflection.BindingFlags pickFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                    typeof(PanelViewport).GetField("_pendingPickX", pickFlags)!.SetValue(viewport, 12.5f);
                    typeof(PanelViewport).GetField("_pendingPickY", pickFlags)!.SetValue(viewport, 18.5f);
                    window.Render();
                    Check(SelectionManager.Instance.SelectedObjects.SequenceEqual([obj]) && scene.PickTexelsRead == 1,
                        "A queued editor click selects through the native picker");
                    Equal(VeldridImGuiRenderer.SceneImage, lastSceneImage, "Picking preserves the presenter's completed scene");
                    Equal(0, scene.SceneReadbacks, "Picking never reads back the displayed image");
                    Equal(0, scene.LegacyTextureImports, "Picking uses the material's device-owned texture");
                    SelectionManager.Instance.ClearSelection();
                    bool wasDirty = ProjectManager.Instance.IsDirty;
                    try
                    {
                        activeCamera = new CameraSceneObject { Near = 0.1f, Far = 30f, Fov = 90f };
                        activeCamera.AddEffect(CameraEffectType.DepthOfField);
                        var lens = activeCamera.Effects[0];
                        viewport.RequestDepthOfFieldFocus(activeCamera, lens, DepthOfFieldFocusTarget.Foreground);
                        window.Render();
                        Check(Math.Abs(lens.DepthOfField.Depth - 1f) < 0.0001f && scene.FocusDepthReads == 1,
                            "Native focus samples the visible quad at one block");
                        Pixel(ReadUi(), 8, 8, 255, 0, 255);
                        Equal(0, scene.SceneReadbacks, "Focus does not stage the displayed frame");
                        Equal(importsBeforePick, presenter.LegacyImageReads, "Picking and focus do not import a GL viewport image");
                    }
                    finally
                    {
                        activeCamera = null;
                        ProjectManager.Instance.SetDirty(wasDirty);
                    }
                    string thumb = fixture.NewPath(".png");
                    Check(viewport.SaveThumbnail(thumb, 8, 8), "On-demand thumbnail from native scene");
                    using (var stream = File.OpenRead(thumb))
                    {
                        var png = StbImageSharp.ImageResult.FromStream(stream, StbImageSharp.ColorComponents.RedGreenBlue);
                        Check(png.Data[0] == 255 && png.Data[1] == 0 && png.Data[2] == 255, "Thumbnail captures the latest frame");
                    }
                    Equal(1, scene.SceneReadbacks, "Only the explicit thumbnail requested a readback");
                    var light = new MineImatorSimplyRemadeNuxi.core.objs.sceneObjects.LightSceneObject();
                    int importsBeforeOverlays = presenter.LegacyImageReads;
                    viewport.SceneObjects.Add(light);
                    viewport.OverlaysEnabled = true;
                    window.Render();
                    Equal(VeldridImGuiRenderer.SceneImage, lastSceneImage, "Light overlays stay on the native scene");
                    byte[] withLight = ReadUi();
                    int uiStride = (int)device.MainSwapchain.Framebuffer.Width * 4;
                    Check(Enumerable.Range(0, 32).Count(y =>
                        !withLight.AsSpan(y * uiStride, 32 * 4).SequenceEqual(updated.AsSpan(y * uiStride, 32 * 4))) > 3,
                        "A visible light changes pixels inside the native viewport image");
                    viewport.SceneObjects.Remove(light);
                    viewport.Gizmo!.Mode = 0;
                    SelectionManager.Instance.SelectObject(obj);
                    window.Render();
                    Equal(VeldridImGuiRenderer.SceneImage, lastSceneImage, "Selection outlines stay on the native scene");
                    Equal(1, scene.SceneReadbacks, "Selections and lights do not read back the viewport");
                    Equal(importsBeforeOverlays, presenter.LegacyImageReads, "Editor overlays do not import a GL-composited image");
                    Equal(0, scene.LegacyTextureImports, "Light overlays sample device-owned billboard textures");
                    Check(viewport.SaveThumbnail(thumb, 32, 32), "Capture a native frame with its selection outline");
                    using (var stream = File.OpenRead(thumb))
                    {
                        var png = StbImageSharp.ImageResult.FromStream(stream, StbImageSharp.ColorComponents.RedGreenBlue);
                        Check(png.Data[0] == 255 && Math.Abs(png.Data[1] - 166) <= 1 && png.Data[2] == 0,
                            "Thumbnail contains the orange selection edge, not just the bare scene");
                    }
                    SelectionManager.Instance.ClearSelection();
                    window.Hide();
                    window.ShowAfterNextFrame();
                    injectInvalidId = true;
                    window.Render();
                    Check(VeldridContext.GraphicsDevice == null && window.WindowHandle == window.GlContextHandle,
                        "A presentation failure restores the original window and GL backend");
                    Check(!SdlPlatform.IsWindowVisible(window.WindowHandle.SdlWindowHandle),
                        "A failed native presentation does not reveal the OpenGL replacement");
                    Check(!PanelViewport.IsNuxTAvailable && !rendererChoice.UseNuxTRenderer,
                        "OpenGL recovery disables NuxT even for an existing path-tracer selection");
                    window.DrawFrame = () => ImGui.TextUnformatted("OpenGL after native fallback");
                    window.Render();
                    Check(SdlPlatform.IsWindowVisible(window.WindowHandle.SdlWindowHandle),
                        "The OpenGL fallback appears after its first successful frame");
                    Console.WriteLine($"  {backend}: native main/detached swaps, resize, assets and font pixels, no scene readbacks before capture; restored OpenGL");
                }
                finally
                {
                    viewport.DisposeFramebufferResources();
                    VeldridTextureAssets.Delete(gl, asset);
                    gl.DeleteTexture(legacy);
                    MineImatorLoader.Instance.Initialize(null!);
                    window.ShutdownImgui();
                }
                ran++;
            }
        }
        finally { SdlPlatform.Shutdown(); }
        Check(ran > 0, "A Vulkan presentation backend is required");
    }
}
