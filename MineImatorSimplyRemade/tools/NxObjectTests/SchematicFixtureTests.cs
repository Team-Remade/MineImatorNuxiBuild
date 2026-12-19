using System.IO.Compression;
using System.Reflection;
using System.Text.Json.Nodes;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;

internal static partial class Program
{
    private static void SchematicFixtureAudit(Fixture _)
    {
        string dataRoot = Path.Combine(ParticleDataRoot(), "schematics");
        string versionsRoot = Path.Combine(ParticleDataRoot(), "minecraft", "versions");
        string versionRoot = Path.Combine(versionsRoot, "26.4");
        string selectedVersion = (string)typeof(BlockRegistry).GetMethod("FindBestVersionRoot",
            BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [versionsRoot])!;
        Equal(Path.GetFullPath(versionRoot), Path.GetFullPath(selectedVersion),
            "26.4 manifest selects the active Minecraft catalog");
        Check(!Directory.Exists(Path.Combine(versionsRoot, "26.3")), "Legacy 26.3 catalog is removed");
        string legacyReference = "data://minecraft/versions/26.3/models/block/cube_all.json";
        string remapped = new DataAssetRemapper(ParticleDataRoot()).Resolve(legacyReference) ??
            throw new InvalidOperationException("Legacy Minecraft data reference did not resolve");
        Equal(Path.GetFullPath(Path.Combine(versionRoot, "models", "block", "cube_all.json")),
            Path.GetFullPath(remapped), "Legacy versioned data references resolve through the active catalog");
        const string compatibilityPackName = "3D Default 1.21.2+ v1.16.0.zip";
        string projectRoot = Path.GetFullPath(Path.Combine(ParticleDataRoot(), ".."));
        string packPath = Path.Combine(projectRoot, "mods", "resourcepacks", compatibilityPackName);
        if (!File.Exists(packPath))
        {
            projectRoot = Path.GetFullPath("MineImatorSimplyRemade");
            packPath = Path.Combine(projectRoot, "mods", "resourcepacks", compatibilityPackName);
        }
        Check(File.Exists(packPath), "Updated 3D Default archive keeps its compatibility filename");
        string previousPackId = MinecraftDataLoader.GetResourcePackId(compatibilityPackName);
        MinecraftDataLoader.SetProjectRoot(projectRoot);
        try
        {
            Check(MinecraftDataLoader.GetAvailableStandaloneResourcePackIds()
                    .Contains(previousPackId, StringComparer.OrdinalIgnoreCase),
                "Saved 3D Default pack selections still identify the installed archive");
            using var archive = ZipFile.OpenRead(packPath);
            var overlay = archive.GetEntry("26_4/assets/minecraft/models/block/jukebox.json") ??
                throw new InvalidOperationException("Updated 3D Default archive is missing its 26.4 jukebox overlay");
            byte[] expectedOverlay;
            using (var stream = overlay.Open())
            using (var output = new MemoryStream())
            {
                stream.CopyTo(output);
                expectedOverlay = output.ToArray();
            }
            var jukeboxModels = MinecraftDataLoader.EnumerateResourcePackFiles(
                    "assets/minecraft/models/block", ".json")
                .Where(file => MinecraftDataLoader.GetResourcePackId(file.PackName)
                                   .Equals(previousPackId, StringComparison.OrdinalIgnoreCase) &&
                               file.RelativePath.Equals("assets/minecraft/models/block/jukebox.json",
                                   StringComparison.OrdinalIgnoreCase))
                .ToArray();
            Check(jukeboxModels.Length > 0 && jukeboxModels[^1].Data.SequenceEqual(expectedOverlay),
                "26.4 resource-pack overlay is loaded last under the previous saved pack ID");
        }
        finally
        {
            MinecraftDataLoader.SetProjectRoot(null);
        }
        string blockstatesRoot = Path.Combine(versionRoot, "blockstates");
        var resolveBlock = typeof(SpawnMenu).GetMethod("TryResolveLegacyBlock",
            BindingFlags.Static | BindingFlags.NonPublic) ??
            throw new MissingMethodException("SpawnMenu.TryResolveLegacyBlock");
        var legacyStates = new Dictionary<(int Id, int Data), HashSet<string>>();
        var paletteStates = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var usedBlockNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        string[] files = Directory.EnumerateFiles(dataRoot, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".schem" or ".schematic")
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Check(files.Length > 0, "Bundled schematic fixtures found");

        foreach (string file in files)
        {
            string relative = Path.GetRelativePath(dataRoot, file);
            SchematicData schematic;
            try
            {
                schematic = SchematicData.Load(file);
            }
            catch (Exception exception)
            {
                errors.Add($"{relative}: {exception.GetType().Name}: {exception.Message}");
                continue;
            }

            if (schematic.Palette is { } palette)
            {
                foreach (int paletteId in schematic.PaletteIndices.Distinct())
                {
                    string state = palette[paletteId];
                    int properties = state.IndexOf('[');
                    string blockName = properties < 0 ? state : state[..properties];
                    if (blockName.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase))
                        blockName = blockName["minecraft:".Length..];
                    if (blockName.Equals("grass", StringComparison.OrdinalIgnoreCase))
                        blockName = "short_grass";
                    if (blockName.Equals("air", StringComparison.OrdinalIgnoreCase) ||
                        blockName.Equals("cave_air", StringComparison.OrdinalIgnoreCase) ||
                        blockName.Equals("void_air", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string normalizedState = blockName + (properties < 0 ? "" : state[properties..]);
                    if (!paletteStates.TryGetValue(normalizedState, out var paletteFiles))
                        paletteStates[normalizedState] = paletteFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    paletteFiles.Add(relative);
                    usedBlockNames.Add(blockName);
                }

                continue;
            }

            for (int i = 0; i < schematic.Count; i++)
            {
                int blockId = schematic.Blocks[i];
                if (schematic.AddBlocks.Length > 0)
                {
                    int add = schematic.AddBlocks[i >> 1];
                    int highBits = (i & 1) == 0 ? add & 0x0F : (add >> 4) & 0x0F;
                    blockId |= highBits << 8;
                }
                if (blockId == 0) continue;
                int blockData = i < schematic.Metadata.Length ? schematic.Metadata[i] & 0x0F : 0;
                if (!legacyStates.TryGetValue((blockId, blockData), out var legacyFiles))
                    legacyStates[(blockId, blockData)] = legacyFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                legacyFiles.Add(relative);
            }
        }

        foreach (var (state, usedBy) in legacyStates.OrderBy(entry => entry.Key.Id).ThenBy(entry => entry.Key.Data))
        {
            object?[] args = [state.Id, state.Data, null, null];
            bool resolved = (bool)resolveBlock.Invoke(null, args)!;
            if (!resolved)
            {
                errors.Add($"legacy:{state.Id}:{state.Data} unresolved ({string.Join(", ", usedBy.Take(3))})");
                continue;
            }

            string blockName = (string)args[2]!;
            usedBlockNames.Add(blockName);
            if (!blockName.Equals("air", StringComparison.OrdinalIgnoreCase) &&
                !File.Exists(Path.Combine(blockstatesRoot, blockName + ".json")))
                errors.Add($"legacy:{state.Id}:{state.Data} -> {blockName} has no bundled blockstate");
        }

        foreach (var (state, usedBy) in paletteStates.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            object?[] parsed = [state, null, null];
            if (!(bool)typeof(SpawnMenu).GetMethod("TryParsePaletteState", BindingFlags.Static | BindingFlags.NonPublic)!
                    .Invoke(null, parsed)!)
            {
                errors.Add($"palette:{state} is not a valid block state ({string.Join(", ", usedBy.Take(3))})");
                continue;
            }
            string blockName = (string)parsed[1]!;
            if (!File.Exists(Path.Combine(blockstatesRoot, blockName + ".json")))
                errors.Add($"palette:{state} has no bundled blockstate for {blockName} ({string.Join(", ", usedBy.Take(3))})");
        }

        const BindingFlags nonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;
        var versionRootProperty = typeof(BlockRegistry).GetProperty(nameof(BlockRegistry.VersionRoot))!;
        string previousVersionRoot = BlockRegistry.VersionRoot;
        versionRootProperty.SetValue(null, versionRoot);
        var registryBlocks = (List<string>)typeof(BlockRegistry).GetField("_blocks", nonPublicStatic)!.GetValue(null)!;
        var parseState = typeof(BlockRegistry).GetMethods(nonPublicStatic)
            .Single(method => method.Name == "ParseBlockstate" &&
                              method.GetParameters() is [{ ParameterType: var first }, { ParameterType: var second }, { ParameterType: var third }] &&
                              first == typeof(string) && second == typeof(JsonObject) && third == typeof(string));
        foreach (string blockName in usedBlockNames)
        {
            string blockstatePath = Path.Combine(blockstatesRoot, blockName + ".json");
            if (!File.Exists(blockstatePath)) continue;
            try
            {
                var json = JsonNode.Parse(File.ReadAllText(blockstatePath))?.AsObject() ??
                    throw new InvalidDataException("Invalid blockstate JSON");
                parseState.Invoke(null, [blockName, json, ""]);
                if (!registryBlocks.Contains(blockName, StringComparer.OrdinalIgnoreCase))
                    registryBlocks.Add(blockName);
            }
            catch (Exception exception)
            {
                errors.Add($"{blockName}: failed to parse blockstate ({exception.GetBaseException().Message})");
            }
        }

        var intentionallyEmpty = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "barrier", "lava", "light", "structure_void", "water"
        };
        var checkedModels = new HashSet<(string Block, string Model)>();
        int resolvedModels = 0;
        int checkedTextures = 0;
        void CheckVariant(string blockName, BlockVariantEntry variant, string label)
        {
            if (variant.TopHalf != null)
                CheckVariant(blockName, variant.TopHalf, label + " top half");

            if (!string.IsNullOrEmpty(variant.CemPath) && !File.Exists(variant.CemPath))
                errors.Add($"{label}: missing CEM model {variant.CemPath}");
            if (string.IsNullOrEmpty(variant.ModelPath))
            {
                if (string.IsNullOrEmpty(variant.CemPath) && MobHeadBlockMesh.GetModelName(blockName) == null)
                    errors.Add($"{label}: no model or CEM geometry");
                return;
            }

            if (!checkedModels.Add((blockName, variant.ModelPath))) return;
            ResolvedBlockModel? model = BlockRegistry.ResolveModel(variant.ModelPath, blockName: blockName);
            if (model == null)
            {
                errors.Add($"{label}: cannot resolve model {variant.ModelPath}");
                return;
            }
            resolvedModels++;
            if (model.Elements.Count == 0 && string.IsNullOrEmpty(variant.CemPath) &&
                !intentionallyEmpty.Contains(blockName) && !BannerPatternSystem.IsBannerBlock(blockName))
                errors.Add($"{label}: model {variant.ModelPath} has no geometry");

            foreach (BlockModelFace face in model.Elements.SelectMany(element => element.Faces.Values))
            {
                    string? textureKey = BlockRegistry.ResolveTextureKey(model, face.Texture);
                if (string.IsNullOrEmpty(textureKey))
                {
                    errors.Add($"{label}: unresolved texture reference {face.Texture} in {variant.ModelPath}");
                    continue;
                }

                string relativeTexture = textureKey.Replace('/', Path.DirectorySeparatorChar);
                if (!relativeTexture.Contains(Path.DirectorySeparatorChar))
                    relativeTexture = Path.Combine("block", relativeTexture);
                if (!relativeTexture.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    relativeTexture += ".png";
                string texturePath = Path.Combine(versionRoot, "textures", relativeTexture);
                if (!File.Exists(texturePath))
                    errors.Add($"{label}: missing texture {texturePath}");
                else
                    checkedTextures++;
            }
        }

        var variantInfoType = typeof(SpawnMenu).GetNestedType("VariantRenderInfo", BindingFlags.NonPublic) ??
            throw new MissingMemberException("SpawnMenu.VariantRenderInfo");
        var variantCacheType = typeof(Dictionary<,>).MakeGenericType(typeof(string), variantInfoType);
        object variantCache = Activator.CreateInstance(variantCacheType)!;
        var spawn = new SpawnMenu();
        var getBlockStateInfo = typeof(SpawnMenu).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(method => method.Name == "GetOrCreateBlockStateRenderInfo");
        var parseVariantHint = typeof(SpawnMenu).GetMethod("TryParseVariantHintProperties", nonPublicStatic)!;
        var parsePaletteState = typeof(SpawnMenu).GetMethod("TryParsePaletteState", nonPublicStatic)!;
        foreach (var (state, usedBy) in legacyStates)
        {
            object?[] args = [state.Id, state.Data, null, null];
            if (!(bool)resolveBlock.Invoke(null, args)!) continue;
            string blockName = (string)args[2]!;
            Dictionary<string, string>? properties = null;
            if (args[3] is string hint && !string.IsNullOrEmpty(hint))
            {
                object?[] propertyArgs = [hint, null];
                if ((bool)parseVariantHint.Invoke(null, propertyArgs)!)
                    properties = (Dictionary<string, string>)propertyArgs[1]!;
            }
            object? info = getBlockStateInfo.Invoke(spawn, [blockName, properties, variantCache]);
            if (info == null)
                errors.Add($"legacy:{state.Id}:{state.Data} has no renderable state ({string.Join(", ", usedBy.Take(3))})");
        }

        foreach (var (state, usedBy) in paletteStates)
        {
            object?[] parsed = [state, null, null];
            if (!(bool)parsePaletteState.Invoke(null, parsed)!)
            {
                errors.Add($"palette:{state} is not a valid block state ({string.Join(", ", usedBy.Take(3))})");
                continue;
            }
            object? info = getBlockStateInfo.Invoke(spawn, [parsed[1], parsed[2], variantCache]);
            if (info == null)
                errors.Add($"palette:{state} has no renderable state ({string.Join(", ", usedBy.Take(3))})");
        }

        foreach (string blockName in usedBlockNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            IReadOnlyList<BlockVariantEntry> variants = BlockRegistry.GetVariants(blockName);
            if (variants.Count == 0)
            {
                errors.Add($"{blockName}: no parsed model variants");
                continue;
            }
            foreach (BlockVariantEntry variant in variants)
                CheckVariant(blockName, variant, blockName + ":" + variant.VariantKey);
        }
        versionRootProperty.SetValue(null, previousVersionRoot);

        Console.WriteLine($"Audited {files.Length} schematics; {legacyStates.Count} legacy states, {paletteStates.Count} palette states, " +
                          $"{resolvedModels} models and {checkedTextures} textures.");
        Check(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }
}