using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks the scenarios. Nothing is read from the game's folder for a project without any.
internal static class ScenarioHealth
{
    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        if (project.Scenarios.Count == 0)
        {
            if (project.HideGameScenarios)
                issues.Add(new HealthIssue(HealthSeverity.Warning, "The game's scenarios are set to be hidden, but the project has none of its own, so export keeps them.",
                    new HealthTarget(HealthArea.Scenario)));
            return;
        }

        var install = project.GameInstallFolder;
        var index = BaseGameIndex.For(project);
        var game = GameScriptLists.For(install);
        var sprites = GameSprites.All(install);
        var dates = GameScenarios.Dates(project);

        var ideas = project.Spirits.Select(s => s.Id).Concat(ProjectLaws.All(project).Select(l => l.Id))
            .Concat(project.Characters.Select(c => string.IsNullOrWhiteSpace(c.Advisor?.IdeaToken) ? c.Id : c.Advisor.IdeaToken))
            .ToHashSet(StringComparer.Ordinal);
        var focuses = project.FocusTrees.SelectMany(t => t.Focuses.Select(f => f.Id).Concat(t.SharedFocusIds)).ToHashSet(StringComparer.Ordinal);
        bool KnownIdea(string id) => ideas.Contains(id) || GameSpirits.All(install).Count == 0 || GameSpirits.HasIdea(install, id) || game.IdeaTokens.Contains(id);
        bool KnownFocus(string id) => focuses.Contains(id) || game.FocusIds.Count == 0 || game.FocusIds.Contains(id);

        var hasDefault = false;
        foreach (var s in project.Scenarios)
        {
            var target = new HealthTarget(HealthArea.Scenario, ScenarioId: s.Id);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (ScenarioExporter.Problem(project, s) is { } problem)
                Error(problem);
            if (string.IsNullOrWhiteSpace(s.Name) && !Scenario.Sets(s.ExtraScript, "name"))
                Warning($"The scenario {s.Id} has no name, so the game shows a text key.");
            if (s.IsDefault)
            {
                if (hasDefault)
                    Warning($"{s.Id} is marked as the default scenario, but another one is too; only the first is exported as the default.");
                hasDefault = true;
            }

            if (ScenarioDates.Order(s.Date) is { } date)
            {
                if (ScenarioDates.Order(dates.Start) is { } start && date / 25 < start / 25)
                    Warning($"{s.Id} starts on {s.Date}, before the game's calendar does ({dates.Start}, START_DATE in common/defines). The mod needs a defines file that moves it.");
                if (ScenarioDates.Order(dates.End) is { } end && date >= end)
                    Warning($"{s.Id} starts on {s.Date}, after the game ends ({dates.End}, END_DATE in common/defines). The mod needs a defines file that moves it.");
            }

            if (ScenarioExporter.PictureProblem(s) is { } picture)
                Warning(picture);
            else if (!s.HasLocalPicture && s.Picture.Length > 0 && sprites.Count > 0 && !sprites.ContainsKey(s.Picture))
                Warning($"The picture {s.Picture} of {s.Id} is not one of the game's pictures.");

            if (s.DefaultCountry.Length > 0 && !ScenarioExporter.IsKnownTag(project, s.DefaultCountry, index))
                Warning($"The default country {s.DefaultCountry} of {s.Id} is not a country of the project or the game.");
            CheckScript(s.ExtraScript, $"The advanced script of {s.Id}", Warning);

            if (s.Countries.All(c => c.IsOther))
                Warning($"The scenario {s.Id} has no featured countries.");

            foreach (var c in s.Countries)
            {
                var who = c.IsOther ? $"The entry for other countries in {s.Id}" : $"{c.Tag} in {s.Id}";
                if (!ScenarioExporter.IsKnownTag(project, c.Tag, index))
                    Warning($"{s.Id} features '{c.Tag}', which is not a country of the project or the game, so export leaves it out.");
                if (string.IsNullOrWhiteSpace(c.History) && !Scenario.Sets(c.ExtraScript, "history"))
                    Warning($"{who} has no history text, so the game shows a text key.");
                if (!c.IsOther && c.Ideology.Length == 0)
                    Warning($"{who} has no ideology.");
                else if (c.Ideology.Length > 0 && project.FindIdeology(c.Ideology) is null)
                    Warning($"{who} shows the ideology {c.Ideology}, which is not an ideology in this project.");

                var missing = c.Ideas.Where(i => !KnownIdea(i)).Select(i => "the national spirit " + i)
                    .Concat(c.Focuses.Where(f => !KnownFocus(f)).Select(f => "the focus " + f)).ToList();
                if (missing.Count > 0)
                    Warning($"{who} shows {string.Join(", ", missing)}, which neither the project nor the game defines.");
                CheckScript(c.ExtraScript, $"The advanced script of {who}", Warning);
            }

            // the game lists some twice itself, each for other DLCs
            foreach (var twice in s.Countries.Where(c => !Scenario.Sets(c.ExtraScript, "available") && !Scenario.Sets(c.ExtraScript, "required_dlc"))
                         .GroupBy(c => c.Tag).Where(g => g.Count() > 1))
                Warning($"{s.Id} features {twice.Key} more than once.");
        }
    }

    private static void CheckScript(string script, string what, Action<string> warning)
    {
        if (!string.IsNullOrWhiteSpace(script) && !PdxParser.TryParse(script, out _, out var error))
            warning($"{what} does not parse, so export leaves it out: {error!.Message}");
    }
}
