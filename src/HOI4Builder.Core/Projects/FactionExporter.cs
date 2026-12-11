using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Writes the project's factions (the layout of the game's common/factions, 1.20):
//   common/factions/templates/<mod>_factions.txt             <template> = { name icon manifest goals default_rules ... }
//   common/factions/goals/<mod>_faction_goals.txt            <goal> = { name description category ... }
//   common/factions/rules/<mod>_faction_rules.txt            <rule> = { type trigger modifier ... }
//   common/factions/rules/groups/<mod>_faction_rule_groups.txt  <group> = { default_rule rules = { ... } }
//   localisation/english/<mod>_factions_l_english.yml        names and descriptions
//   interface/<mod>_factions.gfx                             logos chosen on this computer
// A faction the game starts with is made in its leader's history file (CountryExporter), which
// is only written for the mod's own countries.
public static class FactionExporter
{
    public static string TemplatesPath(ModProject project) => $"common/factions/templates/{project.ModId}_factions.txt";
    public static string GoalsPath(ModProject project) => $"common/factions/goals/{project.ModId}_faction_goals.txt";
    public static string RulesPath(ModProject project) => $"common/factions/rules/{project.ModId}_faction_rules.txt";
    public static string GroupsPath(ModProject project) => $"common/factions/rules/groups/{project.ModId}_faction_rule_groups.txt";
    public static string LocalisationPath(ModProject project) => LocalisationText.PathFor(project, "factions");
    public static string GfxPath(ModProject project) => $"interface/{project.ModId}_factions.gfx";

    public static IEnumerable<string> PossibleFiles(ModProject project) => new[]
    {
        TemplatesPath(project), GoalsPath(project), RulesPath(project), GroupsPath(project), LocalisationPath(project), GfxPath(project),
    };

    private static string What(FactionPart part) => part switch
    {
        FactionPart.Faction => "faction",
        FactionPart.Goal => "faction goal",
        FactionPart.RuleGroup => "rule group",
        _ => "faction rule",
    };

    // why an item is not exported, or null
    public static string? Problem(ModProject project, FactionPart part, ScriptItem item)
    {
        var what = What(part);
        if (!GameLists.IsScriptId(item.Id))
            return $"The {what} id '{item.Id}' should use only letters, digits, underscores, dots and dashes; it is not exported.";
        var game = GameFactions.For(project.GameInstallFolder);
        var gameHas = part switch
        {
            FactionPart.Faction => game.Templates.ContainsKey(item.Id),
            FactionPart.Goal => game.Goals.ContainsKey(item.Id),
            FactionPart.RuleGroup => game.RuleGroups.ContainsKey(item.Id),
            _ => game.Rules.ContainsKey(item.Id),
        };
        if (gameHas)
            return $"The game already has a {what} {item.Id}, so this one is not exported. Give it another id.";
        var first = ProjectFactions.Items(project).First(x => x.Part == part && x.Item.Id == item.Id).Item;
        return first != item ? $"The {what} id {item.Id} is used more than once; only the first is exported." : null;
    }

    private static List<T> Exportable<T>(ModProject project, FactionPart part, IEnumerable<T> items) where T : ScriptItem =>
        items.Where(i => Problem(project, part, i) is null).ToList();

    private static List<Faction> Factions(ModProject project) => Exportable(project, FactionPart.Faction, project.Factions);
    private static List<FactionGoal> Goals(ModProject project) => Exportable(project, FactionPart.Goal, project.FactionGoals);
    private static List<FactionRuleGroup> Groups(ModProject project) => Exportable(project, FactionPart.RuleGroup, project.FactionRuleGroups);
    private static List<FactionRule> Rules(ModProject project) => Exportable(project, FactionPart.Rule, ProjectFactions.Rules(project));

    private static IEnumerable<Faction> WithImage(ModProject project) => Factions(project).Where(ItemExport.HasImage);

