using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Reads a mod's own factions: its common/factions templates, goals, rules and rule groups, and the
// factions its countries' history makes with create_faction_from_template. Runs after the countries
// are imported, and takes those lines out of their history script.
public static class FactionImporter
{
    public static void Import(string folder, ModProject project, List<string> warnings)
    {
        var root = Path.Combine(folder, "common", "factions");
        if (!Directory.Exists(root))
            return;

        var game = GameFactions.For(project.GameInstallFolder);
        var sprites = new Lazy<IReadOnlyDictionary<string, string>>(() => GameSprites.ReadFresh(folder));

        foreach (var (id, block) in Read(folder, "templates", warnings))
        {
            if (game.Templates.ContainsKey(id))
                warnings.Add($"common/factions/templates: {id} changes a faction of the game's, which can't be edited yet; it was not imported.");
            else if (project.Factions.All(f => f.Id != id))
                project.Factions.Add(ReadFaction(id, block, folder, sprites));
        }

        foreach (var (id, block) in Read(folder, "goals", warnings))
        {
            if (game.Goals.ContainsKey(id))
                warnings.Add($"common/factions/goals: {id} changes a faction goal of the game's, which can't be edited yet; it was not imported.");
            else if (project.FactionGoals.All(g => g.Id != id))
                project.FactionGoals.Add(new FactionGoal { Id = id, Body = block });
        }

        var rules = new Dictionary<string, FactionRule>(StringComparer.Ordinal);
        foreach (var (id, block) in Read(folder, "rules", warnings))
        {
            if (game.Rules.ContainsKey(id))
                warnings.Add($"common/factions/rules: {id} changes a faction rule of the game's, which can't be edited yet; it was not imported.");
            else if (!ProjectFactions.Rules(project).Any(r => r.Id == id))
                rules.TryAdd(id, new FactionRule { Id = id, Body = block });
        }

        foreach (var (id, block) in Read(folder, "rules/groups", warnings))
        {
            if (game.RuleGroups.ContainsKey(id))
            {
                warnings.Add($"common/factions/rules/groups: {id} changes a rule group of the game's, which can't be edited yet; it was not imported.");
                continue;
            }
            if (project.FactionRuleGroups.Any(g => g.Id == id))
                continue;
            var group = new FactionRuleGroup { Id = id };
            // rules listed by id move into the group; one written inside the group stays in its script
            var listed = block.GetBlock("rules");
            if (listed != null && listed.Entries.All(e => e.IsBare && e.Value is PdxScalar))
            {
                foreach (var ruleId in listed.BareScalars())
                    if (rules.Remove(ruleId, out var rule))
                        group.Rules.Add(rule);
                    else
                        warnings.Add($"common/factions/rules/groups: {id} lists the rule {ruleId}, which is not the mod's own; it was left out.");
                block.Entries.Remove(block.Find("rules")!);
            }
            group.Body = block;
            project.FactionRuleGroups.Add(group);
        }

        // rules in no group of the mod's: the game's templates can still name them
        if (rules.Count > 0)
        {
            var group = new FactionRuleGroup { Id = ProjectFactions.FreeId(project, FactionPart.RuleGroup, $"rule_group_{project.ModId}_imported"), Name = "Imported rules" };
            group.Rules.AddRange(rules.Values);
            project.FactionRuleGroups.Add(group);
            warnings.Add($"{rules.Count} faction rules were in no rule group of the mod's, so they were put in {group.Id}; move them to a group of their own.");
        }

        ReadStarting(project);
    }

    private static Faction ReadFaction(string id, PdxBlock block, string folder, Lazy<IReadOnlyDictionary<string, string>> sprites)
    {
        var faction = new Faction { Id = id };
        foreach (var (key, list) in new[] { ("goals", faction.Goals), ("default_rules", faction.Rules) })
        {
            // a goal or rule written inside the template stays in its script
            if (block.Find(key) is { Value: PdxBlock ids } entry && ids.Entries.All(e => e.IsBare && e.Value is PdxScalar))
            {
                list.AddRange(ids.BareScalars());
                block.Entries.Remove(entry);
            }
        }
        faction.Body = block;
        ReadImage(faction, folder, sprites);
        return faction;
    }

    // a logo of the mod's own is no sprite of the game
    private static void ReadImage(Faction faction, string folder, Lazy<IReadOnlyDictionary<string, string>> sprites)
    {
        if (!sprites.Value.TryGetValue(ItemScript.GetField(faction, "icon"), out var texture))
            return;
        var file = Path.GetFullPath(Path.Combine(folder, texture.Replace('\\', '/').Replace("//", "/")));
        if (!File.Exists(file) || !SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
            return;
        faction.Image = file;
        faction.Body.Entries.RemoveAll(e => e.Key == "icon" && e.Value is PdxScalar);
    }

    private static IEnumerable<(string Id, PdxBlock Block)> Read(string folder, string relative, List<string> warnings)
    {
        var dir = Path.Combine(folder, "common", "factions", relative);
        if (!Directory.Exists(dir))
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
                warnings.Add($"common/factions/{relative}/{Path.GetFileName(file)}: {ex.Message}");
                continue;
            }
            foreach (var entry in root.Entries.Where(e => GameLists.IsScriptId(e.Key) && e.Value is PdxBlock))
                yield return (entry.Key!, (PdxBlock)entry.Value);
        }
    }

    // create_faction_from_template = <a faction of the mod's> and add_to_faction lines at the top of an
    // imported country's history make it start the game; they move from the script to the faction
    private static void ReadStarting(ModProject project)
    {
        foreach (var country in project.Countries.Where(c => c.HistoryScript.Contains("create_faction_from_template", StringComparison.Ordinal)))
        {
            if (!PdxParser.TryParse(country.HistoryScript, out var root, out _))
                continue;
            var create = root.Entries.FirstOrDefault(e => e is { Key: "create_faction_from_template", Operator: PdxOperator.Equal, Value: PdxScalar });
            if (create is null || project.Factions.FirstOrDefault(f => f.Id == ((PdxScalar)create.Value).Text) is not { AtStart: false } faction
                || project.Factions.Any(f => f.AtStart && f.LeaderTag == country.Tag))
                continue;

            var adds = root.Entries.Where(e => e is { Key: "add_to_faction", Operator: PdxOperator.Equal, Value: PdxScalar s } && CountryTagRules.Validate(s.Text) is null).ToList();
            faction.LeaderTag = country.Tag;
            faction.AtStart = true;
            faction.Members.Clear();
            faction.Members.AddRange(adds.Select(e => ((PdxScalar)e.Value).Text).Where(t => t != country.Tag).Distinct(StringComparer.Ordinal));

            root.Entries.Remove(create);
            foreach (var add in adds)
                root.Entries.Remove(add);
            country.HistoryScript = root.Entries.Count == 0 && root.DanglingComments.Count == 0 ? "" : PdxWriter.Write(root).TrimEnd();
        }
    }
}
