using System.Text.RegularExpressions;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// A thing the game defines with a script block: a decision category, a decision, an event or an
// event's option. Body is the inside of that block, without what the tool writes itself (the id
// and the text keys). Edits replace Body with a changed copy, so undo can put the old one back.
public abstract class ScriptItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // an image file on this computer that export copies into the mod, instead of a game sprite
    public string Image { get; set; } = "";

    public PdxBlock Body { get; set; } = new();

    // text that does not parse yet, by section key; kept but not exported
    public Dictionary<string, string> ScriptDrafts { get; } = new();

    // the script key of its picture: icon or picture
    public abstract string PictureKey { get; }

    // the lines the editor shows as boxes of their own, and the blocks it shows as sections
    public abstract IReadOnlyList<ScriptField> Fields { get; }
    public abstract IReadOnlyList<string> Sections { get; }

    protected T CopyTo<T>(T copy) where T : ScriptItem
    {
        copy.Id = Id;
        copy.Name = Name;
        copy.Description = Description;
        copy.Image = Image;
        copy.Body = Body;   // never changed in place, so it can be shared
        foreach (var (key, draft) in ScriptDrafts)
            copy.ScriptDrafts[key] = draft;
        return copy;
    }

    public override string ToString() => Id;
}

public sealed class DecisionCategory : ScriptItem
{
    // a category of the game's: only its id is kept, to add decisions to it
    public bool IsGame { get; set; }

    public List<Decision> Decisions { get; } = new();

