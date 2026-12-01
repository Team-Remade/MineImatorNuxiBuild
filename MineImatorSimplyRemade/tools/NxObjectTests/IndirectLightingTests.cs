using System.Reflection;
using System.Text.Json;
using GlmSharp;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using Silk.NET.GLFW;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static void IndirectLightingSettings(Fixture fixture)
    {
        var defaults = JsonSerializer.Deserialize<ProjectRenderSettings>("{}", AppJsonContext.Default.ProjectRenderSettings)!;
        var panel = new PropertiesPanel();
        panel.LoadProjectSettingsFromManifest(new ProjectManifest { Settings = defaults });
        Equal(1, panel.IndirectLightingBounces, "Old projects use one bounce");
        Equal(1, panel.IndirectLightingResolutionDivisor, "Old projects use Full resolution");

        var manifest = new ProjectManifest();
        panel.IndirectLightingBounces = 3;
        panel.IndirectLightingResolutionDivisor = 4;
        panel.WriteProjectSettingsToManifest(manifest);
        string json = JsonSerializer.Serialize(manifest, AppJsonContext.Default.ProjectManifest);
        var reloaded = new PropertiesPanel();
        reloaded.LoadProjectSettingsFromManifest(JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectManifest)!);
        Equal(3, reloaded.IndirectLightingBounces, "Bounce count round-trips");
        Equal(4, reloaded.IndirectLightingResolutionDivisor, "Quarter resolution round-trips");

        manifest.Settings.IndirectLightingBounces = 20;
        manifest.Settings.IndirectLightingResolutionDivisor = 3;
        reloaded.LoadProjectSettingsFromManifest(manifest);
        Equal(4, reloaded.IndirectLightingBounces, "Bounce count is bounded");
        Equal(1, reloaded.IndirectLightingResolutionDivisor, "Unknown resolution restores Full");
    }

    private static unsafe void IndirectLightingGraphics()
    {
        using var glfw = Glfw.GetApi();
        Check(glfw.Init(), "GLFW initialization");
        glfw.WindowHint(WindowHintBool.Visible, false);
        glfw.WindowHint(WindowHintInt.ContextVersionMajor, 3);
        glfw.WindowHint(WindowHintInt.ContextVersionMinor, 3);
        glfw.WindowHint(WindowHintOpenGlProfile.OpenGlProfile, OpenGlProfile.Core);
        var window = glfw.CreateWindow(65, 49, "Indirect lighting regression", null, null);
        Check(window != null, "OpenGL 3.3 context");
        try
        {
            glfw.MakeContextCurrent(window);
            using var gl = GL.GetApi(glfw.GetProcAddress);
            const uint width = 65, height = 49;
            var viewport = new Viewport { Gl = gl };
            viewport.InitFramebuffer(width, height);
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                uint Field(string name) => (uint)typeof(Viewport).GetField(name, flags)!.GetValue(viewport)!;
                var render = typeof(Viewport).GetMethod("ApplyIndirectLightingPassGeneric", flags)!;
                object combined = Enum.Parse(typeof(Viewport).GetNestedType("RenderedPassMode", BindingFlags.NonPublic)!, "Combined");
                const float fov = MathF.PI / 3f;
                const float near = 0.1f, far = 50f;
                float aspect = (float)width / height;
                var projection = mat4.Perspective(fov, aspect, near, far);
                var depth = new float[width * height];
                var albedo = new float[depth.Length * 4];
                var radiance = new float[albedo.Length];
                var scene = new byte[albedo.Length];

                // Project the depth/material buffers of an open-front box with a red emitter on its left wall.
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int pixel = y * (int)width + x;
                    int rgba = pixel * 4;
                    scene[rgba + 3] = 90;
                    if (x < 5)
                    {
                        depth[pixel] = 1f;
                        continue;
                    }
                    float dx = (2f * (x + 0.5f) / width - 1f) * MathF.Tan(fov / 2f) * aspect;
                    float dy = (2f * (y + 0.5f) / height - 1f) * MathF.Tan(fov / 2f);
                    float side = 1f / MathF.Abs(dx);
                    float distance = MathF.Min(4.5f, MathF.Min(side, 0.8f / MathF.Abs(dy)));
                    depth[pixel] = (far - far * near / distance) / (far - near);
                    albedo[rgba] = albedo[rgba + 1] = albedo[rgba + 2] = 0.8f;
                    albedo[rgba + 3] = 1f;
                    if (dx < 0f && distance == side) radiance[rgba] = 1f;
                }

                void Upload(uint texture, PixelFormat format, PixelType type, void* data)
                {
                    gl.BindTexture(GLEnum.Texture2D, texture);
                    gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, 0, width, height, format, type, data);
                }
                fixed (float* data = depth) Upload(Field("_depthTex"), PixelFormat.DepthComponent, PixelType.Float, data);
                fixed (float* data = albedo) Upload(Field("_giAlbedoTex"), PixelFormat.Rgba, PixelType.Float, data);
                fixed (float* data = radiance) Upload(Field("_giRadianceTex"), PixelFormat.Rgba, PixelType.Float, data);

                var settings = new PropertiesPanel { IndirectLightingPrecision = 1f };
                byte[] Render(int bounces, int divisor)
                {
                    settings.IndirectLightingBounces = bounces;
                    settings.IndirectLightingResolutionDivisor = divisor;
                    fixed (byte* data = scene) Upload(Field("_colorTex"), PixelFormat.Rgba, PixelType.UnsignedByte, data);
                    render.Invoke(viewport, [Field("_fbo"), Field("_colorTex"), Field("_depthTex"), Field("_glowPingFbo"),
                        width, height, Field("_giAlbedoTex"), Field("_giRadianceTex"), projection, settings, combined, false]);

                    object targets = typeof(Viewport).GetField("_indirectTargets", flags)!.GetValue(viewport)!;
                    foreach (string field in new[] { "Texture", "PingTexture" })
                    {
                        gl.BindTexture(GLEnum.Texture2D, (uint)targets.GetType().GetField(field)!.GetValue(targets)!);
                        gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureWidth, out int actualWidth);
                        gl.GetTexLevelParameter(GLEnum.Texture2D, 0, GLEnum.TextureHeight, out int actualHeight);
                        Equal(((int)width + divisor - 1) / divisor, actualWidth, "GI texture width at requested resolution");
                        Equal(((int)height + divisor - 1) / divisor, actualHeight, "GI texture height at requested resolution");
                    }

                    var result = new byte[scene.Length];
                    gl.BindTexture(GLEnum.Texture2D, Field("_colorTex"));
                    fixed (byte* data = result) gl.GetTexImage(GLEnum.Texture2D, 0, PixelFormat.Rgba, PixelType.UnsignedByte, data);
                    Equal(GLEnum.NoError, gl.GetError(), "Indirect lighting has no GL errors");
                    for (int i = 0; i < depth.Length; i++)
                    {
                        Equal((byte)90, result[i * 4 + 3], "Indirect lighting preserves full-resolution alpha");
                        if (depth[i] == 1f) Equal((byte)0, result[i * 4], "Indirect light does not bleed into sky pixels");
                    }
                    return result;
                }

                static int RedSum(byte[] pixels) => pixels.Where((_, i) => i % 4 == 0).Sum(pixel => (int)pixel);
                byte[] first = Render(1, 1);
                Check(RedSum(first) > 1000, "The emitter lights other visible surfaces");
                Check(RedSum(Render(2, 1)) > RedSum(first) + 100, "A second bounce adds reflected radiance");
                Check(RedSum(Render(3, 2)) > 1000, "Half resolution still produces indirect light");
                Check(RedSum(Render(4, 4)) > 1000, "Quarter resolution still produces indirect light");
                Check(first.SequenceEqual(Render(1, 1)), "Returning to Full and one bounce restores the original pixels");
            }
            finally { viewport.DisposeFramebufferResources(); }
        }
        finally
        {
            glfw.DestroyWindow(window);
            glfw.Terminate();
        }
    }
}
