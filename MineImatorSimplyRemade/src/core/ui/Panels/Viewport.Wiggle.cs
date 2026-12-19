using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.math;
using System.Numerics;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.ui.Panels;

internal sealed class WiggleSamplingState
{
    internal WiggleSimulation? Simulation;
    internal SceneObject[] Objects = [];
    internal ulong Configuration;
    internal int Frame = -1;
    internal float Framerate;
    internal bool WasPlaying;
    internal int PoseSignature;
    internal readonly Dictionary<BoneSceneObject, mat4> LastWorlds = [];
    internal readonly Dictionary<MiBoneSceneObject, vec3> LastBends = [];

    internal void Reset()
    {
        Simulation = null;
        Objects = [];
        Configuration = 0;
        Frame = -1;
        Framerate = 0;
        WasPlaying = false;
        PoseSignature = 0;
        LastWorlds.Clear();
        LastBends.Clear();
    }
}

public partial class Viewport
{
    private readonly WiggleSamplingState _liveWiggle = new();
    private WiggleBakeJob? _wiggleJob;
    private bool _showWiggleBakePopup;
    private bool _wiggleBakeCancelled;
    private string? _wiggleBakeError;
    public string? WiggleError { get; private set; }
    public bool IsWiggleBaking => (MainViewport ?? this)._wiggleJob != null;
    public int WiggleBakeCompletedFrames { get; private set; }
    public int WiggleBakeTotalFrames { get; private set; }

    private sealed class WiggleBakeJob
    {
        public required SceneObject[] Objects { get; init; }
        public required BoneSceneObject[] Bones { get; init; }
        public required WiggleBake[] Bakes { get; init; }
        public required WiggleSimulation Simulation { get; init; }
        public required WiggleSceneSettings Scene { get; init; }
        public required ulong Configuration { get; init; }
        public required int TimelineEnd { get; init; }
        public Timeline? Timeline { get; init; }
        public int Frame { get; set; }
    }

    private WindSettings WiggleWind(float time)
    {
        var p = PropertiesPanel ?? MainViewport?.PropertiesPanel;
        return p == null ? new(false, 0, 0, 0, 0, 0, time) :
            new(p.WindEnabled, p.WindSpeed, p.WindStrength, p.WindDirection,
                p.WindDirectionalSpeed, p.WindDirectionalStrength, time);
    }

