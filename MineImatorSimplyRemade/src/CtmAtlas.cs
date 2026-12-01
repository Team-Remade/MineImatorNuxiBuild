using Silk.NET.OpenGL;
using StbImageSharp;

namespace MineImatorSimplyRemade;

public static class CtmAtlas
{
    private static GL? _gl;
    private static readonly Dictionary<uint, string> _textureKeys = new();
    private static readonly Dictionary<(string Pack, string Path), uint> _textureHandles = new();
    private static readonly Dictionary<(string Pack, string Path), uint> _tileTextures = new();
    private static readonly Dictionary<(string Pack, string Path), (byte[] Data, bool IsLeaf)> _pendingTiles = new();
    private static readonly HashSet<uint> _translucentTiles = new();
    private static readonly HashSet<string> _rulePacks = new(StringComparer.OrdinalIgnoreCase);

    public static string? GetTextureKey(uint texture) => _textureKeys.GetValueOrDefault(texture);
    internal static bool IsTranslucent(uint texture) => _translucentTiles.Contains(texture);
    internal static bool HasRulesForBlock(string resourcePackId, string blockName) => _rulePacks.Count != 0 &&
        (_rulePacks.Contains(BlockRegistry.GetBlockSourceId(blockName)) ||
         MinecraftDataLoader.GetResourcePackStack(resourcePackId).Any(_rulePacks.Contains));
    internal static bool HasRules(string resourcePackId) => _rulePacks.Count != 0 &&
        (MinecraftDataLoader.GetResourcePackStack(resourcePackId).Any(_rulePacks.Contains) ||
         BlockRegistry.Blocks.Any(block => _rulePacks.Contains(BlockRegistry.GetBlockSourceId(block))));
    private static readonly Dictionary<(string Pack, string Key), List<CtmProperties>> _rulesByBlockName = new();
    private static readonly Dictionary<(string Pack, string Key), List<CtmProperties>> _rulesByTextureKey = new();

    public static void Initialize(GL gl)
    {
        // Existing meshes retain these handles. Reuse them on reload until the GL context closes.
        if (!ReferenceEquals(_gl, gl))
        {
            _textureHandles.Clear();
            _textureKeys.Clear();
        }
        _gl = gl;
        _tileTextures.Clear();
        _pendingTiles.Clear();
        _translucentTiles.Clear();
        _rulePacks.Clear();
        _rulesByBlockName.Clear();
        _rulesByTextureKey.Clear();
        LoadCtmFromResourcePacks();
    }

