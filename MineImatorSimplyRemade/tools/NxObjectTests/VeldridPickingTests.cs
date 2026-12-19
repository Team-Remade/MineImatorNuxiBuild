using System.Numerics;
using System.Reflection;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static void VeldridPickingParity(VeldridSceneRenderer renderer, GlPostOracle oracle)
    {
        var viewport = new Viewport { Gl = oracle.Gl };
        uint width = 96, height = 64;
        var origin = new Vector2(123.5f, 78.25f);
        var imageSize = new Vector2(192, 96);
        mat4 view = mat4.Translate(new vec3(0, 0, -5));
        mat4 projection = mat4.Ortho(-3, 3, -2, 2, 0.1f, 30f);
        var sm = SelectionManager.Instance;
        var previousSelection = sm.SelectedObjects.ToArray();
        var counter = typeof(SelectionManager).GetField("_nextPickColorId", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var previousId = counter.GetValue(sm);
        counter.SetValue(sm, 0xC0FE10);
        using var backMesh = new PlaneMesh(oracle.Gl, 7f, 5f, PlaneOrientation.XY) { DoubleSided = true };
        using var frontMesh = new PlaneMesh(oracle.Gl, 2f, 2f, PlaneOrientation.XY) { DoubleSided = true };
        var back = new SceneObject { PivotOffset = vec3.Zero };
        var front = new SceneObject { PivotOffset = vec3.Zero, Position = new(-1f, 0.5f, 1f) };
        var parent = new SceneObject { PivotOffset = vec3.Zero };
        parent.AddChild(front);
        front.Visuals.Add(frontMesh);
        back.Visuals.Add(backMesh);
        foreach (var obj in new[] { parent, front, back }) obj.AssignObjectId();
        viewport.SceneObjects.AddRange([parent, back]);
        viewport.SetGroundPlaneVisible(false);
        uint mask = oracle.CreateTexture([255, 255, 255, 255, 255, 255, 255, 0], 2, 1, false, false);
        frontMesh.AlphaMaskTextureId = mask;
        Vector2 Screen(int x, int y) => origin + new Vector2((x + 0.5f) / width, 1f - (y + 0.5f) / height) * imageSize;
        void Click(VeldridSceneRenderer? device, Vector2 at, bool ctrl = false, Action<vec3>? place = null, Action<vec3, vec3>? orient = null) =>
            viewport.ExecuteViewportPick(width, height, view, projection, viewport.SceneObjects, origin, imageSize, at, ctrl, device, place, orient);
        void Select(int x, int y, SceneObject? expected, string message)
        {
            foreach (var device in new[] { null, renderer })
            {
                sm.ClearSelection();
                Click(device, Screen(x, y));
                Check(expected == null ? sm.SelectedObjects.Count == 0 : sm.SelectedObjects.SequenceEqual([expected]),
                    $"{(device == null ? "GL" : "native")} {message}: expected {expected?.PickColorId ?? 0}, got {sm.SelectedObjects.FirstOrDefault()?.PickColorId ?? 0}");
            }
        }
        void Place(int x, int y, vec3 expected, vec3 normal, int texels, string label)
        {
            long before = renderer.PickTexelsRead;
            foreach (var device in new[] { null, renderer })
            {
                int calls = 0;
                Click(device, Screen(x, y), orient: (position, axis) =>
                {
                    calls++;
                    Check((expected - position).Length < 0.0003f, $"{label}: expected {expected}, got {position}");
                    Equal(normal, axis, $"{(device == null ? "GL" : "native")} {label} normal");
                });
                Equal(1, calls, label + " places exactly once");
            }
            Equal((long)texels, renderer.PickTexelsRead - before, label + " staged texel count");
        }
        vec3 World(int x, int y, float z) => new(6f * (x + 0.5f) / width - 3f, 4f * (y + 0.5f) / height - 2f, z);
        try
        {
            long initial = renderer.PickTexelsRead;
            Click(renderer, Screen(20, 45));
            Check(sm.SelectedObjects.SequenceEqual([front]), "First native pick resolves the high 24-bit ID");
            Equal(initial + 1, renderer.PickTexelsRead, "One texel for ordinary selection");
            Equal(0u, (uint)typeof(Viewport).GetField("_pickFbo", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(viewport)!,
                "A successful native pick allocates no GL pick framebuffer");
            Select(20, 45, front, "nearest masked surface in an offset/scaled viewport");
            Select(39, 45, back, "transparent mask reveals the farther object");
            Select(20, 6, back, "vertical screen coordinate mapping");
            foreach (var device in new[] { null, renderer })
            {
                Click(device, origin + new Vector2(20.5f / width, 40f / height) * imageSize);
                Check(sm.SelectedObjects.SequenceEqual([back]), "An exact row boundary belongs to the lower screen row");
                sm.SelectOnly(front);
                Click(device, Screen(39, 45), ctrl: true);
                Check(sm.SelectedObjects.SequenceEqual([front, back]), "Ctrl adds the clicked object");
                Click(device, Screen(20, 45), ctrl: true);
                Check(sm.SelectedObjects.SequenceEqual([back]), "Ctrl toggles the clicked object off");
                Click(device, origin - Vector2.One, ctrl: true);
                Check(sm.SelectedObjects.SequenceEqual([back]), "Ctrl outside preserves selection");
                Click(device, origin - Vector2.One);
                Check(sm.SelectedObjects.Count == 0, "Outside clears an unmodified selection");
            }

            parent.CombineChildren = true;
            parent.Modifiers = [new() { Count = 2, Distance = 3f }];
            Select(68, 45, parent, "array instance resolves its combined owner");
            parent.CombineChildren = false;
            parent.Modifiers.Clear();
            front.IsLocked = true;
            Select(20, 45, parent, "locked child resolves selectable parent");
            front.IsLocked = false;
            front.IsHidden = true;
            Select(20, 45, back, "hidden hierarchy does not intercept hits");
            front.IsHidden = false;
            front.IsSelectable = false;
            Select(20, 45, back, "unselectable geometry is skipped for selection");
            Place(20, 45, World(20, 45, 1f), vec3.UnitZ, 9, "unselectable geometry is still a placement surface");
            front.IsSelectable = true;
            frontMesh.PickOnly = true;
            frontMesh.Alpha = 0f;
            Select(39, 45, front, "transparent helper is selectable even over a masked-out texel");
            Place(20, 45, World(20, 45, 0f), vec3.UnitZ, 9, "surface placement ignores pick-only helpers");
            frontMesh.PickOnly = false;
            frontMesh.Alpha = 1f;
            viewport.RequestObjectPlacementWithSurface((_, _) => { }, parent);
            Place(20, 45, World(20, 45, 0f), vec3.UnitZ, 9, "excluded root removes its full subtree");
            viewport.CancelObjectPlacement();
            Place(0, 0, World(0, 0, 0), vec3.UnitZ, 4, "lower-left border uses one-sided normal");
            width = 131; height = 77;
            Place(130, 39, World(130, 39, 0), vec3.UnitZ, 6, "resized right edge has no off-image neighbors");
            long pointReads = renderer.PickTexelsRead;
            vec3? hit = null;
            Click(renderer, Screen(130, 76), place: p => hit = p);
            Check(hit.HasValue && (hit.Value - World(130, 76, 0)).Length < 0.0003f, "Position-only placement unprojects the correct texel center");
            Equal(1L, renderer.PickTexelsRead - pointReads, "Position-only placement needs no normal samples");

            width = 96; height = 64;
            frontMesh.AlphaMaskTextureId = 0;
            frontMesh.Alpha = 0.48f;
            frontMesh.AlphaMode = MaterialAlphaMode.Hashed;
            int cut = 0, solid = 0;
            for (int i = 0; i < 16; i++)
            {
                var at = Screen(22 + i, 43);
                Click(null, at);
                bool glFront = sm.SelectedObjects.Contains(front);
                Click(renderer, at);
                Equal(glFront, sm.SelectedObjects.Contains(front), "Hashed alpha uses the full viewport's pixel coordinates");
                if (glFront) solid++; else cut++;
            }
            Check(cut > 0 && solid > 0, "Hashed fixture exercises both hits and holes");
            frontMesh.AlphaMode = MaterialAlphaMode.Blend;
            frontMesh.Alpha = 1f;
            frontMesh.DoubleSided = false;
            front.SetLocalRotation(new vec3(0, MathF.PI, 0));
            Select(20, 45, front, "object selection is double-sided");
            Place(20, 45, World(20, 45, 0), vec3.UnitZ, 9, "single-sided backface is not a placement surface");
            frontMesh.CullFrontFaces = true;
            Place(20, 45, World(20, 45, 1), vec3.UnitZ, 9, "inverted culling accepts the reversed face");
            front.SetLocalRotation(vec3.Zero);
            frontMesh.DoubleSided = true;
            var joint = new BoneSceneObject { BoneName = "picker-joint", PivotOffset = vec3.Zero, Position = new(1, 0.5f, 1) };
            parent.AddChild(joint);
            frontMesh.BoneNames.Add(joint.BoneName);
            frontMesh.BoneInverseBindMatrices.Add(mat4.Identity);
            frontMesh.BoneIndices.AddRange(Enumerable.Repeat(new ivec4(0, -1, -1, -1), frontMesh.Vertices.Count));
            frontMesh.BoneWeights.AddRange(Enumerable.Repeat(new vec4(1, 0, 0, 0), frontMesh.Vertices.Count));
            frontMesh.Upload();
            Select(20, 45, back, "skinning vacates the authored position");
            Select(67, 45, front, "displaced skin is picked outside the original bounds");
            var bone = new BoneSceneObject { PivotOffset = vec3.Zero, Position = new(0.25f, -0.75f, 2f), Scale = new vec3(3) };
            bone.AssignObjectId();
            bone.CreateIndicator(oracle.Gl);
            using var indicator = bone.IndicatorMesh;
            viewport.SceneObjects.Add(bone);
            Select(52, 20, bone, "bone display shape is selectable");
            Place(52, 20, World(52, 20, 0), vec3.UnitZ, 9, "bone display shape does not intercept placement");
            viewport.PreferencesPanel = new PreferencesPanel { HideRegularAssetBoneDisplayShapes = true };
            Select(52, 20, back, "hidden bone indicators are not pick targets");

            viewport.SceneObjects.Clear();
            viewport.SceneObjects.Add(back);
            back.SetLocalRotation(new vec3(0, MathF.PI / 2f, 0));
            view = mat4.LookAt(new vec3(3, 0.5f, 1), vec3.Zero, vec3.UnitY);
            projection = mat4.Perspective(0.9f, (float)width / height, 0.1f, 30f);
            var inv = (projection * view).Inverse;
            vec3 OnRay(float z)
            {
                var p = inv * new vec4((50.5f / width) * 2 - 1, (36.5f / height) * 2 - 1, z, 1f);
                return p.xyz / p.w;
            }
            vec3 rayStart = OnRay(-1), ray = OnRay(1) - rayStart;
            Place(50, 36, rayStart - ray * (rayStart.x / ray.x), vec3.UnitX, 9, "perspective wall face normal");
            viewport.SceneObjects.Clear();
            Select(20, 45, null, "empty scene never reuses a previous hit");
            projection = mat4.Ortho(-3, 3, -2, 2, 0.1f, 30f);
            view = mat4.LookAt(new vec3(0, 4, 0), vec3.Zero, -vec3.UnitZ);
            using var underground = new PlaneMesh(oracle.Gl, 8, 8, PlaneOrientation.XZ) { DoubleSided = true };
            var undergroundObj = new SceneObject { PivotOffset = vec3.Zero, Position = -vec3.UnitY };
            undergroundObj.Visuals.Add(underground);
            viewport.SceneObjects.Add(undergroundObj);
            viewport.SetGroundPlaneVisible(true);
            var planePoint = World(48, 32, 0);
            Place(48, 32, new vec3(planePoint.x, 0, -planePoint.y), vec3.UnitY, 9, "visible ground occludes underground geometry");
            viewport.SetGroundPlaneVisible(false);
            Place(48, 32, new vec3(planePoint.x, -1, -planePoint.y), vec3.UnitY, 9, "hidden ground does not occlude a real surface");
            Console.WriteLine($"  GL/native pick IDs, ctrl, helpers, hashed holes, borders, ground and face normals matched; {renderer.PickTexelsRead - initial} texels transferred.");
        }
        finally
        {
            sm.ClearSelection();
            foreach (var obj in previousSelection) sm.SelectObject(obj);
            counter.SetValue(sm, previousId);
            oracle.Gl.DeleteTexture(mask);
            viewport.DisposeFramebufferResources();
        }
    }

    private static void VeldridFocusParity(VeldridSceneRenderer renderer, VeldridPostHarness harness, GlPostOracle oracle)
    {
        const uint width = 65, height = 41;
        var viewport = new Viewport
        {
            Gl = oracle.Gl,
            PropertiesPanel = new PropertiesPanel
            {
                UseSky = false,
                FogEnabled = false,
                ShadowsEnabled = false,
                AmbientOcclusionEnabled = false,
                IndirectLightingEnabled = false,
                AntiAliasingEnabled = false,
                ColorManagementEnabled = false
            },
            OverlaysEnabled = false,
            UseNuxTRenderer = false
        };
        viewport.InitFramebuffer(width, height);
        viewport.ToggleHighQualityPreview();
        var preview = new Viewport { MainViewport = viewport, IsPreviewViewport = true, Gl = oracle.Gl, OverlaysEnabled = false };
        preview.InitPreviewViewport(width, height);
        preview.ToggleHighQualityPreview();
        var camera = viewport.Camera;
        camera.Target = vec3.Zero; camera.Yaw = camera.Pitch = 0; camera.Distance = 3;
        var settings = new CameraSceneObject { Fov = 90, Near = 0.1f, Far = 30f };
        settings.AddEffect(CameraEffectType.DepthOfField);
        var effect = settings.Effects[0];
        effect.DepthOfField.FocusRange = 0;
        effect.DepthOfField.FadeSize = 0.2f;
        effect.DepthOfField.BlurSize = 100;
        using var nearMesh = new PlaneMesh(oracle.Gl, 1, 1, PlaneOrientation.XY) { DoubleSided = true, Unlit = true };
        using var farMesh = new PlaneMesh(oracle.Gl, 0.22f, 0.22f, PlaneOrientation.XY) { DoubleSided = true, Unlit = true };
        var near = new SceneObject { PivotOffset = vec3.Zero, Position = vec3.UnitZ, IsSelectable = false };
        var far = new SceneObject { PivotOffset = vec3.Zero, Position = new(5f * (width - 1) / height, 5f * (height - 1) / height, -2f) };
        far.AssignObjectId();
        near.Visuals.Add(nearMesh);
        far.Visuals.Add(farMesh);
        viewport.SceneObjects.AddRange([near, far]);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        ulong DrawNative(CameraSceneObject? active) => viewport.RenderVeldridScene(renderer, harness.Processor, camera, active,
            width, height, Vector2.Zero, new Vector2(width, height));
        void Request(DepthOfFieldFocusTarget target, Vector2? point, Viewport source)
        {
            viewport.RequestDepthOfFieldFocus(settings, effect, target);
            if (point.HasValue)
                typeof(Viewport).GetField("_focusPoint", flags)!.SetValue(viewport, (source, point.Value, new Vector2(width, height)));
        }
        byte[] Compare(DepthOfFieldFocusTarget target, float expected, Vector2? point = null)
        {
            int before = renderer.FocusDepthReads;
            byte[] Sample(bool native)
            {
                effect.DepthOfField.Depth = 13;
                Request(target, point, native ? viewport : preview);
                if (!native) preview.RenderScenePublic(camera, settings, width, height);
                uint image = native ? checked((uint)DrawNative(settings)) : preview.ColorTexture;
                Check(!viewport.IsDepthOfFieldFocusPending(settings, effect) && Math.Abs(effect.DepthOfField.Depth - expected) < 0.0005f,
                    $"{(native ? "Native" : "GL")} {target}: expected focus {expected}, got {effect.DepthOfField.Depth}");
                return oracle.Read(image, width, height);
            }
            byte[] reference = Sample(false), actual = Sample(true);
            Equal(before + 1, renderer.FocusDepthReads, "One depth result per native focus request");
            var (max, mean, _, outliers) = ComparePixels(reference, actual, 2);
            if (outliers > 0)
            {
                var redraw = oracle.Read(checked((uint)DrawNative(settings)), width, height);
                int p = Enumerable.Range(0, actual.Length).First(i => Math.Abs(reference[i] - actual[i]) == max) & ~3;
                throw new InvalidOperationException($"{target}: {outliers} differing lens pixels, mean {mean:F3}; " +
                    $"({p / 4 % width},{p / 4 / width}) GL {string.Join(',', reference[p..(p + 4)])}, native {string.Join(',', actual[p..(p + 4)])}, " +
                    $"ordinary native redraw {string.Join(',', redraw[p..(p + 4)])} ({ComparePixels(actual, redraw, 0).Outliers} pixels changed)");
            }
            return actual;
        }
        bool wasDirty = ProjectManager.Instance.IsDirty;
        var sm = SelectionManager.Instance;
        var savedSelection = sm.SelectedObjects.ToArray();
        var centerPoint = new Vector2(width, height) * 0.5f;
        try
        {
            sm.ClearSelection();
            int initial = renderer.FocusDepthReads;
            Request(DepthOfFieldFocusTarget.Foreground, null, viewport);
            DrawNative(null);
            Check(viewport.IsDepthOfFieldFocusPending(settings, effect), "A different camera doesn't consume a focus request");
            Equal(initial, renderer.FocusDepthReads, "No readback for an unrelated camera");
            Request(DepthOfFieldFocusTarget.PickPoint, centerPoint, preview);
            typeof(Viewport).GetField("_pendingPreviewPick", flags)!.SetValue(preview,
                (new Vector2(2 * width - 1, 1), new Vector2(2 * width, 2 * height), false));
            effect.DepthOfField.Depth = 13;
            preview.RenderScenePublic(camera, settings, width, height, applyCameraEffects: true);
            preview.RenderScenePublic(camera, settings, width, height, applyWatermark: true);
            Check(sm.SelectedObjects.Count == 0 && viewport.IsDepthOfFieldFocusPending(settings, effect),
                "Feed and export passes do not consume preview input");
            byte[] beforeFocus = oracle.Read(checked((uint)DrawNative(settings)), width, height);
            Check(viewport.IsDepthOfFieldFocusPending(settings, effect) && renderer.FocusDepthReads == initial,
                "A point clicked in a preview waits for that preview's depth");
            preview.RenderScenePublic(camera, settings, width, height);
            Check(sm.SelectedObjects.SequenceEqual([far]) && Math.Abs(effect.DepthOfField.Depth - 2f) < 0.0005f,
                "The next interactive preview resolves its own focus and its scaled selection click");
            byte[] afterFocus = Compare(DepthOfFieldFocusTarget.Foreground, 2);
            Check(ComparePixels(beforeFocus, afterFocus, 4).Outliers > 0, "Refocusing visibly sharpens the foreground");
            int edge = (15 * (int)width + 27) * 4, center = (20 * (int)width + 32) * 4;
            Check(afterFocus.AsSpan(edge, 3).SequenceEqual(afterFocus.AsSpan(center, 3)),
                "A focused plane with zero focus range stays sharp right up to its edge");
            Compare(DepthOfFieldFocusTarget.Background, 5);
            Compare(DepthOfFieldFocusTarget.PickPoint, 2, centerPoint);
            Compare(DepthOfFieldFocusTarget.PickPoint, 5, new Vector2(width - 0.5f, 0.5f));
            Compare(DepthOfFieldFocusTarget.PickPoint, settings.Far, new Vector2(width - 0.5f, 1));
            Compare(DepthOfFieldFocusTarget.PickPoint, settings.Far, new Vector2(0, height - 1));
            viewport.SceneObjects.Clear();
            ProjectManager.Instance.SetDirty(false);
            effect.DepthOfField.Depth = 7f;
            Request(DepthOfFieldFocusTarget.Background, null, viewport);
            DrawNative(settings);
            Check(!viewport.IsDepthOfFieldFocusPending(settings, effect) && viewport.DepthOfFieldFocusMessage.Length > 0 &&
                effect.DepthOfField.Depth == 7f && !ProjectManager.Instance.IsDirty, "An empty frame reports no surface without changing the lens");
            DrawNative(settings);
            Equal(initial + 7, renderer.FocusDepthReads, "Ordinary redraws never run a focus query");
            Console.WriteLine("  Camera focus: foreground, last-pixel background, clicked point, empty sky and request gating matched.");
        }
        finally
        {
            ProjectManager.Instance.SetDirty(wasDirty);
            sm.ClearSelection();
            sm.Gizmo = oracle.Viewport.Gizmo;
            foreach (var obj in savedSelection) sm.SelectObject(obj);
            preview.DisposeFramebufferResources();
            viewport.DisposeFramebufferResources();
        }
    }
}
