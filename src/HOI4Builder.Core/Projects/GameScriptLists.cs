using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Ids from an install that rewards and requirements refer to. Each list is read when first needed.
public sealed class GameScriptLists
{
    private static readonly ConcurrentDictionary<string, GameScriptLists> Cache = new();
    private static readonly GameScriptLists None = new("");

    private readonly Lazy<IReadOnlyList<string>> _techCategories;
    private readonly Lazy<IReadOnlyList<string>> _technologies;
    private readonly Lazy<IReadOnlyList<string>> _warGoals;
    private readonly Lazy<IReadOnlySet<string>> _focusIds;
    private readonly Lazy<IReadOnlySet<string>> _ideaTokens;

    private GameScriptLists(string folder)
    {
        _techCategories = new(() => BareWords(folder, "common/technology_tags", "technology_categories"));
        _technologies = new(() => Keys(folder, "common/technologies", "technologies"));
        _warGoals = new(() => Keys(folder, "common/wargoals", "wargoal_types"));
        _focusIds = new(() => Matches(folder, "common/national_focus", new Regex(@"\bid\s*=\s*""?([\w.\-]+)")));
        _ideaTokens = new(() => Matches(folder, "common/characters", new Regex(@"\bidea_token\s*=\s*""?([\w.\-]+)")));
    }

    public static GameScriptLists For(string? installFolder) =>
        string.IsNullOrWhiteSpace(installFolder) ? None : Cache.GetOrAdd(Path.GetFullPath(installFolder), f => new GameScriptLists(f));

    public IReadOnlyList<string> TechCategories => _techCategories.Value;
    public IReadOnlyList<string> Technologies => _technologies.Value;
    public IReadOnlyList<string> WarGoals => _warGoals.Value;

    // ids in the game's focus files (focuses and trees); empty when there are none
    public IReadOnlySet<string> FocusIds => _focusIds.Value;

    // advisors, which has_idea and add_ideas also accept
    public IReadOnlySet<string> IdeaTokens => _ideaTokens.Value;

    private static IEnumerable<string> Files(string folder, string relative)
    {
        var dir = Path.Combine(folder, relative);
        return folder.Length > 0 && Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal)
            : Enumerable.Empty<string>();
    }

    private static IEnumerable<PdxBlock> Blocks(string folder, string relative, string key)
    {
        foreach (var file in Files(folder, relative))
        {
            PdxBlock root;
            try
            {
                root = PdxParser.ParseFile(file);
            }
            catch (Exception ex) when (ex is PdxParseException or IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var block in root.FindAll(key).Select(e => e.Value).OfType<PdxBlock>())
                yield return block;
        }
    }

    private static IReadOnlyList<string> Keys(string folder, string relative, string key) =>
        Sorted(Blocks(folder, relative, key).SelectMany(b => b.Entries)
            .Where(e => e.Value is PdxBlock && GameLists.IsScriptId(e.Key)).Select(e => e.Key!));

    private static IReadOnlyList<string> BareWords(string folder, string relative, string key) =>
        Sorted(Blocks(folder, relative, key).SelectMany(b => b.BareScalars()));

    private static IReadOnlyList<string> Sorted(IEnumerable<string> ids) =>
        ids.Distinct(StringComparer.Ordinal).OrderBy(i => i, StringComparer.Ordinal).ToList();

    private static IReadOnlySet<string> Matches(string folder, string relative, Regex regex)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Files(folder, relative))
        {
            try
            {
                foreach (Match m in regex.Matches(File.ReadAllText(file)))
                    ids.Add(m.Groups[1].Value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return ids;
    }
}
