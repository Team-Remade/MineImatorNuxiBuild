using MineImatorSimplyRemade.core.math;

namespace MineImatorSimplyRemade;

internal static class CtmResolver
{
    // OptiFine's 47-tile template, in tile order. Bits: L, R, T, B, TL, TR, BR, BL.
    private static ReadOnlySpan<byte> StandardMasks =>
    [
        0, 2, 3, 1, 10, 9, 14, 11, 47, 79, 159, 63,
        8, 74, 203, 137, 6, 5, 7, 13, 31, 143, 207, 111,
        12, 110, 255, 157, 78, 139, 46, 75, 191, 127, 175, 95,
        4, 38, 55, 21, 39, 29, 23, 141, 223, 239, 15
    ];

    internal static int TileCount(CtmProperties rule)
    {
        long count = rule.Method switch
        {
            "ctm" => 47,
            "ctm_compact" => 5,
            "horizontal" or "vertical" => 4,
            "fixed" or "top" => 1,
            "random" => rule.Tiles.Count,
            "repeat" when rule.Width > 0 && rule.Height > 0 => (long)rule.Width * rule.Height,
            _ => 0
        };
        return count <= rule.Tiles.Count ? (int)count : 0;
    }

    internal static bool TryResolve(string blockName, string textureKey, string faceName, string worldFaceName,
        ivec3 cell, ivec3 size, ivec3 right, ivec3 down, string resourcePackId, uint baseTexture, Span<uint> textures)
    {
        var rule = FindRule(blockName, textureKey, faceName, resourcePackId);
        if (rule == null)
            return false;

        Span<int> tiles = stackalloc int[4];
        string selectionFace = rule.Method is "repeat" or "random" ? worldFaceName : faceName;
        if (!TrySelectTiles(rule, new RepeatedNeighbors(cell, size), selectionFace, cell, right, down, tiles))
            return false;

        for (int i = 0; i < tiles.Length; i++)
        {
            int previous = tiles[..i].IndexOf(tiles[i]);
            uint texture = previous >= 0 ? textures[previous] :
                CtmProperties.UsesBaseTile(rule.Tiles[tiles[i]]) ? baseTexture :
                CtmAtlas.ResolveTileTexture(rule, tiles[i], resourcePackId, blockName);
            if (texture == 0)
                return false;
            textures[i] = texture;
        }
        return true;
    }

    internal static CtmProperties? FindRule(string blockName, string textureKey, string faceName, string resourcePackId) =>
        CtmAtlas.FindRule(blockName, textureKey, resourcePackId, rule => FaceMatchesRule(faceName, rule));

    private static bool FaceMatchesRule(string faceName, CtmProperties rule)
    {
        if (rule.Faces.Count == 0)
            return true;

        foreach (var face in rule.Faces)
        {
            string lower = face.ToLowerInvariant();
            if (lower == faceName || lower == "all" ||
                lower == "sides" && IsSideFace(faceName) ||
                lower == "top" && faceName == "up" ||
                lower == "bottom" && faceName == "down")
                return true;
        }
        return false;
    }

    internal static bool IsSideFace(string faceName) => faceName is "north" or "south" or "east" or "west";

    internal interface INeighbors
    {
        bool Connects(ivec3 offset);
    }

    private readonly record struct RepeatedNeighbors(ivec3 Cell, ivec3 Size) : INeighbors
    {
        public bool Connects(ivec3 offset) => InBounds(Cell + offset, Size);
    }

    internal static bool TrySelectTiles<T>(CtmProperties rule, T neighbors, string faceName, ivec3 cell,
        ivec3 right, ivec3 down, Span<int> tiles) where T : struct, INeighbors
    {
        switch (rule.Method)
        {
            case "top":
                if (!IsSideFace(faceName) || !neighbors.Connects(new ivec3(0, 1, 0))) return false;
                tiles.Clear();
                break;
            case "repeat":
                (int u, int v) = faceName switch
                {
                    "north" => (-cell.x - 1, -cell.y),
                    "south" => (cell.x, -cell.y),
                    "west" => (cell.z, -cell.y),
                    "east" => (-cell.z - 1, -cell.y),
                    "down" => (cell.x, -cell.z - 1),
                    "up" => (cell.x, cell.z),
                    _ => (0, 0)
                };
                tiles.Fill(Wrap(v, rule.Height) * rule.Width + Wrap(u, rule.Width));
                break;
            case "random":
                tiles.Fill(RandomTile(rule, cell, faceName));
                break;
            default:
                SelectTiles(rule.Method, neighbors, right, down, tiles);
                break;
        }
        return true;

        static int Wrap(int value, int size) => (value % size + size) % size;
    }

