using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.graphics;

internal static class GlTextureBridge
{
    internal static unsafe (byte[] Pixels, uint Width, uint Height, bool Linear) Read(GL gl, uint id)
    {
        using var state = new TransferState(gl, true, id);
        gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureWidth, out int width);
        gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureHeight, out int height);
        if (width <= 0 || height <= 0) throw new InvalidOperationException("Bridge texture has no level-zero storage.");
        gl.GetTexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, out int filter);
        var pixels = new byte[checked(width * height * 4)];
        fixed (byte* data = pixels) gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.UnsignedByte, data);
        return (pixels, (uint)width, (uint)height, filter == (int)GLEnum.Linear);
    }

    internal static unsafe void Write(GL gl, uint id, uint width, uint height, byte[] pixels, GLEnum type)
    {
        using var state = new TransferState(gl, false, id);
        gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureWidth, out int actualWidth);
        gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureHeight, out int actualHeight);
        if (width != actualWidth || height != actualHeight)
            throw new InvalidOperationException("Destination GL texture dimensions must match the completed scene.");
        fixed (byte* data = pixels) gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, 0, width, height, GLEnum.Rgba, type, data);
    }

    internal readonly struct TransferState : IDisposable
    {
        private readonly GL _gl;
        private readonly GLEnum _target;
        private readonly GLEnum[] _stores;
        private readonly int _binding, _buffer;
        private readonly int[] _previous;
        private static readonly GLEnum[] Pack = [GLEnum.PackAlignment, GLEnum.PackRowLength, GLEnum.PackSkipPixels, GLEnum.PackSkipRows];
        private static readonly GLEnum[] Unpack = [GLEnum.UnpackAlignment, GLEnum.UnpackRowLength, GLEnum.UnpackSkipPixels, GLEnum.UnpackSkipRows];

        internal TransferState(GL gl, bool read, uint? id = null)
        {
            if (id.HasValue && !gl.IsTexture(id.Value)) throw new ArgumentException($"No live OpenGL 2D texture for bridge ID {id}.", nameof(id));
            _gl = gl;
            _target = read ? GLEnum.PixelPackBuffer : GLEnum.PixelUnpackBuffer;
            _stores = read ? Pack : Unpack;
            _binding = gl.GetInteger(GLEnum.TextureBinding2D);
            _buffer = gl.GetInteger(read ? GLEnum.PixelPackBufferBinding : GLEnum.PixelUnpackBufferBinding);
            _previous = new int[_stores.Length];
            for (int i = 0; i < _stores.Length; i++) _previous[i] = gl.GetInteger(_stores[i]);
            if (id.HasValue) gl.BindTexture(GLEnum.Texture2D, id.Value);
            gl.BindBuffer(_target, 0);
            for (int i = 0; i < _stores.Length; i++) gl.PixelStore(_stores[i], i == 0 ? 1 : 0);
        }

        public void Dispose()
        {
            for (int i = 0; i < _stores.Length; i++) _gl.PixelStore(_stores[i], _previous[i]);
            _gl.BindBuffer(_target, (uint)_buffer);
            _gl.BindTexture(GLEnum.Texture2D, (uint)_binding);
        }
    }
}
