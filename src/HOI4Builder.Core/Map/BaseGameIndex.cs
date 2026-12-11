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
        IReadOnlyList<string> resources,
        IReadOnlyList<string> stateBuildings,
        IReadOnlyList<string> provinceBuildings,
        IReadOnlyList<string> warnings)
    {
        Categories = categories;
        Resources = resources;
        StateBuildingTypes = stateBuildings;
        ProvinceBuildingTypes = provinceBuildings;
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

    // resource types (oil, steel, ...) from common/resources
    public IReadOnlyList<string> Resources { get; }

    // building types from common/buildings: per state (infrastructure, arms_factory...) and per province (naval_base, bunker...)
    public IReadOnlyList<string> StateBuildingTypes { get; }
    public IReadOnlyList<string> ProvinceBuildingTypes { get; }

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
        Projects.GameForces.ClearCache();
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

        var (stateBuildings, provinceBuildings) = ReadBuildingTypes(folders, warnings);
        return new BaseGameIndex(states, tags, countryNames, ReadCategories(folders, warnings),
            ReadBlockKeys(folders, Path.Combine("common", "resources"), "resources", warnings), stateBuildings, provinceBuildings, warnings);
    }

    // the keys of the named top-level block in every file of a folder
    internal static List<string> ReadBlockKeys(IReadOnlyList<string> folders, string dir, string blockName, List<string> warnings)
    {
        var result = new List<string>();
        foreach (var block in ReadBlocks(folders, dir, blockName, warnings))
        {
            foreach (var entry in block.Entries)
            {
                if (entry.Key is { } key && entry.Value is Script.PdxBlock && !result.Contains(key))
                    result.Add(key);
            }
        }
        return result;
    }

    // Building types the editor can set by level: landmarks (scripted) and spawn markers are left out.
    // A building with level_cap = { province_max = ... } is built per province.
    internal static (List<string> State, List<string> Province) ReadBuildingTypes(IReadOnlyList<string> folders, List<string> warnings)
    {
        var state = new List<string>();
        var province = new List<string>();
        foreach (var block in ReadBlocks(folders, Path.Combine("common", "buildings"), "buildings", warnings))
        {
            foreach (var entry in block.Entries)
            {
                if (entry.Key is not { } key || entry.Value is not Script.PdxBlock def
                    || key.EndsWith("_spawn", StringComparison.Ordinal) || key.StartsWith("landmark_", StringComparison.Ordinal)
                    || state.Contains(key) || province.Contains(key))
                    continue;
                bool perProvince = def.GetBlock("level_cap")?.Find("province_max") != null;
                (perProvince ? province : state).Add(key);
            }
        }
        return (state, province);
    }

    private static IEnumerable<Script.PdxBlock> ReadBlocks(IReadOnlyList<string> folders, string dir, string blockName, List<string> warnings)
    {
        foreach (var folder in folders)
        {
            var full = Path.Combine(folder, dir);
            if (!Directory.Exists(full))
                continue;
            foreach (var file in Directory.EnumerateFiles(full, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
            {
                Script.PdxBlock? block = null;
                try
                {
                    block = Script.PdxParser.Parse(File.ReadAllText(file)).GetBlock(blockName);
                }
                catch (Exception ex) when (ex is Script.PdxParseException or IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"{dir.Replace('\\', '/')}/{Path.GetFileName(file)}: {ex.Message}");
                }
                if (block != null)
                    yield return block;
            }
        }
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
