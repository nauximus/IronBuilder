namespace HOI4Builder.Core.Map;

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
    }

    public int Width { get; }
    public int Height { get; }

    // row-major, top-down
    public ushort[] Ids { get; }

    // the highest province id in use; arrays indexed by province id have MaxId + 1 entries
    public int MaxId { get; }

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
