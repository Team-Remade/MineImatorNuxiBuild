using System.Text;
using System.Text.Json;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemadeNuxi.core.objs;

namespace MineImatorSimplyRemade.core.ui.Panels;

internal sealed record ShaderGraphAnimationChannel(string Path, string Label);

internal static class ShaderGraphTimelineChannels
{
    private const string Prefix = "shader_graph.";

    public static bool IsPath(string path) => path.StartsWith(Prefix, StringComparison.Ordinal) &&
        TryParse(path, out _, out _);

    public static bool IsTargetPath(string path) => IsPath(path) && path.EndsWith(".target", StringComparison.Ordinal);

    public static bool IsStringPath(string path) => IsTargetPath(path) ||
        IsPath(path) && path.EndsWith(".image", StringComparison.Ordinal);

    public static bool IsDiscretePath(string path) => IsPath(path) &&
        (path.EndsWith(".mode", StringComparison.Ordinal) || path.EndsWith(".option", StringComparison.Ordinal) ||
         path.EndsWith(".variant", StringComparison.Ordinal) || path.EndsWith(".clamp", StringComparison.Ordinal));

    public static IEnumerable<ShaderGraphAnimationChannel> Channels(ShaderGraph graph, ShaderNode original,
        bool includeLinkedInputs = false)
    {
        ShaderNode node = ShaderGraph.Normalize(original);
        ShaderNodeSpec spec = ShaderGraph.Spec(node.Kind);
        string prefix = Prefix + node.AnimationId + ".";
        if (spec.Mode != null) yield return new(prefix + "mode", spec.Mode.Label);
        if (spec.Option != null) yield return new(prefix + "option", spec.Option.Label);
        if (spec.Variant != null) yield return new(prefix + "variant", spec.Variant.Label);
        if (spec.ClampLabel != null) yield return new(prefix + "clamp", spec.ClampLabel);

        int parameterCount = spec.Parameters.Length;
        if (node.Kind == ShaderNodeKind.Color) parameterCount = 3;
        else if (node.Kind == ShaderNodeKind.Ramp) parameterCount = Math.Clamp(node.Option, 0, 2) + 2;
        for (int i = 0; i < parameterCount; i++)
        {
            string label = node.Kind == ShaderNodeKind.Color ? new[] { "Red", "Green", "Blue" }[i]
                : node.Kind == ShaderNodeKind.Ramp ? $"Stop {i + 1} Position"
                : spec.Parameters[i].Name;
            yield return new(prefix + $"parameter.{i}", label);
        }

        for (int i = 0; i < spec.Inputs.Length; i++)
        {
            ShaderSocket socket = spec.Inputs[i];
            if (socket.Auto != ShaderAutoInput.None || !includeLinkedInputs &&
                graph.Links.Any(link => link.Target == node.Id && link.Input == i))
                continue;
            int componentCount = socket.Type == ShaderSocketType.Float ? 1 : 3;
            for (int component = 0; component < componentCount; component++)
            {
                string axis = component switch { 0 => "x", 1 => "y", _ => "z" };
                string label = componentCount == 1 ? socket.Name : $"{socket.Name} {axis.ToUpperInvariant()}";
                yield return new(prefix + $"input.{i}.{axis}", label);
            }
        }

        if (node.Kind == ShaderNodeKind.Path)
            yield return new(prefix + "target", "Target Path");
        if (node.Kind == ShaderNodeKind.ImageTexture)
            yield return new(prefix + "image", "Image");
    }

    public static IEnumerable<string> Paths(SceneObject obj)
    {
        ShaderGraph? graph = obj.MaterialSettings?.CustomShader;
        return graph == null ? [] : graph.Nodes.SelectMany(node => Channels(graph, node, includeLinkedInputs: true))
            .Select(channel => channel.Path);
    }

    public static bool TryRead(SceneObject obj, string path, out object? value)
    {
        value = null;
        if (!TryParse(path, out string animationId, out string channel) ||
            obj.MaterialSettings?.CustomShader is not { } graph)
            return false;
        ShaderNode? node = graph.Nodes.FirstOrDefault(candidate => candidate.AnimationId == animationId);
        if (node == null || !Channels(graph, node).Any(candidate => candidate.Path == path))
            return false;
        value = ReadNodeChannel(node, channel);
        return value != null;
    }

