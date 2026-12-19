using System.Numerics;
using System.Reflection;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.gizmo;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static List<string> VeldridOverlayParity(VeldridSceneRenderer renderer, VeldridPostHarness harness, GlPostOracle oracle)
    {
        uint width = 144, height = 100;
        var viewport = new Viewport { Gl = oracle.Gl, PropertiesPanel = new PropertiesPanel
        {
            UseSky = false, TransparentBackground = true, FogEnabled = false, ShadowsEnabled = false,
            ColorManagementEnabled = false, AmbientOcclusionEnabled = false, IndirectLightingEnabled = false
        }, UseNuxTRenderer = false };
        viewport.InitFramebuffer(width, height);
        var preview = new Viewport { Gl = oracle.Gl, IsPreviewViewport = true, MainViewport = viewport };
        preview.InitPreviewViewport(width, height);
        var camera = viewport.Camera;
        camera.Target = vec3.Zero;
        camera.Pitch = camera.Yaw = 0f;
        camera.Distance = 3.2f;
        camera.FovY = MathF.PI / 3;
        var sm = SelectionManager.Instance;
        var gizmo = viewport.Gizmo!;
        var savedSelection = sm.SelectedObjects.ToArray();
        sm.ClearSelection();
        gizmo.Mode = 0;
        gizmo.Size = 28;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var target = typeof(Viewport).GetField("_colorTex", flags)!;
        var failures = new List<string>();
        void Require(bool condition, string message)
        {
            if (!condition) failures.Add(message);
        }
        byte[] GL(bool overlays)
        {
            preview.OverlaysEnabled = overlays;
            preview.RenderScenePublic(camera, null, width, height);
            return oracle.Read(preview.ColorTexture, width, height);
        }
        byte[] Native(bool overlays)
        {
            viewport.OverlaysEnabled = overlays;
            viewport.RenderVeldridScene(renderer, harness.Processor, camera, null, width, height, Vector2.Zero, new Vector2(width, height));
            return oracle.Read((uint)target.GetValue(viewport)!, width, height);
        }
        // Line rasterizers disagree at diamond/end-point boundaries. Only accept those
        // differences if a matching RGBA overlay pixel is within one pixel in BOTH directions.
        byte[] Compare(string label, int minimumChanged, bool lines = false)
        {
            byte[] baseline = GL(false), expected = GL(true), actual = Native(true);
            Require(ComparePixels(baseline, Native(false), 2).Outliers == 0, $"{label}: overlays-off parity");
            int changed = ComparePixels(baseline, expected, 4).Outliers;
            int drawn = ComparePixels(baseline, actual, 4).Outliers;
            Require(changed >= minimumChanged && drawn >= minimumChanged, $"{label}: visible overlay (GL {changed}, native {drawn})");
            var (max, mean, _, outliers) = ComparePixels(expected, actual, 2);
            int unmatched = lines ? Math.Max(Unmatched(expected, actual), Unmatched(actual, expected)) : outliers;
            Console.WriteLine($"  {label}: {changed}/{drawn} overlay pixels, max {max}, mean {mean:F3}, {unmatched} unmatched");
            Require(unmatched <= (lines ? Math.Max(3, changed / 20) : 1) &&
                (!lines || Math.Abs(changed - drawn) <= Math.Max(4, changed / 8)),
                $"{label}: native overlay differs from GL ({unmatched} unmatched, {changed}/{drawn} coverage)");
            return actual;

            int Unmatched(byte[] a, byte[] b)
            {
                int missing = 0;
                for (int y = 0; y < (int)height; y++)
                for (int x = 0; x < (int)width; x++)
                {
                    int at = (y * (int)width + x) * 4;
                    if (Close(a, at, baseline, at)) continue;
                    bool found = false;
                    for (int dy = -1; dy <= 1 && !found; dy++)
                    for (int dx = -1; dx <= 1 && !found; dx++)
                    {
                        if ((uint)(x + dx) >= width || (uint)(y + dy) >= height) continue;
                        found = Close(a, at, b, ((y + dy) * (int)width + x + dx) * 4);
                    }
                    if (!found) missing++;
                }
                return missing;
            }
            static bool Close(byte[] a, int i, byte[] b, int j)
            {
                for (int c = 0; c < 4; c++)
                    if (Math.Abs(a[i + c] - b[j + c]) > 4) return false;
                return true;
            }
        }

        using var cover = new PlaneMesh(oracle.Gl, 3.5f, 2f, PlaneOrientation.XY) { DoubleSided = true, Unlit = true, Albedo = new vec3(0.25f) };
        using var quad = new PlaneMesh(oracle.Gl, 1.6f, 1f, PlaneOrientation.XY) { DoubleSided = true, Unlit = true };
        uint mask = oracle.CreateTexture([255,255,255,255, 255,255,255,0, 255,255,255,0, 255,255,255,255], 4, 1, false, false);
        var coverObj = new SceneObject { PivotOffset = vec3.Zero };
        coverObj.SetLocalPosition(new vec3(0, 0, 0.6f));
        coverObj.Visuals.Add(cover);
        var parent = new SceneObject { PivotOffset = vec3.Zero };
        var child = new SceneObject { PivotOffset = vec3.Zero, InheritSelect = false };
        child.Visuals.Add(quad);
        parent.AddChild(child);
        try
        {
            viewport.SceneObjects.AddRange([coverObj, parent]);
            quad.AlphaMaskTextureId = mask;
            sm.SelectObject(parent);
            var cutout = Compare("Occluded selected child with a cutout mask", 100);
            oracle.Gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, mask);
            oracle.Gl.TexParameter(Silk.NET.OpenGL.GLEnum.Texture2D, Silk.NET.OpenGL.GLEnum.TextureMagFilter, (int)Silk.NET.OpenGL.GLEnum.Linear);
            var filtered = Compare("Independently filtered selection mask", 100);
            Require(ComparePixels(filtered, cutout, 4).Outliers > 20, "Mask filtering moves the inner silhouette edges");
            quad.PickOnly = true;
            quad.Alpha = 0f;
            var proxy = Compare("Forced-opaque selection proxy", 100);
            Require(ComparePixels(cutout, proxy, 4).Outliers > 50, "The alpha cutout changes the silhouette edges");
            child.ObjectVisible = false;
            Require(Native(true).SequenceEqual(Native(false)), "Hidden children leave no stale selection mask");
            child.ObjectVisible = true;
            quad.PickOnly = false;
            quad.Alpha = 1f;
            var joint = new BoneSceneObject { BoneName = "overlay-joint", PivotOffset = vec3.Zero };
            parent.AddChild(joint);
            quad.BoneNames.Add(joint.BoneName);
            quad.BoneInverseBindMatrices.Add(mat4.Identity);
            quad.BoneIndices.AddRange(Enumerable.Repeat(new ivec4(0,-1,-1,-1), quad.Vertices.Count));
            quad.BoneWeights.AddRange(Enumerable.Repeat(new vec4(1,0,0,0), quad.Vertices.Count));
            quad.Upload();
            joint.SetLocalPosition(new vec3(0.35f, 0.1f, 0));
            var posed = Compare("Single-deformation skinned outline", 100);
            Require(ComparePixels(filtered, posed, 4).Outliers > 70, "Selection follows the evaluated joint pose");

            width = 151; height = 107;
            typeof(Viewport).GetMethod("ResizeFramebuffer", flags)!.Invoke(viewport, [width, height]);
            preview.ResizeFboPublic(width, height);
            Compare("Selection mask after viewport resize", 100);
            gizmo.Mode = Gizmo3D.ToolMode.Move | Gizmo3D.ToolMode.Scale | Gizmo3D.ToolMode.Rotate;
            gizmo.ShowSelectionBox = true;
            camera.Pitch = 0.27f; camera.Yaw = 0.42f;
            var handles = Compare("Transform handles and depth-tested/x-ray bounds", 150, lines: true);
            gizmo.Mode = Gizmo3D.ToolMode.Move;
            gizmo.ShowSelectionBox = false;
            byte[] move = Native(true);
            Require(ComparePixels(handles, move, 4).Outliers > 100, "Changing gizmo modes changes the rendered handles");
            var size = new Vector2(width, height);
            Vector2? hover = null;
            for (int i = 0; i < move.Length && hover == null; i += 4)
            {
                if (move[i] < 225 || move[i + 1] > 80 || move[i + 2] > 110) continue;
                var p = new Vector2(i / 4 % width + 0.5f, height - i / 4 / width - 0.5f);
                if (Vector2.Distance(p, size * 0.5f) <= 10f) continue;
                gizmo.UpdateHover(p, camera, Vector2.Zero, size);
                if (gizmo.Hovering) hover = p;
            }
            var handlePixel = hover ?? throw new InvalidOperationException("No rendered move-axis handle was hit-testable.");
            var highlighted = Compare("Hover-highlighted move handle", 100);
            Require(ComparePixels(move, highlighted, 4).Outliers > 5, "Hover changes the native handle color");
            Check(gizmo.TryBeginEdit(handlePixel, camera, Vector2.Zero, size), "The hovered axis starts an edit");
            try
            {
                var drag = Compare("Active drag constraint axis", 100, lines: true);
                Require(ComparePixels(highlighted, drag, 4).Outliers > 20, "An active drag draws its constraint line");
            }
            finally { gizmo.EndEdit(); }
            sm.ClearSelection();
            viewport.SceneObjects.Clear();

            var light = new LightSceneObject { PivotOffset = vec3.Zero, LightColor = new(0.3f, 0.75f, 0.5f, 1),
                LightRange = 1.1f, LightSpotAngle = 65f };
            viewport.SceneObjects.Add(light);
            foreach (var type in new[] { LightType.Point, LightType.Spot, LightType.Fill })
            {
                light.Type = type;
                Compare($"{type} light billboards and guides", 40, lines: true);
            }
            viewport.SceneObjects.Add(coverObj);
            Compare("Occluded light with visible guides after alpha resolve", 40, lines: true);
            viewport.SceneObjects.Clear();

            var bone = new BoneSceneObject { PivotOffset = vec3.Zero };
            bone.SetLocalScale(new vec3(3f));
            bone.CreateIndicator(oracle.Gl);
            using var indicator = bone.IndicatorMesh;
            viewport.SceneObjects.AddRange([coverObj, bone]);
            Compare("Bone indicator through opaque scene", 30);
            viewport.PreferencesPanel = new PreferencesPanel { HideRegularAssetBoneDisplayShapes = true };
            Check(Native(true).SequenceEqual(Native(false)), "Hidden bone display shapes produce no pixels");
            viewport.SceneObjects.Clear();

            var spawner = new ParticleSpawnerSceneObject { SpawnBoxExtents = new(0.75f, 0.4f, 0.2f), PivotOffset = vec3.Zero };
            viewport.SceneObjects.Add(spawner);
            Compare("Particle emitter box", 60, lines: true);
            spawner.EmissionShape = ParticleEmissionShape.Sphere;
            Compare("Particle emitter ellipsoid", 80, lines: true);
            viewport.SceneObjects.Clear();
            var fluid = new FluidSceneObject { Settings = new FluidSettings { Bounds = new(0.65f, 0.4f, 0.25f) } };
            viewport.SceneObjects.Add(fluid);
            Compare("Fluid domain bounds", 50, lines: true);
            return failures;
        }
        finally
        {
            sm.ClearSelection();
            sm.Gizmo = oracle.Viewport.Gizmo;
            foreach (var obj in savedSelection) sm.SelectObject(obj);
            gizmo.Dispose();
            oracle.Gl.DeleteTexture(mask);
            preview.DisposeFramebufferResources();
            viewport.DisposeFramebufferResources();
        }
    }
}
