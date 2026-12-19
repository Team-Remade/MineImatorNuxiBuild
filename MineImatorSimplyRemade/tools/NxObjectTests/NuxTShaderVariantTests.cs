using System.Numerics;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl.material;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static void NuxTShaderVariantCpuTests()
    {
        int cases = 0;
        NuxTShaderGraph Compile(ShaderGraph graph) =>
            NuxTShaderGraph.Create(graph, -Vector3.One, new Vector3(2f), 0f, 0f, _ => null) ??
            throw new InvalidOperationException(graph.ValidationError ?? "The test graph must be enabled.");

        void CheckVariant(NuxTScene scene, NuxTShaderVariant expected, string message)
        {
            cases++;
            Check(scene.ComputeVariant == expected, message);
            NuxTScene relit = scene.WithLighting(
                [new NuxTLight(new Vector3(1f, 2f, 3f), -Vector3.UnitY, Vector3.One, 2f, 5f)],
                [new NuxTDirectionalLight(Vector3.UnitY, Vector3.One)], new Vector3(0.2f), new Vector3(0.1f));
            Check(relit.ComputeVariant == expected && relit.TriangleCount == scene.TriangleCount,
                message + " after WithLighting");
            Check(relit.WithLighting([], [], Vector3.Zero, Vector3.Zero).ComputeVariant == expected,
                message + " after clearing lighting again");
        }

        var surfaceGraph = new ShaderGraph
        {
            Enabled = true,
            Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0)]
        };
        ShaderGraph fogGraph = NuxTFogGraph(node => node);
        var basicMaterial = new NuxTMaterial(Vector3.One, Vector3.Zero);
        NuxTMaterial surfaceMaterial = basicMaterial with { ShaderGraph = Compile(surfaceGraph) };
        NuxTMaterial fogMaterial = basicMaterial with { ShaderGraph = Compile(fogGraph) };
        Check(surfaceMaterial.ShaderGraph is { IsVolume: false } && fogMaterial.IsFogVolume,
            "Variant fixtures contain a surface graph and a fog volume");

        NuxTTriangle basicTriangle = NuxTTriangleAtZ(0f, basicMaterial);
        NuxTTriangle surfaceTriangle = basicTriangle with { Material = surfaceMaterial };
        NuxTTriangle fogTriangle = basicTriangle with { Material = fogMaterial };

        CheckVariant(new NuxTScene([], Vector3.One), NuxTShaderVariant.Basic, "An empty scene uses Basic");
        CheckVariant(NuxTScene.CreateInstances([], Vector3.Zero), NuxTShaderVariant.Basic,
            "An empty instanced scene uses Basic");
        CheckVariant(new NuxTScene([basicTriangle], Vector3.Zero), NuxTShaderVariant.Basic,
            "A standard material uses Basic");
        CheckVariant(new NuxTScene([surfaceTriangle], Vector3.Zero), NuxTShaderVariant.SurfaceGraphs,
            "A surface shader graph uses SurfaceGraphs");
        CheckVariant(new NuxTScene([fogTriangle], Vector3.Zero), NuxTShaderVariant.Volumes,
            "A fog material uses Volumes");
        CheckVariant(new NuxTScene([basicTriangle, surfaceTriangle, basicTriangle], Vector3.Zero),
            NuxTShaderVariant.SurfaceGraphs, "Mixed standard and surface graph materials use SurfaceGraphs");
        CheckVariant(new NuxTScene([fogTriangle, surfaceTriangle, basicTriangle], Vector3.Zero),
            NuxTShaderVariant.Volumes, "Fog wins over mixed materials regardless of triangle order");

        (NuxTTriangle[] Triangles, NuxTShaderVariant Variant)[] geometries =
        [
            ([basicTriangle], NuxTShaderVariant.Basic),
            ([basicTriangle, surfaceTriangle, basicTriangle], NuxTShaderVariant.SurfaceGraphs),
            ([surfaceTriangle, fogTriangle, basicTriangle], NuxTShaderVariant.Volumes)
        ];
        (NuxTMaterial Material, NuxTShaderVariant Variant)[] overrides =
        [
            (basicMaterial, NuxTShaderVariant.Basic),
            (surfaceMaterial, NuxTShaderVariant.SurfaceGraphs),
            (fogMaterial, NuxTShaderVariant.Volumes)
        ];
        Matrix4x4 translated = Matrix4x4.CreateTranslation(3f, 0f, 0f);
        foreach (var geometry in geometries)
        {
            foreach (var materialOverride in overrides)
            {
                var scene = NuxTScene.CreateInstances(
                [
                    new NuxTSceneInstance(geometry.Triangles, Matrix4x4.Identity,
                        MaterialOverride: materialOverride.Material),
                    new NuxTSceneInstance(geometry.Triangles, translated,
                        MaterialOverride: materialOverride.Material)
                ], Vector3.Zero);
                Check(scene.TriangleCount == geometry.Triangles.Length * 2,
                    "Both shared-geometry instances remain in the effective scene");
                CheckVariant(scene, materialOverride.Variant,
                    $"Overrides replace every shared {geometry.Variant} base material with {materialOverride.Variant}");
            }

            var partlyOverridden = NuxTScene.CreateInstances(
            [
                new NuxTSceneInstance(geometry.Triangles, Matrix4x4.Identity, MaterialOverride: basicMaterial),
                new NuxTSceneInstance(geometry.Triangles, translated)
            ], Vector3.Zero);
            CheckVariant(partlyOverridden, geometry.Variant,
                $"One unoverridden shared instance retains {geometry.Variant} base capability");
        }

        var mixedInstances = NuxTScene.CreateInstances(
        [
            new NuxTSceneInstance([fogTriangle], Matrix4x4.Identity, MaterialOverride: basicMaterial),
            new NuxTSceneInstance([surfaceTriangle], translated),
            new NuxTSceneInstance([basicTriangle], Matrix4x4.Identity)
        ], Vector3.Zero);
        CheckVariant(mixedInstances, NuxTShaderVariant.SurfaceGraphs,
            "Distinct geometries combine effective materials without a hidden fog base");

        object sharedKey = new();
        CheckVariant(NuxTScene.CreateInstances(
        [
            new NuxTSceneInstance([basicTriangle], Matrix4x4.Identity, sharedKey),
            new NuxTSceneInstance([fogTriangle], translated, sharedKey)
        ], Vector3.Zero), NuxTShaderVariant.Basic,
            "An explicit geometry key uses the first retained geometry, not later unused triangle arrays");
        CheckVariant(NuxTScene.CreateInstances(
        [
            new NuxTSceneInstance([fogTriangle], Matrix4x4.Identity, sharedKey),
            new NuxTSceneInstance([basicTriangle], translated, sharedKey)
        ], Vector3.Zero), NuxTShaderVariant.Volumes,
            "An explicit geometry key retains the effective fog geometry for later instances");
        CheckVariant(NuxTScene.CreateInstances(
        [
            new NuxTSceneInstance([fogTriangle], Matrix4x4.Identity, sharedKey, basicMaterial),
            new NuxTSceneInstance([basicTriangle], translated, sharedKey, surfaceMaterial)
        ], Vector3.Zero), NuxTShaderVariant.SurfaceGraphs,
            "Different overrides on explicitly shared fog geometry hide all base fog materials");

        NuxTTriangle degenerateFog = fogTriangle with { B = fogTriangle.A };
        NuxTTriangle nonFiniteFog = fogTriangle with { C = new Vector3(float.NaN, 0f, 0f) };
        NuxTTriangle degenerateSurface = surfaceTriangle with { C = surfaceTriangle.B };
        var filtered = new NuxTScene([degenerateFog, basicTriangle, nonFiniteFog, degenerateSurface], Vector3.Zero);
        Check(filtered.TriangleCount == 1, "Invalid triangles are discarded before variant classification");
        CheckVariant(filtered, NuxTShaderVariant.Basic, "Discarded graph and fog triangles do not raise capability");
        CheckVariant(new NuxTScene([surfaceTriangle, degenerateFog, nonFiniteFog], Vector3.Zero),
            NuxTShaderVariant.SurfaceGraphs, "Discarded fog does not raise an effective surface graph scene to Volumes");
        CheckVariant(new NuxTScene([degenerateFog, nonFiniteFog, degenerateSurface], Vector3.Zero),
            NuxTShaderVariant.Basic, "A scene containing only invalid triangles uses Basic");
        CheckVariant(NuxTScene.CreateInstances(
            [new NuxTSceneInstance([degenerateSurface], Matrix4x4.Identity, MaterialOverride: fogMaterial)],
            Vector3.Zero), NuxTShaderVariant.Basic, "An override on discarded geometry does not add fog capability");

        Matrix4x4 invalidTransform = Matrix4x4.Identity;
        invalidTransform.M41 = float.PositiveInfinity;
        var discardedInstances = NuxTScene.CreateInstances(
        [
            new NuxTSceneInstance([], Matrix4x4.Identity, MaterialOverride: fogMaterial),
            new NuxTSceneInstance(null!, Matrix4x4.Identity, MaterialOverride: fogMaterial),
            new NuxTSceneInstance([fogTriangle], invalidTransform, sharedKey),
            new NuxTSceneInstance([degenerateFog], Matrix4x4.Identity, sharedKey),
            new NuxTSceneInstance([basicTriangle], Matrix4x4.Identity, sharedKey),
            new NuxTSceneInstance([basicTriangle], invalidTransform, MaterialOverride: fogMaterial)
        ], Vector3.Zero);
        Check(discardedInstances.TriangleCount == 1, "Empty, null, invalid-transform and invalid-geometry instances are discarded");
        CheckVariant(discardedInstances, NuxTShaderVariant.Basic,
            "Discarded instances neither add capabilities nor claim a shared geometry key");

        Matrix4x4 flattenZ = Matrix4x4.CreateScale(1f, 1f, 0f);
        CheckVariant(NuxTScene.CreateInstances([new NuxTSceneInstance([fogTriangle], flattenZ)], Vector3.Zero),
            NuxTShaderVariant.Volumes, "A singular transform that preserves triangle area retains fog capability");
        CheckVariant(NuxTScene.CreateInstances(
            [new NuxTSceneInstance([fogTriangle], flattenZ, MaterialOverride: surfaceMaterial)], Vector3.Zero),
            NuxTShaderVariant.SurfaceGraphs, "Singular-transform fallback geometry respects material overrides");
        NuxTTriangle uprightFog = fogTriangle with { A = Vector3.Zero, B = Vector3.UnitY, C = Vector3.UnitZ };
        var partlyCollapsed = NuxTScene.CreateInstances(
            [new NuxTSceneInstance([basicTriangle, uprightFog], flattenZ)], Vector3.Zero);
        Check(partlyCollapsed.TriangleCount == 2, "Classification does not change stored singular-transform geometry");
        CheckVariant(partlyCollapsed, NuxTShaderVariant.Basic,
            "A fog triangle collapsed by the singular-transform fallback adds no capability");
        CheckVariant(NuxTScene.CreateInstances(
            [new NuxTSceneInstance([fogTriangle], Matrix4x4.CreateScale(0f), MaterialOverride: fogMaterial)],
            Vector3.Zero), NuxTShaderVariant.Basic, "An override cannot add capability to fully collapsed geometry");

        NuxTMaterial disabledGraph = basicMaterial with
        {
            ShaderGraph = NuxTShaderGraph.Create(fogGraph with { Enabled = false }, Vector3.Zero, Vector3.One,
                0f, 0f, _ => null)
        };
        CheckVariant(new NuxTScene([basicTriangle with { Material = disabledGraph }], Vector3.Zero),
            NuxTShaderVariant.Basic, "A disabled graph omitted from the effective material uses Basic");

        NuxTTriangle[] mutableTriangles = [surfaceTriangle];
        var capturedGeometry = NuxTScene.CreateInstances(
            [new NuxTSceneInstance(mutableTriangles, Matrix4x4.Identity)], Vector3.Zero);
        mutableTriangles[0] = fogTriangle;
        CheckVariant(capturedGeometry, NuxTShaderVariant.SurfaceGraphs,
            "A captured scene and its lighting clones retain their one-time geometry classification");
        CheckVariant(NuxTScene.CreateInstances([new NuxTSceneInstance(mutableTriangles, Matrix4x4.Identity)], Vector3.Zero),
            NuxTShaderVariant.Volumes, "A new scene independently classifies changed input geometry");

        NuxTSceneInstance[] mutableInstances =
            [new NuxTSceneInstance([fogTriangle], Matrix4x4.Identity, MaterialOverride: basicMaterial)];
        var capturedOverrides = NuxTScene.CreateInstances(mutableInstances, Vector3.Zero);
        mutableInstances[0] = mutableInstances[0] with { MaterialOverride = fogMaterial };
        CheckVariant(capturedOverrides, NuxTShaderVariant.Basic,
            "A captured scene and its lighting clones retain their one-time override classification");
        CheckVariant(NuxTScene.CreateInstances(mutableInstances, Vector3.Zero), NuxTShaderVariant.Volumes,
            "A new scene independently classifies changed instance overrides");
        Console.WriteLine($"INFO NuxT scene variant classification: {cases} cases plus relighting clones passed.");
    }

    private static unsafe void NuxTShaderVariantGraphics(GL gl)
    {
        const int size = 8;
        var camera = new NuxTCamera(new Vector3(0f, 0f, 1f), -Vector3.UnitZ, Vector3.UnitY, 0.3f);
        var settings = new NuxTSettings(Samples: 4, MaxBounces: 1, Seed: 43);
        var material = new NuxTMaterial(new Vector3(0.65f, 0.3f, 0.15f), new Vector3(0.02f));
        var surfaceGraph = new ShaderGraph
        {
            Enabled = true,
            Nodes = [ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0)]
        };
        NuxTShaderGraph Compile(ShaderGraph graph) =>
            NuxTShaderGraph.Create(graph, -Vector3.One, new Vector3(2f), 0f, 0f, _ => null) ??
            throw new InvalidOperationException("Variant parity requires a valid enabled graph.");
        NuxTMaterial graphMaterial = material with { ShaderGraph = Compile(surfaceGraph) };
        NuxTMaterial fogMaterial = material with { ShaderGraph = Compile(NuxTFogGraph(node => node)) };
        NuxTTriangle basicTriangle = NuxTTriangleAtZ(0f, material);
        NuxTTriangle surfaceTriangle = basicTriangle with { Material = graphMaterial };
        NuxTTriangle fogTriangle = basicTriangle with
        {
            A = basicTriangle.A + new Vector3(10_000f, 10_000f, 0f),
            B = basicTriangle.B + new Vector3(10_000f, 10_000f, 0f),
            C = basicTriangle.C + new Vector3(10_000f, 10_000f, 0f),
            Material = fogMaterial
        };
        NuxTScene Scene(NuxTTriangle triangle, bool full) => new(
            full ? [triangle, fogTriangle] : [triangle], new Vector3(0.1f),
            [new NuxTLight(new Vector3(0f, 0f, 1.5f), -Vector3.UnitZ, Vector3.One, 2f, 5f)],
            [new NuxTDirectionalLight(Vector3.UnitZ, new Vector3(0.4f))], new Vector3(0.05f));
        NuxTScene basicScene = Scene(basicTriangle, false);
        NuxTScene surfaceScene = Scene(surfaceTriangle, false);
        using var renderer = new NuxTComputeRenderer(gl);
        int cases = 0;
        byte[] Render(NuxTScene scene)
        {
            Check(renderer.Render(scene, camera, size, size, settings, completeImmediately: true) &&
                  renderer.CompletedSamples == settings.Samples, "A variant change resets and completes accumulation");
            byte[] pixels = new byte[size * size * 4];
            gl.BindTexture(GLEnum.Texture2D, renderer.OutputTexture);
            fixed (byte* data = pixels)
                gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.UnsignedByte, data);
            Check(gl.GetError() == GLEnum.NoError, "Variant dispatch and readback remain OpenGL error-free");
            cases++;
            return pixels;
        }

        byte[] basic = Render(basicScene);
        uint basicProgram = GetNuxTComputeProgram(renderer);
        byte[] surface = Render(surfaceScene);
        uint surfaceProgram = GetNuxTComputeProgram(renderer);
        Check(basicProgram != surfaceProgram, "Adding a surface graph selects a different compute program");
        byte[] basicReference = Render(Scene(basicTriangle, true));
        uint volumeProgram = GetNuxTComputeProgram(renderer);
        Check(volumeProgram != basicProgram && volumeProgram != surfaceProgram,
            "Adding fog selects the full compute program");
        byte[] surfaceReference = Render(Scene(surfaceTriangle, true));
        Equal(volumeProgram, GetNuxTComputeProgram(renderer), "Mixed surface graphs and fog retain the full program");
        for (int i = 0; i < basic.Length; i++)
        {
            Check(Math.Abs(basic[i] - basicReference[i]) <= 1,
                "Basic variant pixels match the full shader with the same visible scene");
            Check(Math.Abs(surface[i] - surfaceReference[i]) <= 1,
                "Surface graph variant pixels match the full shader with the same visible scene");
        }
        Check(Render(surfaceScene).SequenceEqual(surface), "Removing fog exactly restores surface graph pixels");
        Equal(surfaceProgram, GetNuxTComputeProgram(renderer), "Removing fog reuses the smaller shared graph program");
        Check(Render(basicScene).SequenceEqual(basic), "Removing graphs exactly restores basic pixels");
        Equal(basicProgram, GetNuxTComputeProgram(renderer), "Removing graphs reuses the smallest shared program");
        Console.WriteLine($"INFO NuxT GPU variant transitions and full-shader pixel parity: {cases} cases passed.");
    }
}