    public static bool TryApply(ShaderGraph graph, string path, object? rawValue, out ShaderGraph updatedGraph)
    {
        updatedGraph = graph;
        if (!TryParse(path, out string animationId, out string channel)) return false;
        int nodeIndex = -1;
        for (int i = 0; i < graph.Nodes.Length; i++)
        {
            if (graph.Nodes[i].AnimationId != animationId) continue;
            nodeIndex = i;
            break;
        }
        if (nodeIndex < 0) return false;
        ShaderNode original = ShaderGraph.Normalize(graph.Nodes[nodeIndex]);
        if (!Channels(graph, original).Any(candidate => candidate.Path == path)) return false;
        if (!TryApplyNodeChannel(original, channel, rawValue, out ShaderNode updated)) return false;
        if (original == updated) return true;
        updatedGraph = graph with { Nodes = graph.Nodes.SetItem(nodeIndex, updated) };
        return true;
    }

    public static IEnumerable<string> ChangedChannels(ShaderGraph graph, ShaderNode before, ShaderNode after)
    {
        ShaderNode oldNode = ShaderGraph.Normalize(before);
        ShaderNode newNode = ShaderGraph.Normalize(after);
        if (oldNode.AnimationId != newNode.AnimationId) yield break;
        foreach (var channel in Channels(graph, oldNode).Concat(Channels(graph, newNode)).DistinctBy(c => c.Path))
            if (!Equals(ReadNodeChannel(oldNode, channel.Path[(Prefix.Length + oldNode.AnimationId.Length + 1)..]),
                    ReadNodeChannel(newNode, channel.Path[(Prefix.Length + newNode.AnimationId.Length + 1)..])))
                yield return channel.Path;
    }

    public static string Label(ShaderGraph graph, string path)
    {
        if (!TryParse(path, out string animationId, out _) ||
            graph.Nodes.FirstOrDefault(node => node.AnimationId == animationId) is not { } node)
            return "Shader Graph";
        string property = Channels(graph, node, includeLinkedInputs: true).FirstOrDefault(channel => channel.Path == path)?.Label ?? "Property";
        return $"{ShaderGraph.Spec(node.Kind).Label} · {property}";
    }

    public static bool TryRemapTarget(string path, IReadOnlyDictionary<string, string> objectIds, object? value,
        out object? remapped)
    {
        remapped = value;
        if (!IsTargetPath(path)) return false;
        string id = ReadString(value);
        if (objectIds.TryGetValue(id, out string? target)) remapped = target;
        return true;
    }

    private static object? ReadNodeChannel(ShaderNode node, string channel)
    {
        string[] parts = channel.Split('.');
        if (parts.Length == 2 && parts[0] == "parameter" && int.TryParse(parts[1], out int parameter))
            return parameter switch { 0 => node.A, 1 => node.B, 2 => node.C, 3 => node.D, _ => null };
        if (parts.Length == 1)
            return parts[0] switch
            {
                "mode" => (float)node.Mode,
                "option" => (float)node.Option,
                "variant" => (float)node.Variant,
                "clamp" => node.Clamp ? 1f : 0f,
                "target" => node.Target ?? "",
                "image" => EncodeImage(node),
                _ => null
            };
        if (parts.Length == 3 && parts[0] == "input" && int.TryParse(parts[1], out int input))
        {
            var value = ShaderGraph.InputValue(node, input);
            return parts[2] switch { "x" => value.X, "y" => value.Y, "z" => value.Z, _ => null };
        }
        return null;
    }

