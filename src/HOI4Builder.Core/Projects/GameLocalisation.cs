using System.Collections.Concurrent;

namespace HOI4Builder.Core.Projects;

// The install's English localisation, read once per install folder (about 15 MB).
public static class GameLocalisation
{
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Cache = new();

    public static IReadOnlyDictionary<string, string> English(string installFolder) =>
        Cache.GetOrAdd(Path.GetFullPath(installFolder), folder =>
            LocalisationReader.ReadFolder(folder, "english", new List<string>()));
}
