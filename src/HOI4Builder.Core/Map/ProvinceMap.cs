namespace HOI4Builder.Core.Map;

// An inclusive rectangle of pixels.
public readonly record struct PixelBox(int MinX, int MinY, int MaxX, int MaxY)
{
    public static readonly PixelBox Empty = new(0, 0, -1, -1);

    public bool IsEmpty => MaxX < MinX || MaxY < MinY;

    public PixelBox Union(PixelBox other) =>
        IsEmpty ? other
        : other.IsEmpty ? this
        : new PixelBox(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

    // grown by n pixels and clipped to the map
    public PixelBox Grow(int n, int width, int height) =>
        IsEmpty ? this : new PixelBox(Math.Max(0, MinX - n), Math.Max(0, MinY - n), Math.Min(width - 1, MaxX + n), Math.Min(height - 1, MaxY + n));
}

// The province layout of the map as a raster of province ids, one per pixel.
// Index 0 means the pixel's colour is not in definition.csv.
public sealed class ProvinceMap
{
    private ProvinceMap(int width, int height, ushort[] ids, int maxId)
    {
        Width = width;
        Height = height;
        Ids = ids;
        MaxId = maxId;
        Bounds = Array.Empty<PixelBox>();
        PixelCounts = Array.Empty<int>();
        RecomputeBounds();
    }

    // the pixel rectangle each province covers, indexed by id; Empty for ids with no pixels
    public PixelBox[] Bounds { get; private set; }

    // pixels per province id; 0 means the id is unused on the map
    public int[] PixelCounts { get; private set; }

    internal void SetMaxId(int maxId)
    {
        if (maxId > ushort.MaxValue)
            throw new InvalidOperationException($"Province id {maxId} is larger than this tool supports.");
        MaxId = maxId;
    }

    // after pixels changed or ids were added
    internal void RecomputeBounds()
    {
        (Bounds, PixelCounts) = ComputeBounds(Width, Height, Ids, MaxId);
    }

    private static (PixelBox[], int[]) ComputeBounds(int width, int height, ushort[] ids, int maxId)
    {
        // pixels may use ids above maxId only if edits went wrong; size for the largest possible
        int size = Math.Max(maxId, 0) + 1;
        foreach (var id in ids)
        {
            if (id >= size)
                size = id + 1;
        }

        var minX = new int[size];
        var minY = new int[size];
        var maxX = new int[size];
        var maxY = new int[size];
        var counts = new int[size];
        Array.Fill(minX, int.MaxValue);
        Array.Fill(minY, int.MaxValue);
        Array.Fill(maxX, -1);
        Array.Fill(maxY, -1);

        for (int y = 0; y < height; y++)
        {
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                int id = ids[row + x];
                counts[id]++;
                if (x < minX[id]) minX[id] = x;
                if (x > maxX[id]) maxX[id] = x;
                if (y < minY[id]) minY[id] = y;
                if (y > maxY[id]) maxY[id] = y;
            }
        }

        var result = new PixelBox[size];
        for (int id = 0; id < size; id++)
            result[id] = maxX[id] < 0 ? PixelBox.Empty : new PixelBox(minX[id], minY[id], maxX[id], maxY[id]);
        return (result, counts);
    }

    public int Width { get; }
    public int Height { get; }

    // row-major, top-down
    public ushort[] Ids { get; }

    // the highest province id in use; arrays indexed by province id have MaxId + 1 entries
    public int MaxId { get; private set; }

    public int IdAt(int x, int y) =>
        x < 0 || y < 0 || x >= Width || y >= Height ? 0 : Ids[y * Width + x];

    public static ProvinceMap Build(BmpImage image, IReadOnlyList<ProvinceDefinition> definitions, List<string> warnings)
    {
        int maxId = definitions.Count == 0 ? 0 : definitions.Max(d => d.Id);
        if (maxId > ushort.MaxValue)
            throw new InvalidDataException($"Province id {maxId} is larger than this tool supports ({ushort.MaxValue}).");

        var byColor = new Dictionary<int, ushort>(definitions.Count);
        foreach (var d in definitions)
        {
            if (!byColor.TryAdd(d.ColorKey, (ushort)d.Id))
                warnings.Add($"Provinces {byColor[d.ColorKey]} and {d.Id} share the colour {d.R},{d.G},{d.B} in definition.csv.");
        }

        var pixels = image.Pixels;
        var ids = new ushort[pixels.Length];
        int unknown = 0;

        // provinces are large runs of one colour, so remembering the last lookup skips most dictionary work
        int lastColor = -1;
        ushort lastId = 0;

        for (int i = 0; i < pixels.Length; i++)
        {
            int color = pixels[i];
            if (color != lastColor)
            {
                lastColor = color;
                if (!byColor.TryGetValue(color, out lastId))
                    lastId = 0;
            }

            if (lastId == 0)
                unknown++;
            ids[i] = lastId;
        }

        if (unknown > 0)
            warnings.Add($"{unknown} pixels in provinces.bmp have colours that are not in definition.csv.");

        return new ProvinceMap(image.Width, image.Height, ids, maxId);
    }
}
