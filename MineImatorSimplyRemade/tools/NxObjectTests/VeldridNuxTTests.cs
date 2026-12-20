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
        if (api >= 0 && !args[api + 1].Equals("Vulkan", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--backend supports only Vulkan.");
        foreach (var backend in new[] { GraphicsBackend.Vulkan })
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
                    NuxTTriangle DepthPlane(float z) => NuxTTriangleAtZ(z,
                        new NuxTMaterial(Vector3.One, Vector3.Zero, Unlit: true)) with
                    {
                        A = new Vector3(-100f, -100f, z),
                        B = new Vector3(100f, -100f, z),
                        C = new Vector3(0f, 100f, z)
                    };
                    var depthCamera = new NuxTCamera(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY, 1.2f)
                    {
                        NearClip = 0.9f,
                        FarClip = 1.05f
                    };
                    var depthSettings = settings with { Samples = 1, MaxBounces = 0 };
                    var foregroundScene = new NuxTScene([DepthPlane(-0.8f)], Vector3.Zero);
                    Check(tracer.Render(foregroundScene, depthCamera, 3, 1, depthSettings,
                        transparentBackground: true, completeImmediately: true), tracer.Status);
                    byte[] foreground = ReadNativeRgba(harness.Device, tracer.NativeOutput!.Target);
                    byte[] foregroundExpected = foregroundScene.RenderSample(depthCamera, 3, 1, 0,
                        depthSettings.Seed, depthSettings, transparentBackground: true);
                    Check(ComparePixels(foregroundExpected, foreground, 1).Outliers == 0 &&
                          Enumerable.Range(0, 3).All(x => foreground[x * 4 + 3] == 0),
                        "Near-plane foreground misses match CPU and remain transparent for off-axis primary rays");
                    var depthScene = new NuxTScene([DepthPlane(-1f)], Vector3.Zero);
                    Check(tracer.Render(depthScene, depthCamera, 3, 1, depthSettings,
                        transparentBackground: true, completeImmediately: true), tracer.Status);
                    byte[] depthPixels = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                    byte[] depthExpected = depthScene.RenderSample(depthCamera, 3, 1, 0,
                        depthSettings.Seed, depthSettings, transparentBackground: true);
                    Check(ComparePixels(depthExpected, depthPixels, 1).Outliers == 0 &&
                          Enumerable.Range(0, 3).All(x => depthPixels[x * 4 + 3] == 255),
                        "Off-axis hits before the forward far plane match CPU despite exceeding the spherical distance");
                    NuxTTriangle areaReceiver = NuxTTriangleAtZ(0f,
                        new NuxTMaterial(Vector3.One, Vector3.Zero));
                    var areaLight = new NuxTDirectionalLight(Vector3.UnitZ, new Vector3(2f), false,
                        new Vector3(0f, 0f, 0.5f), Vector3.UnitY, -Vector3.UnitX, 0.1f, 0.035f, 2f);
                    var areaScene = new NuxTScene([areaReceiver], Vector3.Zero, directionalLights: [areaLight]);
                    var areaSettings = settings with { Samples = 1 };
                    Check(tracer.Render(areaScene, camera, w, h, areaSettings, completeImmediately: true), tracer.Status);
                    byte[] areaPixels = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                    byte[] areaExpected = areaScene.RenderSample(camera, w, h, 0, areaSettings.Seed, areaSettings);
                    int firstAreaMismatch = -1, maxAreaDifference = 0;
                    for (int i = 0; i < areaPixels.Length; i++)
                    {
                        int difference = Math.Abs(areaPixels[i] - areaExpected[i]);
                        if (difference > 1 && firstAreaMismatch < 0)
                            firstAreaMismatch = i;
                        maxAreaDifference = Math.Max(maxAreaDifference, difference);
                    }
                    Check(firstAreaMismatch < 0,
                        $"Native Vulkan area-light pixels match CPU bounded-footprint coverage (first byte {firstAreaMismatch}: " +
                        (firstAreaMismatch >= 0 ? $"{areaPixels[firstAreaMismatch]} vs {areaExpected[firstAreaMismatch]}, " : "") +
                        $"max difference {maxAreaDifference})");
                    int areaCenter = (w / 2 + w * (h / 2)) * 4;
                    int areaEdge = (w - 1 + w * (h / 2)) * 4;
                    Check(areaPixels[areaCenter] > areaPixels[areaEdge] + 8,
                        "Native Vulkan area lights leave pixels outside their rotated footprint unlit");
                    Vector3 glassMin = new(0.1f, -1.2f, -2f), glassMax = new(1.9f, 1.2f, -0.5f);
                    var standardGlass = new NuxTMaterial(Vector3.One, Vector3.Zero, Roughness: 0.05f,
                        Ior: 1.5f, Transmission: 1f);
                    NuxTTriangle causticFloor = new(new Vector3(-8f, -8f, -2.5f), new Vector3(8f, -8f, -2.5f),
                        new Vector3(0f, 8f, -2.5f), Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
                        Vector2.Zero, Vector2.UnitX, Vector2.UnitY, new NuxTMaterial(Vector3.One, Vector3.Zero));
                    Vector3 causticDirection = Vector3.Normalize(new Vector3(-2f, 0f, 2.5f));
                    Vector3 causticRight = Vector3.Normalize(new Vector3(causticDirection.Z, 0f, -causticDirection.X));
                    var causticLight = new NuxTDirectionalLight(causticDirection, new Vector3(4f, 0f, 0f), true,
                        Vector3.Zero, causticRight, Vector3.UnitY, 2f, 2f, 5f);
                    var causticCamera = new NuxTCamera(new Vector3(4f, 0f, 0f),
                        Vector3.Normalize(new Vector3(-2f, 0f, -2.5f)), Vector3.UnitY, 0.01f);
                    var standardCausticScene = new NuxTScene(
                        [causticFloor, ..NuxTCube(glassMin, glassMax, standardGlass)], Vector3.Zero,
                        directionalLights: [causticLight]);
                    var causticSettings = new NuxTSettings(Samples: 512, MaxBounces: 3, ResolutionScale: 1f, Seed: 17);
                    Check(tracer.Render(standardCausticScene, causticCamera, 1, 1, causticSettings,
                        completeImmediately: true), tracer.Status);
                    byte[] standardCaustic = ReadNativeRgba(harness.Device, tracer.NativeOutput!.Target);
                    Check(standardCaustic[0] > 8 && standardCaustic[1] < 3 && standardCaustic[2] < 3,
                        $"A red area light refracts through standard glass onto the floor ({string.Join(',', standardCaustic[..3])})");
                    NuxTTriangle receiver = NuxTTriangleAtZ(0f,
                        new NuxTMaterial(Vector3.One, Vector3.Zero));
                    NuxTTriangle emitter = NuxTTriangleAtZ(2f,
                        new NuxTMaterial(Vector3.Zero, new Vector3(4f))) with
                    {
                        NormalA = -Vector3.UnitZ,
                        NormalB = -Vector3.UnitZ,
                        NormalC = -Vector3.UnitZ
                    };
                    var emissionCamera = camera with { Position = new Vector3(0f, 0f, 0.5f) };
                    var emissionSettings = settings with { Samples = 1, MaxBounces = 0 };
                    var emissiveScene = new NuxTScene([receiver, emitter], Vector3.Zero);
                    Check(tracer.Render(emissiveScene, emissionCamera, 1, 1, emissionSettings,
                        completeImmediately: true), tracer.Status);
                    byte[] emissivePixel = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                    float[] emissiveHdr = ReadNativeFloatRgba(harness.Device, tracer.NativeOutput.Target);
                    byte[] emissiveReference = emissiveScene.RenderSample(emissionCamera, 1, 1, 0,
                        emissionSettings.Seed, emissionSettings);
                    Check(emissivePixel.Take(3).Any(channel => channel > 0) &&
                          ComparePixels(emissiveReference, emissivePixel, 1).Outliers == 0,
                        "Directly sampled emitter surfaces match the CPU reference with zero path bounces");
                    Check(emissiveHdr.Take(3).Any(channel => channel > 1f),
                        "Native NuxT output preserves unclipped HDR radiance for camera post-processing");
                    var blockedEmitterScene = new NuxTScene(
                        [receiver, NuxTTriangleAtZ(1f, new NuxTMaterial(Vector3.One, Vector3.Zero)), emitter],
                        Vector3.Zero);
                    Check(tracer.Render(blockedEmitterScene, emissionCamera, 1, 1, emissionSettings,
                        completeImmediately: true), tracer.Status);
                    byte[] blockedPixel = ReadNativeRgba(harness.Device, tracer.NativeOutput.Target);
                    Check(blockedPixel.Take(3).All(channel => channel == 0),
                        "Opaque scene geometry blocks directly sampled emitter surfaces");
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
                {
                    Check(pixels[center] < 3 && pixels[center + 1] is > 110 and < 125 && pixels[center + 2] < 3, "Graph image emission is green");

                    Vector3 cubeMin = new(0.1f, -1.2f, -2f), cubeMax = new(1.9f, 1.2f, -0.5f);
                    NuxTMaterial Glass(float transmission)
                    {
                        ShaderNode output = ShaderGraph.CreateNode(1, ShaderNodeKind.Output, 0, 0);
                        output = ShaderGraph.WithInputValue(output, "Base Color", 1f, 1f, 1f);
                        output = ShaderGraph.WithInputValue(output, "Roughness", 0.05f);
                        output = ShaderGraph.WithInputValue(output, "IOR", 1.5f);
                        output = ShaderGraph.WithInputValue(output, "Transmission", transmission);
                        var graph = new ShaderGraph { Enabled = true, Nodes = [output] };
                        return new NuxTMaterial(Vector3.One, Vector3.Zero, ShaderGraph:
                            NuxTShaderGraph.Create(graph, cubeMin, cubeMax - cubeMin, 0f, 0f, _ => null) ??
                            throw new InvalidOperationException(graph.ValidationError));
                    }

                    NuxTTriangle floor = new(new Vector3(-8f, -8f, -2.5f), new Vector3(8f, -8f, -2.5f),
                        new Vector3(0f, 8f, -2.5f), Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ,
                        Vector2.Zero, Vector2.UnitX, Vector2.UnitY, new NuxTMaterial(Vector3.One, Vector3.Zero));
                    Vector3 areaDirection = Vector3.Normalize(new Vector3(-2f, 0f, 2.5f));
                    Vector3 areaRight = Vector3.Normalize(new Vector3(areaDirection.Z, 0f, -areaDirection.X));
                    var redAreaLight = new NuxTDirectionalLight(areaDirection, new Vector3(4f, 0f, 0f), true,
                        Vector3.Zero, areaRight, Vector3.UnitY, 2f, 2f, 5f);
                    var floorCamera = new NuxTCamera(new Vector3(4f, 0f, 0f),
                        Vector3.Normalize(new Vector3(-2f, 0f, -2.5f)), Vector3.UnitY, 0.01f);
                    NuxTScene CausticScene(float transmission) => new(
                        [floor, ..NuxTCube(cubeMin, cubeMax, Glass(transmission))], Vector3.Zero,
                        directionalLights: [redAreaLight]);

                    NuxTSettings causticSettings = new(Samples: 512, MaxBounces: 3, ResolutionScale: 1f, Seed: 17);
                    Check(tracer.Render(CausticScene(1f), floorCamera, 1, 1, causticSettings,
                        completeImmediately: true), tracer.Status);
                    byte[] refractedFloor = ReadNativeRgba(harness.Device, tracer.NativeOutput!.Target);
                    Check(refractedFloor[0] > 8 && refractedFloor[1] < 3 && refractedFloor[2] < 3,
                        $"A red area light refracts through graph glass onto the floor ({string.Join(',', refractedFloor[..3])})");

                    Check(tracer.Render(CausticScene(0f), floorCamera, 1, 1, causticSettings,
                        completeImmediately: true), tracer.Status);
                    byte[] opaqueFloor = ReadNativeRgba(harness.Device, tracer.NativeOutput!.Target);
                    Check(opaqueFloor[0] < refractedFloor[0] / 2 && opaqueFloor[1] < 3 && opaqueFloor[2] < 3,
                        "An opaque shader-graph cube blocks refracted area-light energy");

                    Check(tracer.Render(CausticScene(1f), floorCamera, 1, 1,
                        causticSettings with { Samples = 32, MaxBounces = 0 }, completeImmediately: true), tracer.Status);
                    byte[] zeroBounceFloor = ReadNativeRgba(harness.Device, tracer.NativeOutput!.Target);
                    Check(zeroBounceFloor[0] < 3 && zeroBounceFloor[1] < 3 && zeroBounceFloor[2] < 3,
                        "A zero-bounce render does not pass area light straight through graph glass");
                }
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
        Check(ran != 0, "A Vulkan compute device is required");
    }

    private static byte[] ReadNativeRgba(GraphicsDevice device, Texture texture)
    {
        using var staging = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(texture.Width, texture.Height,
            1, 1, texture.Format, TextureUsage.Staging));
        using var commands = device.ResourceFactory.CreateCommandList();
        commands.Begin();
        commands.CopyTexture(texture, staging);
        commands.End();
        device.SubmitCommands(commands);
        device.WaitForIdle();
        var mapped = device.Map(staging, MapMode.Read);
        int width = (int)texture.Width, height = (int)texture.Height;
        byte[] bytes = new byte[checked(width * height * 4)];
        try
        {
            if (texture.Format == PixelFormat.R32_G32_B32_A32_Float)
            {
                float[] pixels = new float[checked(width * height * 4)];
                for (int y = 0; y < height; y++)
                    Marshal.Copy(mapped.Data + (int)(y * mapped.RowPitch), pixels, y * width * 4, width * 4);
                for (int i = 0; i < width * height; i++)
                {
                    int offset = i * 4;
                    NuxTScene.WriteRgba(bytes, offset,
                        new Vector3(pixels[offset], pixels[offset + 1], pixels[offset + 2]), 1f);
                    bytes[offset + 3] = (byte)Math.Clamp((int)MathF.Round(pixels[offset + 3] * 255f), 0, 255);
                }
            }
            else
            {
                int stride = width * 4;
                for (int y = 0; y < height; y++)
                    Marshal.Copy(mapped.Data + (int)(y * mapped.RowPitch), bytes, y * stride, stride);
            }
        }
        finally { device.Unmap(staging); }
        return bytes;
    }

    private static float[] ReadNativeFloatRgba(GraphicsDevice device, Texture texture)
    {
        if (texture.Format != PixelFormat.R32_G32_B32_A32_Float)
            throw new InvalidOperationException($"Expected floating-point NuxT output, found {texture.Format}.");
        using var staging = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(texture.Width, texture.Height,
            1, 1, texture.Format, TextureUsage.Staging));
        using var commands = device.ResourceFactory.CreateCommandList();
        commands.Begin();
        commands.CopyTexture(texture, staging);
        commands.End();
        device.SubmitCommands(commands);
        device.WaitForIdle();
        var mapped = device.Map(staging, MapMode.Read);
        int width = (int)texture.Width, height = (int)texture.Height;
        float[] pixels = new float[checked(width * height * 4)];
        try
        {
            for (int y = 0; y < height; y++)
                Marshal.Copy(mapped.Data + (int)(y * mapped.RowPitch), pixels, y * width * 4, width * 4);
        }
        finally
        {
            device.Unmap(staging);
        }
        return pixels;
    }
}
