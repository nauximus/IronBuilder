using System.Text;

namespace HOI4Builder.Core.Projects;

// One kind of text as it is exported: <mod>_<Name>_l_<language>.yml in each language's folder, or
// in the "replace" folder there, whose texts win over the game's.
public sealed record TextGroup(string Name, bool Replace, IReadOnlyList<ModText> Texts);

public static class LocalisationText
{
    public static string PathFor(ModProject project, string name, string language = GameLanguages.English, bool replace = false) =>
        $"localisation/{language}/{(replace ? "replace/" : "")}{project.ModId}_{name}_l_{language}.yml";

    public static string Escape(string text) =>
        text.Trim().Replace("\r\n", "\n").Replace("\n", "\\n").Replace("\"", "\\\"");

    // the English file of these texts; null when there is nothing to write
    public static string? English(IEnumerable<ModText> texts) => File(GameLanguages.English, texts
        .Select(t => (t.Key, Text: t.Exported is { } text ? (t.EnglishFormat ?? Escape)(text) : null)));

    // lines without a text are left out
    public static string? File(string language, IEnumerable<(string Key, string? Text)> lines)
    {
        var sb = new StringBuilder();
        foreach (var (key, text) in lines)
            if (text != null)
                sb.Append(' ').Append(key).Append(":0 \"").Append(text).Append("\"\n");
        return sb.Length == 0 ? null : $"l_{language}:\n{sb}";
    }
}

// Writes what the other exporters don't: the custom keys, and every text in the languages turned
// on besides English. The game shows a bare key for a text its language lacks, so a text
// that isn't translated yet is written in English.
public static class LocalisationExporter
{
    public const string CustomName = "custom";

    private static readonly string[] Names =
    {
        "countries", "ideologies", "characters", "states", "focuses", "ideas", "decisions", "events", "scenarios", "laws", "bop", "technologies", "factions", "equipment", CustomName,
    };

    // custom keys (in both folders) and translations; the English files of the rest are the other exporters'
    public static IEnumerable<string> PossibleFiles(ModProject project) =>
        GameLanguages.Others.Select(l => l.Id).SelectMany(l => Names, (l, n) => (Language: l, Name: n))
            .Append((GameLanguages.English, CustomName))
            .SelectMany(x => new[] { false, true }, (x, replace) => LocalisationText.PathFor(project, x.Item2, x.Item1, replace));

    public static IReadOnlyList<ExportFile> BuildFiles(ModProject project, IEnumerable<TextGroup> exported, List<string> warnings)
    {
        var files = new List<ExportFile>();
        var groups = exported.ToList();
        var english = groups.SelectMany(g => g.Texts).Where(t => t.Exported != null).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);

        var custom = new List<ModText>();
        var clashes = new List<string>();
        foreach (var key in project.CustomTexts.Keys.OrderBy(k => k, StringComparer.Ordinal).Where(GameLists.IsScriptId))
        {
            if (english.Contains(key))
                clashes.Add(key);
            else
                custom.Add(ModTexts.Custom(project, key));
        }
        if (clashes.Count > 0)
            warnings.Add($"Custom text keys were not exported because the project's items already write them: {string.Join(", ", clashes.Take(5))}{(clashes.Count > 5 ? ", ..." : "")}.");

        // a key of the game's goes where it wins over the game's text
        IReadOnlyDictionary<string, string> game = custom.Count == 0 || string.IsNullOrWhiteSpace(project.GameInstallFolder)
            ? new Dictionary<string, string>()
            : GameLocalisation.English(project.GameInstallFolder);
        foreach (var group in custom.ToLookup(t => game.ContainsKey(t.Key)))
        {
            var texts = group.ToList();
            groups.Add(new TextGroup(CustomName, group.Key, texts));
            if (LocalisationText.English(texts) is { } text)
                files.Add(new ExportFile(LocalisationText.PathFor(project, CustomName, replace: group.Key), text, true));
        }

        foreach (var language in GameLanguages.Others.Where(l => project.Languages.Contains(l.Id)))
        {
            var translations = project.Translations.GetValueOrDefault(language.Id);
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                var text = LocalisationText.File(language.Id, group.Texts.Select(t =>
                {
                    var line = translations?.GetValueOrDefault(t.Key) is { } x && !string.IsNullOrWhiteSpace(x) ? x : t.Exported;
                    return (t.Key, line != null && written.Add(t.Key) ? LocalisationText.Escape(line) : null);
                }));
                if (text != null)
                    files.Add(new ExportFile(LocalisationText.PathFor(project, group.Name, language.Id, group.Replace), text, true));
            }
        }
        return files;
    }

    // how many of the texts are translated, and how many there are to translate
    public static (int Translated, int Total) Coverage(ModProject project, IEnumerable<ModText> texts, string language)
    {
        var translations = project.Translations.GetValueOrDefault(language);
        int translated = 0, total = 0;
        foreach (var t in texts)
        {
            var has = translations != null && translations.TryGetValue(t.Key, out var x) && !string.IsNullOrWhiteSpace(x);
            if (!has && string.IsNullOrWhiteSpace(t.Exported))
                continue;
            total++;
            if (has)
                translated++;
        }
        return (translated, total);
    }
}
