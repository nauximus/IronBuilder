using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks factions, their goals and rules; ScriptHealth checks their script and what it refers to.
// Runs after every edit, so it only reads lists that are kept once read.
internal static class FactionHealth
{
    private static readonly IReadOnlyDictionary<string, string> NoSprites = new Dictionary<string, string>();

    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        if (project.Factions.Count == 0 && project.FactionGoals.Count == 0 && project.FactionRuleGroups.Count == 0)
            return;

        var install = project.GameInstallFolder;
        var game = GameFactions.For(install);
        var haveGame = game.Templates.Count > 0;
        var index = new Lazy<BaseGameIndex>(() => BaseGameIndex.For(project));

        foreach (var (part, item) in ProjectFactions.Items(project))
            if (FactionExporter.Problem(project, part, item) is { } problem)
                issues.Add(new HealthIssue(HealthSeverity.Error, problem, ProjectFactions.TargetOf(part, item.Id)));

        var goals = project.FactionGoals.ToDictionary(g => g.Id, g => g.IsManifest, StringComparer.Ordinal);
        var rules = ProjectFactions.Rules(project).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        bool? IsManifest(string id) => goals.TryGetValue(id, out var m) ? m : game.Goals.TryGetValue(id, out var g) ? g.IsManifest : null;

        string? Unknown(string tag)
        {
            if (project.FindCountry(tag) != null)
                return null;
            if (CountryTagRules.Validate(tag) is { } problem)
                return problem;
            return index.Value.Tags.Count == 0 || index.Value.Tags.Contains(tag) ? null : $"{tag} is neither the project's nor the game's";
        }

        var sprites = GameSprites.All(install);
        var hasModifiers = GameSpirits.HasModifierList(install);
        var startingIn = new Dictionary<string, Faction>(StringComparer.Ordinal);

        foreach (var faction in project.Factions)
        {
            var target = ProjectFactions.TargetOf(faction);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warn(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            DecisionEventHealth.CheckItem(faction, target, "faction", faction.Id, sprites, issues, "");
            if (faction.Image.Length == 0 && ItemScript.GetField(faction, "icon").Length == 0)
                Warn($"The faction {faction.Id} has no logo.");

            if (faction.LeaderTag.Length == 0)
            {
                if (faction.AtStart)
                    Error($"The faction {faction.Id} should start the game but has no leader.");
            }
            else if (Unknown(faction.LeaderTag) is { } why)
                Warn($"The leader of {faction.Id}: {why}.");

            foreach (var member in faction.Members.Where(m => m.Length > 0).Distinct())
                if (Unknown(member) is { } why)
                    Warn($"A member of {faction.Id}: {why}.");
            if (faction.Members.Contains(faction.LeaderTag))
                Warn($"{faction.LeaderTag} leads {faction.Id} and is also listed as a member.");
            foreach (var twice in faction.Members.GroupBy(m => m).Where(g => g.Count() > 1))
                Warn($"{twice.Key} is listed {twice.Count()} times as a member of {faction.Id}.");

            if (ItemScript.GetField(faction, "manifest") is { Length: > 0 } manifest && IsManifest(manifest) == false)
                Warn($"The manifest of {faction.Id} is {manifest}, which is a goal, not a manifest.");
            foreach (var goal in faction.Goals)
            {
                var manifestGoal = IsManifest(goal);
                if (manifestGoal is null && haveGame)
                    Warn($"{faction.Id} starts with the goal {goal}, which neither the project nor the game defines.");
                else if (manifestGoal == true)
                    Warn($"{faction.Id} lists the manifest {goal} as a goal; choose it as its manifest instead.");
            }
            foreach (var rule in faction.Rules.Where(r => !rules.Contains(r) && haveGame && !game.Rules.ContainsKey(r)))
                Warn($"{faction.Id} has the rule {rule}, which neither the project nor the game defines.");
            if (faction.Goals.Count > 0 && faction.Body.Find("goals") != null || faction.Rules.Count > 0 && faction.Body.Find("default_rules") != null)
                Warn($"The script of {faction.Id} also lists goals or rules; the game reads one list of each, so take them out of the script.");

            if (!faction.AtStart || faction.LeaderTag.Length == 0)
                continue;

            if (CountryExporter.IsExistingTag(project, faction.LeaderTag))
                Warn($"{faction.Id} can't be made at the start: {faction.LeaderTag} is a base-game country, whose history the mod doesn't replace. Make it from a focus, decision or event.");

            foreach (var tag in faction.Countries)
            {
                if (startingIn.TryGetValue(tag, out var other) && other != faction)
                    Error($"{tag} starts in both {other.Id} and {faction.Id}; a country can be in one faction only.");
                else
                    startingIn[tag] = faction;

                // the game's countries keep their own history, which makes the game's factions
                if (game.StartingOf(tag) is { } gameFaction && CountryExporter.IsExistingTag(project, gameFaction.Leader))
                    Warn($"{tag} already starts in the game's faction {gameFaction.Template} (led by {gameFaction.Leader}); a country can be in one faction only.");
            }

            CheckSubjects(project, faction, Warn);
        }

        foreach (var goal in project.FactionGoals)
        {
            var target = ProjectFactions.TargetOf(FactionPart.Goal, goal.Id);
            void Warn(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));
            DecisionEventHealth.CheckItem(goal, target, "faction goal", goal.Id, NoSprites, issues);

            var category = ItemScript.GetField(goal, "category");
            if (!goal.IsManifest && category.Length == 0)
                Warn($"The faction goal {goal.Id} has no term: short, medium or long.");
            else if (category.Length > 0 && !FactionGoal.Categories.Contains(category))
                Warn($"The term of {goal.Id} is {category}; the game knows {string.Join(", ", FactionGoal.Categories)}.");
            if (!goal.IsManifest && ItemScript.GetBlock(goal, "completed") is not { Entries.Count: > 0 })
                Warn($"The faction goal {goal.Id} has no completion requirements, so it is never completed.");
            if (goal.IsManifest && goal.Body.Find("ratio_progress") is null && goal.Body.Find("progress") is null)
                Warn($"The manifest {goal.Id} has no progress script (ratio_progress), so it never fills.");
            var group = ItemScript.GetField(goal, "group");
            if (group.Length > 0 && haveGame && !game.GoalGroups.Contains(group))
                Warn($"The group {group} of {goal.Id} is not one of the game's; it needs a sprite GFX_{group} and a text {group}_FACTION_GOAL_FILTER.");
        }

