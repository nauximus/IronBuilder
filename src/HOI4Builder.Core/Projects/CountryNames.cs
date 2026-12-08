using System.Text;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// One country's lists from common/names: first names, surnames and pilot callsigns.
public sealed record NameLists(
    IReadOnlyList<string> Male, IReadOnlyList<string> Female, IReadOnlyList<string> Surnames, IReadOnlyList<string> Callsigns);

// The names the game gives a country's randomly generated characters (generals, admirals,
// leaders of parties without one). A country without an entry in common/names makes the game
// log "Failed to generate a name for a character", so every country the mod adds gets one.
public static class CountryNames
{
    // the base-game country whose names fit each graphical culture
    private static readonly IReadOnlyDictionary<string, string> SourceByCulture = new Dictionary<string, string>
    {
        ["western_european_gfx"] = "ENG",
        ["eastern_european_gfx"] = "POL",
        ["middle_eastern_gfx"] = "TUR",
        ["african_gfx"] = "ETH",
        ["southamerican_gfx"] = "ARG",
        ["commonwealth_gfx"] = "AST",
        ["asian_gfx"] = "CHI",
    };

    public static string FilePath(ModProject project) => $"common/names/{project.ModId}_names.txt";

    // the tag whose names a country uses when it has no NamesFrom
    public static string DefaultSource(Country country) =>
        SourceByCulture.GetValueOrDefault(
            string.IsNullOrWhiteSpace(country.GraphicalCulture) ? CountryExporter.DefaultGraphicalCulture : country.GraphicalCulture,
            "ENG");

    public static string SourceFor(Country country) =>
        string.IsNullOrWhiteSpace(country.NamesFrom) ? DefaultSource(country) : country.NamesFrom.Trim().ToUpperInvariant();

    private static readonly object CacheLock = new();
    private static (string Key, IReadOnlyDictionary<string, NameLists> Lists)? _cache;

    // every country's names in the install's common/names, cached until those files change
    public static IReadOnlyDictionary<string, NameLists> LoadGame(string? installFolder, List<string>? warnings = null)
    {
        var empty = new Dictionary<string, NameLists>();
        if (string.IsNullOrWhiteSpace(installFolder))
            return empty;

        var dir = Path.Combine(installFolder, "common", "names");
        if (!Directory.Exists(dir))
            return empty;

        var files = Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var key = string.Join("|", files.Select(f => f + "@" + File.GetLastWriteTimeUtc(f).Ticks));
        lock (CacheLock)
        {
            if (_cache is { } cached && cached.Key == key)
                return cached.Lists;
        }

        var result = new Dictionary<string, NameLists>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            try
            {
                foreach (var entry in PdxParser.ParseFile(file).Entries)
                {
                    if (entry.Key is { } tag && entry.Value is PdxBlock block)
                        result[tag] = Read(block);
                }
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                warnings?.Add($"Could not read the game's {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        lock (CacheLock)
            _cache = (key, result);
        return result;
    }

    private static NameLists Read(PdxBlock block)
    {
        static List<string> List(PdxBlock? b) => b?.BareScalars().ToList() ?? new List<string>();

        return new NameLists(
            List(block.GetBlock("male")?.GetBlock("names")),
            List(block.GetBlock("female")?.GetBlock("names")),
            List(block.GetBlock("surnames")),
            List(block.GetBlock("callsigns")));
    }

    // The country's lists as they will be exported: its own where it has them, the source country's otherwise.
    public static NameLists ListsFor(Country country, IReadOnlyDictionary<string, NameLists> game)
    {
        var source = game.GetValueOrDefault(SourceFor(country));
        static IReadOnlyList<string> Pick(List<string> own, IReadOnlyList<string>? fallback) =>
            own.Count > 0 ? own : fallback ?? Array.Empty<string>();

        return new NameLists(
            Pick(country.MaleNames, source?.Male),
            Pick(country.FemaleNames, source?.Female),
            Pick(country.Surnames, source?.Surnames),
            source?.Callsigns ?? Array.Empty<string>());
    }

    // common/names/<mod>_names.txt for the mod's own countries, or null when none has names
    public static ExportFile? Build(
        ModProject project, IEnumerable<Country> own, IReadOnlyDictionary<string, NameLists> game, List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.Append(CountryExporter.GeneratedMarker).Append('\n');
        int written = 0;

        foreach (var country in own)
        {
            if (!string.IsNullOrWhiteSpace(country.NamesFrom) && game.Count > 0 && !game.ContainsKey(SourceFor(country)))
                warnings.Add($"{country.Tag} takes its character names from {SourceFor(country)}, which has no names in the game's common/names.");

            var lists = ListsFor(country, game);
            if (lists.Male.Count == 0 || lists.Surnames.Count == 0)
            {
                warnings.Add($"{country.Tag} has no character names (male first names and surnames), so the game can't name its " +
                             "generated generals and leaders. Add them on its Names & identities tab, or set the HOI4 install folder " +
                             "so they can be taken from a base-game country.");
                continue;
            }

            sb.Append(country.Tag).Append(" = {\n");
            sb.Append("\tmale = {\n\t\tnames = { ").Append(Join(lists.Male)).Append(" }\n\t}\n");
            if (lists.Female.Count > 0)
                sb.Append("\tfemale = {\n\t\tnames = { ").Append(Join(lists.Female)).Append(" }\n\t}\n");
            sb.Append("\tsurnames = { ").Append(Join(lists.Surnames)).Append(" }\n");
            if (lists.Callsigns.Count > 0)
                sb.Append("\tcallsigns = { ").Append(Join(lists.Callsigns)).Append(" }\n");
            sb.Append("}\n");
            written++;
        }

        // the game's names file has no byte order mark
        return written == 0 ? null : new ExportFile(FilePath(project), sb.ToString(), false);
    }

    // Names typed on the page: one per line or separated by commas.
    public static List<string> Parse(string? text) =>
        (text ?? "")
            .Split(new[] { '\n', '\r', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Trim().Replace("\"", ""))
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    public static string Format(IEnumerable<string> names) => string.Join("\n", names);

    private static string Join(IEnumerable<string> names) =>
        string.Join(" ", names.Select(n => n.Any(char.IsWhiteSpace) || n.Contains('=') ? $"\"{n}\"" : n));
}
