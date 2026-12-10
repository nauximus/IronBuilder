using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public sealed record GameDecision(string Id, string Name, string Category, bool IsMission);

public sealed record GameBalance(string Id, string Name, IReadOnlyList<string> Sides, IReadOnlyList<string> Ranges);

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
    private readonly Lazy<IReadOnlyDictionary<string, string>> _events;
    private readonly Lazy<IReadOnlyDictionary<string, GameDecision>> _decisions;
    private readonly Lazy<IReadOnlyList<string>> _categories;
    private readonly Lazy<IReadOnlyDictionary<string, GameBalance>> _balances;
    private readonly Lazy<IReadOnlySet<string>> _balanceIds;

    private GameScriptLists(string folder)
    {
        _balances = new(() => ReadBalances(folder));
        _balanceIds = new(() => Balances.Values.SelectMany(b => b.Sides.Concat(b.Ranges).Prepend(b.Id)).ToHashSet(StringComparer.Ordinal));
        _techCategories = new(() => BareWords(folder, "common/technology_tags", "technology_categories"));
        _technologies = new(() => Keys(folder, "common/technologies", "technologies"));
        _warGoals = new(() => Keys(folder, "common/wargoals", "wargoal_types"));
        _focusIds = new(() => Matches(folder, "common/national_focus", new Regex(@"\bid\s*=\s*""?([\w.\-]+)")));
        _ideaTokens = new(() => Matches(folder, "common/characters", new Regex(@"\bidea_token\s*=\s*""?([\w.\-]+)")));
        _events = new(() => ReadEvents(folder));
        _decisions = new(() => ReadDecisions(folder));
        _categories = new(() => Sorted(Files(folder, "common/decisions/categories")
            .SelectMany(f => ScriptScanner.Scan(ReadText(f)).Where(l => l.Depth == 0 && l.Value is null).Select(l => l.Key))));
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

    // event id -> title; the title is empty when the game has no text for it
    public IReadOnlyDictionary<string, string> Events => _events.Value;

    public IReadOnlyDictionary<string, GameDecision> Decisions => _decisions.Value;

    public IReadOnlyList<string> DecisionCategories => _categories.Value;

    // balances of power by id
    public IReadOnlyDictionary<string, GameBalance> Balances => _balances.Value;

    // the ids of the balances, their sides and their ranges
    public IReadOnlySet<string> BalanceIds => _balanceIds.Value;

    private static IReadOnlyDictionary<string, GameBalance> ReadBalances(string folder)
    {
        var balances = new SortedDictionary<string, GameBalance>(StringComparer.Ordinal);
        foreach (var file in Files(folder, "common/bop"))
        {
            if (!PdxParser.TryParse(ReadText(file), out var root, out _))
                continue;
            var names = GameLocalisation.English(folder);
            static IEnumerable<string> Ids(IEnumerable<PdxBlock> blocks) => blocks.Select(b => b.GetString("id")).OfType<string>();
            static IEnumerable<PdxBlock> Parts(PdxBlock b, string key) => b.FindAll(key).Select(e => e.Value).OfType<PdxBlock>();
            foreach (var entry in root.Entries)
                if (entry is { Key: { } id, Value: PdxBlock b })
                    balances.TryAdd(id, new GameBalance(id, names.GetValueOrDefault(id, ""), Ids(Parts(b, "side")).ToList(),
                        Ids(Parts(b, "side").SelectMany(s => Parts(s, "range")).Concat(Parts(b, "range"))).ToList()));
        }
        return balances;
    }

    private static IReadOnlyDictionary<string, string> ReadEvents(string folder)
    {
        var events = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (folder.Length == 0)
            return events;

        var names = GameLocalisation.English(folder);
        foreach (var file in Files(folder, "events"))
        {
            string? id = null, title = null;
            void Flush()
            {
                if (id != null)
                    events.TryAdd(id, names.GetValueOrDefault(title ?? id + ".t", ""));
                id = title = null;
            }
            foreach (var line in ScriptScanner.Scan(ReadText(file)))
            {
                if (line.Depth == 0)
                    Flush();
                else if (line.Depth == 1 && line.Key == "id")
                    id ??= line.Value;
                else if (line.Depth == 1 && line.Key == "title")
                    title ??= line.Value;
            }
            Flush();
        }
        return events;
    }

    private static IReadOnlyDictionary<string, GameDecision> ReadDecisions(string folder)
    {
        var decisions = new SortedDictionary<string, GameDecision>(StringComparer.Ordinal);
        if (folder.Length == 0)
            return decisions;

        var names = GameLocalisation.English(folder);
        foreach (var file in Files(folder, "common/decisions"))
        {
            string category = "";
            string? id = null;
            foreach (var line in ScriptScanner.Scan(ReadText(file)))
            {
                if (line.Depth == 0)
                    category = line.Key;
                else if (line.Depth == 1)
                {
                    id = line.Value is null ? line.Key : null;
                    if (id != null)
                        decisions.TryAdd(id, new GameDecision(id, names.GetValueOrDefault(id, ""), category, false));
                }
                else if (line.Depth == 2 && line.Key == "days_mission_timeout" && id != null)
                    decisions[id] = decisions[id] with { IsMission = true };
            }
        }
        return decisions;
    }

    private static string ReadText(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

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
