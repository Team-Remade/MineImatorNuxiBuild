using MineImatorSimplyRemade.core.project;

namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

/// <summary>Applies saved rigid body bakes to evaluated world transforms during pose evaluation.</summary>
public static class RigidBodyEvaluation
{
    private static int _suspended;

    /// <summary>True while a bake samples authored animation, which must not see previous results.</summary>
    public static bool IsSuspended => Volatile.Read(ref _suspended) > 0;

    public static IDisposable Suspend()
    {
        Interlocked.Increment(ref _suspended);
        return new Scope();
    }

    public static RigidBodyWorldSettings World => ProjectManager.Instance.Manifest.Settings.RigidBodyWorld ?? new();

    public static SceneModifier? ActiveModifier(SceneObject obj) =>
        obj.Modifiers.FirstOrDefault(modifier => modifier.Type == SceneModifierType.RigidBody && modifier.Enabled);

    internal static SceneModifier? ActiveRagdoll(SceneObject model) =>
        model.Modifiers.FirstOrDefault(modifier => modifier.Type == SceneModifierType.Ragdoll && modifier.Enabled);

    internal static bool IsRagdollModel(SceneObject obj) =>
        obj is CharacterSceneObject || (obj.SpawnCategory == "Custom Models" && obj.SourceNodePath == null &&
            !string.IsNullOrEmpty(obj.SourceAssetPath));

    internal static IEnumerable<(string Key, BoneSceneObject Bone, BoneSceneObject? Parent)> RagdollBones(
        SceneObject model, bool includeExcluded = false)
    {
        var visited = new HashSet<SceneObject>();
        var pending = new Stack<(SceneObject Node, BoneSceneObject? Parent, string Key)>();
        pending.Push((model, null, ""));
        while (pending.TryPop(out var entry))
        {
            var (node, parent, key) = entry;
            if (!visited.Add(node) || (node != model && IsRagdollModel(node))) continue;
            if (node is BoneSceneObject bone)
            {
                if (!includeExcluded && bone.ExcludeFromRagdoll) continue;
                key += $":{bone.BoneName.Length}:{bone.BoneName}";
                yield return (key, bone, parent);
                parent = bone;
            }
            int index = 0;
            for (int i = node.Children.Count - 1; i >= 0; i--)
            {
                var child = node.Children[i];
                if (child is not BoneSceneObject && child.SourceNodePath == null && child.Children.Count == 0) continue;
                pending.Push((child, parent, $"{key}/{index++}"));
            }
        }
    }

    private static bool RagdollMatches(IReadOnlyList<(string Key, BoneSceneObject Bone, BoneSceneObject? Parent)> bones,
        Dictionary<string, RigidBodyBake> bakes, RigidBodyWorldSettings world, float framerate) =>
        bones.Count == bakes.Count && bones.All(b => bakes.TryGetValue(b.Key, out var bake) &&
            bake.Framerate == framerate && bake.World == world);

    internal static bool IsRagdollStale(SceneObject model, SceneModifier modifier, float framerate) =>
        modifier.RagdollBakes is { } bakes && !RagdollMatches(RagdollBones(model).ToArray(), bakes, World, framerate);

    internal static void ApplyRagdoll(SceneObject model, int frame, float framerate)
    {
        if (IsSuspended || ActiveRagdoll(model)?.RagdollBakes is not { } bakes) return;
        var bones = RagdollBones(model).ToArray();
        if (!RagdollMatches(bones, bakes, World, framerate)) return;
        foreach (var (key, bone, _) in bones)
        {
            var bake = bakes[key];
            var pose = bake.GetWorld(frame);
            if (!pose.HasValue) continue;
            bone.SetEvaluatedRigidBodyWorld(pose);
            if (bone is MiBoneSceneObject mi && bake.GetBend(frame) is { } bend)
                mi.SetEvaluatedRagdollBend(new(bend[0], bend[1], bend[2]));
        }
    }

    /// <summary>True when the saved bake no longer matches settings or frame rate; the authored pose is shown instead.</summary>
    public static bool IsStale(SceneModifier modifier, float framerate) =>
        modifier.RigidBodyBake is { } bake && !bake.Matches(modifier.RigidBody, World, framerate);

    public static void Apply(SceneObject obj, int frame, float framerate)
    {
        if (IsSuspended || ActiveModifier(obj) is not { RigidBodyBake: { } bake } modifier ||
            !bake.Matches(modifier.RigidBody, World, framerate))
        {
            obj.SetEvaluatedRigidBodyWorld(null);
            return;
        }
        int end = bake.StartFrame + bake.Frames.Length - 1;
        int sample = frame >= end ? end : Math.Max(bake.StartFrame, ModifierEvaluation.SampleFrame(obj, frame));
        obj.SetEvaluatedRigidBodyWorld(frame < bake.StartFrame ? null : bake.GetWorld(sample));
    }

    private sealed class Scope : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) Interlocked.Decrement(ref _suspended);
        }
    }
}
