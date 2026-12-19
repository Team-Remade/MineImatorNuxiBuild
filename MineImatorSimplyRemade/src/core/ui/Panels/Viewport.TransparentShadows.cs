using System;
using MineImatorSimplyRemade.core.mdl;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport
{
    private uint _shadowColorTex;
    private uint _shadowColorTextureSize;
    private readonly uint[] _pointShadowColorCubeTextures = new uint[MaxPointShadowLights];
    private readonly int[] _pointShadowColorTextureSizes = new int[MaxPointShadowLights];

    private uint _previewShadowColorTex;
    private uint _previewShadowColorTextureSize;
    private readonly uint[] _previewPointShadowColorCubeTextures = new uint[MaxPointShadowLights];
    private readonly int[] _previewPointShadowColorTextureSizes = new int[MaxPointShadowLights];

    private unsafe uint EnsureDirectionalShadowColorTexture(bool preview, uint size)
    {
        if (Gl == null)
            return 0;

        ref uint texture = ref (preview ? ref _previewShadowColorTex : ref _shadowColorTex);
        ref uint allocatedSize = ref (preview ? ref _previewShadowColorTextureSize : ref _shadowColorTextureSize);
        if (texture == 0)
            Gl.GenTextures(1, out texture);
        if (allocatedSize != size)
        {
            Gl.BindTexture(GLEnum.Texture2D, texture);
            Gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgb16f, size, size, 0,
                PixelFormat.Rgb, PixelType.HalfFloat, null);
            ConfigureTransparentShadowTexture2D();
            Gl.BindTexture(GLEnum.Texture2D, 0);
            allocatedSize = size;
            if (preview)
                _hasPreviewDirectionalShadowCache = false;
            else
                _hasDirectionalShadowCache = false;
        }
        return texture;
    }

    private unsafe uint EnsurePointShadowColorTexture(bool preview, int index, int size)
    {
        if (Gl == null || (uint)index >= MaxPointShadowLights)
            return 0;

        uint[] textures = preview ? _previewPointShadowColorCubeTextures : _pointShadowColorCubeTextures;
        int[] allocatedSizes = preview ? _previewPointShadowColorTextureSizes : _pointShadowColorTextureSizes;
        if (textures[index] == 0)
            Gl.GenTextures(1, out textures[index]);
        if (allocatedSizes[index] != size)
        {
            Gl.BindTexture(GLEnum.TextureCubeMap, textures[index]);
            for (int face = 0; face < 6; face++)
            {
                Gl.TexImage2D(GLEnum.TextureCubeMapPositiveX + face, 0, InternalFormat.Rgb16f,
                    (uint)size, (uint)size, 0, PixelFormat.Rgb, PixelType.HalfFloat, null);
            }
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(GLEnum.TextureCubeMap, 0);
            allocatedSizes[index] = size;
            if (preview)
                _hasPreviewPointShadowCache = false;
            else
                _hasPointShadowCache = false;
        }
        return textures[index];
    }

    private unsafe void ConfigureTransparentShadowTexture2D()
    {
        Gl!.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
        Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
        float[] borderColor = [1f, 1f, 1f, 1f];
        unsafe
        {
            fixed (float* borderPtr = borderColor)
                Gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureBorderColor, borderPtr);
        }
    }

    private void RenderShadowPassWithOptionalTransparency(uint framebuffer, GLEnum faceTarget,
        uint colorTexture, bool transparent, Action renderCasters)
    {
        if (Gl == null)
            return;

        Gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
        if (!transparent)
        {
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, faceTarget, 0, 0);
            Gl.DrawBuffer(GLEnum.None);
            Gl.ReadBuffer(GLEnum.None);
            Gl.DepthMask(true);
            Gl.Clear(ClearBufferMask.DepthBufferBit);
            renderCasters();
            return;
        }

        Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, faceTarget, colorTexture, 0);
        Gl.DrawBuffer(GLEnum.ColorAttachment0);
        Gl.ReadBuffer(GLEnum.ColorAttachment0);
        bool blendWasEnabled = Gl.IsEnabled(GLEnum.Blend);
        Gl.Disable(GLEnum.Blend);
        Gl.DepthMask(true);
        float[] clearColor = [1f, 1f, 1f, 1f];
        int previousShadowChannel = Mesh.TransparentShadowChannel;
        try
        {
            for (int channel = 0; channel < 3; channel++)
            {
                Gl.ColorMask(0, channel == 0, channel == 1, channel == 2, false);
                Gl.ClearBuffer(GLEnum.Color, 0, clearColor);
                Gl.Clear(ClearBufferMask.DepthBufferBit);
                Mesh.TransparentShadowChannel = channel;
                renderCasters();
            }
        }
        finally
        {
            Mesh.TransparentShadowChannel = previousShadowChannel;
            Gl.ColorMask(0, true, true, true, true);
            if (blendWasEnabled)
                Gl.Enable(GLEnum.Blend);
        }
    }

    private void ReleaseTransparentShadowTargets(bool preview)
    {
        if (Gl == null)
            return;

        uint directionalFbo = preview ? _previewShadowFbo : _shadowFbo;
        uint pointFbo = preview ? _previewPointShadowFbo : _pointShadowFbo;
        uint directionalTexture = preview ? _previewShadowColorTex : _shadowColorTex;
        uint[] pointTextures = preview ? _previewPointShadowColorCubeTextures : _pointShadowColorCubeTextures;
        bool hasTargets = directionalTexture != 0 || pointTextures.Any(texture => texture != 0);
        if (!hasTargets)
            return;

        int drawFramebuffer = Gl.GetInteger(GLEnum.DrawFramebufferBinding);
        int readFramebuffer = Gl.GetInteger(GLEnum.ReadFramebufferBinding);
        if (directionalTexture != 0 && directionalFbo != 0)
        {
            Gl.BindFramebuffer(GLEnum.Framebuffer, directionalFbo);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, 0, 0);
            Gl.DrawBuffer(GLEnum.None);
            Gl.ReadBuffer(GLEnum.None);
        }
        if (pointTextures.Any(texture => texture != 0) && pointFbo != 0)
        {
            Gl.BindFramebuffer(GLEnum.Framebuffer, pointFbo);
            Gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0,
                GLEnum.TextureCubeMapPositiveX, 0, 0);
            Gl.DrawBuffer(GLEnum.None);
            Gl.ReadBuffer(GLEnum.None);
        }
        Gl.BindFramebuffer(GLEnum.DrawFramebuffer, (uint)drawFramebuffer);
        Gl.BindFramebuffer(GLEnum.ReadFramebuffer, (uint)readFramebuffer);

        if (preview)
        {
            DeleteTransparentShadowTexture(ref _previewShadowColorTex);
            _previewShadowColorTextureSize = 0;
            for (int i = 0; i < _previewPointShadowColorCubeTextures.Length; i++)
            {
                DeleteTransparentShadowTexture(ref _previewPointShadowColorCubeTextures[i]);
                _previewPointShadowColorTextureSizes[i] = 0;
            }
            _hasPreviewDirectionalShadowCache = false;
            _hasPreviewPointShadowCache = false;
        }
        else
        {
            DeleteTransparentShadowTexture(ref _shadowColorTex);
            _shadowColorTextureSize = 0;
            for (int i = 0; i < _pointShadowColorCubeTextures.Length; i++)
            {
                DeleteTransparentShadowTexture(ref _pointShadowColorCubeTextures[i]);
                _pointShadowColorTextureSizes[i] = 0;
            }
            _hasDirectionalShadowCache = false;
            _hasPointShadowCache = false;
        }
    }

    private void DeleteTransparentShadowTexture(ref uint texture)
    {
        if (texture == 0)
            return;
        Gl?.DeleteTexture(texture);
        texture = 0;
    }
}