using System.Numerics;
using System.Reflection;
using System.Text.Json;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using Silk.NET.OpenGL;
using Shader = MineImatorSimplyRemade.core.mdl.Shader;

internal static partial class Program
{
    private static unsafe void TransparentShadowSettings(Fixture fixture)
    {
        var bendBoundsMesh = new Mesh(null!)
        {
            BoundingSphereCenter = vec3.Zero,
            BoundingSphereRadius = 1f,
            GpuBend = new() { Pivot = new vec3(0f, 0f, 3f), Angle = new vec3(0f, 90f, 0f) }
        };
        var (bendBoundsCenter, bendBoundsRadius) = bendBoundsMesh.GetShadowBounds();
        Equal(new vec3(0f, 0f, 3f), bendBoundsCenter, "Bent shadow bounds center on the bend pivot");
        Check(bendBoundsRadius >= 4f * 1.405f,
            "Bent shadow bounds include rotation and maximum bend scale around a distant pivot");
        bendBoundsMesh.GpuBend!.Angle = vec3.Zero;
        Equal((vec3.Zero, 1f), bendBoundsMesh.GetShadowBounds(), "Unbent shadow bounds preserve the mesh bounds");

        mat4 shearedTransform = mat4.Identity;
        shearedTransform.m00 = 1.41421356f;
        shearedTransform.m01 = -1.41421356f;
        shearedTransform.m10 = 0.70710678f;
        shearedTransform.m11 = 0.70710678f;
        float maxColumnLength = MathF.Max(
            new vec3(shearedTransform.m00, shearedTransform.m10, shearedTransform.m20).Length,
            MathF.Max(
                new vec3(shearedTransform.m01, shearedTransform.m11, shearedTransform.m21).Length,
                new vec3(shearedTransform.m02, shearedTransform.m12, shearedTransform.m22).Length));
        float maxObservedStretch = 0f;
        for (int step = 0; step < 360; step++)
        {
            float angle = step * (MathF.PI / 180f);
            vec3 direction = new(MathF.Cos(angle), MathF.Sin(angle), 0f);
            maxObservedStretch = MathF.Max(maxObservedStretch,
                (shearedTransform * new vec4(direction, 0f)).xyz.Length);
        }
        float conservativeScale = (float)typeof(Viewport).GetMethod("GetConservativeTransformScale",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [shearedTransform])!;
        Check(maxColumnLength < maxObservedStretch && conservativeScale >= maxObservedStretch,
            $"Shadow bounds conservatively scale spheres through parent-scale/child-rotation shear " +
            $"(column {maxColumnLength:F3}, observed {maxObservedStretch:F3}, bound {conservativeScale:F3})");

        var defaults = JsonSerializer.Deserialize("{}", AppJsonContext.Default.ProjectRenderSettings)!;
        Check(!defaults.TransparentShadows, "Old projects keep transparent shadows disabled");

        var manifest = new ProjectManifest();
        new PropertiesPanel { TransparentShadows = true }.WriteProjectSettingsToManifest(manifest);
        string json = JsonSerializer.Serialize(manifest, AppJsonContext.Default.ProjectManifest);
        var restored = JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectManifest)!;
        var panel = new PropertiesPanel();
        panel.LoadProjectSettingsFromManifest(restored);
        Check(panel.TransparentShadows, "Transparent shadows round-trip through project settings");
        panel.LoadProjectSettingsFromManifest(new ProjectManifest());
        Check(!panel.TransparentShadows, "New projects reset transparent shadows");

