using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Map;

// Everything the map editor reads from the game (and from the base mod when the project
// builds on one): the province raster, province definitions, states and country colours.
public sealed class MapData
{
    private MapData(
        ProvinceMap provinces,
        IReadOnlyList<ProvinceDefinition> definitions,
        IReadOnlyList<StateInfo> states,
        IReadOnlyDictionary<string, Rgb> countryColors,
        IReadOnlyDictionary<string, string> countryNames)
    {
        CountryNames = countryNames;
        Provinces = provinces;
        Definitions = definitions;
        States = states;
        CountryColors = countryColors;

        DefinitionById = new ProvinceDefinition?[provinces.MaxId + 1];
        foreach (var d in definitions)
            DefinitionById[d.Id] = d;

        StateBounds = new PixelBox[states.Count];
        for (int i = 0; i < states.Count; i++)
        {
            var box = PixelBox.Empty;
            foreach (var p in states[i].Provinces)
            {
                if (p > 0 && p <= provinces.MaxId)
                    box = box.Union(provinces.Bounds[p]);
            }
            StateBounds[i] = box;
        }

        StateIndexByProvince = new int[provinces.MaxId + 1];
        Array.Fill(StateIndexByProvince, -1);
        for (int i = 0; i < states.Count; i++)
        {
            foreach (var p in states[i].Provinces)
            {
                if (p > 0 && p < StateIndexByProvince.Length)
                    StateIndexByProvince[p] = i;
            }
        }
    }

    public ProvinceMap Provinces { get; }
    public IReadOnlyList<ProvinceDefinition> Definitions { get; }
    public IReadOnlyList<StateInfo> States { get; }

    // base colours by tag, from common/countries and colors.txt
    public IReadOnlyDictionary<string, Rgb> CountryColors { get; }

    // tag -> name from the game's localisation (e.g. GER -> Germany); also lists every known tag
    public IReadOnlyDictionary<string, string> CountryNames { get; }

    // the pixel rectangle of each state, same order as States
    public PixelBox[] StateBounds { get; }

    public PixelBox BoundsOf(StateInfo state)
    {
        for (int i = 0; i < States.Count; i++)
        {
            if (ReferenceEquals(States[i], state))
                return StateBounds[i];
        }
        return PixelBox.Empty;
    }

    // indexed by province id; null where definition.csv has no row
    public ProvinceDefinition?[] DefinitionById { get; }

    // indexed by province id; the index into States, or -1 for sea and unassigned provinces
    public int[] StateIndexByProvince { get; }

    public StateInfo? StateOfProvince(int provinceId) =>
        provinceId > 0 && provinceId < StateIndexByProvince.Length && StateIndexByProvince[provinceId] is var i and >= 0
            ? States[i]
            : null;

    // Which folders the map is read from: the game, then the base mod on top of it.
    public static IReadOnlyList<string> SourceFolders(ModProject project)
    {
        var folders = new List<string>();
        if (!string.IsNullOrWhiteSpace(project.GameInstallFolder))
            folders.Add(project.GameInstallFolder);
        if (!string.IsNullOrWhiteSpace(project.ImportFromFolder))
            folders.Add(project.ImportFromFolder);
        return folders;
    }

    // Loads from the given folders, later folders overriding earlier ones file by file.
    // Throws InvalidOperationException when no folder has map/provinces.bmp and definition.csv.
    public static MapData Load(IReadOnlyList<string> folders, List<string> warnings, Action<string>? progress = null)
    {
        string? bmpPath = LastExisting(folders, "map", "provinces.bmp");
        string? csvPath = LastExisting(folders, "map", "definition.csv");
        if (bmpPath is null || csvPath is null)
            throw new InvalidOperationException(
                "No map was found. Set the HOI4 install folder on the Overview page (it needs map/provinces.bmp and map/definition.csv).");

        progress?.Invoke("Reading province definitions...");
        var definitions = ProvinceDefinitions.Parse(File.ReadAllText(csvPath), warnings);

        progress?.Invoke("Reading provinces.bmp...");
        var image = BmpImage.Read(bmpPath);

        progress?.Invoke("Building the province map...");
        var provinces = ProvinceMap.Build(image, definitions, warnings);

        progress?.Invoke("Reading states...");
        var stateFiles = new Dictionary<string, StateInfo>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            foreach (var (name, state) in StateFiles.ReadFolder(folder, warnings))
                stateFiles[name] = state;
        }

