using System.Reflection;
using System.Text.Json;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Veldrid;
using GLEnum = Silk.NET.OpenGL.GLEnum;
using PanelViewport = MineImatorSimplyRemade.core.ui.Panels.Viewport;

internal static partial class Program
{
    private static void MotionBlurPersistence(Fixture fixture)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var legacy = JsonSerializer.Deserialize("{}", AppJsonContext.Default.ProjectCameraEffectEntry)!;
        Near(180f, legacy.MotionBlur.ShutterAngle, "Older entries get the default shutter angle");

        var camera = new CameraSceneObject();
        camera.AddEffect(CameraEffectType.MotionBlur);
        camera.Effects[0].MotionBlur.ShutterAngle = 270f;
        var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(camera);
        var saved = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(snapshot, AppJsonContext.Default.ProjectSceneObjectEntry),
            AppJsonContext.Default.ProjectSceneObjectEntry)!;
        var (archive, _) = fixture.Roundtrip(camera);
        var library = (ProjectSceneObjectEntry)typeof(PropertiesPanel).GetMethod("CloneLibraryEntryRecursive", statics)!
            .Invoke(null, [saved])!;
        var apply = typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", statics)!;
        var loaded = new CameraSceneObject();
        apply.Invoke(null, [loaded, saved, null]);
        var duplicate = (CameraSceneObject)typeof(SceneTree).GetMethod("CreateSceneObjectDuplicate", instance)!
            .Invoke(new SceneTree(), [camera, new Dictionary<string, string>()])!;
        foreach (float angle in new[] { saved.CameraEffects[0].MotionBlur.ShutterAngle,
                     archive.Root.CameraEffects[0].MotionBlur.ShutterAngle, library.CameraEffects[0].MotionBlur.ShutterAngle })
            Near(270f, angle, "Shutter angle survives project and library serialization");
        foreach (var copy in new[] { loaded.Effects[0].MotionBlur, duplicate.Effects[0].MotionBlur,
                     CameraSceneObject.CloneEffect(camera.Effects[0]).MotionBlur })
        {
            Near(270f, copy.ShutterAngle, "Shutter angle survives serialization and copying");
            Check(!ReferenceEquals(camera.Effects[0].MotionBlur, copy), "Copies own independent settings");
            copy.ShutterAngle = 90f;
            Near(270f, camera.Effects[0].MotionBlur.ShutterAngle, "Copy edits leave original unchanged");
        }

        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { camera }])!;
        ulong original = Hash();
        camera.Effects[0].MotionBlur.ShutterAngle = 300f;
        Check(Hash() != original, "Shutter angle changes dirty fingerprint");
        apply.Invoke(null, [camera, snapshot, null]);
        Equal(original, Hash(), "Undo restores motion blur state");

        const string path = "camera.effect.0.motion_blur.shutter_angle";
        var paths = (IEnumerable<string>)typeof(Timeline).GetMethod("GetKeyframePropertyPaths", statics)!
            .Invoke(null, [camera])!;
        Check(paths.Contains(path), "Timeline discovers shutter angle");
        var timeline = new Timeline();
        var get = typeof(Timeline).GetMethod("GetPropertyValue", instance)!;
        var set = typeof(Timeline).GetMethod("SetPropertyValue", instance)!;
        var interpolate = typeof(Timeline).GetMethod("InterpolateKeyframes", instance)!;
        var keys = new List<TimelineKeyframe>
        {
            new() { Frame = 0, Value = 0f }, new() { Frame = 10, Value = 360f }
        };
        foreach (int frame in new[] { 0, 5, 10, 5, 0 })
        {
            float value = Convert.ToSingle(interpolate.Invoke(timeline, [keys, path, frame]));
            set.Invoke(timeline, [camera, path, value, null]);
            Near(frame * 36f, Convert.ToSingle(get.Invoke(timeline, [camera, path])), "Shutter angle animates and reverse seeks");
        }

        camera.Effects[0].MotionBlur.SetValue("shutter_angle", -1f);
        Near(0f, camera.Effects[0].MotionBlur.ShutterAngle, "Shutter angle lower limit");
        camera.Effects[0].MotionBlur.SetValue("shutter_angle", 400f);
        Near(360f, camera.Effects[0].MotionBlur.ShutterAngle, "Shutter angle upper limit");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            bool rejected = false;
            try { camera.Effects[0].MotionBlur.SetValue("shutter_angle", invalid); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "Nonfinite shutter angles rejected");
        }
    }

    private static void MotionBlurSampling(Fixture fixture)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var viewport = new PanelViewport();
        var camera = new CameraSceneObject();
        var otherCamera = new CameraSceneObject();
        camera.ObjectId = Guid.NewGuid().ToString("N");
        otherCamera.ObjectId = Guid.NewGuid().ToString("N");
        viewport.SceneObjects.Add(camera);
        viewport.SceneObjects.Add(otherCamera);
        var timeline = new Timeline { Viewport = viewport };
        var instanceProperty = typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!;
        var previousTimeline = instanceProperty.GetValue(null);
        instanceProperty.SetValue(null, timeline);
        try
        {
            var tracks = (Dictionary<string, List<TimelineKeyframe>>)typeof(Timeline)
                .GetField("_propertyKeyframes", instance)!.GetValue(timeline)!;
            tracks[$"{camera.ObjectId}.position.x"] =
            [new() { Frame = 0, Value = 0f }, new() { Frame = 10, Value = 10f }];
            tracks[$"{camera.ObjectId}.camera.fov"] =
            [new() { Frame = 0, Value = 40f }, new() { Frame = 10, Value = 80f }];
            timeline.SetCurrentFrame(5);
            camera.SyncCameraToTransform();
            float originalX = camera.LocalPosition.x;
            float originalFov = camera.Fov;
            float sampledX = float.NaN;
            float sampledFov = float.NaN;
            var sampled = timeline.SampleMotionBlurCamera(camera, viewport.SceneObjects,
                () =>
                {
                    camera.SyncCameraToTransform();
                    return camera;
                }, sampledCamera =>
                {
                    sampledCamera.SyncCameraToTransform();
                    sampledX = sampledCamera.LocalPosition.x;
                    sampledFov = sampledCamera.Fov;
                    return sampledCamera.ViewCamera;
                });
            Check(sampled != null, "Neighboring frame returns the same active camera");
            Near(4f, sampledX, "Previous sample reads neighboring translation");
            Near(56f, sampledFov, "Previous sample reads neighboring zoom");
            Equal(5, timeline.CurrentFrame, "Sampling restores the playhead");
            Near(originalX, camera.LocalPosition.x, "Sampling restores camera transform");
            Near(originalFov, camera.Fov, "Sampling restores camera zoom");

            timeline.SetCurrentFrame(0);
            tracks[$"{camera.ObjectId}.position.x"] =
            [new() { Frame = 0, Value = 2f }, new() { Frame = 1, Value = 3f }];
            timeline.SetCurrentFrame(0);
            float firstFrameSample = float.NaN;
            timeline.SampleMotionBlurCamera(camera, viewport.SceneObjects, () => camera, sampledCamera =>
            {
                firstFrameSample = sampledCamera.LocalPosition.x;
                return sampledCamera.ViewCamera;
            });
            Near(3f, firstFrameSample, "Frame zero samples forward one frame");
            Equal(0, timeline.CurrentFrame, "Forward sample restores frame zero");
            Near(2f, camera.LocalPosition.x, "Forward sample restores the current pose");

            tracks[$"{camera.ObjectId}.position.x"] =
            [new() { Frame = 0, Value = 0f }, new() { Frame = 10, Value = 10f }];
            tracks[$"{camera.ObjectId}.camera.active"] =
            [new() { Frame = 4, Value = 0f }, new() { Frame = 5, Value = 1f }];
            tracks[$"{otherCamera.ObjectId}.camera.active"] =
            [new() { Frame = 4, Value = 1f }, new() { Frame = 5, Value = 0f }];
            timeline.SetCurrentFrame(5);
            int prepared = 0;
            var cutSample = timeline.SampleMotionBlurCamera(camera, viewport.SceneObjects,
                () => timeline.CurrentFrame == 5 ? camera : otherCamera,
                sampledCamera => { prepared++; return sampledCamera.ViewCamera; });
            Check(cutSample == null, "Camera cut rejects a neighboring frame from another camera");
            Equal(0, prepared, "Camera cut does not prepare the other camera");
            Equal(5, timeline.CurrentFrame, "Camera-cut sample restores the playhead");
            Near(5f, camera.LocalPosition.x, "Camera-cut sample restores transforms");
        }
        finally
        {
            instanceProperty.SetValue(null, previousTimeline);
        }
    }

    private static unsafe void MotionBlurControls(Fixture fixture)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(800, 700);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var camera = new CameraSceneObject();
            camera.AddEffect(CameraEffectType.MotionBlur);
            var panel = new PropertiesPanel();
            var draw = typeof(PropertiesPanel).GetMethod("DrawMotionBlurControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            System.Numerics.Vector2 input = default;
            void Frame(bool down = false)
            {
                io.AddMousePosEvent(input.X, input.Y);
                io.AddMouseButtonEvent(0, down);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(600, 300), ImGuiCond.Always);
                ImGui.Begin("Motion blur controls");
                var start = ImGui.GetCursorScreenPos();
                draw.Invoke(panel, [camera, 0]);
                Check(ImGui.GetCursorScreenPos().Y > start.Y, "Shutter-angle slider is visible");
                var minimum = ImGui.GetItemRectMin();
                var maximum = ImGui.GetItemRectMax();
                input = minimum + (maximum - minimum) * new System.Numerics.Vector2(0.4f, 0.5f);
                ImGui.End();
                ImGui.Render();
            }
            Frame();
            Frame();
            Frame(true);
            Frame(false);
            Check(camera.Effects[0].MotionBlur.ShutterAngle != 180f, "Dragging slider edits shutter angle");
            Check(camera.Effects[0].MotionBlur.ShutterAngle is >= 0f and <= 360f, "Slider clamps shutter angle");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static void MotionBlurGraphics(Fixture fixture)
    {
        using var oracle = new GlPostOracle(96, 64);
        uint width = oracle.Width, height = oracle.Height;
        var timeline = new Timeline { Viewport = oracle.Viewport };
        var instanceProperty = typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!;
        var previousTimeline = instanceProperty.GetValue(null);
        instanceProperty.SetValue(null, timeline);
        var camera = new CameraSceneObject();
        camera.ObjectId = Guid.NewGuid().ToString("N");
        camera.AddEffect(CameraEffectType.MotionBlur);
        camera.Effects[0].MotionBlur.ShutterAngle = 0f;
        oracle.Viewport.SceneObjects.Add(camera);
        try
        {
            var tracks = (Dictionary<string, List<TimelineKeyframe>>)typeof(Timeline)
                .GetField("_propertyKeyframes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(timeline)!;
            tracks[$"{camera.ObjectId}.position.x"] =
            [new() { Frame = 0, Value = 0f }, new() { Frame = 10, Value = 1f }];
            timeline.SetCurrentFrame(5);
            camera.SyncCameraToTransform();
            var currentCamera = (Camera)oracle.Call("BuildPreparedCamera", camera.ViewCamera, camera)!;
            var previousCamera = (Camera)oracle.Call("SampleMotionBlurCamera", camera)!;
            float depth = 0.99f;
            oracle.SetDepth(depth);
            byte[] input = MakeParityImage(width, height);
            for (int y = 0; y < (int)height; y++)
            for (int x = 0; x < (int)width; x++)
            {
                if ((x + y) % 17 != 0) continue;
                int p = (y * (int)width + x) * 4;
                input[p] = 241;
                input[p + 1] = 73;
                input[p + 2] = 199;
                input[p + 3] = 0;
            }
            Check(input.Where((_, index) => index % 4 == 3).Any(alpha => alpha == 0),
                "Motion blur fixture includes transparent pixels");
            uint DepthTexture() => (uint)typeof(PanelViewport)
                .GetField("_depthTex", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(oracle.Viewport)!;
            byte[] RunOpenGl() => oracle.Run(input, targets => oracle.Call("ApplyMotionBlurPass", targets.Fbo,
                targets.ColorTexture, DepthTexture(), targets.GlowFbo, targets.GlowTexture,
                width, height, currentCamera, camera));

            byte[] zeroShutter = RunOpenGl();
            Check(zeroShutter.SequenceEqual(input), "Zero shutter is an exact OpenGL no-op");

            tracks[$"{camera.ObjectId}.position.x"] =
            [new() { Frame = 0, Value = 0.5f }, new() { Frame = 10, Value = 0.5f }];
            timeline.SetCurrentFrame(5);
            camera.SyncCameraToTransform();
            currentCamera = (Camera)oracle.Call("BuildPreparedCamera", camera.ViewCamera, camera)!;
            camera.Effects[0].MotionBlur.ShutterAngle = 360f;
            Check(ReferenceEquals(Timeline.Instance, timeline), "Graphics viewport uses the test timeline");
            Check(camera.Effects[0].Enabled && camera.Effects[0].Type == CameraEffectType.MotionBlur,
                "Motion blur effect is enabled for the static-camera sample");
            Check(timeline.SampleMotionBlurCamera(camera, oracle.Viewport.SceneObjects, () => camera,
                sampledCamera => sampledCamera.ViewCamera) != null, "Timeline returns the static-camera sample");
            var staticPrevious = (Camera)oracle.Call("SampleMotionBlurCamera", camera)!;
            Check(staticPrevious != null, "Viewport resolves the static-camera sample");
            Camera staticCamera = currentCamera;
            byte[] staticPixels = oracle.Run(input, targets => oracle.Call("ApplyMotionBlurPass", targets.Fbo,
                targets.ColorTexture, DepthTexture(), targets.GlowFbo, targets.GlowTexture,
                width, height, currentCamera, camera));
            Check(staticPixels.SequenceEqual(input), "Static camera is an exact OpenGL no-op");
            Check(staticPrevious!.GetViewMatrix().Equals(currentCamera.GetViewMatrix()), "Static sample has the same view matrix");

            var motionCases = new List<(string Name, byte[] Pixels, Camera Current, Camera Previous)>();
            void RenderMotionCase(string name, float positionEnd, float rotationEnd, float fovStart, float fovEnd)
            {
                tracks[$"{camera.ObjectId}.position.x"] =
                    [new() { Frame = 0, Value = 0f }, new() { Frame = 10, Value = positionEnd }];
                tracks[$"{camera.ObjectId}.rotation.y"] =
                    [new() { Frame = 0, Value = 0f }, new() { Frame = 10, Value = rotationEnd }];
                tracks[$"{camera.ObjectId}.camera.fov"] =
                    [new() { Frame = 0, Value = fovStart }, new() { Frame = 10, Value = fovEnd }];
                timeline.SetCurrentFrame(5);
                camera.SyncCameraToTransform();
                currentCamera = (Camera)oracle.Call("BuildPreparedCamera", camera.ViewCamera, camera)!;
                previousCamera = (Camera)oracle.Call("SampleMotionBlurCamera", camera)!;
                Check(previousCamera != null, $"{name} camera motion has a neighboring sample");
                byte[] pixels = RunOpenGl();
                Check(!pixels.SequenceEqual(input), $"{name} changes OpenGL scene pixels");
                Check(pixels.SequenceEqual(RunOpenGl()), $"{name} camera samples render deterministically");
                Check(timeline.CurrentFrame == 5, $"{name} sampling restores the timeline frame");
                motionCases.Add((name, pixels, currentCamera, previousCamera!));
            }

            RenderMotionCase("Translation", 1f, 0f, 70f, 70f);
            RenderMotionCase("Rotation", 0f, 30f, 70f, 70f);
            RenderMotionCase("Zoom", 0f, 0f, 50f, 90f);
            foreach (var motionCase in motionCases)
            for (int p = 0; p < motionCase.Pixels.Length; p += 4)
                if (motionCase.Pixels[p + 3] == 0)
                    Check(motionCase.Pixels[p] == 0 && motionCase.Pixels[p + 1] == 0 && motionCase.Pixels[p + 2] == 0,
                        "Transparent output remains premultiplied-alpha correct");

            int backendsRun = 0;
            foreach (var backend in new[] { GraphicsBackend.Direct3D11, GraphicsBackend.Vulkan })
            {
                if (!GraphicsDevice.IsBackendSupported(backend))
                {
                    Console.WriteLine($"  {backend}: not supported on this machine, skipped");
                    continue;
                }
                using var harness = new VeldridPostHarness(backend);
                var staticEffects = VeldridCameraEffects.MotionBlur(camera, staticCamera, staticPrevious,
                    (float)width / height).ToArray();
                var staticNative = harness.Run(input, width, height, staticEffects, depth);
                Check(staticNative.SequenceEqual(input), $"Static camera is an exact {backend} no-op");
                foreach (var motionCase in motionCases)
                {
                    var effects = VeldridCameraEffects.MotionBlur(camera, motionCase.Current, motionCase.Previous,
                        (float)width / height).ToArray();
                    var actual = harness.Run(input, width, height, effects, depth);
                    var (max, mean, differing, outliers) = ComparePixels(motionCase.Pixels, actual, 3);
                    Check(outliers == 0,
                        $"Motion blur {motionCase.Name} {backend}: {outliers} pixels differ by more than 3 levels (max {max}, mean {mean:F3})");
                    Console.WriteLine($"  Motion blur {motionCase.Name} {backend}: max {max}, mean {mean:F3}, {differing} differing pixels, {outliers} outliers");
                }
                backendsRun++;
            }
            Check(backendsRun > 0, "At least one native graphics backend must be available for motion blur parity");
            Equal(GLEnum.NoError, oracle.Gl.GetError(), "Motion blur OpenGL error state");
        }
        finally
        {
            instanceProperty.SetValue(null, previousTimeline);
        }
    }
}