using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;

namespace HOI4Builder.Core.Projects;

public enum TextKind { Country, Ideology, Character, State, Focus, Spirit, Decision, Event, Scenario, Law, Balance, Technology, Faction, Equipment, Custom }

// One text the mod shows in the game: its localisation key, what it belongs to and how to change it.
public sealed class ModText
{
    public required string Key { get; init; }
    public required TextKind Kind { get; init; }

    // what the text belongs to and which of its texts this is; the same text keeps both when its key changes
    public required object Owner { get; init; }
    public required string Slot { get; init; }

    public required string OwnerName { get; init; }
    public required HealthTarget Target { get; init; }

    public required Func<string> Get { get; init; }

    // null for a text made from other texts
    public Action<string>? Set { get; init; }

    // a blank one is normal and not worth listing
    public bool Optional { get; init; }

    // written when the text is blank; null leaves the key out
    public string? Fallback { get; init; }

    // a key of the game's, only exported when the text was changed from GameText
    public bool IsGame { get; init; }
    public string? GameText { get; init; }

    // how English is written, where it isn't LocalisationText.Escape
    public Func<string, string>? EnglishFormat { get; init; }

    public string English => Get();
    public bool IsBlank => string.IsNullOrWhiteSpace(English);

    // the English text export writes, or null when it leaves the key out
    public string? Exported => IsGame && (IsBlank || English == GameText) ? null : IsBlank ? Fallback : English;

    public IEditCommand SetCommand(string text) =>
        new PropertyChangeCommand<string>($"Set text of {Key}", Get, Set ?? throw new InvalidOperationException($"{Key} can't be edited."), text.Trim());
}

// Every text of the project. The exporters, the Localisation page and the health checks all get
// their keys from here.
public static class ModTexts
{
    // existingTags: countries left out because the game has them. gameEnglish: the game's English
    // texts, to tell which of its ideologies' texts the project changes.
    public static IEnumerable<ModText> All(
        ModProject project, IReadOnlySet<string>? existingTags = null, IReadOnlyDictionary<string, string>? gameEnglish = null)
    {
        foreach (var c in project.Countries.Where(c => existingTags?.Contains(c.Tag) != true))
            foreach (var t in Of(project, c))
                yield return t;

        if (project.Ideologies.Any(g => !g.IsBare || !g.IsVanilla))
        {
            var game = GameIdeologies.LoadDefinitions(project.GameInstallFolder);
            foreach (var g in project.Ideologies.Where(g => !g.IsBare || !g.IsVanilla))
                foreach (var t in Of(g, game is null ? g.IsVanilla : game.Any(x => x.Id == g.Id), gameEnglish))
                    yield return t;
        }

        foreach (var c in project.Characters)
            if (Of(c) is { } t)
                yield return t;

        foreach (var s in project.MapEdits.NewStates.Values.OrderBy(s => s.Id))
            yield return Of(project, s);

        foreach (var tree in project.FocusTrees)
            foreach (var f in tree.Focuses)
                foreach (var t in Of(tree, f))
                    yield return t;

        foreach (var s in project.Spirits)
            foreach (var t in Of(s))
                yield return t;

        foreach (var category in project.DecisionCategories)
        {
            if (!category.IsGame)
                foreach (var t in Of(category, ScriptReferences.TargetOf(category)))
                    yield return t;
            foreach (var d in category.Decisions)
                foreach (var t in Of(d, ScriptReferences.TargetOf(category, d)))
                    yield return t;
        }

        foreach (var e in project.Events)
            foreach (var t in Of(e))
                yield return t;

        foreach (var s in project.Scenarios)
            foreach (var t in Of(s))
                yield return t;

        if (project.LawCategories.Any(c => !c.IsGame))
            yield return LawRow(project);
        foreach (var category in project.LawCategories)
        {
            if (!category.IsGame)
                foreach (var t in Of(category))
                    yield return t;
            foreach (var law in category.Laws)
                foreach (var t in Of(category, law))
                    yield return t;
        }

        foreach (var balance in project.Balances)
            foreach (var t in Of(balance))
                yield return t;

        foreach (var tech in ProjectTechnologies.Own(project))
            foreach (var t in Of(tech))
                yield return t;

        if (project.Equipment.Count > 0)
        {
            var forces = GameForces.For(project);
            foreach (var item in project.Equipment)
                foreach (var t in Of(item, item.IsGame ? forces.NameOf : null))
                    yield return t;
        }

        foreach (var t in project.Factions.SelectMany(Of).Concat(project.FactionGoals.SelectMany(Of))
                     .Concat(project.FactionRuleGroups.SelectMany(g => Of(g).Concat(g.Rules.SelectMany(Of)))))
            yield return t;

        foreach (var key in project.CustomTexts.Keys.OrderBy(k => k, StringComparer.Ordinal))
            yield return Custom(project, key);
    }

