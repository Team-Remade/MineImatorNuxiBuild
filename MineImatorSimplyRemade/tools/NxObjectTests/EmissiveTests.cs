using System.IO.Compression;
using System.Reflection;
using Cyotek.Data.Nbt;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static unsafe void LightSpecularGraphics()
    {
        var glContext = SdlGlContext.TryCreate("Light specular regression", 64, 64);
        Check(glContext != null, "OpenGL context");
        var previousUbo = Mesh.SceneUBO;
        var previousCamera = Mesh.GlobalCameraPosition;
        var previousLights = Mesh.PointLights.ToArray();
        try
        {
            using var gl = glContext!.CreateGL();
            using var lighting = new SceneUniformBuffer(gl);
            Mesh.SceneUBO = lighting;
            Mesh.GlobalCameraPosition = new vec3(0f, 0f, 2f);
            lighting.Upload(mat4.Identity, vec3.Zero, vec3.UnitZ, vec3.Zero,
                vec3.UnitZ, vec3.Zero, vec3.UnitZ, vec3.Zero, 0, false, false, false);
            using var mesh = new Mesh(gl,
                [new vec3(-1f, -1f, 0f), new vec3(1f, -1f, 0f), new vec3(0f, 1f, 0f)],
                [vec3.UnitZ, vec3.UnitZ, vec3.UnitZ], [0, 1, 2])
            {
                Albedo = new vec3(0.3f), Roughness = 0.4f
            };
            mesh.Upload();
            uint framebuffer = gl.GenFramebuffer();
            uint[] textures = new uint[3];
            try
            {
                gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
                for (int i = 0; i < textures.Length; i++)
                {
                    textures[i] = gl.GenTexture();
                    gl.BindTexture(GLEnum.Texture2D, textures[i]);
                    gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba32f, 64, 64, 0,
                        PixelFormat.Rgba, PixelType.Float, null);
                    gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
                    gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
                    gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0 + i,
                        GLEnum.Texture2D, textures[i], 0);
                }
                gl.DrawBuffers([GLEnum.ColorAttachment0, GLEnum.ColorAttachment1, GLEnum.ColorAttachment2]);
                Equal(GLEnum.FramebufferComplete, gl.CheckFramebufferStatus(GLEnum.Framebuffer), "Light test framebuffer");
                gl.Viewport(0, 0, 64, 64);
                gl.Disable(GLEnum.DepthTest);
                gl.Disable(GLEnum.Blend);
                var viewport = new Viewport { Gl = gl, PropertiesPanel = new PropertiesPanel { SunShadowBufferSize = 512 } };
                var light = new LightSceneObject
                {
                    Position = new vec3(0f, 0f, 0.5f), Rotation = new vec3(0f, MathF.PI, 0f),
                    PivotOffset = vec3.Zero,
                    LightEnergy = 0.3f, LightRange = 5f
                };
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var collect = typeof(Viewport).GetMethod("CollectPointLights", flags)!;
                object renderMode = Enum.Parse(collect.GetParameters()[1].ParameterType, "Rendered");
                var set = typeof(Timeline).GetMethod("SetPropertyValue", flags)!;
                var timeline = new Timeline();

                (float color, float bounce) Sample(float specular)
                {
                    set.Invoke(timeline, [light, "light.specular", specular, null]);
                    Mesh.PointLights.Clear();
                    collect.Invoke(viewport, [new List<SceneObject> { light }, renderMode,
                        new Dictionary<LightSceneObject, int>(), true, Mesh.PointLights]);
                    mesh.Render(mat4.Identity, mat4.Identity, mat4.Identity);
                    float* pixel = stackalloc float[4];
                    gl.ReadBuffer(GLEnum.ColorAttachment0);
                    gl.ReadPixels(32, 32, 1, 1, PixelFormat.Rgba, PixelType.Float, pixel);
                    Check(pixel[3] > 0.99f, "Light test draws geometry");
                    float color = pixel[0];
                    gl.ReadBuffer(GLEnum.ColorAttachment2);
                    gl.ReadPixels(32, 32, 1, 1, PixelFormat.Rgba, PixelType.Float, pixel);
                    return (color, pixel[0]);
                }

                foreach (var type in new[] { LightType.Point, LightType.Spot })
                foreach (bool pbr in new[] { false, true })
                foreach (float metallic in pbr ? new[] { 0f, 1f } : new[] { 0f })
                {
                    light.Type = type;
                    mesh.PbrEnabled = pbr;
                    mesh.Metallic = metallic;
                    var off = Sample(0f);
                    var normal = Sample(0.5f);
                    var full = Sample(1f);
                    Check(normal.color > off.color + 0.01f && full.color > normal.color + 0.01f,
                        $"{type}, PBR={pbr}, metallic={metallic}: animated specular changes real pixels " +
                        $"(off={off.color}, normal={normal.color}, full={full.color}, light={Mesh.PointLights[0]})");
                    float Linear(float value) => pbr ? MathF.Pow(value, 2.2f) : value;
                    Check(Math.Abs(Linear(normal.color) - (Linear(off.color) + Linear(full.color)) * 0.5f) < 0.001f,
                        "Specular scales only the highlight, linearly");
                    Near(off.bounce, normal.bounce, "Specular does not affect diffuse GI");
                    Near(off.bounce, full.bounce, "Full specular does not leak into GI");
                    light.LightEnergy = 0f;
                    Near(Sample(0f).color, Sample(1f).color, "Zero-energy lights have no highlight");
                    light.LightEnergy = 0.3f;
                    light.LightRange = 0.1f;
                    Near(Sample(0f).color, Sample(1f).color, "Highlights respect light range");
                    light.LightRange = 5f;
                    if (type == LightType.Spot)
                    {
                        light.Rotation = vec3.Zero;
                        Near(Sample(0f).color, Sample(1f).color, "Spot highlights respect the cone");
                        light.Rotation = new vec3(0f, MathF.PI, 0f);
                    }
                    mesh.Unlit = true;
                    Near(Sample(0f).color, Sample(1f).color, "Unlit materials ignore light specular");
                    mesh.Unlit = false;
                }

                var spawn = new SpawnMenu { Viewport = viewport };
                var fill = spawn.SpawnLightObject("Fill Light", "Fill Light") ??
                    throw new InvalidOperationException("Could not spawn a fill light.");
                fill.Rotation = new vec3(0f, MathF.PI, 0f);
                fill.LightColor = new vec4(1f, 0f, 0f, 1f);
                set.Invoke(timeline, [fill, "light.energy", 0.6f, null]);
                Check(!fill.FillLightShadowEnabled, "New fill lights do not cast shadows by default");
                fill.FillLightShadowEnabled = true;
                var restored = ProjectSceneSerializer.SpawnObjectFromEntry(
                    ProjectSceneSerializer.SerializeObjectForLibrary(fill), viewport, spawn) as LightSceneObject;
                Check(restored is { Type: LightType.Fill, FillLightShadowEnabled: true } && restored.LightColor == fill.LightColor &&
                      restored.Rotation == fill.Rotation && restored.LightEnergy == fill.LightEnergy,
                    "Fill light type, rotation, color and edited energy survive object serialization");

                var area = spawn.SpawnLightObject("Area Light", "Area Light") ??
                    throw new InvalidOperationException("Could not spawn an area light.");
                Check(area.Type == LightType.Area && area.LightAreaWidth == 1f && area.LightAreaHeight == 1f,
                    "Spawned area lights use the rectangular type and one-unit dimensions");
                timeline.Viewport = viewport;
                timeline.AddKeyframeForProperty(area, "light.area_width", 0);
                area.LightAreaWidth = 3f;
                timeline.AddKeyframeForProperty(area, "light.area_width", 10);
                typeof(Timeline).GetField("_currentFrame", flags)!.SetValue(timeline, 5);
                typeof(Timeline).GetMethod("ApplyKeyframesAtCurrentFrame", flags)!.Invoke(timeline, null);
                Near(2f, area.LightAreaWidth, "Area width interpolates on its timeline channel");
                area.LightAreaHeight = 4f;
                var restoredArea = ProjectSceneSerializer.SpawnObjectFromEntry(
                    ProjectSceneSerializer.SerializeObjectForLibrary(area), viewport, spawn) as LightSceneObject;
                Check(restoredArea is { Type: LightType.Area } && Math.Abs(restoredArea.LightAreaWidth - 2f) < 0.0001f &&
                      Math.Abs(restoredArea.LightAreaHeight - 4f) < 0.0001f &&
                      restoredArea.Keyframes.ContainsKey("light.area_width"),
                    "Area light dimensions and animation survive object serialization");

                var collectFill = typeof(Viewport).GetMethod("CollectFillLights", flags)!;
                var bindFill = typeof(Viewport).GetMethod("BindCustomFillShadowMap", flags)!;
                Mesh.PointLights.Clear();
                collect.Invoke(viewport, [new List<SceneObject> { fill }, renderMode,
                    new Dictionary<LightSceneObject, int>(), true, Mesh.PointLights]);
                Equal(0, Mesh.PointLights.Count, "Fill lights do not occupy point light slots");

                vec3 SampleFill(List<SceneObject> lights, bool allowShadows = false, int pixelX = 32)
                {
                    var fills = (FillLightUniforms)collectFill.Invoke(viewport, [lights, renderMode, allowShadows])!;
                    object[] args = [lights, fills];
                    using var binding = (IDisposable)bindFill.Invoke(viewport, args)!;
                    fills = (FillLightUniforms)args[1];
                    lighting.Upload(mat4.Identity, vec3.Zero, vec3.UnitZ, vec3.Zero,
                        vec3.UnitZ, vec3.Zero, vec3.UnitZ, vec3.Zero, 0, false, false, false, fills);
                    mesh.Render(mat4.Identity, mat4.Identity, mat4.Identity);
                    float* pixel = stackalloc float[4];
                    gl.ReadBuffer(GLEnum.ColorAttachment0);
                    gl.ReadPixels(pixelX, 32, 1, 1, PixelFormat.Rgba, PixelType.Float, pixel);
                    return new vec3(pixel[0], pixel[1], pixel[2]);
                }

                mesh.Metallic = 0f;
                var fillLights = new List<SceneObject> { fill };
                foreach (bool pbr in new[] { false, true })
                {
                    mesh.PbrEnabled = pbr;
                    fill.Rotation = new vec3(0f, MathF.PI, 0f);
                    fill.Position = vec3.Zero;
                    vec3 lit = SampleFill(fillLights);
                    Check(lit.x > 0.05f && lit.y < 0.001f && lit.z < 0.001f,
                        $"A red fill lights a facing surface in {(pbr ? "PBR" : "standard")} shading");
                    fill.Position = new vec3(1000f);
                    Near(lit.x, SampleFill(fillLights).x, "Fill lighting is independent of distance");
                    fill.ObjectVisible = false;
                    Near(0f, SampleFill(fillLights).x, "Hidden fills do not illuminate surfaces");
                    fill.ObjectVisible = true;
                    fill.Rotation = vec3.Zero;
                    Near(0f, SampleFill(fillLights).x, "Rotating a fill away removes its illumination");
                }

                Mesh.PointLights.Clear();
                area.Position = new vec3(0f, 0f, 1f);
                area.Rotation = new vec3(0f, MathF.PI, 0f);
                area.LightAreaWidth = 0.8f;
                area.LightAreaHeight = 0.2f;
                area.LightRange = 3f;
                area.LightEnergy = 0.6f;
                area.LightColor = new vec4(1f, 0f, 0f, 1f);
                mesh.PbrEnabled = false;
                var areaLights = new List<SceneObject> { area };
                vec3 areaCenter = SampleFill(areaLights);
                vec3 unrotatedBeamEdge = SampleFill(areaLights, pixelX: 42);
                area.Rotation = new vec3(0f, MathF.PI, MathF.PI * 0.5f);
                vec3 rotatedBeamEdge = SampleFill(areaLights, pixelX: 42);
                Check(areaCenter.x > 0.05f && unrotatedBeamEdge.x > 0.05f && rotatedBeamEdge.x < 0.002f,
                    "Rotating a rectangular area beam moves its visible edge while preserving its center");
                Mesh.PointLights.Clear();
                collect.Invoke(viewport, [areaLights, renderMode, new Dictionary<LightSceneObject, int>(), true, Mesh.PointLights]);
                Equal(0, Mesh.PointLights.Count, "Area lights do not occupy point-light slots");

                fill.Rotation = new vec3(0f, MathF.PI, 0f);
                var blue = new LightSceneObject
                {
                    Type = LightType.Fill, Rotation = fill.Rotation, LightColor = new vec4(0f, 0f, 1f, 1f),
                };
                fillLights.Add(blue);
                vec3 combined = SampleFill(fillLights);
                Check(combined.x > 0.05f && combined.z > 0.05f, "Independent red and blue fills contribute together");
                for (int i = 0; i < FillLightUniforms.Capacity - 1; i++)
                    fillLights.Insert(1, new LightSceneObject { Type = LightType.Fill, Rotation = fill.Rotation, LightEnergy = 0.05f });
                vec3 capped = SampleFill(fillLights);
                fillLights.Remove(blue);
                Near(capped, SampleFill(fillLights), "A fill beyond the active light limit contributes nothing");
                ((LightSceneObject)fillLights[1]).LightEnergy = 0f;
                fillLights.Add(blue);
                Check(SampleFill(fillLights).z > capped.z + 0.05f, "A zero-energy fill leaves room for the next active light");

                using var blocker = new CubeMesh(gl);
                var caster = new SceneObject
                {
                    Position = new vec3(0f, 0f, 1.5f), PivotOffset = vec3.Zero, Scale = new vec3(0.65f), CastShadow = true,
                };
                caster.AddMesh(blocker);
                blue.FillLightShadowEnabled = true;
                var green = new LightSceneObject
                {
                    Type = LightType.Fill, Rotation = fill.Rotation, LightColor = new vec4(0f, 1f, 0f, 1f),
                    LightEnergy = 0.6f, FillLightShadowEnabled = true,
                };
                List<SceneObject> shadowScene = [caster, fill, blue, green];
                fill.Position = new vec3(1000f);
                mesh.PbrEnabled = false;
                bool previousTransparency = Mesh.TransparentShadowsEnabled;
                try
                {
                    foreach (bool transparent in new[] { false, true })
                    {
                        Mesh.TransparentShadowsEnabled = transparent;
                        vec3 unshadowed = SampleFill(shadowScene);
                        Check(unshadowed.x > 0.1f && unshadowed.y > 0.1f && unshadowed.z > 0.1f,
                            "Disabling scene shadows leaves all three fill contributions");
                        vec3 shadowed = SampleFill(shadowScene, allowShadows: true);
                        Check(shadowed.x < 0.002f && shadowed.z < 0.002f,
                            $"Both custom shadow slots independently occlude their fills (transparent={transparent}, RGB={shadowed})");
                        Near(unshadowed.y, shadowed.y, "A third shadow-enabled fill still contributes without shadows");

                        blue.Rotation = new vec3(0f, MathF.PI * 0.75f, 0f);
                        vec3 rotated = SampleFill(shadowScene, allowShadows: true);
                        Check(rotated.x < 0.002f && rotated.z > 0.1f,
                            $"Rotating one fill moves only its own shadow (transparent={transparent}, RGB={rotated})");
                        blue.Rotation = fill.Rotation;

                        area.Position = new vec3(0f, 0f, 2f);
                        area.Rotation = new vec3(0f, MathF.PI, 0f);
                        area.LightAreaWidth = area.LightAreaHeight = 4f;
                        area.LightRange = 4f;
                        area.FillLightShadowEnabled = true;
                        area.LightColor = new vec4(0f, 1f, 0f, 1f);
                        List<SceneObject> areaShadowScene = [caster, area];
                        vec3 areaOpen = SampleFill(areaShadowScene);
                        vec3 areaClosed = SampleFill(areaShadowScene, allowShadows: true);
                        Check(areaOpen.y > 0.1f && areaClosed.y < 0.002f,
                            $"Area-light orthographic shadows respect the shadow toggle and bounded atlas (transparent={transparent})");
                    }
                }
                finally
                {
                    Mesh.TransparentShadowsEnabled = previousTransparency;
                    viewport.DisposeFramebufferResources();
                }
                Equal(GLEnum.NoError, gl.GetError(), "Light specular GL errors");
            }
            finally
            {
                gl.BindFramebuffer(GLEnum.Framebuffer, 0);
                foreach (uint texture in textures) gl.DeleteTexture(texture);
                gl.DeleteFramebuffer(framebuffer);
            }
        }
        finally
        {
            Mesh.SceneUBO = previousUbo;
            Mesh.GlobalCameraPosition = previousCamera;
            Mesh.PointLights.Clear();
            Mesh.PointLights.AddRange(previousLights);
            glContext!.Dispose();
        }
    }

    private static unsafe void EmissiveGraphics()
    {
        var glContext = SdlGlContext.TryCreate("Emissive terrain test", 64, 64);
        Check(glContext != null, "OpenGL context");
        try
        {
            using var gl = glContext!.CreateGL();
            const BindingFlags registryFlags = BindingFlags.Static | BindingFlags.NonPublic;
            var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", registryFlags)!.GetValue(null)!;
            var variants = (Dictionary<string, List<BlockVariantEntry>>)typeof(BlockRegistry)
                .GetField("_variants", registryFlags)!.GetValue(null)!;
            var models = (Dictionary<(string, string, string), ResolvedBlockModel>)typeof(BlockRegistry)
                .GetField("_resolvedCache", registryFlags)!.GetValue(null)!;
            Check(blocks.Count == 0 && variants.Count == 0 && models.Count == 0 && TerrainAtlas.Textures.Count == 0,
                "Test registry starts empty");
            foreach (string block in new[] { "glowstone", "torch", "lava", "sea_lantern", "stone" })
            {
                blocks.Add(block);
                variants.Add(block, [new BlockVariantEntry { ModelPath = "minecraft:block/" + block }]);
                var model = new ResolvedBlockModel();
                var element = new BlockModelElement();
                if (block == "torch")
                {
                    element.From = [6f, 0f, 6f];
                    element.To = [10f, 10f, 10f];
                }
                foreach (string face in new[] { "up", "down", "north", "south", "west", "east" })
                {
                    string texture = block + (face == "up" ? "_top" : "");
                    element.Faces.Add(face, new BlockModelFace { Texture = "block/" + texture });
                    if (!TerrainAtlas.Textures.ContainsKey(texture))
                        TerrainAtlas.Textures.Add(texture, gl.GenTexture());
                }
                model.Elements.Add(element);
                models.Add(("", "", "block/" + block), model);
            }
            TerrainAtlas.Textures.Add("lava_still", gl.GenTexture());
            TerrainAtlas.Textures.Add("lava_flow", gl.GenTexture());
            var viewport = new Viewport();
            var spawn = new SpawnMenu { Viewport = viewport, Gl = gl };
            using var fixture = new Fixture();
            var collect = typeof(Viewport).GetMethod("AddEmissivePointLightsForObject",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var lights = new List<(vec3 pos, vec3 color, float range, float energy, int shadowIndex,
                vec3 direction, float indirectEnergy, float spotCosOuterAngle, float spotCosInnerAngle, float specular, bool realisticFalloff)>();

            void Collect(SceneObject obj)
            {
                lights.Clear();
                typeof(Viewport).GetMethod("ResetModifierEvaluation",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(viewport, null);
                collect.Invoke(viewport, [obj, lights]);
            }

            void ExpectPositions(SceneObject obj, string label)
            {
                Collect(obj);
                Equal(2, lights.Count, label + ": one light per block, not per texture or face");
                mat4 world = obj.GetWorldMatrix();
                foreach (float x in new[] { -20f, 20f })
                {
                    vec3 expected = (world * new vec4(x, 1.5f, 0f, 1f)).xyz;
                    Check(lights.Any(light => (light.pos - expected).Length < 0.0001f),
                        label + ": light at the emitting block");
                }
                Check(lights.All(light => light.shadowIndex == -1), label + ": proxy remains unshadowed");
                Check(lights.All(light => light.specular == 0f), label + ": proxy adds no specular highlights");
            }

            foreach (var (block, legacy) in new[]
            {
                ("glowstone", false), ("glowstone", true), ("torch", false),
                ("lava", false), ("sea_lantern", false)
            })
            {
                string path = WriteEmissiveSchematic(fixture, block, legacy);
                var root = spawn.SpawnSchematicFromPath(path) ??
                    throw new InvalidOperationException("Failed importing " + block);
                try
                {
                    root.SetExplicitMaterialSettings();
                    root.ApplyMaterialSettingsToMeshes();
                    Check(root.MaterialSettings.AutoEmissionColor.x == 1f &&
                          root.MaterialSettings.AutoEmissionColor.y == 1f &&
                          root.MaterialSettings.AutoEmissionColor.z == 1f &&
                          root.MaterialSettings.AutoEmissionEnergy == 1f,
                        "Auto-emission defaults preserve white tint and block light levels");
                    Check(root.Visuals.Where(mesh => mesh.AutoEmissionLevel > 0).All(mesh =>
                            mesh.EmissionColor.x == 1f && mesh.EmissionColor.y == 1f && mesh.EmissionColor.z == 1f &&
                            Math.Abs(mesh.EmissionEnergy - mesh.AutoEmissionLevel / 7.5f) < 0.0001f),
                        "Default auto emission keeps metadata levels as the base energy");
                    ExpectPositions(root, block);
                    Check(lights.All(light => light.range > 3f && light.range < 8f),
                        "Default proxy range is block-sized, independent of the 40-block distance between emitters");
                    root.MaterialSettings.AutoEmissionColor = new vec4(0.25f, 0.5f, 0.75f, 1f);
                    root.MaterialSettings.AutoEmissionEnergy = 2.5f;
                    root.ApplyMaterialSettingsToMeshes();
                    var emittingMeshes = root.Visuals.Where(mesh => mesh.AutoEmissionLevel > 0).ToArray();
                    Check(emittingMeshes.All(mesh =>
                            Math.Abs(mesh.EmissionColor.x - 0.25f) < 0.0001f &&
                            Math.Abs(mesh.EmissionColor.y - 0.5f) < 0.0001f &&
                            Math.Abs(mesh.EmissionColor.z - 0.75f) < 0.0001f &&
                            Math.Abs(mesh.EmissionEnergy - mesh.AutoEmissionLevel / 7.5f * 2.5f) < 0.0001f),
                        "Auto-emission tint and multiplier apply without replacing metadata levels");
                    Collect(root);
                    Check(lights.Count == 2 && lights.All(light =>
                            Math.Abs(light.color.x - 0.25f) < 0.0001f &&
                            Math.Abs(light.color.y - 0.5f) < 0.0001f &&
                            Math.Abs(light.color.z - 0.75f) < 0.0001f),
                        "Auto-emission tint is used by proxy lights");
                    Check(lights.All(light => emittingMeshes.Any(mesh =>
                            mesh.AutoEmissionCenters.Any(center =>
                                ((root.GetWorldMatrix() * new vec4(center, 1f)).xyz - light.pos).Length < 0.0001f) &&
                            Math.Abs(light.indirectEnergy - mesh.AutoEmissionLevel / 7.5f * 2.5f) < 0.0001f)),
                        "Proxy-light energy follows the block metadata level and multiplier");

                    root.MaterialSettings.AutoEmissionEnergy = 0f;
                    root.ApplyMaterialSettingsToMeshes();
                    Check(emittingMeshes.All(mesh => mesh.EmissionEnabled && mesh.EmissionEnergy == 0f),
                        "Zero auto-emission energy disables the emitted contribution");
                    Collect(root);
                    Equal(0, lights.Count, "Zero auto-emission energy removes proxy lights");
                    root.MaterialSettings.AutoEmissionEnergy = 2.5f;
                    root.ApplyMaterialSettingsToMeshes();
                    Collect(root);
                    if (block == "glowstone")
                    {
                        Check(root.Visuals.Where(mesh => mesh.AutoEmissionCenters.Count > 0)
                            .All(mesh => mesh.AutoEmissionCenters.Count == 2),
                            "Separated glowstone blocks remain merged within each texture batch");
                        Check(root.Visuals.Where(mesh => mesh.AutoEmissionLevel == 0)
                            .All(mesh => mesh.AutoEmissionCenters.Count == 0),
                            "Non-emissive terrain has no proxy sources");
                    }

                    root.SetLocalPosition(new vec3(7f, -3f, 11f));
                    root.Rotation = new vec3(15f, 70f, -10f);
                    root.Scale = new vec3(2f, 0.75f, 1.5f);
                    ExpectPositions(root, block + " transformed");
                    var parent = new SceneObject { Position = new vec3(-6f, 4f, 8f) };
                    parent.AddChild(root);
                    ExpectPositions(root, block + " parented");
                    parent.RemoveChild(root);

                    var duplicate = new SceneObject();
                    foreach (var mesh in root.Visuals)
                        duplicate.AddMesh(mesh.Clone());
                    try
                    {
                        ExpectPositions(duplicate, block + " cloned");
                        foreach (var mesh in duplicate.Visuals) mesh.AutoEmissionCenters.Clear();
                        ExpectPositions(root, block + " independent clone data");
                    }
                    finally
                    {
                        foreach (var mesh in duplicate.Visuals) mesh.Dispose();
                    }

                    root.SetExplicitMaterialSettings();
                    root.MaterialSettings.EmissionIndirectOnly = true;
                    root.ApplyMaterialSettingsToMeshes();
                    Collect(root);
                    Check(lights.Count == 2 && lights.All(light => light.energy == 0f && light.indirectEnergy > 0f),
                        "Indirect-only emission preserves block positions without direct energy");
                    root.MaterialSettings.AutoEmission = false;
                    root.ApplyMaterialSettingsToMeshes();
                    Collect(root);
                    Equal(0, lights.Count, "Auto-emission off removes imported block lights");
                    root.MaterialSettings.EmissionEnabled = true;
                    root.MaterialSettings.EmissionColor = new vec4(1f);
                    root.MaterialSettings.EmissionEnergy = 1f;
                    root.ApplyMaterialSettingsToMeshes();
                    Collect(root);
                    Equal(root.Visuals.Count, lights.Count, "Manual emission retains one light per mesh");
                    Check(root.Visuals.All(mesh => mesh.EmissionColor == vec3.Ones && mesh.EmissionEnergy == 1f),
                        "Auto-emission controls do not change manual fallback emission");
                    foreach (var mesh in root.Visuals)
                    {
                        vec3 expected = (root.GetWorldMatrix() * new vec4(mesh.BoundingSphereCenter, 1f)).xyz;
                        Check(lights.Any(light => (light.pos - expected).Length < 0.0001f),
                            "Manual emission retains the mesh-centered fallback");
                    }
                    root.MaterialSettings.AutoEmission = true;
                    root.MaterialSettings.EmissionEnabled = false;
                    root.ApplyMaterialSettingsToMeshes();
                    ExpectPositions(root, block + " re-enabled");
                    if (block == "glowstone")
                    {
                        var fingerprintMethod = typeof(ProjectSceneSerializer).Assembly
                            .GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
                            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
                        ulong Fingerprint() => (ulong)fingerprintMethod.Invoke(null, [new List<SceneObject> { root }])!;
                        ulong originalFingerprint = Fingerprint();
                        root.MaterialSettings.AutoEmissionColor = new vec4(0.3f, 0.5f, 0.75f, 1f);
                        Check(Fingerprint() != originalFingerprint, "Auto-emission color participates in object fingerprints");
                        root.MaterialSettings.AutoEmissionColor = new vec4(0.25f, 0.5f, 0.75f, 1f);
                        originalFingerprint = Fingerprint();
                        root.MaterialSettings.AutoEmissionEnergy = 3f;
                        Check(Fingerprint() != originalFingerprint, "Auto-emission energy participates in object fingerprints");
                        root.MaterialSettings.AutoEmissionEnergy = 2.5f;
                    }
                    var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(root);
                    Check(snapshot.AutoEmissionColor is { X: 0.25f, Y: 0.5f, Z: 0.75f } && snapshot.AutoEmissionEnergy == 2.5f,
                        "Auto-emission color and energy are saved");
                    var legacyEntry = System.Text.Json.JsonSerializer.Deserialize("""{"hasMaterialOverrides":true}""",
                        MineImatorSimplyRemade.AppJsonContext.Default.ProjectSceneObjectEntry)!;
                    Check(legacyEntry.AutoEmissionColor is { X: 1f, Y: 1f, Z: 1f, W: 1f } &&
                          legacyEntry.AutoEmissionEnergy == 1f,
                        "Older saved objects default to the previous white, 1x auto emission");
                    var restored = ProjectSceneSerializer.SpawnObjectFromEntry(snapshot, viewport, spawn) ??
                        throw new InvalidOperationException("Failed restoring emissive terrain");
                    try
                    {
                        ExpectPositions(restored, block + " restored from saved source");
                        Check(restored.MaterialSettings.AutoEmissionColor is { x: 0.25f, y: 0.5f, z: 0.75f } &&
                              restored.MaterialSettings.AutoEmissionEnergy == 2.5f,
                            "Auto-emission color and energy restore from saved objects");
                        Check(restored.Visuals.Where(mesh => mesh.AutoEmissionLevel > 0).All(mesh =>
                                Math.Abs(mesh.EmissionColor.x - 0.25f) < 0.0001f &&
                                Math.Abs(mesh.EmissionColor.y - 0.5f) < 0.0001f &&
                                Math.Abs(mesh.EmissionColor.z - 0.75f) < 0.0001f &&
                                Math.Abs(mesh.EmissionEnergy - mesh.AutoEmissionLevel / 7.5f * 2.5f) < 0.0001f),
                            "Restored auto-emission settings reach imported meshes");
                    }
                    finally
                    {
                        viewport.SceneObjects.Remove(restored);
                        foreach (var mesh in restored.Visuals) mesh.Dispose();
                    }
                    root.Modifiers = [new() { Count = 2, Distance = 100f }];
                    Collect(root);
                    Equal(4, lights.Count, "Array instances each retain both block lights");
                }
                finally
                {
                    viewport.SceneObjects.Remove(root);
                    foreach (var mesh in root.Visuals) mesh.Dispose();
                }
            }
        }
        finally
        {
            glContext!.Dispose();
        }
    }

    private static string WriteEmissiveSchematic(Fixture fixture, string block, bool legacy)
    {
        const int width = 41, height = 3, length = 3;
        var blocks = new byte[width * height * length];
        blocks[(1 * length + 1) * width] = legacy ? (byte)89 : (byte)1;
        blocks[(1 * length + 1) * width + 40] = legacy ? (byte)89 : (byte)1;
        blocks[width + 20] = legacy ? (byte)1 : (byte)2;
        var root = new TagCompound("Schematic");
        root.Value.Add(new TagShort("Width", width));
        root.Value.Add(new TagShort("Height", height));
        root.Value.Add(new TagShort("Length", length));
        if (legacy)
        {
            root.Value.Add(new TagString("Materials", "Alpha"));
            root.Value.Add(new TagByteArray("Blocks", blocks));
            root.Value.Add(new TagByteArray("Data", new byte[blocks.Length]));
        }
        else
        {
            root.Value.Add(new TagInt("Version", 2));
            var palette = new TagCompound("Palette");
            palette.Value.Add(new TagInt("minecraft:air", 0));
            palette.Value.Add(new TagInt("minecraft:" + block, 1));
            palette.Value.Add(new TagInt("minecraft:stone", 2));
            root.Value.Add(palette);
            root.Value.Add(new TagByteArray("BlockData", blocks));
        }
        string path = fixture.File($"{block}-{legacy}.schem", "");
        using var output = File.Create(path);
        using var gzip = new GZipStream(output, CompressionLevel.Fastest);
        new NbtDocument(root).Save(gzip);
        return path;
    }
}
