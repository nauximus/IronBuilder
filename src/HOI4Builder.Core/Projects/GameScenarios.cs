using System.Text.RegularExpressions;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// A scenario of the game's, as its file has it.
public sealed record GameScenario(string Id, string Date, PdxBlock Block);

// What the game's files say about scenarios: its own ones, and the dates its calendar runs between.
// Read again when the files change.
public static class GameScenarios
{
    private static readonly object CacheLock = new();
    private static (string Key, IReadOnlyList<GameScenario> Scenarios)? _scenarios;
    private static (string Key, (string? Start, string? End) Dates)? _dates;

    private static readonly Regex DateLine = new(@"(?<!\w)(START_DATE|END_DATE)\s*=\s*""([\d.]+)""", RegexOptions.Compiled);

    public static IReadOnlyList<GameScenario> All(ModProject project)
    {
        // not an imported mod's: those became the project's own
        var dir = string.IsNullOrWhiteSpace(project.GameInstallFolder) ? "" : Path.Combine(project.GameInstallFolder, "common", "bookmarks");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.txt") : Array.Empty<string>();
        var key = Key(files);
        lock (CacheLock)
            if (_scenarios is { } cached && cached.Key == key)
                return cached.Scenarios;

        var found = new List<GameScenario>();

        foreach (var file in files)
            foreach (var block in ScenarioImporter.ReadBlocks(file, null))
                found.Add(new GameScenario(ScenarioImporter.IdOf(block, file), block.GetString("date") ?? "", block));

        var sorted = found.OrderBy(s => ScenarioDates.Order(s.Date) ?? 0).ToList();
        lock (CacheLock)
            _scenarios = (key, sorted);
        return sorted;
    }

    // NGame.START_DATE and END_DATE from common/defines
    public static (string? Start, string? End) Dates(ModProject project)
    {
        var relative = Path.Combine("common", "defines");
        var files = MapData.SourceFolders(project).Select(f => Path.Combine(f, relative)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.lua").OrderBy(f => f, StringComparer.Ordinal)).ToList();
        var key = Key(files);
        lock (CacheLock)
            if (_dates is { } cached && cached.Key == key)
                return cached.Dates;

        string? start = null, end = null;
        foreach (var file in files)
        {
            try
            {
                foreach (Match m in DateLine.Matches(File.ReadAllText(file)))
                {
                    if (m.Groups[1].Value == "START_DATE")
                        start = m.Groups[2].Value;
                    else
                        end = m.Groups[2].Value;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        lock (CacheLock)
            _dates = (key, (start, end));
        return (start, end);
    }

    private static string Key(IEnumerable<string> files) =>
        string.Join("|", files.Select(f => f + "@" + File.GetLastWriteTimeUtc(f).Ticks));
}