    public static IEnumerable<ModText> Of(ModProject project, Country c)
    {
        var target = new HealthTarget(HealthArea.Country, c.Tag);

        ModText Make(object owner, string key, string slot, Func<string> get, Action<string> set, bool optional = true) => new()
        {
            Key = key, Kind = TextKind.Country, Owner = owner, Slot = slot, OwnerName = c.ToString(), Target = target,
            Get = get, Set = set, Optional = optional,
        };

        // a name by ideology; a blank one is taken out
        ModText Named(Dictionary<string, string> names, string id, string ending, string slot) =>
            Make(c, $"{c.Tag}_{id}{ending}", $"{id} {slot}", () => names.GetValueOrDefault(id) ?? "", v =>
            {
                if (v.Length == 0)
                    names.Remove(id);
                else
                    names[id] = v;
            });

        yield return new ModText
        {
            Key = c.Tag, Kind = TextKind.Country, Owner = c, Slot = "name", OwnerName = c.ToString(), Target = target,
            Get = () => c.Name, Set = v => c.Name = v, Fallback = "",
        };
        yield return Make(c, c.Tag + "_DEF", "definite", () => c.DefinitieName, v => c.DefinitieName = v);
        yield return Make(c, c.Tag + "_ADJ", "adjective", () => c.Adjective, v => c.Adjective = v);

        var ideologies = project.Ideologies.Select(i => i.Id)
            .Concat(c.PartyNames.Keys.OrderBy(k => k, StringComparer.Ordinal))
            .Concat(c.IdeologyNames.Keys.OrderBy(k => k, StringComparer.Ordinal))
            .Concat(c.IdeologyDefiniteNames.Keys.OrderBy(k => k, StringComparer.Ordinal))
            .Concat(c.IdeologyAdjectives.Keys.OrderBy(k => k, StringComparer.Ordinal))
            .Distinct();

        foreach (var id in ideologies)
        {
            // the country's own name while that ideology rules
            yield return Named(c.IdeologyNames, id, "", "name");
            yield return Named(c.IdeologyDefiniteNames, id, "_DEF", "definite");
            yield return Named(c.IdeologyAdjectives, id, "_ADJ", "adjective");

            if (c.PartyNames.TryGetValue(id, out var party))
            {
                yield return Make(c, $"{c.Tag}_{id}_party", $"{id} party", () => party.Name, v => party.Name = v);
                yield return Make(c, $"{c.Tag}_{id}_party_long", $"{id} long party", () => party.LongName, v => party.LongName = v);
            }
        }

        // cosmetic identities are named by their own id, not the tag
        foreach (var i in c.CosmeticIdentities.Where(i => GameLists.IsScriptId(i.Id)))
        {
            yield return Make(i, i.Id, "name", () => i.DisplayName, v => i.DisplayName = v, optional: false);
            yield return Make(i, i.Id + "_DEF", "definite", () => i.DefiniteName, v => i.DefiniteName = v);
            yield return Make(i, i.Id + "_ADJ", "adjective", () => i.Adjective, v => i.Adjective = v);
        }
    }

