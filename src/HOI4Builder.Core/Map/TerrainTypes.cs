using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Map;

// A terrain category (plains, forest, ocean...) as common/terrain defines it.
public sealed record TerrainCategory(string Name, int Color, bool IsWater);

// A terrain.bmp palette index and the category its pixels count as.
public sealed record TerrainTexture(int Index, string Name, string Category);

// common/terrain/*.txt: the categories provinces use in definition.csv, and which
// terrain.bmp palette index belongs to which category.
public sealed class TerrainTypes
{
    public IReadOnlyList<TerrainCategory> Categories { get; init; } = Array.Empty<TerrainCategory>();
    public IReadOnlyList<TerrainTexture> Textures { get; init; } = Array.Empty<TerrainTexture>();

    public TerrainCategory? Find(string name) => Categories.FirstOrDefault(c => c.Name == name);

    public static TerrainTypes Read(IReadOnlyList<string> folders, List<string> warnings)
    {
        var categories = new Dictionary<string, TerrainCategory>(StringComparer.Ordinal);
        var textures = new Dictionary<int, TerrainTexture>();

        foreach (var folder in folders)
        {
            var dir = Path.Combine(folder, "common", "terrain");
            if (!Directory.Exists(dir))
                continue;

            foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
            {
                try
                {
                    var root = PdxParser.ParseFile(file);

                    if (root.GetBlock("categories") is { } cats)
                    {
                        foreach (var entry in cats.Entries)
                        {
                            if (entry.Key is not { } name || entry.Value is not PdxBlock block)
                                continue;
                            int color = block.GetBlock("color") is { } c && ReadRgb(c) is { } rgb ? rgb : MapRenderer.Argb(128, 128, 128);
                            bool water = block.Find("is_water")?.Value is PdxScalar { IsYes: true }
                                         || block.GetString("sound_type") == "sea";
                            categories[name] = new TerrainCategory(name, color, water);
                        }
                    }

                    if (root.GetBlock("terrain") is { } terrain)
                    {
                        foreach (var entry in terrain.Entries)
                        {
                            if (entry.Key is not { } name || entry.Value is not PdxBlock block)
                                continue;
                            if (block.GetBlock("color")?.BareScalars().FirstOrDefault() is { } idx
                                && int.TryParse(idx, out var index) && index is >= 0 and < 256)
                            {
                                textures[index] = new TerrainTexture(index, name, block.GetString("type") ?? "");
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"{file}: {ex.Message}");
                }
            }
        }

        return new TerrainTypes
        {
            Categories = categories.Values.ToList(),
            Textures = textures.Values.OrderBy(t => t.Index).ToList(),
        };
    }

    private static int? ReadRgb(PdxBlock block)
    {
        var values = block.BareScalars().Select(v => int.TryParse(v, out var n) ? n : -1).ToList();
        return values.Count >= 3 && values.Take(3).All(v => v is >= 0 and <= 255)
            ? MapRenderer.Argb((byte)values[0], (byte)values[1], (byte)values[2])
            : null;
    }
}
