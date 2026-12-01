using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemadeNuxi.core.objs;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class SpawnMenu
{
    internal static string GetLegacyBuildState(SchematicData source, int index)
    {
        int id = source.GetLegacyBlockId(index);
        if (id == 0) return BuildGrid.Air;
        int data = source.GetLegacyMetadata(index);
        string name;
        string? hint;
        if (id is 64 or 71 or >= 193 and <= 197)
            TryResolveLegacyDoor(id, data, source.Blocks, source.Metadata, index,
                source.Width, source.Height, source.Length, out name, out hint, out _);
        else if (!TryResolveLegacyBlock(id, data, out name, out hint))
            return BuildGrid.Air;
        if (id is >= 8 and <= 11) hint = $"level={data}";
        return string.IsNullOrEmpty(hint) ? name : $"{name}[{hint}]";
    }

    internal static bool IsBuildTarget(SceneObject obj) =>
        obj.SpawnCategory == "Scenery" && obj.SceneryCutout == null &&
        obj.SchematicPlacementBoundsMin == null && obj.GetEffectiveTileX() == 1 &&
        obj.GetEffectiveTileY() == 1 && obj.GetEffectiveTileZ() == 1 && !obj.SceneryRandomize &&
        (obj.BuildCells != null || (obj.SchematicDimensions is { } size &&
            (double)size.x * size.y * size.z <= BuildGrid.VolumeLimit &&
            File.Exists(obj.SourceAssetPath) && !MeshCacheData.IsCache(obj.SourceAssetPath) &&
            MeshCacheData.FindSidecar(obj.SourceAssetPath) == null));

    internal static BuildGrid GetBuildGrid(SceneObject obj) => obj.EditableGrid ??=
        LoadBuildGrid(obj.SourceAssetPath, obj.BuildCells ?? []);

    private static BuildGrid LoadBuildGrid(string path, BuildCell[] cells) =>
        new(string.IsNullOrEmpty(path) ? null : SchematicData.Load(path), cells);

    private SceneObject BuildStructure(string path, string pack, BuildCell[] cells, BuildGrid? source = null)
    {
        var grid = source?.WithEdits(cells) ?? LoadBuildGrid(path, cells);
        using var build = new SchematicPreviewBuild(this,
            string.IsNullOrEmpty(path) ? Localization.T("text.build.structure") : path,
            pack, Task.FromResult<SchematicData?>(null), CancellationToken.None, buildGrid: grid);
        while (!build.Advance())
            build.PendingTask?.GetAwaiter().GetResult();
        var result = build.TakeResult() ?? throw new InvalidDataException(build.Error ?? "Could not mesh the structure.");
        result.SourceAssetPath = path;
        result.BuildCells = cells;
        result.EditableGrid = grid;
        return result;
    }

    internal SceneObject SpawnBuildStructure(string path, string pack, BuildCell[] cells)
    {
        var result = BuildStructure(path, pack, cells);
        Viewport!.SceneObjects.Add(result);
        return result;
    }

    internal void RebuildBuildStructure(SceneObject target, string path, string pack, BuildCell[]? cells)
    {
        var replacement = BuildStructure(path, pack, cells ?? [],
            string.Equals(path, target.SourceAssetPath, StringComparison.Ordinal) ? target.EditableGrid : null);
        ReplaceObjectMeshesFromTempSpawn(target, replacement, replacement.ResourcePackId);
        target.BuildCells = cells;
        target.EditableGrid = replacement.EditableGrid;
        target.SchematicDimensions = replacement.SchematicDimensions;
    }
}
