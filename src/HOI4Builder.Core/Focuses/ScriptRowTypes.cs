using System.Globalization;
using System.Text.RegularExpressions;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Focuses;

// What a field of a reward or requirement row holds; decides its input box, its list and its checks.
public enum ScriptFieldKind
{
    Text,       // an id typed by hand
    Integer,
    Decimal,
    YesNo,
    Compare,    // > or <
    Date,       // 1939.9.1
    Spirit,
    Country,
    State,
    Focus,
    Ideology,
    Building,
    TechCategory,
    Technology,
    WarGoal,
    Event,
    Decision,   // a decision or mission
    DecisionCategory,
    Modifier,
    Balance,      // a balance of power
    BalanceSide,
    BalanceRange,
    FactionTemplate,
    FactionGoal,
    FactionRule,
    Equipment,    // an equipment type or archetype
}

// Key is the script key inside a block; for a row of the form "key = value" it is the key itself.
public sealed record ScriptField(
    string Key, string Label, ScriptFieldKind Kind, string Default = "", bool Optional = false, string Hint = "");

public enum ScriptRowShape
{
    Scalar,   // key = value
    Compare,  // key > value
    Block,    // key = { a = x b = y }
    Custom,
}

// One kind of effect or trigger that can be edited as a row. Read returns the field values of an
// entry, or null when the entry says anything the row could not write back.
public sealed class ScriptRowType
{
    private readonly Func<PdxEntry, string[]?> _read;
    private readonly Func<IReadOnlyList<string>, PdxEntry> _build;

    private ScriptRowType(string id, string label, string group, ScriptRowShape shape, ScriptField[] fields,
        Func<PdxEntry, string[]?> read, Func<IReadOnlyList<string>, PdxEntry> build)
    {
        Id = id;
        Label = label;
        Group = group;
        Shape = shape;
        Fields = fields;
        _read = read;
        _build = build;
    }

    public string Id { get; }
    public string Label { get; }
    public string Group { get; }
    public ScriptRowShape Shape { get; }
    public IReadOnlyList<ScriptField> Fields { get; }

    public string[]? Read(PdxEntry entry) => entry.KeyQuoted ? null : _read(entry);

    public PdxEntry Build(IReadOnlyList<string> values) => _build(values);

    public override string ToString() => Label;

    public static ScriptRowType Scalar(string key, string label, string group, ScriptField field, bool quoted = false) =>
        new(key, label, group, ScriptRowShape.Scalar, new[] { field with { Key = key } },
            e => e.Key == key && e.Operator == PdxOperator.Equal && e.Value is PdxScalar s && s.Quoted == quoted
                 && (field.Kind != ScriptFieldKind.YesNo || s.IsYes || s.IsNo)
                ? new[] { s.Text } : null,
            v => new PdxEntry(key, new PdxScalar(v[0], quoted)));

    public static ScriptRowType Compare(string key, string label, string group, ScriptField field) =>
        new(key, label, group, ScriptRowShape.Compare,
            new[] { new ScriptField(key, "", ScriptFieldKind.Compare, ">"), field with { Key = key } },
            e => e.Key == key && e.Operator is PdxOperator.Greater or PdxOperator.Less && e.Key == key
                 && e.Value is PdxScalar { Quoted: false } s
                ? new[] { e.Operator.ToText(), s.Text } : null,
            v => new PdxEntry(key, new PdxScalar(v[1])) { Operator = v[0] == "<" ? PdxOperator.Less : PdxOperator.Greater });

    public static ScriptRowType Block(string key, string label, string group, params ScriptField[] fields) =>
        new(key, label, group, ScriptRowShape.Block, fields,
            e => e.Key == key && e.Operator == PdxOperator.Equal && e.Value is PdxBlock b ? ReadFields(b, fields) : null,
            v => new PdxEntry(key, BuildFields(fields, v)));

    public static ScriptRowType Custom(string id, string label, string group, ScriptField[] fields,
        Func<PdxEntry, string[]?> read, Func<IReadOnlyList<string>, PdxEntry> build) =>
        new(id, label, group, ScriptRowShape.Custom, fields, read, build);

