using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Map;

// Everything the map editor reads from the game (and from the base mod when the project
// builds on one): the province raster, province definitions, states, strategic regions,
// terrain and country colours.
//
// The game's data is kept as it was loaded ("base"); ApplyEdits lays the project's map
// changes on top, updating the live raster and the lookup tables the editor reads.
public sealed class MapData
{
    private readonly ushort[] _baseIds;
    private readonly byte[]? _baseTerrain;
    private readonly IReadOnlyList<StateInfo> _baseStates;
    private readonly int[] _baseStateIndex;
    private readonly int[] _baseRegionIndex;
    private readonly Dictionary<int, ushort[]> _appliedProvinceTiles = new();
    private readonly Dictionary<int, byte[]> _appliedTerrainTiles = new();

    private MapData(
        ProvinceMap provinces,
        IReadOnlyList<ProvinceDefinition> definitions,
        IReadOnlyList<StateInfo> states,
        IReadOnlyList<RegionInfo> regions,
        IndexedImage? terrain,
        TerrainTypes terrainTypes,
        IReadOnlyDictionary<string, Rgb> countryColors,
        IReadOnlyDictionary<string, string> countryNames)
    {
        CountryNames = countryNames;
        Provinces = provinces;
        Definitions = definitions;
        _baseStates = states;
        States = states;
        Regions = regions;
        Terrain = terrain;
        TerrainTypes = terrainTypes;
        CountryColors = countryColors;
        BaseMaxId = provinces.MaxId;

        _baseIds = (ushort[])provinces.Ids.Clone();
        _baseTerrain = terrain is null ? null : (byte[])terrain.Indexes.Clone();

        _baseStateIndex = new int[BaseMaxId + 1];
        Array.Fill(_baseStateIndex, -1);
        for (int i = 0; i < states.Count; i++)
        {
            foreach (var p in states[i].Provinces)
            {
                if (p > 0 && p <= BaseMaxId)
                    _baseStateIndex[p] = i;
            }
        }

        _baseRegionIndex = new int[BaseMaxId + 1];
        Array.Fill(_baseRegionIndex, -1);
        for (int i = 0; i < regions.Count; i++)
        {
            foreach (var p in regions[i].Provinces)
            {
                if (p > 0 && p <= BaseMaxId)
                    _baseRegionIndex[p] = i;
            }
        }

        DefinitionById = Array.Empty<ProvinceDefinition?>();
        StateIndexByProvince = Array.Empty<int>();
        RegionIndexByProvince = Array.Empty<int>();
        StateBounds = Array.Empty<PixelBox>();
        RebuildTables(null);
    }

    public ProvinceMap Provinces { get; }

    // the game's own definition.csv rows
    public IReadOnlyList<ProvinceDefinition> Definitions { get; }
    // the game's states, then the project's new ones (after ApplyEdits)
    public IReadOnlyList<StateInfo> States { get; private set; }
    public IReadOnlyList<RegionInfo> Regions { get; }

    // terrain.bmp (live, with the project's terrain painting applied); null when the game has none
    public IndexedImage? Terrain { get; }
    public TerrainTypes TerrainTypes { get; }

    // the highest province id in the game's own files
    public int BaseMaxId { get; }

    // base colours by tag, from common/countries and colors.txt
    public IReadOnlyDictionary<string, Rgb> CountryColors { get; }

    // tag -> name from the game's localisation (e.g. GER -> Germany); also lists every known tag
    public IReadOnlyDictionary<string, string> CountryNames { get; }

    // the pixel rectangle of each state, same order as States
    public PixelBox[] StateBounds { get; private set; }

    public PixelBox BoundsOf(StateInfo state)
    {
        for (int i = 0; i < States.Count; i++)
        {
            if (ReferenceEquals(States[i], state))
                return StateBounds[i];
        }
        return PixelBox.Empty;
    }

