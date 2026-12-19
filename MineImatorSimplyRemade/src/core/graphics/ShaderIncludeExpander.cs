namespace MineImatorSimplyRemade.core.graphics;

internal static class ShaderIncludeExpander
{
    private static readonly string[] Includes = ["wind.glsl", "end_portal.glsl", "material_colors.glsl", "shader_graph.glsl", "water_waves.glsl"];

    internal static string Expand(string source, Func<string, string> load)
    {
        foreach (string include in Includes)
        {
            string directive = $"#include \"{include}\"";
            if (source.Contains(directive, StringComparison.Ordinal))
                source = source.Replace(directive, load(include), StringComparison.Ordinal);
        }
        return source;
    }
}