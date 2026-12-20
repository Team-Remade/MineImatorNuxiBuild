using System.Reflection;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.history;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static void ModifierApplyArrays(Fixture f)
    {
        var viewport = new Viewport();
        var stack = new SceneModifier { Count = 3, Axis = ArrayAxis.Y, Distance = 2 };
        var rake = new SceneModifier { Count = 2, RotationZ = 60, ScaleX = 0.8f };
        var body = new SceneModifier { Type = SceneModifierType.RigidBody, RigidBody = new() { Mass = 4f } };
        var source = new SceneObject { Name = "Body", PivotOffset = new vec3(0.1f), Modifiers = [stack, rake, body] };
        source.AssignObjectId();
        source.SetLocalPosition(new vec3(1, 2, 3));
        source.SetExplicitMaterialSettings();
        source.MaterialSettings.BlendColor = new vec4(0.3f, 0.5f, 0.7f, 1f);
        source.Keyframes["position.y"] = [new() { Frame = 0, Value = 0f }];
        source.Keyframes[$"modifier.{stack.Id}.count"] = [new() { Frame = 0, Value = 3f }];
        string massTrack = $"modifier.{body.Id}.rigid_body.mass";
        source.Keyframes[massTrack] = [new() { Frame = 0, Value = 4f }];
        var parent = new SceneObject { Name = "Group", PivotOffset = vec3.Zero };
        parent.AssignObjectId();
        parent.SetLocalRotation(new vec3(0, 0, 0.2f));
        parent.AddChild(source);
        var child = new SceneObject { Name = "Child", PivotOffset = vec3.Zero };
        child.AssignObjectId();
        child.SetLocalPosition(vec3.UnitY);
        source.AddChild(child);
        viewport.SceneObjects.Add(parent);
        var preview = new ModifierEvaluation(viewport.SceneObjects).GetDeltas(source);
        var world = source.GetWorldMatrix();
        var childWorld = child.GetWorldMatrix();

        var copies = new SceneTree { Viewport = viewport }.ApplyArrays(source);

        Equal(5, copies.Count, "Array count includes the original");
        Equal(6, parent.Children.Count, "Copies stay under the same parent");
        Equal(6, parent.Children.Select(o => o.ObjectId).Distinct().Count(), "Each copy is individually addressable");
        for (int i = 0; i < copies.Count; i++)
        {
            var copy = copies[i];
            Check(SceneObject.ArrayMatrixNear(preview[i + 1] * world, copy.GetWorldMatrix()), "Copied pose matches the preview");
            Check(SceneObject.ArrayMatrixNear(preview[i + 1] * childWorld, copy.Children.Single().GetWorldMatrix()),
                "The copied hierarchy matches the preview");
            Equal(body.RigidBody, RigidBodyEvaluation.ActiveModifier(copy)!.RigidBody, "Each copy has active rigid body settings");
            Equal(source.MaterialSettings.BlendColor, copy.MaterialSettings.BlendColor, "Copies keep the source material");
            Check(!ReferenceEquals(source.MaterialSettings, copy.MaterialSettings), "Material edits are independent");
            Check(!copy.Keyframes.ContainsKey("position.y") && copy.Keyframes.ContainsKey(massTrack),
                "Copies drop transform tracks but preserve other animation");
            Equal(1, new ModifierEvaluation(viewport.SceneObjects).GetDeltas(copy).Count, "Copies no longer instance themselves");
        }
        Check(source.Keyframes.ContainsKey("position.y") && !source.Keyframes.ContainsKey($"modifier.{stack.Id}.count"),
            "The original keeps transform animation and loses the applied Array tracks");
        Equal(body, source.Modifiers.Single(), "Only Array modifiers are applied");
    }

    private static void ModifierApplyRollback(Fixture f)
    {
        var array = new SceneModifier { Count = 3, Axis = ArrayAxis.X };
        var source = new SceneObject { Name = "Parent", PivotOffset = vec3.Zero, Modifiers = [array] };
        source.AssignObjectId();
        var child = new SceneObject { Name = "Independent position", PivotOffset = vec3.Zero, InheritPosition = false };
        child.AssignObjectId();
        source.AddChild(child);
        var viewport = new Viewport();
        viewport.SceneObjects.Add(source);

        bool rejected = false;
        try { new SceneTree { Viewport = viewport }.ApplyArrays(source); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "A preview affected by incompatible transform inheritance is rejected rather than approximated");
        Equal(source, viewport.SceneObjects.Single(), "Rejection does not leave extra objects");
        Equal(array, source.Modifiers.Single(), "Rejection keeps the preview intact");
    }

    private static void ModifierFrameSkip(Fixture f)
    {
        var skip = new SceneModifier { Type = SceneModifierType.FrameSkip, FrameSkipFrames = 4 };
        var obj = new SceneObject { Name = "Stepped", PivotOffset = vec3.Zero, Modifiers = [skip] };
        obj.AssignObjectId();
        obj.Keyframes["position.x"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 30f }];
        obj.Keyframes["rotation.z"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 90f }];
        obj.Keyframes["scale.x"] = [new() { Frame = 0, Value = 1f }, new() { Frame = 30, Value = 4f }];
        var child = new SceneObject { PivotOffset = vec3.Zero };
        child.AssignObjectId();
        child.Keyframes["position.y"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 30f }];
        obj.AddChild(child);
        var camera = new CameraSceneObject { PivotOffset = vec3.Zero, Modifiers = [skip] };
        camera.AssignObjectId();
        camera.Keyframes["position.x"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 30f }];
        var bone = WiggleMiBone();
        bone.AssignObjectId();
        bone.Modifiers = [skip];
        bone.Keyframes["mirotation.z"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 30f }];
        bone.Keyframes["bend.x"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 30f }];
        var path = StraightPath();
        foreach (var point in path.Children) point.AssignObjectId();
        var follower = new SceneObject
        {
            PivotOffset = vec3.Zero,
            Modifiers = [new() { Type = SceneModifierType.FollowPath, PathObjectId = path.ObjectId }, skip]
        };
        follower.AssignObjectId();
        follower.Keyframes["path_follow.offset"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 30, Value = 3f }];
        var viewport = new Viewport();
        viewport.SceneObjects.AddRange([obj, camera, bone, path, follower]);
        var timeline = new Timeline { Viewport = viewport };
        timeline.RefreshFromScene();
        int duration = timeline.MaxFrames;
        void Seek(int frame)
        {
            typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, frame);
            timeline.ApplyKeyframesAtCurrentFrame();
        }
        Seek(4);
        InverseKinematicsSolver.Evaluate(viewport.SceneObjects, 4);
        var bonePose = bone.GetWorldMatrixNoPivot();
        var pathPose = follower.GetWorldMatrixNoPivot();
        foreach (int frame in new[] { 0, 1, 3, 4, 7, 8, 29, 30, 31, 100, 7 })
        {
            Seek(frame);
            float sampled = Math.Min(30, frame / 4 * 4);
            Near(sampled, obj.LocalPosition.x, "Frame Skip samples the preceding grid boundary");
            Near(glm.Radians(sampled * 3), obj.LocalRotation.z, "Rotation uses the same stepped time");
            Near(1 + sampled / 10, obj.LocalScale.x, "Scale uses the same stepped time");
            Near(Math.Min(30, frame), child.LocalPosition.y, "Parent Frame Skip does not retime child tracks");
            Near(sampled, camera.LocalPosition.x, "Cameras use stepped keyframe sampling");
            Near(sampled, bone.GetEditableBendAngle().x, "Bone bends use stepped keyframe sampling");
            Near(sampled / 10, follower.PathFollowOffset, "Follow Path offsets use stepped keyframe sampling");
        }
        InverseKinematicsSolver.Evaluate(viewport.SceneObjects, 7);
        Equal(bonePose, bone.GetWorldMatrixNoPivot(), "Imported coupled rotation and bend repeat within a held pose");
        Equal(pathPose, follower.GetWorldMatrixNoPivot(), "Follow Path evaluates the held pose");
        MineImatorSimplyRemade.core.Services.Initialize();
        try { timeline.SetCurrentFrameForRender(7); }
        finally { MineImatorSimplyRemade.core.Services.Shutdown(); }
        Near(4, obj.LocalPosition.x, "Export uses the same stepped sample");
        timeline.SamplePhysicsFrame(11, () =>
        {
            Near(8, obj.LocalPosition.x, "Physics bakes sample stepped animation");
            Near(11, child.LocalPosition.y, "Physics bakes preserve independent child timing");
        }, includeWiggle: false);
        Near(4, obj.LocalPosition.x, "Physics sampling restores the previous held pose");
        Equal(7, timeline.CurrentFrame, "Frame Skip never changes the global playhead");
        Equal(duration, timeline.MaxFrames, "Frame Skip never changes timeline duration");
        Equal(30, obj.Keyframes["position.x"][1].Frame, "Frame Skip preserves authored keyframe times");
        Equal(30f, obj.Keyframes["position.x"][1].Value, "Frame Skip preserves authored keyframe values");

        obj.Modifiers[0] = skip with { FrameSkipFrames = 1 };
        Seek(7);
        Near(7, obj.LocalPosition.x, "One frame per pose restores normal animation");
        obj.Modifiers[0] = skip with { Enabled = false };
        Seek(7);
        Near(7, obj.LocalPosition.x, "Disabling restores normal animation");
        obj.Modifiers.Clear();
        Seek(7);
        Near(7, obj.LocalPosition.x, "Removing restores normal animation");
        obj.Modifiers = [skip];
        string prefix = $"modifier.{skip.Id}";
        obj.Keyframes[$"{prefix}.frame_skip.frames"] =
            [new() { Frame = 0, Value = 4f }, new() { Frame = 7, Value = 3f }];
        obj.Keyframes[$"{prefix}.enabled"] =
            [new() { Frame = 0, Value = 1f }, new() { Frame = 10, Value = 0f }];
        timeline.RefreshFromScene();
        foreach (var (frame, expected, step) in new[] { (6, 4f, 4), (7, 6f, 3), (10, 10f, 3), (6, 4f, 4) })
        {
            Seek(frame);
            Near(expected, obj.LocalPosition.x, "Animated controls use real time independent of track order and seek direction");
            Equal(step, obj.Modifiers[0].FrameSkipFrames, "Frames Per Pose is discrete between control keys");
        }
        foreach (int invalid in new[] { 0, -1 })
        {
            bool rejected = false;
            try { (skip with { FrameSkipFrames = invalid }).Validated(); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Non-positive saved Frame Skip settings are explicitly rejected");
        }
    }

    private static void ModifierFrameSkipShake(Fixture f)
    {
        var skip = new SceneModifier { Type = SceneModifierType.FrameSkip, FrameSkipFrames = 4 };
        var shake = new SceneModifier
        {
            Type = SceneModifierType.Shake,
            Shake = new() { RotationEnabled = true, BendEnabled = true, Intensity = 4, Speed = 3, KeyframeInfluence = 0.5f }
        };
        var bone = WiggleMiBone();
        bone.AssignObjectId();
        bone.Modifiers = [shake];
        bone.Keyframes["position.x"] = [new() { Frame = 0, Value = 0f }, new() { Frame = 60, Value = 0f }];
        mat4 Pose(int frame)
        {
            InverseKinematicsSolver.Evaluate([bone], frame);
            return bone.GetWorldMatrixNoPivot();
        }
        var held = Pose(12);
        var bend = bone.GetEffectiveBendParameters()!.Value.Angle;
        var normal = Pose(15);
        Check(held != normal, "Unstepped Shake changes between frames");
        bone.Modifiers = [skip, shake];
        foreach (int frame in new[] { 12, 13, 14, 15, 13 })
        {
            Equal(held, Pose(frame), "Frame Skip holds Shake position, rotation, noise and influence");
            Near(bend, bone.GetEffectiveBendParameters()!.Value.Angle, "Frame Skip holds Shake bend");
        }
        Check(Pose(16) != held, "Shake advances at the next Frame Skip boundary");
        bone.Modifiers.Reverse();
        Equal(held, Pose(15), "Frame Skip affects Shake regardless of modifier order");
        var instances = new ModifierEvaluation([bone]);
        Equal(1, instances.GetDeltas(bone).Count, "Stepping Shake does not create geometry instances");
        bone.Modifiers[1] = skip with { Enabled = false };
        Equal(normal, Pose(15), "Disabling Frame Skip restores continuous Shake");
        bone.Modifiers[1] = skip with { FrameSkipFrames = 1 };
        Equal(normal, Pose(15), "One-frame holds preserve normal Shake");
        bone.Modifiers.RemoveAt(1);
        Equal(normal, Pose(15), "Removing Frame Skip restores continuous Shake without stale offsets");

        bone.Modifiers.Add(skip);
        string prefix = $"modifier.{skip.Id}";
        bone.Keyframes[$"{prefix}.frame_skip.frames"] =
            [new() { Frame = 0, Value = 4f }, new() { Frame = 7, Value = 3f }];
        bone.Keyframes[$"{prefix}.enabled"] =
            [new() { Frame = 0, Value = 1f }, new() { Frame = 10, Value = 0f }];
        var reference = WiggleMiBone();
        reference.Modifiers = [shake];
        foreach (var (path, keys) in bone.Keyframes) reference.Keyframes[path] = keys;
        var viewport = new Viewport();
        viewport.SceneObjects.Add(bone);
        var timeline = new Timeline { Viewport = viewport };
        timeline.RefreshFromScene();
        foreach (var (frame, sampleFrame) in new[] { (6, 4), (7, 6), (9, 9), (10, 10), (6, 4) })
        {
            typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, frame);
            timeline.ApplyKeyframesAtCurrentFrame();
            var actual = Pose(frame);
            InverseKinematicsSolver.Evaluate([reference], sampleFrame);
            Equal(reference.GetWorldMatrixNoPivot(), actual, "Animated Frame Skip controls synchronize keyed pose and Shake time");
            Near(reference.GetEffectiveBendParameters()!.Value.Angle, bone.GetEffectiveBendParameters()!.Value.Angle,
                "Animated Frame Skip controls synchronize procedural bend time");
        }
        timeline.SamplePhysicsFrame(7, () =>
        {
            InverseKinematicsSolver.Evaluate([reference], 6);
            Equal(reference.GetWorldMatrixNoPivot(), bone.GetWorldMatrixNoPivot(), "Physics sampling uses held Shake motion");
        }, includeWiggle: false);
    }

    private static void ModifierFrameSkipPersistence(Fixture f)
    {
        var modifier = new SceneModifier { Type = SceneModifierType.FrameSkip, FrameSkipFrames = 5 };
        var obj = new SceneObject { Name = "Saved Frame Skip", Modifiers = [modifier] };
        obj.AssignObjectId();
        string channel = $"modifier.{modifier.Id}.frame_skip.frames";
        obj.Keyframes[channel] = [new() { Frame = 0, Value = 5f }, new() { Frame = 13, Value = 7f }];
        var (manifest, _) = f.Roundtrip(obj);
        Equal(modifier, manifest.Root.Modifiers![0], "Frame Skip settings survive archive serialization");
        var viewport = new Viewport();
        var restored = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, viewport, new SpawnMenu { Viewport = viewport })!;
        Equal(modifier, restored.Modifiers[0], "Frame Skip settings survive archive import");
        var timeline = new Timeline { Viewport = viewport };
        timeline.RefreshFromScene();
        typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, 12);
        timeline.ApplyKeyframesAtCurrentFrame();
        Equal(5, restored.Modifiers[0].FrameSkipFrames, "Imported Frame Skip tracks remain discrete");
        typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, 13);
        timeline.ApplyKeyframesAtCurrentFrame();
        Equal(7, restored.Modifiers[0].FrameSkipFrames, "Imported Frame Skip tracks switch on the exact key");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var duplicate = (SceneObject)typeof(SceneTree).GetMethod("DuplicateObject", flags)!
            .Invoke(new SceneTree { Viewport = viewport }, [obj, false, null])!;
        duplicate.Modifiers[0] = duplicate.Modifiers[0] with { FrameSkipFrames = 9 };
        Equal(5, obj.Modifiers[0].FrameSkipFrames, "Duplicate Frame Skip settings are independent");
        var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(obj);
        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { obj }])!;
        ulong original = Hash();
        obj.Modifiers[0] = modifier with { FrameSkipFrames = 6 };
        Check(original != Hash(), "Frame Skip amount participates in dirty detection");
        obj.Modifiers.Clear();
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [obj, snapshot, null]);
        Equal(original, Hash(), "Undo snapshots restore Frame Skip settings and tracks");
        SelectionManager.Instance!.ClearSelection();
    }

    private static void ModifierShake(Fixture f)
    {
        var obj = new SceneObject { Name = "Shake", PivotOffset = vec3.Zero };
        obj.AssignObjectId();
        obj.SetLocalPosition(new(2, 3, 4));
        var modifier = new SceneModifier
        {
            Type = SceneModifierType.Shake,
            Shake = new() { PositionPower = 5, Intensity = 4, AutomaticOffset = false }
        };
        obj.Modifiers = [modifier];
        var child = new SceneObject { PivotOffset = vec3.Zero, InheritModifiers = false };
        child.SetLocalPosition(vec3.UnitY);
        obj.AddChild(child);
        var authoredPosition = obj.Position;
        var authoredRotation = obj.Rotation;
        mat4 Pose(int frame)
        {
            InverseKinematicsSolver.Evaluate([obj], frame, 30);
            return obj.GetWorldMatrixNoPivot();
        }
        var pose = Pose(17);
        Check((obj.GetWorldPosition() - authoredPosition).Length > 0.01f, "Shake changes evaluated position");
        Near(obj.GetWorldPosition() + vec3.UnitY, child.GetWorldPosition(), "Children follow shake even without geometry modifier inheritance");
        Near(authoredPosition, obj.Position, "Shake preserves authored position");
        Near(authoredRotation, obj.Rotation, "Shake preserves authored rotation");
        Near(1, (pose * new vec4(vec3.UnitX, 0)).xyz.Length, "Shake does not alter scale");
        Pose(110);
        Equal(pose, Pose(17), "Backward seek reproduces exact shake matrix");
        Equal(pose, Pose(17), "Repeated evaluation never accumulates shake");
        InverseKinematicsSolver.Evaluate([obj], 34, 60);
        Equal(pose, obj.GetWorldMatrixNoPivot(), "Shake follows seconds at different frame rates");
        obj.Modifiers[0] = modifier with { Shake = modifier.Shake with { Speed = 0 } };
        var frozen = Pose(0);
        Equal(frozen, Pose(170), "Zero speed freezes the pattern");
        obj.Modifiers[0] = modifier with { Shake = modifier.Shake with { Offset = 4.5f } };
        Check(Pose(17) != pose, "Manual offset changes the sampled pattern");
        var other = new SceneObject { PivotOffset = vec3.Zero };
        other.SetLocalPosition(authoredPosition);
        other.Modifiers = [modifier with { Id = Guid.NewGuid().ToString("N") }];
        obj.Modifiers[0] = modifier;
        InverseKinematicsSolver.Evaluate([obj, other], 17, 30);
        Equal(obj.GetWorldMatrixNoPivot(), other.GetWorldMatrixNoPivot(), "Manual matching settings synchronize objects");
        obj.Modifiers[0] = modifier with { Shake = modifier.Shake with { AutomaticOffset = true } };
        other.Modifiers[0] = other.Modifiers[0] with { Shake = modifier.Shake with { AutomaticOffset = true } };
        InverseKinematicsSolver.Evaluate([obj, other], 17, 30);
        Check(obj.GetWorldMatrixNoPivot() != other.GetWorldMatrixNoPivot(), "Automatic offset separates modifiers");
        obj.Modifiers[0] = modifier with { Shake = modifier.Shake with { PositionEnabled = false, RotationEnabled = true } };
        Check(Pose(17) != mat4.Translate(authoredPosition), "Rotation shake changes evaluated orientation");
        Near(authoredPosition, obj.GetWorldPosition(), "Rotation-only shake preserves the origin");
        obj.Modifiers[0] = modifier with { Enabled = false };
        Equal(mat4.Translate(authoredPosition), Pose(17), "Disabling shake restores the exact authored pose");
        obj.Modifiers[0] = modifier with { Shake = modifier.Shake with { Intensity = 0 } };
        Equal(mat4.Translate(authoredPosition), Pose(17), "Zero intensity restores the pose");
        obj.Modifiers.Clear();
        Equal(mat4.Translate(authoredPosition), Pose(17), "Removing shake clears evaluated offsets");

        obj.Keyframes["position.x"] =
            [new() { Frame = 0, Value = 2f }, new() { Frame = 30, Value = 2f }];
        obj.Modifiers = [modifier with { Shake = modifier.Shake with { KeyframeInfluence = 1 } }];
        Near(authoredPosition, new vec3(Pose(0).m30, Pose(0).m31, Pose(0).m32), "Positive influence suppresses shake at keys");
        Check(Pose(15) != mat4.Translate(authoredPosition), "Positive influence permits shake between keys");
        Equal(mat4.Translate(authoredPosition), Pose(30), "Positive influence suppresses shake at final key");
        obj.Modifiers[0] = modifier with { Shake = modifier.Shake with { KeyframeInfluence = -1 } };
        Equal(mat4.Translate(authoredPosition), Pose(15), "Negative influence suppresses shake halfway between keys");

        var bone = WiggleMiBone();
        var authoredBend = bone.GetEditableBendAngle();
        bone.Modifiers = [modifier with
        {
            Shake = modifier.Shake with { PositionEnabled = false, BendEnabled = true, BendPower = 5, Intensity = 100 }
        }];
        InverseKinematicsSolver.Evaluate([bone], 17);
        var bend = bone.GetEffectiveBendParameters()!.Value.Angle;
        Check(bend.x != authoredBend.x, "Bend shake changes the evaluated bend");
        Check(MathF.Abs(bend.x) <= 80 && bend.y == 0 && bend.z == 0, "Bend shake respects model axes and limits");
        Near(authoredBend, bone.GetEditableBendAngle(), "Bend shake preserves authored editable angles");
        bone.Modifiers.Clear();
        InverseKinematicsSolver.Evaluate([bone], 17);
        Near(authoredBend, bone.GetEffectiveBendParameters()!.Value.Angle, "Removing bend shake restores the authored bend");

        var camera = new CameraSceneObject { PivotOffset = vec3.Zero, Modifiers = [modifier] };
        InverseKinematicsSolver.Evaluate([camera], 17);
        camera.SyncCameraToTransform();
        Near(camera.GetWorldPosition(), camera.ViewCamera.Position, "Scene cameras use the shaken eye position");
        Check(camera.ViewCamera.Position.Length > 0.01f, "Camera shake reaches the render camera");
        obj.Modifiers = [modifier, new() { Count = 3 }];
        InverseKinematicsSolver.Evaluate([obj], 17);
        var instances = new ModifierEvaluation([obj]);
        Equal(3, instances.GetDeltas(obj).Count, "Shake composes with Array without generating extra instances");
        Near(obj.GetWorldPosition() + vec3.UnitX, InstanceOrigin(instances, obj, 1), "Array copies retain evaluated shake");

        foreach (var invalid in new[]
        {
            modifier.Shake with { Speed = float.NaN }, modifier.Shake with { Speed = -1 },
            modifier.Shake with { Intensity = float.PositiveInfinity }, modifier.Shake with { PositionPower = 6 },
            modifier.Shake with { Offset = float.NaN }, modifier.Shake with { KeyframeInfluence = 1.1f }
        })
        {
            bool rejected = false;
            try { (modifier with { Shake = invalid }).Validated(); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Invalid shake settings rejected explicitly");
        }
    }

    private static void ModifierShakePersistence(Fixture f)
    {
        var obj = new SceneObject { Name = "Saved shake", PivotOffset = vec3.Zero };
        obj.AssignObjectId();
        var modifier = new SceneModifier
        {
            Type = SceneModifierType.Shake,
            Shake = new() { RotationEnabled = true, BendEnabled = true, PositionPower = 2, RotationPower = 3,
                BendPower = 4, Intensity = 1.5f, Speed = 2.5f, Offset = -12.5f, KeyframeInfluence = 0.5f }
        };
        obj.Modifiers = [modifier];
        var viewport = new Viewport();
        viewport.SceneObjects.Add(obj);
        var timeline = new Timeline { Viewport = viewport };
        var panel = new PropertiesPanel { Viewport = viewport, Timeline = timeline };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PropertiesPanel).GetField("_currentObject", flags)!.SetValue(panel, obj);
        var contextGet = typeof(PropertiesPanel).GetMethod("GetContextPropertyValue", flags)!;
        var contextSet = typeof(PropertiesPanel).GetMethod("ApplyContextPropertyValues", flags)!;
        string prefix = $"modifier.{modifier.Id}";
        void Seek(int frame)
        {
            typeof(Timeline).GetField("_currentFrame", flags)!.SetValue(timeline, frame);
            typeof(Timeline).GetMethod("ApplyKeyframesAtCurrentFrame", flags)!.Invoke(timeline, null);
        }
        Equal(150f, contextGet.Invoke(panel, [$"{prefix}.shake.intensity", false]), "Shake context shows percentages");
        contextSet.Invoke(panel, [new[] { $"{prefix}.shake.speed" }, new object[] { 175f }, false]);
        Near(1.75f, obj.Modifiers[0].Shake.Speed, "Shake context paste converts percentages");
        foreach (var channel in Timeline.ShakeChannels)
            timeline.AddKeyframeForProperty(obj, $"{prefix}.{channel.Channel}", 0);
        obj.Modifiers[0] = obj.Modifiers[0] with
        {
            Enabled = false,
            Shake = obj.Modifiers[0].Shake with { Intensity = 2.5f, PositionEnabled = false, AutomaticOffset = false }
        };
        foreach (var channel in Timeline.ShakeChannels)
            timeline.AddKeyframeForProperty(obj, $"{prefix}.{channel.Channel}", 10);
        Seek(5);
        Near(2, obj.Modifiers[0].Shake.Intensity, "Shake intensity interpolates");
        Check(obj.Modifiers[0].Enabled && obj.Modifiers[0].Shake.PositionEnabled && obj.Modifiers[0].Shake.AutomaticOffset,
            "Shake toggles remain discrete between keys");
        Seek(10);
        Check(!obj.Modifiers[0].Enabled && !obj.Modifiers[0].Shake.PositionEnabled && !obj.Modifiers[0].Shake.AutomaticOffset,
            "Shake toggles switch at the exact key");
        Seek(5);
        InverseKinematicsSolver.Evaluate([obj], 5);
        var pose = obj.GetWorldMatrixNoPivot();
        var (manifest, _) = f.Roundtrip(obj);
        Equal(obj.Modifiers[0], manifest.Root.Modifiers![0], "All shake settings survive source-generated serialization");
        var restored = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, viewport, new SpawnMenu { Viewport = viewport })!;
        InverseKinematicsSolver.Evaluate([restored], 5);
        Equal(pose, restored.GetWorldMatrixNoPivot(), "Reload retains the exact automatic noise pattern");
        Equal(obj.Keyframes.Count, restored.Keyframes.Count, "Shake tracks survive archive import");
        var duplicate = (SceneObject)typeof(SceneTree).GetMethod("DuplicateObject", flags)!
            .Invoke(new SceneTree { Viewport = viewport }, [obj, false, null])!;
        duplicate.Modifiers[0] = duplicate.Modifiers[0] with { Shake = duplicate.Modifiers[0].Shake with { Speed = 4 } };
        Near(1.75f, obj.Modifiers[0].Shake.Speed, "Duplicate shake edits are independent");
        var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(obj);
        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { obj }])!;
        ulong before = Hash();
        foreach (var channel in Timeline.ShakeChannels.Where(channel => channel.Channel.StartsWith("shake.", StringComparison.Ordinal)))
        {
            var original = obj.Modifiers[0];
            float value = Convert.ToSingle(Timeline.GetModifierValue(original, channel.Channel));
            obj.Modifiers[0] = Timeline.WithModifierValue(original, channel.Channel,
                channel.Channel.EndsWith(".enabled", StringComparison.Ordinal) ? 1f - value : value + 0.1f);
            Check(Hash() != before, $"Shake dirty detection includes {channel.Channel}");
            obj.Modifiers[0] = original;
        }
        obj.Modifiers.Clear();
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [obj, snapshot, null]);
        Equal(before, Hash(), "Undo snapshot restores shake settings and keyframes");
    }

    private static unsafe void ModifierShakeGraphics(Fixture f)
    {
        var glContext = SdlGlContext.TryCreate("Shake graphics regression", 64, 64);
        Check(glContext != null, "Shake OpenGL context");
        try
        {
            using var gl = glContext!.CreateGL();
            using var preview = new PreviewRenderer(gl, 160) { Distance = 3, AutoRotateSpeed = 0 };
            using var mesh = new Mesh(gl,
                [new(-0.15f, 0, 0), new(0.15f, 0, 0), new(0.15f, 1, 0), new(-0.15f, 1, 0)],
                null, [0, 1, 2, 0, 2, 3]);
            mesh.DoubleSided = true;
            var bone = WiggleMiBone();
            bone.Visuals.Add(mesh);
            byte[] Render()
            {
                preview.Render([], "shake", 0, sceneRoot: bone, isolatedLighting: true);
                byte[] pixels = new byte[160 * 160 * 4];
                gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, preview.ColorTexture);
                fixed (byte* pointer = pixels)
                    gl.GetTexImage(Silk.NET.OpenGL.GLEnum.Texture2D, 0, Silk.NET.OpenGL.GLEnum.Rgba,
                        Silk.NET.OpenGL.GLEnum.UnsignedByte, pointer);
                return pixels;
            }
            int Changed(byte[] a, byte[] b) => Enumerable.Range(0, 160 * 160).Count(i =>
                a[i * 4] != b[i * 4] || a[i * 4 + 1] != b[i * 4 + 1] || a[i * 4 + 2] != b[i * 4 + 2]);
            foreach (string channel in new[] { "position", "rotation", "bend" })
            {
                mesh.GpuBend = channel == "bend" ? new()
                {
                    SegmentAxis = 1, BendStart = 0.25f, BendEnd = 0.75f, BendSize = 0.5f,
                    Pivot = new(0, 0.5f, 0), Plane = true
                } : null;
                bone.Modifiers.Clear();
                InverseKinematicsSolver.Evaluate([bone], 17);
                byte[] rigid = Render();
                var modifier = new SceneModifier
                {
                    Type = SceneModifierType.Shake,
                    Shake = new()
                    {
                        PositionEnabled = channel == "position", RotationEnabled = channel == "rotation",
                        BendEnabled = channel == "bend", PositionPower = 5, RotationPower = 5, BendPower = 5,
                        Intensity = channel == "position" ? 4 : 20, AutomaticOffset = false
                    }
                };
                bone.Modifiers = [modifier];
                InverseKinematicsSolver.Evaluate([bone], 17);
                byte[] shaken = Render();
                int changed = Changed(rigid, shaken);
                Check(changed > 100, $"Shake {channel} changes real mesh pixels, got {changed}");
                InverseKinematicsSolver.Evaluate([bone], 117);
                InverseKinematicsSolver.Evaluate([bone], 17);
                Check(shaken.SequenceEqual(Render()), $"Shake {channel} backward seek reproduces exact pixels");
                bone.Modifiers.Add(new SceneModifier { Type = SceneModifierType.FrameSkip, FrameSkipFrames = 17 });
                InverseKinematicsSolver.Evaluate([bone], 29);
                Check(shaken.SequenceEqual(Render()), $"Frame Skip holds Shake {channel} pixels within the frame grid");
                InverseKinematicsSolver.Evaluate([bone], 34);
                Check(Changed(shaken, Render()) > 0, $"Frame Skip advances Shake {channel} pixels at the next boundary");
                InverseKinematicsSolver.Evaluate([bone], 29);
                Check(shaken.SequenceEqual(Render()), $"Frame Skip Shake {channel} backward seek repeats exact pixels");
                bone.Modifiers.RemoveAt(1);
                bone.Modifiers[0] = modifier with { Enabled = false };
                InverseKinematicsSolver.Evaluate([bone], 17);
                Check(rigid.SequenceEqual(Render()), $"Disabling shake {channel} restores exact pixels");
            }
            Equal(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError(), "Shake rendering has no OpenGL errors");
        }
        finally
        {
            glContext!.Dispose();
        }
    }

    private static unsafe void ProjectPerformanceSettings(Fixture f)
    {
        var manager = ProjectManager.Instance;
        var original = manager.Manifest.Settings;
        bool dirty = manager.IsDirty;
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var settings = new ProjectRenderSettings { MaxArrayInstances = 1500, MaxParticlesPerSpawner = 37 };
            manager.Manifest.Settings = settings;
            var obj = new SceneObject { PivotOffset = vec3.Zero };
            obj.Modifiers = [new() { Count = 10000 }, new() { Count = 10000 }];
            var child = new SceneObject();
            obj.AddChild(child);
            foreach (int limit in new[] { 1, 37, 1500, 10000 })
            {
                settings.MaxArrayInstances = limit;
                var evaluation = new ModifierEvaluation([obj]);
                Equal(limit, evaluation.GetDeltas(obj).Count, "Project cap bounds stacked arrays");
                Equal(limit, evaluation.GetDeltas(child).Count, "Project cap bounds inherited arrays");
                Equal(10000, obj.Modifiers[0].Count, "Performance cap preserves authored count");
            }
            settings.MaxArrayInstances = 1500;
            var panel = new PropertiesPanel();
            panel.LoadProjectSettingsFromManifest(manager.Manifest);
            panel.AmbientOcclusionSampleCount = 7;
            panel.ShadowsEnabled = false;
            panel.SunShadowBufferSize = 512;
            panel.SpotShadowBufferSize = 256;
            panel.PointShadowBufferSize = 2048;
            panel.IndirectLightingEnabled = false;
            panel.WriteProjectSettingsToManifest(manager.Manifest);
            var restored = System.Text.Json.JsonSerializer.Deserialize(
                System.Text.Json.JsonSerializer.Serialize(manager.Manifest, MineImatorSimplyRemade.AppJsonContext.Default.ProjectManifest),
                MineImatorSimplyRemade.AppJsonContext.Default.ProjectManifest)!;
            var reloaded = new PropertiesPanel();
            reloaded.LoadProjectSettingsFromManifest(restored);
            Equal(1500, reloaded.MaxArrayInstances, "Array cap survives source-generated project roundtrip");
            Equal(37, reloaded.MaxParticlesPerSpawner, "Particle cap survives project roundtrip");
            Equal(7, reloaded.AmbientOcclusionSampleCount, "Performance AO shares render settings");
            Check(!reloaded.ShadowsEnabled && !reloaded.IndirectLightingEnabled, "Rendering toggles survive project roundtrip");
            Equal(512, reloaded.SunShadowBufferSize, "Sun shadow resolution persists");
            Equal(256, reloaded.SpotShadowBufferSize, "Spot shadow resolution persists");
            Equal(2048, reloaded.PointShadowBufferSize, "Point shadow resolution persists");
            var legacy = System.Text.Json.JsonSerializer.Deserialize("""{"Settings":{}}""",
                MineImatorSimplyRemade.AppJsonContext.Default.ProjectManifest)!;
            obj.Modifiers = [new() { Count = 10000 }];
            manager.Manifest.Settings = legacy.Settings;
            Equal(1000, new ModifierEvaluation([obj]).GetDeltas(obj).Count, "Old projects retain the previous evaluation cap");
            Equal(10000, legacy.Settings.MaxParticlesPerSpawner, "Old projects retain the previous particle cap");
            manager.Manifest.Settings = settings;
            foreach (int invalid in new[] { 0, 10001 })
            {
                bool rejected = false;
                try { settings.MaxArrayInstances = invalid; } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "Out-of-range array caps rejected");
                rejected = false;
                try { settings.MaxParticlesPerSpawner = invalid; } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "Out-of-range particle caps rejected");
            }

            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1000, 900);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var draw = typeof(PropertiesPanel).GetMethod("RenderPerformanceSettings", fields)!;
            var process = typeof(PropertiesPanel).GetMethod("ProcessPropertyContextRequest", fields)!;
            var path = typeof(PropertiesPanel).GetField("_ctxPropertyPath", fields)!;
            uint shadowsId = 0, arrayId = 0, particlesId = 0, hovered = 0;
            void Frame(float x = -100, float y = -100, bool left = false, bool right = false, bool shift = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, left);
                io.AddMouseButtonEvent(1, right);
                io.AddKeyEvent(ImGuiKey.LeftShift, shift);
                io.AddKeyEvent(ImGuiKey.ModShift, shift);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(750, 700), ImGuiCond.Always);
                ImGui.Begin("Project performance interaction");
                ImGui.PushID("ProjectPerformance");
                shadowsId = ImGui.GetID(Localization.Label("text.panel.properties.shadows", "Shadows"));
                arrayId = ImGui.GetID(Localization.Label("text.panel.properties.max_array_instances", "Maximum Array Instances"));
                particlesId = ImGui.GetID(Localization.Label("text.panel.properties.max_particles_per_spawner", "Maximum Particles per Spawner"));
                ImGui.PopID();
                draw.Invoke(panel, null);
                hovered = context.HoveredId;
                process.Invoke(panel, null);
                if (ImGui.BeginPopup("##prop_keyframe_ctx"))
                {
                    ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                }
                ImGui.End();
                ImGui.Render();
            }
            Frame();
            Frame();
            foreach (string field in new[] { nameof(PropertiesPanel.MaxArrayInstances), nameof(PropertiesPanel.MaxParticlesPerSpawner) })
            {
                float found = -1;
                uint id = field == nameof(PropertiesPanel.MaxArrayInstances) ? arrayId : particlesId;
                for (int y = 35; y < 220; y++)
                {
                    Frame(120, y);
                    if (hovered == id) found = y;
                    if (found >= 0) break;
                }
                Check(found >= 0, "Rendered performance limit is available: " + field);
                manager.SetDirty(false);
                Frame(120, found, shift: true);
                Frame(120, found, right: true, shift: true);
                Equal("project:" + field, (string?)path.GetValue(panel), "Rendered limit has project context binding");
                Frame(120, found);
                Check(manager.IsDirty, "Rendered limit reset marks project dirty");
            }
            Equal(1000, settings.MaxArrayInstances, "Array widget reset persists previous default");
            Equal(10000, settings.MaxParticlesPerSpawner, "Particle widget reset persists previous default");
            float shadowY = -1;
            for (int y = 65; y < 180; y++)
            {
                Frame(25, y);
                if (hovered == shadowsId) { shadowY = y; break; }
            }
            Check(shadowY >= 0, "Performance shadow checkbox rendered");
            manager.SetDirty(false);
            Frame(25, shadowY, left: true);
            Frame(25, shadowY);
            Check(panel.ShadowsEnabled && settings.ShadowsEnabled && manager.IsDirty,
                "Performance shadow checkbox edits shared render settings and marks dirty");
        }
        finally
        {
            manager.Manifest.Settings = original;
            manager.SetDirty(dirty);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void EditorHeaderRemoveButtonCollapsed(Fixture f)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var drawTreeNode = typeof(PropertiesPanel).GetMethod("DrawEditorTreeNode", flags)!;
        var drawRemoveButton = typeof(PropertiesPanel).GetMethod("DrawEditorRemoveButton", flags)!;
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        MineImatorSimplyRemade.core.Services.Initialize();
        try
        {
            Localization.SetLanguage("en_us");
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(500, 300);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            System.Numerics.Vector2 treeMin = default, treeMax = default;
            System.Numerics.Vector2 buttonMin = default, buttonMax = default;
            bool expanded = true, removed = false;

            void Frame(System.Numerics.Vector2 mouse, bool leftDown = false)
            {
                io.AddMousePosEvent(mouse.X, mouse.Y);
                io.AddMouseButtonEvent(0, leftDown);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(300, 120), ImGuiCond.Always);
                ImGui.Begin("Collapsed editor header");
                ImGui.SetNextItemOpen(false, ImGuiCond.Always);
                expanded = (bool)drawTreeNode.Invoke(null,
                    ["A long editor title remains clipped beside the remove control", ImGuiTreeNodeFlags.None])!;
                treeMin = ImGui.GetItemRectMin();
                treeMax = ImGui.GetItemRectMax();
                removed = (bool)drawRemoveButton.Invoke(null, ["remove"])!;
                buttonMin = ImGui.GetItemRectMin();
                buttonMax = ImGui.GetItemRectMax();
                ImGui.End();
                ImGui.Render();
            }

            Frame(new System.Numerics.Vector2(-100));
            Check(!expanded, "The test row remains collapsed while its remove button is drawn");
            Check(buttonMax.X > buttonMin.X && buttonMax.Y > buttonMin.Y,
                "The collapsed row still registers a visible remove button");
            Check(MathF.Abs(treeMin.Y - buttonMin.Y) < 0.1f && MathF.Abs(treeMax.Y - buttonMax.Y) < 0.1f,
                "The collapsed tree header matches the remove button height");
            var buttonCenter = (buttonMin + buttonMax) * 0.5f;
            Frame(buttonCenter);
            Frame(buttonCenter, leftDown: true);
            Frame(buttonCenter);
            Check(removed, "Clicking the collapsed row's minus button requests removal");
        }
        finally
        {
            MineImatorSimplyRemade.core.Services.Shutdown();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void ModifierContextInteraction(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1000, 900);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var obj = new SceneObject { Name = "Context array" };
            obj.AssignObjectId();
            obj.Modifiers = [new() { Distance = 2 }];
            string property = $"modifier.{obj.Modifiers[0].Id}.distance";
            var viewport = new Viewport();
            viewport.SceneObjects.Add(obj);
            var timeline = new Timeline { Viewport = viewport };
            var panel = new PropertiesPanel { Viewport = viewport, Timeline = timeline };
            var fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(PropertiesPanel).GetField("_currentObject", fields)!.SetValue(panel, obj);
            var ctxPath = typeof(PropertiesPanel).GetField("_ctxPropertyPath", fields)!;
            var open = typeof(PropertiesPanel).GetField("_openPropContextMenu", fields)!;
            var draw = typeof(PropertiesPanel).GetMethod("DrawModifiers", fields)!;
            var menu = typeof(PropertiesPanel).GetMethod("RenderPropertyContextMenu", fields)!;
            uint hovered = 0, actionId = 0;
            System.Numerics.Vector2 popupPos = default, popupSize = default;
            string action = "";
            bool showMenu = false;
            void Frame(float x = -100, float y = -100, bool left = false, bool right = false)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, left);
                io.AddMouseButtonEvent(1, right);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new System.Numerics.Vector2(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new System.Numerics.Vector2(650, 750), ImGuiCond.Always);
                ImGui.Begin("Modifier interaction");
                ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                draw.Invoke(panel, [obj]);
                if ((bool)open.GetValue(panel)!)
                {
                    open.SetValue(panel, false);
                    if (showMenu)
                    {
                        typeof(PropertiesPanel).GetField("_propertyContextObject", fields)!.SetValue(panel, obj);
                        ImGui.OpenPopup("##prop_keyframe_ctx");
                    }
                }
                if (showMenu)
                {
                    menu.Invoke(panel, null);
                    if (ImGui.BeginPopup("##prop_keyframe_ctx"))
                    {
                        popupPos = ImGui.GetWindowPos();
                        popupSize = ImGui.GetWindowSize();
                        actionId = ImGui.GetID(action);
                        ImGui.EndPopup();
                    }
                }
                hovered = context.HoveredId;
                ImGui.End();
                ImGui.Render();
            }
            Frame();
            Frame();
            float distanceY = -1;
            for (int y = 60; y < 650; y += 3)
            {
                ctxPath.SetValue(panel, null);
                Frame(120, y, right: true);
                if ((string?)ctxPath.GetValue(panel) == property) distanceY = y;
                Frame(120, y);
                if (distanceY >= 0) break;
            }
            Check(distanceY >= 0, "Right-clicking the rendered distance widget registers its modifier property");
            showMenu = true;
            void ClickAction(string label)
            {
                action = label;
                Frame(120, distanceY, right: true);
                Frame(120, distanceY);
                Frame();
                float actionY = -1;
                for (int y = (int)popupPos.Y + 4; y < popupPos.Y + popupSize.Y - 4; y++)
                {
                    Frame(popupPos.X + 20, y);
                    if (hovered == actionId) { actionY = y; break; }
                }
                Check(actionY >= 0, "Rendered context menu action is available: " + label);
                Frame(popupPos.X + 20, actionY, left: true);
                Frame(popupPos.X + 20, actionY);
                Frame();
            }
            ClickAction("Copy");
            Equal("32", System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)ImGui.GetClipboardText()),
                "Copy gets displayed pixel distance");
            ImGui.SetClipboardText("48");
            ClickAction("Paste");
            Near(3, obj.Modifiers[0].Distance, "Real Paste menu converts pixels");
            ClickAction("Reset Value");
            Near(1, obj.Modifiers[0].Distance, "Real Reset menu uses modifier defaults");
            ClickAction(Localization.Label("text.panel.properties.add_keyframe_at_current_frame", "Add Keyframe at Current Frame"));
            Equal(1f, obj.Keyframes[property][0].Value, "Real Add Keyframe menu keys modifier distance");
            obj.Modifiers[0] = obj.Modifiers[0] with { Distance = 4 };
            ClickAction("Cut");
            Near(1, obj.Modifiers[0].Distance, "Real Cut menu resets modifier distance");
            Equal("64", System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)ImGui.GetClipboardText()), "Cut copies pixels");
            obj.Modifiers[0] = obj.Modifiers[0] with { RadialEnabled = true, RadialRadius = 2 };
            property = $"modifier.{obj.Modifiers[0].Id}.radial.radius";
            showMenu = false;
            distanceY = -1;
            for (int y = 60; y < 650; y += 3)
            {
                ctxPath.SetValue(panel, null);
                Frame(120, y, right: true);
                if ((string?)ctxPath.GetValue(panel) == property) distanceY = y;
                Frame(120, y);
                if (distanceY >= 0) break;
            }
            Check(distanceY >= 0, "Radial radius widget registers its property");
            showMenu = true;
            ImGui.SetClipboardText("48");
            ClickAction("Paste");
            Near(3, obj.Modifiers[0].RadialRadius, "Radial radius Paste converts pixels");
            ClickAction("Reset Value");
            Near(1, obj.Modifiers[0].RadialRadius, "Radial radius Reset restores default");
            obj.Modifiers = [new() { Type = SceneModifierType.Shake }];
            property = $"modifier.{obj.Modifiers[0].Id}.shake.intensity";
            showMenu = false;
            distanceY = -1;
            for (int y = 60; y < 650; y += 3)
            {
                ctxPath.SetValue(panel, null);
                Frame(120, y, right: true);
                if ((string?)ctxPath.GetValue(panel) == property) distanceY = y;
                Frame(120, y);
                if (distanceY >= 0) break;
            }
            Check(distanceY >= 0, "Shake intensity widget registers its property");
            showMenu = true;
            ImGui.SetClipboardText("175");
            ClickAction("Paste");
            Near(1.75f, obj.Modifiers[0].Shake.Intensity, "Shake intensity Paste converts percentages");
            ClickAction("Copy");
            Equal("175", System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)ImGui.GetClipboardText()),
                "Shake Copy uses displayed percentage");
            ClickAction("Reset Value");
            Near(1, obj.Modifiers[0].Shake.Intensity, "Shake Reset restores intensity");
            ClickAction(Localization.Label("text.panel.properties.add_keyframe_at_current_frame", "Add Keyframe at Current Frame"));
            Equal(1f, obj.Keyframes[property][0].Value, "Shake keyframe action stores normalized intensity");
            obj.Modifiers = [new() { Type = SceneModifierType.FrameSkip }];
            property = $"modifier.{obj.Modifiers[0].Id}.frame_skip.frames";
            showMenu = false;
            distanceY = -1;
            for (int y = 60; y < 650; y += 3)
            {
                ctxPath.SetValue(panel, null);
                Frame(120, y, right: true);
                if ((string?)ctxPath.GetValue(panel) == property) distanceY = y;
                Frame(120, y);
                if (distanceY >= 0) break;
            }
            Check(distanceY >= 0, "Frames Per Pose slider registers its modifier property");
            Frame(200, distanceY, left: true);
            Frame(200, distanceY);
            Check(obj.Modifiers[0].FrameSkipFrames > 2, "Dragging the actual Frame Skip slider changes the hold amount");
            showMenu = true;
            ImGui.SetClipboardText("5");
            ClickAction("Paste");
            Equal(5, obj.Modifiers[0].FrameSkipFrames, "Frame Skip context Paste uses whole frames");
            ClickAction("Reset Value");
            Equal(2, obj.Modifiers[0].FrameSkipFrames, "Frame Skip context Reset restores two-frame holds");
            ClickAction(Localization.Label("text.panel.properties.add_keyframe_at_current_frame", "Add Keyframe at Current Frame"));
            Equal(2f, obj.Keyframes[property][0].Value, "Frame Skip context action keys the hold amount");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static void ModifierKeyframes(Fixture f)
    {
        var path = StraightPath();
        var obj = new SceneObject { Name = "Animated array", PivotOffset = vec3.Zero };
        obj.AssignObjectId();
        var array = new SceneModifier { Count = 3 };
        var other = new SceneModifier { Count = 2, Axis = ArrayAxis.Y };
        obj.Modifiers = [array, other, new() { Type = SceneModifierType.FollowPath }];
        string prefix = $"modifier.{array.Id}";
        var viewport = new Viewport();
        viewport.SceneObjects.Add(obj);
        viewport.SceneObjects.Add(path);
        var timeline = new Timeline { Viewport = viewport };
        var panel = new PropertiesPanel { Timeline = timeline, Viewport = viewport };
        typeof(PropertiesPanel).GetField("_currentObject", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, obj);
        var get = typeof(Timeline).GetMethod("GetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var set = typeof(Timeline).GetMethod("SetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Set(string path, object value) => set.Invoke(timeline, [obj, path, value]);
        var contextGet = typeof(PropertiesPanel).GetMethod("GetContextPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var contextSet = typeof(PropertiesPanel).GetMethod("ApplyContextPropertyValues", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var paths = typeof(Timeline).GetMethod("GetKeyframePropertyPaths", BindingFlags.Static | BindingFlags.NonPublic)!;
        void Seek(Timeline target, int frame)
        {
            typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, frame);
            typeof(Timeline).GetMethod("ApplyKeyframesAtCurrentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(target, null);
        }
        typeof(Timeline).GetField("_autoKeyframe", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, true);
        SelectionManager.Instance!.ClearSelection();
        SelectionManager.Instance.SelectObject(obj);
        SelectionManager.Instance.SelectObject(path);

        Equal(16f, contextGet.Invoke(panel, [$"{prefix}.distance", false]), "Context distance uses pixels");
        Equal(2f, contextGet.Invoke(panel, [$"{prefix}.count", true]), "Count default matches inspector");
        Equal(1f, contextGet.Invoke(panel, [$"{prefix}.scale.z", true]), "Scale default is one");
        Equal("", contextGet.Invoke(panel, [$"{prefix}.target", true]), "Target default is none");
        void Edit(string channel, object value) => contextSet.Invoke(panel, [new[] { $"{prefix}.{channel}" }, new[] { value }, false]);
        Edit("distance", 32f);
        Near(2, obj.Modifiers[0].Distance, "Context distance converts back to world units");
        Equal(2f, obj.Keyframes[$"{prefix}.distance"][0].Value, "Auto key stores world units");
        Equal(0, path.Keyframes.Count, "Modifier edits do not affect another selected object");
        Edit("target", path.ObjectId);
        Equal(path.ObjectId, obj.Keyframes[$"{prefix}.target"][0].Value, "Path target auto key");
        Edit("radial.radius", 32f);
        Near(2, obj.Modifiers[0].RadialRadius, "Radial context radius converts pixels");
        Equal(2f, obj.Keyframes[$"{prefix}.radial.radius"][0].Value, "Radial radius auto key uses world units");
        Edit("radial.enabled", 1f);
        Edit("radial.axis", 0f);
        string[] rotations = ["x", "y", "z"];
        contextSet.Invoke(panel, [rotations.Select(axis => $"{prefix}.rotation.{axis}").ToArray(), new object[] { 10f, 20f, 30f }, false]);
        foreach (string axis in rotations)
            Check(obj.Keyframes.ContainsKey($"{prefix}.rotation.{axis}"), "Vector context action keys all components");
        var before = obj.Modifiers[0];
        Edit("axis", 7f);
        Equal(before, obj.Modifiers[0], "Invalid context axis edit is rejected atomically");
        Check(typeof(PropertiesPanel).GetField("_modifierError", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel) is string,
            "Invalid modifier edit surfaces an error");
        Check(!obj.Keyframes.ContainsKey($"{prefix}.axis"), "Rejected edit creates no key");

        foreach (string channel in new[] { "enabled", "count", "axis", "distance", "rotation.x", "rotation.y", "rotation.z",
                     "scale.x", "scale.y", "scale.z", "target", "radial.enabled", "radial.axis", "radial.radius" })
        {
            Check(((IEnumerable<string>)paths.Invoke(null, [obj])!).Contains($"{prefix}.{channel}"), "Channel enumerated: " + channel);
            _ = get.Invoke(timeline, [obj, $"{prefix}.{channel}"]);
        }
        string followEnabled = $"modifier.{obj.FollowPathModifier!.Id}.enabled";
        timeline.AddKeyframeForProperty(obj, followEnabled, 0);
        timeline.AddKeyframeForProperty(obj, $"{prefix}.count", 0);
        timeline.AddKeyframeForProperty(obj, $"{prefix}.axis", 0);
        timeline.AddKeyframeForProperty(obj, $"{prefix}.enabled", 0);
        timeline.AddKeyframeForProperty(obj, $"{prefix}.scale.x", 0);
        Set($"{prefix}.distance", 4f);
        Set($"{prefix}.count", 5f);
        Set($"{prefix}.axis", 2f);
        Set($"{prefix}.enabled", 0f);
        Set($"{prefix}.scale.x", 0.5f);
        Set($"{prefix}.target", "");
        Set(followEnabled, 0f);
        Set($"{prefix}.radial.radius", 4f);
        Set($"{prefix}.radial.axis", 2f);
        Set($"{prefix}.radial.enabled", 0f);
        foreach (string channel in new[] { "distance", "count", "axis", "enabled", "scale.x", "target", "radial.radius", "radial.axis", "radial.enabled" })
            timeline.AddKeyframeForProperty(obj, $"{prefix}.{channel}", 10);
        timeline.AddKeyframeForProperty(obj, followEnabled, 10);
        Seek(timeline, 5);
        Near(3, obj.Modifiers[0].Distance, "Distance interpolates");
        Near(3, obj.Modifiers[0].RadialRadius, "Radial radius interpolates");
        Equal(ArrayAxis.X, obj.Modifiers[0].RadialAxis, "Radial axis is stepped");
        Check(obj.Modifiers[0].RadialEnabled, "Radial enabled is stepped");
        Near(0.75f, obj.Modifiers[0].ScaleX, "Scale interpolates");
        Equal(3, obj.Modifiers[0].Count, "Count is stepped");
        Equal(ArrayAxis.X, obj.Modifiers[0].Axis, "Axis is stepped");
        Check(obj.Modifiers[0].Enabled && obj.FollowPathModifier!.Enabled, "Enabled flags are stepped");
        Equal(path.ObjectId, obj.Modifiers[0].PathObjectId, "Path reference holds until next key");
        Seek(timeline, 10);
        Equal(5, obj.Modifiers[0].Count, "Exact key uses new count");
        Equal(ArrayAxis.Z, obj.Modifiers[0].RadialAxis, "Exact radial axis key applied");
        Check(!obj.Modifiers[0].RadialEnabled, "Exact radial enabled key applied");
        Check(!obj.Modifiers[0].Enabled && !obj.FollowPathModifier!.Enabled, "Exact enabled keys applied");
        obj.Modifiers.Reverse();
        timeline.RefreshFromScene();
        Seek(timeline, 5);
        Near(3, obj.Modifiers.Single(modifier => modifier.Id == array.Id).Distance, "Reordering preserves track ownership");
        Equal(other, obj.Modifiers.Single(modifier => modifier.Id == other.Id), "Unkeyed modifier is unchanged");
        Seek(timeline, 0);
        Near(2, obj.Modifiers.Single(modifier => modifier.Id == array.Id).Distance, "Backward render seek is reproducible");

        var root = new SceneObject { Name = "Animated modifier root" };
        viewport.SceneObjects.Clear();
        root.AddChild(obj);
        root.AddChild(path);
        viewport.SceneObjects.Add(root);
        var (manifest, _) = f.Roundtrip(root);
        var loadedViewport = new Viewport();
        var imported = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, loadedViewport,
            new SpawnMenu { Viewport = loadedViewport })!;
        var restored = imported.Children[0];
        Equal(array.Id, restored.Modifiers.Single(modifier => modifier.Type == SceneModifierType.Array && modifier.Id == array.Id).Id,
            "Persistent modifier identity");
        var restoredTarget = restored.Keyframes[$"{prefix}.target"][0].Value;
        Equal(imported.Children[1].ObjectId, restoredTarget, "Modifier target key remapped on archive import");
        var restoredTimeline = new Timeline { Viewport = loadedViewport };
        restoredTimeline.LoadKeyframesForAllObjects([restored]);
        Seek(restoredTimeline, 5);
        Near(3, restored.Modifiers.Single(modifier => modifier.Id == array.Id).Distance, "Loaded modifier track evaluates");
        Near(3, restored.Modifiers.Single(modifier => modifier.Id == array.Id).RadialRadius, "Loaded radial track evaluates");
        var duplicate = (SceneObject)typeof(SceneTree).GetMethod("DuplicateObject", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(new SceneTree { Viewport = loadedViewport }, [imported, false, null])!;
        Equal(duplicate.Children[1].ObjectId, duplicate.Children[0].Keyframes[$"{prefix}.target"][0].Value,
            "Duplicate remaps animated array target");
        var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(restored);
        restored.Modifiers.Clear();
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [restored, snapshot, null]);
        restoredTimeline.RefreshFromScene();
        Seek(restoredTimeline, 10);
        Equal(5, restored.Modifiers.Single(modifier => modifier.Id == array.Id).Count, "Undo snapshot preserves modifier track identity");

        obj.Modifiers.RemoveAll(modifier => modifier.Id == array.Id);
        Seek(timeline, 10);
        Check(obj.Modifiers.All(modifier => modifier.Id != array.Id), "Cached track cannot recreate removed modifier");
        obj.Modifiers.Add(new SceneModifier());
        Seek(timeline, 10);
        Equal(2, obj.Modifiers[^1].Count, "New modifier does not inherit deleted modifier tracks");
        SelectionManager.Instance.ClearSelection();
    }

    private static vec3 InstanceOrigin(ModifierEvaluation evaluation, SceneObject obj, int index) =>
        (evaluation.GetDeltas(obj)[index] * obj.GetWorldMatrixNoPivot() * new vec4(0, 0, 0, 1)).xyz;

    private static void ModifierTransforms(Fixture f)
    {
        var obj = new SceneObject { Name = "Array", Position = new(3, 4, 5), PivotOffset = new(0, 0.5f, 0) };
        var child = new SceneObject { Name = "Child", Position = vec3.UnitY };
        obj.AddChild(child);
        var original = obj.GetWorldMatrix();
        foreach (var axis in Enum.GetValues<ArrayAxis>())
        {
            obj.Modifiers = [new() { Count = 4, Axis = axis, Distance = 2f }];
            var evaluation = new ModifierEvaluation([obj]);
            Equal(4, evaluation.GetDeltas(obj).Count, "Count includes original");
            vec3 direction = axis switch { ArrayAxis.X => vec3.UnitX, ArrayAxis.Y => vec3.UnitY, _ => vec3.UnitZ };
            for (int i = 0; i < 4; i++)
            {
                Near(obj.Position + direction * (2f * i), InstanceOrigin(evaluation, obj, i), "Axis spacing");
                Near(obj.Position + vec3.UnitY + direction * (2f * i), InstanceOrigin(evaluation, child, i), "Child copies");
            }
            Equal(original, obj.GetWorldMatrix(), "Non-destructive source");
            Equal(1, obj.Children.Count, "No generated tree objects");
            Equal(0, child.Modifiers.Count, "No child settings mutation");
        }
        obj.Rotation = new(0, 0, MathF.PI / 2f);
        obj.Scale = new(2, 3, 4);
        obj.Modifiers = [new() { Count = 3, Distance = 2, RotationZ = 90, ScaleX = 0.5f, ScaleY = 0.5f, ScaleZ = 0.5f }];
        var rotated = new ModifierEvaluation([obj]);
        Near(obj.Position + vec3.UnitY * 4, InstanceOrigin(rotated, obj, 2), "Local direction independent of source scale");
        mat4 last = rotated.GetDeltas(obj)[2] * obj.GetWorldMatrixNoPivot();
        Near(0.5f, new vec3(last.m00, last.m01, last.m02).Length, "Compounded scale");
        vec3 lastDirection = (last * new vec4(1, 0, 0, 0)).xyz.Normalized;
        Near(-vec3.UnitY, lastDirection, "Incremental rotation in degrees");
        obj.Modifiers[0] = obj.Modifiers[0] with { Enabled = false };
        Equal(1, new ModifierEvaluation([obj]).GetDeltas(child).Count, "Disabled array includes only source");
        obj.Scale = vec3.Zero;
        obj.Modifiers[0] = new() { Count = 2 };
        Check(float.IsFinite(InstanceOrigin(new ModifierEvaluation([obj]), obj, 1).LengthSqr), "Zero-scale source remains finite");
    }

    private static void ModifierPaths(Fixture f)
    {
        var path = StraightPath();
        path.Position = new(8, 2, 3);
        var obj = new SceneObject { Position = new(90, 20, 30), PivotOffset = vec3.Zero };
        var child = new SceneObject { Position = vec3.UnitZ };
        obj.AddChild(child);
        foreach (var axis in Enum.GetValues<ArrayAxis>())
        {
            obj.Modifiers = [new() { Axis = axis, Count = 4, Distance = 2, PathObjectId = path.ObjectId }];
            var evaluation = new ModifierEvaluation([obj, path]);
            for (int i = 0; i < 4; i++)
                Near(path.Position + vec3.UnitY * (2 * i), InstanceOrigin(evaluation, obj, i), "Copies start at path origin");
            vec3 direction = axis switch { ArrayAxis.X => vec3.UnitX, ArrayAxis.Y => vec3.UnitY, _ => vec3.UnitZ };
            mat4 model = evaluation.GetDeltas(obj)[2] * obj.GetWorldMatrixNoPivot();
            Near(vec3.UnitY, (model * new vec4(direction, 0)).xyz.Normalized, "Selected axis aligns to tangent");
            Equal(4, evaluation.GetDeltas(child).Count, "Path repeats subtree");
        }

        obj.Modifiers = [new() { Axis = ArrayAxis.Y, Count = 4, Distance = 7, PathObjectId = path.ObjectId }];
        Near(path.Position + vec3.UnitY * 10, InstanceOrigin(new ModifierEvaluation([obj, path]), obj, 3), "Open path clamps");
        path.Settings = path.Settings with { Closed = true };
        var closed = new ModifierEvaluation([obj, path]);
        Near((path.GetWorldMatrixNoPivot() * new vec4(PathGeometry.AtDistance(path.Samples, 21, true).Position, 1)).xyz,
            InstanceOrigin(closed, obj, 3), "Closed path wraps");
        obj.Modifiers[0] = obj.Modifiers[0] with { Distance = -3 };
        Near((path.GetWorldMatrixNoPivot() * new vec4(PathGeometry.AtDistance(path.Samples, -3, true).Position, 1)).xyz,
            InstanceOrigin(new ModifierEvaluation([obj, path]), obj, 1), "Negative spacing wraps");
        path.Settings = path.Settings with { Closed = false };
        obj.Modifiers[0] = obj.Modifiers[0] with { Count = 2, Distance = 2, ScaleX = 0.5f, ScaleY = 0.5f, ScaleZ = 0.5f };
        foreach (PathPointSceneObject point in path.Children) point.PathPointScale = 2;
        var scaled = new ModifierEvaluation([obj, path]);
        mat4 second = scaled.GetDeltas(obj)[1] * obj.GetWorldMatrixNoPivot();
        Near(1f, new vec3(second.m00, second.m01, second.m02).Length, "Path-point and per-copy scale combine");
        path.Children[1].Position += vec3.UnitX;
        var edited = new ModifierEvaluation([obj, path]);
        Check((InstanceOrigin(edited, obj, 1) - InstanceOrigin(scaled, obj, 1)).Length > 0.1f, "Path edits reevaluate copies");
        path.Children[1].Position -= vec3.UnitX;
        Near(InstanceOrigin(scaled, obj, 1), InstanceOrigin(new ModifierEvaluation([obj, path]), obj, 1), "Path seek is deterministic");
        obj.Modifiers[0] = obj.Modifiers[0] with { PathObjectId = "missing" };
        Equal(1, new ModifierEvaluation([obj, path]).GetDeltas(obj).Count, "Deleted path inactive");
        obj.Modifiers[0] = obj.Modifiers[0] with { PathObjectId = path.ObjectId };
        obj.AddChild(path);
        Equal(1, new ModifierEvaluation([obj]).GetDeltas(obj).Count, "Descendant path inactive");
        obj.RemoveChild(path);
        foreach (var point in path.Children) point.Position = vec3.Zero;
        Equal(1, new ModifierEvaluation([obj, path]).GetDeltas(obj).Count, "Degenerate path inactive");
    }

    private static void ModifierRadial(Fixture f)
    {
        var obj = new SceneObject { Position = new(3, 4, 5), PivotOffset = vec3.Zero };
        var child = new SceneObject { Position = new(0, 0, 2), PivotOffset = vec3.Zero };
        obj.AddChild(child);
        foreach (var axis in Enum.GetValues<ArrayAxis>())
        {
            obj.Modifiers = [new() { Count = 4, RadialEnabled = true, RadialAxis = axis,
                RadialRadius = 2, Distance = 99, PathObjectId = "missing" }];
            var evaluation = new ModifierEvaluation([obj]);
            vec3[] offsets = axis switch
            {
                ArrayAxis.X => [vec3.Zero, new(0, -2, 2), new(0, -4, 0), new(0, -2, -2)],
                ArrayAxis.Y => [vec3.Zero, new(-2, 0, -2), new(-4, 0, 0), new(-2, 0, 2)],
                _ => [vec3.Zero, new(-2, 2, 0), new(-4, 0, 0), new(-2, -2, 0)]
            };
            vec3[] childDirections = axis switch
            {
                ArrayAxis.X => [vec3.UnitZ, -vec3.UnitY, -vec3.UnitZ, vec3.UnitY],
                ArrayAxis.Y => [vec3.UnitZ, vec3.UnitX, -vec3.UnitZ, -vec3.UnitX],
                _ => [vec3.UnitZ, vec3.UnitZ, vec3.UnitZ, vec3.UnitZ]
            };
            for (int i = 0; i < 4; i++)
            {
                Near(obj.Position + offsets[i], InstanceOrigin(evaluation, obj, i), "Radial quarter-circle position");
                mat4 copy = evaluation.GetDeltas(obj)[i] * obj.GetWorldMatrixNoPivot();
                Near(childDirections[i], (copy * new vec4(0, 0, 1, 0)).xyz, "Copies rotate along radial path");
                Near(obj.Position + offsets[i] + childDirections[i] * 2, InstanceOrigin(evaluation, child, i),
                    "Radial children retain rotated relative geometry");
            }
        }
        obj.Rotation = new(0, 0, MathF.PI / 2);
        obj.Scale = new(2, 3, 4);
        obj.Modifiers[0] = obj.Modifiers[0] with { RotationZ = 30, ScaleX = 0.5f };
        var rotated = new ModifierEvaluation([obj]);
        Near(obj.Position + new vec3(-2, -2, 0), InstanceOrigin(rotated, obj, 1),
            "Radius follows local rotation but ignores object scale");
        mat4 second = rotated.GetDeltas(obj)[1] * obj.GetWorldMatrixNoPivot();
        Near(new vec3(-MathF.Sqrt(3) / 2, -0.5f, 0), (second * new vec4(1, 0, 0, 0)).xyz,
            "Radial and per-copy rotation/scale compose");
        obj.Modifiers[0] = obj.Modifiers[0] with { Count = 1 };
        Near(obj.Position, InstanceOrigin(new ModifierEvaluation([obj]), obj, 0), "Single radial instance preserves source");
        obj.Modifiers[0] = obj.Modifiers[0] with { Count = 4, RadialRadius = 0 };
        var zero = new ModifierEvaluation([obj]);
        for (int i = 0; i < 4; i++)
            Near(obj.Position, InstanceOrigin(zero, obj, i), "Zero radius rotates in place");
        obj.Modifiers[0] = obj.Modifiers[0] with { RadialEnabled = false, PathObjectId = "", Distance = 2 };
        Near(obj.Position + vec3.UnitY * 2, InstanceOrigin(new ModifierEvaluation([obj]), obj, 1),
            "Disabling radial restores linear settings");
    }

    private static void ModifierStacks(Fixture f)
    {
        var obj = new SceneObject { PivotOffset = vec3.Zero };
        obj.Modifiers = [new() { Count = 3, Distance = 2 }, new() { Count = 2, Axis = ArrayAxis.Y, Distance = 3 }];
        var child = new SceneObject { Position = vec3.UnitZ, PivotOffset = vec3.Zero };
        obj.AddChild(child);
        var evaluation = new ModifierEvaluation([obj]);
        Equal(6, evaluation.GetDeltas(obj).Count, "Stack multiplication");
        Near(new vec3(4, 3, 0), InstanceOrigin(evaluation, obj, 5), "Two-dimensional grid");
        Near(new vec3(4, 3, 1), InstanceOrigin(evaluation, child, 5), "Stack subtree placement");
        child.Modifiers = [new() { Count = 3, Axis = ArrayAxis.Z }];
        Equal(18, new ModifierEvaluation([obj]).GetDeltas(child).Count, "Child arrays compose with parent");
        obj.Modifiers = [new() { Count = 1000 }, new() { Count = 1000 }];
        Equal(1000, new ModifierEvaluation([obj]).GetDeltas(obj).Count, "Stack safety cap");
        Equal(1000, new ModifierEvaluation([obj]).GetDeltas(child).Count, "Inherited safety cap");
        foreach (var invalid in new SceneModifier[]
        {
            new() { Count = 0 }, new() { Count = 10001 }, new() { Axis = (ArrayAxis)9 },
            new() { Type = (SceneModifierType)9 }, new() { Distance = float.NaN },
            new() { RotationX = float.PositiveInfinity }, new() { ScaleY = float.NaN },
            new() { RadialAxis = (ArrayAxis)9 }, new() { RadialRadius = -1 },
            new() { RadialRadius = float.NaN }, new() { RadialRadius = float.PositiveInfinity },
            new() { RadialRadius = float.MaxValue }
        })
        {
            bool rejected = false;
            try { invalid.Validated(); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Invalid settings rejected");
        }
        obj.Modifiers = [new() { Count = 1000, ScaleX = 2 }];
        bool overflow = false;
        try { new ModifierEvaluation([obj]).GetDeltas(obj); } catch (InvalidDataException) { overflow = true; }
        Check(overflow, "Transform overflow reported explicitly");
        obj.Modifiers = [new() { Count = 2, RotationZ = 90 }, new() { Count = 2, Distance = 2 }];
        Near(new vec3(1, 2, 0), InstanceOrigin(new ModifierEvaluation([obj]), obj, 3), "Earlier rotations affect later arrays");
        obj.Modifiers.Reverse();
        Near(new vec3(3, 0, 0), InstanceOrigin(new ModifierEvaluation([obj]), obj, 3), "Reordering changes evaluation order");
    }

    private static void ModifierCombination(Fixture f)
    {
        var root = new SceneObject { PivotOffset = vec3.Zero, Position = new(3, 2, 1) };
        var child = new SceneObject { PivotOffset = vec3.Zero, Position = vec3.UnitY, InheritSelect = true };
        var grandchild = new SceneObject { PivotOffset = vec3.Zero, Position = vec3.UnitZ };
        root.AddChild(child);
        child.AddChild(grandchild);
        root.Modifiers = [new() { Count = 3, Distance = 2 }];
        child.Modifiers = [new() { Count = 2, Axis = ArrayAxis.Y, Distance = 4 }];
        grandchild.Modifiers = [new() { Count = 2, Axis = ArrayAxis.Z }];
        child.InheritModifiers = false;
        var evaluation = new ModifierEvaluation([root]);
        Equal(2, evaluation.GetDeltas(child).Count, "Inheritance off retains child's own stack");
        Equal(4, evaluation.GetDeltas(grandchild).Count, "Descendants inherit only the remaining stack");
        Near(root.Position + vec3.UnitY * 5, InstanceOrigin(evaluation, child, 1),
            "Blocking modifiers does not block inherited transforms");
        var originalWorld = grandchild.GetWorldMatrix();
        var originalStack = child.Modifiers.ToArray();
        child.CombineChildren = true;
        Equal(2, new ModifierEvaluation([root]).GetDeltas(grandchild).Count, "Nested combined owner blocks outer modifiers");
        root.CombineChildren = true;
        evaluation = new ModifierEvaluation([root]);
        Equal(3, evaluation.GetDeltas(grandchild).Count, "Combined geometry uses one stack despite source inheritance flags");
        Check(ReferenceEquals(evaluation.GetDeltas(root), evaluation.GetDeltas(grandchild)), "Parts share owner evaluation");
        Near(root.Position + new vec3(4, 1, 1), InstanceOrigin(evaluation, grandchild, 2), "Combined relative geometry retained");
        Equal(originalWorld, grandchild.GetWorldMatrix(), "Combining does not change transforms");
        Equal(root, grandchild.GetViewportSelectionTarget(), "Combined viewport picking resolves outer owner");
        var selection = SelectionManager.Instance;
        selection.ClearSelection();
        selection.SelectObject(root);
        Check(selection.SelectedObjects.SequenceEqual([root]), "Combined selection never separately selects inherited parts");
        selection.ClearSelection();
        root.CombineChildren = false;
        Equal(child, grandchild.GetViewportSelectionTarget(), "Uncombining restores nested combined owner");
        child.CombineChildren = false;
        Equal(grandchild, grandchild.GetViewportSelectionTarget(), "Uncombining restores individual picking");
        Equal(4, new ModifierEvaluation([root]).GetDeltas(grandchild).Count, "Uncombining restores original stacks");
        Check(child.Modifiers.SequenceEqual(originalStack), "No source modifier settings changed");
        child.InheritModifiers = true;
        Equal(12, new ModifierEvaluation([root]).GetDeltas(grandchild).Count, "Re-enabling inheritance restores full stack");
    }

    private static void ModifierCombinationPersistence(Fixture f)
    {
        var root = new SceneObject { Name = "Combined", CombineChildren = true, InheritModifiers = false };
        var child = new SceneObject { Name = "Part", InheritModifiers = false };
        root.AssignObjectId();
        child.AssignObjectId();
        root.AddChild(child);
        root.Modifiers = [new() { Count = 3 }];
        child.Modifiers = [new() { Count = 2 }];
        child.Keyframes["position.y"] = [new() { Frame = 0, Value = 1f }, new() { Frame = 10, Value = 2f }];
        var (archive, _) = f.Roundtrip(root);
        var viewport = new Viewport();
        var spawn = new SpawnMenu { Viewport = viewport };
        var imported = ProjectSceneSerializer.SpawnObjectFromEntry(archive.Root, viewport, spawn)!;
        Check(imported.CombineChildren && !imported.InheritModifiers && !imported.Children[0].InheritModifiers,
            "Archive restores combination and independent inheritance flags");
        Equal(2, imported.Children[0].Modifiers[0].Count, "Suspended modifiers persist");
        Equal(2, imported.Children[0].Keyframes["position.y"].Count, "Source animation persists");
        var manifest = new ProjectManifest();
        ProjectSceneSerializer.WriteSceneToManifest(manifest, viewport);
        var saved = System.Text.Json.JsonSerializer.Deserialize(
            System.Text.Json.JsonSerializer.Serialize(manifest, MineImatorSimplyRemade.AppJsonContext.Default.ProjectManifest),
            MineImatorSimplyRemade.AppJsonContext.Default.ProjectManifest)!;
        var loaded = new Viewport();
        ProjectSceneSerializer.LoadSceneFromManifest(saved, loaded, new SpawnMenu { Viewport = loaded });
        Check(loaded.SceneObjects[0].CombineChildren && !loaded.SceneObjects[0].Children[0].InheritModifiers,
            "Project save/load restores combination");
        var cloneLibrary = typeof(PropertiesPanel).GetMethod("CloneLibraryEntryRecursive", BindingFlags.Static | BindingFlags.NonPublic)!;
        var library = (ProjectSceneObjectEntry)cloneLibrary.Invoke(null, [archive.Root])!;
        Check(library.CombineChildren && !library.InheritModifiers && !library.Children[0].InheritModifiers,
            "Library clones preserve both flags recursively");
        var duplicate = typeof(SceneTree).GetMethod("DuplicateObject", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var copied = (SceneObject)duplicate.Invoke(new SceneTree { Viewport = viewport }, [imported, false, null])!;
        Check(copied.CombineChildren && !copied.InheritModifiers && !copied.Children[0].InheritModifiers,
            "Duplication preserves both flags recursively");
        ulong initial = SceneObjectFingerprint.Compute(viewport.SceneObjects);
        var before = ProjectSceneSerializer.SerializeObjectForLibrary(imported);
        var hierarchy = new SceneHistoryAction.HierarchyState(viewport);
        var project = SceneHistoryAction.ProjectState.Capture(ProjectManager.Instance.Manifest);
        imported.CombineChildren = false;
        Check(SceneObjectFingerprint.Compute(viewport.SceneObjects) != initial, "Combination invalidates dirty fingerprint");
        imported.InheritModifiers = true;
        var after = ProjectSceneSerializer.SerializeObjectForLibrary(imported);
        var action = SceneHistoryAction.Create([(imported, before, after)], hierarchy, hierarchy, project, project)!;
        Check(action.Apply(viewport, null, undo: true), "Combination undo applies");
        Check(imported.CombineChildren && !imported.InheritModifiers, "Undo restores combination and inheritance");
        Equal(initial, SceneObjectFingerprint.Compute(viewport.SceneObjects), "Undo restores dirty fingerprint");
        Check(action.Apply(viewport, null, undo: false), "Combination redo applies");
        Check(!imported.CombineChildren && imported.InheritModifiers, "Redo restores independent parts");
        ulong uncombined = SceneObjectFingerprint.Compute(viewport.SceneObjects);
        imported.InheritModifiers = false;
        Check(SceneObjectFingerprint.Compute(viewport.SceneObjects) != uncombined, "Inheritance alone invalidates dirty fingerprint");
        var legacy = System.Text.Json.JsonSerializer.Deserialize("{}", MineImatorSimplyRemade.AppJsonContext.Default.ProjectSceneObjectEntry)!;
        Check(legacy.InheritModifiers && !legacy.CombineChildren, "Old projects keep inherited modifiers and independent geometry");
        SelectionManager.Instance.ClearSelection();
    }

    private static void ModifierFollowPath(Fixture f)
    {
        var path = StraightPath();
        path.Position = new(8, 2, 3);
        path.Rotation = new(0, 0, MathF.PI / 4f);
        path.Scale = new(2);
        var obj = new SceneObject { PivotOffset = vec3.Zero };
        var child = new SceneObject { Position = vec3.UnitZ, PivotOffset = vec3.Zero };
        obj.AddChild(child);
        obj.Modifiers =
        [
            new() { Type = SceneModifierType.FollowPath, PathObjectId = path.ObjectId, PathOffset = 3 },
            new() { Count = 4, Axis = ArrayAxis.Y, Distance = 2 }
        ];
        var roots = new List<SceneObject> { obj, path };
        InverseKinematicsSolver.Evaluate(roots);
        var evaluation = new ModifierEvaluation(roots);
        Equal(4, evaluation.GetDeltas(obj).Count, "Follow Path does not multiply copies");
        for (int i = 0; i < 4; i++)
        {
            var sample = PathGeometry.AtDistance(path.Samples, 3 + 2 * i, false);
            mat4 frame = path.GetWorldMatrixNoPivot() * sample.Frame;
            Near((frame * new vec4(0, 0, 0, 1)).xyz, InstanceOrigin(evaluation, obj, i),
                "Implicit array path starts at follow offset");
            Near((frame * new vec4(0, 0, 1, 1)).xyz, InstanceOrigin(evaluation, child, i),
                "Child inherits each offset copy");
        }
        obj.Modifiers[1] = obj.Modifiers[1] with { PathObjectId = path.ObjectId };
        Near(InstanceOrigin(evaluation, obj, 2), InstanceOrigin(new ModifierEvaluation(roots), obj, 2),
            "Explicit same path also uses follow offset");
        obj.Modifiers.Reverse();
        InverseKinematicsSolver.Evaluate(roots);
        Near(InstanceOrigin(evaluation, obj, 2), InstanceOrigin(new ModifierEvaluation(roots), obj, 2),
            "Follow Path remains a base-transform modifier after reordering");
        var timeline = new Timeline();
        var set = typeof(Timeline).GetMethod("SetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        void Set(string path, object value) => set.Invoke(timeline, [obj, path, value]);
        foreach (bool closed in new[] { false, true })
        {
            path.Settings = path.Settings with { Closed = closed };
            foreach (float offset in new[] { -3f, 7f, 30f })
            {
                Set("path_follow.offset", offset);
                InverseKinematicsSolver.Evaluate(roots);
                var moved = new ModifierEvaluation(roots);
                for (int i = 0; i < 4; i++)
                    Near((path.GetWorldMatrixNoPivot() *
                        new vec4(PathGeometry.AtDistance(path.Samples, offset + 2 * i, closed).Position, 1)).xyz,
                        InstanceOrigin(moved, obj, i), "Raw offset plus spacing clamps or wraps per copy");
            }
        }
        path.Settings = path.Settings with { Closed = false };
        obj.PathFollowOffset = 3;
        InverseKinematicsSolver.Evaluate(roots);
        Near(InstanceOrigin(evaluation, obj, 2), InstanceOrigin(new ModifierEvaluation(roots), obj, 2),
            "Animated array start is reproducible after backward seek");
        var other = StraightPath();
        other.Position = new(-5, 0, 0);
        roots.Add(other);
        obj.Modifiers[0] = obj.Modifiers[0] with { PathObjectId = other.ObjectId };
        Near(other.Position + vec3.UnitY * 4, InstanceOrigin(new ModifierEvaluation(roots), obj, 2),
            "Different explicit path ignores follow offset");
        obj.Modifiers[0] = obj.Modifiers[0] with { PathObjectId = path.ObjectId };
        obj.Modifiers[1] = obj.Modifiers[1] with { Enabled = false };
        InverseKinematicsSolver.Evaluate(roots);
        Check(!obj.IsFollowingPath, "Disabled Follow Path clears base frame");
        Near((path.GetWorldMatrixNoPivot() * new vec4(0, 4, 0, 1)).xyz,
            InstanceOrigin(new ModifierEvaluation(roots), obj, 2), "Disabled follower leaves explicit array starting at zero");
        obj.Modifiers[0] = obj.Modifiers[0] with { PathObjectId = "" };
        Near(vec3.UnitY * 4, InstanceOrigin(new ModifierEvaluation(roots), obj, 2),
            "Disabled follower restores local array");
        obj.Modifiers[1] = obj.Modifiers[1] with { Enabled = true };
        obj.Modifiers[0] = obj.Modifiers[0] with { Enabled = false };
        InverseKinematicsSolver.Evaluate(roots);
        Equal(1, new ModifierEvaluation(roots).GetDeltas(obj).Count, "Disabled array retains single path follower");
        Near((path.GetWorldMatrixNoPivot() * new vec4(0, 3, 0, 1)).xyz, obj.GetWorldPosition(),
            "Follow Path remains active with array disabled");
        obj.Modifiers.RemoveAt(1);
        InverseKinematicsSolver.Evaluate(roots);
        Set("path_follow.target", path.ObjectId);
        Set("path_follow.offset", 5f);
        Check(obj.FollowPathModifier == null && !obj.IsFollowingPath, "Removed follower is not recreated by timeline evaluation");
    }

    private static void ModifierFollowPersistence(Fixture f)
    {
        var root = new SceneObject { Name = "Root" };
        var path = StraightPath();
        var obj = new SceneObject { Name = "Follower" };
        obj.Modifiers =
        [
            new() { Type = SceneModifierType.FollowPath, Enabled = false, PathObjectId = path.ObjectId, PathOffset = -3 },
            new() { Count = 4, Axis = ArrayAxis.Y, Distance = 2 }
        ];
        obj.Keyframes["path_follow.target"] = [new() { Frame = 0, Value = path.ObjectId }];
        obj.Keyframes["path_follow.offset"] = [new() { Frame = 0, Value = -3f }];
        root.AddChild(path);
        root.AddChild(obj);
        var (manifest, _) = f.Roundtrip(root);
        Equal(obj.Modifiers[0], manifest.Root.Children[1].Modifiers![0], "Follow modifier archive settings");
        var viewport = new Viewport();
        var spawn = new SpawnMenu { Viewport = viewport };
        var imported = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, viewport, spawn)!;
        var follower = imported.Children[1];
        Equal(imported.Children[0].ObjectId, follower.FollowPathModifier!.PathObjectId, "Follow modifier reference remaps");
        Check(!follower.FollowPathModifier.Enabled, "Disabled Follow Path remains disabled after load");
        Near(-3, follower.PathFollowOffset, "Follow modifier offset persists");
        Equal(imported.Children[0].ObjectId, follower.Keyframes["path_follow.target"][0].Value,
            "Follow target keyframe remaps alongside modifier");
        var duplicate = typeof(SceneTree).GetMethod("DuplicateObject", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var copied = (SceneObject)duplicate.Invoke(new SceneTree { Viewport = viewport }, [imported, false, null])!;
        Equal(copied.Children[0].ObjectId, copied.Children[1].FollowPathModifier!.PathObjectId, "Duplicate follower path remaps");
        copied.Children[1].PathFollowOffset = 8;
        Near(-3, follower.PathFollowOffset, "Duplicate follower settings independent");
        var capture = ProjectSceneSerializer.SerializeObjectForLibrary(follower);
        follower.PathFollowOffset = 9;
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [follower, capture, null]);
        Near(-3, follower.PathFollowOffset, "Undo restores follow offset");
        Check(!follower.FollowPathModifier!.Enabled, "Undo restores follow enabled state");

        var legacy = ProjectSceneSerializer.SerializeObjectForLibrary(obj);
        legacy.Modifiers = [new() { Count = 4 }];
        legacy.PathFollowObjectId = path.ObjectId;
        legacy.PathFollowOffset = 6;
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [obj, legacy, null]);
        Equal(2, obj.Modifiers.Count, "Legacy follow settings migrate alongside existing arrays");
        Equal(path.ObjectId, obj.FollowPathModifier!.PathObjectId, "Legacy target migrates");
        Near(6, obj.FollowPathModifier.PathOffset, "Legacy offset migrates");
        legacy.PathFollowObjectId = "";
        legacy.PathFollowOffset = 0;
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [obj, legacy, null]);
        Check(obj.FollowPathModifier != null, "Legacy keyframe-only follow gets a modifier");
        foreach (var invalid in new SceneModifier[]
        {
            new() { Type = SceneModifierType.FollowPath, PathOffset = float.NaN },
            new() { Type = SceneModifierType.FollowPath, PathOffset = float.PositiveInfinity }
        })
        {
            bool rejected = false;
            try { invalid.Validated(); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Invalid follow offset rejected");
        }
        foreach (SceneObject special in new SceneObject[] { new CameraSceneObject(), new LightSceneObject() })
        {
            special.Modifiers = [new() { Type = SceneModifierType.FollowPath, PathObjectId = path.ObjectId, PathOffset = 2 }];
            InverseKinematicsSolver.Evaluate([special, path]);
            Near(vec3.UnitY * 2, special.GetWorldPosition(), "Cameras and lights still follow paths");
        }
    }

    private static void ModifierPersistence(Fixture f)
    {
        var root = new SceneObject { Name = "Root" };
        var path = StraightPath();
        var source = new SceneObject { Name = "Source" };
        source.Modifiers = [new() { Count = 4, Axis = ArrayAxis.Z, Distance = -2, RotationX = 15,
            RotationY = 30, RotationZ = 45, ScaleX = 0.8f, ScaleY = 1.1f, ScaleZ = -1, PathObjectId = path.ObjectId },
            new() { Enabled = false, Count = 3, RadialEnabled = true, RadialAxis = ArrayAxis.Z, RadialRadius = 3 }];
        root.AddChild(path); root.AddChild(source);
        var (manifest, _) = f.Roundtrip(root);
        Equal(source.Modifiers[0], manifest.Root.Children[1].Modifiers![0], "Source-generated archive settings");
        Equal(source.Modifiers[1], manifest.Root.Children[1].Modifiers![1], "Radial archive settings");
        var viewport = new Viewport();
        var spawn = new SpawnMenu { Viewport = viewport };
        var imported = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, viewport, spawn)!;
        Equal(imported.Children[0].ObjectId, imported.Children[1].Modifiers[0].PathObjectId, "Imported internal path remaps");
        var cloneLibrary = typeof(PropertiesPanel).GetMethod("CloneLibraryEntryRecursive", BindingFlags.Static | BindingFlags.NonPublic)!;
        var library = (ProjectSceneObjectEntry)cloneLibrary.Invoke(null, [manifest.Root])!;
        Check(!ReferenceEquals(library.Children[1].Modifiers, manifest.Root.Children[1].Modifiers), "Independent library stack");
        Equal(source.Modifiers[0], library.Children[1].Modifiers![0], "Library settings");
        var duplicate = typeof(SceneTree).GetMethod("DuplicateObject", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var copied = (SceneObject)duplicate.Invoke(new SceneTree { Viewport = viewport }, [imported, false, null])!;
        Equal(copied.Children[0].ObjectId, copied.Children[1].Modifiers[0].PathObjectId, "Duplicate path remaps");
        copied.Children[1].Modifiers[0] = copied.Children[1].Modifiers[0] with { Count = 9 };
        Equal(4, imported.Children[1].Modifiers[0].Count, "Duplicate changes do not alter original");
        var (standalone, _) = f.Roundtrip(source);
        Equal("", standalone.Root.Modifiers![0].PathObjectId, "Standalone clears external references");
        var capture = ProjectSceneSerializer.SerializeObjectForLibrary(source);
        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { source }])!;
        ulong initial = Hash();
        var radial = source.Modifiers[1];
        foreach (var changed in new[] { radial with { RadialEnabled = false }, radial with { RadialAxis = ArrayAxis.X },
            radial with { RadialRadius = 4 } })
        {
            source.Modifiers[1] = changed;
            Check(Hash() != initial, "Radial setting changes dirty fingerprint");
        }
        source.Modifiers[1] = radial;
        source.Modifiers[0] = source.Modifiers[0] with { Count = 8 };
        Check(Hash() != initial, "Modifier changes dirty fingerprint");
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [source, capture, null]);
        Equal(initial, Hash(), "Undo snapshot restores modifiers");
        source.Modifiers.Reverse();
        Check(Hash() != initial, "Stack ordering affects dirty fingerprint");
    }

    private static void ModifierBevel(Fixture f)
    {
        var sourceVertices = new List<vec3>();
        var sourceUvs = new List<vec2>();
        int faceIndex = 0;
        void Quad(vec3 a, vec3 b, vec3 c, vec3 d)
        {
            float u = faceIndex % 4 * 0.2f, v = faceIndex / 4 * 0.2f;
            faceIndex++;
            vec2[] uvs = [new(u, v), new(u + 0.1f, v), new(u + 0.1f, v + 0.1f), new(u, v + 0.1f)];
            foreach (int index in new[] { 0, 1, 2, 0, 2, 3 })
            {
                sourceVertices.Add(new[] { a, b, c, d }[index]);
                sourceUvs.Add(uvs[index]);
            }
        }
        Quad(new(-0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f));
        Quad(new(0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f), new(0.5f, 0.5f, -0.5f));
        Quad(new(0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, -0.5f), new(0.5f, 0.5f, 0.5f));
        Quad(new(-0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, -0.5f));
        Quad(new(-0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f));
        Quad(new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, 0.5f), new(-0.5f, -0.5f, 0.5f));

        Check(BevelGeometry.TryBuild(sourceVertices, sourceUvs, null, 0.1f, 1, out var chamfer, out var reason), reason);
        Check(BevelGeometry.TryBuild(sourceVertices, sourceUvs, null, 0.1f, 4, out var rounded, out reason), reason);
        BevelGeometryData roundedGeometry = rounded!;
        Check(chamfer!.Vertices.Length > 0 && roundedGeometry.Vertices.Length > chamfer.Vertices.Length,
            "Additional segments produce a rounder edge profile");
        Near(0.1f, roundedGeometry.Width, "Requested local width is retained when it fits");
        Equal(roundedGeometry.Vertices.Length, roundedGeometry.Normals.Length, "Generated normals match vertices");
        Equal(roundedGeometry.Vertices.Length, roundedGeometry.TexCoords.Length, "Generated UVs match vertices");
        bool InFaceTile(vec2 uv) => Enumerable.Range(0, 6).Any(face =>
        {
            float u = face % 4 * 0.2f, v = face / 4 * 0.2f;
            return uv.x >= u - 1e-5f && uv.x <= u + 0.1f + 1e-5f &&
                   uv.y >= v - 1e-5f && uv.y <= v + 0.1f + 1e-5f;
        });
        Check(roundedGeometry.TexCoords.All(uv => float.IsFinite(uv.x) && float.IsFinite(uv.y) && InFaceTile(uv)),
            "Bevel UV seams do not interpolate between unrelated face atlas tiles");

        var edgeCounts = new Dictionary<(long X, long Y, long Z, long X2, long Y2, long Z2), int>();
        (long X, long Y, long Z) Key(vec3 point) =>
            ((long)Math.Round(point.x * 1_000_000), (long)Math.Round(point.y * 1_000_000), (long)Math.Round(point.z * 1_000_000));
        void AddEdge(vec3 first, vec3 second)
        {
            var a = Key(first);
            var b = Key(second);
            var key = a.CompareTo(b) < 0 ? (a.X, a.Y, a.Z, b.X, b.Y, b.Z) : (b.X, b.Y, b.Z, a.X, a.Y, a.Z);
            edgeCounts[key] = edgeCounts.GetValueOrDefault(key) + 1;
        }
        for (int i = 0; i < roundedGeometry.Vertices.Length; i += 3)
        {
            vec3 a = roundedGeometry.Vertices[i], b = roundedGeometry.Vertices[i + 1], c = roundedGeometry.Vertices[i + 2];
            Check(vec3.Cross(b - a, c - a).LengthSqr > 1e-10f, "Bevel output contains no degenerate triangles");
            AddEdge(a, b); AddEdge(b, c); AddEdge(c, a);
        }
        Check(edgeCounts.Count > 0 && edgeCounts.Values.All(count => count == 2),
            "Bevel face, edge, and corner patches form a closed manifold shell");

        Check(BevelGeometry.TryBuild(sourceVertices, sourceUvs, null, 10f, 2, out var clamped, out reason), reason);
        Check(clamped!.Width < 10f && clamped.Width <= 0.45f, "Bevel width is clamped before face collapse");
        Check(!BevelGeometry.TryBuild(sourceVertices.Take(sourceVertices.Count - 6).ToArray(),
            sourceUvs.Take(sourceUvs.Count - 6).ToArray(), null, 0.1f, 2, out _, out _),
            "Open meshes are left unsupported");
        Check(!BevelGeometry.TryBuild(sourceVertices, sourceUvs, null, -0.1f, 2, out _, out _),
            "Invalid widths are rejected");
        var indexedVertices = new List<vec3>();
        var indexedIndices = new List<uint>();
        foreach (vec3 vertex in sourceVertices)
        {
            int index = indexedVertices.IndexOf(vertex);
            if (index < 0)
            {
                index = indexedVertices.Count;
                indexedVertices.Add(vertex);
            }
            indexedIndices.Add((uint)index);
        }
        Check(BevelGeometry.TryBuild(indexedVertices, [], indexedIndices.ToArray(), 0.1f, 2,
            out var indexedGeometry, out reason), reason);
        Check(indexedGeometry!.Vertices.Length > 0, "Indexed convex meshes are supported");

        var modifier = new SceneModifier { Type = SceneModifierType.Bevel, BevelWidth = 0.25f, BevelSegments = 5 };
        var root = new SceneObject { Name = "Beveled", Modifiers = [modifier] };
        root.AssignObjectId();
        var (archive, _) = f.Roundtrip(root);
        var viewport = new Viewport();
        var restored = ProjectSceneSerializer.SpawnObjectFromEntry(archive.Root, viewport,
            new SpawnMenu { Viewport = viewport })!;
        Equal(modifier, restored.Modifiers.Single(), "Bevel settings survive object archive roundtrip");
        ulong initial = SceneObjectFingerprint.Compute([root]);
        root.Modifiers[0] = modifier with { BevelWidth = 0.3f };
        Check(SceneObjectFingerprint.Compute([root]) != initial, "Bevel width participates in dirty detection");
        root.Modifiers[0] = modifier with { BevelSegments = 6 };
        Check(SceneObjectFingerprint.Compute([root]) != initial, "Bevel segment count participates in dirty detection");
        bool invalidRejected = false;
        try { _ = (modifier with { BevelSegments = 0 }).Validated(); }
        catch (InvalidDataException) { invalidRejected = true; }
        Check(invalidRejected, "Invalid segment counts are rejected by modifier validation");
        SelectionManager.Instance?.ClearSelection();
    }

    private static unsafe void ModifierBevelGraphics(Fixture f)
    {
        SceneUniformBuffer? previousUbo = Mesh.SceneUBO;
        var context = SdlGlContext.TryCreate("Bevel modifier graphics test", 64, 64);
        try
        {
            Check(context != null, "OpenGL context creation failed");
            using var gl = context!.CreateGL();
            using var ubo = new SceneUniformBuffer(gl);
            Mesh.SceneUBO = ubo;
            ubo.Upload(mat4.Identity, new vec3(0.1f), vec3.UnitY, vec3.Zero, vec3.UnitY, vec3.Zero,
                vec3.UnitY, vec3.Zero, 0, false, false, false);

            var sourceVertices = new List<vec3>();
            void Quad(vec3 a, vec3 b, vec3 c, vec3 d)
            {
                foreach (int index in new[] { 0, 1, 2, 0, 2, 3 })
                    sourceVertices.Add(new[] { a, b, c, d }[index]);
            }
            Quad(new(-0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f));
            Quad(new(0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f), new(0.5f, 0.5f, -0.5f));
            Quad(new(0.5f, -0.5f, 0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, 0.5f, -0.5f), new(0.5f, 0.5f, 0.5f));
            Quad(new(-0.5f, -0.5f, -0.5f), new(-0.5f, -0.5f, 0.5f), new(-0.5f, 0.5f, 0.5f), new(-0.5f, 0.5f, -0.5f));
            Quad(new(-0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, -0.5f), new(-0.5f, 0.5f, -0.5f));
            Quad(new(-0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, -0.5f), new(0.5f, -0.5f, 0.5f), new(-0.5f, -0.5f, 0.5f));

            using var mesh = new Mesh(gl, sourceVertices);
            var modifier = new SceneModifier { Type = SceneModifierType.Bevel, BevelWidth = 0.12f, BevelSegments = 3 };
            var owner = new SceneObject { Modifiers = [modifier] };
            owner.Visuals.Add(mesh);
            using var preview = new PreviewRenderer(gl, 160) { Distance = 6f, AutoRotateSpeed = 0f };
            byte[] ReadPixels()
            {
                byte[] pixels = new byte[160 * 160 * 4];
                gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, preview.ColorTexture);
                fixed (byte* pointer = pixels)
                    gl.GetTexImage(Silk.NET.OpenGL.GLEnum.Texture2D, 0, Silk.NET.OpenGL.GLEnum.Rgba,
                        Silk.NET.OpenGL.GLEnum.UnsignedByte, pointer);
                gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, 0);
                return pixels;
            }
            byte[] Render()
            {
                preview.Render([mesh], "bevel", 0);
                return ReadPixels();
            }

            byte[] sourcePixels = Render();
            owner.UpdateBevelGeometry();
            int beveledVertexCount = mesh.Vertices.Count;
            byte[] beveledPixels = Render();
            Check(beveledVertexCount > sourceVertices.Count,
                $"Bevel expands the source cube into face, edge and corner surfaces (status: {mesh.BevelStatus ?? "none"})");
            Check(!sourcePixels.SequenceEqual(beveledPixels), "Bevel geometry changes rendered pixels");

            owner.AffectedByWind = true;
            owner.UpdateBevelGeometry();
            Equal(sourceVertices.Count, mesh.Vertices.Count, "Wind-deformed meshes restore their authored geometry");
            Check(mesh.BevelStatus != null, "Unsupported deformation is reported to the properties panel");
            owner.AffectedByWind = false;
            owner.UpdateBevelGeometry();
            Equal(beveledVertexCount, mesh.Vertices.Count, "Disabling deformation reapplies Bevel once");

            owner.Modifiers[0] = modifier with { Enabled = false };
            owner.UpdateBevelGeometry();
            Equal(sourceVertices.Count, mesh.Vertices.Count, "Disabling Bevel restores authored geometry");
            Check(sourcePixels.SequenceEqual(Render()), "Restored source geometry reproduces original pixels");

            owner.Modifiers[0] = modifier;
            owner.UpdateBevelGeometry();
            using var clone = mesh.Clone();
            Equal(sourceVertices.Count, clone.Vertices.Count, "Mesh clones use authored geometry, not the evaluated bevel");
            var duplicate = new SceneObject { Modifiers = [modifier] };
            duplicate.Visuals.Add(clone);
            duplicate.UpdateBevelGeometry();
            Equal(beveledVertexCount, clone.Vertices.Count, "Duplicated object applies its bevel exactly once");
        }
        finally
        {
            Mesh.SceneUBO = previousUbo;
            context?.Dispose();
        }
    }

    private static void ModifierRenderCollection(Fixture f)
    {
        var viewport = new Viewport();
        var obj = new SceneObject { PivotOffset = vec3.Zero };
        var mesh = new Mesh(null!);
        mesh.Vertices.Add(vec3.Zero);
        mesh.BoundingSphereRadius = 0.1f;
        obj.Visuals.Add(mesh);
        obj.Modifiers = [new() { Count = 4, Axis = ArrayAxis.X, Distance = 2 }];
        viewport.SceneObjects.Add(obj);
        var items = new List<(mat4, Mesh, float, bool, bool, bool)>();
        var noAo = new List<(mat4, Mesh, float, bool, bool, bool)>();
        var overlays = new List<(mat4, Mesh)>();
        var mode = typeof(Viewport).GetNestedType("SceneRenderMode", BindingFlags.NonPublic)!;
        var collect = typeof(Viewport).GetMethod("CollectRenderPairs", BindingFlags.Instance | BindingFlags.NonPublic)!;
        collect.Invoke(viewport, [viewport.SceneObjects, new vec3(0, 0, 10), Enum.Parse(mode, "Rendered"),
            Frustum.FromViewProj(mat4.Ortho(-20, 20, -20, 20, -20, 20)), items, noAo, overlays, null]);
        Equal(4, items.Count + noAo.Count, "Real viewport collects each instance");
        for (int i = 0; i < items.Count; i++)
            Near(new vec3(2 * i, 0, 0), (items[i].Item1 * new vec4(0, 0, 0, 1)).xyz, "Render item placement");
        var signature = typeof(Viewport).GetMethod("ComputeShadowCacheSignature", BindingFlags.Instance | BindingFlags.NonPublic)!;
        int before = (int)signature.Invoke(viewport, [viewport.SceneObjects, false])!;
        obj.Modifiers[0] = obj.Modifiers[0] with { Distance = 3 };
        typeof(Viewport).GetMethod("ResetModifierEvaluation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewport, null);
        int after = (int)signature.Invoke(viewport, [viewport.SceneObjects, false])!;
        Check(before != after, "Changed copies invalidate shadow cache");
        int originalLimit = ProjectManager.Instance.Manifest.Settings.MaxArrayInstances;
        try
        {
            ProjectManager.Instance.Manifest.Settings.MaxArrayInstances = 2;
            typeof(Viewport).GetMethod("ResetModifierEvaluation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewport, null);
            items.Clear(); noAo.Clear(); overlays.Clear();
            collect.Invoke(viewport, [viewport.SceneObjects, new vec3(0, 0, 10), Enum.Parse(mode, "Rendered"),
                Frustum.FromViewProj(mat4.Ortho(-20, 20, -20, 20, -20, 20)), items, noAo, overlays, null]);
            Equal(2, items.Count + noAo.Count, "Viewport collection honors the project performance cap");
            Check(after != (int)signature.Invoke(viewport, [viewport.SceneObjects, false])!,
                "Changing the project cap invalidates cached shadows");
        }
        finally
        {
            ProjectManager.Instance.Manifest.Settings.MaxArrayInstances = originalLimit;
            typeof(Viewport).GetMethod("ResetModifierEvaluation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewport, null);
        }
        var part = new SceneObject { PivotOffset = vec3.Zero, Position = vec3.UnitY, InheritModifiers = false };
        part.Visuals.Add(mesh);
        part.Modifiers = [new() { Count = 2, Axis = ArrayAxis.Z }];
        obj.AddChild(part);
        obj.Visuals.Clear();
        void CollectParts()
        {
            items.Clear(); noAo.Clear(); overlays.Clear();
            typeof(Viewport).GetMethod("ResetModifierEvaluation", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewport, null);
            collect.Invoke(viewport, [viewport.SceneObjects, new vec3(0, 0, 10), Enum.Parse(mode, "Rendered"),
                Frustum.FromViewProj(mat4.Ortho(-20, 20, -20, 20, -20, 20)), items, noAo, overlays, null]);
        }
        CollectParts();
        Equal(2, items.Count + noAo.Count, "Uncombined render respects inheritance boundary and source stack");
        obj.CombineChildren = true;
        CollectParts();
        Equal(4, items.Count + noAo.Count, "Combined render evaluates parts with owner's stack");
        for (int i = 0; i < items.Count; i++)
            Near(new vec3(3 * i, 1, 0), (items[i].Item1 * new vec4(0, 0, 0, 1)).xyz, "Combined part retains local position");
        var plane = new SceneObject { ObjectType = "Plane", SpawnCategory = "Primitives",
            PrimitivePlaneFaceCamera = true, PivotOffset = vec3.Zero };
        plane.Visuals.Add(mesh);
        plane.Modifiers = [new() { Count = 2, Distance = 10 }];
        mat4 delta = new ModifierEvaluation([plane]).GetDeltas(plane)[1];
        vec3 camera = new(0, 0, 10);
        mat4 billboard = (mat4)typeof(Viewport).GetMethod("GetRenderableWorldMatrixForInstance",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [plane, camera, delta])!;
        Near(new vec3(10, 0, 0), (billboard * new vec4(0, 0, 0, 1)).xyz, "Billboard instance position");
        Near(new vec3(-10, 0, 10).Normalized, (billboard * new vec4(0, 0, 1, 0)).xyz.Normalized,
            "Each billboard faces camera from its own instance position");
    }

    private static unsafe void ModifierGraphics(string? modelPath = null)
    {
        var glContext = SdlGlContext.TryCreate("Array smoke test", 64, 64);
        Check(glContext != null, "OpenGL context");
        try
        {
            using var gl = glContext!.CreateGL();
            using var ubo = new SceneUniformBuffer(gl);
            Mesh.SceneUBO = ubo;
            Mesh.ShadowsEnabled = false;
            ubo.Upload(mat4.Identity, vec3.Ones, vec3.UnitY, vec3.Zero, vec3.UnitY, vec3.Zero,
                vec3.UnitY, vec3.Zero, 0, false, false, false);
            const uint size = 256;
            var viewport = new Viewport { Gl = gl };
            var spawn = new SpawnMenu { Viewport = viewport, Gl = gl };
            var source = spawn.SpawnPrimitiveObject("Cube", "Array")!;
            source.Position = new(-3, 0, 0);
            source.Scale = new(0.5f);
            source.PivotOffset = vec3.Zero;
            source.Modifiers = [new() { Count = 4, Distance = 2 }];
            var mesh = source.Visuals.Single();
            var bone = new BoneSceneObject { BoneName = "arrayBone", Position = new(0, 0.25f, 0), PivotOffset = vec3.Zero };
            source.AddChild(bone);
            var piece = new SceneObject { Name = "Combined piece", PivotOffset = vec3.Zero, InheritModifiers = false,
                IsSelectable = false, Modifiers = [new() { Count = 2, Axis = ArrayAxis.Z }] };
            piece.AssignObjectId();
            source.AddChild(piece);
            mesh.BoneNames.Add(bone.BoneName);
            mesh.BoneInverseBindMatrices.Add(mat4.Identity);
            foreach (var vertex in mesh.Vertices)
            {
                mesh.BoneIndices.Add(new ivec4(0));
                mesh.BoneWeights.Add(new vec4(1, 0, 0, 0));
            }
            mesh.Upload();
            var path = StraightPath();
            path.Position = source.Position;
            path.Rotation = new(0, 0, -MathF.PI / 2f);
            viewport.SceneObjects.Add(path);
            mat4 view = mat4.Translate(new vec3(0, 0, -10));
            mat4 projection = mat4.Ortho(-5, 5, -3, 3, 0.1f, 30f);
            var mode = typeof(Viewport).GetNestedType("SceneRenderMode", BindingFlags.NonPublic)!;
            object quality = Enum.Parse(mode, "Rendered");
            object? Call(string name, params object?[] args) =>
                typeof(Viewport).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewport, args);
            uint Field(string name) => (uint)typeof(Viewport).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewport)!;
            using var pick = new Shader(gl);
            pick.CompileShader("pick.vert", "pick.frag");
            using var silhouette = new Shader(gl);
            silhouette.CompileShader("pick.vert", "silhouette.frag");
            using var shadow = new Shader(gl);
            shadow.CompileShader("shadow_depth.vert", "shadow_depth.frag");
            using var pointShadow = new Shader(gl);
            pointShadow.CompileShader("point_shadow_depth.vert", "point_shadow_depth.frag");
            typeof(Viewport).GetField("_pickShader", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewport, pick);
            typeof(Viewport).GetField("_silhouetteShader", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(viewport, silhouette);
            Call("InitPickFramebuffer", size, size);
            Call("InitSilhouetteFbo", size, size);
            float activeOffset = 0f;
            bool activeRadial = false;
            try
            {
                foreach (bool combined in new[] { false, true })
                foreach (var (onPath, offset, implicitPath, radial) in new[]
                    { (false, 0f, false, false), (true, 0f, false, false), (true, 1f, false, false),
                        (true, 1.5f, true, false), (false, 0f, false, true) })
                {
                    source.CombineChildren = combined;
                    source.Visuals.Clear();
                    piece.Visuals.Clear();
                    (combined ? piece : source).AddMesh(mesh);
                    activeOffset = offset;
                    activeRadial = radial;
                    source.Position = radial ? new vec3(1.5f, 0, 0) : offset == 0f ? path.Position : vec3.Zero;
                    source.Modifiers = [new()
                    {
                        Count = 4, Distance = 2,
                        RadialEnabled = radial, RadialAxis = ArrayAxis.Z, RadialRadius = 1.5f,
                        PathObjectId = onPath && !implicitPath ? path.ObjectId : "",
                        Axis = onPath ? ArrayAxis.Y : ArrayAxis.X
                    }];
                    if (offset != 0f)
                    {
                        source.Modifiers.Add(new() { Type = SceneModifierType.FollowPath, PathObjectId = path.ObjectId, PathOffset = offset });
                    }
                    InverseKinematicsSolver.Evaluate(viewport.SceneObjects);
                    Call("ResetModifierEvaluation");
                    var items = new List<(mat4, Mesh, float, bool, bool, bool)>();
                    var noAo = new List<(mat4, Mesh, float, bool, bool, bool)>();
                    var overlays = new List<(mat4, Mesh)>();
                    Call("CollectRenderPairs", viewport.SceneObjects, new vec3(0, 0, 10), quality,
                        Frustum.FromViewProj(projection * view), items, noAo, overlays, null);
                    Equal(4, items.Count + noAo.Count, "Four GPU draw instances");
                    BindAndClear();
                    foreach (var item in items.Concat(noAo)) item.Item2.Render(item.Item1, view, projection);
                    AssertCopies(ReadColor(), "Scene pixels");
                    BindAndClear();
                    gl.UseProgram(pick.ShaderProgram);
                    Call("RenderPickObjects", new[] { source }, view, projection, null, false);
                    AssertCopies(ReadColor(), "Pick pixels");
                    for (int i = 0; i < 4; i++)
                    {
                        byte[] rgb = new byte[4];
                        fixed (byte* p = rgb)
                            gl.ReadPixels(PixelX(i), PixelY(i) + (activeRadial ? 0 : 4), 1, 1, Silk.NET.OpenGL.GLEnum.Rgba, Silk.NET.OpenGL.GLEnum.UnsignedByte, p);
                        Equal((int)MathF.Round(source.PickColor.x * 255), (int)rgb[0], $"Copy {i} selects source ID (radial={radial}, combined={combined})");
                        Equal((int)MathF.Round(source.PickColor.y * 255), (int)rgb[1], $"Copy {i} selects source ID (radial={radial}, combined={combined})");
                        Equal((int)MathF.Round(source.PickColor.z * 255), (int)rgb[2], $"Copy {i} selects source ID (radial={radial}, combined={combined})");
                    }
                    SelectionManager.Instance!.ClearSelection();
                    SelectionManager.Instance.SelectObject(source);
                    Call("RenderSilhouettePassGeneric", Field("_silhouetteFbo"), size, size, view, projection);
                    gl.BindFramebuffer(Silk.NET.OpenGL.GLEnum.Framebuffer, Field("_silhouetteFbo"));
                    gl.ReadBuffer(Silk.NET.OpenGL.GLEnum.ColorAttachment0);
                    AssertCopies(ReadColor(), "Outline pixels");
                    BindAndClear();
                    gl.DrawBuffer(Silk.NET.OpenGL.GLEnum.None);
                    Call("RenderShadowCasters", new[] { source }, projection * view, shadow, quality, null);
                    AssertDepth("Directional shadow");
                    BindAndClear();
                    gl.DrawBuffer(Silk.NET.OpenGL.GLEnum.None);
                    Call("RenderPointShadowCasters", new[] { source }, projection * view, new vec3(0, 0, 10), 30f, pointShadow, quality, null);
                    AssertDepth("Point shadow");
                    var palette = mesh.BoneMatrices ?? throw new InvalidOperationException("Missing skinning palette.");
                    mat4 sourcePalette = source.GetWorldMatrix().Inverse * bone.GetWorldMatrix();
                    Near((sourcePalette * new vec4(0, 0, 0, 1)).xyz,
                        (palette[0] * new vec4(0, 0, 0, 1)).xyz, "Copies retain source-local skinning palette");
                    Equal(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError(), "OpenGL errors");
                }

                if (modelPath != null)
                {
                    var loader = new MineImatorSimplyRemade.core.mdl.mineImator.MineImatorLoader();
                    loader.Initialize(gl);
                    var model = loader.LoadModel(Path.GetFullPath(modelPath))
                        ?? throw new InvalidDataException("Unable to load combination test model.");
                    var character = loader.CreateCharacterFromModel(model)
                        ?? throw new InvalidDataException("Unable to instantiate combination test model.");
                    var nodes = character.GetAllDescendants().Prepend(character).ToArray();
                    try
                    {
                        var skirt = nodes.Single(node => node.Name == "Skirt");
                        var parts = skirt.GetAllDescendants().Prepend(skirt).ToArray();
                        Check(parts.Length > 2, "Model skirt includes nested source parts");
                        var meshes = parts.SelectMany(part => part.Visuals.Where(mesh => !mesh.PickOnly)
                            .Select(mesh => (Part: part, Mesh: mesh, World: part.GetWorldMatrix(),
                                Texture: mesh.TextureId, Uvs: mesh.TexCoords.ToArray()))).ToArray();
                        Check(meshes.Length > 1, "Model skirt has multiple meshes");
                        vec3 min = new(float.MaxValue), max = new(float.MinValue);
                        foreach (var item in meshes)
                        foreach (vec3 vertex in item.Mesh.Vertices)
                        {
                            vec3 p = (item.World * new vec4(vertex, 1)).xyz;
                            min = vec3.Min(min, p);
                            max = vec3.Max(max, p);
                        }
                        vec3 center = (min + max) * 0.5f;
                        float radius = MathF.Max(0.1f, (max - min).Length * 0.65f);
                        var modelView = mat4.Translate(-center + new vec3(0, 0, -radius * 3 - 1));
                        var modelProjection = mat4.Ortho(-radius, radius, -radius, radius, 0.1f, radius * 6 + 10);
                        byte[] RenderModel()
                        {
                            BindAndClear();
                            var evaluation = new ModifierEvaluation([character]);
                            foreach (var item in meshes)
                            foreach (var delta in evaluation.GetDeltas(item.Part))
                                item.Mesh.Render(delta * item.Part.GetWorldMatrix(), modelView, modelProjection);
                            return ReadColor();
                        }
                        byte[] originalPixels = RenderModel();
                        Check(originalPixels.Where((value, index) => index % 4 != 3).Any(value => value != 0),
                            "Model skirt produces visible GPU pixels");
                        skirt.CombineChildren = true;
                        Check(originalPixels.SequenceEqual(RenderModel()), "Runtime combination preserves exact skirt pixels");
                        skirt.InheritModifiers = false;
                        skirt.Modifiers = [new() { Count = 3, Distance = 2 }];
                        skirt.Parent!.Modifiers = [new() { Count = 2, Distance = 5 }];
                        foreach (var part in parts.Skip(1))
                        {
                            part.InheritModifiers = false;
                            part.Modifiers = [new() { Count = 2, Axis = ArrayAxis.Z }];
                        }
                        var evaluation = new ModifierEvaluation([character]);
                        foreach (var item in meshes)
                        {
                            Equal(3, evaluation.GetDeltas(item.Part).Count, "Every skirt piece uses combined stack");
                            Equal(skirt, item.Part.GetViewportSelectionTarget(), "Skirt mesh picks combined owner");
                            Equal(item.World, item.Part.GetWorldMatrix(), "Skirt transforms retained");
                            Equal(item.Texture, item.Mesh.TextureId, "Skirt textures retained");
                            Check(item.Uvs.SequenceEqual(item.Mesh.TexCoords), "Skirt UVs retained");
                        }
                        skirt.CombineChildren = false;
                        foreach (var part in parts.Skip(1))
                            Equal(2, new ModifierEvaluation([character]).GetDeltas(part).Count,
                                "Uncombined skirt restores independent stacks");
                        Console.WriteLine($"PASS Model skirt runtime combination: {parts.Length} parts, {meshes.Length} textured meshes, exact GPU pixel preservation");
                    }
                    finally
                    {
                        foreach (var node in nodes)
                            foreach (var modelMesh in node.Visuals)
                                modelMesh.Dispose();
                    }
                }

                void BindAndClear()
                {
                    gl.BindFramebuffer(Silk.NET.OpenGL.GLEnum.Framebuffer, Field("_pickFbo"));
                    gl.DrawBuffer(Silk.NET.OpenGL.GLEnum.ColorAttachment0);
                    gl.ReadBuffer(Silk.NET.OpenGL.GLEnum.ColorAttachment0);
                    gl.Viewport(0, 0, size, size);
                    gl.Enable(Silk.NET.OpenGL.GLEnum.DepthTest);
                    gl.DepthMask(true);
                    gl.DepthFunc(Silk.NET.OpenGL.GLEnum.Less);
                    gl.Disable(Silk.NET.OpenGL.GLEnum.CullFace);
                    gl.Disable(Silk.NET.OpenGL.GLEnum.Blend);
                    gl.ClearColor(0, 0, 0, 0);
                    gl.Clear(Silk.NET.OpenGL.ClearBufferMask.ColorBufferBit | Silk.NET.OpenGL.ClearBufferMask.DepthBufferBit);
                }
                byte[] ReadColor()
                {
                    byte[] pixels = new byte[size * size * 4];
                    fixed (byte* p = pixels)
                        gl.ReadPixels(0, 0, size, size, Silk.NET.OpenGL.GLEnum.Rgba, Silk.NET.OpenGL.GLEnum.UnsignedByte, p);
                    return pixels;
                }
                int PixelX(int i) => (int)(((activeRadial ? new[] { 1.5f, 0f, -1.5f, 0f }[i]
                    : -3f + activeOffset + 2 * i + 0.125f) / 10f + 0.5f) * size);
                int PixelY(int i) => activeRadial
                    ? (int)((new[] { 0f, 1.5f, 0f, -1.5f }[i] / 6f + 0.5f) * size) : (int)size / 2;
                void AssertCopies(byte[] pixels, string message)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        int occupied = 0;
                        for (int y = PixelY(i) - 12; y < PixelY(i) + 12; y++)
                        for (int x = (int)PixelX(i) - 8; x < (int)PixelX(i) + 8; x++)
                        {
                            int offset = (y * (int)size + x) * 4;
                            if (pixels[offset] != 0 || pixels[offset + 1] != 0 || pixels[offset + 2] != 0) occupied++;
                        }
                        Check(occupied > 16, $"{message}: copy {i} occupies {occupied} pixels");
                    }
                }
                void AssertDepth(string message)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float depth = 1;
                        gl.ReadPixels(PixelX(i), PixelY(i) + (activeRadial ? 0 : 4), 1, 1, Silk.NET.OpenGL.GLEnum.DepthComponent, Silk.NET.OpenGL.GLEnum.Float, &depth);
                        Check(depth < 0.99f, $"{message}: copy {i} writes depth ({depth})");
                    }
                }
            }
            finally
            {
                SelectionManager.Instance?.ClearSelection();
                mesh.Dispose();
                gl.DeleteFramebuffer(Field("_pickFbo"));
                gl.DeleteRenderbuffer(Field("_pickRbo"));
                gl.DeleteTexture(Field("_pickColorTex"));
                gl.DeleteFramebuffer(Field("_silhouetteFbo"));
                gl.DeleteTexture(Field("_silhouetteTex"));
                Mesh.SceneUBO = null;
            }
        }
        finally { glContext!.Dispose(); }
    }
}
