using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.ui.Panels;
using Veldrid;

namespace MineImatorSimplyRemade.core.graphics;

internal readonly record struct ScreenSpaceGiSettings(float Precision, float Strength, float RayStep,
    float BlurRadius, float DenoiseStrength, int Bounces, uint Divisor)
{
    public int Samples => Math.Clamp((int)MathF.Round(4f + Precision * 12f), 4, 16);

    public static bool Enabled(PropertiesPanel? panel) => panel is { IndirectLightingEnabled: true } &&
        !string.Equals(panel.GlobalIlluminationMode, "world", StringComparison.OrdinalIgnoreCase);

    public static ScreenSpaceGiSettings? From(PropertiesPanel? panel) =>
        panel == null || !Enabled(panel) || panel.IndirectLightingStrength <= 0f ? null :
        new(Math.Clamp(panel.IndirectLightingPrecision, 0f, 1f), Math.Clamp(panel.IndirectLightingStrength, 0f, 4f),
            Math.Clamp(panel.IndirectLightingRayStep, 1f, 64f), Math.Clamp(panel.IndirectLightingBlurRadius, 0f, 8f),
            panel.IndirectLightingDenoiser ? Math.Clamp(panel.IndirectLightingDenoiserStrength, 0f, 200f) : 0f,
            Math.Clamp(panel.IndirectLightingBounces, 1, PropertiesPanel.MaxIndirectLightingBounces),
            (uint)PropertiesPanel.NormalizeIndirectLightingResolution(panel.IndirectLightingResolutionDivisor));
}

internal static class VeldridSceneEffects
{
    internal static void DrawAmbientOcclusion(VeldridPostProcessor processor, CommandList commands,
        VeldridFramebuffer scene, PropertiesPanel? settings, float near, float far, bool occlusionOnly)
    {
        var pass = processor.GetPass("ambient_occlusion.frag");
        pass.SetTexture("uDepth", scene.DepthTextureView ?? throw new InvalidOperationException("AO requires scene depth."),
            processor.PointClamp);
        pass.Set("uNear", Math.Max(0.001f, near));
        pass.Set("uFar", Math.Max(near + 0.001f, far));
        pass.Set("uOutputMode", occlusionOnly ? 1 : 0);
        if (settings is { AmbientOcclusionEnabled: true })
        {
            pass.Set("uRadius", Math.Clamp(settings.AmbientOcclusionRadius, 0f, 128f));
            pass.Set("uStrength", Math.Clamp(settings.AmbientOcclusionStrength, 0f, 2f));
            pass.Set("uRatio", Math.Clamp(settings.AmbientOcclusionRatio, 0f, 1f));
            pass.Set("uRatioBalance", Math.Clamp(settings.AmbientOcclusionRatioBalance, 0f, 1f));
            pass.Set("uSampleCount", Math.Clamp(settings.AmbientOcclusionSampleCount, 1, 128));
            var color = settings.AmbientOcclusionColor;
            pass.Set("uColor", new vec3(color[0], color[1], color[2]));
        }
        pass.Draw(commands, scene.ColorOnlyFramebuffer, occlusionOnly ? VeldridFullscreenPass.BlendMode.Opaque :
            VeldridFullscreenPass.BlendMode.AlphaPreserveDestinationAlpha);
    }

    internal sealed class IndirectLighting(ScreenSpaceGiSettings settings, mat4 projection) : IVeldridPostEffect
    {
        public void Apply(VeldridPostContext context)
        {
            var scene = context.Scene;
            if (scene.DepthTextureView is not { } depth || scene.ColorTextureViews.Count < 3)
                throw new InvalidOperationException("Screen-space GI requires scene depth, albedo and radiance.");
            var albedo = scene.ColorTextureViews[1];
            var processor = context.Processor;
            var nearest = processor.PointClamp;
            var texel = new vec2(1f / context.Width, 1f / context.Height);
            var inverseProjection = projection.Inverse;
            // Dedicated slots: camera effects can reuse their full-size scratch in this command list.
            var current = context.Scratch(6, PixelFormat.R16_G16_B16_A16_Float, settings.Divisor);
            var other = context.Scratch(7, PixelFormat.R16_G16_B16_A16_Float, settings.Divisor);
            var giTexel = new vec2(1f / current.Width, 1f / current.Height);
            var trace = processor.GetPass("indirect_lighting.frag");
            trace.SetTexture("uScene", scene.ColorTextureViews[2], nearest);
            trace.SetTexture("uDepth", depth, nearest);
            trace.SetTexture("uAlbedo", albedo, nearest);
            trace.Set("uTexelSize", texel);
            trace.Set("uOutputTexelSize", giTexel);
            trace.Set("uProjection", projection);
            trace.Set("uInverseProjection", inverseProjection);
            trace.Set("uSampleCount", settings.Samples);
            trace.Set("uPrecision", settings.Precision);
            trace.Set("uRayStep", settings.RayStep);
            for (int bounce = 0; bounce < settings.Bounces; bounce++)
            {
                trace.SetTexture("uPreviousBounce", current.ColorTextureView, nearest);
                trace.Set("uHasPreviousBounce", bounce != 0);
                context.DrawTo(trace, other);
                (current, other) = (other, current);
            }

            var filter = processor.GetPass("indirect_denoise.frag");
            filter.SetTexture("uDepth", depth, nearest);
            filter.SetTexture("uAlbedo", albedo, nearest);
            filter.SetTexture("uScene", context.Current.ColorTextureView, processor.LinearClamp);
            filter.Set("uTexelSize", texel);
            filter.Set("uIndirectTexelSize", giTexel);
            filter.Set("uOutputTexelSize", giTexel);
            filter.Set("uInverseProjection", inverseProjection);
            void Filter(float radius, vec2 direction, float amount)
            {
                filter.SetTexture("uIndirectTex", current.ColorTextureView, nearest);
                filter.Set("uBlurRadius", radius);
                filter.Set("uDirection", direction);
                filter.Set("uDenoiseStrength", amount);
                context.DrawTo(filter, other);
                (current, other) = (other, current);
            }
            if (settings.BlurRadius > 0.001f)
            {
                Filter(settings.BlurRadius, vec2.UnitX, 200f);
                Filter(settings.BlurRadius, vec2.UnitY, 200f);
            }
            if (settings.DenoiseStrength > 0.001f)
                Filter(1f, vec2.Zero, settings.DenoiseStrength);

            filter.SetTexture("uIndirectTex", current.ColorTextureView, nearest);
            filter.Set("uMode", 1);
            filter.Set("uOutputTexelSize", texel);
            filter.Set("uStrength", settings.Strength);
            context.DrawToOther(filter);
        }
    }
}
