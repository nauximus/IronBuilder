using HOI4Builder.Core.Focuses;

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
}

// Where an issue can be fixed. CountryTag / TreeId narrow it down when the area has a list.
public sealed record HealthTarget(HealthArea Area, string? CountryTag = null, string? TreeId = null);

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

        int authored = project.Countries.Count
            + project.FocusTrees.Count
            + project.FocusTrees.Sum(t => t.Focuses.Count);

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
