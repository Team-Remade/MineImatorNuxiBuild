using System.Reflection;
using System.Text.Json;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static void VhsPersistence(Fixture fixture)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var addOptions = (string[])typeof(PropertiesPanel).GetField("CameraEffectAddOptions", statics)!.GetValue(null)!;
        Equal(Enum.GetValues<CameraEffectType>().Length, addOptions.Length, "Effect picker covers every camera effect");
        Equal("VHS", addOptions[(int)CameraEffectType.Vhs], "Effect picker adds VHS at its persisted enum index");
        var legacy = JsonSerializer.Deserialize("{}", AppJsonContext.Default.ProjectCameraEffectEntry)!;
        foreach (var control in VhsSettings.Controls)
            Near(50f, legacy.Vhs.GetValue(control.Key), $"Older camera entries retain the {control.Key} default");

        var camera = new CameraSceneObject();
        camera.AddEffect(CameraEffectType.Vhs);
        var settings = camera.Effects[0].Vhs;
        settings.Distortion = 35f;
        settings.Noise = -25f;
        settings.Scanlines = 75f;
        settings.ChromaShift = -150f;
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
        foreach (var copy in new[] { saved.CameraEffects[0].Vhs, archive.Root.CameraEffects[0].Vhs,
                     library.CameraEffects[0].Vhs, loaded.Effects[0].Vhs, duplicate.Effects[0].Vhs,
                     CameraSceneObject.CloneEffect(camera.Effects[0]).Vhs })
        {
            foreach (var control in VhsSettings.Controls)
                Near(settings.GetValue(control.Key), copy.GetValue(control.Key), "Saved/copied VHS control");
            Check(!ReferenceEquals(settings, copy), "Copies own independent VHS settings");
            copy.Distortion = 1f;
            copy.Noise = 2f;
            copy.Scanlines = 3f;
            copy.ChromaShift = 4f;
            Near(35f, settings.Distortion, "Copy edits preserve source distortion");
            Near(-25f, settings.Noise, "Copy edits preserve source noise");
            Near(75f, settings.Scanlines, "Copy edits preserve source scanlines");
            Near(-150f, settings.ChromaShift, "Copy edits preserve source chroma shift");
        }

        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { camera }])!;
        ulong original = Hash();
        foreach (var control in VhsSettings.Controls)
        {
            settings = camera.Effects[0].Vhs;
            settings.SetValue(control.Key, settings.GetValue(control.Key) + 1f);
            Check(Hash() != original, $"{control.Key} changes dirty fingerprint");
            apply.Invoke(null, [camera, snapshot, null]);
            Equal(original, Hash(), $"Undo restores {control.Key}");
        }

        var paths = (IEnumerable<string>)typeof(Timeline).GetMethod("GetKeyframePropertyPaths", statics)!
            .Invoke(null, [camera])!;
        var timeline = new Timeline();
        var get = typeof(Timeline).GetMethod("GetPropertyValue", instance)!;
        var set = typeof(Timeline).GetMethod("SetPropertyValue", instance)!;
        var interpolate = typeof(Timeline).GetMethod("InterpolateKeyframes", instance)!;
        foreach (var control in VhsSettings.Controls)
        {
            string path = $"camera.effect.0.vhs.{control.Key}";
            Check(paths.Contains(path), $"Timeline discovers VHS {control.Key}");
            var keys = new List<TimelineKeyframe>
            {
                new() { Frame = 0, Value = -20f }, new() { Frame = 10, Value = 60f }
            };
            foreach (int frame in new[] { 0, 5, 10, 5, 0 })
            {
                float value = Convert.ToSingle(interpolate.Invoke(timeline, [keys, path, frame]));
                set.Invoke(timeline, [camera, path, value, null]);
                Near(-20f + frame * 8f, Convert.ToSingle(get.Invoke(timeline, [camera, path])),
                    $"VHS {control.Key} animates and reverse seeks");
            }
            settings = camera.Effects[0].Vhs;
            settings.SetValue(control.Key, -300f);
            Near(-300f, settings.GetValue(control.Key), $"VHS {control.Key} accepts signed values");
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                bool rejected = false;
                try { settings.SetValue(control.Key, invalid); }
                catch (ArgumentOutOfRangeException) { rejected = true; }
                Check(rejected, $"VHS {control.Key} rejects non-finite values");
            }
        }
    }

    private static unsafe void VhsControls(Fixture fixture)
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
            camera.AddEffect(CameraEffectType.Vhs);
            var panel = new PropertiesPanel();
            var draw = typeof(PropertiesPanel).GetMethod("DrawVhsControls", BindingFlags.Instance | BindingFlags.NonPublic)!;
            System.Numerics.Vector2 input = default, start = default;
            float pitch = 0f;
            void Frame(bool down = false)
            {
                io.AddMousePosEvent(input.X, input.Y);
                io.AddMouseButtonEvent(0, down);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(600, 300), ImGuiCond.Always);
                ImGui.Begin("VHS controls");
                start = ImGui.GetCursorScreenPos();
                pitch = ImGui.GetFrameHeightWithSpacing();
                draw.Invoke(panel, [camera, 0]);
                Near(pitch * VhsSettings.Controls.Length, ImGui.GetCursorScreenPos().Y - start.Y,
                    "Four visible VHS percentage sliders");
                ImGui.End();
                ImGui.Render();
            }
            Frame();
            for (int i = 0; i < VhsSettings.Controls.Length; i++)
            {
                var control = VhsSettings.Controls[i];
                float before = camera.Effects[0].Vhs.GetValue(control.Key);
                input = start + new System.Numerics.Vector2(200f, pitch * (i + 0.5f));
                Frame();
                Frame(true);
                Frame(false);
                Check(camera.Effects[0].Vhs.GetValue(control.Key) != before,
                    $"Actual ImGui VHS {control.Key} slider edits settings");
            }
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void VhsGraphics(Fixture fixture)
    {
        var glContext = SdlGlContext.TryCreate("VHS camera effect regression", 64, 64);
        Check(glContext != null, "OpenGL context");
        var singleton = typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!;
        var previousTimeline = singleton.GetValue(null);
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1f / 60f;
            using var gl = glContext!.CreateGL();
            const uint width = 128, height = 96;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var viewport = new Viewport { Gl = gl, OverlaysEnabled = false };
            viewport.InitFramebuffer(width, height);
            try
            {
                uint Field(string name) => (uint)typeof(Viewport).GetField(name, flags)!.GetValue(viewport)!;
                var pass = typeof(Viewport).GetMethod("ApplyVhsPass", flags)!;
                var timeline = new Timeline();
                singleton.SetValue(null, timeline);
                var frameField = typeof(Timeline).GetField("_currentFrame", flags)!;
                var input = new byte[width * height * 4];
                int Pixel(int x, int y) => (y * (int)width + x) * 4;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int p = Pixel(x, y);
                        input[p] = (byte)(x * 2);
                        input[p + 1] = (byte)(y * 2);
                        input[p + 2] = (byte)((x + y) % 256);
                        input[p + 3] = 197;
                    }
                byte[] Read(uint texture)
                {
                    var pixels = new byte[input.Length];
                    gl.BindTexture(GLEnum.Texture2D, texture);
                    fixed (byte* data = pixels)
                        gl.GetTexImage(GLEnum.Texture2D, 0, PixelFormat.Rgba, PixelType.UnsignedByte, data);
                    return pixels;
                }

                var camera = new CameraSceneObject();
                camera.AddEffect(CameraEffectType.Vhs);
                var settings = camera.Effects[0].Vhs;
                byte[] Render(int frame)
                {
                    frameField.SetValue(timeline, frame);
                    gl.ActiveTexture(GLEnum.Texture0);
                    gl.BindTexture(GLEnum.Texture2D, Field("_colorTex"));
                    fixed (byte* data = input)
                        gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, 0, width, height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
                    gl.Enable(GLEnum.DepthTest);
                    gl.Enable(GLEnum.CullFace);
                    gl.Enable(GLEnum.Blend);
                    pass.Invoke(viewport, [Field("_fbo"), Field("_glowFbo"), Field("_glowTex"), width, height, camera]);
                    Check(gl.IsEnabled(GLEnum.DepthTest) && gl.IsEnabled(GLEnum.CullFace) && gl.IsEnabled(GLEnum.Blend),
                        "VHS pass preserves GL enable state");
                    return Read(Field("_colorTex"));
                }

                settings.Distortion = settings.Noise = settings.Scanlines = settings.ChromaShift = 0f;
                Check(input.SequenceEqual(Render(0)), "All-zero VHS controls bypass the pass exactly");
                foreach (var control in VhsSettings.Controls)
                {
                    settings.Distortion = settings.Noise = settings.Scanlines = settings.ChromaShift = 0f;
                    settings.SetValue(control.Key, control.Key == "chroma_shift" ? 300f : 100f);
                    Check(!input.SequenceEqual(Render(0)), $"VHS {control.Key} changes rendered pixels");
                }
                settings.Distortion = 50f;
                settings.Noise = 50f;
                settings.Scanlines = 50f;
                settings.ChromaShift = 50f;
                byte[] first = Render(0);
                Check(first.SequenceEqual(Render(0)), "Paused VHS redraw is deterministic");
                Check(!first.SequenceEqual(Render(30)), "VHS artifacts advance with timeline time");
                for (int p = 3; p < first.Length; p += 4)
                    Equal(input[p], first[p], "VHS preserves source alpha");
                Check(first.SequenceEqual(Render(0)), "Backward VHS seeking exactly reproduces pixels");
                Equal(GLEnum.NoError, gl.GetError(), "VHS OpenGL errors");
            }
            finally
            {
                viewport.DisposeFramebufferResources();
            }
        }
        finally
        {
            singleton.SetValue(null, previousTimeline);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
            glContext!.Dispose();
        }
    }
}