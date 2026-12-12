using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Something in the project with script in it. Lines are all its script lines, however deep, with
// the key of the block each is in; drafts are texts that may not parse.
public sealed record ScriptSource(
    string Name,
    HealthTarget Target,
    IReadOnlyList<(string Key, string Text)> Drafts,
    IEnumerable<(string? Parent, PdxEntry Entry)> Lines);

// The script of focuses, decisions, laws, balances of power and events, gone through as one.
public static class ScriptReferences
{
    public static HealthTarget TargetOf(DecisionCategory category, Decision? decision = null) =>
        new(HealthArea.Decision, CategoryId: category.Id, DecisionId: decision?.Id);

    public static HealthTarget TargetOf(ModEvent e) => new(HealthArea.Event, EventId: e.Id);

    public static IEnumerable<ScriptSource> Sources(ModProject project)
    {
        foreach (var tree in project.FocusTrees)
        foreach (var focus in tree.Focuses)
            yield return new ScriptSource(focus.Id,
                new HealthTarget(HealthArea.FocusTree, tree.CountryTag, tree.Id, FocusId: focus.Id),
                focus.ScriptDrafts.Select(d => (FocusScript.Key(d.Key), d.Value)).ToList(),
                FocusScript.Lines(focus));

        foreach (var category in project.DecisionCategories)
        {
            if (!category.IsGame)
                yield return Source(category.Id, TargetOf(category), category);
            foreach (var decision in category.Decisions)
                yield return Source(decision.Id, TargetOf(category, decision), decision);
        }

        foreach (var category in project.LawCategories)
        {
            if (!category.IsGame)
                yield return Source(category.Id, ProjectLaws.TargetOf(category), category);
            foreach (var law in category.Laws)
                yield return Source(law.Id, ProjectLaws.TargetOf(category, law), law);
        }

        // the game's own script is fine as it is
        foreach (var tech in ProjectTechnologies.Own(project))
            yield return Source(tech.Id, tech.Target, tech);

        foreach (var balance in project.Balances)
            foreach (var item in balance.Items)
                yield return Source(item.Id, ProjectBalances.TargetOf(balance, item == balance ? null : item), item);

        foreach (var e in project.Events)
            yield return Source(e.Id, TargetOf(e), e.Options.Prepend<ScriptItem>(e).ToArray());

        foreach (var (part, item) in ProjectFactions.Items(project))
            yield return Source(item.Id, ProjectFactions.TargetOf(part, item.Id), item);

        foreach (var item in ProjectEquipment.Own(project))
            yield return Source(item.Id, item.Target, item);
    }

    private static ScriptSource Source(string name, HealthTarget target, params ScriptItem[] items) => new(name, target,
        items.SelectMany(i => i.ScriptDrafts).Select(d => (d.Key, d.Value)).ToList(),
        items.SelectMany(i => FocusScript.Lines(i.Body, null)));

    // the ids of a kind that the project's script mentions
    public static HashSet<string> Used(ModProject project, ScriptFieldKind kind) => Sources(project)
        .SelectMany(s => s.Lines)
        .Where(l => l.Entry.Value is PdxScalar && FocusScript.FieldOf(l.Parent, l.Entry)?.Kind == kind)
        .Select(l => ((PdxScalar)l.Entry.Value).Text)
        .ToHashSet(StringComparer.Ordinal);

    // commands that make all script follow the rename of a spirit or law, focus, event, decision, category or balance of power
    public static List<IEditCommand> RenameCommands(ModProject project, ScriptFieldKind kind, string from, string to)
    {
        var commands = FocusScript.RenameCommands(project.FocusTrees, kind, from, to);
        var items = project.DecisionCategories.SelectMany(c => c.Decisions.Prepend<ScriptItem>(c))
            .Concat(project.LawCategories.SelectMany(c => c.Laws.Prepend<ScriptItem>(c)))
            .Concat(project.Technologies)
            .Concat(ProjectBalances.Items(project))
            .Concat(project.Events.SelectMany(e => e.Options.Prepend<ScriptItem>(e)))
            .Concat(ProjectFactions.Items(project).Select(x => x.Item))
            .Concat(project.Equipment);
        foreach (var item in items)
            if (FocusScript.Renamed(item.Body, null, kind, from, to) is { } changed)
                commands.Add(ItemScript.SetBody(item, changed, $"Rename {from} to {to} in {item.Id}"));
        if (kind == ScriptFieldKind.Spirit)
            foreach (var c in project.Countries)
                foreach (var ids in new[] { c.StartingSpirits, c.StartingLaws }.Where(ids => ids.Contains(from)))
                    commands.Add(new ListContentsCommand<string>($"Rename {from} to {to} in {c.Tag}", ids, ids.Select(x => x == from ? to : x)));
        if (kind == ScriptFieldKind.Technology)
            commands.AddRange(ProjectTechnologies.RenameCommands(project, from, to));
        if (kind is ScriptFieldKind.FactionGoal or ScriptFieldKind.FactionRule)
            commands.AddRange(ProjectFactions.RenameCommands(project, kind, from, to));
        if (kind == ScriptFieldKind.Equipment)
            commands.AddRange(ProjectEquipment.RenameCommands(project, from, to));
        if (kind is ScriptFieldKind.Spirit or ScriptFieldKind.Focus)
            foreach (var s in project.Scenarios)
                foreach (var c in s.Countries)
                    if ((kind == ScriptFieldKind.Focus ? c.Focuses : c.Ideas) is var shown && shown.Contains(from))
                        commands.Add(new ListContentsCommand<string>($"Rename {from} to {to} in {s.Id}", shown, shown.Select(x => x == from ? to : x)));
        return commands;
    }
}
