using System.Collections.Concurrent;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Which ideology group each leader sub-ideology belongs to. The project's own groups list
// their sub-ideologies; a base-game group the project only knows by id ("bare") takes the
// game's list from the install folder.
public static class LeaderIdeologies
{
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> GameCache = new();

    // sub-ideology id -> group id, in project order
    public static IReadOnlyDictionary<string, string> For(ModProject project)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var game = project.Ideologies.Any(g => g.IsBare) ? GameSubIdeologies(project.GameInstallFolder) : null;

        foreach (var group in project.Ideologies)
        {
            var subs = group.IsBare && game != null
                ? game.Where(p => p.Value == group.Id).Select(p => p.Key)
                : group.SubIdeologyIds;
            foreach (var sub in subs)
                map.TryAdd(sub, group.Id);
        }

        return map;
    }

    // true when the project cannot tell whether an unknown sub-ideology is fine: a bare
    // group without an install folder to read it from
    public static bool IsIncomplete(ModProject project) =>
        project.Ideologies.Any(g => g.IsBare) && GameSubIdeologies(project.GameInstallFolder) is null;

    public static string? GroupOf(ModProject project, string subIdeology) =>
        For(project).TryGetValue(subIdeology, out var group) ? group : null;

    private static IReadOnlyDictionary<string, string>? GameSubIdeologies(string? installFolder)
    {
        if (string.IsNullOrWhiteSpace(installFolder))
            return null;

        var dir = Path.Combine(installFolder, "common", "ideologies");
        if (!Directory.Exists(dir))
            return null;

        return GameCache.GetOrAdd(Path.GetFullPath(dir), _ =>
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
            {
                try
                {
                    foreach (var group in IdeologyMapper.Read(PdxParser.ParseFile(file)))
                        foreach (var sub in group.SubIdeologyIds)
                            map.TryAdd(sub, group.Id);
                }
                catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
                {
                    // the health check of the ideologies page reports unreadable files
                }
            }
            return map;
        });
    }
}
