using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using PanelViewport = MineImatorSimplyRemade.core.ui.Panels.Viewport;
using PropertiesPanel = MineImatorSimplyRemade.core.ui.Panels.PropertiesPanel;

internal static partial class Program
{
    /// <summary>
    /// Custom shader graphs, screen-space reflection/refraction and raster fog volumes drawn by the native scene must
    /// match the production OpenGL viewport instead of switching the frame to OpenGL.
    /// </summary>
    private static List<string> VeldridMaterialParity(VeldridSceneRenderer renderer, VeldridPostHarness harness, GlPostOracle oracle)
    {
        const uint width = 96, height = 72;
        var panel = new PropertiesPanel
        {
            TransparentBackground = false, UseSky = false, FogEnabled = false, ShadowsEnabled = false,
            AntiAliasingEnabled = false, IndirectLightingEnabled = false, AmbientOcclusionEnabled = false,
            ColorManagementEnabled = false
        };
        float[] backdropColor = [0.25f, 0.27f, 0.3f, 1f];
        backdropColor.CopyTo(panel.BackgroundColor, 0);
        var viewport = new PanelViewport { Gl = oracle.Gl, PropertiesPanel = panel, OverlaysEnabled = false, UseNuxTRenderer = false };
        viewport.InitFramebuffer(width, height);
        viewport.ToggleHighQualityPreview();
        var preview = new PanelViewport { Gl = oracle.Gl, MainViewport = viewport, IsPreviewViewport = true, OverlaysEnabled = false };
        preview.InitPreviewViewport(width, height);
        using var floorMesh = new PlaneMesh(oracle.Gl, 6, 6, PlaneOrientation.XZ);
        using var redMesh = new CubeMesh(oracle.Gl);
        using var blueMesh = new CubeMesh(oracle.Gl);
        using var subjectMesh = new SphereMesh(oracle.Gl, segments: 40, rings: 28);
        using var fogMesh = new CubeMesh(oracle.Gl);
        SceneObject Add(Mesh mesh, vec3 position, vec4 color)
        {
            var obj = new SceneObject { PivotOffset = vec3.Zero, CastShadow = false };
            obj.AddMesh(mesh);
            obj.SetLocalPosition(position);
            obj.SetExplicitMaterialSettings();
            obj.MaterialSettings.AlbedoColor = color;
            obj.ApplyMaterialSettingsToMeshes();
            viewport.SceneObjects.Add(obj);
            return obj;
        }
        var floor = Add(floorMesh, new vec3(0, -0.5f, 0), new vec4(0.55f, 0.55f, 0.5f, 1f));
        floor.MaterialSettings.DoubleSided = true;
        floor.ApplyMaterialSettingsToMeshes();
        Add(redMesh, new vec3(0.85f, 0f, -1.3f), new vec4(0.85f, 0.15f, 0.1f, 1f));
        Add(blueMesh, new vec3(-0.85f, 0f, -1.3f), new vec4(0.1f, 0.25f, 0.9f, 1f));
        var subject = Add(subjectMesh, vec3.Zero, new vec4(0.35f, 0.63f, 0.25f, 1f));
        var camera = new Camera { Target = new vec3(0, -0.1f, 0), Pitch = 0.3f, Yaw = 0.15f, Distance = 3.1f };
        var sceneCamera = new CameraSceneObject { Near = 0.1f, Far = 30f, Fov = 50f };
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        uint target = (uint)typeof(PanelViewport).GetField("_colorTex", flags)!.GetValue(viewport)!;
        var failures = new List<string>();
        void Require(bool condition, string message)
        {
            if (!condition) failures.Add(message);
        }
        void RequireChanged(byte[] before, byte[] after, int tolerance, int minimum, string message)
        {
            int changed = ComparePixels(before, after, tolerance).Outliers;
            Console.WriteLine($"    {message}: {changed} pixels differ by more than {tolerance}");
            Require(changed > minimum, $"{message}: only {changed} pixels differ by more than {tolerance} (need > {minimum})");
        }
        void Apply(SceneObject obj, ShaderGraph? graph)
        {
            obj.MaterialSettings.CustomShader = graph;
            obj.ApplyMaterialSettingsToMeshes();
        }
        byte[] lastExpected = [];
        byte[] Compare(string label, int tolerance = 4, double outlierFraction = 0.01, double meanLimit = 1.0)
        {
            preview.RenderScenePublic(camera, sceneCamera, width, height, highQuality: true);
            var expected = lastExpected = oracle.Read(preview.ColorTexture, width, height);
            Require(viewport.NativeMaterialsReady(renderer, wait: true), $"{label}: native material variants compiled");
            viewport.RenderVeldridScene(renderer, harness.Processor, camera, sceneCamera, width, height,
                System.Numerics.Vector2.Zero, new System.Numerics.Vector2(width, height));
            var actual = oracle.Read(target, width, height);
            var (max, mean, _, outliers) = ComparePixels(expected, actual, tolerance);
            if (outliers > width * height * outlierFraction || mean >= meanLimit)
            {
                int p = Enumerable.Range(0, actual.Length).First(i => Math.Abs(actual[i] - expected[i]) == max) & ~3;
                Console.WriteLine($"    pixel ({p / 4 % width}, {p / 4 / width}): GL {string.Join(',', expected[p..(p + 4)])}, native {string.Join(',', actual[p..(p + 4)])}");
            }
            Require(outliers <= width * height * outlierFraction && mean < meanLimit,
                $"{label}: {outliers} pixels differ from OpenGL by more than {tolerance}, max {max}, mean {mean:F3}");
            Console.WriteLine($"  {label}: max {max}, mean {mean:F3}, {outliers} outliers");
            return actual;
        }
        try
        {
            var plainScene = Compare("Standard materials before any graph");
            int variants = renderer.MaterialVariants;
            Apply(subject, ShaderGraphPresets.Create(ShaderGraphPreset.Magma));
            var magma = Compare("Magma surface graph");
            Require(renderer.MaterialVariants > variants, "A graph material compiles a graph-capable native variant");
            RequireChanged(plainScene, magma, 8, 200, "The graph changes the native surface");
            Apply(subject, OwnedImageGraph());
            Compare("Graph-owned image packing");
            var plain = new ShaderGraph { Enabled = true, Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0)] };
            Apply(subject, WithOutput(plain, "Displacement", 0.2f, 0f, 0f));
            var displaced = Compare("Per-vertex graph displacement");
            Apply(subject, plain);
            RequireChanged(Compare("Plain graph"), displaced, 8, 50, "Displacement moves native geometry");

