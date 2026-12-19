using System.Reflection;
using System.Runtime.InteropServices;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.graphics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.ui;
using MineImatorSimplyRemade.core.window;
using Veldrid;

internal static partial class Program
{
    private static void VeldridResourceReuse(VeldridPostHarness harness)
    {
        var device = harness.Device;
        using var target = new VeldridFramebuffer(device, 8, 1, hasDepth: false);
        using var sourceA = VeldridTexture.CreateFromRgbaBytes(device,
            Enumerable.Range(0, 8).SelectMany(x => new byte[] { (byte)(x * 30), 0, 0, 255 }).ToArray(), 8, 1);
        using var sourceB = VeldridTexture.CreateFromRgbaBytes(device,
            Enumerable.Range(0, 8).SelectMany(x => new byte[] { 0, (byte)(x * 30), 0, 255 }).ToArray(), 8, 1);
        using var staging = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
            8, 1, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Staging));
        using var sampler = device.ResourceFactory.CreateSampler(SamplerDescription.Point);
        using var commands = device.ResourceFactory.CreateCommandList();
        byte[][] Run(bool reuse)
        {
            using var pass = new VeldridFullscreenPass(device, "pixelate.frag") { ReuseResources = reuse };
            var outputs = new List<byte[]>();
            for (int frame = 0; frame < 5; frame++)
            {
                commands.Begin();
                byte[] expected = new byte[32];
                for (int draw = 0; draw < 4; draw++)
                {
                    // Repeated snapshots, changing values, swapped binding order, then unchanged frames.
                    int size = frame < 2 ? 2 : draw < 2 ? 1 : 4;
                    bool green = (draw + Math.Min(frame, 2)) % 2 == 0;
                    pass.Set("uSize", (float)size);
                    pass.SetTexture("uScene", green ? sourceB.TextureView : sourceA.TextureView, sampler);
                    pass.Draw(commands, target.Framebuffer, region: new Viewport(draw * 2, 0, 2, 1, 0, 1));
                    for (int x = draw * 2; x < draw * 2 + 2; x++)
                    {
                        int center = (x / size * size + Math.Min(x / size * size + size, 8)) / 2;
                        expected[x * 4 + (green ? 1 : 0)] = (byte)(center * 30);
                        expected[x * 4 + 3] = 255;
                    }
                }
                commands.CopyTexture(target.ColorTexture, staging);
                commands.End();
                device.SubmitCommands(commands);
                device.WaitForIdle();
                var mapped = device.Map(staging, MapMode.Read);
                var pixels = new byte[32];
                try { Marshal.Copy(mapped.Data, pixels, 0, pixels.Length); }
                finally { device.Unmap(staging); }
                Check(pixels.SequenceEqual(expected), $"{device.BackendType}: uniform snapshots and texture bindings, reuse={reuse}, frame={frame}");
                outputs.Add(pixels);
                pass.ReleaseFrame();
            }
            return outputs.ToArray();
        }
        var baseline = Run(false);
        var optimized = Run(true);
        Check(baseline.Zip(optimized).All(pair => pair.First.SequenceEqual(pair.Second)),
            "Native resource reuse preserves exact pixels across draws and completed frames");
    }

    private static void VeldridDynamicGeometryReuse(VeldridSceneRenderer renderer, GlPostOracle oracle)
    {
        uint target = oracle.CreateTexture(new byte[64 * 64 * 4], 64, 64, false, false);
        using var mesh = new PlaneMesh(oracle.Gl, 2, 2, PlaneOrientation.XY)
            { Unlit = true, DoubleSided = true, BlendColor = new vec4(1, 0, 0, 1) };
        for (int i = 0; i < mesh.Vertices.Count; i++)
        {
            mesh.BoneIndices.Add(new ivec4(0));
            mesh.BoneWeights.Add(new vec4(1, 0, 0, 0));
        }
        mesh.BoneMatrices = [mat4.Identity];
        mesh.Upload();
        var camera = new Camera { Target = vec3.Zero, Pitch = 0, Yaw = 0, Distance = 4 };
        var cache = (Dictionary<Mesh, VeldridMesh>)typeof(VeldridSceneRenderer)
            .GetField("_dynamicGeometry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer)!;
        byte[] Render()
        {
            int uploads = renderer.DynamicGeometryUploads;
            renderer.BeginFrame(64, 64, camera.GetViewMatrix(), camera.GetProjectionMatrix(1), new System.Numerics.Vector4(0, 0, 0, 1));
            renderer.Draw(mesh, mat4.Identity, true);
            renderer.Draw(mesh, mat4.Identity, true);
            renderer.EndFrame(target);
            Check(renderer.DynamicGeometryUploads == uploads + 1, "A dynamic mesh uploads only once per submission");
            return oracle.Read(target, 64, 64);
        }
        var original = Render();
        var vertices = cache[mesh].VertexBuffer;
        var indices = cache[mesh].IndexBuffer;
        mesh.BoneMatrices[0] = mat4.Translate(new vec3(1, 0, 0));
        var moved = Render();
        Check(!original.SequenceEqual(moved), "Animated skinning updates the reused native vertex buffer");
        Check(ReferenceEquals(vertices, cache[mesh].VertexBuffer) && ReferenceEquals(indices, cache[mesh].IndexBuffer),
            "Dynamic vertex/index buffers survive across completed frames");
        mesh.BoneMatrices[0] = mat4.Identity;
        Check(original.SequenceEqual(Render()), "Backward animation seeks restore exact dynamic geometry pixels");
        renderer.BeginFrame(64, 64, camera.GetViewMatrix(), camera.GetProjectionMatrix(1), System.Numerics.Vector4.Zero);
        renderer.EndFrame(target);
        Check(!cache.ContainsKey(mesh), "Unused dynamic geometry retires after GPU completion");
        oracle.Gl.DeleteTexture(target);
    }
}