    private static int RandomTile(CtmProperties rule, ivec3 cell, string faceName)
    {
        uint face = faceName switch { "down" => 0, "up" => 1, "north" => 2, "south" => 3, "west" => 4, "east" => 5, _ => 6 };
        face = rule.Symmetry switch { "all" => 0, "opposite" => face & ~1u, _ => face };
        ulong hash = unchecked((ulong)(long)cell.x * 0x9E3779B185EBCA87UL ^
            (ulong)(long)cell.y * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(long)cell.z * 0x165667B19E3779F9UL ^ face);
        hash = unchecked((hash ^ (hash >> 30)) * 0xBF58476D1CE4E5B9UL);
        hash = unchecked((hash ^ (hash >> 27)) * 0x94D049BB133111EBUL);
        hash ^= hash >> 31;
        if (rule.CumulativeWeights is not { } cumulative) return (int)(hash % (ulong)rule.Tiles.Count);
        long choice = (long)(hash % (ulong)cumulative[^1]);
        int lo = 0, hi = cumulative.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (choice < cumulative[mid]) hi = mid;
            else lo = mid + 1;
        }
        return lo;
    }

    private static void SelectTiles<T>(string method, T neighbors, ivec3 right, ivec3 down, Span<int> tiles)
        where T : struct, INeighbors
    {
        if (method == "fixed")
        {
            tiles.Fill(0);
            return;
        }

        if (method == "horizontal")
        {
            tiles.Fill(StripTile(right != ivec3.Zero && neighbors.Connects(-right),
                right != ivec3.Zero && neighbors.Connects(right)));
            return;
        }

        bool top = down != ivec3.Zero && neighbors.Connects(-down);
        bool bottom = down != ivec3.Zero && neighbors.Connects(down);
        if (method == "vertical")
        {
            tiles.Fill(StripTile(bottom, top));
            return;
        }

        bool left = right != ivec3.Zero && neighbors.Connects(-right);
        bool rightConnected = right != ivec3.Zero && neighbors.Connects(right);
        // A diagonal matters only when both of its bordering edges connect.
        bool topLeft = left && top && neighbors.Connects(-right - down);
        bool topRight = rightConnected && top && neighbors.Connects(right - down);
        bool bottomRight = rightConnected && bottom && neighbors.Connects(right + down);
        bool bottomLeft = left && bottom && neighbors.Connects(-right + down);
        if (method == "ctm")
        {
            byte mask = (byte)((left ? 1 : 0) | (rightConnected ? 2 : 0) | (top ? 4 : 0) | (bottom ? 8 : 0) |
                (topLeft ? 16 : 0) | (topRight ? 32 : 0) | (bottomRight ? 64 : 0) | (bottomLeft ? 128 : 0));
            tiles.Fill(StandardMasks.IndexOf(mask));
            return;
        }

        tiles[0] = CompactTile(left, top, topLeft);
        tiles[1] = CompactTile(rightConnected, top, topRight);
        tiles[2] = CompactTile(rightConnected, bottom, bottomRight);
        tiles[3] = CompactTile(left, bottom, bottomLeft);
    }

    private static int StripTile(bool negative, bool positive) =>
        positive ? (negative ? 1 : 0) : (negative ? 2 : 3);

    private static int CompactTile(bool horizontal, bool vertical, bool diagonal) =>
        horizontal ? (vertical ? (diagonal ? 1 : 4) : 3) : (vertical ? 2 : 0);

    private static bool InBounds(ivec3 cell, ivec3 size) =>
        cell.x >= 0 && cell.x < size.x && cell.y >= 0 && cell.y < size.y && cell.z >= 0 && cell.z < size.z;
}
