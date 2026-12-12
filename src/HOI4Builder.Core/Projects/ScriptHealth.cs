using System.Globalization;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks the script of focuses, decisions and events: text that does not parse, values
// of the wrong kind, and spirits, focuses, countries, states, events and decisions that nothing
// defines. It reads the whole script, not only what the editor shows as rows.
internal static class ScriptHealth
{
    private static readonly Regex Tag = new("^[A-Z][A-Z0-9]{2}$", RegexOptions.Compiled);
    private static readonly Regex DynamicTag = new("^D[0-9]{2}$", RegexOptions.Compiled);   // civil war countries

    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        var install = project.GameInstallFolder;
        var game = GameScriptLists.For(install);
        var haveGame = !string.IsNullOrWhiteSpace(install) && Directory.Exists(install);
        var index = new Lazy<BaseGameIndex>(() => BaseGameIndex.For(project));
        var newStates = new Lazy<HashSet<int>>(() => StateCatalog.NewStates(project).Select(s => s.Id).ToHashSet());
        var focusIds = project.FocusTrees.SelectMany(t => t.Focuses).Select(f => f.Id)
            .Concat(project.FocusTrees.SelectMany(t => t.SharedFocusIds)).ToHashSet(StringComparer.Ordinal);
        var ideas = project.Spirits.Select(s => s.Id).Concat(ProjectLaws.All(project).Select(l => l.Id))
            .Concat(project.Characters.Select(c => string.IsNullOrWhiteSpace(c.Advisor?.IdeaToken) ? c.Id : c.Advisor.IdeaToken))
            .ToHashSet(StringComparer.Ordinal);

        var eventIds = project.Events.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var categories = project.DecisionCategories.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var decisions = project.DecisionCategories.SelectMany(c => c.Decisions).GroupBy(d => d.Id)
            .ToDictionary(g => g.Key, g => g.First().IsMission, StringComparer.Ordinal);

