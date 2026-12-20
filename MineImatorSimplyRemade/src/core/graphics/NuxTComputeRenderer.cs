using System.Numerics;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.graphics;

public sealed class NuxTComputeRenderer : IDisposable
{
    private const int MaxRenderPixels = 8_388_608;
    private const int DispatchTileSize = 128;
    private const int MaxQueuedTileDispatches = 16;
    private const int MaxUploadChunkBytes = 8 * 1024 * 1024;
    private const int MaxUploadChunkRows = 64;
    private const int NodeBoundsTexture = 0;
    private const int NodeDataTexture = 1;
    private const int TriangleIndexTexture = 2;
    private const int GeometryTexture = 3;
    private const int TriangleMaterialTexture = 4;
    private const int MaterialTexture = 5;
    private const int MaterialTextureReferences = 6;
    private const int PointLightTexture = 7;
    private const int DirectionalLightTexture = 8;
    private const int TexturePixelsTexture = 9;
    private const int TlasBoundsTexture = 10;
    private const int TlasDataTexture = 11;
    private const int TlasInstanceIndexTexture = 12;
    private const int InstanceTransformTexture = 13;

    private const int InstanceInfoTexture = 14;

    // Rows of compiled shader graphs, then rows of path polylines; see shader_graph.glsl.
    private const int ShaderGraphTexture = 15;

    // 11 surface texels, then graph info, bounds minimum and frame, bounds size, and path rows (nuxt.comp).
    private const int MaterialStride = 17;
    private readonly uint[] _sceneTextures = new uint[16];
    private readonly int[] _textureWidths = new int[16];
    private readonly int _maxTextureSize;
    private readonly GL _gl = null!;
    private readonly VeldridNuxTCompute? _native;
    internal Veldrid.TextureView? NativeOutput => _native?.Output;
    internal bool IsNative => _native != null;
    private readonly string? _packagedCachePath;
    private uint _program;
    private NuxTShaderVariant _programVariant;
    private uint _accumulationTexture;
    private uint _outputTexture;
    private int _width;
    private int _height;
    private int _emitterCount, _emitterRow;
    private float _emitterWeight;
    private int _completedSamples;
    private NuxTScene? _scene;
    private NuxTScene? _failedScene;
    private NuxTCamera _camera;
    private NuxTSettings _settings;
    private bool _transparentBackground;
    private bool _hasRequest;
    private bool _disposed;
    private Task<DenoiseResult>? _denoisingTask;
    private int _denoiserGeneration;
    private int _denoisingTaskGeneration = -1;
    private int _denoisedGeneration = -1;
    private string _status = "Idle";
    private int _sceneGeometryUploadCount;
    private int _lightingTextureUploadCount;

    public static bool IsSupported(GL gl)
    {
        ArgumentNullException.ThrowIfNull(gl);
        int major = gl.GetInteger(GLEnum.MajorVersion);
        int minor = gl.GetInteger(GLEnum.MinorVersion);
        return major > 4 || major == 4 && minor >= 3;
    }

    public int CompletedSamples => _completedSamples;
    public string Status => _status;
    public uint OutputTexture => _outputTexture;
    internal uint ComputeProgram => _program;
    internal int SceneGeometryUploadCount => _sceneGeometryUploadCount;
    internal int LightingTextureUploadCount => _lightingTextureUploadCount;

    public NuxTComputeRenderer(GL gl, string? packagedCachePath = null)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        if (!IsSupported(gl))
            throw new NotSupportedException("NuxT GPU tracing requires an OpenGL 4.3 compute-capable context.");

