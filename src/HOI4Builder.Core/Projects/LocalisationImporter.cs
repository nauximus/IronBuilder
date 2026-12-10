namespace HOI4Builder.Core.Projects;

// Reads an existing mod's texts into the project, after its items were imported.
public static class LocalisationImporter
{
    public static void Import(string folder, ModProject project, List<string> warnings)
    {
        var problems = new List<string>();
        var english = LocalisationReader.ReadFolder(folder, GameLanguages.English, problems);

        // texts the item importers don't read, such as focus names
        var owned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in ModTexts.All(project).ToList())
        {
            owned.Add(text.Key);
            if (text.Set != null && text.IsBlank && english.TryGetValue(text.Key, out var value) && !string.IsNullOrWhiteSpace(value))
                text.Set(value);
        }

        foreach (var (key, value) in english)
            if (!owned.Contains(key))
                project.CustomTexts[key] = value;

        foreach (var language in GameLanguages.Others)
        {
            var texts = LocalisationReader.ReadFolder(folder, language.Id, problems);
            if (texts.Count == 0)
                continue;
            project.Languages.Add(language.Id);
            foreach (var (key, value) in texts)
            {
                // most often a copy of the English put there so the game doesn't show the key; export does that too
                if (string.IsNullOrWhiteSpace(value) || english.GetValueOrDefault(key) == value)
                    continue;
                if (!owned.Contains(key))
                    project.CustomTexts.TryAdd(key, "");
                project.TranslationsTo(language.Id)[key] = value;
            }
        }

        warnings.AddRange(problems.Where(p => !warnings.Contains(p)));
    }
}
