using System.Globalization;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// A balance of power: a value from -1 to 1 between two sides. The range the value is in gives the
// country its modifiers. A country has one balance at a time.
public sealed class BalanceOfPower : ScriptItem
{
    public string CountryTag { get; set; } = "";

    // the country has it from the start of the game; otherwise script starts it with set_power_balance
    public bool StartsActive { get; set; }

    // the ranges that belong to neither side
    public List<BalanceRange> Middle { get; } = new();

    // every side, also ones that only take the left or right place later in the game
    public List<BalanceSide> Sides { get; } = new();

    public override string PictureKey => "icon";   // balances have none

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("initial_value", "Starting value", ScriptFieldKind.Decimal),
        new ScriptField("left_side", "Left side", ScriptFieldKind.BalanceSide),
        new ScriptField("right_side", "Right side", ScriptFieldKind.BalanceSide),
        new ScriptField("decision_category", "Decision category", ScriptFieldKind.DecisionCategory, Optional: true),
    };

    public override IReadOnlyList<string> Sections { get; } = Array.Empty<string>();

    public BalanceSide? Left => Sides.FirstOrDefault(s => s.Id == ItemScript.GetField(this, "left_side"));
    public BalanceSide? Right => Sides.FirstOrDefault(s => s.Id == ItemScript.GetField(this, "right_side"));

    public IEnumerable<BalanceRange> Ranges => Middle.Concat(Sides.SelectMany(s => s.Ranges));

    // the balance itself, its sides and its ranges
    public IEnumerable<ScriptItem> Items => Sides.Concat<ScriptItem>(Ranges).Prepend(this);

    public BalanceSide? SideOf(BalanceRange range) => Sides.FirstOrDefault(s => s.Ranges.Contains(range));

    public List<BalanceRange> ListOf(BalanceRange range) => SideOf(range)?.Ranges ?? Middle;

    public BalanceOfPower Copy()
    {
        var copy = CopyTo(new BalanceOfPower { CountryTag = CountryTag, StartsActive = StartsActive });
        copy.Middle.AddRange(Middle.Select(r => r.Copy()));
        copy.Sides.AddRange(Sides.Select(s => s.Copy()));
        return copy;
    }
}

public sealed class BalanceSide : ScriptItem
{
    public List<BalanceRange> Ranges { get; } = new();

    public override string PictureKey => "icon";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("icon", "Icon", ScriptFieldKind.Text, Optional: true),
    };

    public override IReadOnlyList<string> Sections { get; } = Array.Empty<string>();

    public BalanceSide Copy()
    {
        var copy = CopyTo(new BalanceSide());
        copy.Ranges.AddRange(Ranges.Select(r => r.Copy()));
        return copy;
    }
}

public sealed class BalanceRange : ScriptItem
{
    public override string PictureKey => "icon";   // ranges have none

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("min", "From", ScriptFieldKind.Decimal),
        new ScriptField("max", "To", ScriptFieldKind.Decimal),
    };

    public override IReadOnlyList<string> Sections { get; } = new[] { "modifier", "on_activate", "on_deactivate" };

    public double? Min => ProjectBalances.Number(ItemScript.GetField(this, "min"));
    public double? Max => ProjectBalances.Number(ItemScript.GetField(this, "max"));

    public BalanceRange Copy() => CopyTo(new BalanceRange());
}

public static class ProjectBalances
{
    // limits closer than this count as the same
    public const double Near = 0.00001;

    public static IEnumerable<ScriptItem> Items(ModProject project) => project.Balances.SelectMany(b => b.Items);

    public static HealthTarget TargetOf(BalanceOfPower balance, ScriptItem? part = null) =>
        new(HealthArea.Balance, balance.CountryTag.Length == 0 ? null : balance.CountryTag, BalanceId: balance.Id, BalancePartId: part?.Id);