    private static void LoadCtmFromResourcePacks()
    {
        var allRules = new List<CtmProperties>();

        foreach (var file in MinecraftDataLoader.EnumerateResourcePackFiles("assets", ".properties"))
        {
            if (!file.RelativePath.Contains("/optifine/ctm/", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                var text = MinecraftDataLoader.DecodeUtf8(file.Data);
                var props = CtmProperties.Parse(text, file.RelativePath, file.PackName);

                if (props.MatchTiles.Count == 0 && props.MatchBlocks.Count == 0)
                    continue;

                if (CtmResolver.TileCount(props) == 0)
                {
                    Console.WriteLine($"Skipping CTM rule '{file.RelativePath}': unsupported method or insufficient tiles for '{props.Method}'.");
                    continue;
                }

                allRules.Add(props);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to parse CTM properties '{file.RelativePath}': {ex.Message}");
            }
        }

        LoadTileTextures(allRules);
        foreach (var props in allRules)
        {
            _rulePacks.Add(props.PackId);
            foreach (var normalized in props.MatchBlocks.Select(NormalizeBlockName).Where(normalized => !string.IsNullOrEmpty(normalized)))
            {
                var key = (props.PackId, normalized);
                if (!_rulesByBlockName.TryGetValue(key, out var rules))
                    _rulesByBlockName[key] = rules = new();
                rules.Add(props);
            }

            foreach (var normalized in props.MatchTiles.Select(NormalizeTextureKey).Where(normalized => !string.IsNullOrEmpty(normalized)))
            {
                var key = (props.PackId, normalized);
                if (!_rulesByTextureKey.TryGetValue(key, out var rules))
                    _rulesByTextureKey[key] = rules = new();
                rules.Add(props);
            }
        }
    }

    private static void LoadTileTextures(List<CtmProperties> rules)
    {
        if (_gl == null) return;

        var paths = new HashSet<string>();
        var leafPaths = new HashSet<(string Pack, string Path)>();
        foreach (var rule in rules)
        {
            bool leaf = rule.MatchBlocks.Select(NormalizeBlockName).Any(TerrainAtlas.IsLeafTexture) ||
                        rule.MatchTiles.Select(NormalizeTextureKey).Any(TerrainAtlas.IsLeafTexture);
            rule.TilePaths = rule.Tiles.Select(tile => ResolveTilePath(rule, tile)).ToArray();
            foreach (string? path in rule.TilePaths)
            {
                if (path == null) continue;
                paths.Add(path);
                if (leaf) leafPaths.Add((rule.PackId, path));
            }
        }
        foreach (var file in MinecraftDataLoader.EnumerateResourcePackFiles("assets", ".png"))
        {
            string path = file.RelativePath.Replace('\\', '/').ToLowerInvariant();
            if (paths.Contains(path))
            {
                var key = (MinecraftDataLoader.GetResourcePackId(file.PackName), path);
                _pendingTiles[key] = (file.Data, leafPaths.Contains(key));
            }
        }

        // Refresh handles already referenced by meshes; new tiles are uploaded on first use.
        foreach (var key in _textureHandles.Keys.ToArray())
            GetOrUploadTile(key);
    }

    public static uint ResolveTileTexture(CtmProperties rule, int tileIndex, string resourcePackId, string blockName = "")
    {
        if ((uint)tileIndex >= (uint)rule.TilePaths.Length) return 0;
        string? path = rule.TilePaths[tileIndex];
        if (path == null) return 0;
        foreach (string pack in MinecraftDataLoader.GetResourcePackStack(resourcePackId))
        {
            uint selected = GetOrUploadTile((pack, path));
            if (selected != 0) return selected;
        }
        string source = BlockRegistry.GetBlockSourceId(blockName);
        return GetOrUploadTile((source, path));
    }

    private static uint GetOrUploadTile((string Pack, string Path) key)
    {
        if (_tileTextures.TryGetValue(key, out uint texture)) return texture;
        if (!_pendingTiles.Remove(key, out var tile)) return 0;
        _textureHandles.TryGetValue(key, out uint existing);
        string textureKey = MinecraftDataLoader.BuildResourcePackTextureKeyFromId(key.Pack, key.Path[..^4]);
        texture = LoadTextureFromBytes(tile.Data, existing, tile.IsLeaf ? textureKey : "");
        if (texture == 0) return 0;
        _textureHandles[key] = texture;
        _tileTextures[key] = texture;
        _textureKeys[texture] = textureKey;
        return texture;
    }

    private static string? ResolveTilePath(CtmProperties rule, string tile)
    {
        if (CtmProperties.UsesBaseTile(tile)) return null;
        string dir = rule.Directory.Replace('\\', '/');
        var root = dir.Split('/');
        if (root.Length < 2 || root[0] != "assets") return null;
        tile = tile.Replace('\\', '/');
        int colon = tile.IndexOf(':');
        if (colon >= 0)
            tile = $"assets/{tile[..colon]}/{AssetRelative(tile[(colon + 1)..])}";
        else if (tile.StartsWith("~/", StringComparison.Ordinal))
            tile = $"assets/{root[1]}/optifine/{tile[2..]}";
        else if (tile.StartsWith("optifine/", StringComparison.Ordinal) || tile.StartsWith("textures/", StringComparison.Ordinal))
            tile = $"assets/{root[1]}/{tile}";
        else if (tile.StartsWith("block/", StringComparison.Ordinal))
            tile = $"assets/{root[1]}/textures/{tile}";
        else
            tile = $"{dir}/{tile}";

        var parts = new List<string>();
        foreach (string part in tile.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count <= 2) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else parts.Add(part);
        }
        string path = string.Join('/', parts).ToLowerInvariant();
        return path.EndsWith(".png", StringComparison.Ordinal) ? path : path + ".png";

        static string AssetRelative(string path) =>
            path.StartsWith("optifine/", StringComparison.Ordinal) || path.StartsWith("textures/", StringComparison.Ordinal)
                ? path : "textures/" + path;
    }

