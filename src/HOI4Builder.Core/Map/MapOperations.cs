using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Map;

// Collects pixel changes (to provinces.bmp ids or terrain.bmp indexes) made directly on the
// live raster during one action, then turns them into a single undoable command that stores
// the touched tiles.
public sealed class PixelStroke
{
    private readonly MapData _map;
    private readonly MapEdits _edits;
    private readonly bool _terrain;
    private readonly HashSet<int> _tiles = new();
    private readonly int _across;

    public PixelStroke(MapData map, MapEdits edits, bool terrain)
    {
        if (terrain && map.Terrain is null)
            throw new InvalidOperationException("This map has no terrain.bmp to paint.");
        _map = map;
        _edits = edits;
        _terrain = terrain;
        _across = MapEdits.TilesAcross(map.Provinces.Width);
    }

    public PixelBox Changed { get; private set; } = PixelBox.Empty;
    public bool IsEmpty => _tiles.Count == 0;

    private int Width => _map.Provinces.Width;
    private int Height => _map.Provinces.Height;

    private void Set(int x, int y, int value)
    {
        int i = y * Width + x;
        if (_terrain)
        {
            if (_map.Terrain!.Indexes[i] == value)
                return;
            _map.Terrain.Indexes[i] = (byte)value;
        }
        else
        {
            if (_map.Provinces.Ids[i] == value)
                return;
            _map.Provinces.Ids[i] = (ushort)value;
        }

        _tiles.Add(y / MapEdits.TileSize * _across + x / MapEdits.TileSize);
        Changed = Changed.Union(new PixelBox(x, y, x, y));
    }

    // a filled circle (radius 0 is a single pixel)
    public void Brush(int cx, int cy, int radius, int value)
    {
        for (int y = Math.Max(0, cy - radius); y <= Math.Min(Height - 1, cy + radius); y++)
        {
            for (int x = Math.Max(0, cx - radius); x <= Math.Min(Width - 1, cx + radius); x++)
            {
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius)
                    Set(x, y, value);
            }
        }
    }

    // Fills the 4-connected area of the start pixel's province (or terrain index) with value.
    // Stops after maxPixels so a click on an ocean can't freeze the editor.
    public int Fill(int sx, int sy, int value, int maxPixels = 2_000_000)
    {
        if (sx < 0 || sy < 0 || sx >= Width || sy >= Height)
            return 0;

        int Get(int x, int y) => _terrain ? _map.Terrain!.Indexes[y * Width + x] : _map.Provinces.Ids[y * Width + x];

        int target = Get(sx, sy);
        if (target == value)
            return 0;

        int filled = 0;
        var stack = new Stack<(int, int)>();
        stack.Push((sx, sy));
        while (stack.Count > 0 && filled < maxPixels)
        {
            var (x, y) = stack.Pop();
            if (Get(x, y) != target)
                continue;

            // walk left and right along the row, then queue the rows above and below
            int left = x, right = x;
            while (left > 0 && Get(left - 1, y) == target) left--;
            while (right < Width - 1 && Get(right + 1, y) == target) right++;

            for (int i = left; i <= right; i++)
            {
                Set(i, y, value);
                filled++;
                if (y > 0 && Get(i, y - 1) == target) stack.Push((i, y - 1));
                if (y < Height - 1 && Get(i, y + 1) == target) stack.Push((i, y + 1));
            }
        }
        return filled;
    }

    // every pixel inside a closed outline (map pixel coordinates)
    public void FillPolygon(IReadOnlyList<(double X, double Y)> outline, int value) =>
        Polygon.Scan(outline, Width, Height, (y, x0, x1) =>
        {
            for (int x = x0; x <= x1; x++)
                Set(x, y, value);
        });

    // every pixel of one province becomes another province
    public void Replace(int fromId, int toId)
    {
        if (fromId <= 0 || fromId >= _map.Provinces.Bounds.Length)
            return;
        var box = _map.Provinces.Bounds[fromId];
        if (box.IsEmpty)
            return;

        for (int y = box.MinY; y <= box.MaxY; y++)
        {
            for (int x = box.MinX; x <= box.MaxX; x++)
            {
                if (_map.Provinces.Ids[y * Width + x] == fromId)
                    Set(x, y, toId);
            }
        }
    }

    // The command storing every touched tile. A tile that matches the game again is stored
    // as null (no change). Returns null when nothing changed.
    public SetMapTilesCommand? Finish(string description)
    {
        if (_tiles.Count == 0)
            return null;

        var provinceTiles = _terrain ? null : new Dictionary<int, ushort[]?>();
        var terrainTiles = _terrain ? new Dictionary<int, byte[]?>() : null;

        foreach (var key in _tiles)
        {
            var box = _map.TileBox(key, _across);
            if (_terrain)
                terrainTiles![key] = Capture<byte>(box, _map.Terrain!.Indexes, i => _map.BaseTerrainAt(i));
            else
                provinceTiles![key] = Capture<ushort>(box, _map.Provinces.Ids, i => (ushort)_map.BaseIdAt(i));
        }

        return new SetMapTilesCommand(_edits, provinceTiles, terrainTiles, description);
    }

    private T[]? Capture<T>(PixelBox box, T[] live, Func<int, T> baseAt) where T : unmanaged, IEquatable<T>
    {
        var tile = new T[MapEdits.TileSize * MapEdits.TileSize];
        bool same = true;
        for (int y = box.MinY; y <= box.MaxY; y++)
        {
            for (int x = box.MinX; x <= box.MaxX; x++)
            {
                int i = y * Width + x;
                var v = live[i];
                tile[(y - box.MinY) * MapEdits.TileSize + (x - box.MinX)] = v;
                if (same && !v.Equals(baseAt(i)))
                    same = false;
            }
        }
        return same ? null : tile;
    }
}

