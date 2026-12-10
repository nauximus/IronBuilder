using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// Checks balances of power; ScriptHealth checks their script and decision categories.
internal static class BalanceHealth
{
    private static readonly IReadOnlyDictionary<string, string> NoSprites = new Dictionary<string, string>();

    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        if (project.Balances.Count == 0)
            return;

        var install = project.GameInstallFolder;
        var sprites = GameSprites.All(install);
        var hasModifiers = GameSpirits.HasModifierList(install);

        // what script starts
        var started = ScriptReferences.Sources(project).SelectMany(s => s.Lines)
            .Where(l => l is { Parent: "set_power_balance", Entry: { Key: "id", Value: PdxScalar } })
            .Select(l => ((PdxScalar)l.Entry.Value).Text).ToHashSet(StringComparer.Ordinal);

        foreach (var balance in project.Balances)
        {
            var target = ProjectBalances.TargetOf(balance);
            void Error(string m, ScriptItem? part = null) => issues.Add(new HealthIssue(HealthSeverity.Error, m, part is null ? target : ProjectBalances.TargetOf(balance, part)));
            void Warn(string m, ScriptItem? part = null) => issues.Add(new HealthIssue(HealthSeverity.Warning, m, part is null ? target : ProjectBalances.TargetOf(balance, part)));

            if (BalanceExporter.Problem(project, balance) is { } problem)
                Error(problem);
            DecisionEventHealth.CheckItem(balance, target, "balance of power", balance.Id, sprites, issues);

            CheckCountry(project, balance, started, Warn);

            if (ProjectBalances.Number(ItemScript.GetField(balance, "initial_value")) is not { } start)
                Error($"The balance of power {balance.Id} has no starting value.");
            else if (start is < -1 or > 1)
                Error($"The starting value of {balance.Id} is {ProjectBalances.Text(start)}; it must be from -1 to 1.");

            foreach (var key in new[] { "left_side", "right_side" })
            {
                var id = ItemScript.GetField(balance, key);
                var place = key == "left_side" ? "left" : "right";
                if (id.Length == 0)
                    Error($"The balance of power {balance.Id} has no {place} side.");
                else if (balance.Sides.All(s => s.Id != id))
                    Error($"The {place} side of {balance.Id} is {id}, which is not one of its sides.");
            }
            if (balance.Left != null && balance.Left == balance.Right)
                Error($"{balance.Left.Id} is both the left and the right side of {balance.Id}.", balance.Left);

            foreach (var twice in balance.Items.GroupBy(i => i.Id).Where(g => g.Count() > 1))
                Error($"The id {twice.Key} is used {twice.Count()} times in the balance of power {balance.Id}.", twice.Last());

            foreach (var side in balance.Sides)
            {
                // an icon with [scripted text] in its name is worked out by the game
                var dynamic = ItemScript.GetField(side, "icon").Contains('[');
                DecisionEventHealth.CheckItem(side, ProjectBalances.TargetOf(balance, side), "side", side.Id, dynamic ? NoSprites : sprites, issues, "");
                if (side.Image.Length == 0 && side.Body.Find("icon") is null)
                    Warn($"The side {side.Id} has no icon.", side);
                if (side.Ranges.Count == 0)
                    Warn($"The side {side.Id} has no ranges.", side);
            }

            foreach (var range in balance.Ranges)
                CheckRange(project, balance, range, hasModifiers, issues, Error, Warn);

            // sides that take a place later in the game are checked in that place
            var found = new HashSet<string>();
            void Once(string m, ScriptItem? part) { if (found.Add(m)) Warn(m, part); }
            CheckCover(balance, ProjectBalances.Together(balance), Once);
            foreach (var side in balance.Sides.Where(s => s.Ranges.Count > 0 && ProjectBalances.PlaceOf(balance, s) == ProjectBalances.Place.None))
                CheckCover(balance, ProjectBalances.Together(balance, side), Once);

            foreach (var (side, wrong) in new[] { (balance.Left, 1), (balance.Right, -1) })
                if (side != null && balance.Left != balance.Right && ProjectBalances.Limits(side.Ranges).FirstOrDefault(x => (x.Min + x.Max) * wrong > ProjectBalances.Near).Range is { } astray)
                    Warn($"The range {astray.Id} belongs to the {(wrong > 0 ? "left" : "right")} side but is on the {(wrong > 0 ? "right" : "left")} of the middle.", astray);
        }

