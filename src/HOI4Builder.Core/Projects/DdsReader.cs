namespace HOI4Builder.Core.Projects;

// Reads uncompressed .dds images (what the game's idea pictures are) into BGRA pixels, for
// previews. Compressed (DXT) files are not read; callers show no preview for them.
public static class DdsReader
{
    public static bool TryRead(string path, out int width, out int height, out byte[] bgra)
    {
        width = height = 0;
        bgra = Array.Empty<byte>();
        try
        {
            return TryRead(File.ReadAllBytes(path), out width, out height, out bgra);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool TryRead(byte[] data, out int width, out int height, out byte[] bgra)
    {
        width = height = 0;
        bgra = Array.Empty<byte>();
        if (data.Length < 128 || data[0] != 'D' || data[1] != 'D' || data[2] != 'S' || data[3] != ' ')
            return false;

        height = BitConverter.ToInt32(data, 12);
        width = BitConverter.ToInt32(data, 16);
        var flags = BitConverter.ToUInt32(data, 80);
        var bits = BitConverter.ToInt32(data, 88);
        var rMask = BitConverter.ToUInt32(data, 92);
        var gMask = BitConverter.ToUInt32(data, 96);
        var bMask = BitConverter.ToUInt32(data, 100);
        var aMask = BitConverter.ToUInt32(data, 104);

        const uint FourCC = 0x4, Rgb = 0x40, AlphaPixels = 0x1;
        if ((flags & FourCC) != 0 || (flags & Rgb) == 0 || bits is not (24 or 32)
            || width <= 0 || height <= 0 || width > 4096 || height > 4096)
            return false;

        var bytesPer = bits / 8;
        if (data.Length < 128 + (long)width * height * bytesPer)
            return false;

        bool hasAlpha = (flags & AlphaPixels) != 0 && aMask != 0;
        bgra = new byte[width * height * 4];
        for (int i = 0, src = 128; i < width * height; i++, src += bytesPer)
        {
            uint px = bytesPer == 4 ? BitConverter.ToUInt32(data, src) : (uint)(data[src] | data[src + 1] << 8 | data[src + 2] << 16);
            bgra[i * 4 + 0] = Channel(px, bMask);
            bgra[i * 4 + 1] = Channel(px, gMask);
            bgra[i * 4 + 2] = Channel(px, rMask);
            bgra[i * 4 + 3] = hasAlpha ? Channel(px, aMask) : (byte)255;
        }
        return true;
    }

    private static byte Channel(uint pixel, uint mask)
    {
        if (mask == 0)
            return 0;
        int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        uint max = mask >> shift;
        uint v = (pixel & mask) >> shift;
        return max == 255 ? (byte)v : (byte)(v * 255 / max);
    }
}