            var glass = WithOutput(WithOutput(WithOutput(WithOutput(WithOutput(plain, "Transmission", 1), "IOR", 1.5f),
                "Specular", 0), "Roughness", 0.045f), "Base Color", 1);
            Apply(subject, glass);
            var refracted = Compare("Graph IOR refraction of the scene behind", 6, 0.02, 1.5);
            Apply(subject, WithOutput(glass, "IOR", 1f));
            var throughGlass = Compare("IOR 1 graph transmission", 6, 0.02, 1.5);
            RequireChanged(refracted, throughGlass, 30, 50, "Native refraction bends the scene behind");
            Apply(subject, WithOutput(WithOutput(glass, "Transmission", 0), "Reflection", 1));
            Compare("Graph screen-space reflection", 6, 0.02, 1.5);

            Apply(subject, null);
            // Reflection weight includes Fresnel; a high IOR and full specular give a strong head-on reflectance.
            foreach (var mirrorObject in new[] { subject, floor })
            {
                mirrorObject.MaterialSettings.Reflection = mirrorObject == subject ? 1f : 0.8f;
                mirrorObject.MaterialSettings.Ior = 4f;
                mirrorObject.MaterialSettings.Specular = 1f;
                mirrorObject.MaterialSettings.Roughness = 0.1f;
                mirrorObject.ApplyMaterialSettingsToMeshes();
            }
            var mirror = Compare("Base-material reflections", 6, 0.02, 1.5);
            RequireChanged(plainScene, mirror, 30, 100, "Reflective surfaces show the scene");
            foreach (var mirrorObject in new[] { subject, floor })
            {
                mirrorObject.MaterialSettings.Reflection = 0f;
                mirrorObject.MaterialSettings.Ior = 1.45f;
                mirrorObject.MaterialSettings.Specular = 0.5f;
                mirrorObject.MaterialSettings.Roughness = 0.5f;
            }
            subject.MaterialSettings.Transmission = 1f;
            subject.MaterialSettings.Ior = 1.33f;
            subject.ApplyMaterialSettingsToMeshes();
            floor.ApplyMaterialSettingsToMeshes();
            Compare("Base-material transmission", 6, 0.02, 1.5);
            subject.MaterialSettings.Transmission = 0f;
            subject.MaterialSettings.Ior = 1.45f;
            subject.ApplyMaterialSettingsToMeshes();

            using var waterMesh = new PlaneMesh(oracle.Gl, 5, 5, PlaneOrientation.XZ)
                { MinecraftTextureKey = "water_still", WaterAffectedByWind = false, DoubleSided = true, IsTranslucent = true };
            var water = new SceneObject { PivotOffset = vec3.Zero, CastShadow = false };
            water.AddMesh(waterMesh);
            water.SetLocalPosition(new vec3(0, -0.2f, 0.4f));
            viewport.SceneObjects.Add(water);
            panel.WaterReflections = true;
            Compare("Default water reflections", 8, 0.03, 2.0);
            Require(waterMesh.UsesDefaultWaterMaterial, "The water plane uses the default water material");
            panel.WaterMimicRtx = true;
            Compare("Mimic-RTX water refraction and reflection", 8, 0.03, 2.0);
            panel.WaterMimicRtx = false;
            viewport.SceneObjects.Remove(water);

