using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.render;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core.objs;

internal static partial class Program
{
    private static void VeldridExportOutputs(Fixture fixture, Viewport main, SceneObject obj)
    {
        const uint width = 39, height = 31;
        var renderer = VeldridContext.SceneRenderer!;
        var preview = new Viewport { MainViewport = main, Gl = main.Gl, IsPreviewViewport = true, OverlaysEnabled = true };
        var panel = new PropertiesPanel { UseSky = false, FogEnabled = false, ShadowsEnabled = false, AmbientOcclusionEnabled = false,
            TransparentBackground = true, ColorManagementEnabled = true, AntiAliasingEnabled = false, IndirectLightingEnabled = false,
            NuxTSamples = 3, NuxTMaxBounces = 0, NuxTResolutionScale = 0.25f, NuxTDenoiserEnabled = false };
        main.PropertiesPanel = panel;
        main.PreviewViewport = preview;
        main.Camera.Distance = 1;
        main.Camera.Yaw = main.Camera.Pitch = 0;
        main.Camera.FovY = MathF.PI / 2;
        main.UseNuxTRenderer = false;
        var mesh = obj.Visuals.Single();
        mesh.Alpha = 0.65f;
        var exporter = new RenderExporter(preview);
        try
        {
            Check(preview.CaptureCurrentView(width, height, true, out var rgba, rgba: true) && preview.LastExportNative,
                "Rendered RGBA export uses the native destination");
            Equal((int)(width * height * 4), rgba.Length, "Tight odd-size RGBA8 rows");
            int topLeft = (int)((height / 4 * width + width / 4) * 4);
            int bottomLeft = (int)((height * 3 / 4 * width + width / 4) * 4);
            Check(rgba[topLeft + 2] > rgba[topLeft] && rgba[bottomLeft] > rgba[bottomLeft + 2] &&
                rgba[topLeft + 3] is >= 164 and <= 167 && rgba[3] == 0, "HDR -> RGBA8 preserves top-down color, coverage and clear alpha");
            Check(preview.CaptureCurrentViewRgb(width, height, true, out var rgb) &&
                rgb.SequenceEqual(rgba.Where((_, i) => i % 4 != 3)), "RGB export removes only the alpha, including odd row pitches");
            string png = exporter.ExportImage((int)width, (int)height, "png", fixture.NewPath(".png"), highQuality: true);
            Check(DecodeTransparencyFile(png).SequenceEqual(rgba), "FFmpeg decodes the production export PNG to exactly the native RGBA frame");
            obj.IsHidden = true;
            Check(preview.CaptureCurrentView(width, height, true, out var hidden, rgba: true) && hidden.All(v => v == 0),
                "Hidden objects are excluded by default");
            Check(preview.CaptureCurrentView(width, height, true, out var shown, showHiddenObjects: true, rgba: true) && shown.SequenceEqual(rgba),
                "Show hidden objects is scoped to the export, including HDR post-processing");
            obj.IsHidden = false;
            string movie;
            using (var video = exporter.CreateVideoSession((int)width, (int)height, 24, 12000, "mov", fixture.NewPath(".mov"), rgba: true))
            {
                video.AppendFrame(rgba);
                video.AppendFrame(hidden);
                video.Complete();
                movie = video.OutputPath;
            }
            byte[] frames = DecodeTransparencyFile(movie);
            Equal(2 * rgba.Length, frames.Length, "Decoded video contains exactly two frames");
            VerifyMovieAlpha(rgba, frames.AsSpan(0, rgba.Length));
            VerifyMovieAlpha(hidden, frames.AsSpan(rgba.Length));
            Equal(0u, preview.ColorTexture, "Exports do not allocate an OpenGL camera framebuffer");

            mesh.TextureId = 0;
            mesh.Alpha = 1f;
            mesh.Albedo = vec3.UnitX;
            panel.ColorManagementEnabled = false;
            main.UseNuxTRenderer = true;
            obj.IsHidden = true;
            preview.ToggleHighQualityPreview();
            int initialSamples = renderer.NuxTSamplesDispatched;
            for (int i = 1; i <= 3; i++)
            {
                Check(preview.CaptureCurrentView(width, height, true, out var traced, out bool complete, out int samples, out int total,
                    showHiddenObjects: true, rgba: true, progressiveNuxTExport: true) && preview.LastExportNative,
                    "NuxT export uses native compute and composition with export-specific visibility");
                Equal(i, samples, "One progressive export sample per poll");
                Check(total == 3 && complete == (i == total), "The encoder cannot finish before the final sample");
                int at = ((int)(height / 2 * width + width / 2)) * 4;
                Check(traced[at] is >= 187 and <= 189 && traced[at + 1] == 0 && traced[at + 3] == 255,
                    $"NuxT tone-mapped red must reach export, not raster red: {traced[at]},{traced[at + 1]},{traced[at + 3]}");
                if (i == 1) preview.RenderCameraPreview(main.Camera, null, 15, 13);
            }
            Equal(initialSamples + 3, renderer.NuxTSamplesDispatched, "NuxT traced every sample on the selected device, not GL or CPU");
            preview.CancelNuxTExportCapture();
            Check(!main.TryGetNuxTExportProgress(preview, out _, out _, out _), "Cancellation releases the independent export accumulator");
            obj.IsHidden = false;
            obj.MaterialSettings = new MaterialSettings { CustomShader = OwnedImageGraph(), DoubleSided = true };
            int center = (int)(height / 2 * width + width / 2) * 4;
            Check(preview.CaptureCurrentView(width, height, true, out var graph, rgba: true) && preview.LastExportNative &&
                graph[center] < 3 && graph[center + 1] is > 110 and < 125 && graph[center + 2] < 3,
                "A graph-owned image contributes green emission to the native NuxT export");
            Equal(0u, preview.ColorTexture, "NuxT graph export never allocated a compatibility camera framebuffer");
            Console.WriteLine($"  {VeldridContext.GraphicsDevice!.BackendType}: PNG, two-frame MOV, hidden meshes, HDR, progressive NuxT and graph emission matched.");
        }
        finally
        {
            main.UseNuxTRenderer = false;
            obj.IsHidden = false;
            obj.RestoreInheritedMaterialSettings();
            main.PropertiesPanel = null;
            main.PreviewViewport = null;
            preview.DisposeFramebufferResources();
        }
    }
}