public static class MapOperations
{
    // The id a new province gets: the lowest id that no longer has any pixels (freed by a
    // merge), otherwise the next one after the highest. Province ids must stay 1..N with no gaps.
    public static int NextProvinceId(MapData map)
    {
        var counts = map.Provinces.PixelCounts;
        for (int id = 1; id <= map.Provinces.MaxId; id++)
        {
            if ((id >= counts.Length || counts[id] == 0) && map.DefinitionById[id] != null)
                return id;
        }
        return map.Provinces.MaxId + 1;
    }

    // A colour no province uses yet.
    public static (byte R, byte G, byte B) UnusedColor(MapData map, Random random)
    {
        var used = new HashSet<int>();
        foreach (var d in map.DefinitionById)
        {
            if (d != null)
                used.Add(d.ColorKey);
        }

        while (true)
        {
            byte r = (byte)random.Next(1, 256), g = (byte)random.Next(1, 256), b = (byte)random.Next(1, 256);
            if (used.Add((r << 16) | (g << 8) | b))
                return (r, g, b);
        }
    }

    // Defines a new province (or reuses a freed id) and puts it in a state and region.
    // Its pixels are painted afterwards with the brush or fill.
    public static (int Id, IEditCommand Command) NewProvince(
        ModProject project, MapData map, ProvinceKind kind, string terrain, int continent, int stateId, int regionId, Random random)
    {
        int id = NextProvinceId(map);
        var existing = id < map.DefinitionById.Length ? map.DefinitionById[id] : null;
        var (r, g, b) = existing is null ? UnusedColor(map, random) : (existing.R, existing.G, existing.B);

        var definition = new ProvinceDefinition(id, r, g, b, kind, false, terrain, continent);
        var edits = project.MapEdits;
        var commands = new List<IEditCommand>
        {
            new SetProvinceValueCommand<ProvinceDefinition>(edits, edits.Definitions, id, true, definition, "Define province"),
        };
        commands.AddRange(OverrideCommands(map, edits, id, kind == ProvinceKind.Land ? stateId : 0, regionId));

        return (id, new CompositeCommand($"New province {id}", commands));
    }