            var fog = Add(fogMesh, new vec3(0, 0, 0.8f), vec4.Ones);
            fog.SetLocalScale(new vec3(1.6f, 1f, 0.8f));
            Apply(fog, ShaderGraphPresets.CreateFogVolume());
            var cloudy = Compare("Noise-driven fog volume over the scene", 6, 0.02, 1.5);
            RequireChanged(plainScene, cloudy, 10, 200, "The native fog volume covers the scene");
            var dense = new ShaderGraph
            {
                Enabled = true,
                Nodes = [ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(ShaderGraph.WithInputValue(
                    ShaderGraph.CreateNode(1, ShaderNodeKind.FogVolumeOutput, 0, 0) with { A = 0f },
                    "Density", 0.6f), "Edge Softness", 0f), "Extinction Color", 0.2f, 0.9f, 0.4f)]
            };
            Apply(fog, dense);
            Compare("Coloured extinction through a constant medium", 6, 0.02, 1.5);
            fog.SetLocalScale(new vec3(12f));
            fog.SetLocalPosition(vec3.Zero);
            Compare("Camera inside a fog volume", 6, 0.02, 1.5);
            viewport.SceneObjects.Remove(fog);

            // Facing coloured mirrors seen from inside a corridor: grazing first reflections reach the opposite wall,
            // whose snapshot normal and reflectivity drive the second bounce.
            viewport.SceneObjects.Remove(subject);
            using var leftWallMesh = new CubeMesh(oracle.Gl);
            using var rightWallMesh = new CubeMesh(oracle.Gl);
            foreach (var (wallMesh, x, color) in new[]
                     { (leftWallMesh, -0.65f, new vec4(0.2f, 0.7f, 0.25f, 1f)), (rightWallMesh, 0.65f, new vec4(0.75f, 0.2f, 0.7f, 1f)) })
            {
                var wall = Add(wallMesh, new vec3(x, 0.5f, -0.1f), color);
                wall.SetLocalScale(new vec3(0.1f, 2f, 7f));
                wall.MaterialSettings.Reflection = 1f;
                wall.MaterialSettings.Ior = 4f;
                wall.MaterialSettings.Specular = 1f;
                wall.MaterialSettings.Roughness = 0.1f;
                wall.ApplyMaterialSettingsToMeshes();
            }
            foreach (var (end, x) in new[] { (redMesh, 0.3f), (blueMesh, -0.3f) })
            {
                var endWall = viewport.SceneObjects.First(o => o.Visuals.Contains(end));
                endWall.SetLocalPosition(new vec3(x, 0.5f, -3f));
                endWall.SetLocalScale(new vec3(0.6f, 2f, 0.2f));
            }
            camera.Target = new vec3(0, 0.1f, -1f);
            camera.Yaw = 0f;
            camera.Pitch = 0.08f;
            camera.Distance = 3.5f;
            var corridor = Compare("Facing mirrors, one bounce", 6, 0.02, 1.5);
            var glCorridor = lastExpected;
            panel.ReflectionBounces = 2;
            var bounced = Compare("Facing mirrors, two bounces", 6, 0.02, 1.5);
            // The secondary reflectance uses a fixed dielectric Fresnel, so a second bounce changes only some pixels.
            // Every pixel it visibly changes in OpenGL must change natively too.
            int glBounce = 0, nativeBounce = 0;
            for (int i = 0; i < corridor.Length; i += 4)
            {
                if (Enumerable.Range(i, 3).All(c => Math.Abs(lastExpected[c] - glCorridor[c]) <= 3)) continue;
                glBounce++;
                if (Enumerable.Range(i, 3).Any(c => Math.Abs(bounced[c] - corridor[c]) > 1)) nativeBounce++;
            }
            Console.WriteLine($"    Second bounce: {glBounce} OpenGL pixels change, {nativeBounce} of them change natively");
            Require(glBounce >= 20 && nativeBounce >= glBounce * 0.9,
                $"A second bounce reads the native normal snapshot: {nativeBounce} of {glBounce} OpenGL-changed pixels change");
            // Reduced-resolution traces resolve grazing hits on different depth texels than OpenGL, so these only check that
            // the half-resolution snapshot path broadly agrees.
            panel.ReflectionResolutionDivisor = 2;
            panel.ReflectionBounces = 1;
            Compare("One reflection bounce at half resolution", 8, 0.15, 3.0);
            panel.ReflectionBounces = 2;
            Compare("Two reflection bounces at half resolution", 8, 0.15, 3.0);
            panel.ReflectionBounces = 1;
            panel.ReflectionResolutionDivisor = 1;
            return failures;
        }
        finally
        {
            preview.DisposeFramebufferResources();
            viewport.DisposeFramebufferResources();
        }
    }
}
