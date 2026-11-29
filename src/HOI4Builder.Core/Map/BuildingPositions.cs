using System.Globalization;
using System.Text;

namespace HOI4Builder.Core.Map;

// map/buildings.txt: where the game draws each building. Lines are
// state;type;x;height;z;rotation;adjacent sea province, with z counted from the bottom of
// the map. Some types have one position per land province (bunkers, supply nodes), some one
// per coastal province (naval bases), the rest a fixed number per state (6 arms factories...).
//
// The game's lines are kept as they are. Where the map changed, positions are fixed up:
// per-province positions get the state their province is in now, extras in a reshaped
// province are dropped and missing ones are added; states whose provinces changed get their
// state positions moved back inside them and topped up to the usual counts.
public static class BuildingPositions
{
    private static readonly HashSet<string> ProvinceTypes = new(StringComparer.Ordinal)
    {
        "bunker", "supply_node", "special_project_facility_spawn",
    };

    private static readonly HashSet<string> CoastalTypes = new(StringComparer.Ordinal)
    {
        "coastal_bunker", "naval_base_spawn", "naval_supply_hub", "naval_headquarters", "floating_harbor",
    };

    // state types that only coastal states have
    private static readonly HashSet<string> CoastalStateTypes = new(StringComparer.Ordinal) { "dockyard" };

    private sealed class Entry
    {
        public int State;
        public string Type = "";
        public double X, Y, Z, Rotation;
        public int Sea;
        public string? Original;     // the game's line, written back unchanged when nothing moved
        public bool Changed;

        public string Format() => Changed || Original is null
            ? string.Create(CultureInfo.InvariantCulture,
                $"{State};{Type};{X:0.00};{Y:0.00};{Z:0.00};{Rotation:0.00};{Sea}")
            : Original;
    }

