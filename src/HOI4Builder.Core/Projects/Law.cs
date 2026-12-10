using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;

namespace HOI4Builder.Core.Projects;

// A group of laws a country holds one of, e.g. trade_laws: an idea category with law = yes.
public sealed class LawCategory : ScriptItem
{
    // one of the game's groups: only its id is kept, to add laws to it
    public bool IsGame { get; set; }

    public List<Law> Laws { get; } = new();

    public override string PictureKey => "picture";   // groups have none

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("use_list_view", "One per row", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = Array.Empty<string>();

    public LawCategory Copy()
    {
        var copy = CopyTo(new LawCategory());
        copy.Laws.AddRange(Laws.Select(l => l.Copy()));
        return copy;
    }
}

// One law: an idea in its group's category. A country without a law in a group takes the default one.
public sealed class Law : ScriptItem
{
    public override string PictureKey => "picture";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("picture", "Picture", ScriptFieldKind.Text, Optional: true),
        new ScriptField("cost", "Cost", ScriptFieldKind.Decimal, Optional: true),
        new ScriptField("removal_cost", "Removal cost", ScriptFieldKind.Decimal, Optional: true),
        new ScriptField("level", "Level", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("default", "Default", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("cancel_if_invalid", "Lost when not allowed", ScriptFieldKind.YesNo, "yes", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[]
    {
        "allowed", "visible", "available", "allowed_to_remove", "modifier", "ai_will_do", "on_add", "on_remove",
    };

    public bool IsDefault => ItemScript.GetField(this, "default") == "yes";

    public Law Copy() => CopyTo(new Law());
}

// The project's laws, for the pages and checks that work with laws or ideas in general.
public static class ProjectLaws
{
    public static IEnumerable<Law> All(ModProject project) => project.LawCategories.SelectMany(c => c.Laws);

    public static bool Has(ModProject project, string id) => All(project).Any(l => l.Id == id);

    public static HealthTarget TargetOf(LawCategory category, Law? law = null) =>
        new(HealthArea.Law, CategoryId: category.Id, LawId: law?.Id);

    // the groups a country's starting laws are picked from: the game's, with the project's laws in them, and the project's own
    public static List<LawGroup> Groups(ModProject project)
    {
        IEnumerable<string> LawsOf(string id, bool isGame) =>
            project.LawCategories.Where(c => c.Id == id && c.IsGame == isGame).SelectMany(c => c.Laws).Select(l => l.Id);

        var groups = GameLists.LawGroups.Select(g => g with { Laws = g.Laws.Concat(LawsOf(g.Id, true)).Distinct().ToList() }).ToList();
        foreach (var category in project.LawCategories.Where(c => c.Laws.Count > 0 && groups.All(g => g.Id != c.Id)))
        {
            var laws = LawsOf(category.Id, category.IsGame).Distinct().ToList();
            groups.Add(new LawGroup(category.Id, category.Name.Length > 0 ? category.Name : category.Id,
                category.Laws.FirstOrDefault(l => l.IsDefault)?.Id ?? "", laws));
        }
        return groups;
    }

    // also <group>_cost_factor, which the game makes for every idea group
    public static bool IsKnownModifier(ModProject project, string key) =>
        GameSpirits.IsKnownModifier(project.GameInstallFolder, key, project.Ideologies.Select(i => i.Id))
        || key.EndsWith("_cost_factor", StringComparison.Ordinal) && project.LawCategories.Any(c => key == c.Id + "_cost_factor");

    // makes a law the only default of its group, or none
    public static IEditCommand SetDefault(LawCategory category, Law law, bool value)
    {
        var description = value ? $"Make {law.Id} the default law" : $"Make {law.Id} not the default law";
        return new CompositeCommand(description, category.Laws
            .Where(l => l == law ? l.IsDefault != value : value && l.IsDefault)
            .Select(l => ItemScript.SetField(l, "default", l == law && value ? "yes" : "", description)).ToList());
    }
}
