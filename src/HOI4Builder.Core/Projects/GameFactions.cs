using System.Collections.Concurrent;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public sealed record GameFactionTemplate(string Id, string Name, string Icon);
public sealed record GameFactionGoal(string Id, string Name, string Category, bool IsManifest, string Group);
public sealed record GameFactionRule(string Id, string Name, string Type);

// A faction the game starts with: made in the leader's history file. Members are those
// add_to_faction adds there, also inside conditions.
public sealed record GameStartingFaction(string Template, string Leader, IReadOnlyList<string> Members);

// The game's faction templates, goals and rules (common/factions, 1.20), its faction logos, and
// the factions its history starts. Each list is read when first needed and kept for the install.
public sealed class GameFactions
{
    private static readonly ConcurrentDictionary<string, GameFactions> Cache = new();
    private static readonly GameFactions None = new("");

    private readonly Lazy<IReadOnlyDictionary<string, GameFactionTemplate>> _templates;
    private readonly Lazy<IReadOnlyDictionary<string, GameFactionGoal>> _goals;
    private readonly Lazy<IReadOnlyDictionary<string, GameFactionRule>> _rules;
    private readonly Lazy<IReadOnlyDictionary<string, string>> _ruleGroups;
    private readonly Lazy<IReadOnlyList<string>> _logos;
    private readonly Lazy<IReadOnlyList<string>> _goalGroups;
    private readonly Lazy<IReadOnlyList<GameStartingFaction>> _starting;

    private GameFactions(string folder)
    {
        var names = new Lazy<IReadOnlyDictionary<string, string>>(() =>
            folder.Length == 0 ? new Dictionary<string, string>() : GameLocalisation.English(folder));
        string Name(string? key) => key is null ? "" : names.Value.GetValueOrDefault(key, "");

        _templates = new(() => Entries(folder, "templates").ToDictionary(x => x.Id,
            x => new GameFactionTemplate(x.Id, Name(x.Block.GetString("name")), x.Block.GetString("icon") ?? ""), StringComparer.Ordinal));
        _goals = new(() => Entries(folder, "goals").ToDictionary(x => x.Id,
            x => new GameFactionGoal(x.Id, Name(x.Block.GetString("name")), x.Block.GetString("category") ?? "",
                x.Block.GetString("is_manifest") == "yes", x.Block.GetString("group") ?? ""), StringComparer.Ordinal));
        _rules = new(() => Entries(folder, "rules").ToDictionary(x => x.Id,
            x => new GameFactionRule(x.Id, Name(x.Id), x.Block.GetString("type") ?? ""), StringComparer.Ordinal));
        _ruleGroups = new(() => Entries(folder, "rules/groups").ToDictionary(x => x.Id, x => Name(x.Id), StringComparer.Ordinal));
        _logos = new(() => GameSprites.All(folder).Keys.Where(IsLogo)
            .OrderBy(k => k, StringComparer.Ordinal).ToList());
        _goalGroups = new(() => Goals.Values.Select(g => g.Group).Where(g => g.Length > 0).Distinct(StringComparer.Ordinal)
            .OrderBy(g => g, StringComparer.Ordinal).ToList());
        _starting = new(() => ReadStarting(folder));
    }

    public static GameFactions For(string? installFolder) =>
        string.IsNullOrWhiteSpace(installFolder) || !Directory.Exists(installFolder) ? None
            : Cache.GetOrAdd(Path.GetFullPath(installFolder), f => new GameFactions(f));

    public IReadOnlyDictionary<string, GameFactionTemplate> Templates => _templates.Value;
    public IReadOnlyDictionary<string, GameFactionGoal> Goals => _goals.Value;
    public IReadOnlyDictionary<string, GameFactionRule> Rules => _rules.Value;

    // rule group id -> its name
    public IReadOnlyDictionary<string, string> RuleGroups => _ruleGroups.Value;

    // the sprites of faction logos: GFX_faction_logo_..., and GFX_faction_icon_... that the Allies use
    public IReadOnlyList<string> Logos => _logos.Value;

    public static bool IsLogo(string sprite) =>
        sprite.StartsWith("GFX_faction_logo", StringComparison.Ordinal) || sprite.StartsWith("GFX_faction_icon_", StringComparison.Ordinal);

    // what goals are filtered by in the game: GFX_<group> is its icon, <group>_FACTION_GOAL_FILTER its name
    public IReadOnlyList<string> GoalGroups => _goalGroups.Value;

    public IReadOnlyList<GameStartingFaction> Starting => _starting.Value;

    // the game's starting faction a country is in, as leader or member
    public GameStartingFaction? StartingOf(string tag) =>
        Starting.FirstOrDefault(f => f.Leader == tag || f.Members.Contains(tag));

    private static IEnumerable<(string Id, PdxBlock Block)> Entries(string folder, string relative)
    {
        var dir = Path.Combine(folder, "common", "factions", relative);
        if (folder.Length == 0 || !Directory.Exists(dir))
            yield break;
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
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
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in root.Entries)
                if (entry is { Key: { } id, Value: PdxBlock block } && GameLists.IsScriptId(id) && seen.Add(id))
                    yield return (id, block);
        }
    }

    private static IReadOnlyList<GameStartingFaction> ReadStarting(string folder)
    {
        var factions = new List<GameStartingFaction>();
        var dir = Path.Combine(folder, "history", "countries");
        if (folder.Length == 0 || !Directory.Exists(dir))
            return factions;
        foreach (var file in Directory.EnumerateFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
        {
            var tag = Path.GetFileName(file).Split(' ', '-', '.', '_')[0];
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            if (!text.Contains("create_faction", StringComparison.Ordinal))
                continue;

            string? template = null;
            var members = new List<string>();
            foreach (var line in ScriptScanner.Scan(text, 4))
            {
                if (line.Key is "create_faction_from_template" or "create_faction" && line.Value is { Length: > 0 } t)
                    template ??= t;
                else if (line.Key == "template" && line.Value is { Length: > 0 } inner)
                    template ??= inner;
                else if (line.Key == "add_to_faction" && line.Value is { Length: 3 } member && member != tag && !members.Contains(member))
                    members.Add(member);
            }
            if (template != null)
                factions.Add(new GameStartingFaction(template, tag, members));
        }
        return factions;
    }
}
