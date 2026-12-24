using System.Globalization;
using System.Text.Json;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.mdl.mineImator;

public static class MiObjectTemplateFactory
{
    internal static string ResolveBuiltinModelPath(MiTemplate template)
    {
        string name = Text(template.ModelDefinition, "name");
        if (name.Length == 0 || Path.GetFileName(name) != name) return "";
        var state = Property(template.ModelDefinition, "state");
        string variant = Text(state, "variant");
        if (name == "human") name = variant == "alex" ? "alex" : "steve";
        bool baby = Text(state, "age") == "baby";
        string category = template.Type is "character" ? "characters" : "props";
        // Model variants (zombie/husk/drowned...) are separate model files named after the variant.
        var names = new List<string>();
        if (variant.Length > 0 && Path.GetFileName(variant) == variant && name != "alex" && name != "steve")
        {
            if (baby && !variant.EndsWith("_baby", StringComparison.Ordinal)) names.Add(variant + "_baby");
            names.Add(variant);
        }
        names.Add(baby ? name + "_baby" : name);
        foreach (string candidate in names)
            foreach (string folder in new[] { category, "equipment", "characters", "props" }.Distinct())
            {
                string path = Path.Combine(MinecraftDataLoader.GetVersionRoot(), folder, "vanilla", candidate, candidate + ".mimodel");
                if (File.Exists(path)) return path;
            }
        return "";
    }

    /// <summary>True when the template's variant state selects an existing model file.</summary>
    internal static bool VariantModelResolved(MiTemplate template)
    {
        string variant = Text(Property(template.ModelDefinition, "state"), "variant");
        if (variant.Length == 0 || Path.GetFileName(variant) != variant) return false;
        string path = ResolveBuiltinModelPath(template);
        return path.Length > 0 && Path.GetFileNameWithoutExtension(path).StartsWith(variant, StringComparison.Ordinal);
    }