    public static IEnumerable<ModText> Of(IdeologyGroup g, bool isGame, IReadOnlyDictionary<string, string>? gameEnglish)
    {
        ModText Make(object owner, string key, string slot, Func<string> get, Action<string>? set, string? fallback = null, bool optional = false) => new()
        {
            Key = key, Kind = TextKind.Ideology, Owner = owner, Slot = slot, OwnerName = g.Id,
            Target = new HealthTarget(HealthArea.Ideology, IdeologyId: g.Id),
            Get = get, Set = set, Optional = optional || isGame, Fallback = fallback,
            IsGame = isGame, GameText = isGame ? gameEnglish?.GetValueOrDefault(key) : null,
        };

        string Name() => string.IsNullOrWhiteSpace(g.Name) ? g.Id : g.Name;
        string Noun() => string.IsNullOrWhiteSpace(g.Noun) ? Name() : g.Noun;

        yield return Make(g, g.Id, "name", () => g.Name, v => g.Name = v, g.Id);
        yield return Make(g, g.Id + "_noun", "noun", () => g.Noun, v => g.Noun = v, Name(), optional: true);
        yield return Make(g, g.Id + "_desc", "description", () => g.Description, v => g.Description = v, optional: true);

        // the game shows these for the ideology's drift and acceptance modifiers
        if (!isGame)
        {
            yield return Make(g, g.Id + "_drift", "drift", () => $"Daily {Noun()} Support", null);
            yield return Make(g, g.Id + "_acceptance", "acceptance", () => $"Acceptance of {Name()} Diplomacy", null);
        }

        foreach (var s in g.SubIdeologies)
        {
            yield return Make(s, s.Id, "name", () => s.Name, v => s.Name = v, s.Id);
            yield return Make(s, s.Id + "_desc", "description", () => s.Description, v => s.Description = v, optional: true);
        }
    }

    // null when the name is not a key: a game character named by plain text in its script
    public static ModText? Of(Character c)
    {
        var key = c.IsFromGame && !string.IsNullOrWhiteSpace(c.NameKey) ? c.NameKey : c.Id;
        if (!GameLists.IsScriptId(key))
            return null;
        return new ModText
        {
            Key = key, Kind = TextKind.Character, Owner = c, Slot = "name", OwnerName = c.CountryTag,
            Target = new HealthTarget(HealthArea.Character, string.IsNullOrWhiteSpace(c.CountryTag) ? null : c.CountryTag, CharacterId: c.Id),
            Get = () => c.Name, Set = v => c.Name = v, IsGame = c.IsFromGame, GameText = c.GameName,
        };
    }

    public static ModText Of(ModProject project, NewState s) => new()
    {
        Key = s.NameKey, Kind = TextKind.State, Owner = $"state {s.Id}", Slot = "name", OwnerName = $"State {s.Id}",
        Target = new HealthTarget(HealthArea.Map, StateId: s.Id),
        Get = () => project.MapEdits.NewStates.GetValueOrDefault(s.Id)?.Name ?? "",
        Set = v =>
        {
            if (project.MapEdits.NewStates.TryGetValue(s.Id, out var now))
                project.MapEdits.NewStates[s.Id] = now with { Name = v };
        },
        Fallback = s.Name,
        EnglishFormat = v => v.Replace("\"", "'"),
    };

    public static IEnumerable<ModText> Of(FocusTree tree, Focus f)
    {
        ModText Make(string key, string slot, Func<string?> get, Action<string?> set) => new()
        {
            Key = key, Kind = TextKind.Focus, Owner = f, Slot = slot, OwnerName = f.Id,
            Target = new HealthTarget(HealthArea.FocusTree, tree.CountryTag, tree.Id, FocusId: f.Id),
            Get = () => get() ?? "", Set = v => set(v.Length == 0 ? null : v),
            EnglishFormat = v => v.Replace("\r\n", "\n").Replace("\n", "\\n"),
        };
        yield return Make(f.Id, "name", () => f.Name, v => f.Name = v);
        yield return Make(f.Id + "_desc", "description", () => f.Description, v => f.Description = v);
    }

    public static IEnumerable<ModText> Of(NationalSpirit s)
    {
        ModText Make(string key, string slot, Func<string> get, Action<string> set) => new()
        {
            Key = key, Kind = TextKind.Spirit, Owner = s, Slot = slot, OwnerName = s.Id,
            Target = new HealthTarget(HealthArea.Spirit, string.IsNullOrWhiteSpace(s.CountryTag) ? null : s.CountryTag, SpiritId: s.Id),
            Get = get, Set = set,
        };
        yield return Make(s.Id, "name", () => s.Name, v => s.Name = v);
        yield return Make(s.Id + "_desc", "description", () => s.Description, v => s.Description = v);
    }

