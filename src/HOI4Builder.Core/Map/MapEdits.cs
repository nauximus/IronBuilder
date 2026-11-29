using System.IO.Compression;
using HOI4Builder.Core.Editing;

namespace HOI4Builder.Core.Map;

// The project's changes to the map itself, stored as differences from the game:
// - province pixels (provinces.bmp) and terrain pixels (terrain.bmp), in 64x64 tiles; a tile
//   is stored whole once any pixel in it changes
// - definition.csv rows the project changes or adds (terrain, type, a reused id, or a new id
//   right after the game's highest one)
// - per-province overrides of state and strategic region
// - states the project adds
//
// Tile arrays are never changed after they are stored: an edit stores a new array, so undo
// can put the old one back by reference.
public sealed class MapEdits
{
    public const int TileSize = 64;

    public Dictionary<int, ushort[]> ProvinceTiles { get; } = new();
    public Dictionary<int, byte[]> TerrainTiles { get; } = new();
    // province id -> the project's definition.csv row for it
    public Dictionary<int, ProvinceDefinition> Definitions { get; } = new();

    // province id -> state id, or 0 for no state
    public Dictionary<int, int> ProvinceState { get; } = new();

    // province id -> strategic region id
    public Dictionary<int, int> ProvinceRegion { get; } = new();

    // state id -> a state the project adds; its provinces are those ProvinceState puts in it
    public Dictionary<int, NewState> NewStates { get; } = new();

    // bumped by every command, so views know to refresh
    public int Revision { get; internal set; }

    public bool IsEmpty =>
        ProvinceTiles.Count == 0 && TerrainTiles.Count == 0 && Definitions.Count == 0
        && ProvinceState.Count == 0 && ProvinceRegion.Count == 0 && NewStates.Count == 0;

    public static int TilesAcross(int width) => (width + TileSize - 1) / TileSize;

    // ---- compact storage for the project file ----

    public static string Pack<T>(T[] values) where T : unmanaged
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(bytes, 0, bytes.Length);
        return Convert.ToBase64String(output.ToArray());
    }

    public static T[] Unpack<T>(string text, int count) where T : unmanaged
    {
        using var input = new MemoryStream(Convert.FromBase64String(text));
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        deflate.CopyTo(output);

        var result = new T[count];
        var bytes = output.ToArray();
        var target = System.Runtime.InteropServices.MemoryMarshal.AsBytes(result.AsSpan());
        if (bytes.Length != target.Length)
            throw new InvalidDataException("A map tile in the project file has the wrong size.");
        bytes.CopyTo(target);
        return result;
    }
}

// Replaces whole tiles of province ids and/or terrain pixels (one brush stroke, a fill, a merge).
// null for a tile means "back to the game's pixels".
public sealed class SetMapTilesCommand : IEditCommand
{
    private readonly MapEdits _edits;
    private readonly Dictionary<int, ushort[]?> _newProvince;
    private readonly Dictionary<int, ushort[]?> _oldProvince = new();
    private readonly Dictionary<int, byte[]?> _newTerrain;
    private readonly Dictionary<int, byte[]?> _oldTerrain = new();

    public SetMapTilesCommand(
        MapEdits edits,
        Dictionary<int, ushort[]?>? provinceTiles,
        Dictionary<int, byte[]?>? terrainTiles,
        string description)
    {
        _edits = edits;
        _newProvince = provinceTiles ?? new();
        _newTerrain = terrainTiles ?? new();
        Description = description;

        foreach (var key in _newProvince.Keys)
            _oldProvince[key] = edits.ProvinceTiles.GetValueOrDefault(key);
        foreach (var key in _newTerrain.Keys)
            _oldTerrain[key] = edits.TerrainTiles.GetValueOrDefault(key);
    }

    public string Description { get; }

    public IEnumerable<int> ProvinceTileIndexes => _newProvince.Keys;
    public IEnumerable<int> TerrainTileIndexes => _newTerrain.Keys;

    public void Do() => Apply(_newProvince, _newTerrain);

    public void Undo() => Apply(_oldProvince, _oldTerrain);

    private void Apply(Dictionary<int, ushort[]?> provinces, Dictionary<int, byte[]?> terrain)
    {
        foreach (var (key, tile) in provinces)
        {
            if (tile is null)
                _edits.ProvinceTiles.Remove(key);
            else
                _edits.ProvinceTiles[key] = tile;
        }

        foreach (var (key, tile) in terrain)
        {
            if (tile is null)
                _edits.TerrainTiles.Remove(key);
            else
                _edits.TerrainTiles[key] = tile;
        }

        _edits.Revision++;
    }
}

// Sets or removes one per-province override: a definition row, a state or a region.
public sealed class SetProvinceValueCommand<T> : IEditCommand
{
    private readonly MapEdits _edits;
    private readonly Dictionary<int, T> _map;
    private readonly int _province;
    private readonly bool _hadOld;
    private readonly T? _old;
    private readonly bool _hasNew;
    private readonly T? _new;

    public SetProvinceValueCommand(MapEdits edits, Dictionary<int, T> map, int province, bool hasValue, T? value, string description)
    {
        _edits = edits;
        _map = map;
        _province = province;
        _hadOld = map.TryGetValue(province, out _old);
        _hasNew = hasValue;
        _new = value;
        Description = description;
    }

    public string Description { get; }

    public void Do() => Set(_hasNew, _new);

    public void Undo() => Set(_hadOld, _old);

    private void Set(bool has, T? value)
    {
        if (has)
            _map[_province] = value!;
        else
            _map.Remove(_province);
        _edits.Revision++;
    }
}
