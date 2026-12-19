using System.Reflection;
using System.Text.Json.Nodes;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemade.core.world;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static unsafe void WaterTerrainGraphics(bool testVeldrid)
    {
        var glContext = SdlGlContext.TryCreate("Water terrain regression", 64, 64);
        Check(glContext != null, "OpenGL context");
        try
        {
            using var gl = glContext!.CreateGL();
            using var fixture = new Fixture();
            uint Texture(string key, byte r, byte g, byte b, byte a)
            {
                uint texture = gl.GenTexture();
                gl.BindTexture(GLEnum.Texture2D, texture);
                byte[] pixels = [r, g, b, a];
                fixed (byte* p = pixels)
                    gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0,
                        GLEnum.Rgba, GLEnum.UnsignedByte, p);
                gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
                gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
                TerrainAtlas.Textures[key] = texture;
                TerrainAtlas.TilePixels[key] = pixels;
                return texture;
            }

            uint waterTexture = Texture("water_still", 0, 0, 255, 128);
            uint flowTexture = Texture("water_flow", 0, 0, 255, 128);
            uint stoneTexture = Texture("stone", 255, 0, 0, 255);
            try
            {
                const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
                string version = Path.Combine(ParticleDataRoot(), "minecraft", "versions", "26.4");
                typeof(BlockRegistry).GetProperty(nameof(BlockRegistry.VersionRoot))!.SetValue(null, version);
                var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", staticFlags)!.GetValue(null)!;
                var parse = typeof(BlockRegistry).GetMethod("ParseBlockstate", staticFlags,
                    [typeof(string), typeof(JsonObject), typeof(string)])!;
                foreach (string name in new[] { "water", "stone" })
                {
                    parse.Invoke(null, [name, JsonNode.Parse(File.ReadAllText(
                        Path.Combine(version, "blockstates", name + ".json")))!.AsObject(), ""]);
                    blocks.Add(name);
                }
                var viewport = new Viewport { Gl = gl };
                var spawn = new SpawnMenu { Viewport = viewport, Gl = gl };
                var volume = new WorldVolume(new WorldBounds(0, 0, 0, 1, 0, 0));
                volume.Set(0, 0, 0, "minecraft:water[level=0]");
                volume.Set(1, 0, 0, "minecraft:stone");
                string path = fixture.NewPath(".schem");
                volume.SaveSchematic(path);
                SceneObject FinishPreviewBuild(SpawnMenu.SchematicPreviewBuild build)
                {
                    var timeout = System.Diagnostics.Stopwatch.StartNew();
                    while (!build.Advance())
                    {
                        Check(timeout.Elapsed < TimeSpan.FromSeconds(30), "Asynchronous terrain finishes without blocking the UI");
                        SdlPlatform.PumpEvents();
                        if (build.PendingTask is { IsCompleted: false }) Thread.Sleep(1);
                    }
                    return build.TakeResult() ?? throw new InvalidOperationException("Missing asynchronous terrain");
                }
                var filter = new WorldBlockFilter();
                using (var build = spawn.CreateWorldPreviewBuild(volume, filter, "", CancellationToken.None))
                {
                    filter.Enabled = true;
                    filter.FilteredBlocks.Add("stone");
                    var asynchronous = FinishPreviewBuild(build);
                    try
                    {
                        var synchronous = spawn.CreateSchematicPreview(path, "");
                        try
                        {
                            Equal(synchronous.Visuals.Count, asynchronous.Visuals.Count, "Async preview snapshots the filter");
                            for (int i = 0; i < synchronous.Visuals.Count; i++)
                            {
                                var expected = synchronous.Visuals[i];
                                var actual = asynchronous.Visuals[i];
                                Check(expected.Vertices.SequenceEqual(actual.Vertices) &&
                                      expected.Normals.SequenceEqual(actual.Normals) &&
                                      expected.TexCoords.SequenceEqual(actual.TexCoords) &&
                                      expected.TextureId == actual.TextureId &&
                                      expected.RequiresTranslucentPass == actual.RequiresTranslucentPass,
                                    "Worker meshing preserves exact solid/fluid geometry, UVs and materials");
                            }
                        }
                        finally { foreach (var mesh in synchronous.Visuals) mesh.Dispose(); }
                    }
                    finally { foreach (var mesh in asynchronous.Visuals) mesh.Dispose(); }
                }
                using (var filteredBuild = spawn.CreateWorldPreviewBuild(volume, filter, "", CancellationToken.None))
                {
                    var filtered = FinishPreviewBuild(filteredBuild);
                    try { Check(filtered.Visuals.All(m => m.TextureId != stoneTexture), "New previews apply the updated filter"); }
                    finally { foreach (var mesh in filtered.Visuals) mesh.Dispose(); }
                }

                var dense = new WorldVolume(new WorldBounds(0, -64, 0, 63, 319, 63));
                for (int y = -64; y < 0; y++)
                for (int z = 0; z < 64; z++)
                for (int x = 0; x < 64; x++)
                    dense.Set(x, y, z, "minecraft:stone");
                using (var denseBuild = spawn.CreateWorldPreviewBuild(dense, new WorldBlockFilter(), "", CancellationToken.None))
                {
                    var timeout = System.Diagnostics.Stopwatch.StartNew();
                    double longestStage = 0;
                    bool done;
                    do
                    {
                        var stage = System.Diagnostics.Stopwatch.StartNew();
                        done = denseBuild.Advance();
                        longestStage = Math.Max(longestStage, stage.Elapsed.TotalMilliseconds);
                        Check(timeout.Elapsed < TimeSpan.FromSeconds(30), "Full-height terrain preview finishes");
                        SdlPlatform.PumpEvents();
                        if (!done && denseBuild.PendingTask is { IsCompleted: false }) Thread.Sleep(1);
                    } while (!done);
                    var denseScene = denseBuild.TakeResult()!;
                    try
                    {
                        Equal(6 * 64 * 64 * 6, denseScene.Visuals.Sum(m => m.Vertices.Count),
                            "Dense terrain culls all interior cube faces");
                        Console.WriteLine($"World preview maximum UI stage: {longestStage:F1} ms");
                        Check(longestStage < 100, "Full-height tile preparation avoids long UI stalls");
                    }
                    finally { foreach (var mesh in denseScene.Visuals) mesh.Dispose(); }
                }
                using (var importer = new WorldImporter(spawn, gl))
                {
                    const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                    object? Get(string name) => typeof(WorldImporter).GetField(name, fields)!.GetValue(importer);
                    void Set(string name, object value) => typeof(WorldImporter).GetField(name, fields)!.SetValue(importer, value);
                    void Call(string name) => typeof(WorldImporter).GetMethod(name, fields)!.Invoke(importer, null);
                    bool Busy() => (bool)typeof(WorldImporter).GetProperty("PreviewBusy", fields)!.GetValue(importer)!;
                    void Complete()
                    {
                        var timeout = System.Diagnostics.Stopwatch.StartNew();
                        while (Busy())
                        {
                            Call("CompletePreviewTasks");
                            Check(timeout.Elapsed < TimeSpan.FromSeconds(30), "World importer drains background work");
                            Thread.Sleep(1);
                        }
                        Check(Get("_error") == null, "World importer reports no asynchronous error");
                    }
                    var world = new MinecraftWorld(fixture.Root, "Preview fixture", false, 0, 0, 0,
                        [new WorldDimension("Overworld", fixture.Root, 0, -64, 319)]);
                    Set("_world", world);
                    Set("_worlds", new List<MinecraftWorld> { world });
                    Set("_open", true);
                    Set("_cameraInitialized", true);
                    Set("_cancellation", new CancellationTokenSource());
                    Set("_previewTileCount", 1);
                    var pending = (System.Collections.Concurrent.ConcurrentQueue<WorldVolume>)Get("_pendingTiles")!;
                    pending.Enqueue(volume);
                    Complete();
                    var original = (SceneObject)Get("_preview")!;
                    Check(original.Children.Count == 1, "Streamed tile installs in the importer");

                    var renderer = (PreviewRenderer)Get("_renderer")!;
                    var importerCamera = (Camera)Get("_camera")!;
                    importerCamera.Target = new vec3(0.5f, 0.5f, 0.5f);
                    importerCamera.Pitch = 0.5f;
                    importerCamera.Yaw = 0.7f;
                    importerCamera.Distance = 4f;
                    Set("_viewportSize", new System.Numerics.Vector2(64, 64));
                    var previousLighting = Mesh.SceneUBO;
                    using var freshLighting = new SceneUniformBuffer(gl);
                    Mesh.SceneUBO = freshLighting;
                    try
                    {
                        typeof(WorldImporter).GetMethod("RenderTerrainPreview", fields)!.Invoke(importer, [0d]);
                        byte[] previewPixels = Read(renderer.ColorTexture);
                        int redPixels = 0;
                        for (int i = 0; i < previewPixels.Length; i += 4)
                            if (previewPixels[i] > 70 && previewPixels[i] > previewPixels[i + 1] * 1.5f &&
                                previewPixels[i] > previewPixels[i + 2] * 1.2f)
                                redPixels++;
                        Check(redPixels > 20, $"Streamed red stone is visible with fresh scene lighting ({redPixels} pixels)");
                        Check(ReferenceEquals(Mesh.SceneUBO, freshLighting), "World importer preview restores scene lighting");
                    }
                    finally { Mesh.SceneUBO = previousLighting; }

                    var importerFilter = (WorldBlockFilter)Get("_blockFilter")!;
                    importerFilter.Enabled = true;
                    importerFilter.FilteredBlocks.Add("stone");
                    Call("BuildPreview");
                    Check(ReferenceEquals(original, Get("_preview")) && original.Children.Count == 1,
                        "Existing terrain remains visible during filter rebuilding");
                    Complete();
                    var updated = (SceneObject)Get("_preview")!;
                    Check(updated.Children.SelectMany(c => c.Visuals).All(m => m.TextureId != stoneTexture),
                        "Importer installs the current filter revision");

                    Call("BuildPreview");
                    Call("CompletePreviewTasks");
                    importer.Dispose();
                    Check(Get("_cancellation") == null, "Closing during meshing releases the streaming cancellation source");
                    importer.Open();
                    Complete();
                    Check(Get("_preview") is SceneObject { Children.Count: 1 },
                        "Reopening rebuilds cached terrain after cancelling a worker");
                }
                var terrain = spawn.SpawnSchematicFromPath(path) ??
                    throw new InvalidOperationException("Water/terrain import failed");
                try
                {
                    void CheckBatches()
                    {
                        Check(terrain.Visuals.Any(m => m.TextureId == waterTexture && m.RequiresTranslucentPass &&
                            m.UsesDefaultWaterMaterial), "Imported water retains its translucent, reflective material batch");
                        Check(terrain.Visuals.Any(m => m.TextureId == stoneTexture && !m.RequiresTranslucentPass),
                            "Opaque terrain remains separate from water");
                    }
                    CheckBatches();
                    Check(spawn.ApplyResourcePackToSpawnedObject(terrain, ""), "Terrain rebuild succeeds");
                    CheckBatches();
                }
                finally { foreach (var mesh in terrain.Visuals) mesh.Dispose(); }

                using var water = new PlaneMesh(gl, 3, 3, PlaneOrientation.XY)
                    { TextureId = waterTexture, IsTranslucent = true, Unlit = true, DoubleSided = true };
                using var stone = new PlaneMesh(gl, 3, 3, PlaneOrientation.XY)
                    { TextureId = stoneTexture, Unlit = true, DoubleSided = true };
                using var foreground = new PlaneMesh(gl, 3, 3, PlaneOrientation.XY)
                    { BlendColor = new vec4(0, 1, 0, 1), Unlit = true, DoubleSided = true };
                using var clone = water.Clone();
                Check(clone.RequiresTranslucentPass, "Cloning preserves water classification");
                clone.AlphaMode = MaterialAlphaMode.Clip;
                Check(!clone.RequiresTranslucentPass, "Explicit alpha clipping retains depth-writing behavior");

                var camera = new Camera { Target = vec3.Zero, Pitch = 0, Yaw = 0, Distance = 4 };
                var behind = mat4.Translate(new vec3(0, 0, -1));
                var ahead = mat4.Translate(new vec3(0, 0, 1));
                using var preview = new PreviewRenderer(gl, 64) { AutoRotateSpeed = 0 };
                const BindingFlags instanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                var render = typeof(Viewport).GetMethod("RenderDepthOrdered", instanceFlags)!;
                var lights = new List<(vec3, vec3, float, float, int, vec3, float, float, float, float, bool)>();
                byte[] Read(uint texture)
                {
                    byte[] pixels = new byte[64 * 64 * 4];
                    gl.BindTexture(GLEnum.Texture2D, texture);
                    fixed (byte* p = pixels)
                        gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.UnsignedByte, p);
                    return pixels;
                }
                int center = (32 * 64 + 32) * 4;
                float depth = 0;
                bool splitAoPasses = false;
                bool forceUnshaded = true;
                bool sceneDepthConfigured = false;
                byte[] Draw(params (Mesh mesh, mat4 model)[] draws)
                {
                    preview.Render([], "clear", 0, camera: camera);
                    uint fbo = (uint)typeof(PreviewRenderer).GetField("_fbo", instanceFlags)!.GetValue(preview)!;
                    gl.BindFramebuffer(GLEnum.Framebuffer, fbo);
                    if (!sceneDepthConfigured)
                    {
                        // Match the production viewport's depth format so the optical depth blit is valid.
                        uint rbo = (uint)typeof(PreviewRenderer).GetField("_rbo", instanceFlags)!.GetValue(preview)!;
                        gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthStencilAttachment, GLEnum.Renderbuffer, 0);
                        gl.BindRenderbuffer(GLEnum.Renderbuffer, rbo);
                        gl.RenderbufferStorage(GLEnum.Renderbuffer, GLEnum.DepthComponent24, 64, 64);
                        gl.FramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Renderbuffer, rbo);
                        gl.BindRenderbuffer(GLEnum.Renderbuffer, 0);
                        gl.Clear(ClearBufferMask.DepthBufferBit);
                        sceneDepthConfigured = true;
                    }
                    var items = draws.Select(d => (d.model, d.mesh, d.mesh.SortDepth, false, false, false)).ToList();
                    if (splitAoPasses)
                    {
                        var participants = items.Where(d => d.mesh != stone).ToList();
                        var excluded = items.Where(d => d.mesh == stone).ToList();
                        render.Invoke(viewport, [camera.GetViewMatrix(), camera.GetProjectionMatrix(1),
                            participants, lights, true, false, false]);
                        render.Invoke(viewport, [camera.GetViewMatrix(), camera.GetProjectionMatrix(1),
                            excluded, lights, true, false, false]);
                        render.Invoke(viewport, [camera.GetViewMatrix(), camera.GetProjectionMatrix(1),
                            items, lights, true, true, false]);
                    }
                    else
                        render.Invoke(viewport, [camera.GetViewMatrix(), camera.GetProjectionMatrix(1), items, lights, forceUnshaded, null, false]);
                    Check(gl.GetBoolean(GLEnum.DepthWritemask), "Scene pass restores depth writes");
                    float value;
                    gl.ReadPixels(32, 32, 1, 1, GLEnum.DepthComponent, GLEnum.Float, &value);
                    depth = value;
                    gl.BindFramebuffer(GLEnum.Framebuffer, 0);
                    return Read(preview.ColorTexture);
                }
                void Composite(byte[] pixels, string label)
                {
                    Check(pixels[center] is >= 120 and <= 135 && pixels[center + 2] is >= 120 and <= 135,
                        label + ": water blends over terrain, not the background");
                    Equal((byte)255, pixels[center + 3], label + ": terrain remains fully covered");
                }

                using (var surface = new PlaneMesh(gl, 3, 3, PlaneOrientation.XZ)
                       { MinecraftTextureKey = "water_still", WaterAffectedByWind = false, DoubleSided = true, IsTranslucent = true })
                {
                    var surfaceCamera = new Camera { Target = vec3.Zero, Pitch = MathF.PI / 4f, Distance = 4f };
                    var saved = (Mesh.WaterSurface, Mesh.EffectTime, Mesh.GlobalCameraPosition);
                    byte[] SurfaceAt(float seconds)
                    {
                        Mesh.EffectTime = seconds;
                        preview.Render([surface], "waves", 0, camera: surfaceCamera, isolatedLighting: true);
                        return Read(preview.ColorTexture);
                    }
                    try
                    {
                        Mesh.WaterSurface = WaterSurfaceSettings.Default;
                        byte[] first = SurfaceAt(0f);
                        Check(!first.SequenceEqual(SurfaceAt(1.5f)),
                            "Lit water waves change pixels even with water wind disabled");
                        Check(first.SequenceEqual(SurfaceAt(0f)), "Seeking back reproduces wave pixels");
                        Mesh.WaterSurface = Mesh.WaterSurface with { Strength = 0f };
                        byte[] calm = SurfaceAt(0f);
                        Check(!first.SequenceEqual(calm) && calm.SequenceEqual(SurfaceAt(1.5f)),
                            "Zero wave strength keeps the water material but stops normal animation");

                        forceUnshaded = false;
                        camera.Pitch = .25f;
                        Mesh.GlobalCameraPosition = camera.Position;
                        byte[] reflected = Draw((surface, mat4.Identity), (stone, behind));
                        Mesh.WaterSurface = Mesh.WaterSurface with { Enabled = false };
                        byte[] plain = Draw((surface, mat4.Identity), (stone, behind));
                        Check(reflected[center] >= plain[center] + 8,
                            "Default water reflects a red scene object through the production render pass");

                        using var floor = new PlaneMesh(gl, 4, 4, PlaneOrientation.XZ)
                            { Unlit = true, DoubleSided = true };
                        var below = mat4.Translate(new vec3(0, -.5f, 0));
                        camera.Pitch = .85f;
                        Mesh.GlobalCameraPosition = camera.Position;
                        Mesh.WaterSurface = WaterSurfaceSettings.Default with { Strength = 0f, MimicRtx = true };
                        byte[] clear = Draw((surface, mat4.Identity), (floor, below));
                        Mesh.WaterSurface = Mesh.WaterSurface with { RtxStyle = 1 };
                        byte[] tinted = Draw((surface, mat4.Identity), (floor, below));
                        Check(clear[center] >= tinted[center] + 25 && tinted[center + 2] >= tinted[center] + 15,
                            $"Clear preserves more red than tinted blue-green water ({clear[center]}, {tinted[center]}, {tinted[center + 2]})");
                        Mesh.WaterSurface = Mesh.WaterSurface with { MimicRtx = false };
                        byte[] off = Draw((surface, mat4.Identity), (floor, below));
                        Mesh.WaterSurface = Mesh.WaterSurface with { RtxStyle = 0 };
                        Check(off.SequenceEqual(Draw((surface, mat4.Identity), (floor, below))),
                            "Turning off Mimmic RTX restores the same appearance regardless of its saved style");

                        camera.Distance = 1f;
                        Mesh.GlobalCameraPosition = camera.Position;
                        Mesh.WaterSurface = WaterSurfaceSettings.Default with { Strength = 0f, MimicRtx = true };
                        using var stripe = new PlaneMesh(gl, 1, 1, PlaneOrientation.XY)
                            { BlendColor = new vec4(1f, 0f, 0f, 1f), Unlit = true, DoubleSided = true };
                        mat4 StripeAt(float row, float height, float distance)
                        {
                            float unitsPerPixel = distance * MathF.Tan(camera.FovY * .5f) / 32f;
                            return camera.GetViewMatrix().Inverse *
                                mat4.Translate(new vec3(0f, (row - 32f) * unitsPerPixel, -distance)) *
                                mat4.Scale(new vec3(64f * unitsPerPixel, height * unitsPerPixel, 1f));
                        }
                        var foregroundStripe = StripeAt(28f, 3f, .5f);
                        byte[] baseline = Draw((surface, mat4.Identity));
                        byte[] foregroundOnly = Draw((stripe, foregroundStripe));
                        byte[] withForeground = Draw((surface, mat4.Identity), (stripe, foregroundStripe));
                        Check(foregroundOnly[(28 * 64 + 32) * 4] > 240 &&
                            Math.Abs(withForeground[center] - baseline[center]) <= 1,
                            "Refraction must not drag a foreground stripe into the water");
                        byte[] withUnderwaterStripe = Draw((surface, mat4.Identity), (stripe, StripeAt(28f, 3f, 2f)));
                        Check(withUnderwaterStripe[center] >= baseline[center] + 25,
                            "Refraction still offsets a submerged stripe");

                        const float shallowY = -.025f;
                        float ShallowZ(float row)
                        {
                            var ray = camera.ProjectRayNormal(new System.Numerics.Vector2(32f, 64f - row),
                                System.Numerics.Vector2.Zero, new System.Numerics.Vector2(64f));
                            return (camera.Position + ray * ((shallowY - camera.Position.y) / ray.y)).z;
                        }
                        using var shallowStripe = new PlaneMesh(gl, 3f, 1f, PlaneOrientation.XZ)
                            { BlendColor = stripe.BlendColor, Unlit = true, DoubleSided = true };
                        float z1 = ShallowZ(26f), z2 = ShallowZ(30f);
                        var shallowTransform = mat4.Translate(new vec3(0f, shallowY, (z1 + z2) * .5f)) *
                            mat4.Scale(new vec3(1f, 1f, MathF.Abs(z1 - z2)));
                        var shallowBed = mat4.Translate(new vec3(0f, shallowY - .001f, 0f));
                        byte[] shallowBaseline = Draw((surface, mat4.Identity), (floor, shallowBed));
                        byte[] shallow = Draw((surface, mat4.Identity), (floor, shallowBed), (shallowStripe, shallowTransform));
                        int stripePixel = (28 * 64 + 32) * 4;
                        Check(shallow[stripePixel + 2] < shallowBaseline[stripePixel + 2] - 25 &&
                            Math.Abs(shallow[center + 2] - shallowBaseline[center + 2]) <= 1,
                            "A stripe just below the water stays in place instead of creating a detached shoreline strip");

                        foreach (bool top in new[] { false, true })
                        {
                            camera.Roll = top ? MathF.PI : 0f;
                            int edgeRow = top ? 63 : 0, probeRow = top ? 62 : 1;
                            int edgePixel = (edgeRow * 64 + 32) * 4, probePixel = (probeRow * 64 + 32) * 4;
                            baseline = Draw((surface, mat4.Identity));
                            byte[] edge = Draw((surface, mat4.Identity), (stripe, StripeAt(edgeRow + .5f, 1f, 2f)));
                            Check(edge[edgePixel] >= baseline[edgePixel] + 25 &&
                                Math.Abs(edge[probePixel] - baseline[probePixel]) <= 1,
                                $"Refraction must not stretch the {(top ? "top" : "bottom")} row into adjacent water");
                        }
                        Check(gl.GetError() == GLEnum.NoError, "Water optics leave OpenGL error-free");
                    }
                    finally
                    {
                        (Mesh.WaterSurface, Mesh.EffectTime, Mesh.GlobalCameraPosition) = saved;
                        camera.Pitch = 0f;
                        camera.Roll = 0f;
                        camera.Distance = 4f;
                        forceUnshaded = true;
                    }
                }

                byte[] solid = Draw((stone, behind));
                Check(solid[center] > 245 && solid[center + 2] < 5, "Opaque terrain baseline is red");
                float terrainDepth = depth;
                byte[] waterFirst = Draw((water, mat4.Identity), (stone, behind));
                Composite(waterFirst, "Water submitted before terrain");
                Near(terrainDepth, depth, "Water does not replace terrain depth");
                Check(waterFirst.SequenceEqual(Draw((stone, behind), (water, mat4.Identity))),
                    "Water/terrain pixels do not depend on batch insertion order");
                splitAoPasses = true;
                Check(waterFirst.SequenceEqual(Draw((water, mat4.Identity), (stone, behind))),
                    "Terrain excluded from AO still renders before translucent water");
                splitAoPasses = false;
                byte[] frontOnly = Draw((foreground, ahead));
                Check(frontOnly.SequenceEqual(Draw((water, mat4.Identity), (stone, behind), (foreground, ahead))),
                    "Opaque foreground still occludes water");
                water.IsTranslucent = false;
                byte[] layerOnly = Draw((water, mat4.Identity));
                Check(layerOnly.SequenceEqual(Draw((water, mat4.Identity), (stone, behind))),
                    "Ordinary alpha-blended model layers keep their depth-writing order");
                water.IsTranslucent = true;
                using var farWater = new PlaneMesh(gl, 3, 3, PlaneOrientation.XY)
                    { BlendColor = new vec4(0, 1, 0, 1), Alpha = .5f, IsTranslucent = true, Unlit = true, DoubleSided = true };
                var middle = mat4.Translate(new vec3(0, 0, -.5f));
                byte[] layers = Draw((water, mat4.Identity), (farWater, middle), (stone, behind));
                Check(Math.Abs(layers[center] - 64) <= 2 && Math.Abs(layers[center + 1] - 64) <= 2 &&
                    Math.Abs(layers[center + 2] - 128) <= 2, "Translucent batches blend back to front using world-space centers");
                Check(layers.SequenceEqual(Draw((farWater, middle), (stone, behind), (water, mat4.Identity))),
                    "Translucent batch sorting is independent of submission order");

                var root = new SceneObject();
                var waterNode = new SceneObject();
                waterNode.AddMesh(water);
                var stoneNode = new SceneObject { Position = new vec3(0, 0, -1) };
                stoneNode.AddMesh(stone);
                root.AddChild(waterNode);
                root.AddChild(stoneNode);
                preview.Render([], "hierarchy", 0, sceneRoot: root, camera: camera);
                Composite(Read(preview.ColorTexture), "World browser hierarchy");
                using var flatStone = stone.Clone();
                for (int i = 0; i < flatStone.Vertices.Count; i++)
                    flatStone.Vertices[i] += new vec3(0, 0, -1);
                flatStone.Upload();
                preview.Render([water, flatStone], "flat", 0, camera: camera);
                Composite(Read(preview.ColorTexture), "Flat spawn preview");

                if (testVeldrid)
                {
                    using var device = Veldrid.GraphicsDevice.CreateVulkan(new Veldrid.GraphicsDeviceOptions(
                        debug: false, swapchainDepthFormat: null, syncToVerticalBlank: false,
                        resourceBindingModel: Veldrid.ResourceBindingModel.Improved,
                        preferDepthRangeZeroToOne: true, preferStandardClipSpaceYDirection: true));
                    using var renderer = new VeldridSceneRenderer(device, gl);
                    byte[] DrawVeldrid(params (Mesh mesh, mat4 model)[] draws)
                    {
                        renderer.BeginFrame(64, 64, camera.GetViewMatrix(), camera.GetProjectionMatrix(1),
                            new System.Numerics.Vector4(.12f, .12f, .14f, 1));
                        foreach (var draw in draws.OrderBy(d =>
                                     d.mesh.GetRenderSortKey(d.model, camera.Position, d.mesh.SortDepth, 0)))
                            renderer.Draw(draw.mesh, draw.model, true);
                        renderer.EndFrame(preview.ColorTexture);
                        return Read(preview.ColorTexture);
                    }
                    Composite(DrawVeldrid((water, mat4.Identity), (stone, behind)), "Veldrid");
                    byte[] occluded = DrawVeldrid((water, mat4.Identity), (stone, behind), (foreground, ahead));
                    Check(occluded[center + 1] > 245 && occluded[center + 2] < 5,
                        "Veldrid opaque foreground occludes water");
                    renderer.BeginFrame(64, 64, camera.GetViewMatrix(), camera.GetProjectionMatrix(1),
                        System.Numerics.Vector4.Zero);
                    renderer.Draw(water, mat4.Identity, true);
                    renderer.Draw(stone, behind, true);
                    renderer.EndFrame(preview.ColorTexture);
                    Check(Read(preview.ColorTexture)[center] > 245,
                        "Veldrid water pipeline does not write depth even when submitted first");
                }
                Equal(GLEnum.NoError, gl.GetError(), "No OpenGL errors");
            }
            finally
            {
                foreach (string key in new[] { "water_still", "water_flow", "stone" })
                {
                    TerrainAtlas.Textures.Remove(key);
                    TerrainAtlas.TilePixels.Remove(key);
                }
                gl.DeleteTexture(waterTexture);
                gl.DeleteTexture(flowTexture);
                gl.DeleteTexture(stoneTexture);
            }
        }
        finally
        {
            glContext!.Dispose();
        }
    }
}