    // a block of plain "key = value" lines, each key one of the fields and used once
    internal static string[]? ReadFields(PdxBlock block, IReadOnlyList<ScriptField> fields)
    {
        if (!IsPlain(block))
            return null;

        var values = fields.Select(f => "").ToArray();
        var seen = new HashSet<string>();
        foreach (var e in block.Entries)
        {
            var i = IndexOf(fields, e.Key);
            if (i < 0 || !seen.Add(e.Key!) || e.Operator != PdxOperator.Equal || e.Value is not PdxScalar { Quoted: false } s)
                return null;
            if (fields[i].Kind == ScriptFieldKind.YesNo && !s.IsYes && !s.IsNo)
                return null;
            values[i] = s.Text;
        }
        return Enumerable.Range(0, fields.Count).All(i => fields[i].Optional || seen.Contains(fields[i].Key)) ? values : null;
    }

    internal static PdxBlock BuildFields(IReadOnlyList<ScriptField> fields, IReadOnlyList<string> values)
    {
        var block = new PdxBlock();
        for (int i = 0; i < fields.Count; i++)
            if (values[i].Length > 0)
                block.Add(fields[i].Key, values[i]);
        return block;
    }

    // no comments, tags or quoted keys a row would lose
    internal static bool IsPlain(PdxBlock block) =>
        block.Tag is null && block.DanglingComments.Count == 0
        && block.Entries.All(e => e.LeadingComments.Count == 0 && e.TrailingComment is null && !e.KeyQuoted);

    private static int IndexOf(IReadOnlyList<ScriptField> fields, string? key)
    {
        for (int i = 0; i < fields.Count; i++)
            if (fields[i].Key == key)
                return i;
        return -1;
    }
}

public static class ScriptFieldRules
{
    private static readonly Regex Word = new("^[^\\s{}=<>\"#]+$", RegexOptions.Compiled);
    private static readonly Regex Variable = new("^[A-Za-z]\\w*_\\w+$", RegexOptions.Compiled);   // my_mod_var
    private static readonly Regex DatePattern = new(@"^(\d{1,4})\.(\d{1,2})\.(\d{1,2})$", RegexOptions.Compiled);

    // a value the game works out while running: var:x, @constant, [scripted], FROM.x, array^0
    public static bool IsDynamic(string value) =>
        value.IndexOfAny(new[] { ':', '@', '[', '^', '?' }) >= 0
        || (value.Contains('.') && value.Any(char.IsLetter));

    // why a value can't be written, or null
    public static string? Problem(ScriptField field, string value)
    {
        if (value.Length == 0)
            return field.Optional ? null : "a value is needed";

        var number = IsNumber(value);
        return field.Kind switch
        {
            ScriptFieldKind.Text when field.Hint == "text" => value.Contains('"') ? "quotes can't be used" : null,
            ScriptFieldKind.Integer or ScriptFieldKind.Decimal when IsDynamic(value) || Variable.IsMatch(value) => Word.IsMatch(value) ? null : "it is not a single word",
            ScriptFieldKind.Integer => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? null : $"'{value}' is not a whole number",
            ScriptFieldKind.Decimal => number ? null : $"'{value}' is not a number",
            ScriptFieldKind.YesNo => value is "yes" or "no" ? null : "it must be yes or no",
            ScriptFieldKind.Compare => value is ">" or "<" ? null : "it must be > or <",
            ScriptFieldKind.Date => IsDate(value) || IsDynamic(value) && value.Any(char.IsLetter) ? null : $"'{value}' is not a date like 1939.9.1",
            _ => Word.IsMatch(value) ? null : $"'{value}' is not a valid id",
        };
    }

    public static bool IsNumber(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v);

    private static bool IsDate(string value) =>
        DatePattern.Match(value) is { Success: true } m
        && int.Parse(m.Groups[2].Value) is >= 1 and <= 12
        && int.Parse(m.Groups[3].Value) is >= 1 and <= 31;
}

// The effects and triggers offered as rows. Syntax checked against the game's
// common/national_focus and documentation (1.19).
public static class ScriptRowCatalog
{
    private static ScriptField F(ScriptFieldKind kind, string label = "", string def = "", string hint = "") => new("", label, kind, def, false, hint);
    private static ScriptField K(string key, string label, ScriptFieldKind kind, string def = "", bool optional = false) => new(key, label, kind, def, optional);

    private const string Politics = "Politics", Spirits = "National spirits", Economy = "Economy", Research = "Research",
        Military = "Military", Diplomacy = "Diplomacy", Land = "States", Story = "Events and script", Time = "Progress", War = "War",
        Balance = "Balance of power", Factions = "Factions";

