using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Map;

// The game's (and base mod's) states and country tags, read once per set of folders and
// kept for later calls. Health checks and export use it; it is much lighter than MapData.
public sealed class BaseGameIndex
{
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, BaseGameIndex> Cache = new(StringComparer.Ordinal);

    private BaseGameIndex(
        IReadOnlyDictionary<int, StateInfo> states,
        IReadOnlySet<string> tags,
        IReadOnlyDictionary<string, string> countryNames,
        IReadOnlyList<string> categories,
        IReadOnlyList<string> warnings)
    {
        Categories = categories;
        States = states;
        Tags = tags;
        CountryNames = countryNames;
        Warnings = warnings;
    }

    // tag -> the game's name for it (e.g. GER -> Germany)
    public IReadOnlyDictionary<string, string> CountryNames { get; }

    public IReadOnlyDictionary<int, StateInfo> States { get; }

    // every tag defined in common/country_tags of the folders
    public IReadOnlySet<string> Tags { get; }

    // state categories from common/state_category (rural, town, city, ...)
    public IReadOnlyList<string> Categories { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool IsEmpty => States.Count == 0 && Tags.Count == 0;

    // the index for a project's map folders (the game, then the base mod)
    public static BaseGameIndex For(ModProject project) => For(MapData.SourceFolders(project));

    public static BaseGameIndex For(IReadOnlyList<string> folders)
    {
        var key = string.Join("|", folders);
        lock (CacheLock)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
        }

        var index = Load(folders);
        lock (CacheLock)
            Cache[key] = index;
        return index;
    }

    // after the game or mod files change on disk (the map editor's Reload)
    public static void ClearCache()
    {
        lock (CacheLock)
            Cache.Clear();
    }

    private static BaseGameIndex Load(IReadOnlyList<string> folders)
    {
        var warnings = new List<string>();
        var byFile = new Dictionary<string, StateInfo>(StringComparer.Ordinal);
        var tags = new HashSet<string>(StringComparer.Ordinal);

        foreach (var folder in folders.Where(Directory.Exists))
        {
            foreach (var (name, state) in StateFiles.ReadFolder(folder, warnings))
                byFile[name] = state;

            foreach (var tag in CountryImporter.ReadCountryTags(folder, warnings).Keys)
                tags.Add(tag);
        }

        var stateNames = MapData.ReadStateNames(folders, warnings);
        var states = new Dictionary<int, StateInfo>();
        foreach (var state in byFile.Values)
        {
            if (stateNames.TryGetValue(state.NameKey, out var name) && !string.IsNullOrWhiteSpace(name))
                state.Name = name;
            states[state.Id] = state;
        }

        var colors = new Dictionary<string, Rgb>(StringComparer.Ordinal);
        var countryNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in folders.Where(Directory.Exists))
            MapData.ReadCountries(folder, colors, countryNames, warnings);

        return new BaseGameIndex(states, tags, countryNames, ReadCategories(folders, warnings), warnings);
    }

    internal static List<string> ReadCategories(IReadOnlyList<string> folders, List<string> warnings)
    {
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            var dir = Path.Combine(folder, "common", "state_category");
            if (!Directory.Exists(dir))
                continue;

            foreach (var file in Directory.EnumerateFiles(dir, "*.txt"))
            {
                try
                {
                    if (Script.PdxParser.Parse(File.ReadAllText(file)).GetBlock("state_categories") is { } block)
                    {
                        foreach (var entry in block.Entries)
                        {
                            if (entry.Key is { } key && entry.Value is Script.PdxBlock)
                                result.Add(key);
                        }
                    }
                }
                catch (Exception ex) when (ex is Script.PdxParseException or IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"common/state_category/{Path.GetFileName(file)}: {ex.Message}");
                }
            }
        }
        return result.ToList();
    }
}
