using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static MiObject MiDocument(string json) =>
        JsonSerializer.Deserialize(json, AppJsonContext.Default.MiObject)!;

    private static object MiInterpolate(Timeline timeline, SceneObject obj, string path, int frame) =>
        typeof(Timeline).GetMethod("InterpolateKeyframes", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(timeline, [obj.Keyframes[path].Select(k => new TimelineKeyframe
            {
                Frame = k.Frame, Value = k.Value, InterpolationType = k.InterpolationType
            }).ToList(), path, frame])!;

    private const string MiPathDocument = """
        {
          "templates": [],
          "timelines": [
            {"id":"follower","type":"folder","name":"Follower",
             "default_values":{"PATH_OBJ":"curve","PATH_OFFSET":16},
             "keyframes":{"5":{"PATH_OFFSET":32,"TRANSITION":"easeinquad"},"15":{}}},
            {"id":"curve","type":"path","name":"Curve",
             "path":{"closed":false,"smooth":false,"shape":"round","shape_radius":8,
                     "shape_detail":8,"shape_tex_length":32,"shape_tex_mapped":true},
             "keyframes":{}},
            {"id":"start","type":"path_point","name":"Start","parent":"curve",
             "default_values":{"PATH_POINT_ANGLE":30,"PATH_POINT_SCALE":2},"keyframes":{"0":{},"10":{"PATH_POINT_ANGLE":90}}},
            {"id":"end","type":"pathpoint","name":"End","parent":"curve",
             "default_values":{"POS_Y":160},"keyframes":{}}
          ]
        }
        """;

    private static void MiImportPaths(Fixture f)
    {
        string file = f.File("paths.miobject", MiPathDocument);
        var loader = new MineImatorLoader();
        var source = loader.LoadMiObject(file);
        var root = loader.CreateSceneFromMiObject(source);
        var path = root.Children.OfType<PathSceneObject>().Single();
        var follower = root.Children.Single(o => o.Name == "Follower");
        Equal(PathShape.Tube, path.Settings.Shape, "Typed path shape");
        Near(0.5f, path.Settings.Radius, "Path radius in block units");
        Near(2f, path.Settings.TextureLength, "Path texture length in block units");
        Equal(8, path.Settings.Sides, "Path ring detail");
        Near(10f, path.Length, "Imported control-point length");
        Equal(2, path.Children.Count, "No generated default points");
        Check(path.Children.All(p => p is PathPointSceneObject), "Typed path points including legacy alias");
        Near(30f, ((PathPointSceneObject)path.Children[0]).PathPointAngle, "Default point angle");
        Near(2f, ((PathPointSceneObject)path.Children[0]).PathPointScale, "Default point scale");
        Equal(path.ObjectId, follower.PathFollowObjectId, "Forward reference resolves");
        Equal(path.ObjectId, (string)follower.Keyframes["path_follow.target"][0].Value, "Reference track remapped");
        Near(2f, follower.PathFollowOffset, "First pose before first key");
        Equal(0, follower.Keyframes["path_follow.offset"][0].Frame, "Held start pose");
        Near(1f, Convert.ToSingle(follower.Keyframes["path_follow.offset"][^1].Value), "Omitted offset returns to default");
        Equal("easeinquad", follower.Keyframes["path_follow.offset"][1].InterpolationType, "Easing preserved");
        var timeline = new Timeline();
        timeline.LoadKeyframesForAllObjects(new[] { root }.Concat(root.GetAllDescendants()));
        timeline.SetPropertyValue(follower, "path_follow.offset", MiInterpolate(timeline, follower, "path_follow.offset", 10));
        Near(1.75f, follower.PathFollowOffset, "Quadratic interpolation");
        var second = loader.CreateSceneFromMiObject(source);
        var secondPath = second.Children.OfType<PathSceneObject>().Single();
        Check(secondPath.ObjectId != path.ObjectId, "Repeated imports have independent IDs");
        Equal(secondPath.ObjectId, second.Children.Single(o => o.Name == "Follower").PathFollowObjectId, "Second import reference");
        var remapped = new Dictionary<string, string> { [path.ObjectId] = "replacement" };
        ProjectSceneSerializer.RemapObjectReferences(follower, remapped);
        Equal("replacement", follower.PathFollowObjectId, "Persistent reference remapping");
        Equal("replacement", (string)follower.Keyframes["path_follow.target"][0].Value, "Persistent track remapping");
    }

    private static void MiImportStatic(Fixture f)
    {
        var source = MiDocument("""
            {"templates":[],"timelines":[
              {"id":"point","type":"path_point","animated":false,
               "default_values":{"POS_X":16,"PATH_POINT_SCALE":1},
               "current_values":{"POS_X":48,"PATH_POINT_SCALE":3,"PATH_POINT_ANGLE":45},
               "keyframes":{"0":{"POS_X":160,"PATH_POINT_SCALE":9}}}
            ]}
            """);
        var point = (PathPointSceneObject)new MineImatorLoader().CreateSceneFromMiObject(source).Children.Single();
        Near(3f, point.Position.x, "Static current transform overrides retained keys");
        Near(3f, point.PathPointScale, "Static current scale");
        Near(45f, point.PathPointAngle, "Static current angle");
        Equal(0, point.Keyframes.Count, "Static objects do not acquire animated tracks");
        source = MiDocument("""{"timelines":[{"id":"bad","type":"path","path":{"shape_radius":0}}]}""");
        Reject(() => new MineImatorLoader().CreateSceneFromMiObject(source), "Invalid imported radius must be surfaced");
    }

    private static void MiImportShapes(Fixture f)
    {
        var source = MiDocument("""
            {"templates":[
              {"id":"icosphere-template","type":"icosphere",
               "shape":{"subdivision":3,"morph":-0.75,"smooth":false}},
              {"id":"torus-template","type":"torus",
               "shape":{"detail":20,"major_size":1.5,"minor_size":0.25,"smooth":false,
                        "ring_detail":32,"tex_hrepeat":2,"tex_vmirror":true}},
              {"id":"surface-template","type":"surface","shape":{"ring_detail":32}}
             ],
             "timelines":[
              {"id":"ico","type":"icosphere","temp":"icosphere-template","name":"Faceted"},
              {"id":"ring","type":"torus","temp":"torus-template","name":"Ring",
               "glow":false,"glow_texture":true,"only_render_glow":false,
               "glint_mode":0,"glint_scale":1,"glint_speed":1,"glint_strength":1,"glint_tex":"default",
               "alpha_mode":2,"object_tag":"Main"},
              {"id":"surface","type":"surface","temp":"surface-template","name":"Surface"}
             ]}
            """);
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        Equal(0, warnings.Count, "Simply Upscaled shape settings map without warnings");
        var ico = root.Children.Single(o => o.ObjectType == "Icosphere");
        Equal(3, ico.PrimitiveIcosphereSubdivision, "Icosphere subdivision imports");
        Near(-0.75f, ico.PrimitiveIcosphereMorph, "Icosphere morph imports");
        Check(!ico.PrimitiveSphereSmooth, "Icosphere shading imports");
        var torus = root.Children.Single(o => o.ObjectType == "Torus");
        Equal(20, torus.PrimitiveRadialSegments, "Torus detail imports");
        Near(1.5f, torus.PrimitiveTorusMajorRadius, "Torus major radius imports");
        Near(0.25f, torus.PrimitiveTorusMinorRadius, "Torus minor radius imports");
        Check(!torus.PrimitiveRadialSmooth, "Torus shading imports");
        Near(2f, torus.MaterialSettings.TextureRepeat.x, "Torus UV repeat imports");
        Check(torus.MaterialSettings.TextureMirror.y, "Torus UV mirror imports");
        Equal("Plane", root.Children.Single(o => o.Name == "Surface").ObjectType,
            "Surface with ignored ring detail imports");

        var unknownShape = MiDocument("""
            {"templates":[{"id":"surface-template","type":"surface",
                           "shape":{"ring_detail":32,"mystery_detail":7}}],
             "timelines":[{"id":"surface","type":"surface","temp":"surface-template"}]}
            """);
        warnings.Clear();
        new MineImatorLoader().CreateSceneFromMiObject(unknownShape, warning: warnings.Add);
        Equal(1, warnings.Count, "Unknown shape settings still produce a warning");
        Check(warnings.Single().Contains("shape setting 'mystery_detail'"),
            "Unknown shape warning identifies the unsupported setting");

        var saved = ProjectSceneSerializer.SerializeObjectForLibrary(torus);
        Equal(20, saved.PrimitiveRadialSegments, "Torus detail serializes");
        Near(1.5f, saved.PrimitiveTorusMajorRadius, "Torus major radius serializes");
        var json = JsonSerializer.Serialize(saved, AppJsonContext.Default.ProjectSceneObjectEntry);
        var restored = JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectSceneObjectEntry)!;
        Near(0.25f, restored.PrimitiveTorusMinorRadius, "Torus minor radius survives object JSON");
        Near(-0.75f, ProjectSceneSerializer.SerializeObjectForLibrary(ico).PrimitiveIcosphereMorph,
            "Icosphere morph survives object serialization");

        var enabledDefaults = MiDocument("""
            {"timelines":[{"id":"glint","type":"folder","name":"Glint",
              "glint_mode":1,"glint_scale":1.5,"glint_speed":0.75,"glint_strength":1.25,
              "glint_tex":"default"}]}
            """);
        warnings.Clear();
        var glint = new MineImatorLoader().CreateSceneFromMiObject(enabledDefaults, warning: warnings.Add).Children.Single();
        Equal(MaterialGlintMode.Item, glint.MaterialSettings.GlintMode, "MI item glint mode imports");
        Near(1.5f, glint.MaterialSettings.GlintScale, "MI glint scale imports");
        Near(0.75f, glint.MaterialSettings.GlintSpeed, "MI glint speed imports");
        Near(1.25f, glint.MaterialSettings.GlintStrength, "MI glint strength imports");
        Check(string.IsNullOrEmpty(glint.MaterialSettings.GlintTexturePath), "MI default glint texture resolves to the vanilla mode texture");
        Equal(0, warnings.Count, "Supported glint settings import without warnings");
    }

    private static void MiImportBackground(Fixture f)
    {
        const string backgroundJson = """
            {"templates":[],"timelines":[
              {"id":"background","type":"background","name":"Environment",
               "default_values":{"ENV_SKY_COLOR":"#FF0000","ENV_FOG_COLOR":102,"ENV_FOG_OBJECT_COLOR":5649426,"ENV_FOG_DISTANCE":100,"ENV_GROUND_SHOW":true,"ENV_SKY_TIME":45},
               "keyframes":{"5":{"ENV_SKY_COLOR":"#0000FF","ENV_FOG_COLOR":"#A1B2C3","ENV_FOG_DISTANCE":200,"ENV_GROUND_SHOW":false,"TRANSITION":"easeinquad"},
                            "15":{"ENV_SKY_TIME":90}}}
            ]}
            """;
        var source = MiDocument(backgroundJson);
        Equal(0, new MineImatorLoader().CreateSceneFromMiObject(source).Children.Count, "Environment is not a placeholder");
        var tracks = MiObjectFeatureMapper.BackgroundTracks(source);
        var bgSource = MiDocument(backgroundJson.Replace("ENV_", "BG_", StringComparison.Ordinal));
        var bgTracks = MiObjectFeatureMapper.BackgroundTracks(bgSource);
        Check(tracks.Keys.All(key => tracks[key].Select(k => k.Value).SequenceEqual(bgTracks[key].Select(k => k.Value))),
            "Source BG-prefixed channels match legacy ENV aliases");
        Equal(3, tracks["FogDistance"].Count, "Held first background pose");
        Equal("200", tracks["FogDistance"][0].Value, "First background value held before frame 5");
        Equal("100", tracks["FogDistance"][^1].Value, "Sparse background key restores default, not previous pose");
        Equal("easeinquad", tracks["FogDistance"][1].InterpolationType, "Background easing");
        Check(tracks["FloorVisible"].All(k => k.Discrete), "Background toggles discrete");
        Equal("0", tracks["SkyHorizonDay.0"][0].Value, "RGB red component");
        Equal("1", tracks["SkyHorizonDay.2"][0].Value, "RGB blue component");
        Near(161f / 255f, Convert.ToSingle(tracks["FogColor.0"][0].Value, CultureInfo.InvariantCulture), "Hex background color remains RGB");
        Near(102f / 255f, Convert.ToSingle(tracks["FogColor.0"][^1].Value, CultureInfo.InvariantCulture), "Sparse background color key restores numeric default");
        Near(18f / 255f, Convert.ToSingle(tracks["ObjectFogColor.0"][0].Value, CultureInfo.InvariantCulture), "Packed background color red uses low byte");
        Near(52f / 255f, Convert.ToSingle(tracks["ObjectFogColor.1"][0].Value, CultureInfo.InvariantCulture), "Packed background color green uses middle byte");
        Near(86f / 255f, Convert.ToSingle(tracks["ObjectFogColor.2"][0].Value, CultureInfo.InvariantCulture), "Packed background color blue uses high byte");
        Near(-6f, float.Parse(tracks["SkyTime"][^1].Value, CultureInfo.InvariantCulture), "Degree sky time converts to the native orbit");
        var saved = ProjectManager.Instance.Manifest.Settings;
        try
        {
            ProjectManager.Instance.Manifest.Settings = new();
            var panel = new PropertiesPanel { Timeline = new Timeline() };
            panel.ImportMineImatorBackground(source);
            Near(200f, panel.FogDistance, "Import immediately applies background values");
            Check(!panel.FloorVisible, "Import applies toggle");
            Near(90f, panel.SunAngle[0], "Native noon orbit anchor");
            Near(270f, panel.MoonAngle[0], "Moon stays opposite the sun");
            Near(135f, panel.SunAngle[1], "Default source azimuth converts to native coordinates");
            Near(-3f, panel.SkyTime, "Omitted source time uses default 45 degrees");
            var direction = (vec3)typeof(Viewport).GetMethod("DirectionFromEuler", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [new[] { panel.SunAngle[0] + panel.SkyTime * 15f, panel.SunAngle[1], panel.SunAngle[2] }])!;
            Near(MathF.Sqrt(0.5f), direction.y, "Source daytime remains above the native horizon");
            typeof(PropertiesPanel).GetMethod("ApplyBackgroundAnimation", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(panel, [10]);
            Near(175f, panel.FogDistance, "Background uses source quadratic curve");
            Near(0.25f, panel.SkyHorizonDay[0], "Background color uses source curve");
            Check(!panel.FloorVisible, "Toggle holds until next key");
            var settings = ProjectManager.Instance.Manifest.Settings;
            var json = JsonSerializer.Serialize(ProjectManager.Instance.Manifest, AppJsonContext.Default.ProjectManifest);
            var restored = JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectManifest)!;
            Equal("easeinquad", restored.Settings.BackgroundKeyframes["FogDistance"][1].InterpolationType, "Easing survives project JSON");
            Equal(settings.BackgroundKeyframes.Count, restored.Settings.BackgroundKeyframes.Count, "Background tracks persist");
            var old = JsonSerializer.Deserialize("""{"Frame":0,"Value":"1"}""", AppJsonContext.Default.ProjectBackgroundKeyframeEntry)!;
            Equal("linear", old.InterpolationType, "Old projects retain linear interpolation");
        }
        finally
        {
            ProjectManager.Instance.Manifest.Settings = saved;
        }

        var invalidColor = MiDocument("""{"timelines":[{"id":"background","type":"background","name":"Environment","default_values":{"ENV_FOG_COLOR":16777216}}]}""");
        bool invalidColorRejectedWithContext = false;
        try
        {
            MiObjectFeatureMapper.BackgroundTracks(invalidColor);
        }
        catch (InvalidDataException ex)
        {
            invalidColorRejectedWithContext = ex.Message.Contains("ENV_FOG_COLOR", StringComparison.Ordinal);
        }
        Check(invalidColorRejectedWithContext, "Out-of-range background colors reject with channel context");
    }

    private static void MiImportParticles(Fixture f)
    {
        foreach (string file in ParticlePreset.EnumerateFiles(Path.Combine(ParticleDataRoot(), "Particles")))
        {
            var preset = ParticlePreset.Load(file);
            var document = new JsonObject
            {
                ["templates"] = new JsonArray(new JsonObject
                {
                    ["id"] = "spawner", ["type"] = "particle_spawner",
                    ["particles"] = preset.Settings.DeepClone()
                }),
                ["timelines"] = JsonNode.Parse("""
                    [{"id":"emitter","type":"particle_spawner","temp":"spawner","name":"Emitter",
                      "default_values":{"CUSTOM_SEED":true,"SEED":42,"SPAWN":true,"FREEZE":false,"ATTRACTOR":"target","FORCE":2},
                      "keyframes":{"0":{},"10":{"SPAWN":false,"FREEZE":true,"ATTRACTOR":null}}},
                     {"id":"target","type":"folder","name":"Target"}]
                    """)
            };
            foreach (var template in (preset.Document["templates"] as JsonArray ?? []).OfType<JsonObject>())
                document["templates"]!.AsArray().Add(template.DeepClone());
            var source = MiDocument(document.ToJsonString());
            var warnings = new List<string>();
            var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
            var spawner = root.Children.OfType<ParticleSpawnerSceneObject>().Single();
            Check(spawner.Preset != null, $"Embedded preset: {file}");
            Check(JsonNode.DeepEquals(preset.Settings, spawner.Preset!["particles"]), "Original particle ranges preserved");
            Equal(42, spawner.Seed, "Imported deterministic seed");
            Equal(root.Children.Single(o => o.Name == "Target").ObjectId, spawner.AttractorObjectId, "Attractor reference remapped");
            Near(2f, spawner.AttractorForce, "Attractor strength");
            Equal(0, warnings.Count, "Supported preset imports without warnings");
            var timeline = new Timeline();
            timeline.LoadKeyframesForAllObjects(root.GetAllDescendants());
            Equal("", (string)MiInterpolate(timeline, spawner, "particle.attractor_target", 10), "Explicit null clears reference");
            timeline.SetPropertyValue(spawner, "particle.freeze", MiInterpolate(timeline, spawner, "particle.freeze", 10));
            Check(spawner.Freeze, "Particle freeze track wired");
            var ids = new Dictionary<string, string> { [spawner.AttractorObjectId] = "remapped-attractor" };
            ProjectSceneSerializer.RemapObjectReferences(spawner, ids);
            Equal("remapped-attractor", spawner.AttractorObjectId, "Attractor remaps for clones/imports");
            Equal("remapped-attractor", (string)spawner.Keyframes["particle.attractor_target"][0].Value, "Attractor track remaps");
        }
    }

    private static void MiImportParticlePathRegion(Fixture f)
    {
        var source = MiDocument("""
            {"templates":[{"id":"spawner","type":"particle_spawner",
                           "particles":{"spawn_constant":false,"spawn_amount":4,"spawn_region_use":true,
                                      "spawn_region_type":"path","spawn_region_path":"curve",
                                      "spawn_region_path_radius":0,"destroy_at_time":false,
                                      "types":[{"temp_type":"template"}]}}],
             "timelines":[
              {"id":"emitter","type":"particle_spawner","temp":"spawner","name":"Emitter"},
              {"id":"curve","type":"path","name":"Curve",
               "path":{"closed":false,"smooth":false,"shape":"none","shape_radius":8},"keyframes":{}},
              {"id":"start","type":"path_point","parent":"curve","keyframes":{}},
              {"id":"end","type":"path_point","parent":"curve","default_values":{"POS_Y":160},"keyframes":{}}
             ]}
            """);
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        var spawner = root.Children.OfType<ParticleSpawnerSceneObject>().Single();
        var path = root.Children.OfType<PathSceneObject>().Single();
        Equal(0, warnings.Count, "Path region imports without warnings");
        Equal(path.ObjectId, spawner.SpawnRegionPathObjectId, "Path region reference resolves");
        var simulation = new ParticlePresetSimulation(new ParticlePreset(spawner.Preset!), 1)
        {
            PathRegion = new ParticlePathRegion(path.Samples, path.GetWorldMatrixNoPivot(), path.Settings.Closed)
        };
        simulation.Advance(1f / 60f, true, new vec3(100, 100, 100), mat4.Identity);
        Equal(4, simulation.Particles.Count, "Burst spawns the requested amount");
        vec3 a = (path.GetWorldMatrixNoPivot() * new vec4(path.Samples[0].Position, 1)).xyz;
        vec3 b = (path.GetWorldMatrixNoPivot() * new vec4(path.Samples[^1].Position, 1)).xyz;
        vec3 axis = (b - a).Normalized;
        foreach (var particle in simulation.Particles)
        {
            vec3 offset = particle.Position - a;
            Near(0f, (offset - axis * vec3.Dot(offset, axis)).Length, "Particle lies on the path");
        }
        float span = simulation.Particles.Max(p => vec3.Dot(p.Position - a, axis)) -
            simulation.Particles.Min(p => vec3.Dot(p.Position - a, axis));
        Check(span > 0.5f * (b - a).Length, "Burst particles spread along the path");
    }

    private static void MiImportWarnings(Fixture f)
    {
        var source = MiDocument("""
            {"templates":[{"id":"unsupported","type":"particle_spawner",
                           "particles":{"spawn_region_type":"box","types":[{"temp_type":"sheet"}]}}],
             "timelines":[{"id":"bad","type":"particle_spawner","temp":"unsupported","name":"Unsupported emitter"},
                          {"id":"good","type":"folder","name":"Retained"},
                          {"id":"missing","type":"folder","default_values":{"PATH_OBJ":"not-exported"}}]}
            """);
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        Equal(3, root.Children.Count, "Unsupported particles do not discard other objects");
        Equal("Placeholder", root.Children.Single(o => o.Name == "Unsupported emitter").ObjectType, "Unsupported emitter retained");
        Check(warnings.Any(w => w.Contains("sheet")) && warnings.Any(w => w.Contains("not-exported")),
            "Unsupported features and unresolved references are reported");
    }

    private static void MiImportNativeObjects(Fixture f)
    {
        var source = MiDocument("""
            {"templates":[{"id":"text-template","type":"text","text":{"3d":true,"face_camera":true}}],
             "timelines":[
              {"id":"lamp","type":"spot_light","name":"Lamp","shadows":false,
               "default_values":{"LIGHT_RANGE":160,"LIGHT_STRENGTH":2,"LIGHT_SPOT_RADIUS":60,"LIGHT_SPOT_SHARPNESS":0.75},
               "keyframes":{"5":{"LIGHT_COLOR":"#FF8000","LIGHT_SPECULAR_STRENGTH":0.4},"15":{"LIGHT_RANGE":320}}},
              {"id":"area","type":"area_light","name":"Area","default_values":{"LIGHT_AREA_SIZE_X":32,
                   "LIGHT_AREA_SIZE_Z":8,"LIGHT_RANGE":64},"keyframes":{"10":{"LIGHT_AREA_SIZE_X":64}}},
              {"id":"default-area","type":"area_light","name":"Default Area"},
              {"id":"camera","type":"camera","name":"Camera",
               "default_values":{"CAM_FOV":60,"CAM_BLADE_AMOUNT":6,"CAM_CLIP_NEAR":2,
                   "CAM_LIGHT_MANAGEMENT":true,"CAM_TONEMAPPER":4,"CAM_EXPOSURE":2,"CAM_GAMMA":2.4,
                   "CAM_BLOOM":true,"CAM_BLOOM_INTENSITY":0.75,"CAM_BLOOM_BLEND_MODE":"screen",
                   "CAM_OUTLINE":true,"CAM_ROTATE_DISTANCE":48},
               "keyframes":{"5":{"RGB_MUL":"#FF0000","CAM_FOV":80,"ROT_Z":90},"15":{"CAM_BLOOM":false,"CAM_OUTLINE":false}}},
              {"id":"camera-child","type":"folder","parent":"camera","default_values":{"POS_X":16},"keyframes":{"0":{},"15":{}}},
              {"id":"text","type":"text","temp":"text-template","text":"Base caption",
               "default_values":{"TEXT_HALIGN":"left","TEXT_VALIGN":"top","TEXT_AA":true},
               "keyframes":{"0":{"TEXT":"First caption"},"10":{"TEXT":"Second caption"}}}
             ]}
            """);
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        Equal(0, warnings.Count, "Native object channels map without losses");
        var light = root.Children.OfType<LightSceneObject>().Single(candidate => candidate.Type == LightType.Spot);
        Equal(LightType.Spot, light.Type, "Typed spot light");
        Check(!light.LightShadowEnabled, "Imported light shadow toggle");
        Near(10f, light.LightRange, "Light range in block units");
        Near(15f, light.LightSpotBlend, "Spot sharpness becomes angular falloff");
        Near(0.2f, light.LightSpecular, "Source specular one corresponds to native half");
        Near(128f / 255, light.LightColor.y, "Light RGB");
        var camera = root.Children.OfType<CameraSceneObject>().Single();
        var area = root.Children.OfType<LightSceneObject>().Single(candidate => candidate.Name == "Area");
        Near(4f, area.LightAreaWidth, "The first area-size key converts from 64 source pixels");
        Near(0.5f, area.LightAreaHeight, "Imported area height converts from 8 source pixels");
        var defaultArea = root.Children.OfType<LightSceneObject>().Single(candidate => candidate.Name == "Default Area");
        Near(1f, defaultArea.LightAreaWidth, "Area lights default to 16 source pixels wide");
        Near(1f, defaultArea.LightAreaHeight, "Area lights default to 16 source pixels high");
        Near(80f, camera.Fov, "First camera pose held");
        CameraDirection(vec3.UnitX);
        var cameraChild = camera.Children.Single();
        Near(-1, cameraChild.GetWorldMatrixNoPivot().m32, "Camera basis conversion preserves child placement");
        Near(0.125f, camera.Near, "Camera clipping in block units");
        Equal(6, camera.BladeCount, "Blade count is not converted to a boolean");
        Equal(7, camera.ColorManagementToneMapper, "AgX enum remapped by meaning");
        Near(1f, camera.ColorManagementExposure, "Exposure multiplier becomes stops");
        Check(camera.ColorManagementOverrideEnabled && camera.ColorManagementEnabled, "Camera-local color management");
        Near(0, camera.BlendColor.y, "Camera RGB multiplication affects output, not its pick mesh");
        var bloom = camera.Effects.Single(e => e.Type == CameraEffectType.Bloom);
        Near(75, bloom.Bloom.Intensity, "Bloom normalized strength becomes percentage");
        Equal(BloomBlendMode.Screen, bloom.Bloom.BlendMode, "Effect blend enums are not material blend enums");
        var outline = camera.Effects.Single(e => e.Type == CameraEffectType.Outline);
        Near(1, outline.Outline.ColorR, "Implicit upstream outline color is white");
        var text = root.Children.Single(o => o.ObjectType == "Text Mesh");
        Check(text.TextMeshExtruded && text.TextMeshFaceCamera, "Text geometry options");
        Equal("First caption", text.GetEffectiveTextMeshString(), "Initial caption");
        Equal(0, text.TextMeshHorizontalAlignment, "Text horizontal alignment");
        var viewport = new Viewport();
        var timeline = new Timeline { Viewport = viewport };
        viewport.SceneObjects.Add(root);
        timeline.LoadKeyframesForAllObjects(root.GetAllDescendants());
        Seek(15);
        Near(20, light.LightRange, "Actual timeline applies native light tracks");
        Near(4f, area.LightAreaWidth, "Area dimensions animate from imported source channels");
        Near(60, camera.Fov, "Sparse camera pose returns to source defaults");
        CameraDirection(vec3.UnitZ);
        Near(1, cameraChild.GetWorldMatrixNoPivot().m30, "Camera children retain their source basis after seeking");
        Check(!bloom.Enabled && !outline.Enabled, "Animated effect toggles reach render state");
        Equal("Second caption", text.GetEffectiveTextMeshString(), "Timeline changes text");
        Seek(0);
        Check(bloom.Enabled && outline.Enabled, "Backward seeking restores effects");
        Equal("First caption", text.GetEffectiveTextMeshString(), "Backward seeking restores text");
        Seek(15);
        Check(!CameraSceneObject.CloneEffect(bloom).Enabled, "Duplicating preserves disabled effects");
        var areaEntry = ProjectSceneSerializer.SerializeObjectForLibrary(area);
        var restoredArea = ProjectSceneSerializer.SpawnObjectFromEntry(areaEntry, viewport,
            new SpawnMenu { Viewport = viewport }) as LightSceneObject;
        Check(restoredArea is { Type: LightType.Area } && Math.Abs(restoredArea.LightAreaWidth - 4f) < 0.0001f &&
              Math.Abs(restoredArea.LightAreaHeight - 0.5f) < 0.0001f &&
              restoredArea.Keyframes.ContainsKey("light.area_width"),
            "Area light type, dimensions and animation survive project-object serialization");
        var saved = ProjectSceneSerializer.SerializeObjectForLibrary(camera);
        var json = JsonSerializer.Serialize(saved, AppJsonContext.Default.ProjectSceneObjectEntry);
        var restored = JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectSceneObjectEntry)!;
        Check(restored.CameraEffects.All(e => !e.Enabled), "Disabled effects persist");
        Equal(2, restored.Keyframes["camera.effect.0.enabled"].Count(k => k.Frame > 0),
            "Effect toggle tracks persist");

        void Seek(int frame)
        {
            typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, frame);
            timeline.ApplyKeyframesAtCurrentFrame();
        }

        void CameraDirection(vec3 expected)
        {
            vec3 direction = (camera.GetWorldMatrixNoPivot() * new vec4(0, 0, -1, 0)).xyz.Normalized;
            Near(expected, direction, "Camera uses the source forward direction");
        }
    }

    private static void MiImportEffectConversions(Fixture f)
    {
        var source = MiDocument("""
            {"timelines":[{"id":"camera","type":"camera",
             "default_values":{"CAM_COLOR_CORRECTION":true,"CAM_CONTRAST":0.25,"CAM_COLOR_HUE":0.5,
               "CAM_HEAT_DISTORTION":true,"CAM_HEAT_DISTORTION_STRENGTH":2,
               "CAM_CA":true,"CAM_CA_BLUR_AMOUNT":0.05,
               "CAM_BLACK_LINES":true,"CAM_BLACK_LINES_SIZE":0.7,
               "CAM_SHAKE":true,"CAM_SHAKE_MODE":1,"CAM_SHAKE_STRENGTH_X":16,
               "CAM_SHAKE_STRENGTH_Y":48,"CAM_SHAKE_STRENGTH_Z":32,
               "CAM_SHAKE_SPEED_X":2,"CAM_SHAKE_SPEED_Y":4,"CAM_SHAKE_SPEED_Z":3,
               "CAM_BRIGHTNESS":0.1,"CAM_COLOR_BURN":"#800000","CAM_VHS":true,
               "CAM_FX_VHS_DISTORTION":0.25,"CAM_FX_VHS_NOISE":0.75,
               "CAM_FX_VHS_SCANLINES":0.2,"CAM_FX_VHS_CHROMA_SHIFT":0.5},
             "keyframes":{"0":{},"10":{"CAM_SHAKE_MODE":0,"CAM_SHAKE_STRENGTH_X":90,
                 "CAM_SHAKE_STRENGTH_Z":180,"CAM_BLACK_LINES_SIZE":0.9,
                 "CAM_BLACK_LINES_ROTATION":60,"CAM_BLACK_LINES_OFFSET_Y":10,
                 "CAM_COLOR_BURN":"#0080FF","CAM_VHS":false,
                 "CAM_FX_VHS_DISTORTION":0.75,"CAM_FX_VHS_NOISE":0.25,
                 "CAM_FX_VHS_SCANLINES":0.5,"CAM_FX_VHS_CHROMA_SHIFT":0.9},"20":{}}}]}
            """);
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        var camera = (CameraSceneObject)root.Children.Single();
        var correction = camera.Effects.Single(e => e.Type == CameraEffectType.ColorCorrection).ColorCorrection;
        Near(125, correction.Contrast, "Source contrast is offset around one");
        Near(50, correction.Hue, "Source hue is expressed in hundreds of degrees");
        Near(0, correction.ColorBurn, "Source color burn does not set the percentage control");
        Near(0.5019608f, correction.BurnColorR, "Source color burn color red");
        Near(0, correction.BurnColorG, "Source color burn color green");
        string burnPath = $"camera.effect.{camera.Effects.IndexOf(camera.Effects.Single(e => e.Type == CameraEffectType.ColorCorrection))}.color_correction.";
        Check(!camera.Keyframes.ContainsKey(burnPath + "color_burn"), "Source burn color does not create a burn percentage track");
        foreach (var (component, initial, animated) in new[]
                 {
                     ("r", 128f / 255, 0f), ("g", 0f, 128f / 255), ("b", 0f, 1f)
                 })
        {
            var keys = camera.Keyframes[burnPath + "burn_color." + component];
            Equal(3, keys.Count, "Burn color keys include animated and default poses for " + component);
            Near(initial, Convert.ToSingle(keys[0].Value), "Initial burn color " + component);
            Near(animated, Convert.ToSingle(keys[1].Value), "Animated burn color " + component);
            Near(initial, Convert.ToSingle(keys[2].Value), "Sparse burn color restores its source default " + component);
        }
        var timeline = new Timeline { Viewport = new Viewport() };
        timeline.Viewport.SceneObjects.Add(root);
        timeline.LoadKeyframesForAllObjects(root.GetAllDescendants());
        Seek(5);
        Near(64f / 255, correction.BurnColorR, "Burn color interpolates red");
        Near(64f / 255, correction.BurnColorG, "Burn color interpolates green");
        Near(0.5f, correction.BurnColorB, "Burn color interpolates blue");
        var vhs = camera.Effects.Single(e => e.Type == CameraEffectType.Vhs);
        Seek(0);
        Near(25, vhs.Vhs.Distortion, "VHS source distortion fraction becomes a percentage");
        Near(75, vhs.Vhs.Noise, "VHS source noise fraction becomes a percentage");
        Near(20, vhs.Vhs.Scanlines, "VHS source scanline fraction becomes a percentage");
        Near(50, vhs.Vhs.ChromaShift, "VHS source chroma fraction becomes a percentage");
        Check(vhs.Enabled, "VHS toggle defaults on");
        Seek(5);
        Near(50, vhs.Vhs.Distortion, "VHS distortion interpolates to midpoint");
        Near(50, vhs.Vhs.Noise, "VHS noise interpolates to midpoint");
        Near(35, vhs.Vhs.Scanlines, "VHS scanlines interpolate to midpoint");
        Near(70, vhs.Vhs.ChromaShift, "VHS chroma shift interpolates to midpoint");
        Seek(10);
        Near(75, vhs.Vhs.Distortion, "VHS distortion imports exact source keyframes");
        Near(25, vhs.Vhs.Noise, "VHS noise imports exact source keyframes");
        Near(50, vhs.Vhs.Scanlines, "VHS scanlines import exact source keyframes");
        Near(90, vhs.Vhs.ChromaShift, "VHS chroma shift imports exact source keyframes");
        Check(!vhs.Enabled, "VHS toggle keyframes map to enabled state");
        Seek(5);
        Near(50, vhs.Vhs.Distortion, "VHS distortion interpolates");
        Near(50, vhs.Vhs.Noise, "VHS noise interpolates");
        Near(35, vhs.Vhs.Scanlines, "VHS scanlines interpolate");
        Near(70, vhs.Vhs.ChromaShift, "VHS chroma shift interpolates");
        Seek(20);
        Near(0.5019608f, correction.BurnColorR, "Sparse burn color returns to source red");
        Near(0, correction.BurnColorG, "Sparse burn color returns to source green");
        Near(0, correction.BurnColorB, "Sparse burn color returns to source blue");
        Seek(5);
        Near(64f / 255, correction.BurnColorG, "Backward seek restores interpolated burn color");
        Seek(0);
        Near(0, correction.ColorBurn, "Burn percentage remains disabled while seeking");
        var (persisted, _) = f.Roundtrip(camera);
        Near(0, persisted.Root.CameraEffects!.Single(e => e.Type == CameraEffectType.ColorCorrection).ColorCorrection.ColorBurn,
            "Burn percentage remains disabled after persistence");
        Equal(3, persisted.Root.Keyframes![burnPath + "burn_color.r"].Count, "Burn color animation persists");
        var noBurnRoot = new MineImatorLoader().CreateSceneFromMiObject(MiDocument("""
            {"timelines":[{"id":"camera","type":"camera",
             "default_values":{"CAM_COLOR_CORRECTION":true},"keyframes":{"0":{}}}]}
            """));
        var noBurnCamera = (CameraSceneObject)noBurnRoot.Children.Single();
        Near(0, noBurnCamera.Effects.Single(e => e.Type == CameraEffectType.ColorCorrection).ColorCorrection.ColorBurn,
            "Missing source burn color keeps native burn disabled");

        var benchmarkRoot = new MineImatorLoader().CreateSceneFromMiObject(MiDocument("""
            {"timelines":[{"id":"camera","type":"camera",
             "default_values":{"CAM_COLOR_CORRECTION":true},
             "keyframes":{"0":{"CAM_COLOR_BURN":"#EEF6FF"},
               "10":{"CAM_COLOR_BURN":"#FFF8EE"},
               "20":{"CAM_COLOR_BURN":"#EEF6FF"}}}]}
            """));
        var benchmarkCamera = (CameraSceneObject)benchmarkRoot.Children.Single();
        var benchmarkCorrection = benchmarkCamera.Effects.Single(e => e.Type == CameraEffectType.ColorCorrection).ColorCorrection;
        string benchmarkPath = "camera.effect.0.color_correction.";
        Near(0, benchmarkCorrection.ColorBurn, "Key-only benchmark colors do not set burn percentage");
        Check(!benchmarkCamera.Keyframes.ContainsKey(benchmarkPath + "color_burn"),
            "Key-only benchmark colors do not create a percentage track");
        foreach (var (component, first, second) in new[]
                 {
                     ("r", 238f / 255, 1f), ("g", 246f / 255, 248f / 255), ("b", 1f, 238f / 255)
                 })
        {
            var keys = benchmarkCamera.Keyframes[benchmarkPath + "burn_color." + component];
            Equal(3, keys.Count, "Key-only benchmark color keys survive for " + component);
            Near(first, Convert.ToSingle(keys[0].Value), "Benchmark initial burn color " + component);
            Near(second, Convert.ToSingle(keys[1].Value), "Benchmark animated burn color " + component);
            Near(first, Convert.ToSingle(keys[2].Value), "Benchmark final burn color " + component);
        }
        var benchmarkTimeline = new Timeline { Viewport = new Viewport() };
        benchmarkTimeline.Viewport.SceneObjects.Add(benchmarkRoot);
        benchmarkTimeline.LoadKeyframesForAllObjects(benchmarkRoot.GetAllDescendants());
        SeekBenchmark(5);
        Near(246.5f / 255, benchmarkCorrection.BurnColorR, "Key-only benchmark red interpolates");
        Near(247f / 255, benchmarkCorrection.BurnColorG, "Key-only benchmark green interpolates");
        Near(246.5f / 255, benchmarkCorrection.BurnColorB, "Key-only benchmark blue interpolates");
        SeekBenchmark(0);
        var (benchmarkPersisted, _) = f.Roundtrip(benchmarkCamera);
        Near(0, benchmarkPersisted.Root.CameraEffects!.Single(e => e.Type == CameraEffectType.ColorCorrection).ColorCorrection.ColorBurn,
            "Key-only benchmark keeps percentage disabled after persistence");
        Equal(3, benchmarkPersisted.Root.Keyframes![benchmarkPath + "burn_color.r"].Count,
            "Key-only benchmark RGB animation persists");
        Near(2, camera.Effects.Single(e => e.Type == CameraEffectType.HeatDistort).HeatDistort.Strength,
            "Heat strength is already a percentage in both renderers");
        var aberration = camera.Effects.Single(e => e.Type == CameraEffectType.ChromaticAberration).ChromaticAberration;
        Near(-3, aberration.RedOffset, "Source channel shrink becomes a signed native radial offset");
        Check(aberration.DistortRgb, "Source scaling is radial, not a constant horizontal shift");
        Near(0, aberration.BlurAmount, "Spectral blur is not replaced with unrelated spatial blur");
        var bars = camera.Effects.Single(e => e.Type == CameraEffectType.CinematicBars);
        Near(20, bars.CinematicBars.Size, "Source offscreen bars become visible per-edge thickness");
        var shake = camera.Effects.Single(e => e.Type == CameraEffectType.CameraShake);
        Equal(CameraShakeMode.Positional, shake.Shake.Mode, "Source positional mode");
        Near(new vec3(1, 2, 3), shake.Shake.Strength, "Positional shake units and axes");
        Near(new vec3(2, 3, 4), shake.Shake.Speed, "Shake noise axes follow strength axes");
        int shakeIndex = camera.Effects.IndexOf(shake), barsIndex = camera.Effects.IndexOf(bars);
        Near(MathF.PI, Convert.ToSingle(camera.Keyframes[$"camera.effect.{shakeIndex}.shake.strength.x"].Single(k => k.Frame == 10).Value),
            "Source yaw strength becomes radians");
        Near(MathF.PI / 2, Convert.ToSingle(camera.Keyframes[$"camera.effect.{shakeIndex}.shake.strength.y"].Single(k => k.Frame == 10).Value),
            "Source pitch strength becomes radians");
        Near(0, Convert.ToSingle(camera.Keyframes[$"camera.effect.{shakeIndex}.shake.strength.z"].Single(k => k.Frame == 10).Value),
            "Unsupported roll is not silently turned into yaw");
        Near(5, Convert.ToSingle(camera.Keyframes[$"camera.effect.{barsIndex}.cinematic_bars.offset"].Single(k => k.Frame == 10).Value),
            "Rotated source offset is projected onto the bar normal");
        Check(warnings.Any(w => w.Contains("native noise")) &&
              warnings.Any(w => w.Contains("CAM_BRIGHTNESS")) && !warnings.Any(w => w.Contains("CAM_VHS")) &&
              !warnings.Any(w => w.Contains("CAM_COLOR_BURN")),
            "Approximate and unmapped rendering features are reported explicitly");

        void Seek(int frame)
        {
            typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, frame);
            timeline.ApplyKeyframesAtCurrentFrame();
        }

        void SeekBenchmark(int frame)
        {
            typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(benchmarkTimeline, frame);
            benchmarkTimeline.ApplyKeyframesAtCurrentFrame();
        }
    }

    private static void MiImportProjectBackground(string path)
    {
        Check(File.Exists(path), "Supplied Mine-imator project exists");
        Check(Path.GetExtension(path).Equals(".miproject", StringComparison.OrdinalIgnoreCase),
            "Supplied project is a .miproject file");
        var source = new MineImatorLoader().LoadMiObject(path) ??
            throw new InvalidDataException("Could not load the supplied Mine-imator project.");
        var tracks = MiObjectFeatureMapper.BackgroundTracks(source);
        var colorTracks = tracks.Keys.Where(key => key.EndsWith(".0", StringComparison.Ordinal) ||
            key.EndsWith(".1", StringComparison.Ordinal) || key.EndsWith(".2", StringComparison.Ordinal)).ToArray();
        Check(colorTracks.Length > 0, "Supplied project imports background color tracks");
        Console.WriteLine($"Imported {tracks.Count} background tracks, including {colorTracks.Length} RGB channels.");
    }

    private static void MiImportProjectBurnColor(string path)
    {
        Check(File.Exists(path), "Supplied Mine-imator project exists");
        Check(Path.GetExtension(path).Equals(".miproject", StringComparison.OrdinalIgnoreCase),
            "Supplied project is a .miproject file");
        var loader = new MineImatorLoader();
        var source = loader.LoadMiObject(path) ?? throw new InvalidDataException("Could not load the supplied Mine-imator project.");
        var root = loader.CreateSceneFromMiObject(source, warning: _ => { }) ??
            throw new InvalidDataException("Could not import the supplied Mine-imator project.");
        CameraSceneObject? camera = null;
        int correctionIndex = -1;
        foreach (var candidate in root.GetAllDescendants().OfType<CameraSceneObject>())
        {
            int index = candidate.Effects.FindIndex(effect => effect.Type == CameraEffectType.ColorCorrection);
            if (index < 0) continue;
            string candidatePath = $"camera.effect.{index}.color_correction.";
            if (!candidate.Keyframes.ContainsKey(candidatePath + "burn_color.r")) continue;
            camera = candidate;
            correctionIndex = index;
            break;
        }
        Check(camera != null, "Supplied project imports its animated camera burn color");
        string prefix = $"camera.effect.{correctionIndex}.color_correction.";
        var correction = camera!.Effects[correctionIndex].ColorCorrection;
        Near(0, correction.ColorBurn, "Supplied project leaves native burn percentage disabled");
        Check(!camera.Keyframes.ContainsKey(prefix + "color_burn"), "Supplied project creates no burn percentage track");
        foreach (var (component, first, second) in new[]
                 {
                     ("r", 238f / 255, 1f), ("g", 246f / 255, 248f / 255), ("b", 1f, 238f / 255)
                 })
        {
            var values = camera.Keyframes[prefix + "burn_color." + component]
                .Select(key => Convert.ToSingle(key.Value)).ToArray();
            Equal(20, values.Length, "Supplied camera retains all 20 burn color keys for " + component);
            Check(values.All(value => MathF.Abs(value - first) < 0.00001f || MathF.Abs(value - second) < 0.00001f),
                "Supplied camera burn color matches its two source colors for " + component);
            Check(values.Any(value => MathF.Abs(value - first) < 0.00001f) &&
                  values.Any(value => MathF.Abs(value - second) < 0.00001f),
                "Supplied camera animates both source colors for " + component);
        }
    }

    private static void MiImportResources(Fixture f)
    {
        string normal = f.File("normal.png", "normal resource");
        f.File("lab-normal.png", "packed normal resource");
        string pack = f.File("Bare Bones.zip", "resource pack archive");
        Check(File.Exists(pack), "Pack resource fixture exists as an archive file");
        var source = MiDocument("""
            {"resources":[{"id":"rgb","type":"texture","filename":"normal.png","material_format":1},
                          {"id":"lab","type":"texture","filename":"lab-normal.png","material_format":2},
                          {"id":"pack","type":"pack","filename":"Bare Bones.zip"}],
             "templates":[{"id":"cube","type":"cube","shape":{"tex":"pack","tex_normal":"rgb"}},
                          {"id":"human","type":"character","model":{"name":"human","state":{"variant":"alex"}},"model_tex":"pack"},
                          {"id":"item","type":"item","item":{"name":"minecraft:diamond_sword","tex":"pack"}}],
             "timelines":[{"id":"cube","type":"cube","temp":"cube",
                 "default_values":{"TEXTURE_NORMAL_OBJ":null,"TEXTURE_OBJ":"rgb"},
                 "keyframes":{"0":{"TEXTURE_OBJ":"pack"},"5":{"TEXTURE_NORMAL_OBJ":"lab","TEXTURE_OBJ":"pack"},"15":{}}},
               {"id":"human","type":"character","temp":"human"},
               {"id":"item","type":"item","temp":"item","default_values":{"TEXTURE_OBJ":"pack"}},
               {"id":"camera","type":"camera","default_values":{"CAM_LENS_DIRT":true,"TEXTURE_OBJ":"rgb"},
                "keyframes":{"0":{},"15":{"TEXTURE_OBJ":"lab"},"20":{"TEXTURE_OBJ":"pack"}}}]}
            """);
        source.DirectoryPath = f.Root;
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        var cube = root.Children.Single(o => o.ObjectType == "Cube");
        Equal(normal, cube.AlbedoTexturePath, "Ordinary timeline images remain assigned alongside pack resources");
        var packedTemplate = MiObjectTemplateFactory.Create(null!, null!, source.Templates.Single(t => t.Id == "cube"),
            new MiTimeline(), source.Resources.ToDictionary(resource => resource.Id), f.Root)!;
        Equal("", packedTemplate.AlbedoTexturePath, "Pack template resources are not assigned as image textures");
        Equal(normal, cube.NormalTexturePath, "Null normal reference uses the template resource");
        Check(cube.MaterialSettings.PbrEnabled && cube.MaterialSettings.NormalEnabled, "Imported normal is active");
        Equal("", (string)cube.Keyframes["material.normal_texture"].Single(k => k.Frame == 5).Value,
            "LabPBR data is not misinterpreted as RGB normals");
        Equal(normal, (string)cube.Keyframes["material.normal_texture"][^1].Value, "Sparse normal keys return to template");
        Equal(normal, (string)cube.Keyframes["material.texture"].Single(k => k.Frame == 5).Value,
            "Pack-backed animated textures fall back to the default image");
        Check(warnings.Any(w => w.Contains("material-format conversion")), "Unsupported normal packing is explicit");
        Check(warnings.Any(w => w.Contains("resource pack 'pack' is not an image texture")),
            "Pack-backed texture choices are reported as unsupported images");
        var character = root.Children.OfType<CharacterSceneObject>().Single();
        Equal("", character.TextureOverridePath, "Pack template resources are not assigned as model skin overrides");
        Check(character.BoneObjects.Count > 0 && character.SourceMineImatorModel is { } model &&
              model.FullPath.EndsWith("alex.mimodel", StringComparison.OrdinalIgnoreCase),
            "Builtin human model resolves to the requested bundled rig");
        Check(root.Children.All(o => o.ObjectType != "Item"), "Pack item resources do not create an image-sheet item without an atlas");
        Check(MiObjectItemSelection.Resolve(source.Templates.Single(t => t.Id == "item"),
                source.Timelines.Single(t => t.Id == "item"), null,
                source.Resources.ToDictionary(resource => resource.Id), f.Root) == null,
            "Pack resources are not selected as item image sheets");
        var camera = root.Children.OfType<CameraSceneObject>().Single();
        Equal(normal, camera.Effects[0].LensDirt.TexturePath, "Camera texture supplies lens dirt image");
        var timeline = new Timeline { Viewport = new Viewport() };
        timeline.Viewport.SceneObjects.Add(root);
        timeline.LoadKeyframesForAllObjects(root.GetAllDescendants());
        typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(timeline, 15);
        timeline.ApplyKeyframesAtCurrentFrame();
        Equal(Path.Combine(f.Root, "lab-normal.png"), camera.Effects[0].LensDirt.TexturePath,
            "Lens dirt image follows the source camera texture track");
        Equal("", (string)camera.Keyframes["camera.effect.0.lens_dirt.texture"].Single(k => k.Frame == 20).Value,
            "Pack-backed lens dirt keys are not retained as image paths");
        var (cameraManifest, cameraDirectory) = f.Roundtrip(camera);
        object cameraValue = cameraManifest.Root.Keyframes["camera.effect.0.lens_dirt.texture"].Single(k => k.Frame == 15).Value;
        string cameraTrack = cameraValue is JsonElement cameraElement ? cameraElement.GetString()! : (string)cameraValue;
        Equal("packed normal resource", File.ReadAllText(Resource(cameraDirectory, cameraTrack)),
            "Lens dirt image tracks are packaged portably");
        var (manifest, directory) = f.Roundtrip(cube);
        object packedValue = manifest.Root.Keyframes["material.normal_texture"][^1].Value;
        string packedTrack = packedValue is JsonElement element ? element.GetString()! : (string)packedValue;
        Equal("normal resource", File.ReadAllText(Resource(directory, packedTrack)), "Animated normals are packaged portably");
    }

    private static void MiImportVanillaItems(Fixture f)
    {
        string[] keys = ["diamond_sword", "stick", "iron_sword", "gold_ingot", "leather_helmet", "nether_star"];
        var oldTextures = keys.ToDictionary(key => key,
            key => ItemsAtlas.Textures.TryGetValue(key, out uint value) ? (uint?)value : null);
        var oldPixels = keys.ToDictionary(key => key,
            key => ItemsAtlas.TilePixels.TryGetValue(key, out byte[]? value) ? value : null);
        var oldDimensions = keys.ToDictionary(key => key,
            key => ItemsAtlas.TileDimensions.TryGetValue(key, out var value) ? ((int Width, int Height)?)value : null);
        try
        {
            foreach (string key in keys)
            {
                ItemsAtlas.Textures[key] = 1;
                ItemsAtlas.TilePixels[key] = new byte[16 * 16 * 4];
                ItemsAtlas.TileDimensions[key] = (16, 16);
            }

            string? ResolveBuiltinName(string name)
            {
                var template = new MiTemplate
                {
                    Type = "item",
                    Item = new MiTemplateItem
                    {
                        ExtraValues = new Dictionary<string, JsonElement>
                            { ["name"] = JsonSerializer.SerializeToElement(name) }
                    }
                };
                return MiObjectItemSelection.ResolveBuiltinItemKey(template, new MiTimeline(), null);
            }

            Equal("leather_helmet", ResolveBuiltinName("leather_helmet"), "Bare vanilla names resolve to atlas keys");
            Equal("leather_helmet", ResolveBuiltinName("item/leather_helmet"), "Mine-imator item prefix resolves to atlas keys");
            Equal("leather_helmet", ResolveBuiltinName("textures/item/leather_helmet.png"), "Texture paths resolve to atlas keys");
            Equal("leather_helmet", ResolveBuiltinName("minecraft:item/leather_helmet"), "Namespaced item paths resolve to atlas keys");
            Check(ResolveBuiltinName("mod:item/leather_helmet") == null, "Non-Minecraft namespaces do not resolve to vanilla items");

            SceneObject ImportItem(string json, List<string> warnings)
            {
                var source = MiDocument(json);
                return new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add)
                    .GetAllDescendants().Single(obj => obj.ObjectType == "Item");
            }

            var warnings = new List<string>();
            var fallback = ImportItem("""
                {"templates":[{"id":"sword","type":"item","name":"Sword template",
                  "item":{"name":"minecraft:diamond_sword","3d":true,"face_camera":true,"bounce":true,"spin":true}}],
                 "timelines":[{"id":"folder","type":"folder","name":"Items"},
                  {"id":"sword","type":"item","temp":"sword","name":"Sword","parent":"folder",
                   "default_values":{"POS_X":16}}]}
                """, warnings);
            Equal("diamond_sword", fallback.ItemTileKey, "Namespaced template item name selects its native atlas key");
            Equal("item", fallback.TextureType, "Vanilla item retains native item texture type");
            Equal("Sword", fallback.Name, "Imported item keeps its timeline name");
            Near(1f, fallback.Position.x, "Imported item retains its timeline transform");
            Check(fallback.Parent?.Name == "Items", "Imported item remains in its source hierarchy");
            Check(fallback.ItemBounce && fallback.ItemSpin && fallback.ItemFaceCamera,
                "Imported item keeps bounce, spin and camera-facing settings");
            Check(!warnings.Any(w => w.Contains("ITEM_NAME") || w.Contains("item setting 'name'")),
                "Supported item names are not reported as unmapped");

            var saved = ProjectSceneSerializer.SerializeObjectForLibrary(fallback);
            Equal("diamond_sword", saved.ItemTileKey, "Native item atlas key persists");
            Equal("item", saved.TextureType, "Native item texture type persists");
            Check(saved.ItemBounce && saved.ItemSpin && saved.ItemFaceCamera, "Item settings persist");

            var defaults = ImportItem("""
                {"templates":[{"id":"item","type":"item","item":{"name":"diamond_sword"}}],
                 "timelines":[{"id":"item","type":"item","temp":"item",
                   "default_values":{"CUSTOM_ITEM_SLOT":true,"ITEM_NAME":"minecraft:stick"}}]}
                """, warnings);
            Equal("stick", defaults.ItemTileKey, "Enabled timeline custom slot selects its default item name");

            var keyframed = ImportItem("""
                {"templates":[{"id":"item","type":"item","item":{"name":"diamond_sword"}}],
                 "timelines":[{"id":"item","type":"item","temp":"item",
                   "default_values":{"CUSTOM_ITEM_SLOT":true,"ITEM_NAME":"stick"},
                   "keyframes":{"10":{"CUSTOM_ITEM_SLOT":1,"ITEM_NAME":"minecraft:iron_sword"}}}]}
                """, warnings);
            Equal("iron_sword", keyframed.ItemTileKey, "Enabled keyframe custom slot overrides the timeline default");

            var disabledKeyframe = ImportItem("""
                {"templates":[{"id":"item","type":"item","item":{"name":"diamond_sword"}}],
                 "timelines":[{"id":"item","type":"item","temp":"item",
                   "default_values":{"CUSTOM_ITEM_SLOT":true,"ITEM_NAME":"stick"},
                   "keyframes":{"0":{"CUSTOM_ITEM_SLOT":0,"ITEM_NAME":"iron_sword"}}}]}
                """, warnings);
            Equal("diamond_sword", disabledKeyframe.ItemTileKey,
                "Frame-disabled custom slot ignores both frame and default item names");

            var witherHelmet = ImportItem("""
                {"templates":[{"id":"wither-item","type":"item","name":"Wither item",
                  "item":{"name":"minecraft:nether_star"}}],
                 "timelines":[{"id":"wither-folder","type":"folder","name":"Wither"},
                  {"id":"wither-item","type":"item","temp":"wither-item","name":"Helmet",
                   "parent":"wither-folder","default_values":{"POS_X":16},
                   "keyframes":{"0":{"ITEM_NAME":"item/leather_helmet"}}}]}
                """, warnings);
            Equal("nether_star", witherHelmet.ItemTileKey,
                "Wither frame-0 helmet name is ignored when its custom slot is disabled");
            Near(1f, witherHelmet.Position.x, "Wither item retains its timeline transform");
            Check(witherHelmet.Parent?.Name == "Wither", "Wither item remains in its source hierarchy");
            var witherSaved = ProjectSceneSerializer.SerializeObjectForLibrary(witherHelmet);
            Equal("nether_star", witherSaved.ItemTileKey, "Wither nether-star atlas key persists after serialization");

            var staticItem = ImportItem("""
                {"templates":[{"id":"item","type":"item","item":{"name":"diamond_sword"}}],
                 "timelines":[{"id":"item","type":"item","temp":"item","animated":false,
                   "current_values":{"CUSTOM_ITEM_SLOT":true,"ITEM_NAME":"item/leather_helmet"},
                   "keyframes":{"0":{"ITEM_NAME":"stick"}}}]}
                """, warnings);
            Equal("leather_helmet", staticItem.ItemTileKey, "Enabled static custom slot selects its current item name");

            var missingOverride = ImportItem("""
                {"templates":[{"id":"item","type":"item","item":{"name":"diamond_sword"}}],
                 "timelines":[{"id":"item","type":"item","temp":"item",
                   "default_values":{"CUSTOM_ITEM_SLOT":true}}]}
                """, warnings);
            Equal("diamond_sword", missingOverride.ItemTileKey,
                "An enabled custom slot with no override name falls back to the template item");

            var external = new MiTemplate
            {
                Id = "external", Type = "item",
                Item = new MiTemplateItem { Tex = "sheet", ExtraValues = new Dictionary<string, JsonElement>
                    { ["name"] = JsonSerializer.SerializeToElement("diamond_sword") } }
            };
            var externalResource = new MiResource { Id = "sheet", Filename = f.File("item-sheet.png", "sheet") };
            var externalSelection = MiObjectItemSelection.Resolve(external, new MiTimeline(), null,
                new Dictionary<string, MiResource> { ["sheet"] = externalResource }, f.Root);
            Equal(externalResource, externalSelection?.Resource, "External item sheet takes precedence over a vanilla name");

            warnings.Clear();
            var missingSheet = new MineImatorLoader().CreateSceneFromMiObject(new MiObject
            {
                DirectoryPath = f.Root,
                Templates = [external],
                Timelines = [new MiTimeline { Id = "external", Type = "item", Temp = "external", Name = "Sheet item" }],
                Resources = [new MiResource { Id = "sheet", Filename = "missing-item-sheet.png" }]
            }, warning: warnings.Add).Children.Single();
            Equal("Placeholder", missingSheet.ObjectType, "Missing external sheets do not fall through to a vanilla item");
            Check(warnings.Any(w => w.Contains("missing item sheet")), "Missing external item sheets remain diagnosable");

            warnings.Clear();
            var missing = new MineImatorLoader().CreateSceneFromMiObject(MiDocument("""
                {"templates":[{"id":"missing","type":"item","item":{"name":"not_a_vanilla_item"}}],
                 "timelines":[{"id":"missing","type":"item","temp":"missing"}]}
                """), warning: warnings.Add).Children.Single();
            Equal("Placeholder", missing.ObjectType, "Unknown atlas names do not select an unrelated item");
            Check(warnings.Any(w => w.Contains("not_a_vanilla_item")), "Missing atlas names remain diagnosable");
        }
        finally
        {
            foreach (string key in keys)
            {
                if (oldTextures[key] is { } texture) ItemsAtlas.Textures[key] = texture;
                else ItemsAtlas.Textures.Remove(key);
                if (oldPixels[key] is { } pixels) ItemsAtlas.TilePixels[key] = pixels;
                else ItemsAtlas.TilePixels.Remove(key);
                if (oldDimensions[key] is { } dimensions) ItemsAtlas.TileDimensions[key] = dimensions;
                else ItemsAtlas.TileDimensions.Remove(key);
            }
        }
    }

    private static void MiImportScenery(Fixture f)
    {
        string schematic = f.NewPath(".schematic");
        string cache = schematic + ".meshcache";
        File.Copy(CacheFile(f, CachePayload(7)), cache);
        var source = MiDocument("""
            {"resources":[{"id":"terrain","type":"scenery","filename":"missing.schematic"},
                           {"id":"skin","type":"texture","filename":"skin.png"}],
             "templates":[{"id":"scenery","type":"scenery","scenery":"terrain","block":{"tex":"skin"}}],
             "timelines":[{"id":"scene","type":"scenery","temp":"scenery","name":"Terrain",
                           "default_values":{"POS_X":32},"keyframes":{"0":{},"10":{"POS_X":48}}}]}
            """);
        source.Resources[0].Filename = Path.GetFileName(schematic);
        source.DirectoryPath = Path.GetDirectoryName(schematic)!;
        string texture = f.File("skin.png", "texture bytes");
        var tried = new List<string>();
        SceneObject? Load(string path)
        {
            tried.Add(path);
            if (MeshCacheData.IsCache(path)) CheckCacheQuad(MeshCacheData.Load(path));
            return new SceneObject { ObjectType = "Schematic", SpawnCategory = "Scenery" };
        }
        var loader = new MineImatorLoader();
        var warnings = new List<string>();
        var scene = loader.CreateSceneFromMiObject(source, warning: warnings.Add, sceneryFactory: Load).Children.Single();
        Equal(cache, tried.Single(), "Missing schematic imports its adjacent meshcache");
        Equal(cache, scene.SourceAssetPath, "Surviving source is what persistence copies");
        Near(2, scene.Position.x, "Scenery participates in normal timeline mapping");
        Equal("Terrain", scene.Name, "Imported scenery uses timeline name");
        Equal(texture, scene.AlbedoTexturePath, "Scenery template texture is applied to custom cache geometry");
        Equal(0, warnings.Count, "Valid meshcache-only scenery does not report missing schematic");
        new MineImatorSimplyRemade.core.world.WorldVolume(
            new MineImatorSimplyRemade.core.world.WorldBounds(0, 0, 0, 1, 0, 2)).SaveSchematic(schematic);
        File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddDays(-1));
        tried.Clear();
        loader.CreateSceneFromMiObject(source, sceneryFactory: Load);
        Equal(cache, tried.Single(), "Object imports prefer adjacent cache even if schematic is newer");
        tried.Clear();
        warnings.Clear();
        var fallback = loader.CreateSceneFromMiObject(source, warning: warnings.Add, sceneryFactory: path =>
        {
            tried.Add(path);
            if (MeshCacheData.IsCache(path)) throw new InvalidDataException("Deliberately invalid cache");
            return new SceneObject { ObjectType = "Schematic", SpawnCategory = "Scenery" };
        }).Children.Single();
        Equal(schematic, fallback.SourceAssetPath, "Invalid cache falls back to existing schematic");
        Check(tried.SequenceEqual(new[] { cache, schematic }) && warnings.Any(w => w.Contains("Deliberately invalid")),
            "Fallback order and original error are explicit");
        var (manifest, directory) = f.Roundtrip(scene);
        CheckCacheQuad(MeshCacheData.Load(Resource(directory, manifest.Root.SourceAssetPath)));
    }

    private static void MiImportConstraintsAndModifiers(Fixture f)
    {
        var source = MiDocument("""
            {"templates":[{"id":"cube","type":"cube","shape":{}}],
             "timelines":[
              {"id":"copy","type":"cube","temp":"cube","lock":true,"wind":true,"blend_mode":"screen",
               "default_values":{"ROT_TARGET":"target","COPY_ROT_Y":false,"COPY_ROT_OFFSET_Z":90,
                 "LOOK_AT_TARGET":"target","LOOK_AT_BLEND":0.5,
                 "MODIFIER_SHAKE":true,"MODIFIER_SHAKE_POSITION":true,"MODIFIER_SHAKE_POSITION_POWER":0.4,
                 "MODIFIER_FRAMESKIP":true,"MODIFIER_FRAMESKIP_VALUE":4,
                 "HSB_MUL":"#808080","RGB_ADD":"#004000"},
               "keyframes":{"5":{},"15":{"ROT_TARGET":null,"MODIFIER_FRAMESKIP_VALUE":2}}},
              {"id":"target","type":"folder","name":"Target"}]}
            """);
        var warnings = new List<string>();
        var root = new MineImatorLoader().CreateSceneFromMiObject(source, warning: warnings.Add);
        Equal(0, warnings.Count, "Compatible constraints and modifiers map without warnings");
        var obj = root.Children.Single(o => o.ObjectType == "Cube");
        var target = root.Children.Single(o => o.Name == "Target");
        Check(!obj.IsSelectable && obj.AffectedByWind, "Static selection and wind flags");
        Equal(MaterialBlendMode.Screen, obj.MaterialSettings.BlendMode, "Object blend mode");
        var copy = obj.CopyConstraints.Single(c => c.Type == CopyConstraintType.Rotation);
        Equal(target.ObjectId, copy.TargetObjectId, "Copy target IDs remapped");
        Check(!copy.AxisZ, "Z-up constraint masks converted to Y-up");
        Near(MathF.PI / 2, copy.Offset.y, "Constraint offsets become radians and swap axes");
        Near(0.5f, obj.CopyConstraints.Single(c => c.Type == CopyConstraintType.LookAt).Blend, "Look At blend");
        var skip = obj.Modifiers.Single(m => m.Type == SceneModifierType.FrameSkip);
        Equal(4, skip.FrameSkipFrames, "Frame Skip value is an integer, not a toggle");
        var shake = obj.Modifiers.Single(m => m.Type == SceneModifierType.Shake);
        Check(shake.Shake.PositionEnabled && !shake.Shake.RotationEnabled, "Shake flags and implicit defaults");
        Near(0.4f, shake.Shake.PositionPower, "Shake settings");
        Near(128f / 255, obj.MaterialSettings.ColorAdjustments.MultiplyHsv.x, "HSV components preserved, not reinterpreted as RGB");
        var timeline = new Timeline();
        timeline.SetPropertyValue(obj, "copy_constraint.0.target", MiInterpolate(timeline, obj, "copy_constraint.0.target", 15));
        Equal("", copy.TargetObjectId, "Null key clears the copy reference");
        timeline.SetPropertyValue(obj, $"modifier.{skip.Id}.frame_skip.frames",
            MiInterpolate(timeline, obj, $"modifier.{skip.Id}.frame_skip.frames", 15));
        Equal(2, obj.Modifiers.Single(m => m.Type == SceneModifierType.FrameSkip).FrameSkipFrames, "Animated Frame Skip");
        var ids = new Dictionary<string, string> { [target.ObjectId] = "remapped-target" };
        ProjectSceneSerializer.RemapObjectReferences(obj, ids);
        Equal("remapped-target", obj.CopyConstraints[1].TargetObjectId, "Constraint references remain portable");
    }
}
