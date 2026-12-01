using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cyotek.Data.Nbt;
using GlmSharp;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.history;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static string ParticleDataRoot()
    {
        for (DirectoryInfo? directory = new(Directory.GetCurrentDirectory()); directory != null; directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, "MineImatorSimplyRemade", "data");
            if (Directory.Exists(Path.Combine(path, "Particles"))) return path;
        }
        throw new DirectoryNotFoundException("Run the particle tests from the repository.");
    }

    private static ParticlePreset BasicParticlePreset() => new(JsonNode.Parse("""
        {
          "particles": {
            "spawn_constant": false, "spawn_amount": 1,
            "spawn_region_use": false, "bounding_box_type": "none",
            "destroy_at_time": false, "destroy_at_animation_finish": false,
            "types": [{
              "name": "test", "temp_type": "template", "sprite_template": "generic",
              "spawn_rate": 1, "sprite_template_still_frame": true,
              "scale": 1, "alpha": 1, "color": "#FFFFFF"
            }]
          },
          "templates": [], "resources": [], "timelines": []
        }
        """)!.AsObject());

    private static ParticlePresetSimulation Simulate(ParticlePreset preset, float time, vec3? origin = null)
    {
        var simulation = new ParticlePresetSimulation(preset, 123);
        simulation.Advance(time, true, origin ?? vec3.Zero, mat4.Identity);
        return simulation;
    }

    private static void ParticleBundled(Fixture f)
    {
        string data = ParticleDataRoot();
        string[] files = ParticlePreset.EnumerateFiles(Path.Combine(data, "Particles")).ToArray();
        Equal(15, files.Length, "Bundled preset count");
        foreach (string file in files)
        {
            ParticlePreset preset = ParticlePreset.Load(file);
            var simulation = new ParticlePresetSimulation(preset, 42);
            bool spawned = false;
            for (int step = 0; step < 180; step++)
            {
                simulation.Advance(1f / 60f, true, new vec3(0, 20, 0), mat4.Identity);
                spawned |= simulation.Particles.Count > 0;
                Check(simulation.Particles.Count <= ParticlePresetSimulation.SafetyLimit, "Particle count safety bound");
                foreach (var p in simulation.Particles)
                    Check(float.IsFinite(p.Position.LengthSqr) && float.IsFinite(p.Scale) &&
                        float.IsFinite(p.Alpha) && float.IsFinite(p.Rotation.LengthSqr), $"Invalid state: {file}");
            }
            Check(spawned, $"Preset emitted nothing: {file}");
            foreach (JsonObject type in preset.Types.Where(type => ParticlePreset.Text(type, "temp_type") == "template"))
            {
                string sprite = ParticlePreset.Text(type, "sprite_template");
                int frames = ParticlePreset.Sprite(sprite).Frames;
                for (int frame = 0; frame < frames; frame++)
                {
                    string name = frames == 1 ? sprite : $"{sprite}_{frame}";
                    Check(File.Exists(Path.Combine(data, "minecraft", "versions", "26.3", "textures", "particle", name + ".png")),
                        $"Missing bundled sprite: {name}");
                }
            }
        }
    }

    private static void ParticleEmission(Fixture f)
    {
        ParticlePreset preset = BasicParticlePreset();
        preset.Settings["spawn_constant"] = true;
        preset.Settings["spawn_amount"] = 600f;
        Equal(10, Simulate(preset, 1).Particles.Count, "Continuous amount is per minute");
        var chunks = new ParticlePresetSimulation(preset, 123);
        for (int step = 0; step < 120; step++) chunks.Advance(1f / 120f, true, vec3.Zero, mat4.Identity);
        Equal(10, chunks.Particles.Count, "Continuous rate is independent of chunk size");
        preset.Settings["spawn_constant"] = false;
        preset.Settings["spawn_amount"] = 10f;
        preset.Types[0]["spawn_rate"] = 0.3f;
        var other = (JsonObject)preset.Types[0].DeepClone();
        other["spawn_rate"] = 0.7f;
        ((JsonArray)preset.Settings["types"]!).Add(other);
        preset = new ParticlePreset(preset.Document);
        var burst = Simulate(preset, 1);
        Equal(3, burst.Particles.Count(p => p.TypeIndex == 0), "First weighted burst");
        Equal(7, burst.Particles.Count(p => p.TypeIndex == 1), "Second weighted burst");
        burst.Advance(1, true, vec3.Zero, mat4.Identity);
        Equal(10, burst.Particles.Count, "One-shot fires only once");
        Equal(10, Simulate(preset, 1).Particles.Count, "New simulation can replay a burst");
        preset.Settings["destroy_at_amount"] = true;
        preset.Settings["destroy_at_amount_val"] = 4f;
        Equal(4, Simulate(preset, 1).Particles.Count, "Oldest particles are removed at amount limit");
        preset.Settings["spawn_amount"] = 1000000f;
        preset.Settings["destroy_at_amount"] = false;
        Equal(ParticlePresetSimulation.SafetyLimit, Simulate(preset, 1f / 60f).Particles.Count, "Hard safety limit");
        var limited = new ParticlePresetSimulation(preset, 123, 37);
        limited.Advance(1f / 60f, true, vec3.Zero, mat4.Identity);
        Equal(37, limited.Particles.Count, "Project cap bounds a multi-type preset burst");
        preset.Settings["destroy_at_amount"] = true;
        preset.Settings["destroy_at_amount_val"] = 4;
        limited = new ParticlePresetSimulation(preset, 123, 37);
        limited.Advance(1f / 60f, true, vec3.Zero, mat4.Identity);
        Equal(4, limited.Particles.Count, "Smaller authored preset cap still takes precedence");
    }

    private static void ParticlePerformanceLimits(Fixture f)
    {
        var manager = ProjectManager.Instance;
        int originalLimit = manager.Manifest.Settings.MaxParticlesPerSpawner;
        var viewport = new Viewport();
        var spawn = new SpawnMenu { Viewport = viewport };
        var preset = BasicParticlePreset();
        preset.Settings["spawn_amount"] = 100;
        var emitter = new ParticleSpawnerSceneObject();
        emitter.SetPreset(preset.Document);
        viewport.SceneObjects.Add(emitter);
        string libraryId = Guid.NewGuid().ToString("N");
        var source = new ProjectSceneObjectEntry { LibraryEntryId = libraryId, Name = "Performance particle", ObjectType = "Object" };
        manager.Manifest.ObjectLibrary.Add(source);
        var libraryEmitter = new ParticleSpawnerSceneObject { Amount = 100, OneShot = true, LifetimeMin = 10, LifetimeMax = 10 };
        libraryEmitter.SetParticleSource(libraryId, source.Name);
        viewport.SceneObjects.Add(libraryEmitter);
        try
        {
            foreach (int limit in new[] { 37, 5, 80 })
            {
                manager.Manifest.Settings.MaxParticlesPerSpawner = limit;
                emitter.SimulateToTime(0.1f, viewport, spawn);
                libraryEmitter.SimulateToTime(0.1f, viewport, spawn);
                Equal(limit, emitter.ActiveParticleCount, "Preset cap changes take effect at the same timeline position");
                Equal(limit, libraryEmitter.ActiveParticleCount, "Library-object particle cap changes restart the burst");
                Equal(100, libraryEmitter.Amount, "Project cap preserves authored library amount");
                Equal(100f, ParticlePreset.Number(preset.Settings, "spawn_amount"), "Project cap preserves authored preset amount");
                Equal(limit, viewport.SceneObjects.Count(obj => obj.IsRuntimeTransient), "Preset restart cleans superseded runtime roots");
            }
            emitter.SimulateToTime(0, viewport, spawn);
            emitter.SimulateToTime(0.1f, viewport, spawn);
            Equal(80, emitter.ActiveParticleCount, "Backward seeking retains the project particle cap");
        }
        finally
        {
            emitter.ResetRuntime();
            libraryEmitter.ResetRuntime();
            manager.Manifest.ObjectLibrary.Remove(source);
            manager.Manifest.Settings.MaxParticlesPerSpawner = originalLimit;
        }
    }

    private static void ParticleTerrainDebris(Fixture f)
    {
        var cells = new SchematicDebrisRegion(0, 1, 2, 1, 1, 2).Cells(4, 3, 5).ToArray();
        Equal(28, cells[0].Index, "Schematic offset uses Y/Z/X storage order");
        Equal(new vec3(-1.5f, 1.5f, 0), cells[0].Center, "Schematic block center in local space");
        Equal(new vec3(-0.5f, 1.5f, 0), cells[1].Center, "End coordinate is inclusive");
        try
        {
            _ = new SchematicDebrisRegion(0, 0, 0, 4, 0, 0).Cells(4, 3, 5).ToArray();
            throw new Exception("Out-of-range debris box should fail");
        }
        catch (InvalidDataException) { }

        var box = new SchematicDebrisRegion(0, 0, 0, 4, 4, 4);
        var cylinder = box with { Shape = SchematicDebrisShape.Cylinder };
        var ellipsoid = box with { Shape = SchematicDebrisShape.Ellipsoid };
        bool Includes(SchematicDebrisRegion region, int index) => region.Cells(5, 5, 5).Any(cell => cell.Index == index);
        Check(Includes(box, 0) && !Includes(cylinder, 0) && !Includes(ellipsoid, 0),
            "Curved bounds exclude voxels in the box's corners");
        Check(Includes(cylinder, 10) && !Includes(ellipsoid, 10) && Includes(ellipsoid, 12),
            "Cylinder keeps its radius at the ends; ellipsoid narrows there");
        var offsetBox = new SchematicDebrisRegion(1, 1, 1, 3, 3, 3) { Shape = SchematicDebrisShape.Ellipsoid };
        var dimensions = new vec3(5);
        Equal(offsetBox with { MinX = 0 }, Viewport.MoveDebrisBounds(offsetBox, dimensions, 0, new vec3(-2, 1, 0)),
            "Dragging a face only changes its own edge and clamps to the schematic");
        Equal(offsetBox with { MaxY = 1 }, Viewport.MoveDebrisBounds(offsetBox, dimensions, 3, new vec3(0, -8, 0)),
            "Dragging the opposite face cannot invert the box");
        Equal(offsetBox with { MinX = 2, MaxX = 4, MinZ = 0, MaxZ = 2 },
            Viewport.MoveDebrisBounds(offsetBox, dimensions, 6, new vec3(8, 0.4f, -0.8f)),
            "Moving snaps and clamps each axis without resizing or changing the shape");

        var preset = new ParticlePreset(new TerrainDebris(5, "",
            [new("stone", "", cells[0].Center), new("stone", "", cells[1].Center)]).CreatePreset());
        using var sim = new ParticlePresetSimulation(preset, 12) { DebrisScale = 2 };
        var origin = new vec3(5, 6, 7);
        var rotation = mat4.RotateY(MathF.PI / 2);
        sim.Advance(0, true, origin, rotation);
        Equal(2, sim.Particles.Count, "One particle per occupied cell, already present at impact");
        var left = sim.Particles[0];
        Check(left.Body != null, "Debris uses a rigid body");
        Near(5, left.Position.x, "Rotated start X");
        Near(9, left.Position.y, "Scaled start Y");
        Near(10, left.Position.z, "Rotated start Z");
        sim.Advance(ParticlePresetSimulation.TimeStep, true, origin, rotation);
        Equal(2, sim.Particles.Count, "Burst fires once");
        Check(left.Position.y > 9 && left.Position.z > 10, "Debris launches upward and outward");
        using var limited = new ParticlePresetSimulation(preset, 12, 1);
        try
        {
            limited.Advance(0, true, origin, rotation);
            throw new Exception("A capped burst must not truncate the selected terrain");
        }
        catch (InvalidDataException) { Equal(0, limited.Particles.Count, "Over-limit creation is atomic"); }
    }

    private static unsafe void ParticleTerrainDebrisHandles(Fixture f)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        var selection = SelectionManager.Instance!;
        selection.ClearSelection();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new(800, 800);
            io.DeltaTime = 1f / 60;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;

            var viewport = new Viewport { PropertiesPanel = new PropertiesPanel() };
            var terrain = new SceneObject { SchematicDimensions = new vec3(7), PivotOffset = vec3.Zero };
            terrain.SetLocalPosition(new vec3(3, 0, 0));
            terrain.SetLocalRotation(new vec3(0, 0.3f, 0));
            terrain.AssignObjectId();
            viewport.SceneObjects.Add(terrain);
            selection.SelectObject(terrain);
            var initial = new SchematicDebrisRegion(1, 1, 1, 3, 3, 3) { Shape = SchematicDebrisShape.Ellipsoid };
            var editor = new PropertiesPanel.DebrisBoundsEditor(terrain, terrain, initial) { ShowHandles = true };
            typeof(PropertiesPanel).GetProperty("TerrainDebrisEditor", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(viewport.PropertiesPanel, editor);
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var input = typeof(Viewport).GetMethod("HandleTerrainDebrisInput", privateInstance)!;
            var overlay = typeof(Viewport).GetMethod("RenderTerrainDebrisOverlay", privateInstance)!;
            var min = new System.Numerics.Vector2(20, 40);
            var size = new System.Numerics.Vector2(600);
            var camera = viewport.Camera;
            camera.Target = (terrain.GetWorldMatrix() * new vec4(-1, 2.5f, -1, 1)).xyz;
            camera.Distance = 8;

            System.Numerics.Vector2 Screen(vec3 local) =>
                camera.UnprojectPosition((terrain.GetWorldMatrix() * new vec4(local, 1)).xyz, min, size);
            (bool Captured, int Vertices) Frame(System.Numerics.Vector2 mouse, bool down = false)
            {
                io.AddMousePosEvent(mouse.X, mouse.Y);
                io.AddMouseButtonEvent(0, down);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(700, 750), ImGuiCond.Always);
                ImGui.Begin("Debris bounds");
                bool captured = (bool)input.Invoke(viewport, [camera, min, size, false])!;
                var draw = ImGui.GetWindowDrawList();
                int before = draw.VtxBuffer.Size;
                overlay.Invoke(viewport, [camera, min, size]);
                int vertices = draw.VtxBuffer.Size - before;
                ImGui.End();
                ImGui.Render();
                return (captured, vertices);
            }

            var face = new vec3(0.5f, 2.5f, -1);
            var start = Screen(face);
            var end = Screen(face + vec3.UnitX);
            Frame(start);
            Check(Frame(start).Vertices > 100, "Ellipsoid outline and handles render in the viewport draw list");
            Check(Frame(start, true).Captured, "Clicking projected face handle captures viewport input");
            Check(Frame(end, true).Captured, "Face drag keeps input capture");
            Frame(end);
            Equal(initial with { MaxX = 4 }, editor.Region, "Mouse drag resizes the rotated schematic by one block");
            editor.ShowHandles = false;
            Equal(0, Frame(end).Vertices, "Closing bounds edit removes its overlay");
        }
        finally
        {
            selection.ClearSelection();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static void ParticleSpawnMenu(Fixture f)
    {
        string data = ParticleDataRoot();
        string[] files = ParticlePreset.EnumerateFiles(Path.Combine(data, "Particles")).ToArray();
        PropertyInfo version = typeof(BlockRegistry).GetProperty("VersionRoot")!;
        string original = (string)version.GetValue(null)!;
        try
        {
            version.SetValue(null, Path.Combine(data, "minecraft", "versions", "26.3"));
            var viewport = new Viewport();
            var spawn = new SpawnMenu { Viewport = viewport };
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(SpawnMenu).GetField("_particlePresetFiles", fields)!.SetValue(spawn, files.ToList());
            typeof(SpawnMenu).GetField("_selectedCategory", fields)!.SetValue(spawn, "Particle Spawners");
            var options = typeof(SpawnMenu).GetMethod("GetFilteredObjects", fields)!;
            Equal(16, ((List<string>)options.Invoke(spawn, null)!).Count, "Blank emitter plus all presets in menu");
            foreach (string file in files)
            {
                string name = Path.GetFileNameWithoutExtension(file);
                typeof(SpawnMenu).GetField("_searchQuery", fields)!.SetValue(spawn, name);
                var filtered = (List<string>)options.Invoke(spawn, null)!;
                int selected = filtered.FindIndex(option => option.EndsWith(name, StringComparison.Ordinal));
                Check(selected >= 0, "Preset must be searchable by name");
                typeof(SpawnMenu).GetField("_selectedObjectIndex", fields)!.SetValue(spawn, selected);
                Equal(file, (string)typeof(SpawnMenu).GetProperty("SelectedParticlePresetPath", fields)!.GetValue(spawn)!,
                    "Filtered menu selection resolves the correct file");
                ParticleSpawnerSceneObject emitter = spawn.SpawnParticlePresetObject(name, file)!;
                Check(emitter.Preset != null && emitter.ParticleLibraryEntryId == "", "Preset source does not need library objects");
                emitter.Position = new vec3(0, 20, 0);
                emitter.SimulateToTime(1.05f, viewport, spawn);
                foreach (var obj in viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient))
                    Check(obj is ParticleSpriteSceneObject || obj.SpawnCategory == "Blocks", "Preset visual source");
                emitter.ResetRuntime();
                viewport.SceneObjects.Remove(emitter);
                Equal(0, viewport.SceneObjects.Count, "Preset removal cleans its runtime roots");
            }
        }
        finally { version.SetValue(null, original); }
    }

    private static void ParticleParameters(Fixture f)
    {
        ParticlePreset preset = BasicParticlePreset();
        JsonObject type = preset.Types[0];
        type["spd_extend"] = true;
        type["spd"] = new JsonArray(16f, 32f, -16f);
        type["spd_add"] = new JsonArray(1f, 0f, 0f);
        type["spd_mul"] = new JsonArray(1f, 1f, 1f);
        type["rot_spd_extend"] = true;
        type["rot_spd"] = new JsonArray(30f, 60f, 90f);
        type["rot_spd_add"] = new JsonArray(1f, 0f, 0f);
        type["rot_spd_mul"] = new JsonArray(1f, 1f, 1f);
        type["scale_add"] = -0.25f;
        type["alpha_add"] = -0.5f;
        type["sprite_angle"] = 15f;
        type["sprite_angle_add"] = 30f;
        type["color"] = "#000000";
        type["color_mix_enabled"] = true;
        type["color_mix"] = "#FFFFFF";
        type["color_mix_time"] = 2f;
        var p = Simulate(preset, 1).Particles.Single();
        Near(2f, p.Position.y, "Y velocity and 16 pixel unit conversion");
        Near(-1f, p.Position.z, "Z velocity");
        Near(4.75f, p.Velocity.x, "Per-frame acceleration conversion");
        Near(90, p.AngularVelocity.x, "Angular acceleration");
        Near(0.75f, p.Scale, "Scale evolution");
        Near(0.5f, p.Alpha, "Alpha evolution");
        Near(45, p.SpriteAngle, "Sprite spin");
        Near(0.5f, p.Color.x, "Color mixing time");
        type["scale_israndom"] = true;
        type["scale_random_min"] = 2f;
        type["scale_random_max"] = 3f;
        type["scale_add"] = 0f;
        type["color_israndom"] = true;
        type["color_random_start"] = "#FF0000";
        type["color_random_end"] = "#0000FF";
        p = Simulate(preset, 1f / 60f).Particles.Single();
        Check(p.Scale >= 2 && p.Scale <= 3, "Random scale range");
        Near(1, p.StartColor.x + p.StartColor.z, "Color random interpolation");
        Near(0, p.StartColor.y, "Color random channel");
        type["angle_extend"] = true;
        type["angle"] = new JsonArray(180f, 0f, 0f);
        type["angle_speed"] = 16f;
        p = Simulate(preset, 1f / 60f).Particles.Single();
        Check(p.Direction.y < -0.99f, "Launch direction uses the preset's Y-up coordinates");
        type["orbit"] = true;
        var orbit = new ParticlePresetSimulation(preset, 123) { AttractorPosition = new vec3(10, 0, 0), AttractorForce = 2 };
        orbit.Advance(1f / 60f, true, vec3.Zero, mat4.Identity);
        Check(orbit.Particles[0].Velocity.x > p.Velocity.x, "Attractor force affects particle motion");
    }

    private static void ParticleCollisions(Fixture f)
    {
        ParticlePreset preset = BasicParticlePreset();
        preset.Settings["spawn_amount"] = 20f;
        preset.Settings["spawn_region_use"] = true;
        preset.Settings["spawn_region_type"] = "sphere";
        preset.Settings["spawn_region_sphere_radius"] = 16f;
        Check(Simulate(preset, 1f / 60f).Particles.All(p => p.Position.Length <= 1), "Sphere radius in pixels");
        preset.Settings["spawn_region_type"] = "box";
        preset.Settings["spawn_region_box_size"] = new JsonArray(32f, 16f, 0f);
        Check(Simulate(preset, 1f / 60f).Particles.All(p =>
            Math.Abs(p.Position.x) <= 1 && Math.Abs(p.Position.y) <= 0.5f && p.Position.z == 0), "Box dimensions");
        preset.Settings["spawn_region_use"] = false;
        preset.Settings["spawn_amount"] = 1f;
        preset.Settings["bounding_box_type"] = "ground";
        preset.Settings["bounding_box_ground_z"] = 0f;
        preset.Types[0]["spd_extend"] = true;
        preset.Types[0]["spd"] = new JsonArray(16f, -16f, 0f);
        preset.Types[0]["bounce"] = true;
        preset.Types[0]["bounce_factor"] = 0.5f;
        var p = Simulate(preset, 1f / 60f).Particles.Single();
        Near(0, p.Position.y, "Ground contact");
        Near(0.5f, p.Velocity.y, "Ground restitution");
        Near(1, p.Velocity.x, "Bounce preserves tangential velocity");
        preset.Settings["destroy_at_bounding_box"] = 1f;
        Equal(0, Simulate(preset, 1f / 60f).Particles.Count, "Destroy on contact");
        preset.Settings["bounding_box_type"] = "custom";
        preset.Settings["bounding_box_custom_start"] = new JsonArray(-1f, -1f, -1f);
        preset.Settings["bounding_box_custom_end"] = new JsonArray(1f, 1f, 1f);
        Equal(0, Simulate(preset, 1).Particles.Count, "Custom bounds destruction");
        preset.Settings["bounding_box_type"] = "spawn";
        preset.Settings["spawn_region_use"] = true;
        preset.Settings["spawn_region_type"] = "sphere";
        preset.Settings["spawn_region_sphere_radius"] = 0f;
        Equal(0, Simulate(preset, 1f / 60f).Particles.Count, "Spawn sphere bounds destruction");
    }

    private static void ParticleAnimation(Fixture f)
    {
        ParticlePreset preset = BasicParticlePreset();
        JsonObject type = preset.Types[0];
        type["sprite_template_still_frame"] = false;
        type["sprite_animation_speed"] = 7f;
        Near(4, Simulate(preset, 0.5f).Particles.Single().Frame, "Sprite frame progression");
        type["sprite_template_reverse"] = true;
        Equal(5, Simulate(preset, 0.25f).Particles.Single().Frame, "Reversed frames");
        type["sprite_template_reverse"] = false;
        type["sprite_animation_onend"] = 1f;
        Equal(0, Simulate(preset, 1).Particles.Single().Frame, "Looping frames");
        type["sprite_animation_onend"] = 2f;
        Equal(7, Simulate(preset, 1).Particles.Single().Frame, "Ping-pong endpoint");
        Equal(0, Simulate(preset, 2).Particles.Single().Frame, "Ping-pong return");
        type["sprite_animation_onend"] = 0f;
        preset.Settings["destroy_at_animation_finish"] = true;
        Equal(0, Simulate(preset, 1).Particles.Count, "Animation finish destruction");
        preset.Settings["destroy_at_animation_finish"] = false;
        preset.Settings["destroy_at_time"] = true;
        preset.Settings["destroy_at_time_seconds"] = 0.5f;
        Equal(0, Simulate(preset, 0.5f).Particles.Count, "Lifetime destruction");
        type["sprite_template"] = "flame";
        preset.Settings["destroy_at_time"] = false;
        preset.Settings["destroy_at_animation_finish"] = true;
        Equal(1, Simulate(preset, 2).Particles.Count, "Single-frame templates have no animation end");
    }

    private static void ParticleRuntime(Fixture f)
    {
        var emitter = new ParticleSpawnerSceneObject { Seed = 43 };
        emitter.SetPreset(ParticlePreset.Load(Path.Combine(ParticleDataRoot(), "Particles", "Effects", "Explosion.miparticles")).Document);
        var viewport = new Viewport();
        var spawn = new SpawnMenu { Viewport = viewport };
        viewport.SceneObjects.Add(emitter);
        emitter.Position = new vec3(0, 20, 0);
        emitter.SimulateToTime(0.1f, viewport, spawn);
        Check(emitter.ActiveParticleCount > 0, "Runtime creates preset particles without a library entry");
        var first = viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient).Select(obj => obj.Position).ToArray();
        Check(first.Length > 0, "Preset visuals registered");
        Check(viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient).All(obj => !obj.IsSelectable && obj.HideInSceneTree),
            "Transient particles are hidden from editing");
        emitter.ObjectVisible = false;
        Check(viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient).All(obj => !obj.GetEffectiveVisibility()),
            "Top-level particles inherit emitter visibility");
        emitter.ObjectVisible = true;
        emitter.Freeze = true;
        emitter.Step(0.1f, viewport, spawn);
        Check(first.SequenceEqual(viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient).Select(obj => obj.Position)),
            "Freeze holds existing particles");
        emitter.Freeze = false;
        emitter.SimulateToTime(0, viewport, spawn);
        Equal(0, emitter.ActiveParticleCount, "Backward seek clears runtime");
        emitter.SimulateToTime(0.1f, viewport, spawn);
        Check(first.SequenceEqual(viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient).Select(obj => obj.Position)),
            "Backward seek reproduces positions");
        emitter.ResetRuntime();
        Equal(1, viewport.SceneObjects.Count, "Restart cleans all transient roots");
        emitter.Step(0.1f, viewport, spawn);
        Check(emitter.ActiveParticleCount > 0 && emitter.Emitting, "Burst restart preserves authored emitting state");
        emitter.SetExplicitMaterialSettings();
        emitter.MaterialSettings.EmissionEnabled = true;
        emitter.MaterialSettings.EmissionEnergy = 3;
        emitter.MaterialSettings.AlbedoColor = new vec4(0.5f, 0.75f, 1, 0.25f);
        emitter.Step(1f / 60f, viewport, spawn);
        Check(viewport.SceneObjects.Where(obj => obj.IsRuntimeTransient).All(obj =>
            obj.MaterialSettings.EmissionEnabled && obj.MaterialSettings.EmissionEnergy == 3 &&
            obj.MaterialSettings.AlbedoColor.w <= 0.25f), "Emitter material reaches runtime particles");
        emitter.ResetRuntime();
    }

    private static void ParticleRuntimePersistence(Fixture f)
    {
        var emitter = new ParticleSpawnerSceneObject { Name = "emitter" };
        emitter.SetPreset(BasicParticlePreset().Document);
        var authored = Node("authored hidden plane");
        authored.ObjectType = "Plane";
        authored.SpawnCategory = "Primitives";
        authored.IsSelectable = false;
        authored.HideInSceneTree = true;
        var viewport = new Viewport();
        viewport.SceneObjects.AddRange([emitter, authored]);
        var spawn = new SpawnMenu { Viewport = viewport };
        var manifest = new ProjectManifest();
        ProjectSceneSerializer.WriteSceneToManifest(manifest, viewport);
        ulong before = SceneObjectFingerprint.Compute(viewport.SceneObjects);
        emitter.SimulateToTime(0.1f, viewport, spawn);
        var particles = viewport.SceneObjects.OfType<ParticleSpriteSceneObject>().ToArray();
        Equal(1, particles.Length, "Actual sprite spawned before saving");
        viewport.SceneObjects.Remove(particles[0]);
        viewport.SceneObjects.Insert(1, particles[0]);
        Equal(before, SceneObjectFingerprint.Compute(viewport.SceneObjects), "Runtime roots do not dirty authored state");
        particles[0].Position = new vec3(10, 20, 30);
        Equal(before, SceneObjectFingerprint.Compute(viewport.SceneObjects), "Runtime movement does not dirty authored state");
        var nested = Node("nested runtime");
        nested.IsRuntimeTransient = true;
        emitter.AddChild(nested);
        ProjectSceneSerializer.WriteSceneToManifest(manifest, viewport);
        Check(manifest.SceneObjects.Select(entry => entry.ObjectId).SequenceEqual([emitter.ObjectId, authored.ObjectId]),
            "Only authored roots saved in order");
        Equal(0, manifest.SceneObjects[0].Children.Count, "Nested runtime nodes are excluded");
        Check(manifest.ObjectLibrary.Select(entry => entry.ObjectId).SequenceEqual([emitter.ObjectId, authored.ObjectId]),
            "Runtime roots are not added to the object library");
        Equal("", particles[0].LibrarySourceId, "Runtime roots are not assigned library sources");
        Equal("", nested.LibrarySourceId, "Runtime children are not assigned library sources");
        string json = JsonSerializer.Serialize(manifest, AppJsonContext.Default.ProjectManifest);
        var saved = JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectManifest)!;
        var loaded = new Viewport();
        ProjectSceneSerializer.LoadSceneFromManifest(saved, loaded, new SpawnMenu { Viewport = loaded });
        Equal(2, loaded.SceneObjects.Count, "Reload contains no baked particle planes");
        Check(loaded.SceneObjects[0] is ParticleSpawnerSceneObject restored && restored.Preset != null,
            "Reload retains authored spawner preset");
        Check(!loaded.SceneObjects[1].IsSelectable && loaded.SceneObjects[1].HideInSceneTree,
            "Legitimate hidden authored objects are preserved");
        emitter.ResetRuntime();
    }

    private static void ParticleDeletion(Fixture f)
    {
        foreach (bool grouped in new[] { false, true })
        {
            var emitter = new ParticleSpawnerSceneObject { Name = "emitter" };
            emitter.SetPreset(BasicParticlePreset().Document);
            var nestedEmitter = new ParticleSpawnerSceneObject { Name = "nested emitter" };
            nestedEmitter.SetPreset(BasicParticlePreset().Document);
            emitter.AddChild(nestedEmitter);
            SceneObject root = grouped ? Node("group") : emitter;
            if (grouped) root.AddChild(emitter);
            var keep = Node("keep");
            var viewport = new Viewport();
            viewport.SceneObjects.AddRange([root, keep]);
            var spawn = new SpawnMenu { Viewport = viewport };
            emitter.SimulateToTime(0.1f, viewport, spawn);
            nestedEmitter.SimulateToTime(0.1f, viewport, spawn);
            Equal(2, viewport.SceneObjects.OfType<ParticleSpriteSceneObject>().Count(), "Both spawners emit sprites");
            var selection = SelectionManager.Instance;
            selection.ClearSelection();
            selection.SelectObject(root);
            selection.SelectObject(nestedEmitter);
            var before = new SceneHistoryAction.HierarchyState(viewport);
            var project = SceneHistoryAction.ProjectState.Capture(ProjectManager.Instance.Manifest);
            new SceneTree { Viewport = viewport }.DeleteSelectedObjects();
            Check(viewport.SceneObjects.SequenceEqual([keep]), "Deletion removes all owned runtime roots and preserves other objects");
            Equal(0, emitter.ActiveParticleCount, "Deleted emitter simulation cleared");
            Equal(0, nestedEmitter.ActiveParticleCount, "Deleted descendant simulation cleared");
            var after = SceneHistoryAction.HierarchyState.Capture(viewport, before);
            var action = SceneHistoryAction.Create([], before, after, project, project);
            Check(action != null, "Deletion creates hierarchy history");
            for (int i = 0; i < 2; i++)
            {
                Check(action!.Apply(viewport, null, undo: true), "Undo restores deleted hierarchy");
                Check(viewport.SceneObjects.SequenceEqual([root, keep]), "Undo does not restore baked particle objects");
                emitter.SimulateToTime(0.1f, viewport, spawn);
                nestedEmitter.SimulateToTime(0.1f, viewport, spawn);
                Equal(2, viewport.SceneObjects.OfType<ParticleSpriteSceneObject>().Count(), "Undo allows particles to be simulated again");
                Check(action.Apply(viewport, null, undo: false), "Redo deletes hierarchy");
                Check(viewport.SceneObjects.SequenceEqual([keep]), "Redo clears regenerated sprites");
            }
            var manifest = new ProjectManifest();
            ProjectSceneSerializer.WriteSceneToManifest(manifest, viewport);
            var loaded = new Viewport();
            ProjectSceneSerializer.LoadSceneFromManifest(manifest, loaded, new SpawnMenu { Viewport = loaded });
            Equal(1, loaded.SceneObjects.Count, "Deleted sprites remain absent after reload");
            Equal(keep.ObjectId, loaded.SceneObjects[0].ObjectId, "Unrelated authored object survives reload");
            selection.ClearSelection();
        }
    }

    private static void ParticlePersistence(Fixture f)
    {
        var emitter = new ParticleSpawnerSceneObject { Name = "preset", Seed = 92, Freeze = true, AttractorForce = 2 };
        emitter.SetPreset(ParticlePreset.Load(Path.Combine(ParticleDataRoot(), "Particles", "Effects", "Fountain of cakes.miparticles")).Document);
        var parent = Node("parent");
        var target = Node("attractor");
        parent.AddChild(emitter);
        parent.AddChild(target);
        emitter.AttractorObjectId = target.ObjectId;
        var (manifest, _) = f.Roundtrip(parent);
        ProjectSceneObjectEntry entry = manifest.Root.Children[0];
        Check(JsonNode.DeepEquals(emitter.Preset, entry.ParticlePreset), "Source-generated preset archive roundtrip");
        Equal(target.ObjectId, entry.ParticleAttractorObjectId, "Internal attractor reference persisted");
        var viewport = new Viewport();
        var spawn = new SpawnMenu { Viewport = viewport };
        var imported = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, viewport, spawn)!;
        var restored = (ParticleSpawnerSceneObject)imported.Children[0];
        Equal(imported.Children[1].ObjectId, restored.AttractorObjectId, "Imported attractor reference remapped");
        Check(JsonNode.DeepEquals(emitter.Preset, restored.Preset), "Runtime import settings");
        Equal(92, restored.Seed, "Seed persisted");
        Check(restored.Freeze, "Freeze persisted");
        var libraryClone = typeof(PropertiesPanel).GetMethod("CloneLibraryEntryRecursive", BindingFlags.Static | BindingFlags.NonPublic)!;
        var clonedEntry = (ProjectSceneObjectEntry)libraryClone.Invoke(null, [entry])!;
        Check(JsonNode.DeepEquals(entry.ParticlePreset, clonedEntry.ParticlePreset), "Library clone settings");
        var duplicate = typeof(SceneTree).GetMethod("CreateSceneObjectDuplicate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var clone = (ParticleSpawnerSceneObject)duplicate.Invoke(new SceneTree(), [emitter, new Dictionary<string, string>()])!;
        Check(JsonNode.DeepEquals(emitter.Preset, clone.Preset), "Scene duplicate settings");
        Check(!ReferenceEquals(emitter.Preset, clone.Preset), "Duplicate must own its preset");
        var fingerprint = typeof(ProjectSceneSerializer).Assembly.GetType("MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!
            .GetMethod("Compute", BindingFlags.Static | BindingFlags.Public)!;
        ulong Hash() => (ulong)fingerprint.Invoke(null, [new List<SceneObject> { emitter }])!;
        ProjectSceneObjectEntry snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(emitter);
        ulong initial = Hash();
        emitter.Preset!["particles"]!["spawn_amount"] = 13f;
        Check(initial != Hash(), "Dirty fingerprint includes preset parameters");
        typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [emitter, snapshot, null]);
        Equal(initial, Hash(), "Undo restores preset and common state");
        Check(!ReferenceEquals(snapshot.ParticlePreset, emitter.Preset), "Undo snapshot must stay independent");
        clonedEntry.ParticlePreset!["particles"]!["spawn_amount"] = 4f;
        Check(!JsonNode.DeepEquals(clonedEntry.ParticlePreset, entry.ParticlePreset), "Library clone must own its preset");
    }

    private static vec3[] ParticleTestFloor() =>
        [new(-10, 0, -10), new(10, 0, -10), new(10, 0, 10), new(-10, 0, -10), new(10, 0, 10), new(-10, 0, 10)];

    private static void ParticleRigidBodyMotion(Fixture f)
    {
        ParticlePreset preset = BasicParticlePreset();
        var block = (JsonObject)preset.Types[0].DeepClone();
        block["temp_type"] = "templateobj";
        block["temp"] = "block";
        block[ParticlePreset.RigidBodyKey] = true;
        block[ParticlePreset.RestitutionKey] = 0.8f;
        block["scale"] = 0.2f;
        block["spd_extend"] = true;
        block["spd"] = new JsonArray(0, -320, 0);
        block["rot_spd"] = new JsonArray(30, 30, 30);
        ((JsonArray)preset.Settings["types"]!).Add(block);
        preset.Document["templates"] = new JsonArray(new JsonObject
        {
            ["id"] = "block", ["type"] = "block", ["block"] = new JsonObject { ["name"] = "stone" }
        });
        vec3[] floor = ParticleTestFloor();
        ClothTriangle[] triangles = [new(floor[0], floor[1], floor[2]), new(floor[3], floor[4], floor[5])];
        using var sim = new ParticlePresetSimulation(new ParticlePreset(preset.Document), 1, 8)
        {
            SceneColliders = () => triangles
        };
        vec3 origin = new(0, 2, 0);
        float minY = origin.y;
        bool bounced = false;
        for (int i = 0; i < 30; i++)
        {
            sim.Advance(ParticlePresetSimulation.TimeStep, true, origin, mat4.Identity);
            Near(origin, sim.Particles[0].Position, "Smoke keeps its non-rigid motion");
            float y = sim.Particles[1].Position.y;
            minY = Math.Min(minY, y);
            bounced |= minY < 0.25f && y > minY + 0.2f;
        }
        Check(minY >= -0.02f && bounced, $"Fast block falls and rebounds without crossing the floor, min Y = {minY}");
        Check(sim.Particles[1].RigidRotation is { } pose && MathF.Abs(pose.m01) > 0.001f,
            "Jolt advances the rigid visual rotation");
    }

    private static void ParticleImpactFollowUp(Fixture f)
    {
        var source = new ParticleSpawnerSceneObject { Name = "Rain", ObjectId = "rain", Emitting = true };
        var splash = new ParticleSpawnerSceneObject { Name = "Splash template", ObjectId = "splash", Emitting = false };
        source.SetLocalPosition(new vec3(2, 2, -1));
        splash.SetLocalPosition(new vec3(20, 10, 20));
        ParticlePreset targetPreset = BasicParticlePreset();
        targetPreset.Types[0]["sprite_template"] = "splash";
        splash.SetPreset(targetPreset.Document);
        ParticlePreset raindrop = BasicParticlePreset();
        raindrop.Types[0][ParticlePreset.RigidBodyKey] = true;
        raindrop.Types[0][ParticlePreset.DestroyOnContactKey] = true;
        raindrop.Types[0][ParticlePreset.DeathSpawnerKey] = splash.ObjectId;
        raindrop.Types[0]["scale"] = 0.1f;
        raindrop.Types[0]["spd_extend"] = true;
        raindrop.Types[0]["spd"] = new JsonArray(0, -480, 0);
        source.SetPreset(raindrop.Document);
        var floor = Node("Floor");
        floor.PivotOffset = new vec3(0, 0.5f, 0);
        var mesh = new Mesh(null!);
        mesh.Vertices.AddRange(ParticleTestFloor());
        floor.Visuals.Add(mesh);
        var viewport = new Viewport();
        viewport.SceneObjects.AddRange([source, splash, floor]);
        var spawn = new SpawnMenu { Viewport = viewport };
        try
        {
            source.SimulateToTime(1f / 60f, viewport, spawn);
            SceneObject drop = viewport.SceneObjects.Single(obj => obj.IsRuntimeTransient);
            source.SimulateToTime(0.25f, viewport, spawn);
            var impact = viewport.SceneObjects.OfType<ParticleSpriteSceneObject>().SingleOrDefault(obj => obj.IsRuntimeTransient);
            Check(impact != null && impact.SpriteTemplate == "splash", $"Scene contact spawns the selected splash: {source.RuntimeError}");
            Check(impact != drop, "The impact removes the drop and creates exactly one follow-up sprite");
            var contact = impact!.GetWorldPosition();
            Near(2, contact.x, "Splash contact x");
            Near(-1, contact.z, "Splash contact z");
            Check(MathF.Abs(contact.y - 0.5f) < 0.005f, $"Splash starts on the transformed floor: {contact.y}");
            Equal(0, splash.ActiveParticleCount, "Disabled template does not emit on its own");
            Near(new vec3(20, 10, 20), splash.GetWorldPosition(), "Follow-up does not move the template");

            source.SimulateToTime(0, viewport, spawn);
            Check(!viewport.SceneObjects.Any(obj => obj.IsRuntimeTransient), "Rewind removes follow-up roots");
            source.SimulateToTime(0.25f, viewport, spawn);
            Near(contact, viewport.SceneObjects.Single(obj => obj.IsRuntimeTransient).GetWorldPosition(),
                "Rewind reproduces the splash on a static scene");

            var root = Node("Effects");
            root.AddChild(source);
            root.AddChild(splash);
            var (manifest, _) = f.Roundtrip(root);
            var entry = manifest.Root.Children[0];
            Check(JsonNode.DeepEquals(source.Preset, entry.ParticlePreset), "Project roundtrip stores physics and follow-up");
            SceneObject imported = ProjectSceneSerializer.SpawnObjectFromEntry(manifest.Root, viewport, spawn)!;
            var importedSource = (ParticleSpawnerSceneObject)imported.Children[0];
            var importedType = importedSource.Preset!["particles"]!["types"]![0]!.AsObject();
            Equal(imported.Children[1].ObjectId, ParticlePreset.Text(importedType, ParticlePreset.DeathSpawnerKey),
                "Import redirects follow-up to the imported template");
        }
        finally { source.ResetRuntime(); }
    }

    private static void ParticleLifetimeFollowUp(Fixture f)
    {
        ParticlePreset source = BasicParticlePreset();
        source.Settings["destroy_at_time"] = true;
        source.Settings["destroy_at_time_seconds"] = 0.1f;
        source.Types[0][ParticlePreset.DeathSpawnerKey] = "smoke";
        source.Types[0][ParticlePreset.DeathDurationKey] = 0.25f;
        ParticlePreset smoke = BasicParticlePreset();
        smoke.Settings["spawn_constant"] = true;
        smoke.Settings["spawn_amount"] = 600;
        using var sim = new ParticlePresetSimulation(source, 1, 8) { ResolveFollowUp = _ => smoke };
        vec3 origin = new(2, 3, 4);
        sim.Advance(0.1f, true, origin, mat4.Identity);
        Equal(0, sim.Particles.Count, "Parent lifetime completes before its follow-up emits");
        sim.Advance(1, false, origin, mat4.Identity);
        Equal(2, sim.Particles.Count, "Continuous template emits only for its configured period");
        Check(sim.Particles.All(p => p.Preset == smoke && p.Position == origin), "Lifetime follow-up uses the death origin");

        using var cycle = new ParticlePresetSimulation(source, 1, 2);
        int resolutions = 0;
        cycle.ResolveFollowUp = _ => { resolutions++; return source; };
        cycle.Advance(1, true, origin, mat4.Identity);
        Equal(4, resolutions, "Cyclic follow-ups stop at the chain depth limit");
        Equal(0, cycle.Particles.Count, "No live particles remain after a bounded cycle");
    }

    private static void ParticleTimeline(Fixture f)
    {
        var timeline = new Timeline();
        var emitter = new ParticleSpawnerSceneObject();
        emitter.SetPreset(BasicParticlePreset().Document);
        var get = typeof(Timeline).GetMethod("GetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var set = typeof(Timeline).GetMethod("SetPropertyValue", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var discovery = typeof(Timeline).GetMethod("GetKeyframePropertyPaths", BindingFlags.Static | BindingFlags.NonPublic)!;
        var paths = ((IEnumerable<string>)discovery.Invoke(null, [emitter])!).ToHashSet();
        Check(paths.Contains("particle.freeze") && paths.Contains("particle.attractor_force"), "Preset channels discovered");
        Check(!paths.Contains("particle.spawn_rate"), "Legacy-only parameters must not appear on presets");
        set.Invoke(timeline, [emitter, "particle.freeze", 1f]);
        Equal(1f, Convert.ToSingle(get.Invoke(timeline, [emitter, "particle.freeze"])), "Freeze keyframe");
        set.Invoke(timeline, [emitter, "particle.attractor_force", 4f]);
        Equal(4f, Convert.ToSingle(get.Invoke(timeline, [emitter, "particle.attractor_force"])), "Force keyframe");
        emitter.SetPreset(null);
        Check(((IEnumerable<string>)discovery.Invoke(null, [emitter])!).Contains("particle.spawn_rate"), "Legacy channels unchanged");
    }

    private static void ParticleInvalid(Fixture f)
    {
        foreach (string edit in new[] { "sprite", "source", "region", "vector", "color" })
        {
            ParticlePreset preset = BasicParticlePreset();
            switch (edit)
            {
                case "sprite": preset.Types[0]["sprite_template"] = "unknown"; break;
                case "source": preset.Types[0]["temp_type"] = "sheet"; break;
                case "region": preset.Settings["spawn_region_type"] = "torus"; break;
                case "vector": preset.Types[0]["spd"] = new JsonArray(1f, 2f); break;
                case "color": preset.Types[0]["color"] = "invalid"; break;
            }
            Reject(() => new ParticlePreset(preset.Document), $"Accepted invalid {edit}");
        }
        Reject(() => new ParticlePreset(new JsonObject()), "Accepted missing particle types");
    }

    private static unsafe void ParticleGraphics()
    {
        using var glfw = Silk.NET.GLFW.Glfw.GetApi();
        Check(glfw.Init(), "GLFW initialization failed");
        glfw.WindowHint(Silk.NET.GLFW.WindowHintBool.Visible, false);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintInt.ContextVersionMajor, 3);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintInt.ContextVersionMinor, 3);
        glfw.WindowHint(Silk.NET.GLFW.WindowHintOpenGlProfile.OpenGlProfile, Silk.NET.GLFW.OpenGlProfile.Core);
        var window = glfw.CreateWindow(64, 64, "Particle graphics test", null, null);
        PropertyInfo versionRoot = typeof(BlockRegistry).GetProperty("VersionRoot")!;
        string originalRoot = (string)versionRoot.GetValue(null)!;
        try
        {
            Check(window != null, "OpenGL context creation failed");
            glfw.MakeContextCurrent(window);
            using var gl = Silk.NET.OpenGL.GL.GetApi(glfw.GetProcAddress);
            MineImatorLoader.Instance.Initialize(gl);
            versionRoot.SetValue(null, Path.Combine(ParticleDataRoot(), "minecraft", "versions", "26.3"));
            var registeredBlocks = (List<string>)typeof(BlockRegistry)
                .GetField("_blocks", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            registeredBlocks.Add("stone");
            foreach (string block in new[] { "cake", "grass_block", "stone" })
            {
                typeof(BlockRegistry).GetMethod("ParseBlockstate", BindingFlags.Static | BindingFlags.NonPublic,
                    [typeof(string), typeof(string)])!
                    .Invoke(null, [block, Path.Combine(MinecraftDataLoader.GetVersionRoot(), "blockstates", block + ".json")]);
                var variant = BlockRegistry.GetVariants(block).First();
                var model = BlockRegistry.ResolveModel(variant.ModelPath, "", block)!;
                foreach (string reference in model.Textures.Keys)
                {
                    string? key = BlockRegistry.ResolveTextureKey(model, "#" + reference);
                    if (key == null || TerrainAtlas.Textures.ContainsKey(key)) continue;
                    string path = Path.Combine(MinecraftDataLoader.GetVersionRoot(), "textures", "block", key + ".png");
                    if (File.Exists(path)) TerrainAtlas.Textures[key] = MineImatorLoader.Instance.LoadTextureFromFile(path);
                }
            }
            using var ubo = new SceneUniformBuffer(gl);
            Mesh.SceneUBO = ubo;
            ubo.Upload(mat4.Identity, vec3.Ones, vec3.UnitY, vec3.Zero, vec3.UnitY, vec3.Zero,
                vec3.UnitY, vec3.Zero, 0, false, false, false);
            using var preview = new PreviewRenderer(gl, 160) { Distance = 1.5f, AutoRotateSpeed = 0 };
            var viewport = new Viewport();
            var spawn = new SpawnMenu { Viewport = viewport, Gl = gl };
            preview.Render([], "particles", 0);
            preview.Yaw = preview.Pitch = 0;
            byte[] baseline = ReadPixels();
            var emitter = spawn.SpawnParticlePresetObject("Smoke",
                Path.Combine(ParticleDataRoot(), "Particles", "Effects", "Smoke.miparticles"))!;
            var document = BasicParticlePreset().Document;
            document["particles"]!["types"]![0]!["sprite_template"] = "generic";
            emitter.SetPreset(document);
            emitter.Step(1f / 60f, viewport, spawn);
            var sprite = viewport.SceneObjects.OfType<ParticleSpriteSceneObject>().Single();
            sprite.ApplyMaterialSettingsToMeshes();
            Mesh mesh = sprite.Visuals.Single();
            Check(mesh.TextureId != 0, "Particle texture uploaded");
            byte[] Render()
            {
                preview.Render(sprite.Visuals, "particles", 0, centerMeshes: true);
                return ReadPixels();
            }
            byte[] first = Render();
            int changed = Enumerable.Range(0, first.Length / 4).Count(index =>
                first[index * 4] != baseline[index * 4] || first[index * 4 + 1] != baseline[index * 4 + 1] ||
                first[index * 4 + 2] != baseline[index * 4 + 2]);
            Check(changed > 32, $"Particle must draw visible textured pixels: {changed}");
            uint spriteTexture = mesh.TextureId;
            uint orientationTexture = gl.GenTexture();
            try
            {
                // Match the loader's top-to-bottom image rows: red top, blue bottom.
                byte[] rows = [255, 0, 0, 255, 0, 0, 255, 255];
                gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, orientationTexture);
                fixed (byte* pointer = rows)
                    gl.TexImage2D(Silk.NET.OpenGL.GLEnum.Texture2D, 0, (int)Silk.NET.OpenGL.GLEnum.Rgba,
                        1, 2, 0, Silk.NET.OpenGL.GLEnum.Rgba, Silk.NET.OpenGL.GLEnum.UnsignedByte, pointer);
                gl.TexParameter(Silk.NET.OpenGL.GLEnum.Texture2D, Silk.NET.OpenGL.GLEnum.TextureMinFilter,
                    (int)Silk.NET.OpenGL.GLEnum.Nearest);
                gl.TexParameter(Silk.NET.OpenGL.GLEnum.Texture2D, Silk.NET.OpenGL.GLEnum.TextureMagFilter,
                    (int)Silk.NET.OpenGL.GLEnum.Nearest);
                mesh.TextureId = orientationTexture;
                byte[] upright = Render();
                // OpenGL readback starts at the bottom of the framebuffer.
                int top = (88 * 160 + 80) * 4;
                int bottom = (72 * 160 + 80) * 4;
                Check(upright[top] > upright[top + 2] + 32, "Sprite image top must render above its center");
                Check(upright[bottom + 2] > upright[bottom] + 32, "Sprite image bottom must render below its center");
            }
            finally
            {
                mesh.TextureId = spriteTexture;
                gl.DeleteTexture(orientationTexture);
            }
            typeof(SpawnMenu).GetMethod("SetPresetParticleFrame", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(spawn, [sprite, 7]);
            sprite.ApplyMaterialSettingsToMeshes();
            Check(!first.SequenceEqual(Render()), "Sprite animation changes rendered pixels");
            sprite.MaterialSettings!.AlbedoColor.w = 0;
            sprite.ApplyMaterialSettingsToMeshes();
            Check(baseline.SequenceEqual(Render()), "Zero-alpha particle renders no pixels");
            var matrix = typeof(Viewport).GetMethod("GetRenderableWorldMatrix", BindingFlags.Static | BindingFlags.NonPublic)!;
            mat4 face = (mat4)matrix.Invoke(null, [sprite, new vec3(0, 0, 5)])!;
            sprite.RollRadians = MathF.PI / 2;
            mat4 rolled = (mat4)matrix.Invoke(null, [sprite, new vec3(0, 0, 5)])!;
            Check(face != rolled, "Sprite roll changes billboard orientation");
            mat4 side = (mat4)matrix.Invoke(null, [sprite, new vec3(5, 0, 0)])!;
            Check(side != rolled, "Billboards must face the active camera");
            emitter.ResetRuntime();
            foreach (Mesh pick in emitter.Visuals) pick.Dispose();
            viewport.SceneObjects.Remove(emitter);
            foreach (string name in new[] { "Fountain of cakes", "Grass explosion" })
            {
                var blockEmitter = spawn.SpawnParticlePresetObject(name,
                    Path.Combine(ParticleDataRoot(), "Particles", "Effects", name + ".miparticles"))!;
                blockEmitter.Position = new vec3(0, 20, 0);
                blockEmitter.SimulateToTime(0.5f, viewport, spawn);
                SceneObject block = viewport.SceneObjects.First(obj => obj.IsRuntimeTransient && obj.SpawnCategory == "Blocks");
                Check(block.Visuals.Any(visual => visual.Vertices.Count > 0 && visual.TextureId != 0),
                    $"{name} must build real textured block meshes");
                Near(-0.5f, block.PivotOffset.y, "Block particles rotate around their center");
                preview.Render(block.Visuals, "blocks", 0, centerMeshes: true);
                Check(!baseline.SequenceEqual(ReadPixels()), $"{name} must render actual pixels");
                blockEmitter.ResetRuntime();
                foreach (Mesh pick in blockEmitter.Visuals) pick.Dispose();
                viewport.SceneObjects.Remove(blockEmitter);
            }
            TerrainDebrisGraphics(viewport, spawn);
            Equal(Silk.NET.OpenGL.GLEnum.NoError, gl.GetError(), "Particle OpenGL errors");
            Console.WriteLine($"PASS Particle graphics: {changed} visible pixels");

            byte[] ReadPixels()
            {
                byte[] pixels = new byte[160 * 160 * 4];
                gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, preview.ColorTexture);
                fixed (byte* pointer = pixels)
                    gl.GetTexImage(Silk.NET.OpenGL.GLEnum.Texture2D, 0, Silk.NET.OpenGL.GLEnum.Rgba,
                        Silk.NET.OpenGL.GLEnum.UnsignedByte, pointer);
                gl.BindTexture(Silk.NET.OpenGL.GLEnum.Texture2D, 0);
                return pixels;
            }

            static void TerrainDebrisGraphics(Viewport viewport, SpawnMenu spawn)
            {
                using var fixture = new Fixture();
                var root = new TagCompound("Schematic");
                root.Value.Add(new TagShort("Width", 5));
                root.Value.Add(new TagShort("Height", 1));
                root.Value.Add(new TagShort("Length", 5));
                root.Value.Add(new TagInt("Version", 2));
                var palette = new TagCompound("Palette");
                palette.Value.Add(new TagInt("minecraft:air", 0));
                palette.Value.Add(new TagInt("minecraft:stone", 1));
                root.Value.Add(palette);
                byte[] blocks = new byte[25];
                blocks[0] = blocks[11] = blocks[12] = blocks[13] = 1;
                root.Value.Add(new TagByteArray("BlockData", blocks));
                string path = fixture.File("debris.schem", "");
                using (var stream = File.Create(path)) new NbtDocument(root).Save(stream);
                byte[] sourceBytes = File.ReadAllBytes(path);
                var original = spawn.SpawnSchematicFromPath(path) ?? throw new Exception("Could not load test schematic");
                original.SetLocalPosition(new vec3(4, 2, 6));
                var timeline = new Timeline { Viewport = viewport };
                timeline.SetCurrentFrame(12);
                var region = new SchematicDebrisRegion(2, 0, 2, 2, 0, 2);
                var emitter = spawn.CreateTerrainDebris(original, region, 5, timeline);
                var cut = viewport.SceneObjects.Single(obj => obj.SceneryCutout != null);
                Equal(120, original.Visuals.Sum(mesh => mesh.Vertices.Count), "Original three joined cubes and a corner cube");
                Equal(108, cut.Visuals.Sum(mesh => mesh.Vertices.Count), "Cutout remeshes both newly exposed faces");
                Check(sourceBytes.SequenceEqual(File.ReadAllBytes(path)), "Extraction leaves the source file untouched");
                timeline.SetCurrentFrame(11);
                emitter.SimulateTerrainDebris(11, 30, viewport, spawn);
                Check(original.GetEffectiveVisibility() && !cut.GetEffectiveVisibility() && emitter.ActiveParticleCount == 0,
                    "The frame before impact shows only intact terrain");
                Equal(40, viewport.GetParticleColliders().Count, "Before impact only intact terrain collides");
                timeline.SetCurrentFrame(12);
                emitter.SimulateTerrainDebris(12, 30, viewport, spawn);
                var particle = viewport.SceneObjects.Single(obj => obj.IsRuntimeTransient);
                Check(!original.GetEffectiveVisibility() && cut.GetEffectiveVisibility(), "Impact replaces the intact terrain");
                Equal(36, viewport.GetParticleColliders().Count, "At impact only the cutout collides");
                Equal(new vec3(4, 2.5f, 6), particle.GetWorldPosition(), "Particle starts at the removed block center");
                Check(particle.Visuals.Any(mesh => mesh.TextureId != 0), "Debris uses the removed block's texture");
                emitter.SimulateTerrainDebris(15, 30, viewport, spawn);
                Check(particle.GetWorldPosition().y > 2.5f, "Particle moves after impact");
                timeline.SetCurrentFrame(11);
                emitter.SimulateTerrainDebris(11, 30, viewport, spawn);
                Check(!viewport.SceneObjects.Any(obj => obj.IsRuntimeTransient) && original.GetEffectiveVisibility(),
                    "Backward seeking removes runtime debris and restores terrain");

                cut.DebrisSpawnerId = "";
                Equal(cut, spawn.FindTerrainDebrisCutout(emitter), "Legacy generated names still match their cutout");
                var beforeCut = ProjectSceneSerializer.CaptureObjectState(cut);
                var beforeEmitter = ProjectSceneSerializer.CaptureObjectState(emitter);
                var reshaped = new SchematicDebrisRegion(0, 0, 0, 4, 0, 4) { Shape = SchematicDebrisShape.Cylinder };
                spawn.UpdateTerrainDebris(emitter, cut, reshaped);
                Equal(36, cut.Visuals.Sum(mesh => mesh.Vertices.Count), "Reshaping leaves the cube outside the cylinder");
                Equal(3, emitter.TerrainDebris!.Cells.Length, "Reshaping updates the debris layout too");
                Equal<int?>(12, emitter.TerrainDebrisImpact, "Reshaping preserves the impact animation");
                emitter.Name = "Meteor damage";
                Equal(cut, spawn.FindTerrainDebrisCutout(emitter), "Linked cutout survives emitter rename");
                try
                {
                    spawn.UpdateTerrainDebris(emitter, cut, new SchematicDebrisRegion(4, 0, 4, 4, 0, 4));
                    throw new Exception("Applying empty bounds should fail");
                }
                catch (InvalidDataException) { }
                Equal(reshaped, cut.SceneryCutout, "A rejected edit preserves the cutout");
                Equal(3, emitter.TerrainDebris!.Cells.Length, "A rejected edit preserves particles");
                var afterCut = ProjectSceneSerializer.CaptureObjectState(cut);
                var afterEmitter = ProjectSceneSerializer.CaptureObjectState(emitter);
                var properties = new PropertiesPanel { SpawnMenu = spawn };
                ProjectSceneSerializer.ApplyObjectStates(properties, [(cut, beforeCut), (emitter, beforeEmitter)]);
                Equal(108, cut.Visuals.Sum(mesh => mesh.Vertices.Count), "Undo restores old cutout geometry");
                Equal(1, emitter.TerrainDebris!.Cells.Length, "Undo restores old particle layout");
                ProjectSceneSerializer.ApplyObjectStates(properties, [(cut, afterCut), (emitter, afterEmitter)]);
                Equal(36, cut.Visuals.Sum(mesh => mesh.Vertices.Count), "Redo restores reshaped cutout geometry");

                var manifest = new ProjectManifest();
                ProjectSceneSerializer.WriteSceneToManifest(manifest, viewport);
                var saved = JsonSerializer.Deserialize(JsonSerializer.Serialize(manifest, AppJsonContext.Default.ProjectManifest),
                    AppJsonContext.Default.ProjectManifest)!;
                var loaded = new Viewport();
                var loadedSpawn = new SpawnMenu { Viewport = loaded, Gl = spawn.Gl };
                ProjectSceneSerializer.LoadSceneFromManifest(saved, loaded, loadedSpawn);
                var loadedCut = loaded.SceneObjects.Single(obj => obj.SceneryCutout != null);
                Equal(reshaped, loadedCut.SceneryCutout, "Cutout bounds and shape survive project round trip");
                Equal(36, loadedCut.Visuals.Sum(mesh => mesh.Vertices.Count), "Cutout geometry survives project reload");
                var loadedEmitter = loaded.SceneObjects.OfType<ParticleSpawnerSceneObject>().Single();
                Equal<int?>(12, loadedEmitter.TerrainDebrisImpact, "Impact frame survives project round trip");
                Equal(loadedCut, loadedSpawn.FindTerrainDebrisCutout(loadedEmitter), "Cutout linkage survives project reload");
                foreach (var obj in viewport.SceneObjects.Concat(loaded.SceneObjects))
                    foreach (var mesh in obj.Visuals) mesh.Dispose();
                Console.WriteLine("PASS Terrain debris: cutout, impact, backward seek and project reload");
            }
        }
        finally
        {
            versionRoot.SetValue(null, originalRoot);
            Mesh.SceneUBO = null;
            if (window != null) glfw.DestroyWindow(window);
            glfw.Terminate();
        }
    }
}
