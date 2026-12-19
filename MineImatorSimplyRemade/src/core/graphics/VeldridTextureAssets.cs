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
    internal sealed class CameraFeed(GraphicsDevice device, uint size, byte[] initial) : IDisposable
    {
        private VeldridTexture? _image;
        private Veldrid.Framebuffer? _framebuffer;
        private byte[]? _initial = initial;
        internal enum Writer { Synchronized, OpenGL, Veldrid }
        internal Writer Latest;

        internal VeldridTexture Image
        {
            get
            {
                if (_image != null) return _image;
                var texture = device.ResourceFactory.CreateTexture(TextureDescription.Texture2D(size, size, 1, 1,
                    Veldrid.PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled | TextureUsage.RenderTarget));
                try
                {
                    device.UpdateTexture(texture, _initial!, 0, 0, 0, size, size, 1, 0, 0);
                    _image = new VeldridTexture(device, texture);
                    _initial = null;
                    return _image;
                }
                catch { texture.Dispose(); throw; }
            }
        }

        internal Veldrid.Framebuffer Framebuffer => _framebuffer ??= device.ResourceFactory.CreateFramebuffer(
            new FramebufferDescription(null, Image.DeviceTexture));

        public void Dispose() { _framebuffer?.Dispose(); _image?.Dispose(); }
    }

    private readonly Dictionary<uint, CameraFeed> _feeds = [];
    private readonly List<IDisposable> _retired = [];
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
        if (_feeds.Remove(id, out var feed)) _retired.Add(feed);
        if (_assets.Remove(id, out var asset) && asset.Texture != null)
            _retired.Add(asset.Texture);
    }

    internal void RegisterFeed(uint id, uint size, byte[] initial) =>
        _feeds.Add(id, new CameraFeed(_device, size, initial));

    internal CameraFeed GetFeed(uint id) => _feeds[id];
    internal int FeedReadbacks { get; private set; }
    internal int FeedUploads { get; private set; }

    internal void SyncFeedsToGl(VeldridSceneRenderer renderer)
    {
        foreach (var id in _feeds.Keys) SyncFeedToGl(renderer, id);
    }

    internal void SyncFeedToGl(VeldridSceneRenderer renderer, uint id)
    {
        if (!_feeds.TryGetValue(id, out var feed) || feed.Latest != CameraFeed.Writer.Veldrid || _pendingGlDeletes.Contains(id)) return;
        renderer.CopyTextureToGl(feed.Image.DeviceTexture, id);
        feed.Latest = CameraFeed.Writer.Synchronized;
        FeedReadbacks++;
    }

    internal bool TryResolve(uint id, out VeldridTexture texture, out bool linear)
    {
        if (_feeds.TryGetValue(id, out var feed))
        {
            texture = feed.Image;
            linear = true;
            if (feed.Latest == CameraFeed.Writer.OpenGL)
            {
                var (pixels, width, height, _) = GlTextureBridge.Read(_gl, id);
                _device.UpdateTexture(texture.DeviceTexture, pixels, 0, 0, 0, width, height, 1, 0, 0);
                feed.Latest = CameraFeed.Writer.Synchronized;
                FeedUploads++;
            }
            return true;
        }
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
        foreach (var feed in _feeds.Values) feed.Dispose();
        _feeds.Clear();
        foreach (var asset in _assets.Values) asset.Texture?.Dispose();
        _assets.Clear();
    }
}