        var viewport = new Viewport { PropertiesPanel = panel };
        var signature = typeof(Viewport).GetMethod("ComputeShadowCacheSignature",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (bool pointLights in new[] { false, true })
        {
            panel.TransparentShadows = false;
            int before = (int)signature.Invoke(viewport, [viewport.SceneObjects, pointLights])!;
            panel.TransparentShadows = true;
            int after = (int)signature.Invoke(viewport, [viewport.SceneObjects, pointLights])!;
            Check(before != after, $"Transparent-shadow toggle invalidates {(pointLights ? "point" : "directional")} cache");
        }

        var previousContext = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new Vector2(400f, 160f);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            var controls = typeof(PropertiesPanel).GetMethod("RenderTransparentShadowSetting",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var controlPanel = new PropertiesPanel { ShadowsEnabled = true };
            Vector2 mouse = new(-100f, -100f);
            Vector2 itemMin = default;
            Vector2 itemMax = default;
            void Frame(bool mouseDown = false)
            {
                io.AddMousePosEvent(mouse.X, mouse.Y);
                io.AddMouseButtonEvent(0, mouseDown);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(new Vector2(10f, 10f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(300f, 120f), ImGuiCond.Always);
                ImGui.Begin("Transparent shadow checkbox test");
                controls.Invoke(controlPanel, null);
                itemMin = ImGui.GetItemRectMin();
                itemMax = ImGui.GetItemRectMax();
                ImGui.End();
                ImGui.Render();
            }

            Frame();
            Check(itemMax.X > itemMin.X && itemMax.Y > itemMin.Y, "Transparent Shadows checkbox is rendered");
            mouse = (itemMin + itemMax) * 0.5f;
            Frame();
            Frame(true);
            Frame();
            Check(controlPanel.TransparentShadows, "Clicking the enabled checkbox turns transparent shadows on");

            controlPanel.ShadowsEnabled = false;
            controlPanel.TransparentShadows = false;
            Frame();
            mouse = (itemMin + itemMax) * 0.5f;
            Frame();
            Frame(true);
            Frame();
            Check(!controlPanel.TransparentShadows, "The checkbox stays disabled when shadows are off");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previousContext);
        }
    }

