namespace HOI4Builder.Core.Map;

// An X-crossing is a 2x2 block of pixels holding four different provinces: four provinces
// meeting at one point. The game's map has none and reports them as map errors, so edited
// areas are checked for them. (Two provinces touching only diagonally is allowed; the game's
// own map has such spots.)
public static class XCrossings
{
    // top-left pixel of each crossing whose 2x2 block lies (partly) inside box
    public static List<(int X, int Y)> Find(ProvinceMap provinces, PixelBox box)
    {
        var result = new List<(int, int)>();
        if (box.IsEmpty)
            return result;

        int w = provinces.Width;
        var ids = provinces.Ids;
        int x0 = Math.Max(0, box.MinX - 1), x1 = Math.Min(w - 2, box.MaxX);
        int y0 = Math.Max(0, box.MinY - 1), y1 = Math.Min(provinces.Height - 2, box.MaxY);

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                int i = y * w + x;
                ushort a = ids[i], b = ids[i + 1], c = ids[i + w], d = ids[i + w + 1];
                if (a != b && a != c && a != d && b != c && b != d && c != d)
                    result.Add((x, y));
            }
        }
        return result;
    }

    // every crossing in or next to the tiles the project edited, sorted top to bottom
    public static List<(int X, int Y)> InEdits(MapData map, MapEdits edits)
    {
        int across = MapEdits.TilesAcross(map.Provinces.Width);
        var found = new HashSet<(int, int)>();
        foreach (var key in edits.ProvinceTiles.Keys)
            found.UnionWith(Find(map.Provinces, map.TileBox(key, across)));
        return found.OrderBy(p => p.Item2).ThenBy(p => p.Item1).ToList();
    }

    // One undoable step that removes the crossings in the edits: the bottom-right pixel of each
    // block takes the province of the pixel above it, which leaves three provinces there.
    // Null when there is nothing to fix.
    public static SetMapTilesCommand? Fix(MapData map, MapEdits edits)
    {
        var stroke = new PixelStroke(map, edits, terrain: false);
        int w = map.Provinces.Width;

        // a fix can make a new crossing next to it; a few passes settle it
        for (int pass = 0; pass < 4; pass++)
        {
            var crossings = pass == 0 ? InEdits(map, edits) : Find(map.Provinces, stroke.Changed.Grow(1, w, map.Provinces.Height));
            if (crossings.Count == 0)
                break;
            foreach (var (x, y) in crossings)
            {
                // checked again: an earlier fix in this pass may have removed it
                var ids = map.Provinces.Ids;
                int i = y * w + x;
                if (Find(map.Provinces, new PixelBox(x + 1, y + 1, x + 1, y + 1)).Contains((x, y)))
                    stroke.Brush(x + 1, y + 1, 0, ids[i + 1]);
            }
        }

        return stroke.Finish("Fix X-crossings");
    }
}
