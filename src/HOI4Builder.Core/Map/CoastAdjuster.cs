namespace HOI4Builder.Core.Map;

// Keeps heightmap.bmp and rivers.bmp in line with land and water after province edits. Where a
// pixel turned from land to sea or lake, the ground is lowered below the water level and any
// river there is removed; where water turned to land, the ground is raised above the water
// level and the pixel becomes plain land in rivers.bmp.
public static class CoastAdjuster
{
    // heightmap values: the game's water level is 9.5, i.e. 95 in the 8-bit heightmap
    public const byte NewLandHeight = 97;
    public const byte NewWaterHeight = 90;

    // rivers.bmp palette indexes
    public const byte RiverWater = 254;
    public const byte RiverNone = 255;
    private const byte LastRiverIndex = 11;     // 0 source, 1 joins, 2 splits, 3-11 river widths

    public sealed record Result(int Raised, int Lowered, int RiverPixelsChanged, int RiversRemoved, int RiversCut);

    // Changes the images in place. Only pixels whose land/water kind differs from the game's
    // are touched. Returns what changed.
    public static Result Adjust(MapData map, MapEdits edits, IndexedImage? heightmap, IndexedImage? rivers)
    {
        int w = map.Provinces.Width, h = map.Provinces.Height;
        if (heightmap is { } hm && (hm.Width != w || hm.Height != h))
            heightmap = null;
        if (rivers is { } rv && (rv.Width != w || rv.Height != h))
            rivers = null;

        var baseKind = new Dictionary<int, ProvinceKind>();
        foreach (var d in map.Definitions)
            baseKind[d.Id] = d.Kind;

        bool IsWater(ProvinceKind? kind) => kind is ProvinceKind.Sea or ProvinceKind.Lake;
        ProvinceKind? KindNow(int id) => id > 0 && id < map.TableSize ? map.DefinitionById[id]?.Kind : null;

        // where the kind can have changed: edited tiles, and provinces whose definition row changed kind
        var boxes = new List<PixelBox>();
        int across = MapEdits.TilesAcross(w);
        boxes.AddRange(edits.ProvinceTiles.Keys.Select(k => map.TileBox(k, across)));
        foreach (var (id, d) in edits.Definitions)
        {
            if (baseKind.TryGetValue(id, out var was) && was != d.Kind && id < map.Provinces.Bounds.Length)
                boxes.Add(map.Provinces.Bounds[id]);
        }

        int raised = 0, lowered = 0, riverPixels = 0, removed = 0, cut = 0;
        var ids = map.Provinces.Ids;
        var seen = new HashSet<int>();

        foreach (var box in boxes.Where(b => !b.IsEmpty))
        {
            for (int y = box.MinY; y <= box.MaxY; y++)
            {
                for (int x = box.MinX; x <= box.MaxX; x++)
                {
                    int i = y * w + x;
                    if (!seen.Add(i))
                        continue;

                    int baseId = map.BaseIdAt(i);
                    bool wasWater = IsWater(baseKind.TryGetValue(baseId, out var k) ? k : null);
                    bool isWater = IsWater(KindNow(ids[i]));
                    if (wasWater == isWater)
                        continue;

                    if (isWater)
                    {
                        if (heightmap != null && heightmap.Indexes[i] > NewWaterHeight)
                        {
                            heightmap.Indexes[i] = NewWaterHeight;
                            lowered++;
                        }
                        if (rivers != null && rivers.Indexes[i] != RiverWater)
                        {
                            if (rivers.Indexes[i] <= LastRiverIndex)
                                removed++;
                            rivers.Indexes[i] = RiverWater;
                            riverPixels++;
                        }
                    }
                    else
                    {
                        if (heightmap != null && heightmap.Indexes[i] < NewLandHeight)
                        {
                            heightmap.Indexes[i] = NewLandHeight;
                            raised++;
                        }
                        if (rivers != null)
                        {
                            // a river flowing into what was water now runs into the new land
                            if (Neighbours(x, y, w, h).Any(n => rivers.Indexes[n] <= LastRiverIndex))
                                cut++;
                            if (rivers.Indexes[i] != RiverNone)
                            {
                                rivers.Indexes[i] = RiverNone;
                                riverPixels++;
                            }
                        }
                    }
                }
            }
        }

        return new Result(raised, lowered, riverPixels, removed, cut);
    }

    private static IEnumerable<int> Neighbours(int x, int y, int w, int h)
    {
        if (x > 0) yield return y * w + x - 1;
        if (x < w - 1) yield return y * w + x + 1;
        if (y > 0) yield return (y - 1) * w + x;
        if (y < h - 1) yield return (y + 1) * w + x;
    }
}