    // reached: provinces the pixel edits touched, plus new ids. changedStates: states whose
    // provinces changed, including new ones. coastal tells whether a land province is coastal.
    // Returns null when the game's file needs no change.
    public static string? Build(
        MapData map,
        string? baseText,
        IndexedImage? heightmap,
        IReadOnlySet<int> reached,
        IReadOnlySet<int> changedStates,
        Func<int, bool> coastal,
        List<string> warnings)
    {
        int w = map.Provinces.Width, h = map.Provinces.Height;
        var counts = map.Provinces.PixelCounts;
        bool changed = false;

        bool IsLand(int id) => id > 0 && id < map.TableSize && map.DefinitionById[id] is { Kind: ProvinceKind.Land };
        bool Has(int id) => id > 0 && id < counts.Length && counts[id] > 0;
        int ProvinceAt(Entry e) => map.Provinces.IdAt((int)e.X, h - 1 - (int)e.Z);
        int StateOf(int province) => map.StateOfProvince(province)?.Id ?? 0;

        double Height(int x, int y)
        {
            if (heightmap is null || heightmap.Width != w || heightmap.Height != h)
                return 10.0;
            return Math.Max(9.5, heightmap.Indexes[y * w + x] / 10.0);
        }

        var entries = new List<Entry>();
        var lines = (baseText ?? "").Replace("\r\n", "\n").Split('\n');
        foreach (var line in lines)
        {
            if (line.Length == 0)
                continue;
            if (Parse(line) is { } e)
                entries.Add(e);
            else
                entries.Add(new Entry { Original = line, Type = "" });
        }

        // the usual number of each state type per state, from the game's own file
        var statesInFile = entries.Where(e => e.Type.Length > 0).Select(e => e.State).Distinct().Count();
        var stateTypeCounts = entries
            .Where(e => e.Type.Length > 0 && !ProvinceTypes.Contains(e.Type) && !CoastalTypes.Contains(e.Type))
            .GroupBy(e => e.Type)
            .Select(g => (Type: g.Key, PerState: g.GroupBy(e => e.State).Select(s => s.Count()).ToList()))
            .Where(t => t.PerState.Count * 2 >= statesInFile || CoastalStateTypes.Contains(t.Type))
            .ToDictionary(t => t.Type, t => t.PerState.GroupBy(n => n).OrderByDescending(n => n.Count()).First().Key);

        // ---- per-province positions ----
        var seen = new HashSet<(int, string)>();
        var kept = new List<Entry>();
        foreach (var e in entries)
        {
            bool perProvince = ProvinceTypes.Contains(e.Type), perCoast = CoastalTypes.Contains(e.Type);
            if (!perProvince && !perCoast)
            {
                kept.Add(e);
                continue;
            }

            int p = ProvinceAt(e);
            if (reached.Contains(p))
            {
                // a reshaped or new province: one of each, only where it belongs
                bool belongs = IsLand(p) && (perProvince || coastal(p)) && seen.Add((p, e.Type));
                if (!belongs)
                {
                    changed = true;
                    continue;
                }
            }

            int state = StateOf(p);
            if (state != 0 && state != e.State)
            {
                e.State = state;
                e.Changed = changed = true;
            }
            kept.Add(e);
        }

        var have = kept.Where(e => ProvinceTypes.Contains(e.Type) || CoastalTypes.Contains(e.Type))
            .Select(e => (ProvinceAt(e), e.Type)).ToHashSet();
        var noState = new List<int>();

        foreach (var p in reached.OrderBy(p => p))
        {
            if (!IsLand(p) || !Has(p))
                continue;
            int state = StateOf(p);
            if (state == 0)
            {
                noState.Add(p);
                continue;
            }

            var (ix, iy) = InsidePoint(map, p);
            foreach (var type in ProvinceTypes.Where(t => !have.Contains((p, t))).OrderBy(t => t))
            {
                kept.Add(Make(state, type, ix, iy, 0));
                changed = true;
            }

            if (coastal(p) && ShorePoint(map, p) is { } shore)
            {
                foreach (var type in CoastalTypes.Where(t => !have.Contains((p, t))).OrderBy(t => t))
                {
                    kept.Add(Make(state, type, shore.X, shore.Y, shore.Sea));
                    changed = true;
                }
            }
        }

        // ---- per-state positions ----
        foreach (var stateId in changedStates.OrderBy(s => s))
        {
            var state = map.States.FirstOrDefault(s => s.Id == stateId);
            var provinces = state is null ? new List<int>() : map.ProvincesOf(state).Where(p => IsLand(p) && Has(p)).ToList();
            // every state-level position (rare ones like landmarks and dams too, which are moved but never added)
            var mine = kept.Where(e => e.State == stateId && e.Type.Length > 0
                                       && !ProvinceTypes.Contains(e.Type) && !CoastalTypes.Contains(e.Type)).ToList();

            if (provinces.Count == 0)
            {
                // nothing left to put them in
                if (mine.Count > 0)
                {
                    kept.RemoveAll(mine.Contains);
                    changed = true;
                }
                continue;
            }

            var inside = provinces.ToHashSet();
            bool coastalState = provinces.Any(coastal);
            var spots = new SpotPicker(map, provinces);

            // positions now outside the state move to a spot inside it
            foreach (var e in mine.Where(e => !inside.Contains(ProvinceAt(e))))
            {
                var (x, y) = spots.Next();
                Place(e, x, y);
                changed = true;
            }

            foreach (var (type, wanted) in stateTypeCounts.OrderBy(t => t.Key))
            {
                int want = CoastalStateTypes.Contains(type) && !coastalState ? 0 : wanted;
                var ofType = mine.Where(e => e.Type == type).ToList();

                if (ofType.Count == 0 && state is { IsNew: false } && want > 0)
                    continue;     // the game's state never had this type; leave it so

                for (int n = ofType.Count; n < want; n++)
                {
                    var (x, y) = spots.Next();
                    kept.Add(Make(stateId, type, x, y, 0));
                    changed = true;
                }
            }
        }

        if (noState.Count > 0)
        {
            warnings.Add(
                $"Land provinces {string.Join(", ", noState.Take(20))} are in no state, so they got no building positions " +
                "(bunkers, supply nodes). Put them in a state to get them.");
        }

        if (!changed)
            return null;

        var sb = new StringBuilder();
        foreach (var e in kept)
            sb.Append(e.Format()).Append('\n');
        return sb.ToString();

        Entry Make(int state, string type, int x, int y, int sea)
        {
            var e = new Entry { State = state, Type = type, Sea = sea, Changed = true };
            Place(e, x, y);
            return e;
        }

        void Place(Entry e, int x, int y)
        {
            e.X = x;
            e.Z = h - 1 - y;
            e.Y = Height(x, y);
            e.Rotation = 0;
            e.Changed = true;
        }
    }

