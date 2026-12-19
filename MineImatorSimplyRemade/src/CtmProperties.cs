namespace MineImatorSimplyRemade;

public class CtmProperties
{
    public string PropertiesPath { get; set; } = "";
    public string PackId { get; set; } = "";
    public string Directory { get; set; } = "";
    
    public List<string> MatchTiles { get; set; } = new();
    public List<string> MatchBlocks { get; set; } = new();
    public string Method { get; set; } = "ctm_compact";
    public string Connect { get; set; } = "";
    public List<string> Tiles { get; set; } = new();
    public int Width { get; private set; }
    public int Height { get; private set; }
    public string Symmetry { get; private set; } = "";
    internal long[]? CumulativeWeights { get; private set; }
    internal string?[] TilePaths { get; set; } = [];
    public List<string> Faces { get; set; } = new();
    
    public static CtmProperties Parse(string text, string propertiesPath, string packId)
    {
        var props = new CtmProperties
        {
            PropertiesPath = propertiesPath,
            PackId = MinecraftDataLoader.GetResourcePackId(packId),
            Directory = Path.GetDirectoryName(propertiesPath) ?? ""
        };
        
        int[]? weights = null;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("#"))
                continue;
            
            var eqIdx = trimmed.IndexOf('=');
            if (eqIdx < 0) continue;
            
            var key = trimmed[..eqIdx].Trim().ToLowerInvariant();
            var value = trimmed[(eqIdx + 1)..].Trim();
            
            switch (key)
            {
                case "matchtiles":
                    props.MatchTiles = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                    break;
                case "matchblocks":
                case "matchblock":
                    props.MatchBlocks = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                    break;
                case "method":
                    props.Method = value.ToLowerInvariant();
                    break;
                case "tiles":
                    props.Tiles = ParseTileRange(value);
                    break;
                case "connect":
                    props.Connect = value.ToLowerInvariant();
                    break;
                case "faces":
                    props.Faces = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                    break;
                case "width":
                    props.Width = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "height":
                    props.Height = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "symmetry":
                    props.Symmetry = value.ToLowerInvariant();
                    break;
                case "weights":
                    weights = value.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries)
                        .Select(token => int.Parse(token, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    break;
            }
        }

        if (props.Method == "random" && weights is { Length: > 0 } && props.Tiles.Count > 0)
        {
            long total = 0;
            int count = Math.Min(weights.Length, props.Tiles.Count);
            for (int i = 0; i < count; i++)
            {
                if (weights[i] < 0) throw new FormatException("CTM weights cannot be negative.");
                total += weights[i];
            }
            long average = total / count;
            var cumulative = new long[props.Tiles.Count];
            total = 0;
            for (int i = 0; i < cumulative.Length; i++)
                cumulative[i] = total += i < count ? weights[i] : average;
            if (total == 0) throw new FormatException("CTM random weights must have a positive sum.");
            props.CumulativeWeights = cumulative;
        }
        
        return props;
    }
    
    private static List<string> ParseTileRange(string value)
    {
        var tiles = new List<string>();
        value = value.Trim();

        if (string.IsNullOrEmpty(value))
            return tiles;

        var separators = new[] { ' ', '\t', ',' };
        var tokens = value.Split(separators, StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            var range = token.AsSpan();
            int dash = range.IndexOf('-');
            if (dash > 0 && int.TryParse(range[..dash], out int start) && int.TryParse(range[(dash + 1)..], out int end))
            {
                if (start < 0 || end < start || (long)end - start > 65535)
                    throw new FormatException($"Invalid CTM tile range '{token}'.");
                for (long i = start; i <= end; i++)
                    tiles.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (token[0] == '<' && !UsesBaseTile(token))
                throw new FormatException($"Unknown CTM tile placeholder '{token}'.");
            else
                tiles.Add(token);
            if (tiles.Count > 65536) throw new FormatException("Too many CTM tiles in one rule.");
        }

        return tiles;
    }

    internal static bool UsesBaseTile(string tile) => tile is "<default>" or "<skip>";
}
