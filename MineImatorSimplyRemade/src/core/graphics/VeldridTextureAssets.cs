using System.Runtime.CompilerServices;
using Silk.NET.OpenGL;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

// GL names are compatibility aliases, not the source of the native asset's pixels.
internal sealed class VeldridTextureAssets : IDisposable
{
    private sealed class Asset(byte[] pixels, uint width, uint height, bool linear)
    {
        internal byte[]? Pixels = pixels;
        internal VeldridTexture? Texture;
        internal readonly uint Width = width, Height = height;
        internal readonly bool Linear = linear;
    }

    private static readonly ConditionalWeakTable<GL, VeldridTextureAssets> Stores = new();
    private readonly Dictionary<uint, Asset> _assets = [];
    private readonly List<VeldridTexture> _retired = [];
    private readonly HashSet<uint> _pendingGlDeletes = [];
    private readonly GraphicsDevice _device;
    private readonly GL _gl;

    internal VeldridTextureAssets(GraphicsDevice device, GL gl)
    {
        _device = device;
        _gl = gl;
        Stores.Add(gl, this);
    }

    internal static unsafe void Upload(GL gl, uint id, ReadOnlySpan<byte> pixels, uint width, uint height,
        bool linear = false, bool replacePixels = false)
    {
        if (width == 0 || height == 0 || pixels.Length != checked((int)(width * height * 4)))
            throw new ArgumentException("Expected one RGBA8 pixel per texture texel.", nameof(pixels));
        fixed (byte* data = pixels)
        {
            if (replacePixels)
                gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, 0, width, height, GLEnum.Rgba, GLEnum.UnsignedByte, data);
            else
                gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, width, height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, data);
        }
        if (!Stores.TryGetValue(gl, out var store)) return;
        store.Forget(id);
        store._assets.Add(id, new Asset(pixels.ToArray(), width, height, linear));
    }

    internal static void Delete(GL gl, uint id)
    {
        // A widget can delete its image after queuing it to ImGui, but before draw lists are consumed.
        // Delay recycling the compatibility name as well as the native image through that UI frame.
        if (Stores.TryGetValue(gl, out var store)) store._pendingGlDeletes.Add(id);
        else gl.DeleteTexture(id);
    }

    private void Forget(uint id)
    {
        if (_assets.Remove(id, out var asset) && asset.Texture != null)
            _retired.Add(asset.Texture);
    }

    internal bool TryResolve(uint id, out VeldridTexture texture, out bool linear)
    {
        if (_assets.TryGetValue(id, out var asset))
        {
            texture = asset.Texture ??= VeldridTexture.CreateFromRgbaBytes(_device, asset.Pixels!, asset.Width, asset.Height);
            asset.Pixels = null;
            linear = asset.Linear;
            return true;
        }
        texture = null!;
        linear = false;
        return false;
    }

    internal void ReleaseRetired()
    {
        if (_retired.Count == 0) return;
        _device.WaitForIdle();
        foreach (var texture in _retired) texture.Dispose();
        _retired.Clear();
    }

    internal void EndUiFrame()
    {
        foreach (var id in _pendingGlDeletes)
        {
            Forget(id);
            _gl.DeleteTexture(id);
        }
        _pendingGlDeletes.Clear();
        ReleaseRetired();
    }

    public void Dispose()
    {
        Stores.Remove(_gl);
        EndUiFrame();
        foreach (var asset in _assets.Values) asset.Texture?.Dispose();
        _assets.Clear();
    }
}
