using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl.material;
using Veldrid;

internal static partial class Program
{
    private static void VeldridNuxTGraphics(string[] args)
    {
        int index = Array.IndexOf(args, "--variant");
        bool constantOnly = index >= 0 && args[index + 1].Equals("ConstantVolumes", StringComparison.OrdinalIgnoreCase);
        var variants = index < 0 ? BuiltInShaderCatalog.ComputeVariants :
            new[] { constantOnly ? NuxTShaderVariant.Volumes : Enum.Parse<NuxTShaderVariant>(args[index + 1], ignoreCase: true) };
        int ran = 0;
        int api = Array.IndexOf(args, "--backend");
        foreach (var backend in api < 0 ? new[] { GraphicsBackend.Direct3D11, GraphicsBackend.Vulkan } :
            new[] { Enum.Parse<GraphicsBackend>(args[api + 1], ignoreCase: true) })
        {
            if (!GraphicsDevice.IsBackendSupported(backend)) continue;
            using var harness = new VeldridPostHarness(backend);
            using var programs = new VeldridNuxTPrograms(harness.Device);
            using var tracer = new NuxTComputeRenderer(programs);
            foreach (var variant in variants)
            {
                var camera = new NuxTCamera(Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, 0.1f);
                var settings = new NuxTSettings(Samples: 2, MaxBounces: 1, ResolutionScale: 1f, Seed: 17);
                Vector3 min = new(-1f, -1f, -1.5f), max = new(1f, 1f, -0.5f);
                NuxTMaterial Material(ShaderGraph graph) => new(Vector3.One, Vector3.Zero, ShaderGraph:
                    NuxTShaderGraph.Create(graph, min, max - min, 0, 0, _ => null) ?? throw new InvalidOperationException(graph.ValidationError));
                var scene = variant switch
                {
                    NuxTShaderVariant.Basic => new NuxTScene([NuxTTriangleAtZ(0, new NuxTMaterial(Vector3.One, Vector3.Zero,
                        AlbedoTexture: new NuxTTexture([64, 128, 224, 255], 1, 1), Unlit: true))], Vector3.Zero),
                    NuxTShaderVariant.SurfaceGraphs => new NuxTScene([NuxTTriangleAtZ(0, Material(OwnedImageGraph()))], Vector3.Zero),
                    NuxTShaderVariant.Volumes when constantOnly => ConstantFog(),
                    NuxTShaderVariant.Volumes => new NuxTScene(NuxTCube(min, max, Material(NuxTFogGraph(node =>
                        FogValue(FogValue(FogValue(node, "Emission Color", 1, 0, 0), "Emission Strength", 4f), "Scattering", 0f),
                        [ShaderGraph.CreateNode(2, ShaderNodeKind.Value, 0, 0) with { A = 1f }],
                        [new(2, 1, ShaderGraph.FogInput("Density"))]))), Vector3.Zero),
                    _ => throw new ArgumentOutOfRangeException(nameof(variant))
                };
                NuxTScene ConstantFog() => new(NuxTCube(min, max, Material(NuxTFogGraph(node =>
                    FogValue(FogValue(FogValue(FogValue(node, "Density", 1f), "Emission Color", 1, 0, 0),
                        "Emission Strength", 4f), "Scattering", 0f)))), Vector3.Zero);
                int w = variant == NuxTShaderVariant.Basic ? 133 : 8, h = variant == NuxTShaderVariant.Basic ? 131 : 8;
                Equal(variant, scene.ComputeVariant, "The fixture selects the requested native pipeline");
                var timer = Stopwatch.StartNew();
                Check(tracer.Render(scene, camera, w, h, settings), tracer.Status);
                // D3D11 may defer driver compilation until the first GPU readback.
                byte[] first = ReadNativeRgba(harness.Device, tracer.NativeOutput!.Target);
                double firstMs = timer.Elapsed.TotalMilliseconds;
                timer.Restart();
                Check(tracer.Render(scene, camera, w, h, settings), tracer.Status);
                byte[] pixels = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                string label = constantOnly ? "ConstantVolumes" : variant.ToString();
                Console.WriteLine($"  {backend} {label}: first sample through readback {firstMs:F1} ms; next sample through readback {timer.Elapsed.TotalMilliseconds:F1} ms");
                Equal(2, tracer.CompletedSamples, "Progressive samples accumulate on device");
                int center = (w / 2 + w * (h / 2)) * 4;
                Console.WriteLine($"  {backend} {label} center: {string.Join(',', pixels[center..(center + 4)])}");
                if (variant == NuxTShaderVariant.Basic)
                {
                    byte[] expected = scene.RenderSample(camera, w, h, 0, settings.Seed, settings);
                    Check(ComparePixels(expected, first, 1).Outliers == 0 && ComparePixels(expected, pixels, 1).Outliers == 0,
                        "Textured odd-size multi-tile first and accumulated samples match CPU");
                    Check(tracer.Render(scene, camera with { FarClip = 0.2f }, w, h, settings, transparentBackground: true),
                        "A clipped camera starts a fresh transparent request");
                    Equal(1, tracer.CompletedSamples, "Camera change resets accumulation");
                    Check(ReadNativeRgba(harness.Device, tracer.NativeOutput.Target).All(c => c == 0), "All primary rays miss after clipping");
                    var red = Enumerable.Range(0, 24).Select(i => NuxTTriangleAtZ(-0.2f * i,
                        new NuxTMaterial(Vector3.Zero, i == 0 ? Vector3.UnitX : Vector3.UnitZ))).ToArray();
                    var green = red.Select(t => t with { Material = new NuxTMaterial(Vector3.Zero, Vector3.UnitY) }).ToArray();
                    var forest = NuxTScene.CreateInstances(Enumerable.Range(-8, 17).Select(i =>
                        new NuxTSceneInstance(i % 2 == 0 ? red : green, Matrix4x4.CreateTranslation(i * 16, 0, 0),
                            i % 2 == 0 ? red : green)).ToArray(), Vector3.Zero);
                    foreach (int i in new[] { -7, 0, 7 })
                    {
                        var eye = camera with { Position = new Vector3(i * 16, 0, 1) };
                        Check(tracer.Render(forest, eye, 3, 3, settings), tracer.Status);
                        var hit = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                        Check(hit[16 + (i % 2 == 0 ? 0 : 1)] > 180 &&
                            ComparePixels(forest.RenderSample(eye, 3, 3, 0, settings.Seed, settings), hit, 1).Outliers == 0,
                            "Threaded BLAS/TLAS exits find the nearest triangle in distinct instanced trees");
                    }
                    if (OperatingSystem.IsWindows())
                    {
                        var denoised = settings with { DenoiserEnabled = true };
                        Check(tracer.Render(scene, camera, 24, 19, denoised,
                            completeImmediately: true) && tracer.Status.Contains("Denoised", StringComparison.Ordinal), tracer.Status);
                        var filtered = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                        using var cpu = new NuxTProgressiveRenderer();
                        var reference = cpu.RenderToCompletion(scene, camera, 24, 19, denoised);
                        var diff = ComparePixels(reference.Rgba, filtered, 1);
                        Check(diff.Outliers == 0, $"Denoised GPU accumulation differs from the CPU lens by {diff.Max}; " +
                            $"corner expected {string.Join(',', reference.Rgba[..4])}, got {string.Join(',', filtered[..4])}");
                    }
                }
                else if (variant == NuxTShaderVariant.SurfaceGraphs)
                    Check(pixels[center] < 3 && pixels[center + 1] is > 110 and < 125 && pixels[center + 2] < 3, "Graph image emission is green");
                else
                {
                    Check(pixels[center] > 155 && pixels[center + 1] < 3 && pixels[center + 2] < 3, "Fog emits along the traced volume segment");
                    if (constantOnly) continue;
                    timer.Restart();
                    Check(tracer.Render(ConstantFog(), camera, w, h, settings, completeImmediately: true), tracer.Status);
                    Check(pixels.SequenceEqual(ReadNativeRgba(harness.Device, tracer.NativeOutput.Target)),
                        "ConstantVolumes matches the full interpreter byte for byte for equivalent fog");
                    Console.WriteLine($"  {backend} ConstantVolumes: setup and two real samples {timer.Elapsed.TotalMilliseconds:F1} ms");
                }
            }
            if (args.Contains("--graph-suite", StringComparer.Ordinal))
                NuxTShaderGraphGraphics(null, native: programs);
            ran++;
        }
        Check(ran != 0, "A D3D11 or Vulkan compute device is required");
    }

    private static byte[] ReadNativeRgba(GraphicsDevice device, Texture texture)
    {
        using var staging = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(texture.Width, texture.Height,
            1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Staging));
        using var commands = device.ResourceFactory.CreateCommandList();
        commands.Begin();
        commands.CopyTexture(texture, staging);
        commands.End();
        device.SubmitCommands(commands);
        device.WaitForIdle();
        var mapped = device.Map(staging, MapMode.Read);
        int stride = (int)texture.Width * 4;
        byte[] bytes = new byte[checked(stride * (int)texture.Height)];
        try
        {
            for (int y = 0; y < texture.Height; y++)
                Marshal.Copy(mapped.Data + (int)(y * mapped.RowPitch), bytes, y * stride, stride);
        }
        finally { device.Unmap(staging); }
        return bytes;
    }
}