    public static double? Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    public static string Text(double value) => Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture) is "-0" ? "0"
        : Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);

    public static bool IsTaken(ModProject project, string id) =>
        Items(project).Any(i => i.Id == id) || GameScriptLists.For(project.GameInstallFolder).BalanceIds.Contains(id);

    public static string FreeId(ModProject project, string id, ICollection<string>? alsoTaken = null)
    {
        bool Taken(string x) => IsTaken(project, x) || alsoTaken?.Contains(x) == true;
        if (!Taken(id))
            return id;
        int n = 2;
        while (Taken($"{id}_{n}"))
            n++;
        return $"{id}_{n}";
    }

    // The ranges that apply together: the middle's and those of the left and right sides. A side
    // that has neither place stands in for the one its ranges are on.
    public static List<BalanceRange> Together(BalanceOfPower balance, BalanceSide? side = null)
    {
        BalanceSide? left = balance.Left, right = balance.Right;
        if (side != null && side != left && side != right)
        {
            if (side.Ranges.Sum(r => (r.Min ?? 0) + (r.Max ?? 0)) < 0)
                left = side;
            else
                right = side;
        }
        return balance.Middle.Concat(left?.Ranges ?? new()).Concat(right is null || right == left ? new() : right.Ranges).ToList();
    }

    // the parts of -1 to 1 that no range covers
    public static List<(double Min, double Max)> Gaps(IEnumerable<BalanceRange> ranges)
    {
        var gaps = new List<(double, double)>();
        double at = -1;
        foreach (var (min, max) in Limits(ranges).Select(x => (x.Min, x.Max)))
        {
            if (min > at + Near)
                gaps.Add((at, Math.Min(min, 1)));
            at = Math.Max(at, max);
        }
        if (at < 1 - Near)
            gaps.Add((at, 1));
        return gaps;
    }

    public static List<(BalanceRange Range, double Min, double Max)> Limits(IEnumerable<BalanceRange> ranges) => ranges
        .Where(r => r.Min < r.Max)
        .Select(r => (r, r.Min!.Value, r.Max!.Value))
        .OrderBy(x => x.Item2).ToList();

    // two sides with two ranges each, and a middle
    public static BalanceOfPower Create(ModProject project, string tag, string name)
    {
        var id = FreeId(project, NationalSpirit.SuggestId(tag, name));
        var ids = new HashSet<string> { id };
        string Id(string suffix)
        {
            var part = FreeId(project, id + suffix, ids);
            ids.Add(part);
            return part;
        }
        BalanceRange Range(string suffix, string text, string min, string max)
        {
            var range = new BalanceRange { Id = Id(suffix), Name = text };
            range.Body.Add("min", min).Add("max", max);
            return range;
        }

        var balance = new BalanceOfPower { Id = id, Name = name, CountryTag = tag };
        var left = new BalanceSide { Id = Id("_left_side"), Name = "Left side" };
        var right = new BalanceSide { Id = Id("_right_side"), Name = "Right side" };
        // neutral icons of the game's, to start with
        left.Body.Add("icon", "GFX_bop_SWI_centralization_council_side");
        right.Body.Add("icon", "GFX_bop_SWI_centralization_canton_side");
        left.Ranges.Add(Range("_left_high", "Left side in control", "-1", "-0.5"));
        left.Ranges.Add(Range("_left_low", "Left side ahead", "-0.5", "-0.1"));
        balance.Middle.Add(Range("_middle", "Balanced", "-0.1", "0.1"));
        right.Ranges.Add(Range("_right_low", "Right side ahead", "0.1", "0.5"));
        right.Ranges.Add(Range("_right_high", "Right side in control", "0.5", "1"));
        balance.Sides.Add(left);
        balance.Sides.Add(right);
        balance.Body.Add("initial_value", "0").Add("left_side", left.Id).Add("right_side", right.Id);
        return balance;
    }

    // a copy with ids of its own
    public static BalanceOfPower Duplicate(ModProject project, BalanceOfPower source)
    {
        var copy = source.Copy();
        copy.StartsActive = false;   // a country can have only one
        var taken = new HashSet<string>();
        var renames = new List<(ScriptFieldKind Kind, string From, string To)>();
        foreach (var item in copy.Items.ToList())
        {
            var from = item.Id;
            var suggestion = item != copy && from.StartsWith(source.Id, StringComparison.Ordinal) ? copy.Id + from[source.Id.Length..] : from;
            item.Id = FreeId(project, suggestion, taken);
            taken.Add(item.Id);
            renames.Add((KindOf(item), from, item.Id));
        }
        foreach (var item in copy.Items)
            foreach (var (kind, from, to) in renames)
                item.Body = FocusScript.Renamed(item.Body, null, kind, from, to) ?? item.Body;
        return copy;
    }

    public static ScriptFieldKind KindOf(ScriptItem item) => item switch
    {
        BalanceSide => ScriptFieldKind.BalanceSide,
        BalanceRange => ScriptFieldKind.BalanceRange,
        _ => ScriptFieldKind.Balance,
    };

    // ---------------- Edits ----------------

    // moves a limit of a range; a range that ended or began there follows
    public static IEditCommand SetLimit(BalanceOfPower balance, BalanceRange range, string key, string value)
    {
        var description = $"Set {key} of {range.Id}";
        var commands = new List<IEditCommand> { ItemScript.SetField(range, key, value, description) };
        var old = key == "min" ? range.Min : range.Max;
        if (old is { } was && Number(value) is { } now)
        {
            var side = balance.SideOf(range);
            var near = side is null ? balance.Ranges : Together(balance, side).Concat(side.Ranges);
            foreach (var other in near.Distinct().Where(r => r != range))
            {
                // an edge may not cross the range's other one
                if (key == "min" && other.Max is { } max && Math.Abs(max - was) < Near && other.Min < now)
                    commands.Add(ItemScript.SetField(other, "max", value, description));
                else if (key == "max" && other.Min is { } min && Math.Abs(min - was) < Near && other.Max > now)
                    commands.Add(ItemScript.SetField(other, "min", value, description));
            }
        }
        return commands.Count == 1 ? commands[0] : new CompositeCommand(description, commands);
    }

    public enum Place { Left, Right, None }

    public static Place PlaceOf(BalanceOfPower balance, BalanceSide side) =>
        side == balance.Left ? Place.Left : side == balance.Right ? Place.Right : Place.None;

    // puts a side on the left or right; the side that was there takes the place it came from
    public static IEditCommand SetPlace(BalanceOfPower balance, BalanceSide side, Place place)
    {
        var description = $"Set the place of {side.Id}";
        string left = ItemScript.GetField(balance, "left_side"), right = ItemScript.GetField(balance, "right_side");
        if (left == side.Id)
            left = place == Place.Right ? right : "";
        else if (right == side.Id)
            right = place == Place.Left ? left : "";
        if (place == Place.Left)
            left = side.Id;
        else if (place == Place.Right)
            right = side.Id;

        // both lines are in one body, so they make one command
        var scratch = new BalanceOfPower { Body = balance.Body };
        ItemScript.SetField(scratch, "left_side", left, description).Do();
        ItemScript.SetField(scratch, "right_side", right, description).Do();
        return ItemScript.SetBody(balance, scratch.Body, description);
    }

    // a new range in a list of the balance's: half of the given range, or a part nothing covers yet
    public static (BalanceRange Range, IEditCommand Command) AddRange(
        ModProject project, BalanceOfPower balance, BalanceSide? side, BalanceRange? half, string name)
    {
        var list = side?.Ranges ?? balance.Middle;
        var range = new BalanceRange { Id = FreeId(project, (side?.Id ?? balance.Id) + (side is null ? "_middle" : "_range")), Name = name };
        var description = $"Add range {range.Id}";
        var add = list.ToList();
        var commands = new List<IEditCommand>();

        double min, max;
        var rightward = side != null && side != balance.Left && (side == balance.Right || side.Ranges.Sum(r => r.Min ?? 0) >= 0);
        var gaps = half != null ? new() : Gaps(Together(balance, side)).Where(g => side is null || (rightward ? g.Max > Near : g.Min < -Near)).ToList();
        if (gaps.Count > 0)
            (min, max) = gaps[0];
        else if ((half ?? Limits(list).Select(x => x.Range).LastOrDefault()) is { Min: { } from, Max: { } to } split && from < to)
        {
            (min, max) = (Math.Round((from + to) / 2, 3), to);
            commands.Add(ItemScript.SetField(split, "max", Text(min), description));
            add.Insert(add.IndexOf(split) + 1, range);
        }
        else
            (min, max) = side is null ? (-0.1, 0.1) : rightward ? (0.1, 1) : (-1, -0.1);

        range.Body.Add("min", Text(min)).Add("max", Text(max));
        if (!add.Contains(range))
            add.Add(range);
        commands.Add(new ListContentsCommand<BalanceRange>(description, list, add));
        return (range, new CompositeCommand(description, commands));
    }
}
