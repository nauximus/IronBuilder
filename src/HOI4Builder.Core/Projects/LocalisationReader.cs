using System.Text;
using System.Text.RegularExpressions;

namespace HOI4Builder.Core.Projects;

// Reads HOI4 localisation (.yml) for one language into key -> text.
public static class LocalisationReader
{
    //  KEY:0 "text"   (the version number is optional; text runs to the last quote on the line)
    private static readonly Regex Line = new(@"^\s*([A-Za-z0-9_.\-]+):\d*\s*""(.*)""\s*(#.*)?$", RegexOptions.Compiled);

    // All files ending in l_<language>.yml under <folder>/localisation (the game also accepts
    // names like "USA - United States l_english.yml"). Files in a "replace"
    // folder are read last, so they win, as in the game.
    public static Dictionary<string, string> ReadFolder(string folder, string language, List<string> warnings)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var root = Path.Combine(folder, "localisation");
        if (!Directory.Exists(root))
            return result;

        var files = Directory.EnumerateFiles(root, $"*l_{language}.yml", SearchOption.AllDirectories)
            .OrderBy(f => IsReplace(root, f))
            .ThenBy(f => f, StringComparer.Ordinal);

        foreach (var file in files)
        {
            try
            {
                foreach (var (key, text) in Parse(File.ReadAllText(file, Encoding.UTF8)))
                    result[key] = text;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warnings.Add($"{Path.GetRelativePath(folder, file)} could not be read: {ex.Message}");
            }
        }

        return result;
    }

    public static IEnumerable<(string Key, string Text)> Parse(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var m = Line.Match(raw.TrimEnd('\r').TrimStart('﻿'));
            if (m.Success)
                yield return (m.Groups[1].Value, Unescape(m.Groups[2].Value));
        }
    }

    private static string Unescape(string text) =>
        text.Replace("\\n", "\n").Replace("\\\"", "\"");

    private static bool IsReplace(string root, string file) =>
        Path.GetRelativePath(root, file).Split('/', '\\').Any(p => p.Equals("replace", StringComparison.OrdinalIgnoreCase));
}
