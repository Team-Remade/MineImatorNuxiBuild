using System.Text;
using System.Text.RegularExpressions;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

/// <summary>
/// Custom shader graphs, screen-space reflection and refraction, and raster fog volumes on the native scene. These
/// meshes draw with <c>simple.*</c> compiled with graph interpretation, in the same depth order and with the same
/// inputs as the OpenGL viewport: before each optical surface the renderer snapshots the scene colour (and for
/// reflections the depth and the normal/reflectivity attachment), and before each fog volume it snapshots the depth
/// and records the volume's per-pixel entry/exit distances with min/max blending. A draw never samples the
/// attachments it renders into. Variants (see <see cref="VeldridMaterialShaders"/>) compile in the background once the
/// viewport asks for them with <see cref="PrepareMaterial(Mesh, bool)"/>.
/// </summary>
public sealed partial class VeldridSceneRenderer
{
    private const int MaxMaterialPasses = 16;
    private const long UnusedGraphDataFrames = 600;
    private static readonly Regex CaseLabel = new(@"\Gcase\s+(?<kind>\d+)\s*:", RegexOptions.Compiled);
    private const string GraphImageDerivatives = "vec2 dx = dFdx(coordinate), dy = dFdy(coordinate);";

    private readonly Dictionary<VeldridMaterialShaders.Key, (VeldridFullscreenPass Pass, long LastUse)> _materialPasses = new();
    private readonly Dictionary<VeldridMaterialShaders.Key, Task<VeldridMaterialShaders.Compiled>> _materialCompiles = new();
    private readonly Dictionary<VeldridMaterialShaders.Key, string> _materialFailures = new();
    private readonly Dictionary<ShaderGraphProgram, GraphData> _graphData = new(ReferenceEqualityComparer.Instance);
    private readonly OpticsTargets?[] _optics = new OpticsTargets?[4];
    private VeldridFullscreenPass? _snapshotPass;
    private Sampler? _pointClampSampler, _linearClampSampler;
    private long _materialFrame;
    private vec4 _reflectionTrace = new(56, 0, 0.2f, 1);
    private int _reflectionDivisor = 1;
    private mat4 _viewMatrix = mat4.Identity;

    /// <summary>Materials that need the graph-capable shader: enabled graphs and every screen-space optical surface.</summary>
    internal static bool UsesMaterialPass(Mesh mesh) =>
        mesh.CustomShader is { Enabled: true } graph && graph.Program.Error == null || mesh.UsesScreenSpaceOptics;

    private static ShaderGraphProgram? MaterialGraph(Mesh mesh) =>
        mesh.CustomShader is { Enabled: true } custom && custom.Program is { Error: null } program ? program : null;

    /// <summary>Number of compiled graph/optics shader variants (for tests and diagnostics).</summary>
    internal int MaterialVariants => _materialPasses.Count;

    /// <summary>Why native materials cannot draw right now, or null when every requested variant is ready.</summary>
    internal string? MaterialFailure => _materialFailures.Count == 0 ? null : _materialFailures.Values.First();

    /// <summary>
    /// True when <paramref name="mesh"/> needs no material variant or its variant is compiled. Otherwise starts compiling
    /// it in the background and returns false, unless <paramref name="wait"/> finishes it first. A variant that failed to
    /// compile stays unavailable (see <see cref="MaterialFailure"/>).
    /// </summary>
    internal bool PrepareMaterial(Mesh mesh, bool wait = false) =>
        !UsesMaterialPass(mesh) || PrepareMaterial(VeldridMaterialShaders.Key.For(MaterialGraph(mesh)), wait);

    private bool PrepareMaterial(VeldridMaterialShaders.Key key, bool wait)
    {
        if (_materialPasses.ContainsKey(key)) return true;
        if (_materialFailures.ContainsKey(key)) return false;
        if (!_materialCompiles.TryGetValue(key, out var compile))
        {
            var backend = _device.BackendType;
            bool flipClipY = VeldridFullscreenPass.FlipClipY(_device);
            compile = Task.Run(() => VeldridMaterialShaders.Compile(key, backend, flipClipY));
            _materialCompiles.Add(key, compile);
        }
        if (wait) ((IAsyncResult)compile).AsyncWaitHandle.WaitOne();
        if (!compile.IsCompleted) return false;
        _materialCompiles.Remove(key);
        try
        {
            var compiled = compile.GetAwaiter().GetResult();
            var pass = new VeldridFullscreenPass(_device, "simple.frag", compiled.Program, compiled.Vertex, compiled.Fragment,
                VeldridVertex.LayoutDescription, remapClipZ: true);
            _materialPasses.Add(key, (pass, _materialFrame));
            Console.WriteLine($"[Veldrid] {_device.BackendType} material shader ({key}) " +
                              $"{(compiled.FromCache ? "loaded from cache" : "compiled")} in {compiled.Milliseconds:F0} ms.");
            return true;
        }
        catch (Exception ex)
        {
            _materialFailures[key] = $"Native material shader ({key}) failed: {ex.Message}";
            Console.Error.WriteLine($"[Veldrid] {_materialFailures[key]}\n{ex}");
            return false;
        }
    }

