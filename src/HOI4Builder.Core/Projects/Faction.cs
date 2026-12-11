using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// A faction template (common/factions/templates). A faction the game starts with is made in its
// leader's history: create_faction_from_template = <id>, then add_to_faction for each member.
// Focuses, decisions and events can make one later with the same effect.
public sealed class Faction : ScriptItem
{
    public string LeaderTag { get; set; } = "";

    // the other members, in the order they join
    public List<string> Members { get; } = new();

    // the leader starts the game with it
    public bool AtStart { get; set; }

    // the goals it starts with, and its rules: ids of the project's or the game's
    public List<string> Goals { get; } = new();
    public List<string> Rules { get; } = new();

    public override string PictureKey => "icon";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("icon", "Icon", ScriptFieldKind.Text, Optional: true),
        new ScriptField("manifest", "Manifest", ScriptFieldKind.FactionGoal, Optional: true),
        new ScriptField("can_leader_join_other_factions", "Leader may join others", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[] { "visible", "available" };

    // the text key of its name: the one its script names, or its id
    public string NameKey => ProjectFactions.KeyIn(this, "name") ?? Id;

    // the leader and the other members, each once
    public IEnumerable<string> Countries => Members.Prepend(LeaderTag).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal);

    public Faction Copy()
    {
        var copy = CopyTo(new Faction { LeaderTag = LeaderTag, AtStart = AtStart });
        copy.Members.AddRange(Members);
        copy.Goals.AddRange(Goals);
        copy.Rules.AddRange(Rules);
        return copy;
    }
}

// A faction goal (common/factions/goals): something the faction works towards. A manifest is the
// faction's main goal, with progress instead of a completion.
public sealed class FactionGoal : ScriptItem
{
    public const string ShortTerm = "short_term", MediumTerm = "medium_term", LongTerm = "long_term";
    public static readonly IReadOnlyList<string> Categories = new[] { ShortTerm, MediumTerm, LongTerm };

    public override string PictureKey => "picture";   // the icon comes from the group

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("category", "Term", ScriptFieldKind.Text, Optional: true),
        new ScriptField("is_manifest", "Manifest", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("group", "Group", ScriptFieldKind.Text, Optional: true),
        new ScriptField("auto_complete", "Completes itself", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[]
    {
        "visible", "available", "completed", "cancel", "complete_effect", "cancel_effect", "select_effect", "remove_effect", "ai_will_do",
    };

    public bool IsManifest => ItemScript.GetField(this, "is_manifest") == "yes";

    public string NameKey => ProjectFactions.KeyIn(this, "name") ?? Id + "_name";
    public string DescriptionKey => ProjectFactions.KeyIn(this, "description") ?? Id + "_desc";

    public FactionGoal Copy() => CopyTo(new FactionGoal());
}

// A group of faction rules (common/factions/rules/groups); the faction leader picks one rule of a group.
public sealed class FactionRuleGroup : ScriptItem
{
    public List<FactionRule> Rules { get; } = new();

    public override string PictureKey => "icon";   // groups have none

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("default_rule", "Default rule", ScriptFieldKind.FactionRule, Optional: true),
    };

    public override IReadOnlyList<string> Sections { get; } = Array.Empty<string>();

    public FactionRuleGroup Copy()
    {
        var copy = CopyTo(new FactionRuleGroup());
        copy.Rules.AddRange(Rules.Select(r => r.Copy()));
        return copy;
    }
}

// A faction rule (common/factions/rules). Its type tells the game when it applies.
public sealed class FactionRule : ScriptItem
{
    // the types the game gives a meaning to; others are allowed
    public static readonly IReadOnlyList<(string Type, string Meaning)> Types = new[]
    {
        ("joining_rules", "who may join"),
        ("war_declaration_rules", "who may declare war"),
        ("call_to_war_rules", "who may call to war"),
        ("change_leader_rules", "who may take the lead"),
        ("dismissal_rules", "when members are dismissed"),
        ("member_rules", "governments in exile"),
        ("peace_conference_rules", "peace conferences"),
        ("contribution_rule", "manpower contribution"),
    };