    private static uint LoadTextureFromBytes(byte[] data, uint existing = 0, string leafKey = "")
    {
        if (_gl == null) return 0;

        try
        {
            var img = ImageResult.FromMemory(data, ColorComponents.RedGreenBlueAlpha);

            uint texId = existing == 0 ? _gl.GenTexture() : existing;
            _gl.BindTexture(GLEnum.Texture2D, texId);

            unsafe
            {
                fixed (byte* ptr = img.Data)
                {
                    _gl.TexImage2D(GLEnum.Texture2D, 0, InternalFormat.Rgba,
                                   (uint)img.Width, (uint)img.Height, 0,
                                   PixelFormat.Rgba, GLEnum.UnsignedByte, ptr);
                }
            }

            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)TextureMinFilter.Nearest);
            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)TextureMagFilter.Nearest);
            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            _gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            _gl.BindTexture(GLEnum.Texture2D, 0);

            TerrainAtlas.UnregisterLeafTexture(texId);
            if (leafKey.Length > 0)
                TerrainAtlas.RegisterLeafTexture(texId, leafKey, img.Data, img.Width, img.Height);

            for (int i = 3; i < img.Data.Length; i += 4)
                if (img.Data[i] is > 0 and < 255)
                {
                    _translucentTiles.Add(texId);
                    break;
                }
            return texId;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to load CTM tile texture: {ex.Message}");
            return 0;
        }
    }

    public static CtmProperties? FindRule(string blockName, string textureKey, string resourcePackId = "",
        Func<CtmProperties, bool>? matches = null)
    {
        string normalizedBlock = NormalizeBlockName(blockName);
        string normalizedTex = NormalizeTextureKey(textureKey);
        string selectedTex = NormalizeTextureKey(TerrainAtlas.ResolveTextureKey(textureKey, resourcePackId, blockName));
        string sourceId = BlockRegistry.GetBlockSourceId(blockName);
        var packs = MinecraftDataLoader.GetResourcePackStack(resourcePackId);
        for (int i = 0; i <= packs.Count; i++)
        {
            string packId = i < packs.Count ? packs[i] : sourceId;
            if (packId.Length == 0) continue;
            if (_rulesByBlockName.TryGetValue((packId, normalizedBlock), out var blockRules))
                for (int j = blockRules.Count - 1; j >= 0; j--)
                {
                    var rule = blockRules[j];
                    if ((rule.MatchTiles.Count == 0 || rule.MatchTiles.Any(MatchesTexture)) &&
                        (matches == null || matches(rule))) return rule;
                }

            if (_rulesByTextureKey.TryGetValue((packId, selectedTex), out var textureRules))
                for (int j = textureRules.Count - 1; j >= 0; j--)
                    if (textureRules[j].MatchBlocks.Count == 0 && (matches == null || matches(textureRules[j]))) return textureRules[j];
            if (selectedTex != normalizedTex && _rulesByTextureKey.TryGetValue((packId, normalizedTex), out textureRules))
                for (int j = textureRules.Count - 1; j >= 0; j--)
                    if (textureRules[j].MatchBlocks.Count == 0 && (matches == null || matches(textureRules[j]))) return textureRules[j];
        }

        return null;

        bool MatchesTexture(string tile)
        {
            string key = NormalizeTextureKey(tile);
            return key == selectedTex || key == normalizedTex;
        }
    }

    private static string NormalizeBlockName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        name = name.Trim().ToLowerInvariant();
        return BlockRegistry.NormalizeBlockName(name);
    }

    private static string NormalizeTextureKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        key = key.Trim().ToLowerInvariant();
        if (key.StartsWith("resourcepack:"))
        {
            int separator = key.IndexOf(':', "resourcepack:".Length);
            if (separator >= 0) key = key[(separator + 1)..];
        }
        if (key.StartsWith("minecraft:"))
            key = key["minecraft:".Length..];
        if (key.StartsWith("assets/minecraft/", StringComparison.Ordinal))
            key = key["assets/minecraft/".Length..];
        if (key.StartsWith("textures/", StringComparison.Ordinal))
            key = key["textures/".Length..];
        if (key.StartsWith("block/"))
            key = key["block/".Length..];
        if (key.EndsWith(".png", StringComparison.Ordinal))
            key = key[..^4];
        return key;
    }
}
