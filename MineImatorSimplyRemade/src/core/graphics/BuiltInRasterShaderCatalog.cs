namespace MineImatorSimplyRemade.core.graphics;

public readonly record struct BuiltInRasterShader(string VertexShader, string FragmentShader, bool ExcludeShaderGraphs = false)
{
    public string Key => $"{VertexShader}:{FragmentShader}" + (ExcludeShaderGraphs ? ":no-graphs" : "");
}

public static class BuiltInRasterShaderCatalog
{
    public static IReadOnlyList<BuiltInRasterShader> RasterShaders { get; } =
    [
        new("simple.vert", "simple.frag"),
        new("simple.vert", "simple.frag", ExcludeShaderGraphs: true),
        new("gizmo.vert", "gizmo.frag"),
        new("edge.vert", "alpha_resolve.frag"),
        new("edge.vert", "ambient_occlusion.frag"),
        new("background.vert", "background.frag"),
        new("billboard.vert", "billboard.frag"),
        new("lightring.vert", "lightring.frag"),
        new("edge.vert", "bloom.frag"),
        new("edge.vert", "chromatic_aberration.frag"),
        new("edge.vert", "cinematic_bars.frag"),
        new("edge.vert", "color_correction.frag"),
        new("edge.vert", "color_management.frag"),
        new("edge.vert", "depth_of_field.frag"),
        new("edge.vert", "distort.frag"),
        new("edge.vert", "edge.frag"),
        new("edge.vert", "film_grain.frag"),
        new("edge.vert", "fxaa.frag"),
        new("edge.vert", "glow.frag"),
        new("edge.vert", "heat_distort.frag"),
        new("edge.vert", "motion_blur.frag"),
        new("edge.vert", "vhs.frag"),
        new("edge.vert", "indirect_denoise.frag"),
        new("edge.vert", "indirect_lighting.frag"),
        new("edge.vert", "lens_dirt.frag"),
        new("edge.vert", "nuxt_composite.frag"),
        new("edge.vert", "outline.frag"),
        new("pick.vert", "pick.frag"),
        new("edge.vert", "pixelate.frag"),
        new("point_shadow_depth.vert", "point_shadow_depth.frag"),
        new("shadow_depth.vert", "shadow_depth.frag"),
        new("pick.vert", "silhouette.frag"),
        new("sky.vert", "sky.frag"),
        new("edge.vert", "vignette.frag"),
        new("edge.vert", "watermark.frag")
    ];
}