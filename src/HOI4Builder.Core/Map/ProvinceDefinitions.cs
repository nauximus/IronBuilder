using System.Globalization;

namespace HOI4Builder.Core.Map;

public enum ProvinceKind
{
    Land,
    Sea,
    Lake,
}

// One row of map/definition.csv: id;r;g;b;type;coastal;terrain;continent
public sealed record ProvinceDefinition(
    int Id,
    byte R,
    byte G,
    byte B,
    ProvinceKind Kind,
    bool Coastal,
    string Terrain,
    int Continent)
{
    public int ColorKey => (R << 16) | (G << 8) | B;
}

public static class ProvinceDefinitions
{
    // one definition.csv row, in the game's own format
    public static string Format(ProvinceDefinition d) =>
        $"{d.Id};{d.R};{d.G};{d.B};{d.Kind.ToString().ToLowerInvariant()};{(d.Coastal ? "true" : "false")};{d.Terrain};{d.Continent}";

    // Rows that can't be read are reported and skipped. Province 0 is the game's
    // placeholder row and is kept out of the result.
    public static List<ProvinceDefinition> Parse(string text, List<string> warnings)
    {
        var result = new List<ProvinceDefinition>();
        int lineNumber = 0;

        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var parts = line.Split(';');
            if (parts.Length < 5
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                || !byte.TryParse(parts[1], out byte r)
                || !byte.TryParse(parts[2], out byte g)
                || !byte.TryParse(parts[3], out byte b))
            {
                warnings.Add($"definition.csv line {lineNumber} could not be read.");
                continue;
            }

            if (id <= 0)
                continue;

            var kind = parts[4].Trim().ToLowerInvariant() switch
            {
                "sea" => ProvinceKind.Sea,
                "lake" => ProvinceKind.Lake,
                _ => ProvinceKind.Land,
            };

            bool coastal = parts.Length > 5 && parts[5].Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            string terrain = parts.Length > 6 ? parts[6].Trim() : "";
            int continent = parts.Length > 7 && int.TryParse(parts[7], out var c) ? c : 0;

            result.Add(new ProvinceDefinition(id, r, g, b, kind, coastal, terrain, continent));
        }

        return result;
    }
}