    public static readonly IReadOnlyList<ScriptRowType> Effects = new[]
    {
        ScriptRowType.Scalar("add_political_power", "Political power", Politics, F(ScriptFieldKind.Decimal, def: "100")),
        ScriptRowType.Scalar("add_stability", "Stability", Politics, F(ScriptFieldKind.Decimal, def: "0.05", hint: "0.05 is +5%")),
        ScriptRowType.Scalar("add_war_support", "War support", Politics, F(ScriptFieldKind.Decimal, def: "0.05", hint: "0.05 is +5%")),
        ScriptRowType.Scalar("add_command_power", "Command power", Politics, F(ScriptFieldKind.Decimal, def: "25")),
        ScriptRowType.Block("add_popularity", "Party popularity", Politics,
            K("ideology", "", ScriptFieldKind.Ideology), K("popularity", "by", ScriptFieldKind.Decimal, "0.05")),
        ScriptRowType.Block("set_politics", "Set ruling party", Politics,
            K("ruling_party", "", ScriptFieldKind.Ideology), K("elections_allowed", "elections", ScriptFieldKind.YesNo, "", true)),

        ScriptRowType.Scalar("add_ideas", "Add national spirit", Spirits, F(ScriptFieldKind.Spirit)),
        ScriptRowType.Block("add_timed_idea", "Add spirit for a time", Spirits,
            K("idea", "", ScriptFieldKind.Spirit), K("days", "days", ScriptFieldKind.Integer, "365")),
        ScriptRowType.Scalar("remove_ideas", "Remove national spirit", Spirits, F(ScriptFieldKind.Spirit)),
        ScriptRowType.Block("swap_ideas", "Swap national spirits", Spirits,
            K("remove_idea", "remove", ScriptFieldKind.Spirit), K("add_idea", "add", ScriptFieldKind.Spirit)),

        BuildRow(),
        ScriptRowType.Block("add_offsite_building", "Off-map building", Economy,
            K("type", "", ScriptFieldKind.Building, "industrial_complex"), K("level", "level", ScriptFieldKind.Integer, "1")),
        ScriptRowType.Scalar("add_manpower", "Manpower", Economy, F(ScriptFieldKind.Integer, def: "10000")),
        ScriptRowType.Block("add_equipment_to_stockpile", "Equipment", Economy,
            K("type", "", ScriptFieldKind.Equipment, "infantry_equipment"), K("amount", "amount", ScriptFieldKind.Integer, "500"),
            K("producer", "made by", ScriptFieldKind.Country, "", true)),
        ScriptRowType.Block("send_equipment", "Send equipment", Economy,
            K("equipment", "", ScriptFieldKind.Equipment, "infantry_equipment"), K("amount", "amount", ScriptFieldKind.Integer, "500"),
            K("target", "to", ScriptFieldKind.Country)),

        ScriptRowType.Scalar("add_research_slot", "Research slot", Research, F(ScriptFieldKind.Integer, def: "1")),
        ScriptRowType.Block("add_tech_bonus", "Research bonus", Research,
            K("category", "", ScriptFieldKind.TechCategory), K("bonus", "bonus", ScriptFieldKind.Decimal, "1.0", true),
            K("ahead_reduction", "ahead", ScriptFieldKind.Decimal, "", true),
            K("uses", "uses", ScriptFieldKind.Integer, "1"), K("name", "name", ScriptFieldKind.Text, "", true)),
        ScriptRowType.Block("add_doctrine_cost_reduction", "Doctrine cost reduction", Research,
            K("category", "", ScriptFieldKind.TechCategory, "land_doctrine"), K("cost_reduction", "by", ScriptFieldKind.Decimal, "0.5"),
            K("uses", "uses", ScriptFieldKind.Integer, "1"), K("name", "name", ScriptFieldKind.Text, "", true)),

        ScriptRowType.Scalar("army_experience", "Army experience", Military, F(ScriptFieldKind.Decimal, def: "10")),
        ScriptRowType.Scalar("navy_experience", "Navy experience", Military, F(ScriptFieldKind.Decimal, def: "10")),
        ScriptRowType.Scalar("air_experience", "Air experience", Military, F(ScriptFieldKind.Decimal, def: "10")),

        ScriptRowType.Scalar("add_state_core", "Core on a state", Land, F(ScriptFieldKind.State)),
        ScriptRowType.Scalar("add_state_claim", "Claim on a state", Land, F(ScriptFieldKind.State)),
        ScriptRowType.Scalar("transfer_state", "Take over a state", Land, F(ScriptFieldKind.State)),

        ScriptRowType.Block("create_wargoal", "War goal", Diplomacy,
            K("type", "", ScriptFieldKind.WarGoal, "annex_everything"), K("target", "on", ScriptFieldKind.Country),
            K("expire", "days", ScriptFieldKind.Integer, "", true)),
        ScriptRowType.Block("declare_war_on", "Declare war", Diplomacy,
            K("target", "on", ScriptFieldKind.Country), K("type", "for", ScriptFieldKind.WarGoal, "annex_everything")),
        ScriptRowType.Block("annex_country", "Annex a country", Diplomacy,
            K("target", "", ScriptFieldKind.Country), K("transfer_troops", "keep troops", ScriptFieldKind.YesNo, "yes", true)),
        ScriptRowType.Scalar("puppet", "Puppet a country", Diplomacy, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("give_guarantee", "Guarantee a country", Diplomacy, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("white_peace", "White peace", Diplomacy, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("add_to_faction", "Invite to the faction", Diplomacy, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("create_faction", "Create a faction (old way)", Diplomacy, F(ScriptFieldKind.Text, hint: "name key")),

        ScriptRowType.Scalar("activate_mission", "Start a mission", Story, F(ScriptFieldKind.Decision)),
        ScriptRowType.Scalar("remove_mission", "Remove a mission", Story, F(ScriptFieldKind.Decision)),
        ScriptRowType.Block("add_days_mission_timeout", "Extend a mission", Story,
            K("mission", "", ScriptFieldKind.Decision), K("days", "days", ScriptFieldKind.Integer, "30")),
        ScriptRowType.Scalar("activate_decision", "Activate a decision", Story, F(ScriptFieldKind.Decision)),
        ScriptRowType.Block("activate_targeted_decision", "Activate on a target", Story,
            K("target", "", ScriptFieldKind.Country), K("decision", "", ScriptFieldKind.Decision)),
        ScriptRowType.Scalar("remove_decision", "Remove a decision", Story, F(ScriptFieldKind.Decision)),
        ScriptRowType.Scalar("unlock_decision_tooltip", "Show a decision unlocks", Story, F(ScriptFieldKind.Decision)),
        ScriptRowType.Scalar("unlock_decision_category_tooltip", "Show a category unlocks", Story, F(ScriptFieldKind.DecisionCategory)),
        EventRow("country_event", "Country event"),
        EventRow("news_event", "News event"),
        ScriptRowType.Scalar("set_country_flag", "Set country flag", Story, F(ScriptFieldKind.Text)),
        ScriptRowType.Scalar("clr_country_flag", "Clear country flag", Story, F(ScriptFieldKind.Text)),
        ScriptRowType.Scalar("custom_effect_tooltip", "Tooltip text key", Story, F(ScriptFieldKind.Text)),
        ScriptRowType.Scalar("load_focus_tree", "Load focus tree", Story, F(ScriptFieldKind.Text)),

        ScriptRowType.Block("set_power_balance", "Start or set balance of power", Balance,
            K("id", "", ScriptFieldKind.Balance), K("left_side", "left", ScriptFieldKind.BalanceSide, "", true),
            K("right_side", "right", ScriptFieldKind.BalanceSide, "", true),
            K("set_default", "at its start value", ScriptFieldKind.YesNo, "yes", true), K("set_value", "or at", ScriptFieldKind.Decimal, "", true)),
        ScriptRowType.Block("add_power_balance_value", "Move balance of power", Balance,
            K("id", "", ScriptFieldKind.Balance), K("value", "by", ScriptFieldKind.Decimal, "0.1"),
            K("tooltip_side", "shown as towards", ScriptFieldKind.BalanceSide, "", true)),
        ScriptRowType.Block("remove_power_balance", "End balance of power", Balance, K("id", "", ScriptFieldKind.Balance)),
        ScriptRowType.Block("set_power_balance_gfx", "Change a side's icon", Balance,
            K("id", "", ScriptFieldKind.Balance), K("side", "side", ScriptFieldKind.BalanceSide), K("gfx", "icon", ScriptFieldKind.Text)),
        ScriptRowType.Block("add_power_balance_modifier", "Add modifier to balance", Balance,
            K("id", "", ScriptFieldKind.Balance), K("modifier", "static modifier", ScriptFieldKind.Text)),
        ScriptRowType.Block("remove_power_balance_modifier", "Remove modifier from balance", Balance,
            K("id", "", ScriptFieldKind.Balance), K("modifier", "static modifier", ScriptFieldKind.Text)),
        ScriptRowType.Block("remove_all_power_balance_modifiers", "Remove all modifiers from balance", Balance, K("id", "", ScriptFieldKind.Balance)),

        // checked against common/factions/_documentation.md and the effects documentation (1.20)
        ScriptRowType.Scalar("create_faction_from_template", "Create a faction", Factions, F(ScriptFieldKind.FactionTemplate)),
        ScriptRowType.Scalar("remove_from_faction", "Remove from the faction", Factions, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("leave_faction", "Leave the faction", Factions, F(ScriptFieldKind.YesNo, def: "yes")),
        ScriptRowType.Scalar("dismantle_faction", "Dismantle the faction", Factions, F(ScriptFieldKind.YesNo, def: "yes")),
        ScriptRowType.Scalar("set_faction_leader", "Become faction leader", Factions, F(ScriptFieldKind.YesNo, def: "yes")),
        ScriptRowType.Scalar("set_faction_name", "Rename the faction", Factions, F(ScriptFieldKind.Text, hint: "name key")),
        ScriptRowType.Scalar("set_faction_manifest", "Set faction manifest", Factions, F(ScriptFieldKind.FactionGoal)),
        ScriptRowType.Scalar("add_faction_goal", "Add faction goal", Factions, F(ScriptFieldKind.FactionGoal)),
        ScriptRowType.Scalar("remove_faction_goal", "Remove faction goal", Factions, F(ScriptFieldKind.FactionGoal)),
        ScriptRowType.Block("add_faction_goal_slot", "Faction goal slot", Factions,
            K("category", "", ScriptFieldKind.Text, FactionGoal.MediumTerm), K("value", "slots", ScriptFieldKind.Integer, "1")),
        ScriptRowType.Scalar("set_faction_rule", "Set faction rule", Factions, F(ScriptFieldKind.FactionRule)),
        ScriptRowType.Scalar("add_faction_initiative", "Faction initiative", Factions, F(ScriptFieldKind.Decimal, def: "1")),
        ScriptRowType.Scalar("add_faction_power_projection", "Faction power projection", Factions, F(ScriptFieldKind.Decimal, def: "50")),
    };

    public static readonly IReadOnlyList<ScriptRowType> Triggers = new[]
    {
        ScriptRowType.Compare("date", "Date", Time, F(ScriptFieldKind.Date, def: "1939.1.1")),
        ScriptRowType.Scalar("has_completed_focus", "Completed focus", Time, F(ScriptFieldKind.Focus)),
        ScriptRowType.Scalar("has_idea", "Has national spirit", Time, F(ScriptFieldKind.Spirit)),
        ScriptRowType.Scalar("has_tech", "Has technology", Time, F(ScriptFieldKind.Technology)),
        ScriptRowType.Scalar("has_country_flag", "Has country flag", Time, F(ScriptFieldKind.Text)),
        ScriptRowType.Scalar("has_decision", "Has active decision", Time, F(ScriptFieldKind.Decision)),
        ScriptRowType.Scalar("has_active_mission", "Has active mission", Time, F(ScriptFieldKind.Decision)),
        ScriptRowType.Scalar("has_global_flag", "Has global flag", Time, F(ScriptFieldKind.Text)),
        ScriptRowType.Scalar("has_dlc", "Has DLC", Time, F(ScriptFieldKind.Text, hint: "text"), quoted: true),

        ScriptRowType.Scalar("has_government", "Government", Politics, F(ScriptFieldKind.Ideology)),
        ScriptRowType.Compare("has_stability", "Stability", Politics, F(ScriptFieldKind.Decimal, def: "0.5", hint: "0 to 1")),
        ScriptRowType.Compare("has_war_support", "War support", Politics, F(ScriptFieldKind.Decimal, def: "0.5", hint: "0 to 1")),
        ScriptRowType.Compare("has_political_power", "Political power", Politics, F(ScriptFieldKind.Decimal, def: "100")),
        ScriptRowType.Compare("threat", "World tension", Politics, F(ScriptFieldKind.Decimal, def: "0.25", hint: "0 to 1")),
        ScriptRowType.Scalar("is_subject", "Is a subject", Politics, F(ScriptFieldKind.YesNo, def: "no")),
        ScriptRowType.Scalar("is_subject_of", "Is a subject of", Politics, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("original_tag", "Original country", Politics, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("is_ai", "Played by the AI", Politics, F(ScriptFieldKind.YesNo, def: "yes")),

        ScriptRowType.Scalar("has_war", "At war", War, F(ScriptFieldKind.YesNo, def: "yes")),
        ScriptRowType.Scalar("has_war_with", "At war with", War, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("has_civil_war", "In a civil war", War, F(ScriptFieldKind.YesNo, def: "yes")),
        ScriptRowType.Scalar("has_capitulated", "Has capitulated", War, F(ScriptFieldKind.YesNo, def: "yes")),

        ScriptRowType.Scalar("country_exists", "Country exists", Diplomacy, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("is_in_faction", "In a faction", Diplomacy, F(ScriptFieldKind.YesNo, def: "yes")),
        ScriptRowType.Scalar("is_in_faction_with", "In a faction with", Diplomacy, F(ScriptFieldKind.Country)),
        ScriptRowType.Scalar("is_faction_leader", "Leads a faction", Diplomacy, F(ScriptFieldKind.YesNo, def: "yes")),

        ScriptRowType.Scalar("owns_state", "Owns state", Land, F(ScriptFieldKind.State)),
        ScriptRowType.Scalar("controls_state", "Controls state", Land, F(ScriptFieldKind.State)),
        ScriptRowType.Scalar("has_full_control_of_state", "Owns and controls state", Land, F(ScriptFieldKind.State)),

        ScriptRowType.Compare("num_of_factories", "Factories", Economy, F(ScriptFieldKind.Integer, def: "25")),
        ScriptRowType.Compare("num_of_civilian_factories", "Civilian factories", Economy, F(ScriptFieldKind.Integer, def: "15")),
        ScriptRowType.Compare("num_of_military_factories", "Military factories", Economy, F(ScriptFieldKind.Integer, def: "15")),
        ScriptRowType.Compare("num_of_naval_factories", "Dockyards", Economy, F(ScriptFieldKind.Integer, def: "5")),
        ScriptRowType.Compare("has_manpower", "Manpower", Economy, F(ScriptFieldKind.Integer, def: "10000")),
        HasEquipmentRow(),
        ScriptRowType.Scalar("has_design_based_on", "Has a design of", Military, F(ScriptFieldKind.Equipment, def: "light_tank_chassis")),

        ScriptRowType.Block("has_power_balance", "Has balance of power", Balance, K("id", "", ScriptFieldKind.Balance)),
        BalanceRow("power_balance_value", "Balance of power is", "0.5"),
        ScriptRowType.Block("is_power_balance_in_range", "Balance is in range", Balance,
            K("id", "", ScriptFieldKind.Balance), K("range", "range", ScriptFieldKind.BalanceRange)),
        ScriptRowType.Block("is_power_balance_side_active", "Balance is on side", Balance,
            K("id", "", ScriptFieldKind.Balance), K("side", "side", ScriptFieldKind.BalanceSide)),
        BalanceRow("power_balance_weekly_change", "Weekly change of balance", "0.01"),
        BalanceRow("power_balance_daily_change", "Daily change of balance", "0.01"),
        ScriptRowType.Block("has_power_balance_modifier", "Balance has modifier", Balance,
            K("id", "", ScriptFieldKind.Balance), K("modifier", "static modifier", ScriptFieldKind.Text)),
        ScriptRowType.Scalar("has_any_power_balance", "Has any balance of power", Balance, F(ScriptFieldKind.YesNo, def: "yes")),

        ScriptRowType.Scalar("has_faction_template", "In a faction made from", Factions, F(ScriptFieldKind.FactionTemplate)),
        ScriptRowType.Scalar("has_faction_goal", "Faction has goal", Factions, F(ScriptFieldKind.FactionGoal)),
        ScriptRowType.Scalar("has_completed_faction_goal", "Faction completed goal", Factions, F(ScriptFieldKind.FactionGoal)),
        ScriptRowType.Compare("faction_manifest_fulfillment", "Manifest fulfilled", Factions, F(ScriptFieldKind.Decimal, def: "0.5", hint: "0 to 1")),
        ScriptRowType.Compare("faction_power_projection", "Faction power projection", Factions, F(ScriptFieldKind.Decimal, def: "100")),
    };

    // how likely the AI is to do something: ai_will_do, ai_chance
    public static readonly IReadOnlyList<ScriptRowType> AiWeight = new[]
    {
        ScriptRowType.Scalar("base", "Base", Time, F(ScriptFieldKind.Decimal, def: "1")),
        ScriptRowType.Scalar("factor", "Factor", Time, F(ScriptFieldKind.Decimal, def: "1")),
    };

    // mean_time_to_happen
    public static readonly IReadOnlyList<ScriptRowType> WaitTimes = new[]
    {
        ScriptRowType.Scalar("days", "Days", Time, F(ScriptFieldKind.Integer, def: "30")),
        ScriptRowType.Scalar("months", "Months", Time, F(ScriptFieldKind.Integer, def: "6")),
    };

    // modifier = { key = number ... }
    public static readonly IReadOnlyList<ScriptRowType> Modifiers = new[]
    {
        ScriptRowType.Custom("modifier", "Modifier", Politics,
            new[] { K("key", "", ScriptFieldKind.Modifier), K("value", "", ScriptFieldKind.Decimal, "0.1") },
            e => e is { Key: not null, Operator: PdxOperator.Equal, Value: PdxScalar { Quoted: false } s } && ScriptFieldRules.IsNumber(s.Text)
                ? new[] { e.Key, s.Text } : null,
            v => new PdxEntry(v[0], new PdxScalar(v[1]))),
    };

    // the field a "key = value" line or a block's child line fills, for checks of script outside rows too
    public static ScriptField? FieldFor(string? parentKey, string key)
    {
        if (parentKey != null && Children.TryGetValue((parentKey, key), out var child))
            return child;
        return Lines.GetValueOrDefault(key);
    }

    private static readonly Dictionary<string, ScriptField> Lines = MakeLines();
    private static readonly Dictionary<(string, string), ScriptField> Children = Effects.Concat(Triggers)
        .Where(t => t.Shape == ScriptRowShape.Block)
        .SelectMany(t => t.Fields.Select(f => (Key: (t.Id, f.Key), Field: f)))
        .Concat(new[] { "country_event", "news_event", "state_event" }.Select(e => (Key: (e, "id"), Field: F(ScriptFieldKind.Event))))
        .Concat(new[] { "power_balance_value", "power_balance_weekly_change", "power_balance_daily_change" }.Select(t => (Key: (t, "id"), Field: F(ScriptFieldKind.Balance))))
        .Append((Key: ("unlock_decision_tooltip", "decision"), Field: F(ScriptFieldKind.Decision)))
        .Append((Key: ("remove_targeted_decision", "decision"), Field: F(ScriptFieldKind.Decision)))
        .Append((Key: ("faction_goal_fulfillment", "goal"), Field: F(ScriptFieldKind.FactionGoal)))
        .Append((Key: ("create_faction_from_template", "template"), Field: F(ScriptFieldKind.FactionTemplate)))
        .ToDictionary(x => x.Key, x => x.Field);

    private static Dictionary<string, ScriptField> MakeLines()
    {
        var lines = Effects.Concat(Triggers)
            .Where(t => t.Shape is ScriptRowShape.Scalar or ScriptRowShape.Compare)
            .ToDictionary(t => t.Id, t => t.Fields[^1]);
        lines["show_ideas_tooltip"] = F(ScriptFieldKind.Spirit);
        lines["country_event"] = lines["news_event"] = lines["state_event"] = F(ScriptFieldKind.Event);
        lines["complete_national_focus"] = F(ScriptFieldKind.Focus);
        lines["unlock_national_focus"] = F(ScriptFieldKind.Focus);
        // the lines of a balance of power
        lines["decision_category"] = F(ScriptFieldKind.DecisionCategory);
        lines["left_side"] = lines["right_side"] = F(ScriptFieldKind.BalanceSide);
        // the lines of a faction template and a rule group
        lines["manifest"] = F(ScriptFieldKind.FactionGoal);
        lines["default_rule"] = F(ScriptFieldKind.FactionRule);
        return lines;
    }

    // country_event = id, or country_event = { id = x days = n }
    private static ScriptRowType EventRow(string key, string label)
    {
        var fields = new[] { K("id", "id", ScriptFieldKind.Event), K("days", "after days", ScriptFieldKind.Integer, "", true) };
        return ScriptRowType.Custom(key, label, Story, fields,
            e => e.Key != key || e.Operator != PdxOperator.Equal ? null
                : e.Value is PdxScalar { Quoted: false } s ? new[] { s.Text, "" }
                : e.Value is PdxBlock b ? ScriptRowType.ReadFields(b, fields) : null,
            v => v[1].Length == 0 ? new PdxEntry(key, new PdxScalar(v[0])) : new PdxEntry(key, ScriptRowType.BuildFields(fields, v)));
    }

    // has_equipment = { infantry_equipment > 1000 }
    private static ScriptRowType HasEquipmentRow() =>
        ScriptRowType.Custom("has_equipment", "Has equipment", Economy,
            new[] { K("type", "", ScriptFieldKind.Equipment, "infantry_equipment"), K("compare", "", ScriptFieldKind.Compare, ">"), K("amount", "", ScriptFieldKind.Integer, "1000") },
            e => e.Key == "has_equipment" && e.Operator == PdxOperator.Equal && e.Value is PdxBlock { Entries.Count: 1 } b && ScriptRowType.IsPlain(b)
                 && b.Entries[0] is { Key: { } type, Operator: PdxOperator.Greater or PdxOperator.Less, Value: PdxScalar { Quoted: false } amount } line
                ? new[] { type, line.Operator.ToText(), amount.Text } : null,
            v =>
            {
                var block = new PdxBlock();
                block.Add(v[0], v[2], v[1] == "<" ? PdxOperator.Less : PdxOperator.Greater);
                return new PdxEntry("has_equipment", block);
            });

    // key = { id = x value > n }
    private static ScriptRowType BalanceRow(string key, string label, string def) =>
        ScriptRowType.Custom(key, label, Balance,
            new[] { K("id", "", ScriptFieldKind.Balance), K("compare", "", ScriptFieldKind.Compare, ">"), K("value", "", ScriptFieldKind.Decimal, def) },
            e => e.Key == key && e.Operator == PdxOperator.Equal && e.Value is PdxBlock { Entries.Count: 2 } b && ScriptRowType.IsPlain(b)
                 && b.Find("id") is { Operator: PdxOperator.Equal, Value: PdxScalar { Quoted: false } id }
                 && b.Find("value") is { Operator: PdxOperator.Greater or PdxOperator.Less, Value: PdxScalar { Quoted: false } value } compare
                ? new[] { id.Text, compare.Operator.ToText(), value.Text } : null,
            v =>
            {
                var block = new PdxBlock();
                block.Add("id", v[0]).Add("value", v[2], v[1] == "<" ? PdxOperator.Less : PdxOperator.Greater);
                return new PdxEntry(key, block);
            });

    // <state> = { add_extra_state_shared_building_slots = n  add_building_construction = { type level instant_build = yes } }
    private static ScriptRowType BuildRow()
    {
        const string any = "random_owned_controlled_state";
        var inner = new[]
        {
            K("type", "", ScriptFieldKind.Building), K("level", "", ScriptFieldKind.Integer), K("instant_build", "", ScriptFieldKind.YesNo),
        };
        var fields = new[]
        {
            K("type", "", ScriptFieldKind.Building, "industrial_complex"), K("level", "level", ScriptFieldKind.Integer, "1"),
            K("slots", "new slots", ScriptFieldKind.Integer, "1", true), K("state", "in state", ScriptFieldKind.State, "", true),
        };

        return ScriptRowType.Custom("add_building_construction", "Build in a state", Economy, fields,
            e =>
            {
                if (e.Key is null || e.Operator != PdxOperator.Equal || e.Value is not PdxBlock b || !ScriptRowType.IsPlain(b)
                    || (e.Key != any && !e.Key.All(char.IsAsciiDigit)) || e.Key.Length == 0)
                    return null;

                var slots = "";
                var entries = b.Entries;
                if (entries.Count == 2)
                {
                    if (entries[0] is not { Key: "add_extra_state_shared_building_slots", Operator: PdxOperator.Equal, Value: PdxScalar { Quoted: false } n })
                        return null;
                    slots = n.Text;
                }
                if (entries.Count is not (1 or 2)
                    || entries[^1] is not { Key: "add_building_construction", Operator: PdxOperator.Equal, Value: PdxBlock build }
                    || ScriptRowType.ReadFields(build, inner) is not [var type, var level, "yes"])
                    return null;
                return new[] { type, level, slots, e.Key == any ? "" : e.Key };
            },
            v =>
            {
                var block = new PdxBlock();
                if (v[2].Length > 0)
                    block.Add("add_extra_state_shared_building_slots", v[2]);
                block.Entries.Add(new PdxEntry("add_building_construction", ScriptRowType.BuildFields(inner, new[] { v[0], v[1], "yes" })));
                return new PdxEntry(v[3].Length == 0 ? any : v[3], block);
            });
    }
}
