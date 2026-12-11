using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks technologies; ScriptHealth checks their script.
internal static class TechnologyHealth
{
    // numbers of a technology that are not modifiers
    private static readonly HashSet<string> Numbers = new(StringComparer.Ordinal) { "xp_boost_cost", "xp_research_bonus", "sub_tech_index", "research_cost", "start_year" };

    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        CheckStarting(project, issues);
        if (project.Technologies.Count == 0)
            return;

        var install = project.GameInstallFolder;
        var game = GameTechnologies.For(project);
        var forces = GameForces.For(project);
        var sprites = GameSprites.All(install);
        var hasModifiers = GameSpirits.HasModifierList(install);
        var categories = GameScriptLists.For(install).TechCategories.Concat(string.IsNullOrWhiteSpace(project.ImportFromFolder)
            ? Array.Empty<string>() : GameScriptLists.For(project.ImportFromFolder).TechCategories).ToHashSet(StringComparer.Ordinal);
        var index = BaseGameIndex.For(project);
        var buildings = index.StateBuildingTypes.Concat(index.ProvinceBuildingTypes).ToHashSet(StringComparer.Ordinal);
        var effective = new Dictionary<string, Technology>(StringComparer.Ordinal);
        foreach (var t in ProjectTechnologies.Effective(project))
            effective.TryAdd(t.Id, t);

        foreach (var tech in project.Technologies)
        {
            void Add(HealthSeverity severity, string message) => issues.Add(new HealthIssue(severity, message, tech.Target));
            void Warn(string message) => Add(HealthSeverity.Warning, message);

            if (TechnologyExporter.Problem(project, tech) is { } problem)
                Add(HealthSeverity.Error, problem);

            if (game.IsKnown)
            {
                void Known(IEnumerable<string> ids, string what)
                {
                    foreach (var id in ids.Where(id => !effective.ContainsKey(id)))
                        Warn($"{tech.Id} {what} {id}, a technology neither the project nor the game has.");
                }
                Known(tech.Paths.Select(p => p.Id), "leads to");
                Known(tech.Requires, "requires");
                Known(tech.Exclusives, "excludes");
            }
            foreach (var id in tech.Exclusives)
                if (effective.TryGetValue(id, out var other) && id != tech.Id && !other.Exclusives.Contains(tech.Id))
                    Warn($"{tech.Id} excludes {id}, but {id} doesn't exclude {tech.Id}, so it depends on which is researched first.");
            if (tech.Paths.Any(p => p.Id == tech.Id) || tech.Requires.Contains(tech.Id) || tech.Exclusives.Contains(tech.Id))
                Add(HealthSeverity.Error, $"{tech.Id} leads to, requires or excludes itself.");
            foreach (var path in tech.Paths.Where(p => p.Value.Length > 0 && !ScriptIsNumber(p.Value)))
                Warn($"The cost factor of the path from {tech.Id} to {path.Id} is not a number.");

            void Unknown(IEnumerable<string> ids, string what, Func<string, bool> known, bool canTell)
            {
                if (canTell && !tech.IsGame)
                    foreach (var id in ids.Where(id => !known(id)))
                        Warn($"{tech.Id} unlocks the {what} {id}, which neither the game nor the imported mod has.");
            }
            Unknown(tech.Equipment, "equipment", forces.IsEquipment, forces.HasEquipment);
            Unknown(tech.Modules, "module", forces.ModuleIds.Contains, forces.ModuleIds.Any());
            Unknown(tech.Units, "unit", forces.Units.ContainsKey, forces.Units.Count > 0);
            Unknown(tech.Buildings.Select(b => b.Id), "building", buildings.Contains, buildings.Count > 0);

            if (tech.IsGame)
                continue;

            if (tech.Name.Length == 0 && !tech.UnlocksEquipment)
                Warn($"The technology {tech.Id} has no name, so the game shows its id.");
            foreach (var field in tech.Fields)
                if (ItemScript.GetField(tech, field.Key) is { Length: > 0 } value && Focuses.ScriptFieldRules.Problem(field, value) is { } wrong)
                    Warn($"{field.Key} of {tech.Id}: {wrong}.");
            if (ItemScript.GetField(tech, "research_cost").Length == 0)
                Warn($"{tech.Id} has no research cost.");
            if (ItemScript.GetField(tech, "start_year").Length == 0)
                Warn($"{tech.Id} has no year.");
            if (ItemExport.ImageProblem(tech) is { } image)
                Warn(image);
            else if (tech.Image.Length == 0 && ItemScript.GetField(tech, "icon") is { Length: > 0 } icon && sprites.Count > 0 && !sprites.ContainsKey(icon))
                Warn($"The picture {icon} of {tech.Id} is not one of the game's pictures.");

            if (tech.Places.Count == 0)
                Warn($"{tech.Id} is in no folder of the research screen, so it can't be researched there.");
            foreach (var twice in tech.Places.GroupBy(p => p.Folder).Where(g => g.Count() > 1))
                Warn($"{tech.Id} is in the folder {twice.Key} more than once.");
            foreach (var place in tech.Places.Where(p => game.Tabs.Count > 0 && game.Tabs.All(t => t.Id != p.Folder)))
                Warn($"{tech.Id} is in the folder '{place.Folder}', which the research screen doesn't have.");
            if (categories.Count > 0)
                foreach (var id in tech.Categories.Where(c => !categories.Contains(c)))
                    Warn($"{tech.Id} is in the category {id}, which neither the game nor the imported mod has.");

            if (hasModifiers)
                foreach (var e in tech.Body.Entries)
                    if (e is { Key: { } key, Value: PdxScalar s } && s.TryGetDouble(out _) && !Numbers.Contains(key) && !ProjectLaws.IsKnownModifier(project, key))
                        Warn($"The modifier {key} of {tech.Id} is not in the game's modifier list; check the spelling.");
        }

