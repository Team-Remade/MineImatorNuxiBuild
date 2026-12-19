using System.Reflection;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static mat4 BendIkMatrix(vec3 degrees)
    {
        const float radians = MathF.PI / 180f;
        return mat4.RotateY(degrees.y * radians) * mat4.RotateX(degrees.x * radians) *
            mat4.RotateZ(degrees.z * radians);
    }

    private static mat4 BendIkExtractRotation(mat4 world) => (mat4)(typeof(CopyConstraintSolver)
        .GetMethod("Rotation", BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new MissingMethodException("CopyConstraintSolver.Rotation")).Invoke(null, [world])!;

    private static float BendIkScore(mat4 bend, mat4 desired)
    {
        mat4 difference = bend.Transposed * desired;
        return difference.m00 + difference.m11 + difference.m22;
    }

    private static void BendIkSetTargetRotation(SceneObject target, mat4 rotation) =>
        target.SetLocalRotation(MineImatorLoader.MatrixToEulerRzRyRx(rotation));

    private static void BendIkRotations(Fixture f)
    {
        var parent = Node("scaled bend IK parent");
        parent.SetLocalRotation(new vec3(0.31f, -0.42f, 0.27f));
        parent.SetLocalScale(new vec3(2f, 0.6f, 1.4f));
        var owner = BendBone("multi-axis bend IK owner", vec3.Zero);
        owner.SetLocalRotation(new vec3(-0.2f, 0.37f, 0.14f));
        owner.SetLocalScale(new vec3(0.8f, 1.7f, 1.2f));
        parent.AddChild(owner);
        var target = Node("bend IK rotation target");
        owner.CopyConstraints.Add(new CopyConstraint
        {
            Type = CopyConstraintType.BendIk, TargetObjectId = target.ObjectId, UseBendAxisMask = true
        });
        var random = new Random(6014);
        for (int sample = 0; sample < 24; sample++)
        {
            vec3 authoredTarget = new(
                94f + random.Next(0, 76), random.Next(-75, 76), random.Next(-75, 76));
            mat4 ownerRotation = BendIkExtractRotation(owner.GetWorldMatrixNoPivot());
            BendIkSetTargetRotation(target, ownerRotation * BendIkMatrix(authoredTarget));
            InverseKinematicsSolver.Evaluate([owner, target, parent]);

            mat4 currentOwnerRotation = BendIkExtractRotation(owner.GetWorldMatrixNoPivot());
            mat4 desired = currentOwnerRotation.Transposed * BendIkExtractRotation(target.GetWorldMatrixNoPivot());
            Check(BendIkScore(BendIkMatrix(EvaluatedBend(owner)), desired) > 2.998f,
                $"All bend axes must reproduce target rotation {authoredTarget}");
            Equal(vec3.Zero, owner.BendParameters!.Value.Angle, "Bend IK must not mutate authored angles");
            InverseKinematicsSolver.Evaluate([owner, target, parent]);
            Near(3f, BendIkScore(BendIkMatrix(EvaluatedBend(owner)), desired), "Repeated bend IK evaluation must be stable");
        }
        foreach (float x in new[] { -90f, 90f })
        {
            vec3 gimbalTarget = new(x, 53f, -28f);
            mat4 ownerRotation = BendIkExtractRotation(owner.GetWorldMatrixNoPivot());
            BendIkSetTargetRotation(target, ownerRotation * BendIkMatrix(gimbalTarget));
            InverseKinematicsSolver.Evaluate([owner, target, parent]);
            mat4 desired = BendIkExtractRotation(owner.GetWorldMatrixNoPivot()).Transposed *
                BendIkExtractRotation(target.GetWorldMatrixNoPivot());
            Check(BendIkScore(BendIkMatrix(EvaluatedBend(owner)), desired) > 2.998f,
                $"Bend IK must remain stable at the X gimbal boundary {x}");
        }
    }

    private static void BendIkAxisSubsets(Fixture f)
    {
        var random = new Random(3245);
        foreach (int mask in new[] { 1, 2, 4, 3, 5, 6 })
        for (int sample = 0; sample < 4; sample++)
        {
            var owner = BendBone($"bend IK subset {mask}", vec3.Zero);
            var parameters = owner.BendParameters!.Value;
            parameters.AxisX = (mask & 1) != 0;
            parameters.AxisY = (mask & 2) != 0;
            parameters.AxisZ = (mask & 4) != 0;
            owner.SetBendParameters(parameters, 1f);
            var target = Node("subset target");
            vec3 targetAngles = mask == 1 && sample == 0 ? new vec3(127f, 0f, 0f) : new vec3(
                random.Next(-175, 176), random.Next(-175, 176), random.Next(-175, 176));
            BendIkSetTargetRotation(target, BendIkMatrix(targetAngles));
            owner.CopyConstraints.Add(new CopyConstraint
            {
                Type = CopyConstraintType.BendIk, TargetObjectId = target.ObjectId,
                UseBendAxisMask = true,
                AxisX = (mask & 1) != 0, AxisY = (mask & 2) != 0, AxisZ = (mask & 4) != 0
            });

            InverseKinematicsSolver.Evaluate([owner, target]);
            vec3 solved = EvaluatedBend(owner);
            mat4 desired = BendIkExtractRotation(target.GetWorldMatrixNoPivot());
            float actualScore = BendIkScore(BendIkMatrix(solved), desired);
            float[] XValues() => (mask & 1) != 0 ? Enumerable.Range(0, 73).Select(i => -180f + i * 5f).ToArray() : [0f];
            float[] YValues() => (mask & 2) != 0 ? Enumerable.Range(0, 73).Select(i => -180f + i * 5f).ToArray() : [0f];
            float[] ZValues() => (mask & 4) != 0 ? Enumerable.Range(0, 73).Select(i => -180f + i * 5f).ToArray() : [0f];
            float bruteForce = float.NegativeInfinity;
            foreach (float x in XValues())
                foreach (float y in YValues())
                    foreach (float z in ZValues())
                        bruteForce = MathF.Max(bruteForce, BendIkScore(BendIkMatrix(new vec3(x, y, z)), desired));
            Check(actualScore + 0.002f >= bruteForce,
                $"Mask {mask} result {actualScore} must match or beat the discrete brute-force fit {bruteForce}");
            for (int axis = 0; axis < 3; axis++)
                if ((mask & (1 << axis)) == 0)
                    Near(0f, solved[axis], $"Unsupported bend axis {axis} stays fixed");
        }
    }

    private static void BendIkBlendLimits(Fixture f)
    {
        var owner = BendBone("inverted limited bend IK", new vec3(-10f, 0f, 0f));
        var parameters = owner.BendParameters!.Value;
        parameters.AxisY = false;
        parameters.AxisZ = false;
        parameters.InvertX = true;
        parameters.DirectionMin = new vec3(-20f, -180f, -180f);
        parameters.DirectionMax = new vec3(35f, 180f, 180f);
        owner.SetBendParameters(parameters, 1f);
        var target = Node("limited bend target");
        BendIkSetTargetRotation(target, BendIkMatrix(new vec3(120f, 0f, 0f)));
        var constraint = new CopyConstraint
        {
            Type = CopyConstraintType.BendIk, TargetObjectId = target.ObjectId,
            UseBendAxisMask = true, AxisX = true, AxisY = true, AxisZ = true
        };
        owner.CopyConstraints.Add(constraint);

        InverseKinematicsSolver.Evaluate([owner, target]);
        Near(new vec3(-20f, 0f, 0f), EvaluatedBend(owner), "Limited X solution is editable and respects absent axes");
        Near(20f, owner.GetEffectiveBendParameters()!.Value.Angle.x, "Inverted axis stores the solved bend with opposite sign");
        mat4 desired = BendIkMatrix(new vec3(120f, 0f, 0f));
        vec3 actualStored = MiBoneSceneObject.EditableToStored(EvaluatedBend(owner), parameters);
        float actualScore = BendIkScore(BendIkMatrix(actualStored), desired);
        Near(BendIkScore(BendIkMatrix(new vec3(20f, 0f, 0f)), desired), actualScore,
            "Inverted limited solve scores the rendered bend matrix, not editable signs");
        Equal(parameters.Angle, owner.BendParameters!.Value.Angle, "Bend IK leaves authored stored angles unchanged");

        constraint.Blend = 0.5f;
        for (int sample = 0; sample < 6; sample++)
        {
            InverseKinematicsSolver.Evaluate([owner, target]);
            Near(-5f, EvaluatedBend(owner).x, "Influence blends from authored editable bend without drift");
            Equal(parameters.Angle, owner.BendParameters!.Value.Angle, "Partial influence does not author bend angles");
        }
        constraint.Blend = 0f;
        InverseKinematicsSolver.Evaluate([owner, target]);
        Near(10f, EvaluatedBend(owner).x, "Zero influence restores authored editable bend");
        constraint.Blend = 1f;
        constraint.AxisX = false;
        InverseKinematicsSolver.Evaluate([owner, target]);
        Near(10f, EvaluatedBend(owner).x, "Disabled constraint axis stays at authored angle");

        var editable = MiBoneSceneObject.StoredToEditable(new vec3(-25f, 8f, -3f), parameters);
        Near(new vec3(25f, 8f, -3f), editable, "Stored-to-editable inversion is shared with the solver");
        Near(new vec3(-25f, 8f, -3f), MiBoneSceneObject.EditableToStored(editable, parameters),
            "Editable-to-stored inversion is reversible");
    }

    private static void BendIkLifecycleDependencies(Fixture f)
    {
        var owner = BendBone("reset bend IK owner", new vec3(8f, 12f, -16f));
        var target = Node("bend IK target");
        target.SetLocalRotation(new vec3(0.8f, -0.4f, 0.25f));
        var constraint = new CopyConstraint { Type = CopyConstraintType.BendIk, TargetObjectId = target.ObjectId };
        constraint.Offset = new vec3(12f, -7f, 3f);
        owner.CopyConstraints.Add(constraint);
        CopyConstraintSolver.CaptureOffset(owner, constraint, target);
        Equal(new vec3(12f, -7f, 3f), constraint.Offset, "Bend IK target capture does not author an offset");
        InverseKinematicsSolver.Evaluate([target, owner]);
        Check(BendIkScore(BendIkMatrix(EvaluatedBend(owner)), BendIkExtractRotation(target.GetWorldMatrixNoPivot())) > 2.99f,
            "Active Bend IK aims at the target rotation");

        foreach (string reason in new[] { "disabled", "missing target", "zero influence" })
        {
            constraint.Enabled = true;
            constraint.TargetObjectId = target.ObjectId;
            constraint.Blend = 1f;
            if (reason == "disabled") constraint.Enabled = false;
            if (reason == "missing target") constraint.TargetObjectId = "missing-bend-ik-target";
            if (reason == "zero influence") constraint.Blend = 0f;
            InverseKinematicsSolver.Evaluate([target, owner]);
            Near(new vec3(8f, 12f, -16f), EvaluatedBend(owner), $"Bend IK {reason} resets evaluated bend");
        }

        var first = BendBone("first cyclic bend IK", new vec3(1f, 2f, 3f));
        var second = BendBone("second cyclic bend IK", new vec3(4f, 5f, 6f));
        first.CopyConstraints.Add(new CopyConstraint { Type = CopyConstraintType.BendIk, TargetObjectId = second.ObjectId });
        second.CopyConstraints.Add(new CopyConstraint { Type = CopyConstraintType.BendIk, TargetObjectId = first.ObjectId });
        InverseKinematicsSolver.Evaluate([first, second]);
        Near(new vec3(1f, 2f, 3f), EvaluatedBend(first), "Bend IK cycles skip the first owner");
        Near(new vec3(4f, 5f, 6f), EvaluatedBend(second), "Bend IK cycles skip the second owner");

        var driver = Node("copy-rotation driver for bend IK");
        driver.SetLocalRotation(new vec3(0.7f, 0.2f, -0.3f));
        var intermediate = Node("copy-rotation bend IK target");
        intermediate.CopyConstraints.Add(new CopyConstraint
        {
            Type = CopyConstraintType.Rotation, TargetObjectId = driver.ObjectId
        });
        var dependent = BendBone("dependency bend IK owner", vec3.Zero);
        dependent.CopyConstraints.Add(new CopyConstraint
        {
            Type = CopyConstraintType.BendIk, TargetObjectId = intermediate.ObjectId
        });
        InverseKinematicsSolver.Evaluate([dependent, intermediate, driver]);
        Check(BendIkScore(BendIkMatrix(EvaluatedBend(dependent)),
            BendIkExtractRotation(intermediate.GetWorldMatrixNoPivot())) > 2.998f,
            "Bend IK reads a target after its Copy Rotation job");
        driver.SetLocalRotation(new vec3(-0.4f, 0.3f, 0.9f));
        InverseKinematicsSolver.Evaluate([dependent, intermediate, driver]);
        Check(BendIkScore(BendIkMatrix(EvaluatedBend(dependent)),
            BendIkExtractRotation(intermediate.GetWorldMatrixNoPivot())) > 2.998f,
            "Bend IK dependency updates when the upstream target changes");

        var ownerDriver = Node("copy-rotation owner driver");
        ownerDriver.SetLocalRotation(new vec3(0.3f, -0.5f, 0.6f));
        var stackTarget = Node("owner stack bend IK target");
        var stackOwner = BendBone("stacked bend IK owner", vec3.Zero);
        stackOwner.CopyConstraints.Add(new CopyConstraint
        {
            Type = CopyConstraintType.Rotation, TargetObjectId = ownerDriver.ObjectId
        });
        stackOwner.CopyConstraints.Add(new CopyConstraint
        {
            Type = CopyConstraintType.BendIk, TargetObjectId = stackTarget.ObjectId
        });
        BendIkSetTargetRotation(stackTarget, BendIkExtractRotation(ownerDriver.GetWorldMatrixNoPivot()) *
            BendIkMatrix(new vec3(-127f, 38f, 51f)));
        InverseKinematicsSolver.Evaluate([stackOwner, stackTarget, ownerDriver]);
        mat4 stackDesired = BendIkExtractRotation(stackOwner.GetWorldMatrixNoPivot()).Transposed *
            BendIkExtractRotation(stackTarget.GetWorldMatrixNoPivot());
        Check(BendIkScore(BendIkMatrix(EvaluatedBend(stackOwner)), stackDesired) > 2.998f,
            "Bend IK solves relative to the owner's already-evaluated Copy Rotation stack");
    }

    private static void BendIkPersistenceTimeline(Fixture f)
    {
        Equal(6, (int)CopyConstraintType.BendIk, "Bend IK is appended without changing saved enum values");
        var root = Node("bend IK persistence root");
        var target = Node("persistent bend IK target");
        var owner = BendBone("persistent bend IK owner", new vec3(2f, 3f, 4f));
        root.AddChild(target);
        root.AddChild(owner);
        var constraint = new CopyConstraint
        {
            Type = CopyConstraintType.BendIk, TargetObjectId = target.ObjectId,
            UseBendAxisMask = true, AxisX = true, AxisY = false, AxisZ = true, Blend = 0.45f
        };
        owner.CopyConstraints.Add(constraint);
        var (manifest, _) = f.Roundtrip(root);
        var savedOwner = manifest.Root.Children.Single(entry => entry.ObjectId == owner.ObjectId);
        var saved = savedOwner.CopyConstraints!.Single();
        Equal(CopyConstraintType.BendIk, saved.Type, "Bend IK enum persists in the object archive");
        Equal(target.ObjectId, saved.TargetObjectId, "Bend IK target persists");
        Check(saved.UseBendAxisMask && saved.AxisX && !saved.AxisY && saved.AxisZ, "Bend IK axis mask persists");
        Near(0.45f, saved.Blend, "Bend IK influence persists");
        var apply = typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!;
        var restored = BendBone("restored bend IK owner", vec3.Zero);
        apply.Invoke(null, [restored, savedOwner, null]);
        Equal(constraint.Type, restored.CopyConstraints.Single().Type, "Bend IK restores from its archive entry");
        Equal(constraint.TargetObjectId, restored.CopyConstraints.Single().TargetObjectId, "Restored Bend IK reference");
        Equal(constraint.AxisY, restored.CopyConstraints.Single().AxisY, "Restored Bend IK mask");
        Near(constraint.Blend, restored.CopyConstraints.Single().Blend, "Restored Bend IK influence");
        var clone = constraint.Clone();
        Equal(constraint.Type, clone.Type, "Bend IK clone type");
        Equal(constraint.TargetObjectId, clone.TargetObjectId, "Bend IK clone reference");
        Check(clone.UseBendAxisMask && clone.AxisX && !clone.AxisY && clone.AxisZ, "Bend IK clone mask");

        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { owner }])!;
        ulong originalHash = Hash();
        var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(owner);
        constraint.AxisX = false;
        Check(Hash() != originalHash, "Bend IK axis mask contributes to dirty detection");
        apply.Invoke(null, [owner, snapshot, null]);
        Equal(originalHash, Hash(), "Undo snapshot restores Bend IK fingerprint");

        var timeline = new Timeline();
        var get = typeof(Timeline).GetMethod("GetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var set = typeof(Timeline).GetMethod("SetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var discover = typeof(Timeline).GetMethod("GetKeyframePropertyPaths", BindingFlags.Static | BindingFlags.NonPublic)!;
        var interpolate = typeof(Timeline).GetMethod("InterpolateKeyframes", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var paths = ((IEnumerable<string>)discover.Invoke(null, [owner])!).Where(path => path.StartsWith("copy_constraint.", StringComparison.Ordinal))
            .ToHashSet();
        Check(paths.SetEquals(new[] { "enabled", "target", "axis.x", "axis.y", "axis.z", "blend" }
            .Select(channel => "copy_constraint.0." + channel)), "Bend IK exposes only its supported timeline channels");
        const string targetPath = "copy_constraint.0.target";
        set.Invoke(timeline, [owner, targetPath, target.ObjectId]);
        Equal(target.ObjectId, (string)get.Invoke(timeline, [owner, targetPath])!, "Timeline reads and writes Bend IK target IDs");
        var targetKeys = new List<TimelineKeyframe>
        {
            new() { Frame = 0, Value = target.ObjectId }, new() { Frame = 10, Value = "" }
        };
        Equal(target.ObjectId, (string)interpolate.Invoke(timeline, [targetKeys, targetPath, 5])!,
            "Target reference interpolates discretely before its null key");
        Equal("", (string)interpolate.Invoke(timeline, [targetKeys, targetPath, 10])!,
            "Target reference reaches its null key at its frame");
        set.Invoke(timeline, [owner, "copy_constraint.0.axis.y", 1f]);
        Near(1f, Convert.ToSingle(get.Invoke(timeline, [owner, "copy_constraint.0.axis.y"])),
            "Timeline reads and writes Bend IK axis toggles");

        var panel = new PropertiesPanel { Timeline = timeline };
        const BindingFlags panelFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PropertiesPanel).GetField("_currentObject", panelFlags)!.SetValue(panel, owner);
        var readContext = typeof(PropertiesPanel).GetMethod("GetContextPropertyValue", panelFlags)!;
        Near(100f, Convert.ToSingle(readContext.Invoke(panel, ["copy_constraint.0.blend", true])),
            "Bend IK reset influence uses percentage units");
        Near(1f, Convert.ToSingle(readContext.Invoke(panel, ["copy_constraint.0.axis.x", true])),
            "Bend IK reset enables supported axes");
    }

    private static void MiImportBendIk(Fixture f)
    {
        var document = MiDocument("""
            {"timelines":[{"id":"body","type":"body","name":"Bend IK body",
              "default_values":{"BEND_IK_TARGET":"target","BEND_IK_INFLUENCE":0.65},
              "keyframes":{"5":{"BEND_IK_TARGET":"target"},"10":{"BEND_IK_TARGET":null,"BEND_IK_INFLUENCE":0.25},"15":{"BEND_IK_TARGET":"other"}}}]}
            """);
        var timelineSource = document.Timelines.Single();
        var owner = BendBone("imported Bend IK owner", vec3.Zero);
        var target = Node("imported target");
        var other = Node("other imported target");
        var ids = new Dictionary<string, SceneObject>
        {
            ["target"] = target, ["other"] = other
        };
        var warnings = new List<string>();
        MiObjectFeatureMapper.ApplyNativeChannels(owner, timelineSource, null,
            new Dictionary<string, MiResource>(), null, ids, warnings.Add);
        var imported = owner.CopyConstraints.Single();
        Equal(CopyConstraintType.BendIk, imported.Type, "MI channels create a Bend IK constraint");
        Equal(target.ObjectId, imported.TargetObjectId, "MI target ID remaps to the imported scene object");
        Near(0.65f, imported.Blend, "MI default influence is imported");
        Check(imported.UseBendAxisMask && imported.AxisX && imported.AxisY && imported.AxisZ,
            "MI Bend IK enables the body's supported axes by default");
        var targetKeys = owner.Keyframes["copy_constraint.0.target"];
        Equal("instant", targetKeys[0].InterpolationType, "MI Bend IK target keys are discrete");
        var timeline = new Timeline();
        Equal("", MiInterpolate(timeline, owner, "copy_constraint.0.target", 10), "MI keyframed null clears the target");
        Equal(other.ObjectId, MiInterpolate(timeline, owner, "copy_constraint.0.target", 15), "MI target reference animates");
        Near(0.25f, Convert.ToSingle(MiInterpolate(timeline, owner, "copy_constraint.0.blend", 10)),
            "MI Bend IK influence animates");
        Check(warnings.Count(message => message.Contains("blends the solved rotation", StringComparison.Ordinal)) == 1,
            "MI import reports the influence behavior difference once");

        warnings.Clear();
        var unsupported = Node("non-bendable MI object");
        MiObjectFeatureMapper.ApplyNativeChannels(unsupported, timelineSource, null,
            new Dictionary<string, MiResource>(), null, ids, warnings.Add);
        Check(unsupported.CopyConstraints.Count == 0 && warnings.Any(message => message.Contains("only supported on bendable body parts", StringComparison.Ordinal)),
            "MI Bend IK on a non-bendable object warns without creating a constraint");
    }
}