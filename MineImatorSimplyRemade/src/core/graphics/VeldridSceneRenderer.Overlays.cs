using System.Runtime.InteropServices;
using GlmSharp;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemadeNuxi.core.objs;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

public sealed partial class VeldridSceneRenderer
{
    private readonly Dictionary<vec3[], DeviceBuffer> _handleBuffers = new();
    private readonly HashSet<vec3[]> _usedHandles = [];
    private readonly List<vec3> _guideVertices = [];
    private readonly List<(int Start, vec4 Color)> _guideRuns = [];
    private VeldridDynamicBuffer<vec3>? _guideBuffer;
    private vec3[]? _boxEdges, _ringEdges;
    private static readonly VertexLayoutDescription PositionLayout = new(
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3));
    // D3D11 caches input layouts by description. Match the live shader signature,
    // not every attribute in the scene buffer (the UVs follow the 12-byte normal).
    private static readonly VertexLayoutDescription MeshPositionLayout = new(VeldridVertex.LayoutDescription.Stride,
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3));
    private static readonly VertexLayoutDescription MeshPositionUvLayout = new(VeldridVertex.LayoutDescription.Stride,
        new VertexElementDescription("Position", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float3),
        new VertexElementDescription("TexCoord", VertexElementSemantic.TextureCoordinate, VertexElementFormat.Float2,
            (uint)Marshal.OffsetOf<VeldridVertex>(nameof(VeldridVertex.TexCoord))));

    internal sealed class EditorOverlays(VeldridSceneRenderer scene, VeldridPostProcessor processor,
        VeldridFramebuffer final, mat4 view, mat4 projection)
    {
        private readonly mat4 _viewProj = projection * view;
        private Framebuffer? _depthTarget;
        private VeldridFramebuffer? _mask;
        private Framebuffer Color => final.ColorOnlyFramebuffer;
        private CommandList Commands => scene._commands;

        private Framebuffer WithDepth()
        {
            if (ReferenceEquals(final, scene._target)) return final.Framebuffer;
            if (_depthTarget == null)
            {
                // Post-processing may finish on the spare color image. Depth still belongs to the scene.
                _depthTarget = scene._device.ResourceFactory.CreateFramebuffer(
                    new FramebufferDescription(scene._target!.DepthTexture!, final.ColorTexture));
                scene._frameResources.Add(_depthTarget);
            }
            return _depthTarget;
        }

        internal void Billboard(vec3 position, float size, uint texture, vec4 tint)
        {
            var pass = processor.GetPass("billboard.frag", "billboard.vert", VeldridPostProcessor.QuadPositionUvLayout, remapClipZ: true);
            pass.Set("uView", view);
            pass.Set("uProj", projection);
            pass.Set("uWorldPos", position);
            // BackdropQuad spans -1..1, twice the size of the OpenGL billboard quad.
            pass.Set("uSize", size * 0.5f);
            pass.Set("uTint", tint);
            pass.SetTexture("uTexture", scene.ImportTexture(texture).TextureView, scene._pointSampler);
            pass.Draw(Commands, WithDepth(), VeldridFullscreenPass.BlendMode.OverlayAlpha, processor.BackdropQuad, 6,
                depthTest: true, writeAuxiliaryAttachments: false);
        }

        private VeldridFullscreenPass Flat(VertexLayoutDescription layout, mat4 mvp, vec4 color)
        {
            var pass = processor.GetPass("gizmo.frag", "gizmo.vert", layout, remapClipZ: true);
            pass.Set("uMVP", mvp);
            pass.Set("uColor", color);
            return pass;
        }

        internal void Bounds(bool box, mat4 model, vec4 color)
        {
            var edges = box ? scene._boxEdges ??= scene.BuildBoundsEdges(true) : scene._ringEdges ??= scene.BuildBoundsEdges(false);
            Handle(edges, _viewProj * model, color, lines: true, testDepth: false);
        }

        internal void FlatMesh(Mesh mesh, mat4 mvp, vec4 color)
        {
            if (mesh.Vertices.Count == 0) return;
            var geometry = scene.GetDrawGeometry(mesh);
            var pass = Flat(MeshPositionLayout, mvp, color);
            pass.Draw(Commands, Color, vertexBuffer: geometry.VertexBuffer, issueDraw: false);
            geometry.Draw(Commands);
        }

        internal void Handle(vec3[] vertices, mat4 mvp, vec4 color, bool lines, bool testDepth)
        {
            scene._usedHandles.Add(vertices);
            if (!scene._handleBuffers.TryGetValue(vertices, out var buffer))
            {
                buffer = scene._device.ResourceFactory.CreateBuffer(new BufferDescription(checked((uint)vertices.Length * 12), BufferUsage.VertexBuffer));
                scene._handleBuffers.Add(vertices, buffer);
                scene._device.UpdateBuffer(buffer, 0, vertices);
            }
            Flat(PositionLayout, mvp, color).Draw(Commands, testDepth ? WithDepth() : Color, vertexBuffer: buffer,
                vertexCount: (uint)vertices.Length, topology: lines ? PrimitiveTopology.LineList : PrimitiveTopology.TriangleList,
                depthTest: testDepth, depthWrite: testDepth, writeAuxiliaryAttachments: false);
        }

        internal void LightLines(ReadOnlySpan<vec3> positions, mat4 mvp, vec4 color)
        {
            var vertices = scene._guideVertices;
            var runs = scene._guideRuns;
            for (int i = 0; i < positions.Length; i += 2)
            {
                vec4 a = mvp * new vec4(positions[i], 1), b = mvp * new vec4(positions[i + 1], 1);
                if (!Camera.ClipSegment(ref a, ref b)) continue;
                vec3 start = a.xyz / a.w, end = b.xyz / b.w;
                // GL's aliased width-2 lines cover two pixels along the minor screen axis.
                // Expand explicitly; D3D11 and portable Vulkan line lists are only one pixel wide.
                var delta = end - start;
                if (delta.x == 0 && delta.y == 0) continue;
                vec3 offset = MathF.Abs(delta.x) * final.Width >= MathF.Abs(delta.y) * final.Height
                    ? new(0, 2f / final.Height, 0) : new(2f / final.Width, 0, 0);
                if (runs.Count == 0 || runs[^1].Color != color) runs.Add((vertices.Count, color));
                vertices.Add(start - offset); vertices.Add(end - offset); vertices.Add(end + offset);
                vertices.Add(start - offset); vertices.Add(end + offset); vertices.Add(start + offset);
            }
        }

        internal void FlushLightLines()
        {
            var vertices = scene._guideVertices;
            if (vertices.Count == 0) return;
            var buffer = scene._guideBuffer ??= new VeldridDynamicBuffer<vec3>(scene._device, BufferUsage.VertexBuffer);
            buffer.UpdateData(CollectionsMarshal.AsSpan(vertices));
            var runs = scene._guideRuns;
            for (int i = 0; i < runs.Count; i++)
            {
                var (start, color) = runs[i];
                int end = i + 1 < runs.Count ? runs[i + 1].Start : vertices.Count;
                Flat(PositionLayout, mat4.Identity, color).Draw(Commands, Color, VeldridFullscreenPass.BlendMode.OverlayAlpha,
                    buffer.DeviceBuffer, (uint)(end - start), vertexStart: (uint)start);
            }
            vertices.Clear();
            runs.Clear();
        }

        internal void Silhouette(Mesh mesh, mat4 model, bool blur)
        {
            if (mesh.Vertices.Count == 0) return;
            if (_mask == null)
            {
                _mask = processor.GetScratchTarget(8, final.Width, final.Height, PixelFormat.R8_UNorm);
                Commands.SetFramebuffer(_mask.Framebuffer);
                Commands.ClearColorTarget(0, RgbaFloat.Clear);
            }
            var geometry = scene.GetDrawGeometry(mesh);
            var pass = processor.GetPass("silhouette.frag", "pick.vert", MeshPositionUvLayout, remapClipZ: true);
            scene.SetGeometryUniforms(pass, mesh, model);
            pass.Set("uMVP", _viewProj * model);
            pass.Set("uAlpha", mesh.Alpha);
            pass.Set("uBlendColor", mesh.BlendColor);
            pass.Set("uForceOpaque", mesh.PickOnly);
            pass.Set("uAlphaClipEnabled", mesh.AlphaMode is MaterialAlphaMode.Clip or MaterialAlphaMode.Hashed);
            pass.Set("uAlphaHashed", mesh.AlphaMode == MaterialAlphaMode.Hashed);
            pass.Set("uAlphaClipThreshold", mesh.AlphaClipThreshold);
            bool uv = mesh.TexCoords.Count == mesh.Vertices.Count;
            bool useTexture = !mesh.PickOnly && uv && mesh.TextureId != 0;
            bool useMask = !mesh.PickOnly && uv && mesh.AlphaMaskTextureId != 0 && mesh.AlphaMaskTextureId != mesh.TextureId;
            pass.Set("uUseTexture", useTexture);
            pass.Set("uUseAlphaMask", useMask);
            pass.SetTexture("uTexture", scene.ImportTexture(useTexture ? mesh.TextureId : 0).TextureView,
                blur ? scene._linearSampler : scene._pointSampler);
            var alphaMask = scene.ImportTexture(useMask ? mesh.AlphaMaskTextureId : 0, out bool maskLinear);
            pass.SetTexture("uAlphaMask", alphaMask.TextureView, maskLinear ? scene._linearSampler : scene._pointSampler);
            pass.Draw(Commands, _mask.Framebuffer, vertexBuffer: geometry.VertexBuffer, issueDraw: false);
            geometry.Draw(Commands);
        }

        internal void Outline(vec4 color, float threshold)
        {
            if (_mask == null) return;
            var pass = processor.GetPass("edge.frag");
            pass.SetTexture("uMask", _mask.ColorTextureView, processor.GetSampler(SamplerFilter.MinPoint_MagPoint_MipPoint,
                SamplerAddressMode.Border, SamplerAddressMode.Border));
            pass.Set("uTexelSize", new vec2(1f / final.Width, 1f / final.Height));
            pass.Set("uEdgeColor", color);
            pass.Set("uThreshold", threshold);
            pass.Draw(Commands, Color, VeldridFullscreenPass.BlendMode.OverlayAlpha);
        }
    }

    private vec3[] BuildBoundsEdges(bool box)
    {
        // Use the same triangle edges as GL polygon-line mode without requiring
        // Vulkan's optional non-solid fill feature just to display a simulation guide.
        using Mesh mesh = box ? new CubeMesh(_gl, mapped: false, upload: false) : new LightRangeRingMesh(_gl, upload: false);
        int count = mesh.Indices?.Length ?? mesh.Vertices.Count;
        var edges = new vec3[2 * count];
        vec3 Point(int i) => mesh.Vertices[mesh.Indices == null ? i : checked((int)mesh.Indices[i])];
        for (int i = 0; i < count; i += 3)
        {
            var a = Point(i); var b = Point(i + 1); var c = Point(i + 2);
            edges[2 * i] = edges[2 * i + 5] = a;
            edges[2 * i + 1] = edges[2 * i + 2] = b;
            edges[2 * i + 3] = edges[2 * i + 4] = c;
        }
        return edges;
    }

    private void ReleaseEditorOverlayFrame()
    {
        if (_handleBuffers.Count != _usedHandles.Count)
            foreach (var vertices in _handleBuffers.Keys.Where(key => !_usedHandles.Contains(key)).ToArray())
            {
                _handleBuffers[vertices].Dispose();
                _handleBuffers.Remove(vertices);
            }
        _usedHandles.Clear();
        _guideVertices.Clear();
        _guideRuns.Clear();
    }

    private void DisposeEditorOverlays()
    {
        foreach (var buffer in _handleBuffers.Values) buffer.Dispose();
        _handleBuffers.Clear();
        _guideBuffer?.Dispose();
    }
}