        foreach (var group in project.FactionRuleGroups)
        {
            var target = ProjectFactions.TargetOf(FactionPart.RuleGroup, group.Id);
            void Warn(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));
            DecisionEventHealth.CheckItem(group, target, "rule group", group.Id, NoSprites, issues);
            if (group.Rules.Count == 0)
                Warn($"The rule group {group.Id} has no rules.");
            if (ItemScript.GetField(group, "default_rule") is { Length: > 0 } fallback && group.Rules.All(r => r.Id != fallback))
                Warn($"The default rule of {group.Id} is {fallback}, which is not one of its rules.");

            foreach (var rule in group.Rules)
            {
                var ruleTarget = ProjectFactions.TargetOf(FactionPart.Rule, rule.Id);
                void WarnRule(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, ruleTarget));
                DecisionEventHealth.CheckItem(rule, ruleTarget, "faction rule", rule.Id, NoSprites, issues);
                if (ItemScript.GetField(rule, "type").Length == 0)
                    WarnRule($"The faction rule {rule.Id} has no type, so the game doesn't know when it applies.");

                var modifiers = ItemScript.GetBlock(rule, "modifier")?.Entries.Where(e => e is { Key: not null, Value: PdxScalar }).Select(e => e.Key!).ToList() ?? new();
                if (hasModifiers)
                    foreach (var key in modifiers.Where(k => !ProjectLaws.IsKnownModifier(project, k)).Distinct())
                        WarnRule($"The modifier {key} of {rule.Id} is not in the game's modifier list; check the spelling.");
                foreach (var twice in modifiers.GroupBy(k => k).Where(g => g.Count() > 1 && g.Key != "custom_modifier_tooltip"))
                    WarnRule($"{rule.Id} sets the modifier {twice.Key} {twice.Count()} times.");
            }
        }
    }

    // A subject goes where its overlord goes: in the game a subject whose overlord is outside the faction can't be in it.
    private static void CheckSubjects(ModProject project, Faction faction, Action<string> warn)
    {
        var members = faction.Countries.ToHashSet(StringComparer.Ordinal);
        foreach (var overlord in project.Countries)
            foreach (var subject in overlord.Subjects.Where(s => members.Contains(s.TargetTag) && !members.Contains(overlord.Tag)))
                warn($"{subject.TargetTag} is a subject of {overlord.Tag}, which is not in {faction.Id}; subjects follow their overlord's faction.");
    }
}
