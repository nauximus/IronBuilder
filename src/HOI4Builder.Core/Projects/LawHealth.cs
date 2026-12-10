using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks law groups and laws; ScriptHealth checks their script.
internal static class LawHealth
{
    // the game's Government row holds six slots of its own, and the politics screen has room for seven
    private const int FreeGovernmentSlots = 1;

    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        if (project.LawCategories.Count == 0)
            return;

        var install = project.GameInstallFolder;
        var sprites = GameSprites.All(install);
        var hasModifiers = GameSpirits.HasModifierList(install);

        var own = project.LawCategories.Where(c => !c.IsGame).ToList();
        if (own.Count > 0 && string.IsNullOrWhiteSpace(project.LawRowName) && !project.LawsInGovernmentRow)
            issues.Add(new HealthIssue(HealthSeverity.Warning, "The row of law groups on the politics screen has no title, so the game shows a text key.", ProjectLaws.TargetOf(own[0])));
        if (project.LawsInGovernmentRow && own.Count > FreeGovernmentSlots)
            issues.Add(new HealthIssue(HealthSeverity.Warning, $"The Government row of the politics screen has room for {FreeGovernmentSlots} more law group, but the project has {own.Count}. Give them a row of their own.", ProjectLaws.TargetOf(own[FreeGovernmentSlots])));

        foreach (var category in project.LawCategories)
        {
            var target = ProjectLaws.TargetOf(category);
            void Warn(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (LawExporter.Problem(project, category) is { } problem)
                issues.Add(new HealthIssue(HealthSeverity.Error, problem, target));

            if (!category.IsGame)
            {
                DecisionEventHealth.CheckItem(category, target, "law group", category.Id, sprites, issues);
                if (category.Laws.Count == 0)
                    Warn($"The law group {category.Id} has no laws, so it is not exported.");
                else if (category.Laws.Count(l => l.IsDefault) is var defaults && defaults == 0)
                    Warn($"The law group {category.Id} has no default law, so countries start without one.");
                else if (defaults > 1)
                    Warn($"The law group {category.Id} has {defaults} default laws; it should have one.");
            }

            foreach (var law in category.Laws)
            {
                target = ProjectLaws.TargetOf(category, law);
                if (LawExporter.Problem(project, law) is { } lawProblem)
                    issues.Add(new HealthIssue(HealthSeverity.Error, lawProblem, target));
                DecisionEventHealth.CheckItem(law, target, "law", law.Id, sprites, issues, "GFX_idea_", "");
                if (category.IsGame && law.IsDefault)
                    Warn($"{law.Id} is marked as the default law of {category.Id}, which the game already has a default for.");

                var modifiers = ItemScript.GetBlock(law, "modifier")?.Entries.Where(e => e is { Key: not null, Value: PdxScalar }).Select(e => e.Key!).ToList() ?? new();
                if (hasModifiers)
                    foreach (var key in modifiers.Where(k => !ProjectLaws.IsKnownModifier(project, k)).Distinct())
                        Warn($"The modifier {key} of {law.Id} is not in the game's modifier list; check the spelling.");
                foreach (var twice in modifiers.GroupBy(k => k).Where(g => g.Count() > 1))
                    Warn($"{law.Id} sets the modifier {twice.Key} {twice.Count()} times.");
            }
        }
    }
}
