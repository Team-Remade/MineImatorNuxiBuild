using System.Numerics;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport
{
    private RigidBodyBakeJob? _rigidBodyBakeJob;
    private string? _rigidBodyBakeError;
    private bool _showRigidBodyBakePopup;
    public bool IsRigidBodyBaking => (MainViewport ?? this)._rigidBodyBakeJob != null;
    public bool IsPhysicsBaking => IsRigidBodyBaking || IsClothBaking || IsWiggleBaking;
    public int RigidBodyBakeCompletedFrames { get; private set; }
    public int RigidBodyBakeTotalFrames { get; private set; }
    public string? RigidBodyError { get; private set; }

    private sealed record RigidBodyFrameSample(int Frame, mat4[] Worlds, bool[] Animated, RigidBodySource[]? Sources,
        mat4[] FluidWorlds, IReadOnlyList<ClothTriangle>?[] FluidColliders);

    private sealed record PhysicsBody(SceneObject Object, SceneObject ModifierOwner, string ModifierId,
        RigidBodySettings Settings, string? BoneKey = null, int BendHalf = -1, int BendOwner = -1);

    private sealed class RigidBodyBakeJob : IDisposable
    {
        public required SceneObject[] Objects { get; init; }
        public required PhysicsBody[] Bodies { get; init; }
        public required RagdollJoint[] Joints { get; init; }
        public required FluidSceneObject[] Fluids { get; init; }
        public required RigidBodyFluid[] FluidStates { get; init; }
        public required RigidBodyFluid[] CoupledFluids { get; init; }
        public required RigidBodyWorldSettings World { get; init; }
        public required HashSet<Mesh> BodyMeshes { get; init; }
        public required float Framerate { get; init; }
        public required int StartFrame { get; init; }
        public required int EndFrame { get; init; }
        public required int TimelineEnd { get; init; }
        public required float[]?[][] BodyFrames { get; init; }
        public required float[]?[] InitialBends { get; init; }
        public required float[][]?[] BendFrames { get; init; }
        public required BendParams?[] BendParameters { get; init; }
        public required float[][][] FluidFrames { get; init; }
        public WiggleSamplingState WiggleSampler { get; } = new();
        public Timeline? Timeline { get; init; }
        public int Frame { get; set; }
        public bool Cancelled { get; set; }
        public Task? Work { get; set; }
        private RigidBodySimulation? _simulation;

        public void Solve(RigidBodyFrameSample sample)
        {
            if (_simulation == null)
                _simulation = new RigidBodySimulation(sample.Sources ??
                    throw new InvalidOperationException("The first rigid body frame must capture collision sources."), World, Joints);
            else
            {
                var targets = new RigidBodyTarget[Bodies.Length];
                for (int i = 0; i < targets.Length; i++)
                {
                    // Frame `StartFrame` is the initial state; dynamics run on the frames after it.
                    bool dynamic = Bodies[i].Settings.Type == RigidBodyType.Active && !sample.Animated[i];
                    targets[i] = new RigidBodyTarget(sample.Worlds[i], dynamic);
                }
                for (int f = 0; f < FluidStates.Length; f++)
                {
                    FluidStates[f].World = sample.FluidWorlds[f];
                    FluidStates[f].SceneColliders = sample.FluidColliders[f];
                }
                int elapsed = sample.Frame - StartFrame;
                _simulation.Step(1f / Framerate, targets, CoupledFluids, (elapsed - 1) / Framerate);
                foreach (var fluid in FluidStates)
                    if (!fluid.Settings.RigidBodyInteraction)
                        fluid.Simulation.SimulateToTime(elapsed / Framerate, fluid.SceneColliders);
            }
            int index = sample.Frame - StartFrame;
            for (int i = 0; i < Bodies.Length; i++)
                if (BodyFrames[i] is { } frames)
                {
                    mat4 world = _simulation.GetWorld(i);
                    frames[index] = WiggleBake.Values(world);
                    if (BendFrames[i] is { } bends && BendParameters[i] is { } bp)
                    {
                        var previous = index == 0 ? InitialBends[i]! : bends[index - 1];
                        vec3 angle = new(previous[0], previous[1], previous[2]);
                        if (index > 0)
                        {
                            mat4 relative = CopyConstraintSolver.Rotation(world.Inverse * _simulation.GetWorld(Bodies[i].BendHalf));
                            angle = BendIkSolver.SolveRotation(bp, angle, relative, [bp.AxisX, bp.AxisY, bp.AxisZ]);
                        }
                        bends[index] = [angle.x, angle.y, angle.z];
                    }
                }
            for (int f = 0; f < FluidStates.Length; f++)
            {
                var particles = FluidStates[f].Simulation.Particles;
                var data = new float[particles.Count * 3];
                for (int p = 0; p < particles.Count; p++)
                {
                    vec3 position = particles[p].Position;
                    if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z))
                        throw new InvalidDataException($"{Fluids[f].Name}: fluid simulation became nonfinite.");
                    data[p * 3] = position.x; data[p * 3 + 1] = position.y; data[p * 3 + 2] = position.z;
                }
                FluidFrames[f][sample.Frame - StartFrame] = data;
            }
        }

        public void Dispose() => _simulation?.Dispose();
    }

    public static string? RigidBodyUnsupportedReason(SceneObject obj) =>
        obj is CameraSceneObject or LightSceneObject or PathSceneObject or PathPointSceneObject or
            ParticleSpawnerSceneObject or ProceduralEffectSceneObject or FluidSceneObject
            ? Localization.T("text.rigid_body.unsupported_object") : null;

    /// <summary>Meshes forming a body's collision shape: its own and, optionally, children without their own body.</summary>
    private IEnumerable<(SceneObject Owner, Mesh Mesh)> RigidBodyMeshes(SceneObject body, RigidBodySettings settings,
        HashSet<SceneObject> bodies, bool ragdoll)
    {
        var pending = new Stack<SceneObject>();
        pending.Push(body);
        while (pending.TryPop(out var node))
        {
            if (node != body && (bodies.Contains(node) || ragdoll && node is BoneSceneObject { ExcludeFromRagdoll: true })) continue;
            if (IsObjectVisible(node) && RigidBodyUnsupportedReason(node) == null)
                foreach (var mesh in node.Visuals)
                    if (!mesh.PickOnly && !mesh.DepthTestDisabled && mesh.Vertices.Count > 0)
                        yield return (node, mesh);
            if (!settings.IncludeChildren) yield break;
            for (int i = node.Children.Count - 1; i >= 0; i--) pending.Push(node.Children[i]);
        }
    }

    private RigidBodySource CaptureRigidBodySource(SceneObject body, RigidBodySettings settings, mat4 world,
        HashSet<SceneObject> bodies, Dictionary<SceneObject, Dictionary<string, BoneSceneObject>> rootBones,
        bool ragdoll)
    {
        var points = new List<vec3>();
        var triangles = new List<int>();
        foreach (var (owner, mesh) in RigidBodyMeshes(body, settings, bodies, ragdoll))
        {
            if (ragdoll && mesh.IsSkinned) continue;
            mat4 source = owner.GetWorldMatrix();
            var vertices = ColliderVertices(owner, mesh, source, rootBones);
            int offset = points.Count;
            foreach (var vertex in vertices) points.Add((source * new vec4(vertex, 1)).xyz);
            int count = mesh.Indices is { Length: > 0 } ? mesh.Indices.Length - mesh.Indices.Length % 3 : vertices.Count - vertices.Count % 3;
            for (int i = 0; i < count; i++)
            {
                int index = mesh.Indices is { Length: > 0 } ? checked((int)mesh.Indices[i]) : i;
                if ((uint)index >= vertices.Count) throw new InvalidDataException($"{owner.Name}: invalid collision mesh index.");
                triangles.Add(offset + index);
            }
            if (points.Count > RigidBodySimulation.MaxSourcePoints)
                throw new InvalidDataException($"{body.Name}: rigid body collision geometry exceeds {RigidBodySimulation.MaxSourcePoints} vertices.");
        }
        if (points.Count == 0 && ragdoll && body is BoneSceneObject bone)
        {
            // A skin-only rig still needs collision proxies around the bone's link.
            vec3 tip = bone.EndOffset ??
                bone.Children.OfType<BoneSceneObject>().FirstOrDefault(child => !child.ExcludeFromRagdoll)?.Position ?? vec3.Zero;
            float radius = Math.Clamp(tip.Length * 0.18f, 0.025f, 0.25f);
            for (int axis = 0; axis < 8; axis++)
            {
                vec3 corner = new((axis & 1) == 0 ? -radius : radius, (axis & 2) == 0 ? -radius : radius,
                    (axis & 4) == 0 ? -radius : radius);
                points.Add((world * new vec4(corner, 1)).xyz);
                points.Add((world * new vec4(tip + corner, 1)).xyz);
            }
        }
        if (points.Count == 0) throw new InvalidDataException($"{body.Name}: {Localization.T("text.rigid_body.no_mesh")}");
        return new RigidBodySource(body.ObjectId, settings, world, points.ToArray(), triangles.ToArray());
    }

    private static bool HasMovingBend(BendParams bend) =>
        bend.AxisX && bend.DirectionMin.x != bend.DirectionMax.x ||
        bend.AxisY && bend.DirectionMin.y != bend.DirectionMax.y ||
        bend.AxisZ && bend.DirectionMin.z != bend.DirectionMax.z;

    private static (RigidBodySource Base, RigidBodySource Tip, RagdollBendJoint Joint) CaptureRagdollBend(
        MiBoneSceneObject bone, RigidBodySettings settings, mat4 world, BendParams bend, vec3 angle)
    {
        vec3 pivot = BendHelper.GetBendPivot(bend, vec3.Zero);
        vec3 stored = MiBoneSceneObject.EditableToStored(angle, bend);
        mat4 tipWorld = world * BendHelper.GetPartBendMatrix(bend, stored);
        const float radians = MathF.PI / 180f;
        vec3 a = MiBoneSceneObject.EditableToStored(bend.DirectionMin, bend);
        vec3 b = MiBoneSceneObject.EditableToStored(bend.DirectionMax, bend);
        vec3 min = vec3.Zero, max = vec3.Zero;
        bool[] enabled = [bend.AxisX, bend.AxisY, bend.AxisZ];
        for (int i = 0; i < 3; i++)
        {
            if (!enabled[i] || a[i] == b[i]) continue;
            if (!float.IsFinite(a[i]) || !float.IsFinite(b[i]) || !float.IsFinite(stored[i]))
                throw new InvalidDataException($"{bone.Name}: nonfinite ragdoll bend limits or start pose.");
            min[i] = Math.Clamp((MathF.Min(a[i], b[i]) - stored[i]) * radians, -MathF.PI, 0f);
            max[i] = Math.Clamp((MathF.Max(a[i], b[i]) - stored[i]) * radians, 0f, MathF.PI);
        }

        int axis = bend.Part is BendPart.Right or BendPart.Left ? 0 :
            bend.Part is BendPart.Upper or BendPart.Lower ? 1 : 2;
        float side = bend.Part is BendPart.Left or BendPart.Lower or BendPart.Back ? -1f : 1f;
        vec3 direction = vec3.Zero;
        direction[axis] = side;
        float length = bend.EndOffset is { } end && end > 0f ? end / 16f :
            MathF.Max(0.1f, MathF.Abs((bone.EndOffset ?? pivot)[axis] - pivot[axis]));
        float radius = Math.Clamp(length * 0.18f, 0.025f, 0.25f);
        vec3 low = new(float.PositiveInfinity), high = new(float.NegativeInfinity);
        // GPU-bent meshes retain their rest vertices; CPU-deformed meshes use link proxies.
        foreach (var mesh in bone.Visuals)
        {
            if (mesh.IsSkinned || mesh.PickOnly || mesh.DepthTestDisabled ||
                (mesh.GpuBend == null && stored != vec3.Zero)) continue;
            foreach (var p in mesh.Vertices)
                for (int i = 0; i < 3; i++)
                {
                    low[i] = MathF.Min(low[i], p[i]);
                    high[i] = MathF.Max(high[i], p[i]);
                }
        }

        RigidBodySource Half(bool moving)
        {
            vec3 start = pivot, end = moving ? pivot + length * direction : vec3.Zero;
            vec3 lo = low, hi = high;
            if ((side > 0) == moving) lo[axis] = MathF.Max(lo[axis], pivot[axis]);
            else hi[axis] = MathF.Min(hi[axis], pivot[axis]);
            if (hi[axis] <= lo[axis])
                for (int i = 0; i < 3; i++)
                {
                    lo[i] = MathF.Min(start[i], end[i]) - (i == axis ? 0f : radius);
                    hi[i] = MathF.Max(start[i], end[i]) + (i == axis ? 0f : radius);
                }
            mat4 frame = moving ? tipWorld : world;
            var points = new vec3[8];
            for (int n = 0; n < points.Length; n++)
            {
                vec3 p = new((n & 1) == 0 ? lo.x : hi.x, (n & 2) == 0 ? lo.y : hi.y, (n & 4) == 0 ? lo.z : hi.z);
                points[n] = (frame * new vec4(moving ? p - pivot : p, 1)).xyz;
            }
            return new(moving ? $"{bone.ObjectId}:bend" : bone.ObjectId, settings, frame, points, []);
        }

        mat4 reference = CopyConstraintSolver.Rotation(world);
        int active = (min.x < max.x ? 1 : 0) + (min.y < max.y ? 1 : 0) + (min.z < max.z ? 1 : 0);
        if (active == 1 && min.y == max.y)
        {
            reference *= mat4.RotateY(stored.y * radians);
            if (min.z < max.z) reference *= mat4.RotateX(stored.x * radians);
        }
        return (Half(false), Half(true), new(reference, min, max));
    }

    public bool BakeRigidBodies()
    {
        var owner = MainViewport ?? this;
        if (owner != this) return owner.BakeRigidBodies();
        if (IsPhysicsBaking) throw new InvalidOperationException("Finish or cancel the current physics bake first.");
        _showRigidBodyBakePopup = true;
        RigidBodyBakeCompletedFrames = RigidBodyBakeTotalFrames = 0;
        var timeline = Timeline.Instance;
        if (timeline?.IsPlaying == true) timeline.TogglePlayPause();
        try
        {
            var world = RigidBodyEvaluation.World;
            world.Validate();
            var objects = EnumerateClothObjects(SceneObjects).ToArray();
            var bodies = new List<PhysicsBody>();
            var joints = new List<RagdollJoint>();
            foreach (var body in objects)
            {
                if (RigidBodyEvaluation.ActiveModifier(body) is not { } modifier) continue;
                if (RigidBodyUnsupportedReason(body) is { } reason) throw new InvalidDataException($"{body.Name}: {reason}");
                if (body.Modifiers.Count(m => m.Type == SceneModifierType.RigidBody && m.Enabled) != 1)
                    throw new InvalidDataException($"{body.Name}: only one enabled rigid body modifier is supported per object.");
                bodies.Add(new(body, body, modifier.Id, modifier.Validated().RigidBody));
            }
            foreach (var model in objects)
            {
                if (RigidBodyEvaluation.ActiveRagdoll(model) is not { } modifier) continue;
                if (!RigidBodyEvaluation.IsRagdollModel(model) ||
                    model.Modifiers.Count(m => m.Type == SceneModifierType.Ragdoll && m.Enabled) != 1)
                    throw new InvalidDataException($"{model.Name}: {Localization.T("text.ragdoll.no_bones")}");
                var bones = RigidBodyEvaluation.RagdollBones(model).ToArray();
                if (bones.Length < 2)
                    throw new InvalidDataException($"{model.Name}: {Localization.T("text.ragdoll.not_enough_included_bones")}");
                if (RigidBodyEvaluation.ActiveModifier(model) != null ||
                    bones.Any(b => RigidBodyEvaluation.ActiveModifier(b.Bone) != null))
                    throw new InvalidDataException($"{model.Name}: {Localization.T("text.ragdoll.conflict")}");
                var indices = new Dictionary<SceneObject, int>();
                int root = bodies.Count;
                foreach (var (key, bone, parent) in bones)
                {
                    int child = bodies.Count;
                    indices.Add(bone, child);
                    if (child != root)
                    {
                        int attachment = parent != null ? indices[parent] : root;
                        if (parent != null && bodies[attachment].BendHalf >= 0)
                        {
                            SceneObject link = bone;
                            while (link.Parent != parent && link.Parent is { } bridge) link = bridge;
                            if (link.FollowsParentBend) attachment = bodies[attachment].BendHalf;
                        }
                        joints.Add(new(attachment, child));
                    }
                    var settings = new RigidBodySettings
                    {
                        Shape = RigidBodyShape.Box, IncludeChildren = model is not CharacterSceneObject,
                        Margin = 0.01f, AngularDamping = 0.25f
                    };
                    bool split = bone is MiBoneSceneObject { BendParameters: { } bend } && HasMovingBend(bend);
                    bodies.Add(new(bone, model, modifier.Id, settings, key, BendHalf: split ? child + 1 : -1));
                    if (split)
                    {
                        bodies.Add(new(bone, model, modifier.Id, settings, key, BendOwner: child));
                        joints.Add(new(child, child + 1));
                    }
                }
            }
            var fluids = objects.OfType<FluidSceneObject>().Where(IsObjectVisible).ToArray();
            if (bodies.Count == 0 && fluids.Length == 0) throw new InvalidDataException(Localization.T("text.rigid_body.none"));
            if (bodies.Count > RigidBodySimulation.MaxBodies)
                throw new InvalidDataException($"Rigid body worlds are limited to {RigidBodySimulation.MaxBodies} bodies.");
            foreach (var body in bodies)
                if (string.IsNullOrEmpty(body.Object.ObjectId)) body.Object.AssignObjectId();
            if (bodies.Where(b => b.BendOwner < 0).Select(b => b.Object.ObjectId).Distinct(StringComparer.Ordinal).Count() !=
                bodies.Count(b => b.BendOwner < 0))
                throw new InvalidDataException("Rigid body objects require unique scene object IDs.");
            float fps = timeline?.Framerate ?? 30f;
            int timelineEnd = timeline?.MaxFrames ?? 0;
            var (start, end) = new SimulationBakeRange(world.StartFrame, world.EndFrame).Resolve(timelineEnd);
            int count = end - start + 1;
            long bodyBytes = (long)count * 16 * sizeof(float);
            if (bodyBytes > RigidBodyBake.MaxBytes || bodies.Where(b => b.BoneKey != null && b.BendOwner < 0)
                .GroupBy(b => b.ModifierOwner).Any(group =>
                    (long)count * sizeof(float) * group.Sum(b => b.BendHalf < 0 ? 16 : 19) > RigidBodyBake.MaxBytes))
                throw new InvalidDataException("Rigid body bake exceeds 128 MiB per object. Shorten the timeline.");
            foreach (var fluid in fluids)
                if ((long)fluid.Settings.ParticleCount * 3 * sizeof(float) * count > FluidBake.MaxBytes)
                    throw new InvalidDataException($"{fluid.Name}: fluid bake exceeds 256 MiB. Reduce particles or timeline length.");
            var bodySet = bodies.SelectMany(b => new[] { b.Object, b.ModifierOwner }).ToHashSet();
            var bodyMeshes = bodies.Where(b => b.BendOwner < 0)
                .SelectMany(b => RigidBodyMeshes(b.Object, b.Settings, bodySet, b.BoneKey != null))
                .Select(entry => entry.Mesh).ToHashSet();
            foreach (var model in bodies.Where(b => b.BoneKey != null).Select(b => b.ModifierOwner).Distinct())
            {
                bodyMeshes.UnionWith(model.Visuals);
                bodyMeshes.UnionWith(model.GetAllDescendants().SelectMany(o => o.Visuals).Where(m => m.IsSkinned));
            }
            var fluidStates = fluids.Select(f => new RigidBodyFluid
                { ObjectId = f.ObjectId, Simulation = new FluidSimulation(f.Settings), Settings = f.Settings }).ToArray();
            _rigidBodyBakeJob = new RigidBodyBakeJob
            {
                Objects = objects, Bodies = bodies.ToArray(), Joints = joints.ToArray(), Fluids = fluids,
                FluidStates = fluidStates, CoupledFluids = fluidStates.Where(f => f.Settings.RigidBodyInteraction).ToArray(),
                World = world, BodyMeshes = bodyMeshes, Framerate = fps, StartFrame = start, EndFrame = end,
                TimelineEnd = timelineEnd,
                BodyFrames = bodies.Select(b => b.BendOwner < 0 && b.Settings.Type == RigidBodyType.Active
                    ? new float[count][] : null).ToArray(),
                InitialBends = new float[bodies.Count][],
                BendFrames = bodies.Select(b => b.BendHalf >= 0 ? new float[count][] : null).ToArray(),
                BendParameters = new BendParams?[bodies.Count],
                FluidFrames = fluids.Select(_ => new float[count][]).ToArray(),
                Timeline = timeline, Frame = start
            };
            RigidBodyBakeTotalFrames = count;
            _rigidBodyBakeError = null;
            RigidBodyError = null;
            return true;
        }
        catch (InvalidDataException ex)
        {
            _rigidBodyBakeError = ex.Message;
            ReportRigidBodyError(ex);
            return false;
        }
    }

    public void AdvanceRigidBodyBake()
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.AdvanceRigidBodyBake(); return; }
        if (_rigidBodyBakeJob is not { } job || job.Work is { IsCompleted: false }) return;
        try
        {
            if (job.Work is { } work)
            {
                if (work.IsFaulted)
                {
                    var failure = work.Exception!.GetBaseException();
                    Console.Error.WriteLine(failure);
                    throw new InvalidDataException(failure.Message, failure);
                }
                job.Frame++;
                RigidBodyBakeCompletedFrames = job.Frame - job.StartFrame;
                job.Work = null;
            }
            if (job.Cancelled)
            {
                _rigidBodyBakeError = Localization.T("text.rigid_body.bake_cancelled");
                RigidBodyError = _rigidBodyBakeError;
                FinishRigidBodyBake();
                return;
            }
            if (job.Frame > job.EndFrame)
            {
                PublishRigidBodyBake(job);
                return;
            }
            RigidBodyFrameSample? sample = null;
            void Sample() => sample = SampleRigidBodyFrame(job);
            // Suspend saved bakes so animated and initial poses come from authored animation.
            using (RigidBodyEvaluation.Suspend())
            {
                if (job.Timeline != null)
                    job.Timeline.SamplePhysicsFrameWithWiggleSampler(job.Frame, Sample, includeWiggle: true,
                        wiggleSampler: job.WiggleSampler);
                else
                {
                    UpdateWiggleWithSamplingState(throwOnError: true, samplingState: job.WiggleSampler);
                    Sample();
                    UpdateWiggle();
                }
            }
            var sampled = sample ?? throw new InvalidOperationException("Rigid body frame sampling did not produce a pose.");
            job.Work = Task.Run(() => job.Solve(sampled));
        }
        catch (InvalidDataException ex)
        {
            var error = new InvalidDataException($"Rigid body bake frame {job.Frame}: {ex.Message}", ex);
            _rigidBodyBakeError = error.Message;
            ReportRigidBodyError(error);
            FinishRigidBodyBake();
        }
    }

    private RigidBodyFrameSample SampleRigidBodyFrame(RigidBodyBakeJob job)
    {
        var worlds = new mat4[job.Bodies.Length];
        var animated = new bool[job.Bodies.Length];
        for (int i = 0; i < job.Bodies.Length; i++)
        {
            var body = job.Bodies[i];
            if (body.BendOwner >= 0) continue;
            var modifier = body.ModifierOwner.Modifiers.FirstOrDefault(m => m.Id == body.ModifierId) ??
                throw new InvalidDataException("Scene changed during rigid body baking. Rebake the scene.");
            worlds[i] = body.Object.GetWorldMatrixNoPivot();
            animated[i] = body.BoneKey == null && modifier.RigidBody.Animated;
            if (job.Frame == job.StartFrame && body.BoneKey != null && body.Object is MiBoneSceneObject { BendParameters: not null } mi)
            {
                vec3 bend = mi.GetEvaluatedEditableBendAngle();
                job.InitialBends[i] = [bend.x, bend.y, bend.z];
            }
        }
        RigidBodySource[]? sources = null;
        if (job.Frame == job.StartFrame)
        {
            var bodySet = job.Bodies.SelectMany(b => new[] { b.Object, b.ModifierOwner }).ToHashSet();
            var rootBones = new Dictionary<SceneObject, Dictionary<string, BoneSceneObject>>();
            using var evaluation = SceneObject.BeginRenderEvaluation();
            sources = new RigidBodySource[job.Bodies.Length];
            for (int i = 0; i < job.Bodies.Length; i++)
            {
                var body = job.Bodies[i];
                if (body.BendOwner >= 0) continue;
                if (body.BendHalf >= 0 && body.Object is MiBoneSceneObject mi && mi.BendParameters is { } bend)
                {
                    job.BendParameters[i] = bend;
                    var values = job.InitialBends[i]!;
                    vec3 angle = new(values[0], values[1], values[2]);
                    var (baseSource, tipSource, joint) = CaptureRagdollBend(mi, body.Settings, worlds[i], bend, angle);
                    sources[i] = baseSource;
                    sources[body.BendHalf] = tipSource;
                    int jointIndex = Array.FindIndex(job.Joints, j => j.Child == body.BendHalf);
                    job.Joints[jointIndex] = new(i, body.BendHalf) { Bend = joint };
                }
                else
                    sources[i] = CaptureRigidBodySource(body.Object, body.Settings with { Animated = animated[i] },
                        worlds[i], bodySet, rootBones, body.BoneKey != null);
            }
        }
        var fluidWorlds = job.Fluids.Select(f => f.GetWorldMatrix()).ToArray();
        var fluidColliders = new IReadOnlyList<ClothTriangle>?[job.Fluids.Length];
        if (job.Fluids.Any(f => f.Settings.MeshCollisions))
        {
            // Simulated bodies collide with water through their Jolt shapes, not their authored-pose meshes.
            var coupled = job.Fluids.Any(f => f.Settings.MeshCollisions && f.Settings.RigidBodyInteraction)
                ? CollectClothColliders(job.Objects, job.BodyMeshes).ToArray() : [];
            var independent = job.Fluids.Any(f => f.Settings.MeshCollisions && !f.Settings.RigidBodyInteraction)
                ? CollectClothColliders(job.Objects, []).ToArray() : [];
            for (int f = 0; f < job.Fluids.Length; f++)
            {
                var sceneTriangles = job.Fluids[f].Settings.RigidBodyInteraction ? coupled : independent;
                if (!job.Fluids[f].Settings.MeshCollisions || sceneTriangles.Length == 0) continue;
                mat4 inverse = fluidWorlds[f].Inverse;
                fluidColliders[f] = sceneTriangles.Select(t => new ClothTriangle((inverse * new vec4(t.A, 1)).xyz,
                    (inverse * new vec4(t.B, 1)).xyz, (inverse * new vec4(t.C, 1)).xyz)).ToArray();
            }
        }
        return new RigidBodyFrameSample(job.Frame, worlds, animated, sources, fluidWorlds, fluidColliders);
    }

    private void PublishRigidBodyBake(RigidBodyBakeJob job)
    {
        if (job.Timeline != Timeline.Instance || (job.Timeline?.Framerate ?? 30f) != job.Framerate ||
            (job.Timeline?.MaxFrames ?? 0) != job.TimelineEnd || RigidBodyEvaluation.World != job.World)
            throw new InvalidDataException("Timeline changed during rigid body baking. Rebake the scene.");
        var scene = EnumerateClothObjects(SceneObjects).ToHashSet();
        var indices = job.Bodies.Select(body => body.ModifierOwner.Modifiers.FindIndex(m => m.Id == body.ModifierId)).ToArray();
        if (indices.Any(i => i < 0) || job.Bodies.Any(b => !scene.Contains(b.Object) || !scene.Contains(b.ModifierOwner)) ||
            job.Fluids.Where((f, i) => !scene.Contains(f) || f.Settings != job.FluidStates[i].Settings).Any())
            throw new InvalidDataException("Scene changed during rigid body baking. Rebake the scene.");
        var results = new Dictionary<(SceneObject Owner, int Index), SceneModifier>();
        for (int i = 0; i < job.Bodies.Length; i++)
        {
            var body = job.Bodies[i];
            if (body.BendOwner >= 0) continue;
            var key = (body.ModifierOwner, indices[i]);
            var modifier = body.ModifierOwner.Modifiers[indices[i]];
            RigidBodyBake? bake = job.BodyFrames[i] is { } frames ? new RigidBodyBake
            {
                Framerate = job.Framerate, StartFrame = job.StartFrame, Settings = body.Settings,
                World = job.World, Frames = frames, BendFrames = job.BendFrames[i],
                InitialBend = job.BendFrames[i] == null ? job.InitialBends[i] : null
            } : null;
            bake?.Validate();
            if (body.BoneKey is { } boneKey && bake != null)
            {
                if (!results.TryGetValue(key, out var ragdoll))
                    results.Add(key, ragdoll = modifier with { RagdollBakes = new(StringComparer.Ordinal) });
                ragdoll.RagdollBakes!.Add(boneKey, bake);
            }
            else results.Add(key, modifier with { RigidBodyBake = bake });
        }
        var fluidBakes = job.FluidStates.Select((fluid, i) => new FluidBake
        {
            Framerate = job.Framerate, StartFrame = job.StartFrame, World = job.World,
            Settings = fluid.Settings, Frames = job.FluidFrames[i]
        }).ToArray();
        foreach (var bake in fluidBakes) bake.Validate();
        foreach (var ((owner, index), modifier) in results) owner.Modifiers[index] = modifier;
        for (int f = 0; f < job.Fluids.Length; f++) job.Fluids[f].Bake = fluidBakes[f];
        FinishRigidBodyBake();
        ProjectManager.Instance.SetDirty(true);
    }

    public void CancelRigidBodyBake()
    {
        var owner = MainViewport ?? this;
        if (owner._rigidBodyBakeJob is { } job) job.Cancelled = true;
    }

    private void FinishRigidBodyBake()
    {
        if (_rigidBodyBakeJob is { } job)
        {
            // A cancelled or failed frame may still be running; release native state once it finishes.
            if (job.Work is { IsCompleted: false } work) work.ContinueWith(_ => job.Dispose(), TaskScheduler.Default);
            else job.Dispose();
        }
        _rigidBodyBakeJob = null;
    }

    public void ClearRigidBodyBake()
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.ClearRigidBodyBake(); return; }
        if (IsRigidBodyBaking) throw new InvalidOperationException("Cannot clear rigid bodies while a bake is running.");
        foreach (var obj in EnumerateClothObjects(SceneObjects))
        {
            for (int i = 0; i < obj.Modifiers.Count; i++)
                if (obj.Modifiers[i].RigidBodyBake != null || obj.Modifiers[i].RagdollBakes != null)
                    obj.Modifiers[i] = obj.Modifiers[i] with { RigidBodyBake = null, RagdollBakes = null };
            obj.SetEvaluatedRigidBodyWorld(null);
            if (obj is MiBoneSceneObject mi) mi.SetEvaluatedRagdollBend(null);
            if (obj is FluidSceneObject { Bake: not null } fluid) fluid.Bake = null;
        }
        _rigidBodyBakeError = null;
        RigidBodyError = null;
        ProjectManager.Instance.SetDirty(true);
    }

    public void DrawRigidBodyBakePopup()
    {
        if (!_showRigidBodyBakePopup) return;
        string title = Localization.T("text.rigid_body.bake") + "##RigidBodyBakeProgress";
        ImGui.OpenPopup(title);
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f));
        if (!ImGui.BeginPopupModal(title, ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.TextUnformatted(Localization.T(IsRigidBodyBaking ? "text.rigid_body.baking" :
            _rigidBodyBakeError == null ? "text.rigid_body.bake_complete" : "text.rigid_body.bake_failed"));
        float progress = RigidBodyBakeTotalFrames == 0 ? 0 : (float)RigidBodyBakeCompletedFrames / RigidBodyBakeTotalFrames;
        ImGui.ProgressBar(progress, new Vector2(360f * UiTheme.Scale, 0), $"{progress * 100:0.0}%");
        ImGui.TextUnformatted(Localization.Format("text.cloth.bake_progress", RigidBodyBakeCompletedFrames, RigidBodyBakeTotalFrames));
        if (_rigidBodyBakeError != null) UiText.Wrapped(_rigidBodyBakeError);
        if (IsRigidBodyBaking)
        {
            if (ImGui.Button(Localization.T("text.wiggle.cancel"), new Vector2(120f * UiTheme.Scale, 0))) CancelRigidBodyBake();
        }
        else if (ImGui.Button(Localization.T("text.window.main.close"), new Vector2(120f * UiTheme.Scale, 0)))
        {
            _showRigidBodyBakePopup = false;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    private void ReportRigidBodyError(InvalidDataException ex)
    {
        if (RigidBodyError != ex.Message) Console.Error.WriteLine($"Rigid body: {ex.Message}");
        RigidBodyError = ex.Message;
    }
}
