using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace HOI4Builder.Core.Projects;

// Every sprite name in an install's interface/*.gfx files, with its texture. Read when first needed.
public static class GameSprites
{
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Cache = new();
    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    private static readonly Regex Sprite = new(
        "\\bname\\s*=\\s*\"?(GFX_[^\"\\s}]+)\"?[^{}]*?\\btexturefile\\s*=\\s*\"([^\"]+)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlyDictionary<string, string> All(string? installFolder) =>
        string.IsNullOrWhiteSpace(installFolder) || !Directory.Exists(installFolder) ? None
            : Cache.GetOrAdd(Path.GetFullPath(installFolder), Read);

    public static string? FileOf(string? installFolder, string sprite)
    {
        if (!All(installFolder).TryGetValue(sprite, out var relative))
            return null;
        var path = Path.Combine(installFolder!, relative.Replace('\\', '/').Replace("//", "/").Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? path : null;
    }

    // a mod's folder, which can change while the app runs
    internal static IReadOnlyDictionary<string, string> ReadFresh(string folder) => Read(folder);

    private static IReadOnlyDictionary<string, string> Read(string folder)
    {
        var sprites = new Dictionary<string, string>(StringComparer.Ordinal);
        var roots = new List<string> { folder };
        foreach (var dlc in new[] { "dlc", "integrated_dlc" }.Select(d => Path.Combine(folder, d)).Where(Directory.Exists))
            roots.AddRange(Directory.EnumerateDirectories(dlc));

        foreach (var dir in roots.Select(r => Path.Combine(r, "interface")).Where(Directory.Exists))
        foreach (var file in Directory.EnumerateFiles(dir, "*.gfx", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                foreach (Match m in Sprite.Matches(File.ReadAllText(file)))
                    sprites.TryAdd(m.Groups[1].Value, m.Groups[2].Value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return sprites;
    }
}
