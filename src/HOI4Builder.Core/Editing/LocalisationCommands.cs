using HOI4Builder.Core.Projects;

namespace HOI4Builder.Core.Editing;

public static class LocalisationCommands
{
    // a blank text takes the translation out
    public static IEditCommand SetTranslation(ModProject project, string language, string key, string text)
    {
        var translations = project.TranslationsTo(language);
        text = text.Trim();
        return text.Length == 0
            ? DictionaryEntryCommand<string, string>.Remove($"Remove {language} text of {key}", translations, key)
            : DictionaryEntryCommand<string, string>.Set($"Set {language} text of {key}", translations, key, text);
    }

    public static IEditCommand AddCustom(ModProject project, string key) =>
        DictionaryEntryCommand<string, string>.Set($"Add text key {key}", project.CustomTexts, key, "");

    // its translations go too (TranslationKeeper)
    public static IEditCommand RemoveCustom(ModProject project, string key) =>
        DictionaryEntryCommand<string, string>.Remove($"Delete text key {key}", project.CustomTexts, key);

    public static IEditCommand RenameCustom(ModProject project, string from, string to)
    {
        var description = $"Rename {from} to {to}";
        var steps = new List<IEditCommand>();
        void Move(Dictionary<string, string> texts)
        {
            if (!texts.TryGetValue(from, out var text))
                return;
            steps.Add(DictionaryEntryCommand<string, string>.Remove(description, texts, from));
            steps.Add(DictionaryEntryCommand<string, string>.Set(description, texts, to, text));
        }
        Move(project.CustomTexts);
        foreach (var translations in project.Translations.Values)
            Move(translations);
        return new CompositeCommand(description, steps);
    }

    public static IEditCommand SetLanguage(ModProject project, string language, bool on) =>
        new ListContentsCommand<string>($"Turn {language} {(on ? "on" : "off")}", project.Languages,
            project.Languages.Where(l => l != language).Concat(on ? new[] { language } : Array.Empty<string>()));
}

// Wraps every edit so that translations, which are stored by key, follow their item: renaming it
// or reordering event options moves them to the new key, deleting it deletes them, so that a later
// item with the same key doesn't inherit them.
public sealed class TranslationKeeper : IEditCommand
{
    private readonly ModProject _project;
    private readonly IEditCommand _command;

    // the translations Do changed, as they were
    private readonly List<(Dictionary<string, string> Translations, string Key, string? Text)> _before = new();

    public TranslationKeeper(ModProject project, IEditCommand command)
    {
        _project = project;
        _command = command;
    }

    public string Description => _command.Description;

    public void Do()
    {
        _before.Clear();
        var translated = _project.Translations.Values.SelectMany(t => t.Keys).ToHashSet(StringComparer.Ordinal);
        if (translated.Count == 0)
        {
            _command.Do();
            return;
        }

        var before = Slots(_project);
        _command.Do();
        var after = Slots(_project);
        if (before.Count == after.Count && before.All(x => after.TryGetValue(x.Key, out var key) && key == x.Value))
            return;

        // the new keys of each translated key that had an item; the old one stays if an item still has it
        var moves = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (slot, key) in before)
        {
            if (!translated.Contains(key))
                continue;
            if (!moves.TryGetValue(key, out var to))
                moves[key] = to = new HashSet<string>(StringComparer.Ordinal);
            if (after.TryGetValue(slot, out var newKey))
                to.Add(newKey);
        }

        // a key whose item was swapped for a new object, as "Load from game" does
        var replaced = after.Where(x => !before.ContainsKey(x.Key)).Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, to) in moves)
            if (to.Count == 0 && replaced.Contains(key))
                to.Add(key);

        foreach (var translations in _project.Translations.Values)
        {
            var old = new Dictionary<string, string>(translations, StringComparer.Ordinal);
            foreach (var (key, to) in moves)
                if (old.ContainsKey(key) && !to.Contains(key))
                    Change(translations, old, key, null);
            foreach (var (key, to) in moves)
                if (old.TryGetValue(key, out var text))
                    foreach (var newKey in to.Where(k => k != key))
                        Change(translations, old, newKey, text);
        }
    }

    public void Undo()
    {
        _command.Undo();
        foreach (var (translations, key, text) in _before)
            Put(translations, key, text);
        _before.Clear();
    }

    private void Change(Dictionary<string, string> translations, Dictionary<string, string> old, string key, string? text)
    {
        _before.Add((translations, key, old.GetValueOrDefault(key)));
        Put(translations, key, text);
    }

    private static void Put(Dictionary<string, string> translations, string key, string? text)
    {
        if (text is null)
            translations.Remove(key);
        else
            translations[key] = text;
    }

    private static Dictionary<(object, string), string> Slots(ModProject project)
    {
        var slots = new Dictionary<(object, string), string>();
        foreach (var t in ModTexts.All(project))
            slots[(t.Owner, t.Slot)] = t.Key;
        return slots;
    }
}
