using System.Globalization;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks the rewards, requirements and other script of focuses: text that does not parse, values
// of the wrong kind, and spirits, focuses, countries and states that nothing defines. It reads
// the whole script, not only what the editor shows as rows.
internal static class FocusScriptHealth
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
        var ideas = project.Spirits.Select(s => s.Id)
            .Concat(project.Characters.Select(c => string.IsNullOrWhiteSpace(c.Advisor?.IdeaToken) ? c.Id : c.Advisor.IdeaToken))
            .ToHashSet(StringComparer.Ordinal);

        string? Missing(ScriptFieldKind kind, string value)
        {
            if (!haveGame || ScriptFieldRules.IsDynamic(value))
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
                default:
                    return null;
            }
        }

        foreach (var tree in project.FocusTrees)
        foreach (var focus in tree.Focuses)
        {
            var target = new HealthTarget(HealthArea.FocusTree, tree.CountryTag, tree.Id, FocusId: focus.Id);
            var found = new HashSet<string>();
            void Report(HealthSeverity severity, string message)
            {
                if (found.Add(message))
                    issues.Add(new HealthIssue(severity, message, target));
            }

            foreach (var (section, text) in focus.ScriptDrafts)
            {
                if (!PdxParser.TryParse(text, out _, out var error))
                    Report(HealthSeverity.Error, $"The {FocusScript.Key(section)} script of {focus.Id} does not parse, so its last version that did is exported: {error.Message}");
            }

            foreach (var (parent, entry) in FocusScript.Lines(focus))
            {
                if (entry.Value is not PdxScalar scalar || FocusScript.FieldOf(parent, entry) is not { } field)
                    continue;

                var key = entry.Key ?? parent;
                if (field.Kind is ScriptFieldKind.Integer or ScriptFieldKind.Decimal or ScriptFieldKind.Date or ScriptFieldKind.YesNo
                    && ScriptFieldRules.Problem(field, scalar.Text) is { } problem)
                    Report(HealthSeverity.Warning, $"{key} in {focus.Id}: {problem}.");
                else if (scalar.Text.Length == 0)
                    Report(HealthSeverity.Error, $"{key} in {focus.Id} has no value.");
                // show_ideas_tooltip also takes manufacturers, which are not ideas
                else if (key != "show_ideas_tooltip" && Missing(field.Kind, scalar.Text) is { } what)
                    Report(HealthSeverity.Warning, $"{focus.Id} uses {what} ({key}), which neither the project nor the game defines.");
            }
        }
    }
}