    public static TextGroup Texts(ModProject project) => new("factions", false,
        Factions(project).SelectMany(ModTexts.Of)
            .Concat(Goals(project).SelectMany(ModTexts.Of))
            .Concat(Groups(project).SelectMany(ModTexts.Of))
            .Concat(Rules(project).SelectMany(ModTexts.Of))
            .DistinctBy(t => t.Key).ToList());

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, IReadOnlySet<string> existingTags, List<string> warnings)
    {
        warnings.AddRange(ProjectFactions.Items(project).Select(x => Problem(project, x.Part, x.Item)).OfType<string>());

        var files = new List<ExportFile>();
        var factions = Factions(project);
        warnings.AddRange(factions.Select(ItemExport.ImageProblem).OfType<string>());
        warnings.AddRange(StartingWarnings(project, existingTags));

        void Add(string path, IEnumerable<(string Id, PdxBlock Block)> items)
        {
            var root = new PdxBlock();
            foreach (var (id, block) in items)
                root.Entries.Add(new PdxEntry(id, block));
            if (root.Entries.Count > 0)
                files.Add(new ExportFile(path, ItemExport.Document(root), false));
        }

        Add(TemplatesPath(project), factions.Select(f => (f.Id, Build(f))));
        Add(GoalsPath(project), Goals(project).Select(g => (g.Id, Build(g))));
        Add(RulesPath(project), Rules(project).Select(r => (r.Id, Build(r))));
        var rules = Rules(project).ToHashSet();
        Add(GroupsPath(project), Groups(project).Select(g => (g.Id, Build(g, rules))));

        if (LocalisationText.English(Texts(project).Texts) is { } localisation)
            files.Add(new ExportFile(LocalisationPath(project), localisation, true));

        if (Gfx(WithImage(project).Select(f => (Sprite(f), ImageTarget(project, f)))) is { } gfx)
            files.Add(new ExportFile(GfxPath(project), gfx, false));
        return files;
    }

    public static IEnumerable<ExportCopy> PictureCopies(ModProject project) =>
        WithImage(project).Select(f => new ExportCopy(f.Image, ImageTarget(project, f))).ToList();

    // why a faction that should start the game won't, or nothing
    private static IEnumerable<string> StartingWarnings(ModProject project, IReadOnlySet<string> existingTags)
    {
        var own = CountryExporter.OwnCountries(project, existingTags).Select(c => c.Tag).ToHashSet(StringComparer.Ordinal);
        foreach (var faction in Factions(project).Where(f => f.AtStart))
        {
            if (faction.LeaderTag.Length == 0)
                yield return $"The faction {faction.Id} should start the game but has no leader, so nothing makes it.";
            else if (existingTags.Contains(faction.LeaderTag))
                yield return $"The faction {faction.Id} is not made at the start: its leader {faction.LeaderTag} is a base-game country, whose history file the mod doesn't replace. Make it from a focus, decision or event instead.";
            else if (!own.Contains(faction.LeaderTag))
                yield return $"The faction {faction.Id} is not made at the start: the project has no country {faction.LeaderTag}.";
        }
        foreach (var group in Factions(project).Where(f => f.AtStart && f.LeaderTag.Length > 0).GroupBy(f => f.LeaderTag).Where(g => g.Count() > 1))
            yield return $"{group.Key} should start the game leading {group.Count()} factions, but a country can be in one only; it leads {group.First().Id}.";
    }

    // the lines that start a faction in its leader's history file, or null
    public static string? HistoryLines(ModProject project, string tag)
    {
        var faction = ProjectFactions.Starting(project).FirstOrDefault(f => f.LeaderTag == tag);
        if (faction is null || Problem(project, FactionPart.Faction, faction) != null)
            return null;
        var root = new PdxBlock();
        root.Add("create_faction_from_template", faction.Id);
        // the game's own history adds the leader too
        foreach (var member in ProjectFactions.JoiningMembers(faction).Prepend(tag))
            root.Add("add_to_faction", member);
        return PdxWriter.Write(root);
    }

    // as export writes it; also shown on the page
    public static string Preview(Faction faction) => ItemExport.Single(faction.Id, Build(faction));
    public static string Preview(FactionGoal goal) => ItemExport.Single(goal.Id, Build(goal));
    public static string Preview(FactionRule rule) => ItemExport.Single(rule.Id, Build(rule));
    public static string Preview(FactionRuleGroup group) => ItemExport.Single(group.Id, Build(group, null));

    private static PdxBlock Build(Faction faction)
    {
        var block = new PdxBlock();
        if (ProjectFactions.KeyIn(faction, "name") is null)
            block.Add("name", faction.NameKey);
        ItemExport.AddBody(block, faction, Sprite(faction));
        AddList(block, "goals", faction.Goals);
        AddList(block, "default_rules", faction.Rules);
        return block;
    }

    private static PdxBlock Build(FactionGoal goal)
    {
        var block = new PdxBlock();
        if (ProjectFactions.KeyIn(goal, "name") is null)
            block.Add("name", goal.NameKey);
        if (ProjectFactions.KeyIn(goal, "description") is null)
            block.Add("description", goal.DescriptionKey);
        ItemExport.AddBody(block, goal, "");
        return block;
    }

    private static PdxBlock Build(FactionRule rule)
    {
        var block = new PdxBlock();
        ItemExport.AddBody(block, rule, "");
        return block;
    }

    // only: the rules that are exported, or null for all
    private static PdxBlock Build(FactionRuleGroup group, IReadOnlySet<FactionRule>? only)
    {
        var block = new PdxBlock();
        ItemExport.AddBody(block, group, "");
        AddList(block, "rules", group.Rules.Where(r => only?.Contains(r) != false).Select(r => r.Id).ToList());
        return block;
    }

    private static void AddList(PdxBlock block, string key, IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0)
            return;
        var list = block.AddBlock(key);
        foreach (var id in ids.Where(i => i.Length > 0).Distinct(StringComparer.Ordinal))
            list.AddBare(id);
    }

    public static string Sprite(Faction faction) => "GFX_faction_logo_" + faction.Id;

    private static string ImageTarget(ModProject project, Faction faction) =>
        $"gfx/interface/factions/{project.ModId}/{faction.Id}{Path.GetExtension(faction.Image).ToLowerInvariant()}";

    // the game's logos have two frames side by side, like its own: noOfFrames = 2
    private static string? Gfx(IEnumerable<(string Sprite, string Texture)> sprites)
    {
        var root = new PdxBlock();
        var types = root.AddBlock("spriteTypes");
        foreach (var (sprite, texture) in sprites)
            types.AddBlock("spriteType").Add("name", sprite, quoted: true).Add("texturefile", texture, quoted: true).Add("noOfFrames", "2");
        return types.Entries.Count == 0 ? null : ItemExport.Document(root);
    }
}
