using System.Reflection;
using System.Text.Json;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.render;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static ShaderGraph WithOutput(ShaderGraph graph, string input, float x, float? y = null, float? z = null)
    {
        var output = graph.Nodes.Single(n => n.Kind == ShaderNodeKind.Output);
        return graph with { Nodes = graph.Nodes.Replace(output, ShaderGraph.WithInputValue(output, input, x, y, z)) };
    }

    private static ShaderGraphImage MakeGraphImage(string name, byte[] rgba, string? path = null)
    {
        using var image = new ImageMagick.MagickImage(rgba, new ImageMagick.MagickReadSettings
        {
            Width = (uint)(rgba.Length / 4), Height = 1, Format = ImageMagick.MagickFormat.Rgba, Depth = 8
        });
        if (path == null)
            return new ShaderGraphImage(name, Convert.ToBase64String(image.ToByteArray(ImageMagick.MagickFormat.Png32)));
        image.Write(path, ImageMagick.MagickFormat.Png32);
        return ShaderGraphImage.Import(path);
    }

    private static ShaderGraph OwnedImageGraph(ShaderGraphImage? color = null)
    {
        var graph = WithOutput(new ShaderGraph { Enabled = true }, "Base Color", 0f, 0f, 0f);
        return graph with
        {
            Nodes = [..graph.Nodes,
                ShaderGraph.CreateNode(2, ShaderNodeKind.ImageTexture, 0, 0) with
                {
                    Image = color ?? MakeGraphImage("color.png", [255, 0, 0, 255, 0, 255, 0, 192, 0, 0, 255, 255]),
                    Mode = 1
                },
                ShaderGraph.CreateNode(3, ShaderNodeKind.ImageTexture, 0, 0) with
                {
                    Image = MakeGraphImage("strength.png", [255, 255, 255, 128])
                },
                ShaderGraph.CreateNode(4, ShaderNodeKind.Color, 0, 0) with { A = 0.55f, B = 0f, C = 0f }
            ],
            Links = [new(4, 2, 0), new(2, 1, ShaderGraph.OutputInput("Emission")),
                new(3, 1, ShaderGraph.OutputInput("Emission Strength"), 1)]
        };
    }

    private static void ShaderGraphPersistence(Fixture fixture)
    {
        var defaults = JsonSerializer.Deserialize("{}", AppJsonContext.Default.ProjectRenderSettings)!;
        Check(defaults.ReflectionPrecision == 0.5f && defaults.ReflectionEdgeFade == 0f &&
              defaults.ReflectionThickness == 0.2f && defaults.ReflectionBounces == 1 && defaults.ReflectionResolutionDivisor == 1,
            "Legacy projects have usable reflection settings");
        var renderPanel = new PropertiesPanel
        {
            ReflectionPrecision = 0.75f, ReflectionEdgeFade = 0.3f, ReflectionThickness = 0.45f,
            ReflectionBounces = 3, ReflectionResolutionDivisor = 4
        };
        var manifest = new ProjectManifest();
        renderPanel.WriteProjectSettingsToManifest(manifest);
        var restored = new PropertiesPanel();
        restored.LoadProjectSettingsFromManifest(JsonSerializer.Deserialize(
            JsonSerializer.Serialize(manifest, AppJsonContext.Default.ProjectManifest),
            AppJsonContext.Default.ProjectManifest)!);
        Check(restored.ReflectionPrecision == 0.75f && restored.ReflectionEdgeFade == 0.3f &&
              restored.ReflectionThickness == 0.45f && restored.ReflectionBounces == 3 && restored.ReflectionResolutionDivisor == 4,
            "All five reflection settings round-trip through the project archive manifest");

        var graph = ShaderGraphPresets.Create(ShaderGraphPreset.Magma);
        Equal<string?>(null, graph.ValidationError, "Preset is valid");
        var disconnectedCycle = graph with
        {
            Nodes = graph.Nodes.Add(new ShaderNode(40, ShaderNodeKind.Add, 0, 0))
                               .Add(new ShaderNode(41, ShaderNodeKind.Add, 0, 0)),
            Links = graph.Links.Add(new ShaderLink(40, 41, 0)).Add(new ShaderLink(41, 40, 0))
        };
        Check(disconnectedCycle.ValidationError?.Contains("cycle") == true, "Reject disconnected cycle");
        Check((graph with { Links = graph.Links.Add(graph.Links[0]) }).ValidationError != null, "Reject duplicate socket");
        Check((graph with { Links = graph.Links.Add(new ShaderLink(999, 1, 2)) }).ValidationError != null, "Reject dangling source");

        var obj = new SceneObject();
        obj.SetExplicitMaterialSettings();
        obj.MaterialSettings.Reflection = 0.65f;
        obj.MaterialSettings.Ior = 1.33f;
        obj.MaterialSettings.Transmission = 0.8f;
        obj.MaterialSettings.Specular = 0.7f;
        obj.MaterialSettings.RefractionDepth = 2.5f;
        obj.MaterialSettings.CustomShader = graph;
        var snapshot = ProjectSceneSerializer.SerializeObjectForLibrary(obj);
        var (archive, _) = fixture.Roundtrip(obj);
        var loaded = archive.Root.CustomShader!;
        Check(loaded.Enabled && graph.Nodes.SequenceEqual(loaded.Nodes) && graph.Links.SequenceEqual(loaded.Links),
            "Archive keeps graph mode, node parameters, positions and links");
        Check(archive.Root.Reflection == 0.65f && archive.Root.Ior == 1.33f &&
              archive.Root.Transmission == 0.8f && archive.Root.Specular == 0.7f &&
              archive.Root.RefractionDepth == 2.5f,
            "Archive keeps base material reflection and refraction settings");
        var legacy = JsonSerializer.Deserialize("{}", AppJsonContext.Default.ProjectSceneObjectEntry)!;
        Check(legacy.CustomShader == null && legacy.PrimitivePlaneSubdivisions == 1,
            "Old projects use the standard material and retain the default plane tessellation");
        var planeEntry = new ProjectSceneObjectEntry { PrimitivePlaneSubdivisions = 7 };
        var planeRoundtrip = JsonSerializer.Deserialize(JsonSerializer.Serialize(planeEntry,
            AppJsonContext.Default.ProjectSceneObjectEntry), AppJsonContext.Default.ProjectSceneObjectEntry)!;
        Check(planeRoundtrip.PrimitivePlaneSubdivisions == 7,
            "Project snapshots persist plane subdivisions");

        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var apply = typeof(ProjectSceneSerializer).GetMethod("ApplyEntryToObject", statics)!;
        var libraryClone = typeof(PropertiesPanel).GetMethod("CloneLibraryEntryRecursive", statics)!;
        var library = (ProjectSceneObjectEntry)libraryClone.Invoke(null, [archive.Root])!;
        var copy = new SceneObject();
        apply.Invoke(null, [copy, library, null]);
        Check(copy.MaterialSettings.Reflection == 0.65f && copy.MaterialSettings.Ior == 1.33f &&
              copy.MaterialSettings.Transmission == 0.8f && copy.MaterialSettings.Specular == 0.7f &&
              copy.MaterialSettings.RefractionDepth == 2.5f,
            "Library copies preserve base optical properties");
        var duplicate = new SceneObject();
        duplicate.CopyMaterialSettingsFrom(copy);
        Check(duplicate.MaterialSettings.Reflection == copy.MaterialSettings.Reflection &&
              duplicate.MaterialSettings.Ior == copy.MaterialSettings.Ior &&
              duplicate.MaterialSettings.Transmission == copy.MaterialSettings.Transmission &&
              duplicate.MaterialSettings.Specular == copy.MaterialSettings.Specular &&
              duplicate.MaterialSettings.RefractionDepth == copy.MaterialSettings.RefractionDepth,
            "Duplicating a scene object copies base optical properties");
        duplicate.MaterialSettings.CustomShader = loaded with { Enabled = false };
        Check(copy.MaterialSettings.CustomShader?.Enabled == true, "Editing a duplicate does not change the original");
        apply.Invoke(null, [duplicate, snapshot, null]);
        Check(duplicate.MaterialSettings.CustomShader?.Links.SequenceEqual(graph.Links) == true &&
            duplicate.MaterialSettings.CustomShader.Enabled, "Snapshot application restores graph and mode");

        Type fingerprintType = typeof(ProjectSceneSerializer).Assembly.GetType(
            "MineImatorSimplyRemade.core.project.SceneObjectFingerprint")!;
        MethodInfo fingerprint = fingerprintType.GetMethod("Compute", BindingFlags.Public | BindingFlags.Static)!;
        var fingerprintObject = new SceneObject { SpawnCategory = "Primitives", ObjectType = "Plane" };
        fingerprintObject.SetExplicitMaterialSettings();
        ulong fingerprintBefore = (ulong)fingerprint.Invoke(null, [new[] { fingerprintObject }])!;
        fingerprintObject.MaterialSettings.Reflection = 0.5f;
        ulong opticalFingerprint = (ulong)fingerprint.Invoke(null, [new[] { fingerprintObject }])!;
        fingerprintObject.PrimitivePlaneSubdivisions = 4;
        ulong subdivisionsFingerprint = (ulong)fingerprint.Invoke(null, [new[] { fingerprintObject }])!;
        Check(fingerprintBefore != opticalFingerprint && opticalFingerprint != subdivisionsFingerprint,
            "Snapshot fingerprints include optical properties and plane subdivisions");

        string imagePath = fixture.NewPath(".png");
        byte[] sourcePixels = [255, 0, 0, 255, 0, 255, 0, 192, 0, 0, 255, 255];
        var image = MakeGraphImage("pixels.png", sourcePixels, imagePath);
        File.Delete(imagePath);
        var imageGraph = OwnedImageGraph(image);
        fingerprintObject.MaterialSettings.CustomShader = imageGraph;
        ulong imageFingerprint = (ulong)fingerprint.Invoke(null, [new[] { fingerprintObject }])!;
        var imageNode = imageGraph.Nodes[1];
        var cleared = imageGraph with { Nodes = imageGraph.Nodes.Replace(imageNode, imageNode with { Image = null }) };
        fingerprintObject.MaterialSettings.CustomShader = cleared;
        Check(imageFingerprint != (ulong)fingerprint.Invoke(null, [new[] { fingerprintObject }])!,
            "Clearing a node image changes the scene fingerprint");
        obj.MaterialSettings.CustomShader = imageGraph;
        var (imageArchive, _) = fixture.Roundtrip(obj);
        var restoredImages = imageArchive.Root.CustomShader!;
        Check(restoredImages.Nodes.SequenceEqual(imageGraph.Nodes) && restoredImages.ValidationError == null &&
              restoredImages.Program.Images.Length == 2 &&
              restoredImages.Nodes[1].Image!.Texture.Pixels.SequenceEqual(sourcePixels),
            "Two independent images survive an archive round trip after deleting the source file");
        foreach (string payload in new[] { "!", "" })
        {
            var badImage = imageGraph with { Nodes = imageGraph.Nodes.Replace(imageNode, imageNode with { Image = new("bad.png", payload) }) };
            Check(badImage.ValidationError?.Contains("bad.png") == true, "Corrupt embedded images surface a validation error");
        }
        var legacyImage = JsonSerializer.Deserialize(
            """{"Id":2,"Kind":24,"X":0,"Y":0}""", AppJsonContext.Default.ShaderNode)!;
        var legacyImageGraph = imageGraph with { Nodes = imageGraph.Nodes.Replace(imageNode, legacyImage), Links = [imageGraph.Links[1]] };
        Check(legacyImageGraph.Program.Data[16] == ShaderGraphProgram.MaterialImage &&
              (cleared with { Links = [cleared.Links[1]] }).Program.Data[16] == ShaderGraphProgram.EmptyImage,
            "Legacy image nodes still sample albedo, while cleared nodes do not");

        // Socket values, dropdowns, toggles and multi-output links survive saving.
        var time = ShaderGraph.CreateNode(2, ShaderNodeKind.Time, 0, 0);
        var math = ShaderGraph.WithInputValue(ShaderGraph.CreateNode(3, ShaderNodeKind.Math, 200, 0) with
            { Mode = Array.IndexOf(ShaderGraph.MathOperations, "Sine"), Clamp = true }, "B", 0.25f);
        var noise = ShaderGraph.CreateNode(4, ShaderNodeKind.Noise, 200, 200);
        var surface = ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(
            ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 500, 0), "IOR", 1.33f), "Transmission", 0.8f);
        var rich = new ShaderGraph
        {
            Enabled = true, Nodes = [surface, time, math, noise],
            Links = [new(2, 3, 0), new(3, 4, 5), new(4, 1, 0, 1), new(4, 1, ShaderGraph.OutputInput("Roughness"))]
        };
        Equal<string?>(null, rich.ValidationError, "Time, Math and multi-output graph is valid");
        var richObj = new SceneObject();
        richObj.SetExplicitMaterialSettings();
        richObj.MaterialSettings.CustomShader = rich;
        var richLoaded = fixture.Roundtrip(richObj).Item1.Root.CustomShader!;
        Check(rich.Nodes.SequenceEqual(richLoaded.Nodes) && rich.Links.SequenceEqual(richLoaded.Links),
            "Archive keeps socket values, modes, clamp and output socket indices");
        Check(ShaderGraph.InputValue(richLoaded.Nodes[0], ShaderGraph.OutputInput("IOR")).X == 1.33f,
            "Archive keeps the Principled IOR value");
        Check(rich.Program.Transmissive && rich.Program.Translucent, "Transmission routes the surface through refraction");
        Check((rich with { Links = [] }).Program.Transmissive, "Unlinked transmission value still transmits");
        Check(WithOutput(rich, "Reflection", 0.6f).Program.Reflective,
            "A non-zero graph reflection output captures and shades the scene backdrop");
        Check(ShaderGraph.OutputInput("Reflection") == 12 && ShaderGraph.OutputInput("Displacement") == 13,
            "Reflection and displacement append after the legacy output sockets");
        var displacedGraph = new ShaderGraph
        {
            Enabled = true,
            Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0),
                ShaderGraph.CreateNode(2, ShaderNodeKind.UV, 0, 0)],
            Links = [new(2, 1, ShaderGraph.OutputInput("Displacement"))]
        };
        Check(displacedGraph.ValidationError == null && displacedGraph.Program.Displaced &&
              (displacedGraph.Program.Flags & ShaderGraphProgram.DisplacementLinked) != 0,
            "Linked displacement is marked for vertex-stage geometry evaluation");
        var opaque = new ShaderGraph { Enabled = true, Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0)] };
        Check(!opaque.Program.Translucent, "Default Principled output is opaque");
        var displacedValue = WithOutput(opaque, "Displacement", 0.25f, -0.5f, 0.75f);
        Check(displacedValue.Program.Displaced, "Non-zero unlinked displacement values are enabled");

        var defaultPlane = PlaneMesh.CreateGeometry(2f, 4f, PlaneOrientation.XY, 1);
        var xyGrid = PlaneMesh.CreateGeometry(2f, 4f, PlaneOrientation.XY, 3);
        var xzGrid = PlaneMesh.CreateGeometry(2f, 4f, PlaneOrientation.XZ, 3);
        Check(defaultPlane.Vertices.Length == 4 && defaultPlane.Indices.Length == 6 &&
              xyGrid.Vertices.Length == 16 && xyGrid.Normals.Length == 16 && xyGrid.Indices.Length == 54 &&
              xyGrid.Vertices[0] == new vec3(1f, 2f, 0f) && xyGrid.TexCoords[0] == new vec2(1f, 1f),
            "Plane subdivisions create bounded grids while preserving the original default corners and UV orientation");
        vec3 xyEdgeA = xyGrid.Vertices[(int)xyGrid.Indices[1]] - xyGrid.Vertices[(int)xyGrid.Indices[0]];
        vec3 xyEdgeB = xyGrid.Vertices[(int)xyGrid.Indices[2]] - xyGrid.Vertices[(int)xyGrid.Indices[0]];
        vec3 xzEdgeA = xzGrid.Vertices[(int)xzGrid.Indices[1]] - xzGrid.Vertices[(int)xzGrid.Indices[0]];
        vec3 xzEdgeB = xzGrid.Vertices[(int)xzGrid.Indices[2]] - xzGrid.Vertices[(int)xzGrid.Indices[0]];
        Check(xyEdgeA.x * xyEdgeB.y - xyEdgeA.y * xyEdgeB.x > 0f &&
              xzEdgeA.z * xzEdgeB.x - xzEdgeA.x * xzEdgeB.z > 0f &&
              PlaneMesh.CreateGeometry(2f, 2f, PlaneOrientation.XY, 1000).Vertices.Length == 66049,
            "XY/XZ plane grids retain front-face winding and clamp subdivisions to prevent runaway allocation");
        Check((rich with { Links = rich.Links.Add(new ShaderLink(2, 1, ShaderGraph.OutputInput("Alpha"), 2)) }).ValidationError != null,
            "Reject links from output sockets a node does not have");

        // Color outputs feeding scalar inputs are converted to luminance; scalar sources are not.
        var data = rich.Program.Data;
        int instruction = 1, math0 = -1, roughness;
        for (int i = 0; i < rich.Program.Count; i++)
        {
            int kind = (int)data[instruction * 4], inputs = (int)data[instruction * 4 + 3] & 255;
            if (kind == (int)ShaderNodeKind.Math) math0 = (int)data[(instruction + 4) * 4];
            instruction += 4 + inputs;
        }
        roughness = (int)data[(rich.Program.OutputStart + ShaderGraph.OutputInput("Roughness")) * 4];
        Check(math0 is >= 0 and < 1024 && roughness is >= 0 and < 1024,
            "Scalar outputs feed scalar inputs without conversion");
        var colorToScalar = rich with { Links = [new(4, 1, ShaderGraph.OutputInput("Roughness"), 1)] };
        Check((int)colorToScalar.Program.Data[(colorToScalar.Program.OutputStart + ShaderGraph.OutputInput("Roughness")) * 4] >= 1024,
            "Color outputs feeding scalar inputs are converted");

        // Graphs saved before socket values existed keep their parameters.
        var legacyWave = ShaderGraph.Normalize(new ShaderNode(5, ShaderNodeKind.Wave, 0, 0, 17f, 4f));
        Check(Math.Abs(ShaderGraph.InputValue(legacyWave, 1).X - 0.85f) < 1e-6f &&
              ShaderGraph.InputValue(legacyWave, 2).X == 2f &&
              Math.Abs(ShaderGraph.InputValue(legacyWave, 6).X - MathF.PI / 2) < 1e-6f,
            "Legacy wave scale and distortion become equivalent socket values");
        var legacyMapping = ShaderGraph.Normalize(new ShaderNode(6, ShaderNodeKind.Mapping, 0, 0, 2f, 1f, 2f, 3f));
        Check(ShaderGraph.InputValue(legacyMapping, 1) == (1f, 2f, 3f) && ShaderGraph.InputValue(legacyMapping, 3) == (2f, 2f, 2f),
            "Legacy mapping offset and scale become Location and Scale");
        var legacyMix = ShaderGraph.Normalize(new ShaderNode(7, ShaderNodeKind.Mix, 0, 0));
        Check(ShaderGraph.InputValue(legacyMix, 0).X == 0 && ShaderGraph.InputValue(legacyMix, 2) == (1f, 1f, 1f),
            "Legacy mix keeps its unlinked factor and colors");
        Check(ShaderGraph.Normalize(new ShaderNode(8, ShaderNodeKind.Voronoi, 0, 0, 10f)).Mode == 3,
            "Legacy Voronoi keeps its cell-edge pattern");
        var legacyJson = """{"Enabled":true,"Nodes":[{"Id":1,"Kind":0,"X":0,"Y":0},{"Id":2,"Kind":5,"X":0,"Y":0,"A":8}],"Links":[{"Source":2,"Target":1,"Input":0}]}""";
        var legacyGraph = JsonSerializer.Deserialize(legacyJson, AppJsonContext.Default.ShaderGraph)!;
        Check(legacyGraph.ValidationError == null && legacyGraph.Links[0].Output == 0 &&
              ShaderGraph.InputValue(legacyGraph.Nodes[1], 1).X == 8f, "Old saved graph JSON loads and compiles");
    }

    private static void ShaderGraphAnimation(Fixture fixture)
    {
        var node = new ShaderNode(2, ShaderNodeKind.Value, 0, 0, 0.25f);
        string path = $"shader_graph.{node.AnimationId}.parameter.0";
        var modeNode = ShaderGraph.CreateNode(3, ShaderNodeKind.Math, 0, 0);
        var pathNode = ShaderGraph.CreateNode(4, ShaderNodeKind.Path, 0, 0) with { Target = "path-before" };
        var image0 = MakeGraphImage("first.png", [255, 0, 0, 255]);
        var image1 = MakeGraphImage("second.png", [0, 255, 0, 255]);
        var imageNode = ShaderGraph.CreateNode(5, ShaderNodeKind.ImageTexture, 0, 0) with { Image = image0 };
        string modePath = $"shader_graph.{modeNode.AnimationId}.mode";
        string targetPath = $"shader_graph.{pathNode.AnimationId}.target";
        string imagePath = $"shader_graph.{imageNode.AnimationId}.image";
        var graph = new ShaderGraph
        {
            Enabled = true,
            Nodes = [new(1, ShaderNodeKind.Output, 360, 60), node, modeNode, pathNode, imageNode],
            Links = [new(2, 1, ShaderGraph.OutputInput("Roughness"))]
        };
        Check(ShaderGraphTimelineChannels.IsPath(path) &&
              ShaderGraphTimelineChannels.TryApply(graph, path, 0.5f, out var directSample) &&
              directSample.Nodes.Single(candidate => candidate.Id == node.Id).A == 0.5f,
            "Shader node channels identify and apply a numeric property");
        var output = graph.Nodes.Single(candidate => candidate.Kind == ShaderNodeKind.Output);
        string colorXPath = $"shader_graph.{output.AnimationId}.input.0.x";
        Check(ShaderGraphTimelineChannels.TryApply(graph, colorXPath, 0.2f, out var vectorSample) &&
              ShaderGraph.InputValue(vectorSample.Nodes.Single(candidate => candidate.Id == output.Id), 0) == (0.2f, 0.7f, 0.7f),
            "Unlinked vector and color socket components have independent animation channels");
        var linkedGraph = graph with { Links = graph.Links.Add(new ShaderLink(node.Id, output.Id, 0)) };
        Check(!ShaderGraphTimelineChannels.Channels(linkedGraph, output).Any(channel => channel.Path == colorXPath) &&
              !ShaderGraphTimelineChannels.TryApply(linkedGraph, colorXPath, 0.2f, out _),
            "Linked material-node inputs cannot be overridden by animation tracks");
        var obj = new SceneObject();
        obj.ObjectId = Guid.NewGuid().ToString("N");
        obj.SetExplicitMaterialSettings();
        obj.MaterialSettings.CustomShader = graph;
        var mesh = new MineImatorSimplyRemade.core.mdl.Mesh(null!);
        obj.Visuals.Add(mesh);
        obj.ApplyMaterialSettingsToMeshes();
        var child = new SceneObject { ObjectId = Guid.NewGuid().ToString("N"), InheritSurface = true };
        obj.AddChild(child);
        var inheritedMesh = new MineImatorSimplyRemade.core.mdl.Mesh(null!);
        child.AddMesh(inheritedMesh);

        var previousTimeline = Timeline.Instance;
        var timeline = new Timeline { Viewport = new Viewport() };
        timeline.Viewport.SceneObjects.Add(obj);
        typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
            .SetValue(null, timeline);
        try
        {
            timeline.AddKeyframeForProperty(obj, path, 0);
            timeline.AddKeyframeForProperty(obj, modePath, 0);
            timeline.AddKeyframeForProperty(obj, targetPath, 0);
            timeline.AddKeyframeForProperty(obj, imagePath, 0);
            obj.MaterialSettings.CustomShader = graph with
            {
                Nodes = graph.Nodes.Replace(node, node with { A = 0.75f })
                    .Replace(modeNode, modeNode with { Mode = 2 })
                    .Replace(pathNode, pathNode with { Target = "path-after" })
                    .Replace(imageNode, imageNode with { Image = image1 })
            };
            obj.ApplyMaterialSettingsToMeshes();
            timeline.AddKeyframeForProperty(obj, path, 10);
            timeline.AddKeyframeForProperty(obj, modePath, 10);
            timeline.AddKeyframeForProperty(obj, targetPath, 10);
            timeline.AddKeyframeForProperty(obj, imagePath, 10);
            var tracks = (Dictionary<string, List<TimelineKeyframe>>)typeof(Timeline)
                .GetField("_propertyKeyframes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(timeline)!;
            var stored = tracks[$"{obj.ObjectId}.{path}"];
            Check(stored.Count == 2 && Convert.ToSingle(stored[0].Value) == 0.25f &&
                  Convert.ToSingle(stored[1].Value) == 0.75f,
                "Shader node keyframe values are stored on their animation channel");

            timeline.SetCurrentFrame(5);
            Check((bool)typeof(SceneObject).GetField("_hasEvaluatedCustomShader",
                      BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(obj)!,
                "Timeline evaluation installs a shader graph override on the owner");
            Near(0.5f, mesh.CustomShader!.Nodes.Single(candidate => candidate.Id == node.Id).A,
                "Shader node numeric properties interpolate on the timeline");
            Near(0.5f, inheritedMesh.CustomShader!.Nodes.Single(candidate => candidate.Id == node.Id).A,
                "Animated shader graphs propagate through inherited materials");
            var lateMesh = new MineImatorSimplyRemade.core.mdl.Mesh(null!);
            child.AddMesh(lateMesh);
            Near(0.5f, lateMesh.CustomShader!.Nodes.Single(candidate => candidate.Id == node.Id).A,
                "Meshes added after sampling receive the evaluated inherited shader graph");
            Check(ShaderGraphTimelineChannels.IsDiscretePath(modePath) &&
                  mesh.CustomShader.Nodes.Single(candidate => candidate.Id == modeNode.Id).Mode == 0,
                $"Shader node mode holds until its next key (got {mesh.CustomShader.Nodes.Single(candidate => candidate.Id == modeNode.Id).Mode})");
            Check(mesh.CustomShader.Nodes.Single(candidate => candidate.Id == pathNode.Id).Target == "path-before",
                $"Shader Path target holds until its next key (got {mesh.CustomShader.Nodes.Single(candidate => candidate.Id == pathNode.Id).Target})");
            Check(mesh.CustomShader.Nodes.Single(candidate => candidate.Id == imageNode.Id).Image == image0,
                $"Shader Image Texture holds until its next key (got {mesh.CustomShader.Nodes.Single(candidate => candidate.Id == imageNode.Id).Image?.Name})");
            Check(obj.MaterialSettings.CustomShader!.Nodes.Single(candidate => candidate.Id == node.Id).A == 0.75f,
                "Sampling animated node properties does not overwrite the authored graph");

            timeline.SetCurrentFrame(10);
            Check(mesh.CustomShader!.Nodes.Single(candidate => candidate.Id == modeNode.Id).Mode == 2 &&
                  mesh.CustomShader.Nodes.Single(candidate => candidate.Id == pathNode.Id).Target == "path-after" &&
                  mesh.CustomShader.Nodes.Single(candidate => candidate.Id == imageNode.Id).Image == image1,
                "Shader node choices, path targets and images evaluate on their keyed frame");
            timeline.SetCurrentFrame(5);
            Near(0.5f, mesh.CustomShader!.Nodes.Single(candidate => candidate.Id == node.Id).A,
                "Shader node values reproduce after a backward seek");

            var (archive, _) = fixture.Roundtrip(obj);
            Check(archive.Root.CustomShader!.Nodes.Single(candidate => candidate.Id == node.Id).AnimationId == node.AnimationId &&
                  archive.Root.Keyframes[path].Count == 2 && archive.Root.Keyframes[imagePath].Count == 2,
                "Shader graph animation identities and portable node tracks survive project round-trips");

            timeline.ToggleKeyframeAtCurrentFrame(obj, path);
            Equal(0.5f, Convert.ToSingle(obj.Keyframes[path].Single(key => key.Frame == 5).Value),
                "Adding a key between existing keys records the interpolated property value");
            timeline.ToggleKeyframeAtCurrentFrame(obj, path);

            foreach (string animatedPath in new[] { path, modePath, targetPath, imagePath })
            {
                timeline.SetCurrentFrame(0);
                timeline.ToggleKeyframeAtCurrentFrame(obj, animatedPath);
                timeline.SetCurrentFrame(10);
                timeline.ToggleKeyframeAtCurrentFrame(obj, animatedPath);
            }
            Check(!(bool)typeof(SceneObject).GetField("_hasEvaluatedCustomShader",
                      BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(obj)! &&
                  ReferenceEquals(mesh.CustomShader, obj.MaterialSettings.CustomShader),
                "Removing the last shader node tracks restores the authored graph");

            var baseGraph = obj.MaterialSettings.CustomShader!;
            var beforeAutoKey = baseGraph.Nodes.Single(candidate => candidate.Id == node.Id);
            var afterAutoKey = beforeAutoKey with { A = 0.9f };
            var autoKeyGraph = baseGraph with { Nodes = baseGraph.Nodes.Replace(beforeAutoKey, afterAutoKey) };
            obj.MaterialSettings.CustomShader = autoKeyGraph;
            typeof(Timeline).GetField("_autoKeyframe", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(timeline, true);
            timeline.RecordShaderGraphChanges(obj, autoKeyGraph, beforeAutoKey, afterAutoKey);
            typeof(Timeline).GetField("_autoKeyframe", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(timeline, false);
            Check(obj.Keyframes[path].Single().Frame == 10 && Convert.ToSingle(obj.Keyframes[path].Single().Value) == 0.9f,
                "Auto-key records edited shader node properties at the current frame");
            timeline.ToggleKeyframeAtCurrentFrame(obj, path);

            obj.Keyframes[path] = [new ObjectKeyframe { Frame = 5, Value = 0.5f }];
            var authoredGraph = obj.MaterialSettings.CustomShader!;
            var authoredNode = authoredGraph.Nodes.Single(candidate => candidate.Id == node.Id);
            timeline.OnShaderGraphChanged(obj, authoredGraph with
            {
                Nodes = authoredGraph.Nodes.Replace(authoredNode,
                    authoredNode with { AnimationId = Guid.NewGuid().ToString("N") })
            });
            Check(!obj.Keyframes.ContainsKey(path), "Replacing a node does not bind stale animation tracks to its new identity");

            var remapped = new SceneObject();
            remapped.SetExplicitMaterialSettings();
            remapped.MaterialSettings.CustomShader = new ShaderGraph
            {
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0), pathNode]
            };
            remapped.Keyframes[targetPath] = [new ObjectKeyframe { Frame = 0, Value = "path-before" }];
            ProjectSceneSerializer.RemapObjectReferences(remapped,
                new Dictionary<string, string> { ["path-before"] = "path-remapped" });
            Check(remapped.MaterialSettings.CustomShader!.Nodes.Single(candidate => candidate.Id == pathNode.Id).Target == "path-remapped" &&
                  Equals(remapped.Keyframes[targetPath][0].Value, "path-remapped"),
                "Project import remaps static and animated Path node targets");
        }
        finally
        {
            typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
                .SetValue(null, previousTimeline);
        }
    }

    private static unsafe void ShaderGraphTimelineControls(Fixture fixture)
    {
        var previousContext = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        var previousTimeline = Timeline.Instance;
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(800, 600);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var node = ShaderGraph.CreateNode(2, ShaderNodeKind.Value, 0, 0) with { A = 0.2f };
            var graph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 60), node]
            };
            var obj = new SceneObject { ObjectId = Guid.NewGuid().ToString("N") };
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.CustomShader = graph;
            var timeline = new Timeline { Viewport = new Viewport() };
            timeline.Viewport.SceneObjects.Add(obj);
            string path = $"shader_graph.{node.AnimationId}.parameter.0";
            timeline.AddKeyframeForProperty(obj, path, 0);
            obj.MaterialSettings.CustomShader = graph with
            {
                Nodes = graph.Nodes.Replace(node, node with { A = 0.8f })
            };
            timeline.AddKeyframeForProperty(obj, path, 10);
            timeline.SetCurrentFrame(5);
            timeline.AddShaderGraphKeyframeAtCurrentFrame(obj, path);
            Check(obj.Keyframes.TryGetValue(path, out var keys) && keys.Count == 3 &&
                  keys.Single(key => key.Frame == 5).Value is float sampled && Math.Abs(sampled - 0.5f) < 0.0001f,
                "Timeline Add Keyframe records the sampled shader-node value between existing keys");

            typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
                .SetValue(null, timeline);
            var panel = new PropertiesPanel();
            typeof(PropertiesPanel).GetField("_shaderSelected", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(panel, node.Id);
            var drawInspector = typeof(PropertiesPanel).GetMethod("DrawShaderNodeInspector",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            Check(ShaderGraphTimelineChannels.TryRead(obj, path, out var channelValue) &&
                  Convert.ToSingle(channelValue) == 0.8f, "Shader timeline channel still reads its authored value");
            float DrawInspector(Timeline? activeTimeline)
            {
                typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
                    .SetValue(null, activeTimeline);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(500, 500), ImGuiCond.Always);
                ImGui.Begin("Shader node inspector", ImGuiWindowFlags.NoScrollbar);
                drawInspector.Invoke(panel, [obj, graph]);
                float bottom = ImGui.GetCursorScreenPos().Y;
                ImGui.End();
                ImGui.Render();
                return bottom;
            }

            float withoutTimeline = DrawInspector(null);
            float withTimeline = DrawInspector(timeline);
            Check(withoutTimeline == withTimeline,
                "Shader-node inspector layout is unchanged when a timeline is available; animation controls stay in the timeline");
        }
        finally
        {
            typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
                .SetValue(null, previousTimeline);
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previousContext);
        }
    }

    private static void ShaderGraphProjectImages(Fixture fixture) => WithTextureSheetProject(fixture, manager =>
    {
        string source = fixture.NewPath(".png");
        byte[] sourcePixels = [255, 0, 0, 255, 0, 255, 0, 192, 0, 0, 255, 64];
        _ = MakeGraphImage("project-image.png", sourcePixels, source);
        var imageAsset = manager.AddAsset(source, ProjectAssetType.Image);
        manager.AddAsset(source, ProjectAssetType.Sound);
        manager.Manifest.Assets.Add(new ProjectAssetEntry
        {
            AssetType = ProjectAssetType.Image, RelativePath = Path.Combine("images", "missing.png")
        });

        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        var listImages = typeof(PropertiesPanel).GetMethod("GetProjectShaderImages", statics)!;
        var projectImages = (ProjectAssetEntry[])listImages.Invoke(null, [manager])!;
        Check(projectImages.SequenceEqual([imageAsset]), "The project picker lists existing image assets only");

        byte[] replacementPixels = [8, 16, 24, 255, 32, 40, 48, 255, 56, 64, 72, 255];
        _ = MakeGraphImage("project-image.png", replacementPixels, source);
        var node = ShaderGraph.CreateNode(2, ShaderNodeKind.ImageTexture, 0, 0);
        var import = typeof(PropertiesPanel).GetMethod("ImportProjectShaderImage", statics)!;
        var selected = (ShaderNode)import.Invoke(null, [manager, imageAsset, node])!;
        Check(selected.OwnImageOnly && selected.Image != null, "Selecting a project image creates an owned node image");
        using (var embedded = new ImageMagick.MagickImage(Convert.FromBase64String(selected.Image!.Png)))
            Check(embedded.ToByteArray(ImageMagick.MagickFormat.Rgba).SequenceEqual(sourcePixels),
                "The node embeds RGBA pixels from the project copy, not the changed original");

        var graph = new ShaderGraph { Nodes = [..new ShaderGraph().Nodes, selected] };
        var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(graph, AppJsonContext.Default.ShaderGraph),
            AppJsonContext.Default.ShaderGraph)!;
        Check(restored.Nodes.Single(candidate => candidate.Id == selected.Id).Image == selected.Image,
            "The selected project image survives graph serialization");
    });

    private static unsafe void ShaderGraphControls(Fixture fixture)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(800, 600);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var obj = new SceneObject();
            var panel = new PropertiesPanel();
            var draw = typeof(PropertiesPanel).GetMethod("DrawShaderCanvas", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var graph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [new(1, ShaderNodeKind.Output, 360, 60), new(2, ShaderNodeKind.Color, 28, 60, 0.4f, 0.5f, 0.3f)]
            };
            System.Numerics.Vector2 origin = default;
            var mouse = new System.Numerics.Vector2(30, 80);
            void Frame(bool left = false, bool right = false, bool ctrl = false, bool shift = false, bool escape = false)
            {
                io.AddMousePosEvent(mouse.X, mouse.Y);
                io.AddMouseButtonEvent(0, left);
                io.AddMouseButtonEvent(1, right);
                io.AddKeyEvent(ImGuiKey.ModCtrl, ctrl);
                io.AddKeyEvent(ImGuiKey.ModShift, shift);
                io.AddKeyEvent(ImGuiKey.Escape, escape);
                ImGui.NewFrame();
                io.KeyCtrl = ctrl;
                io.KeyShift = shift;
                ImGui.SetNextWindowPos(new(10, 10), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new(760, 550), ImGuiCond.Always);
                ImGui.Begin("Shader socket test", ImGuiWindowFlags.NoScrollbar);
                origin = ImGui.GetCursorScreenPos();
                graph = (ShaderGraph)draw.Invoke(panel, [obj, graph])!;
                ImGui.End();
                ImGui.Render();
            }
            Frame();
            var colorGraph = graph;
            mouse = origin + new System.Numerics.Vector2(28 + 100, 60 + 61) * UiTheme.Scale;
            Frame(); Frame(left: true); Frame();
            Check(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel),
                "Clicking the RGB color bar away from the old small button opens its picker");
            Frame(escape: true); Frame();
            Check(graph.Nodes.Single(node => node.Id == 2) is { X: 28, Y: 60 },
                "Clicking the RGB color bar does not move its node");

            var mix = ShaderGraph.CreateNode(2, ShaderNodeKind.Mix, 28, 60);
            graph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 60), mix]
            };
            Frame();
            mouse = origin + new System.Numerics.Vector2(28 + 200 - 14, 60 + 28 + 22 * 4.5f) * UiTheme.Scale;
            Frame(); Frame(left: true); Frame();
            Check(ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel),
                "Clicking the unlinked color socket swatch opens its picker");
            Frame(escape: true); Frame();
            Check(graph.Nodes.Single(node => node.Id == 2) is { X: 28, Y: 60 },
                "Clicking the unlinked color socket swatch does not move its node");

            graph = colorGraph;
            Frame();
            var output = origin + new System.Numerics.Vector2(28 + 200, 60 + 39) * UiTheme.Scale;
            var input = origin + new System.Numerics.Vector2(360, 60 + 39) * UiTheme.Scale;
            mouse = output;
            Frame(); Frame(left: true); Frame();
            mouse = input;
            Frame(); Frame(left: true); Frame();
            Check(graph.Links.SequenceEqual([new ShaderLink(2, 1, 0)]) &&
                ReferenceEquals(graph, obj.MaterialSettings.CustomShader), "Socket clicks create a live link");
            Frame(right: true);
            Check(graph.Links.IsEmpty && ReferenceEquals(graph, obj.MaterialSettings.CustomShader),
                "Right-click removes the input link");
            Frame();
            mouse = output;
            Frame(); Frame(left: true);
            mouse = input;
            Frame(left: true); Frame();
            Check(graph.Links.SequenceEqual([new ShaderLink(2, 1, 0)]), "Dragging from an output to an input links them");
            Frame(left: true);
            mouse = origin + new System.Numerics.Vector2(300, 420) * UiTheme.Scale;
            Frame(left: true); Frame();
            Check(graph.Links.IsEmpty && ReferenceEquals(graph, obj.MaterialSettings.CustomShader),
                "Dragging a wire off an input and releasing on empty canvas disconnects it");
            Frame();

            graph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 60), ShaderGraph.CreateNode(2, ShaderNodeKind.Noise, 28, 60)]
            };
            Frame();
            mouse = origin + new System.Numerics.Vector2(28 + 200, 60 + 28 + 22 * 1.5f) * UiTheme.Scale;
            Frame(); Frame(left: true); Frame();
            mouse = origin + new System.Numerics.Vector2(360, 60 + 28 + 22 * 3.5f) * UiTheme.Scale;
            Frame(); Frame(left: true); Frame();
            Check(graph.Links.SequenceEqual([new ShaderLink(2, 1, ShaderGraph.OutputInput("Emission"), 1)]),
                "A node's second output socket links its Color output to Emission");
            Frame();

            var valueNode = ShaderGraph.CreateNode(2, ShaderNodeKind.Value, 28, 60) with { A = 0.5f };
            graph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 60), valueNode],
                Links = [new ShaderLink(2, 1, ShaderGraph.OutputInput("Roughness"))]
            };
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.CustomShader = graph;
            Frame();
            mouse = origin + new System.Numerics.Vector2((28 + 176) * UiTheme.Scale, (60 + 61) * UiTheme.Scale);
            Frame();
            Frame(left: true);
            mouse += new System.Numerics.Vector2(8 * UiTheme.Scale, 0);
            Frame(left: true);
            Frame();
            valueNode = graph.Nodes.Single(node => node.Id == 2);
            Check(valueNode.A != 0.5f && graph.Links.SequenceEqual([new ShaderLink(2, 1, ShaderGraph.OutputInput("Roughness"))]),
                $"Dragging a node's inline value edits it without changing its link (value={valueNode.A}, position={valueNode.X},{valueNode.Y})");

            var reset = typeof(PropertiesPanel).GetMethod("ShaderResetNode", BindingFlags.Instance | BindingFlags.NonPublic)!;
            graph = (ShaderGraph)reset.Invoke(panel, [obj, graph, valueNode])!;
            valueNode = graph.Nodes.Single(node => node.Id == 2);
            Check(valueNode.A == 0.5f && valueNode.X == 28 && valueNode.Y == 60 &&
                  graph.Links.SequenceEqual([new ShaderLink(2, 1, ShaderGraph.OutputInput("Roughness"))]) &&
                  ReferenceEquals(graph, obj.MaterialSettings.CustomShader),
                "Reset Node Properties restores defaults while preserving position and links");

            graph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 350),
                    ShaderGraph.CreateNode(2, ShaderNodeKind.Math, 28, 60),
                    ShaderGraph.CreateNode(3, ShaderNodeKind.Value, 250, 60) with { A = 0.25f }],
                Links = [new ShaderLink(3, 2, 0), new ShaderLink(2, 1, ShaderGraph.OutputInput("Roughness"))]
            };
            Check(graph.ValidationError == null, "The shader group-selection fixture is valid");
            obj.MaterialSettings.CustomShader = graph;
            typeof(PropertiesPanel).GetField("_shaderEditorObject", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, obj);
            typeof(PropertiesPanel).GetField("_shaderEditorOpen", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(panel, true);
            Frame();
            mouse = origin + new System.Numerics.Vector2(5, 35) * UiTheme.Scale;
            Frame(); Frame(left: true);
            mouse = origin + new System.Numerics.Vector2(470, 240) * UiTheme.Scale;
            Frame(left: true); Frame();
            var selection = (HashSet<int>)typeof(PropertiesPanel).GetField("_shaderSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!;
            Check(selection.SetEquals([2, 3]), "Dragging an empty-canvas marquee selects every enclosed node and excludes the output");

            float startX = graph.Nodes.Single(node => node.Id == 2).X;
            float startY = graph.Nodes.Single(node => node.Id == 2).Y;
            mouse = origin + new System.Numerics.Vector2(28 + 48, 60 + 12) * UiTheme.Scale;
            Frame(); Frame(left: true);
            mouse += new System.Numerics.Vector2(24, 18) * UiTheme.Scale;
            Frame(left: true); Frame();
            var movedMath = graph.Nodes.Single(node => node.Id == 2);
            var movedValue = graph.Nodes.Single(node => node.Id == 3);
            Check(movedMath.X == startX + 24 && movedMath.Y == startY + 18 && movedValue.X == 274 && movedValue.Y == 78 &&
                  graph.Links.SequenceEqual([new ShaderLink(3, 2, 0), new ShaderLink(2, 1, ShaderGraph.OutputInput("Roughness"))]),
                "Dragging a selected node moves the group together without changing graph links");

            panel.DuplicateSelectedShaderNode();
            graph = obj.MaterialSettings.CustomShader!;
            var duplicateMath = graph.Nodes.Single(node => node.Id == 4);
            var duplicateValue = graph.Nodes.Single(node => node.Id == 5);
            Check(duplicateMath.X == movedMath.X + 24 && duplicateValue.X == movedValue.X + 24 &&
                  graph.Links.Contains(new ShaderLink(5, 4, 0)) && graph.Links.Length == 3,
                "Duplicating a selected node group preserves internal links and excludes external links");

            mouse = origin + new System.Numerics.Vector2(298 + 48, 102 + 12) * UiTheme.Scale;
            Frame(); Frame(left: true, ctrl: true);
            Check(selection.SetEquals([4]), "Ctrl-click toggles a node out of the current selection");
            Frame();
            mouse = origin + new System.Numerics.Vector2(274 + 48, 78 + 12) * UiTheme.Scale;
            Frame(); Frame(left: true, shift: true);
            Check(selection.SetEquals([3, 4]), "Shift-click adds a node without clearing the current selection");
            Frame();
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void ShaderGraphShortcuts(Fixture fixture)
    {
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new System.Numerics.Vector2(1280, 800);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var obj = new SceneObject();
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.CustomShader = new ShaderGraph
            {
                Enabled = true,
                Nodes = [new(1, ShaderNodeKind.Output, 360, 60), new(2, ShaderNodeKind.Color, 28, 60, 0.4f, 0.5f, 0.3f)],
                Links = [new(2, 1, 0)]
            };
            var panel = new PropertiesPanel();
            typeof(PropertiesPanel).GetField("_currentObject", instance)!.SetValue(panel, obj);
            typeof(PropertiesPanel).GetField("_shaderEditorOpen", instance)!.SetValue(panel, true);
            var render = typeof(PropertiesPanel).GetMethod("RenderShaderGraphEditor", instance)!;
            var selected = typeof(PropertiesPanel).GetField("_shaderSelected", instance)!;
            bool Frame(params ImGuiKey[] keys)
            {
                foreach (var key in keys) io.AddKeyEvent(key, true);
                ImGui.NewFrame();
                ImGui.SetNextWindowFocus();
                render.Invoke(panel, null);
                bool handled = panel.HandleShaderEditorShortcuts();
                ImGui.Render();
                foreach (var key in keys) io.AddKeyEvent(key, false);
                return handled;
            }
            Frame(); Frame();
            Check(panel.ShaderEditorHasFocus, "Focused shader editor owns edit shortcuts");

            Check(Frame(ImGuiKey.ModCtrl, ImGuiKey.A), "Select All shortcut is consumed by the editor");
            var selection = (HashSet<int>)typeof(PropertiesPanel).GetField("_shaderSelection", instance)!.GetValue(panel)!;
            Check(selection.SetEquals([1, 2]), "Select All includes the graph output without making it editable");
            Frame();
            Check(Frame(ImGuiKey.ModCtrl, ImGuiKey.D), "Duplicate shortcut is consumed by the editor");
            var graph = obj.MaterialSettings.CustomShader!;
            var copy = graph.Nodes.Single(n => n.Id == 3);
            Check(copy.Kind == ShaderNodeKind.Color && copy.A == 0.4f && (int)selected.GetValue(panel)! == 3,
                "Duplicate shortcut copies the selected node and selects it");
            Frame();

            Check(Frame(ImGuiKey.Delete), "Delete shortcut is consumed so scene objects are not deleted");
            graph = obj.MaterialSettings.CustomShader!;
            Check(graph.Nodes.Select(n => n.Id).SequenceEqual([1, 2]) && graph.Links.SequenceEqual([new ShaderLink(2, 1, 0)]),
                "Delete shortcut removes only the selected node");
            Frame();

            selected.SetValue(panel, 2);
            Frame(ImGuiKey.Delete);
            graph = obj.MaterialSettings.CustomShader!;
            Check(graph.Nodes.Length == 1 && graph.Links.IsEmpty, "Deleting a node removes its links");
            Frame();
            selected.SetValue(panel, 1);
            Check(Frame(ImGuiKey.Delete) && obj.MaterialSettings.CustomShader!.Nodes.Length == 1,
                "Material Output cannot be deleted");
            Frame();

            obj.MaterialSettings.CustomShader = new ShaderGraph
            {
                Enabled = true,
                Nodes = [new(1, ShaderNodeKind.Output, 360, 350), new(2, ShaderNodeKind.Math, 28, 60),
                    new(3, ShaderNodeKind.Value, 250, 60, 0.25f)],
                Links = [new(3, 2, 0), new(2, 1, ShaderGraph.OutputInput("Roughness"))]
            };
            selected.SetValue(panel, 0);
            selection.Clear();
            Frame();
            Check(Frame(ImGuiKey.ModCtrl, ImGuiKey.A), "Select All is available for group clipboard actions");
            Frame();
            Check(Frame(ImGuiKey.ModCtrl, ImGuiKey.C), "Copy shortcut captures the selected node group");
            Frame();
            Check(Frame(ImGuiKey.ModCtrl, ImGuiKey.X), "Cut shortcut removes a selected group");
            graph = obj.MaterialSettings.CustomShader!;
            Check(graph.Nodes.Length == 1 && graph.Nodes[0].Kind == ShaderNodeKind.Output && graph.Links.IsEmpty,
                "Cut removes selected nodes and their external links without deleting the output");
            Frame();
            Check(Frame(ImGuiKey.ModCtrl, ImGuiKey.V), "Paste shortcut restores the copied node group");
            graph = obj.MaterialSettings.CustomShader!;
            Check(graph.Nodes.Length == 3 && graph.Nodes.Any(node => node.Kind == ShaderNodeKind.Output) &&
                  graph.Links.Length == 1 && graph.Links[0].Input == 0,
                "Pasting a node group restores its internal link but not links to uncopied nodes");
            Frame();

            typeof(PropertiesPanel).GetField("_shaderEditorOpen", instance)!.SetValue(panel, false);
            Check(!Frame(ImGuiKey.Delete) && !panel.ShaderEditorHasFocus, "Closed editor leaves Delete to the scene");
            Frame();

            // Every node kind draws on the canvas and in the inspector.
            var kinds = Enum.GetValues<ShaderNodeKind>().Where(kind => !ShaderGraph.IsOutput(kind)).ToArray();
            obj.MaterialSettings.CustomShader = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0),
                    ..kinds.Select((kind, i) => ShaderGraph.CreateNode(i + 2, kind, 260 * (i % 6), 300 * (i / 6)))]
            };
            Equal<string?>(null, obj.MaterialSettings.CustomShader.ValidationError, "A graph with every node kind is valid");
            typeof(PropertiesPanel).GetField("_shaderEditorOpen", instance)!.SetValue(panel, true);
            for (int id = 1; id <= kinds.Length + 1; id++)
            {
                selected.SetValue(panel, id);
                Frame();
            }
            Check(obj.MaterialSettings.CustomShader!.Nodes.Length == kinds.Length + 1, "Drawing every node kind leaves the graph unchanged");
            Frame();

            // The Fog Volume Output and a Path node draw too, and the editor can swap the output kind.
            var fog = ShaderGraphPresets.CreateFogVolume();
            fog = fog with
            {
                Nodes = fog.Nodes.Add(ShaderGraph.CreateNode(4, ShaderNodeKind.Path, 0, 300)),
                Links = fog.Links.Add(new ShaderLink(4, 1, ShaderGraph.FogInput("Path Visibility")))
            };
            Equal<string?>(null, fog.ValidationError, "A fog volume graph with a Path node is valid");
            obj.MaterialSettings.CustomShader = fog;
            for (int id = 1; id <= fog.Nodes.Length; id++)
            {
                selected.SetValue(panel, id);
                Frame();
            }
            Check(ReferenceEquals(fog, obj.MaterialSettings.CustomShader), "Drawing the fog output and Path node leaves the graph unchanged");

            var replaceOutput = typeof(PropertiesPanel).GetMethod("ShaderReplaceOutput", instance)!;
            var surface = (ShaderGraph)replaceOutput.Invoke(panel, [obj, fog, ShaderNodeKind.Output])!;
            Check(ReferenceEquals(surface, obj.MaterialSettings.CustomShader) &&
                  surface.Nodes.Single(node => ShaderGraph.IsOutput(node.Kind)).Kind == ShaderNodeKind.Output &&
                  surface.Nodes.Length == fog.Nodes.Length && surface.Links.All(link => link.Target != 1) &&
                  surface.ValidationError == null && !surface.Program.Volume,
                "Swapping to the material output updates the scene object and drops links into the old output");
            Frame();
            var backToFog = (ShaderGraph)replaceOutput.Invoke(panel, [obj, surface, ShaderNodeKind.FogVolumeOutput])!;
            Check(backToFog.Program.Volume && ReferenceEquals(backToFog, obj.MaterialSettings.CustomShader),
                "Swapping to the fog volume output makes the graph a volume");
            Frame();
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
        }
    }

    private static unsafe void CheckReflectionTracing(GL gl)
    {
        const int width = 32;
        var source = BuiltInShaderCatalog.GetRasterSources(new("simple.vert", "simple.frag"))[1].Source;
        source = source.Replace("void main()", "void sceneMain()", StringComparison.Ordinal) + """

            void main()
            {
                float fade;
                vec3 rgb = sampleReflection(mat4(1.0), vec3(-0.75, 0.0, -0.61), vec3(0, 0, 1),
                    normalize(vec3(1, 0, 1)), vec2(0.99, 0.5), 0.0, false, fade);
                FragColor = vec4(rgb, fade);
            }
            """;
        const string vertex = """
            #version 330 core
            void main() {
                vec2 uv = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
                gl_Position = vec4(uv * 2.0 - 1.0, 0, 1);
            }
            """;
        uint program = ShaderProgramCompiler.CompileFromSource(gl, "reflection trace regression",
            [new(GLEnum.VertexShader, "fullscreen", vertex), new(GLEnum.FragmentShader, "reflection", source)], false, out _);
        Check(program != 0, "Reflection trace test program links");
        uint output = CreateTexture(gl, 1, 1, null);
        uint framebuffer = gl.GenFramebuffer(), vao = gl.GenVertexArray();
        uint depth = gl.GenTexture(), normals = gl.GenTexture();
        byte[] colors = new byte[width * 4];
        var surfaces = new vec4[width];
        for (int x = 0; x < width; x++)
        {
            bool mirror = x is >= 10 and < 14;
            colors[x * 4 + (mirror ? 0 : x is >= 6 and < 10 ? 1 : 2)] = 255;
            surfaces[x] = new vec4(0f, 0.5f, 0.5f, mirror ? 2f : 1f);
        }
        uint color = CreateTexture(gl, width, 1, colors);
        try
        {
            gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
            gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, output, 0);
            gl.Viewport(0, 0, 1, 1);
            gl.UseProgram(program);
            gl.BindVertexArray(vao);
            void Bind(int unit, uint texture, string uniform, bool nearest)
            {
                gl.ActiveTexture(GLEnum.Texture0 + unit);
                gl.BindTexture(GLEnum.Texture2D, texture);
                if (nearest)
                {
                    gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
                    gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
                }
                gl.Uniform1(gl.GetUniformLocation(program, uniform), unit);
            }
            Bind(0, color, "uShaderGraphSceneColor", false);
            Bind(1, normals, "uFogRange", true);
            fixed (vec4* data = surfaces)
                gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba16f, width, 1, 0, GLEnum.Rgba, GLEnum.Float, data);
            Bind(2, depth, "uFogSceneDepth", true);
            float[] identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
            fixed (float* matrix = identity)
                gl.UniformMatrix4(gl.GetUniformLocation(program, "uFogInverseViewProj"), 1, false, matrix);

            byte[] Draw(float mirrorDepth = 0.45f, int steps = 96, float fade = 0f, float thickness = 0.05f, int bounces = 1)
            {
                float[] sceneDepth = Enumerable.Range(0, width)
                    .Select(x => x is >= 10 and < 14 ? mirrorDepth : x is >= 6 and < 10 ? 0.55f : 1f).ToArray();
                fixed (float* data = sceneDepth)
                    gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent24, width, 1, 0, GLEnum.DepthComponent, GLEnum.Float, data);
                gl.Uniform4(gl.GetUniformLocation(program, "uReflectionTraceSettings"), (float)steps, fade, thickness, bounces);
                gl.DrawArrays(GLEnum.Triangles, 0, 3);
                byte[] rgba = new byte[4];
                fixed (byte* data = rgba)
                    gl.ReadPixels(0, 0, 1, 1, GLEnum.Rgba, GLEnum.UnsignedByte, data);
                return rgba;
            }

            byte[] hit = Draw();
            Check(hit[0] == 255 && hit[1] == 0, "A depth hit returns the red mirror instead of the blue fallback");
            Check(Draw(bounces: 2)[1] > 6, "A second bounce reflects the green target in the red mirror");
            Check(Draw(steps: 4)[2] == 255, "A coarse trace can miss the narrow target");
            Check(Draw(fade: 1f)[3] < 235 && hit[3] == 255, "Edge fade reduces the same reflection hit's weight");
            Check(Draw(mirrorDepth: 0.3f)[2] == 255 && Draw(mirrorDepth: 0.3f, thickness: 0.25f)[0] == 255,
                "Trace thickness rejects or accepts the same depth discontinuity");
            Equal(GLEnum.NoError, gl.GetError(), "Reflection tracing GL status");
        }
        finally
        {
            gl.UseProgram(0);
            gl.DeleteProgram(program);
            gl.DeleteVertexArray(vao);
            gl.DeleteFramebuffer(framebuffer);
            foreach (uint texture in new[] { output, depth, normals, color }) gl.DeleteTexture(texture);
            gl.ActiveTexture(GLEnum.Texture0);
        }
    }

    private static unsafe void ShaderGraphGraphics(string? contactSheet)
    {
        Assembly shaderAssembly = typeof(ShaderGraph).Assembly;
        string? vertexResource = shaderAssembly.GetManifestResourceNames()
            .SingleOrDefault(name => name.EndsWith("assets.shaders.simple.vert", StringComparison.Ordinal));
        Check(vertexResource != null, "The application embeds its simple vertex shader");
        using (var stream = shaderAssembly.GetManifestResourceStream(vertexResource!)!)
        using (var reader = new StreamReader(stream))
            Check(reader.ReadToEnd().Contains("evaluateShaderGraphDisplacement(aPos", StringComparison.Ordinal),
                "The application embeds the graph-displacement vertex shader source");
        const int size = 240;
        var glContext = SdlGlContext.TryCreate("Shader graph sphere regression", size, size);
        Check(glContext != null, "OpenGL context");
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1f / 60f;
            using var gl = glContext!.CreateGL();
            CheckReflectionTracing(gl);
            var viewport = new Viewport { Gl = gl, OverlaysEnabled = false };
            viewport.InitFramebuffer(size, size);
            var preview = new Viewport
            {
                Gl = gl, IsPreviewViewport = true, MainViewport = viewport, OverlaysEnabled = false
            };
            preview.InitPreviewViewport(size, size);
            viewport.PropertiesPanel = new PropertiesPanel
            {
                TransparentBackground = true, ShadowsEnabled = false, FogEnabled = false,
                ColorManagementEnabled = false, AntiAliasingEnabled = false, AmbientOcclusionEnabled = false,
                IndirectLightingEnabled = false
            };
            viewport.Camera.Distance = 1.24f;
            using var sphere = new SphereMesh(gl, segments: 72, rings: 48);
            var obj = new SceneObject { ObjectId = Guid.NewGuid().ToString("N"), PivotOffset = vec3.Zero };
            obj.AddMesh(sphere);
            viewport.SceneObjects.Add(obj);
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.AlbedoColor = new vec4(0.35f, 0.63f, 0.25f, 1f);
            var subject = obj;
            byte[] ReadPreview(bool quality = true)
            {
                preview.RenderScenePublic(viewport.Camera, null, size, size, highQuality: quality);
                var pixels = new byte[size * size * 4];
                gl.BindTexture(GLEnum.Texture2D, preview.ColorTexture);
                fixed (byte* data = pixels) gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.UnsignedByte, data);
                Equal(GLEnum.NoError, gl.GetError(), "Graph draw/readback GL status");
                return pixels;
            }
            byte[] Render(ShaderGraph? graph, bool quality = true)
            {
                subject.MaterialSettings.CustomShader = graph;
                subject.ApplyMaterialSettingsToMeshes();
                return ReadPreview(quality);
            }

            var animatedOutput = ShaderGraph.WithInputValue(
                ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 360, 60), "Emission", 1f, 0f, 0f);
            var animatedValue = ShaderGraph.CreateNode(2, ShaderNodeKind.Value, 0, 0) with { A = 0f };
            var animatedGraph = new ShaderGraph
            {
                Enabled = true,
                Nodes = [animatedOutput, animatedValue],
                Links = [new(animatedValue.Id, animatedOutput.Id, ShaderGraph.OutputInput("Emission Strength"))]
            };
            byte[] expectedAnimation = Render(animatedGraph with
            {
                Nodes = animatedGraph.Nodes.Replace(animatedValue, animatedValue with { A = 0.5f })
            });
            var animationPreviousTimeline = Timeline.Instance;
            var animationTimeline = new Timeline { Viewport = viewport };
            typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
                .SetValue(null, animationTimeline);
            try
            {
                obj.MaterialSettings.CustomShader = animatedGraph;
                obj.ApplyMaterialSettingsToMeshes();
                string path = $"shader_graph.{animatedValue.AnimationId}.parameter.0";
                animationTimeline.AddKeyframeForProperty(obj, path, 0);
                obj.MaterialSettings.CustomShader = animatedGraph with
                {
                    Nodes = animatedGraph.Nodes.Replace(animatedValue, animatedValue with { A = 1f })
                };
                obj.ApplyMaterialSettingsToMeshes();
                animationTimeline.AddKeyframeForProperty(obj, path, 10);
                animationTimeline.SetCurrentFrame(5);
                Check(ReadPreview().SequenceEqual(expectedAnimation),
                    "Animated material-node values render the same pixels as their interpolated static graph");
                animationTimeline.OnShaderGraphChanged(obj, null);
            }
            finally
            {
                typeof(Timeline).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!
                    .SetValue(null, animationPreviousTimeline);
            }

            var imageGraph = OwnedImageGraph();
            var knownEmission = WithOutput(WithOutput(WithOutput(new ShaderGraph { Enabled = true }, "Base Color", 0, 0, 0),
                "Emission", 0, 1, 0), "Emission Strength", 128f / 255f);
            Check(Render(imageGraph).SequenceEqual(Render(knownEmission)),
                "Raster graph reads the second pixel's RGB from one owned image and alpha from another, without any albedo texture");

            var presets = Enum.GetValues<ShaderGraphPreset>();
            const int columns = 4, rows = 2;
            Check(presets.Length + 1 <= columns * rows, "Every preset fits on the contact sheet");
            var sheet = new byte[size * columns * size * rows * 4];
            byte[] baseline = Render(null);
            byte[] baselineQuick = Render(null, quality: false);
            var interior = Enumerable.Range(0, size * size).Where(i => baseline[i * 4 + 3] == 255).ToArray();
            Check(interior.Length > 10_000 && interior.All(i =>
                i % size > 12 && i % size < size - 12 && i / size > 12 && i / size < size - 12),
                "The full sphere fits inside its transparent tile");
            void CopyTile(byte[] pixels, int tile)
            {
                for (int y = 0; y < size; y++)
                    Array.Copy(pixels, (size - y - 1) * size * 4, sheet,
                        ((tile / columns * size + y) * size * columns + tile % columns * size) * 4, size * 4);
            }
            CopyTile(baseline, columns * rows - 1);
            int Differing(byte[] a, byte[] b, int threshold) => interior.Count(i => Math.Abs(a[i * 4] - b[i * 4]) +
                Math.Abs(a[i * 4 + 1] - b[i * 4 + 1]) + Math.Abs(a[i * 4 + 2] - b[i * 4 + 2]) >= threshold);
            var rendered = new List<byte[]>();
            foreach (var preset in presets)
            {
                var graph = ShaderGraphPresets.Create(preset);
                Equal<string?>(null, graph.ValidationError, $"{preset} is valid");
                byte[] pixels = Render(graph);
                if (graph.Program.Transmissive)
                    Check(interior.Count(i => pixels[i * 4 + 3] < 200) > interior.Length / 2,
                        $"{preset} is see-through over a transparent background");
                else
                    Check(pixels.Where((_, i) => i % 4 == 3).SequenceEqual(baseline.Where((_, i) => i % 4 == 3)),
                        $"{preset} keeps exact sphere coverage");
                Check(interior.Count(i => Math.Abs(pixels[i * 4] - baseline[i * 4]) +
                    Math.Abs(pixels[i * 4 + 1] - baseline[i * 4 + 1]) +
                    Math.Abs(pixels[i * 4 + 2] - baseline[i * 4 + 2]) >= 20) > interior.Length / 2,
                    $"{preset} changes the rendered surface");
                foreach (var other in rendered)
                    Check(interior.Count(i => Math.Abs(pixels[i * 4] - other[i * 4]) +
                        Math.Abs(pixels[i * 4 + 1] - other[i * 4 + 1]) +
                        Math.Abs(pixels[i * 4 + 2] - other[i * 4 + 2]) >= 16) > interior.Length / 8,
                        $"{preset} renders distinctly from previous presets");
                if (preset == ShaderGraphPreset.Water)
                {
                    Check(interior.Count(i => pixels[i * 4 + 2] > pixels[i * 4] + 20) > interior.Length / 2,
                        "Water is blue");
                    byte[] flat = Render(graph with { Links = graph.Links.RemoveAll(link => link.Target == 1 && link.Input == 4) });
                    Check(interior.Count(i => Math.Abs(flat[i * 4 + 2] - pixels[i * 4 + 2]) > 4) > interior.Length / 20,
                        "Water bump changes lighting without changing geometry");
                }
                if (preset == ShaderGraphPreset.Magma)
                {
                    byte[] noEmission = Render(graph with { Links = graph.Links.RemoveAll(link => link.Target == 1 && link.Input == 3) });
                    Check(interior.Count(i => pixels[i * 4] > noEmission[i * 4] + 20) > interior.Length / 10,
                        "Magma emission brightens the cracks");
                }
                if (preset is ShaderGraphPreset.BrushedSteel or ShaderGraphPreset.Copper)
                {
                    byte[] dielectric = Render(WithOutput(graph, "Metallic", 0));
                    Check(interior.Count(i => Math.Abs(pixels[i * 4] - dielectric[i * 4]) > 12) > interior.Length / 4,
                        $"{preset} Metallic value changes real pixels");
                }
                byte[] quick = Render(graph, quality: false);
                Check(interior.Count(i => (graph.Program.Transmissive || quick[i * 4 + 3] == 255) && !quick.AsSpan(i * 4, 3)
                    .SequenceEqual(baselineQuick.AsSpan(i * 4, 3))) > interior.Length / 2, $"{preset} renders in non-HQ preview");
                CopyTile(pixels, rendered.Count);
                rendered.Add(pixels);
                Check(baseline.SequenceEqual(Render(graph with { Enabled = false })), $"{preset} disable restores the standard material");
            }

            var plain = new ShaderGraph { Enabled = true, Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0)] };
            // Each node kind executes on the GPU, including every output socket.
            foreach (var kind in Enum.GetValues<ShaderNodeKind>().Where(kind => !ShaderGraph.IsOutput(kind)))
            {
                for (int output = 0; output < ShaderGraph.OutputCount(kind); output++)
                {
                    byte[] pixels = Render(plain with
                    {
                        Nodes = plain.Nodes.Add(ShaderGraph.CreateNode(2, kind, 0, 0)),
                        Links = [new(2, 1, 0, output)]
                    });
                    Check(pixels.Where((_, i) => i % 4 == 3).SequenceEqual(baseline.Where((_, i) => i % 4 == 3)),
                        $"{ShaderGraph.Label(kind)} output {output} renders with full coverage");
                }
            }
            var add = ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(ShaderGraph.CreateNode(2, ShaderNodeKind.Math, 0, 0), "A", 0.25f), "B", 0.5f);
            byte[] emissive = Render(WithOutput(plain with { Nodes = plain.Nodes.Add(add), Links = [new(2, 1, ShaderGraph.OutputInput("Emission"))] },
                "Base Color", 0f));
            byte[] unlit = Render(WithOutput(plain, "Base Color", 0f));
            Check(interior.Count(i => emissive[i * 4] > unlit[i * 4] + 60) > interior.Length * 9 / 10,
                "Math Add result drives emission");
            byte[] half = Render(WithOutput(plain, "Alpha", 0.5f));
            Check(interior.Count(i => half[i * 4 + 3] is > 10 and < 245) > interior.Length * 9 / 10,
                "Principled Alpha makes the surface partially transparent");

            // Time animates graphs from the timeline frame; the same frame always renders the same pixels.
            var timelineProperty = typeof(Timeline).GetProperty(nameof(Timeline.Instance))!;
            var previousTimeline = Timeline.Instance;
            try
            {
                var timeline = new Timeline();
                timelineProperty.SetValue(null, timeline);
                timeline.SetFrameRate(20);
                var frameField = typeof(Timeline).GetField("_currentFrame", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var lava = ShaderGraphPresets.Create(ShaderGraphPreset.LavaFlow);
                frameField.SetValue(timeline, 0);
                byte[] start = Render(lava);
                frameField.SetValue(timeline, 60);
                byte[] later = Render(lava);
                Check(Differing(start, later, 20) > interior.Length / 4, "Time node animates Lava Flow across timeline frames");
                Check(later.SequenceEqual(Render(lava)), "Time-driven graphs are reproducible at a frame");
                var frameColor = new ShaderGraph
                {
                    Enabled = true,
                    Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0), ShaderGraph.CreateNode(2, ShaderNodeKind.Time, 0, 0),
                        ShaderGraph.WithInputValue(ShaderGraph.CreateNode(3, ShaderNodeKind.Math, 0, 0) with
                            { Mode = Array.IndexOf(ShaderGraph.MathOperations, "Divide") }, "B", 100f)],
                    Links = [new(2, 3, 0, 1), new(3, 1, ShaderGraph.OutputInput("Emission"))]
                };
                byte[] frame60 = Render(frameColor);
                frameField.SetValue(timeline, 0);
                byte[] frame0 = Render(frameColor);
                Check(interior.Count(i => frame60[i * 4] > frame0[i * 4] + 40) > interior.Length * 9 / 10,
                    "Time Frame output follows the timeline frame");
            }
            finally { timelineProperty.SetValue(null, previousTimeline); }

            // Transmission refracts a checkered backdrop surrounding the scene.
            using var backdropMesh = new SphereMesh(gl, radius: 4f, segments: 48, rings: 32);
            var backdrop = new SceneObject { PivotOffset = vec3.Zero };
            backdrop.AddMesh(backdropMesh);
            backdrop.SetExplicitMaterialSettings();
            backdrop.MaterialSettings.DoubleSided = true;
            var checker = ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(
                ShaderGraph.CreateNode(2, ShaderNodeKind.Checker, 0, 0), "Scale", 6f), 1, 0.9f, 0.1f, 0.1f), 2, 0.1f, 0.2f, 0.9f);
            backdrop.MaterialSettings.CustomShader = new ShaderGraph
            {
                Enabled = true, Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0), checker],
                Links = [new(2, 1, 0), new(2, 1, ShaderGraph.OutputInput("Emission"))]
            };
            backdrop.ApplyMaterialSettingsToMeshes();
            viewport.SceneObjects.Insert(0, backdrop);
            try
            {
                var displacementGraph = WithOutput(plain, "Displacement", 2.5f, 0f, 0f);
                byte[] undisplacedPixels = Render(null);
                byte[] displacedPixels = Render(displacementGraph);
                var vertexShader = (MineImatorSimplyRemade.core.mdl.Shader)typeof(MineImatorSimplyRemade.core.mdl.Mesh)
                    .GetField("_shader", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sphere)!;
                int graphFlagsLocation = gl.GetUniformLocation(vertexShader.ShaderProgram, "uShaderGraphFlags");
                gl.GetUniform(vertexShader.ShaderProgram, graphFlagsLocation, out int graphFlags);
                Check(graphFlags == displacementGraph.Program.Flags,
                    $"Vertex shader receives graph displacement flags ({graphFlags})");
                int graphEnabledLocation = gl.GetUniformLocation(vertexShader.ShaderProgram, "uShaderGraphEnabled");
                gl.GetUniform(vertexShader.ShaderProgram, graphEnabledLocation, out int graphEnabled);
                Check(graphEnabled == 1, $"Vertex shader graph execution is enabled ({graphEnabled})");
                int displacedPixelsChanged = Differing(displacedPixels, undisplacedPixels, 40);
                Check(displacementGraph.Program.Displaced && displacementGraph.ValidationError == null &&
                      displacedPixelsChanged > interior.Length / 8,
                    $"Displacement output changes the rendered geometry ({displacedPixelsChanged} changed pixels)");
                Check(displacedPixels.SequenceEqual(Render(displacementGraph)),
                    "Graph-driven displacement is reproducible between renders");
                Check(undisplacedPixels.SequenceEqual(Render(displacementGraph with { Enabled = false })),
                    "Disabling graph displacement restores the original geometry");

                var clear = WithOutput(WithOutput(WithOutput(WithOutput(WithOutput(plain, "Transmission", 1), "IOR", 1),
                    "Specular", 0), "Roughness", 0.045f), "Base Color", 1);
                viewport.SceneObjects.Remove(obj);
                byte[] behind = Render(null);
                viewport.SceneObjects.Add(obj);
                byte[] passThrough = Render(clear);
                Check(interior.Count(i => passThrough[i * 4 + 3] == 255) == interior.Length,
                    "Transmission over an opaque backdrop stays opaque");
                Check(Differing(passThrough, behind, 40) < interior.Length / 10,
                    "IOR 1 transmission shows the scene behind unchanged");
                byte[] glass = Render(WithOutput(clear, "IOR", 1.5f));
                Check(Differing(glass, passThrough, 40) > interior.Length / 5, "IOR 1.5 refracts the scene behind");
                byte[] tinted = Render(WithOutput(clear, "Base Color", 0f, 1f, 0f));
                Check(interior.Count(i => tinted[i * 4 + 1] >= tinted[i * 4] && tinted[i * 4 + 1] >= tinted[i * 4 + 2]) >
                    interior.Length * 3 / 4, "Base Color tints transmitted light");
                byte[] solid = Render(WithOutput(clear, "Transmission", 0));
                Check(Differing(solid, passThrough, 40) > interior.Length / 2, "Transmission 0 restores an opaque surface");
                byte[] graphReflective = Render(WithOutput(WithOutput(clear, "Transmission", 0), "Reflection", 1));
                Check(Differing(graphReflective, solid, 40) > interior.Length / 10,
                    "Graph reflection samples the scene backdrop and changes pixels");

                obj.MaterialSettings.CustomShader = null;
                obj.MaterialSettings.Reflection = 0f;
                obj.MaterialSettings.Transmission = 0f;
                obj.ApplyMaterialSettingsToMeshes();
                byte[] standard = Render(null);
                obj.MaterialSettings.Reflection = 1f;
                obj.ApplyMaterialSettingsToMeshes();
                byte[] standardReflective = Render(null);
                Check(Differing(standardReflective, standard, 40) > interior.Length / 10,
                    "Base-material reflection samples the scene backdrop");
                var renderSettings = viewport.PropertiesPanel!;
                renderSettings.ReflectionBounces = 2;
                var depthField = typeof(Viewport).GetField("_reflectionDepthTex", BindingFlags.Instance | BindingFlags.NonPublic)!;
                foreach (int divisor in new[] { 1, 2, 4 })
                {
                    renderSettings.ReflectionResolutionDivisor = divisor;
                    Render(null);
                    gl.BindTexture(GLEnum.Texture2D, (uint)depthField.GetValue(preview)!);
                    gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureWidth, out int traceWidth);
                    gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureHeight, out int traceHeight);
                    Equal((size / divisor, size / divisor), (traceWidth, traceHeight), "Preview depth trace buffer matches the selected resolution");
                }
                renderSettings.ReflectionBounces = 1;
                renderSettings.ReflectionResolutionDivisor = 1;
                obj.MaterialSettings.Reflection = 0f;
                obj.MaterialSettings.Transmission = 1f;
                obj.MaterialSettings.Ior = 1f;
                obj.MaterialSettings.Specular = 0f;
                obj.ApplyMaterialSettingsToMeshes();
                byte[] standardRefractive = Render(null);
                Check(Differing(standardRefractive, standard, 40) > interior.Length / 10,
                    "Base-material transmission refracts the scene backdrop");
                obj.MaterialSettings.Transmission = 0f;
                obj.MaterialSettings.Ior = 1.45f;
                obj.MaterialSettings.Specular = 0.5f;
                obj.ApplyMaterialSettingsToMeshes();
            }
            finally
            {
                viewport.SceneObjects.Remove(backdrop);
                if (!viewport.SceneObjects.Contains(obj)) viewport.SceneObjects.Add(obj);
            }
            // Fog volumes are ray marched by the raster renderer: the medium is thicker through the middle of the
            // sphere than near its rim, a camera inside still sees it, and opaque scenery ends the march.
            // A dark medium scatters nothing, so only its emission is visible (lit white fog saturates the readback).
            ShaderGraph Fog(float density, float emission = 0f, bool dark = false)
            {
                var node = ShaderGraph.CreateNode(1, ShaderNodeKind.FogVolumeOutput, 0, 0) with { A = 0f };
                foreach (var (name, value) in new[] { ("Density", density), ("Edge Softness", 0f), ("Emission Strength", emission) })
                    node = ShaderGraph.WithInputValue(node, name, value);
                if (dark) node = ShaderGraph.WithInputValue(node, "Color", 0f, 0f, 0f);
                return new ShaderGraph { Enabled = true, Nodes = [node] };
            }
            int row = size / 2;
            int rim = row * size + Enumerable.Range(0, size).First(x => baseline[(row * size + x) * 4 + 3] == 255) + 3;
            int centerPixel = row * size + size / 2;
            byte[] fog = Render(Fog(0.5f));
            // Every pixel clear of the rim marches; a driver that mishandles the ownership discards loses whole triangles.
            Check(interior.Where(i => Math.Sqrt(Math.Pow(i % size - size / 2, 2) + Math.Pow(i / size - size / 2, 2)) < size * 1f / 3f)
                .All(i => fog[i * 4 + 3] > 0), "No pixel inside the volume loses its fog");
            Check(Enumerable.Range(0, size * size).Where(i => baseline[i * 4 + 3] == 0).All(i => fog[i * 4 + 3] == 0),
                "A fog volume covers exactly the pixels its mesh covers");
            Check(fog[centerPixel * 4 + 3] is > 60 and < 250 && fog[centerPixel * 4 + 3] > fog[rim * 4 + 3] + 40,
                $"Fog is thicker through the middle of the volume than near its rim (centre {fog[centerPixel * 4 + 3]}, rim {fog[rim * 4 + 3]})");
            Check(fog.AsSpan(centerPixel * 4, 3).ToArray().Max() > 8, "Lit fog adds in-scattered light");
            Check(fog.SequenceEqual(Render(Fog(0.5f))), "A fog volume renders identically from frame to frame");
            Check(Render(Fog(1f))[centerPixel * 4 + 3] > fog[centerPixel * 4 + 3] + 20, "Denser fog is more opaque");
            Check(Render(Fog(0f))[centerPixel * 4 + 3] == 0, "Fog without density leaves the pixel transparent");
            Check(baseline.SequenceEqual(Render(Fog(0.5f) with { Enabled = false })),
                "Disabling a fog volume restores the standard material");

            // The graph drives the medium: noise-driven density (with voxel snapping) differs from a flat medium.
            var clouds = ShaderGraphPresets.CreateFogVolume();
            Equal<string?>(null, clouds.ValidationError, "The fog volume preset is valid");
            byte[] cloudy = Render(clouds);
            Check(interior.Count(i => Math.Abs(cloudy[i * 4 + 3] - fog[i * 4 + 3]) > 25) > interior.Length / 10,
                "A noise-driven fog volume graph shapes the rendered medium");
            Check(cloudy.SequenceEqual(Render(clouds)), "A noise-driven fog volume renders identically from frame to frame");

            byte[] dark = Render(Fog(0.5f, dark: true));
            byte[] glow = Render(Fog(0.5f, emission: 4f, dark: true));
            Check(dark[centerPixel * 4] < 4 && glow[centerPixel * 4] > dark[centerPixel * 4] + 100,
                $"Emissive fog glows (dark {dark[centerPixel * 4]}, glowing {glow[centerPixel * 4]})");
            using var coreMesh = new SphereMesh(gl, radius: 0.2f, segments: 32, rings: 24);
            var core = new SceneObject { PivotOffset = vec3.Zero };
            core.AddMesh(coreMesh);
            core.SetExplicitMaterialSettings();
            core.MaterialSettings.AlbedoColor = new vec4(0f, 0f, 0f, 1f);
            core.ApplyMaterialSettingsToMeshes();
            viewport.SceneObjects.Add(core);
            byte[] clippedTile = [], insideTile = [];
            try
            {
                byte[] clipped = clippedTile = Render(Fog(0.5f, emission: 4f, dark: true));
                Check(clipped[centerPixel * 4 + 3] == 255 && clipped[centerPixel * 4] < glow[centerPixel * 4] - 30,
                    $"An opaque object inside a fog volume ends the march in front of it (clipped {clipped[centerPixel * 4]}/{clipped[centerPixel * 4 + 3]}, full {glow[centerPixel * 4]})");
                Check(clipped.AsSpan(centerPixel * 4, 3).ToArray().Max() > 8, "Fog in front of an opaque object still shows");
            }
            finally { viewport.SceneObjects.Remove(core); }

            float previousDistance = viewport.Camera.Distance;
            try
            {
                viewport.Camera.Distance = 0.25f;
                byte[] inside = insideTile = Render(Fog(0.5f));
                Check(Enumerable.Range(0, size * size).Count(i => inside[i * 4 + 3] > 20) > size * size * 95 / 100,
                    "A camera inside a fog volume sees the medium all around it");
            }
            finally { viewport.Camera.Distance = previousDistance; }

            // Ignore Object Scale: a half-size sphere scaled up 2x covers the same world space as a full-size sphere.
            // With the option on it shows the same fog pattern (the graph sees world-sized positions); off, the
            // pattern is stretched with the object. Density here is the object-space X coordinate.
            ShaderGraph PositionFog(bool ignoreScale) => new()
            {
                Enabled = true,
                Nodes =
                [
                    ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(
                        ShaderGraph.CreateNode(1, ShaderNodeKind.FogVolumeOutput, 0, 0) with { A = 0f, Clamp = ignoreScale },
                        "Edge Softness", 0f), "Scattering", 0.25f),
                    ShaderGraph.CreateNode(2, ShaderNodeKind.TextureCoordinate, 0, 0),
                    ShaderGraph.CreateNode(3, ShaderNodeKind.SeparateXyz, 0, 0)
                ],
                Links = [new(2, 3, 0, 3), new(3, 1, ShaderGraph.FogInput("Density"), 0)]
            };
            // Generated coordinates cover the object's bounds. With the option on they grow outward from the bounds'
            // centre as the object scales, which for this centred sphere with unit bounds is the scaled Object
            // position plus 0.5; OffsetFog builds exactly that from nodes as the reference. Both feed a sine wave
            // (ten radians per Generated unit) into the density, so any stretching shows as a shifted wave.
            ShaderNode[] WaveNodes(bool ignoreScale, float offset) =>
            [
                .. PositionFog(ignoreScale).Nodes,
                ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(
                    ShaderGraph.CreateNode(4, ShaderNodeKind.Math, 0, 0) with { Mode = 4 }, "B", 10f), "C", offset),
                ShaderGraph.CreateNode(5, ShaderNodeKind.Math, 0, 0) with { Mode = 29 }
            ];
            ShaderGraph GeneratedFog(bool ignoreScale) => new()
            {
                Enabled = true,
                Nodes = [.. WaveNodes(ignoreScale, 0f)],
                Links = [new(2, 3, 0, 0), new(3, 4, 0), new(4, 5, 0), new(5, 1, ShaderGraph.FogInput("Density"), 0)]
            };
            ShaderGraph OffsetFog() => new()
            {
                Enabled = true,
                Nodes = [.. WaveNodes(true, 5f)],
                Links = [new(2, 3, 0, 3), new(3, 4, 0), new(4, 5, 0), new(5, 1, ShaderGraph.FogInput("Density"), 0)]
            };
            int AlphaDifferences(byte[] a, byte[] b) => interior.Count(i => Math.Abs(a[i * 4 + 3] - b[i * 4 + 3]) > 20);
            Check(PositionFog(true).ValidationError == null && PositionFog(false).ValidationError == null &&
                  GeneratedFog(true).ValidationError == null && OffsetFog().ValidationError == null,
                "The position-driven fog graphs are valid");
            byte[] unscaledOff = Render(PositionFog(false));
            Check(unscaledOff.SequenceEqual(Render(PositionFog(true))),
                "At scale 1 Ignore Object Scale changes nothing");
            Check(Render(GeneratedFog(false)).SequenceEqual(Render(GeneratedFog(true))),
                "At scale 1 Ignore Object Scale leaves Generated coordinates unchanged");
            using var wideMesh = new SphereMesh(gl, radius: 1f, segments: 72, rings: 48);
            var wide = new SceneObject { PivotOffset = vec3.Zero };
            wide.AddMesh(wideMesh);
            wide.SetExplicitMaterialSettings();
            wide.MaterialSettings.AlbedoColor = new vec4(0.35f, 0.63f, 0.25f, 1f);
            float scaledDistance = viewport.Camera.Distance;
            try
            {
                viewport.Camera.Distance = scaledDistance * 2f;
                viewport.SceneObjects.Remove(obj);
                viewport.SceneObjects.Add(wide);
                subject = wide;
                byte[] wideSolid = Render(null);
                byte[] worldSize = Render(PositionFog(false));
                viewport.SceneObjects.Remove(wide);
                viewport.SceneObjects.Add(obj);
                subject = obj;
                obj.SetLocalScale(new vec3(2f));
                byte[] scaledSolid = Render(null);
                byte[] scaledIgnoring = Render(PositionFog(true));
                byte[] scaledStretched = Render(PositionFog(false));
                Check(AlphaDifferences(wideSolid, scaledSolid) < interior.Length / 100 &&
                      interior.Count(i => wideSolid[i * 4 + 3] == 255) > interior.Length * 9 / 10,
                    "The scaled half-size sphere covers the same pixels as the full-size sphere");
                Check(interior.Count(i => worldSize[i * 4 + 3] > 40) > interior.Length / 10 &&
                      interior.Count(i => worldSize[i * 4 + 3] < 10) > interior.Length / 4,
                    "The reference gradient fog is empty on one side and visible on the other");
                Check(AlphaDifferences(worldSize, scaledIgnoring) < interior.Length / 50,
                    $"Ignore Object Scale shows a scaled object's fog exactly like an unscaled one ({AlphaDifferences(worldSize, scaledIgnoring)} of {interior.Length} pixels differ)");
                Check(AlphaDifferences(worldSize, scaledStretched) > interior.Length / 10,
                    $"Without it the fog pattern stretches with the object ({AlphaDifferences(worldSize, scaledStretched)} of {interior.Length} pixels differ)");

                byte[] generatedReference = Render(OffsetFog());
                byte[] generatedIgnoring = Render(GeneratedFog(true));
                byte[] generatedStretched = Render(GeneratedFog(false));
                Check(interior.Count(i => generatedReference[i * 4 + 3] > 40) > interior.Length / 10 &&
                      interior.Count(i => generatedReference[i * 4 + 3] < 10) > interior.Length / 20,
                    "The world-position reference fog has empty and visible bands");
                Check(AlphaDifferences(generatedReference, generatedIgnoring) < interior.Length / 50,
                    $"Ignore Object Scale makes Generated coordinates grow outward from the centre as the object scales ({AlphaDifferences(generatedReference, generatedIgnoring)} of {interior.Length} pixels differ)");
                Check(AlphaDifferences(generatedReference, generatedStretched) > interior.Length / 10,
                    $"Without it Generated coordinates stretch with the object ({AlphaDifferences(generatedReference, generatedStretched)} of {interior.Length} pixels differ)");
            }
            finally
            {
                obj.SetLocalScale(vec3.Ones);
                viewport.Camera.Distance = scaledDistance;
                viewport.SceneObjects.Remove(wide);
                if (!viewport.SceneObjects.Contains(obj)) viewport.SceneObjects.Add(obj);
                subject = obj;
            }
            Equal(GLEnum.NoError, gl.GetError(), "Fog volume draws leave OpenGL error-free");

            if (!string.IsNullOrWhiteSpace(contactSheet))
            {
                new RenderExporter(preview).ExportImageFromRgb(size * columns, size * rows, "png", contactSheet, sheet, rgba: true);
                // Fog renders side by side over a dark blue backdrop (the readback has straight alpha): flat,
                // noise-driven, glowing, around an opaque core, camera inside.
                byte[][] fogTiles = [fog, cloudy, glow, clippedTile, insideTile];
                var fogSheet = new byte[size * fogTiles.Length * size * 4];
                byte[] backdropColor = [30, 50, 80];
                for (int tile = 0; tile < fogTiles.Length; tile++)
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++)
                        {
                            int from = ((size - y - 1) * size + x) * 4;
                            int to = (y * size * fogTiles.Length + tile * size + x) * 4;
                            float cover = fogTiles[tile][from + 3] / 255f;
                            for (int c = 0; c < 3; c++)
                                fogSheet[to + c] = (byte)(fogTiles[tile][from + c] * cover + backdropColor[c] * (1f - cover));
                            fogSheet[to + 3] = 255;
                        }
                new RenderExporter(preview).ExportImageFromRgb(size * fogTiles.Length, size, "png",
                    Path.Combine(Path.GetDirectoryName(contactSheet) ?? "", Path.GetFileNameWithoutExtension(contactSheet) + "-fog.png"),
                    fogSheet, rgba: true);
            }
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
            glContext!.Dispose();
        }
    }
}
