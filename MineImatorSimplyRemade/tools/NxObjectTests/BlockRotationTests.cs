using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using GlmSharp;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static unsafe void BlockRotationGraphics()
    {
        using var glfw = Silk.NET.GLFW.Glfw.GetApi();
        Check(glfw.Init(), "GLFW initialization");
        glfw.WindowHint(Silk.NET.GLFW.WindowHintBool.Visible, false);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintInt.ContextVersionMajor, 3);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintInt.ContextVersionMinor, 3);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintOpenGlProfile.OpenGlProfile, Silk.NET.GLFW.OpenGlProfile.Core);
        var window = glfw.CreateWindow(64, 64, "Block rotation test", null, null);
        Check(window != null, "OpenGL context");
        try
        {
            glfw.MakeContextCurrent(window);
            using var gl = GL.GetApi(glfw.GetProcAddress);
            using var fixture = new Fixture();
            const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
            string version = Path.Combine(ParticleDataRoot(), "minecraft", "versions", "26.3");
            typeof(BlockRegistry).GetProperty(nameof(BlockRegistry.VersionRoot))!.SetValue(null, version);
            var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", statics)!.GetValue(null)!;
            var parse = typeof(BlockRegistry).GetMethod("ParseBlockstate", statics,
                [typeof(string), typeof(JsonObject), typeof(string)])!;
            foreach (string name in new[]
                     {
                         "gold_block", "stone_button", "oak_button", "oak_trapdoor", "oak_door", "iron_door", "spruce_door",
                         "birch_door", "jungle_door", "acacia_door", "dark_oak_door", "oak_fence",
                         "nether_brick_fence", "oak_fence_gate", "glass_pane", "black_stained_glass", "oak_log",
                         "white_carpet", "orange_carpet", "magenta_carpet", "light_blue_carpet", "yellow_carpet",
                         "lime_carpet", "pink_carpet", "gray_carpet", "light_gray_carpet", "cyan_carpet",
                         "purple_carpet", "blue_carpet", "brown_carpet", "green_carpet", "red_carpet", "black_carpet"
                     })
            {
                var json = JsonNode.Parse(File.ReadAllText(Path.Combine(version, "blockstates", name + ".json")))!.AsObject();
                parse.Invoke(null, [name, json, ""]);
                blocks.Add(name);
                if (json["variants"] is JsonObject variants)
                {
                    foreach (var entry in BlockRegistry.GetVariants(name).Where(entry => entry.TopHalf == null))
                    {
                        var source = variants[entry.StateKey ?? entry.VariantKey]!;
                        int y = source["y"]?.GetValue<int>() ?? 0;
                        Equal((360 - y) % 360, entry.RotationY, name + ": registry uses mesher coordinates");
                    }
                }
            }

            var paneModel = BlockRegistry.ResolveModel("minecraft:block/glass_pane_post", blockName: "glass_pane");
            Check(paneModel?.ForceTranslucent == true, "New glass-pane texture descriptors preserve force_translucent");

            var viewport = new Viewport();
            var spawn = new SpawnMenu { Viewport = viewport, Gl = gl };
            var assembly = typeof(SpawnMenu).Assembly;
            var boundsType = assembly.GetType("MineImatorSimplyRemade.core.world.WorldBounds", true)!;
            var volumeType = assembly.GetType("MineImatorSimplyRemade.core.world.WorldVolume", true)!;
            var detector = assembly.GetType("MineImatorSimplyRemade.core.world.WorldSpecialBlocks", true)!;
            var importerType = assembly.GetType("MineImatorSimplyRemade.core.world.WorldSpecialBlockImporter", true)!;
            using var importer = (IDisposable)Activator.CreateInstance(importerType,
                [spawn, "", new List<ProjectAssetEntry>()])!;
            int scenarios = 0;

            List<(vec3 Position, vec3 Normal)> Geometry(SceneObject root)
            {
                var world = root.GetWorldMatrix();
                var normals = world.Inverse.Transposed;
                return root.Visuals.SelectMany(mesh => mesh.Vertices.Select((vertex, i) =>
                    ((world * new vec4(vertex, 1)).xyz, (normals * new vec4(mesh.Normals[i], 0)).xyz.Normalized)))
                    .ToList();
            }

            void SameGeometry(List<(vec3 Position, vec3 Normal)> expected, SceneObject actual, string label)
            {
                var remaining = Geometry(actual);
                Equal(expected.Count, remaining.Count, label + ": vertex count");
                foreach (var vertex in expected)
                {
                    int index = remaining.FindIndex(other => (vertex.Position - other.Position).Length < 0.0001f &&
                        (vertex.Normal - other.Normal).Length < 0.0001f);
                    Check(index >= 0, label + ": matching world-space vertex and normal");
                    remaining.RemoveAt(index);
                }
            }

            void DisposeObject(SceneObject root)
            {
                viewport.SceneObjects.Remove(root);
                foreach (var mesh in root.Visuals) mesh.Dispose();
            }

            void CheckTiledLog(BlockVariantEntry variant, int tileX, int tileY, int tileZ, string label)
            {
                var model = BlockRegistry.ResolveModel(variant.ModelPath, blockName: "oak_log") ??
                    throw new InvalidOperationException("Failed resolving oak log model " + variant.ModelPath);
                var meshes = MinecraftModelMesh.Build(gl, model, variant.RotationX, variant.RotationY,
                    blockName: "oak_log", tileX: tileX, tileY: tileY, tileZ: tileZ, textureLoader: _ => 1);
                try
                {
                    var faces = new List<(vec3 Normal, vec3 Center)>();
                    foreach (var mesh in meshes)
                    {
                        Equal(0, mesh.Vertices.Count % 6, label + ": complete face geometry");
                        for (int i = 0; i < mesh.Vertices.Count; i += 6)
                        {
                            vec3 center = vec3.Zero;
                            for (int j = 0; j < 6; j++) center += mesh.Vertices[i + j] / 6f;
                            faces.Add((mesh.Normals[i], center));
                        }
                    }

                    Equal(2 * (tileX * tileY + tileX * tileZ + tileY * tileZ), faces.Count,
                        label + ": exterior face count");
                    var dimensions = new[] { tileX, tileY, tileZ };
                    foreach (var (name, normal, axis, expectedCount) in new[]
                    {
                        ("-X", new vec3(-1, 0, 0), 0, tileY * tileZ),
                        ("+X", new vec3(1, 0, 0), 0, tileY * tileZ),
                        ("-Y", new vec3(0, -1, 0), 1, tileX * tileZ),
                        ("+Y", new vec3(0, 1, 0), 1, tileX * tileZ),
                        ("-Z", new vec3(0, 0, -1), 2, tileX * tileY),
                        ("+Z", new vec3(0, 0, 1), 2, tileX * tileY)
                    })
                    {
                        var side = faces.Where(face => (face.Normal - normal).Length < 0.001f).ToArray();
                        Equal(expectedCount, side.Length, label + ": " + name + " exterior coverage");
                        float boundary = normal[axis] < 0 ? 0f : dimensions[axis];
                        foreach (var face in side)
                            Near(boundary, face.Center[axis], label + ": " + name + " has no internal faces");
                    }
                }
                finally { foreach (var mesh in meshes) mesh.Dispose(); }
            }

            ResolvedBlockModel MakeTestModel(float[] from, float[] to, ElementRotation? rotation = null)
            {
                var model = new ResolvedBlockModel();
                model.Textures["all"] = "minecraft:block/oak_log";
                var element = new BlockModelElement { From = from, To = to, Rotation = rotation };
                foreach (string face in new[] { "down", "up", "north", "south", "west", "east" })
                    element.Faces.Add(face, new BlockModelFace { Texture = "#all" });
                model.Elements.Add(element);
                return model;
            }

            foreach (string axis in new[] { "x", "y", "z" })
            {
                var variant = BlockRegistry.GetVariants("oak_log").Single(entry => entry.StateKey == $"axis={axis}");
                CheckTiledLog(variant, 3, 1, 1, $"Oak log axis={axis}, tiled X");
                CheckTiledLog(variant, 1, 3, 1, $"Oak log axis={axis}, tiled Y");
                CheckTiledLog(variant, 1, 1, 3, $"Oak log axis={axis}, tiled Z");
                CheckTiledLog(variant, 2, 3, 4, $"Oak log axis={axis}, asymmetric grid");
            }

            var xLog = BlockRegistry.GetVariants("oak_log").Single(entry => entry.StateKey == "axis=x");
            CheckTiledLog(xLog, 4, 1, 1, "Oak log axis=x, user four-wide project case");

            var partial = MakeTestModel([0, 0, 0], [8, 16, 16]);
            var partialMeshes = MinecraftModelMesh.Build(gl, partial, variantRotY: 90,
                blockName: "oak_log", tileZ: 2, textureLoader: _ => 1);
            try
            {
                Equal(12, partialMeshes.Sum(mesh => mesh.Vertices.Count / 6),
                    "Rotated partial element keeps non-touching boundary faces");
            }
            finally { foreach (var mesh in partialMeshes) mesh.Dispose(); }

            var rotated = MakeTestModel([0, 0, 0], [16, 16, 16], new ElementRotation { Axis = "y", Angle = 45 });
            var rotatedMeshes = MinecraftModelMesh.Build(gl, rotated, blockName: "oak_log",
                tileX: 2, textureLoader: _ => 1);
            try
            {
                Equal(12, rotatedMeshes.Sum(mesh => mesh.Vertices.Count / 6),
                    "Element-rotated geometry remains excluded from internal-face culling");
            }
            finally { foreach (var mesh in rotatedMeshes) mesh.Dispose(); }

            void Scenario(string state, string? upper = null, (string Face, string Facing, bool Powered)? button = null)
            {
                string label = state + (upper == null ? "" : " + upper half");
                var bounds = Activator.CreateInstance(boundsType, [0, 0, 0, 0, upper == null ? 0 : 1, 0])!;
                var volume = Activator.CreateInstance(volumeType, [bounds])!;
                volumeType.GetMethod("Set")!.Invoke(volume, [0, 0, 0, state]);
                if (upper != null) volumeType.GetMethod("Set")!.Invoke(volume, [0, 1, 0, upper]);
                string path = fixture.NewPath(".schem");
                volumeType.GetMethod("SaveSchematic")!.Invoke(volume, [path, null]);
                var terrain = spawn.SpawnSchematicFromPath(path) ??
                    throw new InvalidOperationException("Failed importing " + label);
                try
                {
                    var expected = Geometry(terrain);
                    Check(expected.Count > 0, label + ": terrain geometry");
                    if (button is { } placement)
                    {
                        float depth = placement.Powered ? 1f / 16 : 2f / 16;
                        vec3 min = new(-3f / 16, 0, -2f / 16), max = new(3f / 16, depth, 2f / 16);
                        if (placement.Face == "ceiling") { min.y = 1 - depth; max.y = 1; }
                        if (placement.Facing is "east" or "west")
                        {
                            (min.x, min.z) = (min.z, min.x);
                            (max.x, max.z) = (max.z, max.x);
                        }
                        if (placement.Face == "wall")
                        {
                            min = new(-3f / 16, 6f / 16, -0.5f);
                            max = new(3f / 16, 10f / 16, -0.5f + depth);
                            if (placement.Facing == "north") { min.z = 0.5f - depth; max.z = 0.5f; }
                            if (placement.Facing is "east" or "west")
                            {
                                (min.x, min.z) = (min.z, min.x);
                                (max.x, max.z) = (max.z, max.x);
                                if (placement.Facing == "west") { min.x = 0.5f - depth; max.x = 0.5f; }
                            }
                        }
                        Near(min, new vec3(expected.Min(v => v.Position.x), expected.Min(v => v.Position.y),
                            expected.Min(v => v.Position.z)), label + ": expected mounting surface minimum");
                        Near(max, new vec3(expected.Max(v => v.Position.x), expected.Max(v => v.Position.y),
                            expected.Max(v => v.Position.z)), label + ": expected mounting surface maximum");
                    }

                    var plan = detector.GetMethod("Detect")!.Invoke(null, [volume])!;
                    var detected = ((IEnumerable)plan.GetType().GetProperty("Blocks")!.GetValue(plan)!).Cast<object>().ToArray();
                    Equal(1, detected.Length, label + ": one animatable block");
                    var converted = (SceneObject)importerType.GetMethod("Create")!.Invoke(importer, [detected[0], null])!;
                    try
                    {
                        SameGeometry(expected, converted, label + ": converted world import");
                        Check(spawn.RebuildBlockMeshes(converted), label + ": rebuild succeeds");
                        SameGeometry(expected, converted, label + ": rebuilt mesh");
                        Check(spawn.ApplyResourcePackToSpawnedObject(converted, ""), label + ": resource-pack reapply succeeds");
                        SameGeometry(expected, converted, label + ": resource-pack reapply");
                    }
                    finally { DisposeObject(converted); }
                }
                finally { DisposeObject(terrain); }
                scenarios++;
            }

            void CheckLegacyCarpetHeight()
            {
                var bounds = Activator.CreateInstance(boundsType, [0, 0, 0, 0, 0, 0])!;
                var volume = Activator.CreateInstance(volumeType, [bounds])!;
                volumeType.GetMethod("Set")!.Invoke(volume, [0, 0, 0, "legacy:171:14"]);
                string path = fixture.NewPath(".schem");
                volumeType.GetMethod("SaveSchematic")!.Invoke(volume, [path, null]);
                var carpet = spawn.SpawnSchematicFromPath(path) ??
                    throw new InvalidOperationException("Failed importing legacy red carpet");
                try
                {
                    var vertices = Geometry(carpet).Select(vertex => vertex.Position).ToArray();
                    Check(vertices.Length > 0, "Legacy carpet has rendered geometry");
                    Near(0f, vertices.Min(vertex => vertex.y), "Legacy carpet bottom remains on the block floor");
                    Near(1f / 16f, vertices.Max(vertex => vertex.y), "Legacy carpet uses its thin model height");
                }
                finally { DisposeObject(carpet); }
            }

            List<(vec3 Position, vec3 Normal)> ImportStates(string label, (int X, int Z, string State)[] states,
                bool checkTranslucent = false, Action<SceneObject>? inspect = null)
            {
                int maxX = states.Max(state => state.X);
                int maxZ = states.Max(state => state.Z);
                var bounds = Activator.CreateInstance(boundsType, [0, 0, 0, maxX, 0, maxZ])!;
                var volume = Activator.CreateInstance(volumeType, [bounds])!;
                foreach (var (x, z, state) in states)
                    volumeType.GetMethod("Set")!.Invoke(volume, [x, 0, z, state]);
                string path = fixture.NewPath(".schem");
                volumeType.GetMethod("SaveSchematic")!.Invoke(volume, [path, null]);
                var terrain = spawn.SpawnSchematicFromPath(path) ??
                    throw new InvalidOperationException("Failed importing " + label);
                try
                {
                    inspect?.Invoke(terrain);
                    if (checkTranslucent)
                    {
                        var meshes = terrain.Visuals.OfType<Mesh>().ToArray();
                        string meshStates = string.Join(", ", meshes.Select(mesh =>
                            $"{mesh.MinecraftTextureKey}:{mesh.IsTranslucent}"));
                        Check(meshes.Length > 0 && meshes.All(mesh => mesh.IsTranslucent),
                            label + ": texture descriptor uses alpha blending (" + meshStates + ")");
                    }
                    var geometry = Geometry(terrain);
                    Check(geometry.Count > 0, label + ": rendered geometry");
                    return geometry;
                }
                finally { DisposeObject(terrain); }
            }

            void CheckCubeUvs(IEnumerable<Mesh> meshes, string label, bool authored = false)
            {
                var vertices = meshes.SelectMany(mesh => mesh.Vertices.Select((p, i) =>
                    (Position: p, Normal: mesh.Normals[i], Uv: mesh.TexCoords[i]))).ToArray();
                foreach (var (normal, right, down) in new[]
                {
                    (-vec3.UnitX, vec3.UnitZ, -vec3.UnitY),
                    (vec3.UnitX, -vec3.UnitZ, -vec3.UnitY),
                    (-vec3.UnitY, vec3.UnitX, -vec3.UnitZ),
                    (vec3.UnitY, vec3.UnitX, vec3.UnitZ),
                    (-vec3.UnitZ, -vec3.UnitX, -vec3.UnitY),
                    (vec3.UnitZ, vec3.UnitX, -vec3.UnitY)
                })
                {
                    var face = vertices.Where(vertex => vertex.Normal == normal).ToArray();
                    string side = $"{label}, normal {normal}";
                    Equal(6, face.Length, side + ": face vertex count");
                    for (int i = 0; i < face.Length; i += 3)
                        Check(vec3.Dot(vec3.Cross(face[i + 1].Position - face[i].Position,
                            face[i + 2].Position - face[i].Position), normal) > 0, side + ": outward winding");
                    float left = face.Min(vertex => vec3.Dot(vertex.Position, right));
                    float top = face.Min(vertex => vec3.Dot(vertex.Position, down));
                    foreach (var vertex in face)
                    {
                        float x = vec3.Dot(vertex.Position, right) - left;
                        float y = vec3.Dot(vertex.Position, down) - top;
                        // Authored rectangle has reversed U and a clockwise quarter-turn.
                        Near(authored ? 0.75f - 0.625f * y : x, vertex.Uv.x, side + ": U");
                        Near(authored ? 0.875f - 0.625f * x : y, vertex.Uv.y, side + ": V");
                    }
                }
            }

            var uvModel = MakeTestModel([0, 0, 0], [16, 16, 16]);
            using (var implicitCube = MinecraftModelMesh.Build(gl, uvModel, textureLoader: _ => 1).Single())
                CheckCubeUvs([implicitCube], "Implicit block UVs");
            foreach (var face in uvModel.Elements[0].Faces.Values)
            {
                face.Uv = [12, 4, 2, 14];
                face.Rotation = 90;
            }
            using (var authoredCube = MinecraftModelMesh.Build(gl, uvModel, textureLoader: _ => 1).Single())
                CheckCubeUvs([authoredCube], "Authored block UVs", authored: true);

            uint testTexture = gl.GenTexture();
            TerrainAtlas.Textures.Add("gold_block", testTexture);
            try
            {
                gl.BindTexture(GLEnum.Texture2D, testTexture);
                byte[] colors = [255, 0, 0, 255, 0, 0, 255, 255];
                fixed (byte* pixels = colors)
                    gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba8, 2, 1, 0,
                        GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
                gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
                gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);

                using var fallback = MinecraftModelMesh.BuildTexturedFallbackCube(gl, null, blockNameHint: "gold_block");
                CheckCubeUvs([fallback], "Textured fallback UVs");
                ImportStates("Gold block schematic UVs", [(0, 0, "minecraft:gold_block")],
                    inspect: terrain =>
                    {
                        CheckCubeUvs(terrain.Visuals, "Culled schematic UVs");
                        var mesh = terrain.Visuals.Single();
                        mesh.Unlit = true;
                        var world = terrain.GetWorldMatrix();
                        var min = new vec3(mesh.Vertices.Min(p => p.x), mesh.Vertices.Min(p => p.y), mesh.Vertices.Min(p => p.z));
                        var max = new vec3(mesh.Vertices.Max(p => p.x), mesh.Vertices.Max(p => p.y), mesh.Vertices.Max(p => p.z));
                        var center = (world * new vec4((min + max) * 0.5f, 1)).xyz;
                        gl.Viewport(0, 0, 64, 64);
                        gl.Disable(GLEnum.Blend);
                        gl.Enable(GLEnum.CullFace);
                        gl.Enable(GLEnum.DepthTest);
                        var projection = mat4.Ortho(-0.5f, 0.5f, -0.5f, 0.5f, 0.1f, 10f);
                        byte* sample = stackalloc byte[4];
                        foreach (var normal in new[] { -vec3.UnitX, -vec3.UnitY, vec3.UnitZ })
                        {
                            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
                            var view = mat4.LookAt(center + normal * 3, center,
                                normal == -vec3.UnitY ? vec3.UnitZ : vec3.UnitY);
                            mesh.Render(world, view, projection, useSceneLighting: false);
                            gl.ReadPixels(16, 32, 1, 1, GLEnum.Rgba, GLEnum.UnsignedByte, sample);
                            Check(sample[0] > 200 && sample[2] < 20, $"Schematic face {normal}: red on left");
                            gl.ReadPixels(48, 32, 1, 1, GLEnum.Rgba, GLEnum.UnsignedByte, sample);
                            Check(sample[2] > 200 && sample[0] < 20, $"Schematic face {normal}: blue on right");
                        }
                    });
            }
            finally
            {
                TerrainAtlas.Textures.Remove("gold_block");
                gl.DeleteTexture(testTexture);
            }

            void SameImportedGeometry(string label,
                (int X, int Z, string State)[] legacy, (int X, int Z, string State)[] modern)
            {
                bool checkTranslucent = label.Contains("glass", StringComparison.OrdinalIgnoreCase) ||
                                        label.Contains("pane", StringComparison.OrdinalIgnoreCase);
                var expected = ImportStates(label + " legacy", legacy, checkTranslucent);
                var actual = ImportStates(label + " modern", modern, checkTranslucent);
                Equal(expected.Count, actual.Count, label + ": vertex count");
                foreach (var vertex in expected)
                {
                    int match = actual.FindIndex(other => (vertex.Position - other.Position).Length < 0.0001f &&
                        (vertex.Normal - other.Normal).Length < 0.0001f);
                    Check(match >= 0, label + ": vertex and normal parity");
                    actual.RemoveAt(match);
                }
            }

            string OakFenceState(bool north, bool east, bool south, bool west) =>
                $"minecraft:oak_fence[north={north.ToString().ToLowerInvariant()},east={east.ToString().ToLowerInvariant()}," +
                $"south={south.ToString().ToLowerInvariant()},west={west.ToString().ToLowerInvariant()}]";
            string NetherFenceState(bool north, bool east, bool south, bool west) =>
                $"minecraft:nether_brick_fence[north={north.ToString().ToLowerInvariant()},east={east.ToString().ToLowerInvariant()}," +
                $"south={south.ToString().ToLowerInvariant()},west={west.ToString().ToLowerInvariant()}]";
            string PaneState(bool north, bool east, bool south, bool west) =>
                $"minecraft:glass_pane[north={north.ToString().ToLowerInvariant()},east={east.ToString().ToLowerInvariant()}," +
                $"south={south.ToString().ToLowerInvariant()},west={west.ToString().ToLowerInvariant()}]";

            SameImportedGeometry("Oak fences connect along the row",
                [(0, 0, "legacy:85:0"), (1, 0, "legacy:85:0")],
                [(0, 0, OakFenceState(false, true, false, false)), (1, 0, OakFenceState(false, false, false, true))]);
            SameImportedGeometry("Nether brick fences connect along the row",
                [(0, 0, "legacy:113:0"), (1, 0, "legacy:113:0")],
                [(0, 0, NetherFenceState(false, true, false, false)), (1, 0, NetherFenceState(false, false, false, true))]);
            SameImportedGeometry("Oak and nether fences do not connect",
                [(0, 0, "legacy:85:0"), (1, 0, "legacy:113:0")],
                [(0, 0, OakFenceState(false, false, false, false)), (1, 0, NetherFenceState(false, false, false, false))]);
            SameImportedGeometry("Fence connects to a parallel gate",
                [(0, 0, "legacy:85:0"), (1, 0, "legacy:107:0")],
                [(0, 0, OakFenceState(false, true, false, false)),
                 (1, 0, "minecraft:oak_fence_gate[facing=south,in_wall=false,open=false,powered=false]")]);
            SameImportedGeometry("Fence does not connect to a perpendicular gate",
                [(0, 0, "legacy:85:0"), (1, 0, "legacy:107:1")],
                [(0, 0, OakFenceState(false, false, false, false)),
                 (1, 0, "minecraft:oak_fence_gate[facing=west,in_wall=false,open=false,powered=false]")]);
            SameImportedGeometry("Legacy glass panes connect along the row",
                [(0, 0, "legacy:102:0"), (1, 0, "legacy:102:0")],
                [(0, 0, PaneState(false, true, false, false)), (1, 0, PaneState(false, false, false, true))]);
            SameImportedGeometry("Legacy stained glass keeps its transparent sprite",
                [(0, 0, "legacy:95:15")], [(0, 0, "minecraft:black_stained_glass")]);
            SameImportedGeometry("An isolated boundary fence has no connections",
                [(0, 0, "legacy:85:0")],
                [(0, 0, OakFenceState(false, false, false, false))]);

            foreach (string name in new[] { "stone_button", "oak_button" })
            foreach (string face in new[] { "wall", "floor", "ceiling" })
            foreach (string facing in new[] { "north", "south", "east", "west" })
            foreach (bool powered in new[] { false, true })
                Scenario($"minecraft:{name}[face={face},facing={facing},powered={powered.ToString().ToLowerInvariant()}]",
                    button: (face, facing, powered));

            foreach (int id in new[] { 77, 143 })
            foreach (var (data, face, facing) in new[]
            {
                (0, "ceiling", "north"), (1, "wall", "east"), (2, "wall", "west"),
                (3, "wall", "south"), (4, "wall", "north"), (5, "floor", "north")
            })
            foreach (bool powered in new[] { false, true })
                Scenario($"legacy:{id}:{data + (powered ? 8 : 0)}", button: (face, facing, powered));

            foreach (string facing in new[] { "north", "south", "east", "west" })
            foreach (string open in new[] { "false", "true" })
            {
                foreach (string half in new[] { "bottom", "top" })
                    Scenario($"minecraft:oak_trapdoor[facing={facing},half={half},open={open}]");
                foreach (string hinge in new[] { "left", "right" })
                {
                    string properties = $"facing={facing},hinge={hinge},open={open}";
                    Scenario($"minecraft:iron_door[{properties},half=lower]",
                        $"minecraft:iron_door[{properties},half=upper]");
                }
            }

            foreach (int id in new[] { 64, 71, 193, 194, 195, 196, 197 })
            foreach (int facing in Enumerable.Range(0, 4))
            foreach (bool open in new[] { false, true })
            foreach (int hinge in Enumerable.Range(0, 2))
                Scenario($"legacy:{id}:{facing | (open ? 4 : 0)}", $"legacy:{id}:{8 | hinge}");

            CheckLegacyCarpetHeight();

            var multipart = typeof(BlockRegistry).GetMethod("GetMultipartVariants", statics)!;
            foreach (var (facing, y) in new[] { ("north", 0), ("east", 270), ("south", 180), ("west", 90) })
            {
                var properties = new Dictionary<string, string> { [facing] = "true" };
                var parts = (IReadOnlyList<BlockVariantEntry>)multipart.Invoke(null, ["oak_fence", properties, ""])!;
                Equal(2, parts.Count, "Fence has post and one connected side");
                Equal(y, parts[1].RotationY, "Multipart import retains correct " + facing + " rotation");
                Check(BlockRegistry.GetVariants("oak_fence").Contains(parts[1]),
                    "Multipart browser and import share mesher-coordinate entries");
            }
            Equal(GLEnum.NoError, gl.GetError(), "Block rotation OpenGL error");
            Console.WriteLine($"PASS Block rotations ({scenarios} schematic/world scenarios, rebuilds, resource-pack reapply and multipart)");
        }
        finally
        {
            glfw.DestroyWindow(window);
            glfw.Terminate();
        }
    }
}