    public static SceneObject? Create(MineImatorLoader loader, GL gl, MiTemplate template,
        MiTimeline timeline, IReadOnlyDictionary<string, MiResource> resources, string directory,
        Action<string>? warning = null)
    {
        string type = template.Type?.ToLowerInvariant() ?? "";
        SceneObject? obj;
        JsonElement? settings;
        if (type == "bodypart")
        {
            if (!string.IsNullOrEmpty(timeline.PartOf) &&
                !string.Equals(timeline.PartOf, "null", StringComparison.OrdinalIgnoreCase))
                return null;
            obj = CreateBodypart(loader, gl, template, timeline, resources, directory, warning);
            settings = null;
        }
        else if (type == "block")
        {
            obj = CreateBlock(gl, template.Block);
            settings = template.Block;
        }
        else if (type is "cube" or "sphere" or "icosphere" or "torus" or "surface" or "cone" or "cylinder")
        {
            settings = template.Shape;
            int detail = Math.Clamp((int)Number(settings, "detail", 32), type == "sphere" ? 4 : 3, 256);
            obj = new SceneObject
            {
                ObjectType = type switch
                {
                    "surface" => "Plane",
                    "cube" => "Cube",
                    "sphere" => "Sphere",
                    "icosphere" => "Icosphere",
                    "torus" => "Torus",
                    "cone" => "Cone",
                    _ => "Cylinder"
                },
                SpawnCategory = "Primitives",
                PivotOffset = new vec3(0f, 0.5f, 0f),
                PrimitiveCubeMapped = Bool(settings, "tex_mapped"),
                PrimitiveSphereSegments = detail,
                PrimitiveSphereRings = detail - 2,
                PrimitiveSphereSmooth = Bool(settings, "smooth", true),
                PrimitiveIcosphereSubdivision = Math.Clamp((int)Number(settings, "subdivision", 0), 0, 5),
                PrimitiveIcosphereMorph = Math.Clamp(Number(settings, "morph", 0), -2f, 5f),
                PrimitiveTorusMajorRadius = Math.Clamp(Number(settings, "major_size", 1), 0f, 5f),
                PrimitiveTorusMinorRadius = Math.Clamp(Number(settings, "minor_size", 0.4f), 0f, 5f),
                PrimitiveRadialSegments = detail,
                PrimitiveRadialSmooth = Bool(settings, "smooth", true),
                PrimitiveRadialClosed = Bool(settings, "closed", true),
                PrimitiveRadialMapped = Bool(settings, "tex_mapped"),
                PrimitivePlaneFaceCamera = Bool(settings, "face_camera"),
                InvertFaces = Bool(settings, "invert")
            };
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.DoubleSided = type == "surface";
            obj.MaterialSettings.TextureOffset = new vec2(Number(settings, "tex_hoffset", 0),
                Number(settings, "tex_voffset", 0));
            obj.MaterialSettings.TextureRepeat = new vec2(Number(settings, "tex_hrepeat", 1),
                Number(settings, "tex_vrepeat", 1));
            obj.MaterialSettings.TextureMirror = new bvec2(Bool(settings, "tex_hmirror"),
                Bool(settings, "tex_vmirror"));
            if (gl != null)
            {
                Mesh mesh = type switch
                {
                    "cube" => new CubeMesh(gl, obj.PrimitiveCubeMapped),
                    "sphere" => new SphereMesh(gl, 0.5f, detail, detail - 2, obj.PrimitiveSphereSmooth),
                    "icosphere" => new IcosphereMesh(gl, 0.5f, obj.PrimitiveIcosphereSubdivision,
                        obj.PrimitiveSphereSmooth, obj.PrimitiveIcosphereMorph),
                    "torus" => new TorusMesh(gl, 0.5f, detail, obj.PrimitiveSphereSmooth,
                        obj.PrimitiveTorusMajorRadius, obj.PrimitiveTorusMinorRadius),
                    "cone" => new ConeMesh(gl, detail, obj.PrimitiveRadialSmooth, obj.PrimitiveRadialClosed, obj.PrimitiveRadialMapped),
                    "cylinder" => new CylinderMesh(gl, detail, obj.PrimitiveRadialSmooth, obj.PrimitiveRadialClosed, obj.PrimitiveRadialMapped),
                    _ => new PlaneMesh(gl, 1f, 1f, PlaneOrientation.XY)
                };
                obj.AddMesh(mesh);
            }
        }
        else
            return null;

        if (obj == null) return null;
        obj.Name = !string.IsNullOrWhiteSpace(timeline.Name) ? timeline.Name :
            !string.IsNullOrWhiteSpace(template.Name) ? template.Name : obj.ObjectType;
        if (string.IsNullOrEmpty(obj.ObjectId)) obj.AssignObjectId();
        if (settings.HasValue)
        {
            // Numeric texture values select built-in materials, not external files.
            var textureReference = Property(settings, "tex");
            string path = textureReference is { ValueKind: JsonValueKind.String }
                ? TexturePath(textureReference.Value.GetString()!, resources, directory, template.Name, warning) : "";
            obj.AlbedoTexturePath = path;
            if (gl != null && File.Exists(path))
            {
                uint texture = loader.LoadTextureFromFile(path);
                foreach (var mesh in obj.Visuals) mesh.TextureId = texture;
            }
        }
        obj.ApplyMaterialSettingsToMeshes();
        return obj;
    }

    private static SceneObject CreateBlock(GL gl, JsonElement? block)
    {
        string name = Text(block, "name");
        if (name.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase)) name = name[10..];
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stateJson = Property(block, "state");
        if (stateJson is { ValueKind: JsonValueKind.Object })
            foreach (var property in stateJson.Value.EnumerateObject())
                state[property.Name] = property.Value.ToString();

