namespace HOI4Builder.Core.Map;

// How one map mode is drawn: a colour per province id, plus two levels of borders.
// Pixels are 0xAARRGGBB, which is BGRA8888 in memory on little-endian machines.
public sealed class MapStyle
{
    public MapStyle(int[] colorByProvince)
    {
        ColorByProvince = colorByProvince;
    }

    // indexed by province id; entry 0 is used for pixels with unknown colours
    public int[] ColorByProvince { get; }

    // provinces in different major groups get a solid MajorBorderColor line (e.g. country borders)
    public int[]? MajorGroup { get; init; }
    public int MajorBorderColor { get; init; } = unchecked((int)0xFF101010);

    // provinces in different minor groups get a line darkened from the fill (e.g. state borders);
    // when MinorGroup is null, every province is its own group
    public int[]? MinorGroup { get; init; }
    public bool DrawMinorBorders { get; init; } = true;
    public double MinorBorderShade { get; init; } = 0.6;

    // provinces whose entry is true are brightened and outlined (the selection)
    public bool[]? Highlight { get; init; }
    public int HighlightBorderColor { get; init; } = unchecked((int)0xFFFFD36B);
}

public static class MapRenderer
{
    // Fills target (width * height) with the province map drawn in the given style.
    // Each pixel compares itself with the pixel to its right and below, which is enough
    // for a one pixel wide border along every edge.
    public static void Render(ProvinceMap map, MapStyle style, int[] target) =>
        Render(map, style, target, new PixelBox(0, 0, map.Width - 1, map.Height - 1));

    // Redraws only the given rectangle (for example one state after an edit). Pixels just
    // outside it are not touched, so callers grow the box by one pixel to refresh borders.
    public static void Render(ProvinceMap map, MapStyle style, int[] target, PixelBox region)
    {
        int width = map.Width;
        int height = map.Height;
        if (region.IsEmpty)
            return;
        var ids = map.Ids;
        var colors = style.ColorByProvince;
        var major = style.MajorGroup;
        var minor = style.MinorGroup;
        var highlight = style.Highlight;
        bool drawMinor = style.DrawMinorBorders;
        int majorColor = style.MajorBorderColor;
        int highlightColor = style.HighlightBorderColor;

        // lighter fills for highlighted provinces, worked out once per province
        int[]? lit = null;
        if (highlight != null)
        {
            lit = new int[colors.Length];
            for (int i = 0; i < colors.Length; i++)
                lit[i] = Mix(colors[i], unchecked((int)0xFFFFFFFF), 0.35);
        }

        for (int y = region.MinY; y <= region.MaxY; y++)
        {
            int row = y * width;
            bool lastRow = y == height - 1;

            for (int x = region.MinX; x <= region.MaxX; x++)
            {
                int i = row + x;
                int id = ids[i];
                bool lighted = highlight != null && id < highlight.Length && highlight[id];
                int color = lighted ? lit![id] : colors[id];

                int right = x < width - 1 ? ids[i + 1] : id;
                int below = lastRow ? id : ids[i + width];

                if (right != id || below != id)
                {
                    bool rightLit = highlight != null && right < highlight.Length && highlight[right];
                    bool belowLit = highlight != null && below < highlight.Length && highlight[below];

                    if (lighted != rightLit || lighted != belowLit)
                        color = highlightColor;
                    else if (major != null && (major[id] != major[right] || major[id] != major[below]))
                        color = majorColor;
                    else if (drawMinor && (minor == null || minor[id] != minor[right] || minor[id] != minor[below]))
                        color = Shade(color, style.MinorBorderShade);
                }

                target[i] = color;
            }
        }
    }

    // Draws an 8-bit image (terrain.bmp) through a colour table, with province borders shaded
    // so the shapes stay readable.
    public static void RenderIndexed(ProvinceMap map, byte[] indexes, int[] colors, int[] target, PixelBox region)
    {
        int width = map.Width, height = map.Height;
        var ids = map.Ids;
        for (int y = region.MinY; y <= region.MaxY; y++)
        {
            int row = y * width;
            for (int x = region.MinX; x <= region.MaxX; x++)
            {
                int i = row + x;
                int color = colors[indexes[i]];
                int id = ids[i];
                if ((x < width - 1 && ids[i + 1] != id) || (y < height - 1 && ids[i + width] != id))
                    color = Shade(color, 0.7);
                target[i] = color;
            }
        }
    }

    public static int Argb(byte r, byte g, byte b) => unchecked((int)(0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b));

    public static int Shade(int argb, double factor)
    {
        int r = (int)(((argb >> 16) & 0xFF) * factor);
        int g = (int)(((argb >> 8) & 0xFF) * factor);
        int b = (int)((argb & 0xFF) * factor);
        return Argb((byte)r, (byte)g, (byte)b);
    }

    public static int Mix(int argb, int other, double amount)
    {
        int Channel(int shift) =>
            (int)(((argb >> shift) & 0xFF) * (1 - amount) + ((other >> shift) & 0xFF) * amount);
        return Argb((byte)Channel(16), (byte)Channel(8), (byte)Channel(0));
    }

    // a stable, reasonably distinct colour for any number (used for states and unknown tags)
    public static int ColorFor(int seed)
    {
        uint h = (uint)seed * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        // keep channels mid-range so borders and text stay readable
        byte r = (byte)(60 + (h & 0xFF) % 170);
        byte g = (byte)(60 + ((h >> 8) & 0xFF) % 170);
        byte b = (byte)(60 + ((h >> 16) & 0xFF) % 170);
        return Argb(r, g, b);
    }
}
