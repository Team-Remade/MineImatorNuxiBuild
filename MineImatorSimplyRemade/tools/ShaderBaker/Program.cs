using System.Text;
using MineImatorSimplyRemade.core.graphics;

if (args.Length != 6 || args[0] != "--source-root" || args[2] != "--output" || args[4] != "--cache")
    throw new ArgumentException("Expected --source-root <directory> --output <archive> --cache <directory>.");

string root = Path.GetFullPath(args[1]);
var sources = new Dictionary<string, string>(StringComparer.Ordinal);
string Load(string name)
{
    if (sources.TryGetValue(name, out string? cached))
        return cached;
    string path = Path.GetFullPath(Path.Combine(root, name));
    if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException($"Shader include escapes the shader directory: {name}");
    string source = File.ReadAllText(path, Encoding.UTF8);
    source = ShaderIncludeExpander.Expand(source, Load);
    sources.Add(name, source);
    return source;
}

VeldridRasterShaderBaker.Bake(args[3], args[5], Load);