    private static unsafe void TransparentShadowGraphics()
    {
        var glContext = SdlGlContext.TryCreate("Transparent shadows regression", 64, 64);
        Check(glContext != null, "OpenGL 3.3 context");

        bool previousTransparentShadows = Mesh.TransparentShadowsEnabled;
        int previousShadowChannel = Mesh.TransparentShadowChannel;
        try
        {
            using var gl = glContext!.CreateGL();
            using var shadowShader = new Shader(gl);
            shadowShader.CompileShader("shadow_depth.vert", "shadow_depth.frag");
            using var pointShadowShader = new Shader(gl);
            pointShadowShader.CompileShader("point_shadow_depth.vert", "point_shadow_depth.frag");
            using var sceneShader = new Shader(gl);
            sceneShader.CompileShader("simple.vert", "simple.frag");
            foreach (var shader in new[] { shadowShader, pointShadowShader, sceneShader })
            {
                gl.GetProgram(shader.ShaderProgram, GLEnum.LinkStatus, out int linked);
                Check(linked == 1, "Transparent-shadow shader links: " + gl.GetProgramInfoLog(shader.ShaderProgram));
            }

            const int size = 64;
            uint framebuffer = gl.GenFramebuffer();
            uint colorTexture = gl.GenTexture();
            uint depthTexture = gl.GenTexture();
            uint redTexture = 0;
            uint clearMaskTexture = 0;
            gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
            gl.BindTexture(GLEnum.Texture2D, colorTexture);
            gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgb16f, size, size, 0,
                PixelFormat.Rgb, PixelType.HalfFloat, null);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, colorTexture, 0);
            gl.BindTexture(GLEnum.Texture2D, depthTexture);
            gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.DepthComponent32f, size, size, 0,
                PixelFormat.DepthComponent, PixelType.Float, null);
            gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Texture2D, depthTexture, 0);
            gl.DrawBuffer(GLEnum.ColorAttachment0);
            gl.ReadBuffer(GLEnum.ColorAttachment0);
            Equal(GLEnum.FramebufferComplete, gl.CheckFramebufferStatus(GLEnum.Framebuffer), "Transparent-shadow test framebuffer");
            gl.Viewport(0, 0, size, size);
            gl.Enable(GLEnum.DepthTest);
            gl.DepthFunc(GLEnum.Less);
            gl.Disable(GLEnum.Blend);

            using var surface = MakeShadowQuad(gl, 0f);
            using var farSurface = MakeShadowQuad(gl, 0.2f);
            using var nearSurface = MakeShadowQuad(gl, -0.2f);
            redTexture = CreateRgbaTexture(gl, 255, 0, 0, 255);
            clearMaskTexture = CreateRgbaTexture(gl, 255, 255, 255, 0);

            void ClearTarget()
            {
                gl.ColorMask(0, true, true, true, true);
                gl.ClearColor(1f, 1f, 1f, 1f);
                gl.ClearDepth(1f);
                gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            }

            float[] ReadColor()
            {
                float[] pixels = new float[size * size * 3];
                gl.ReadBuffer(GLEnum.ColorAttachment0);
                fixed (float* data = pixels)
                    gl.ReadPixels(0, 0, size, size, PixelFormat.Rgb, PixelType.Float, data);
                return pixels;
            }

            float[] ReadDepth()
            {
                float[] pixels = new float[size * size];
                fixed (float* data = pixels)
                    gl.ReadPixels(0, 0, size, size, PixelFormat.DepthComponent, PixelType.Float, data);
                return pixels;
            }

            float[] RenderChannels(Mesh mesh, bool transparent, bool point = false)
            {
                ClearTarget();
                Mesh.TransparentShadowsEnabled = transparent;
                for (int channel = 0; channel < 3; channel++)
                {
                    gl.ColorMask(0, channel == 0, channel == 1, channel == 2, false);
                    gl.Clear(ClearBufferMask.DepthBufferBit);
                    Mesh.TransparentShadowChannel = channel;
                    if (point)
                        mesh.RenderPointShadow(pointShadowShader, mat4.Identity, mat4.Identity, new vec3(0f, 0f, -1f), 4f);
                    else
                        mesh.RenderShadow(shadowShader, mat4.Identity, mat4.Identity);
                }
                Mesh.TransparentShadowChannel = -1;
                gl.ColorMask(0, true, true, true, true);
                return ReadColor();
            }

            float ChannelMean(float[] pixels, int channel)
            {
                double sum = 0;
                int count = 0;
                for (int y = 8; y < size - 8; y++)
                for (int x = 8; x < size - 8; x++)
                {
                    sum += pixels[(y * size + x) * 3 + channel];
                    count++;
                }
                return (float)(sum / count);
            }

            // Legacy mode keeps fractional object alpha opaque in the depth-only shadow map.
            surface.Alpha = 0.5f;
            surface.BlendColor = new vec4(1f, 1f, 1f, 0f);
            ClearTarget();
            Mesh.TransparentShadowsEnabled = false;
            surface.RenderShadow(shadowShader, mat4.Identity, mat4.Identity);
            float[] legacyDepth = ReadDepth();
            Check(legacyDepth[(size / 2) * size + size / 2] < 0.51f,
                "Disabled transparent shadows preserve opaque depth-only coverage");

            // Neutral partial opacity shares one stable coverage pattern across RGB.
            surface.Alpha = 0.5f;
            surface.BlendColor = new vec4(1f);
            surface.TextureId = 0;
            surface.AlphaMaskTextureId = 0;
            surface.Albedo = new vec3(1f);
            float[] neutral = RenderChannels(surface, transparent: true);
            Near(ChannelMean(neutral, 0), ChannelMean(neutral, 1), "Neutral transparent material keeps equal R/G transmission");
            Near(ChannelMean(neutral, 1), ChannelMean(neutral, 2), "Neutral transparent material keeps equal G/B transmission");
            Check(ChannelMean(neutral, 0) > 0.5f && ChannelMean(neutral, 0) < 1f,
                "Partial opacity produces fractional shadow coverage");
            float[] repeated = RenderChannels(surface, transparent: true);
            Check(neutral.SequenceEqual(repeated), "Transparent-shadow coverage is deterministic across redraws");

            surface.Alpha = 0f;
            float[] fullyTransparent = RenderChannels(surface, transparent: true);
            Near(1f, ChannelMean(fullyTransparent, 0), "Zero opacity leaves the red shadow channel clear");
            Near(1f, ChannelMean(fullyTransparent, 1), "Zero opacity leaves the green shadow channel clear");
            Near(1f, ChannelMean(fullyTransparent, 2), "Zero opacity leaves the blue shadow channel clear");

            surface.Alpha = 1f;
            float[] opaque = RenderChannels(surface, transparent: true);
            Near(0.5f, ChannelMean(opaque, 0), "Full opacity blocks red light");
            Near(0.5f, ChannelMean(opaque, 1), "Full opacity blocks green light");
            Near(0.5f, ChannelMean(opaque, 2), "Full opacity blocks blue light");

            // The texture's red color transmits red light while attenuating green and blue.
            surface.Alpha = 0.5f;
            surface.TextureId = redTexture;
            float[] tinted = RenderChannels(surface, transparent: true);
            Check(ChannelMean(tinted, 0) > ChannelMean(tinted, 1) + 0.1f &&
                  ChannelMean(tinted, 0) > ChannelMean(tinted, 2) + 0.1f,
                "Textured red glass produces a red-tinted shadow");

            surface.Alpha = 1f;
            surface.PbrEnabled = true;
            surface.Transmission = 1f;
            float[] transmitted = RenderChannels(surface, transparent: true);
            Check(ChannelMean(transmitted, 0) > ChannelMean(transmitted, 1) + 0.1f,
                "PBR transmission lets the stained-glass color filter direct shadows");
            surface.PbrEnabled = false;
            surface.Transmission = 0f;

            surface.Alpha = 1f;
            surface.AlphaMaskTextureId = clearMaskTexture;
            float[] masked = RenderChannels(surface, transparent: true);
            Near(1f, ChannelMean(masked, 0), "Separate alpha mask removes transparent-shadow coverage");
            Near(1f, ChannelMean(masked, 1), "Separate alpha mask applies to every color channel");

            // A partially transmitting near caster must expose a farther opaque caster per channel.
            farSurface.Alpha = 1f;
            farSurface.Albedo = new vec3(1f);
            nearSurface.Alpha = 0.5f;
            nearSurface.Albedo = new vec3(1f, 0f, 0f);
            ClearTarget();
            Mesh.TransparentShadowsEnabled = true;
            for (int channel = 0; channel < 3; channel++)
            {
                gl.ColorMask(0, channel == 0, channel == 1, channel == 2, false);
                gl.Clear(ClearBufferMask.DepthBufferBit);
                Mesh.TransparentShadowChannel = channel;
                farSurface.RenderShadow(shadowShader, mat4.Identity, mat4.Identity);
                nearSurface.RenderShadow(shadowShader, mat4.Identity, mat4.Identity);
            }
            Mesh.TransparentShadowChannel = -1;
            gl.ColorMask(0, true, true, true, true);
            float[] layered = ReadColor();
            int center = (size / 2 * size + size / 2) * 3;
            Check(layered[center] > 0.39f && layered[center] < 0.61f,
                "Red channel keeps the farther blocker where the near red glass transmits");
            Near(0.4f, layered[center + 1], "Opaque overlap blocks green behind the near surface");
            Near(0.4f, layered[center + 2], "Opaque overlap blocks blue behind the near surface");

            // Exercise the same point-shadow shader used by point and spot-light cubemaps.
            nearSurface.TextureId = redTexture;
            nearSurface.AlphaMaskTextureId = 0;
            float[] point = RenderChannels(nearSurface, transparent: true, point: true);
            Check(ChannelMean(point, 0) > ChannelMean(point, 1) + 0.1f,
                "Point/spot shadow shader writes colored transmission");

            var viewport = new Viewport { Gl = gl };
            var ensureDirectional = typeof(Viewport).GetMethod("EnsureDirectionalShadowColorTexture",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var ensurePoint = typeof(Viewport).GetMethod("EnsurePointShadowColorTexture",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var renderShadowPass = typeof(Viewport).GetMethod("RenderShadowPassWithOptionalTransparency",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var releaseShadowTargets = typeof(Viewport).GetMethod("ReleaseTransparentShadowTargets",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            uint mainDirectional = (uint)ensureDirectional.Invoke(viewport, [false, (uint)size])!;
            nearSurface.Alpha = 0.5f;
            Action drawNear = () => nearSurface.RenderShadow(shadowShader, mat4.Identity, mat4.Identity);
            renderShadowPass.Invoke(viewport,
                [framebuffer, GLEnum.Texture2D, mainDirectional, true, drawNear]);
            float[] productionPass = ReadColor();
            Check(ChannelMean(productionPass, 0) > ChannelMean(productionPass, 1) + 0.1f,
                "Production framebuffer helper renders independent tinted channels");
            renderShadowPass.Invoke(viewport,
                [framebuffer, GLEnum.Texture2D, 0u, false, drawNear]);
            Check(ReadDepth()[(size / 2) * size + size / 2] < 0.51f,
                "Production disabled path detaches color output and retains depth coverage");
            renderShadowPass.Invoke(viewport,
                [framebuffer, GLEnum.Texture2D, 0u, false, (Action)(() => { })]);
            Near(1f, ReadDepth()[(size / 2) * size + size / 2],
                "Depth-only pass clears old shadow depth before drawing casters");
            releaseShadowTargets.Invoke(viewport, [false]);
            Equal(0u, (uint)typeof(Viewport).GetField("_shadowColorTex",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewport)!,
                "Disabling transparent shadows releases the main RGB target");

            uint directionalPreview = (uint)ensureDirectional.Invoke(viewport, [true, 16u])!;
            uint directionalPreviewResized = (uint)ensureDirectional.Invoke(viewport, [true, 32u])!;
            Check(directionalPreview != 0 && directionalPreview == directionalPreviewResized,
                "Preview directional target is reused when resized");
            Equal(32u, (uint)typeof(Viewport).GetField("_previewShadowColorTextureSize",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewport)!, "Preview directional target size updates");
            uint pointPreview = (uint)ensurePoint.Invoke(viewport, [true, 0, size])!;
            gl.BindTexture(GLEnum.TextureCubeMap, 0);
            uint pointDepthCube = gl.GenTexture();
            gl.BindTexture(GLEnum.TextureCubeMap, pointDepthCube);
            for (int face = 0; face < 6; face++)
                gl.TexImage2D(GLEnum.TextureCubeMapPositiveX + face, 0, InternalFormat.DepthComponent32f,
                    size, size, 0, PixelFormat.DepthComponent, PixelType.Float, null);
            gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(GLEnum.TextureCubeMap, GLEnum.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
            gl.BindFramebuffer(GLEnum.Framebuffer, framebuffer);
            var pointFace = GLEnum.TextureCubeMapPositiveX;
            gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.DepthAttachment, pointFace, pointDepthCube, 0);
            uint pointPreviewResized = (uint)ensurePoint.Invoke(viewport, [true, 0, 32])!;
            Check(pointPreview != 0 && pointPreview == pointPreviewResized,
                "Preview point target is reused when resized");
            uint pointPreviewFinal = (uint)ensurePoint.Invoke(viewport, [true, 0, size])!;
            Equal(size, ((int[])typeof(Viewport).GetField("_previewPointShadowColorTextureSizes",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewport)!)[0], "Preview point target size updates");
            gl.Viewport(0, 0, size, size);
            Action drawPoint = () => nearSurface.RenderPointShadow(pointShadowShader, mat4.Identity, mat4.Identity,
                new vec3(0f, 0f, -1f), 4f);
            renderShadowPass.Invoke(viewport, [framebuffer, pointFace, pointPreviewFinal, true, drawPoint]);
            float[] pointFramebuffer = ReadColor();
            Check(ChannelMean(pointFramebuffer, 0) > ChannelMean(pointFramebuffer, 1) + 0.1f,
                "Point-light cubemap face receives tinted RGB shadow channels");
            releaseShadowTargets.Invoke(viewport, [true]);
            Equal(0u, (uint)typeof(Viewport).GetField("_previewShadowColorTex",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(viewport)!,
                "Disabling transparent shadows releases preview RGB targets");
            viewport.DisposeFramebufferResources();

            Check(gl.GetError() == GLEnum.NoError, "No OpenGL errors in transparent-shadow rendering");
            gl.DeleteTexture(pointDepthCube);
            gl.DeleteTexture(clearMaskTexture);
            clearMaskTexture = 0;
            gl.DeleteTexture(redTexture);
            redTexture = 0;
            gl.DeleteTexture(depthTexture);
            gl.DeleteTexture(colorTexture);
            gl.DeleteFramebuffer(framebuffer);
        }
        finally
        {
            Mesh.TransparentShadowsEnabled = previousTransparentShadows;
            Mesh.TransparentShadowChannel = previousShadowChannel;
            glContext!.Dispose();
        }

        static Mesh MakeShadowQuad(GL gl, float z)
        {
            var mesh = new Mesh(gl,
                [new vec3(-1f, -1f, z), new vec3(1f, -1f, z), new vec3(1f, 1f, z),
                    new vec3(-1f, -1f, z), new vec3(1f, 1f, z), new vec3(-1f, 1f, z)],
                [vec3.UnitZ, vec3.UnitZ, vec3.UnitZ, vec3.UnitZ, vec3.UnitZ, vec3.UnitZ], null)
            {
                DoubleSided = true,
                Alpha = 1f,
                Albedo = new vec3(1f),
                BlendColor = new vec4(1f)
            };
            mesh.TexCoords.AddRange([vec2.Zero, vec2.UnitX, new vec2(1f, 1f), vec2.Zero, new vec2(1f, 1f), vec2.UnitY]);
            mesh.Upload();
            return mesh;
        }

        static uint CreateRgbaTexture(GL gl, byte r, byte g, byte b, byte a)
        {
            uint texture = gl.GenTexture();
            gl.BindTexture(GLEnum.Texture2D, texture);
            byte[] pixel = [r, g, b, a];
            fixed (byte* data = pixel)
                gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0,
                    PixelFormat.Rgba, PixelType.UnsignedByte, data);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            gl.BindTexture(GLEnum.Texture2D, 0);
            return texture;
        }
    }
}