    public override string PictureKey => "icon";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("icon", "Icon", ScriptFieldKind.Text, Optional: true),
        new ScriptField("picture", "Banner", ScriptFieldKind.Text, Optional: true),
        new ScriptField("priority", "Priority", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("visible_when_empty", "Show when empty", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[] { "allowed", "visible" };
}

public sealed class Decision : ScriptItem
{
    public override string PictureKey => "icon";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("icon", "Icon", ScriptFieldKind.Text, Optional: true),
        new ScriptField("cost", "Cost", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("days_remove", "Lasts", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("days_re_enable", "Wait after", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("days_mission_timeout", "Time limit", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("priority", "Priority", ScriptFieldKind.Integer, Optional: true),
        new ScriptField("fire_only_once", "Only once", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("is_good", "Good mission", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("selectable_mission", "Started by hand", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("cancel_if_not_visible", "Cancel when hidden", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[]
    {
        "allowed", "visible", "available", "activation", "cancel_trigger",
        "complete_effect", "remove_effect", "timeout_effect", "cancel_effect", "modifier", "ai_will_do",
    };

    // a decision with a time limit is a mission
    public bool IsMission => ItemScript.GetField(this, "days_mission_timeout").Length > 0;

    public Decision Copy() => CopyTo(new Decision());
}

public sealed class EventOption : ScriptItem
{
    public override string PictureKey => "picture";
    public override IReadOnlyList<ScriptField> Fields { get; } = Array.Empty<ScriptField>();

    // everything else in an option is its effects
    public override IReadOnlyList<string> Sections { get; } = new[] { "trigger", "ai_chance" };

    public EventOption Copy() => CopyTo(new EventOption());
}

public sealed class ModEvent : ScriptItem
{
    public const string Country = "country_event";
    public const string News = "news_event";

    private static readonly Regex IdPattern = new(@"^[A-Za-z_][A-Za-z0-9_]*\.[0-9]+$", RegexOptions.Compiled);

    public string Kind { get; set; } = Country;

    public List<EventOption> Options { get; } = new();

    public override string PictureKey => "picture";

    public override IReadOnlyList<ScriptField> Fields { get; } = new[]
    {
        new ScriptField("picture", "Picture", ScriptFieldKind.Text, Optional: true),
        new ScriptField("is_triggered_only", "Only when fired", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("fire_only_once", "Only once", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("hidden", "Hidden", ScriptFieldKind.YesNo, "no", true),
        new ScriptField("major", "Shown to everyone", ScriptFieldKind.YesNo, "no", true),
    };

    public override IReadOnlyList<string> Sections { get; } = new[] { "trigger", "mean_time_to_happen", "immediate" };

    public bool IsHidden => ItemScript.GetField(this, "hidden") == "yes";

    // what comes before the dot: every namespace used must be declared
    public string Namespace => Id.Contains('.') ? Id[..Id.LastIndexOf('.')] : "";

    public static bool IsValidId(string? id) => id != null && IdPattern.IsMatch(id);

    // the text key of an option: <id>.a, <id>.b, ...
    public string OptionKey(int index) => index < 26 ? $"{Id}.{(char)('a' + index)}" : $"{Id}.option{index + 1}";

    public ModEvent Copy()
    {
        var copy = CopyTo(new ModEvent { Kind = Kind });
        copy.Options.AddRange(Options.Select(o => o.Copy()));
        return copy;
    }
}

// Reads a script item's body by key, and makes the commands that change it.
public static class ItemScript
{
    // the section holding what the editor has no box or section for
    public const string Rest = "other";

    public const string Effects = "effects";

    public static string GetField(ScriptItem item, string key) =>
        item.Body.Entries.FirstOrDefault(e => IsField(e, key))?.Value is PdxScalar s ? s.Text : "";

    // an empty value takes the line out
    public static IEditCommand SetField(ScriptItem item, string key, string value, string description) =>
        SetEntry(item, e => IsField(e, key), key, value.Length == 0 ? null : new PdxScalar(value), description);

    public static PdxBlock? GetBlock(ScriptItem item, string key) =>
        item.Body.Entries.FirstOrDefault(e => IsBlock(e, key))?.Value as PdxBlock;

    // null takes the block out
    public static IEditCommand SetBlock(ScriptItem item, string key, PdxBlock? block, string description) =>
        SetEntry(item, e => IsBlock(e, key), key, block, description);

    public static ScriptSection Section(ScriptItem item, string key, IReadOnlyList<ScriptRowType> types, Func<string>? owner = null) =>
        Make(item, key, types, owner,
            () => GetBlock(item, key),
            (block, description) => SetEntry(item, e => IsBlock(e, key), key, block, description));

    // an option's effects, or whatever else the body holds that has no box or section
    public static ScriptSection RestSection(ScriptItem item, string key, IReadOnlyList<ScriptRowType> types, Func<string>? owner = null) =>
        Make(item, key, types, owner,
            () => GetRest(item),
            (block, description) => SetBody(item, ScriptRows.WithRest(item.Body, block ?? new PdxBlock(), Known(item)) ?? new PdxBlock(), description));

    private static ScriptSection Make(ScriptItem item, string key, IReadOnlyList<ScriptRowType> types, Func<string>? owner,
        Func<PdxBlock?> get, Func<PdxBlock?, string, IEditCommand> set) =>
        new(key, owner ?? (() => item.Id), types, get, set,
            () => item.ScriptDrafts.GetValueOrDefault(key),
            (draft, description) => draft is null
                ? DictionaryEntryCommand<string, string>.Remove(description, item.ScriptDrafts, key)
                : DictionaryEntryCommand<string, string>.Set(description, item.ScriptDrafts, key, draft));

    public static IEditCommand SetBody(ScriptItem item, PdxBlock body, string description) =>
        new PropertyChangeCommand<PdxBlock>(description, () => item.Body, b => item.Body = b, body);

    private static PdxBlock? GetRest(ScriptItem item)
    {
        var known = Known(item);
        var rest = new PdxBlock();
        rest.Entries.AddRange(item.Body.Entries.Where((_, i) => !known.Contains(i)));
        rest.DanglingComments.AddRange(item.Body.DanglingComments);
        return rest.Entries.Count == 0 && rest.DanglingComments.Count == 0 ? null : rest;
    }

    // the entries shown in a box or section: the first of each key, in the expected form
    private static HashSet<int> Known(ScriptItem item)
    {
        var known = new HashSet<int>();
        var entries = item.Body.Entries;
        void Claim(Predicate<PdxEntry> match)
        {
            var i = entries.FindIndex(match);
            if (i >= 0)
                known.Add(i);
        }
        foreach (var field in item.Fields)
            Claim(e => IsField(e, field.Key));
        foreach (var section in item.Sections)
            Claim(e => IsBlock(e, section));
        return known;
    }

    private static bool IsField(PdxEntry e, string key) =>
        e.Key == key && e.Operator == PdxOperator.Equal && e.Value is PdxScalar;

    private static bool IsBlock(PdxEntry e, string key) =>
        e.Key == key && e.Operator == PdxOperator.Equal && e.Value is PdxBlock;

    private static IEditCommand SetEntry(ScriptItem item, Predicate<PdxEntry> match, string key, PdxValue? value, string description)
    {
        var index = item.Body.Entries.FindIndex(match);
        PdxBlock body;
        if (index < 0)
            body = value is null ? item.Body : ScriptRows.Add(item.Body, new PdxEntry(key, value));
        else if (value is null)
            body = ScriptRows.Remove(item.Body, index) ?? new PdxBlock();
        else
        {
            body = ScriptRows.Copy(item.Body);
            body.Entries[index] = ScriptRows.CopyEntry(item.Body.Entries[index], value);
        }
        return SetBody(item, body, description);
    }
}