    /// <summary>
    /// Reflection tracing for this frame: steps, edge fade, thickness and bounce count in <paramref name="trace"/>,
    /// and the resolution divisor of the depth/normal snapshot (default water always traces at full resolution).
    /// </summary>
    internal void SetReflectionTrace(vec4 trace, int divisor)
    {
        _reflectionTrace = trace;
        _reflectionDivisor = Math.Max(1, divisor);
    }

    private sealed class GraphData(Texture texture, TextureView view) : IDisposable
    {
        public TextureView View { get; } = view;
        public long LastUse;

        public void Dispose()
        {
            View.Dispose();
            texture.Dispose();
        }
    }

    /// <summary>Snapshot targets of one destination view; each is allocated when first needed.</summary>
    private sealed class OpticsTargets : IDisposable
    {
        public Texture? Backdrop;
        public TextureView? BackdropView;
        public VeldridFramebuffer? Reflection, FogDepth, FogRange;

        public void Dispose()
        {
            BackdropView?.Dispose();
            Backdrop?.Dispose();
            Reflection?.Dispose();
            FogDepth?.Dispose();
            FogRange?.Dispose();
        }
    }

    private OpticsTargets Optics => _optics[(int)_view] ??= new OpticsTargets();

    private Sampler PointClamp => _pointClampSampler ??= _device.ResourceFactory.CreateSampler(new SamplerDescription(
        SamplerAddressMode.Clamp, SamplerAddressMode.Clamp, SamplerAddressMode.Clamp,
        SamplerFilter.MinPoint_MagPoint_MipPoint, null, 0, 0, 0, 0, SamplerBorderColor.TransparentBlack));

    private Sampler LinearClamp => _linearClampSampler ??= _device.ResourceFactory.CreateSampler(new SamplerDescription(
        SamplerAddressMode.Clamp, SamplerAddressMode.Clamp, SamplerAddressMode.Clamp,
        SamplerFilter.MinLinear_MagLinear_MipPoint, null, 0, 0, 0, 0, SamplerBorderColor.TransparentBlack));

