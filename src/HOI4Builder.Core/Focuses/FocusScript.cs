using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Focuses;

// The script blocks of a focus that the editor shows.
public enum FocusSection
{
    Reward,
    Available,
    Bypass,
    AllowBranch,
    SelectEffect,
    AiWillDo,
}

public static class FocusScript
{
    public static string Key(FocusSection section) => section switch
    {
        FocusSection.Reward => "completion_reward",
        FocusSection.Available => "available",
        FocusSection.Bypass => "bypass",
        FocusSection.AllowBranch => "allow_branch",
        FocusSection.SelectEffect => "select_effect",
        _ => "ai_will_do",
    };

    // rows offered for a section; ai_will_do is script only
    public static IReadOnlyList<ScriptRowType> Types(FocusSection section) => section switch
    {
        FocusSection.Reward or FocusSection.SelectEffect => ScriptRowCatalog.Effects,
        FocusSection.AiWillDo => Array.Empty<ScriptRowType>(),
        _ => ScriptRowCatalog.Triggers,
    };

    public static PdxBlock? Get(Focus focus, FocusSection section) => section switch
    {
        FocusSection.Reward => focus.CompletionReward,
        FocusSection.Available => focus.Available,
        FocusSection.Bypass => focus.Bypass,
        FocusSection.AllowBranch => focus.AllowBranch,
        FocusSection.AiWillDo => focus.AiWillDo,
        _ => focus.ExtraEntries.FirstOrDefault(e => e.Key == "select_effect")?.Value as PdxBlock,
    };

    public static IEditCommand SetCommand(Focus focus, FocusSection section, PdxBlock? block, string description)
    {
        // select_effect has no property of its own; it stays among the focus's other entries
        if (section == FocusSection.SelectEffect)
            return SetExtra(focus, "select_effect", block, description);

        return new PropertyChangeCommand<PdxBlock?>(description, () => Get(focus, section), b =>
        {
            switch (section)
            {
                case FocusSection.Reward: focus.CompletionReward = b; break;
                case FocusSection.Available: focus.Available = b; break;
                case FocusSection.Bypass: focus.Bypass = b; break;
                case FocusSection.AllowBranch: focus.AllowBranch = b; break;
                case FocusSection.AiWillDo: focus.AiWillDo = b; break;
            }
        }, block);
    }

    // a section as the row editor sees it
    public static ScriptSection Section(Focus focus, FocusSection section) => new(
        Key(section),
        () => focus.Id,
        Types(section),
        () => Get(focus, section),
        (block, description) => SetCommand(focus, section, block, description),
        () => focus.ScriptDrafts.GetValueOrDefault(section),
        (draft, description) => draft is null
            ? DictionaryEntryCommand<FocusSection, string>.Remove(description, focus.ScriptDrafts, section)
            : DictionaryEntryCommand<FocusSection, string>.Set(description, focus.ScriptDrafts, section, draft));

    // yes/no settings of a focus such as cancel_if_invalid; null when the focus leaves it to the game
    public static bool? GetFlag(Focus focus, string key) =>
        focus.ExtraEntries.FirstOrDefault(e => e.Key == key)?.Value is PdxScalar s ? s.IsYes ? true : s.IsNo ? false : null : null;

    public static IEditCommand SetFlagCommand(Focus focus, string key, bool? value) =>
        SetExtra(focus, key, value is { } v ? new PdxScalar(v ? "yes" : "no") : null, $"Set {key} of {focus.Id}");

    private static IEditCommand SetExtra(Focus focus, string key, PdxValue? value, string description)
    {
        var entries = focus.ExtraEntries.ToList();
        var index = entries.FindIndex(e => e.Key == key);
        if (index >= 0 && value != null)
            entries[index] = ScriptRows.CopyEntry(entries[index], value);
        else if (index >= 0)
            entries.RemoveAt(index);
        else if (value != null)
            entries.Add(new PdxEntry(key, value));
        return new ListContentsCommand<PdxEntry>(description, focus.ExtraEntries, entries);
    }

    // every line of a focus's script, however deep, with the key of the block it is in
    public static IEnumerable<(string? Parent, PdxEntry Entry)> Lines(Focus focus)
    {
        foreach (var section in Enum.GetValues<FocusSection>())
            if (section != FocusSection.SelectEffect && Get(focus, section) is { } block)
                foreach (var line in Lines(block, Key(section)))
                    yield return line;

        foreach (var entry in focus.ExtraEntries)
            if (entry.Value is PdxBlock block)
                foreach (var line in Lines(block, entry.Key))
                    yield return line;
    }

    internal static IEnumerable<(string? Parent, PdxEntry Entry)> Lines(PdxBlock block, string? parent)
    {
        foreach (var entry in block.Entries)
        {
            yield return (parent, entry);
            if (entry.Value is PdxBlock child)
                foreach (var line in Lines(child, entry.Key))
                    yield return line;
        }
    }

    // commands that make every focus follow the rename of a spirit or a focus
    public static List<IEditCommand> RenameCommands(IEnumerable<FocusTree> trees, ScriptFieldKind kind, string from, string to)
    {
        var commands = new List<IEditCommand>();
        foreach (var focus in trees.SelectMany(t => t.Focuses))
        {
            foreach (var section in Enum.GetValues<FocusSection>())
            {
                if (section != FocusSection.SelectEffect && Get(focus, section) is { } block
                    && Renamed(block, Key(section), kind, from, to) is { } changed)
                    commands.Add(SetCommand(focus, section, changed, $"Rename {from} to {to} in {focus.Id}"));
            }

            var extra = focus.ExtraEntries.ToList();
            var any = false;
            for (int i = 0; i < extra.Count; i++)
            {
                if (extra[i].Value is PdxBlock block && Renamed(block, extra[i].Key, kind, from, to) is { } changed)
                {
                    extra[i] = ScriptRows.CopyEntry(extra[i], changed);
                    any = true;
                }
            }
            if (any)
                commands.Add(new ListContentsCommand<PdxEntry>($"Rename {from} to {to} in {focus.Id}", focus.ExtraEntries, extra));
        }
        return commands;
    }

    // a copy with the id replaced, or null when it is not used
    internal static PdxBlock? Renamed(PdxBlock block, string? parent, ScriptFieldKind kind, string from, string to)
    {
        PdxBlock? copy = null;
        for (int i = 0; i < block.Entries.Count; i++)
        {
            var e = block.Entries[i];
            PdxValue? value = e.Value switch
            {
                PdxScalar s when s.Text == from && FieldOf(parent, e)?.Kind == kind => new PdxScalar(to, s.Quoted),
                PdxBlock child => Renamed(child, e.Key, kind, from, to),
                _ => null,
            };
            if (value is null)
                continue;

            if (copy is null)
            {
                copy = new PdxBlock { Tag = block.Tag };
                copy.Entries.AddRange(block.Entries);
                copy.DanglingComments.AddRange(block.DanglingComments);
            }
            copy.Entries[i] = ScriptRows.CopyEntry(e, value);
        }
        return copy;
    }

    // what the value of a line is; a bare word belongs to the block it is listed in (add_ideas = { a b })
    public static ScriptField? FieldOf(string? parent, PdxEntry entry) =>
        entry.Key is { } key ? ScriptRowCatalog.FieldFor(parent, key)
        : parent != null ? ScriptRowCatalog.FieldFor(null, parent) : null;
}