        var names = ReadStateNames(folders, warnings);
        foreach (var state in stateFiles.Values)
        {
            if (names.TryGetValue(state.NameKey, out var name) && !string.IsNullOrWhiteSpace(name))
                state.Name = name;
        }

        var states = stateFiles.Values.OrderBy(s => s.Id).ToList();
        foreach (var group in states.GroupBy(s => s.Id).Where(g => g.Count() > 1))
            warnings.Add($"State id {group.Key} is defined in {string.Join(", ", group.Select(s => s.FileName))}.");

        progress?.Invoke("Reading countries...");
        var colors = new Dictionary<string, Rgb>(StringComparer.Ordinal);
        var countryNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in folders)
            ReadCountries(folder, colors, countryNames, warnings);

        return new MapData(provinces, definitions, states, colors, countryNames);
    }

    private static string? LastExisting(IReadOnlyList<string> folders, params string[] parts)
    {
        for (int i = folders.Count - 1; i >= 0; i--)
        {
            var path = Path.Combine(new[] { folders[i] }.Concat(parts).ToArray());
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    internal static Dictionary<string, string> ReadStateNames(IReadOnlyList<string> folders, List<string> warnings)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            var dir = Path.Combine(folder, "localisation", "english");
            if (!Directory.Exists(dir))
                continue;

            foreach (var file in Directory.EnumerateFiles(dir, "*state_names*_l_english.yml", SearchOption.AllDirectories))
            {
                try
                {
                    foreach (var (key, text) in LocalisationReader.Parse(File.ReadAllText(file)))
                        result[key] = text;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"{file} could not be read: {ex.Message}");
                }
            }
        }
        return result;
    }

    internal static void ReadCountries(string folder, Dictionary<string, Rgb> colors, Dictionary<string, string> names, List<string> warnings)
    {
        var tags = CountryImporter.ReadCountryTags(folder, warnings);

        // the plain TAG key in the country localisation is the country's default name
        var loc = new Dictionary<string, string>(StringComparer.Ordinal);
        var locDir = Path.Combine(folder, "localisation", "english");
        if (Directory.Exists(locDir))
        {
            foreach (var file in Directory.EnumerateFiles(locDir, "*countries*_l_english.yml", SearchOption.AllDirectories))
            {
                try
                {
                    foreach (var (key, text) in LocalisationReader.Parse(File.ReadAllText(file)))
                    {
                        if (key.Length == 3)
                            loc[key] = text;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    warnings.Add($"{file} could not be read: {ex.Message}");
                }
            }
        }

        foreach (var tag in tags.Keys)
            names[tag] = loc.TryGetValue(tag, out var name) && !string.IsNullOrWhiteSpace(name) ? name : names.GetValueOrDefault(tag, tag);

        foreach (var (tag, commonPath) in tags)
        {
            if (commonPath is null)
                continue;

            var file = Path.Combine(folder, "common", commonPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(file))
                continue;

            try
            {
                if (PdxParser.ParseFile(file).GetBlock("color") is { } block && CountryImporter.TryReadColor(block, out var rgb))
                    colors[tag] = rgb;
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                warnings.Add($"{file}: {ex.Message}");
            }
        }

        // colors.txt overrides the country files, as in the game
        foreach (var (tag, rgb) in CountryImporter.ReadColorsFile(folder, warnings))
            colors[tag] = rgb;
    }
}
