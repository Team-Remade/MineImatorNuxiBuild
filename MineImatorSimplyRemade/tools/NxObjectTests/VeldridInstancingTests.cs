using System.Reflection;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal static partial class Program
{
    private static void VeldridInstancingParity(VeldridSceneRenderer renderer, VeldridPostHarness harness,
        GlPostOracle oracle)
    {
        const uint width = 96, height = 64;
        var viewport = oracle.Viewport;
        bool previousInstancing = Mesh.InstancingEnabled;
        bool previousReorder = Mesh.InstancingReorder;
        bool previousGeometryBatching = Mesh.GeometryBatchingEnabled;
        var camera = new Camera { Target = vec3.Zero, Pitch = 0.15f, Yaw = 0f, Distance = 4f };
        var sceneCamera = new CameraSceneObject { Near = 0.1f, Far = 30f, Fov = 48f };
        using var cubeA = new CubeMesh(oracle.Gl) { Unlit = true, DoubleSided = true, Albedo = new vec3(0.9f, 0.2f, 0.15f) };
        using var cubeB = new CubeMesh(oracle.Gl) { Unlit = true, DoubleSided = true, Albedo = new vec3(0.9f, 0.2f, 0.15f) };
        using var differentMaterialCube = new CubeMesh(oracle.Gl) { Unlit = true, DoubleSided = true, Albedo = new vec3(0.15f, 0.25f, 0.95f) };
        using var triangleA = InstancingTriangle(oracle.Gl, new vec3(0.15f, 0.75f, 0.35f));
        using var triangleB = InstancingTriangle(oracle.Gl, new vec3(0.15f, 0.75f, 0.35f));
        var cubeLeft = new SceneObject { Position = new vec3(-0.55f, 0f, 0f) };
        var cubeRight = new SceneObject { Position = new vec3(0.55f, 0f, 0f) };
        var differentMaterial = new SceneObject { Position = new vec3(-0.55f, 0f, 0f) };
        var triangleLeft = new SceneObject { Position = new vec3(-0.55f, 0f, -0.6f) };
        var triangleRight = new SceneObject { Position = new vec3(0.55f, 0f, -0.6f) };
        cubeLeft.Rotation = new vec3(0.08f, 0.13f, -0.06f);
        cubeRight.Rotation = new vec3(-0.15f, 0.18f, 0.05f);
        triangleLeft.Rotation = new vec3(0f, 0.12f, -0.1f);
        triangleRight.Scale = new vec3(0.85f, 1.1f, 1f);
        cubeLeft.Visuals.Add(cubeA);
        cubeRight.Visuals.Add(cubeB);
        differentMaterial.Visuals.Add(differentMaterialCube);
        triangleLeft.Visuals.Add(triangleA);
        triangleRight.Visuals.Add(triangleB);
        viewport.SceneObjects.AddRange([cubeLeft, cubeRight, differentMaterial, triangleLeft, triangleRight]);

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        uint target = (uint)typeof(Viewport).GetField("_colorTex", flags)!.GetValue(viewport)!;
        byte[] Render(bool instancing, float shift, bool reorder = false, bool interleaved = false,
            bool highQuality = false, bool geometryBatching = true)
        {
            Mesh.InstancingEnabled = instancing;
            Mesh.InstancingReorder = reorder;
            Mesh.GeometryBatchingEnabled = geometryBatching;
            cubeLeft.Position = new vec3((interleaved ? -1.1f : -0.55f) - shift, 0f, 0f);
            cubeRight.Position = new vec3((interleaved ? 1.1f : 0.55f) + shift, 0f, interleaved ? -0.4f : 0f);
            differentMaterial.Position = interleaved ? new vec3(0f, 0f, -0.3f) : new vec3(-0.55f, 0f, 0f);
            triangleLeft.Position = new vec3((interleaved ? 1.1f : -0.55f) - shift, 0f, interleaved ? -0.2f : -0.6f);
            triangleRight.Position = new vec3((interleaved ? -1.1f : 0.55f) + shift, 0f, -0.6f);
            viewport.RenderVeldridScene(renderer, harness.Processor, camera, sceneCamera, width, height,
                System.Numerics.Vector2.Zero, new System.Numerics.Vector2(width, height), highQuality: highQuality);
            return oracle.Read(target, width, height);
        }

        try
        {
            viewport.PropertiesPanel = new PropertiesPanel
            {
                TransparentBackground = false, ShadowsEnabled = false, FogEnabled = false,
                ColorManagementEnabled = false, AntiAliasingEnabled = false,
                AmbientOcclusionEnabled = false, IndirectLightingEnabled = false
            };
            byte[] baseline = Render(false, 0f);
            byte[] instanced = Render(true, 0f);
            var difference = ComparePixels(baseline, instanced, 0);
            Console.WriteLine($"  Native instancing parity: max {difference.Max}, mean {difference.Mean:F3}, " +
                $"{difference.Differing} differing bytes, {difference.Outliers} outliers");
            int printed = 0;
            for (int p = 0; p < baseline.Length && printed < 8; p += 4)
            {
                if (baseline.AsSpan(p, 4).SequenceEqual(instanced.AsSpan(p, 4))) continue;
                Console.WriteLine($"    ({p / 4 % width},{p / 4 / width}) baseline " +
                    $"{string.Join(',', baseline.AsSpan(p, 4).ToArray())}, instanced " +
                    $"{string.Join(',', instanced.AsSpan(p, 4).ToArray())}");
                printed++;
            }
            Check(baseline.SequenceEqual(instanced),
                "Vulkan instancing preserves indexed and non-indexed mesh pixels");
            Equal(2, renderer.NativeInstancedDrawCalls, "Compatible indexed and non-indexed groups submit as two native draws");
            Equal(4, renderer.NativeInstancedMeshes, "Only matching material instances enter the two batches");
            byte[] baselineMoved = Render(false, 0.2f);
            byte[] instancedMoved = Render(true, 0.2f);
            Check(baselineMoved.SequenceEqual(instancedMoved),
                "Updated transforms remain exact after reusing the instance buffer across frames");
            Equal(2, renderer.NativeInstancedDrawCalls, "Changed transforms retain both compatible batch runs");
            byte[] perMeshInterleaved = Render(false, 0f, reorder: true, interleaved: true);
            byte[] reorderedInterleaved = Render(true, 0f, reorder: true, interleaved: true);
            Check(perMeshInterleaved.SequenceEqual(reorderedInterleaved),
                "Opt-in gathering batches separated opaque geometry without changing pixels");
            Equal(2, renderer.NativeInstancedDrawCalls, "Opt-in gather finds both separated geometry groups");
            Equal(4, renderer.NativeInstancedMeshes, "Material-mismatched geometry remains a single draw");
            byte[] renderedBaseline = Render(false, 0f, highQuality: true);
            byte[] renderedInstanced = Render(true, 0f, highQuality: true);
            Check(renderedBaseline.SequenceEqual(renderedInstanced),
                "Full-quality native instance shader preserves indexed and non-indexed mesh pixels");
            Equal(2, renderer.NativeInstancedDrawCalls, "Full-quality rendering submits both compatible groups as instances");
            Equal(4, renderer.NativeInstancedMeshes, "Full-quality batches keep the differing material separate");

            triangleA.Albedo = cubeA.Albedo;
            triangleA.TexCoords.AddRange([vec2.Zero, new vec2(1f, 0f), new vec2(0.5f, 1f)]);
            triangleA.Upload();
            triangleA.SortDepth = -1f;
            viewport.SceneObjects.Clear();
            viewport.SceneObjects.AddRange([triangleLeft, cubeLeft, cubeRight]);
            byte[] sameMaterialBaseline = Render(false, 0f);
            byte[] sameMaterialInstanced = Render(true, 0f);
            Check(sameMaterialBaseline.SequenceEqual(sameMaterialInstanced),
                "Switching between individual and instanced programs binds identical materials to each program");
            Equal(1, renderer.NativeInstancedDrawCalls, "The same-material scene includes both individual and instanced draws");

            triangleA.IsTranslucent = true;
            triangleB.IsTranslucent = true;
            triangleA.Alpha = triangleB.Alpha = 0.7f;
            triangleB.Albedo = triangleA.Albedo;
            triangleB.TexCoords.AddRange([vec2.Zero, new vec2(1f, 0f), new vec2(0.5f, 1f)]);
            triangleB.Vertices[0] += new vec3(0.08f, 0f, -0.1f);
            triangleB.Vertices[1] += new vec3(0.08f, 0f, -0.1f);
            triangleB.Vertices[2] += new vec3(0.08f, 0f, -0.1f);
            triangleB.Indices = [0, 2, 1];
            triangleB.Upload();
            var combinedA = new SceneObject();
            var combinedB = new SceneObject();
            combinedA.Visuals.Add(triangleA);
            combinedB.Visuals.Add(triangleB);
            viewport.SceneObjects.Clear();
            viewport.SceneObjects.AddRange([combinedA, combinedB]);
            triangleB.BlurTexture = true;
            int combinedDraws = renderer.NativeCombinedDrawCalls;
            byte[] separateGeometry = Render(false, 0f, geometryBatching: false);
            byte[] batchedGeometry = Render(false, 0f);
            Check(separateGeometry.SequenceEqual(batchedGeometry),
                "Native batching matches separate translucent draws using the same effective texture settings");
            Equal(combinedDraws + 1, renderer.NativeCombinedDrawCalls,
                "Compatible same-transform meshes submit as one native geometry draw");
            Equal(2, renderer.NativeCombinedMeshes, "The native geometry draw retains both source meshes");

            triangleB.Vertices[0] += new vec3(0f, 0.1f, 0f);
            triangleB.Upload();
            byte[] changedSeparateGeometry = Render(false, 0f, geometryBatching: false);
            byte[] changedBatchedGeometry = Render(false, 0f);
            Check(changedSeparateGeometry.SequenceEqual(changedBatchedGeometry),
                "Native combined geometry refreshes after a source mesh changes");
            Equal(combinedDraws + 2, renderer.NativeCombinedDrawCalls,
                "Changed source geometry still uses one refreshed combined draw");

            viewport.SceneObjects.Remove(combinedB);
            int drawsAfterRemoval = renderer.NativeCombinedDrawCalls;
            Render(false, 0f);
            Equal(drawsAfterRemoval, renderer.NativeCombinedDrawCalls,
                "Removing a source mesh stops using the stale combined draw");
        }
        finally
        {
            Mesh.InstancingEnabled = previousInstancing;
            Mesh.InstancingReorder = previousReorder;
            Mesh.GeometryBatchingEnabled = previousGeometryBatching;
            viewport.SceneObjects.Clear();
        }
    }

    private static Mesh InstancingTriangle(Silk.NET.OpenGL.GL gl, vec3 albedo)
    {
        var mesh = new Mesh(gl) { Unlit = true, DoubleSided = true, Albedo = albedo };
        mesh.Vertices.AddRange([new vec3(-0.45f, -0.35f, 0f), new vec3(0.45f, -0.35f, 0f), new vec3(0f, 0.45f, 0f)]);
        mesh.Normals.AddRange([vec3.UnitZ, vec3.UnitZ, vec3.UnitZ]);
        mesh.Upload();
        return mesh;
    }
}