        // Mine-imator's wood template predates flattened Minecraft block IDs.
        if (name == "wood" && state.Remove("variant", out string? wood)) name = wood + "_wood";
        var variant = SpawnMenu.PickBestVariantForProperties(BlockRegistry.GetVariants(name), state, null);
        var repeat = Property(block, "repeat");
        bool tiled = Bool(block, "repeat_enable");
        int Tile(int axis) => tiled && repeat is { ValueKind: JsonValueKind.Array } &&
            repeat.Value.GetArrayLength() > axis
                ? Math.Clamp((int)Scalar(repeat.Value[axis], 1), 1, SceneObject.MaxTilesPerAxis) : 1;
        var obj = new SceneObject
        {
            ObjectType = name,
            SpawnCategory = "Blocks",
            TextureType = "block",
            BlockVariant = variant?.VariantKey ?? string.Join(",", state.Select(p => $"{p.Key}={p.Value}")),
            TileX = Tile(0), TileY = Tile(1), TileZ = Tile(2)
        };
        obj.PivotOffset = new vec3(-obj.TileX * 0.5f, 0f, -obj.TileZ * 0.5f);
        // Mine-imator "randomize": each repeated tile picks one of the block's weighted model variants.
        var choices = variant != null && Bool(block, "randomize") && (obj.TileX > 1 || obj.TileY > 1 || obj.TileZ > 1)
            ? BlockRegistry.GetImportVariants(name, "")
                .Where(v => string.Equals(v.StateKey ?? v.VariantKey, variant.StateKey ?? variant.VariantKey, StringComparison.Ordinal) &&
                            string.IsNullOrEmpty(v.CemPath) && v.TopHalf == null).ToList()
            : [];
        if (gl != null && variant != null && choices.Count > 1 && variant.TopHalf == null)
        {
            for (int y = 0; y < obj.TileY; y++)
                for (int z = 0; z < obj.TileZ; z++)
                    for (int x = 0; x < obj.TileX; x++)
                    {
                        uint hash = unchecked((uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)(z * 83492791));
                        hash ^= hash >> 13; hash = unchecked(hash * 0x5bd1e995); hash ^= hash >> 15;
                        AddMeshes(choices[(int)(hash % (uint)choices.Count)], new vec3(x, y, z), 1, 1, 1);
                    }
        }
        else if (gl != null && variant != null)
        {
            AddMeshes(variant, vec3.Zero);
            if (variant.TopHalf != null)
                AddMeshes(variant.TopHalf, new vec3(variant.PartOffsetX, variant.PartOffsetY, variant.PartOffsetZ));
        }
        return obj;