    private static Entry? Parse(string line)
    {
        var f = line.Split(';');
        if (f.Length < 7 || !int.TryParse(f[0], out var state))
            return null;

        var ci = CultureInfo.InvariantCulture;
        if (!double.TryParse(f[2], NumberStyles.Float, ci, out var x) || !double.TryParse(f[3], NumberStyles.Float, ci, out var y)
            || !double.TryParse(f[4], NumberStyles.Float, ci, out var z) || !double.TryParse(f[5], NumberStyles.Float, ci, out var r)
            || !int.TryParse(f[6], out var sea))
            return null;

        return new Entry { State = state, Type = f[1], X = x, Y = y, Z = z, Rotation = r, Sea = sea, Original = line };
    }

    // the province pixel closest to its centre of mass
    internal static (int X, int Y) InsidePoint(MapData map, int id)
    {
        var box = map.Provinces.Bounds[id];
        int w = map.Provinces.Width;
        var ids = map.Provinces.Ids;
        long sx = 0, sy = 0, n = 0;
        for (int y = box.MinY; y <= box.MaxY; y++)
            for (int x = box.MinX; x <= box.MaxX; x++)
                if (ids[y * w + x] == id) { sx += x; sy += y; n++; }

        double cx = (double)sx / n, cy = (double)sy / n;
        (int, int) best = (box.MinX, box.MinY);
        double bestD = double.MaxValue;
        for (int y = box.MinY; y <= box.MaxY; y++)
        {
            for (int x = box.MinX; x <= box.MaxX; x++)
            {
                if (ids[y * w + x] != id)
                    continue;
                double d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                if (d < bestD)
                {
                    bestD = d;
                    best = (x, y);
                }
            }
        }
        return best;
    }

    // a land pixel of the province next to the sea, and that sea province
    private static (int X, int Y, int Sea)? ShorePoint(MapData map, int id)
    {
        var box = map.Provinces.Bounds[id];
        int w = map.Provinces.Width;
        var ids = map.Provinces.Ids;
        var (cx, cy) = InsidePoint(map, id);
        (int, int, int)? best = null;
        double bestD = double.MaxValue;

        for (int y = box.MinY; y <= box.MaxY; y++)
        {
            for (int x = box.MinX; x <= box.MaxX; x++)
            {
                if (ids[y * w + x] != id)
                    continue;
                foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                {
                    int n = map.Provinces.IdAt(nx, ny);
                    if (n > 0 && n < map.TableSize && map.DefinitionById[n] is { Kind: ProvinceKind.Sea })
                    {
                        // the shore pixel nearest the middle, so the port is not in a corner
                        double d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                        if (d < bestD)
                        {
                            bestD = d;
                            best = (x, y, n);
                        }
                    }
                }
            }
        }
        return best;
    }

    // Hands out spots spread over a state's provinces: each province's pixels in a fixed
    // spread order, taking turns between provinces.
    private sealed class SpotPicker
    {
        private readonly List<List<(int X, int Y)>> _perProvince = new();
        private int _next;

        public SpotPicker(MapData map, IReadOnlyList<int> provinces)
        {
            int w = map.Provinces.Width;
            var ids = map.Provinces.Ids;
            foreach (var p in provinces)
            {
                var box = map.Provinces.Bounds[p];
                var pixels = new List<(int, int)>();
                for (int y = box.MinY; y <= box.MaxY; y++)
                    for (int x = box.MinX; x <= box.MaxX; x++)
                        if (ids[y * w + x] == p)
                            pixels.Add((x, y));

                // the middle first, then pixels spread through the province
                var (cx, cy) = InsidePoint(map, p);
                var ordered = new List<(int, int)> { (cx, cy) };
                const int Step = 7919;     // a prime, so the walk visits pixels in a scattered order
                for (int i = 0; i < Math.Min(pixels.Count, 64); i++)
                    ordered.Add(pixels[(int)((long)i * Step % pixels.Count)]);
                _perProvince.Add(ordered);
            }
        }

        public (int X, int Y) Next()
        {
            int round = _next / _perProvince.Count;
            var list = _perProvince[_next % _perProvince.Count];
            _next++;
            return list[round % list.Count];
        }
    }
}