    /// <summary>
    /// Restricts the graph interpreter of an expanded <c>simple.*</c> stage to <paramref name="opcodes"/> and removes the
    /// derivative instructions of its image lookup, which Direct3D cannot compile inside the interpreter loop. Material
    /// textures have a single mip level here, so a zero-gradient lookup samples exactly what the gradient lookup would.
    /// </summary>
    internal static string SpecializeShaderGraph(string source, ulong opcodes)
    {
        int function = source.IndexOf("void runShaderGraph(", StringComparison.Ordinal);
        if (function < 0) return source;
        int derivatives = source.IndexOf(GraphImageDerivatives, StringComparison.Ordinal);
        if (derivatives >= 0)
            source = source[..derivatives] + "vec2 dx = vec2(0.0), dy = vec2(0.0);" + source[(derivatives + GraphImageDerivatives.Length)..];
        else if (Regex.IsMatch(source, @"\bdFd[xy]\s*\(\s*coordinate\s*\)"))
            throw new InvalidOperationException("The shader graph image lookup changed; update SpecializeShaderGraph.");
        function = source.IndexOf("void runShaderGraph(", StringComparison.Ordinal);
        int switchAt = source.IndexOf("switch (kind)", function, StringComparison.Ordinal);
        if (switchAt < 0) throw new InvalidOperationException("The shader graph interpreter has no instruction switch.");
        int open = source.IndexOf('{', switchAt), close = -1;
        for (int i = open, depth = 0; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}' && --depth == 0) { close = i; break; }
        }
        if (close < 0) throw new InvalidOperationException("The shader graph instruction switch is unbalanced.");
        string body = source[(open + 1)..close];
        var labels = new List<(int Index, int Kind)>();
        for (int i = 0, depth = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '{') depth++;
            else if (c == '}') depth--;
            else if (depth == 0 && c == 'c' && (i == 0 || !char.IsLetterOrDigit(body[i - 1]) && body[i - 1] != '_') &&
                     CaseLabel.Match(body, i) is { Success: true } label)
                labels.Add((i, int.Parse(label.Groups["kind"].Value, System.Globalization.CultureInfo.InvariantCulture)));
        }
        if (labels.Count == 0) throw new InvalidOperationException("The shader graph instruction switch has no cases.");
        var specialized = new StringBuilder(body.Length);
        specialized.Append(body, 0, labels[0].Index);
        for (int i = 0; i < labels.Count; i++)
        {
            int start = labels[i].Index, end = i + 1 < labels.Count ? labels[i + 1].Index : body.Length;
            int kind = labels[i].Kind;
            if (kind >= 64 || (opcodes & (1UL << kind)) != 0)
                specialized.Append(body, start, end - start);
            else
                // Keep line numbers stable for compiler diagnostics.
                specialized.Append('\n', body.AsSpan(start, end - start).Count('\n'));
        }
        specialized.Append(" default: break; ");
        return source[..(open + 1)] + specialized + source[close..];
    }

    /// <summary>
    /// The compiled variant for <paramref name="graph"/>, or null while it compiles or after it failed. Only exports wait:
    /// an interactive view meets a missing variant only when a material changed after the viewport's readiness check.
    /// </summary>
    private VeldridFullscreenPass? GetMaterialPass(ShaderGraphProgram? graph)
    {
        var key = VeldridMaterialShaders.Key.For(graph);
        if (!PrepareMaterial(key, wait: _view == View.Export)) return null;
        var cached = _materialPasses[key];
        _materialPasses[key] = (cached.Pass, _materialFrame);
        return cached.Pass;
    }

    private TextureView GetGraphData(ShaderGraphProgram graph)
    {
        if (!_graphData.TryGetValue(graph, out var data))
        {
            float[] texels = graph.CreateDataTexels(out int width, out int height);
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (texels.Length < width * height * 4) Array.Resize(ref texels, width * height * 4);
            var texture = _device.ResourceFactory.CreateTexture(TextureDescription.Texture2D((uint)width, (uint)height, 1, 1,
                PixelFormat.R32_G32_B32_A32_Float, TextureUsage.Sampled));
            try
            {
                _device.UpdateTexture(texture, texels, 0, 0, 0, (uint)width, (uint)height, 1, 0, 0);
                data = new GraphData(texture, _device.ResourceFactory.CreateTextureView(texture));
            }
            catch
            {
                texture.Dispose();
                throw;
            }
            _graphData.Add(graph, data);
        }
        data.LastUse = _materialFrame;
        return data.View;
    }

    private void DrawMaterialScene(Mesh mesh, mat4 model, bool forceUnshaded)
    {
        var graph = MaterialGraph(mesh);
        if (GetMaterialPass(graph) is not { } pass)
        {
            // Normally the viewport keeps such frames on OpenGL; this covers a material changed since that check.
            DrawNativeScene(mesh, model, forceUnshaded);
            return;
        }
        var gpuMesh = GetDrawGeometry(mesh);
        bool fog = mesh.IsFogVolume && !forceUnshaded;
        bool optics = !fog && mesh.UsesScreenSpaceOptics && !forceUnshaded;
        TextureView? backdrop = optics || fog ? CaptureBackdrop() : null;
        (TextureView Depth, TextureView? Normals, vec4 Trace)? reflection = null;
        if (optics && mesh.UsesScreenSpaceReflections)
            reflection = CaptureReflection(mesh.UsesDefaultWaterMaterial && Mesh.WaterSurface.MimicRtx);
        TextureView? fogDepth = null, fogRange = null;
        if (fog)
        {
            fogDepth = Snapshot(ref Optics.FogDepth, _target!.Width, _target.Height, normals: false);
            fogRange = DrawFogRange(pass, mesh, model, gpuMesh, graph!);
        }

        BindMaterialPass(pass, mesh, model, forceUnshaded, graph);
        if (backdrop != null)
        {
            pass.SetTexture("uShaderGraphSceneColor", backdrop, LinearClamp);
            pass.Set("uShaderGraphSceneColorAvailable", true);
        }
        if (optics)
        {
            pass.Set("uOpticsViewportOrigin", vec2.Zero);
            if (mesh.UsesScreenSpaceReflections && reflection is { } trace)
            {
                pass.Set("uReflectionTraceSettings", trace.Trace);
                pass.SetTexture("uFogRange", trace.Normals ?? _white.TextureView, PointClamp);
                pass.SetTexture("uFogSceneDepth", trace.Depth, PointClamp);
                pass.Set("uFogInverseViewProj", _viewProjection.Inverse);
            }
        }
        if (fog)
        {
            pass.Set("uFogVolumeMarch", true);
            pass.SetTexture("uFogRange", fogRange!, PointClamp);
            pass.SetTexture("uFogSceneDepth", fogDepth!, PointClamp);
            pass.Set("uFogOrigin", vec2.Zero);
            pass.Set("uFogInverseViewProj", _viewProjection.Inverse);
            pass.Set("uFogInvertFaces", mesh.CullFrontFaces);
            // Premultiplied in-scattered light over the scene; the medium writes no depth and both faces draw.
            pass.Draw(_commands, _target!.Framebuffer, VeldridFullscreenPass.BlendMode.Premultiplied, gpuMesh.VertexBuffer,
                gpuMesh.VertexCount, cull: FaceCullMode.None, fill: _wireframe ? PolygonFillMode.Wireframe : PolygonFillMode.Solid,
                writeAuxiliaryAttachments: false, issueDraw: false);
        }
        else
        {
            pass.Draw(_commands, _target!.Framebuffer, MaterialBlend(mesh), gpuMesh.VertexBuffer, gpuMesh.VertexCount,
                depthTest: !mesh.DepthTestDisabled,
                depthWrite: !mesh.DepthTestDisabled && !mesh.DepthWriteDisabled && !mesh.RequiresTranslucentPass,
                cull: FaceCulling(mesh), fill: _wireframe ? PolygonFillMode.Wireframe : PolygonFillMode.Solid,
                writeAuxiliaryAttachments: _writeAuxiliaryAttachments && !mesh.RequiresTranslucentPass, issueDraw: false);
        }
        gpuMesh.Draw(_commands);
        _hasDraws = true;
    }

    /// <summary>Everything the OpenGL mesh sets for a graph draw, with optics and fog inputs at their unavailable defaults.</summary>
    private void BindMaterialPass(VeldridFullscreenPass pass, Mesh mesh, mat4 model, bool forceUnshaded, ShaderGraphProgram? graph)
    {
        pass.ClearUniforms();
        BindSceneMaterial(pass, mesh, model, forceUnshaded);
        if (mesh.UsesDefaultWaterMaterial)
            pass.Set("uRtxWaterOptics", Mesh.WaterSurface.RtxOptics);
        pass.Set("uShaderGraphEnabled", graph != null ? 1 : 0);
        pass.Set("uShaderGraphFlags", graph?.Flags ?? 0);
        pass.SetTexture("uShaderGraphData", graph != null ? GetGraphData(graph) : _white.TextureView, PointClamp);
        pass.SetTexture("uShaderGraphSceneColor", _white.TextureView, LinearClamp);
        if (graph == null) return;
        pass.Set("uShaderGraphCount", graph.Count);
        pass.Set("uShaderGraphOutputStart", graph.OutputStart);
        pass.Set("uShaderGraphFrame", Mesh.EffectFrame);
        pass.Set("uShaderGraphView", _viewMatrix);
        pass.Set("uShaderGraphViewProj", _viewProjection);
        pass.Set("uShaderGraphBoundsMin", mesh.BoundsMin);
        pass.Set("uShaderGraphBoundsSize", mesh.BoundsMax - mesh.BoundsMin);
    }

    /// <summary>Copies the scene colour drawn so far, which optical surfaces and fog volumes sample behind themselves.</summary>
    private TextureView CaptureBackdrop()
    {
        EnsureSceneCleared();
        var optics = Optics;
        var color = _target!.ColorTexture;
        if (optics.Backdrop == null || optics.Backdrop.Width != color.Width || optics.Backdrop.Height != color.Height ||
            optics.Backdrop.Format != color.Format)
        {
            if (optics.BackdropView != null) _frameResources.Add(optics.BackdropView);
            if (optics.Backdrop != null) _frameResources.Add(optics.Backdrop);
            optics.Backdrop = _device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(color.Width, color.Height, 1, 1,
                color.Format, TextureUsage.Sampled));
            optics.BackdropView = _device.ResourceFactory.CreateTextureView(optics.Backdrop);
        }
        _commands.CopyTexture(color, optics.Backdrop);
        return optics.BackdropView!;
    }

    private (TextureView Depth, TextureView? Normals, vec4 Trace) CaptureReflection(bool needsPixelDepth)
    {
        int bounces = (int)_reflectionTrace.w;
        int divisor = needsPixelDepth ? 1 : _reflectionDivisor;
        uint width = Math.Max(1, (_target!.Width + (uint)divisor - 1) / (uint)divisor);
        uint height = Math.Max(1, (_target.Height + (uint)divisor - 1) / (uint)divisor);
        var depth = Snapshot(ref Optics.Reflection, width, height, normals: bounces > 1);
        return (depth, bounces > 1 ? Optics.Reflection!.ColorTextureViews[1] : null, _reflectionTrace);
    }

    /// <summary>Draws the scene depth (and optionally the normal attachment) into <paramref name="target"/> at its size.</summary>
    private TextureView Snapshot(ref VeldridFramebuffer? target, uint width, uint height, bool normals)
    {
        EnsureSceneCleared();
        if (target == null || target.Width != width || target.Height != height)
        {
            if (target != null) _frameResources.Add(target);
            target = new VeldridFramebuffer(_device, width, height, hasDepth: false, colorFormat: PixelFormat.R32_Float,
                additionalColorFormats: PixelFormat.R16_G16_B16_A16_Float);
        }
        var pass = _snapshotPass ??= new VeldridFullscreenPass(_device, "optics_snapshot.frag");
        pass.ClearUniforms();
        pass.SetTexture("uSceneDepth", _target!.DepthTextureView!, PointClamp);
        pass.SetTexture("uSceneNormals", _target.ColorTextureViews[3], PointClamp);
        pass.Set("uCopyNormals", normals);
        pass.Set("uSourceSize", new vec2(_target.Width, _target.Height));
        pass.Set("uTargetSize", new vec2(width, height));
        pass.Draw(_commands, target.Framebuffer);
        return target.ColorTextureView;
    }

    /// <summary>
    /// Records, per pixel, the distance to the nearest outward-facing (alpha, min) and farthest inward-facing (red, max)
    /// surface of a fog volume, which the march pass uses to find where camera rays enter and leave it.
    /// </summary>
    private TextureView DrawFogRange(VeldridFullscreenPass pass, Mesh mesh, mat4 model, VeldridMesh gpuMesh, ShaderGraphProgram graph)
    {
        ref var range = ref Optics.FogRange;
        if (range == null || range.Width != _target!.Width || range.Height != _target.Height)
        {
            if (range != null) _frameResources.Add(range);
            range = new VeldridFramebuffer(_device, _target!.Width, _target.Height, hasDepth: false,
                colorFormat: PixelFormat.R32_G32_B32_A32_Float);
        }
        _commands.SetFramebuffer(range.Framebuffer);
        _commands.ClearColorTarget(0, new RgbaFloat(0f, 0f, 0f, 1e30f));
        BindMaterialPass(pass, mesh, model, forceUnshaded: false, graph);
        pass.Set("uFogVolumeRangePass", true);
        pass.Set("uFogInvertFaces", mesh.CullFrontFaces);
        pass.Draw(_commands, range.Framebuffer, VeldridFullscreenPass.BlendMode.FogRange, gpuMesh.VertexBuffer,
            gpuMesh.VertexCount, cull: FaceCullMode.None, writeAuxiliaryAttachments: false, issueDraw: false);
        gpuMesh.Draw(_commands);
        return range.ColorTextureView;
    }

    private void ReleaseMaterialFrame()
    {
        _snapshotPass?.ReleaseFrame();
        foreach (var (pass, _) in _materialPasses.Values) pass.ReleaseFrame();
    }

    /// <summary>Runs once the previous submission completed, when no recorded command can still use these resources.</summary>
    private void TrimMaterialResources()
    {
        _materialFrame++;
        foreach (var (program, data) in _graphData.Where(pair => _materialFrame - pair.Value.LastUse > UnusedGraphDataFrames).ToArray())
        {
            data.Dispose();
            _graphData.Remove(program);
        }
        while (_materialPasses.Count > MaxMaterialPasses)
        {
            var oldest = _materialPasses.MinBy(pair => pair.Value.LastUse);
            oldest.Value.Pass.Dispose();
            _materialPasses.Remove(oldest.Key);
        }
    }

    private void DisposeMaterialResources()
    {
        // Pending compiles only produce bytecode; their results are dropped.
        _materialCompiles.Clear();
        _materialFailures.Clear();
        foreach (var (pass, _) in _materialPasses.Values) pass.Dispose();
        _materialPasses.Clear();
        foreach (var data in _graphData.Values) data.Dispose();
        _graphData.Clear();
        foreach (var optics in _optics) optics?.Dispose();
        Array.Clear(_optics);
        _snapshotPass?.Dispose();
        _snapshotPass = null;
        _pointClampSampler?.Dispose();
        _linearClampSampler?.Dispose();
        _pointClampSampler = _linearClampSampler = null;
    }
}