        foreach (var group in project.Balances.Where(b => b.StartsActive && b.CountryTag.Length > 0).GroupBy(b => b.CountryTag).Where(g => g.Count() > 1))
            issues.Add(new HealthIssue(HealthSeverity.Warning, $"{group.Key} starts with {group.Count()} balances of power, but a country can have only one; it gets {group.First().Id}.", ProjectBalances.TargetOf(group.Last())));

        // the game shows one text for both
        foreach (var shared in project.Balances.SelectMany(b => b.Items.Skip(1).Select(i => (Balance: b, Item: i))).GroupBy(x => x.Item.Id)
                     .Where(g => g.Select(x => x.Balance).Distinct().Count() > 1))
            issues.Add(new HealthIssue(HealthSeverity.Warning, $"{shared.Key} is part of more than one balance of power, so the game shows the same name for each.", ProjectBalances.TargetOf(shared.Last().Balance, shared.Last().Item)));
    }

    private static void CheckCountry(ModProject project, BalanceOfPower balance, HashSet<string> started, Action<string, ScriptItem?> warn)
    {
        var tag = balance.CountryTag;
        if (tag.Length > 0 && project.FindCountry(tag) is null && BaseGameIndex.For(project).Tags is { Count: > 0 } tags && !tags.Contains(tag))
            warn($"The balance of power {balance.Id} belongs to the country {tag}, which neither the project nor the game defines.", null);
        if (balance.StartsActive && tag.Length == 0)
            warn($"The balance of power {balance.Id} should be there from the start, but no country is chosen for it.", null);
        if (!balance.StartsActive && !started.Contains(balance.Id)
            && !project.Countries.Any(c => c.HistoryScript.Contains("set_power_balance", StringComparison.Ordinal) && c.HistoryScript.Contains(balance.Id, StringComparison.Ordinal)))
            warn($"Nothing starts the balance of power {balance.Id}: turn on that its country starts with it, or start it from a focus, decision or event.", null);
    }

    private static void CheckRange(ModProject project, BalanceOfPower balance, BalanceRange range, bool hasModifiers, List<HealthIssue> issues,
        Action<string, ScriptItem?> error, Action<string, ScriptItem?> warn)
    {
        DecisionEventHealth.CheckItem(range, ProjectBalances.TargetOf(balance, range), "range", range.Id, NoSprites, issues);

        if (range.Min is not { } min || range.Max is not { } max)
            error($"The range {range.Id} needs numbers for where it begins and ends.", range);
        else if (min >= max)
            error($"The range {range.Id} begins at {ProjectBalances.Text(min)} but ends at {ProjectBalances.Text(max)}.", range);
        else if (min < -1 - ProjectBalances.Near || max > 1 + ProjectBalances.Near)
            error($"The range {range.Id} goes from {ProjectBalances.Text(min)} to {ProjectBalances.Text(max)}; a balance only goes from -1 to 1.", range);

        var modifiers = ItemScript.GetBlock(range, "modifier")?.Entries.Where(e => e is { Key: not null, Value: PdxScalar }).Select(e => e.Key!).ToList() ?? new();
        if (hasModifiers)
            foreach (var key in modifiers.Where(k => !ProjectLaws.IsKnownModifier(project, k)).Distinct())
                warn($"The modifier {key} of {range.Id} is not in the game's modifier list; check the spelling.", range);
        foreach (var twice in modifiers.GroupBy(k => k).Where(g => g.Count() > 1 && g.Key != "custom_modifier_tooltip"))
            warn($"{range.Id} sets the modifier {twice.Key} {twice.Count()} times.", range);
    }

    private static void CheckCover(BalanceOfPower balance, List<BalanceRange> ranges, Action<string, ScriptItem?> warn)
    {
        if (ranges.Count == 0)
        {
            warn($"The balance of power {balance.Id} has no ranges, so it does nothing.", null);
            return;
        }

        var limits = ProjectBalances.Limits(ranges);
        for (int i = 1; i < limits.Count; i++)
        {
            var before = limits.Take(i).MaxBy(x => x.Max);
            if (limits[i].Min < before.Max - ProjectBalances.Near)
                warn($"The ranges {before.Range.Id} and {limits[i].Range.Id} overlap.", limits[i].Range);
        }

        foreach (var (min, max) in ProjectBalances.Gaps(ranges))
            warn($"No range of {balance.Id} covers {ProjectBalances.Text(min)} to {ProjectBalances.Text(max)}.", null);
    }
}