        void AddMeshes(BlockVariantEntry entry, vec3 offset, int tx = 0, int ty = 0, int tz = 0)
        {
            int meshTileX = tx > 0 ? tx : obj.TileX, meshTileY = ty > 0 ? ty : obj.TileY, meshTileZ = tz > 0 ? tz : obj.TileZ;
            var resolved = string.IsNullOrEmpty(entry.ModelPath) ? null : BlockRegistry.ResolveModel(entry.ModelPath, "", name);
            var meshes = MobHeadBlockMesh.GetModelName(name) != null
                ? MobHeadBlockMesh.Build(gl, name, entry, tileX: meshTileX, tileY: meshTileY, tileZ: meshTileZ)
                : !string.IsNullOrEmpty(entry.CemPath)
                ? CemLoader.Load(gl, entry.CemPath, MinecraftDataLoader.GetVersionRoot(), "")
                : resolved != null
                    ? MinecraftModelMesh.Build(gl, resolved, entry.RotationX, entry.RotationY,
                        blockName: name, tileX: meshTileX, tileY: meshTileY, tileZ: meshTileZ)
                    : new List<Mesh>();
            // CEM does not repeat geometry, so retain the imported repeat-frame displacement.
            var shift = string.IsNullOrEmpty(entry.CemPath) ? offset
                : offset + (new vec3(obj.TileX, obj.TileY, obj.TileZ) - vec3.Ones) * 0.5f;
            foreach (var mesh in meshes)
            {
                for (int i = 0; i < mesh.Vertices.Count; i++) mesh.Vertices[i] += shift;
                mesh.Upload();
                obj.AddMesh(mesh);
            }
        }
    }

    private static MiBoneSceneObject? CreateBodypart(MineImatorLoader loader, GL gl,
        MiTemplate template, MiTimeline timeline, IReadOnlyDictionary<string, MiResource> resources,
        string directory, Action<string>? warning)
    {
        var definition = template.ModelDefinition;
        string modelRef = template.Model;
        if (string.IsNullOrEmpty(modelRef)) modelRef = Text(definition, "name");
        string modelPath;
        if (resources.TryGetValue(modelRef ?? "", out var resource))
            modelPath = Path.Combine(directory ?? "", resource.Filename);
        else if (ResolveBuiltinModelPath(template) is { Length: > 0 } builtin)
            modelPath = builtin;
        else
            modelPath = Path.Combine(directory ?? "", modelRef ?? "");
        if (!File.Exists(modelPath)) return null;
        modelPath = ArmorModelBuilder.PrepareImport(template, modelPath);
        var model = loader.LoadModel(modelPath);
        if (model == null) return null;
        var characterObject = loader.CreateCharacterFromModel(model);
        string partName = Text(definition, "part_name");
        if (string.IsNullOrEmpty(partName)) partName = timeline.ModelPartName;
        var bone = characterObject?.BoneObjects.Values.OfType<MiBoneSceneObject>()
            .FirstOrDefault(b => string.Equals(b.BoneName, partName, StringComparison.OrdinalIgnoreCase));
        if (bone == null) return null;
        bone.Parent?.RemoveChild(bone);
        foreach (var child in bone.Children.ToArray()) bone.RemoveChild(child);
        bone.SetLocalPosition(vec3.Zero);
        bone.CommitBasePose();
        bone.SourceAssetPath = modelPath;
        bone.TextureOverridePath = TexturePath(template.ModelTex, resources, directory, template.Name, warning);
        if (gl != null && File.Exists(bone.TextureOverridePath))
            MineImatorLoader.ApplyTextureOverrideToScene(bone,
                loader.LoadTextureFromFile(bone.TextureOverridePath, makeSquare: true));

        // The headless loader cannot build meshes, but regeneration still needs the original shapes.
        if (gl == null)
        {
            vec3 modelScale = model.Scale is { Length: >= 3 }
                ? new vec3(model.Scale[0], model.Scale[1], model.Scale[2]) : vec3.Ones;
            RegisterShapes(model.Parts, modelScale);
        }
        return bone;

        bool RegisterShapes(List<MiPart> parts, vec3 scale)
        {
            foreach (var part in parts)
            {
                vec3 accumulated = scale * (part.Scale is { Length: >= 3 }
                    ? new vec3(part.Scale[0], part.Scale[1], part.Scale[2]) : vec3.Ones);
                if (string.Equals(part.Name, partName, StringComparison.OrdinalIgnoreCase))
                {
                    if (part.Shapes != null)
                        for (int i = 0; i < part.Shapes.Count; i++)
                            if (part.Shapes[i].Visible)
                                bone.RegisterShapeData(new BoneShapeData
                                {
                                    PartName = part.Name, ShapeIndex = i, Shape = part.Shapes[i], Model = model,
                                    AccumulatedScale = accumulated, ModelBendStyle = characterObject!.ModelBendStyle,
                                    TextureSize = part.TextureSize ?? model.TextureSize, DoubleSided = part.Backfaces,
                                    PartColorBlend = bone.ColorBlend, PartColorMix = bone.ColorMix,
                                    PartColorBlendAmount = bone.ColorBlendAmount, PartColorAlpha = bone.ColorAlpha,
                                    PartDepth = bone.Depth
                                });
                    return true;
                }
                if (part.Parts != null && RegisterShapes(part.Parts, accumulated)) return true;
            }
            return false;
        }
    }

    private static string TexturePath(string reference, IReadOnlyDictionary<string, MiResource> resources,
        string directory, string? templateName, Action<string>? warning)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference is "null" or "default") return "";
        if (resources.TryGetValue(reference, out var resource))
        {
            if (resource.IsPack)
            {
                MiObjectFeatureMapper.Report(
                    $"MIObject template '{templateName}' resource pack '{reference}' is not an image texture and was not applied.",
                    warning);
                return "";
            }
            reference = resource.Filename;
        }
        return string.IsNullOrWhiteSpace(reference) ? "" : Path.GetFullPath(Path.Combine(directory ?? "", reference));
    }

    private static JsonElement? Property(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } && element.Value.TryGetProperty(name, out var value)
            ? value : null;

    private static string Text(JsonElement? element, string name) => Property(element, name)?.ToString() ?? "";

    private static float Scalar(JsonElement? value, float fallback) =>
        float.TryParse(value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float number) &&
        float.IsFinite(number) ? number : fallback;

    private static float Number(JsonElement? element, string name, float fallback) =>
        Scalar(Property(element, name), fallback);

    private static bool Bool(JsonElement? element, string name, bool fallback = false)
    {
        var value = Property(element, name);
        if (bool.TryParse(value?.ToString(), out bool result)) return result;
        return Scalar(value, fallback ? 1 : 0) != 0;
    }
}