    public override string PictureKey => "icon";   // rules have none

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("type", "Type", ScriptFieldKind.Text),
    };

    public override IReadOnlyList<string> Sections { get; } = new[]
    {
        "visible", "available", "can_remove", "trigger", "modifier", "ai_will_do",
    };

    public FactionRule Copy() => CopyTo(new FactionRule());
}

// What the parts of the Factions page are.
public enum FactionPart { Faction, Goal, RuleGroup, Rule }

public static class ProjectFactions
{
    public static IEnumerable<FactionRule> Rules(ModProject project) => project.FactionRuleGroups.SelectMany(g => g.Rules);

    // every faction item, each with what it is
    public static IEnumerable<(FactionPart Part, ScriptItem Item)> Items(ModProject project) =>
        project.Factions.Select(f => (FactionPart.Faction, (ScriptItem)f))
            .Concat(project.FactionGoals.Select(g => (FactionPart.Goal, (ScriptItem)g)))
            .Concat(project.FactionRuleGroups.SelectMany(g => g.Rules.Select(r => (FactionPart.Rule, (ScriptItem)r)).Prepend((FactionPart.RuleGroup, g))));

    public static HealthTarget TargetOf(FactionPart part, string id) => new(HealthArea.Faction, FactionPart: part, FactionId: id);

    public static HealthTarget TargetOf(Faction faction) => TargetOf(FactionPart.Faction, faction.Id);

    public static FactionPart PartOf(ScriptItem item) => item switch
    {
        Faction => FactionPart.Faction,
        FactionGoal => FactionPart.Goal,
        FactionRuleGroup => FactionPart.RuleGroup,
        _ => FactionPart.Rule,
    };

    public static ScriptFieldKind KindOf(FactionPart part) => part switch
    {
        FactionPart.Faction => ScriptFieldKind.FactionTemplate,
        FactionPart.Goal => ScriptFieldKind.FactionGoal,
        FactionPart.Rule => ScriptFieldKind.FactionRule,
        _ => ScriptFieldKind.Text,
    };

    // a text key the item's own script names, e.g. name = my_key
    public static string? KeyIn(ScriptItem item, string key) =>
        item.Body.Entries.FirstOrDefault(e => e.Key == key && e.Operator == PdxOperator.Equal && e.Value is PdxScalar { Text.Length: > 0 })?.Value is PdxScalar s
            ? s.Text : null;

    // whether an id of that part is already the project's or the game's; templates, goals, groups and rules each have their own ids
    public static bool IsTaken(ModProject project, FactionPart part, string id, ScriptItem? except = null)
    {
        var game = GameFactions.For(project.GameInstallFolder);
        return part switch
        {
            FactionPart.Faction => project.Factions.Any(f => f != except && f.Id == id) || game.Templates.ContainsKey(id),
            FactionPart.Goal => project.FactionGoals.Any(g => g != except && g.Id == id) || game.Goals.ContainsKey(id),
            FactionPart.RuleGroup => project.FactionRuleGroups.Any(g => g != except && g.Id == id) || game.RuleGroups.ContainsKey(id),
            _ => Rules(project).Any(r => r != except && r.Id == id) || game.Rules.ContainsKey(id),
        };
    }