    // A new province made of every pixel inside the outline, cut out of the provinces there.
    // It joins the strategic region (which the game needs) that most of those pixels were in,
    // but no state, and takes their terrain and continent (land) or the kind's water terrain. Returns null when the outline
    // covers no pixel. Covered lists provinces left with no pixels (their ids become free).
    public static (int Id, IEditCommand Command, List<int> Covered)? DrawProvince(
        ModProject project, MapData map, IReadOnlyList<(double X, double Y)> outline, ProvinceKind kind, Random random)
    {
        int w = map.Provinces.Width;
        var ids = map.Provinces.Ids;
        var taken = new Dictionary<int, int>();
        Polygon.Scan(outline, w, map.Provinces.Height, (y, x0, x1) =>
        {
            for (int x = x0; x <= x1; x++)
            {
                int old = ids[y * w + x];
                taken[old] = taken.GetValueOrDefault(old) + 1;
            }
        });
        if (taken.Count == 0)
            return null;

        int Majority(Func<int, int> of) => taken
            .Select(t => (Key: of(t.Key), t.Value)).Where(t => t.Key > 0)
            .GroupBy(t => t.Key).OrderByDescending(g => g.Sum(t => t.Value)).Select(g => g.Key).FirstOrDefault();

        // strategic regions are either land or sea: only provinces of the same kind count
        bool isWater = kind != ProvinceKind.Land;
        bool SameKind(int id) => id > 0 && id < map.TableSize && map.DefinitionById[id] is { } d && (d.Kind != ProvinceKind.Land) == isWater;
        int regionId = Majority(id => SameKind(id) ? map.RegionOfProvince(id)?.Id ?? 0 : 0);
        if (regionId == 0)
            regionId = NearbyRegion(map, outline, SameKind);
        var mainDef = taken.OrderByDescending(t => t.Value)
            .Select(t => t.Key > 0 && t.Key < map.TableSize ? map.DefinitionById[t.Key] : null)
            .FirstOrDefault(d => d != null && d.Kind == kind);

        string terrain = kind switch
        {
            ProvinceKind.Sea => "ocean",
            ProvinceKind.Lake => "lakes",
            _ => mainDef?.Terrain ?? "plains",
        };
        int continent = kind == ProvinceKind.Land ? mainDef?.Continent ?? 1 : 0;

        // no state: the user puts it in one with Move to state or Draw state, or leaves it out
        var (id, define) = NewProvince(project, map, kind, terrain, continent, 0, regionId, random);
        var stroke = new PixelStroke(map, project.MapEdits, terrain: false);
        stroke.FillPolygon(outline, id);
        if (stroke.Finish($"Draw province {id}") is not { } pixels)
            return null;

        var counts = map.Provinces.PixelCounts;
        var covered = taken.Where(t => t.Key > 0 && t.Key < counts.Length && counts[t.Key] == t.Value).Select(t => t.Key).OrderBy(k => k).ToList();
        return (id, new CompositeCommand($"Draw province {id}", new[] { define, pixels }), covered);
    }

    // the region most same-kind pixels around the outline are in (within 32 pixels)
    private static int NearbyRegion(MapData map, IReadOnlyList<(double X, double Y)> outline, Func<int, bool> sameKind)
    {
        const int Margin = 32;
        int x0 = Math.Max(0, (int)outline.Min(p => p.X) - Margin), x1 = Math.Min(map.Provinces.Width - 1, (int)outline.Max(p => p.X) + Margin);
        int y0 = Math.Max(0, (int)outline.Min(p => p.Y) - Margin), y1 = Math.Min(map.Provinces.Height - 1, (int)outline.Max(p => p.Y) + Margin);

        var tally = new Dictionary<int, int>();
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int id = map.Provinces.IdAt(x, y);
                if (sameKind(id) && map.RegionOfProvince(id) is { } r)
                    tally[r.Id] = tally.GetValueOrDefault(r.Id) + 1;
            }
        }
        return tally.Count == 0 ? 0 : tally.MaxBy(t => t.Value).Key;
    }

    // Moves a province to another state (0 = none) and/or region, storing only differences
    // from the game.
    public static IEnumerable<IEditCommand> OverrideCommands(MapData map, MapEdits edits, int province, int? stateId, int? regionId)
    {
        if (stateId is { } sid)
        {
            int baseState = province <= map.BaseMaxId ? BaseStateId(map, province) : 0;
            bool keep = sid != baseState;
            if (keep != edits.ProvinceState.ContainsKey(province) || (keep && edits.ProvinceState[province] != sid))
                yield return new SetProvinceValueCommand<int>(edits, edits.ProvinceState, province, keep, sid, "Move province to a state");
        }

        if (regionId is { } rid)
        {
            int baseRegion = province <= map.BaseMaxId ? BaseRegionId(map, province) : 0;
            bool keep = rid != baseRegion;
            if (keep != edits.ProvinceRegion.ContainsKey(province) || (keep && edits.ProvinceRegion[province] != rid))
                yield return new SetProvinceValueCommand<int>(edits, edits.ProvinceRegion, province, keep, rid, "Move province to a region");
        }
    }

    public static int BaseStateId(MapData map, int province) =>
        map.States.FirstOrDefault(s => s.Provinces.Contains(province))?.Id ?? 0;

    public static int BaseRegionId(MapData map, int province) =>
        map.Regions.FirstOrDefault(r => r.Provinces.Contains(province))?.Id ?? 0;

    // Changes a province's definition row (terrain, type). Stored only while it differs from the game's.
    public static IEditCommand? SetDefinition(MapData map, MapEdits edits, ProvinceDefinition definition, string description)
    {
        var current = definition.Id < map.DefinitionById.Length ? map.DefinitionById[definition.Id] : null;
        if (current == definition)
            return null;

        var baseRow = map.Definitions.FirstOrDefault(d => d.Id == definition.Id);
        bool keep = baseRow != definition;
        return new SetProvinceValueCommand<ProvinceDefinition>(edits, edits.Definitions, definition.Id, keep, definition, description);
    }
}
