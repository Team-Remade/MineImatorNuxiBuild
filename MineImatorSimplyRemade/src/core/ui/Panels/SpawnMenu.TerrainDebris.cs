using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class SpawnMenu
{
    internal SceneObject SpawnSchematicCutout(string path, string pack, SchematicDebrisRegion region) =>
        BuildSchematicFromPath(path, pack, addToScene: true, cutout: region) ??
        throw new InvalidDataException(_lastSchematicLoadError ?? "Could not rebuild the terrain cutout.");

    internal ParticleSpawnerSceneObject CreateTerrainDebris(SceneObject source, SchematicDebrisRegion region,
        float speed, Timeline timeline)
    {
        if (Viewport == null || Gl == null || !Viewport.SceneObjects.Contains(source) ||
            source is { SpawnCategory: not "Scenery" } || source.SchematicDimensions == null ||
            source.SceneryCutout != null || source.BuildCells != null || source.Children.Count != 0 || !source.ObjectVisible ||
            source.Keyframes.Values.Any(track => track.Count != 0) || source.Modifiers.Count != 0 ||
            source.CopyConstraints.Count != 0 || source.GetEffectiveTileX() != 1 ||
            source.GetEffectiveTileY() != 1 || source.GetEffectiveTileZ() != 1 || source.SceneryRandomize)
            throw new InvalidDataException("Choose a visible, unanimated, untiled schematic at the scene root.");
        if (source.SchematicPlacementBoundsMin != null || MeshCacheData.IsCache(source.SourceAssetPath) ||
            MeshCacheData.FindSidecar(source.SourceAssetPath) != null)
            throw new InvalidDataException("Terrain debris needs a voxel schematic, not mesh-cache scenery.");
        if (!float.IsFinite(source.Scale.x) || source.Scale.x <= 0 ||
            source.Scale.x != source.Scale.y || source.Scale.x != source.Scale.z)
            throw new InvalidDataException("Terrain debris requires a positive, uniform schematic scale.");
        if (!float.IsFinite(speed) || speed is < 0 or > 100)
            throw new InvalidDataException("Launch speed must be between 0 and 100 blocks per second.");

        var cells = new List<TerrainDebrisCell>();
        SceneObject cut = BuildSchematicFromPath(source.SourceAssetPath, source.ResourcePackId,
            addToScene: false, cutout: region, debris: cells) ??
            throw new InvalidDataException(_lastSchematicLoadError ?? "Could not build the terrain cutout.");
        int frame = timeline.CurrentFrame;
        var preset = new TerrainDebris(speed, source.ResourcePackId, cells.ToArray()).CreatePreset();
        var spawner = SpawnParticleSpawnerObject($"{source.Name} debris", "")!;
        spawner.SetPreset(preset);
        cut.DebrisSpawnerId = spawner.ObjectId;
        spawner.CopyLocalPoseFrom(source);
        cut.Name = $"{source.Name} cutout";
        cut.CopyLocalPoseFrom(source);
        cut.SetExplicitMaterialSettings();
        cut.MaterialSettings = source.GetEffectiveMaterialSettings().Clone();
        spawner.SetExplicitMaterialSettings();
        spawner.MaterialSettings = source.GetEffectiveMaterialSettings().Clone();
        cut.CastShadow = source.CastShadow;
        cut.RenderInHighQuality = source.RenderInHighQuality;
        Viewport.SceneObjects.Add(cut);
        if (frame > 0)
        {
            spawner.Emitting = false;
            cut.SetObjectVisible(false);
            timeline.AddKeyframeForProperty(source, "visible", 0);
            timeline.AddKeyframeForProperty(cut, "visible", 0);
            timeline.AddKeyframeForProperty(spawner, "particle.emitting", 0);
        }
        spawner.Emitting = true;
        source.SetObjectVisible(false);
        cut.SetObjectVisible(true);
        timeline.AddKeyframeForProperty(source, "visible", frame);
        timeline.AddKeyframeForProperty(cut, "visible", frame);
        timeline.AddKeyframeForProperty(spawner, "particle.emitting", frame);
        timeline.RefreshFromScene();
        ProjectManager.Instance.SetDirty(true);
        return spawner;
    }

    internal SceneObject? FindTerrainDebrisCutout(ParticleSpawnerSceneObject spawner)
    {
        if (Viewport == null || spawner.TerrainDebris == null) return null;
        var cuts = Viewport.SceneObjects.Where(obj => obj.SceneryCutout != null).ToArray();
        var linked = cuts.Where(obj => obj.DebrisSpawnerId == spawner.ObjectId).Take(2).ToArray();
        if (linked.Length != 0) return linked.Length == 1 ? linked[0] : null;

        // Projects created before cutouts stored their spawner ID used paired generated names.
        const string suffix = " debris";
        if (!spawner.Name.EndsWith(suffix, StringComparison.Ordinal)) return null;
        string oldName = spawner.Name[..^suffix.Length] + " cutout";
        var candidates = cuts.Where(obj => obj.DebrisSpawnerId.Length == 0 && obj.Name == oldName &&
            obj.ResourcePackId == spawner.TerrainDebris.ResourcePack &&
            SceneObject.ArrayMatrixNear(obj.GetWorldMatrix(), spawner.GetWorldMatrix())).Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    internal void UpdateTerrainDebris(ParticleSpawnerSceneObject spawner, SceneObject cut, SchematicDebrisRegion region)
    {
        if (spawner.TerrainDebris is not { } debris || FindTerrainDebrisCutout(spawner) != cut)
            throw new InvalidDataException("This burst no longer has a matching terrain cutout.");
        if (!SceneObject.ArrayMatrixNear(cut.GetWorldMatrix(), spawner.GetWorldMatrix()))
            throw new InvalidDataException("Align the debris spawner with its terrain cutout before editing the bounds.");

        var cells = new List<TerrainDebrisCell>();
        var replacement = BuildSchematicFromPath(cut.SourceAssetPath, cut.ResourcePackId, addToScene: false,
            cutout: region, debris: cells) ??
            throw new InvalidDataException(_lastSchematicLoadError ?? "Could not rebuild the terrain cutout.");
        ReplaceObjectMeshesFromTempSpawn(cut, replacement, replacement.ResourcePackId);
        cut.SceneryCutout = region;
        cut.DebrisSpawnerId = spawner.ObjectId;
        spawner.SetPreset((debris with { ResourcePack = replacement.ResourcePackId, Cells = cells.ToArray() }).CreatePreset());
        ProjectManager.Instance.SetDirty(true);
    }

    internal void RebuildTerrainCutout(SceneObject cut, string path, string pack, SchematicDebrisRegion region)
    {
        var replacement = BuildSchematicFromPath(path, pack, addToScene: false, cutout: region) ??
            throw new InvalidDataException(_lastSchematicLoadError ?? "Could not rebuild the terrain cutout.");
        ReplaceObjectMeshesFromTempSpawn(cut, replacement, replacement.ResourcePackId);
        cut.SceneryCutout = region;
    }

    private static void ExtractTerrainDebris(SchematicDebrisRegion region, SchematicData schematic,
        VariantRenderInfo?[] voxels, string pack, List<TerrainDebrisCell>? debris)
    {
        if (schematic.EmbeddedModels.Length != 0)
            throw new InvalidDataException("Terrain debris does not support schematics with embedded models.");
        int count = 0;
        int limit = debris == null ? SchematicDebrisRegion.MaxBlocks :
            Math.Min(SchematicDebrisRegion.MaxBlocks, ProjectManager.Instance.Manifest.Settings.MaxParticlesPerSpawner);
        foreach (var (index, center) in region.Cells(schematic.Width, schematic.Height, schematic.Length))
        {
            if (voxels[index] is not { } info) continue;
            if (++count > limit)
                throw new InvalidDataException($"The debris box contains more than {limit} blocks.");
            if (debris != null)
            {
                var variant = FindDebrisVariant(info.BlockName, info.Variant.VariantKey, pack);
                if (info.BlockName is "water" or "lava" || IsChestType(info.BlockName) ||
                    !string.IsNullOrEmpty(info.Variant.CemPath) || variant == null || variant.TopHalf != null ||
                    variant.ModelPath != info.Variant.ModelPath || variant.RotationX != info.Variant.RotationX ||
                    variant.RotationY != info.Variant.RotationY || (info.CubeFaces == null && info.Templates.Count == 0))
                    throw new InvalidDataException($"'{info.BlockName}' in the debris box is not a supported single-block model.");
                debris.Add(new TerrainDebrisCell(info.BlockName, variant.VariantKey, center));
            }
            voxels[index] = null;
        }
        if (count == 0)
            throw new InvalidDataException("The debris box contains no renderable blocks.");
    }

    private static BlockVariantEntry? FindDebrisVariant(string block, string variant, string pack) =>
        BlockRegistry.GetImportVariants(block, pack).FirstOrDefault(candidate => candidate.VariantKey == variant);

    internal SceneObject CreateTerrainDebrisParticle(TerrainDebrisCell cell, string pack)
    {
        var variant = FindDebrisVariant(cell.Block, cell.Variant, pack) ??
            throw new InvalidDataException($"The debris model '{cell.Block}' ({cell.Variant}) is missing.");
        var block = CreateBlockObject(cell.Block, variant, pack);
        if (block == null || block.Visuals.Count == 0)
            throw new InvalidDataException($"The debris model '{cell.Block}' has no renderable geometry.");
        block.PivotOffset = new vec3(-0.5f);
        return block;
    }
}
