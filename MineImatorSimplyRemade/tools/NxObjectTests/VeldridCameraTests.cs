using System.Numerics;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using GL = Silk.NET.OpenGL.GL;

internal static partial class Program
{
    private static unsafe void VeldridCameraOutputs(Fixture fixture, PresentationWindow window, GL gl,
        Func<byte[]> readUi, Action<byte[], int, int, byte, byte, byte> pixel)
    {
        var renderer = VeldridContext.SceneRenderer!;
        var presenter = VeldridContext.Presenter!;
        var assets = VeldridContext.Assets!;
        var settings = new PropertiesPanel { UseSky = false, TransparentBackground = true, FogEnabled = false,
            ShadowsEnabled = false, AmbientOcclusionEnabled = false, AntiAliasingEnabled = false, IndirectLightingEnabled = false };
        var mainView = new Viewport { Gl = gl, PropertiesPanel = settings, OverlaysEnabled = false, UseNuxTRenderer = false };
        mainView.InitFramebuffer(32, 32);
        var preview = new Viewport { Gl = gl, MainViewport = mainView, IsPreviewViewport = true, OverlaysEnabled = false };
        mainView.PreviewViewport = preview;
        var meshes = new List<Mesh>();
        SceneObject Plane(float x, float y, float z, float w, float h, vec3 color)
        {
            var mesh = new PlaneMesh(gl, w, h, PlaneOrientation.XY) { DoubleSided = true, Unlit = true, Albedo = color };
            meshes.Add(mesh);
            var obj = new SceneObject { PivotOffset = vec3.Zero, Position = new(x, y, z) };
            obj.Visuals.Add(mesh);
            mainView.SceneObjects.Add(obj);
            return obj;
        }
        CameraSceneObject Eye(float x)
        {
            var obj = new CameraSceneObject { PivotOffset = vec3.Zero, Position = new(x, 0, 1), Fov = 90, Near = 0.1f, Far = 30f };
            obj.AssignObjectId();
            obj.SyncCameraToTransform();
            mainView.SceneObjects.Add(obj);
            return obj;
        }
        var display = Eye(0);
        var a = Eye(8);
        var b = Eye(16);
        display.Active = true;
        a.AddEffect(CameraEffectType.CinematicBars);
        var screen = Plane(0, 0, 0, 2, 2, vec3.Ones);
        var second = Plane(-8, 0, 0, 2, 2, vec3.Ones);
        screen.CameraTextureObjectId = a.ObjectId;
        second.CameraTextureObjectId = b.ObjectId;
        var red = Plane(8, 0, 0, 2, 2, vec3.UnitX);
        var green = Plane(8, 0.55f, 0.01f, 2, 0.75f, vec3.UnitY);
        var blue = Plane(16, 0, 0, 4, 4, vec3.UnitZ);
        blue.AssignObjectId();
        var original = window.DrawFrame;
        uint w = 43, h = 25;
        bool detach = false;
        ulong previewId = 0;
        void Draw()
        {
            preview.UpdateCameraTextureFeeds();
            ulong mainImage = mainView.RenderVeldridScene(renderer, VeldridContext.PostProcessor!, display.ViewCamera,
                display, 32, 32, Vector2.Zero, new Vector2(32), presenter);
            if (!detach) previewId = preview.RenderCameraPreview(b.ViewCamera, b, w, h);
            var vp = ImGui.GetMainViewport();
            ImGui.SetNextWindowViewport(vp.ID);
            ImGui.SetNextWindowSize(vp.Size);
            ImGui.SetNextWindowPos(vp.Pos);
            ImGui.Begin("Camera output pixels", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings);
            var draw = ImGui.GetWindowDrawList();
            draw.PushClipRect(vp.Pos, vp.Pos + vp.Size, false);
            Image(mainImage, 0);
            if (!detach) Image(previewId, 40);
            Image(second.CameraTextureId, 80);
            draw.PopClipRect();
            ImGui.End();
            if (detach) preview.RenderNativeDetachedPreview();

            void Image(ulong id, int x) => draw.AddImage(new ImTextureRef(texId: id), vp.Pos + new Vector2(x, 0),
                vp.Pos + new Vector2(x + 32, 32), new Vector2(0, 1), new Vector2(1, 0));
        }
        int reads = renderer.SceneReadbacks, imports = presenter.LegacyImageReads;
        bool wasDirty = ProjectManager.Instance.IsDirty;
        var sm = SelectionManager.Instance;
        var savedSelection = sm.SelectedObjects.ToArray();
        try
        {
            window.DrawFrame = Draw;
            window.Render();
            Equal(VeldridImGuiRenderer.PreviewImage, previewId, "A distinct native preview ID");
            Equal(2, renderer.CameraFeedsRendered, "One render per distinct referenced camera");
            uint stable = screen.CameraTextureId;
            Check(stable != 0 && stable != second.CameraTextureId, "Material screens have distinct feed aliases");
            var first = readUi();
            pixel(first, 16, 7, 0, 255, 0);
            pixel(first, 16, 22, 255, 0, 0);
            pixel(first, 16, 1, 0, 0, 0);
            pixel(first, 55, 16, 0, 0, 255);
            pixel(first, 95, 16, 0, 0, 255);
            var priorMain = presenter.SceneView;
            w = 65; h = 37;
            green.IsHidden = true;
            window.Render();
            Equal(stable, screen.CameraTextureId, "Updating a feed keeps its alias");
            Check(ReferenceEquals(priorMain, presenter.SceneView) && presenter.PreviewView!.Target.Width == w,
                "Preview resize does not replace the queued main target");
            pixel(readUi(), 16, 7, 255, 0, 0);
            // The camera now sees its own screen. It must sample the previously completed red image.
            a.Position = new vec3(0, 0, 1);
            window.Render();
            pixel(readUi(), 16, 16, 255, 0, 0);
            Equal(reads, renderer.SceneReadbacks, "Live previews and camera-on-camera materials never stage the scene");
            Equal(0, assets.FeedReadbacks + assets.FeedUploads, "No feed pixels cross the compatibility bridge");
            Equal(0u, preview.ColorTexture, "A native-only preview has not allocated its legacy framebuffer");
            Equal(imports, presenter.LegacyImageReads, "The UI resolves both native views and screen aliases directly");

            string thumb = fixture.NewPath(".png");
            Check(mainView.SaveThumbnail(thumb, 8, 8), "Capture the main image after camera renders");
            using (var stream = File.OpenRead(thumb))
            {
                var png = StbImageSharp.ImageResult.FromStream(stream, StbImageSharp.ColorComponents.RedGreenBlue);
                Check(png.Data[(4 * 8 + 4) * 3] == 255, "Thumbnail is the red main view, not the blue preview");
            }
            detach = preview.Undocked = true;
            window.Render();
            int swaps = presenter.PresentedWindows;
            window.Render();
            Check(ImGui.GetPlatformIO().Viewports.Size == 2 && presenter.PresentedWindows == swaps + 2 && !preview.UsesOpenGlScene,
                "The production undocked camera presents on its own native swapchain");
            detach = false;
            preview.DockToInlineVisible();
            window.Render();
            Equal(1, ImGui.GetPlatformIO().Viewports.Size, "Docking releases the camera swapchain");

            a.Position = new vec3(8, 0, 1);
            red.Visuals[0].Albedo = vec3.UnitY;
            Check(preview.CaptureCurrentViewRgb(32, 32, false, out var capture), "Native export samples current native camera feeds");
            int center = (16 * 32 + 16) * 3;
            Check(capture[center] == 0 && capture[center + 1] == 255 && capture[center + 2] == 0,
                "Export contains the newly green screen, not the earlier red frame");
            Equal(0, assets.FeedReadbacks, "Native export does not synchronize feeds to GL");
            Equal(1, renderer.ExportReadbacks, "Only the final export texture was staged");
            preview.ResizeFboPublic(32, 32);
            preview.RenderScenePublic(display.ViewCamera, display, 32, 32);
            Equal(2, assets.FeedReadbacks, "An actual GL consumer synchronizes the camera feeds");

            // Reflections render natively once their shader variant has compiled.
            var offscreen = Plane(80, 0, 0, 1, 1, vec3.Ones);
            offscreen.Visuals[0].Reflection = 0.5f;
            preview.UpdateCameraTextureFeeds();
            Check(mainView.NativeMaterialsReady(renderer, wait: true), "The reflective material variant compiles");
            Check(preview.RenderCameraPreview(b.ViewCamera, b, 32, 32) != preview.ColorTexture && !preview.UsesOpenGlScene,
                "A reflective preview renders natively");
            mainView.SceneObjects.Remove(offscreen);

            // A material whose native variant is unavailable keeps the legacy camera path and its live images.
            var redGraph = OwnedImageGraph(MakeGraphImage("red.png", [255, 0, 0, 255]));
            var materialFailures = (System.Collections.IDictionary)typeof(VeldridSceneRenderer)
                .GetField("_materialFailures", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(renderer)!;
            materialFailures[VeldridMaterialShaders.Key.For(redGraph.Program)] = "Unavailable in this test";
            screen.MaterialSettings = new MaterialSettings { CustomShader = redGraph, DoubleSided = true };
            mainView.UseNuxTRenderer = true;
            Equal((ulong)preview.ColorTexture, preview.RenderCameraPreview(b.ViewCamera, b, 32, 32), "Unavailable preview uses the GL target");
            Check(preview.UsesOpenGlScene, "A compatibility preview is reported as OpenGL");
            int beforeFallback = renderer.ExportReadbacks;
            Check(preview.CaptureCurrentViewRgb(32, 32, true, out var glGraph) && !preview.LastExportNative &&
                renderer.ExportReadbacks == beforeFallback && glGraph[center] > 100 && glGraph[center + 1] < 3 && glGraph[center + 2] < 3,
                "OpenGL raster export shows red graph emission rather than the underlying green camera feed");
            Check(!mainView.TryGetNuxTExportProgress(preview, out _, out _, out _),
                "A GL fallback camera must not start NuxT even while the native renderer has it selected");
            mainView.UseNuxTRenderer = false;
            screen.RestoreInheritedMaterialSettings();
            a.Position = new vec3(0, 0, 1);
            window.Render();
            pixel(readUi(), 16, 16, 0, 255, 0);
            Check(assets.FeedUploads > 0, "A recursive feed imports its last GL-written history before resuming native rendering");

            materialFailures.Clear();
            screen.MaterialSettings = new MaterialSettings { CustomShader = redGraph, DoubleSided = true };
            int beforeNative = renderer.ExportReadbacks;
            Check(preview.CaptureCurrentViewRgb(32, 32, true, out var nativeGraph) && preview.LastExportNative &&
                renderer.ExportReadbacks == beforeNative + 1 && nativeGraph[center] > 100 && nativeGraph[center + 1] < 3 &&
                nativeGraph[center + 2] < 3, "Native export draws the graph emission once its variant is available");
            screen.RestoreInheritedMaterialSettings();

            screen.CameraTextureObjectId = second.CameraTextureObjectId = "";
            preview.UpdateCameraTextureFeeds();
            screen.RefreshInheritedMaterials();
            Check(screen.CameraTextureId == 0 && screen.Visuals[0].TextureId == 0, "Removing a feed restores the authored material");
            presenter.ReleaseImages();
            Check(!gl.IsTexture(stable), "An unreferenced feed releases its compatibility name");

            screen.CameraTextureObjectId = a.ObjectId;
            a.Position = new vec3(8, 0, 1);
            b.AddEffect(CameraEffectType.DepthOfField);
            var lens = b.Effects.Single();
            mainView.RequestDepthOfFieldFocus(b, lens, DepthOfFieldFocusTarget.Foreground);
            second.CameraTextureObjectId = b.ObjectId;
            preview.UpdateCameraTextureFeeds();
            Check(mainView.IsDepthOfFieldFocusPending(b, lens), "Offscreen feed rendering cannot consume a focus request");
            typeof(Viewport).GetField("_pendingPreviewPick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(preview, (new Vector2(16.5f), new Vector2(32), false));
            long picks = renderer.PickTexelsRead;
            int focus = renderer.FocusDepthReads;
            preview.RenderCameraPreview(b.ViewCamera, b, 32, 32);
            Check(sm.SelectedObjects.SequenceEqual([blue]) && renderer.PickTexelsRead == picks + 1, "Preview clicks use the displayed native camera");
            Check(renderer.FocusDepthReads == focus + 1 && Math.Abs(lens.DepthOfField.Depth - 1f) < 0.001f,
                "Preview focus samples the visible camera's native depth");

            settings.ColorManagementEnabled = true;
            preview.ToggleHighQualityPreview();
            window.Render();
            Equal(Veldrid.PixelFormat.R16_G16_B16_A16_Float, presenter.PreviewView!.Target.Format, "Rendered preview retains HDR through camera effects");
            preview.ResizeFboPublic(512, 512);
            preview.RenderScenePublic(a.ViewCamera, a, 512, 512, highQuality: true, applyCameraEffects: true);
            var nativeFeed = GlTextureBridge.Read(gl, screen.CameraTextureId).Pixels;
            var glFeed = GlTextureBridge.Read(gl, preview.ColorTexture).Pixels;
            var (max, _, _, outliers) = ComparePixels(glFeed, nativeFeed, 2);
            Check(outliers == 0 && nativeFeed[(256 * 512 + 256) * 4 + 1] > 100 && nativeFeed[1] == 0,
                $"HDR feed converted to RGBA8 matches the OpenGL camera, including bars (max {max}, {outliers} outliers)");

            int previewDraws = renderer.CameraPreviewsRendered;
            int feedDraws = renderer.CameraFeedsRendered;
            window.DrawFrame = () =>
            {
                preview.BeginCameraViewsFrame();
                preview.RenderInline(ImGui.GetMainViewport().Pos, ImGui.GetMainViewport().Size, preview.GetSpawnedCamerasPublic());
            };
            window.Render();
            Check(renderer.CameraPreviewsRendered > previewDraws && !preview.UsesOpenGlScene && renderer.CameraFeedsRendered == feedDraws + 2,
                "The preview stays live even when the main viewport does not render");
        }
        finally
        {
            window.DrawFrame = original;
            preview.DisposeFramebufferResources();
            mainView.DisposeFramebufferResources();
            foreach (var mesh in meshes) mesh.Dispose();
            sm.ClearSelection();
            foreach (var obj in savedSelection) sm.SelectObject(obj);
            ProjectManager.Instance.SetDirty(wasDirty);
        }
    }
}
