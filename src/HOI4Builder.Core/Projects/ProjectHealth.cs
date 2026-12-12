using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

public enum HealthSeverity
{
    Error,      // export is refused or the game would break
    Warning,    // export works, but something is probably wrong
}

public enum HealthArea
{
    Settings,   // Project > Overview
    Country,    // World Setup > Countries
    FocusTree,  // Country > Focus tree
    Ideology,   // Politics > Ideologies
    Map,        // World Setup > Map Editor
    Character,  // Country > Characters
    Spirit,     // Country > National spirits
    Decision,   // Country > Decisions
    Event,      // Country > Events
    Scenario,   // World Setup > Game setup
    Law,        // Politics > Custom laws
    Technology, // Military & Industry > Technologies
    Balance,    // Politics > Balance of power
    Localisation, // Project files > Localisation
    Forces,     // Military & Industry > Starting forces
    Faction,    // Politics > Factions
    Equipment,  // Military & Industry > Equipment
}

// the section of the Starting forces page
public enum ForcesPart { Templates, Divisions, Navy, Air, Script }

// Where an issue can be fixed. CountryTag / TreeId narrow it down when the area has a list.
public sealed record HealthTarget(HealthArea Area, string? CountryTag = null, string? TreeId = null, string? IdeologyId = null, int? StateId = null, string? CharacterId = null, string? SpiritId = null, string? FocusId = null,
    string? CategoryId = null, string? DecisionId = null, string? EventId = null, string? TextKey = null, string? ScenarioId = null, string? LawId = null,
    string? BalanceId = null, string? BalancePartId = null, string? TechnologyId = null,
    // which template, division, fleet or air wing, and which of a fleet's task forces
    ForcesPart? ForcesPart = null, int ForcesIndex = -1, int ForcesGroup = -1,
    // a faction, goal, rule group or rule
    FactionPart? FactionPart = null, string? FactionId = null,
    // an equipment type, or a starting variant of CountryTag's
    string? EquipmentId = null, int VariantIndex = -1);

public sealed record HealthIssue(HealthSeverity Severity, string Message, HealthTarget Target);

public sealed record ProjectHealthReport(IReadOnlyList<HealthIssue> Issues, int AuthoredItems)
{
    public IReadOnlyList<HealthIssue> Errors { get; } =
        Issues.Where(i => i.Severity == HealthSeverity.Error).ToList();

    public IReadOnlyList<HealthIssue> Warnings { get; } =
        Issues.Where(i => i.Severity == HealthSeverity.Warning).ToList();
}

public static class ProjectHealth
{
    public static ProjectHealthReport Evaluate(ModProject project)
    {
        var issues = new List<HealthIssue>();

        CheckSettings(project, issues);
        CheckCountries(project, issues);
        CheckFocusTrees(project, issues);
        ScriptHealth.Check(project, issues);
        CheckIdeologies(project, issues);
        CheckStates(project, issues);
        CheckCharacters(project, issues);
        CheckSpirits(project, issues);
        DecisionEventHealth.Check(project, issues);
        LawHealth.Check(project, issues);
        BalanceHealth.Check(project, issues);
        TechnologyHealth.Check(project, issues);
        ScenarioHealth.Check(project, issues);
        ForcesHealth.Check(project, issues);
        FactionHealth.Check(project, issues);
        EquipmentHealth.Check(project, issues);
        TextHealth.Check(project, issues);

        int authored = project.Countries.Count
            + project.FocusTrees.Count
            + project.FocusTrees.Sum(t => t.Focuses.Count)
            + project.Characters.Count
            + project.Spirits.Count
            + project.DecisionCategories.Count
            + project.DecisionCategories.Sum(c => c.Decisions.Count)
            + project.Events.Count
            + project.Scenarios.Count
            + project.LawCategories.Sum(c => c.Laws.Count)
            + project.Balances.Count
            + project.Technologies.Count
            + project.Equipment.Count + project.Countries.Sum(c => c.Variants.Count)
            + project.Factions.Count + project.FactionGoals.Count + project.FactionRuleGroups.Sum(g => g.Rules.Count)
            + project.Countries.Sum(c => c.Forces.Templates.Count + c.Forces.Divisions.Count + c.Forces.Fleets.Count + c.Forces.AirWings.Count);

        // errors first, otherwise keep the order the checks found them in
        var ordered = issues.OrderBy(i => i.Severity).ToList();
        return new ProjectHealthReport(ordered, authored);
    }