        var technologies = project.Technologies.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var equipment = new Lazy<GameForces>(() => GameForces.For(project));
        var balances = project.Balances.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var sides = project.Balances.SelectMany(b => b.Sides).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var ranges = project.Balances.SelectMany(b => b.Ranges).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var factions = new Lazy<GameFactions>(() => GameFactions.For(install));
        var templates = project.Factions.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var factionGoals = project.FactionGoals.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var factionRules = ProjectFactions.Rules(project).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        string? Missing(ScriptFieldKind kind, string value)
        {
            // an event id has a dot of its own
            if (!haveGame || ScriptFieldRules.IsDynamic(kind == ScriptFieldKind.Event ? value.Replace('.', '_') : value))
                return null;
            switch (kind)
            {
                case ScriptFieldKind.Spirit when !ideas.Contains(value):
                    return GameSpirits.All(install).Count == 0 || GameSpirits.HasIdea(install, value) || game.IdeaTokens.Contains(value)
                        ? null : $"the national spirit {value}";
                case ScriptFieldKind.Focus when !focusIds.Contains(value):
                    return game.FocusIds.Contains(value) ? null : $"the focus {value}";
                case ScriptFieldKind.Country when Tag.IsMatch(value) && !DynamicTag.IsMatch(value) && project.FindCountry(value) is null:
                    return index.Value.Tags.Count == 0 || index.Value.Tags.Contains(value) ? null : $"the country {value}";
                case ScriptFieldKind.State when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id):
                    return index.Value.States.Count == 0 || index.Value.States.ContainsKey(id) || newStates.Value.Contains(id)
                        ? null : $"the state {id}";
                case ScriptFieldKind.Event when !eventIds.Contains(value):
                    return game.Events.Count == 0 || game.Events.ContainsKey(value) ? null : $"the event {value}";
                case ScriptFieldKind.Decision when !decisions.ContainsKey(value):
                    return game.Decisions.Count == 0 || game.Decisions.ContainsKey(value) ? null : $"the decision {value}";
                case ScriptFieldKind.DecisionCategory when !categories.Contains(value):
                    return game.DecisionCategories.Count == 0 || game.DecisionCategories.Contains(value) ? null : $"the decision category {value}";
                case ScriptFieldKind.Technology when !technologies.Contains(value):
                    return game.Technologies.Count == 0 || game.Technologies.Contains(value) ? null : $"the technology {value}";
                case ScriptFieldKind.Balance when !balances.Contains(value):
                    return game.Balances.Count == 0 || game.Balances.ContainsKey(value) ? null : $"the balance of power {value}";
                case ScriptFieldKind.BalanceSide when !sides.Contains(value):
                    return game.Balances.Count == 0 || game.Balances.Values.Any(b => b.Sides.Contains(value)) ? null : $"the side {value}";
                case ScriptFieldKind.BalanceRange when !ranges.Contains(value):
                    return game.Balances.Count == 0 || game.Balances.Values.Any(b => b.Ranges.Contains(value)) ? null : $"the range {value}";
                case ScriptFieldKind.Equipment when project.Equipment.All(e => e.Id != value):
                    return !equipment.Value.HasEquipment || equipment.Value.IsEquipment(value) ? null : $"the equipment {value}";
                case ScriptFieldKind.FactionTemplate when !templates.Contains(value):
                    return factions.Value.Templates.Count == 0 || factions.Value.Templates.ContainsKey(value) ? null : $"the faction template {value}";
                case ScriptFieldKind.FactionGoal when !factionGoals.Contains(value):
                    return factions.Value.Goals.Count == 0 || factions.Value.Goals.ContainsKey(value) ? null : $"the faction goal {value}";
                case ScriptFieldKind.FactionRule when !factionRules.Contains(value):
                    return factions.Value.Rules.Count == 0 || factions.Value.Rules.ContainsKey(value) ? null : $"the faction rule {value}";
                default:
                    return null;
            }
        }

        foreach (var source in ScriptReferences.Sources(project))
        {
            var found = new HashSet<string>();
            void Report(HealthSeverity severity, string message)
            {
                if (found.Add(message))
                    issues.Add(new HealthIssue(severity, message, source.Target));
            }

            foreach (var (key, text) in source.Drafts)
            {
                if (!PdxParser.TryParse(text, out _, out var error))
                    Report(HealthSeverity.Error, $"The {key} script of {source.Name} does not parse, so its last version that did is exported: {error.Message}");
            }

            foreach (var (parent, entry) in source.Lines)
            {
                if (entry.Value is not PdxScalar scalar || FocusScript.FieldOf(parent, entry) is not { } field)
                    continue;

                var key = entry.Key ?? parent;
                // a balance's own sides and limits are checked with the balance
                if (parent is null && field.Kind == ScriptFieldKind.BalanceSide)
                    continue;
                if (key is "activate_mission" or "remove_mission" or "has_active_mission" or "mission"
                    && decisions.TryGetValue(scalar.Text, out var isMission) && !isMission)
                    Report(HealthSeverity.Warning, $"{key} in {source.Name}: {scalar.Text} is a decision, not a mission; give it a time limit.");
                if (field.Kind is ScriptFieldKind.Integer or ScriptFieldKind.Decimal or ScriptFieldKind.Date or ScriptFieldKind.YesNo
                    && ScriptFieldRules.Problem(field, scalar.Text) is { } problem)
                    Report(HealthSeverity.Warning, $"{key} in {source.Name}: {problem}.");
                else if (scalar.Text.Length == 0)
                    Report(HealthSeverity.Error, $"{key} in {source.Name} has no value.");
                // show_ideas_tooltip also takes manufacturers, which are not ideas
                else if (key != "show_ideas_tooltip" && Missing(field.Kind, scalar.Text) is { } what)
                    Report(HealthSeverity.Warning, $"{source.Name} uses {what} ({key}), which neither the project nor the game defines.");
            }
        }
    }
}