    private static bool TryApplyNodeChannel(ShaderNode node, string channel, object? rawValue, out ShaderNode updated)
    {
        updated = node;
        string[] parts = channel.Split('.');
        if (!TryReadFloat(rawValue, out float value) && !(parts.Length == 1 && parts[0] is "target" or "image"))
            return false;
        if (parts.Length == 2 && parts[0] == "parameter" && int.TryParse(parts[1], out int parameter))
        {
            ShaderNodeSpec spec = ShaderGraph.Spec(node.Kind);
            if (parameter < 0 || parameter >= (node.Kind == ShaderNodeKind.Color ? 3 : node.Kind == ShaderNodeKind.Ramp
                    ? Math.Clamp(node.Option, 0, 2) + 2 : spec.Parameters.Length)) return false;
            if (node.Kind == ShaderNodeKind.Color)
                value = Math.Clamp(value, 0f, 1f);
            else if (node.Kind == ShaderNodeKind.Ramp)
            {
                float[] positions = [node.A, node.B, node.C, node.D];
                int stops = Math.Clamp(node.Option, 0, 2) + 2;
                float low = parameter == 0 ? 0f : positions[parameter - 1];
                float high = parameter + 1 == stops ? 1f : positions[parameter + 1];
                value = Math.Clamp(value, low, Math.Max(low, high));
            }
            else if (parameter < spec.Parameters.Length)
                value = Math.Clamp(value, spec.Parameters[parameter].Min, spec.Parameters[parameter].Max);
            updated = parameter switch
            {
                0 => node with { A = value }, 1 => node with { B = value },
                2 => node with { C = value }, 3 => node with { D = value }, _ => node
            };
            return true;
        }
        if (parts.Length == 1)
        {
            ShaderNodeSpec spec = ShaderGraph.Spec(node.Kind);
            updated = parts[0] switch
            {
                "mode" when spec.Mode != null => node with { Mode = Math.Clamp((int)MathF.Round(value), 0, spec.Mode.Values.Length - 1) },
                "option" when spec.Option != null => node with { Option = Math.Clamp((int)MathF.Round(value), 0, spec.Option.Values.Length - 1) },
                "variant" when spec.Variant != null => node with { Variant = Math.Clamp((int)MathF.Round(value), 0, spec.Variant.Values.Length - 1) },
                "clamp" when spec.ClampLabel != null => node with { Clamp = value >= 0.5f },
                "target" => node with { Target = ReadString(rawValue) is { Length: > 0 } target ? target : null },
                "image" when node.Kind == ShaderNodeKind.ImageTexture && TryDecodeImage(ReadString(rawValue), out var image, out bool own) =>
                    node with { Image = image, OwnImageOnly = own },
                _ => node
            };
            return parts[0] switch
            {
                "mode" => spec.Mode != null,
                "option" => spec.Option != null,
                "variant" => spec.Variant != null,
                "clamp" => spec.ClampLabel != null,
                "target" => node.Kind == ShaderNodeKind.Path,
                "image" => node.Kind == ShaderNodeKind.ImageTexture && TryDecodeImage(ReadString(rawValue), out _, out _),
                _ => false
            };
        }
        if (parts.Length == 3 && parts[0] == "input" && int.TryParse(parts[1], out int input))
        {
            var current = ShaderGraph.InputValue(node, input);
            (float x, float y, float z) = (current.X, current.Y, current.Z);
            switch (parts[2])
            {
                case "x": x = value; break;
                case "y": y = value; break;
                case "z": z = value; break;
                default: return false;
            }
            ShaderSocket socket = ShaderGraph.Spec(node.Kind).Inputs[input];
            if (socket.Type == ShaderSocketType.Float) y = z = x;
            updated = ShaderGraph.WithInputValue(node, input, x, y, z);
            return true;
        }
        return false;
    }