    private static void CheckSettings(ModProject project, List<HealthIssue> issues)
    {
        var settings = new HealthTarget(HealthArea.Settings);
        void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, settings));
        void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, settings));

        if (string.IsNullOrWhiteSpace(project.Name))
            Error("The mod name is empty.");

        if (ModIdRules.Validate(project.ModId) is { } idError)
            Error(idError);

        // ModExporter.Export refuses to run without one
        if (string.IsNullOrWhiteSpace(project.ExportFolder))
            Error("No export folder is chosen.");

        if (string.IsNullOrWhiteSpace(project.GameVersion))
            Warning("The game version is empty.");

        if (!string.IsNullOrWhiteSpace(project.GameInstallFolder) && !Directory.Exists(project.GameInstallFolder))
            Warning("The HOI4 install folder does not exist.");

        // export reads the game's country tags to avoid overwriting base-game countries
        if (string.IsNullOrWhiteSpace(project.GameInstallFolder) && project.Countries.Count > 0)
            Warning("No HOI4 install folder is set, so export treats every country as new, including base-game ones like GER.");

        if (project.isSubmod && !string.IsNullOrWhiteSpace(project.ImportFromFolder) && !Directory.Exists(project.ImportFromFolder))
            Warning("The imported mod folder does not exist.");
    }

    private static void CheckCountries(ModProject project, List<HealthIssue> issues)
    {
        foreach (var group in project.Countries.GroupBy(c => c.Tag).Where(g => g.Count() > 1))
        {
            issues.Add(new HealthIssue(HealthSeverity.Error,
                $"The tag {group.Key} is used by {group.Count()} countries.",
                new HealthTarget(HealthArea.Country, group.Key)));
        }

        var lawGroups = ProjectLaws.Groups(project);
        foreach (var country in project.Countries)
        {
            var target = new HealthTarget(HealthArea.Country, country.Tag);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (CountryTagRules.Validate(country.Tag) is { } tagError)
                Error($"{country.Tag}: {tagError}");

            if (country.CapitalStateId is <= 0)
                Warning($"{country.Tag} has capital state {country.CapitalStateId}; state ids start at 1.");

            if (!string.IsNullOrWhiteSpace(country.RulingIdeology) && project.FindIdeology(country.RulingIdeology) is null)
                Warning($"{country.Tag} is ruled by {country.RulingIdeology}, which is not an ideology in this project.");

            if (country.PartyPopularity.Count > 0)
            {
                int total = country.PartyPopularity.Values.Sum();
                if (total != 100)
                    Warning($"{country.Tag}'s party popularity adds up to {total}%, not 100%.");
            }

            CheckSetup(country, lawGroups, Warning);
            CheckIdentities(country, Error, Warning);
            CheckFlags(country, Warning);

            if (!string.IsNullOrWhiteSpace(country.HistoryScript)
                && !Script.PdxParser.TryParse(country.HistoryScript, out _, out var scriptError))
                Warning($"{country.Tag}'s extra history script does not parse ({scriptError.Message}), so export leaves it out.");

            var seenSubjects = new HashSet<string>();
            foreach (var subject in country.Subjects)
            {
                if (subject.TargetTag == country.Tag)
                    Error($"{country.Tag} is listed as its own subject.");
                else if (project.FindCountry(subject.TargetTag) is null)
                    Warning($"{country.Tag} has a subject {subject.TargetTag}, which is not a country in this project.");

                if (!seenSubjects.Add(subject.TargetTag))
                    Warning($"{country.Tag} lists {subject.TargetTag} as a subject more than once.");
            }
        }
    }

    private static void CheckSetup(Country country, IReadOnlyList<LawGroup> lawGroups, Action<string> warning)
    {
        foreach (var (label, ids) in new[] { ("technology", country.StartingTechnologies), ("idea", country.StartingLaws) })
        {
            foreach (var id in ids.Where(id => !GameLists.IsScriptId(id)))
                warning($"{country.Tag} has a starting {label} \"{id}\" that is not a valid id.");

            foreach (var id in ids.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key))
                warning($"{country.Tag} lists the starting {label} {id} more than once.");
        }

        foreach (var group in lawGroups)
        {
            var held = country.StartingLaws.Where(group.Laws.Contains).Distinct().ToList();
            if (held.Count > 1)
                warning($"{country.Tag} starts with {held.Count} {group.Title.ToLowerInvariant()} laws ({string.Join(", ", held)}); a country holds one.");
        }

        foreach (var (equipment, amount) in country.Stockpile)
        {
            if (!GameLists.IsScriptId(equipment))
                warning($"{country.Tag} has stockpile equipment \"{equipment}\" that is not a valid id.");
            else if (amount <= 0)
                warning($"{country.Tag}'s stockpile of {equipment} is {amount}, so export leaves it out.");
        }
    }

    private static void CheckIdentities(Country country, Action<string> error, Action<string> warning)
    {
        foreach (var identity in country.CosmeticIdentities)
        {
            if (!GameLists.IsScriptId(identity.Id))
                error($"{country.Tag} has a cosmetic identity with the invalid id \"{identity.Id}\".");
            else if (string.IsNullOrWhiteSpace(identity.DisplayName))
                warning($"{country.Tag}'s cosmetic identity {identity.Id} has no name.");
        }

        foreach (var id in country.CosmeticIdentities.GroupBy(i => i.Id).Where(g => g.Count() > 1).Select(g => g.Key))
            error($"{country.Tag} has more than one cosmetic identity with the id {id}.");

        if (!string.IsNullOrWhiteSpace(country.StartingCosmeticTag)
            && country.CosmeticIdentities.All(i => i.Id != country.StartingCosmeticTag))
            warning($"{country.Tag} starts with the identity {country.StartingCosmeticTag}, which is not in its identity list.");
    }

    private static void CheckFlags(Country country, Action<string> warning)
    {
        foreach (var (name, flag) in country.Flags)
        {
            if (flag.IsEmpty)
                continue;

            var sizes = new[]
            {
                ("large", flag.Large, GameLists.LargeFlag),
                ("medium", flag.Medium, GameLists.MediumFlag),
                ("small", flag.Small, GameLists.SmallFlag),
            };

            foreach (var (size, path, expected) in sizes)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    warning($"The {name} flag has no {size} image; the game shows a blank flag at that size.");
                    continue;
                }

                if (!File.Exists(path))
                {
                    warning($"The {size} {name} flag file was not found: {path}");
                    continue;
                }

                if (!path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
                    warning($"The {size} {name} flag is not a .tga file; the game only reads .tga flags.");
                else if (TgaFile.TryReadSize(path, out var w, out var h) && (w, h) != expected)
                    warning($"The {size} {name} flag is {w}x{h} pixels; the game expects {expected.Width}x{expected.Height}.");
            }
        }
    }

    private static void CheckFocusTrees(ModProject project, List<HealthIssue> issues)
    {
        foreach (var group in project.FocusTrees.GroupBy(t => t.Id).Where(g => g.Count() > 1))
        {
            issues.Add(new HealthIssue(HealthSeverity.Error,
                $"The focus tree id {group.Key} is used by {group.Count()} trees.",
                new HealthTarget(HealthArea.FocusTree, group.First().CountryTag, group.Key)));
        }

        // focus ids are global in HOI4, so the same id in two trees clashes too
        var treesByFocusId = new Dictionary<string, List<FocusTree>>();

        foreach (var tree in project.FocusTrees)
        {
            var target = new HealthTarget(HealthArea.FocusTree, tree.CountryTag, tree.Id);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (tree.CountryTag is null)
                Warning($"The focus tree {tree.Id} is not assigned to a country.");

            if (tree.Focuses.Count == 0)
                Warning($"The focus tree {tree.Id} has no focuses.");

            // ModExporter skips these files rather than lose blocks it cannot write back
            if (tree.SourceFile is { } file && project.ProtectedFiles.Contains(file))
                Warning($"{tree.Id} will not be exported: {file} also holds blocks the tool cannot keep yet (such as shared_focus).");

            var ids = new HashSet<string>();
            foreach (var focus in tree.Focuses)
            {
                if (string.IsNullOrWhiteSpace(focus.Id))
                {
                    Error($"A focus in {tree.Id} has no id.");
                    continue;
                }

                if (!ids.Add(focus.Id))
                    Error($"The focus id {focus.Id} appears more than once in {tree.Id}.");
                else
                {
                    if (!treesByFocusId.TryGetValue(focus.Id, out var owners))
                        treesByFocusId[focus.Id] = owners = new List<FocusTree>();
                    owners.Add(tree);
                }
            }

            // Prerequisites can point at shared focuses this tool does not load yet,
            // so a missing link is only a warning when the tree has no shared focuses.
            bool mayReferenceShared = tree.SharedFocusIds.Count > 0;

            foreach (var focus in tree.Focuses.Where(f => !string.IsNullOrWhiteSpace(f.Id)))
            {
                foreach (var required in focus.Prerequisites.SelectMany(g => g).Distinct())
                {
                    if (!ids.Contains(required) && !mayReferenceShared)
                        Warning($"{focus.Id} requires {required}, which is not a focus in {tree.Id}.");
                }

                foreach (var exclusive in focus.MutuallyExclusive.Distinct())
                {
                    if (exclusive == focus.Id)
                        Error($"{focus.Id} is mutually exclusive with itself.");
                    else if (!ids.Contains(exclusive) && !mayReferenceShared)
                        Warning($"{focus.Id} is mutually exclusive with {exclusive}, which is not a focus in {tree.Id}.");
                }

                if (focus.RelativePositionId is { } anchor && !ids.Contains(anchor) && !mayReferenceShared)
                    Warning($"{focus.Id} is positioned relative to {anchor}, which is not a focus in {tree.Id}.");
            }

            foreach (var id in FindPrerequisiteLoops(tree))
                Error($"{id} in {tree.Id} is part of a prerequisite loop, so it can never be taken.");

            // only focuses with absolute positions can be compared reliably
            foreach (var spot in tree.Focuses
                         .Where(f => f.RelativePositionId is null && !string.IsNullOrWhiteSpace(f.Id))
                         .GroupBy(f => (f.X, f.Y))
                         .Where(g => g.Count() > 1))
            {
                Warning($"{string.Join(", ", spot.Select(f => f.Id))} overlap at ({spot.Key.X}, {spot.Key.Y}) in {tree.Id}.");
            }
        }

        foreach (var (focusId, owners) in treesByFocusId.Where(kv => kv.Value.Count > 1))
        {
            var first = owners[0];
            issues.Add(new HealthIssue(HealthSeverity.Warning,
                $"The focus id {focusId} is used in {string.Join(", ", owners.Select(t => t.Id))}; focus ids must be unique across trees.",
                new HealthTarget(HealthArea.FocusTree, first.CountryTag, first.Id)));
        }
    }

    private static readonly System.Text.RegularExpressions.Regex ScriptId =
        new("^[a-z][a-z0-9_]*$", System.Text.RegularExpressions.RegexOptions.Compiled);

    // Needs the game's states, so it only runs when the install folder has them.
    private static void CheckStates(ModProject project, List<HealthIssue> issues)
    {
        if (project.Countries.Count == 0 && project.StateEdits.Count == 0 && project.MapEdits.NewStates.Count == 0)
            return;
        if (MapData.SourceFolders(project).Count == 0)
            return;

        var index = BaseGameIndex.For(project);
        if (index.States.Count == 0)
            return;
        var states = StateCatalog.All(project, index);

        CheckNewStates(project, index, issues);

        // start ownership of every state with the project's edits applied
        var owners = new Dictionary<int, StateOwnership>();
        foreach (var (id, state) in states)
        {
            if (StateEditing.Effective(project, state) is { } ownership)
                owners[id] = ownership;
        }

        foreach (var (id, edit) in project.StateEdits.OrderBy(e => e.Key))
        {
            var target = new HealthTarget(HealthArea.Map, StateId: id);
            if (!states.ContainsKey(id))
            {
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"State {id} has changes but does not exist in the game files, so they can't be exported.", target));
                continue;
            }

            var unknown = edit.AllTags().Where(t => !index.Tags.Contains(t) && project.FindCountry(t) is null).ToList();
            if (unknown.Count > 0)
            {
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"State {id} ({states[id].Name}) refers to {string.Join(", ", unknown)}, which is not a country in the game or this project.",
                    target));
            }
        }

        var ownedCount = owners.Values.GroupBy(o => o.Owner).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        foreach (var country in project.Countries)
        {
            var target = new HealthTarget(HealthArea.Country, country.Tag);

            // a country that owns no state does not exist when the game starts
            if (!index.Tags.Contains(country.Tag) && !ownedCount.ContainsKey(country.Tag))
            {
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"{country.Tag} owns no states, so it will not exist when the game starts. Give it states on the Map Editor.",
                    new HealthTarget(HealthArea.Map, country.Tag)));
            }

            if (country.CapitalStateId is { } capital)
            {
                if (!states.TryGetValue(capital, out var capitalState))
                {
                    issues.Add(new HealthIssue(HealthSeverity.Warning,
                        $"{country.Tag}'s capital, state {capital}, does not exist in the game files.", target));
                }
                else if (owners.TryGetValue(capital, out var o) && o.Owner != country.Tag)
                {
                    issues.Add(new HealthIssue(HealthSeverity.Warning,
                        $"{country.Tag}'s capital, state {capital} ({capitalState.Name}), is owned by {o.Owner}.",
                        new HealthTarget(HealthArea.Map, country.Tag, StateId: capital)));
                }
            }
        }
    }

    private static void CheckNewStates(ModProject project, BaseGameIndex index, List<HealthIssue> issues)
    {
        var edits = project.MapEdits;
        if (edits.NewStates.Count == 0)
            return;

        var withProvinces = edits.ProvinceState.Values.ToHashSet();
        int expected = StateCatalog.NextStateId(index.States.Keys);

        foreach (var state in edits.NewStates.Values.OrderBy(s => s.Id))
        {
            var target = new HealthTarget(HealthArea.Map, StateId: state.Id);
            if (index.States.ContainsKey(state.Id))
            {
                issues.Add(new HealthIssue(HealthSeverity.Error,
                    $"The new state {state.Name} has id {state.Id}, which the game (or base mod) already uses. Delete it and add it again.", target));
            }
            else if (!withProvinces.Contains(state.Id))
            {
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"The new state {state.Name} ({state.Id}) has no provinces. Move provinces into it on the Map Editor, or delete it.", target));
            }
        }

        // the game needs state ids 1..N without gaps
        var newIds = edits.NewStates.Keys.OrderBy(id => id).ToList();
        if (newIds[0] != expected || newIds[^1] != expected + newIds.Count - 1)
        {
            issues.Add(new HealthIssue(HealthSeverity.Warning,
                $"New state ids should run on from {expected} without gaps, but they are {string.Join(", ", newIds.Take(10))}. " +
                "The game files changed since they were added; delete and re-add them.",
                new HealthTarget(HealthArea.Map, StateId: newIds[0])));
        }
    }

    private static void CheckSpirits(ModProject project, List<HealthIssue> issues)
    {
        var install = project.GameInstallFolder;
        bool hasModifierList = project.Spirits.Count > 0 && GameSpirits.HasModifierList(install);
        var sprites = project.Spirits.Count > 0 ? GameSpirits.Sprites(install) : new Dictionary<string, string>();

        foreach (var group in project.Spirits.GroupBy(s => s.Id).Where(g => g.Count() > 1))
        {
            var first = group.First();
            issues.Add(new HealthIssue(HealthSeverity.Error,
                $"The national spirit id {group.Key} is used {group.Count()} times; only the first is exported.",
                new HealthTarget(HealthArea.Spirit, NullIfBlank(first.CountryTag), SpiritId: first.Id)));
        }

        foreach (var s in project.Spirits)
        {
            var target = new HealthTarget(HealthArea.Spirit, NullIfBlank(s.CountryTag), SpiritId: s.Id);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (!GameLists.IsScriptId(s.Id))
            {
                Error($"The national spirit id '{s.Id}' should use only letters, digits and underscores; it is not exported.");
                continue;
            }

            if (GameSpirits.HasIdea(install, s.Id))
                Error($"The game already has an idea {s.Id}, so the national spirit with that id is not exported. Give it another id.");

            if (string.IsNullOrWhiteSpace(s.Name))
                Warning($"The national spirit {s.Id} has no name, so the game shows its id.");

            if (s.CountryTag.Length > 0 && project.FindCountry(s.CountryTag) is null)
                Warning($"The national spirit {s.Id} belongs to {s.CountryTag}, which is not a country in the project.");

            foreach (var m in s.Modifiers)
            {
                if (string.IsNullOrWhiteSpace(m.Key))
                    Error($"A modifier of {s.Id} has no key.");
                else if (!m.HasNumber)
                    Error($"The modifier {m.Key} of {s.Id} has the value '{m.Value}', which is not a number; it is left out.");
                else if (hasModifierList && !ProjectLaws.IsKnownModifier(project, m.Key.Trim()))
                    Warning($"The modifier {m.Key} of {s.Id} is not in the game's modifier list; check the spelling.");
            }

            foreach (var dup in s.Modifiers.Where(m => !string.IsNullOrWhiteSpace(m.Key))
                         .GroupBy(m => m.Key.Trim()).Where(g => g.Count() > 1))
                Warning($"{s.Id} sets the modifier {dup.Key} {dup.Count()} times.");

            if (!string.IsNullOrWhiteSpace(s.AllowedScript) && !PdxParser.TryParse(s.AllowedScript, out _, out var allowedError))
                Error($"The allowed script of {s.Id} does not parse: {allowedError.Message}");
            if (!string.IsNullOrWhiteSpace(s.ExtraScript) && !PdxParser.TryParse(s.ExtraScript, out _, out var extraError))
                Error($"The advanced script of {s.Id} does not parse: {extraError.Message}");

            if (s.HasLocalPicture)
            {
                var file = s.Picture.Trim();
                if (!File.Exists(file))
                    Warning($"The picture of {s.Id} was not found: {file}");
                else if (!SpiritPictures.Extensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    Warning($"The picture of {s.Id} is not a .dds, .png or .tga file, which the game can't show.");
            }
            else if (!string.IsNullOrWhiteSpace(s.Picture) && sprites.Count > 0 && !sprites.ContainsKey(SpiritPictures.SpriteKey(s.Picture)))
                Warning($"The picture {s.Picture} of {s.Id} is not one of the game's idea pictures (GFX_idea_...).");
        }

        // starting spirits that nothing defines
        var own = project.Spirits.Select(s => s.Id).Concat(ProjectLaws.All(project).Select(l => l.Id)).ToHashSet(StringComparer.Ordinal);
        bool canCheckGame = GameSpirits.All(install).Count > 0;
        foreach (var country in project.Countries)
        {
            var unknown = country.StartingSpirits
                .Where(id => !own.Contains(id) && (!canCheckGame || !GameSpirits.HasIdea(install, id)))
                .Distinct().ToList();
            if (unknown.Count > 0)
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"{country.Tag} starts with the national spirit(s) {string.Join(", ", unknown)}, which " +
                    (canCheckGame ? "neither the project nor the game defines" : "the project doesn't define (set the HOI4 install folder to check the game's)") +
                    "; they are left out of add_ideas.",
                    new HealthTarget(HealthArea.Spirit, country.Tag)));
        }
    }

    private static void CheckCharacters(ModProject project, List<HealthIssue> issues)
    {
        foreach (var group in project.Characters.Where(c => c.Id.Length > 0).GroupBy(c => c.Id).Where(g => g.Count() > 1))
        {
            var first = group.First();
            issues.Add(new HealthIssue(HealthSeverity.Error,
                $"The character id {group.Key} is used by {group.Count()} characters.",
                new HealthTarget(HealthArea.Character, NullIfBlank(first.CountryTag), CharacterId: first.Id)));
        }

        foreach (var group in project.Characters.Where(c => c.Advisor != null)
                     .GroupBy(c => string.IsNullOrWhiteSpace(c.Advisor!.IdeaToken) ? c.Id : c.Advisor.IdeaToken.Trim())
                     .Where(g => g.Count() > 1))
        {
            var first = group.First();
            issues.Add(new HealthIssue(HealthSeverity.Warning,
                $"{string.Join(", ", group.Select(c => c.Id))} use the same advisor idea token {group.Key}; hiring one would hire the other.",
                new HealthTarget(HealthArea.Character, NullIfBlank(first.CountryTag), CharacterId: first.Id)));
        }

        var subIdeologies = LeaderIdeologies.For(project);
        var incomplete = LeaderIdeologies.IsIncomplete(project);

        foreach (var c in project.Characters)
        {
            var label = c.Id.Length > 0 ? c.Id : "A character";
            var target = new HealthTarget(HealthArea.Character, NullIfBlank(c.CountryTag), CharacterId: c.Id);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (c.Id.Length == 0)
                Error("A character has no id.");
            else if (!c.HasUsableId)
                Error($"The character id '{c.Id}' may only use letters, digits, underscores, dots and dashes.");

            if (string.IsNullOrWhiteSpace(c.CountryTag))
                Error($"{label} belongs to no country.");
            else if (CountryTagRules.Validate(c.CountryTag) is { } tagError)
                Error($"{label}: {tagError}");
            else if (project.FindCountry(c.CountryTag) is null)
                Warning($"{label} belongs to {c.CountryTag}, which is not a country in this project.");

            if (string.IsNullOrWhiteSpace(c.Name))
                Warning($"{label} has no name, so the game shows the id.");

            if (!c.HasAnyRole && !c.IsFromGame)
                Warning($"{label} has no role (leader, advisor, general or admiral), so it is not exported.");

            if (c.Leader is { } leader)
            {
                if (string.IsNullOrWhiteSpace(leader.SubIdeology))
                    Error($"{label} is a country leader without an ideology.");
                else if (!subIdeologies.ContainsKey(leader.SubIdeology) && !incomplete)
                    Warning($"{label} leads as {leader.SubIdeology}, which is not a sub-ideology in this project.");
            }

            if (c.Advisor is { } advisor)
            {
                if (string.IsNullOrWhiteSpace(advisor.Slot))
                    Error($"{label} is an advisor without a slot.");
                else if (!AdvisorRole.Slots.Contains(advisor.Slot))
                    Warning($"{label} uses the advisor slot {advisor.Slot}, which the base game does not have.");

                if (advisor.Cost is < 0)
                    Warning($"{label} costs {advisor.Cost} political power to hire.");
            }

            if (c.ArmyLeader is { } army
                && new[] { army.Skill, army.Attack, army.Defense, army.Planning, army.Logistics }.Any(v => v < 1))
                Warning($"{label} has a general skill below 1.");

            if (c.NavyLeader is { } navy
                && new[] { navy.Skill, navy.Attack, navy.Defense, navy.Maneuvering, navy.Coordination }.Any(v => v < 1))
                Warning($"{label} has an admiral skill below 1.");

            var p = c.Portraits;
            foreach (var file in new[] { p.CivilianLarge, p.CivilianSmall, p.ArmyLarge, p.ArmySmall, p.NavyLarge, p.NavySmall }
                         .Where(CharacterExporter.IsLocalFile).Select(f => f.Trim()).Distinct())
            {
                if (!File.Exists(file))
                    Warning($"{label}'s portrait file {file} was not found.");
                else if (!CharacterExporter.PortraitExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    Warning($"{label}'s portrait {Path.GetFileName(file)} is not a .dds, .png or .tga image, which the game may not load.");
            }

            var traits = (c.Leader?.Traits ?? new()).Concat(c.Advisor?.Traits ?? new())
                .Concat(c.ArmyLeader?.Traits ?? new()).Concat(c.NavyLeader?.Traits ?? new());
            var badTraits = traits.Where(t => !GameLists.IsScriptId(t)).Distinct().ToList();
            if (badTraits.Count > 0)
                Warning($"{label} has trait ids that are not valid and are left out: {string.Join(", ", badTraits)}.");

            // traits the game does not have for that role: a typo, a trait for another role, or one the mod defines
            if (GameTraits.IsAvailable(project.GameInstallFolder))
            {
                foreach (var (role, kind, list) in new[]
                         {
                             ("leader", TraitRole.CountryLeader, c.Leader?.Traits),
                             ("advisor", TraitRole.CountryLeader, c.Advisor?.Traits),
                             ("general", TraitRole.Army, c.ArmyLeader?.Traits),
                             ("admiral", TraitRole.Navy, c.NavyLeader?.Traits),
                         })
                {
                    var known = GameTraits.For(project.GameInstallFolder, kind);
                    var unknown = (list ?? new()).Where(GameLists.IsScriptId).Where(t => known.All(k => k.Id != t)).Distinct().ToList();
                    if (unknown.Count > 0)
                        Warning($"{label} has {role} traits the game does not define for that role: {string.Join(", ", unknown)}. Fine if the mod defines them.");
                }
            }

            if (c.RecruitedAtStart && c.RecruitedByGame)
                Warning($"{label} is recruited at start by the mod and by the game's history file; untick \"Recruited at start\".");

            foreach (var (what, script) in new[]
                     {
                         ("other script", c.ExtraScript), ("other country leader script", c.Leader?.ExtraScript),
                         ("other advisor script", c.Advisor?.ExtraScript), ("other general script", c.ArmyLeader?.ExtraScript),
                         ("other admiral script", c.NavyLeader?.ExtraScript),
                     })
            {
                if (!string.IsNullOrWhiteSpace(script) && !PdxParser.TryParse(script, out _, out var error))
                    Warning($"{label}'s {what} does not parse and is left out: {error.Message}");
            }
        }

        // an imported file replaces the game's, so a character deleted here is gone from the game
        foreach (var file in project.Characters.Where(c => c.IsFromGame).GroupBy(c => c.GameFile))
        {
            var tag = Path.GetFileNameWithoutExtension(file.Key);
            var have = project.Characters.Where(c => c.GameFile == file.Key).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            var missing = CharacterImporter.GameIds(project.GameInstallFolder, tag).Where(id => !have.Contains(id)).ToList();
            if (missing.Count > 0)
            {
                var first = file.First();
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"The mod's common/characters/{file.Key} replaces the game's, but {missing.Count} of its characters are no longer in the project " +
                    $"({string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? ", ..." : "")}); the game's events and focuses that use them will break.",
                    new HealthTarget(HealthArea.Character, NullIfBlank(first.CountryTag), CharacterId: first.Id)));
            }
        }

        // the game takes the first recruited leader of the ruling ideology; a second one is ignored
        foreach (var country in project.Countries)
        {
            var group = project.FindIdeology(country.RulingIdeology);
            if (group is null)
                continue;

            var leaders = project.CharactersOf(country.Tag)
                .Where(c => c.RecruitedAtStart && c.Leader is { } l
                            && subIdeologies.TryGetValue(l.SubIdeology, out var g) && g == group.Id)
                .ToList();
            if (leaders.Count > 1)
            {
                issues.Add(new HealthIssue(HealthSeverity.Warning,
                    $"{country.Tag} starts with {leaders.Count} {group.Id} leaders ({string.Join(", ", leaders.Select(l => l.Id))}); only the first one leads.",
                    new HealthTarget(HealthArea.Character, country.Tag, CharacterId: leaders[1].Id)));
            }
        }
    }

    private static string? NullIfBlank(string text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static void CheckIdeologies(ModProject project, List<HealthIssue> issues)
    {
        foreach (var group in project.Ideologies.GroupBy(g => g.Id).Where(g => g.Count() > 1))
        {
            issues.Add(new HealthIssue(HealthSeverity.Error,
                $"The ideology id {group.Key} is used {group.Count()} times.",
                new HealthTarget(HealthArea.Ideology, IdeologyId: group.Key)));
        }

        var ideologyIds = project.Ideologies.Select(g => g.Id).ToHashSet();
        var gameIdeologies = project.Ideologies.Any(g => g.IsVanilla && !g.IsBare)
            ? GameIdeologies.LoadDefinitions(project.GameInstallFolder)
            : null;
        var subOwners = new Dictionary<string, List<string>>();

        foreach (var g in project.Ideologies)
        {
            var target = new HealthTarget(HealthArea.Ideology, IdeologyId: g.Id);
            void Error(string m) => issues.Add(new HealthIssue(HealthSeverity.Error, m, target));
            void Warning(string m) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, target));

            if (!ScriptId.IsMatch(g.Id))
                Error($"The ideology id '{g.Id}' should use only lowercase letters, digits and underscores.");

            // base-game ideologies the project only knows by id are taken from the game as they are
            if (!g.IsVanilla)
            {
                if (g.SubIdeologies.Count == 0)
                    Error($"The ideology {g.Id} has no sub-ideologies; the game needs at least one.");
                if (string.IsNullOrWhiteSpace(g.Name))
                    Warning($"The ideology {g.Id} has no name, so the game shows its id.");
                if (g.AiBehaviour.Length == 0)
                    Warning($"The ideology {g.Id} has no AI behaviour, so AI countries ruled by it don't know how to act.");
            }

            if (!g.IsBare && !g.SubIdeologies.Any(s => s.CanBeRandomlySelected))
                Error($"No sub-ideology of {g.Id} can be picked at random, so the game crashes when it makes a random leader for it. " +
                      "Allow random selection on at least one; export leaves the ideologies out until then.");

            // a base-game ideology the project changed replaces the game's whole definition, so
            // sub-ideologies it lacks are gone, while the game's characters, focuses and events still use them
            if (g.IsVanilla && !g.IsBare && gameIdeologies?.FirstOrDefault(x => x.Id == g.Id) is { } original)
            {
                var missing = original.SubIdeologyIds.Except(g.SubIdeologyIds).ToList();
                if (missing.Count > 0)
                    Error($"{g.Id} lacks the game's sub-ideologies {string.Join(", ", missing)}. The mod replaces the game's ideologies, " +
                          "and the game's own characters, focuses and events use them, so the game reports errors or crashes. " +
                          "Use Load from game on the Ideologies page to restore them, then make your changes.");
            }

            if (!IdeologyMapper.TryParseScript(g.ExtraScript, out var error))
                Error($"The advanced script of {g.Id} does not parse: {error}");

            foreach (var s in g.SubIdeologies)
            {
                if (!ScriptId.IsMatch(s.Id))
                    Error($"The sub-ideology id '{s.Id}' in {g.Id} should use only lowercase letters, digits and underscores.");
                if (ideologyIds.Contains(s.Id))
                    Error($"The sub-ideology {s.Id} has the same id as an ideology; their names would clash.");
                if (!IdeologyMapper.TryParseScript(s.ExtraScript, out var subError))
                    Error($"The script of sub-ideology {s.Id} does not parse: {subError}");

                if (!subOwners.TryGetValue(s.Id, out var owners))
                    subOwners[s.Id] = owners = new List<string>();
                owners.Add(g.Id);
            }
        }

        foreach (var (subId, owners) in subOwners.Where(kv => kv.Value.Count > 1))
        {
            issues.Add(new HealthIssue(HealthSeverity.Error,
                $"The sub-ideology {subId} appears {owners.Count} times ({string.Join(", ", owners.Distinct())}); sub-ideology ids must be unique.",
                new HealthTarget(HealthArea.Ideology, IdeologyId: owners[0])));
        }
    }

    // Returns the ids of focuses that sit on a prerequisite cycle, in tree order.
    private static IEnumerable<string> FindPrerequisiteLoops(FocusTree tree)
    {
        var byId = new Dictionary<string, Focus>();
        foreach (var f in tree.Focuses)
        {
            if (!string.IsNullOrWhiteSpace(f.Id))
                byId.TryAdd(f.Id, f);
        }

        // 0 = unvisited, 1 = on the current path, 2 = done
        var state = new Dictionary<string, int>();
        var onLoop = new HashSet<string>();
        var path = new List<string>();

        void Visit(string id)
        {
            state[id] = 1;
            path.Add(id);

            foreach (var next in byId[id].Prerequisites.SelectMany(g => g).Distinct())
            {
                if (!byId.ContainsKey(next))
                    continue;

                var s = state.GetValueOrDefault(next);
                if (s == 1)
                {
                    // everything on the path from 'next' to here is in the loop
                    for (int i = path.LastIndexOf(next); i < path.Count; i++)
                        onLoop.Add(path[i]);
                }
                else if (s == 0)
                {
                    Visit(next);
                }
            }

            path.RemoveAt(path.Count - 1);
            state[id] = 2;
        }

        foreach (var id in byId.Keys)
        {
            if (state.GetValueOrDefault(id) == 0)
                Visit(id);
        }

        return byId.Keys.Where(onLoop.Contains);
    }
}
