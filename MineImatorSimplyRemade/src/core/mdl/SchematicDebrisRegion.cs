using MineImatorSimplyRemade.core.math;

namespace MineImatorSimplyRemade.core.mdl;

public enum SchematicDebrisShape { Box, Ellipsoid, Cylinder }

public sealed record SchematicDebrisRegion(int MinX, int MinY, int MinZ, int MaxX, int MaxY, int MaxZ)
{
    internal const int MaxBlocks = 256;
    public SchematicDebrisShape Shape { get; init; }

    internal vec3 Min => new(MinX, MinY, MinZ);
    internal vec3 Max => new(MaxX, MaxY, MaxZ);

    internal static SchematicDebrisRegion FromCorners(vec3 min, vec3 max, SchematicDebrisShape shape) =>
        new((int)min.x, (int)min.y, (int)min.z, (int)max.x, (int)max.y, (int)max.z) { Shape = shape };

    internal static vec3 GridOrigin(vec3 dimensions) => new(-dimensions.x / 2f, 0, -dimensions.z / 2f);

    internal IEnumerable<(int Index, vec3 Center)> Cells(int width, int height, int length)
    {
        if (MinX < 0 || MinY < 0 || MinZ < 0 || MaxX < MinX || MaxY < MinY || MaxZ < MinZ ||
            MaxX >= width || MaxY >= height || MaxZ >= length ||
            Shape is not (SchematicDebrisShape.Box or SchematicDebrisShape.Ellipsoid or SchematicDebrisShape.Cylinder))
            throw new InvalidDataException("The debris box must be inside the schematic, with each start coordinate at or below its end.");

        for (int y = MinY; y <= MaxY; y++)
        for (int z = MinZ; z <= MaxZ; z++)
        for (int x = MinX; x <= MaxX; x++)
        {
            if (Shape != SchematicDebrisShape.Box)
            {
                double dx = NormalizedCenter(x, MinX, MaxX), dz = NormalizedCenter(z, MinZ, MaxZ);
                double dy = Shape == SchematicDebrisShape.Ellipsoid ? NormalizedCenter(y, MinY, MaxY) : 0;
                if (dx * dx + dy * dy + dz * dz > 1) continue;
            }
            yield return ((y * length + z) * width + x,
                new vec3(x - (width - 1) * 0.5f, y + 0.5f, z - (length - 1) * 0.5f));
        }

        static double NormalizedCenter(int cell, int min, int max) => (2.0 * cell - min - max) / (max - min + 1);
    }
}