    public void ResetWiggle()
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.ResetWiggle(); return; }
        _liveWiggle.Reset();
        foreach (var obj in WiggleSimulation.Objects(SceneObjects).OfType<BoneSceneObject>())
            obj.SetEvaluatedWiggleWorld(null);
        foreach (var mi in WiggleSimulation.Objects(SceneObjects).OfType<MiBoneSceneObject>())
            mi.RefreshInverseKinematicsVisuals();
        WiggleError = null;
        _wiggleBakeError = null;
    }

    internal void UpdateWiggle(bool throwOnError = false) => UpdateWiggleWithSamplingState(throwOnError, null);

    internal void UpdateWiggleWithSamplingState(bool throwOnError, WiggleSamplingState? samplingState)
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.UpdateWiggleWithSamplingState(throwOnError, samplingState); return; }
        var state = samplingState ?? _liveWiggle;
        try
        {
            var scene = ProjectManager.Instance.Manifest.Settings.Wiggle;
            if (scene == null) throw new InvalidDataException("Wiggle scene settings are missing.");
            if (!scene.Enabled) { state.Simulation = null; state.Frame = -1; return; }
            var objects = WiggleSimulation.Objects(SceneObjects).ToArray();
            var active = objects.OfType<BoneSceneObject>().Where(WiggleSimulation.Active).ToArray();
            if (active.Length == 0) { state.Simulation = null; state.Frame = -1; return; }
            scene.Validate();
            int frame = Timeline.Instance?.CurrentFrame ?? 0;
            float fps = Timeline.Instance?.Framerate ?? 30;
            ulong configuration = WiggleConfiguration.Compute(objects, scene);
            bool useSavedBakes = active.All(b =>
            {
                if (b.WiggleBake is not { } bake || bake.Framerate != fps || bake.Configuration != configuration)
                    return false;
                try { bake.Validate(); }
                catch (InvalidDataException) { return false; }
                return true;
            });
            if (useSavedBakes)
            {
                state.Simulation = null;
                state.Frame = -1;
                foreach (var bone in active)
                {
                    var bake = bone.WiggleBake!;
                    if (frame < bake.StartFrame)
                    {
                        bone.SetEvaluatedWiggleWorld(null);
                        state.LastWorlds.Remove(bone);
                        if (bone is MiBoneSceneObject beforeBake) state.LastBends.Remove(beforeBake);
                        continue;
                    }
                    int index = SimulationBakeRange.SampleIndex(frame, bake.StartFrame, bake.Frames.Length);
                    bool frozen = bone.Wiggle.Freeze || WiggleSimulation.RigFor(bone).WiggleRig.Freeze;
                    var world = frozen && state.LastWorlds.TryGetValue(bone, out var held)
                        ? held : WiggleBake.Matrix(bake.Frames[index]);
                    state.LastWorlds[bone] = world;
                    bone.SetEvaluatedWiggleWorld(world);
                    if (bone is MiBoneSceneObject mi && bone.Wiggle.Bend.Enabled)
                    {
                        var values = bake.BendFrames[index];
                        vec3 bend = frozen && state.LastBends.TryGetValue(mi, out var heldBend)
                            ? heldBend : new(values[0], values[1], values[2]);
                        mi.SetEvaluatedWiggleBend(bend);
                        state.LastBends[mi] = bend;
                    }
                }
                foreach (var mi in objects.OfType<MiBoneSceneObject>()) mi.RefreshInverseKinematicsVisuals();
                WiggleError = _wiggleBakeError;
                return;
            }
            bool playing = Timeline.Instance?.IsPlaying ?? false;
            var poseHash = new HashCode();
            foreach (var bone in active)
            {
                poseHash.Add(bone.GetWorldMatrixNoPivot());
                if (bone is MiBoneSceneObject mi) poseHash.Add(mi.GetEvaluatedEditableBendAngle());
            }
            foreach (var collider in objects.Where(o => o.WiggleCollider.Enabled)) poseHash.Add(collider.GetWorldMatrixNoPivot());
            if (active.Any(b => b.Wiggle.MeshCollisions))
                foreach (var obj in objects)
                {
                    poseHash.Add(obj.GetWorldMatrix());
                    poseHash.Add(obj.GetEffectiveVisibility());
                    foreach (var mesh in obj.Visuals) poseHash.Add(ComputeClothMeshSignature(mesh));
                }
            int poseSignature = poseHash.ToHashCode();
            bool loop = scene.Loop && playing && state.WasPlaying && frame < state.Frame;
            bool reset = state.Simulation == null || configuration != state.Configuration || fps != state.Framerate ||
                !objects.SequenceEqual(state.Objects) || (frame == state.Frame && poseSignature != state.PoseSignature) ||
                (!loop && (frame < state.Frame || frame - state.Frame > (playing ? fps : 1)));
            if (reset)
            {
                state.Simulation = new(SceneObjects);
                foreach (var bone in active)
                    if ((bone.Wiggle.Freeze || WiggleSimulation.RigFor(bone).WiggleRig.Freeze) &&
                        state.LastWorlds.TryGetValue(bone, out var held))
                    {
                        state.Simulation.HoldWorld(bone, held);
                        if (bone is MiBoneSceneObject mi && state.LastBends.TryGetValue(mi, out var bend))
                            state.Simulation.HoldBend(mi, bend);
                    }
                state.Objects = objects;
                state.Configuration = configuration;
                state.Framerate = fps;
                state.Simulation.Step(0, scene, WiggleWind(frame / fps));
                for (int i = 0; i < scene.Preroll; i++)
                    state.Simulation.Step(1 / fps, scene, WiggleWind(frame / fps));
                state.Frame = frame;
            }
            else if (frame != state.Frame)
            {
                state.Simulation!.Step(loop ? 1 / fps : (frame - state.Frame) / fps, scene, WiggleWind(frame / fps));
                state.Frame = frame;
            }
            state.WasPlaying = playing;
            state.PoseSignature = poseSignature;
            state.Simulation!.Apply();
            foreach (var bone in active)
            {
                state.LastWorlds[bone] = bone.GetWorldMatrixNoPivot();
                if (bone is MiBoneSceneObject mi && bone.Wiggle.Bend.Enabled)
                    state.LastBends[mi] = mi.GetEvaluatedEditableBendAngle();
            }
            WiggleError = _wiggleBakeError;
        }
        catch (InvalidDataException ex)
        {
            ReportWiggleError(ex);
            foreach (var bone in WiggleSimulation.Objects(SceneObjects).OfType<BoneSceneObject>())
                bone.SetEvaluatedWiggleWorld(null);
            foreach (var mi in WiggleSimulation.Objects(SceneObjects).OfType<MiBoneSceneObject>())
                mi.RefreshInverseKinematicsVisuals();
            state.Simulation = null;
            state.Frame = -1;
            if (throwOnError) throw;
        }
    }

    public bool BakeWiggle()
    {
        var owner = MainViewport ?? this;
        if (owner != this) return owner.BakeWiggle();
        if (IsPhysicsBaking)
            throw new InvalidOperationException("Finish or cancel the current physics bake first.");
        _showWiggleBakePopup = true;
        _wiggleBakeError = null;
        _wiggleBakeCancelled = false;
        try
        {
            var scene = ProjectManager.Instance.Manifest.Settings.Wiggle;
            scene.Validate();
            if (!scene.Enabled) throw new InvalidDataException("Enable scene wiggle before baking.");
            var objects = WiggleSimulation.Objects(SceneObjects).ToArray();
            var bones = objects.OfType<BoneSceneObject>().Where(WiggleSimulation.Active).ToArray();
            if (bones.Length == 0) throw new InvalidDataException("Enable at least one wiggle bone before baking.");
            if (bones.Any(b => b.Wiggle.Freeze || WiggleSimulation.RigFor(b).WiggleRig.Freeze))
                throw new InvalidDataException("Unfreeze the wiggle bones and armatures before baking.");
            var timeline = Timeline.Instance;
            int timelineEnd = timeline?.MaxFrames ?? 0;
            var (start, end) = ProjectManager.Instance.Manifest.Settings.WiggleBakeRange.Resolve(timelineEnd);
            int count = end - start + 1;
            float fps = timeline?.Framerate ?? 30;
            WiggleSettings.Range(fps, 1, 1000, "Bake framerate");
            int valuesPerFrame = bones.Sum(b => b.Wiggle.Bend.Enabled ? 19 : 16);
            if ((long)count * valuesPerFrame * sizeof(float) > WiggleBake.MaxBytes)
                throw new InvalidDataException("Wiggle bake exceeds 64 MiB. Reduce bone count or timeline length.");
            if (timeline?.IsPlaying == true) timeline.TogglePlayPause();
            ulong configuration = WiggleConfiguration.Compute(objects, scene);
            var bakes = bones.Select(b => new WiggleBake
            {
                Framerate = fps,
                StartFrame = start,
                Settings = b.Wiggle.BakeSettings,
                Scene = scene,
                Configuration = configuration,
                EndOffset = [b.GetWiggleEndOffset().x, b.GetWiggleEndOffset().y, b.GetWiggleEndOffset().z],
                Frames = new float[count][],
                BendFrames = b.Wiggle.Bend.Enabled ? new float[count][] : []
            }).ToArray();
            _wiggleJob = new()
            {
                Objects = objects,
                Bones = bones,
                Bakes = bakes,
                Scene = scene,
                Timeline = timeline,
                TimelineEnd = timelineEnd,
                Frame = start,
                Configuration = configuration,
                Simulation = new(SceneObjects)
            };
            WiggleBakeCompletedFrames = 0;
            WiggleBakeTotalFrames = count;
            WiggleError = null;
            return true;
        }
        catch (InvalidDataException ex) { _wiggleBakeError = ex.Message; ReportWiggleError(ex); return false; }
    }

    public void AdvanceWiggleBake()
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.AdvanceWiggleBake(); return; }
        if (_wiggleJob is not { } job) return;
        try
        {
            var objects = WiggleSimulation.Objects(SceneObjects).ToArray();
            if (!objects.SequenceEqual(job.Objects) ||
                WiggleConfiguration.Compute(objects, ProjectManager.Instance.Manifest.Settings.Wiggle) != job.Configuration ||
                job.Bones.Any(b => !WiggleSimulation.Active(b) || b.Wiggle.Freeze || WiggleSimulation.RigFor(b).WiggleRig.Freeze) ||
                Timeline.Instance != job.Timeline || (job.Timeline?.Framerate ?? 30) != job.Bakes[0].Framerate ||
                (job.Timeline?.MaxFrames ?? 0) != job.TimelineEnd)
                throw new InvalidDataException("Wiggle scene changed while baking. Previous baked frames were kept.");
            void Sample()
            {
                float fps = job.Bakes[0].Framerate;
                WindSettings wind = WiggleWind(job.Frame / fps);
                int index = job.Frame - job.Bakes[0].StartFrame;
                if (index == 0)
                {
                    job.Simulation.Step(0, job.Scene, wind);
                    for (int i = 0; i < job.Scene.Preroll; i++) job.Simulation.Step(1 / fps, job.Scene, wind);
                }
                else job.Simulation.Step(1 / fps, job.Scene, wind);
                for (int i = 0; i < job.Bones.Length; i++)
                {
                    job.Bakes[i].Frames[index] = WiggleBake.Values(job.Simulation.WorldFor(job.Bones[i]));
                    if (job.Bones[i] is MiBoneSceneObject mi && mi.Wiggle.Bend.Enabled)
                    {
                        var bend = job.Simulation.BendFor(mi);
                        job.Bakes[i].BendFrames[index] = [bend.x, bend.y, bend.z];
                    }
                }
            }
            void SampleWind()
            {
                if (PropertiesPanel is { } properties) properties.SampleWiggleWind(job.Frame, Sample);
                else Sample();
            }
            if (Timeline.Instance is { } timeline) timeline.SamplePhysicsFrame(job.Frame, SampleWind, includeWiggle: false);
            else
            {
                InverseKinematicsSolver.Evaluate(SceneObjects, job.Frame, job.Bakes[0].Framerate);
                SampleWind();
                InverseKinematicsSolver.Evaluate(SceneObjects);
            }
            job.Frame++;
            WiggleBakeCompletedFrames = job.Frame - job.Bakes[0].StartFrame;
            if (WiggleBakeCompletedFrames == job.Bakes[0].Frames.Length)
            {
                foreach (var bake in job.Bakes) bake.Validate();
                for (int i = 0; i < job.Bones.Length; i++) job.Bones[i].WiggleBake = job.Bakes[i];
                _wiggleJob = null;
                ResetWiggle();
                ProjectManager.Instance.SetDirty(true);
            }
        }
        catch (InvalidDataException ex)
        {
            _wiggleJob = null;
            ResetWiggle();
            _wiggleBakeError = ex.Message;
            ReportWiggleError(ex);
        }
    }

    public void CancelWiggleBake()
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.CancelWiggleBake(); return; }
        _wiggleJob = null;
        _wiggleBakeCancelled = true;
        ResetWiggle();
    }

    public void ClearWiggleBake()
    {
        var owner = MainViewport ?? this;
        if (owner != this) { owner.ClearWiggleBake(); return; }
        CancelWiggleBake();
        foreach (var bone in WiggleSimulation.Objects(SceneObjects).OfType<BoneSceneObject>()) bone.WiggleBake = null;
        ProjectManager.Instance.SetDirty(true);
    }

    private void ReportWiggleError(InvalidDataException ex)
    {
        if (WiggleError != ex.Message) Console.Error.WriteLine($"Wiggle: {ex.Message}");
        WiggleError = ex.Message;
    }

    public void DrawWiggleBakePopup()
    {
        if (!_showWiggleBakePopup) return;
        string title = Localization.T("text.wiggle.bake") + "##WiggleBakeProgress";
        ImGui.OpenPopup(title);
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowViewport(viewport.ID);
        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size * 0.5f, ImGuiCond.Appearing, new Vector2(0.5f));
        if (!ImGui.BeginPopupModal(title, ImGuiWindowFlags.AlwaysAutoResize)) return;
        string status = IsWiggleBaking ? "text.wiggle.baking" : _wiggleBakeError != null ? "text.wiggle.bake_failed" :
            _wiggleBakeCancelled ? "text.wiggle.bake_cancelled" : "text.wiggle.bake_complete";
        ImGui.TextUnformatted(Localization.T(status));
        float progress = WiggleBakeTotalFrames == 0 ? 0 : WiggleBakeCompletedFrames / (float)WiggleBakeTotalFrames;
        ImGui.ProgressBar(progress, new Vector2(360f * UiTheme.Scale, 0), $"{progress * 100:0.0}%");
        ImGui.TextUnformatted(Localization.Format("text.wiggle.bake_progress", WiggleBakeCompletedFrames, WiggleBakeTotalFrames));
        if (_wiggleBakeError != null) UiText.Wrapped(_wiggleBakeError);
        if (IsWiggleBaking)
        {
            if (ImGui.Button(Localization.T("text.wiggle.cancel"))) CancelWiggleBake();
        }
        else if (ImGui.Button(Localization.T("text.window.main.close")))
        {
            _showWiggleBakePopup = false;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }
}
