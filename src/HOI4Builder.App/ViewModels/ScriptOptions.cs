using System;
using System.Collections.Generic;
using System.Linq;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// An entry of a SuggestBox list: the text it fills in, and what is shown beside it.
public sealed record SuggestOption(string Key, string Info)
{
    public override string ToString() => Key;
}

// The lists behind the boxes of reward and requirement rows.
public sealed class ScriptOptions
{
    private readonly ModProject _project;
    private readonly FocusTree? _tree;
    private readonly Dictionary<ScriptFieldKind, IReadOnlyList<SuggestOption>> _lists = new();

    public ScriptOptions(ModProject project, FocusTree? tree = null)
    {
        _project = project;
        _tree = tree;
    }

    public static bool HasList(ScriptFieldKind kind) => kind is ScriptFieldKind.Spirit or ScriptFieldKind.Country
        or ScriptFieldKind.State or ScriptFieldKind.Focus or ScriptFieldKind.Ideology or ScriptFieldKind.Building
        or ScriptFieldKind.TechCategory or ScriptFieldKind.Technology or ScriptFieldKind.WarGoal
        or ScriptFieldKind.Event or ScriptFieldKind.Decision or ScriptFieldKind.DecisionCategory or ScriptFieldKind.Modifier
        or ScriptFieldKind.Balance or ScriptFieldKind.BalanceSide or ScriptFieldKind.BalanceRange
        or ScriptFieldKind.FactionTemplate or ScriptFieldKind.FactionGoal or ScriptFieldKind.FactionRule or ScriptFieldKind.Equipment;

    public IReadOnlyList<SuggestOption> For(ScriptFieldKind kind)
    {
        if (!_lists.TryGetValue(kind, out var list))
            _lists[kind] = list = Make(kind);
        return list;
    }

    // after an edit: lists whose contents are still the same keep their identity
    public void Refresh()
    {
        foreach (var kind in _lists.Keys.Where(k => k is ScriptFieldKind.Spirit or ScriptFieldKind.Country
                     or ScriptFieldKind.State or ScriptFieldKind.Focus or ScriptFieldKind.Ideology or ScriptFieldKind.Event or ScriptFieldKind.Technology
                     or ScriptFieldKind.Decision or ScriptFieldKind.DecisionCategory
                     or ScriptFieldKind.Balance or ScriptFieldKind.BalanceSide or ScriptFieldKind.BalanceRange
                     or ScriptFieldKind.FactionTemplate or ScriptFieldKind.FactionGoal or ScriptFieldKind.FactionRule or ScriptFieldKind.Equipment).ToList())
        {
            var now = Make(kind);
            if (!now.SequenceEqual(_lists[kind]))
                _lists[kind] = now;
        }
    }