    private static bool TryParse(string path, out string animationId, out string channel)
    {
        animationId = "";
        channel = "";
        if (!path.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        int separator = path.IndexOf('.', Prefix.Length);
        if (separator < 0 || !Guid.TryParseExact(path[Prefix.Length..separator], "N", out _)) return false;
        animationId = path[Prefix.Length..separator];
        channel = path[(separator + 1)..];
        return channel.Length > 0;
    }

    private static string EncodeImage(ShaderNode node) =>
        $"{(node.OwnImageOnly ? "1" : "0")}:{Convert.ToBase64String(Encoding.UTF8.GetBytes(node.Image?.Name ?? ""))}:{node.Image?.Png ?? ""}";

    private static bool TryDecodeImage(string text, out ShaderGraphImage? image, out bool ownImageOnly)
    {
        image = null;
        ownImageOnly = false;
        string[] parts = text.Split(':', 3);
        if (parts.Length != 3 || parts[0] is not ("0" or "1")) return false;
        try
        {
            ownImageOnly = parts[0] == "1";
            string name = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
            if (parts[2].Length > 0) image = new ShaderGraphImage(name, parts[2]);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string ReadString(object? value) => value switch
    {
        JsonElement { ValueKind: JsonValueKind.String } json => json.GetString() ?? "",
        string text => text,
        _ => ""
    };

    private static bool TryReadFloat(object? value, out float number)
    {
        switch (value)
        {
            case float f: number = f; break;
            case double d: number = (float)d; break;
            case int i: number = i; break;
            case JsonElement { ValueKind: JsonValueKind.Number } json when json.TryGetSingle(out float parsed):
                number = parsed; break;
            default: number = 0; return false;
        }
        return float.IsFinite(number);
    }
}

public partial class Timeline
{
    private readonly HashSet<SceneObject> _evaluatedShaderGraphObjects = [];

    internal void AddShaderGraphKeyframeAtCurrentFrame(SceneObject obj, string path)
    {
        if (!ShaderGraphTimelineChannels.TryRead(obj, path, out _) || HasKeyframeAtCurrentFrame(obj, path)) return;
        ToggleKeyframeAtCurrentFrame(obj, path);
    }

    public bool HasKeyframeAtCurrentFrame(SceneObject obj, string path)
    {
        string trackKey = $"{obj.ObjectId}.{path}";
        if (!_propertyKeyframes.ContainsKey(trackKey)) LoadKeyframesFromObject(obj, path);
        return _propertyKeyframes.TryGetValue(trackKey, out var keyframes) &&
            keyframes.Any(keyframe => keyframe.Frame == _currentFrame);
    }

    public void ToggleKeyframeAtCurrentFrame(SceneObject obj, string path)
    {
        string trackKey = $"{obj.ObjectId}.{path}";
        if (HasKeyframeAtCurrentFrame(obj, path))
        {
            if (_propertyKeyframes.TryGetValue(trackKey, out var keyframes))
            {
                keyframes.RemoveAll(keyframe => keyframe.Frame == _currentFrame);
                if (keyframes.Count == 0) _propertyKeyframes.Remove(trackKey);
            }
            SaveKeyframesToObject(obj, path);
            ApplyKeyframesAtCurrentFrame();
            RecalculateTimelineLength();
            RebuildDisplayRows();
            ProjectManager.Instance?.SetDirty(true);
        }
        else if (_propertyKeyframes.TryGetValue(trackKey, out var existing) &&
                 InterpolateKeyframes(existing, path, _currentFrame) is { } sampledValue)
        {
            StoreKeyframeValue(obj, path, _currentFrame, sampledValue);
            RecalculateTimelineLength();
            RebuildDisplayRows();
            ProjectManager.Instance?.SetDirty(true);
        }
        else
        {
            AddKeyframeForProperty(obj, path, _currentFrame);
            ProjectManager.Instance?.SetDirty(true);
        }
    }

    internal void OnShaderGraphChanged(SceneObject obj, ShaderGraph? graph)
    {
        HashSet<string> identities = graph?.Nodes.Select(node => node.AnimationId).ToHashSet(StringComparer.Ordinal) ?? [];
        bool removedTrack = false;
        foreach (string path in obj.Keyframes.Keys.Where(ShaderGraphTimelineChannels.IsPath).ToArray())
        {
            string? identity = path.Split('.').ElementAtOrDefault(1);
            if (identity != null && identities.Contains(identity)) continue;
            obj.Keyframes.Remove(path);
            _propertyKeyframes.Remove($"{obj.ObjectId}.{path}");
            removedTrack = true;
        }
        if (removedTrack) RecalculateTimelineLength();
        ApplyKeyframesAtCurrentFrame();
        RebuildDisplayRows();
    }

    internal void RecordShaderGraphChanges(SceneObject obj, ShaderGraph graph, ShaderNode before, ShaderNode after)
    {
        if (!_autoKeyframe) return;
        foreach (string path in ShaderGraphTimelineChannels.ChangedChannels(graph, before, after))
            RecordAutoKeyframe(obj, path);
        ApplyKeyframesAtCurrentFrame();
    }

    internal string GetShaderGraphChannelLabel(SceneObject obj, string path) =>
        obj.MaterialSettings?.CustomShader is { } graph ? ShaderGraphTimelineChannels.Label(graph, path) : "Shader Graph";
}