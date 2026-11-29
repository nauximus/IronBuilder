using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Map;

// A strategic region from map/strategicregions (weather, air zones). Every province,
// land or sea, has to be in exactly one of them.
public sealed class RegionInfo
{
    public int Id { get; init; }
    public string FileName { get; init; } = "";
    public string SourceFolder { get; set; } = "";
    public string NameKey { get; init; } = "";
    public List<int> Provinces { get; } = new();

    public override string ToString() => $"{Id} {NameKey}";
}

public static class StrategicRegions
{
    public static List<RegionInfo> ReadAll(IReadOnlyList<string> folders, List<string> warnings)
    {
        var byFile = new Dictionary<string, RegionInfo>(StringComparer.Ordinal);

        foreach (var folder in folders)
        {
            var dir = Path.Combine(folder, "map", "strategicregions");
            if (!Directory.Exists(dir))
                continue;

            foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
            {
                var name = Path.GetFileName(file);
                try
                {
                    var root = PdxParser.ParseFile(file);
                    if (root.GetBlock("strategic_region") is not { } block || block.GetInt("id") is not { } id)
                        continue;

                    var region = new RegionInfo
                    {
                        Id = id,
                        FileName = name,
                        SourceFolder = folder,
                        NameKey = block.GetString("name") ?? "",
                    };
                    if (block.GetBlock("provinces") is { } provinces)
                    {
                        foreach (var p in provinces.BareScalars())
                        {
                            if (int.TryParse(p, out var pid))
                                region.Provinces.Add(pid);
                        }
                    }
                    byFile[name] = region;
                }
                catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"map/strategicregions/{name}: {ex.Message}");
                }
            }
        }

        return byFile.Values.OrderBy(r => r.Id).ToList();
    }

    // The region file text with its provinces list replaced.
    public static string Rewrite(string original, IEnumerable<int> provinces, string key = "strategic_region")
    {
        var root = PdxParser.Parse(original);
        if (root.GetBlock(key) is not { } block)
            throw new InvalidDataException($"the file has no {key} block.");

        ReplaceProvinces(block, provinces);
        return PdxWriter.Write(root);
    }

    // Replaces (or adds) the bare provinces = { ... } list of a state or region block.
    public static void ReplaceProvinces(PdxBlock block, IEnumerable<int> provinces)
    {
        var list = new PdxBlock();
        foreach (var p in provinces.Distinct().OrderBy(p => p))
            list.AddBare(p.ToString());

        int at = block.Entries.FindIndex(e => e.Key == "provinces");
        if (at >= 0)
            block.Entries[at].Value = list;
        else
            block.Entries.Add(new PdxEntry("provinces", list));
    }
}