    public static string FreeId(ModProject project, FactionPart part, string id, ICollection<string>? alsoTaken = null)
    {
        bool Taken(string x) => IsTaken(project, part, x) || alsoTaken?.Contains(x) == true;
        if (!Taken(id))
            return id;
        int n = 2;
        while (Taken($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    // the faction id from a name: faction_template_<slug>; the game's own start the same way
    public static string SuggestId(ModProject project, FactionPart part, string tag, string name)
    {
        var slug = NationalSpirit.SuggestId(tag, name);
        var id = part switch
        {
            FactionPart.Faction => "faction_template_" + slug,
            FactionPart.Goal => "faction_goal_" + slug,
            FactionPart.RuleGroup => "rule_group_" + slug,
            _ => slug,
        };
        return FreeId(project, part, id);
    }

    public static Faction Create(ModProject project, string tag, string name)
    {
        var faction = new Faction { Id = SuggestId(project, FactionPart.Faction, tag, name), Name = name, LeaderTag = tag, AtStart = tag.Length > 0 };
        faction.Body.Add("icon", "GFX_faction_logo_generic");
        return faction;
    }

    public static FactionGoal CreateGoal(ModProject project, string name, bool manifest)
    {
        var goal = new FactionGoal { Id = SuggestId(project, FactionPart.Goal, "", name), Name = name };
        if (manifest)
            goal.Body.Add("is_manifest", "yes");
        else
            goal.Body.Add("category", FactionGoal.ShortTerm);
        goal.Body.AddBlock("completed");
        goal.Body.AddBlock("ai_will_do").Add("base", "10");
        return goal;
    }

    public static FactionRule CreateRule(ModProject project, string name, string type)
    {
        var rule = new FactionRule { Id = SuggestId(project, FactionPart.Rule, "", name), Name = name };
        rule.Body.Add("type", type);
        rule.Body.AddBlock("trigger");
        rule.Body.AddBlock("ai_will_do").Add("base", "1");
        return rule;
    }

    // ---------------- Starting memberships ----------------

    // the factions the project starts the game with, by leader; only the first of a leader's counts
    public static List<Faction> Starting(ModProject project) => project.Factions
        .Where(f => f.AtStart && f.LeaderTag.Length > 0)
        .GroupBy(f => f.LeaderTag, StringComparer.Ordinal).Select(g => g.First()).ToList();

    // the members a starting faction adds, in order, without the leader and repeats
    public static List<string> JoiningMembers(Faction faction) =>
        faction.Members.Where(m => m.Length > 0 && m != faction.LeaderTag).Distinct(StringComparer.Ordinal).ToList();

    // ---------------- Edits ----------------

    // a list of a faction's (members, goals, rules) set to new contents
    public static IEditCommand SetList(Faction faction, List<string> list, IEnumerable<string> contents, string what) =>
        new ListContentsCommand<string>($"Set {what} of {faction.Id}", list, contents.ToList());

    // the commands that make the factions' lists follow a rename of a goal or rule
    public static IEnumerable<IEditCommand> RenameCommands(ModProject project, ScriptFieldKind kind, string from, string to)
    {
        foreach (var faction in project.Factions)
        {
            var list = kind switch { ScriptFieldKind.FactionGoal => faction.Goals, ScriptFieldKind.FactionRule => faction.Rules, _ => null };
            if (list?.Contains(from) == true)
                yield return new ListContentsCommand<string>($"Rename {from} to {to} in {faction.Id}", list, list.Select(x => x == from ? to : x).ToList());
        }
    }

    // makes every faction that names a country's tag name another one
    public static IEnumerable<IEditCommand> RetagCommands(ModProject project, string from, string to)
    {
        foreach (var faction in project.Factions)
        {
            if (faction.LeaderTag == from)
                yield return new PropertyChangeCommand<string>($"Retag {faction.Id}", () => faction.LeaderTag, x => faction.LeaderTag = x, to);
            if (faction.Members.Contains(from))
                yield return new ListContentsCommand<string>($"Retag {faction.Id}", faction.Members, faction.Members.Select(m => m == from ? to : m).ToList());
        }
    }

    // a copy with ids of its own; it does not start the game, as a leader can have one faction
    public static Faction Duplicate(ModProject project, Faction source)
    {
        var copy = source.Copy();
        copy.Id = FreeId(project, FactionPart.Faction, source.Id + "_copy");
        copy.AtStart = false;
        if (KeyIn(copy, "name") != null)
            copy.Body = ScriptRows.Remove(copy.Body, copy.Body.Entries.FindIndex(e => e.Key == "name")) ?? new PdxBlock();
        return copy;
    }
}
