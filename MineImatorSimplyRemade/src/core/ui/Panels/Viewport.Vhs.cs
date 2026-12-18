using Shader = MineImatorSimplyRemade.core.mdl.Shader;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport
{
    private void ApplyVhsPass(uint sceneFbo, uint scratchFbo, uint scratchTexture,
        uint width, uint height, CameraSceneObject? camera)
    {
        if (Gl == null || camera == null || width == 0 || height == 0 ||
            sceneFbo == 0 || scratchFbo == 0 || scratchTexture == 0)
            return;

        foreach (var effect in camera.Effects)
        {
            if (!effect.Enabled || effect.Type != CameraEffectType.Vhs)
                continue;
            var settings = effect.Vhs;
            foreach (var control in VhsSettings.Controls)
                if (!float.IsFinite(settings.GetValue(control.Key)))
                    throw new InvalidDataException($"VHS {control.Key} must be finite.");
            if (VhsSettings.Controls.All(control => settings.GetValue(control.Key) == 0f))
                continue;
            if (_vhsShader == null)
            {
                var shader = new Shader(Gl);
                shader.CompileShader("edge.vert", "vhs.frag");
                Gl.GetProgram(shader.ShaderProgram, GLEnum.LinkStatus, out int linked);
                if (linked == 0)
                {
                    shader.Dispose();
                    throw new InvalidOperationException("VHS shader failed to link.");
                }
                _vhsShader = shader;
            }
            bool depthTest = Gl.IsEnabled(GLEnum.DepthTest);
            bool cullFace = Gl.IsEnabled(GLEnum.CullFace);
            bool blend = Gl.IsEnabled(GLEnum.Blend);
            Gl.BindFramebuffer(GLEnum.ReadFramebuffer, sceneFbo);
            Gl.ReadBuffer(GLEnum.ColorAttachment0);
            Gl.BindFramebuffer(GLEnum.DrawFramebuffer, scratchFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.BlitFramebuffer(0, 0, (int)width, (int)height, 0, 0, (int)width, (int)height,
                ClearBufferMask.ColorBufferBit, GLEnum.Nearest);
            Gl.BindFramebuffer(GLEnum.Framebuffer, sceneFbo);
            Gl.DrawBuffer(GLEnum.ColorAttachment0);
            Gl.Disable(GLEnum.DepthTest);
            Gl.Disable(GLEnum.CullFace);
            Gl.Disable(GLEnum.Blend);
            Gl.Viewport(0, 0, width, height);
            Gl.UseProgram(_vhsShader.ShaderProgram);
            Gl.ActiveTexture(GLEnum.Texture0);
            Gl.BindTexture(GLEnum.Texture2D, scratchTexture);
            Gl.Uniform1(_vhsShader.GetUniformLocation("uScene"), 0);
            Gl.Uniform2(_vhsShader.GetUniformLocation("uResolution"), (float)width, (float)height);
            Gl.Uniform1(_vhsShader.GetUniformLocation("uTime"), GetTimelineEffectTimeSeconds());
            Gl.Uniform1(_vhsShader.GetUniformLocation("uDistortion"), settings.Distortion / 100f);
            Gl.Uniform1(_vhsShader.GetUniformLocation("uNoise"), settings.Noise / 100f);
            Gl.Uniform1(_vhsShader.GetUniformLocation("uScanlines"), settings.Scanlines / 100f);
            Gl.Uniform1(_vhsShader.GetUniformLocation("uChromaShift"), settings.ChromaShift / 100f);
            Gl.BindVertexArray(_edgeVao);
            Gl.DrawArrays(GLEnum.Triangles, 0, 3);
            Gl.BindVertexArray(0);
            Gl.BindTexture(GLEnum.Texture2D, 0);
            if (depthTest) Gl.Enable(GLEnum.DepthTest);
            if (cullFace) Gl.Enable(GLEnum.CullFace);
            if (blend) Gl.Enable(GLEnum.Blend);
        }
    }
}