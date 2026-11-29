namespace HOI4Builder.Core.Map;

// A decoded 24-bit Windows bitmap, stored top-down as packed 0xRRGGBB values.
public sealed class BmpImage
{
    public BmpImage(int width, int height, int[] pixels)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    public int[] Pixels { get; }

    // Reads uncompressed 24-bit bitmaps, the format HOI4 uses for provinces.bmp.
    public static BmpImage Read(Stream stream)
    {
        using var reader = new BinaryReader(stream);

        if (reader.ReadByte() != 'B' || reader.ReadByte() != 'M')
            throw new InvalidDataException("Not a BMP file.");

        reader.ReadInt32();                 // file size
        reader.ReadInt32();                 // reserved
        int dataOffset = reader.ReadInt32();
        int headerSize = reader.ReadInt32();
        int width = reader.ReadInt32();
        int rawHeight = reader.ReadInt32();
        reader.ReadInt16();                 // planes
        int bitsPerPixel = reader.ReadInt16();
        int compression = headerSize >= 40 ? reader.ReadInt32() : 0;

        if (bitsPerPixel != 24 || compression != 0)
            throw new InvalidDataException($"Only uncompressed 24-bit BMP files are supported (this one is {bitsPerPixel}-bit).");
        if (width <= 0 || rawHeight == 0)
            throw new InvalidDataException("The BMP has no pixels.");

        // a positive height means rows are stored bottom-up
        bool bottomUp = rawHeight > 0;
        int height = Math.Abs(rawHeight);
        int stride = (width * 3 + 3) & ~3;

        stream.Seek(dataOffset, SeekOrigin.Begin);

        var pixels = new int[width * height];
        var row = new byte[stride];

        for (int y = 0; y < height; y++)
        {
            ReadExactly(stream, row);
            int target = (bottomUp ? height - 1 - y : y) * width;

            for (int x = 0, i = 0; x < width; x++, i += 3)
                pixels[target + x] = (row[i + 2] << 16) | (row[i + 1] << 8) | row[i];
        }

        return new BmpImage(width, height, pixels);
    }

    public static BmpImage Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        return Read(stream);
    }

    private static void ReadExactly(Stream stream, byte[] buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0)
                throw new InvalidDataException("The BMP file ends early.");
            read += n;
        }
    }
}
