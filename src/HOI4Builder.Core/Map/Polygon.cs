namespace HOI4Builder.Core.Map;

// A closed outline drawn on the map, in map pixel coordinates (the last point joins the first).
public static class Polygon
{
    // Calls back with each row's runs of pixels whose centres are inside the outline
    // (even-odd rule), clipped to the map.
    public static void Scan(IReadOnlyList<(double X, double Y)> outline, int width, int height, Action<int, int, int> run)
    {
        if (outline.Count < 3)
            return;

        int minY = Math.Max(0, (int)Math.Floor(outline.Min(p => p.Y)));
        int maxY = Math.Min(height - 1, (int)Math.Ceiling(outline.Max(p => p.Y)));
        var crossings = new List<double>();

        for (int y = minY; y <= maxY; y++)
        {
            double cy = y + 0.5;
            crossings.Clear();
            for (int i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if ((a.Y <= cy) != (b.Y <= cy))
                    crossings.Add(a.X + (cy - a.Y) / (b.Y - a.Y) * (b.X - a.X));
            }
            crossings.Sort();

            for (int c = 0; c + 1 < crossings.Count; c += 2)
            {
                int x0 = Math.Max(0, (int)Math.Ceiling(crossings[c] - 0.5));
                int x1 = Math.Min(width - 1, (int)Math.Floor(crossings[c + 1] - 0.5));
                if (x0 <= x1)
                    run(y, x0, x1);
            }
        }
    }
}