        CheckLoops(project, effective, issues);
        CheckPlaces(project, issues);
    }

    private static bool ScriptIsNumber(string value) => new PdxScalar(value).TryGetDouble(out _);

    private static void CheckStarting(ModProject project, List<HealthIssue> issues)
    {
        if (project.Countries.All(c => c.StartingTechnologies.Count == 0) || GameTechnologies.For(project) is not { IsKnown: true } game)
            return;
        var own = project.Technologies.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var country in project.Countries)
            foreach (var id in country.StartingTechnologies.Distinct().Where(id => GameLists.IsScriptId(id) && !own.Contains(id) && !game.All.ContainsKey(id)))
                issues.Add(new HealthIssue(HealthSeverity.Warning, $"{country.Tag} starts with the technology {id}, which neither the project nor the game has.",
                    new HealthTarget(HealthArea.Country, country.Tag)));
    }

    // technologies that can only be reached through one another
    private static void CheckLoops(ModProject project, Dictionary<string, Technology> all, List<HealthIssue> issues)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in project.Technologies)
        {
            if (reported.Contains(start.Id))
                continue;
            var from = new Dictionary<string, string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            queue.Enqueue(start.Id);
            while (queue.TryDequeue(out var id) && !from.ContainsKey(start.Id))
                if (all.TryGetValue(id, out var tech))
                    foreach (var next in tech.Paths.Select(p => p.Id).Where(n => n != id && from.TryAdd(n, id)))
                        queue.Enqueue(next);
            if (!from.ContainsKey(start.Id))
                continue;

            var loop = new List<string> { start.Id };
            for (var id = from[start.Id]; id != start.Id; id = from[id])
                loop.Insert(1, id);
            reported.UnionWith(loop);
            // the game has circles that something outside leads into
            if (all.Values.Any(t => !loop.Contains(t.Id) && t.Paths.Any(p => loop.Contains(p.Id))))
                continue;
            issues.Add(new HealthIssue(HealthSeverity.Error, $"The paths between {string.Join(", ", loop)} go round in a circle that nothing else leads into, so none of them can be researched.", start.Target));
        }
    }

    private static void CheckPlaces(ModProject project, List<HealthIssue> issues)
    {
        foreach (var folder in project.Technologies.SelectMany(t => t.Places).Select(p => p.Folder).Distinct().ToList())
        {
            var layout = TechLayout.For(project, folder);
            // the game puts some technologies on others on purpose: only one of them ever shows
            foreach (var node in layout.Nodes.Where(n => n is { IsProject: true, Tech.IsGame: false }))
            {
                if (layout.Nodes.FirstOrDefault(n => n != node && Math.Abs(n.X - node.X) < 30 && Math.Abs(n.Y - node.Y) < 30
                        && !(n is { IsProject: true, Tech.IsGame: false } && string.CompareOrdinal(n.Tech.Id, node.Tech.Id) < 0)) is { } other
                    && ItemScript.GetField(node.Tech, "sub_tech_index").Length == 0)
                    issues.Add(new HealthIssue(HealthSeverity.Warning, $"{node.Tech.Id} is drawn over {other.Tech.Id} in {GameTechnologies.For(project).TabName(folder)}.", node.Tech.Target));
            }
        }
    }
}