    // indexed by province id; null where there is no definition row (with the project's rows applied)
    public ProvinceDefinition?[] DefinitionById { get; private set; }

    // the length of every table indexed by province id
    public int TableSize => DefinitionById.Length;

    // indexed by province id; the index into States, or -1 for sea and unassigned provinces
    public int[] StateIndexByProvince { get; private set; }

    // indexed by province id; the index into Regions, or -1 when in none
    public int[] RegionIndexByProvince { get; private set; }

    public StateInfo? StateOfProvince(int provinceId) =>
        provinceId > 0 && provinceId < StateIndexByProvince.Length && StateIndexByProvince[provinceId] is var i and >= 0
            ? States[i]
            : null;

    public RegionInfo? RegionOfProvince(int provinceId) =>
        provinceId > 0 && provinceId < RegionIndexByProvince.Length && RegionIndexByProvince[provinceId] is var i and >= 0
            ? Regions[i]
            : null;

    // the provinces a state has now (after moves)
    public List<int> ProvincesOf(StateInfo state)
    {
        int index = -1;
        for (int i = 0; i < States.Count; i++)
        {
            if (ReferenceEquals(States[i], state))
                index = i;
        }

        var result = new List<int>();
        for (int id = 1; id < StateIndexByProvince.Length; id++)
        {
            if (StateIndexByProvince[id] == index)
                result.Add(id);
        }
        return result;
    }

    public List<int> ProvincesOf(RegionInfo region)
    {
        int index = -1;
        for (int i = 0; i < Regions.Count; i++)
        {
            if (ReferenceEquals(Regions[i], region))
                index = i;
        }

        var result = new List<int>();
        for (int id = 1; id < RegionIndexByProvince.Length; id++)
        {
            if (RegionIndexByProvince[id] == index)
                result.Add(id);
        }
        return result;
    }

    public int BaseIdAt(int index) => _baseIds[index];
    public byte BaseTerrainAt(int index) => _baseTerrain?[index] ?? 0;

    // Brings the live raster and tables in line with the project's map edits. Returns the
    // rectangle of pixels that changed (Empty when only tables changed).
    public PixelBox ApplyEdits(MapEdits edits)
    {
        var dirty = PixelBox.Empty;
        int across = MapEdits.TilesAcross(Provinces.Width);

        foreach (var key in _appliedProvinceTiles.Keys.Union(edits.ProvinceTiles.Keys).ToList())
        {
            var wanted = edits.ProvinceTiles.GetValueOrDefault(key);
            if (ReferenceEquals(wanted, _appliedProvinceTiles.GetValueOrDefault(key)))
                continue;

            CopyTile(key, across, wanted, Provinces.Ids, _baseIds);
            if (wanted is null) _appliedProvinceTiles.Remove(key); else _appliedProvinceTiles[key] = wanted;
            dirty = dirty.Union(TileBox(key, across));
        }

        if (Terrain is not null && _baseTerrain is not null)
        {
            foreach (var key in _appliedTerrainTiles.Keys.Union(edits.TerrainTiles.Keys).ToList())
            {
                var wanted = edits.TerrainTiles.GetValueOrDefault(key);
                if (ReferenceEquals(wanted, _appliedTerrainTiles.GetValueOrDefault(key)))
                    continue;

                CopyTile(key, across, wanted, Terrain.Indexes, _baseTerrain);
                if (wanted is null) _appliedTerrainTiles.Remove(key); else _appliedTerrainTiles[key] = wanted;
                dirty = dirty.Union(TileBox(key, across));
            }
        }

        RebuildTables(edits);
        return dirty;
    }

    public PixelBox TileBox(int key, int across)
    {
        int tx = key % across, ty = key / across;
        int x0 = tx * MapEdits.TileSize, y0 = ty * MapEdits.TileSize;
        return new PixelBox(x0, y0, Math.Min(Provinces.Width, x0 + MapEdits.TileSize) - 1, Math.Min(Provinces.Height, y0 + MapEdits.TileSize) - 1);
    }

