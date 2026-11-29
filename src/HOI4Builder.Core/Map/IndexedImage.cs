namespace HOI4Builder.Core.Map;

// An 8-bit palette bitmap (terrain.bmp, heightmap.bmp), top-down. The original header and
// palette bytes are kept so the file can be written back exactly as the game expects.
public sealed class IndexedImage
{
    private readonly byte[] _header;   // everything before the pixel data
    private readonly byte[] _trailer;  // anything after it (the game's files end with 2 padding bytes)

    private IndexedImage(int width, int height, byte[] indexes, int[] palette, byte[] header, byte[] trailer, bool bottomUp)
    {
        _trailer = trailer;
        Width = width;
        Height = height;
        Indexes = indexes;
        Palette = palette;
        _header = header;
        BottomUp = bottomUp;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Indexes { get; }

    // 0xAARRGGBB per palette entry
    public int[] Palette { get; }

    private bool BottomUp { get; }

    public static IndexedImage Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 54 || bytes[0] != 'B' || bytes[1] != 'M')
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a BMP file.");

        int dataOffset = BitConverter.ToInt32(bytes, 10);
        int headerSize = BitConverter.ToInt32(bytes, 14);
        int width = BitConverter.ToInt32(bytes, 18);
        int rawHeight = BitConverter.ToInt32(bytes, 22);
        int bits = BitConverter.ToInt16(bytes, 28);
        int compression = BitConverter.ToInt32(bytes, 30);
        int colorsUsed = BitConverter.ToInt32(bytes, 46);

        if (bits != 8 || compression != 0)
            throw new InvalidDataException($"{Path.GetFileName(path)} must be an uncompressed 8-bit BMP (it is {bits}-bit).");

        bool bottomUp = rawHeight > 0;
        int height = Math.Abs(rawHeight);
        int stride = (width + 3) & ~3;
        if (dataOffset + (long)stride * height > bytes.Length)
            throw new InvalidDataException($"{Path.GetFileName(path)} ends early.");

        var palette = new int[256];
        int paletteStart = 14 + headerSize;
        int entries = colorsUsed > 0 ? Math.Min(colorsUsed, 256) : 256;
        for (int i = 0; i < entries && paletteStart + i * 4 + 3 < dataOffset; i++)
        {
            int o = paletteStart + i * 4;
            palette[i] = MapRenderer.Argb(bytes[o + 2], bytes[o + 1], bytes[o]);
        }

        var indexes = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int source = dataOffset + (bottomUp ? height - 1 - y : y) * stride;
            Buffer.BlockCopy(bytes, source, indexes, y * width, width);
        }

        int end = dataOffset + stride * height;
        return new IndexedImage(width, height, indexes, palette, bytes[..dataOffset], bytes[end..], bottomUp);
    }

    // Writes the image with its original header and palette.
    public void Write(Stream stream)
    {
        int stride = (Width + 3) & ~3;
        stream.Write(_header);
        var row = new byte[stride];
        for (int i = 0; i < Height; i++)
        {
            int y = BottomUp ? Height - 1 - i : i;
            Buffer.BlockCopy(Indexes, y * Width, row, 0, Width);
            stream.Write(row);
        }
        stream.Write(_trailer);
    }
}

public static class BmpWriter
{
    // Writes packed 0xRRGGBB pixels (top-down) as an uncompressed bottom-up 24-bit BMP.
    public static void Write24(Stream stream, int width, int height, Func<int, int> pixelAt)
    {
        int stride = (width * 3 + 3) & ~3;
        int imageSize = stride * height;
        using var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);

        w.Write((byte)'B');
        w.Write((byte)'M');
        w.Write(54 + imageSize);
        w.Write(0);
        w.Write(54);
        w.Write(40);
        w.Write(width);
        w.Write(height);
        w.Write((short)1);
        w.Write((short)24);
        w.Write(0);
        w.Write(imageSize);
        w.Write(2835);
        w.Write(2835);
        w.Write(0);
        w.Write(0);

        var row = new byte[stride];
        for (int i = 0; i < height; i++)
        {
            int y = height - 1 - i;
            for (int x = 0, o = 0; x < width; x++, o += 3)
            {
                int c = pixelAt(y * width + x);
                row[o] = (byte)c;
                row[o + 1] = (byte)(c >> 8);
                row[o + 2] = (byte)(c >> 16);
            }
            w.Write(row);
        }
    }
}
