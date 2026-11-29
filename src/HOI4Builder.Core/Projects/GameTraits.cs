using System.Collections.Concurrent;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public enum TraitRole { CountryLeader, Army, Navy }

// One trait the game defines. Kind is the unit leader trait_type without "_trait"
// ("personality", "assignable", "basic_terrain", ...), or "" for country leader and advisor traits.
public sealed record TraitInfo(string Id, string Name, string Kind)
{
    public string Display => Name == Id ? Id : $"{Name} ({Id})";
}

// The traits in the install folder, for the picker and the health check. Country leaders and
// advisors share common/country_leader; generals and admirals come from common/unit_leader,
// split by the trait's type. Names come from the English localisation. Cached per install.
public static class GameTraits
{
    private sealed record Catalog(IReadOnlyList<TraitInfo> Leader, IReadOnlyList<TraitInfo> Army, IReadOnlyList<TraitInfo> Navy);

    private static readonly ConcurrentDictionary<string, Catalog> Cache = new();

    public static TraitRole RoleOf(string roleName) => roleName switch
    {
        "general" => TraitRole.Army,
        "admiral" => TraitRole.Navy,
        _ => TraitRole.CountryLeader,
    };

    // empty when there is no install folder to read
    public static IReadOnlyList<TraitInfo> For(string? installFolder, TraitRole role)
    {
        if (Load(installFolder) is not { } catalog)
            return Array.Empty<TraitInfo>();
        return role switch
        {
            TraitRole.Army => catalog.Army,
            TraitRole.Navy => catalog.Navy,
            _ => catalog.Leader,
        };
    }

    public static bool IsAvailable(string? installFolder) => Load(installFolder) is { Leader.Count: > 0 };

    public static TraitInfo? Find(string? installFolder, TraitRole role, string id) =>
        For(installFolder, role).FirstOrDefault(t => t.Id == id);

    private static Catalog? Load(string? installFolder)
    {
        if (string.IsNullOrWhiteSpace(installFolder) || !Directory.Exists(Path.Combine(installFolder, "common")))
            return null;

        return Cache.GetOrAdd(Path.GetFullPath(installFolder), Read);
    }

    private static Catalog Read(string folder)
    {
        var leader = new List<(string Id, string Kind)>();
        var army = new List<(string Id, string Kind)>();
        var navy = new List<(string Id, string Kind)>();

        foreach (var trait in TraitBlocks(Path.Combine(folder, "common", "country_leader")))
            leader.Add((trait.Key!, ""));

        foreach (var trait in TraitBlocks(Path.Combine(folder, "common", "unit_leader")))
        {
            var block = (PdxBlock)trait.Value;
            var kind = (block.GetString("trait_type") ?? "").Trim();
            if (kind.EndsWith("_trait", StringComparison.Ordinal))
                kind = kind[..^"_trait".Length];

            var types = TypesOf(block);
            if (types.Overlaps(new[] { "all", "land", "corps_commander", "field_marshal" }))
                army.Add((trait.Key!, kind));
            if (types.Overlaps(new[] { "all", "navy" }))
                navy.Add((trait.Key!, kind));
        }

        var names = GameLocalisation.English(folder);

        IReadOnlyList<TraitInfo> Finish(List<(string Id, string Kind)> list) => list
            .GroupBy(t => t.Id, StringComparer.Ordinal).Select(g => g.First())
            .Select(t => new TraitInfo(t.Id, NameOf(names, t.Id), t.Kind))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToList();

        return new Catalog(Finish(leader), Finish(army), Finish(navy));
    }

    // the entries of every leader_traits block in the folder's .txt files
    private static IEnumerable<PdxEntry> TraitBlocks(string dir)
    {
        if (!Directory.Exists(dir))
            yield break;

        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            PdxBlock root;
            try
            {
                root = PdxParser.ParseFile(file);
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var list in root.FindAll("leader_traits"))
                if (list.Value is PdxBlock traits)
                    foreach (var entry in traits.Entries)
                        if (entry.Key is { } key && entry.Value is PdxBlock && GameLists.IsScriptId(key))
                            yield return entry;
        }
    }

    // "type = land" or "type = { land navy }"; a trait without a type is for every leader
    private static HashSet<string> TypesOf(PdxBlock block)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in block.FindAll("type"))
        {
            if (entry.Value is PdxScalar s)
                set.Add(s.Text.Trim());
            else if (entry.Value is PdxBlock b)
                foreach (var t in b.BareScalars())
                    set.Add(t.Trim());
        }
        if (set.Count == 0)
            set.Add("all");
        return set;
    }

    private static string NameOf(IReadOnlyDictionary<string, string> names, string id)
    {
        if (!names.TryGetValue(id, out var text))
            return id;
        // drop colour codes such as §Y...§! and stray markup; fall back to the id when nothing is left
        var clean = System.Text.RegularExpressions.Regex.Replace(text, "§.|£\\S+|\\$[^$]*\\$", "").Trim().Trim('"').Trim();
        return clean.Length == 0 ? id : clean;
    }
}
