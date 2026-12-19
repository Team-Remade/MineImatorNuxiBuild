using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.ui.Panels;

namespace MineImatorSimplyRemade.core.mdl;

public sealed record BuildCell(int X, int Y, int Z, string State);

internal sealed class BuildGrid
{
    internal const string Air = "minecraft:air";
    internal const int Limit = 1024;
    internal const int VolumeLimit = 8_388_608;
    private readonly SchematicData? _source;
    private readonly Dictionary<(int X, int Y, int Z), string> _edits = new();
    internal ivec3 Min { get; }
    internal ivec3 Max { get; }
    internal vec3 Origin { get; }

    internal BuildGrid(SchematicData? source, IReadOnlyList<BuildCell> edits)
    {
        _source = source;
        if (source is { EmbeddedModels.Length: > 0 })
            throw new InvalidDataException("Build Mode does not support schematics with embedded models.");
        Min = new ivec3(0);
        Max = new ivec3(source?.Width ?? 1, source?.Height ?? 1, source?.Length ?? 1);
        Origin = SchematicDebrisRegion.GridOrigin(new vec3(Max.x, Max.y, Max.z));
        foreach (var cell in edits)
        {
            if (cell == null || cell.X is < -Limit or >= Limit || cell.Y is < -Limit or >= Limit ||
                cell.Z is < -Limit or >= Limit || string.IsNullOrWhiteSpace(cell.State))
                throw new InvalidDataException("Invalid Build Mode cell.");
            _edits[(cell.X, cell.Y, cell.Z)] = cell.State;
            Min = new ivec3(Math.Min(Min.x, cell.X), Math.Min(Min.y, cell.Y), Math.Min(Min.z, cell.Z));
            Max = new ivec3(Math.Max(Max.x, cell.X + 1), Math.Max(Max.y, cell.Y + 1), Math.Max(Max.z, cell.Z + 1));
        }
        var size = Max - Min;
        if ((long)size.x * size.y * size.z > VolumeLimit)
            throw new InvalidDataException("The editable structure exceeds 8,388,608 cells.");
    }

    internal string Get(ivec3 cell) => _edits.TryGetValue((cell.x, cell.y, cell.z), out var state)
        ? state : GetOriginal(cell);

    internal string GetOriginal(ivec3 cell)
    {
        int index = SourceIndex(cell.x, cell.y, cell.z);
        if (index < 0 || _source == null) return Air;
        return _source.Palette is { } palette
            ? palette[_source.PaletteIndices[index]]
            : SpawnMenu.GetLegacyBuildState(_source, index);
    }

    private int SourceIndex(int x, int y, int z) =>
        _source is { } source && (uint)x < (uint)source.Width && (uint)y < (uint)source.Height &&
        (uint)z < (uint)source.Length ? (y * source.Length + z) * source.Width + x : -1;

    internal static bool IsAir(string state) => state is Air or "minecraft:cave_air" or "minecraft:void_air"
        or "air" or "cave_air" or "void_air";

    internal BuildGrid WithEdits(BuildCell[] edits) => new(_source, edits);

    internal SchematicData Compose(out vec3 meshOffset)
    {
        meshOffset = vec3.Zero;
        if (_edits.Count == 0 && _source != null) return _source;

        var size = Max - Min;
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        var palette = new Dictionary<int, string>();
        var indices = new int[size.x * size.y * size.z];
        byte[]? legacyBlocks = null, metadata = null, addBlocks = null;
        var legacy = _source is { Palette: null } source ? source : null;
        if (legacy != null)
        {
            legacyBlocks = new byte[indices.Length];
            if (legacy.Metadata.Length != 0) metadata = new byte[indices.Length];
            if (legacy.AddBlocks.Length != 0) addBlocks = new byte[(indices.Length + 1) / 2];
        }
        int i = 0;
        for (int y = Min.y; y < Max.y; y++)
        for (int z = Min.z; z < Max.z; z++)
        for (int x = Min.x; x < Max.x; x++)
        {
            if (!_edits.TryGetValue((x, y, z), out string? state))
            {
                if (legacy == null)
                    state = GetOriginal(new ivec3(x, y, z));
                else
                {
                    // Keep original IDs and metadata so the legacy mesher still resolves neighboring blocks.
                    state = Air;
                    int sourceIndex = SourceIndex(x, y, z);
                    if (sourceIndex >= 0)
                    {
                        legacyBlocks![i] = legacy.Blocks[sourceIndex];
                        if (metadata != null) metadata[i] = legacy.Metadata[sourceIndex];
                        if (addBlocks != null)
                            addBlocks[i >> 1] |= (byte)(legacy.GetLegacyHighBits(sourceIndex) << ((i & 1) * 4));
                    }
                }
            }
            if (IsAir(state)) state = Air;
            if (!names.TryGetValue(state, out int index))
            {
                index = names.Count;
                names.Add(state, index);
                palette.Add(index, state);
            }
            indices[i++] = index;
        }
        meshOffset = Origin + new vec3(Min.x, Min.y, Min.z) -
                     SchematicDebrisRegion.GridOrigin(new vec3(size.x, size.y, size.z));
        return SchematicData.FromBuildPalette(size.x, size.y, size.z, palette, indices, legacyBlocks, metadata, addBlocks);
    }