        _maxTextureSize = gl.GetInteger(GLEnum.MaxTextureSize);
        _packagedCachePath = packagedCachePath;
    }

    internal NuxTComputeRenderer(VeldridNuxTPrograms programs)
    {
        _native = programs.CreateView();
        _maxTextureSize = _native.MaxSize;
    }

    public bool Render(NuxTScene scene, NuxTCamera camera, int width, int height, NuxTSettings settings,
        bool transparentBackground = false, bool completeImmediately = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(scene);
        if (width <= 0 || height <= 0 || width > _maxTextureSize || height > _maxTextureSize ||
            (long)width * height > MaxRenderPixels)
        {
            _status = "CPU fallback: render size exceeds GPU limit";
            return false;
        }

        camera = camera.Normalized();
        settings = settings.Normalized();
        bool sceneChanged = !ReferenceEquals(scene, _scene);
        bool geometryChanged = _scene is null ||
                               !ReferenceEquals(scene.GpuGeometryIdentity, _scene.GpuGeometryIdentity);
        if (ReferenceEquals(scene, _failedScene))
            return false;
        if (sceneChanged)
        {
            try
            {
                if (geometryChanged)
                    UploadScene(scene);
                else
                    UploadLighting(scene);
                if (_native == null && (_program == 0 || _programVariant != scene.ComputeVariant))
                {
                    _program = BuiltInShaderCatalog.PrepareComputeProgram(_gl, scene.ComputeVariant, out _,
                        packagedCachePath: _packagedCachePath);
                    _programVariant = scene.ComputeVariant;
                }

                _scene = scene;
            }
            catch (Exception exception) when (exception is InvalidOperationException or OverflowException
                                                  or OutOfMemoryException)
            {
                ReleaseSceneTextures();
                _scene = null;
                _hasRequest = false;
                _failedScene = scene;
                _status = $"CPU fallback: {exception.Message}";
                return false;
            }
        }

        bool requestChanged = sceneChanged || !_hasRequest || _width != width || _height != height ||
                              _camera != camera || _settings != settings ||
                              _transparentBackground != transparentBackground;
        if (requestChanged)
        {
            EnsureOutputTextures(width, height);
            _width = width;
            _height = height;
            _camera = camera;
            _settings = settings;
            _transparentBackground = transparentBackground;
            _completedSamples = 0;
            _denoiserGeneration++;
            _denoisedGeneration = -1;
            _hasRequest = true;
        }

        PollDenoising();
        if (_completedSamples >= settings.Samples)
        {
            CompleteDenoising(completeImmediately);
            return true;
        }

        int queuedTileDispatches = 0;
        do
        {
            DispatchSample(scene, camera, width, height, settings, _completedSamples, transparentBackground,
                completeImmediately, ref queuedTileDispatches);
            _completedSamples++;
        } while (completeImmediately && _completedSamples < settings.Samples);

        if (_completedSamples >= settings.Samples)
            CompleteDenoising(completeImmediately);
        else
            _status = _native == null ? "Tracing · GPU" : $"Tracing · GPU · {_native.Backend}";
        return true;
    }

    private void CompleteDenoising(bool completeImmediately)
    {
        if (!_settings.DenoiserEnabled)
        {
            _status = _native == null ? "Complete · GPU" : $"Complete · GPU · {_native.Backend}";
            return;
        }

        while (_denoisedGeneration != _denoiserGeneration)
        {
            PollDenoising();
            if (_denoisedGeneration == _denoiserGeneration)
                return;

            if (_denoisingTask is null)
            {
                try
                {
                    StartDenoising();
                }
                catch (Exception exception)
                {
                    _denoisedGeneration = _denoiserGeneration;
                    _status = $"Complete · GPU · Denoiser unavailable: {exception.Message}";
                    return;
                }
            }

            Task<DenoiseResult> task = _denoisingTask!;
            if (!completeImmediately && (_denoisingTaskGeneration != _denoiserGeneration || !task.IsCompleted))
            {
                _status = "Denoising · GPU";
                return;
            }

            if (completeImmediately)
            {
                try
                {
                    task.GetAwaiter().GetResult();
                }
                catch (Exception)
                {
                }
            }

            PollDenoising();
            if (_denoisingTask is not null && _denoisingTaskGeneration == _denoiserGeneration)
                return;
        }
    }

    private void StartDenoising()
    {
        float[] accumulation = ReadAccumulation();
        int pixelCount = checked(_width * _height);
        var linearRgb = new float[checked(pixelCount * 3)];
        var alpha = new float[pixelCount];
        for (int i = 0; i < pixelCount; i++)
        {
            int accumulationOffset = i * 4;
            float coveredSamples = _transparentBackground ? accumulation[accumulationOffset + 3] : _completedSamples;
            int colorOffset = i * 3;
            if (coveredSamples > 0f)
            {
                linearRgb[colorOffset] = accumulation[accumulationOffset] / coveredSamples;
                linearRgb[colorOffset + 1] = accumulation[accumulationOffset + 1] / coveredSamples;
                linearRgb[colorOffset + 2] = accumulation[accumulationOffset + 2] / coveredSamples;
            }

            alpha[i] = _transparentBackground
                ? accumulation[accumulationOffset + 3] / _completedSamples
                : 1f;
        }

        int width = _width;
        int height = _height;
        int generation = _denoiserGeneration;
        _denoisingTaskGeneration = generation;
        _denoisingTask = Task.Run(() =>
        {
            bool succeeded = NuxTDenoiser.TryDenoiseLinearRgb(linearRgb, width, height,
                out float[] filtered, out string? error);
            return new DenoiseResult(succeeded ? filtered : null, alpha, error);
        });
        _status = "Denoising · GPU";
    }

    private void PollDenoising()
    {
        Task<DenoiseResult>? task = _denoisingTask;
        if (task is null || !task.IsCompleted)
            return;

        int generation = _denoisingTaskGeneration;
        DenoiseResult result = default;
        string? error = null;
        try
        {
            result = task.GetAwaiter().GetResult();
            error = result.Error;
        }
        catch (Exception exception)
        {
            error = exception.Message;
        }

        _denoisingTask = null;
        if (generation != _denoiserGeneration)
            return;

        if (error is null && result.LinearRgb is not null)
        {
            try
            {
                UploadDenoisedOutput(result.LinearRgb, result.Alpha, _settings.Exposure);
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }
        }

        _denoisedGeneration = generation;
        _status = error is null
            ? "Complete · GPU · Denoised"
            : $"Complete · GPU · Denoiser unavailable: {error}";
    }

    private unsafe float[] ReadAccumulation()
    {
        if (_native != null) return _native.ReadAccumulation();
        var pixels = new float[checked(_width * _height * 4)];
        int previousTexture = _gl.GetInteger(GLEnum.TextureBinding2D);
        int previousPackBuffer = _gl.GetInteger(GLEnum.PixelPackBufferBinding);
        int previousPackAlignment = _gl.GetInteger(GLEnum.PackAlignment);
        int previousPackRowLength = _gl.GetInteger(GLEnum.PackRowLength);
        int previousPackSkipPixels = _gl.GetInteger(GLEnum.PackSkipPixels);
        int previousPackSkipRows = _gl.GetInteger(GLEnum.PackSkipRows);
        try
        {
            _gl.BindTexture(GLEnum.Texture2D, _accumulationTexture);
            _gl.BindBuffer(GLEnum.PixelPackBuffer, 0);
            _gl.PixelStore(GLEnum.PackAlignment, 1);
            _gl.PixelStore(GLEnum.PackRowLength, 0);
            _gl.PixelStore(GLEnum.PackSkipPixels, 0);
            _gl.PixelStore(GLEnum.PackSkipRows, 0);
            fixed (float* data = pixels)
                _gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.Float, data);
            return pixels;
        }
        finally
        {
            _gl.PixelStore(GLEnum.PackAlignment, previousPackAlignment);
            _gl.PixelStore(GLEnum.PackRowLength, previousPackRowLength);
            _gl.PixelStore(GLEnum.PackSkipPixels, previousPackSkipPixels);
            _gl.PixelStore(GLEnum.PackSkipRows, previousPackSkipRows);
            _gl.BindBuffer(GLEnum.PixelPackBuffer, (uint)previousPackBuffer);
            _gl.BindTexture(GLEnum.Texture2D, (uint)previousTexture);
        }
    }

    private unsafe void UploadDenoisedOutput(float[] linearRgb, float[] alpha, float exposure)
    {
        if (_native != null)
        {
            float[] output = new float[checked(_width * _height * 4)];
            for (int i = 0; i < alpha.Length; i++)
            {
                int sourceOffset = i * 3;
                int outputOffset = i * 4;
                output[outputOffset] = Math.Max(0f, linearRgb[sourceOffset] * exposure);
                output[outputOffset + 1] = Math.Max(0f, linearRgb[sourceOffset + 1] * exposure);
                output[outputOffset + 2] = Math.Max(0f, linearRgb[sourceOffset + 2] * exposure);
                output[outputOffset + 3] = alpha[i];
            }

            _native.WriteOutput(output);
            return;
        }

        byte[] rgba = new byte[checked(_width * _height * 4)];
        for (int i = 0; i < alpha.Length; i++)
        {
            int colorOffset = i * 3;
            int pixelOffset = i * 4;
            NuxTScene.WriteRgba(rgba, pixelOffset,
                new Vector3(linearRgb[colorOffset], linearRgb[colorOffset + 1], linearRgb[colorOffset + 2]), exposure);
            rgba[pixelOffset + 3] = (byte)Math.Clamp((int)MathF.Round(alpha[i] * 255f), 0, 255);
        }

        int previousTexture = _gl.GetInteger(GLEnum.TextureBinding2D);
        int previousUnpackBuffer = _gl.GetInteger(GLEnum.PixelUnpackBufferBinding);
        int previousUnpackAlignment = _gl.GetInteger(GLEnum.UnpackAlignment);
        int previousUnpackRowLength = _gl.GetInteger(GLEnum.UnpackRowLength);
        int previousUnpackSkipPixels = _gl.GetInteger(GLEnum.UnpackSkipPixels);
        int previousUnpackSkipRows = _gl.GetInteger(GLEnum.UnpackSkipRows);
        try
        {
            _gl.BindTexture(GLEnum.Texture2D, _outputTexture);
            _gl.BindBuffer(GLEnum.PixelUnpackBuffer, 0);
            _gl.PixelStore(GLEnum.UnpackAlignment, 1);
            _gl.PixelStore(GLEnum.UnpackRowLength, 0);
            _gl.PixelStore(GLEnum.UnpackSkipPixels, 0);
            _gl.PixelStore(GLEnum.UnpackSkipRows, 0);
            fixed (byte* data = rgba)
                _gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, 0, (uint)_width, (uint)_height,
                    GLEnum.Rgba, GLEnum.UnsignedByte, data);
        }
        finally
        {
            _gl.PixelStore(GLEnum.UnpackAlignment, previousUnpackAlignment);
            _gl.PixelStore(GLEnum.UnpackRowLength, previousUnpackRowLength);
            _gl.PixelStore(GLEnum.UnpackSkipPixels, previousUnpackSkipPixels);
            _gl.PixelStore(GLEnum.UnpackSkipRows, previousUnpackSkipRows);
            _gl.BindBuffer(GLEnum.PixelUnpackBuffer, (uint)previousUnpackBuffer);
            _gl.BindTexture(GLEnum.Texture2D, (uint)previousTexture);
        }
    }

    private readonly record struct DenoiseResult(float[]? LinearRgb, float[] Alpha, string? Error);

    private void UploadScene(NuxTScene scene)
    {
        if (_native != null)
        {
            UploadSceneData(scene);
            UploadLighting(scene);
            _sceneGeometryUploadCount++;
            return;
        }

        int previousActiveTexture = _gl.GetInteger(GLEnum.ActiveTexture);
        int previousTexture = _gl.GetInteger(GLEnum.TextureBinding2D);
        bool previousBindingWasSceneTexture = Array.IndexOf(_sceneTextures, (uint)previousTexture) >= 0;
        int previousUnpackBuffer = _gl.GetInteger(GLEnum.PixelUnpackBufferBinding);
        int previousUnpackAlignment = _gl.GetInteger(GLEnum.UnpackAlignment);
        int previousUnpackRowLength = _gl.GetInteger(GLEnum.UnpackRowLength);
        int previousUnpackSkipPixels = _gl.GetInteger(GLEnum.UnpackSkipPixels);
        int previousUnpackSkipRows = _gl.GetInteger(GLEnum.UnpackSkipRows);
        try
        {
            _gl.BindBuffer(GLEnum.PixelUnpackBuffer, 0);
            _gl.PixelStore(GLEnum.UnpackAlignment, 1);
            _gl.PixelStore(GLEnum.UnpackRowLength, 0);
            _gl.PixelStore(GLEnum.UnpackSkipPixels, 0);
            _gl.PixelStore(GLEnum.UnpackSkipRows, 0);
            UploadSceneData(scene);
            UploadLighting(scene);
            GLEnum error = _gl.GetError();
            if (error != GLEnum.NoError)
                throw new InvalidOperationException($"NuxT GPU data texture upload failed: {error}.");
            _sceneGeometryUploadCount++;
        }
        finally
        {
            _gl.PixelStore(GLEnum.UnpackAlignment, previousUnpackAlignment);
            _gl.PixelStore(GLEnum.UnpackRowLength, previousUnpackRowLength);
            _gl.PixelStore(GLEnum.UnpackSkipPixels, previousUnpackSkipPixels);
            _gl.PixelStore(GLEnum.UnpackSkipRows, previousUnpackSkipRows);
            _gl.BindBuffer(GLEnum.PixelUnpackBuffer, (uint)previousUnpackBuffer);
            _gl.BindTexture(GLEnum.Texture2D, previousBindingWasSceneTexture ? 0u : (uint)previousTexture);
            _gl.ActiveTexture((GLEnum)previousActiveTexture);
        }
    }

    private void UploadSceneData(NuxTScene scene)
    {
        ReleaseSceneTextures();
        NuxTTriangle[] triangles = scene.GpuTriangles;
        var materialIds = new Dictionary<NuxTMaterial, int>();
        var materials = new List<NuxTMaterial>();
        var triangleMaterials = new int[triangles.Length];
        var textureOffsets = new Dictionary<NuxTTexture, int>();
        var textures = new List<NuxTTexture>();
        long texturePixelCount = 0;

        for (int i = 0; i < triangles.Length; i++)
            triangleMaterials[i] = GetMaterialId(triangles[i].Material);

        int[] instanceMaterialIds = new int[scene.GpuInstanceCount];
        Array.Fill(instanceMaterialIds, -1);
        for (int i = 0; i < instanceMaterialIds.Length; i++)
            if (scene.GetGpuMaterialOverride(i) is { } material)
                instanceMaterialIds[i] = GetMaterialId(material);

        if (texturePixelCount > int.MaxValue)
            throw new InvalidOperationException("NuxT texture data exceeds the addressable GPU image range.");

        // Each distinct graph program is one row of the graph texture; resolved path polylines follow as rows.
        var graphRows = new Dictionary<ShaderGraphProgram, int>(ReferenceEqualityComparer.Instance);
        var graphPrograms = new List<ShaderGraphProgram>();
        var pathRows = new Dictionary<Vector3[], int>(ReferenceEqualityComparer.Instance);
        var pathPolylines = new List<Vector3[]>();
        foreach (NuxTMaterial material in materials)
        {
            if (material.ShaderGraph is not { } graph)
                continue;
            if (graphRows.TryAdd(graph.Program, graphPrograms.Count))
                graphPrograms.Add(graph.Program);
            foreach (Vector3[]? path in graph.Paths)
                if (path is { Length: NuxTShaderGraph.PathSamples } && pathRows.TryAdd(path, pathPolylines.Count))
                    pathPolylines.Add(path);
        }

        var graphTexels = new Vector4[materials.Count * 4];
        for (int i = 0; i < materials.Count; i++)
            GetGraphMaterialTexels(materials[i], graphRows, pathRows, graphPrograms.Count).CopyTo(graphTexels, i * 4);
        _hasVolumes = scene.ComputeVariant == NuxTShaderVariant.Volumes;
        _nativeVariant = _hasVolumes && graphPrograms.All(p => p.Count == 0)
            ? "ConstantVolumes"
            : scene.ComputeVariant.ToString();
        _graphOpcodes = 0;
        if (_native != null)
            foreach (var program in graphPrograms)
                _graphOpcodes |= program.Opcodes;

        int[] materialTextureReferences = new int[materials.Count * 12];
        Array.Fill(materialTextureReferences, -1);
        for (int i = 0; i < materials.Count; i++)
        {
            NuxTMaterial material = materials[i];
            WriteTextureReference(materialTextureReferences, i * 12, material.AlbedoTexture, textureOffsets);
            WriteTextureReference(materialTextureReferences, i * 12 + 4, material.EmissionTexture, textureOffsets);
            WriteTextureReference(materialTextureReferences, i * 12 + 8, material.AlphaTexture, textureOffsets);
        }

        int[] triangleIndices = scene.GpuTriangleIndices;
        int[] tlasInstanceIndices = scene.GpuInstanceIndices;
        UploadFloatTexture(NodeBoundsTexture, checked(scene.GpuNodeCount * 2), (index, row, offset) =>
        {
            NuxTBvhNode node = scene.GetGpuNode(index / 2);
            SetVector(row, offset, index % 2 == 0 ? node.Min : node.Max, 0f);
        });
        CheckUploadError("BVH bounds");
        UploadNodeData(NodeDataTexture, scene.GpuNodeCount, scene.GetGpuNode);
        CheckUploadError("BVH nodes");
        UploadIntTexture(TriangleIndexTexture, triangleIndices.Length, 1,
            (index, row, offset) => row[offset] = triangleIndices[index]);
        CheckUploadError("triangle indices");
        UploadFloatTexture(GeometryTexture, checked(triangles.Length * 8), (index, row, offset) =>
            SetVector(row, offset, GetTriangleGeometry(triangles[index / 8], index % 8)));
        CheckUploadError("triangle geometry");
        UploadIntTexture(TriangleMaterialTexture, triangleMaterials.Length, 1,
            (index, row, offset) => row[offset] = triangleMaterials[index]);
        CheckUploadError("triangle materials");
        UploadFloatTexture(MaterialTexture, checked(materials.Count * MaterialStride), (index, row, offset) =>
        {
            int material = index / MaterialStride, field = index % MaterialStride;
            SetVector(row, offset, field < 11
                ? GetMaterialValue(materials[material], field)
                : field < 15
                    ? graphTexels[material * 4 + field - 11]
                    : field == 15
                        ? materials[material].WaterWaves
                        : new Vector4(materials[material].WaterTransmissionTint, 0f));
        });
        CheckUploadError("materials");
        UploadGraphTexture(graphPrograms, pathPolylines, textureOffsets, scene.GpuEmitters, scene.GpuEmitterWeight);
        CheckUploadError("shader graphs");
        UploadIntTexture(MaterialTextureReferences, checked(materials.Count * 3), 4, (index, row, offset) =>
            Array.Copy(materialTextureReferences, index * 4, row, offset, 4));
        CheckUploadError("material texture references");
        UploadTexturePixels(textures, checked((int)texturePixelCount));
        CheckUploadError("texture pixels");

        UploadFloatTexture(TlasBoundsTexture, checked(scene.GpuTlasNodeCount * 2), (index, row, offset) =>
        {
            NuxTBvhNode node = scene.GetGpuTlasNode(index / 2);
            SetVector(row, offset, index % 2 == 0 ? node.Min : node.Max, 0f);
        });
        CheckUploadError("TLAS bounds");
        UploadNodeData(TlasDataTexture, scene.GpuTlasNodeCount, scene.GetGpuTlasNode);
        CheckUploadError("TLAS nodes");
        UploadIntTexture(TlasInstanceIndexTexture, tlasInstanceIndices.Length, 1,
            (index, row, offset) => row[offset] = tlasInstanceIndices[index]);
        CheckUploadError("TLAS instance indices");
        UploadFloatTexture(InstanceTransformTexture, checked(scene.GpuInstanceCount * 6), (index, row, offset) =>
        {
            NuxTGpuInstance instance = scene.GetGpuInstance(index / 6, instanceMaterialIds[index / 6]);
            Matrix4x4 matrix = index % 6 < 3 ? instance.Transform : instance.InverseTransform;
            SetVector(row, offset, GetInstanceTransformValue(matrix, index % 3));
        });
        CheckUploadError("instance transforms");
        UploadIntTexture(InstanceInfoTexture, scene.GpuInstanceCount, 4, (index, row, offset) =>
        {
            NuxTGpuInstance instance = scene.GetGpuInstance(index, instanceMaterialIds[index]);
            row[offset] = instance.RootNode;
            row[offset + 1] = instance.MaterialIndex;
            row[offset + 2] = 0;
            row[offset + 3] = 0;
        });
        CheckUploadError("instance info");

        _nodeCount = scene.GpuNodeCount;
        _triangleCount = triangles.Length;
        _tlasNodeCount = scene.GpuTlasNodeCount;
        _instanceCount = scene.GpuInstanceCount;

        void RegisterTexture(NuxTTexture? texture)
        {
            if (texture is null || textureOffsets.ContainsKey(texture))
                return;
            textureOffsets.Add(texture, checked((int)texturePixelCount));
            textures.Add(texture);
            texturePixelCount = checked(texturePixelCount + texture.Width * (long)texture.Height);
        }

        int GetMaterialId(NuxTMaterial material)
        {
            if (materialIds.TryGetValue(material, out int materialId))
                return materialId;
            materialId = materials.Count;
            materialIds.Add(material, materialId);
            materials.Add(material);
            RegisterTexture(material.AlbedoTexture);
            RegisterTexture(material.EmissionTexture);
            RegisterTexture(material.AlphaTexture);
            if (material.ShaderGraph is { } graph)
                foreach (var image in graph.Program.Images)
                    RegisterTexture(image.Texture);
            return materialId;
        }
    }

    private void UploadNodeData(int slot, int count, Func<int, NuxTBvhNode> get)
    {
        // The builder allocates parents before children, even in parallel. Thread the
        // forest right-first (the former stack order); each separate BLAS root exits at -1.
        int[] next = new int[count];
        Array.Fill(next, -1);
        UploadIntTexture(slot, count, 4, (i, row, offset) =>
        {
            var node = get(i);
            if (node.Count == 0)
            {
                next[node.Right] = node.Left;
                next[node.Left] = next[i];
            }

            row[offset] = node.Start;
            row[offset + 1] = node.Count;
            row[offset + 2] = next[i];
            row[offset + 3] = node.Right;
        });
    }

    private void UploadLighting(NuxTScene scene)
    {
        if (_native != null)
        {
            UploadLightingData(scene);
            return;
        }

        int previousActiveTexture = _gl.GetInteger(GLEnum.ActiveTexture);
        int previousTexture = _gl.GetInteger(GLEnum.TextureBinding2D);
        bool previousBindingWasSceneTexture = Array.IndexOf(_sceneTextures, (uint)previousTexture) >= 0;
        int previousUnpackBuffer = _gl.GetInteger(GLEnum.PixelUnpackBufferBinding);
        int previousUnpackAlignment = _gl.GetInteger(GLEnum.UnpackAlignment);
        int previousUnpackRowLength = _gl.GetInteger(GLEnum.UnpackRowLength);
        int previousUnpackSkipPixels = _gl.GetInteger(GLEnum.UnpackSkipPixels);
        int previousUnpackSkipRows = _gl.GetInteger(GLEnum.UnpackSkipRows);
        try
        {
            _gl.BindBuffer(GLEnum.PixelUnpackBuffer, 0);
            _gl.PixelStore(GLEnum.UnpackAlignment, 1);
            _gl.PixelStore(GLEnum.UnpackRowLength, 0);
            _gl.PixelStore(GLEnum.UnpackSkipPixels, 0);
            _gl.PixelStore(GLEnum.UnpackSkipRows, 0);
            UploadLightingData(scene);
        }
        finally
        {
            _gl.PixelStore(GLEnum.UnpackAlignment, previousUnpackAlignment);
            _gl.PixelStore(GLEnum.UnpackRowLength, previousUnpackRowLength);
            _gl.PixelStore(GLEnum.UnpackSkipPixels, previousUnpackSkipPixels);
            _gl.PixelStore(GLEnum.UnpackSkipRows, previousUnpackSkipRows);
            _gl.BindBuffer(GLEnum.PixelUnpackBuffer, (uint)previousUnpackBuffer);
            _gl.BindTexture(GLEnum.Texture2D, previousBindingWasSceneTexture ? 0u : (uint)previousTexture);
            _gl.ActiveTexture((GLEnum)previousActiveTexture);
        }
    }

    private bool _hasVolumes;
    private string _nativeVariant = nameof(NuxTShaderVariant.Basic);
    private ulong _graphOpcodes;

    private void UploadLightingData(NuxTScene scene)
    {
        ReleaseSceneTexture(PointLightTexture);
        ReleaseSceneTexture(DirectionalLightTexture);
        NuxTLight[] pointLights = scene.GpuLights;
        NuxTDirectionalLight[] directionalLights = scene.GpuDirectionalLights;
        UploadFloatTexture(PointLightTexture, checked(pointLights.Length * 4), (index, row, offset) =>
            SetVector(row, offset, GetPointLightValue(pointLights[index / 4], index % 4)));
        CheckUploadError("point lights");
        UploadFloatTexture(DirectionalLightTexture, checked(directionalLights.Length * 6), (index, row, offset) =>
            SetVector(row, offset, GetDirectionalLightValue(directionalLights[index / 6], index % 6)));
        CheckUploadError("directional lights");
        _pointLightCount = pointLights.Length;
        _directionalLightCount = directionalLights.Length;
        _lightingTextureUploadCount++;
    }

    private int _nodeCount;
    private int _triangleCount;
    private int _tlasNodeCount;
    private int _instanceCount;
    private int _pointLightCount;
    private int _directionalLightCount;

    private static Vector4 GetTriangleGeometry(NuxTTriangle triangle, int field) => field switch
    {
        0 => new Vector4(triangle.A, 0f),
        1 => new Vector4(triangle.B, 0f),
        2 => new Vector4(triangle.C, 0f),
        3 => new Vector4(triangle.NormalA, 0f),
        4 => new Vector4(triangle.NormalB, 0f),
        5 => new Vector4(triangle.NormalC, 0f),
        6 => new Vector4(triangle.UvA.X, triangle.UvA.Y, triangle.UvB.X, triangle.UvB.Y),
        _ => new Vector4(triangle.UvC.X, triangle.UvC.Y, 0f, 0f)
    };

    private static Vector4 GetMaterialValue(NuxTMaterial material, int field)
    {
        Vector2 repeat = material.TextureRepeat == default ? Vector2.One : material.TextureRepeat;
        return field switch
        {
            0 => new Vector4(material.Albedo, material.Alpha),
            1 => new Vector4(material.Emission, 0f),
            2 => new Vector4(material.Metallic, material.Roughness, material.AlphaClipThreshold,
                material.IsRtxWater ? 2f : material.WaterWaves.W > 0f ? 1f : 0f),
            3 => new Vector4(material.TextureOffset.X, material.TextureOffset.Y, repeat.X, repeat.Y),
            4 => new Vector4(material.TextureFrameScale, material.TextureFrameOffset,
                material.MirrorU ? 1f : 0f, material.MirrorV ? 1f : 0f),
            5 => new Vector4(material.AlphaClip ? 1f : 0f, material.Unlit ? 1f : 0f,
                material.EmissionIndirectOnly ? 1f : 0f, material.HasColorAdjustments ? 1f : 0f),
            6 => new Vector4(material.MultiplyHsv, material.Reflection),
            7 => new Vector4(material.AddRgb, material.Transmission),
            8 => new Vector4(material.AddHsv, material.Ior),
            9 => new Vector4(material.SubtractRgb, material.Specular),
            _ => new Vector4(material.SubtractHsv, material.RefractionDepth)
        };
    }

    // Texels 11 to 14 of a material: (graph row + 1, fog volume, translucent, time), (bounds minimum, frame),
    // (bounds size), and the absolute graph-texture row + 1 of each path slot.
    private static Vector4[] GetGraphMaterialTexels(NuxTMaterial material,
        Dictionary<ShaderGraphProgram, int> graphRows,
        Dictionary<Vector3[], int> pathRows, int graphCount)
    {
        if (material.ShaderGraph is not { } graph)
            return [Vector4.Zero, Vector4.Zero, Vector4.Zero, Vector4.Zero];
        Span<float> paths = stackalloc float[4];
        for (int slot = 0; slot < Math.Min(4, graph.Paths.Count); slot++)
            if (graph.Paths[slot] is { } path && pathRows.TryGetValue(path, out int row))
                paths[slot] = graphCount + row + 1;
        return
        [
            new Vector4(graphRows[graph.Program] + 1, graph.IsVolume ? 1f : 0f, graph.Translucent ? 1f : 0f,
                graph.Time),
            new Vector4(graph.BoundsMin, graph.Frame),
            new Vector4(graph.BoundsSize, 0f),
            new Vector4(paths[0], paths[1], paths[2], paths[3])
        ];
    }

    private unsafe void UploadGraphTexture(List<ShaderGraphProgram> programs, List<Vector3[]> paths,
        Dictionary<NuxTTexture, int> textureOffsets, NuxTGpuEmitter[] emitters, float emitterWeight)
    {
        const int width = ShaderGraph.MaxDataTexels;
        _emitterRow = programs.Count + paths.Count;
        _emitterCount = emitters.Length;
        _emitterWeight = emitterWeight;
        int rows = Math.Max(1, _emitterRow + (emitters.Length + width - 1) / width);
        if (rows > _maxTextureSize || width > _maxTextureSize)
            throw new InvalidOperationException("NuxT shader graphs exceed the GPU 2D texture dimensions.");
        float[] texels = new float[checked(width * rows * 4)];
        for (int row = 0; row < programs.Count; row++)
        {
            var program = programs[row];
            Array.Copy(program.Data, 0, texels, row * width * 4, program.Data.Length);
            for (int slot = 0; slot < program.Images.Length; slot++)
            {
                var texture = program.Images[slot].Texture;
                int pixel = textureOffsets[texture];
                int reference = (row * width + width - 1 - slot) * 4;
                // Split the atlas offset so both halves remain exact in the float texture.
                SetVector(texels, reference, new Vector4(pixel & 65535, texture.Width, texture.Height, pixel >> 16));
            }
        }

        for (int path = 0; path < paths.Count; path++)
        {
            int offset = (programs.Count + path) * width * 4;
            for (int i = 0; i < paths[path].Length; i++)
                SetVector(texels, offset + i * 4, paths[path][i], 0f);
        }

        for (int i = 0; i < emitters.Length; i++)
        {
            int offset = (_emitterRow * width + i) * 4;
            SetVector(texels, offset, new Vector4(emitters[i].TriangleIndex, emitters[i].InstanceIndex,
                emitters[i].CumulativeWeight, 0f));
        }

        _textureWidths[ShaderGraphTexture] = width;
        if (_native != null)
        {
            _native.Allocate(ShaderGraphTexture, width, rows, Veldrid.PixelFormat.R32_G32_B32_A32_Float);
            _native.Upload(ShaderGraphTexture, 0, width, rows, texels);
            return;
        }

        _gl.GenTextures(1, out _sceneTextures[ShaderGraphTexture]);
        _gl.BindTexture(GLEnum.Texture2D, _sceneTextures[ShaderGraphTexture]);
        fixed (float* pointer = texels)
            _gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba32f, (uint)width, (uint)rows, 0, GLEnum.Rgba,
                GLEnum.Float, pointer);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
    }

    private static Vector4 GetPointLightValue(NuxTLight light, int field) => field switch
    {
        0 => new Vector4(light.Position, 0f),
        1 => new Vector4(light.Direction, light.RealisticFalloff ? 1f : 0f),
        2 => new Vector4(light.Color, light.Energy),
        _ => new Vector4(light.Range, light.SpotInnerCosine, light.SpotOuterCosine, light.CastShadows ? 1f : 0f)
    };

    private static Vector4 GetDirectionalLightValue(NuxTDirectionalLight light, int field) => field switch
    {
        0 => new Vector4(light.DirectionToLight, 0f),
        1 => new Vector4(light.Radiance, 0f),
        2 => new Vector4(light.CastShadows ? 1f : 0f, light.IsArea ? 1f : 0f, light.Range, 0f),
        3 => new Vector4(light.Position, light.HalfWidth),
        4 => new Vector4(light.Right, light.HalfHeight),
        _ => new Vector4(light.Up, 0f)
    };

    private static Vector4 GetInstanceTransformValue(Matrix4x4 matrix, int field) => field switch
    {
        0 => new Vector4(matrix.M11, matrix.M21, matrix.M31, matrix.M41),
        1 => new Vector4(matrix.M12, matrix.M22, matrix.M32, matrix.M42),
        _ => new Vector4(matrix.M13, matrix.M23, matrix.M33, matrix.M43)
    };

    private static void WriteTextureReference(int[] references, int offset, NuxTTexture? texture,
        Dictionary<NuxTTexture, int> offsets)
    {
        if (texture is null)
            return;
        references[offset] = offsets[texture];
        references[offset + 1] = texture.Width;
        references[offset + 2] = texture.Height;
        references[offset + 3] = 0;
    }

    private unsafe void UploadFloatTexture(int slot, int texelCount, Action<int, float[], int> writeTexel)
    {
        int width = CreateDataTexture(slot, texelCount, InternalFormat.Rgba32f, GLEnum.Rgba, GLEnum.Float);
        int height = GetTextureHeight(texelCount, width);
        int rowsPerBatch = GetUploadRowsPerBatch(width, sizeof(float) * 4);
        for (int y = 0; y < height && y * width < texelCount; y += rowsPerBatch)
        {
            int rows = Math.Min(rowsPerBatch, height - y);
            float[] batch = new float[checked(width * rows * 4)];
            int texelStart = checked(y * width);
            int texels = Math.Min(checked(width * rows), texelCount - texelStart);
            for (int i = 0; i < texels; i++)
                writeTexel(texelStart + i, batch, i * 4);
            UploadRows(slot, y, width, rows, GLEnum.Rgba, GLEnum.Float, batch);
        }
    }

    private unsafe void UploadIntTexture(int slot, int texelCount, int components, Action<int, int[], int> writeTexel)
    {
        int width = CreateDataTexture(slot, texelCount,
            components == 1 ? InternalFormat.R32i : InternalFormat.Rgba32i,
            components == 1 ? GLEnum.RedInteger : GLEnum.RgbaInteger, GLEnum.Int);
        int height = GetTextureHeight(texelCount, width);
        int rowsPerBatch = GetUploadRowsPerBatch(width, sizeof(int) * components);
        for (int y = 0; y < height && y * width < texelCount; y += rowsPerBatch)
        {
            int rows = Math.Min(rowsPerBatch, height - y);
            int[] batch = new int[checked(width * rows * components)];
            int texelStart = checked(y * width);
            int texels = Math.Min(checked(width * rows), texelCount - texelStart);
            for (int i = 0; i < texels; i++)
                writeTexel(texelStart + i, batch, i * components);
            UploadRows(slot, y, width, rows, components == 1 ? GLEnum.RedInteger : GLEnum.RgbaInteger, GLEnum.Int,
                batch);
        }
    }

    private unsafe void UploadTexturePixels(List<NuxTTexture> textures, int pixelCount)
    {
        int width = CreateDataTexture(TexturePixelsTexture, pixelCount, InternalFormat.Rgba8, GLEnum.Rgba,
            GLEnum.UnsignedByte);
        int height = GetTextureHeight(pixelCount, width);
        int rowsPerBatch = GetUploadRowsPerBatch(width, 4);
        int textureIndex = 0;
        int sourcePixel = 0;
        for (int y = 0; y < height && y * width < pixelCount; y += rowsPerBatch)
        {
            int rows = Math.Min(rowsPerBatch, height - y);
            byte[] batch = new byte[checked(width * rows * 4)];
            int batchPixelCount = Math.Min(checked(width * rows), pixelCount - y * width);
            int batchPixel = 0;
            while (batchPixel < batchPixelCount)
            {
                NuxTTexture texture = textures[textureIndex];
                int texturePixelCount = texture.Pixels.Length / 4;
                int copyPixels = Math.Min(batchPixelCount - batchPixel, texturePixelCount - sourcePixel);
                System.Buffer.BlockCopy(texture.Pixels, sourcePixel * 4, batch, batchPixel * 4, copyPixels * 4);
                batchPixel += copyPixels;
                sourcePixel += copyPixels;
                if (sourcePixel == texturePixelCount)
                {
                    textureIndex++;
                    sourcePixel = 0;
                }
            }

            UploadRows(TexturePixelsTexture, y, width, rows, GLEnum.Rgba, GLEnum.UnsignedByte, batch);
        }
    }

    private unsafe void UploadRows<T>(int slot, int y, int width, int rows, GLEnum format, GLEnum type, T[] data)
        where T : unmanaged
    {
        if (_native != null)
        {
            _native.Upload(slot, y, width, rows, data);
            return;
        }

        _gl.BindTexture(GLEnum.Texture2D, _sceneTextures[slot]);
        fixed (T* pointer = data)
            _gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, y, (uint)width, (uint)rows, format, type, pointer);
    }

    private static int GetUploadRowsPerBatch(int width, int bytesPerTexel) =>
        Math.Max(1, Math.Min(MaxUploadChunkRows, MaxUploadChunkBytes / checked(width * bytesPerTexel)));

    private void CheckUploadError(string stage)
    {
        if (_native != null) return; // Veldrid reports failures at the operation itself.
        GLEnum error = _gl.GetError();
        if (error != GLEnum.NoError)
            throw new InvalidOperationException($"NuxT {stage} texture upload failed: {error}.");
    }

    private unsafe int CreateDataTexture(int slot, int texelCount, InternalFormat internalFormat, GLEnum format,
        GLEnum type)
    {
        (int width, int height) = GetTextureDimensions(texelCount);
        _textureWidths[slot] = width;
        if (_native != null)
        {
            _native.Allocate(slot, width, height, internalFormat switch
            {
                InternalFormat.Rgba32f => Veldrid.PixelFormat.R32_G32_B32_A32_Float,
                InternalFormat.Rgba32i => Veldrid.PixelFormat.R32_G32_B32_A32_SInt,
                InternalFormat.R32i => Veldrid.PixelFormat.R32_SInt,
                InternalFormat.Rgba8 => Veldrid.PixelFormat.R8_G8_B8_A8_UNorm,
                _ => throw new ArgumentOutOfRangeException(nameof(internalFormat))
            });
            return width;
        }

        _gl.GenTextures(1, out _sceneTextures[slot]);
        _gl.BindTexture(GLEnum.Texture2D, _sceneTextures[slot]);
        _gl.TexImage2D(GLEnum.Texture2D, 0, internalFormat, (uint)width, (uint)height, 0, format, type, null);
        GLEnum error = _gl.GetError();
        if (error != GLEnum.NoError)
            throw new InvalidOperationException($"NuxT texture {slot} allocation ({width}x{height}) failed: {error}.");
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return width;
    }

    private (int Width, int Height) GetTextureDimensions(int texelCount)
    {
        long count = Math.Max(1, texelCount);
        if (_maxTextureSize <= 0 || count > (long)_maxTextureSize * _maxTextureSize)
            throw new InvalidOperationException("NuxT scene exceeds the GPU 2D texture dimensions.");
        int width = Math.Min(_maxTextureSize, (int)Math.Ceiling(Math.Sqrt(count)));
        return (width, checked((int)((count + width - 1) / width)));
    }

    private static int GetTextureHeight(int texelCount, int width) =>
        checked((int)((Math.Max(1L, texelCount) + width - 1) / width));

    private void ReleaseSceneTextures()
    {
        for (int i = 0; i < _sceneTextures.Length; i++)
            ReleaseSceneTexture(i);
    }

    private void ReleaseSceneTexture(int slot)
    {
        if (_native != null)
        {
            _native.Release(slot);
            return;
        }

        if (_sceneTextures[slot] != 0)
            _gl.DeleteTexture(_sceneTextures[slot]);
        _sceneTextures[slot] = 0;
        _textureWidths[slot] = 1;
    }

    private static void SetVector(float[] values, int offset, Vector3 value, float w)
    {
        values[offset] = value.X;
        values[offset + 1] = value.Y;
        values[offset + 2] = value.Z;
        values[offset + 3] = w;
    }

    private static void SetVector(float[] values, int offset, Vector4 value)
    {
        values[offset] = value.X;
        values[offset + 1] = value.Y;
        values[offset + 2] = value.Z;
        values[offset + 3] = value.W;
    }

    private unsafe void EnsureOutputTextures(int width, int height)
    {
        if (_native != null)
        {
            _native.Resize(width, height);
            return;
        }

        if (_accumulationTexture != 0 && _width == width && _height == height)
            return;

        if (_accumulationTexture != 0)
            _gl.DeleteTexture(_accumulationTexture);
        if (_outputTexture != 0)
            _gl.DeleteTexture(_outputTexture);
        _gl.GenTextures(1, out _accumulationTexture);
        _gl.GenTextures(1, out _outputTexture);
        int previousTexture = _gl.GetInteger(GLEnum.TextureBinding2D);
        try
        {
            _gl.BindTexture(GLEnum.Texture2D, _accumulationTexture);
            _gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba32f, (uint)width, (uint)height, 0,
                GLEnum.Rgba, GLEnum.Float, null);
            _gl.BindTexture(GLEnum.Texture2D, _outputTexture);
            _gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba32f, (uint)width, (uint)height, 0,
                GLEnum.Rgba, GLEnum.Float, null);
            foreach (uint texture in new[] { _accumulationTexture, _outputTexture })
            {
                _gl.BindTexture(GLEnum.Texture2D, texture);
                _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Linear);
                _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Linear);
                _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            }
        }
        finally
        {
            _gl.BindTexture(GLEnum.Texture2D, (uint)previousTexture);
        }
    }

    private void DispatchSample(NuxTScene scene, NuxTCamera camera, int width, int height, NuxTSettings settings,
        int sampleIndex, bool transparentBackground, bool completeImmediately, ref int queuedTileDispatches)
    {
        if (_native != null)
        {
            _native.Dispatch(_nativeVariant, _graphOpcodes, new VeldridNuxTCompute.Parameters
            {
                Width = width, Height = height, Sample = sampleIndex, Seed = settings.Seed,
                Bounces = settings.MaxBounces,
                Transparent = transparentBackground ? 1 : 0, Nodes = _nodeCount, Triangles = _triangleCount,
                TlasNodes = _tlasNodeCount, Instances = _instanceCount, Points = _pointLightCount,
                Directions = _directionalLightCount,
                Exposure = settings.Exposure, Fov = camera.VerticalFovRadians, Position = camera.Position,
                Forward = camera.Forward,
                Right = camera.Right, Up = camera.Up, Near = camera.NearClip, Far = camera.FarClip,
                Environment = scene.EnvironmentColor,
                Ambient = scene.AmbientLight,
                HasVolumes = _hasVolumes ? 1 : 0, MaxSteps = settings.VolumeMaxSteps,
                LightSamples = settings.VolumeLightSamples,
                VolumeShadows = settings.VolumeShadows ? 1 : 0, StepSize = settings.VolumeStepSize,
                EmitterCount = _emitterCount, EmitterRow = _emitterRow, EmitterWeight = _emitterWeight,
                HdrOutput = 1
            }, _textureWidths, DispatchTileSize, MaxQueuedTileDispatches);
            return;
        }

        _gl.UseProgram(_program);
        for (int i = 0; i < _sceneTextures.Length; i++)
        {
            _gl.ActiveTexture((GLEnum)((int)GLEnum.Texture0 + i));
            _gl.BindTexture(GLEnum.Texture2D, _sceneTextures[i]);
        }

        _gl.BindImageTexture(0, _accumulationTexture, 0, false, 0, GLEnum.ReadWrite, InternalFormat.Rgba32f);
        _gl.BindImageTexture(1, _outputTexture, 0, false, 0, GLEnum.WriteOnly, InternalFormat.Rgba32f);
        SetUniform("uNodeBounds", NodeBoundsTexture);
        SetUniform("uNodeData", NodeDataTexture);
        SetUniform("uTriangleIndices", TriangleIndexTexture);
        SetUniform("uGeometry", GeometryTexture);
        SetUniform("uTriangleMaterials", TriangleMaterialTexture);
        SetUniform("uMaterials", MaterialTexture);
        SetUniform("uMaterialTextureRefs", MaterialTextureReferences);
        SetUniform("uPointLights", PointLightTexture);
        SetUniform("uDirectionalLights", DirectionalLightTexture);
        SetUniform("uTexturePixels", TexturePixelsTexture);
        SetUniform("uTlasBounds", TlasBoundsTexture);
        SetUniform("uTlasData", TlasDataTexture);
        SetUniform("uTlasInstanceIndices", TlasInstanceIndexTexture);
        SetUniform("uInstanceTransforms", InstanceTransformTexture);
        SetUniform("uInstanceInfo", InstanceInfoTexture);
        SetUniform("uNodeBoundsWidth", _textureWidths[NodeBoundsTexture]);
        SetUniform("uNodeDataWidth", _textureWidths[NodeDataTexture]);
        SetUniform("uTriangleIndicesWidth", _textureWidths[TriangleIndexTexture]);
        SetUniform("uGeometryWidth", _textureWidths[GeometryTexture]);
        SetUniform("uTriangleMaterialsWidth", _textureWidths[TriangleMaterialTexture]);
        SetUniform("uMaterialsWidth", _textureWidths[MaterialTexture]);
        SetUniform("uMaterialTextureRefsWidth", _textureWidths[MaterialTextureReferences]);
        SetUniform("uPointLightsWidth", _textureWidths[PointLightTexture]);
        SetUniform("uDirectionalLightsWidth", _textureWidths[DirectionalLightTexture]);
        SetUniform("uTexturePixelsWidth", _textureWidths[TexturePixelsTexture]);
        SetUniform("uTlasBoundsWidth", _textureWidths[TlasBoundsTexture]);
        SetUniform("uTlasDataWidth", _textureWidths[TlasDataTexture]);
        SetUniform("uTlasInstanceIndicesWidth", _textureWidths[TlasInstanceIndexTexture]);
        SetUniform("uInstanceTransformsWidth", _textureWidths[InstanceTransformTexture]);
        SetUniform("uInstanceInfoWidth", _textureWidths[InstanceInfoTexture]);
        SetUniform("uWidth", width);
        SetUniform("uHeight", height);
        SetUniform("uSampleIndex", sampleIndex);
        SetUniform("uTransparentBackground", transparentBackground ? 1 : 0);
        SetUniform("uSeed", settings.Seed);
        SetUniform("uMaxBounces", settings.MaxBounces);
        SetUniform("uNodeCount", _nodeCount);
        SetUniform("uTriangleCount", _triangleCount);
        SetUniform("uTlasNodeCount", _tlasNodeCount);
        SetUniform("uInstanceCount", _instanceCount);
        SetUniform("uPointLightCount", _pointLightCount);
        SetUniform("uDirectionalLightCount", _directionalLightCount);
        SetUniform("uExposure", settings.Exposure);
        SetUniform("uFov", camera.VerticalFovRadians);
        SetUniform("uCameraPosition", camera.Position);
        SetUniform("uCameraForward", camera.Forward);
        SetUniform("uCameraRight", camera.Right);
        SetUniform("uCameraUp", camera.Up);
        SetUniform("uCameraNearClip", camera.NearClip);
        SetUniform("uCameraFarClip", camera.FarClip);
        SetUniform("uEnvironment", scene.EnvironmentColor);
        SetUniform("uAmbient", scene.AmbientLight);
        SetUniform("uShaderGraphData", ShaderGraphTexture);
        SetUniform("uEmitterCount", _emitterCount);
        SetUniform("uEmitterRow", _emitterRow);
        SetUniform("uEmitterWeight", _emitterWeight);
        SetUniform("uHdrOutput", 0);
        SetUniform("uHasVolumes", _hasVolumes ? 1 : 0);
        SetUniform("uVolumeStepSize", settings.VolumeStepSize);
        SetUniform("uVolumeMaxSteps", settings.VolumeMaxSteps);
        SetUniform("uVolumeLightSamples", settings.VolumeLightSamples);
        SetUniform("uVolumeShadows", settings.VolumeShadows ? 1 : 0);
        int tileOriginLocation = _gl.GetUniformLocation(_program, "uTileOrigin");
        for (int tileY = 0; tileY < height; tileY += DispatchTileSize)
        for (int tileX = 0; tileX < width; tileX += DispatchTileSize)
        {
            _gl.Uniform2(tileOriginLocation, tileX, tileY);
            int tileWidth = Math.Min(DispatchTileSize, width - tileX);
            int tileHeight = Math.Min(DispatchTileSize, height - tileY);
            _gl.DispatchCompute((uint)((tileWidth + 7) / 8), (uint)((tileHeight + 7) / 8), 1);
            _gl.MemoryBarrier((uint)(GLEnum.ShaderImageAccessBarrierBit | GLEnum.TextureFetchBarrierBit));
            if (completeImmediately && ++queuedTileDispatches >= MaxQueuedTileDispatches)
            {
                _gl.Finish();
                queuedTileDispatches = 0;
            }
        }
    }

    private void SetUniform(string name, int value) => _gl.Uniform1(_gl.GetUniformLocation(_program, name), value);
    private void SetUniform(string name, float value) => _gl.Uniform1(_gl.GetUniformLocation(_program, name), value);

    private void SetUniform(string name, Vector3 value) =>
        _gl.Uniform3(_gl.GetUniformLocation(_program, name), value.X, value.Y, value.Z);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_native != null)
        {
            _native.Dispose();
            _status = "Disposed";
            return;
        }

        // The compute program is shared with startup warmup and retained for the OpenGL context lifetime.
        ReleaseSceneTextures();
        if (_accumulationTexture != 0)
            _gl.DeleteTexture(_accumulationTexture);
        if (_outputTexture != 0)
            _gl.DeleteTexture(_outputTexture);
        _status = "Disposed";
    }
}