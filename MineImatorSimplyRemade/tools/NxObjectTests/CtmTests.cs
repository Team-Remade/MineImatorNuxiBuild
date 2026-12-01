using GlmSharp;
using ImageMagick;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.world;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;
using System.Reflection;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static unsafe void CtmGraphics()
    {
        using var glfw = Silk.NET.GLFW.Glfw.GetApi();
        Check(glfw.Init(), "CTM GLFW initialization");
        glfw.WindowHint(Silk.NET.GLFW.WindowHintBool.Visible, false);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintInt.ContextVersionMajor, 3);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintInt.ContextVersionMinor, 3);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintOpenGlProfile.OpenGlProfile, Silk.NET.GLFW.OpenGlProfile.Core);
        var window = glfw.CreateWindow(16, 16, "CTM regression", null, null);
        Check(window != null, "CTM OpenGL context");
        using var fixture = new Fixture();
        const string pack = "ctm-edge-regression";
        string packRoot = Path.Combine(fixture.Root, "mods", "resourcepacks", pack, "assets", "minecraft", "optifine", "ctm");
        try
        {
            WriteRule("compact", "ctm_compact", "0-4", Enumerable.Range(0, 5));
            WriteRule("standard", "ctm", "0-11 16-27 32-43 48-58",
                Enumerable.Range(0, 59).Where(i => i % 16 < 12));
            WriteRule("horizontal", "horizontal", "0-3", Enumerable.Range(0, 4));
            WriteRule("vertical", "vertical", "0-3", Enumerable.Range(0, 4));
            WriteRule("terrain_glass", "ctm_compact", "0-4", Enumerable.Range(0, 5),
                "matchBlocks=glass\nfaces=south");
            WriteRule("terrain_slab", "horizontal", "0-3", Enumerable.Range(0, 4),
                "matchBlocks=smooth_stone_slab\nfaces=south");
            WriteRule("terrain_stone", "horizontal", "0-3", Enumerable.Range(0, 4),
                "matchBlocks=stone\nconnect=tile\nfaces=south");
            fixture.File(Path.Combine(packRoot, "pattern", "repeat.properties"),
                "matchBlocks=ctm_pattern\nmatchTiles=ctm_edge\nmethod=repeat\nwidth=3\nheight=1\n" +
                "tiles=./extra/named-tile.png optifine/ctm/horizontal/2.png <default>");
            fixture.File(Path.Combine(packRoot, "pattern", "random.properties"),
                "matchBlocks=ctm_weighted\nmethod=random\ntiles=<skip> ./extra/named-tile.png\nweights=0 1");
            fixture.File(Path.Combine(packRoot, "pattern", "random_varied.properties"),
                "matchBlocks=ctm_varied\nmethod=random\ntiles=<skip> ./extra/named-tile.png\nsymmetry=all");
            fixture.File(Path.Combine(packRoot, "terrain_stone", "random.properties"),
                "matchBlocks=stone\nmatchTiles=textures/block/stone.png\nfaces=top\n" +
                "method=random\ntiles=<default> 1\nweights=0 7");
            fixture.File(Path.Combine(packRoot, "terrain_stone", "repeat.properties"),
                "matchBlocks=ctm_other_stone\nfaces=north\nmethod=repeat\nwidth=2\nheight=1\n" +
                "tiles=<default> optifine/ctm/pattern/extra/named-tile.png");
            Directory.CreateDirectory(Path.Combine(packRoot, "pattern", "extra"));
            using (var named = new MagickImage(MagickColors.Red, 2, 2))
                named.Write(Path.Combine(packRoot, "pattern", "extra", "named-tile.png"));
            glfw.MakeContextCurrent(window);
            using var gl = GL.GetApi(glfw.GetProcAddress);
            MinecraftDataLoader.SetProjectRoot(fixture.Root);
            CtmAtlas.Initialize(gl);

            var face = new BlockModelFace { Texture = "minecraft:block/ctm_edge" };
            var element = new BlockModelElement();
            element.Faces["south"] = face;
            var model = new ResolvedBlockModel();
            model.Elements.Add(element);

            var isolated = BuildFaces("compact");
            Equal(1, isolated.Count, "Uniform compact CTM stays a single quad");
            ExpectTile(isolated, new(0.25f, 0.25f), 0);

            var compact = BuildFaces("compact", x: 2, y: 2);
            ExpectTile(compact, new(0.25f, 0.75f), 2);
            var inside = ExpectTile(compact, new(0.75f, 0.75f), 1);
            Equal(new vec2(0.5f, 0), inside.MinUv, "CTM quadrant retains its starting UV");
            Equal(new vec2(1, 0.5f), inside.MaxUv, "CTM quadrant is not stretched to the full tile");
            ExpectTile(compact, new(0.75f, 0.25f), 3);
            ExpectTile(compact, new(0.25f, 0.25f), 0);
            ExpectTile(compact, new(1.25f, 0.75f), 1);

            face.Uv = [4, 0, 16, 16];
            var cropped = BuildFaces("compact", x: 2);
            ExpectTile(cropped, new(0.25f, 0.25f), 0);
            ExpectTile(cropped, new(0.4f, 0.25f), 3);
            face.Uv = null;
            face.Rotation = 90;
            var rotatedUv = BuildFaces("compact", x: 2);
            ExpectTile(rotatedUv, new(0.25f, 0.75f), 0);
            ExpectTile(rotatedUv, new(0.75f, 0.75f), 2);
            face.Rotation = 0;

            element.Faces.Clear();
            element.Faces["north"] = face;
            var rotatedBlock = BuildFaces("compact", z: 2, rotateY: 90, useZ: true);
            ExpectTile(rotatedBlock, new(0.25f, 0.25f), 0);
            ExpectTile(rotatedBlock, new(0.75f, 0.25f), 3);
            element.Faces.Clear();
            element.Faces["south"] = face;
            element.To = [16, 8, 16];
            ExpectTile(BuildFaces("compact", y: 2), new(0.25f, 0.25f), 0);
            element.To = [16, 16, 16];

            var standard = BuildFaces("standard", x: 3, y: 3);
            Equal(9, standard.Count, "Standard CTM uses one quad per face");
            ExpectTile(standard, new(0.25f, 0.25f), 49); // Template tile 37: right + top with a filled corner.
            ExpectTile(standard, new(1.25f, 1.25f), 34); // Template tile 26: fully surrounded.
            ExpectTile(standard, new(2.25f, 2.25f), 19); // Template tile 15: left + bottom.
            var horizontal = BuildFaces("horizontal", x: 2);
            ExpectTile(horizontal, new(0.25f, 0.25f), 0);
            ExpectTile(horizontal, new(1.25f, 0.25f), 2);
            var vertical = BuildFaces("vertical", y: 2);
            ExpectTile(vertical, new(0.25f, 0.25f), 0);
            ExpectTile(vertical, new(0.25f, 1.25f), 2);
            uint baseTexture = gl.GenTexture();
            TerrainAtlas.Textures.Add("ctm_edge", baseTexture);
            try
            {
                var patterned = BuildKeys("ctm_pattern", 4);
                Equal("named-tile", patterned[0], "Repeat loads named PNG relative to the rule");
                Equal("2", patterned[1], "Repeat loads paths relative to the namespace root");
                Equal("ctm_edge", patterned[2], "Repeat placeholder keeps the model's original texture");
                Equal(patterned[0], patterned[3], "Repeat wraps at the declared width");
                Check(BuildKeys("ctm_weighted", 4).All(key => key == "named-tile"), "Zero random weight excludes a tile");
                var varied = BuildKeys("ctm_varied", 16);
                Check(varied.Contains("ctm_edge") && varied.Contains("named-tile"), "Random choices vary and skip retains the base");
                Check(varied.SequenceEqual(BuildKeys("ctm_varied", 16)), "Random tiles are stable across a rebuild");
                Equal("ctm_edge", BuildKeys("ctm_other_pattern", 1)[0], "Matching just the texture does not activate a block-restricted rule");
            }
            finally
            {
                TerrainAtlas.Textures.Remove("ctm_edge");
                gl.DeleteTexture(baseTexture);
            }
            CheckTerrainCtm(gl, fixture, pack);
            Equal(GLEnum.NoError, gl.GetError(), "CTM mesh uploads have no OpenGL errors");

            string[] BuildKeys(string blockName, int tiles)
            {
                var meshes = MinecraftModelMesh.Build(gl, model, resourcePackId: pack, blockName: blockName, tileX: tiles);
                try
                {
                    return meshes.SelectMany(mesh => Enumerable.Range(0, mesh.Vertices.Count / 6).Select(i =>
                        (mesh.Vertices[i * 6].x, Key: mesh.MinecraftTextureKey[(mesh.MinecraftTextureKey.LastIndexOf('/') + 1)..])))
                        .OrderBy(face => face.x).Select(face => face.Key).ToArray();
                }
                finally { foreach (var mesh in meshes) mesh.Dispose(); }
            }

            List<(int Tile, vec2 Min, vec2 Max, vec2 MinUv, vec2 MaxUv)> BuildFaces(
                string method, int x = 1, int y = 1, int z = 1, int rotateY = 0, bool useZ = false)
            {
                var meshes = MinecraftModelMesh.Build(gl, model, variantRotY: rotateY,
                    blockName: "ctm_" + method, resourcePackId: pack, tileX: x, tileY: y, tileZ: z);
                try
                {
                    var faces = new List<(int, vec2, vec2, vec2, vec2)>();
                    foreach (var mesh in meshes)
                    {
                        Check(CtmAtlas.GetTextureKey(mesh.TextureId) != null, $"CTM tile loaded for {method}");
                        int tile = int.Parse(mesh.MinecraftTextureKey[(mesh.MinecraftTextureKey.LastIndexOf('/') + 1)..]);
                        for (int i = 0; i < mesh.Vertices.Count; i += 6)
                        {
                            var verts = mesh.Vertices.GetRange(i, 6);
                            var uvs = mesh.TexCoords.GetRange(i, 6);
                            faces.Add((tile,
                                new(verts.Min(p => useZ ? p.z : p.x), verts.Min(p => p.y)),
                                new(verts.Max(p => useZ ? p.z : p.x), verts.Max(p => p.y)),
                                new(uvs.Min(uv => uv.x), uvs.Min(uv => uv.y)),
                                new(uvs.Max(uv => uv.x), uvs.Max(uv => uv.y))));
                        }
                    }
                    return faces;
                }
                finally
                {
                    foreach (var mesh in meshes) mesh.Dispose();
                }
            }
        }
        finally
        {
            MinecraftDataLoader.SetProjectRoot(null);
            glfw.DestroyWindow(window);
            glfw.Terminate();
        }

        static (int Tile, vec2 Min, vec2 Max, vec2 MinUv, vec2 MaxUv) ExpectTile(
            List<(int Tile, vec2 Min, vec2 Max, vec2 MinUv, vec2 MaxUv)> faces, vec2 point, int tile)
        {
            var result = faces.Single(f => point.x > f.Min.x && point.x < f.Max.x &&
                                           point.y > f.Min.y && point.y < f.Max.y);
            Equal(tile, result.Tile, $"CTM tile at {point}");
            return result;
        }

        void WriteRule(string method, string format, string tiles, IEnumerable<int> ids, string? match = null)
        {
            string directory = Path.Combine(packRoot, method);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "edge.properties"),
                $"{match ?? $"matchBlocks=ctm_{method}"}\nmethod={format}\ntiles={tiles}\n");
            foreach (int id in ids)
            {
                using var image = new MagickImage(new MagickColor((byte)(id + 1), 0, 0), 2, 2);
                image.Write(Path.Combine(directory, $"{id}.png"));
            }
        }

        static void CheckTerrainCtm(GL gl, Fixture fixture, string pack)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            string version = Path.Combine(ParticleDataRoot(), "minecraft", "versions", "26.3");
            typeof(BlockRegistry).GetProperty(nameof(BlockRegistry.VersionRoot))!.SetValue(null, version);
            var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", flags)!.GetValue(null)!;
            var parse = typeof(BlockRegistry).GetMethod("ParseBlockstate", flags,
                [typeof(string), typeof(JsonObject), typeof(string)])!;
            foreach (string name in new[] { "glass", "stone", "smooth_stone_slab", "ctm_other_stone" })
            {
                string blockstate = name == "ctm_other_stone" ? "stone" : name;
                parse.Invoke(null, [name, JsonNode.Parse(File.ReadAllText(
                    Path.Combine(version, "blockstates", blockstate + ".json")))!.AsObject(), ""]);
                blocks.Add(name);
            }

            string[] baseKeys = ["glass", "stone", "smooth_stone", "smooth_stone_slab_side"];
            foreach (var key in baseKeys) TerrainAtlas.Textures.Add(key, gl.GenTexture());
            var spawn = new SpawnMenu { Gl = gl, Viewport = new Viewport { Gl = gl } };
            try
            {
                var volume = new WorldVolume(new WorldBounds(0, 0, 0, 4, 1, 0));
                volume.Set(0, 0, 0, "minecraft:glass");
                volume.Set(1, 0, 0, "minecraft:glass");
                volume.Set(0, 1, 0, "minecraft:glass");
                volume.Set(1, 1, 0, "minecraft:stone");
                volume.Set(3, 0, 0, "minecraft:ctm_other_stone");
                volume.Set(4, 0, 0, "minecraft:glass");
                string path = fixture.NewPath(".schem");
                volume.SaveSchematic(path);
                File.Copy(CacheFile(fixture, CachePayload(7)), path + ".meshcache");
                var schematic = spawn.SpawnSchematicFromPath(path, pack)!;
                try
                {
                    var inside = SouthFaceAt(schematic, -1.75f, 0.75f);
                    Check(inside.Mesh.MinecraftTextureKey.EndsWith("/terrain_glass/4", StringComparison.Ordinal),
                        "Terrain selects the concave CTM corner when the diagonal is a different block");
                    Equal(new vec2(0.5f, 0), inside.Mesh.TexCoords.GetRange(inside.Start, 6)
                        .Aggregate(new vec2(1f), (a, b) => new vec2(MathF.Min(a.x, b.x), MathF.Min(a.y, b.y))),
                        "Terrain retains compact quadrant UVs");
                    ExpectTile(schematic, -1.75f, 0.25f, "terrain_glass/3");
                    ExpectTile(schematic, 2.25f, 0.75f, "terrain_glass/0");
                    Check(schematic.Visuals.Single(m => m.MinecraftTextureKey == "glass").Normals.All(n => n.z < 0.99f),
                        "Only the south-facing glass uses the CTM rule");

                    using var build = spawn.CreateWorldPreviewBuild(volume, new WorldBlockFilter(), pack, CancellationToken.None);
                    while (!build.Advance()) build.PendingTask?.GetAwaiter().GetResult();
                    var world = build.TakeResult()!;
                    try
                    {
                        ExpectTile(world, -1.75f, 0.75f, "terrain_glass/4");
                        ExpectTile(world, 2.25f, 0.75f, "terrain_glass/0");
                    }
                    finally { foreach (var mesh in world.Visuals) mesh.Dispose(); }
                }
                finally { foreach (var mesh in schematic.Visuals) mesh.Dispose(); }

                var cached = spawn.SpawnSchematicFromPath(path)!;
                try
                {
                    Equal(new vec3(2, 1, 3), cached.SchematicDimensions,
                        "A fresh meshcache still takes precedence without a CTM pack");
                }
                finally { foreach (var mesh in cached.Visuals) mesh.Dispose(); }

                var strips = new WorldVolume(new WorldBounds(0, 0, 0, 4, 0, 0));
                strips.Set(0, 0, 0, "minecraft:smooth_stone_slab[type=bottom]");
                strips.Set(1, 0, 0, "minecraft:smooth_stone_slab[type=bottom]");
                strips.Set(2, 0, 0, "minecraft:smooth_stone_slab[type=top]");
                strips.Set(3, 0, 0, "minecraft:stone");
                strips.Set(4, 0, 0, "minecraft:ctm_other_stone");
                string stripPath = fixture.NewPath(".schem");
                strips.SaveSchematic(stripPath);
                var stripTerrain = spawn.CreateSchematicPreview(stripPath, pack);
                try
                {
                    ExpectTile(stripTerrain, -2f, 0.25f, "terrain_slab/0");
                    ExpectTile(stripTerrain, -1f, 0.25f, "terrain_slab/2");
                    ExpectTile(stripTerrain, 0f, 0.75f, "terrain_slab/3");
                    ExpectTile(stripTerrain, 1f, 0.25f, "terrain_stone/0");
                    Check(stripTerrain.Visuals.Any(m => m.MinecraftTextureKey.EndsWith("/terrain_stone/1", StringComparison.Ordinal) &&
                        m.Normals.All(n => n.y > 0.99f)), "Terrain applies a weighted random rule to its selected face");
                    Check(stripTerrain.Visuals.Any(m => m.MinecraftTextureKey.EndsWith("/pattern/extra/named-tile", StringComparison.Ordinal) &&
                        m.Normals.All(n => n.z < -0.99f)), "Terrain repeat wraps negative north-facing coordinates");
                    Equal("stone", SouthFaceAt(stripTerrain, 2f, 0.25f).Mesh.MinecraftTextureKey,
                        "Connect-by-tile can join a differently named neighbor without applying the rule to it");
                }
                finally { foreach (var mesh in stripTerrain.Visuals) mesh.Dispose(); }

                var vanilla = spawn.CreateSchematicPreview(stripPath, "");
                try
                {
                    Equal("smooth_stone_slab_side", SouthFaceAt(vanilla, -2f, 0.25f).Mesh.MinecraftTextureKey,
                        "Terrain without a selected CTM pack retains the original texture");
                }
                finally { foreach (var mesh in vanilla.Visuals) mesh.Dispose(); }
            }
            finally
            {
                foreach (var key in baseKeys)
                {
                    gl.DeleteTexture(TerrainAtlas.Textures[key]);
                    TerrainAtlas.Textures.Remove(key);
                }
            }

            static void ExpectTile(SceneObject terrain, float x, float y, string tile)
            {
                var mesh = SouthFaceAt(terrain, x, y).Mesh;
                Check(mesh.MinecraftTextureKey.EndsWith("/" + tile, StringComparison.Ordinal) &&
                    CtmAtlas.GetTextureKey(mesh.TextureId) == mesh.MinecraftTextureKey, $"Terrain CTM tile at ({x}, {y}): {tile}");
            }

            static (Mesh Mesh, int Start) SouthFaceAt(SceneObject terrain, float x, float y)
            {
                var matches = new List<(Mesh, int)>();
                foreach (var mesh in terrain.Visuals)
                    for (int i = 0; i < mesh.Vertices.Count; i += 6)
                    {
                        if (mesh.Normals[i].z < 0.99f) continue;
                        var vertices = mesh.Vertices.GetRange(i, 6);
                        if (x > vertices.Min(v => v.x) && x < vertices.Max(v => v.x) &&
                            y > vertices.Min(v => v.y) && y < vertices.Max(v => v.y))
                            matches.Add((mesh, i));
                    }
                return matches.Single();
            }
        }
    }
}
