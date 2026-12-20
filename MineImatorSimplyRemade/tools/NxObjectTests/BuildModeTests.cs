using System.Reflection;
using System.Numerics;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.history;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemade.core.world;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static void BuildModeFreeFlyRelease(Fixture fixture)
    {
        Check(!Viewport.ShouldStopFreeFly(false, true, false),
            "Releasing the right mouse button stopped first-person Build Mode");
        Check(Viewport.ShouldStopFreeFly(false, false, false),
            "Releasing the right mouse button did not stop normal camera flight");
        Check(Viewport.ShouldStopFreeFly(true, true, true),
            "Blocked input did not stop first-person camera capture");
    }

    private static unsafe void BuildModeCameraParticlePreviewControl(Fixture fixture)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        Services.Initialize();
        try
        {
            Localization.SetLanguage("en_us");
            var mainViewport = new Viewport();
            var cameraViewport = new Viewport { IsPreviewViewport = true, MainViewport = mainViewport };
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new Vector2(500, 300);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            io.ConfigInputTrickleEventQueue = false;
            Vector2 buttonMin = Vector2.Zero;
            Vector2 buttonMax = Vector2.Zero;
            bool buttonClicked = false;

            void Frame(Vector2 mouse, bool leftDown = false)
            {
                io.AddMousePosEvent(mouse.X, mouse.Y);
                io.AddMouseButtonEvent(0, leftDown);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new Vector2(10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(300, 180), ImGuiCond.Always);
                ImGui.Begin("Camera preview header");
                buttonClicked = cameraViewport.DrawParticlePreviewToggle();
                buttonMin = ImGui.GetItemRectMin();
                buttonMax = ImGui.GetItemRectMax();
                ImGui.End();
                ImGui.Render();
            }

            Frame(new Vector2(-100));
            var buttonCenter = (buttonMin + buttonMax) * 0.5f;
            Frame(buttonCenter);
            Frame(buttonCenter, leftDown: true);
            Frame(buttonCenter);
            Check(buttonClicked, "The camera preview particle button activates on click release");
            Check(mainViewport.ParticlePreviewEnabled,
                "Clicking the camera preview particle button enables the main simulation preview");
            Check(!cameraViewport.ParticlePreviewEnabled,
                "The camera preview control does not create a second particle simulation state");
        }
        finally
        {
            Services.Shutdown();
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void BuildModeInventoryControls(Fixture fixture)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var viewport = new Viewport();
        var draw = typeof(Viewport).GetMethod("RenderBuildInventory", fields)!;
        var slot = typeof(Viewport).GetField("_buildSlot", fields)!;
        var search = typeof(Viewport).GetField("_buildSearch", fields)!;
        var getSlot = typeof(Viewport).GetMethod("GetBuildSlot", fields)!;
        var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        string[] original = blocks.ToArray();
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            blocks.Clear();
            blocks.AddRange(["stone", "grass_block", "oak_planks"]);
            slot.SetValue(viewport, 4);
            search.SetValue(viewport, "grass block");
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new Vector2(640, 480);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;

            var firstRow = new Vector2(-100);
            void Frame(Vector2 mouse, bool down = false)
            {
                io.AddMousePosEvent(mouse.X, mouse.Y);
                io.AddMouseButtonEvent(0, down);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new Vector2(10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(500, 400), ImGuiCond.Always);
                ImGui.Begin("Build inventory controls");
                var start = ImGui.GetCursorScreenPos();
                var style = ImGui.GetStyle();
                firstRow = start + new Vector2(45, style.WindowPadding.Y + 1 +
                    2 * ImGui.GetTextLineHeightWithSpacing() + 2 * ImGui.GetFrameHeightWithSpacing() +
                    ImGui.GetTextLineHeight() / 2);
                draw.Invoke(viewport, [new Vector2(240, 300)]);
                ImGui.End();
                ImGui.Render();
            }

            Frame(firstRow);
            Frame(firstRow, true);
            Frame(firstRow);
            Check((string)getSlot.Invoke(viewport, [4])! == "grass_block" &&
                  (string)getSlot.Invoke(viewport, [0])! == "stone", "Clicking a filtered block did not change only the active slot");

            slot.SetValue(viewport, 1);
            search.SetValue(viewport, "oak");
            Frame(firstRow, true);
            Frame(firstRow);
            Check((string)getSlot.Invoke(viewport, [1])! == "oak_planks" &&
                  (string)getSlot.Invoke(viewport, [4])! == "grass_block", "The side list did not stay open and follow the newly selected slot");
        }
        finally
        {
            blocks.Clear();
            blocks.AddRange(original);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static void BuildModeGridRegression(Fixture fixture)
    {
        var source = SchematicData.FromBuildPalette(2, 1, 1,
            new() { [0] = "minecraft:stone", [1] = "minecraft:glass" }, [0, 1]);
        BuildCell[] edits = [new(-1, 0, 0, "bricks"), new(0, 0, 0, BuildGrid.Air), new(1, -1, 0, "stone")];
        var grid = new BuildGrid(source, edits);
        SchematicData mesh = grid.Compose(out vec3 offset);
        Check(mesh.Width == 3 && mesh.Height == 2 && offset == new vec3(-0.5f, -1, 0),
            "Expanding the grid shifted the original cells");
        Check(mesh.Palette![mesh.PaletteIndices[5]] == "minecraft:glass" &&
              mesh.Palette[mesh.PaletteIndices[4]] == BuildGrid.Air &&
              source.Palette![source.PaletteIndices[0]] == "minecraft:stone",
            "A build edit either lost a source cell or mutated the source asset");
        Check(!grid.TryHit(new vec3(-0.5f, 0.5f, 2), -vec3.UnitZ, 20, out var cell, out _, out _),
            "Picking did not pass through a removed cell");
        Check(grid.TryHit(new vec3(3, 0.5f, 0), -vec3.UnitX * 0.5f, 9, out cell, out var normal, out float distance) &&
              cell == new ivec3(1, 0, 0) && normal == new ivec3(1, 0, 0) && MathF.Abs(distance - 4) < 1e-5f,
            "Picking lost the face, cell, or world-space distance for a scaled structure");
        Check(grid.TryHit(new vec3(-0.5f, 0.5f, 0), -vec3.UnitX, 9, out cell, out normal, out distance) &&
              cell == new ivec3(-1, 0, 0) && normal == new ivec3(1, 0, 0) && MathF.Abs(distance - 0.5f) < 1e-5f,
            "Picking from inside the volume skipped the next occupied cell");
        Check(Viewport.TryUseBuildBlock("minecraft:oak_door[half=upper,facing=west,open=true]", out string door) &&
              door == "oak_door[facing=west,half=upper,open=false]" &&
              !Viewport.TryUseBuildBlock("iron_trapdoor[open=false]", out _),
            "Using a door lost its other properties or allowed manual use of an iron trapdoor");
    }

    private static void BuildModeBundledSchematic(Fixture fixture)
    {
        var source = SchematicData.Load(BundledBuildSchematicPath());
        Check(source.Palette == null, "Expected a bundled legacy schematic");
        var original = new BuildGrid(source, []);
        Check(original.TryHit(new vec3(0, source.Height + 1, 0), -vec3.UnitY, source.Height + 2,
            out var hit, out var face, out _), "Could not target a bundled legacy block");
        var added = hit + face;
        var edited = original.WithEdits([new(added.x, added.y, added.z, "stone"),
            new(hit.x, hit.y, hit.z, BuildGrid.Air)]);
        var composed = edited.Compose(out _);
        int Index(ivec3 cell)
        {
            var pos = cell - edited.Min;
            return (pos.y * composed.Length + pos.z) * composed.Width + pos.x;
        }
        Check(composed.GetLegacyBlockId(Index(hit)) == 0 &&
              composed.Palette![composed.PaletteIndices[Index(added)]] == "stone" &&
              !BuildGrid.IsAir(original.Get(hit)), "Adding and removing cells did not preserve the source grid");
        for (int y = 0; y < source.Height; y++)
        for (int z = 0; z < source.Length; z++)
        for (int x = 0; x < source.Width; x++)
        {
            var cell = new ivec3(x, y, z);
            if (cell == hit || cell == added) continue;
            int i = (y * source.Length + z) * source.Width + x;
            Check(composed.GetLegacyBlockId(Index(cell)) == source.GetLegacyBlockId(i) &&
                  composed.GetLegacyMetadata(Index(cell)) == source.GetLegacyMetadata(i),
                "An untouched block lost its legacy ID or metadata");
        }
    }

    private static string BundledBuildSchematicPath() => Path.Combine(ParticleDataRoot(), "schematics", "Other", "Lamp post.schematic");

    private static void BuildModeBedPlacement(Fixture fixture)
    {
        var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        bool added = !blocks.Contains("red_bed");
        if (added) blocks.Add("red_bed");
        try
        {
            ivec3 foot = new(0);
            foreach (var (brush, facing, head) in new (string, string, ivec3)[]
            {
                ("red_bed", "north", new(0, 0, -1)),
                ("red_bed[facing=east]", "east", new(1, 0, 0)),
                ("red_bed[facing=south,part=head]", "south", new(0, 0, 1)),
                ("red_bed[facing=west]", "west", new(-1, 0, 0))
            })
            {
                var edits = new List<BuildCell>();
                Viewport.PlaceBuildBlock(edits, new BuildGrid(null, []), foot, brush);
                var grid = new BuildGrid(null, edits);
                Check(edits.Count == 2 && grid.Get(foot) == $"red_bed[facing={facing},part=foot]" &&
                      grid.Get(head) == $"red_bed[facing={facing},part=head]", $"Incomplete or misrotated {facing} bed");
                Check(Viewport.TryGetOtherBuildHalf(grid, head, grid.Get(head), out var pairedFoot, out _) &&
                      pairedFoot == foot &&
                      Viewport.TryGetOtherBuildHalf(grid, foot, grid.Get(foot), out var pairedHead, out _) &&
                      pairedHead == head, $"Could not remove both halves of a {facing} bed");

                edits.Clear();
                try
                {
                    Viewport.PlaceBuildBlock(edits, new BuildGrid(null, [new(head.x, head.y, head.z, "stone")]), foot, brush);
                    throw new InvalidOperationException("A bed was placed through an occupied head cell");
                }
                catch (InvalidDataException)
                {
                    Check(edits.Count == 0, "Failed bed placement left a partial edit");
                }
            }
        }
        finally
        {
            if (added) blocks.Remove("red_bed");
        }
    }

    private static unsafe void BuildModeGraphics()
    {
        var glContext = SdlGlContext.TryCreate("Build Mode regression", 64, 64);
        try
        {
            Check(glContext != null, "OpenGL context creation failed");
            using var gl = glContext!.CreateGL();
            var version = Path.Combine(ParticleDataRoot(), "minecraft", "versions", "26.4");
            typeof(BlockRegistry).GetProperty(nameof(BlockRegistry.VersionRoot))!.SetValue(null, version);
            var blocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", BindingFlags.Static | BindingFlags.NonPublic)!
                .GetValue(null)!;
            string bundledPath = BundledBuildSchematicPath();
            var bundled = SchematicData.Load(bundledPath);
            var parse = typeof(BlockRegistry).GetMethod("ParseBlockstate", BindingFlags.Static | BindingFlags.NonPublic,
                [typeof(string), typeof(string)])!;
            var names = Enumerable.Range(0, bundled.Count).Select(i => SpawnMenu.GetLegacyBuildState(bundled, i))
                .Where(state => !BuildGrid.IsAir(state)).Select(state => state.Split('[')[0]).Append("stone").Append("red_bed").Distinct();
            foreach (string name in names)
            {
                parse.Invoke(null, [name, Path.Combine(version, "blockstates", name + ".json")]);
                blocks.Add(name);
            }

            using var fixture = new Fixture();
            var viewport = new Viewport { Gl = gl };
            var spawn = new SpawnMenu { Viewport = viewport, Gl = gl };
            var properties = new PropertiesPanel { SpawnMenu = spawn };
            foreach (var (facing, minX, maxX, minZ, maxZ) in new[]
            {
                ("north", -0.5f, 0.5f, -1.5f, 0.5f), ("east", -0.5f, 1.5f, -0.5f, 0.5f),
                ("south", -0.5f, 0.5f, -0.5f, 1.5f), ("west", -1.5f, 0.5f, -0.5f, 0.5f)
            })
            {
                var edits = new List<BuildCell>();
                Viewport.PlaceBuildBlock(edits, new BuildGrid(null, []), new ivec3(0), $"red_bed[facing={facing}]");
                var bed = spawn.SpawnBuildStructure("", "", edits.ToArray());
                var vertices = bed.Visuals.SelectMany(m => m.Vertices).ToArray();
                Near(minX, vertices.Min(v => v.x), $"{facing} bed minimum X");
                Near(maxX, vertices.Max(v => v.x), $"{facing} bed maximum X");
                Near(minZ, vertices.Min(v => v.z), $"{facing} bed minimum Z");
                Near(maxZ, vertices.Max(v => v.z), $"{facing} bed maximum Z");
            }
            var volume = new WorldVolume(new WorldBounds(0, 0, 0, 0, 0, 0));
            volume.Set(0, 0, 0, "minecraft:stone");
            string path = fixture.NewPath(".schem");
            volume.SaveSchematic(path);
            var originalBytes = File.ReadAllBytes(path);
            var terrain = spawn.SpawnSchematicFromPath(path)!;
            var before = ProjectSceneSerializer.CaptureObjectState(terrain);
            var hierarchy = new SceneHistoryAction.HierarchyState(viewport);
            var project = SceneHistoryAction.ProjectState.Capture(ProjectManager.Instance.Manifest);
            Check(terrain.Visuals.SelectMany(m => m.Vertices).Min(v => v.x) == -0.5f, "Original mesh bounds");

            spawn.RebuildBuildStructure(terrain, path, "", [new BuildCell(-1, 0, 0, "stone")]);
            Check(terrain.Visuals.SelectMany(m => m.Vertices).Min(v => v.x) == -1.5f &&
                  terrain.Visuals.SelectMany(m => m.Vertices).Max(v => v.x) == 0.5f,
                "The uploaded structure moved its original block or lost the adjacent block");
            var after = ProjectSceneSerializer.CaptureObjectState(terrain);
            var action = SceneHistoryAction.Create([(terrain, before, after)], hierarchy, hierarchy, project, project)!;
            Check(action.Apply(viewport, properties, undo: true) && terrain.BuildCells == null &&
                  terrain.Visuals.SelectMany(m => m.Vertices).Min(v => v.x) == -0.5f, "Undo did not restore the imported mesh");
            Check(action.Apply(viewport, properties, undo: false) && terrain.BuildCells?.Length == 1 &&
                  terrain.Visuals.SelectMany(m => m.Vertices).Min(v => v.x) == -1.5f, "Redo did not restore the build overlay");
            Check(File.ReadAllBytes(path).SequenceEqual(originalBytes), "Editing terrain rewrote its source file");

            var legacy = spawn.SpawnSchematicFromPath(bundledPath)!;
            var originalLegacy = legacy.Visuals.SelectMany(m => m.Vertices).ToHashSet();
            var legacyGrid = SpawnMenu.GetBuildGrid(legacy);
            int outsideX = legacyGrid.Max.x + 1;
            BuildCell[] legacyEdits = [new(outsideX, 0, 0, "stone")];
            spawn.RebuildBuildStructure(legacy, bundledPath, "", legacyEdits);
            var legacyVertices = legacy.Visuals.SelectMany(m => m.Vertices).ToHashSet();
            Check(originalLegacy.Count != 0 && originalLegacy.All(original =>
                    legacyVertices.Any(edited => (original - edited).LengthSqr < 1e-10f)),
                "Editing bundled scenery moved or removed the original geometry");
            Near(legacyGrid.Origin.x + outsideX + 1, legacyVertices.Max(v => v.x),
                "Editing bundled scenery did not upload the new block");
            var reopened = ProjectSceneSerializer.SpawnObjectFromEntry(ProjectSceneSerializer.CaptureObjectState(legacy), viewport, spawn)!;
            Check(reopened.Visuals.SelectMany(m => m.Vertices).ToHashSet().SetEquals(legacyVertices),
                "Reopening an edited bundled schematic lost either the legacy mesh or the new block");

            var built = spawn.SpawnBuildStructure("", "", [new BuildCell(0, 0, 0, "stone")]);
            string archive = fixture.NewPath(".nxobject");
            NxObjectArchive.Export(archive, built);
            var imported = ProjectSceneSerializer.SpawnObjectFromEntry(Extract(archive, fixture.NewPath()).Root, viewport, spawn)!;
            Check(imported.BuildCells?.Single().State == "stone" && imported.Visuals.Count != 0,
                "A new structure did not survive portable export and import");
            spawn.RebuildBuildStructure(imported, "", "", []);
            Check(imported.Visuals.Count == 0 && imported.BuildCells is { Length: 0 },
                "Removing the last block kept stale geometry or lost the empty structure");
            foreach (var mesh in viewport.SceneObjects.SelectMany(o => o.Visuals)) mesh.Dispose();
        }
        finally
        {
            glContext?.Dispose();
        }
    }
}