    // a decision category or a decision
    public static IEnumerable<ModText> Of(ScriptItem item, HealthTarget target)
    {
        yield return Item(item, item.Id, "name", TextKind.Decision, item.Id, target, () => item.Name, v => item.Name = v, false);
        yield return Item(item, item.Id + "_desc", "description", TextKind.Decision, item.Id, target, () => item.Description, v => item.Description = v, false);
    }

    public static IEnumerable<ModText> Of(ModEvent e)
    {
        var target = ScriptReferences.TargetOf(e);
        var hidden = e.IsHidden;
        yield return Item(e, e.Id + ".t", "name", TextKind.Event, e.Id, target, () => e.Name, v => e.Name = v, hidden || e.Body.Find("title") != null);
        yield return Item(e, e.Id + ".d", "description", TextKind.Event, e.Id, target, () => e.Description, v => e.Description = v, hidden || e.Body.Find("desc") != null);
        for (int i = 0; i < e.Options.Count; i++)
        {
            var o = e.Options[i];
            yield return Item(o, e.OptionKey(i), "name", TextKind.Event, e.Id, target, () => o.Name, v => o.Name = v, hidden || o.Body.Find("name") != null);
        }
    }

    public static IEnumerable<ModText> Of(Scenario s)
    {
        var target = new HealthTarget(HealthArea.Scenario, ScenarioId: s.Id);
        yield return Item(s, s.NameKey, "name", TextKind.Scenario, s.Id, target, () => s.Name, v => s.Name = v, Scenario.Sets(s.ExtraScript, "name"));
        yield return Item(s, s.DescriptionKey, "description", TextKind.Scenario, s.Id, target, () => s.Description, v => s.Description = v, Scenario.Sets(s.ExtraScript, "desc"));
        foreach (var c in s.Countries)
            yield return Item(c, s.HistoryKey(c), "history", TextKind.Scenario, $"{s.Id}, {c.Tag}", target,
                () => c.History, v => c.History = v, Scenario.Sets(c.ExtraScript, "history"));
    }

    public static ModText LawRow(ModProject project) => new()
    {
        Key = LawExporter.RowId(project), Kind = TextKind.Law, Owner = "law row", Slot = "name", OwnerName = "Law groups",
        Target = new HealthTarget(HealthArea.Law), Get = () => project.LawRowName, Set = v => project.LawRowName = v,
        Optional = project.LawsInGovernmentRow,
    };

    public static IEnumerable<ModText> Of(LawCategory category)
    {
        var target = ProjectLaws.TargetOf(category);
        string Name() => category.Name.Length > 0 ? category.Name : category.Id;

        // made from the name: the tooltip of an effect that changes the law, and of a modifier of its cost
        ModText Made(string key, string slot, Func<string> get) => new()
        {
            Key = key, Kind = TextKind.Law, Owner = category, Slot = slot, OwnerName = category.Id, Target = target, Get = get, Optional = true,
        };

        yield return Item(category, category.Id, "name", TextKind.Law, category.Id, target, () => category.Name, v => category.Name = v, false);
        yield return Made("EFFECT_CHANGE_LAW_" + category.Id, "change", () => $"Change {Name()} to '$NAME|Y$' which grants ($DESC$).");
        yield return Made(category.Id + "_cost_factor", "cost", () => $"{Name()} Cost");
    }

    public static IEnumerable<ModText> Of(LawCategory category, Law law)
    {
        // a name written in script wins over the one typed in a box
        var named = law.Body.Find("name") != null;
        var target = ProjectLaws.TargetOf(category, law);
        yield return Item(law, law.Id, "name", TextKind.Law, law.Id, target, () => law.Name, v => law.Name = v, named);
        yield return Item(law, law.Id + "_desc", "description", TextKind.Law, law.Id, target, () => law.Description, v => law.Description = v, named);
    }

