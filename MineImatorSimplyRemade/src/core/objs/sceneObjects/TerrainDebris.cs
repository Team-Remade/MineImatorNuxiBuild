using System.Text.Json.Nodes;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;

namespace MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

internal sealed record TerrainDebrisCell(string Block, string Variant, vec3 Center);

internal sealed record TerrainDebris(float Speed, string ResourcePack, TerrainDebrisCell[] Cells)
{
    internal const string Source = "terrain_debris";
    private const string Key = "nuxi_terrain_debris";

    internal vec3 Center { get; } = Cells.Length == 0 ? vec3.Zero :
        Cells.Aggregate(vec3.Zero, (sum, cell) => sum + cell.Center) / Cells.Length;

    internal static TerrainDebris? Read(JsonObject document)
    {
        if (!document.ContainsKey(Key)) return null;
        if (document[Key] is not JsonObject data ||
            data["cells"] is not JsonArray { Count: >= 1 and <= SchematicDebrisRegion.MaxBlocks } cells)
            throw new InvalidDataException("A terrain debris burst must contain between 1 and 256 blocks.");
        float speed = ParticlePreset.Number(data, "speed", -1);
        if (speed is < 0 or > 100)
            throw new InvalidDataException("Invalid terrain debris launch speed.");

        return new TerrainDebris(speed, ParticlePreset.Text(data, "pack"),
            cells.Select(node =>
            {
                if (node is not JsonObject cell || string.IsNullOrWhiteSpace(ParticlePreset.Text(cell, "block")) ||
                    cell["center"] is not JsonArray { Count: 3 })
                    throw new InvalidDataException("A debris block must specify a block and center.");
                return new TerrainDebrisCell(ParticlePreset.Text(cell, "block"), ParticlePreset.Text(cell, "variant"),
                    ParticlePreset.Vector(cell, "center"));
            }).ToArray());
    }

    internal JsonObject CreatePreset() => new()
    {
        [Key] = new JsonObject
        {
            ["speed"] = Speed, ["pack"] = ResourcePack,
            ["cells"] = new JsonArray(Cells.Select(cell => (JsonNode)new JsonObject
            {
                ["block"] = cell.Block, ["variant"] = cell.Variant,
                ["center"] = new JsonArray(cell.Center.x, cell.Center.y, cell.Center.z)
            }).ToArray())
        },
        ["particles"] = new JsonObject
        {
            ["spawn_constant"] = false,
            ["destroy_at_time_seconds"] = 10,
            ["types"] = new JsonArray(new JsonObject
            {
                ["temp_type"] = Source,
                [ParticlePreset.RigidBodyKey] = true
            })
        }
    };
}