    private IReadOnlyList<SuggestOption> Make(ScriptFieldKind kind)
    {
        var install = _project.GameInstallFolder;
        var game = GameScriptLists.For(install);
        IEnumerable<SuggestOption> Plain(IEnumerable<string> ids) => ids.Select(i => new SuggestOption(i, ""));

        var options = kind switch
        {
            ScriptFieldKind.Spirit => _project.Spirits
                .OrderBy(s => s.CountryTag == _tree?.CountryTag ? 0 : s.CountryTag.Length == 0 ? 1 : 2)
                .Select(s => new SuggestOption(s.Id, $"{s.Name} - this project"))
                .Concat(ProjectLaws.All(_project).Select(l => new SuggestOption(l.Id, $"{l.Name} - law, this project")))
                .Concat(GameSpirits.All(install).Select(s => new SuggestOption(s.Id, s.Name))),
            ScriptFieldKind.Country => _project.Countries.Select(c => new SuggestOption(c.Tag, c.Name))
                .Concat(BaseGameIndex.For(_project) is var index
                    ? index.Tags.OrderBy(t => t, StringComparer.Ordinal).Select(t => new SuggestOption(t, index.CountryNames.GetValueOrDefault(t, "")))
                    : Array.Empty<SuggestOption>()),
            ScriptFieldKind.State => StateCatalog.All(_project, BaseGameIndex.For(_project)).Values
                .OrderBy(s => s.Id).Select(s => new SuggestOption(s.Id.ToString(), s.Name)),
            ScriptFieldKind.Focus => _project.FocusTrees.OrderBy(t => t == _tree ? 0 : 1).SelectMany(t => t.Focuses)
                .Select(f => new SuggestOption(f.Id, f.Name ?? "")),
            ScriptFieldKind.Ideology => _project.Ideologies.Select(i => new SuggestOption(i.Id, i.Name ?? "")),
            ScriptFieldKind.Building => Plain(BaseGameIndex.For(_project).StateBuildingTypes),
            ScriptFieldKind.TechCategory => Plain(game.TechCategories),
            ScriptFieldKind.Technology => ProjectTechnologies.Own(_project).Select(t => new SuggestOption(t.Id, $"{t.Name} - this project"))
                .Concat(Plain(game.Technologies)),
            ScriptFieldKind.WarGoal => Plain(game.WarGoals),
            ScriptFieldKind.Event => _project.Events.Select(e => new SuggestOption(e.Id, $"{e.Name} - this project"))
                .Concat(game.Events.Select(e => new SuggestOption(e.Key, e.Value))),
            ScriptFieldKind.Decision => _project.DecisionCategories.SelectMany(c => c.Decisions)
                .Select(d => new SuggestOption(d.Id, $"{d.Name} - {(d.IsMission ? "mission, " : "")}this project"))
                .Concat(game.Decisions.Values.Select(d => new SuggestOption(d.Id, d.Name + (d.IsMission ? " - mission" : "")))),
            ScriptFieldKind.DecisionCategory => _project.DecisionCategories.Select(c => new SuggestOption(c.Id, c.Name))
                .Concat(Plain(game.DecisionCategories)),
            ScriptFieldKind.Modifier => GameSpirits.Modifiers(install).Select(m => new SuggestOption(m.Key, m.Categories)),
            ScriptFieldKind.Balance => _project.Balances.Select(b => new SuggestOption(b.Id, $"{b.Name} - this project"))
                .Concat(game.Balances.Values.Select(b => new SuggestOption(b.Id, b.Name))),
            ScriptFieldKind.BalanceSide => _project.Balances.SelectMany(b => b.Sides.Select(s => new SuggestOption(s.Id, $"{s.Name} - {b.Id}")))
                .Concat(game.Balances.Values.SelectMany(b => b.Sides.Select(s => new SuggestOption(s, b.Id)))),
            ScriptFieldKind.BalanceRange => _project.Balances.SelectMany(b => b.Ranges.Select(r => new SuggestOption(r.Id, $"{r.Name} - {b.Id}")))
                .Concat(game.Balances.Values.SelectMany(b => b.Ranges.Select(r => new SuggestOption(r, b.Id)))),
            ScriptFieldKind.FactionTemplate => _project.Factions.Select(f => new SuggestOption(f.Id, $"{f.Name} - this project"))
                .Concat(GameFactions.For(install).Templates.Values.Select(t => new SuggestOption(t.Id, t.Name))),
            ScriptFieldKind.FactionGoal => _project.FactionGoals.Select(g => new SuggestOption(g.Id, $"{g.Name} - {(g.IsManifest ? "manifest, " : "")}this project"))
                .Concat(GameFactions.For(install).Goals.Values.OrderBy(g => g.Id, StringComparer.Ordinal)
                    .Select(g => new SuggestOption(g.Id, g.Name + (g.IsManifest ? " - manifest" : "")))),
            ScriptFieldKind.FactionRule => ProjectFactions.Rules(_project).Select(r => new SuggestOption(r.Id, $"{r.Name} - this project"))
                .Concat(GameFactions.For(install).Rules.Values.OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => new SuggestOption(r.Id, r.Name))),
            ScriptFieldKind.Equipment => ProjectEquipment.Own(_project).Select(e => new SuggestOption(e.Id, $"{ProjectEquipment.NameOf(_project, e.Id)} - this project"))
                .Concat(GameForces.For(_project) is var forces
                    ? forces.EquipmentIds.OrderBy(x => x, StringComparer.Ordinal).Select(x => new SuggestOption(x, forces.NameOf(x)))
                    : Array.Empty<SuggestOption>()),
            _ => Array.Empty<SuggestOption>(),
        };
        return options.Where(o => o.Key.Length > 0).DistinctBy(o => o.Key).ToList();
    }
}