    public static IEnumerable<ModText> Of(BalanceOfPower balance) => balance.Items.Select(i =>
        Item(i, i.Id, "name", TextKind.Balance, i.Id, ProjectBalances.TargetOf(balance, i == balance ? null : i), () => i.Name, v => i.Name = v, false));

    // the game shows the equipment's name for a technology that unlocks some
    public static IEnumerable<ModText> Of(Technology tech)
    {
        yield return Item(tech, tech.Id, "name", TextKind.Technology, tech.Id, tech.Target, () => tech.Name, v => tech.Name = v, tech.UnlocksEquipment);
        yield return Item(tech, tech.Id + "_desc", "description", TextKind.Technology, tech.Id, tech.Target, () => tech.Description, v => tech.Description = v, true);
    }

    // <id>, <id>_short and <id>_desc; gameName gives the game's texts of one of its equipment types,
    // whose keys are only written when they are changed
    public static IEnumerable<ModText> Of(EquipmentType item, Func<string, string>? gameName = null)
    {
        var game = gameName != null;
        string? Game(string key) => gameName?.Invoke(key) is { Length: > 0 } text ? text : null;
        ModText Text(string key, string slot, Func<string> get, Action<string> set, bool optional, string? fallback = null) => new()
        {
            Key = key, Kind = TextKind.Equipment, Owner = item, Slot = slot, OwnerName = item.Id, Target = item.Target,
            Get = get, Set = set, Optional = optional || game, Fallback = game ? null : fallback,
            IsGame = game, GameText = game ? Game(key) : null,
        };
        yield return Text(item.Id, "name", () => item.Name, v => item.Name = v, false);
        yield return Text(item.Id + "_short", "short name", () => item.ShortName, v => item.ShortName = v, true, item.Name.Length > 0 ? item.Name : null);
        yield return Text(item.Id + "_desc", "description", () => item.Description, v => item.Description = v, true);
    }

    // a name written in a faction's or goal's script picks the key; the text typed here is written under it
    public static IEnumerable<ModText> Of(Faction faction)
    {
        yield return Item(faction, faction.NameKey, "name", TextKind.Faction, faction.Id, ProjectFactions.TargetOf(faction),
            () => faction.Name, v => faction.Name = v, false);
    }

    public static IEnumerable<ModText> Of(FactionGoal goal)
    {
        var target = ProjectFactions.TargetOf(FactionPart.Goal, goal.Id);
        yield return Item(goal, goal.NameKey, "name", TextKind.Faction, goal.Id, target, () => goal.Name, v => goal.Name = v, false);
        yield return Item(goal, goal.DescriptionKey, "description", TextKind.Faction, goal.Id, target, () => goal.Description, v => goal.Description = v, true);
    }

    public static IEnumerable<ModText> Of(FactionRuleGroup group)
    {
        yield return Item(group, group.Id, "name", TextKind.Faction, group.Id, ProjectFactions.TargetOf(FactionPart.RuleGroup, group.Id),
            () => group.Name, v => group.Name = v, false);
    }

    public static IEnumerable<ModText> Of(FactionRule rule)
    {
        yield return Item(rule, rule.Id, "name", TextKind.Faction, rule.Id, ProjectFactions.TargetOf(FactionPart.Rule, rule.Id),
            () => rule.Name, v => rule.Name = v, false);
    }

    private static ModText Item(object owner, string key, string slot, TextKind kind, string ownerName, HealthTarget target,
        Func<string> get, Action<string> set, bool optional) => new()
    {
        Key = key, Kind = kind, Owner = owner, Slot = slot, OwnerName = ownerName, Target = target,
        Get = get, Set = set, Optional = optional,
    };

    public static ModText Custom(ModProject project, string key) => new()
    {
        Key = key, Kind = TextKind.Custom, Owner = "custom " + key, Slot = "text", OwnerName = "Custom",
        Target = new HealthTarget(HealthArea.Localisation, TextKey: key),
        Get = () => project.CustomTexts.GetValueOrDefault(key) ?? "", Set = v => project.CustomTexts[key] = v,
    };
}
