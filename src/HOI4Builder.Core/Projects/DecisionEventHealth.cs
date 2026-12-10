using HOI4Builder.Core.Focuses;

namespace HOI4Builder.Core.Projects;

// Checks decision categories, decisions and events themselves; ScriptHealth checks their script.
internal static class DecisionEventHealth
{
    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        if (project.DecisionCategories.Count == 0 && project.Events.Count == 0)
            return;

        var sprites = GameSprites.All(project.GameInstallFolder);

        foreach (var category in project.DecisionCategories)
        {
            var target = ScriptReferences.TargetOf(category);
            Report(issues, target, HealthSeverity.Error, DecisionExporter.Problem(project, category));
            if (!category.IsGame)
            {
                CheckItem(category, target, "decision category", category.Id, sprites, issues, "GFX_decision_category_", "");
                if (category.Decisions.Count == 0)
                    Report(issues, target, HealthSeverity.Warning, $"The decision category {category.Id} has no decisions.");
            }

            foreach (var d in category.Decisions)
            {
                target = ScriptReferences.TargetOf(category, d);
                Report(issues, target, HealthSeverity.Error, DecisionExporter.Problem(project, d));
                CheckItem(d, target, d.IsMission ? "mission" : "decision", d.Id, sprites, issues, "GFX_decision_", "");
                CheckDecision(d, target, issues);
            }
        }

        var fired = ScriptReferences.Used(project, ScriptFieldKind.Event);
        foreach (var e in project.Events)
        {
            var target = ScriptReferences.TargetOf(e);
            Report(issues, target, HealthSeverity.Error, EventExporter.Problem(project, e));
            CheckItem(e, target, "event", e.Id, sprites, issues, "");
            CheckEvent(e, target, fired, issues);
        }
    }

    private static void Report(List<HealthIssue> issues, HealthTarget target, HealthSeverity severity, string? message)
    {
        if (message != null)
            issues.Add(new HealthIssue(severity, message, target));
    }

    internal static void CheckItem(ScriptItem item, HealthTarget target, string kind, string id,
        IReadOnlyDictionary<string, string> sprites, List<HealthIssue> issues, params string[] spritePrefixes)
    {
        void Warning(string? m) => Report(issues, target, HealthSeverity.Warning, m);

        if (string.IsNullOrWhiteSpace(item.Name) && item is not ModEvent { IsHidden: true }
            && item.Body.Find("title") is null && item.Body.Find("name") is null)
            Warning($"The {kind} {id} has no {(item is ModEvent ? "title" : "name")}, so the game shows {(item is ModEvent ? "a text key" : "its id")}.");

        foreach (var field in item.Fields)
        {
            var value = ItemScript.GetField(item, field.Key);
            if (value.Length > 0 && ScriptFieldRules.Problem(field, value) is { } problem)
                Warning($"{field.Key} of {id}: {problem}.");
        }

        Warning(ItemExport.ImageProblem(item));
        var picture = ItemScript.GetField(item, item.PictureKey);
        if (item.Image.Length == 0 && picture.Length > 0 && sprites.Count > 0 && !spritePrefixes.Any(p => sprites.ContainsKey(p + picture)))
            Warning($"The picture {picture} of {id} is not one of the game's pictures.");
    }

    private static void CheckDecision(Decision d, HealthTarget target, List<HealthIssue> issues)
    {
        void Warning(string m) => Report(issues, target, HealthSeverity.Warning, m);
        bool Has(string section) => ItemScript.GetBlock(d, section) is { Entries.Count: > 0 };
        bool Set(string field) => ItemScript.GetField(d, field).Length > 0;

        if (d.IsMission)
            return;
        if (Has("timeout_effect"))
            Warning($"{d.Id} has an effect for running out of time but no time limit, so it never happens.");
        if (Has("activation"))
            Warning($"{d.Id} has a start condition but no time limit, so it is a decision and the condition does nothing.");
        // remove_trigger ends a decision too
        if ((Has("remove_effect") || Has("modifier")) && !Set("days_remove") && d.Body.Find("remove_trigger") is null)
            Warning($"{d.Id} has modifiers or an effect for when it ends, but no length in days, so they never apply.");
    }

    private static void CheckEvent(ModEvent e, HealthTarget target, HashSet<string> fired, List<HealthIssue> issues)
    {
        void Warning(string m) => Report(issues, target, HealthSeverity.Warning, m);

        if (!e.IsHidden)
        {
            if (e.Options.Count == 0 && e.Body.Find("option") is null)
                Report(issues, target, HealthSeverity.Error, $"The event {e.Id} has no options, so players can't close it.");
            for (int i = 0; i < e.Options.Count; i++)
                if (string.IsNullOrWhiteSpace(e.Options[i].Name) && e.Options[i].Body.Find("name") is null)
                    Warning($"Option {i + 1} of {e.Id} has no text.");
        }

        if (ItemScript.GetField(e, "is_triggered_only") == "yes")
        {
            if (!fired.Contains(e.Id))
                Warning($"{e.Id} happens only when fired, but no focus, decision or event fires it.");
        }
        else if (ItemScript.GetBlock(e, "trigger") is not { Entries.Count: > 0 })
            Warning($"{e.Id} has no conditions and is not only fired by script, so every country gets it.");
    }
}