    // copies a stored tile (or the game's pixels when null) into the live raster
    private void CopyTile<T>(int key, int across, T[]? tile, T[] live, T[] baseline)
    {
        var box = TileBox(key, across);
        int width = Provinces.Width;
        for (int y = box.MinY; y <= box.MaxY; y++)
        {
            int count = box.MaxX - box.MinX + 1;
            if (tile is null)
                Array.Copy(baseline, y * width + box.MinX, live, y * width + box.MinX, count);
            else
                Array.Copy(tile, (y - box.MinY) * MapEdits.TileSize, live, y * width + box.MinX, count);
        }
    }

    private void RebuildTables(MapEdits? edits)
    {
        int maxId = BaseMaxId;
        if (edits != null && edits.Definitions.Count > 0)
            maxId = Math.Max(maxId, edits.Definitions.Keys.Max());
        Provinces.SetMaxId(maxId);
        Provinces.RecomputeBounds();

        // tables cover every id in use, even one painted beyond the highest defined id
        int size = Math.Max(maxId + 1, Provinces.Bounds.Length);

        var defs = new ProvinceDefinition?[size];
        foreach (var d in Definitions)
            defs[d.Id] = d;
        if (edits != null)
        {
            foreach (var (id, d) in edits.Definitions)
                defs[id] = d;
        }
        DefinitionById = defs;

        var stateIndex = new int[size];
        Array.Fill(stateIndex, -1);
        Array.Copy(_baseStateIndex, stateIndex, _baseStateIndex.Length);
        var regionIndex = new int[size];
        Array.Fill(regionIndex, -1);
        Array.Copy(_baseRegionIndex, regionIndex, _baseRegionIndex.Length);

        if (edits != null)
        {
            States = edits.NewStates.Count == 0
                ? _baseStates
                : _baseStates.Concat(edits.NewStates.Values.OrderBy(s => s.Id).Select(StateCatalog.InfoFor)).ToList();

            var stateById = States.Select((s, i) => (s.Id, i)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().i);
            foreach (var (province, stateId) in edits.ProvinceState)
            {
                if (province > 0 && province < size)
                    stateIndex[province] = stateId != 0 && stateById.TryGetValue(stateId, out var si) ? si : -1;
            }

            var regionById = Regions.Select((r, i) => (r.Id, i)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().i);
            foreach (var (province, regionId) in edits.ProvinceRegion)
            {
                if (province > 0 && province < size)
                    regionIndex[province] = regionById.TryGetValue(regionId, out var ri) ? ri : -1;
            }
        }

        StateIndexByProvince = stateIndex;
        RegionIndexByProvince = regionIndex;

        var bounds = new PixelBox[States.Count];
        Array.Fill(bounds, PixelBox.Empty);
        for (int id = 1; id < size; id++)
        {
            if (stateIndex[id] >= 0)
                bounds[stateIndex[id]] = bounds[stateIndex[id]].Union(Provinces.Bounds[id]);
        }
        StateBounds = bounds;
    }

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

        progress?.Invoke("Reading strategic regions and terrain...");
        var regions = StrategicRegions.ReadAll(folders, warnings);
        var terrainTypes = TerrainTypes.Read(folders, warnings);

        IndexedImage? terrain = null;
        if (LastExisting(folders, "map", "terrain.bmp") is { } terrainPath)
        {
            try
            {
                terrain = IndexedImage.Read(terrainPath);
                if (terrain.Width != provinces.Width || terrain.Height != provinces.Height)
                {
                    warnings.Add("terrain.bmp is not the same size as provinces.bmp, so terrain painting is off.");
                    terrain = null;
                }
            }
            catch (InvalidDataException ex)
            {
                warnings.Add(ex.Message);
            }
        }

        return new MapData(provinces, definitions, states, regions, terrain, terrainTypes, colors, countryNames);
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