    internal static bool IntersectsSourceBounds(vec3 origin, vec3 ray, vec3 dimensions, float reach) =>
        ClipRay(origin - SchematicDebrisRegion.GridOrigin(dimensions), ray, new ivec3(0),
            new ivec3((int)dimensions.x, (int)dimensions.y, (int)dimensions.z), reach, out _, out _, out _);

    private static bool ClipRay(vec3 origin, vec3 ray, ivec3 min, ivec3 max, float reach,
        out ivec3 face, out float distance, out float exit)
    {
        face = new ivec3(0);
        distance = 0;
        exit = reach;
        if (!float.IsFinite(origin.LengthSqr) || !float.IsFinite(ray.LengthSqr) || ray.LengthSqr == 0)
            return false;
        for (int axis = 0; axis < 3; axis++)
        {
            if (ray[axis] == 0)
            {
                if (origin[axis] < min[axis] || origin[axis] >= max[axis]) return false;
                continue;
            }
            float a = (min[axis] - origin[axis]) / ray[axis];
            float b = (max[axis] - origin[axis]) / ray[axis];
            float enter = MathF.Min(a, b);
            if (enter >= distance && enter >= 0)
            {
                distance = enter;
                face = new ivec3(0);
                face[axis] = -Math.Sign(ray[axis]);
            }
            exit = MathF.Min(exit, MathF.Max(a, b));
        }
        return distance < exit;
    }

    internal bool TryHit(vec3 origin, vec3 ray, float reach, out ivec3 cell, out ivec3 face, out float distance)
    {
        cell = new ivec3(0);
        origin -= Origin;
        if (!ClipRay(origin, ray, Min, Max, reach, out face, out distance, out float exit)) return false;

        var point = origin + ray * MathF.BitIncrement(distance);
        var step = new ivec3(0);
        var next = new vec3(float.PositiveInfinity);
        for (int axis = 0; axis < 3; axis++)
        {
            step[axis] = Math.Sign(ray[axis]);
            int floor = (int)MathF.Floor(point[axis]);
            if (step[axis] < 0 && point[axis] == floor) floor--;
            cell[axis] = Math.Clamp(floor, Min[axis], Max[axis] - 1);
            if (step[axis] != 0)
                next[axis] = (cell[axis] + (step[axis] > 0 ? 1 : 0) - origin[axis]) / ray[axis];
        }
        while (distance < exit)
        {
            if (!IsAir(Get(cell))) return true;
            float crossing = MathF.Min(next.x, MathF.Min(next.y, next.z));
            if (crossing >= exit) break;
            distance = crossing;
            face = new ivec3(0);
            for (int axis = 0; axis < 3; axis++)
            {
                if (next[axis] != crossing) continue;
                cell[axis] += step[axis];
                if (face == new ivec3(0)) face[axis] = -step[axis];
                next[axis] = (cell[axis] + (step[axis] > 0 ? 1 : 0) - origin[axis]) / ray[axis];
            }
            if (cell.x < Min.x || cell.x >= Max.x || cell.y < Min.y || cell.y >= Max.y ||
                cell.z < Min.z || cell.z >= Max.z) break;
        }
        return false;
    }
}
