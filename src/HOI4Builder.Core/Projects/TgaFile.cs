namespace HOI4Builder.Core.Projects;

public static class TgaFile
{
    // Reads the width and height from a .tga header (bytes 12-15, little-endian).
    // Returns false when the file can't be read or is too short to be a .tga.
    public static bool TryReadSize(string path, out int width, out int height)
    {
        width = height = 0;
        try
        {
            using var stream = File.OpenRead(path);
            var header = new byte[18];
            if (stream.Read(header, 0, header.Length) < header.Length)
                return false;

            width = header[12] | (header[13] << 8);
            height = header[14] | (header[15] << 8);
            return width > 0 && height > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
